using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The dual sign convention of the additive canonicalization (mission DUAL, <c>docs/expressions/SimplifierFlatten.md</c> §25.9 and
/// §29): the sign of a subtracted product with an admitted direct coefficient is carried by its coefficient,
/// <c>a - (2 * x)</c> giving <c>a + (-2 * x)</c> and <c>a - (-2 * x)</c> giving <c>a + (2 * x)</c>.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="DualSignConventionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_dualSignConventionDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the additive canonicalization keeps the subtracted products with a coefficient as
    /// they are (the dual convention off, the engine of <c>master</c> <c>faad13a2</c>). Audits and tests only, so that the
    /// reference stays measurable; it is not an option of the engine. <see langword="false"/> by default.
    /// </summary>
    internal static bool DualSignConventionDisabled
    {
        get => t_dualSignConventionDisabled;
        set => t_dualSignConventionDisabled = value;
    }

    /// <summary>Backing field of <see cref="NegatedProductAbsorptionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_negatedProductAbsorptionDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the ordinary negation of a lone product with an admitted direct coefficient keeps its
    /// node (the engine of <c>master</c> <c>5556049a</c>, before mission SIGN-C). Audits and tests only, so that the reference stays
    /// measurable; it is not an option of the engine. <see langword="false"/> by default. Switching the dual convention off
    /// (<see cref="DualSignConventionDisabled"/>) switches the absorption off too.
    /// </summary>
    internal static bool NegatedProductAbsorptionDisabled
    {
        get => t_negatedProductAbsorptionDisabled;
        set => t_negatedProductAbsorptionDisabled = value;
    }

    /// <summary>
    /// Absorbs the ordinary negation of a product with an admitted direct coefficient into the coefficient (mission SIGN-C, C2):
    /// <c>-(2 * x)</c> gives <c>-2 * x</c> and <c>-(-2 * x)</c> gives <c>2 * x</c>, the representation the dual convention gives
    /// the same product subtracted in a sum.
    /// </summary>
    /// <param name="operand">The operand of an ordinary <c>Negate</c> node, already prepared or finished.</param>
    /// <param name="absorbed">Receives the product <c>(-c) * t</c>, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the negation is replaced by <paramref name="absorbed"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The dual convention carries the sign of a product with an admitted coefficient in the coefficient whenever an
    /// additive canonicalization collects it (<see cref="NormalizeSubtractedCoefficients"/>), while a lone negation kept its node:
    /// <c>0 - (2 * x)</c> gave <c>-2 * x</c> and <c>-(2 * x)</c> stayed, <c>-(-2 * x)</c> stayed where <c>0 - (-2 * x)</c> gave
    /// <c>2 * x</c>, and a factoring rule wrote <c>-(2 * S)</c> where a canonicalization wrote <c>-2 * S</c> (§29.12). The
    /// absorption makes the representation of the value <c>σ · c · t</c> a function of the value class, wherever the product
    /// comes from: a source negation, a rule (<c>x * -1</c>, <c>(-a) * b</c>), a canonical product whose factors carried a sign
    /// (<see cref="BuildCanonicalProduct"/>), a negated sum reduced to one product, a factoring. C1 (only the negative
    /// coefficients) is a partial normalization in the sense of §25.5 and is not part of the engine.
    /// </para>
    /// <para>
    /// <b>Placement (C2-F).</b> At the three negation sites: the finalization of an ordinary <c>Negate</c> node
    /// (<see cref="FinalizeExpression"/>), <see cref="BuildOrientedNegation"/> and <see cref="BuildNegation"/>, each after the
    /// historical folds (<see cref="TryFoldNegation"/>: double negation, constant) and after the orientation of a negated sum (N) and
    /// of a negated factored product of a mixed sum (F2, <see cref="TryOrientNegatedProduct"/>). F2 keeps its priority: the
    /// representation it chooses for <c>-(2 * (x - y))</c>, <c>2 * ((0 - x) + y)</c>, is the one a sum gives the same product
    /// subtracted (<c>a - 2 * (x - y)</c> gives <c>a + (2 * ((0 - x) + y))</c>), while absorbing first would give
    /// <c>-2 * ((0 - y) + x)</c> and two representatives for one value class (measured, SIGN-C §32.4). The absorption therefore
    /// only normalizes the negations F2 leaves.
    /// </para>
    /// <para>
    /// <b>Idempotence and equivariance.</b> The result is a product with an admitted coefficient, never a negation, so no
    /// absorption applies to it again; <c>ν(-(c t)) = (-c) t</c> and <c>ν(-((-c) t)) = c t</c> is the dual convention
    /// <c>(σ, c, f) → (+, σc, f)</c> on a lone term, a function of the value class closed under negation
    /// (<see cref="IsDualCoefficient"/>), so <c>ν ∘ N ∘ ν = ν ∘ N</c> holds for lone products as for collected ones.
    /// </para>
    /// <para>
    /// <b>Exactness and effects.</b> <c>-(c * t)</c> and <c>(-c) * t</c> are the same ring element on <see cref="short"/>,
    /// <see cref="int"/> and <see cref="long"/> (unchecked) and the same bits on <see cref="float"/> and <see cref="double"/> (the
    /// sign of a product is the exclusive or of the signs, the rounding of the magnitude is symmetric), a <c>NaN</c> product keeping
    /// the sign and payload IEEE-754 leaves unspecified. Neither form can throw. Only the constant is replaced: the factor keeps
    /// its instance, its side and its single evaluation, after the constant as before; the negation and the product by a constant
    /// evaluate nothing else, so the rewrite needs no effect analysis, as the fold of a double negation (S5A-10).
    /// </para>
    /// <para>
    /// <b>Scope.</b> The built-in simplifier only (<see cref="StabilizesRebuiltForms"/>): a derived simplifier keeps the historical
    /// negation, as it keeps the historical additive canonicalization. The recognition is <see cref="TryFindDualCoefficient"/>
    /// (opacity and provenance first, a constant number of reads, no walk, no budget). An operation that can run user code
    /// (<see cref="ExpressionResourceBudget.UserCodeReachable"/>) keeps the negation, as it keeps every mechanism of the dual
    /// convention (review P1.2 of mission DUAL, OCE-I).
    /// </para>
    /// </remarks>
    private bool TryAbsorbNegatedProduct(Expression operand, [NotNullWhen(true)] out Expression? absorbed)
    {
        absorbed = null;
        if (t_dualSignConventionDisabled || t_negatedProductAbsorptionDisabled || !StabilizesRebuiltForms) return false;
        if (!TryNegateDirectCoefficient(operand, out BinaryExpression? negated)) return false;

        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.NegatedProductSuspensions++;
            return false;
        }

        if (statistics is not null) statistics.NegatedProductsAbsorbed++;
        absorbed = negated;
        return true;
    }

    /// <summary>
    /// Applies the dual convention to the inert terms of an additive canonicalization: every subtracted product with an admitted
    /// direct coefficient <c>c</c> becomes the added product of the coefficient <c>-c</c>, <c>(-, c, f)</c> giving
    /// <c>(+, -c, f)</c>. Added terms, and terms without an admitted coefficient, keep their representation.
    /// </summary>
    /// <param name="terms">
    /// The inert signed terms of an additive canonicalization, after the pinned terms were split off, the constants aggregated, the
    /// <c>NaN</c> fold decided, the monomials merged, the common factors factored, the subtracted constants folded and the
    /// factored products oriented (F2); updated in place.
    /// </param>
    /// <remarks>
    /// <para>
    /// <b>The normalization.</b> A physical term is <c>τ = (σ, c, f)</c>, its value <c>σ · c · f</c>. The convention is
    /// <c>ν(-, c, f) = (+, -c, f)</c> for an admitted <c>c</c>, and the identity otherwise. With <c>N(σ, c, f) = (-σ, c, f)</c> the
    /// inversion the collection applies to a subtracted or negated group, <c>ν ∘ ν = ν</c> (an added term is never rewritten)
    /// and <c>ν ∘ N ∘ ν = ν ∘ N</c>: both sides give <c>(+, -σc, f)</c> for an admitted <c>c</c>, because the admission is closed under
    /// negation (<see cref="IsDualCoefficient"/>). The convention is a function of the value class of the term, so the
    /// representation of a term does not depend on how many inversions preceded its collection (§25.5), unlike the partial
    /// normalizations V1b, C1 and C2, which are not part of the engine.
    /// </para>
    /// <para>
    /// <b>Exactness.</b> <c>a - (c * t)</c> and <c>a + ((-c) * t)</c> compute the same value: on the signed integers both are ring
    /// operations modulo 2^n, and on <see cref="float"/> and <see cref="double"/> a subtraction is the addition of the negated operand
    /// while <c>(-c) * t</c> is bit for bit <c>-(c * t)</c> (the sign of a product is the exclusive or of the signs, the rounding of
    /// the magnitude is symmetric), a <c>NaN</c> product keeping the sign and payload IEEE-754 leaves unspecified. Neither form can
    /// throw (unchecked integer operators, IEEE-754 operators), and the type is unchanged.
    /// </para>
    /// <para>
    /// <b>Effects.</b> Only the terms left in <paramref name="terms"/> are rewritten: the pinned terms (calls, observable reads,
    /// operations that may throw, opaque nodes) were split off by <see cref="SplitPinnedTerms{T}"/> and keep their physical form.
    /// The factor of the product keeps its instance and its side, and is evaluated once, after the constant as before.
    /// </para>
    /// <para>
    /// <b>Placement.</b> After the merges, the factorings, the orientation of the factored products (F2) and the merge of opposite
    /// sum factors (F3), whose analyses read signed coefficients whatever their physical form (§20.2), so no orientation chosen by
    /// F2 or F3 is revisited; before <see cref="IsNegatedSum"/>, the keys and the sort, so the keys are computed for the rebuilt
    /// product and no metadata computed for the old one is reused. It is not part of <see cref="BuildAdditiveExpression"/>, which
    /// also rebuilds the pinned terms. The final cancellation of structurally equal occurrences (<see cref="CollectUncancelledTerms"/>)
    /// runs after it: <see cref="MergeIdenticalMonomials"/> does not merge every product (a quotient, a conversion or a sum factor in
    /// a chain proven distinct keeps the historical grouping), so that cancellation groups the products of one factor by the
    /// magnitude of their coefficient and cancels them by their value sign (<see cref="DualGroupingEqualityComparer"/>, review P2.2).
    /// </para>
    /// <para>
    /// <b>User code (review P1.2, mission OCE-I).</b> An operation that can run user code its policy reaches
    /// (<see cref="ExpressionResourceBudget.UserCodeReachable"/>) keeps the historical canonicalization, nested operations of its policy
    /// included: every mechanism of the convention declines in it. In an operation of the public comparer (historical policy) that is
    /// any user code, the equality of a constant included, so the user calls, their order, their arguments and their exceptions are
    /// those of <c>master</c>. In a simplification (algebraic policy, OCE-I) the decisions compare opaque values by reference, so only
    /// the user code that remains counts: the conversion of a numeric-like value, a foreign reflection object, an extension or unknown
    /// node; an opaque constant whose only user code is its equality no longer suspends the convention. The decision is made at the
    /// first term the convention would rewrite or reorder, so an operation without such a term never walks its input.
    /// </para>
    /// <para>
    /// <b>A term left alone.</b> The convention applies whatever the number of terms left: <c>0 - (2 * x)</c> gives <c>-2 * x</c>.
    /// Exempting a single term (to keep the <c>-(2 * x)</c> of <see cref="IsNegatedSum"/>) would make the result depend on the
    /// association: <c>(1 - (2 * d)) - 1</c> collected flat leaves the subtracted <c>2 * d</c> alone, while its inner level, of two
    /// terms, would already have normalized it to <c>-2 * d</c> (measured, §29). The negation of a source product keeps its node
    /// (C2 is not part of the engine), and so does the negation of a sum reduced to one product with a negative coefficient:
    /// <c>-((-2 * x) - (2 * y))</c> keeps <c>-(-2 * (x + y))</c>, the form <c>-(-2 * x)</c> already keeps (C1 is not part of the
    /// engine either).
    /// </para>
    /// <para>
    /// <b>Cost.</b> A few type tests and one constant read per subtracted term: the recognition never walks a factor
    /// (<see cref="TryNegateDirectCoefficient"/>), so no budget is consumed and the cost is linear in the number of terms.
    /// </para>
    /// </remarks>
    private static void NormalizeSubtractedCoefficients(List<(Expression Term, bool IsNegative)> terms)
    {
        if (t_dualSignConventionDisabled) return;

        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        bool admitted = false;
        for (int index = 0; index < terms.Count; index++)
        {
            if (!terms[index].IsNegative) continue;
            if (TryNegateDirectCoefficient(terms[index].Term, out BinaryExpression? negated))
            {
                // Review P1.2: an operation that can run user code keeps the historical canonicalization, decided at the first
                // candidate (so an operation without candidate never walks its input).
                if (!admitted)
                {
                    if (ExpressionResourceBudget.UserCodeReachable)
                    {
                        if (statistics is not null) statistics.DualSuspensions++;
                        return;
                    }

                    admitted = true;
                }

                terms[index] = (negated, false);
                if (statistics is not null) statistics.DualNormalizedTerms++;
            }
            else if (statistics is not null)
            {
                statistics.DualKeptTerms++;
            }
        }
    }

    /// <summary>
    /// Recognizes an ordinary product with an admitted direct constant coefficient and builds the same product with the opposite
    /// coefficient: <c>2 * t</c> gives <c>-2 * t</c>, <c>t * -2</c> gives <c>t * 2</c>.
    /// </summary>
    /// <param name="term">The candidate, already prepared.</param>
    /// <param name="negated">Receives the product <c>(-c) * t</c>, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="negated"/> was built.</returns>
    /// <remarks>
    /// <para>
    /// Recognized: a <see cref="BinaryExpression"/> of node type <see cref="ExpressionType.Multiply"/> (never
    /// <see cref="ExpressionType.MultiplyChecked"/>), neither of whose operands is an opaque node, which is ordinary arithmetic
    /// (<see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>: no custom, impersonated or lifted operator), one of whose two
    /// direct operands (the left one first) is a constant of the type of the product admitted by <see cref="IsDualCoefficient"/>.
    /// A coefficient is never searched for inside a nested product, a quotient, a power or a sum: a product whose coefficient is not
    /// a direct operand keeps its representation, whichever factors it holds.
    /// </para>
    /// <para>
    /// <b>Order of the reads.</b> The node type is a field of the framework node; the opacity of both operands is decided by type
    /// tests before <see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/> reads the type of the left operand (through
    /// <see cref="BinaryExpression.IsLifted"/>) and the provenance of the operator method before anything else of it (S5 A-10, ETC
    /// R4). The other operand is never traversed.
    /// </para>
    /// <para>
    /// <b>Reconstruction.</b> Only the coefficient is replaced; the other operand keeps its instance, its side and its multiplicity
    /// (a shared factor stays shared). <see cref="Expression.Multiply(Expression, Expression)"/> builds the same operator: the
    /// admitted types are primitives whose ordinary product has no method, so the rebuilt node is ordinary unchecked arithmetic of
    /// the same type. The new coefficient is the exact negation of <see cref="TryNegateConstant"/>; no conversion is made and no
    /// user operator runs.
    /// </para>
    /// </remarks>
    private static bool TryNegateDirectCoefficient(Expression term, [NotNullWhen(true)] out BinaryExpression? negated)
    {
        negated = null;
        if (!TryFindDualCoefficient(term, out BinaryExpression? product, out bool onLeft, out ConstantExpression? coefficient)) return false;
        if (!TryNegateConstant(coefficient, out ConstantExpression? opposite)) return false;

        negated = onLeft ? Expression.Multiply(opposite, product.Right) : Expression.Multiply(product.Left, opposite);
        return true;
    }

    /// <summary>
    /// Finds the admitted direct coefficient of an ordinary product (the recognition of <see cref="TryNegateDirectCoefficient"/>,
    /// whose remarks give the conditions and the order of the reads).
    /// </summary>
    /// <param name="term">The candidate, already prepared.</param>
    /// <param name="product">Receives the product.</param>
    /// <param name="onLeft">Receives whether the coefficient is the left operand.</param>
    /// <param name="coefficient">Receives the coefficient.</param>
    /// <returns><see langword="true"/> when <paramref name="term"/> is such a product.</returns>
    private static bool TryFindDualCoefficient(Expression term, [NotNullWhen(true)] out BinaryExpression? product, out bool onLeft, [NotNullWhen(true)] out ConstantExpression? coefficient)
    {
        product = null;
        onLeft = false;
        coefficient = null;
        if (term is not BinaryExpression { NodeType: ExpressionType.Multiply } multiply) return false;

        Expression left = multiply.Left, right = multiply.Right;
        if (ExpressionOpacity.IsOpaque(left) || ExpressionOpacity.IsOpaque(right)) return false;

        onLeft = left is ConstantExpression;
        if ((onLeft ? left : right) is not ConstantExpression constant) return false;
        if (!IsOrdinaryBinaryArithmetic(multiply) || constant.Type != multiply.Type || !IsDualCoefficient(constant)) return false;

        product = multiply;
        coefficient = constant;
        return true;
    }

    /// <summary>
    /// Gives the position of an inert term in the order of an additive canonicalization under the dual convention: an added
    /// product whose admitted direct coefficient is negative is ordered as its magnitude subtracted, <c>-2 * x</c> taking the place
    /// of <c>0 - (2 * x)</c>; any other term keeps its own key and sign.
    /// </summary>
    /// <param name="term">The term, already normalized (<see cref="NormalizeSubtractedCoefficients"/>).</param>
    /// <param name="isNegative">Whether the term is subtracted.</param>
    /// <param name="key">The canonical key of <paramref name="term"/>.</param>
    /// <param name="scopes">The scope snapshot <paramref name="key"/> was built under.</param>
    /// <param name="orderingKey">Receives the key the sort compares.</param>
    /// <returns>Whether the sort places the term among the subtracted ones (the tie-break of equal keys).</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The canonical order compares the coefficient of a product by value, so ordering the normalized product by its
    /// own key would sort <c>-13 * x</c> before <c>-3 * x</c> and both before <c>2 * x</c>: every new term of a subtracted chain
    /// would go to the head of the level, the earlier terms to the tail. A chain refused by Flatten (a term that may reach user
    /// code) is simplified level by level, and the binary rules of each level re-simplify the tail of the previous one; with the
    /// user-code terms in that tail, nothing is cached or memoized and the work grows as 3^n (the P10/P15 limit of the families
    /// <c>o</c> and <c>r</c>). The historical order of <c>a - b - c - …</c> appends each new term to the tail, which this order
    /// keeps.
    /// </para>
    /// <para>
    /// <b>Equivariance.</b> The position is a function of the value class of the term (the magnitude of its coefficient, its
    /// factor and the sign of <c>σ · c</c>), never of its physical placement: <c>(-, 2, x)</c> is normalized to
    /// <c>(+, -2, x)</c> before the order, and <c>(+, -2, x)</c> from the source takes the same position. The order relation of
    /// <see cref="ExpressionCanonicalOrder"/> is not changed; only which key of the term is compared.
    /// </para>
    /// <para>
    /// <b>Cost.</b> The recognition of <see cref="TryFindDualCoefficient"/> and, for a negative coefficient, one constant key and
    /// one binary key node (<see cref="ExpressionCanonicalOrder.TryDeriveWithBinaryOperand"/>): the factor is not keyed again.
    /// </para>
    /// </remarks>
    private static bool GetDualOrderingKey(Expression term, bool isNegative, ExpressionCanonicalOrder.KeyNode key, ParameterExpression[][] scopes, out ExpressionCanonicalOrder.KeyNode orderingKey)
    {
        orderingKey = key;
        if (isNegative || t_dualSignConventionDisabled) return isNegative;
        if (!TryFindDualCoefficient(term, out _, out bool onLeft, out ConstantExpression? coefficient) || !IsNegativeDualCoefficient(coefficient)) return false;
        if (!TryNegateConstant(coefficient, out ConstantExpression? magnitude)) return false;
        if (ExpressionResourceBudget.UserCodeReachable) return false;
        if (!ExpressionCanonicalOrder.TryDeriveWithBinaryOperand(key, onLeft, magnitude, scopes, out ExpressionCanonicalOrder.KeyNode? derived)) return false;

        orderingKey = derived;
        return true;
    }

    /// <summary>
    /// The construction sites of <c>a + (-t)</c> (the two <c>AdditionWithNegate</c> rules) under the dual convention: when
    /// <c>t</c> is a product with an admitted direct coefficient <c>c</c>, the rule builds <c>a + ((-c) * s)</c>, the form the
    /// canonicalization gives the same terms, instead of <c>a - (c * s)</c>, and transforms it.
    /// </summary>
    /// <param name="term">The other operand <c>a</c>, already prepared.</param>
    /// <param name="negated">The operand of the negation, <c>t</c>, already prepared.</param>
    /// <param name="simplifiedTerm">The form of <paramref name="term"/> the comparison simplified, or <see langword="null"/>.</param>
    /// <param name="simplifiedNegated">The form of <paramref name="negated"/> the comparison simplified, or <see langword="null"/>.</param>
    /// <param name="added">Receives the transformed sum, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the rule's result is <paramref name="added"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The canonical sums carry the sign of such a product in its coefficient, while a factoring rule writes a lone
    /// factored product of subtracted residues as the negation <c>-(c * s)</c> (C2 is not part of the engine). A level that adds
    /// that negation to a canonical product with the same coefficient, <c>(-2 * u) + (-(2 * v))</c>, was rewritten as
    /// <c>(-2 * u) - (2 * v)</c>, whose coefficients no binary rule relates (<c>-2</c> and <c>2</c>), then finalized as the canonical
    /// <c>(-2 * u) + (-2 * v)</c>, which <c>AdditionOfEqualsElements</c> factors only at the next call: a refused chain of subtracted
    /// factored products (<c>q - 2*(x1 + z) - 2*(x2 + z) - …</c>, the <c>dualfactored</c> family) needed a second call from five
    /// terms on. Built as <c>(-2 * u) + (-2 * v)</c>, the sum meets that rule in the same transformation, as
    /// <c>(-(2 * u)) + (-(2 * v))</c> met <c>AdditionWithNegate</c> before the convention.
    /// </para>
    /// <para>
    /// <b>Only equal coefficients.</b> The sum is built only when the coefficient of <c>a</c> is <c>-c</c>, so that the sum holds
    /// two equal coefficients; when it is <c>c</c>, the historical difference <c>(c * u) - (c * v)</c> holds them and
    /// <c>SubstractionOfEqualsElements</c> factors it (rebuilt as a sum, <c>(1E+300 * (1 + x)) + (-1E+300 * x)</c> was left
    /// unfactored, measured); any other operand keeps the difference too, so the rules a sum would meet instead of a difference
    /// never change the collection order of terms that tie (free parameters, measured on the anchored chains).
    /// </para>
    /// <para>
    /// <b>Exactness and effects.</b> <c>a + ((-c) * s)</c> is <c>a - (c * s)</c> and <c>a + (-(c * s))</c> (§29.5): the same ring
    /// element, the same bits; <c>a</c>, then <c>c</c>, then <c>s</c> are evaluated once, in the same order; no operator may
    /// throw. The recognition is <see cref="TryFindDualCoefficient"/>, provenance first; a derived simplifier keeps the historical
    /// rule (<see cref="StabilizesRebuiltForms"/>), and so does an operation that can run user code (review P1.2).
    /// </para>
    /// <para>
    /// <b>Prepared operands (review P2.1).</b> The sum is transformed exactly as <c>TransformCore(a + ((-c) * s))</c> would transform
    /// it. When the comparison kept the prepared form of <c>a</c> (<see cref="EqualsKeepingSimplifiedForms"/>: both operands and both
    /// forms inert arithmetic, the exact built-in type, no enclosing lambda), that form is what preparing <c>a</c> again builds, and
    /// nothing can tell them apart, so it is passed as the prepared left operand of
    /// <see cref="ExpressionTransformer.TransformCoreWithPreparedOperands"/>, as the historical difference passes it. The rebuilt
    /// product is not a form the comparison prepared: its preparation may reorder or fold its factors, so it is prepared here, by the
    /// <see cref="PrepareExpression"/> the transformation would call. Before review P2.1 the kept form of <c>a</c> was itself prepared
    /// a second time (<c>TransformCore(simplified + ...)</c>).
    /// </para>
    /// </remarks>
    private bool TryAddOppositeProduct(Expression term, Expression negated, Expression? simplifiedTerm, Expression? simplifiedNegated, [NotNullWhen(true)] out Expression? added)
    {
        added = null;
        if (t_dualSignConventionDisabled || !StabilizesRebuiltForms) return false;

        // Only a pair of products whose coefficients are equal once the sign is moved, -c and -c: the pair the binary factoring of
        // equal coefficients relates in the sum and not in the difference. Any other pair (c and c, which the difference relates)
        // and any other term keep the historical difference, and the order in which its sum is collected.
        Expression other = simplifiedTerm ?? term;
        if (!TryFindDualCoefficient(other, out _, out _, out ConstantExpression? otherCoefficient)) return false;
        if (!TryFindDualCoefficient(simplifiedNegated ?? negated, out BinaryExpression? product, out bool onLeft, out ConstantExpression? coefficient)) return false;
        if (!TryNegateConstant(coefficient, out ConstantExpression? oppositeCoefficient) || !Equals(oppositeCoefficient.Value, otherCoefficient.Value)) return false;
        if (ExpressionResourceBudget.UserCodeReachable) return false;

        BinaryExpression opposite = onLeft ? Expression.Multiply(oppositeCoefficient, product.Right) : Expression.Multiply(product.Left, oppositeCoefficient);

        // Review P2.1: the sum is transformed as TransformCore(term + opposite) would transform it. When the comparison kept the
        // prepared form of term (EqualsKeepingSimplifiedForms: inert arithmetic, exact built-in type, no enclosing lambda), that
        // form is what preparing term again builds, so it is passed as the prepared left operand; the rebuilt product is not a
        // form the comparison prepared, so it is prepared here, by the same PrepareExpression the transformation would call.
        BinaryExpression sum = Expression.Add(term, opposite);
        added = simplifiedTerm is null
            ? TransformCore(sum)
            : TransformCoreWithPreparedOperands(sum, simplifiedTerm, PrepareExpression(opposite));
        return true;
    }

    /// <summary>
    /// Tests only: whether the recognition of the dual convention admits <paramref name="term"/> (<see cref="TryFindDualCoefficient"/>),
    /// whatever the earlier protections of the engine (pinning, opacity refusals) that keep such terms away from it.
    /// </summary>
    /// <param name="term">The candidate product.</param>
    /// <returns><see langword="true"/> when the product has an admitted direct coefficient.</returns>
    internal static bool RecognizesDualCoefficient(Expression term) => TryFindDualCoefficient(term, out _, out _, out _);

    /// <summary>
    /// Determines whether the dual convention carries the sign of <paramref name="term"/> in its coefficient once it is subtracted:
    /// the convention is on and the term is a product with an admitted direct coefficient (<see cref="TryFindDualCoefficient"/>).
    /// </summary>
    /// <param name="term">A collected term, not yet analyzed for its effects (the recognition reads type tests and runtime
    /// reflection objects only).</param>
    /// <returns><see langword="true"/> when a canonicalization would add the term subtracted.</returns>
    /// <remarks>
    /// The decisions taken on the additive signs of collected terms before a canonicalization (the orientation of a negated sum,
    /// <see cref="TryOrientNegatedSum"/>) read it, so they agree with <see cref="IsNegatedSum"/>, which runs after the
    /// normalization: a sum whose terms are all subtracted is a negated sum only when none of them carries an admitted coefficient.
    /// </remarks>
    private static bool CarriesDualSign(Expression term)
        => !t_dualSignConventionDisabled && TryFindDualCoefficient(term, out _, out _, out _) && !ExpressionResourceBudget.UserCodeReachable;

    /// <summary>
    /// The value sign of a collected term (review P2.2 of mission DUAL): under the dual convention a product with an admitted
    /// negative direct coefficient is subtracted in value, <c>+((-2) * f)</c> being <c>-(2 * f)</c>; any other term has its
    /// additive sign.
    /// </summary>
    /// <param name="term">The term.</param>
    /// <param name="isNegative">Its additive sign.</param>
    /// <param name="dualSigns">Whether the group was formed by <see cref="DualGroupingEqualityComparer"/>.</param>
    /// <returns><see langword="true"/> when the term counts as subtracted in the cancellation of its group.</returns>
    private static bool IsEffectivelySubtracted(Expression term, bool isNegative, bool dualSigns)
        => dualSigns && TryFindDualCoefficient(term, out _, out _, out ConstantExpression? coefficient) && IsNegativeDualCoefficient(coefficient)
            ? !isNegative
            : isNegative;

    /// <summary>
    /// The grouping of the final cancellation of an additive canonicalization in which a term carries its sign in its coefficient
    /// (review P2.2 of mission DUAL): a product with an admitted direct coefficient belongs to the group of the products of the
    /// same factor, on the same side, whose coefficient has the same magnitude; any other term to the group
    /// <see cref="AdditiveGroupingEqualityComparer"/> gives it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The convention rewrites a subtracted <c>c * f</c> as the added <c>(-c) * f</c> before the cancellation, which
    /// historically grouped the structurally equal occurrences of a term and cancelled the added ones against the subtracted
    /// ones (<see cref="CollectUncancelledTerms"/>). The identical monomials are merged earlier by
    /// <see cref="MergeIdenticalMonomials"/>, which combines signed coefficients, but not a product whose factor is a quotient, a
    /// conversion or a sum in a chain proven distinct, nor a level whose operand an inner level already normalized:
    /// <c>5w - 2(x/y) + 2(x/y)</c> gave <c>5 * w</c> before the convention and <c>(-2 * (x / y)) + ((2 * (x / y)) + (5 * w))</c>
    /// with it (measured, §29). Grouping by magnitude puts <c>c * f</c> and <c>(-c) * f</c> in one group, whose value signs
    /// (<see cref="IsEffectivelySubtracted"/>) cancel as their physical signs did.
    /// </para>
    /// <para>
    /// <b>Consistency.</b> Two terms of which one only has an admitted direct coefficient are never structurally equal (the
    /// recognition reads the structure and the types only), so the partition is that of the historical comparer on every term
    /// without such a coefficient, and on the others it merges exactly the classes <c>{c * f, (-c) * f}</c>. The hash of such a
    /// product combines its side, its type, the magnitude of its coefficient and the structural hash of its factor, which the
    /// operation's metadata table keeps (mission C3a): the factor is not hashed again at each level.
    /// </para>
    /// </remarks>
    private sealed class DualGroupingEqualityComparer : IEqualityComparer<Expression>
    {
        /// <summary>The comparer of a level canonicalization: computed hashes are stored in the operation's metadata table.</summary>
        public static readonly DualGroupingEqualityComparer Instance = new(AdditiveGroupingEqualityComparer.Instance, record: true);

        /// <summary>The comparer of a canonicalization that stores nothing (a flattened chain, two terms).</summary>
        public static readonly DualGroupingEqualityComparer LookupOnly = new(AdditiveGroupingEqualityComparer.LookupOnly, record: false);

        /// <summary>The historical grouping, for the terms without an admitted direct coefficient.</summary>
        private readonly AdditiveGroupingEqualityComparer _historical;

        /// <summary>Whether computed hashes are stored.</summary>
        private readonly bool _record;

        /// <summary>Initializes a comparer.</summary>
        /// <param name="historical">The historical grouping.</param>
        /// <param name="record">Whether computed hashes are stored.</param>
        private DualGroupingEqualityComparer(AdditiveGroupingEqualityComparer historical, bool record)
        {
            _historical = historical;
            _record = record;
        }

        /// <summary>Determines whether two terms belong to the same group (see the type remarks).</summary>
        /// <param name="x">The first term.</param>
        /// <param name="y">The second term.</param>
        /// <returns><see langword="true"/> when they belong to the same group.</returns>
        public bool Equals(Expression? x, Expression? y)
        {
            if (x is null || y is null) return ReferenceEquals(x, y);
            bool xDual = TryFindDualCoefficient(x, out BinaryExpression? xProduct, out bool xLeft, out ConstantExpression? xCoefficient);
            bool yDual = TryFindDualCoefficient(y, out BinaryExpression? yProduct, out bool yLeft, out ConstantExpression? yCoefficient);
            if (xDual != yDual) return false;
            if (!xDual) return _historical.Equals(x, y);
            if (ReferenceEquals(x, y)) return true;

            return xLeft == yLeft
                && xCoefficient!.Type == yCoefficient!.Type
                && SameMagnitude(xCoefficient.Value!, yCoefficient.Value!)
                && GroupEquals(xLeft ? xProduct!.Right : xProduct!.Left, yLeft ? yProduct!.Right : yProduct!.Left);
        }

        /// <summary>Returns a hash code consistent with <see cref="Equals(Expression?, Expression?)"/>.</summary>
        /// <param name="obj">The term.</param>
        /// <returns>The hash code.</returns>
        public int GetHashCode(Expression obj)
        {
            if (!TryFindDualCoefficient(obj, out BinaryExpression? product, out bool onLeft, out ConstantExpression? coefficient)) return _historical.GetHashCode(obj);
            return HashCode.Combine(0x6475616C, onLeft, coefficient.Type, MagnitudeHash(coefficient.Value!), GroupHash(onLeft ? product.Right : product.Left, _record));
        }

        /// <summary>Determines whether two admitted coefficients of one type have the same magnitude.</summary>
        /// <param name="x">The first value.</param>
        /// <param name="y">The second value.</param>
        /// <returns><see langword="true"/> when <c>x = y</c> or <c>x = -y</c>.</returns>
        private static bool SameMagnitude(object x, object y) => (x, y) switch
        {
            (int a, int b) => a == b || a == -b,
            (long a, long b) => a == b || a == -b,
            (short a, short b) => a == b || a == -b,
            (double a, double b) => a == b || a == -b,
            (float a, float b) => a == b || a == -b,
            _ => false,
        };

        /// <summary>Hashes the magnitude of an admitted coefficient (never a minimal integer, so the absolute value is exact).</summary>
        /// <param name="value">The value.</param>
        /// <returns>The hash code.</returns>
        private static int MagnitudeHash(object value) => value switch
        {
            int a => Math.Abs(a).GetHashCode(),
            long a => Math.Abs(a).GetHashCode(),
            short a => Math.Abs(a).GetHashCode(),
            double a => Math.Abs(a).GetHashCode(),
            float a => Math.Abs(a).GetHashCode(),
            _ => 0,
        };
    }

    /// <summary>Determines whether an admitted coefficient (<see cref="IsDualCoefficient"/>) is negative.</summary>
    /// <param name="coefficient">An admitted coefficient.</param>
    /// <returns><see langword="true"/> for a negative value.</returns>
    private static bool IsNegativeDualCoefficient(ConstantExpression coefficient) => coefficient.Value switch
    {
        int value => value < 0,
        long value => value < 0,
        short value => value < 0,
        double value => value < 0,
        float value => value < 0,
        _ => false,
    };

    /// <summary>
    /// Determines whether a constant is a coefficient the dual convention moves a sign into: a value of <see cref="short"/>,
    /// <see cref="int"/>, <see cref="long"/>, <see cref="float"/> or <see cref="double"/> whose runtime type is its declared type,
    /// finite, neither zero nor <c>±1</c>, and whose exact negation is representable in the same type.
    /// </summary>
    /// <param name="coefficient">The constant operand of an ordinary product.</param>
    /// <returns><see langword="true"/> for an admitted coefficient.</returns>
    /// <remarks>
    /// <para>
    /// <b>Closed under negation.</b> <c>c</c> is admitted exactly when <c>-c</c> is: every condition is symmetric (the magnitude of
    /// a floating-point value, <c>|c| &gt; 1</c> for an integer), and the only integer whose negation is not representable, the
    /// minimal value, is its own negation and is refused (<c>MinValue + 1</c> and <c>MaxValue</c> are admitted, each the negation
    /// of the other). An inversion therefore never moves a term from an admitted class to a refused one, which would make the
    /// convention partial (the V1b defect, §25.5).
    /// </para>
    /// <para>
    /// Refused: zeros of both signs (a product by zero is folded or kept by the rules that own it), <c>±1</c> (a canonical product
    /// never keeps them: <see cref="NormalizeProductFactors"/> turns <c>-1 * t</c> into a negation, and <c>1 * t</c> or
    /// <c>-1 * t</c> would not be canonical), infinities and <c>NaN</c> (the special coefficients the finishing of mission B and the
    /// <c>NaN</c> fold own), the minimal values of the signed integers, and every other type: unsigned integers (no ordinary
    /// negation), <see cref="decimal"/> (its multiplication may throw, outside the inert products of the boundary), nullable
    /// values, enumerations, boxed values and user numeric types. A refused coefficient keeps the historical representation
    /// whatever its sign. Subnormal values and the extreme finite values are admitted: their negation is exact.
    /// </para>
    /// <para>
    /// The comparisons are typed comparisons of the native values: no conversion, no <see cref="Convert"/>, no
    /// <see cref="IConvertible"/>, no polymorphic comparison and no user code.
    /// </para>
    /// </remarks>
    private static bool IsDualCoefficient(ConstantExpression coefficient)
    {
        Type type = coefficient.Type;
        return coefficient.Value switch
        {
            int value when type == typeof(int) => (value < -1 || value > 1) && value != int.MinValue,
            long value when type == typeof(long) => (value < -1 || value > 1) && value != long.MinValue,
            short value when type == typeof(short) => (value < -1 || value > 1) && value != short.MinValue,
            double value when type == typeof(double) => double.IsFinite(value) && value != 0 && value != 1 && value != -1,
            float value when type == typeof(float) => float.IsFinite(value) && value != 0 && value != 1 && value != -1,
            _ => false,
        };
    }
}
