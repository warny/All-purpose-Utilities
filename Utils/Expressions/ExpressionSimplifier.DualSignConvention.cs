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
    /// sum factors (F3), whose analyses read signed coefficients whatever their physical form (§20.2), so every cancellation that
    /// depends on the structural identity of two terms is decided on the source representation and no orientation chosen by F2 or
    /// F3 is revisited; before <see cref="IsNegatedSum"/>, the keys and the sort, so the keys are computed for the rebuilt product
    /// and no metadata computed for the old one is reused. It is not part of <see cref="BuildAdditiveExpression"/>, which also
    /// rebuilds the pinned terms.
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
        for (int index = 0; index < terms.Count; index++)
        {
            if (!terms[index].IsNegative) continue;
            if (TryNegateDirectCoefficient(terms[index].Term, out BinaryExpression? negated))
            {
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
        if (!ExpressionCanonicalOrder.TryDeriveWithBinaryOperand(key, onLeft, magnitude, scopes, out ExpressionCanonicalOrder.KeyNode? derived)) return false;

        orderingKey = derived;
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
        => !t_dualSignConventionDisabled && TryFindDualCoefficient(term, out _, out _, out _);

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
