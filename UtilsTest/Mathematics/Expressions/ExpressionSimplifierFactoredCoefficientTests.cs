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

    /// <summary>Runs <paramref name="action"/> with the extraction switched off on this thread.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    internal static T Historical<T>(Func<T> action)
    {
        bool previous = ExpressionSimplifier.FactoredCoefficientExtractionDisabled;
        ExpressionSimplifier.FactoredCoefficientExtractionDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.FactoredCoefficientExtractionDisabled = previous;
        }
    }

    /// <summary>The fixed point of the switched-off engine, and the number of calls it took (at most eight).</summary>
    /// <param name="source">The source.</param>
    /// <param name="simplify">The simplification, the built-in one by default.</param>
    /// <returns>The fixed point and the number of calls.</returns>
    private static (Expression FixedPoint, int Calls) HistoricalFixedPoint(Expression source, Func<Expression, Expression>? simplify = null)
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
        });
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
                            Expression once = S(input);
                            // A pair of opposite sum factors belongs to F3 (§34.7): it keeps the historical result of one call.
                            (Expression reference, int calls) = name.StartsWith("F3", StringComparison.Ordinal) ? (Historical(() => S(input)), 1) : HistoricalFixedPoint(input);
                            string label = $"{name}, outer {Text(outer)}: {Text(input)}";
                            Assert.IsTrue(StrictlyEqual(reference, once), $"{label}: {Text(Body(once))} against {Text(Body(reference))}");
                            if (!name.StartsWith("F3", StringComparison.Ordinal)) Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + label);
                            AssertSameBits(reference, once, label);
                            if (calls > 1) lifted++;
                        }
                    }
                }
            }
        }

        Assert.AreEqual(660, cases);
        Assert.IsTrue(lifted > 100, $"only {lifted} multi-pass cases of the switched-off engine in the matrix");
    }

    /// <summary>
    /// Nested common factors are extracted level by level, at most <see cref="ExpressionSimplifier.CoefficientExtractionDepth"/>
    /// levels in one call: four nested factors give the fixed point in one call; a deeper product keeps its deepest factorings for
    /// the next call, and both engines reach the same fixed point.
    /// </summary>
    [TestMethod]
    public void NestedCommonFactors_AreBoundedByTheExtractionDepth()
    {
        static Expression Nested(int depth, Expression tail)
            => Enumerable.Range(1, depth).Reverse().Aggregate(tail, (acc, i) => M(Expression.Parameter(typeof(double), "f" + i), acc));

        Assert.AreEqual(4, ExpressionSimplifier.CoefficientExtractionDepth);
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
        Assert.IsTrue(HistoricalFixedPoint(master).Calls > 1, "the limit of K on master");
        Assert.IsTrue(StrictlyEqual(Historical(() => S(master)), S(master)), "K's own limit is unchanged");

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
        foreach (Expression source in new[]
        {
            Add(M(K(2), M(Y, Add(A, X))), M(K(2), M(Y, Add(A, X)))),
            Add(M(K(2), M(Y, M(Z, Add(K(1), A)))), M(K(2), M(Z, M(Y, Add(K(1), B))))),
            Add(M(K(2), M(K(3), Add(K(1), A))), M(K(2), M(K(5), Add(K(1), A)))),
            Add(M(K(2), M(K(-3), M(Y, Add(K(1), A)))), M(K(2), M(K(3), M(Y, Add(K(1), B))))),
            Add(M(K(2), M(Y, Add(K(1), A))), M(K(2), M(Add(K(1), A), Y))),
            Sub(M(K(2), M(Y, Add(K(1), A))), M(K(2), M(Add(K(1), A), Y))),
            Add(M(K(2), M(Y, Sub(A, X))), M(K(2), M(Y, Sub(X, A)))),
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
        foreach (Expression source in new[]
        {
            Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X))),
            Sub(M(K(1e300), M(Z, Add(K(1), X))), M(K(1e300), M(Z, X))),
            Add(M(K(double.Epsilon), M(Y, Add(A, X))), M(K(double.Epsilon), M(Y, Add(B, X)))),
            Add(M(K(2), M(Y, Div(A, X))), M(K(2), M(Y, Div(B, X)))),
            Add(M(K(-0.5), M(Y, Sub(K(1e308), X))), M(K(-0.5), M(Y, Add(K(1e308), X)))),
        })
        {
            Expression once = S(Bind(source));
            (Expression reference, int calls) = HistoricalFixedPoint(Bind(source));
            Assert.IsTrue(calls > 1, Text(source));
            Assert.IsTrue(StrictlyEqual(reference, once), $"{Text(source)}: {Text(Body(once))} against {Text(Body(reference))}");
            AssertSameBits(reference, once, Text(source));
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
        Expression Source() => Sub(M(K(2), M(Z, Add(K(1), Carrier(new CountingEquality())))), M(K(2), M(Z, Carrier(new CountingEquality()))));

        CountingEquality.Calls = 0;
        SimplificationMetadataStatistics algebraic = Count(() => S(Source()));
        Assert.AreEqual(0, CountingEquality.Calls, "algebraic simplification");
        Assert.IsTrue(algebraic.CoefficientExtractions > 0, "the pair is extracted");

        Expression guarded = Source();
        CountingEquality.Calls = 0;
        Expression reference = Historical(() => HistoricalComparisonPolicy.Simplify(guarded));
        int referenceCalls = CountingEquality.Calls;
        CountingEquality.Calls = 0;
        Expression branch = HistoricalComparisonPolicy.Simplify(guarded);
        Assert.AreEqual(referenceCalls, CountingEquality.Calls, "historical policy");
        Assert.IsTrue(StrictlyEqual(reference, branch), $"{Text(branch)} against {Text(reference)}");
    }

    /// <summary>
    /// Nothing is prepared again (§34.4): the extraction calls the rule on the prepared coefficients, so a call that finishes the pair
    /// in one call traces no more transformation visits than the switched-off engine's first call, which leaves it unfinished.
    /// </summary>
    [TestMethod]
    public void Extraction_PreparesNothingAgain()
    {
        foreach (Expression source in new[]
        {
            Sub(M(K(2), M(Z, Add(K(1), X))), M(K(2), M(Z, X))),
            Add(M(K(2), M(Y, Add(A, B))), M(K(2), M(Y, Add(X, Z)))),
            Add(M(K(2), M(Y, M(Z, Add(K(1), A)))), M(K(2), M(Y, M(Z, Add(K(1), B))))),
        })
        {
            Assert.IsTrue(Enters(source) <= Historical(() => Enters(source)), $"{Text(source)}: {Enters(source)} against {Historical(() => Enters(source))}");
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
        Assert.AreEqual(counted.CoefficientExtractionAttempts, counted.CoefficientExtractions + counted.CoefficientExtractionRefusals + counted.CoefficientExtractionSuspensions);
        Assert.AreEqual(0, Historical(() => Count(() => S(source))).CoefficientExtractionAttempts);
        Assert.AreEqual("2 * ((0 - (z * x)) + (z * (1 + x)))", Historical(() => Text(S(source))));
        Assert.IsFalse(ExpressionSimplifier.FactoredCoefficientExtractionDisabled);
    }
}
