using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// The finishing of the coefficient a binary factoring builds (mission SIGN-P3, <c>docs/expressions/SimplifierFlatten.md</c> §34): when
/// the two coefficients of <c>(c * u) op (c * v)</c> are products sharing a further factor, the factoring rule the next call applied
/// to <c>u op v</c> is applied in the same call.
/// </summary>
/// <remarks>
/// <para>
/// The oracle of every positive case is the engine itself with the extraction switched off
/// (<see cref="ExpressionSimplifier.FactoredCoefficientExtractionDisabled"/>), called until it reaches its fixed point: the extraction
/// gives that fixed point after one call, structure for structure. The negative cases (a pair outside the admission, a derived
/// simplifier, a guarded operation) give the result of one call of the switched-off engine.
/// </para>
/// <para>
/// Fixed points and equalities are decided by a strict structural comparison (<see cref="ExpressionComparer.StructuralEqualsRaw"/> and
/// the formatted text), never by <see cref="ExpressionComparer.Default"/>.
/// </para>
/// </remarks>
[TestClass]
public class ExpressionSimplifierFactoredCoefficientTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression Q = Expression.Parameter(typeof(double), "q");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, Q, X, Y, Z];
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary>The sample points (a, b, q, x, y, z), extreme and special values included.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, -1.25, 2.0, 1.5, -2.25, 3.75],
        [-5.5, 4.0, -0.5, -7.0, 11.0, 0.125],
        [0.0, -0.0, 1.0, -0.0, 1e308, -1e308],
        [double.Epsilon, -double.Epsilon, 3.0, 1e-300, double.MaxValue, 2.0],
        [2.0, 2.0, 0.0, 2.0, -2.0, 0.1],
        [1e16, 1.0, 1e-16, 1.0, -1e16, 3.0],
        [double.PositiveInfinity, 1.0, -1.0, 1.0, double.NaN, -0.5],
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
    private static Expression M(Expression left, Expression right) => Expression.Multiply(left, right);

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

    /// <summary>A quotient.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The quotient.</returns>
    private static Expression Div(Expression left, Expression right) => Expression.Divide(left, right);

    /// <summary>Wraps a tree in a lambda over the six parameters.</summary>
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

    /// <summary>
    /// Runs <paramref name="action"/> with the extraction switched off on this thread. Mission M2 (H): the common factors K now searches in
    /// a coefficient are the extraction's own result reached by another path, so the engine before the extraction is the engine with both
    /// switched off (<see cref="ExpressionSimplifier.CoefficientCommonFactorsDisabled"/> too).
    /// </summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <param name="keepsCompletion">
    /// Whether the common factors of K stay on (only the extraction switched off): the oracle of the matrix-like tests, which compare the
    /// extraction with the next call's factoring, the factoring M2 completes; the characterizations of the historical two calls switch both.
    /// </param>
    /// <returns>Its result.</returns>
    internal static T Historical<T>(Func<T> action, bool keepsCompletion = false)
    {
        bool previous = ExpressionSimplifier.FactoredCoefficientExtractionDisabled;
        bool previousCompletion = ExpressionSimplifier.CoefficientCommonFactorsDisabled;
        ExpressionSimplifier.FactoredCoefficientExtractionDisabled = true;
        ExpressionSimplifier.CoefficientCommonFactorsDisabled = !keepsCompletion;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.FactoredCoefficientExtractionDisabled = previous;
            ExpressionSimplifier.CoefficientCommonFactorsDisabled = previousCompletion;
        }
    }

    /// <summary>Runs <paramref name="action"/> with only the common factors of K switched off (the engine of mission M1, the extraction on).</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T WithoutCoefficientCommonFactors<T>(Func<T> action)
    {
        bool previous = ExpressionSimplifier.CoefficientCommonFactorsDisabled;
        ExpressionSimplifier.CoefficientCommonFactorsDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.CoefficientCommonFactorsDisabled = previous;
        }
    }

    /// <summary>The fixed point of the switched-off engine, and the number of calls it took (at most eight).</summary>
    /// <param name="source">The source.</param>
    /// <param name="simplify">The simplification, the built-in one by default.</param>
    /// <param name="keepsCompletion">Whether the common factors of K stay on (see <see cref="Historical"/>).</param>
    /// <returns>The fixed point and the number of calls.</returns>
    private static (Expression FixedPoint, int Calls) HistoricalFixedPoint(Expression source, Func<Expression, Expression>? simplify = null, bool keepsCompletion = false)
    {
        simplify ??= S;
        return Historical(() =>
        {
            Expression current = simplify(source);
            for (int calls = 1; calls <= 8; calls++)
            {
                Expression next = simplify(current);
                if (StrictlyEqual(current, next)) return (current, calls);
                current = next;
            }

            Assert.Fail("the switched-off engine reaches no fixed point: " + Text(source));
            return (current, 0);
        }, keepsCompletion);
    }

    /// <summary>Counts the extraction counters of one action on this thread.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The counters.</returns>
    private static SimplificationMetadataStatistics Count(Action action)
    {
        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            action();
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }

        return statistics;
    }

    /// <summary>
    /// Asserts that one call gives the fixed point the switched-off engine reaches, structure for structure, that it is a fixed point,
    /// and that the switched-off engine needed more than one call (the case is a P3 case).
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="expected">The expected text of the body, or <see langword="null"/>.</param>
    private static void AssertFinishedInOneCall(Expression source, string? expected = null)
    {
        foreach (Expression input in new Expression[] { source, Bind(source) })
        {
            Expression once = S(input);
            (Expression reference, int calls) = HistoricalFixedPoint(input);
            Assert.IsTrue(calls > 1, "not a P3 case: " + Text(input));
            Assert.IsTrue(StrictlyEqual(reference, once), $"{Text(input)}: {Text(Body(once))} against {Text(Body(reference))}");
            Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(input));
            if (expected is not null) Assert.AreEqual(expected, Text(Body(once)), Text(input));
        }
    }

    /// <summary>Asserts that two <see cref="double"/> trees over <see cref="Parameters"/> compute the same bits (or two <c>NaN</c>).</summary>
    /// <param name="expected">The reference tree.</param>
    /// <param name="actual">The tested tree.</param>
    /// <param name="label">The label of the case.</param>
    private static void AssertSameBits(Expression expected, Expression actual, string label)
    {
        var reference = (Func<double, double, double, double, double, double, double>)Expression.Lambda(Body(expected), Parameters).Compile();
        var tested = (Func<double, double, double, double, double, double, double>)Expression.Lambda(Body(actual), Parameters).Compile();
        foreach (double[] s in Samples)
        {
            double r = reference(s[0], s[1], s[2], s[3], s[4], s[5]), t = tested(s[0], s[1], s[2], s[3], s[4], s[5]);
            Assert.IsTrue(BitConverter.DoubleToInt64Bits(r) == BitConverter.DoubleToInt64Bits(t) || (double.IsNaN(r) && double.IsNaN(t)), $"{label}: {r} against {t} at [{string.Join(", ", s)}]");
        }
    }

    // ---------------------------------------------------------------- The reproductions of the mission

    /// <summary>
    /// P3-A (§34.2): a factored difference of products whose coefficients keep the common factor <c>z</c>. The dual placement of
    /// SIGN-P1 (<c>p1extra</c> n = 2) and the two historical placements give <c>2 * z</c> in one call, free and bound; the switched-off
    /// engine keeps the historical first result, which the next call factors.
    /// </summary>
    [TestMethod]
    public void FactoredDifferences_AreFinishedInOneCall()
    {
        Expression zx = M(Z, X), zOnePlusX = M(Z, Add(K(1), X)), quotient = Div(A, Q);
        foreach (Expression pair in new[]
        {
            Add(M(K(-2), zx), M(K(2), zOnePlusX)),
            Add(Expression.Negate(M(K(2), zx)), M(K(2), zOnePlusX)),
            Sub(M(K(2), zOnePlusX), M(K(2), zx)),
        })
        {
            AssertFinishedInOneCall(Add(quotient, pair), "(a / q) + (2 * z)");
            AssertFinishedInOneCall(pair, "2 * z");
            Assert.AreEqual("(a / q) + (2 * ((0 - (z * x)) + (z * (1 + x))))", Historical(() => Text(S(Add(quotient, pair)))));
        }
    }

    /// <summary>
    /// P3-B (§34.2): <c>(2 * (y * A)) + (2 * (y * B))</c> with sum factors (the mechanism of nested#3713 under C2-F): the common
    /// <c>y</c> is extracted in the same call, and the residual <c>A + B</c> is finished by the existing mechanisms.
    /// </summary>
    [TestMethod]
    public void FactoredSums_AreFinishedInOneCall()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        Expression a = Sub(Sub(Sub(Y, X), X), K(1000));
        Expression twoY = M(K(2), Y);
        AssertFinishedInOneCall(Add(M(a, twoY), M(Sub(K(1), a), twoY)), "2 * y");
        AssertFinishedInOneCall(Add(M(K(2), M(Y, Add(A, B))), M(K(2), M(Y, Add(X, Z)))), "2 * (y * (a + (b + (x + z))))");
        AssertFinishedInOneCall(Sub(M(K(2), M(Y, Add(B, X))), M(K(2), M(Y, Add(A, Z)))));
        AssertFinishedInOneCall(Add(M(K(2), M(Y, Div(A, B))), M(K(2), M(Y, Div(X, Z)))), "2 * (y * ((a / b) + (x / z)))");
        Assert.AreEqual("2 * ((y * (a + b)) + (y * (x + z)))", Historical(() => Text(S(Add(M(K(2), M(Y, Add(A, B))), M(K(2), M(Y, Add(X, Z))))))));
    }

    /// <summary>
    /// The two characterization tests of the limit (§32.7 and §33.9), with their historical sources: the extraction lifts them, and
    /// the switched-off engine keeps their historical two-call behaviour.
    /// </summary>
    [TestMethod]
    public void HistoricalP3Characterizations_AreLiftedAndKeptUnderTheSwitch()
    {
        Expression a = Sub(Sub(Sub(Y, X), X), K(1000));
        Expression twoY = M(K(2), Y);
        foreach (Expression source in new[] { Add(M(a, twoY), M(Sub(K(1), a), twoY)), Add(M(a, Expression.Negate(M(K(-2), Y))), M(Sub(K(1), a), Expression.Negate(M(K(-2), Y)))) })
        {
            Expression historicalOnce = Historical(() => S(source));
            Assert.AreNotEqual("2 * y", Text(historicalOnce));
            Assert.AreEqual("2 * y", Historical(() => Text(S(historicalOnce))));
            Assert.AreEqual("2 * y", Text(S(source)));
        }
    }

    // ---------------------------------------------------------------- The permanent matrix

    /// <summary>The factors of the matrix: simple, sum, quotient, product, constant-free and numeric.</summary>
    /// <returns>A name and two different residues, and the common factor.</returns>
    private static IEnumerable<(string Name, Expression U, Expression V, Expression Common)> MatrixFactors()
    {
        Expression shared = Add(K(1), Z);
        yield return ("parameter", X, Add(K(1), X), Z);
        yield return ("sum", Add(A, X), Add(B, X), Y);
        yield return ("mixed sum", Sub(A, X), Sub(X, B), Y);
        yield return ("quotient", Div(A, X), Div(B, X), Y);
        yield return ("product", M(A, X), M(B, Add(K(1), X)), Y);
        yield return ("sum common factor", Add(K(1), A), Add(K(2), B), Add(X, Y));
        yield return ("shared sum common factor", Add(A, X), Add(B, X), shared);
        yield return ("copied sum common factor", Add(A, X), Add(B, X), Add(K(1), Z));
        yield return ("quotient common factor", Add(K(1), A), Add(K(1), B), Div(X, Y));
        yield return ("F3 opposite sums", Add(K(1), X), Sub(K(-1), X), Y);
        yield return ("constant residue", Add(K(3), X), Sub(K(1), X), Y);
    }

    /// <summary>
    /// The permanent matrix: addition and difference, signs on the coefficient or on the term, the common factor on the left or on the
    /// right of each coefficient, numeric and symbolic outer factors, the factor kinds of <see cref="MatrixFactors"/>, free and bound.
    /// Every case gives in one call the fixed point of the switched-off engine (or the same result when that engine already finished
    /// it), and is a fixed point.
    /// </summary>
    [TestMethod]
    public void Matrix_GivesTheFixedPointOfTheSwitchedOffEngine()
    {
        int lifted = 0, cases = 0;
        var improved = new List<string>();
        foreach ((string name, Expression u, Expression v, Expression common) in MatrixFactors())
        {
            foreach (Expression outer in new Expression[] { K(2), K(-3), Q })
            {
                foreach (bool leftCommon in new[] { true, false })
                {
                    Expression cu = leftCommon ? M(common, u) : M(u, common);
                    Expression cv = leftCommon ? M(common, v) : M(v, common);
                    foreach (Expression source in new[]
                    {
                        Add(M(outer, cu), M(outer, cv)),
                        Sub(M(outer, cu), M(outer, cv)),
                        Add(M(cu, outer), M(outer, cv)),
                        Add(Expression.Negate(M(outer, cu)), M(outer, cv)),
                        Sub(Expression.Negate(M(outer, cu)), M(outer, cv)),
                    })
                    {
                        foreach (Expression input in new Expression[] { source, Bind(source) })
                        {
                            cases++;
                            // Both engines with the sign convention before the decision of §45.1: the path of the switched-off engine
                            // reads the place of the lone signs.
                            Expression once = LoneSignHistory.Run(() => S(input));
                            // A pair of opposite sum factors belongs to F3 (§34.7): it keeps the historical result of one call.
                            (Expression reference, int calls) = LoneSignHistory.Run(() => name.StartsWith("F3", StringComparison.Ordinal) ? (Historical(() => S(input)), 1) : HistoricalFixedPoint(input));
                            string label = $"{name}, outer {Text(outer)}: {Text(input)}";
                            if (!StrictlyEqual(reference, once))
                            {
                                // Mission M2 (H): the only accepted difference is an improvement, a fixed point the historical engine never
                                // reaches because it stops on an unfactored coefficient; counted and pinned below.
                                Assert.IsTrue(LoneSignHistory.Run(() => IsImprovement(reference, once)), $"{label}: {Text(Body(once))} against {Text(Body(reference))}");
                                improved.Add(label);
                            }

                            if (!name.StartsWith("F3", StringComparison.Ordinal)) Assert.IsTrue(LoneSignHistory.Run(() => StrictlyEqual(once, S(once))), "not a fixed point: " + label);
                            AssertSameBits(reference, once, label);

                            // The current convention: the same result, its sign carried by the constant.
                            Expression current = S(input);
                            if (Body(once) is ConstantExpression { Value: 0.0 })
                            {
                                // Opposite sums cancel: the sign of the zero is that of the coefficient written outside, not a convention.
                                Assert.IsTrue(Body(current) is ConstantExpression { Value: 0.0 }, label);
                            }
                            else
                            {
                                Assert.IsTrue(StrictlyEqual(S(once), current), $"{label}: {Text(Body(current))} against {Text(Body(S(once)))}");
                                if (!name.StartsWith("F3", StringComparison.Ordinal)) Assert.IsTrue(StrictlyEqual(current, S(current)), "not a fixed point: " + label);
                                AssertSameBits(once, current, label);
                            }

                            if (calls > 1) lifted++;
                        }
                    }
                }
            }
        }

        Assert.AreEqual(660, cases);
        Assert.IsTrue(lifted > 100, $"only {lifted} multi-pass cases of the switched-off engine in the matrix");
        Assert.AreEqual(ImprovedMatrixCases, improved.Count, "improved cases: " + string.Join(" | ", improved));
    }

    /// <summary>
    /// The matrix cases whose historical fixed point keeps an unfactored coefficient and that mission M2 (H) factors: the 34 cases of the
    /// factor kind "product" whose common factor <c>y</c> the extraction did not reach (a bound product the canonical order moved away
    /// from the left, <c>2 * ((a * (x * y)) + (b * (y * (1 + x))))</c>, and the commuted placements), each now a fixed point with the
    /// same bits on every sample.
    /// </summary>
    private const int ImprovedMatrixCases = 34;

    /// <summary>
    /// Whether <paramref name="once"/> improves on the historical fixed point <paramref name="reference"/>: a fixed point of the engine with
    /// strictly fewer nodes (a common factor the historical engine left in its coefficient).
    /// </summary>
    /// <param name="reference">The historical fixed point.</param>
    /// <param name="once">The result of one call.</param>
    /// <returns><see langword="true"/> for an improvement.</returns>
    private static bool IsImprovement(Expression reference, Expression once)
        => StrictlyEqual(once, S(once)) && CountNodes(Body(once)) < CountNodes(Body(reference));

    /// <summary>Counts the nodes of a tree (tests only, small trees).</summary>
    /// <param name="expression">The tree.</param>
    /// <returns>The number of nodes.</returns>
    private static int CountNodes(Expression expression) => expression switch
    {
        BinaryExpression binary => 1 + CountNodes(binary.Left) + CountNodes(binary.Right),
        UnaryExpression unary => 1 + CountNodes(unary.Operand),
        MethodCallExpression call => 1 + call.Arguments.Sum(CountNodes),
        _ => 1,
    };

    /// <summary>
    /// Nested common factors are extracted level by level, at most <see cref="ExpressionSimplifier.CoefficientExtractionDepth"/>
    /// levels in one call: four nested factors give the fixed point in one call; a deeper product keeps its deepest factorings for
    /// the next call, and both engines reach the same fixed point.
    /// </summary>
    [TestMethod]
    public void NestedCommonFactors_AreBoundedByTheExtractionDepth()
    {
        ParameterExpression[] f = Enumerable.Range(1, 7).Select(i => Expression.Parameter(typeof(double), "f" + i)).ToArray();
        Expression Nested(int depth, Expression tail) => Enumerable.Range(0, depth).Reverse().Aggregate(tail, (acc, i) => M(f[i], acc));

#pragma warning disable MSTEST0032 // Pins the value of a constant on purpose.
        Assert.AreEqual(4, ExpressionSimplifier.CoefficientExtractionDepth);
#pragma warning restore MSTEST0032
        for (int depth = 1; depth <= 7; depth++)
        {
            Expression source = Add(M(K(2), Nested(depth, Add(K(1), X))), M(K(2), Nested(depth, Add(K(1), Y))));
            (Expression reference, int historicalCalls) = HistoricalFixedPoint(source);
            Expression current = S(source);
            int calls = 1;
            while (!StrictlyEqual(current, S(current)) && calls < 8)
            {
                current = S(current);
                calls++;
            }

            Assert.IsTrue(StrictlyEqual(reference, current), $"depth {depth}: {Text(current)} against {Text(reference)}");
            Assert.IsTrue(calls <= historicalCalls, $"depth {depth}: {calls} calls against {historicalCalls}");
            if (depth <= ExpressionSimplifier.CoefficientExtractionDepth) Assert.AreEqual(1, calls, $"depth {depth}");
        }
    }
    /// <summary>
    /// The limit of K that the extraction keeps (§34.4): a residual coefficient whose terms are not atomic (a call) is not canonicalized
    /// by <c>CanonicalizeFactoredCoefficient</c>, as on <c>master</c> (<c>2 * sin(x) + 2 * (1 + sin(x))</c> needs two calls there). The
    /// extraction removes one call from the path to the fixed point and reaches the same fixed point; it does not lift K's bound.
    /// </summary>
    [TestMethod]
    public void NonAtomicResidues_KeepTheLimitOfK()
    {
        Expression call = Expression.Call(Truncate, X);
        Expression master = Add(M(K(2), call), M(K(2), Add(K(1), call)));

        // Mission M1 (KM): the inert call is now a composite term of K, finished in one call; the historical limit holds with KM off.
        Assert.AreEqual("2 * (1 + (2 * Math.Truncate(x)))", Text(S(master)));
        Assert.IsTrue(StrictlyEqual(S(master), S(S(master))), "KM: a fixed point in one call");
        ExpressionSimplifier.CompositeCoefficientTermsDisabled = true;
        try
        {
            Assert.IsTrue(HistoricalFixedPoint(master).Calls > 1, "the limit of K on master");
            Assert.IsTrue(StrictlyEqual(Historical(() => S(master)), S(master)), "K's own limit is unchanged");
        }
        finally
        {
            ExpressionSimplifier.CompositeCoefficientTermsDisabled = false;
        }

        Expression source = Add(M(K(2), M(Y, call)), M(K(2), M(Y, Add(K(1), call))));
        (Expression reference, int historicalCalls) = HistoricalFixedPoint(source);
        Expression current = S(source);
        int calls = 1;
        while (!StrictlyEqual(current, S(current)) && calls < 8)
        {
            current = S(current);
            calls++;
        }

        Assert.IsTrue(StrictlyEqual(reference, current), $"{Text(current)} against {Text(reference)}");
        Assert.IsTrue(calls < historicalCalls, $"{calls} calls against {historicalCalls}");
    }

    // ---------------------------------------------------------------- Admission, progression and priority

    /// <summary>
    /// The pairs outside the admission keep the result of the switched-off engine: two coefficients that are not products (counted as no
    /// attempt, left to K), a <see cref="decimal"/> pair (never admitted), coefficients without a further common factor (counted as
    /// refusals).
    /// </summary>
    [TestMethod]
    public void PairsOutsideTheAdmission_KeepTheHistoricalResult()
    {
        ParameterExpression m = Expression.Parameter(typeof(decimal), "m"), n = Expression.Parameter(typeof(decimal), "n"), p = Expression.Parameter(typeof(decimal), "p");
        Expression decimalPair = Expression.Add(Expression.Multiply(Expression.Constant(2m), Expression.Multiply(p, Expression.Add(Expression.Constant(1m), m))), Expression.Multiply(Expression.Constant(2m), Expression.Multiply(p, Expression.Add(Expression.Constant(1m), n))));
        Expression sums = Add(M(K(2), Add(A, Expression.Call(Truncate, Y))), M(K(2), Add(B, Expression.Call(Truncate, Y))));
        foreach (Expression source in new[]
        {
            sums,
            Add(M(K(2), M(A, Add(K(1), X))), M(K(2), M(B, Add(K(1), Y)))),
            decimalPair,
        })
        {
            Expression branch = S(source);
            Expression reference = Historical(() => S(source));
            Assert.IsTrue(StrictlyEqual(reference, branch), $"{Text(source)}: {Text(branch)} against {Text(reference)}");
            Assert.AreEqual(0, Count(() => S(source)).CoefficientExtractions, Text(source));
        }

        // A pair past ExtractionNodes keeps the historical coefficient: no attempt, the result of the switched-off engine.
        Expression wideU = Enumerable.Range(0, 9).Aggregate((Expression)A, (sum, i) => Add(sum, Expression.Parameter(typeof(double), "u" + i)));
        Expression wideV = Enumerable.Range(0, 9).Aggregate((Expression)B, (sum, i) => Add(sum, Expression.Parameter(typeof(double), "v" + i)));
        Expression wide = Add(M(K(2), M(Y, wideU)), M(K(2), M(Y, wideV)));
        Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(M(Y, wideU), M(Y, wideV), out _));
        Assert.IsTrue(StrictlyEqual(Historical(() => S(wide)), S(wide)), Text(S(wide)));
        Assert.AreEqual(0, Count(() => S(wide)).CoefficientExtractionAttempts, "a pair past the size bound");
        Expression narrow = Add(M(K(2), M(Y, Add(A, X))), M(K(2), M(Y, Add(B, X))));
        Assert.IsTrue(ExpressionSimplifier.HasFewExtractionNodes(M(Y, Add(A, X)), M(Y, Add(B, X)), out int visited) && visited == 10);
        Assert.IsTrue(Count(() => S(narrow)).CoefficientExtractions > 0, "a pair within the size bound");

        Assert.AreEqual(0, Count(() => S(decimalPair)).CoefficientExtractionAttempts, "decimal is never admitted");

        // Under the permissive policy the decimal products are admitted by the effect gate, so the rule runs: the extraction still
        // refuses the pair (its operators throw on overflow) and keeps the switched-off result.
        var permissive = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None };
        Expression permissiveResult = new ExpressionSimplifier { Options = permissive }.Simplify(decimalPair);
        Assert.IsTrue(StrictlyEqual(Historical(() => new ExpressionSimplifier { Options = permissive }.Simplify(decimalPair)), permissiveResult), Text(permissiveResult));
        Assert.AreEqual(0, Count(() => new ExpressionSimplifier { Options = permissive }.Simplify(decimalPair)).CoefficientExtractionAttempts, "decimal under the permissive policy");
        Assert.AreEqual(0, Count(() => S(sums)).CoefficientExtractionAttempts, "no product coefficient");
        SimplificationMetadataStatistics unrelated = Count(() => S(Add(M(K(2), M(A, Add(K(1), X))), M(K(2), M(B, Add(K(1), Y))))));
        Assert.IsTrue(unrelated.CoefficientExtractionAttempts > 0 && unrelated.CoefficientExtractionRefusals == unrelated.CoefficientExtractionAttempts);
    }

    /// <summary>
    /// The progression of §34.5: a constant 1 is never a factor that a nested extraction meets again (AUD-03: <c>y - 1</c> never gives
    /// <c>(y - 1) * 1</c>), and the factors <c>1</c>, <c>-1</c> and <c>0</c>, identical factors, products of products and factors present
    /// several times give the fixed point of the switched-off engine, each a fixed point.
    /// </summary>
    [TestMethod]
    public void Progression_NeverMeetsTheSamePairAgain()
    {
        Assert.AreEqual("-1 + y", Text(S(Sub(Y, K(1)))));
        Assert.AreEqual("z * (-1 + y)", Text(S(M(Z, Sub(Y, K(1))))));
        foreach (Expression source in new[]
        {
            Add(M(K(2), M(Y, K(1))), M(K(2), M(Y, Add(K(1), X)))),
            Add(M(K(2), M(Y, K(-1))), M(K(2), M(Y, Add(K(1), X)))),
            Add(M(K(2), M(Y, K(0))), M(K(2), M(Y, Add(K(1), X)))),
            Add(M(K(2), M(Y, Add(K(1), X))), M(K(2), M(Y, Add(K(1), X)))),
            Sub(M(K(2), M(Y, Add(K(1), X))), M(K(2), M(Y, Add(K(1), X)))),
            Add(M(K(2), M(M(Y, Z), Add(K(1), X))), M(K(2), M(M(Y, Z), Add(K(1), A)))),
            Add(M(K(2), M(Y, M(Y, Add(K(1), X)))), M(K(2), M(Y, M(Y, Add(K(1), A))))),
            Add(M(K(2), M(Y, Sub(Y, K(1)))), M(K(2), M(Y, Sub(K(1), Y)))),
            Add(M(K(2), Y), M(K(2), M(Y, Add(A, B)))),
            Sub(M(K(2), Y), M(K(2), M(Y, Add(A, B)))),
            Add(M(K(2), Add(A, B)), M(K(2), M(Y, Add(A, B)))),
            Add(M(K(2), Sub(Y, K(1))), M(K(2), M(Z, Sub(Y, K(1))))),
            Add(M(K(-3), M(Z, X)), M(K(-3), M(Z, Add(K(1), X)))),
        })
        {
            foreach (Expression input in new Expression[] { source, Bind(source) })
            {
                Expression once = S(input);
                (Expression reference, _) = HistoricalFixedPoint(input);
                Assert.IsTrue(StrictlyEqual(reference, once), $"{Text(input)}: {Text(Body(once))} against {Text(Body(reference))}");
                Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(input));
            }
        }
    }

    /// <summary>
    /// The priority of the comparisons (§34.6): the extraction is the rule of the coefficient, so its first equal pair of factors wins
    /// as at the next call: two products whose factors are all equal give the doubled product, several common factors are extracted in
    /// the order of the rule's comparisons, constant coefficients are folded, opposite admitted coefficients are factored by their
    /// magnitude (SIGN-P1), and the cancellation of identical coefficients gives <c>0</c>.
    /// </summary>
    [TestMethod]
    public void ComparisonPriority_IsTheRulesOwn()
    {
        Expression[] sources =
        [
            Add(M(K(2), M(Y, Add(A, X))), M(K(2), M(Y, Add(A, X)))),
            Add(M(K(2), M(Y, M(Z, Add(K(1), A)))), M(K(2), M(Z, M(Y, Add(K(1), B))))),
            Add(M(K(2), M(K(3), Add(K(1), A))), M(K(2), M(K(5), Add(K(1), A)))),
            Add(M(K(2), M(K(-3), M(Y, Add(K(1), A)))), M(K(2), M(K(3), M(Y, Add(K(1), B))))),
            Add(M(K(2), M(Y, Add(K(1), A))), M(K(2), M(Add(K(1), A), Y))),
            Sub(M(K(2), M(Y, Add(K(1), A))), M(K(2), M(Add(K(1), A), Y))),
            Add(M(K(2), M(Y, Sub(A, X))), M(K(2), M(Y, Sub(X, A)))),
        ];
        foreach (Expression source in sources)
        {
            foreach (Expression input in new Expression[] { source, Bind(source) })
            {
                Expression once = S(input);
                (Expression reference, _) = HistoricalFixedPoint(input);
                // Mission M2 (H): the free y * z of the second pair, which the historical engine kept in two terms at its fixed point
                // (2 * ((y * (z * (1 + a))) + (z * (y * (1 + b))))), is factored: the only accepted difference, an improvement.
                bool improvement = !StrictlyEqual(reference, once) && IsImprovement(reference, once) && ReferenceEquals(input, source) && source == sources[1];
                Assert.IsTrue(StrictlyEqual(reference, once) || improvement, $"{Text(input)}: {Text(Body(once))} against {Text(Body(reference))}");
                Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(input));
                AssertSameBits(reference, once, Text(input));
            }
        }
    }

    /// <summary>
    /// F3 keeps its pairs (§34.7): a sum of products of opposite sum factors is merged by F3 as on <c>master</c>, and the dual and
    /// historical placements of P1 keep their results; homonymous free parameters are never related.
    /// </summary>
    [TestMethod]
    public void F3AndP1_KeepTheirResults()
    {
        ParameterExpression otherX = Expression.Parameter(typeof(double), "x");
        foreach (Expression source in new[]
        {
            Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(Y, X))),
            Add(M(K(2), M(Z, Sub(X, Y))), M(K(2), M(Z, Sub(Y, X)))),
            Add(M(K(-2), X), M(K(2), Add(K(1), X))),
            Add(M(K(2), M(Z, Sub(X, Y))), M(K(2), M(Z, Sub(Y, otherX)))),
        })
        {
            Expression once = S(source);
            (Expression reference, _) = HistoricalFixedPoint(source);
            Assert.IsTrue(StrictlyEqual(reference, once), $"{Text(source)}: {Text(once)} against {Text(reference)}");
            Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(source));
        }

        Assert.AreEqual("4 * ((0 - x) + y)", Text(S(Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(Y, X))))));
    }

    // ---------------------------------------------------------------- Exactness

    /// <summary>
    /// The integer types compute the same ring element: the source, the result of one call and the historical second call agree on
    /// every sample, the minimal and maximal values and wrapping products included.
    /// </summary>
    [TestMethod]
    public void IntegerTypes_ComputeTheSameRingElement()
    {
        Check<int>([2, -3, int.MaxValue], [0, 1, -1, 2, 12345, int.MaxValue, int.MinValue, int.MaxValue / 2 + 1]);
        Check<long>([2L, -3L, long.MaxValue], [0L, 1L, -1L, 3L, 98765L, long.MaxValue, long.MinValue, long.MaxValue / 3 + 1]);
        Check<short>([2, -3, short.MaxValue], [0, 1, -1, 2, 123, short.MaxValue, short.MinValue, 16384]);

        static void Check<T>(T[] coefficients, T[] samples)
            where T : struct
        {
            ParameterExpression u = Expression.Parameter(typeof(T), "u"), v = Expression.Parameter(typeof(T), "v"), w = Expression.Parameter(typeof(T), "w");
            foreach (T coefficient in coefficients)
            {
                Expression c = Expression.Constant(coefficient, typeof(T));
                Expression one = Expression.Constant(Convert.ChangeType(1, typeof(T)), typeof(T));
                foreach (Expression body in new[]
                {
                    Expression.Subtract(Expression.Multiply(c, Expression.Multiply(w, Expression.Add(one, u))), Expression.Multiply(c, Expression.Multiply(w, u))),
                    Expression.Add(Expression.Multiply(c, Expression.Multiply(w, Expression.Add(one, u))), Expression.Multiply(c, Expression.Multiply(w, Expression.Add(v, u)))),
                })
                {
                    var source = Expression.Lambda(body, u, v, w);
                    var result = (LambdaExpression)S(source);
                    Assert.IsTrue(StrictlyEqual(result, S(result)), Text(result));
                    Assert.IsTrue(Count(() => S(source)).CoefficientExtractions > 0, Text(body));
                    var historical = (LambdaExpression)Historical(() => S(S(source)));
                    Assert.IsTrue(StrictlyEqual(historical, result), $"{Text(result)} against {Text(historical)}");
                    Delegate expected = source.Compile(), actual = result.Compile();
                    foreach (T a in samples)
                    {
                        foreach (T b in samples)
                        {
                            foreach (T d in samples)
                            {
                                Assert.AreEqual(expected.DynamicInvoke(a, b, d), actual.DynamicInvoke(a, b, d), $"{Text(body)} -> {Text(result)} at {a}, {b}, {d}");
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// The floating-point types: the result of one call computes the bits of the historical fixed point on every special sample
    /// (subnormals, signed zeros, epsilon, extreme values, overflow, absorption, <c>NaN</c>, infinities). Against the source it takes the
    /// latitude of the historical factoring (S3): the reassociation and the cancellation <c>t - t</c> of the symbolic contract.
    /// </summary>
    [TestMethod]
    public void FloatingPointTypes_ComputeTheBitsOfTheHistoricalFixedPoint()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        foreach (Expression source in new[]
        {
            Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X))),
            Sub(M(K(1e300), M(Z, Add(K(1), X))), M(K(1e300), M(Z, X))),
            Add(M(K(double.Epsilon), M(Y, Add(A, X))), M(K(double.Epsilon), M(Y, Add(B, X)))),
            Add(M(K(2), M(Y, Div(A, X))), M(K(2), M(Y, Div(B, X)))),
            Add(M(K(-0.5), M(Y, Sub(K(1e308), X))), M(K(-0.5), M(Y, Add(K(1e308), X)))),
        })
        {
            // The convention before the decision of §45.1 on both sides, then the current one: the same bits.
            Expression once = LoneSignHistory.Run(() => S(Bind(source)));
            (Expression reference, int calls) = LoneSignHistory.Run(() => HistoricalFixedPoint(Bind(source)));
            Assert.IsTrue(calls > 1, Text(source));
            Assert.IsTrue(StrictlyEqual(reference, once), $"{Text(source)}: {Text(Body(once))} against {Text(Body(reference))}");
            AssertSameBits(reference, once, Text(source));
            Expression current = S(Bind(source));
            Assert.IsTrue(StrictlyEqual(current, S(current)), Text(Body(current)));
            AssertSameBits(reference, current, Text(source));
        }

        // float: the same decision and the same bits as the historical fixed point.
        ParameterExpression f = Expression.Parameter(typeof(float), "f"), g = Expression.Parameter(typeof(float), "g");
        Expression two = Expression.Constant(2f);
        var floatSource = Expression.Lambda(Expression.Subtract(Expression.Multiply(two, Expression.Multiply(g, Expression.Add(Expression.Constant(1f), f))), Expression.Multiply(two, Expression.Multiply(g, f))), f, g);
        var floatResult = (LambdaExpression)S(floatSource);
        Assert.AreEqual("2f * g", Text(floatResult.Body));
        Assert.IsTrue(StrictlyEqual(Historical(() => S(S(floatSource))), floatResult));
    }

    /// <summary>
    /// Under every <c>NaN</c> policy and the permissive one, one call gives the fixed point of the switched-off engine under the same
    /// policy: a <c>NaN</c> common factor, a <c>NaN</c> in a factor, opposite infinities and a zero coefficient; the decision of the
    /// <c>NaN</c> fold is not bypassed.
    /// </summary>
    [TestMethod]
    public void NaNPolicies_GiveTheFixedPointOfTheSwitchedOffEngine()
    {
        ExpressionSimplifierOptions[] policies =
        [
            ExpressionSimplifierOptions.Default,
            new() { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical },
            new() { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical, TrustPolicy = ExpressionTrustPolicy.TrustDeclarations },
            new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive },
            new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None },
        ];
        Expression[] sources =
        [
            Add(M(K(2), M(Add(K(double.NaN), Y), Add(K(1), X))), M(K(2), M(Add(K(double.NaN), Y), Add(K(1), A)))),
            Add(M(K(2), M(Y, Add(K(double.NaN), X))), M(K(2), M(Y, Add(K(1), A)))),
            Sub(M(K(2), M(Y, Add(K(double.PositiveInfinity), X))), M(K(2), M(Y, Add(K(double.NegativeInfinity), X)))),
            Add(M(K(2), M(Y, M(K(0), X))), M(K(2), M(Y, Add(K(1), A)))),
            Add(M(K(2), M(Y, Div(X, A))), M(K(2), M(Y, Add(K(double.NaN), Div(X, A))))),
        ];
        foreach (ExpressionSimplifierOptions policy in policies)
        {
            foreach (Expression source in sources)
            {
                foreach (bool bound in new[] { false, true })
                {
                    Expression input = bound ? Bind(source) : source;
                    Expression once = new ExpressionSimplifier { Options = policy }.Simplify(input);
                    (Expression reference, _) = HistoricalFixedPoint(input, e => new ExpressionSimplifier { Options = policy }.Simplify(e));
                    string label = $"{policy.NaNFoldingMode}/{policy.TrustPolicy}/{policy.AggressiveSimplification} {(bound ? "bound" : "free")} {Text(source)}";
                    Assert.IsTrue(StrictlyEqual(Body(reference), Body(once)), $"{label}: {Text(Body(once))} against {Text(Body(reference))}");
                    if (bound) AssertSameBits(reference, once, label);
                }
            }
        }
    }

    // ---------------------------------------------------------------- Effects, policies and derived simplifiers

    /// <summary>
    /// Effects: a pair whose factors hold a call, an observable getter, an assignment or a throwing integer division never reaches the
    /// rule (the effect gate), so nothing is extracted and the result, values, exceptions and evaluation log are those of the
    /// switched-off engine.
    /// </summary>
    [TestMethod]
    public void EffectfulFactors_AreNeverExtracted()
    {
        var log = new List<string>();
        Expression Logged(string name, Expression value)
            => Expression.Block(Expression.Call(Expression.Constant(log), typeof(List<string>).GetMethod(nameof(List<string>.Add))!, Expression.Constant(name)), value);

        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        Expression two = Expression.Constant(2);
        Expression[] sources =
        [
            Add(M(K(2), M(Logged("y", Y), Add(K(1), X))), M(K(2), M(Logged("y", Y), Add(K(1), A)))),
            Add(M(K(2), M(Y, Logged("x", Add(K(1), X)))), M(K(2), M(Y, Add(K(1), A)))),
            Expression.Lambda(Expression.Add(Expression.Multiply(two, Expression.Multiply(Expression.Divide(i, j), Expression.Add(Expression.Constant(1), i))), Expression.Multiply(two, Expression.Multiply(Expression.Divide(i, j), Expression.Add(Expression.Constant(1), j)))), i, j),
        ];
        foreach (Expression source in sources)
        {
            Expression branch = S(source);
            Expression reference = Historical(() => S(source));
            Assert.IsTrue(StrictlyEqual(reference, branch), $"{Text(source)}: {Text(branch)} against {Text(reference)}");
            Assert.AreEqual(0, Count(() => S(source)).CoefficientExtractionAttempts, Text(source));
        }

        // The evaluation log of the logged pair is the source's.
        var compiled = (Func<double, double, double, double>)Expression.Lambda(Body(S(Expression.Lambda(sources[0], A, X, Y))), A, X, Y).Compile();
        compiled(1, 2, 3);
        CollectionAssert.AreEqual(new[] { "y", "y" }, log);
    }

    /// <summary>A value whose equality is user code.</summary>
    private sealed class UserEquality
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj) => ReferenceEquals(this, obj);

        /// <inheritdoc/>
        public override int GetHashCode() => 1;
    }

    /// <summary>The carrier of an opaque value: <c>Math.Truncate((value as double?) ?? 1)</c>, inert, evaluating to 1.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The carrier.</returns>
    private static Expression Carrier(object value)
        => Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), K(1)));

    /// <summary>
    /// The user-code guard of DUAL, OCE-I and SIGN-P1: an operation of the public comparer (historical policy) whose input holds a value
    /// with a user equality keeps the historical result and counts a suspension; a simplification (algebraic policy) is not suspended by
    /// that equality, only by a value whose conversion may run user code.
    /// </summary>
    [TestMethod]
    public void UserCodeGuard_KeepsTheHistoricalResultWhereUserCodeIsReachable()
    {
        Expression Pair(object value) => Add(Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X))), Carrier(value));

        Expression guarded = Pair(new UserEquality());
        Assert.AreEqual(Historical(() => Text(HistoricalComparisonPolicy.Simplify(guarded))), Text(HistoricalComparisonPolicy.Simplify(guarded)));
        SimplificationMetadataStatistics historical = Count(() => HistoricalComparisonPolicy.Simplify(Pair(new UserEquality())));
        Assert.AreEqual(0, historical.CoefficientExtractions);
        Assert.IsTrue(historical.CoefficientExtractionSuspensions > 0);

        // Algebraic policy: the user equality is never called, the extraction applies; a numeric-like value suspends it.
        StringAssert.StartsWith(Text(S(guarded)), "(2 * z) + ");
        Assert.AreEqual(Historical(() => Text(S(Pair(new System.Numerics.BigInteger(5))))), Text(S(Pair(new System.Numerics.BigInteger(5)))));
        Assert.IsTrue(Count(() => S(Pair(new System.Numerics.BigInteger(5)))).CoefficientExtractionSuspensions > 0);
    }

    /// <summary>A value whose equality is user code and counts its calls.</summary>
    private sealed class CountingEquality
    {
        /// <summary>The number of calls of <see cref="Equals(object?)"/> on this thread.</summary>
        [ThreadStatic]
        public static int Calls;

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            Calls++;
            return ReferenceEquals(this, obj);
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 1;
    }

    /// <summary>
    /// The comparisons of the extraction are the rule's, under the relation of the running operation (D1g): an algebraic
    /// simplification of a pair whose coefficients hold values with a user equality calls none of them, extraction on; an operation of
    /// the public comparer (historical policy) is suspended by the guard before any comparison of the rule, so it calls user code exactly
    /// as the switched-off engine does.
    /// </summary>
    [TestMethod]
    public void UserEquality_IsNeverCalledByTheExtraction()
    {
        // Inside the coefficients, the carrier (a coalescing conversion) is a node the admission walk does not count (review R2): the
        // pair keeps the historical result, and no user equality runs.
        Expression Inside() => Sub(M(K(2), M(Z, Add(K(1), Carrier(new CountingEquality())))), M(K(2), M(Z, Carrier(new CountingEquality()))));

        // Next to an extracted pair, in the same operation.
        Expression Beside() => Add(Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X))), Add(Carrier(new CountingEquality()), Carrier(new CountingEquality())));

        CountingEquality.Calls = 0;
        SimplificationMetadataStatistics inside = Count(() => S(Inside()));
        Assert.AreEqual(0, CountingEquality.Calls, "algebraic simplification, carriers inside");
        Assert.AreEqual(0, inside.CoefficientExtractions, "a coefficient holding a conversion is refused");
        Assert.IsTrue(inside.CoefficientExtractionSizeRefusals > 0);
        Expression insideSource = Inside();
        Assert.IsTrue(StrictlyEqual(Historical(() => S(insideSource)), S(insideSource)));

        CountingEquality.Calls = 0;
        SimplificationMetadataStatistics beside = Count(() => S(Beside()));
        Assert.AreEqual(0, CountingEquality.Calls, "algebraic simplification, carriers beside");
        Assert.IsTrue(beside.CoefficientExtractions > 0, "the pair is extracted");

        foreach (Expression guarded in new[] { Inside(), Beside() })
        {
            CountingEquality.Calls = 0;
            Expression reference = Historical(() => HistoricalComparisonPolicy.Simplify(guarded));
            int referenceCalls = CountingEquality.Calls;
            CountingEquality.Calls = 0;
            Expression branch = HistoricalComparisonPolicy.Simplify(guarded);
            Assert.AreEqual(referenceCalls, CountingEquality.Calls, "historical policy");
            Assert.IsTrue(StrictlyEqual(reference, branch), $"{Text(branch)} against {Text(reference)}");
        }
    }

    /// <summary>
    /// Nothing is prepared again (§34.4): the extraction calls the rule on the prepared coefficients, so a call that finishes the pair
    /// in one call traces no more transformation visits than the switched-off engine's first call, which leaves it unfinished.
    /// </summary>
    [TestMethod]
    public void Extraction_PreparesNothingAgain()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        foreach (Expression source in new[]
        {
            Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X))),
            Add(M(K(2), M(Y, Add(A, B))), M(K(2), M(Y, Add(X, Z)))),
            Add(M(K(2), M(Y, M(Z, Add(K(1), A)))), M(K(2), M(Y, M(Z, Add(K(1), B))))),
        })
        {
            SimplificationMetadataStatistics runs = Count(() => S(source));
            long ruleRuns = runs.CoefficientExtractions + runs.CoefficientExtractionRefusals;
            Assert.IsTrue(Enters(source) <= Historical(() => Enters(source)) + ruleRuns, $"{Text(source)}: {Enters(source)} against {Historical(() => Enters(source))} + {ruleRuns}");
        }

        static long Enters(Expression source)
        {
            var collector = new ExpressionTraceCollector();
            using (ExpressionTransformTracing.Begin(collector))
            {
                S(source);
            }

            return collector.GetEvents().LongCount(e => e.Kind == ExpressionTransformEventKind.TransformEnter);
        }
    }

    /// <summary>A derived simplifier without override.</summary>
    private sealed class DerivedSimplifier : ExpressionSimplifier
    {
    }

    /// <summary>A derived simplifier observing <see cref="ExpressionSimplifier.PrepareExpression"/> and its finalization.</summary>
    private sealed class ObservingSimplifier : ExpressionSimplifier
    {
        /// <summary>The number of preparations and finalizations observed.</summary>
        public int Calls;

        /// <inheritdoc/>
        protected override Expression PrepareExpression(Expression e)
        {
            Calls++;
            return base.PrepareExpression(e);
        }

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            Calls++;
            return base.FinalizeExpression(e, parameters);
        }
    }

    /// <summary>
    /// Derived simplifiers keep the historical rules (<c>StabilizesRebuiltForms</c>), whether or not they observe the preparation and
    /// the finalization: their results and their hook sequences are those of the switched-off engine, and nothing is counted.
    /// </summary>
    [TestMethod]
    public void DerivedSimplifiers_KeepTheHistoricalRules()
    {
        Expression[] sources =
        [
            Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X))),
            Add(M(K(2), M(Y, Add(A, B))), M(K(2), M(Y, Add(X, Z)))),
        ];
        foreach (Expression source in sources)
        {
            Assert.IsTrue(StrictlyEqual(Historical(() => new DerivedSimplifier().Simplify(source)), new DerivedSimplifier().Simplify(source)), Text(source));
            var observing = new ObservingSimplifier();
            var historicalObserving = new ObservingSimplifier();
            Expression branch = observing.Simplify(source);
            Expression reference = Historical(() => historicalObserving.Simplify(source));
            Assert.IsTrue(StrictlyEqual(reference, branch), Text(source));
            Assert.AreEqual(historicalObserving.Calls, observing.Calls, Text(source));
            Assert.AreEqual(0, Count(() => new DerivedSimplifier().Simplify(source)).CoefficientExtractionAttempts);
        }
    }

    // ---------------------------------------------------------------- Comparer, counters and switch

    /// <summary>
    /// The public comparer sees the finished coefficient in its own simplifications: the three placements of P3-A are equal to
    /// <c>2 * z</c> and to each other, with equal hash codes, and every placement is equal to its simplification.
    /// </summary>
    [TestMethod]
    public void Comparer_EqualsAndHashesTheFinishedForms()
    {
        Expression zx = M(Z, X), zOnePlusX = M(Z, Add(K(1), X));
        Expression[] placements =
        [
            Add(M(K(-2), zx), M(K(2), zOnePlusX)),
            Add(Expression.Negate(M(K(2), zx)), M(K(2), zOnePlusX)),
            Sub(M(K(2), zOnePlusX), M(K(2), zx)),
            M(K(2), Z),
        ];
        ExpressionComparer comparer = ExpressionComparer.Default;
        foreach (Expression left in placements)
        {
            Assert.IsTrue(comparer.Equals(left, S(left)), Text(left));
            foreach (Expression right in placements)
            {
                Assert.AreEqual(comparer.Equals(left, right), comparer.Equals(right, left), $"{Text(left)} / {Text(right)}");
                if (comparer.Equals(left, right)) Assert.AreEqual(comparer.GetHashCode(left), comparer.GetHashCode(right), $"{Text(left)} / {Text(right)}");
            }
        }
    }

    /// <summary>
    /// The counters (opt-in, <see cref="SimplificationMetadataStatistics"/>) and the switch: one attempt and one extraction for a
    /// P3-A pair; with the switch on, no attempt and the historical result.
    /// </summary>
    [TestMethod]
    public void CountersAndSwitch_ReportTheExtraction()
    {
        Expression source = Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X)));
        SimplificationMetadataStatistics counted = Count(() => S(source));
        Assert.AreEqual(1, counted.CoefficientExtractions);
        Assert.AreEqual(counted.CoefficientExtractionAttempts, counted.CoefficientExtractions + counted.CoefficientExtractionRefusals + counted.CoefficientExtractionSuspensions + counted.CoefficientExtractionF3Refusals);
        Assert.IsTrue(counted.CoefficientExtractionAdmissionVisits > 0);
        Assert.AreEqual(0, Historical(() => Count(() => S(source))).CoefficientExtractionAttempts);
        Assert.AreEqual("2 * ((0 - (z * x)) + (z * (1 + x)))", Historical(() => Text(S(source))));
        Assert.IsFalse(ExpressionSimplifier.FactoredCoefficientExtractionDisabled);

        // The refusals are told apart: size (a 42-node pair), domain (no product), F3 (opposite sum factors).
        Expression wideU = Enumerable.Range(0, 9).Aggregate((Expression)A, (sum, i) => Add(sum, Expression.Parameter(typeof(double), "u" + i)));
        Expression wideV = Enumerable.Range(0, 9).Aggregate((Expression)B, (sum, i) => Add(sum, Expression.Parameter(typeof(double), "v" + i)));
        Assert.IsTrue(Count(() => S(Add(M(K(2), M(Y, wideU)), M(K(2), M(Y, wideV))))).CoefficientExtractionSizeRefusals > 0, "size");
        Assert.IsTrue(Count(() => S(Add(M(K(2), Add(A, Expression.Call(Truncate, Y))), M(K(2), Add(B, Expression.Call(Truncate, Y)))))).CoefficientExtractionDomainRefusals > 0, "domain");
        Assert.IsTrue(Count(() => S(Sub(M(K(2), M(Y, Add(K(1), X))), M(K(2), M(Y, Sub(K(-1), X)))))).CoefficientExtractionF3Refusals > 0, "F3");
    }

    // ---------------------------------------------------------------- Review of PR #737 (R1 to R5)

    /// <summary>The events of one traced simplification (standard or detailed level).</summary>
    /// <param name="source">The source.</param>
    /// <param name="detail">The level.</param>
    /// <param name="simplifier">The simplifier, a new built-in one by default.</param>
    /// <returns>The result and the events.</returns>
    private static (Expression Result, ExpressionTransformEvent[] Events) Traced(Expression source, ExpressionTraceDetail detail = ExpressionTraceDetail.Standard, ExpressionSimplifier? simplifier = null)
    {
        var collector = new ExpressionTraceCollector();
        Expression result;
        using (ExpressionTransformTracing.Begin(collector, detail))
        {
            result = (simplifier ?? new ExpressionSimplifier()).Simplify(source);
        }

        return (result, collector.GetEvents());
    }

    /// <summary>The identifiers of the treatments whose input is formatted as <paramref name="text"/>.</summary>
    /// <param name="events">The events.</param>
    /// <param name="text">The formatted input.</param>
    /// <returns>The operation identifiers.</returns>
    private static long[] TreatmentsOf(ExpressionTransformEvent[] events, string text)
        => events.Where(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.Input is not null && Text(e.Input) == text).Select(e => e.OperationId).ToArray();

    /// <summary>
    /// Review R1 (AGENTS.md rule 13): the extraction opens a treatment of the coefficient node in the active trace, attributed to the
    /// rule it runs, nested under the outer factoring (the outer rule is the requesting rule), and closed; the comparisons of the rule
    /// nest under it. P3-A (a difference), P3-B (a sum) and a nested extraction (three levels, each one a treatment nested in the
    /// previous one).
    /// </summary>
    [TestMethod]
    public void Trace_OpensATreatmentPerExtraction()
    {
        foreach ((Expression source, string coefficient, string rule, string outerRule) in new (Expression, string, string, string)[]
        {
            (Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X))), "(z * (1 + x)) - (z * x)", "SubstractionOfEqualsElements", "SubstractionOfEqualsElements"),
            (Add(M(K(2), M(Y, Add(A, B))), M(K(2), M(Y, Add(X, Z)))), "(y * (a + b)) + (y * (x + z))", "AdditionOfEqualsElements", "AdditionOfEqualsElements"),
        })
        {
            (Expression result, ExpressionTransformEvent[] events) = Traced(source);
            Assert.IsTrue(StrictlyEqual(S(source), result), "tracing changed the result of " + Text(source));
            long[] treatments = TreatmentsOf(events, coefficient);
            Assert.AreEqual(1, treatments.Length, $"{Text(source)}: one treatment of {coefficient}");
            long id = treatments[0];
            ExpressionTransformEvent enter = events.Single(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.OperationId == id);
            Assert.AreEqual(outerRule, enter.Rule?.Method.Name, "the requesting rule is the outer factoring");
            ExpressionTransformEvent applied = events.Single(e => e.Kind == ExpressionTransformEventKind.RuleApplied && e.OperationId == id);
            Assert.AreEqual(rule, applied.Rule?.Method.Name);
            Assert.IsNotNull(applied.Output);
            ExpressionTransformEvent exit = events.Single(e => e.Kind == ExpressionTransformEventKind.TransformExit && e.OperationId == id);
            Assert.AreEqual(ExpressionTransformOutcome.RuleApplied, exit.Outcome);
            Assert.IsTrue(enter.Sequence < applied.Sequence && applied.Sequence < exit.Sequence);
            Assert.IsTrue(events.Any(e => e.OperationId == enter.ParentOperationId && e.Kind == ExpressionTransformEventKind.TransformEnter), "nested under an open treatment");
        }

        // P3-B: the comparisons of the rule simplify the sum candidates in treatments nested under the extraction.
        (_, ExpressionTransformEvent[] sumEvents) = Traced(Add(M(K(2), M(Y, Add(A, B))), M(K(2), M(Y, Add(X, Z)))));
        long sumId = TreatmentsOf(sumEvents, "(y * (a + b)) + (y * (x + z))")[0];
        ExpressionTransformEvent sumEnter = sumEvents.Single(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.OperationId == sumId);
        ExpressionTransformEvent sumExit = sumEvents.Single(e => e.Kind == ExpressionTransformEventKind.TransformExit && e.OperationId == sumId);
        foreach (ExpressionTransformEvent inside in sumEvents.Where(e => e.Sequence > sumEnter.Sequence && e.Sequence < sumExit.Sequence))
        {
            Assert.IsTrue(inside.OperationId == sumId || inside.Depth > sumEnter.Depth, $"{inside.Kind} of treatment {inside.OperationId} escapes the extraction");
        }

        // Three nested levels: each extraction treatment is opened while the previous one runs its rule.
        ParameterExpression f1 = Expression.Parameter(typeof(double), "f1"), f2 = Expression.Parameter(typeof(double), "f2"), f3 = Expression.Parameter(typeof(double), "f3");
        Expression Nested(string tail) => M(f1, M(f2, M(f3, Add(K(1), Expression.Parameter(typeof(double), tail)))));
        (Expression nestedResult, ExpressionTransformEvent[] nestedEvents) = Traced(Add(M(K(2), Nested("u")), M(K(2), Nested("v"))));
        Assert.AreEqual("2 * (f1 * (f2 * (f3 * (2 + (u + v)))))", Text(nestedResult));
        long level1 = TreatmentsOf(nestedEvents, "(f1 * (f2 * (f3 * (1 + u)))) + (f1 * (f2 * (f3 * (1 + v))))").Single();
        long level2 = TreatmentsOf(nestedEvents, "(f2 * (f3 * (1 + u))) + (f2 * (f3 * (1 + v)))").Single();
        long level3 = TreatmentsOf(nestedEvents, "(f3 * (1 + u)) + (f3 * (1 + v))").Single();
        Assert.AreEqual(level1, nestedEvents.Single(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.OperationId == level2).ParentOperationId);
        Assert.AreEqual(level2, nestedEvents.Single(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.OperationId == level3).ParentOperationId);
    }

    /// <summary>
    /// Review R1: a rule that finds no common factor closes its treatment unchanged (declined; at the detailed level a rejection
    /// event names the rule); the result, the counters, the user calls and the work of a simplification are the same traced and
    /// untraced.
    /// </summary>
    [TestMethod]
    public void Trace_RecordsRefusalsAndChangesNothing()
    {
        Expression refused = Add(M(K(2), M(A, Add(K(1), X))), M(K(2), M(B, Add(K(1), Y))));
        (_, ExpressionTransformEvent[] events) = Traced(refused, ExpressionTraceDetail.Detailed);
        long id = TreatmentsOf(events, "(a * (1 + x)) + (b * (1 + y))").First();
        Assert.IsFalse(events.Any(e => e.Kind == ExpressionTransformEventKind.RuleApplied && e.OperationId == id));
        Assert.IsTrue(events.Any(e => e.Kind == ExpressionTransformEventKind.RuleRejected && e.OperationId == id && e.Rule?.Method.Name == "AdditionOfEqualsElements" && e.Rejection == ExpressionRuleRejection.Declined));
        Assert.AreEqual(ExpressionTransformOutcome.Unchanged, events.Single(e => e.Kind == ExpressionTransformEventKind.TransformExit && e.OperationId == id).Outcome);

        foreach (Expression source in new[]
        {
            refused,
            Sub(M(K(2), M(Z, Add(K(1), Carrier(new CountingEquality())))), M(K(2), M(Z, Carrier(new CountingEquality())))),
            Add(M(K(2), M(Y, M(Z, Add(K(1), A)))), M(K(2), M(Y, M(Z, Add(K(1), B))))),
        })
        {
            CountingEquality.Calls = 0;
            SimplificationMetadataStatistics untraced = Count(() => S(source));
            Expression plain = S(source);
            int untracedCalls = CountingEquality.Calls;
            CountingEquality.Calls = 0;
            SimplificationMetadataStatistics traced = Count(() => Traced(source));
            Expression tracedResult = Traced(source).Result;
            Assert.IsTrue(StrictlyEqual(plain, tracedResult), Text(source));
            Assert.AreEqual(untracedCalls, CountingEquality.Calls, "user calls");
            Assert.AreEqual(untraced.CoefficientExtractionAttempts, traced.CoefficientExtractionAttempts);
            Assert.AreEqual(untraced.CoefficientExtractions, traced.CoefficientExtractions);
            Assert.AreEqual(untraced.CoefficientExtractionAdmissionVisits, traced.CoefficientExtractionAdmissionVisits);
            Assert.AreEqual(untraced.ProbeComparisons, traced.ProbeComparisons);
            Assert.AreEqual(untraced.ComparerSimplifications, traced.ComparerSimplifications);
            Assert.AreEqual(MinimalBudget(source, transform: true), MinimalBudget(source, transform: true, traced: true), "transformation visits");
            Assert.AreEqual(MinimalBudget(source, transform: false), MinimalBudget(source, transform: false, traced: true), "structural visits");
        }
    }

    /// <summary>
    /// Review R1: an exception leaving the rule (a budget refusal inside the extraction) is recorded as the failure of the extraction's
    /// treatment, the trace stays usable, and the extraction depth is restored: the next simplification finishes as before.
    /// </summary>
    [TestMethod]
    public void Trace_RecordsFailuresAndRestoresTheContext()
    {
        Expression source = Add(M(K(2), M(Y, Add(A, B))), M(K(2), M(Y, Add(X, Z))));
        int budget = MinimalBudget(source, transform: true);
        bool found = false;
        for (int limit = budget - 1; limit > 0 && !found; limit--)
        {
            var collector = new ExpressionTraceCollector();
            using (ExpressionTransformTracing.Begin(collector))
            {
                Assert.ThrowsExactly<ExpressionResourceLimitException>(() => new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxTransformVisits = limit }).Simplify(source));
            }

            ExpressionTransformEvent[] events = collector.GetEvents();
            long[] treatments = TreatmentsOf(events, "(y * (a + b)) + (y * (x + z))");
            found = treatments.Any(id => events.Any(e => e.Kind == ExpressionTransformEventKind.TransformFailed && e.OperationId == id));
        }

        Assert.IsTrue(found, "no budget refuses inside the extraction");
        Assert.AreEqual("2 * (y * (a + (b + (x + z))))", Text(Traced(source).Result));
        Assert.AreEqual("2 * (y * (a + (b + (x + z))))", Text(S(source)));
    }

    /// <summary>Finds the smallest transformation (or structural) budget under which <paramref name="source"/> is simplified.</summary>
    /// <param name="source">The source.</param>
    /// <param name="transform">Whether the transformation budget is searched (otherwise the structural one).</param>
    /// <param name="traced">Whether the simplification runs inside a tracing scope.</param>
    /// <param name="disabled">Whether the extraction is switched off.</param>
    /// <returns>The minimal budget.</returns>
    private static int MinimalBudget(Expression source, bool transform, bool traced = false, bool disabled = false)
    {
        int low = 0, high = 1 << 24;
        while (low + 1 < high)
        {
            int middle = (low + high) / 2;
            ExpressionResourceLimits limits = transform ? ExpressionResourceLimits.Unlimited with { MaxTransformVisits = middle } : ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = middle };
            try
            {
                Run(() =>
                {
                    if (!traced) return new ExpressionSimplifier(limits).Simplify(source);
                    using (ExpressionTransformTracing.Begin(new ExpressionTraceCollector()))
                    {
                        return new ExpressionSimplifier(limits).Simplify(source);
                    }
                });
                high = middle;
            }
            catch (ExpressionResourceLimitException)
            {
                low = middle;
            }
        }

        return high;

        // Mission M2: only the extraction is switched off, so the measured difference is the extraction's own work (K's walk runs in both).
        Expression Run(Func<Expression> action) => disabled ? Historical(action, keepsCompletion: true) : action();
    }

    /// <summary>
    /// Review R2: the walk counts every node of the pair, descendants of a call included. A static call of a runtime method is crossed
    /// and its arguments counted (<c>y * Sin(a + x)</c> is six nodes, not three); a call whose arguments exceed the bound, a conversion,
    /// a conditional, an instance call and a member read refuse the pair; a DAG argument counts its occurrences.
    /// </summary>
    [TestMethod]
    public void AdmissionWalk_CountsTheDescendantsOfCalls()
    {
        MethodInfo sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;
        Assert.IsTrue(ExpressionSimplifier.HasFewExtractionNodes(M(Y, Expression.Call(sin, Add(A, X))), M(Y, Expression.Call(sin, Add(B, X))), out int visited));
        Assert.AreEqual(12, visited);

        Expression big = Enumerable.Range(0, 20).Aggregate((Expression)A, (sum, i) => Add(sum, Expression.Parameter(typeof(double), "g" + i)));
        Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(M(Y, Expression.Call(sin, big)), M(Y, Expression.Call(sin, B)), out visited));
        Assert.IsTrue(visited <= ExpressionSimplifier.ExtractionNodes + 1);

        Expression dag = X;
        for (int i = 0; i < 6; i++) dag = Add(dag, dag);
        Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(M(Y, Expression.Call(sin, dag)), M(Y, B), out _), "a DAG argument counts its occurrences");

        ParameterExpression i32 = Expression.Parameter(typeof(int), "i");
        foreach (Expression composite in new Expression[]
        {
            Expression.Convert(i32, typeof(double)),
            Expression.Condition(Expression.Constant(true), A, B),
            Expression.Call(Expression.Constant(1.5), typeof(double).GetMethod(nameof(double.CompareTo), [typeof(double)])!, A) is var instance ? Expression.Convert(instance, typeof(double)) : A,
            Expression.Property(Expression.Constant(new Holder()), nameof(Holder.Value)),
        })
        {
            Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(M(Y, composite), M(Y, B), out _), composite.NodeType.ToString());
        }

        // End to end: a pair of calls within the bound is extracted, a pair of large arguments keeps the historical result.
        Expression smallPair = Add(M(K(2), M(Y, Expression.Call(sin, Add(A, X)))), M(K(2), M(Y, Add(K(1), Expression.Call(sin, Add(A, X))))));
        Assert.IsTrue(Count(() => S(smallPair)).CoefficientExtractions > 0);
        Expression bigPair = Add(M(K(2), M(Y, Expression.Call(sin, big))), M(K(2), M(Y, Add(K(1), Expression.Call(sin, big)))));
        Assert.AreEqual(0, Count(() => S(bigPair)).CoefficientExtractions);
        Assert.IsTrue(StrictlyEqual(Historical(() => S(bigPair)), S(bigPair)));
    }

    /// <summary>
    /// The arbitrated exception of review R2 (solution B, §34.16): <c>p3callsame</c> n = 8, a refused chain of products of calls whose
    /// pairs pass or exceed the 32-node bound depending on the length of the call argument. <c>master</c> keeps a less factored fixed
    /// point in one call; the extraction factors the pairs within the bound, which brings the chain to K's non-atomic limit, and the
    /// fixed point is reached at the third call. Pinned: the number of calls, that the fixed point is the one <c>master</c> itself
    /// reaches from the first result (no new non-convergence mechanism: no cycle, a fixed point), and the values (reassociation only).
    /// </summary>
    [TestMethod]
    public void CallChainException_ReachesTheFixedPointMasterReachesFromTheFirstResult()
    {
        MethodInfo sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;
        ParameterExpression[] xs = Enumerable.Range(0, 8).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        Expression chain = Div(xs[0], Q);
        for (int k = 1; k <= 8; k++)
        {
            Expression call = Expression.Call(sin, xs.Take(Math.Min(k + 1, 8)).Cast<Expression>().Aggregate((a, b) => Add(a, b)));
            chain = Add(chain, Add(M(K(2), M(Y, Add(K(1), call))), M(K(2), M(Y, Add(K(2), call)))));
        }

        // Mission M2 (H): the merge of the pairs c * (sum) of the K coefficients reaches the fixed point at the second call; the engine
        // of M1 (the completion switched off) keeps the three calls arbitrated by R2.
        (Expression m1Current, int m1Calls) = WithoutCoefficientCommonFactors(() =>
        {
            Expression m1 = S(chain);
            int count = 1;
            while (!StrictlyEqual(m1, S(m1)) && count < 8)
            {
                m1 = S(m1);
                count++;
            }

            return (m1, count);
        });
        Assert.AreEqual(3, m1Calls, "the arbitrated exception needs three calls on the engine of M1");

        Expression once = S(chain);
        Expression current = once;
        int calls = 1;
        while (!StrictlyEqual(current, S(current)) && calls < 8)
        {
            current = S(current);
            calls++;
        }

        Assert.AreEqual(2, calls, "the arbitrated exception needs two calls");
        Assert.IsTrue(StrictlyEqual(m1Current, current), $"{Text(current)} against the fixed point of M1 {Text(m1Current)}");
        (Expression masterFromSource, int masterCalls) = HistoricalFixedPoint(chain);
        Assert.AreEqual(1, masterCalls, "master keeps its own fixed point in one call");
        (Expression masterFromFirst, _) = HistoricalFixedPoint(once);
        Assert.IsTrue(StrictlyEqual(masterFromFirst, current), $"{Text(current)} against master from the first result {Text(masterFromFirst)}");

        // Values: the forms compute the source up to the reassociation of the symbolic contract (S3), on moderate samples.
        var parameters = xs.Append(Q).Append(Y).ToArray();
        Delegate source = Expression.Lambda(chain, parameters).Compile(), result = Expression.Lambda(current, parameters).Compile(), master = Expression.Lambda(masterFromSource, parameters).Compile();
        var random = new Random(37);
        for (int sample = 0; sample < 50; sample++)
        {
            object[] values = parameters.Select(_ => (object)(random.NextDouble() * 4 - 2)).ToArray();
            double expected = (double)source.DynamicInvoke(values)!;
            foreach (Delegate tested in new[] { result, master })
            {
                double actual = (double)tested.DynamicInvoke(values)!;
                Assert.IsTrue(Math.Abs(actual - expected) <= 1e-12 * Math.Max(1, Math.Abs(expected)), $"{actual} against {expected}");
            }
        }
    }

    /// <summary>
    /// Mission M2 (H): a coefficient built from completed ones holds a term <c>c * (sum)</c> beside another term of the coefficient
    /// <c>c</c>, the pair the binary rule of the next call merged; the merge is done in the same call (stability <c>p3grow</c> n = 4, the
    /// multi-pass the completion alone introduced). With the completion switched off, the historical monomials stay, a fixed point too.
    /// </summary>
    [TestMethod]
    public void CoefficientPairsOfASum_AreMergedInOneCall()
    {
        ParameterExpression[] xs = Enumerable.Range(0, 4).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        ParameterExpression[] ys = Enumerable.Range(1, 4).Select(i => Expression.Parameter(typeof(double), "y" + i)).ToArray();
        Expression Grow(int k) => xs.Skip(1).Take(k).Cast<Expression>().Aggregate((a, b) => Add(a, b));
        Expression chain = Div(xs[0], Q);
        for (int k = 1; k <= 4; k++)
        {
            chain = Add(chain, Add(M(K(2), M(Y, Grow(Math.Min(k, 3)))), M(K(2), M(Y, Add(K(1), ys[k - 1])))));
        }

        Expression once = S(chain);
        Assert.AreEqual("(x0 / q) + (2 * (y * (2 + (y1 + (x2 + (y2 + (y3 + (y4 + (2 * (1 + (x2 + (x3 + (2 * x1)))))))))))))", Text(once));
        Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(once));
        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            S(chain);
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = null;
        }

        Assert.IsTrue(statistics.CoefficientSumPairMerges > 0);

        Expression historical = WithoutCoefficientCommonFactors(() => S(chain));
        Assert.AreEqual("(x0 / q) + (2 * (y * (4 + (y1 + (y2 + (y3 + (y4 + ((2 * x3) + ((3 * x2) + (4 * x1))))))))))", Text(historical));
        Assert.IsTrue(StrictlyEqual(historical, WithoutCoefficientCommonFactors(() => S(historical))));

        // Values: the two forms compute the source up to the reassociation of the symbolic contract (S3).
        var parameters = xs.Concat(ys).Append(Q).Append(Y).ToArray();
        Delegate source = Expression.Lambda(chain, parameters).Compile(), result = Expression.Lambda(once, parameters).Compile();
        var random = new Random(41);
        for (int sample = 0; sample < 50; sample++)
        {
            object[] values = parameters.Select(_ => (object)(random.NextDouble() * 4 - 2)).ToArray();
            double expected = (double)source.DynamicInvoke(values)!, actual = (double)result.DynamicInvoke(values)!;
            Assert.IsTrue(Math.Abs(actual - expected) <= 1e-12 * Math.Max(1, Math.Abs(expected)), $"{actual} against {expected}");
        }
    }

    /// <summary>
    /// Mission M2 (H, review R1): in the coefficient of a binary factoring, the residues of the common factor <c>y</c> merge into a term
    /// <c>2 * (x1 + (x2 + x3))</c> beside <c>2 * x5</c>, the pair the binary rule of the next call merged (stability <c>p3grow</c> n = 6): the
    /// global factoring of the coefficient merges it in the same call. With the completion switched off, the historical result needs the
    /// second call.
    /// </summary>
    [TestMethod]
    public void CoefficientPairsOfAResidueSum_AreMergedInOneCall()
    {
        ParameterExpression[] x = Enumerable.Range(0, 6).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        Expression Common() => Add(Add(x[1], x[2]), x[3]);
        Expression Holder(ParameterExpression last) => M(K(2), M(Y, Add(Common(), last)));
        Expression chain = Add(Add(Holder(x[4]), Holder(x[5])), Add(Holder(x[5]), K(2)));

        Expression once = S(chain);
        Assert.AreEqual("2 * (1 + (y * (x4 + (x1 + (x2 + (x3 + (2 * (x1 + (x2 + (x3 + x5))))))))))", Text(once));
        Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(once));

        Expression historical = WithoutCoefficientCommonFactors(() => S(chain));
        Assert.AreEqual("2 * (1 + ((y * (x1 + (x2 + (x3 + x5)))) + (y * (x4 + (x5 + ((2 * x1) + ((2 * x2) + (2 * x3))))))))", Text(historical));
        Assert.IsFalse(StrictlyEqual(historical, WithoutCoefficientCommonFactors(() => S(historical))), "the historical result is a fixed point");

        // Values: the form computes the source up to the reassociation of the symbolic contract (S3).
        var parameters = x.Skip(1).Append(Y).ToArray();
        Delegate source = Expression.Lambda(chain, parameters).Compile(), result = Expression.Lambda(once, parameters).Compile();
        var random = new Random(43);
        for (int sample = 0; sample < 50; sample++)
        {
            object[] values = parameters.Select(_ => (object)(random.NextDouble() * 4 - 2)).ToArray();
            double expected = (double)source.DynamicInvoke(values)!, actual = (double)result.DynamicInvoke(values)!;
            Assert.IsTrue(Math.Abs(actual - expected) <= 1e-12 * Math.Max(1, Math.Abs(expected)), $"{actual} against {expected}");
        }
    }

    /// <summary>
    /// Review R9 of #745 (stability family m2coef): <c>sum over i of 2*(b + yi) + 2*(c + yi)</c>. A completion of H that makes a whole
    /// coefficient a numeric multiple of a sum (the constant then folds into the product's) is withdrawn on the levels, so that the next
    /// level still shares the coefficient <c>2</c> with its terms, and given back at the root of the chain, whose sum is then factored as
    /// the next call factored it. Every size is a fixed point in one call, no larger than the fixed point of the engine without H, and
    /// computes the source's values; with H switched off nothing is withdrawn.
    /// </summary>
    [TestMethod]
    public void NumericMultiplesOfACoefficient_StayFactorableByTheEnclosingLevels()
    {
        ParameterExpression b = Expression.Parameter(typeof(double), "b"), c = Expression.Parameter(typeof(double), "c");
        foreach ((int n, string expected) in new[]
        {
            (2, "4 * (b + (y1 + (c + y2)))"),
            (4, "4 * (y1 + (y2 + (y3 + (y4 + (2 * (c + b))))))"),
            (8, "4 * (y1 + (y2 + (y3 + (y4 + (y5 + (y6 + (y7 + (y8 + (4 * (c + b))))))))))"),
            (3, null),
            (6, null),
        })
        {
            ParameterExpression[] ys = [.. Enumerable.Range(1, n).Select(i => Expression.Parameter(typeof(double), "y" + i))];
            Expression source = ys.SelectMany(y => new Expression[] { M(K(2), Add(b, y)), M(K(2), Add(c, y)) }).Aggregate(Add);
            var statistics = new FlattenAdmissionStatistics();
            ExpressionSimplifier.AdmissionStatistics = statistics;
            Expression once;
            try
            {
                once = S(source);
            }
            finally
            {
                ExpressionSimplifier.AdmissionStatistics = null;
            }

            if (expected is not null) Assert.AreEqual(expected, Text(once), "n = " + n);
            Assert.IsTrue(StrictlyEqual(once, S(once)), $"n = {n}: not a fixed point: {Text(once)}");
            Assert.IsTrue(statistics.CoefficientCompletionsWithdrawn > 0, "n = " + n);
            (Expression reference, _) = HistoricalFixedPoint(source);
            Assert.IsTrue(CountNodes(once) <= CountNodes(reference), $"n = {n}: {Text(once)} against {Text(reference)}");

            ParameterExpression[] all = [b, c, .. ys];
            Delegate left = Expression.Lambda(source, all).Compile(), right = Expression.Lambda(once, all).Compile();
            object[] sample = [.. all.Select((_, i) => (object)(0.75 * (i + 1) - 2.5))];
            double l = (double)left.DynamicInvoke(sample)!, r = (double)right.DynamicInvoke(sample)!;
            Assert.IsTrue(Math.Abs(l - r) <= 1e-12 * Math.Max(1, Math.Abs(l)), $"n = {n}: {l} against {r}");

            var historical = new FlattenAdmissionStatistics();
            ExpressionSimplifier.AdmissionStatistics = historical;
            try
            {
                WithoutCoefficientCommonFactors(() => S(source));
            }
            finally
            {
                ExpressionSimplifier.AdmissionStatistics = null;
            }

            Assert.AreEqual(0, historical.CoefficientCompletionsWithdrawn, "n = " + n);
        }
    }

    /// <summary>
    /// Review R9 of #745: a nested operation starts without the caller's withdrawn completion and gives it back when it closes, so a
    /// comparison run between the root's coefficient and the chain's boundary never makes the boundary miss it.
    /// </summary>
    [TestMethod]
    public void NestedOperations_KeepTheCallersWithdrawnCompletion()
    {
        FieldInfo slot = typeof(ExpressionSimplifier).GetField("t_withdrawnCompletion", BindingFlags.NonPublic | BindingFlags.Static)!;
        object? saved = slot.GetValue(null);
        try
        {
            (Expression, Expression)? callers = (X, Y);
            slot.SetValue(null, callers);
            using (ExpressionSimplifier.DetachComparisonMemo(retain: false))
            {
                Assert.IsNull(slot.GetValue(null));
                slot.SetValue(null, ((Expression, Expression)?)(Z, A));
            }

            Assert.AreEqual(callers, ((Expression, Expression)?)slot.GetValue(null));
        }
        finally
        {
            slot.SetValue(null, saved);
        }
    }

    /// <summary>
    /// Review R9 of #745 (stability family p3grow): <c>x0/q + sum over k of 2*(y*(x1 + … + x(k+1))) + 2*(y*(1 + yk))</c>. The inner sum
    /// of a pair the completion merges into <c>c * (sum)</c> is factored as the next call factored it as a chain (<c>2*x1 + 2*x2</c> in it
    /// gives <c>2*(x1 + x2)</c>): the fixed point comes after the second call, where it took a third, and computes the source's values.
    /// </summary>
    [TestMethod]
    public void PairMergedSums_AreFactoredAsChains()
    {
        foreach (int n in new[] { 6, 8 })
        {
            ParameterExpression[] xs = [.. Enumerable.Range(0, n).Select(i => Expression.Parameter(typeof(double), "x" + i))];
            ParameterExpression[] ys = [.. Enumerable.Range(1, n).Select(i => Expression.Parameter(typeof(double), "y" + i))];
            Expression source = Enumerable.Range(0, n).Select(k => Add(
                    M(K(2), M(Y, xs.Skip(1).Take(k + 1).Cast<Expression>().Aggregate(Add))),
                    M(K(2), M(Y, Add(K(1), ys[k])))))
                .Prepend(Div(xs[0], Q))
                .Aggregate(Add);
            Expression twice = S(S(source));
            Assert.IsTrue(StrictlyEqual(twice, S(twice)), $"n = {n}: not a fixed point after two calls: {Text(twice)}");

            ParameterExpression[] all = [Q, Y, .. xs, .. ys];
            Delegate left = Expression.Lambda(source, all).Compile(), right = Expression.Lambda(twice, all).Compile();
            object[] sample = [.. all.Select((_, i) => (object)(0.5 * (i + 1) - 3.25))];
            double l = (double)left.DynamicInvoke(sample)!, r = (double)right.DynamicInvoke(sample)!;
            Assert.IsTrue(Math.Abs(l - r) <= 1e-12 * Math.Max(1, Math.Abs(l)), $"n = {n}: {l} against {r}");
        }
    }

    /// <summary>
    /// Mission M2 (H): the merge of the pairs of a sum joins a term <c>c * (s)</c> only with the terms of the same numeric coefficient
    /// <c>c</c>, bit for bit: <c>2*(1 + x2) + 2*x1</c> merges into <c>2 * (1 + (x2 + x1))</c>, while <c>2*(1 + x2) + 3*x1</c> and
    /// <c>2*(1 + x2) + -2*x1</c> hold no pair, and a group of more than 16 inner terms is kept. Called directly (the engine reaches it with coefficients built by the completion only).
    /// </summary>
    [TestMethod]
    public void CoefficientPairsOfASum_JoinOnlyTheSameCoefficient()
    {
        MethodInfo merge = typeof(ExpressionSimplifier).GetMethod("MergeCoefficientPairsOfASum", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ParameterExpression x1 = Expression.Parameter(typeof(double), "x1"), x2 = Expression.Parameter(typeof(double), "x2");
        Expression Merge(Expression sum) => (Expression)merge.Invoke(new ExpressionSimplifier(), [sum, typeof(double)])!;

        Expression same = Add(M(K(2), Add(K(1), x2)), M(K(2), x1));
        Assert.AreEqual("2 * (1 + (x2 + x1))", Text(Merge(same)));
        Assert.IsNull(Merge(Add(M(K(2), Add(K(1), x2)), M(K(3), x1))), "a coefficient 3 joined the sum of the coefficient 2");
        Assert.IsNull(Merge(Add(M(K(2), Add(K(1), x2)), M(K(-2), x1))), "a coefficient -2 joined the sum of the coefficient 2");

        // A group of more than 16 inner terms stays as it is (two sums of nine terms of the coefficient 2): a shared sum is never expanded.
        Expression Nine(string prefix) => Enumerable.Range(1, 9).Select(i => (Expression)Expression.Parameter(typeof(double), prefix + i)).Aggregate(Add);
        Assert.IsNull(Merge(Add(M(K(2), Nine("a")), M(K(2), Nine("b")))), "a group of 18 inner terms was merged");
        Assert.IsNotNull(Merge(Add(M(K(2), Nine("a")), M(K(2), x1))), "a group of 10 inner terms was not merged");    }
    /// <summary>A holder of a mutable field (a member read refused by the walk).</summary>
    private sealed class Holder
    {
        /// <summary>Gets the value.</summary>
        public double Value { get; set; } = 1;
    }

    /// <summary>
    /// Review R3: the depth counts the levels of one factoring only. A simplification started while extractions run (a comparison of
    /// the rule, a public or re-entrant call) is independent and starts with the whole depth, so its result does not depend on the
    /// context: four nested levels give the same finished form at every depth, the public comparer gives the same answer and hash, and
    /// the forms the comparison memos store are those of a fresh simplification.
    /// </summary>
    [TestMethod]
    public void ExtractionDepth_DoesNotLeakIntoIndependentSimplifications()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        ParameterExpression[] f = Enumerable.Range(1, 4).Select(i => Expression.Parameter(typeof(double), "f" + i)).ToArray();
        ParameterExpression u = Expression.Parameter(typeof(double), "u"), v = Expression.Parameter(typeof(double), "v");
        Expression Nested(ParameterExpression tail) => Enumerable.Range(0, 4).Reverse().Aggregate((Expression)Add(K(1), tail), (acc, i) => M(f[i], acc));
        Expression deep = Add(M(K(2), Nested(u)), M(K(2), Nested(v)));
        Expression independent = S(deep);
        Assert.AreEqual("2 * (f1 * (f2 * (f3 * (f4 * (2 + (u + v))))))", Text(independent));
        ExpressionComparer comparer = ExpressionComparer.Default;
        Assert.IsTrue(comparer.Equals(deep, independent));
        int hash = comparer.GetHashCode(deep);
        foreach (int depth in new[] { 1, 3, ExpressionSimplifier.CoefficientExtractionDepth })
        {
            Assert.IsTrue(StrictlyEqual(independent, ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(depth, () => S(deep))), $"public call at depth {depth}");
            Assert.IsTrue(ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(depth, () => comparer.Equals(deep, independent)), $"comparer at depth {depth}");
            Assert.AreEqual(hash, ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(depth, () => comparer.GetHashCode(deep)), $"hash at depth {depth}");
            Assert.AreEqual(Text(HistoricalComparisonPolicy.Simplify(deep)), Text(ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(depth, () => HistoricalComparisonPolicy.Simplify(deep))), $"historical policy at depth {depth}");
        }

        // A memoized candidate: the comparer's simplification of a structural copy reuses the form of the first one, in both orders
        // of the contexts, and every form is the fresh one.
        Expression copy = Add(M(K(2), Nested(u)), M(K(2), Nested(v)));
        Assert.IsTrue(ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(3, () => comparer.Equals(Add(deep, A), Add(copy, A))));
        Assert.IsTrue(comparer.Equals(Add(deep, A), ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(3, () => S(Add(copy, A)))));
        Assert.IsTrue(ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(3, () => comparer.Equals(Add(independent, A), Add(deep, A))));

        // A simplification started inside an extraction is counted as one alternation, and the count is restored afterwards.
        SimplificationMetadataStatistics alternation = Count(() => ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(2, () => S(deep)));
        Assert.AreEqual(1, alternation.CoefficientExtractionMaxAlternation);
        Assert.AreEqual(0, Count(() => S(deep)).CoefficientExtractionMaxAlternation, "restored after the simplification");

        // The depth is restored after a budget refusal inside an extraction.
        var limited = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxTransformVisits = 40 });
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => limited.Simplify(deep));
        Assert.AreEqual(Text(independent), Text(S(deep)));
        Assert.AreEqual(Text(independent), Text(ExpressionSimplifier.RunAtCoefficientExtractionDepthForTesting(2, () => S(deep))));
    }

    /// <summary>
    /// Review R4: the admission walk is counted on the structural budget, exactly. On a pair the bound refuses (nothing else changes:
    /// same result as the switched-off engine), the minimal structural budget is the switched-off engine's plus the admission visits;
    /// the budget just below is refused cleanly and the instance remains usable.
    /// </summary>
    [TestMethod]
    public void AdmissionWalk_IsChargedOnTheStructuralBudget()
    {
        Expression wideU = Enumerable.Range(0, 9).Aggregate((Expression)A, (sum, i) => Add(sum, Expression.Parameter(typeof(double), "u" + i)));
        Expression wideV = Enumerable.Range(0, 9).Aggregate((Expression)B, (sum, i) => Add(sum, Expression.Parameter(typeof(double), "v" + i)));
        Expression wide = Add(M(K(2), M(Y, wideU)), M(K(2), M(Y, wideV)));
        Assert.IsTrue(StrictlyEqual(Historical(() => S(wide)), S(wide)));
        int with = MinimalBudget(wide, transform: false);
        int without = MinimalBudget(wide, transform: false, disabled: true);
        long admission = Count(() => new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = with }).Simplify(wide)).CoefficientExtractionAdmissionVisits;
        Assert.IsTrue(admission > 0);
        Assert.AreEqual(without + admission, with, "the walk is the only structural work added");
        Assert.AreEqual(MinimalBudget(wide, transform: true, disabled: true), MinimalBudget(wide, transform: true), "no transformation visit on a refused pair");

        var limited = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = with - 1 });
        ExpressionResourceLimitException refusal = Assert.ThrowsExactly<ExpressionResourceLimitException>(() => limited.Simplify(wide));
        Assert.AreEqual(ExpressionResourceLimitKind.StructuralWork, refusal.Kind);
        Assert.IsTrue(StrictlyEqual(S(wide), new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = with }).Simplify(wide)));

        // An extracted pair adds one transformation visit per run of the rule, and its comparisons.
        Expression extracted = Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X)));
        Assert.IsTrue(MinimalBudget(extracted, transform: true) > 0);
    }
}
