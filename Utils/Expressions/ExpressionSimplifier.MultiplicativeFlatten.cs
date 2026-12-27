using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT-GLOBAL (see <c>docs/expressions/SimplifierFlatten.md</c> §37): the global normalization of the multiplicative
/// chains of <see cref="ExpressionSimplifier"/>. A chain of ordinary <see cref="double"/> products and quotients whose leaves are
/// parameters and finite non-zero constants, possibly under negations and integer powers, is extracted by the declarative Flatten
/// engine, every power is propagated to the factors of its base, the occurrences of each parameter are merged into one exponent
/// whatever their position, and the chain is rebuilt once, as a product of powers or a quotient of two such products.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// The largest number of leaf occurrences (parameters and constants, every occurrence of a shared node counted) of a chain the
    /// multiplicative admission accepts; a larger chain keeps the level by level treatment.
    /// </summary>
    internal const int MultiplicativeChainMaxLeaves = 1024;

    /// <summary>
    /// The largest magnitude of an exponent the multiplicative normalization handles: a power of a larger integer exponent, a
    /// propagated exponent or a merged exponent beyond it refuses the chain (or declines its normalization), so every exponent is
    /// an integer that a <see cref="double"/> represents exactly and every sum or product of exponents is exact (the rounding of
    /// <c>1 + 1E+300</c>, gen#345 of §36.4, cannot happen).
    /// </summary>
    internal const long MultiplicativeMaxExponent = 1L << 53;

    /// <summary>
    /// The largest number of leaf occurrences of a multiplicative chain admitted inside a refused multiplicative chain (a crossed
    /// operand, or a product a level of the refused chain rebuilt): such a chain is an inner node whose boundary is finished anyway,
    /// so only small inner chains are walked and normalized at their level (§37.12).
    /// </summary>
    internal const int MultiplicativeInnerChainMaxLeaves = 64;

    /// <summary>Backing field of <see cref="MultiplicativeFlattenDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_multiplicativeFlattenDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the multiplicative normalization of mission FLATTEN-MULT-GLOBAL is off: the admission
    /// refuses every multiplicative chain before any walk and the power rule declines, so the products, quotients and powers are
    /// simplified level by level as on <c>master</c> <c>4c16f2ba</c>. Audits and tests only (harness <c>S5_REFERENCE_SWITCH</c>);
    /// <see langword="false"/> by default.
    /// </summary>
    internal static bool MultiplicativeFlattenDisabled
    {
        get => t_multiplicativeFlattenDisabled;
        set => t_multiplicativeFlattenDisabled = value;
    }

    /// <summary>Backing field of <see cref="MultiplicativeCancellationDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_multiplicativeCancellationDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the multiplicative normalization keeps the direct and the inverted occurrences of a
    /// parameter apart instead of cancelling them (§37.9): <c>(a * b) / (c * a)</c> then gives <c>(a * b) / (a * c)</c> instead of
    /// <c>b / c</c>, and <c>(a ** 3) / a</c> stays as it is. The merges of occurrences of one orientation are kept. The cancellation
    /// is the identity <c>x ** m * x ** -n = x ** (m - n)</c> with <c>x ** 0 = 1</c> (the identities of the "Symbolic-equivalence
    /// contract" the binary rules already apply to <c>x * x ** -1</c>), valid for a non-zero finite <c>x</c>; this switch is the
    /// owner's choice between the two contracts. Audits and tests only; <see langword="false"/> (cancellation on) by default.
    /// </summary>
    internal static bool MultiplicativeCancellationDisabled
    {
        get => t_multiplicativeCancellationDisabled;
        set => t_multiplicativeCancellationDisabled = value;
    }

    /// <summary>Backing field of <see cref="MultiplicativeRawPowersDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_multiplicativeRawPowersDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether a raw power of a fractional or symbolic exponent refuses its multiplicative chain (the
    /// engine before mission FLATTEN-POWER, L-16b): its levels then keep the adjacent merges of the binary rule. By default such a power
    /// is an atomic factor of the normal form, prepared once, and the factors of one base are merged by
    /// <see cref="MergeEqualBasePowers"/>. Audits and tests only (harness <c>S5_SWITCHES</c>); <see langword="false"/> by default.
    /// </summary>
    internal static bool MultiplicativeRawPowersDisabled
    {
        get => t_multiplicativeRawPowersDisabled;
        set => t_multiplicativeRawPowersDisabled = value;
    }

    /// <summary>Backing field of <see cref="PowerFactoringDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_powerFactoringDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the global factoring keeps an integer power of a parameter as an atomic factor (the
    /// engine before mission FLATTEN-MULT-GLOBAL, I3): <c>a ** 3 + a ** 2</c> then has no common factor. By default the power is a
    /// multiplicity of its base, so <c>a ** 3 + a ** 2</c> gives <c>(a ** 2) * (1 + a)</c> (§37.10). Audits and tests only;
    /// <see langword="false"/> by default.
    /// </summary>
    internal static bool PowerFactoringDisabled
    {
        get => t_powerFactoringDisabled;
        set => t_powerFactoringDisabled = value;
    }

    /// <summary>
    /// Whether the factoring indexes <paramref name="factor"/> under its base (mission FLATTEN-MULT-GLOBAL, I3): an ordinary
    /// <see cref="double"/> power of a parameter by an integer constant of at least <c>2</c> (and at most
    /// <see cref="MultiplicativeMaxExponent"/>), the factors of the normal form. By type tests and boxed values only.
    /// </summary>
    /// <param name="factor">A factor of a monomial.</param>
    /// <param name="parameter">Receives its base.</param>
    /// <param name="exponent">Receives its exponent.</param>
    /// <returns><see langword="true"/> for such a power, while <see cref="PowerFactoringDisabled"/> is off.</returns>
    private static bool TryGetIndexedPower(Expression factor, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ParameterExpression? parameter, out long exponent)
    {
        parameter = null;
        exponent = 0;
        if (t_powerFactoringDisabled
            || factor is not BinaryExpression { NodeType: ExpressionType.Power, Left: ParameterExpression powered, Right: ConstantExpression constant } power
            || !ReferenceEquals(power.Type, typeof(double))
            || !IsOrdinaryBinaryArithmetic(power)
            || !TryGetIntegerExponent(constant, out long value)
            || value < 2
            || ExpressionResourceBudget.UserCodeReachable)
        {
            // R2 of the review of #740: an operation that may run user code keeps the atomic powers of the historical factoring.
            return false;
        }

        parameter = powered;
        exponent = value;
        return true;
    }

    /// <summary>Backing field of <see cref="QuotientFactoringDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_quotientFactoringDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the global factoring keeps a quotient as an atomic factor (the engine before R7 of the review
    /// of #740): <c>(a * b) / c + (a * d) / c</c> then has no common factor. Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool QuotientFactoringDisabled
    {
        get => t_quotientFactoringDisabled;
        set => t_quotientFactoringDisabled = value;
    }

    /// <summary>
    /// R7 of the review of #740: the factors of a monomial in which every ordinary <see cref="double"/> quotient is replaced by the
    /// factors of its numerator and, for each factor <c>d</c> of its denominator, the inverse factor <c>1 / d</c>, the orientation the
    /// multiplicative normal form gives them. <c>(a * b) / c</c> holds <c>a</c>, <c>b</c> and <c>1 / c</c>, so it shares <c>a</c> and
    /// <c>1 / c</c> with <c>(a * d) / c</c>; the products the factoring builds are rebuilt by the normal form (<see cref="BuildFactorProduct"/>),
    /// so <c>(a * (b + d)) / c</c> is one quotient again.
    /// </summary>
    /// <param name="factors">The factors of the term, its coefficient set aside.</param>
    /// <param name="family">The family of the term; a quotient becomes a product of factors.</param>
    /// <returns>The factors, expanded, or <paramref name="factors"/> when no quotient is expanded.</returns>
    /// <remarks>
    /// Only ordinary <see cref="double"/> divisions by a non-constant or a non-zero constant divisor (a field division whose inverse
    /// factors the normal form already reads); never under user code reachable in the operation (R2), and never while the multiplicative
    /// normalization or this extension is switched off. The factors are collected through ordinary products only
    /// (<see cref="CollectMultiplicativeFactors"/>, one structural visit per product).
    /// </remarks>
    private ReadOnlySpan<Expression> ExpandQuotientFactors(ReadOnlySpan<Expression> factors, ref AdditiveTermFamily family)
    {
        if (t_multiplicativeFlattenDisabled || t_quotientFactoringDisabled) return factors;
        bool any = false;
        foreach (Expression factor in factors) any |= IsExpandableQuotient(factor);
        if (!any || ExpressionResourceBudget.UserCodeReachable) return factors;
        if (t_admissionStatistics is { } statistics) statistics.QuotientExpansions++;

        var expanded = new List<Expression>(factors.Length + 2);
        var denominator = new List<Expression>(2);
        foreach (Expression factor in factors)
        {
            if (!IsExpandableQuotient(factor))
            {
                expanded.Add(factor);
                continue;
            }

            var quotient = (BinaryExpression)factor;
            int start = expanded.Count;
            CollectMultiplicativeFactors(expanded, quotient.Left);
            for (int i = expanded.Count - 1; i >= start; i--)
            {
                if (expanded[i] is ConstantExpression { Value: 1.0 }) expanded.RemoveAt(i);
            }

            denominator.Clear();
            CollectMultiplicativeFactors(denominator, quotient.Right);
            if (denominator.Exists(static divisor => divisor is ConstantExpression))
            {
                // A constant divisor is a coefficient of the quotient (x / 3): the quotient stays one factor, as before.
                expanded.RemoveRange(start, expanded.Count - start);
                expanded.Add(factor);
                continue;
            }

            foreach (Expression divisor in denominator) expanded.Add(Expression.Divide(Expression.Constant(1.0), divisor));
        }

        family = AdditiveTermFamily.Product;
        return expanded.ToArray();
    }

    /// <inheritdoc cref="ExpandQuotientFactors(ReadOnlySpan{Expression}, ref AdditiveTermFamily)"/>
    private ReadOnlySpan<Expression> ExpandQuotientFactors(List<Expression> factors, ref AdditiveTermFamily family)
        => ExpandQuotientFactors(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(factors), ref family);

    /// <summary>
    /// Whether <paramref name="factor"/> is a quotient <see cref="ExpandQuotientFactors(ReadOnlySpan{Expression}, ref AdditiveTermFamily)"/>
    /// expands: an ordinary <see cref="double"/> division whose divisor is not a zero constant, other than an inverse factor <c>1 / d</c>
    /// of a single divisor (already expanded). By type tests first.
    /// </summary>
    /// <param name="factor">A factor.</param>
    /// <returns><see langword="true"/> for such a quotient.</returns>
    private static bool IsExpandableQuotient(Expression factor)
        => factor is BinaryExpression { NodeType: ExpressionType.Divide } quotient
            && ReferenceEquals(quotient.Type, typeof(double))
            && !IsOrdinaryZeroConstant(quotient.Right)
            && !(quotient.Left is ConstantExpression { Value: 1.0 } && quotient.Right is not BinaryExpression { NodeType: ExpressionType.Multiply })
            && IsOrdinaryBinaryArithmetic(quotient);

    /// <summary>
    /// The normal form of the product of <paramref name="factors"/> when one of them is an ordinary <see cref="double"/> quotient (D3 and R7
    /// of the review of #740): <see cref="BuildCanonicalProduct"/> gives such a product the form the next call's multiplicative chain
    /// gives it (<c>x * (1 / z)</c> is <c>x / z</c>, <c>c * (a / b)</c> is <c>(a * c) / b</c>), so a product a rule or a factoring builds
    /// is never left to the next call.
    /// </summary>
    /// <param name="factors">The factors of the product; left untouched when <see langword="null"/> is returned.</param>
    /// <returns>The normal form, or <see langword="null"/> when no factor is such a quotient or the product is not admissible (a pinned or
    /// non-inert factor, user code reachable, an extreme coefficient): the canonical product is then built as before.</returns>
    /// <remarks>The quotients of the normal form are never factors of its own products (their numerators and denominators hold parameters,
    /// constants, powers and atomic factors only), so this never recurses.</remarks>
    private Expression? TryNormalizeProductOfQuotients(List<Expression> factors)
    {
        if (t_multiplicativeFlattenDisabled || factors.Count < 2) return null;
        // Type tests only: no member of an extension node is read (ETC R4) before every factor is known to be admissible.
        bool quotient = false;
        foreach (Expression factor in factors)
        {
            Expression bare = factor is UnaryExpression { NodeType: ExpressionType.Negate, Operand: BinaryExpression { NodeType: ExpressionType.Divide } negated } negation
                && IsOrdinaryUnaryNegate(negation) ? negated : factor;
            quotient |= bare is BinaryExpression { NodeType: ExpressionType.Divide } divide && ReferenceEquals(divide.Type, typeof(double)) && IsCrossedMultiplicativeNode(divide);
        }

        if (!quotient) return null;
        foreach (Expression factor in factors)
        {
            if (WalkMultiplicativeTree(factor, 1, null, null, MultiplicativeChainMaxLeaves, prepared: true, out _) == MultiplicativeWalk.Refused) return null;
        }

        if (ExpressionResourceBudget.UserCodeReachable) return null;
        Expression product = BuildRightAssociative(factors, Expression.Multiply);

        var form = new MultiplicativeNormalForm();
        if (!AccumulateMultiplicativeFactor(product, 1, form, prepared: true) || !MergeAtomicFactors(form)) return null;
        return BuildMultiplicativeNormalForm(form);
    }

    /// <summary>
    /// The normal form of <paramref name="tree"/>, a prepared <see cref="double"/> product or quotient built by a rule (mission
    /// FLATTEN-SUBCACHE): the form the next call's multiplicative chain gives it, when it is admissible (the admission's walk on prepared
    /// leaves, no user code reachable); nothing is prepared again.
    /// </summary>
    /// <param name="tree">The prepared tree.</param>
    /// <returns>The normal form, or <see langword="null"/> when the tree is not an admissible chain or its analysis declines.</returns>
    private Expression? TryNormalizeMultiplicativeTree(Expression tree)
    {
        if (t_multiplicativeFlattenDisabled || !ReferenceEquals(tree.Type, typeof(double)) || !IsCompositeMultiplicativeFactor(tree)) return null;
        if (WalkMultiplicativeTree(tree, 1, null, null, MultiplicativeChainMaxLeaves, prepared: true, out _) == MultiplicativeWalk.Refused) return null;
        if (ExpressionResourceBudget.UserCodeReachable) return null;

        var form = new MultiplicativeNormalForm();
        if (!AccumulateMultiplicativeFactor(tree, 1, form, prepared: true) || !MergeAtomicFactors(form) || form.HoldsSpecialConstant) return null;
        return BuildMultiplicativeNormalForm(form);
    }

    /// <summary>
    /// Builds the product of factors the global factoring sets aside or leaves (a factored term, a residue): the canonical product, rebuilt
    /// by the multiplicative normal form when it holds an inverse factor (R7), so that <c>a * ((b + d) * (1 / c))</c> is
    /// <c>(a * (b + d)) / c</c>.
    /// </summary>
    /// <param name="factors">The factors; the list is consumed.</param>
    /// <returns>The product.</returns>
    private Expression BuildFactorProduct(List<Expression> factors)
    {
        bool inverse = false;
        foreach (Expression factor in factors) inverse |= factor is BinaryExpression { NodeType: ExpressionType.Divide };
        Expression product = BuildCanonicalProduct(factors, false);
        if (!inverse || t_multiplicativeFlattenDisabled) return product;
        if (!IsCompositeMultiplicativeFactor(product) || WalkMultiplicativeTree(product, 1, null, null, MultiplicativeChainMaxLeaves, prepared: true, out _) == MultiplicativeWalk.Refused) return product;
        if (ExpressionResourceBudget.UserCodeReachable) return product;

        var form = new MultiplicativeNormalForm();
        if (!AccumulateMultiplicativeFactor(product, 1, form, prepared: true) || !MergeAtomicFactors(form)) return product;
        return BuildMultiplicativeNormalForm(form) ?? product;
    }

    /// <summary>
    /// Whether <paramref name="factor"/> is a multiplicity of a parameter for the global factoring (R5 of the review of #740): the
    /// parameter itself (multiplicity <c>1</c>) or an integer power of it (<see cref="TryGetIndexedPower"/>), while
    /// <see cref="PowerFactoringDisabled"/> is off; with the switch every factor stays atomic, as before.
    /// </summary>
    /// <param name="factor">A factor of a monomial.</param>
    /// <param name="parameter">Receives its base.</param>
    /// <param name="exponent">Receives its multiplicity.</param>
    /// <returns><see langword="true"/> for such a factor.</returns>
    private static bool IsMultiplicityBase(Expression factor, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ParameterExpression? parameter, out long exponent)
    {
        if (!t_powerFactoringDisabled && factor is ParameterExpression plain && ReferenceEquals(plain.Type, typeof(double)) && !ExpressionResourceBudget.UserCodeReachable)
        {
            parameter = plain;
            exponent = 1;
            return true;
        }

        return TryGetIndexedPower(factor, out parameter, out exponent);
    }

    /// <summary>
    /// Whether the monomial <paramref name="term"/> holds an integer power of a parameter the factoring indexes under its base
    /// (<see cref="TryGetIndexedPower"/>): the power itself, or a factor of an ordinary product, its right spine walked up to
    /// <see cref="EqualBaseMergeMaxFactors"/> factors (a canonical product is right-associated).
    /// </summary>
    /// <param name="term">A prepared monomial.</param>
    /// <returns><see langword="true"/> when it holds such a power.</returns>
    private static bool HoldsIndexedPower(Expression term)
    {
        Expression current = term;
        for (int factors = 0; factors < EqualBaseMergeMaxFactors; factors++)
        {
            if (current is BinaryExpression { NodeType: ExpressionType.Multiply } product && IsOrdinaryBinaryArithmetic(product))
            {
                if (TryGetIndexedPower(product.Left, out _, out _)) return true;
                current = product.Right;
                continue;
            }

            return TryGetIndexedPower(current, out _, out _);
        }

        return false;
    }

    /// <summary>
    /// Whether the monomial <paramref name="term"/> holds a quotient the factoring expands (R7, <see cref="IsExpandableQuotient"/>): the term
    /// itself, or a factor of its ordinary product, the right spine walked up to <see cref="EqualBaseMergeMaxFactors"/> factors.
    /// </summary>
    /// <param name="term">A prepared monomial.</param>
    /// <returns><see langword="true"/> when it holds such a quotient.</returns>
    private static bool HoldsExpandableQuotient(Expression term)
    {
        if (t_multiplicativeFlattenDisabled || t_quotientFactoringDisabled) return false;
        Expression current = term;
        for (int factors = 0; factors < EqualBaseMergeMaxFactors; factors++)
        {
            if (current is BinaryExpression { NodeType: ExpressionType.Multiply } product && IsOrdinaryBinaryArithmetic(product))
            {
                if (IsCompositeQuotient(product.Left)) return true;
                current = product.Right;
                continue;
            }

            return IsCompositeQuotient(current);
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="factor"/> is an expandable quotient with a composite operand (a product or a power): the quotients that
    /// start a factoring, as the factorable family admits them (<c>IsFactorableQuotient</c>); a quotient of two parameters belongs to the
    /// linear and grouped quotient families (§15, §16) and is only expanded inside a factoring already started.
    /// </summary>
    /// <param name="factor">A factor.</param>
    /// <returns><see langword="true"/> for such a quotient.</returns>
    private static bool IsCompositeQuotient(Expression factor)
        => IsExpandableQuotient(factor) && factor is BinaryExpression { Left: BinaryExpression } or BinaryExpression { Right: BinaryExpression };

    /// <summary>The factor <c>parameter ** exponent</c> of a normal form: the parameter itself for <c>1</c>.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <param name="exponent">A positive exponent.</param>
    /// <returns>The factor.</returns>
    /// <exception cref="InvalidOperationException">
    /// The exponent is not in <c>[1, 2^53]</c>: its conversion to <see cref="double"/> could round it (R13, never reached by the callers,
    /// which bound every exponent they rebuild by <see cref="MultiplicativeMaxExponent"/>).
    /// </exception>
    private static Expression PowerOfParameter(ParameterExpression parameter, long exponent)
    {
        if (exponent < 1 || exponent > MultiplicativeMaxExponent) throw new InvalidOperationException($"The exponent {exponent} of a rebuilt power is outside [1, 2^53].");
        return exponent == 1 ? parameter : Expression.Power(parameter, Expression.Constant((double)exponent));
    }

    /// <summary>
    /// Normalizes a whole multiplicative chain admitted by <see cref="MultiplicativeFlattenAdmission"/>: its terms, extracted by the
    /// Flatten engine with their orientation (<see cref="ExpressionType.Multiply"/> for a direct factor, <see cref="ExpressionType.Divide"/>
    /// for an inverted one, the double inversions resolved by the engine), are analyzed into one exponent per parameter, a sign and two
    /// constant coefficients (<see cref="MultiplicativeNormalForm"/>), then rebuilt once (<see cref="BuildMultiplicativeNormalForm"/>).
    /// </summary>
    /// <param name="source">The raw root of the chain: an ordinary <see cref="double"/> <c>Multiply</c> or <c>Divide</c> node.</param>
    /// <param name="terms">The raw oriented terms of the chain, in source order.</param>
    /// <returns>The normalized chain, or <see langword="null"/> when a constant folds out of the finite non-zero range (the chain is then
    /// simplified level by level, as a declined chain: its sub-chains are not extracted again).</returns>
    /// <remarks>
    /// <para>
    /// <b>No preparation.</b> Every leaf of an admitted chain is a parameter or a finite non-zero <see cref="double"/> constant, which
    /// the transformation would return unchanged, and every inner node an ordinary operator the analysis reads itself: nothing is
    /// prepared, so no intermediate product, quotient or distributed power is ever built and transformed again (§37.4). A term that is
    /// a power of a product (<c>(a * b) ** 3</c>) or a negation is analyzed in place, its exponent propagated to the factors of its
    /// base; the chain of such a base is extracted by the same engine (<see cref="ExpressionTransformer.TryExtractFlattenedChain"/>),
    /// so its inversions are those of the declaration as well.
    /// </para>
    /// <para>
    /// <b>Evaluations and user code.</b> The leaves are parameters and boxed <see cref="double"/> constants: their evaluation is inert,
    /// so merging two occurrences of a parameter or dropping a cancelled one is allowed under every <see cref="Options"/>, and no user
    /// code (no <see cref="object.Equals(object?)"/>, no conversion, no member of an extension node) runs: parameters are grouped by
    /// reference (never by name), constants by their boxed value.
    /// </para>
    /// <para>
    /// <b>Derived simplifiers.</b> The rule is <see langword="private"/>: the plan of a derived simplifier holds no multiplicative
    /// group, so its products and quotients keep the level by level treatment, with its own rules.
    /// </para>
    /// </remarks>
    [Flatten(ExpressionType.Multiply, ExpressionType.Divide)]
    private Expression? FlattenMultiplicativeChain(Expression source, FlattenedTerm[] terms)
    {
        var form = new MultiplicativeNormalForm();
        foreach (FlattenedTerm term in terms)
        {
            if (!AccumulateMultiplicativeFactor(term.Operand, term.Operation == ExpressionType.Divide ? -1 : 1, form, prepared: false)) return DeclineMultiplicativeChain();
        }

        // Invariant of this rule (mission FLATTEN-SUBCACHE-FINAL, M23): the analysis reads the raw chain, so an atomic factor enters the
        // form only once prepared (a raw atomic factor is prepared then added, a prepared subtree only follows a preparation): an atomic
        // factor implies PreparedAtomics > 0. A partial merge (two equal atomic factors left apart: an exponent beyond the bound, user code
        // reachable) needs two atomic factors, so it always follows a preparation, and the analysis is then used as it is (R10): the
        // unmerged pair stays apart, as the levels would leave it. The former refusal of a partial merge before any preparation could not
        // be reached and was removed.
        MergeAndPairAtomicFactors(source, form);
        System.Diagnostics.Debug.Assert(form.Atomics.Count == 0 || form.PreparedAtomics > 0, "an atomic factor is prepared before it enters the form");

        // Mission FLATTEN-POWER (L-16b): the factors of one base are merged before the special-constant checks, so a merge that folds to a
        // zero, an infinity or a NaN (0.5 ** x * 0.5 ** (2000 - x) gives 0) is finished as the binary rule's merge was, by
        // FinishSpecialProduct below (the binary rules and the NaN policy deciding). This is the only merge of the chain (R2 of the review
        // of #742): the reconstruction below consumes the merged form, it never classifies the factors again.
        MergeEqualBasePowers(form, allowsSpecialConstants: true, source);

        // One fallback for every late refusal (R11, R14): a special constant among the atomic factors (x * (0 + 0)), a coefficient that
        // vanished or became NaN (1E-300 * 1E-300), or a quotient of the coefficients that vanishes or becomes NaN once every factor
        // cancelled ((1E-300 * (a + b)) / (1E+300 * (a + b))). Before any preparation the chain is declined, the levels treating its raw
        // operands as before; once an atomic factor is prepared, the product is finished from its prepared parts (FinishSpecialProduct:
        // the binary rules and the NaN policy decide), never declined into a second preparation.
        Expression? built = form.HoldsSpecialConstant || HasSpecialCoefficient(form) ? null : RebuildMergedForm(form);
        if (built is not null) return built;
        return form.PreparedAtomics > 0 ? FinishSpecialProduct(form) : DeclineMultiplicativeChain();
    }

    /// <summary>
    /// Rebuilds a form whose factors of one base <see cref="MergeEqualBasePowers"/> already merged (the raw chain of
    /// <see cref="FlattenMultiplicativeChain"/>): the reconstruction only (<see cref="RebuildMultiplicativeNormalForm"/>), R2 of the review
    /// of #742. Under <see cref="MultiplicativeRawPowersDisabled"/> the engine before L-16b is kept as it was, its merge of mission
    /// FLATTEN-SUBCACHE (<see cref="MergeParameterPowers"/>) running in the reconstruction (<see cref="BuildMultiplicativeNormalForm"/>).
    /// </summary>
    /// <param name="form">The merged form.</param>
    /// <returns>The rebuilt chain, or <see langword="null"/> when a coefficient is zero or <c>NaN</c>.</returns>
    private Expression? RebuildMergedForm(MultiplicativeNormalForm form)
        => t_multiplicativeRawPowersDisabled ? BuildMultiplicativeNormalForm(form) : RebuildMultiplicativeNormalForm(form);

    /// <summary>Whether the coefficient of <paramref name="form"/> vanished or became <c>NaN</c> (an underflow, <c>0 * ∞</c>).</summary>
    /// <param name="form">The analyzed chain.</param>
    /// <returns><see langword="true"/> for such a coefficient, which <see cref="BuildMultiplicativeNormalForm"/> declines.</returns>
    private static bool HasSpecialCoefficient(MultiplicativeNormalForm form)
        => double.IsNaN(form.DirectCoefficient) || form.DirectCoefficient == 0 || double.IsNaN(form.InverseCoefficient) || form.InverseCoefficient == 0;

    /// <summary>
    /// R11 (mission FLATTEN-SUBCACHE): finishes a product whose analysis holds a special constant (a vanished or <c>NaN</c> coefficient, an
    /// atomic factor prepared into a zero, an infinity or a <c>NaN</c>) once an atomic factor was prepared: the special constants and the
    /// coefficient are folded into one constant <c>c</c> (IEEE arithmetic, as the constant folds of the levels), the rest of the chain is
    /// rebuilt from its prepared parts with the coefficient <c>1</c>, and the binary rules run on <c>c * rest</c> without preparing its
    /// operands again (<see cref="ExpressionTransformer.TransformCoreWithPreparedNode"/>): their identities and the <c>NaN</c> policy decide
    /// (<c>0 * x</c> gives <c>0</c> for an inert <c>x</c>).
    /// </summary>
    /// <param name="form">The analyzed chain; its coefficient and special atomic factors are consumed.</param>
    /// <returns>The finished product.</returns>
    private Expression FinishSpecialProduct(MultiplicativeNormalForm form)
    {
        double value = form.DirectCoefficient / form.InverseCoefficient;
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        for (int i = atomics.Count - 1; i >= 0; i--)
        {
            if (atomics[i].Factor is not ConstantExpression { Value: double constant }) continue;
            value *= double.Pow(constant, atomics[i].Up);
            value /= double.Pow(constant, atomics[i].Down);
            atomics.RemoveAt(i);
        }

        form.DirectCoefficient = 1;
        form.InverseCoefficient = 1;

        // The factors were merged by the caller (FlattenMultiplicativeChain): the rest is rebuilt, not merged again (R2 of the review of
        // #742). With the coefficient 1 the reconstruction never declines.
        Expression rest = RebuildMergedForm(form)!;
        var product = Expression.Multiply(Expression.Constant(value), rest);
        return TransformCoreWithPreparedNode(product, product);
    }

    /// <summary>
    /// The boundary finishing of a refused multiplicative chain (§37.11): when the level by level result of the chain is an admissible
    /// tree with global work, which the raw admission could not see (<c>(y - 0) / y</c> is refused for its difference, its levels give
    /// <c>y / y</c>; <c>(z * (2 + 1)) / (z * (2 + 1))</c> gives <c>(3 * z) / (3 * z)</c>), it is normalized at once, as the next
    /// call's admission normalized it.
    /// </summary>
    /// <param name="root">The raw root of the refused chain (any node: only a multiplicative root is finished).</param>
    /// <param name="result">Its level by level result.</param>
    /// <returns>The normalized result, or <paramref name="result"/>.</returns>
    /// <remarks>
    /// The result is the end of the levels: its leaves are prepared, so nothing is prepared again; the walk is the admission's own
    /// (<see cref="WalkMultiplicativeTree"/>, no refusal recorded: the result is not a node of the source), the normalization the rule's.
    /// Only at the boundary of the chain (<see cref="ExpressionTransformer.FinishRefusedChain"/>), never on an inner node, whose result
    /// an enclosing level collects again.
    /// </remarks>
    private Expression FinishRefusedMultiplicativeChain(Expression root, Expression result)
    {
        if (t_multiplicativeFlattenDisabled || root is not BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide }) return result;

        // A unit left at the root by the levels ((∞ * x) / 1, the dividend of DivisionOfDivision when a special constant keeps the
        // chain refused): t / 1 and t * 1 are exactly t in IEEE arithmetic (a NaN, an infinity and a signed zero included), and the
        // next call's DivideWithZeroOrOne dropped the unit. Only the constant is dropped; t keeps its single evaluation and its place.
        while (result is BinaryExpression unit && ReferenceEquals(unit.Type, typeof(double)) && IsOrdinaryBinaryArithmetic(unit)
            && (unit.NodeType == ExpressionType.Divide && unit.Right is ConstantExpression { Value: 1.0 }
                || unit.NodeType == ExpressionType.Multiply && (unit.Right is ConstantExpression { Value: 1.0 } ^ unit.Left is ConstantExpression { Value: 1.0 }))
            // As the audited identities of R4: an operand that may run code of its own keeps its unit under the default (F(x) * 1, §8.3).
            && (ExpressionEffectAnalysis.ChildEffects(unit) & (ExpressionEffects.Observable | ExpressionEffects.Allocates)) == 0)
        {
            result = unit.Right is ConstantExpression { Value: 1.0 } ? unit.Left : unit.Right;
        }

        if (!IsCompositeMultiplicativeFactor(result) || WalkMultiplicativeTree(result, 1, null, null, MultiplicativeChainMaxLeaves, prepared: true, out _) == MultiplicativeWalk.Refused) return result;
        if (ExpressionResourceBudget.UserCodeReachable) return result;

        var form = new MultiplicativeNormalForm();
        if (!AccumulateMultiplicativeFactor(result, 1, form, prepared: true) || !MergeAndPairAtomicFactors(root, form)) return result;
        return BuildMultiplicativeNormalForm(form, root) ?? result;
    }

    /// <summary>
    /// Merges the atomic factors of <paramref name="form"/> that are equal (R6 of the review of #740): two atomic factors are merged only
    /// when the comparison of the binary rule (<see cref="MultiplicationBasesEqual"/>, <see cref="ExpressionComparer.RuleCandidatesEqual"/>)
    /// proves them equal; their exponents then add, by orientation, as the exponents of a parameter do.
    /// </summary>
    /// <param name="form">The analyzed chain.</param>
    /// <returns>
    /// <see langword="false"/> when two candidates could not be compared (user code reachable in the operation, the decision of PR #732)
    /// or their merged exponent would exceed <see cref="MultiplicativeMaxExponent"/>: they stay side by side, and a caller that can still
    /// keep the levels' result does so.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Preselection (R8 of mission FLATTEN-SUBCACHE).</b> The candidates are found without comparing every pair: the atomic factors are
    /// sorted by canonical key (<c>n log n</c> key comparisons) and only the runs of equal keys are examined; within a run, the factors are
    /// partitioned by the set of parameters they hold (<see cref="AtomicParameterSignature"/>), since the canonical keys do not tell two
    /// free parameters apart (<c>Sin(x1)</c> and <c>Sin(x2)</c> share a key). Neither a key nor a signature is a proof: the comparison of
    /// the rule decides, and a collision only costs a comparison. A factor whose signature cannot be read is compared with its whole run.
    /// </para>
    /// <para>
    /// <b>Order.</b> A merged factor joins the first occurrence of its class, and the list is compacted once, in source order: the sort
    /// only finds the candidates, it never orders the reconstruction. Keys, signatures and comparisons consume the structural budget.
    /// </para>
    /// </remarks>
    private bool MergeAtomicFactors(MultiplicativeNormalForm form)
    {
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        int count = atomics.Count;
        if (count < 2) return true;

        FlattenAdmissionStatistics? statistics = t_admissionStatistics;

        // First the signatures (one walk per factor): a factor alone in its signature class has no candidate, so it needs no key. An
        // unknown signature is compatible with every class.
        var signatures = new long[count];
        var classSizes = new Dictionary<long, int>();
        bool unknown = false;
        for (int i = 0; i < count; i++)
        {
            long signature = AtomicParameterSignature(atomics[i].Factor);
            signatures[i] = signature;
            unknown |= signature == UnknownSignature;
            classSizes[signature] = classSizes.TryGetValue(signature, out int size) ? size + 1 : 1;
        }

        // The candidates: every factor when a signature is unknown, otherwise the members of a class of two or more.
        var candidates = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            if (unknown || classSizes[signatures[i]] >= 2) candidates.Add(i);
        }

        if (candidates.Count < 2) return true;
        ParameterExpression[][] scopes = CaptureLexicalScopeSnapshot();
        var keys = new ExpressionCanonicalOrder.KeyNode[count];
        foreach (int i in candidates) keys[i] = GetCanonicalKey(atomics[i].Factor, scopes, record: false);

        // The candidates sorted by key, ties by index (a stable order whatever the sort).
        int[] order = [.. candidates];
        int CompareKeys(int x, int y)
        {
            if (statistics is not null) statistics.AtomicKeyComparisons++;
            int compared = keys[x].CompareTo(keys[y]);
            return compared != 0 ? compared : x.CompareTo(y);
        }

        try
        {
            Array.Sort(order, CompareKeys);
        }
        catch (InvalidOperationException exception) when (exception.InnerException is ExpressionResourceLimitException or InsufficientExecutionStackException)
        {
            // The framework's sort wraps a comparer exception: the resource failure is restored.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
        }

        // Each factor is merged into the first occurrence of its class (-1: it is a representative).
        var mergedInto = new int[count];
        Array.Fill(mergedInto, -1);
        bool complete = true, guardRead = false, merged = false;
        int candidateCount = order.Length;
        for (int runStart = 0; runStart < candidateCount;)
        {
            int runEnd = runStart + 1;
            while (runEnd < candidateCount)
            {
                if (statistics is not null) statistics.AtomicKeyComparisons++;
                if (keys[order[runEnd]].CompareTo(keys[order[runStart]]) != 0) break;
                runEnd++;
            }

            if (runEnd - runStart >= 2)
            {
                // Within the run (indices increasing: the sort broke ties by index), each factor is compared with the earlier
                // representatives of a compatible signature.
                for (int k = runStart + 1; k < runEnd; k++)
                {
                    int j = order[k];
                    for (int r = runStart; r < k; r++)
                    {
                        int i = order[r];
                        if (mergedInto[i] >= 0) continue;
                        if (signatures[i] != signatures[j] && signatures[i] != UnknownSignature && signatures[j] != UnknownSignature) continue;
                        if (!guardRead)
                        {
                            if (ExpressionResourceBudget.UserCodeReachable) return false;
                            guardRead = true;
                        }

                        ExpressionResourceBudget.ConsumeStructuralVisit();
                        if (statistics is not null) statistics.AtomicStructuralComparisons++;
                        if (!MultiplicationBasesEqual(atomics[i].Factor, atomics[j].Factor)) continue;
                        long up = atomics[i].Up + atomics[j].Up, down = atomics[i].Down + atomics[j].Down;
                        if (up > MultiplicativeMaxExponent || down > MultiplicativeMaxExponent)
                        {
                            complete = false;
                            continue;
                        }

                        atomics[i] = (atomics[i].Factor, up, down);
                        mergedInto[j] = i;
                        merged = true;

                        // Mission FLATTEN-POWER (E9): the class is raised when one of its occurrences is.
                        if (form.IsRaised(atomics[j].Factor)) form.MarkRaised(atomics[i].Factor);
                        break;
                    }
                }
            }

            runStart = runEnd;
        }

        if (merged)
        {
            // One compaction, in source order.
            int write = 0;
            for (int read = 0; read < count; read++)
            {
                if (mergedInto[read] < 0) atomics[write++] = atomics[read];
            }

            atomics.RemoveRange(write, count - write);
        }

        return complete;
    }

    /// <summary>The signature of an atomic factor whose parameters could not be read: compatible with every signature.</summary>
    private const long UnknownSignature = long.MinValue;

    /// <summary>The largest number of nodes <see cref="AtomicParameterSignature"/> walks before it gives up.</summary>
    private const int AtomicSignatureMaxNodes = 256;

    /// <summary>
    /// The signature of the set of parameters <paramref name="factor"/> holds, for the preselection of <see cref="MergeAtomicFactors"/>
    /// (R8): an order-independent combination of the distinct parameters met (by reference: the engine groups parameters by identity, never
    /// by name). Two atomic factors the comparison proves equal hold the same parameters, so they have the same signature; the converse is
    /// not assumed. Grouping only: the value is never an order.
    /// </summary>
    /// <param name="factor">A prepared inert atomic factor.</param>
    /// <returns>The signature, or <see cref="UnknownSignature"/> when a node of another kind than the operators, calls, conditionals,
    /// constants and parameters is met, or past <see cref="AtomicSignatureMaxNodes"/> nodes.</returns>
    /// <remarks>Iterative, one structural visit per node; no member of an unknown node is read (type tests first, ETC R4).</remarks>
    private static long AtomicParameterSignature(Expression factor)
    {
        var work = new Stack<Expression>();
        work.Push(factor);
        HashSet<ParameterExpression>? seen = null;
        long signature = 0;
        int nodes = 0;
        while (work.Count > 0)
        {
            if (++nodes > AtomicSignatureMaxNodes) return UnknownSignature;
            ExpressionResourceBudget.ConsumeStructuralVisit();
            switch (work.Pop())
            {
                case ParameterExpression parameter:
                    if ((seen ??= new HashSet<ParameterExpression>(ReferenceEqualityComparer.Instance)).Add(parameter))
                    {
                        // A mixed identity hash, summed: independent of the order of the parameters.
                        ulong mixed = (ulong)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(parameter) * 0x9E3779B97F4A7C15UL;
                        signature += (long)(mixed ^ (mixed >> 29));
                    }

                    break;
                case ConstantExpression:
                    break;
                case BinaryExpression binary:
                    work.Push(binary.Right);
                    work.Push(binary.Left);
                    break;
                case UnaryExpression { Operand: { } operand }:
                    work.Push(operand);
                    break;
                case MethodCallExpression call:
                    for (int i = call.Arguments.Count - 1; i >= 0; i--) work.Push(call.Arguments[i]);
                    if (call.Object is { } instance) work.Push(instance);
                    break;
                case ConditionalExpression conditional:
                    work.Push(conditional.IfFalse);
                    work.Push(conditional.IfTrue);
                    work.Push(conditional.Test);
                    break;
                default:
                    return UnknownSignature;
            }
        }

        return signature == UnknownSignature ? UnknownSignature + 1 : signature;
    }
    /// <summary>Counts a declined multiplicative normalization and returns <see langword="null"/>.</summary>
    /// <returns><see langword="null"/>.</returns>
    private static Expression? DeclineMultiplicativeChain()
    {
        if (t_admissionStatistics is { } statistics) statistics.MultiplicativeDeclined++;
        return null;
    }

    /// <summary>
    /// Distributes an integer power over a product, a quotient, a power or a negation of admissible factors when the power is not
    /// a term of an admitted multiplicative chain (a power at the root, under a sum, an argument): <c>(a * b) ** 2</c> gives
    /// <c>(a ** 2) * (b ** 2)</c>, <c>((a / b) ** 2) ** 3</c> gives <c>(a ** 6) / (b ** 6)</c>, <c>(-a) ** 3</c> gives <c>-(a ** 3)</c>,
    /// with the analysis and the reconstruction of <see cref="FlattenMultiplicativeChain"/>.
    /// </summary>
    /// <param name="e">The power node, its operands prepared.</param>
    /// <param name="left">The prepared base.</param>
    /// <param name="right">The constant exponent.</param>
    /// <returns>The distributed form, or <see langword="null"/> when the rule does not apply.</returns>
    /// <remarks>
    /// Only an integer exponent of at least <c>2</c>: <c>0</c>, <c>1</c> and the negative exponents are rewritten first by
    /// <see cref="PowerByZeroOrOne"/> (a negative one into the reciprocal of the positive power, which this rule then distributes).
    /// A fractional exponent is never distributed: <c>((-2) * (-8)) ** 0.5</c> is <c>4</c>, <c>((-2) ** 0.5) * ((-8) ** 0.5)</c>
    /// is <c>NaN</c> (§37.6). The base must be admissible as a chain is (<see cref="IsAdmissibleMultiplicativeTree"/>), and composite:
    /// a power of a parameter is already a factor of the normal form. It is the only orientation of the identity: no rule rebuilds a
    /// power of a product from a product of powers (§37.8), and <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/>,
    /// which builds <c>(a * b) ** 2</c> from <c>(a * b) * (a * b)</c> in a refused chain, transforms its power, so this rule distributes it.
    /// </remarks>
    [ExpressionSignature(ExpressionType.Power)]
    private Expression? PowerOfMultiplicativeChain(BinaryExpression e, Expression left, ConstantExpression right)
    {
        if (t_multiplicativeFlattenDisabled || !IsOrdinaryBinaryArithmetic(e) || !ReferenceEquals(e.Type, typeof(double))) return null;
        if (!TryGetIntegerExponent(right, out long exponent) || exponent < 2) return null;
        if (!IsCompositeMultiplicativeFactor(left) || !IsAdmissibleMultiplicativeTree(left, exponent)) return null;

        // R2 of the review of #740: an operation that may run user code keeps the historical forms (PR #732).
        if (ExpressionResourceBudget.UserCodeReachable) return null;

        var form = new MultiplicativeNormalForm();
        if (!AccumulateMultiplicativeFactor(left, exponent, form, prepared: true) || !MergeAndPairAtomicFactors(left, form)) return null;
        if (t_admissionStatistics is { } statistics) statistics.MultiplicativeDistributions++;
        return BuildMultiplicativeNormalForm(form, left);
    }

    /// <summary>
    /// The multiplicative part of <see cref="FlattenAdmission"/>: admits the chain rooted at <paramref name="root"/> when it is a chain
    /// of ordinary <see cref="double"/> operators over admissible factors (<see cref="IsAdmissibleMultiplicativeTree"/>).
    /// </summary>
    /// <param name="root">The raw root of a multiplicative chain.</param>
    /// <returns><see cref="ExpressionRuleRejection.None"/> for an admitted chain, otherwise <see cref="ExpressionRuleRejection.ChainNotAdmitted"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>Before any preparation.</b> The decision is made on the raw tree, by type tests and framework properties only (an extension
    /// node is never read), with one structural visit per node; nothing is prepared, compared or evaluated.
    /// </para>
    /// <para>
    /// <b>Known refusals.</b> A refused chain is transformed level by level, and each multiplicative node below its root is offered
    /// in turn as the root of a chain of its own. Every local cause of a refusal (a leaf that is not admissible, an operator that is
    /// not ordinary, a power whose exponent is not an admissible integer) is inherited by every multiplicative node that contains it,
    /// so the walk records, in the operation's table (<see cref="ExpressionResourceBudget.Session.FlattenMultiplicativeRefusals"/>),
    /// the multiplicative nodes of the path from the root to the cause; such a node, offered later, is refused by one lookup instead
    /// of a walk, so the admission of a refused chain stays linear in its size. A chain refused for its size records the nodes of the
    /// path proven to hold more than <see cref="MultiplicativeChainMaxLeaves"/> leaves; a refusal by the magnitude of a propagated
    /// exponent depends on the powers above a node, so it records nothing.
    /// </para>
    /// </remarks>
    private ExpressionRuleRejection MultiplicativeFlattenAdmission(BinaryExpression root)
    {
        if (t_multiplicativeFlattenDisabled || !ReferenceEquals(root.Type, typeof(double))) return ExpressionRuleRejection.ChainNotAdmitted;

        FlattenAdmissionStatistics? statistics = t_admissionStatistics;
        if (statistics is not null) statistics.MultiplicativeAdmissions++;

        // A node inside a refused multiplicative chain (a crossed operand, or a product a level rebuilt) is an inner node of that chain,
        // whose boundary is finished once the levels are done (FinishRefusedMultiplicativeChain). Walking every product the levels
        // rebuild in full would cost the size of the chain per level (quadratic, §37.12): such a node is only admitted up to
        // MultiplicativeInnerChainMaxLeaves leaves, so a small inner chain ((-y) / (-y)) is still normalized at its level.
        ExpressionResourceBudget.Session? session = ExpressionResourceBudget.ActiveSession;

        // L-15 (mission FLATTEN-SUBCACHE): a raw operand the refused root's walk proved admissible keeps the full bound.
        int maxLeaves = RefusedChainState is null || session?.FlattenMultiplicativeAdmissible?.Contains(root) == true
            ? MultiplicativeChainMaxLeaves
            : MultiplicativeInnerChainMaxLeaves;
        if (session?.FlattenMultiplicativeRefusals is { } refusals && refusals.Contains(root))
        {
            // The lookup replaces a walk of at least one node: it is counted as one.
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null) statistics.MultiplicativeKnownRefusals++;
            return ExpressionRuleRejection.ChainNotAdmitted;
        }

        // Mission FLATTEN-MULT-GROUPS: an inert raw call is a leaf when the group's rules are preselected (its pair rules then run on
        // the normal form, AdmitsRawCalls).
        if (WalkMultiplicativeTree(root, 1, session, statistics, maxLeaves, prepared: false, out bool restructures, AdmitsRawCalls(root)) == MultiplicativeWalk.Refused)
        {
            if (statistics is not null) statistics.MultiplicativeRefused++;
            return ExpressionRuleRejection.ChainNotAdmitted;
        }

        // R2 of the review of #740: an operation that may run user code keeps the historical forms (the decision of PR #732, as the
        // corrections of #739 keep it). Read once the tree is known to be admissible and only when the normal form can differ from the
        // historical canonical product (a product of distinct parameters and constants is that product), so an inert operation without
        // such a chain never decides it.
        if (restructures && ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.MultiplicativeRefused++;
            return ExpressionRuleRejection.ChainNotAdmitted;
        }

        if (statistics is not null) statistics.MultiplicativeAccepted++;
        return ExpressionRuleRejection.None;
    }

    /// <summary>The outcome of <see cref="WalkMultiplicativeTree"/>.</summary>
    private enum MultiplicativeWalk
    {
        /// <summary>The tree is admissible.</summary>
        Admitted,

        /// <summary>The tree is not admissible.</summary>
        Refused,
    }

    /// <summary>
    /// Whether the prepared tree <paramref name="tree"/>, raised to <paramref name="exponent"/>, is admissible for the multiplicative
    /// normalization (see <see cref="WalkMultiplicativeTree"/>), without recording any refusal: the test of the power rule on a prepared base.
    /// </summary>
    /// <param name="tree">A prepared factor tree.</param>
    /// <param name="exponent">The exponent the tree is raised to (its magnitude is propagated).</param>
    /// <returns><see langword="true"/> when the tree is admissible.</returns>
    private bool IsAdmissibleMultiplicativeTree(Expression tree, long exponent) => WalkMultiplicativeTree(tree, exponent, null, null, MultiplicativeChainMaxLeaves, prepared: true, out _) != MultiplicativeWalk.Refused;

    /// <summary>
    /// Walks a factor tree and tells whether it is admissible for the multiplicative normalization: every inner node an ordinary
    /// <see cref="double"/> product or quotient the Flatten engine crosses, an ordinary negation, or an ordinary power whose exponent
    /// is an integer constant of magnitude at most <see cref="MultiplicativeMaxExponent"/>; every leaf a <see cref="double"/> parameter,
    /// a finite non-zero <see cref="double"/> constant or an inert atomic factor (<see cref="IsInertAtomicFactor"/>); at most
    /// <paramref name="maxLeaves"/> leaf occurrences; every propagated exponent of magnitude at most <see cref="MultiplicativeMaxExponent"/>.
    /// </summary>
    /// <param name="tree">The root of the tree.</param>
    /// <param name="exponent">The exponent the tree is raised to.</param>
    /// <param name="session">The session whose table receives the known refusals, or <see langword="null"/> to record nothing.</param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    /// <param name="maxLeaves">
    /// The leaf bound of the walk: <see cref="MultiplicativeChainMaxLeaves"/>, or <see cref="MultiplicativeInnerChainMaxLeaves"/> for an
    /// inner node of a refused chain (a size refusal under that reduced bound records nothing).
    /// </param>
    /// <param name="prepared">
    /// Whether the tree is prepared (a boundary result, the base of a power): a power of a fractional or symbolic exponent is then an
    /// atomic factor. In a raw chain such a power is an atomic factor too when <paramref name="admitsRawCalls"/> holds and it is an
    /// ordinary inert power (<see cref="IsAdmissibleRawPower"/>, mission FLATTEN-POWER, L-16b): the analysis prepares it once, and
    /// <see cref="MergeEqualBasePowers"/> makes the merges of <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/>
    /// (<c>a * (a ** 0.5)</c> gives <c>a ** 1.5</c>) whatever the distance of the factors. Otherwise it refuses the chain, whose levels keep
    /// the adjacent merges.
    /// </param>
    /// <param name="restructures">
    /// Receives whether the normal form can differ from the historical canonical product: a parameter occurs twice, or the tree holds a
    /// quotient, a power, a negation or an atomic factor.
    /// </param>
    /// <param name="admitsRawCalls">
    /// Whether an inert raw call is an admissible leaf of a raw tree (mission FLATTEN-MULT-GROUPS, <see cref="AdmitsRawCalls"/>): it is
    /// then prepared once by the analysis and its pair rules run on the normal form. Otherwise a raw call refuses the tree, and its
    /// signature rules run at the levels. The same condition admits a raw fractional or symbolic power (mission FLATTEN-POWER): a
    /// complete preselection proves that no rule of the group is lost when the chain is normalized instead of simplified level by level.
    /// </param>
    /// <returns><see cref="MultiplicativeWalk.Admitted"/> when the tree is admissible, otherwise <see cref="MultiplicativeWalk.Refused"/>.</returns>
    /// <remarks>
    /// <para>
    /// Iterative, one structural visit per node examined, every occurrence of a shared node walked (bounded by the leaf limit). The
    /// orientation of a factor plays no part in its admissibility, so the walk descends both operands of a quotient alike: the
    /// inversions are read only from the engine's extraction, by the analysis.
    /// </para>
    /// <para>
    /// <b>Every admissible chain is normalized (R1 of the review of #740).</b> The first version of the branch kept the levels for a
    /// chain without a repeated parameter or a power to distribute; such a chain is admitted all the same, so its normal form does not
    /// depend on the association of its source (<c>(a / b) * c</c> and <c>(a * c) / b</c> both give <c>(a * c) / b</c>) and a long
    /// product of distinct factors is canonicalized once instead of once per level (a left comb of 258 distinct parameters: 66 s on the
    /// levels).
    /// </para>
    /// </remarks>
    private MultiplicativeWalk WalkMultiplicativeTree(Expression tree, long exponent, ExpressionResourceBudget.Session? session, FlattenAdmissionStatistics? statistics, int maxLeaves, bool prepared, out bool restructures, bool admitsRawCalls = false)
    {
        // Each node with its propagated exponent and its depth.
        var work = new Stack<(Expression Node, long Exponent, int Depth)>();
        // The composite nodes from the root to the node being examined, with the number of leaves met when each was entered.
        var path = new List<(Expression Node, int LeavesAtEntry)>();
        work.Push((tree, Math.Abs(exponent), 0));
        int leaves = 0;
        restructures = false;
        HashSet<ParameterExpression>? parameters = null;
        int constants = 0;

        // L-15: the multiplicative nodes whose subtree this raw walk completed without a refusal (recorded only if the walk then refuses).
        List<Expression>? completed = null;
        bool recordsCompleted = session is not null && !prepared && maxLeaves == MultiplicativeChainMaxLeaves;
        while (work.Count > 0)
        {
            (Expression node, long nodeExponent, int depth) = work.Pop();
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null) statistics.MultiplicativeWalkVisits++;
            if (path.Count > depth) LeaveMultiplicativeNodes(path, depth, recordsCompleted, ref completed);
            bool leaf = IsAdmissibleMultiplicativeLeaf(node, admitsCalls: prepared || admitsRawCalls);

            switch (node)
            {
                case ParameterExpression or ConstantExpression when leaf:
                    if (node is ParameterExpression parameter && !(parameters ??= new HashSet<ParameterExpression>(ReferenceEqualityComparer.Instance)).Add(parameter)) restructures = true;

                    // R12 (mission FLATTEN-SUBCACHE): two constants are folded into one coefficient, whose rounding depends on the
                    // association (((a * c1) * c2) * c3): a regrouping the user-code guard must see, as a repeated parameter.
                    if (node is ConstantExpression && ++constants >= 2) restructures = true;
                    break;

                case BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } binary when IsCrossedMultiplicativeNode(binary):
                    restructures |= binary.NodeType == ExpressionType.Divide;
                    path.Add((binary, leaves));
                    work.Push((binary.Right, nodeExponent, depth + 1));
                    work.Push((binary.Left, nodeExponent, depth + 1));
                    continue;

                case UnaryExpression unary when IsOrdinaryUnaryNegate(unary) && ReferenceEquals(unary.Type, typeof(double)):
                    restructures = true;
                    path.Add((unary, leaves));
                    work.Push((unary.Operand, nodeExponent, depth + 1));
                    continue;

                case BinaryExpression { NodeType: ExpressionType.Power, Right: ConstantExpression powerExponent } power
                    when IsOrdinaryBinaryArithmetic(power) && ReferenceEquals(power.Type, typeof(double)) && TryGetIntegerExponent(powerExponent, out long k):
                {
                    restructures = true;
                    long magnitude = Math.Abs(k);
                    // A propagated exponent beyond the bound depends on the powers above: nothing is recorded.
                    if (magnitude != 0 && nodeExponent > MultiplicativeMaxExponent / magnitude) return MultiplicativeWalk.Refused;
                    path.Add((power, leaves));
                    work.Push((power.Left, nodeExponent * magnitude, depth + 1));
                    continue;
                }

                case BinaryExpression { NodeType: ExpressionType.Power } atomicPower when prepared && IsInertAtomicFactor(atomicPower):
                    // A prepared power of a fractional or symbolic exponent is an atomic factor.
                    restructures = true;
                    break;

                case BinaryExpression { NodeType: ExpressionType.Power } rawPower when admitsRawCalls && IsAdmissibleRawPower(rawPower):
                    // Mission FLATTEN-POWER (L-16b): a raw ordinary power whose exponent is not an admissible integer (fractional,
                    // symbolic, beyond the bound) is an atomic factor too, prepared once by the analysis; its base is never crossed (a
                    // fractional power of a product is not the product of the powers), and MergeEqualBasePowers makes the merges of the
                    // binary rule the levels made. A restructuring, so an operation that may reach user code keeps the levels.
                    restructures = true;
                    if (statistics is not null) statistics.RawPowerAdmissions++;
                    break;

                default:
                    if (leaf)
                    {
                        restructures = true;
                        break;
                    }

                    // A local cause (a leaf, an operator, an exponent): every multiplicative node of the path contains it, and every
                    // subtree completed before it is a raw operand proved admissible (L-15).
                    RecordMultiplicativeRefusals(path, leaves, bySize: false, session, statistics);
                    RecordCompletedSubtrees(completed, session);
                    return MultiplicativeWalk.Refused;
            }

            if (++leaves > maxLeaves)
            {
                // Only the refusals of the full bound are facts about the node: the reduced bound of an inner node records nothing.
                if (maxLeaves == MultiplicativeChainMaxLeaves) RecordMultiplicativeRefusals(path, leaves, bySize: true, session, statistics);
                return MultiplicativeWalk.Refused;
            }
        }

        return MultiplicativeWalk.Admitted;
    }

    /// <summary>
    /// Whether <paramref name="node"/> is an admissible leaf of <see cref="WalkMultiplicativeTree"/>: a <see cref="double"/> parameter, an
    /// admissible constant or an inert atomic factor; a product, a quotient, a power or a negation is never a leaf here.
    /// </summary>
    /// <param name="node">The node examined.</param>
    /// <param name="admitsCalls">
    /// Whether an inert call is a leaf. A raw call keeps the levels unless the group's pair rules are preselected (mission
    /// FLATTEN-MULT-GROUPS): its own call rules (the Math conversions, the Pow conversions) run when the analysis prepares it, its pair
    /// rules (<c>Sin / Cos</c> gives <c>Tan</c>) on the normal form; the logarithm rules are additive and read the term it rebuilds.
    /// </param>
    /// <returns><see langword="true"/> for an admissible leaf.</returns>
    private static bool IsAdmissibleMultiplicativeLeaf(Expression node, bool admitsCalls) => node switch
    {
        ParameterExpression parameter => ReferenceEquals(parameter.Type, typeof(double)),
        ConstantExpression constant => IsAdmissibleMultiplicativeConstant(constant),
        BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide or ExpressionType.Power } => false,
        UnaryExpression { NodeType: ExpressionType.Negate } => false,
        MethodCallExpression => admitsCalls && IsInertAtomicFactor(node),
        _ => IsInertAtomicFactor(node),
    };

    /// <summary>
    /// Leaves the composite nodes of <paramref name="path"/> from <paramref name="depth"/> on: the walk completed their subtrees without a
    /// refusal, so their products and quotients are remembered when the walk records them (L-15).
    /// </summary>
    /// <param name="path">The composite nodes from the root to the node examined before; cut at <paramref name="depth"/>.</param>
    /// <param name="depth">The depth of the node being examined.</param>
    /// <param name="records">Whether the completed subtrees are recorded.</param>
    /// <param name="completed">The completed subtrees, created on demand.</param>
    private static void LeaveMultiplicativeNodes(List<(Expression Node, int LeavesAtEntry)> path, int depth, bool records, ref List<Expression>? completed)
    {
        for (int i = depth; records && i < path.Count; i++)
        {
            if (path[i].Node is BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide }) (completed ??= []).Add(path[i].Node);
        }

        path.RemoveRange(depth, path.Count - depth);
    }

    /// <summary>Records the subtrees a refused walk proved admissible in the table of <paramref name="session"/> (L-15).</summary>
    /// <param name="completed">The completed subtrees, or <see langword="null"/> when there is none.</param>
    /// <param name="session">The session, or <see langword="null"/> to record nothing.</param>
    private static void RecordCompletedSubtrees(List<Expression>? completed, ExpressionResourceBudget.Session? session)
    {
        if (completed is null || session is null) return;
        ExpressionNodeSet admissible = session.FlattenMultiplicativeAdmissible ??= new ExpressionNodeSet();
        foreach (Expression subtree in completed) admissible.Add(subtree);
    }

    /// <summary>
    /// Records, in the table of <paramref name="session"/>, the multiplicative nodes of <paramref name="path"/> that a refused walk
    /// proved refused (see <see cref="MultiplicativeFlattenAdmission"/>).
    /// </summary>
    /// <param name="path">The composite nodes from the root of the walk to the refusing node, with the leaves met when each was entered.</param>
    /// <param name="leaves">The number of leaves met when the walk refused.</param>
    /// <param name="bySize">Whether the walk refused for its size (only the nodes proven to hold more leaves than the limit are recorded).</param>
    /// <param name="session">The session, or <see langword="null"/> to record nothing.</param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    private void RecordMultiplicativeRefusals(List<(Expression Node, int LeavesAtEntry)> path, int leaves, bool bySize, ExpressionResourceBudget.Session? session, FlattenAdmissionStatistics? statistics)
    {
        if (session is null) return;
        foreach ((Expression node, int leavesAtEntry) in path)
        {
            if (node is not BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide }) continue;
            if (bySize && leaves - leavesAtEntry <= MultiplicativeChainMaxLeaves) continue;
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if ((session.FlattenMultiplicativeRefusals ??= new ExpressionNodeSet()).Add(node) && statistics is not null) statistics.MultiplicativeRecordedRefusals++;
        }
    }

    /// <summary>
    /// Whether <paramref name="binary"/>, a <c>Multiply</c> or <c>Divide</c> node, is crossed by the multiplicative chains: of type
    /// <see cref="double"/>, crossed by the Flatten engine (<see cref="ExpressionTransformer.CanFlattenThrough"/>) and an ordinary
    /// operator (<see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>; a <see cref="double"/> division is a field division).
    /// </summary>
    /// <param name="binary">The node.</param>
    /// <returns><see langword="true"/> when it is crossed.</returns>
    private bool IsCrossedMultiplicativeNode(BinaryExpression binary)
        => ReferenceEquals(binary.Type, typeof(double)) && CanFlattenThrough(binary) && IsOrdinaryBinaryArithmetic(binary);

    /// <summary>
    /// Whether <paramref name="factor"/>, a prepared factor of no other shape of the normal form, may be kept as its atomic factor (B4):
    /// a framework node (an extension node is never read, ETC R4) whose evaluation the effect analysis proves inert, so that moving it
    /// among the other factors, raising it to an integer power or dropping it when its exponent cancels changes no observable evaluation.
    /// </summary>
    /// <param name="factor">The factor.</param>
    /// <returns><see langword="true"/> for an inert atomic factor.</returns>
    private static bool IsInertAtomicFactor(Expression factor)
        => factor is not (ConstantExpression or ParameterExpression)
            && !ExpressionOpacity.IsOpaque(factor)
            && ReferenceEquals(factor.Type, typeof(double))
            && ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(factor));

    /// <summary>
    /// Whether <paramref name="power"/>, a raw power node that is not an admissible integer power of the walk, is an atomic factor of a raw
    /// chain (mission FLATTEN-POWER, L-16b): the treatment is on, the node is an ordinary <see cref="double"/> power (a user-defined or
    /// impersonated operator method is refused, provenance first), its base is not a composite factor tree (a product, a quotient, a
    /// negation or a power) and its whole evaluation, base and exponent included, is inert.
    /// </summary>
    /// <param name="power">The raw power.</param>
    /// <returns><see langword="true"/> for such a power.</returns>
    /// <remarks>
    /// A composite base keeps the chain refused: the normal form crosses the factors of the chain, so a factor equal to the base
    /// (<c>(z / w) * (z / w) ** x</c>, <c>(z * w) * (z * w) ** x</c>, <c>(-z) * (-z) ** x</c>) would be read as its own factors and
    /// sign, and the merge the binary rule makes (<c>(z / w) ** (1 + x)</c>) would be lost; a power of a power is never merged with its
    /// base (E9). Such chains keep the levels and their historical merges.
    /// </remarks>
    private bool IsAdmissibleRawPower(BinaryExpression power)
        => !t_multiplicativeRawPowersDisabled
            && ReferenceEquals(power.Type, typeof(double))
            && IsOrdinaryBinaryArithmetic(power)
            && !IsCompositeMultiplicativeFactor(power.Left)
            && IsInertAtomicFactor(power);

    /// <summary>Whether <paramref name="constant"/> is a finite non-zero boxed <see cref="double"/> of type <see cref="double"/>.</summary>
    /// <param name="constant">A leaf.</param>
    /// <returns><see langword="true"/> for an admissible constant.</returns>
    /// <remarks>A zero, an infinity and a <c>NaN</c> keep the historical identities and folds (<c>x * 0</c>, the <c>NaN</c> policy).</remarks>
    private static bool IsAdmissibleMultiplicativeConstant(ConstantExpression constant)
        => ReferenceEquals(constant.Type, typeof(double)) && constant.Value is double value && double.IsFinite(value) && value != 0;

    /// <summary>
    /// Reads an exponent that is a <see cref="double"/> constant holding an integer of magnitude at most
    /// <see cref="MultiplicativeMaxExponent"/>.
    /// </summary>
    /// <param name="exponent">The exponent node.</param>
    /// <param name="value">The integer exponent.</param>
    /// <returns><see langword="true"/> for such an exponent.</returns>
    private static bool TryGetIntegerExponent(ConstantExpression exponent, out long value)
    {
        value = 0;
        if (!ReferenceEquals(exponent.Type, typeof(double)) || exponent.Value is not double number || !double.IsFinite(number)) return false;
        if (Math.Abs(number) > MultiplicativeMaxExponent || Math.Floor(number) != number) return false;
        value = (long)number;
        return true;
    }

    /// <summary>Whether <paramref name="factor"/> is a composite factor tree: a crossed product or quotient, a negation or a power.</summary>
    /// <param name="factor">A prepared base.</param>
    /// <returns><see langword="true"/> for a composite tree.</returns>
    private bool IsCompositeMultiplicativeFactor(Expression factor) => factor switch
    {
        BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } binary => IsCrossedMultiplicativeNode(binary),
        BinaryExpression { NodeType: ExpressionType.Power } => true,
        UnaryExpression unary => IsOrdinaryUnaryNegate(unary),
        _ => false,
    };

    /// <summary>
    /// The normal form of a multiplicative chain being analyzed: one signed integer exponent per parameter (positive in the
    /// numerator, negative in the denominator, in the order of their first occurrence), the folded constant coefficients of the
    /// direct and of the inverted factors, and the sign. A mutable value of one analysis.
    /// </summary>
    private sealed class MultiplicativeNormalForm
    {
        /// <summary>The parameters, in the order of their first occurrence.</summary>
        public readonly List<ParameterExpression> Bases = [];

        /// <summary>The sum of the exponents of the direct occurrences of each parameter of <see cref="Bases"/> (at least <c>0</c>).</summary>
        public readonly List<long> DirectExponents = [];

        /// <summary>The magnitude of the sum of the exponents of the inverted occurrences of each parameter (at least <c>0</c>).</summary>
        public readonly List<long> InverseExponents = [];

        /// <summary>The position of each parameter in <see cref="Bases"/>, by reference.</summary>
        public readonly Dictionary<ParameterExpression, int> Index = new(ReferenceEqualityComparer.Instance);

        /// <summary>The product of the direct constant factors, raised to their exponents.</summary>
        public double DirectCoefficient = 1;

        /// <summary>The product of the inverted constant factors, raised to their exponents.</summary>
        public double InverseCoefficient = 1;

        /// <summary>Whether the chain is negated (an odd number of negations raised to odd exponents).</summary>
        public bool Negated;

        /// <summary>The number of raw atomic factors the analysis prepared (once one is, the analysis never fails).</summary>
        public int PreparedAtomics;

        /// <summary>
        /// Whether an atomic factor is a constant outside the admitted ones (a raw atomic factor prepared into a zero, an infinity or a
        /// <c>NaN</c>: <c>x * (0 + 0)</c>): its identities and its <c>NaN</c> policy belong to the binary rules.
        /// </summary>
        public bool HoldsSpecialConstant;

        /// <summary>
        /// The atomic factors (B4 and R6 of the review of #740), prepared, with the sums of their direct and inverted exponents; equal
        /// ones are merged by <see cref="MergeAtomicFactors"/>.
        /// </summary>
        public readonly List<(Expression Factor, long Up, long Down)> Atomics = [];

        /// <summary>
        /// The atomic powers that entered the form raised to an integer exponent of magnitude above <c>1</c> (<c>(x ** a) ** 2</c>, a
        /// power of a product holding <c>x ** a</c>), by reference: mission FLATTEN-POWER (E9). <see cref="MergeEqualBasePowers"/> never
        /// merges them with their base, which would turn a power of a power into a power of the base (<c>(x ** a) ** 2</c> is not
        /// <c>x ** (2 * a)</c> for a negative <c>x</c>), an identity no rule applies; two occurrences of <c>x ** a</c> do merge, as the
        /// binary rule merges them. <see langword="null"/> while empty.
        /// </summary>
        public HashSet<Expression>? RaisedPowers;

        /// <summary>Adds an atomic factor raised to <paramref name="exponent"/>.</summary>
        /// <param name="factor">The prepared factor.</param>
        /// <param name="exponent">Its signed exponent.</param>
        public void AddAtomic(Expression factor, long exponent)
        {
            if (exponent == 0) return;
            HoldsSpecialConstant |= factor is ConstantExpression;
            if ((exponent > 1 || exponent < -1) && factor is BinaryExpression { NodeType: ExpressionType.Power }) MarkRaised(factor);
            Atomics.Add(exponent > 0 ? (factor, exponent, 0) : (factor, 0, -exponent));
        }

        /// <summary>
        /// Adds the analysis <paramref name="other"/> (a factor analyzed apart, mission FLATTEN-POWER) to this form: its parameters with
        /// their exponents, its coefficients, its sign, its atomic factors and their marks.
        /// </summary>
        /// <param name="other">A complete analysis.</param>
        public void Absorb(MultiplicativeNormalForm other)
        {
            for (int i = 0; i < other.Bases.Count; i++)
            {
                if (other.DirectExponents[i] > 0) Add(other.Bases[i], other.DirectExponents[i]);
                if (other.InverseExponents[i] > 0) Add(other.Bases[i], -other.InverseExponents[i]);
            }

            DirectCoefficient *= other.DirectCoefficient;
            InverseCoefficient *= other.InverseCoefficient;
            Negated ^= other.Negated;
            PreparedAtomics += other.PreparedAtomics;
            HoldsSpecialConstant |= other.HoldsSpecialConstant;
            foreach ((Expression factor, long up, long down) in other.Atomics)
            {
                if (other.IsRaised(factor)) MarkRaised(factor);
                Atomics.Add((factor, up, down));
            }
        }

        /// <summary>Records <paramref name="factor"/> in <see cref="RaisedPowers"/>.</summary>
        /// <param name="factor">An atomic power.</param>
        public void MarkRaised(Expression factor) => (RaisedPowers ??= new HashSet<Expression>(ReferenceEqualityComparer.Instance)).Add(factor);

        /// <summary>Whether <paramref name="factor"/> is recorded in <see cref="RaisedPowers"/>.</summary>
        /// <param name="factor">An atomic factor.</param>
        /// <returns><see langword="true"/> for a raised atomic power.</returns>
        public bool IsRaised(Expression factor) => RaisedPowers is { } raised && raised.Contains(factor);

        /// <summary>Adds <paramref name="exponent"/> to the exponent of <paramref name="parameter"/>.</summary>
        /// <param name="parameter">The parameter.</param>
        /// <param name="exponent">The signed exponent of the occurrence.</param>
        /// <remarks>
        /// A sum beyond <see cref="MultiplicativeMaxExponent"/> is never rounded: the occurrence becomes a base of its own (the same
        /// parameter twice in the normal form, its exponents each exact), so the analysis never fails once it has prepared anything.
        /// </remarks>
        public void Add(ParameterExpression parameter, long exponent)
        {
            List<long> side = exponent > 0 ? DirectExponents : InverseExponents;
            if (Index.TryGetValue(parameter, out int position) && side[position] + Math.Abs(exponent) <= MultiplicativeMaxExponent)
            {
                side[position] += Math.Abs(exponent);
                return;
            }

            position = Bases.Count;
            Index[parameter] = position;
            Bases.Add(parameter);
            DirectExponents.Add(0);
            InverseExponents.Add(0);
            side[position] = Math.Abs(exponent);
        }
    }

    /// <summary>
    /// Analyzes one factor tree raised to <paramref name="exponent"/> into <paramref name="form"/>: the exponent is propagated to the
    /// operands of a product, inverted for the inverted terms of a quotient (read from the Flatten engine's extraction), multiplied by
    /// the exponent of a power, kept through a negation (which negates the chain when it is odd); a parameter adds it to its exponent,
    /// a constant raised to it is folded into the coefficient of its side, an atomic factor is kept with it.
    /// </summary>
    /// <param name="factor">An admissible factor tree.</param>
    /// <param name="exponent">The signed exponent the tree is raised to.</param>
    /// <param name="form">The normal form being built.</param>
    /// <param name="prepared">
    /// Whether the tree is prepared (a boundary result, the base of a power). In a raw chain an atomic factor is prepared here, once, in
    /// source order, as its level would prepare it (C3); its prepared form is analyzed in turn when it is a parameter, an admissible
    /// constant or an admissible tree (<c>(y - 0) / y</c> gives <c>1</c>), and kept as an atomic factor otherwise; it is never prepared
    /// again.
    /// </param>
    /// <returns><see langword="false"/> when the tree is not admissible after all (never once an atomic factor was prepared).</returns>
    /// <remarks>
    /// Iterative, one structural visit per node; the products are never built. <c>(x ** m) ** n</c> gives <c>x</c> the exponent
    /// <c>m * n</c>, <c>(a * b) ** n</c> gives <c>a</c> and <c>b</c> the exponent <c>n</c>, <c>(a / b) ** n</c> gives <c>b</c> the
    /// exponent <c>-n</c>: the propagation of §37.5. A constant is raised with <see cref="double.Pow(double, double)"/>, as
    /// <see cref="PowerOfConstants"/> folds it, and multiplied in source order, as <see cref="NormalizeProductFactors"/> folds the
    /// coefficients of a product.
    /// </remarks>
    private bool AccumulateMultiplicativeFactor(Expression factor, long exponent, MultiplicativeNormalForm form, bool prepared)
    {
        var work = new Stack<(Expression Node, long Exponent, bool Prepared)>();
        work.Push((factor, exponent, prepared));
        while (work.Count > 0)
        {
            (Expression node, long nodeExponent, bool nodePrepared) = work.Pop();
            ExpressionResourceBudget.ConsumeStructuralVisit();
            switch (node)
            {
                case ParameterExpression parameter when ReferenceEquals(parameter.Type, typeof(double)):
                    if (nodeExponent != 0) form.Add(parameter, nodeExponent);
                    continue;

                case ConstantExpression constant when IsAdmissibleMultiplicativeConstant(constant):
                    FoldConstantFactor(form, constant, nodeExponent);
                    continue;

                case BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } binary when IsCrossedMultiplicativeNode(binary):
                {
                    if (!TryExtractFlattenedChain(binary, out ReadOnlySpan<FlattenedTerm> terms)) return form.PreparedAtomics == 0 ? false : AddAsAtomic(form, node, nodeExponent);
                    PushChainTerms(work, terms, nodeExponent, nodePrepared);
                    continue;
                }

                case UnaryExpression unary when IsOrdinaryUnaryNegate(unary) && ReferenceEquals(unary.Type, typeof(double)):
                    if ((nodeExponent & 1) != 0) form.Negated = !form.Negated;
                    work.Push((unary.Operand, nodeExponent, nodePrepared));
                    continue;

                case BinaryExpression { NodeType: ExpressionType.Power, Right: ConstantExpression powerExponent } power
                    when IsOrdinaryBinaryArithmetic(power) && ReferenceEquals(power.Type, typeof(double)) && TryGetIntegerExponent(powerExponent, out long k):
                {
                    if (k != 0 && Math.Abs(nodeExponent) > MultiplicativeMaxExponent / Math.Abs(k))
                    {
                        if (form.PreparedAtomics == 0) return false;
                        form.AddAtomic(node, nodeExponent);
                        continue;
                    }

                    work.Push((power.Left, nodeExponent * k, nodePrepared));
                    continue;
                }
            }

            if (!nodePrepared && IsInertAtomicFactor(node))
            {
                PrepareRawAtomicFactor(node, nodeExponent, form, work);
                continue;
            }

            if (nodePrepared && (IsInertAtomicFactor(node) || node is ConstantExpression))
            {
                form.AddAtomic(node, nodeExponent);
                continue;
            }

            if (form.PreparedAtomics != 0) return AddAsAtomic(form, node, nodeExponent);
            return false;
        }

        return true;
    }

    /// <summary>Pushes the terms of an extracted chain, in reverse, so they are analyzed in source order (the first occurrences keep it).</summary>
    /// <param name="work">The nodes left to analyze.</param>
    /// <param name="terms">The terms of the chain.</param>
    /// <param name="exponent">The signed exponent of the chain, inverted for its inverted terms.</param>
    /// <param name="prepared">Whether the terms are prepared.</param>
    private static void PushChainTerms(Stack<(Expression Node, long Exponent, bool Prepared)> work, ReadOnlySpan<FlattenedTerm> terms, long exponent, bool prepared)
    {
        for (int i = terms.Length - 1; i >= 0; i--)
        {
            work.Push((terms[i].Operand, terms[i].Operation == ExpressionType.Divide ? -exponent : exponent, prepared));
        }
    }

    /// <summary>Folds an admissible constant raised to <paramref name="exponent"/> into the coefficient of its side.</summary>
    /// <param name="form">The normal form.</param>
    /// <param name="constant">The constant.</param>
    /// <param name="exponent">Its signed exponent; <c>0</c> folds nothing.</param>
    private static void FoldConstantFactor(MultiplicativeNormalForm form, ConstantExpression constant, long exponent)
    {
        if (exponent == 0) return;
        double value = (double)constant.Value!;
        double raised = Math.Abs(exponent) == 1 ? value : double.Pow(value, Math.Abs(exponent));
        if (exponent > 0) form.DirectCoefficient *= raised;
        else form.InverseCoefficient *= raised;
    }

    /// <summary>
    /// C3: prepares a raw atomic factor (an inert raw call included, mission FLATTEN-MULT-GROUPS: the admission accepted it) once, in
    /// source order; its call rules run then. A prepared form that is a parameter, an admissible constant or an admissible tree is
    /// analyzed in turn; any other one (a zero or non-finite constant included) is kept as it is, raised to its exponent.
    /// </summary>
    /// <param name="node">The raw factor.</param>
    /// <param name="exponent">Its signed exponent.</param>
    /// <param name="form">The normal form.</param>
    /// <param name="work">The nodes left to analyze, which receive a prepared form to analyze.</param>
    private void PrepareRawAtomicFactor(Expression node, long exponent, MultiplicativeNormalForm form, Stack<(Expression Node, long Exponent, bool Prepared)> work)
    {
        Expression preparedFactor = PrepareExpression(node);
        form.PreparedAtomics++;
        if (preparedFactor is ParameterExpression || preparedFactor is ConstantExpression preparedConstant && IsAdmissibleMultiplicativeConstant(preparedConstant)
            || IsCompositeMultiplicativeFactor(preparedFactor) && WalkMultiplicativeTree(preparedFactor, exponent, null, null, MultiplicativeChainMaxLeaves, prepared: true, out _) != MultiplicativeWalk.Refused)
        {
            work.Push((preparedFactor, exponent, true));
        }
        else
        {
            form.AddAtomic(preparedFactor, exponent);
        }
    }

    /// <summary>Keeps <paramref name="node"/> as an atomic factor (once a factor is prepared the analysis never fails).</summary>
    /// <param name="form">The normal form.</param>
    /// <param name="node">The node.</param>
    /// <param name="exponent">Its signed exponent.</param>
    /// <returns><see langword="true"/>.</returns>
    private static bool AddAsAtomic(MultiplicativeNormalForm form, Expression node, long exponent)
    {
        form.AddAtomic(node, exponent);
        return true;
    }

    /// <summary>
    /// Merges the factors of one base of a normal form (<see cref="MergeEqualBasePowers"/>, the callers that did not merge them), then
    /// rebuilds it (§37.7, <see cref="RebuildMultiplicativeNormalForm"/>): the product of the coefficient and of the parameters of positive exponent, divided by the
    /// product of the inverted coefficient and of the parameters of negative exponent, each product built by
    /// <see cref="BuildCanonicalProduct"/> (the canonical order of every product of the engine), each parameter raised to the
    /// magnitude of its exponent (<c>x</c> for <c>1</c>, <c>x ** n</c> otherwise), the parameters of exponent <c>0</c> dropped, the
    /// atomic factors likewise, and the sign outside, as <see cref="BuildOrientedNegation"/> places it.
    /// </summary>
    /// <param name="form">The analyzed chain.</param>
    /// <param name="root">The root of the chain whose pair rules a merge result is offered to (<see cref="MergeEqualBasePowers"/>), or
    /// <see langword="null"/> for a list of factors (the merge results then only join the equal atomic factors).</param>
    /// <returns>The rebuilt chain, or <see langword="null"/> when a coefficient is zero or <c>NaN</c> (an underflow of the folded
    /// constants: the chain keeps its historical treatment) or a merge would give a special constant.</returns>
    /// <remarks>
    /// <para>
    /// A constant coefficient <c>1</c> is dropped and <c>-1</c> becomes the sign, on either side; any other coefficient stays on its
    /// side, so <c>x / 3</c> is kept and never becomes <c>0.3333333333333333 * x</c>. A chain without any parameter left folds to the
    /// quotient of its coefficients (IEEE-754, as <see cref="DivisionOfConstants"/> folds it). An infinite coefficient (R3 of the review
    /// of #740: <c>1E+300 * 1E+300</c>) is kept, the value the next call folded the product to: declining it left the chain to the levels,
    /// whose result the next call normalized again (gen#3378, gen#503).
    /// </para>
    /// <para>
    /// The rebuilt chain is a fixed point: its leaves are parameters, admissible constants, integer powers of parameters and atomic
    /// factors, so the next call admits it again and analyzes it into the same normal form; a product of powers is never turned back
    /// into a power of a product (§37.8).
    /// </para>
    /// </remarks>
    private Expression? BuildMultiplicativeNormalForm(MultiplicativeNormalForm form, Expression? root = null)
    {
        // A merge of one base that would fold to a special constant declines the normalization: the factors are then left to the binary
        // rules, which merge them as they always did (FlattenMultiplicativeChain merged them before its special-constant checks).
        return MergeEqualBasePowers(form, allowsSpecialConstants: false, root) ? RebuildMultiplicativeNormalForm(form) : null;
    }

    /// <summary>
    /// The reconstruction of a merged normal form (§37.7, the second half of <see cref="BuildMultiplicativeNormalForm"/>; R2 of the review
    /// of #742): it reads the form and builds the tree, it never classifies, compares nor merges the factors.
    /// </summary>
    /// <param name="form">The analyzed chain, its factors of one base already merged.</param>
    /// <returns>The rebuilt chain, or <see langword="null"/> when a coefficient is zero or <c>NaN</c>.</returns>
    private Expression? RebuildMultiplicativeNormalForm(MultiplicativeNormalForm form)
    {
        double direct = form.DirectCoefficient;
        double inverse = form.InverseCoefficient;
        if (double.IsNaN(direct) || direct == 0 || double.IsNaN(inverse) || inverse == 0) return null;
        bool negated = form.Negated;

        var numerator = new List<Expression>();
        var denominator = new List<Expression>();
        bool cancels = !t_multiplicativeCancellationDisabled;
        for (int i = 0; i < form.Bases.Count; i++)
        {
            (long up, long down) = Net(form.DirectExponents[i], form.InverseExponents[i], cancels);
            if (up > 0) numerator.Add(PowerOfParameter(form.Bases[i], up));
            if (down > 0) denominator.Add(PowerOfParameter(form.Bases[i], down));
        }

        foreach ((Expression atomic, long atomicUp, long atomicDown) in form.Atomics)
        {
            (long up, long down) = Net(atomicUp, atomicDown, cancels);
            if (up > 0) numerator.Add(up == 1 ? atomic : Expression.Power(atomic, Expression.Constant((double)up)));
            if (down > 0) denominator.Add(down == 1 ? atomic : Expression.Power(atomic, Expression.Constant((double)down)));
        }

        if (numerator.Count == 0 && denominator.Count == 0)
        {
            double value = direct / inverse;
            if (double.IsNaN(value) || value == 0) return null;
            return Expression.Constant(negated ? -value : value);
        }

        if (direct == -1)
        {
            direct = 1;
            negated = !negated;
        }

        if (inverse == -1)
        {
            inverse = 1;
            negated = !negated;
        }

        // Mission M3 (P2): a sign of the denominator cancels the sign of the coefficient or of the form; alone, it stays where it is.
        CancelDenominatorSign(ref direct, ref inverse, ref negated, numerator.Count > 0 && denominator.Count > 0);

        // The coefficient of a quotient of symbolic factors stays outside it, c * (n / d), the monomial the additive grouping and
        // factoring read (a coefficient and a factor), never (c * n) / d, where it would hide in the dividend (§37.7).
        bool outerCoefficient = direct != 1 && numerator.Count > 0 && denominator.Count > 0;
        if (direct != 1 && !outerCoefficient) numerator.Insert(0, Expression.Constant(direct));
        if (inverse != 1) denominator.Insert(0, Expression.Constant(inverse));

        Expression dividend = numerator.Count == 0 ? Expression.Constant(1.0) : BuildCanonicalProduct(numerator, record: false);
        Expression result = denominator.Count == 0 ? dividend : Expression.Divide(dividend, BuildCanonicalProduct(denominator, record: false));
        if (outerCoefficient) result = Expression.Multiply(Expression.Constant(direct), result);
        return negated ? BuildOrientedNegation(result) : result;
    }

    /// <summary>
    /// Merges the factors of one base on one side of the normal form into one power (mission FLATTEN-POWER, L-16b; it generalizes the
    /// former <c>MergeParameterPowers</c> of mission FLATTEN-SUBCACHE, gen#1554 and nested#2106): an atomic power <c>b ** e</c> whose
    /// exponent is not an admissible integer (fractional, symbolic, beyond <see cref="MultiplicativeMaxExponent"/>, so never merged by the
    /// analysis) is merged with the other factors of base <c>b</c> on its side, as
    /// <see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/> merged two adjacent ones: <c>a * a ** 0.5</c>
    /// gives <c>a ** 1.5</c>, <c>a ** x * b * a ** y</c> gives <c>b * a ** (x + y)</c>, <c>Sin(z) * Sin(z) ** y</c> gives
    /// <c>Sin(z) ** (1 + y)</c>, <c>(a + b) ** x * (a + b) ** y</c> gives <c>(a + b) ** (x + y)</c>, wherever the factors are in the chain.
    /// </summary>
    /// <param name="form">The analyzed chain.</param>
    /// <remarks>
    /// <para>
    /// <b>The merges of the rule only.</b> A group is the factors of one side (numerator or denominator, after the cancellation of §37.9)
    /// whose bases the rule's comparison proves equal: parameters by identity, other bases with
    /// <see cref="MultiplicationBasesEqual"/>, after a preselection by parameter signature and canonical key (neither is a proof). Its
    /// exponent is the sum of the integer multiplicities (a parameter's exponent, an atomic factor's multiplicity) and of the exponents
    /// of its powers (times their multiplicity, <c>x ** a * x ** a</c> giving <c>x ** (2 * a)</c> as the rule gives it), built and finished
    /// by the rules from prepared operands (<see cref="ExpressionTransformer.TransformCoreWithPreparedOperands"/>, <see cref="SumGroupExponents"/>):
    /// the base is never prepared again, nor are the exponents of two pieces or of a linear sum (a sum of more pieces that are not
    /// linear is one additive chain, simplified once, its prepared pieces visited once more). A factor of the other side is never merged (<c>a ** x / a ** y</c> and <c>a ** x / a</c> keep their
    /// factors apart, as the binary rules keep them: no <c>a ** (x - y)</c>), and a power raised by an integer power around it
    /// (<see cref="MultiplicativeNormalForm.RaisedPowers"/>: <c>(a ** x) ** 2</c>) is never merged with its base, a power of a power the rule
    /// never rewrote.
    /// </para>
    /// <para>
    /// <b>The result.</b> A parameter or an integer power of one (<c>a ** 0.5 * a ** 0.5</c> gives <c>a</c>) is analyzed into its exponent,
    /// an admissible constant into the coefficient of its side, any other result kept as an atomic factor. A merge that gives a zero, an
    /// infinity or a <c>NaN</c> constant (<c>0.5 ** x * 0.5 ** (2000 - x)</c>) enters the form as a special constant when
    /// <paramref name="allowsSpecialConstants"/> holds (the raw chain, before its special-constant checks: the product is then finished as
    /// the binary rule's merge was); otherwise the normalization declines, the binary rules merging the factors. A group whose integer part
    /// exceeds <see cref="MultiplicativeMaxExponent"/> keeps its factors apart (no exponent is rounded, R13).
    /// </para>
    /// <para>
    /// <b>Cost.</b> Nothing runs for a form without such an atomic power (the optimized integer path is unchanged); one walk of the atomic
    /// factors per side; the bases of parameters are grouped by a dictionary; the other bases are compared only within runs of equal
    /// signatures and keys, each comparison charged one structural visit, the user-code guard read before the first one (a parameter group
    /// needs no comparison). Counters: <see cref="FlattenAdmissionStatistics.PowerBaseComparisons"/>, <see cref="FlattenAdmissionStatistics.PowerBaseMerges"/>.
    /// </para>
    /// <para>
    /// <b>One merge per form (R2 of the review of #742).</b> The raw chain merges once, before its special-constant checks, and its
    /// reconstruction consumes the merged form (<see cref="RebuildMultiplicativeNormalForm"/>); the other callers (the boundary finishing,
    /// the distribution of an integer power, the rebuilt products) merge once in <see cref="BuildMultiplicativeNormalForm"/>. A second
    /// classification found nothing the first could merge, and it could merge what the first deliberately left apart: an occurrence of
    /// a base whose integer multiplicity cannot join the group without exceeding <c>2^53</c> (R4).
    /// </para>
    /// <para>
    /// <b>Reintegration (C7 of the review of #742).</b> A merge whose result is not a power of the base (<c>Sin(x) ** a * Sin(x) ** (1 - a)</c>
    /// gives <c>Sin(x)</c>, <c>Sin(x) ** 2</c> enters the form as <c>Sin(x)</c> twice) gives an atomic factor the equal atomic factors and
    /// the pair rules have not met: it is offered to them once, after the merges (<see cref="MergeAndPairAtomicFactors"/> for a chain of
    /// known root, <see cref="MergeAtomicFactors"/> for a list of factors), so <c>... / Cos(x)</c> gives <c>Tan(x)</c> and <c>... / Sin(x)</c>
    /// gives <c>1</c> in the same call, as the binary rules gave them. One round only, bounded by the bounds of the pair rules: a pair result
    /// that shares the base of another power is not merged again (the next call's work).
    /// </para>
    /// </remarks>
    /// <param name="allowsSpecialConstants">Whether a merge may give a special constant.</param>
    /// <param name="root">The root of the chain (its pair rules), or <see langword="null"/> for a list of factors.</param>
    /// <returns><see langword="false"/> when a merge giving a special constant was declined.</returns>
    private bool MergeEqualBasePowers(MultiplicativeNormalForm form, bool allowsSpecialConstants, Expression? root)
    {
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        if (atomics.Count == 0 || !StabilizesRebuiltForms) return true;
        if (t_multiplicativeRawPowersDisabled)
        {
            // The engine before L-16b: the merge of mission FLATTEN-SUBCACHE only.
            if (!allowsSpecialConstants) MergeParameterPowers(form);
            return true;
        }

        bool holdsPower = false;
        for (int i = 0; i < atomics.Count && !holdsPower; i++) holdsPower = IsMergeableAtomicPower(form, atomics[i].Factor, out _);
        if (!holdsPower) return true;

        if (t_admissionStatistics is { } statistics) statistics.PowerMergeClassifications++;
        bool cancels = !t_multiplicativeCancellationDisabled;
        var outcome = new PowerMergeOutcome { AllowsSpecialConstants = allowsSpecialConstants };

        // Mission M2b (A2, L-16c): the occurrences of a composite power base dispersed in the chain join the group of their power.
        List<CompositeBaseOccurrence>? compositeOccurrences = RecognizeCompositePowerBases(form, cancels);
        MergeEqualBasePowersOnSide(form, direct: true, cancels, ref outcome);
        MergeEqualBasePowersOnSide(form, direct: false, cancels, ref outcome);
        RestoreCompositeBaseOccurrences(form, compositeOccurrences);

        // One compaction, in order: the consumed occurrences are dropped.
        if (outcome.Merged) atomics.RemoveAll(atomic => atomic.Up == 0 && atomic.Down == 0 && atomic.Factor is not ConstantExpression);
        if (outcome.Reintegrates)
        {
            if (t_admissionStatistics is { } counters) counters.PowerMergeReintegrations++;
            if (root is not null) MergeAndPairAtomicFactors(root, form);
            else MergeAtomicFactors(form);
        }

        return !outcome.Special;
    }

    /// <summary>
    /// The merge of mission FLATTEN-SUBCACHE (multi-pass gen#1554, nested#2106), kept for <see cref="MultiplicativeRawPowersDisabled"/>
    /// (the engine before L-16b, which <see cref="MergeEqualBasePowers"/> generalizes): an atomic power <c>p ** e</c> of a parameter
    /// <c>p</c> the chain also holds as <c>p ** k</c> in the numerator is merged into <c>p ** (k + e)</c>, the exponent sum and the power
    /// finished by the rules from their prepared operands. Only an atomic power of exponent <c>1</c> in the numerator and a parameter of
    /// the numerator alone are merged.
    /// </summary>
    /// <param name="form">The analyzed chain.</param>
    private void MergeParameterPowers(MultiplicativeNormalForm form)
    {
        if (form.Bases.Count == 0) return;
        for (int i = 0; i < form.Atomics.Count; i++)
        {
            (Expression factor, long up, long down) = form.Atomics[i];
            if (up != 1 || down != 0) continue;
            if (factor is not BinaryExpression { NodeType: ExpressionType.Power, Left: ParameterExpression parameter } power
                || !ReferenceEquals(power.Type, typeof(double)) || !IsOrdinaryBinaryArithmetic(power)) continue;
            if (!form.Index.TryGetValue(parameter, out int slot)) continue;
            long exponent = form.DirectExponents[slot];
            if (exponent <= 0 || form.InverseExponents[slot] != 0) continue;

            BinaryExpression sum = Expression.Add(Expression.Constant((double)exponent), power.Right);
            Expression merged = TransformCoreWithPreparedOperands(sum, sum.Left, power.Right);
            BinaryExpression raised = Expression.Power(parameter, merged);
            form.Atomics[i] = (TransformCoreWithPreparedOperands(raised, parameter, merged), 1, 0);
            form.DirectExponents[slot] = 0;
        }
    }

    /// <summary>The state of one run of <see cref="MergeEqualBasePowers"/>.</summary>
    private struct PowerMergeOutcome
    {
        /// <summary>Whether a merge may give a special constant (before the special-constant checks of the chain).</summary>
        public bool AllowsSpecialConstants;

        /// <summary>Whether a group was merged.</summary>
        public bool Merged;

        /// <summary>Whether a group was left apart because its merge gives a special constant.</summary>
        public bool Special;

        /// <summary>
        /// Whether a merge result entered the form as an atomic factor that is not a power of the group's base (a call, an integer power
        /// analyzed into occurrences): the equal atomic factors and the pair rules have to meet it (C7 of the review of #742).
        /// </summary>
        public bool Reintegrates;
    }

    /// <summary>
    /// Whether <paramref name="factor"/> is an atomic power <see cref="MergeEqualBasePowers"/> merges with its base: an ordinary
    /// <see cref="double"/> power (the analysis keeps only the powers whose exponent is not an admissible integer atomic) that is not raised.
    /// </summary>
    /// <param name="form">The normal form.</param>
    /// <param name="factor">An atomic factor.</param>
    /// <param name="power">Receives the power.</param>
    /// <returns><see langword="true"/> for such a power.</returns>
    private static bool IsMergeableAtomicPower(MultiplicativeNormalForm form, Expression factor, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out BinaryExpression? power)
    {
        power = factor as BinaryExpression;
        if (power is not { NodeType: ExpressionType.Power } || !ReferenceEquals(power.Type, typeof(double)) || !IsOrdinaryBinaryArithmetic(power) || form.IsRaised(factor))
        {
            power = null;
            return false;
        }

        return true;
    }

    /// <summary>One factor of a group of one base: an atomic factor (its index) or a parameter (its slot), with its base and exponent.</summary>
    /// <param name="Atomic">The index of the atomic factor, or <c>-1</c> for a parameter.</param>
    /// <param name="Slot">The slot of the parameter, or <c>-1</c> for an atomic factor.</param>
    /// <param name="Base">The base.</param>
    /// <param name="Exponent">The exponent of an atomic power, or <see langword="null"/> for an integer multiplicity.</param>
    /// <param name="Multiplicity">The multiplicity of the factor on the side.</param>
    internal readonly record struct PowerGroupMember(int Atomic, int Slot, Expression Base, Expression? Exponent, long Multiplicity);

    /// <summary>The merges of <see cref="MergeEqualBasePowers"/> on one side.</summary>
    /// <param name="form">The normal form.</param>
    /// <param name="direct">Whether the side is the numerator.</param>
    /// <param name="cancels">Whether the direct and inverted occurrences cancel (§37.9).</param>
    /// <param name="outcome">The state of the run.</param>
    private void MergeEqualBasePowersOnSide(MultiplicativeNormalForm form, bool direct, bool cancels, ref PowerMergeOutcome outcome)
    {
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        int count = atomics.Count;

        // The factors of the side: the powers of a parameter grouped by the parameter (identity), the others kept for the comparisons.
        Dictionary<ParameterExpression, List<PowerGroupMember>>? parameterGroups = null;
        List<PowerGroupMember>? others = null;
        bool otherPower = false;
        for (int i = 0; i < count; i++)
        {
            (Expression factor, long up, long down) = atomics[i];
            if (factor is ConstantExpression) continue;
            long multiplicity = direct ? Net(up, down, cancels).Up : Net(up, down, cancels).Down;
            if (multiplicity <= 0) continue;
            if (IsMergeableAtomicPower(form, factor, out BinaryExpression? power))
            {
                var member = new PowerGroupMember(i, -1, power.Left, power.Right, multiplicity);
                if (power.Left is ParameterExpression parameter)
                {
                    parameterGroups ??= new Dictionary<ParameterExpression, List<PowerGroupMember>>(ReferenceEqualityComparer.Instance);
                    if (!parameterGroups.TryGetValue(parameter, out List<PowerGroupMember>? group)) parameterGroups[parameter] = group = [];
                    group.Add(member);
                }
                else
                {
                    (others ??= []).Add(member);
                    otherPower = true;
                }
            }
            else
            {
                (others ??= []).Add(new PowerGroupMember(i, -1, factor, null, multiplicity));
            }
        }

        if (parameterGroups is not null)
        {
            foreach ((ParameterExpression parameter, List<PowerGroupMember> group) in parameterGroups)
            {
                // The parameter's own exponent on this side joins its powers.
                if (form.Index.TryGetValue(parameter, out int slot))
                {
                    long exponent = direct ? Net(form.DirectExponents[slot], form.InverseExponents[slot], cancels).Up : Net(form.DirectExponents[slot], form.InverseExponents[slot], cancels).Down;
                    if (exponent > 0) group.Insert(0, new PowerGroupMember(-1, slot, parameter, null, exponent));
                }

                MergePowerGroup(form, group, direct, ref outcome);
            }
        }

        if (!otherPower || others is null) return;
        HashSet<int>? grouped = null;
        if (others.Count >= 2)
        {
            foreach (List<PowerGroupMember> group in GroupEqualBases(others))
            {
                MergePowerGroup(form, group, direct, ref outcome);
                grouped ??= [];
                foreach (PowerGroupMember member in group) grouped.Add(member.Atomic);
            }
        }

        // A power that is its own group, merged occurrences of one node (b ** x * b ** x, two copies or one shared node): b ** (2 * x),
        // as the rule merges the two occurrences.
        foreach (PowerGroupMember member in others)
        {
            if (member.Exponent is null || member.Multiplicity < 2 || grouped is not null && grouped.Contains(member.Atomic)) continue;
            MergePowerGroup(form, [member], direct, ref outcome);
        }
    }

    /// <summary>
    /// The groups of equal bases among <paramref name="members"/> (atomic factors of one side, at least one of them a power): a group holds
    /// at least one power and two members. Preselection by parameter signature then canonical key, as <see cref="MergeAtomicFactors"/>; the
    /// comparison of the rule (<see cref="MultiplicationBasesEqual"/>) decides. Only the members of a signature class holding a power are
    /// compared; two of them that are not powers are compared too (R4 of the review of #742): <see cref="MergeAtomicFactors"/> leaves two
    /// equal factors apart when their multiplicities exceed <c>2^53</c> together (<c>(x + y) ** (2^53) * (x + y)</c>), and both belong to
    /// the group of their base, whose integer part <see cref="MergePowerGroup"/> then bounds (a member left out of its group would be
    /// merged by the next call instead).
    /// </summary>
    /// <param name="members">The members, in the order of the form.</param>
    /// <returns>The groups of two or more members, each in the order of the form.</returns>
    internal List<List<PowerGroupMember>> GroupEqualBases(List<PowerGroupMember> members)
    {
        var groups = new List<List<PowerGroupMember>>();
        int count = members.Count;
        FlattenAdmissionStatistics? statistics = t_admissionStatistics;
        var signatures = new long[count];
        var classes = new Dictionary<long, (int Size, bool Power)>();
        bool unknown = false;
        for (int i = 0; i < count; i++)
        {
            long signature = AtomicParameterSignature(members[i].Base);
            signatures[i] = signature;
            unknown |= signature == UnknownSignature;
            (int size, bool power) = classes.TryGetValue(signature, out var known) ? known : (0, false);
            classes[signature] = (size + 1, power || members[i].Exponent is not null);
        }

        // The candidates: a member of a class of two or more holding a power (every member when a signature is unknown).
        var candidates = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            if (unknown || classes[signatures[i]] is { Size: >= 2, Power: true }) candidates.Add(i);
        }

        if (candidates.Count < 2) return groups;
        ParameterExpression[][] scopes = CaptureLexicalScopeSnapshot();
        var keys = new ExpressionCanonicalOrder.KeyNode[count];
        foreach (int i in candidates) keys[i] = GetCanonicalKey(members[i].Base, scopes, record: false);

        int[] order = [.. candidates];
        int CompareKeys(int x, int y)
        {
            if (statistics is not null) statistics.AtomicKeyComparisons++;
            int compared = keys[x].CompareTo(keys[y]);
            return compared != 0 ? compared : x.CompareTo(y);
        }

        try
        {
            Array.Sort(order, CompareKeys);
        }
        catch (InvalidOperationException exception) when (exception.InnerException is ExpressionResourceLimitException or InsufficientExecutionStackException)
        {
            // The framework's sort wraps a comparer exception: the resource failure is restored.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
        }

        // Each member joins the first representative of its run whose base the rule proves equal (-1: a representative).
        var joined = new int[count];
        Array.Fill(joined, -1);
        bool guardRead = false;
        for (int runStart = 0; runStart < order.Length;)
        {
            int runEnd = runStart + 1;
            while (runEnd < order.Length)
            {
                if (statistics is not null) statistics.AtomicKeyComparisons++;
                if (keys[order[runEnd]].CompareTo(keys[order[runStart]]) != 0) break;
                runEnd++;
            }

            for (int k = runStart + 1; k < runEnd; k++)
            {
                int j = order[k];
                for (int r = runStart; r < k; r++)
                {
                    int i = order[r];
                    if (joined[i] >= 0) continue;
                    if (signatures[i] != signatures[j] && signatures[i] != UnknownSignature && signatures[j] != UnknownSignature) continue;
                    if (!guardRead)
                    {
                        // The decision of PR #732: an operation that may run user code compares nothing.
                        if (ExpressionResourceBudget.UserCodeReachable) return groups;
                        guardRead = true;
                    }

                    ExpressionResourceBudget.ConsumeStructuralVisit();
                    if (statistics is not null) statistics.PowerBaseComparisons++;
                    if (!MultiplicationBasesEqual(members[i].Base, members[j].Base)) continue;
                    joined[j] = i;
                    break;
                }
            }

            runStart = runEnd;
        }

        // The groups, each in the order of the form (the sort only found the candidates).
        var byRepresentative = new Dictionary<int, List<PowerGroupMember>>();
        for (int i = 0; i < count; i++)
        {
            if (joined[i] < 0) continue;
            int representative = joined[i];
            if (!byRepresentative.TryGetValue(representative, out List<PowerGroupMember>? group))
            {
                byRepresentative[representative] = group = [members[representative]];
                groups.Add(group);
            }

            group.Add(members[i]);
        }

        foreach (List<PowerGroupMember> group in groups) group.Sort((x, y) => x.Atomic.CompareTo(y.Atomic));
        return groups;
    }

    /// <summary>
    /// The largest number of nodes <see cref="WalkExponentPieces"/> walks for one group (R1 of the review of #742): four times the
    /// leaves of a chain, so the exponents of the longest admitted chain (one parameter or a short sum per power) are walked whole, and a
    /// shared exponent (a DAG of sums) is never developed beyond it.
    /// </summary>
    internal const int ExponentWalkMaxNodes = 4 * MultiplicativeChainMaxLeaves;

    /// <summary>
    /// The pieces of the exponent of a merged group (<see cref="MergePowerGroup"/>, E11 of mission FLATTEN-POWER): the integer part, then
    /// each power's exponent times its multiplicity (<c>m * e</c> by the binary rule from prepared operands), in the order of the group.
    /// </summary>
    /// <param name="group">The members of the group (at least one power).</param>
    /// <param name="integerPart">The sum of the integer multiplicities, <c>0</c> to <see cref="MultiplicativeMaxExponent"/>.</param>
    /// <returns>The prepared pieces.</returns>
    private List<Expression> BuildGroupExponentPieces(List<PowerGroupMember> group, long integerPart)
    {
        var pieces = new List<Expression>(group.Count + 1);
        if (integerPart > 0) pieces.Add(Expression.Constant((double)integerPart));
        foreach (PowerGroupMember member in group)
        {
            if (member.Exponent is not { } memberExponent) continue;
            if (member.Multiplicity == 1)
            {
                pieces.Add(memberExponent);
                continue;
            }

            BinaryExpression scaled = Expression.Multiply(Expression.Constant((double)member.Multiplicity), memberExponent);
            pieces.Add(TransformCoreWithPreparedOperands(scaled, scaled.Left, memberExponent));
        }

        return pieces;
    }

    /// <summary>
    /// One bounded walk of the additive terms of the pieces of a merged exponent (R1 and R4 of the review of #742), through ordinary
    /// <see cref="double"/> sums, differences and negations (the terms <see cref="CollectAdditiveTerms"/> collects, in the same order and
    /// with the same signs). It decides two things at once.
    /// </summary>
    /// <param name="pieces">The prepared pieces (<see cref="BuildGroupExponentPieces"/>).</param>
    /// <param name="collectsLinear">Whether the linear terms are collected (more than two pieces).</param>
    /// <param name="linearTerms">
    /// Receives the signed terms when the pieces form a linear chain (every term a <see cref="double"/> parameter met once, or a finite
    /// constant), <see langword="null"/> otherwise: the collection stops at the first term that is not linear (another node, a repeated
    /// parameter, a non-finite constant) or at a sum met twice (a shared sub-sum repeats its terms); nothing more is allocated then.
    /// </param>
    /// <returns>
    /// <see langword="false"/> when the group must keep its factors apart: the constant terms the exponent sum may fold together exceed
    /// <see cref="MultiplicativeMaxExponent"/> (R4: <c>x ** (2^53) * x ** (1 + a)</c> would fold <c>2^53 + 1</c> into <c>2^53</c>, a lost
    /// multiplicity), or the walk exceeds <see cref="ExponentWalkMaxNodes"/> nodes.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Exactness (R4, E6).</b> The integer part is itself a constant piece. The additive rules fold the constant terms of a sum in an
    /// order of their own, so the bound is on the sum of their magnitudes, each rounded up (<c>ceil(|c|)</c>): below <c>2^53</c> every
    /// integer constant, and so every integer multiplicity, stays exact whatever the order. A constant beyond <c>2^53</c> (<c>1E+300</c>)
    /// is already outside the exact integers and is not counted: its folds are the binary rule's (gen#1554). The rounding of a fractional
    /// exponent and the evaluation of a symbolic one (<c>2^53 + a</c> at <c>a = 1</c>) are the double arithmetic of the binary rule (S3).
    /// </para>
    /// <para>
    /// <b>Cost (R1).</b> Iterative; one structural visit per node, the sums included; never inside a term that is not a sum (its own
    /// constants are not terms of the exponent); at most <see cref="ExponentWalkMaxNodes"/> nodes, the occurrences of a shared node
    /// counted each time (the logical size). The parameters are recognized by identity. Counters
    /// <see cref="FlattenAdmissionStatistics.ExponentTermVisits"/>, <see cref="FlattenAdmissionStatistics.ExponentLinearTerms"/>.
    /// </para>
    /// </remarks>
    internal static bool WalkExponentPieces(List<Expression> pieces, bool collectsLinear, out List<(Expression Term, bool IsNegative)>? linearTerms)
    {
        FlattenAdmissionStatistics? statistics = t_admissionStatistics;
        linearTerms = collectsLinear ? new List<(Expression Term, bool IsNegative)>(pieces.Count) : null;
        HashSet<ParameterExpression>? parameters = null;
        HashSet<Expression>? sums = null;
        long magnitude = 0;
        int nodes = 0;
        var work = new Stack<(Expression Node, bool IsNegative)>();
        for (int i = pieces.Count - 1; i >= 0; i--) work.Push((pieces[i], false));
        while (work.Count > 0)
        {
            (Expression node, bool negative) = work.Pop();
            if (++nodes > ExponentWalkMaxNodes)
            {
                if (statistics is not null) statistics.ExponentWalkRefusals++;
                linearTerms = null;
                return false;
            }

            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null) statistics.ExponentTermVisits++;
            switch (node)
            {
                case BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } sum when IsOrdinaryBinaryArithmetic(sum):
                    // A sum met twice (a shared sub-sum) repeats its terms: never a linear chain.
                    if (linearTerms is not null && !(sums ??= new HashSet<Expression>(ReferenceEqualityComparer.Instance)).Add(sum)) linearTerms = null;
                    work.Push((sum.Right, sum.NodeType == ExpressionType.Subtract ? !negative : negative));
                    work.Push((sum.Left, negative));
                    continue;

                case UnaryExpression negation when IsOrdinaryUnaryNegate(negation):
                    work.Push((negation.Operand, !negative));
                    continue;

                case ConstantExpression { Value: double value } constant when ReferenceEquals(constant.Type, typeof(double)) && double.IsFinite(value):
                    if (Math.Abs(value) <= MultiplicativeMaxExponent)
                    {
                        magnitude += (long)Math.Ceiling(Math.Abs(value));
                        if (magnitude > MultiplicativeMaxExponent)
                        {
                            if (statistics is not null) statistics.ExponentExactnessRefusals++;
                            linearTerms = null;
                            return false;
                        }
                    }

                    if (linearTerms is not null)
                    {
                        linearTerms.Add((node, negative));
                        if (statistics is not null) statistics.ExponentLinearTerms++;
                    }

                    continue;

                case ParameterExpression parameter when ReferenceEquals(parameter.Type, typeof(double)):
                    if (linearTerms is not null)
                    {
                        if (!(parameters ??= new HashSet<ParameterExpression>(ReferenceEqualityComparer.Instance)).Add(parameter))
                        {
                            linearTerms = null;
                            continue;
                        }

                        linearTerms.Add((node, negative));
                        if (statistics is not null) statistics.ExponentLinearTerms++;
                    }

                    continue;

                default:
                    linearTerms = null;
                    continue;
            }
        }

        return true;
    }

    /// <summary>
    /// The exponent of a merged group (<see cref="MergePowerGroup"/>, E11 of mission FLATTEN-POWER) from its pieces.
    /// </summary>
    /// <param name="pieces">The prepared pieces (<see cref="BuildGroupExponentPieces"/>).</param>
    /// <param name="linearTerms">Their signed terms when they form a linear chain (<see cref="WalkExponentPieces"/>), or <see langword="null"/>.</param>
    /// <returns>The prepared exponent.</returns>
    /// <remarks>
    /// Two pieces are summed by the binary rule, from prepared operands, as <see cref="BuildMergedPower"/> sums them. More pieces that are
    /// all distinct parameters and constants (<c>y1 + y2 + … + yn</c>, the exponents of a long product of powers of one base) form a
    /// linear chain: they are canonicalized once, as <see cref="FlattenAdditiveChain"/> canonicalizes a linear chain (the canonicalizations
    /// of the levels compose into it, §10), instead of one canonicalization of a growing sum per piece, which costs a quadratic number of
    /// visits. Any other set of more than two pieces is one additive chain, simplified once (its pieces, already prepared, are visited
    /// again once), so that its global treatment (factoring) is the next call's.
    /// </remarks>
    private Expression SumGroupExponents(List<Expression> pieces, List<(Expression Term, bool IsNegative)>? linearTerms)
    {
        if (pieces.Count == 1) return pieces[0];
        if (pieces.Count == 2)
        {
            BinaryExpression pair = Expression.Add(pieces[0], pieces[1]);
            return TransformCoreWithPreparedOperands(pair, pieces[0], pieces[1]);
        }

        if (linearTerms is not null)
        {
            if (t_admissionStatistics is { } statistics) statistics.ExponentLinearSums++;
            return CanonicalizeAdditiveTerms(linearTerms, typeof(double), recordMetadata: false, AdditiveFactoring.None);
        }

        // More pieces: the whole sum is one additive chain, simplified once as the next call simplifies the exponent (its admission, its
        // global factoring: (a + b) + (b + c) + (c + d) gives a + (d + 2 * (c + b)), which a sum built piece by piece misses). The
        // pieces are prepared, so their second treatment finds nothing to do; the historical merge (BuildMergedPower) transformed its
        // exponent sum the same way.
        Expression chain = pieces[0];
        for (int i = 1; i < pieces.Count; i++) chain = Expression.Add(chain, pieces[i]);
        return PrepareExpression(chain);
    }

    /// <summary>
    /// Merges one group of factors of one base (<see cref="MergeEqualBasePowers"/>) when it holds a power and two occurrences or more: the
    /// power <c>b ** (k + m1 * e1 + …)</c>, its integer part first (the order of the rule, <c>x ** (1 + a)</c>), finished from prepared
    /// operands; the members are consumed on the side and the result analyzed into the form.
    /// </summary>
    /// <param name="form">The normal form.</param>
    /// <param name="group">The members, the parameter (if any) first, then in the order of the form.</param>
    /// <param name="direct">Whether the side is the numerator.</param>
    /// <param name="outcome">The state of the run.</param>
    /// <returns><see langword="true"/> when the group was merged.</returns>
    /// <remarks>
    /// <b>Exactness (R13 of #740, R4 of the review of #742).</b> Two guards keep every integer multiplicity exact, so a refused group stays
    /// refused in every later call: the integer part is at most <see cref="MultiplicativeMaxExponent"/> (it becomes one
    /// <see cref="double"/> constant: <c>2^53 + 1</c> would be rounded), and the constant terms of the exponent sum stay within it as well
    /// (<see cref="WalkExponentPieces"/>: the sum folds them together). A refused group keeps its factors apart, each exponent exact.
    /// </remarks>
    private bool MergePowerGroup(MultiplicativeNormalForm form, List<PowerGroupMember> group, bool direct, ref PowerMergeOutcome outcome)
    {
        long occurrences = 0;
        long integerPart = 0;
        bool power = false;
        foreach (PowerGroupMember member in group)
        {
            occurrences += Math.Min(member.Multiplicity, 2);
            power |= member.Exponent is not null;
            if (member.Exponent is not null) continue;
            if (member.Multiplicity > MultiplicativeMaxExponent - integerPart) return false;
            integerPart += member.Multiplicity;
        }

        if (!power || occurrences < 2) return false;

        // R4 of the review of #742: the exponent sum may fold the integer part with the constants of the exponents; beyond 2^53 a
        // multiplicity would be rounded away, so the group keeps its factors apart (here and in every later call: the walk reads the
        // same constants in the rebuilt factors).
        List<Expression> pieces = BuildGroupExponentPieces(group, integerPart);
        if (!WalkExponentPieces(pieces, collectsLinear: pieces.Count > 2, out List<(Expression Term, bool IsNegative)>? linearTerms)) return false;
        Expression exponent = SumGroupExponents(pieces, linearTerms);
        Expression basis = group[0].Base;
        BinaryExpression raised = Expression.Power(basis, exponent);
        Expression merged = TransformCoreWithPreparedOperands(raised, basis, exponent);

        // A special constant (a zero, an infinity, a NaN) is created only before the special-constant checks of the chain, where it is
        // finished as the binary rule's merge was; elsewhere the group keeps its factors apart and the normalization declines.
        bool special = merged is ConstantExpression constant && !IsAdmissibleMultiplicativeConstant(constant);
        if (special && !outcome.AllowsSpecialConstants)
        {
            outcome.Special = true;
            return false;
        }

        outcome.Merged = true;

        // The members are consumed on their side.
        int place = -1;
        foreach (PowerGroupMember member in group)
        {
            if (member.Slot >= 0)
            {
                if (direct) form.DirectExponents[member.Slot] -= member.Multiplicity;
                else form.InverseExponents[member.Slot] -= member.Multiplicity;
                continue;
            }

            (Expression factor, long up, long down) = form.Atomics[member.Atomic];
            form.Atomics[member.Atomic] = direct ? (factor, up - member.Multiplicity, down) : (factor, up, down - member.Multiplicity);
            if (place < 0 && member.Exponent is not null) place = member.Atomic;
        }

        if (t_admissionStatistics is { } statistics) statistics.PowerBaseMerges++;
        long sign = direct ? 1 : -1;
        if (special)
        {
            form.AddAtomic(merged, sign);
            return true;
        }

        // A parameter, an admissible constant or an admissible tree (an integer power of a parameter, a quotient the power rules built
        // from a negative exponent: x ** a * x ** (-2 - a) gives 1 / (x ** 2)) is analyzed, in a form of its own first, so the form is
        // only changed by a complete analysis; anything else is an atomic factor, in the place of the group's first power.
        if (merged is ParameterExpression || merged is ConstantExpression
            || IsCompositeMultiplicativeFactor(merged) && WalkMultiplicativeTree(merged, 1, null, null, MultiplicativeChainMaxLeaves, prepared: true, out _) != MultiplicativeWalk.Refused)
        {
            var analyzed = new MultiplicativeNormalForm();
            if (AccumulateMultiplicativeFactor(merged, sign, analyzed, prepared: true) && !analyzed.HoldsSpecialConstant)
            {
                // An analysis that is the merged power alone (x ** 1.5) keeps the place of the group, as below.
                bool alone = analyzed.Bases.Count == 0 && analyzed.Atomics.Count == 1 && !analyzed.Negated
                    && analyzed.DirectCoefficient == 1 && analyzed.InverseCoefficient == 1 && ReferenceEquals(analyzed.Atomics[0].Factor, merged);
                if (!alone)
                {
                    // Atomic factors of the analysis (Sin(z) ** 2 analyzed into Sin(z) twice) are new occurrences: reintegrated (C7).
                    outcome.Reintegrates |= analyzed.Atomics.Count > 0;
                    form.Absorb(analyzed);
                    return true;
                }
            }
        }

        // A result that is not a power of the base (Sin(z) ** a * Sin(z) ** (1 - a) gives Sin(z)) is an atomic factor the equal factors
        // and the pair rules have not met: reintegrated (C7). A merged power needs nothing: every factor of its base was in the group.
        outcome.Reintegrates |= !IsMergeableAtomicPower(form, merged, out _);
        if (place >= 0 && form.Atomics[place] is { Up: 0, Down: 0 })
        {
            form.Atomics[place] = direct ? (merged, 1, 0) : (merged, 0, 1);
        }
        else
        {
            form.AddAtomic(merged, sign);
        }

        return true;
    }

    /// <summary>The exponents of a factor in the numerator and the denominator: their net when the occurrences cancel (§37.9).</summary>
    /// <param name="up">The sum of the direct exponents.</param>
    /// <param name="down">The sum of the inverted exponents.</param>
    /// <param name="cancels">Whether direct and inverted occurrences cancel.</param>
    /// <returns>The exponents to rebuild, each at least <c>0</c>.</returns>
    private static (long Up, long Down) Net(long up, long down, bool cancels)
    {
        if (!cancels) return (up, down);
        long net = up - down;
        return (Math.Max(net, 0), Math.Max(-net, 0));
    }
}