using System;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Characterizations of the multiplicative sign placements on <c>master</c> (mission SIGN-QC, audit only,
/// <c>docs/expressions/SimplifierFlatten.md</c> §35): the forms a unified convention (the sign carried by an admitted product,
/// numerator or denominator coefficient) would change, and the two pre-existing mechanisms that keep it experimental.
/// </summary>
/// <remarks>
/// <para>
/// Mission SIGN-QC measured a convention that carries the sign of a product or of a floating-point quotient in an existing admitted
/// coefficient (<c>-(2 * x)</c> giving <c>-2 * x</c>, <c>-((2 * x) / y)</c> giving <c>(-2 * x) / y</c>), extended to the subtracted
/// quotients of the additive canonicalization. It reaches every expected form in one call, but exposes the free-parameter tie
/// cycle L-3 on chains Flatten refuses (§35.6), so it was not integrated. These tests pin the forms of <c>master</c> the audit relies
/// on; the limit tests pin defects of <c>master</c>, not expected production behavior, and must be revised by the mission that lifts
/// them.
/// </para>
/// <para>
/// Fixed points and cycles are decided by a strict structural comparison (<see cref="ExpressionComparer.StructuralEqualsRaw"/> and the
/// formatted text), never by <see cref="ExpressionComparer.Default"/>. Values are compared bit for bit, two <c>NaN</c> matching.
/// </para>
/// </remarks>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierMultiplicativeSignTests
{
    private static readonly ParameterExpression W = Expression.Parameter(typeof(double), "w");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [W, X, Y, Z];

    /// <summary>The sample points (w, x, y, z): no zero, both signs.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, 1.5, -2.25, 3.75],
        [-5.5, -7.0, 11.0, 0.125],
        [3.0, 2.5, 4.5, -1.75],
        [-0.5, -1.5, 0.5, 2.25],
    ];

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

    /// <summary>A power.</summary>
    /// <param name="left">The base.</param>
    /// <param name="right">The exponent.</param>
    /// <returns>The power.</returns>
    private static Expression Pow(Expression left, Expression right) => Expression.Power(left, right);

    /// <summary>Wraps a tree in a lambda over the four parameters.</summary>
    /// <param name="body">The tree.</param>
    /// <returns>The lambda.</returns>
    private static LambdaExpression Bind(Expression body) => Expression.Lambda(body, Parameters);

    /// <summary>The body of a bound result, or the result itself.</summary>
    /// <param name="expression">The result.</param>
    /// <returns>The body.</returns>
    private static Expression Body(Expression expression) => expression is LambdaExpression lambda ? lambda.Body : expression;

    /// <summary>Strict structural identity: <see cref="ExpressionComparer.StructuralEqualsRaw"/> and the same formatted text.</summary>
    /// <param name="x">The first tree.</param>
    /// <param name="y">The second tree.</param>
    /// <returns><see langword="true"/> when both are the same structure.</returns>
    private static bool StrictlyEqual(Expression x, Expression y) => ExpressionComparer.StructuralEqualsRaw(x, y) && Text(x) == Text(y);

    /// <summary>Asserts that a result computes the values of its source on every sample, bit for bit (two <c>NaN</c> matching).</summary>
    /// <param name="source">The source tree.</param>
    /// <param name="result">The simplified tree (a lambda over <see cref="Parameters"/> or a free tree).</param>
    /// <param name="allowS3">Whether two finite values within a relative 1e-12 are accepted: the S3 latitude of a reordered sum.</param>
    private static void AssertSameValues(Expression source, Expression result, bool allowS3 = false)
    {
        var expected = (Func<double, double, double, double, double>)Expression.Lambda(source, Parameters).Compile();
        var actual = (Func<double, double, double, double, double>)Expression.Lambda(Body(result), Parameters).Compile();
        foreach (double[] sample in Samples)
        {
            double e = expected(sample[0], sample[1], sample[2], sample[3]);
            double a = actual(sample[0], sample[1], sample[2], sample[3]);
            bool same = BitConverter.DoubleToInt64Bits(e) == BitConverter.DoubleToInt64Bits(a) || double.IsNaN(e) && double.IsNaN(a)
                || allowS3 && double.IsFinite(e) && double.IsFinite(a) && Math.Abs(e - a) <= 1e-12 * Math.Max(Math.Abs(e), Math.Abs(a));
            Assert.IsTrue(same, Text(result) + " at " + string.Join(", ", sample) + ": " + e + " against " + a);
        }
    }

    /// <summary>Asserts the result of one call, free and bound, that it is a fixed point and that it computes the source's values.</summary>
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

    // ---------------------------------------------------------------- The placements of master (§35.2)

    /// <summary>
    /// A lone negated product keeps its negation node on <c>master</c>, whichever the sign of its admitted coefficient; the unified
    /// convention (C) would carry the sign in the coefficient (<c>-2 * x</c>, <c>2 * x</c>). A product without an admitted
    /// coefficient keeps its negation in every variant.
    /// </summary>
    [TestMethod]
    public void NegatedProducts_KeepTheirNegationOnMaster()
    {
        LoneSignHistory.Run(() => AssertOneCall(Neg(Mul(K(2), X)), "-(2 * x)"));
        AssertOneCall(Neg(Mul(K(2), X)), "-2 * x");
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => AssertOneCall(Neg(Mul(K(-2), X)), "-(-2 * x)"));
        AssertOneCall(Neg(Mul(K(-2), X)), "2 * x");
        LoneSignHistory.Run(() => AssertOneCall(Mul(Neg(X), K(2)), "-(2 * x)"));
        AssertOneCall(Mul(Neg(X), K(2)), "-2 * x");
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => AssertOneCall(Mul(K(-2), Neg(X)), "-(-2 * x)"));
        AssertOneCall(Mul(K(-2), Neg(X)), "2 * x");
        AssertOneCall(Neg(Mul(X, Y)), "-(x * y)");
    }

    /// <summary>
    /// The quotients: the sign stays where the rules left it (an outer negation, or the coefficient of the denominator), while the
    /// unified convention (Q) would carry it in the numerator coefficient first, then the denominator coefficient (§35.2). Two
    /// negated operands without coefficient cancel already, and a quotient without coefficient keeps its negation.
    /// </summary>
    [TestMethod]
    public void SignedQuotients_KeepTheRulePlacementOnMaster()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        AssertOneCall(Neg(Div(Mul(K(2), X), Y)), "-((2 * x) / y)");
        LoneSignHistory.Run(() => AssertOneCall(Neg(Div(X, Mul(K(2), Y))), "-(x / (2 * y))"));
        AssertOneCall(Neg(Div(X, Mul(K(2), Y))), "x / (-2 * y)");
        LoneSignHistory.Run(() => AssertOneCall(Div(Neg(X), Mul(K(2), Y)), "-(x / (2 * y))"));
        AssertOneCall(Div(Neg(X), Mul(K(2), Y)), "x / (-2 * y)");
        AssertOneCall(Div(Mul(K(2), X), Mul(K(-3), Y)), "(2 * x) / (-3 * y)");
        AssertOneCall(Div(Mul(K(-2), X), Mul(K(-3), Y)), "(-2 * x) / (-3 * y)");
        LoneSignHistory.Run(() => AssertOneCall(Neg(Div(X, Mul(K(-2), Y))), "-(x / (-2 * y))"));
        AssertOneCall(Neg(Div(X, Mul(K(-2), Y))), "x / (2 * y)");
        AssertOneCall(Div(Neg(X), Neg(Y)), "x / y");
        AssertOneCall(Neg(Div(X, Y)), "-(x / y)");
    }

    /// <summary>
    /// A subtracted quotient with an admitted coefficient keeps its subtraction in a sum on <c>master</c>: the dual convention covers
    /// the products only. Under Q alone, the finalization of the negation rewrote such a term at the next call (132 multi-pass
    /// cases); the experimental variant extends the dual convention to these quotients (§35.4).
    /// </summary>
    [TestMethod]
    public void SubtractedQuotients_KeepTheirSubtractionOnMaster()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        AssertOneCall(Sub(W, Div(Mul(K(2), X), Y)), "w + (0 - ((2 * x) / y))");
        LoneSignHistory.Run(() => AssertOneCall(Sub(W, Div(X, Mul(K(2), Y))), "w + (0 - (x / (2 * y)))"));
        AssertOneCall(Sub(W, Div(X, Mul(K(2), Y))), "w + (x / (-2 * y))");
        AssertOneCall(Sub(W, Mul(K(2), X)), "w + (-2 * x)");
    }

    // ---------------------------------------------------------------- The limits that keep SIGN-QC experimental (§35.6)

    /// <summary>
    /// Limit L-3q (pre-existing on <c>master</c> <c>49202e0a</c>, lifted by mission FLATTEN-MULT, §36): an added non-polynomial term
    /// (a quotient or a power) after two subtracted free parameters makes a chain Flatten refuses, simplified level by level;
    /// <c>AdditionWithNegate</c> rewrites <c>(-a) + S</c> as <c>S - a</c>, which collected <c>S</c> first and reversed the tie of the
    /// two free parameters at every call: a cycle of period 2. The historical characterization is kept under
    /// <see cref="ExpressionSimplifier.LeadingSubtrahendOrderDisabled"/>; with the correction the difference collects <c>a</c> first
    /// and the first result is a fixed point, the source order kept. Bound, the parameters never tied: a fixed point either way.
    /// </summary>
    [TestMethod]
    public void AddedQuotientAfterSubtractedParameters_CyclesFree()
    {
        foreach (Expression last in new[] { Div(Z, W), Pow(Z, W) })
        {
            Expression source = Add(Sub(K(0), X), Add(Sub(K(0), Y), last));

            // master 49202e0a: the free cycle of period 2.
            WithSwitch(value => ExpressionSimplifier.LeadingSubtrahendOrderDisabled = value, () =>
            {
                Expression once = S(source);
                Expression twice = S(once);
                Assert.IsFalse(StrictlyEqual(once, twice), "historical cycle expected: " + Text(once));
                Assert.IsTrue(StrictlyEqual(once, S(twice)), "not a cycle of period 2: " + Text(once) + " / " + Text(twice));
                AssertSameValues(source, once, allowS3: true);
                AssertSameValues(source, twice, allowS3: true);
            });

            // The correction: the source is already its canonical form, a fixed point, values bit for bit.
            Expression fixedPoint = S(source);
            Assert.AreEqual("(0 - x) + ((0 - y) + (" + Text(last) + "))", Text(fixedPoint));
            Assert.IsTrue(StrictlyEqual(fixedPoint, S(fixedPoint)), "not a fixed point: " + Text(fixedPoint));
            AssertSameValues(source, fixedPoint);

            // The other association of the ties is a fixed point of its own: the tie keeps the source order, never the reverse.
            Expression swapped = Add(Sub(K(0), Y), Add(Sub(K(0), X), last));
            Expression swappedOnce = S(swapped);
            Assert.AreEqual("(0 - y) + ((0 - x) + (" + Text(last) + "))", Text(swappedOnce));
            Assert.IsTrue(StrictlyEqual(swappedOnce, S(swappedOnce)), "not a fixed point: " + Text(swappedOnce));

            Expression bound = S(Bind(source));
            Assert.IsTrue(StrictlyEqual(bound, S(bound)), "bound form not a fixed point: " + Text(bound));
            AssertSameValues(source, bound, allowS3: true);
        }
    }

    /// <summary>
    /// Limit Q-R1 (pre-existing on <c>master</c> <c>49202e0a</c>, gen#3171, lifted by mission FLATTEN-MULT, §36): a product divided by
    /// a quotient left the factors <c>x * (x ** 2)</c>, which only the binary rule of the next call merged as <c>x ** 3</c>. The
    /// historical characterization is kept under <see cref="ExpressionSimplifier.EqualBaseFactorMergeDisabled"/>; with the correction
    /// the canonical product makes the next call's merge in the same call. Bound, <c>y</c> separates <c>x</c> from <c>x ** 2</c> and
    /// they stay apart, the fixed point of <c>master</c>: the merge is the next call's, at the tail of the product, and no other. The
    /// merge is the rule's own rewrite, so the values move within the S3 latitude the rule already took.
    /// </summary>
    [TestMethod]
    public void ProductDividedByQuotient_NeedsTwoCalls()
    {
        Expression source = Div(Mul(Y, X), Div(K(3), Pow(X, K(2))));

        // master 49202e0a: free, two calls; bound, an unmerged fixed point.
        WithSwitch(value => ExpressionSimplifier.EqualBaseFactorMergeDisabled = ExpressionSimplifier.MultiplicativeFlattenDisabled = value, () =>
        {
            Expression once = S(source);
            Assert.AreEqual("(y * (x * (x ** 2))) / 3", Text(once), "historical first call");
            Expression twice = S(once);
            Assert.AreEqual("(y * (x ** 3)) / 3", Text(twice), "historical second call");
            Assert.IsTrue(StrictlyEqual(twice, S(twice)), "not a fixed point after two calls: " + Text(twice));
            AssertSameValues(source, once);
            AssertSameValues(source, twice, allowS3: true);

            Expression unmerged = S(Bind(source));
            Assert.AreEqual("(x * (y * (x ** 2))) / 3", Text(Body(unmerged)), "historical bound call");
            Assert.IsTrue(StrictlyEqual(unmerged, S(unmerged)), "bound form not a fixed point: " + Text(unmerged));
        });

        // The correction of #739 (FLATTEN-MULT): free, one call to the historical fixed point; bound, the historical fixed point unchanged.
        WithSwitch(value => ExpressionSimplifier.MultiplicativeFlattenDisabled = value, () =>
        {
            Expression free = S(source);
            Assert.AreEqual("(y * (x ** 3)) / 3", Text(free), "first call");
            Assert.IsTrue(StrictlyEqual(free, S(free)), "not a fixed point: " + Text(free));
            AssertSameValues(source, free, allowS3: true);

            Expression bound = S(Bind(source));
            Assert.AreEqual("(x * (y * (x ** 2))) / 3", Text(Body(bound)), "bound call");
            Assert.IsTrue(StrictlyEqual(bound, S(bound)), "bound form not a fixed point: " + Text(bound));
            AssertSameValues(source, bound);
        });

        // Mission FLATTEN-MULT-GLOBAL (§37): the global normalization merges the three occurrences of x, free and bound alike.
        Expression normalized = S(source);
        Assert.AreEqual("(y * (x ** 3)) / 3", Text(normalized), "first call");
        Assert.IsTrue(StrictlyEqual(normalized, S(normalized)), "not a fixed point: " + Text(normalized));
        AssertSameValues(source, normalized, allowS3: true);

        Expression boundNormalized = S(Bind(source));
        StringAssert.Contains(Text(Body(boundNormalized)), "x ** 3", "bound call");
        Assert.IsTrue(StrictlyEqual(boundNormalized, S(boundNormalized)), "bound form not a fixed point: " + Text(boundNormalized));
        AssertSameValues(source, boundNormalized, allowS3: true);
    }

    /// <summary>Runs <paramref name="action"/> with an internal switch of the engine set, and clears it afterwards.</summary>
    /// <param name="set">Sets the switch.</param>
    /// <param name="action">The checks to run.</param>
    private static void WithSwitch(Action<bool> set, Action action)
    {
        set(true);
        try
        {
            action();
        }
        finally
        {
            set(false);
        }
    }

    /// <summary>
    /// effects#3102, with the exact source of the corpus (the effectful leaf is this class's <see cref="SignEffects.Next"/>, the same
    /// shape as the harness's <c>EffectLeaves.Next()</c>): on <c>master</c> the chain holding the call keeps it pinned and the
    /// subtracted product carries its sign, <c>2 + (x + ((0 - Next()) + (2 * z)))</c>, a fixed point whose evaluation calls the leaf
    /// once, as the source does, and computes the same values; no exception is possible. Under the experimental QC (and C) the result
    /// is <c>... + (0 - (-2 * z))</c>: the subterm without user code absorbs its negation, then the enclosing chain, whose dual convention
    /// is suspended by the reachable user code, subtracts the signed product (§35.6). That is a structural difference; no effect
    /// difference was observed.
    /// </summary>
    [TestMethod]
    public void Effects3102_KeepsTheCallAndTheDualForm()
    {
        Expression next = Expression.Call(typeof(SignEffects).GetMethod(nameof(SignEffects.Next))!);
        Expression source = Add(K(2), Sub(Sub(X, next), Sub(Sub(K(1E+300), K(1E+300)), Sub(Mul(Z, K(1)), Div(Z, K(-1))))));
        foreach (Expression input in new Expression[] { source, Bind(source) })
        {
            Expression once = S(input);
            Assert.AreEqual("2 + (x + ((0 - SignEffects.Next()) + (2 * z)))", Text(Body(once)));
            Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(once));

            var expected = (Func<double, double, double, double, double>)Expression.Lambda(source, Parameters).Compile();
            var actual = (Func<double, double, double, double, double>)Expression.Lambda(Body(once), Parameters).Compile();
            foreach (double[] sample in Samples)
            {
                SignEffects.Reset();
                double e = expected(sample[0], sample[1], sample[2], sample[3]);
                string[] expectedLog = SignEffects.Log.ToArray();
                SignEffects.Reset();
                double a = actual(sample[0], sample[1], sample[2], sample[3]);
                string[] actualLog = SignEffects.Log.ToArray();
                CollectionAssert.AreEqual(expectedLog, actualLog, "calls, order or multiplicity differ");
                Assert.AreEqual(1, actualLog.Length, "the leaf must be called once");
                bool close = BitConverter.DoubleToInt64Bits(e) == BitConverter.DoubleToInt64Bits(a)
                    || Math.Abs(e - a) <= 1e-12 * Math.Max(Math.Abs(e), Math.Abs(a));
                Assert.IsTrue(close, Text(once) + " at " + string.Join(", ", sample) + ": " + e + " against " + a);
            }
        }
    }

    /// <summary>An effectful leaf for <see cref="Effects3102_KeepsTheCallAndTheDualForm"/>: every call is logged.</summary>
    public static class SignEffects
    {
        /// <summary>The log of the current evaluation.</summary>
        public static readonly System.Collections.Generic.List<string> Log = new();

        /// <summary>The counter returned by <see cref="Next"/>.</summary>
        private static int s_counter;

        /// <summary>Resets the log and the counter.</summary>
        public static void Reset()
        {
            Log.Clear();
            s_counter = 0;
        }

        /// <summary>Returns 1, 2, 3, ... and logs the call.</summary>
        /// <returns>The next value.</returns>
        public static double Next()
        {
            Log.Add("next");
            return ++s_counter;
        }
    }
}
