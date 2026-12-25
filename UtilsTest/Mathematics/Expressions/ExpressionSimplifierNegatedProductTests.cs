using System;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Characterizations of the negated products with an admitted coefficient on <c>master</c> (mission SIGN-C, audit only,
/// <c>docs/expressions/SimplifierFlatten.md</c> §32): the reproductions of the lone negations C1/C2 would normalize, and the four
/// mechanisms that make C2 regress when it is integrated before them.
/// </summary>
/// <remarks>
/// <para>
/// Mission SIGN-C measured the absorption of a lone negation into an admitted coefficient (<c>-(2 * x)</c> giving <c>-2 * x</c>, C2,
/// and its partial variant C1) and did not integrate it: C2 gives one representation per value class to the lone products, but the
/// engine relates those classes through mechanisms that still read the negation node. These tests pin the forms of <c>master</c>
/// that the audit relies on; each prerequisite test documents a limit a later mission must lift before C2 (§32.9).
/// </para>
/// <para>
/// Every case is checked free and bound (a lambda over its parameters, which removes the free-parameter ties L-3). Fixed points
/// and cycles are decided by a strict structural comparison (<see cref="ExpressionComparer.StructuralEqualsRaw"/>, which never
/// simplifies and compares free parameters by reference, together with the formatted text, which tells signed zeros apart), never
/// by <see cref="ExpressionComparer.Default"/>. Values are classified (<see cref="ValueClass"/>): exact bits, two <c>NaN</c>, and,
/// only where a test allows it, the S3 latitude of the canonical sums (a finite rounding difference or a zero of the other sign);
/// an infinity only matches the same infinity.
/// </para>
/// <para>
/// <b>Limits, not contracts.</b> The prerequisite tests (P1 to P4) pin limitations of <c>master</c>, not expected production
/// behavior: each must be revised explicitly by the mission that lifts its prerequisite.
/// </para>
/// </remarks>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierNegatedProductTests
{
    private static readonly ParameterExpression W = Expression.Parameter(typeof(double), "w");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [W, X, Y, Z];

    /// <summary>The sample points (w, x, y, z): no zero, no absorption of a term by another.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, 1.5, -2.25, 3.75],
        [-5.5, -7.0, 11.0, 0.125],
        [3.0, 2.5, 4.5, -1.75],
        [-0.5, -1.5, 0.5, 2.25],
    ];

    /// <summary>The classes of a value compared with the value of its source.</summary>
    private enum ValueClass
    {
        /// <summary>The same bits.</summary>
        Exact,

        /// <summary>Two <c>NaN</c> (sign and payload not compared, as IEEE-754 leaves them unspecified).</summary>
        BothNaN,

        /// <summary>Two finite values within a relative 1e-12, or two zeros of opposite signs: the S3 latitude of the canonical sums.</summary>
        S3Latitude,

        /// <summary>Any other pair (an infinity against another value, a <c>NaN</c> against a number, a finite difference).</summary>
        Mismatch,
    }

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>A product.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    private static Expression Mul(Expression left, Expression right) => Expression.Multiply(left, right);

    /// <summary>A quotient.</summary>
    /// <param name="left">The dividend.</param>
    /// <param name="right">The divisor.</param>
    /// <returns>The quotient.</returns>
    private static Expression Div(Expression left, Expression right) => Expression.Divide(left, right);

    /// <summary>A sum.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    private static Expression Add(Expression left, Expression right) => Expression.Add(left, right);

    /// <summary>A difference.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The difference.</returns>
    private static Expression Sub(Expression left, Expression right) => Expression.Subtract(left, right);

    /// <summary>A negation.</summary>
    /// <param name="operand">The operand.</param>
    /// <returns>The negation.</returns>
    private static Expression Neg(Expression operand) => Expression.Negate(operand);

    /// <summary>Wraps a tree in a lambda over the four parameters.</summary>
    /// <param name="body">The tree.</param>
    /// <returns>The lambda.</returns>
    private static LambdaExpression Bind(Expression body) => Expression.Lambda(body, Parameters);

    /// <summary>The body of a bound result, or the result itself.</summary>
    /// <param name="expression">The result.</param>
    /// <returns>The body.</returns>
    private static Expression Body(Expression expression) => expression is LambdaExpression lambda ? lambda.Body : expression;

    /// <summary>Classifies a value against the value of its source.</summary>
    /// <param name="expected">The value of the source.</param>
    /// <param name="actual">The value of the result.</param>
    /// <returns>The class.</returns>
    private static ValueClass Classify(double expected, double actual)
    {
        if (BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual)) return ValueClass.Exact;
        if (double.IsNaN(expected) && double.IsNaN(actual)) return ValueClass.BothNaN;
        if (!double.IsFinite(expected) || !double.IsFinite(actual)) return ValueClass.Mismatch;
        if (expected == actual) return ValueClass.S3Latitude;
        return Math.Abs(expected - actual) <= 1e-12 * Math.Max(Math.Abs(expected), Math.Abs(actual)) ? ValueClass.S3Latitude : ValueClass.Mismatch;
    }

    /// <summary>Asserts that a result computes the values of its source on every sample.</summary>
    /// <param name="source">The source tree.</param>
    /// <param name="result">The simplified tree (a lambda over <see cref="Parameters"/> or a free tree).</param>
    /// <param name="allowS3">Whether the S3 latitude is accepted besides exact bits and two <c>NaN</c>.</param>
    /// <returns>The classes met, in sample order.</returns>
    private static ValueClass[] AssertSameValues(Expression source, Expression result, bool allowS3 = false)
    {
        var expected = (Func<double, double, double, double, double>)Expression.Lambda(source, Parameters).Compile();
        var actual = (Func<double, double, double, double, double>)Expression.Lambda(Body(result), Parameters).Compile();
        var classes = new ValueClass[Samples.Length];
        for (int index = 0; index < Samples.Length; index++)
        {
            double[] sample = Samples[index];
            double e = expected(sample[0], sample[1], sample[2], sample[3]);
            double a = actual(sample[0], sample[1], sample[2], sample[3]);
            classes[index] = Classify(e, a);
            bool accepted = classes[index] is ValueClass.Exact or ValueClass.BothNaN || allowS3 && classes[index] == ValueClass.S3Latitude;
            Assert.IsTrue(accepted, Text(result) + " at " + string.Join(", ", sample) + ": " + e + " against " + a + " (" + classes[index] + ")");
        }

        return classes;
    }

    /// <summary>
    /// Strict structural identity: <see cref="ExpressionComparer.StructuralEqualsRaw"/> (no simplification, free parameters by
    /// reference, bound parameters by position) and the same formatted text (signed zeros and constant types).
    /// </summary>
    /// <param name="x">The first tree.</param>
    /// <param name="y">The second tree.</param>
    /// <returns><see langword="true"/> when both are the same structure.</returns>
    private static bool StrictlyEqual(Expression x, Expression y) => ExpressionComparer.StructuralEqualsRaw(x, y) && Text(x) == Text(y);

    /// <summary>
    /// Asserts the result of one call, free and bound, that it is a fixed point and that it computes the source's values.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="expected">The expected text of the result (free and bound alike).</param>
    private static void AssertOneCall(Expression source, string expected)
    {
        foreach (Expression input in new Expression[] { source, Bind(source) })
        {
            Expression once = S(input);
            Assert.AreEqual(expected, Text(Body(once)), Text(source));
            Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(source));
            AssertSameValues(source, once);
        }
    }

    // ---------------------------------------------------------------- Phase B: the reproductions

    /// <summary>
    /// The lone negation of a product with an admitted coefficient keeps its node, whatever the sign of the coefficient, while the
    /// same product subtracted in a sum carries its sign in the coefficient (the dual convention): the competing placements C2
    /// would merge (§32.2). Each case is a fixed point after one call.
    /// </summary>
    [TestMethod]
    public void LoneNegatedProducts_KeepTheirNegation()
    {
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => AssertOneCall(Neg(Mul(K(-2), X)), "-(-2 * x)"));
        AssertOneCall(Neg(Mul(K(-2), X)), "2 * x");
        LoneSignHistory.Run(() => AssertOneCall(Neg(Mul(K(2), X)), "-(2 * x)"));
        AssertOneCall(Neg(Mul(K(2), X)), "-2 * x");
        LoneSignHistory.Run(() => AssertOneCall(Neg(Mul(X, K(2))), "-(2 * x)"));
        AssertOneCall(Neg(Mul(X, K(2))), "-2 * x");
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => AssertOneCall(Neg(Mul(X, K(-2))), "-(-2 * x)"));
        AssertOneCall(Neg(Mul(X, K(-2))), "2 * x");
        LoneSignHistory.Run(() => AssertOneCall(Neg(Mul(K(2.5), X)), "-(2.5 * x)"));
        AssertOneCall(Neg(Mul(K(2.5), X)), "-2.5 * x");
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => AssertOneCall(Mul(K(-2), Neg(X)), "-(-2 * x)"));
        AssertOneCall(Mul(K(-2), Neg(X)), "2 * x");
        LoneSignHistory.Run(() => AssertOneCall(Neg(Mul(X, Mul(K(2), Y))), "-(2 * (x * y))"));
        AssertOneCall(Neg(Mul(X, Mul(K(2), Y))), "-2 * (x * y)");
        LoneSignHistory.Run(() => AssertOneCall(Neg(Mul(K(2), Mul(X, Y))), "-(2 * (x * y))"));
        AssertOneCall(Neg(Mul(K(2), Mul(X, Y))), "-2 * (x * y)");
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => AssertOneCall(Neg(Sub(Mul(K(-2), X), Mul(K(2), Y))), "-(-2 * (x + y))"));
        AssertOneCall(Neg(Sub(Mul(K(-2), X), Mul(K(2), Y))), "2 * (x + y)");
        LoneSignHistory.Run(() => AssertOneCall(Add(Mul(K(-2), Add(X, Y)), Mul(K(-2), Z)), "-(2 * (x + (y + z)))"));
        AssertOneCall(Add(Mul(K(-2), Add(X, Y)), Mul(K(-2), Z)), "-2 * (x + (y + z))");
    }

    /// <summary>
    /// The same value classes collected by a sum: the dual convention carries the sign in the coefficient, so <c>0 - (2 * x)</c> and
    /// <c>-(2 * x)</c>, <c>0 - (-2 * x)</c> and <c>-(-2 * x)</c> give two forms each on <c>master</c>.
    /// </summary>
    [TestMethod]
    public void SubtractedProducts_CarryTheirSignInTheCoefficient()
    {
        AssertOneCall(Sub(K(0), Mul(K(2), X)), "-2 * x");
        AssertOneCall(Sub(K(0), Mul(K(-2), X)), "2 * x");
        AssertOneCall(Sub(Sub(K(1), Mul(K(2), X)), K(1)), "-2 * x");
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => AssertOneCall(Neg(Neg(Mul(K(-2), X))), "-2 * x"));
        LoneSignHistory.Run(() => AssertOneCall(Neg(Neg(Mul(K(-2), X))), "-(2 * x)"));
        AssertOneCall(Neg(Neg(Mul(K(-2), X))), "-2 * x");
    }

    /// <summary>
    /// F2 orients the negation of a factored product of a mixed sum, positive or negative coefficient, the representation a sum gives
    /// the same product subtracted (<c>a - 2 * (x - y)</c>): the orientation C2 must leave its priority (§32.5).
    /// </summary>
    [TestMethod]
    public void NegatedFactoredProductsOfMixedSums_AreOrientedByF2()
    {
        AssertOneCall(Neg(Mul(K(2), Sub(X, Y))), "2 * ((0 - x) + y)");
        AssertOneCall(Neg(Mul(K(-2), Sub(X, Y))), "-2 * ((0 - x) + y)");
        AssertOneCall(Sub(W, Mul(K(2), Sub(X, Y))), "w + (2 * ((0 - x) + y))");
        AssertOneCall(Add(W, Neg(Mul(K(2), Sub(X, Y)))), "w + (2 * ((0 - x) + y))");
        AssertOneCall(Sub(W, Mul(K(-2), Sub(X, Y))), "w + (-2 * ((0 - x) + y))");
    }

    // ---------------------------------------------------------------- The prerequisites of C2 (§32.9)

    /// <summary>
    /// Prerequisite P1 (§32.7), lifted by mission SIGN-P1 (§33): a sum of two products whose coefficients are opposite was factored
    /// only when one of them was a negation (<c>AdditionWithNegate</c> makes it a difference of equal coefficients, which
    /// <c>SubstractionOfEqualsElements</c> factors); the dual placement of the same value is now factored too, by the residual case
    /// of <c>AdditionOfEqualsElements</c>. The limit of <c>98f6ec48</c> stays pinned with the factoring switched off.
    /// </summary>
    [TestMethod]
    public void OppositeCoefficients_AreFactoredInEveryPlacement()
    {
        AssertOneCall(Add(Neg(Mul(K(2), X)), Mul(K(2), Add(K(1), X))), "2");
        AssertOneCall(Sub(Mul(K(2), Add(K(1), X)), Mul(K(2), X)), "2");
        AssertOneCall(Add(Mul(K(-2), X), Mul(K(2), Add(K(1), X))), "2");

        // The historical engine (P1 not lifted), kept next to the corrected one.
        ExpressionSimplifierOppositeCoefficientTests.Historical(() =>
        {
            AssertOneCall(Add(Mul(K(-2), X), Mul(K(2), Add(K(1), X))), "(-2 * x) + (2 * (1 + x))");
            return 0;
        });
    }

    /// <summary>
    /// Prerequisite P2 (§32.7): the sign of a divisor's coefficient is extracted only from a negation node
    /// (<c>DivisionWithNegate</c>); a divisor with a negative coefficient keeps it. C2 removes the negation before the division sees
    /// it, so an outer negation that used to cancel the extracted one stays (gen#1499, gen#2814, gen#3458: <c>-(a / (-c * t))</c>).
    /// </summary>
    [TestMethod]
    public void QuotientSigns_DependOnTheNegationNode()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        LoneSignHistory.Run(() => AssertOneCall(Div(W, Neg(Mul(K(2), X))), "-(w / (2 * x))"));
        AssertOneCall(Div(W, Neg(Mul(K(2), X))), "w / (-2 * x)");
        AssertOneCall(Div(W, Mul(K(-2), X)), "w / (-2 * x)");
        AssertOneCall(Neg(Div(W, Neg(Mul(K(2), X)))), "w / (2 * x)");
        LoneSignHistory.Run(() => AssertOneCall(Neg(Div(W, Mul(K(-2), X))), "-(w / (-2 * x))"));
        AssertOneCall(Neg(Div(W, Mul(K(-2), X))), "w / (2 * x)");
        LoneSignHistory.Run(() => AssertOneCall(Div(Neg(Mul(K(2), X)), W), "-((2 * x) / w)"));
        AssertOneCall(Div(Neg(Mul(K(2), X)), W), "(-2 * x) / w");
        AssertOneCall(Div(Mul(K(-2), X), W), "(-2 * x) / w");
    }

    /// <summary>
    /// Prerequisite P3 (§32.7, nested#3713), lifted by mission SIGN-P3 (§34): <c>AdditionOfEqualsElements</c> extracts the common
    /// coefficient of <c>(2 * (y * A)) + (2 * (y * B))</c> and now extracts the further common factor <c>y</c> of the coefficient
    /// <c>(y * A) + (y * B)</c> in the same call, whatever the source placement of the coefficient. The engine with the extraction
    /// switched off keeps the historical two calls (the first result, then <c>2 * y</c>).
    /// </summary>
    [TestMethod]
    public void FactoredCoefficientSums_AreFinishedInOneCall()
    {
        Expression a = Sub(Sub(Sub(Y, X), X), K(1000));
        Expression twoY = Mul(K(2), Y);
        foreach (Expression source in new[] { Add(Mul(a, twoY), Mul(Sub(K(1), a), twoY)), Add(Mul(a, Neg(Mul(K(-2), Y))), Mul(Sub(K(1), a), Neg(Mul(K(-2), Y)))) })
        {
            foreach (Expression input in new Expression[] { source, Bind(source) })
            {
                Expression once = S(input);
                Assert.AreEqual("2 * y", Text(Body(once)), Text(source));
                Assert.IsTrue(StrictlyEqual(once, S(once)), Text(source));

                // The historical engine: two calls, the second giving the same structure.
                Expression historicalOnce = ExpressionSimplifierFactoredCoefficientTests.Historical(() => S(input));
                Expression historicalTwice = ExpressionSimplifierFactoredCoefficientTests.Historical(() => S(historicalOnce));
                Assert.IsFalse(StrictlyEqual(historicalOnce, historicalTwice), Text(source));
                Assert.IsTrue(StrictlyEqual(once, historicalTwice), Text(source));

                // Both forms compute the source; a * 2y + (1 - a) * 2y and 2y differ by the rounding of the reassociation only (S3).
                AssertSameValues(source, historicalOnce, allowS3: true);
                AssertSameValues(source, once, allowS3: true);
            }
        }

        // The 1E+300 of nested#3713: the negated factor keeps the master result in one call.
        Expression big = Sub(Sub(Sub(Y, X), X), K(1e300));
        Expression negated = Mul(K(-1), Mul(K(-2), Y));
        AssertOneCall(Add(Mul(big, negated), Mul(Sub(K(1), big), negated)), "0");
    }

    /// <summary>
    /// Prerequisite P4 (§32.7, gen#3759, L-3): next to a quotient by zero, two subtracted free parameters tie in the canonical order
    /// and swap at every call; bound, the sum is a fixed point. <c>master</c> reaches that class from the dual source only: from the
    /// negated divisor it builds a negated sum, which does not tie. C2 removes the negation and brings gen#3759 into the cycle.
    /// </summary>
    /// <remarks>
    /// Mission FLATTEN-MULT (§36) lifted L-3: the first result is now a fixed point; the historical cycle is kept under
    /// <see cref="ExpressionSimplifier.LeadingSubtrahendOrderDisabled"/>.
    /// </remarks>
    [TestMethod]
    public void FreeParameterTie_CyclesNextToAQuotientByZero()
    {
        Expression power = Div(Expression.Power(X, Y), K(0));
        Expression dual = Sub(Div(power, Mul(K(-1000), X)), Sub(Z, Sub(K(0.03125), Y)));
        Expression negated = Sub(Div(power, Neg(Mul(K(1000), X))), Sub(Z, Sub(K(0.03125), Y)));

        // The samples exercise an infinity (a positive power divided by zero) and NaN (a negative base with a fractional exponent),
        // classified exactly (same bits, or two NaN).
        var source = (Func<double, double, double, double, double>)Expression.Lambda(dual, Parameters).Compile();
        Assert.IsTrue(double.IsNegativeInfinity(source(Samples[0][0], Samples[0][1], Samples[0][2], Samples[0][3])));
        Assert.IsTrue(double.IsNaN(source(Samples[3][0], Samples[3][1], Samples[3][2], Samples[3][3])));

        ExpressionSimplifier.LeadingSubtrahendOrderDisabled = true;
        try
        {
            Expression historicalOnce = S(dual);
            Expression historicalTwice = S(historicalOnce);
            Assert.AreNotEqual(Text(historicalOnce), Text(historicalTwice));
            Assert.IsFalse(StrictlyEqual(historicalOnce, historicalTwice), "the two members of the cycle differ");
            Assert.AreEqual(Text(historicalOnce), Text(S(historicalTwice)));
            Assert.IsTrue(StrictlyEqual(historicalOnce, S(historicalTwice)), "a cycle of period 2");
            foreach (Expression member in new[] { historicalOnce, historicalTwice })
            {
                AssertSameValues(dual, member);
            }
        }
        finally
        {
            ExpressionSimplifier.LeadingSubtrahendOrderDisabled = false;
        }

        Expression once = S(dual);
        Assert.AreEqual("0.03125 + ((0 - z) + ((0 - y) + (((x ** y) / 0) / (-1000 * x))))", Text(once));
        Assert.IsTrue(StrictlyEqual(once, S(once)), "a fixed point");
        AssertSameValues(dual, once);

        Expression bound = S(Bind(dual));
        Assert.IsTrue(StrictlyEqual(bound, S(bound)));
        AssertSameValues(dual, bound);

        Expression negatedOnce = S(negated);
        LoneSignHistory.Run(() => Assert.AreEqual("-(-0.03125 + (z + (y + (((x ** y) / 0) / (1000 * x)))))", Text(S(negated))));
        Assert.AreEqual("0.03125 + ((0 - z) + ((0 - y) + (((x ** y) / 0) / (-1000 * x))))", Text(negatedOnce));
        Assert.IsTrue(StrictlyEqual(negatedOnce, S(negatedOnce)));
        AssertSameValues(negated, negatedOnce);
    }
}
