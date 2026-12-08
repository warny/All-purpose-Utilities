using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The binary factoring of two products whose admitted direct coefficients are opposite (mission SIGN-P1,
/// <c>docs/expressions/SimplifierFlatten.md</c> §33): <c>(-c * u) + (c * v)</c> meets the factoring of the historical difference
/// <c>(c * v) - (c * u)</c> and gives <c>c * (v - u)</c>.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="OppositeCoefficientFactoringDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_oppositeCoefficientFactoringDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether a sum of two products with opposite admitted coefficients keeps the historical rules
    /// (the engine of <c>master</c> <c>98f6ec48</c>). Audits and tests only, so that the reference stays measurable; it is not an
    /// option of the engine. <see langword="false"/> by default.
    /// </summary>
    internal static bool OppositeCoefficientFactoringDisabled
    {
        get => t_oppositeCoefficientFactoringDisabled;
        set => t_oppositeCoefficientFactoringDisabled = value;
    }

    /// <summary>
    /// The residual case of <see cref="AdditionOfEqualsElements"/>: two ordinary products whose admitted direct coefficients are
    /// opposite, <c>(-c) * u</c> and <c>c * v</c> in either order and on either side, are factored as the historical difference
    /// <c>(c * v) - (c * u)</c> is, by the common magnitude <c>c</c>: <c>c * (v - u)</c>.
    /// </summary>
    /// <param name="left">The left operand of the sum, prepared.</param>
    /// <param name="right">The right operand of the sum, prepared.</param>
    /// <param name="factored">Receives the factored product, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the rule's result is <paramref name="factored"/>.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The dual convention (§29) carries the sign of a subtracted product with an admitted coefficient in its
    /// coefficient. <c>-(2 * x) + 2 * (1 + x)</c> reaches <c>AdditionWithNegate</c>, which builds the difference
    /// <c>2 * (1 + x) - 2 * x</c> that <see cref="SubstractionOfEqualsElements"/> factors by <c>2</c> (the coefficients are equal),
    /// giving <c>2</c>; <c>(-2 * x) + 2 * (1 + x)</c>, the same value with the sign in the coefficient, met no rule relating
    /// <c>-2</c> and <c>2</c> and stayed unfactored (P1 of §32.9). The factoring is the one the engine already applies to the
    /// difference; no new identity is introduced.
    /// </para>
    /// <para>
    /// <b>Priority.</b> Residual: the rule runs every historical comparison first, so a common factor, a cancellation
    /// (<c>(-2 * x) + 2 * x</c> gives <c>0</c> through the common <c>x</c>) or an F3 merge keeps its historical result, and the
    /// recognition is only asked when none applies. Its cost is then a constant number of type tests and constant reads: the
    /// factors are never walked (<see cref="TryFindDualCoefficient"/>), except the bounded collection of two sum factors that F3
    /// may relate (<see cref="IsRelatedSumFactorPair"/>).
    /// </para>
    /// <para>
    /// <b>Construction.</b> <see cref="BuildOrientedFactoredProduct"/> with the arguments the historical difference passes it:
    /// <see cref="ExpressionType.Subtract"/>, the factor of the positive product, the factor of the negative one, and the positive
    /// coefficient (the node of the positive product), so the coefficient <c>v - u</c> is finished by the existing mechanisms
    /// (<see cref="TryFoldFactoredCoefficient"/>, <see cref="CanonicalizeFactoredCoefficient"/>, <see cref="AggregateFactoredCoefficient"/>),
    /// the product rebuilt canonically and the multiplicative identities applied (<see cref="BuildFactoredProduct"/>). No operand is
    /// prepared again: the factors are prepared operands of the rule.
    /// </para>
    /// <para>
    /// <b>Effects.</b> The rule runs only inside the effect gate (<see cref="AllowsRules"/>: it is not an audited rule), so both
    /// operands are inert: dropping, merging or reordering their evaluations is unobservable. Each factor keeps its instance and is
    /// evaluated once; the coefficient is a constant. The integer types compute the same ring element (<c>(-c)u + cv = c(v - u)</c>
    /// modulo 2^n); on <see cref="float"/> and <see cref="double"/> the factoring takes the reassociation latitude of the
    /// symbolic-equivalence contract (S3), exactly as the historical difference does: it is not presented as an exact IEEE-754
    /// identity.
    /// </para>
    /// <para>
    /// <b>Scope.</b> Built-in type only (<see cref="StabilizesRebuiltForms"/>, the gate of every DUAL mechanism), with the dual
    /// convention on, and declined in an operation that can run user code (<see cref="ExpressionResourceBudget.UserCodeReachable"/>,
    /// decided at the first candidate only, before any test that walks a factor), so an operation of the public comparer keeps the
    /// historical forms and user calls and pays no collection of this mission.
    /// </para>
    /// </remarks>
    private bool TryFactorOppositeCoefficients(Expression left, Expression right, [NotNullWhen(true)] out Expression? factored)
    {
        factored = null;
        if (t_oppositeCoefficientFactoringDisabled || t_dualSignConventionDisabled || !StabilizesRebuiltForms) return false;
        if (!TryFindOppositeCoefficients(left, right, out Expression? positiveFactor, out Expression? negativeFactor, out ConstantExpression? positiveCoefficient)) return false;

        // The guard first (review R3): an operation that keeps the historical forms pays nothing more than the recognition, in
        // particular no collection of sum factors against its structural budget.
        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.OppositeCoefficientSuspensions++;
            return false;
        }

        // Two products of one logical sum factor in both orientations are related by F3, which the canonicalization may merge once
        // the rule declines: (-2 * (x - y)) + (2 * (y - x)) gives 4 * ((0 - x) + y) there (review R2: the refusal is conservative).
        if (IsRelatedSumFactorPair(left, right)) return false;

        if (statistics is not null) statistics.OppositeCoefficientFactorings++;
        factored = BuildOrientedFactoredProduct(ExpressionType.Subtract, positiveFactor, negativeFactor, positiveCoefficient);
        return true;
    }

    /// <summary>
    /// Finds, in two operands, two ordinary products whose admitted direct coefficients (<see cref="TryFindDualCoefficient"/>) are
    /// of one type and exact opposites (<see cref="AreOppositeDualCoefficients"/>), and gives the factor of the product with the
    /// positive coefficient, the factor of the other one and the positive coefficient.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <param name="positiveFactor">Receives the factor of the product whose coefficient is positive.</param>
    /// <param name="negativeFactor">Receives the factor of the product whose coefficient is negative.</param>
    /// <param name="positiveCoefficient">Receives the positive coefficient (the node of its product).</param>
    /// <returns><see langword="true"/> for such a pair.</returns>
    /// <remarks>
    /// The recognition of the dual convention, on each operand and on nothing else: a <see cref="ExpressionType.Multiply"/> node
    /// (never checked), no opaque operand, ordinary arithmetic (no custom, impersonated or lifted operator, provenance first), a
    /// direct constant operand of the product's type admitted by <see cref="IsDualCoefficient"/> (<see cref="short"/>,
    /// <see cref="int"/>, <see cref="long"/> of magnitude above one and not minimal, finite <see cref="float"/> and
    /// <see cref="double"/> other than zero and <c>±1</c>). The coefficient is never searched inside a factor. A product whose other
    /// operand is a constant too is a pair of constants some fold declined (S5A-04) and is refused.
    /// </remarks>
    private static bool TryFindOppositeCoefficients(
        Expression left,
        Expression right,
        [NotNullWhen(true)] out Expression? positiveFactor,
        [NotNullWhen(true)] out Expression? negativeFactor,
        [NotNullWhen(true)] out ConstantExpression? positiveCoefficient)
    {
        positiveFactor = null;
        negativeFactor = null;
        positiveCoefficient = null;
        if (!TryFindDualCoefficient(left, out BinaryExpression? leftProduct, out bool leftOnLeft, out ConstantExpression? leftCoefficient)) return false;
        if (!TryFindDualCoefficient(right, out BinaryExpression? rightProduct, out bool rightOnLeft, out ConstantExpression? rightCoefficient)) return false;
        if (!AreOppositeDualCoefficients(leftCoefficient, rightCoefficient)) return false;

        Expression leftFactor = leftOnLeft ? leftProduct.Right : leftProduct.Left;
        Expression rightFactor = rightOnLeft ? rightProduct.Right : rightProduct.Left;
        if (leftFactor is ConstantExpression || rightFactor is ConstantExpression) return false;

        (positiveFactor, negativeFactor, positiveCoefficient) = IsNegativeDualCoefficient(leftCoefficient)
            ? (rightFactor, leftFactor, rightCoefficient)
            : (leftFactor, rightFactor, leftCoefficient);
        return true;
    }

    /// <summary>
    /// Determines whether two admitted coefficients (<see cref="IsDualCoefficient"/>) of one declared type are exact opposites.
    /// </summary>
    /// <param name="x">The first coefficient.</param>
    /// <param name="y">The second coefficient.</param>
    /// <returns><see langword="true"/> when <c>x = -y</c> exactly.</returns>
    /// <remarks>
    /// Typed comparisons of the native boxed values: no conversion, no <see cref="Convert"/>, no tolerance, no user code. The
    /// negation is exact on the admitted values (a minimal integer, zeros, infinities and <c>NaN</c> are never admitted), so
    /// <c>2</c> and <c>-2.0000000000000004</c> are not opposites, nor <c>2</c> and <c>-2</c> of two different types.
    /// </remarks>
    private static bool AreOppositeDualCoefficients(ConstantExpression x, ConstantExpression y)
        => x.Type == y.Type && (x.Value, y.Value) switch
        {
            (int a, int b) => a == -b,
            (long a, long b) => a == -b,
            (short a, short b) => a == -b,
            (double a, double b) => a == -b,
            (float a, float b) => a == -b,
            _ => false,
        };

    /// <summary>
    /// Whether two terms are products of one sum factor whose sums F3's relation equates up to the sign (<see cref="SumRelation.Same"/>
    /// or <see cref="SumRelation.Opposite"/>, <see cref="RelateSums"/>): F3's recognition of each term, the same other factors, the
    /// same relation of the sums.
    /// </summary>
    /// <param name="left">The left term.</param>
    /// <param name="right">The right term.</param>
    /// <returns><see langword="true"/> when F3's relation holds between the two terms.</returns>
    /// <remarks>
    /// <para>
    /// Without this test the factoring took the pair before the canonicalization reached F3: <c>(-2 * (x - y)) + 2 * (y - x)</c>
    /// gave <c>2 * ((-2 * x) + (2 * y))</c>, which the next call factors again (the P3 limit of the historical difference), instead
    /// of F3's <c>4 * ((0 - x) + y)</c> in one call (measured).
    /// </para>
    /// <para>
    /// <b>Conservative (review R2).</b> The relation is not F3's whole admission: F3 also needs the type of the sum among
    /// <see cref="int"/>, <see cref="long"/>, <see cref="float"/>, <see cref="double"/>, no comparison memo depth, and a mergeable
    /// group (<see cref="TryMergeOppositeGroup"/> refuses one orientation only, a refused, non-finite or non-representable sum, or
    /// a merged product that would be its sum alone). A pair this test relates and F3 does not merge keeps the result of
    /// <c>master</c> (where no rule related it either): the refusal never removes a factoring <c>master</c> had, it only leaves some
    /// pairs unfactored. The sums are compared with F3's raw keys (hash, then raw structure; free parameters by reference), so
    /// homonymous free parameters are never related.
    /// </para>
    /// <para>
    /// The work is bounded: the pre-test reads the right spines (<see cref="HoldsSumFactor"/>), and the sums are collected only for
    /// two products with a sum factor, at most <see cref="OppositeSumNodes"/> nodes each, against the structural budget.
    /// </para>
    /// </remarks>
    private static bool IsRelatedSumFactorPair(Expression left, Expression right)
    {
        if (!HoldsSumFactor(left) || !HoldsSumFactor(right)) return false;
        if (!TryRecognizeOppositeCandidate(left, 0, left.Type, out OppositeCandidate? first) || !TryRecognizeOppositeCandidate(right, 1, right.Type, out OppositeCandidate? second)) return false;
        if (!HaveSameFactors(first.Rest, second.Rest)) return false;
        return IsAdmissibleSum(first) && IsAdmissibleSum(second) && RelateSums(first, second) != SumRelation.Different;
    }

    /// <summary>
    /// The pre-test of the binary finishing (mission B, <see cref="SharesBinaryFactor"/>) for this factoring: whether two added
    /// operands are products with opposite admitted direct coefficients that the residual case of
    /// <see cref="AdditionOfEqualsElements"/> admits, its user-code guard and its F3 refusal included.
    /// </summary>
    /// <param name="left">The left operand, logically added.</param>
    /// <param name="right">The right operand, logically added.</param>
    /// <returns><see langword="true"/> when the pair may be factored by the residual case.</returns>
    /// <remarks>
    /// <para>
    /// Without it, a refused chain whose last canonicalization put such a pair at the bottom of its spine
    /// (<c>a + (-2 * x) + 2 * (1 + x)</c> rebuilt as <c>a + ((-2 * x) + (2 * (1 + x)))</c>) was factored only by the next call
    /// (measured).
    /// </para>
    /// <para>
    /// <b>Review R1.</b> The finishing selects the deepest candidate only and keeps the historical result when its re-run changes
    /// nothing, so a candidate the rule cannot rewrite would hide a historical candidate above it. The pre-test therefore makes the
    /// decision of the rule, not a weaker one: the caller passes only an added pair (the last node of an addition, or the first two
    /// terms of a group when both are logically added), and this method applies the switches, the recognition, the guard and the F3
    /// refusal of <see cref="TryFactorOppositeCoefficients"/>. What remains between the pre-test and the rule is what separates the
    /// boundary result from the node the next call prepares (a re-preparation that rewrites a factor), the necessary-condition
    /// latitude every comparison of the pre-test has.
    /// </para>
    /// </remarks>
    private static bool HasOppositeCoefficients(Expression left, Expression right)
        => !t_oppositeCoefficientFactoringDisabled
            && !t_dualSignConventionDisabled
            && TryFindOppositeCoefficients(left, right, out _, out _, out _)
            && !ExpressionResourceBudget.UserCodeReachable
            && !IsRelatedSumFactorPair(left, right);

    /// <summary>
    /// Tests only: whether the recognition of this factoring admits the pair (<see cref="TryFindOppositeCoefficients"/>), whatever the
    /// earlier protections of the engine (the effect gate, the opacity refusals) that keep such operands away from it.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><see langword="true"/> for two products with opposite admitted direct coefficients.</returns>
    internal static bool RecognizesOppositeCoefficients(Expression left, Expression right) => TryFindOppositeCoefficients(left, right, out _, out _, out _);
}
