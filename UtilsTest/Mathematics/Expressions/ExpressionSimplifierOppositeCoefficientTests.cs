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
/// The binary factoring of two products whose admitted direct coefficients are opposite (mission SIGN-P1,
/// <c>docs/expressions/SimplifierFlatten.md</c> §33): <c>(-c * u) + (c * v)</c> meets the factoring of the historical difference
/// <c>(c * v) - (c * u)</c>, whatever the placement of the sign.
/// </summary>
/// <remarks>
/// <para>
/// The oracle of every positive case is the engine itself on the historical placement of the same value: the negation
/// <c>-(c * u) + (c * v)</c>, which <c>AdditionWithNegate</c> turns into the difference factored by <c>SubstractionOfEqualsElements</c>.
/// Both placements must give the same structure, a fixed point, and the values of that historical result bit for bit. The negative
/// cases (a pair outside the admitted domain, a pair a historical rule or F3 owns) must give the result of the engine with the
/// factoring switched off (<see cref="ExpressionSimplifier.OppositeCoefficientFactoringDisabled"/>).
/// </para>
/// <para>
/// Fixed points and equalities are decided by a strict structural comparison (<see cref="ExpressionComparer.StructuralEqualsRaw"/> and
/// the formatted text), never by <see cref="ExpressionComparer.Default"/>.
/// </para>
/// </remarks>
[TestClass]
public class ExpressionSimplifierOppositeCoefficientTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, X, Y, Z];
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary>The sample points (a, x, y, z), extreme and special values included.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, 1.5, -2.25, 3.75],
        [-5.5, -7.0, 11.0, 0.125],
        [0.0, -0.0, 1e308, -1e308],
        [double.Epsilon, -double.Epsilon, 1e-300, double.MaxValue],
        [2.0, 2.0, -2.0, 0.1],
        [1e16, 1.0, -1e16, 3.0],
        [double.PositiveInfinity, 1.0, double.NaN, -0.5],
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

    /// <summary>Runs <paramref name="action"/> with the factoring of opposite coefficients switched off on this thread.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    internal static T Historical<T>(Func<T> action)
    {
        bool previous = ExpressionSimplifier.OppositeCoefficientFactoringDisabled;
        ExpressionSimplifier.OppositeCoefficientFactoringDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.OppositeCoefficientFactoringDisabled = previous;
        }
    }

    /// <summary>Counts the factorings and suspensions of one action on this thread.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The counters.</returns>
    private static (long Factorings, long Suspensions) Count(Action action)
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

        return (statistics.OppositeCoefficientFactorings, statistics.OppositeCoefficientSuspensions);
    }

    /// <summary>Asserts that two <see cref="double"/> trees over <see cref="Parameters"/> compute the same bits (or two <c>NaN</c>).</summary>
    /// <param name="expected">The reference tree.</param>
    /// <param name="actual">The tested tree.</param>
    /// <param name="label">The label of the case.</param>
    private static void AssertSameBits(Expression expected, Expression actual, string label)
    {
        var e = (Func<double, double, double, double, double>)Expression.Lambda(Body(expected), Parameters).Compile();
        var a = (Func<double, double, double, double, double>)Expression.Lambda(Body(actual), Parameters).Compile();
        foreach (double[] sample in Samples)
        {
            double x = e(sample[0], sample[1], sample[2], sample[3]), y = a(sample[0], sample[1], sample[2], sample[3]);
            if (double.IsNaN(x) && double.IsNaN(y)) continue;
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(x), BitConverter.DoubleToInt64Bits(y), $"{label} at {string.Join(", ", sample)}: {x} against {y}");
        }
    }

    /// <summary>
    /// Asserts that the dual placement gives, in one call, free and bound, the result of the historical negated placement: the
    /// same structure, a fixed point, the same bits.
    /// </summary>
    /// <param name="dual">The sum with the sign carried by a coefficient.</param>
    /// <param name="negated">The same value with the sign carried by a negation node.</param>
    /// <param name="expected">The expected text, or <see langword="null"/> to check only the agreement.</param>
    private static void AssertMeetsTheHistoricalFactoring(Expression dual, Expression negated, string? expected = null)
    {
        foreach (bool bound in new[] { false, true })
        {
            Expression result = S(bound ? Bind(dual) : dual);
            Expression reference = S(bound ? Bind(negated) : negated);
            string label = (bound ? "bound " : "free ") + Text(dual);
            Assert.IsTrue(StrictlyEqual(Body(reference), Body(result)), $"{label}: {Text(Body(result))} against {Text(Body(reference))}");
            Assert.IsTrue(StrictlyEqual(result, S(result)), "not a fixed point: " + label);
            if (expected is not null) Assert.AreEqual(expected, Text(Body(result)), label);
            AssertSameBits(reference, result, label);
        }
    }

    // ---------------------------------------------------------------- The corrected behavior

    /// <summary>
    /// The three historical sources of §32.7 and the placements of the coefficient: every one gives <c>2</c> in one call; with the
    /// factoring switched off the dual source keeps the unfactored form of <c>master</c> <c>98f6ec48</c>.
    /// </summary>
    [TestMethod]
    public void OppositeCoefficients_AreFactoredInEveryPlacement()
    {
        Expression onePlusX = Add(K(1), X);
        Expression negated = Add(Expression.Negate(M(K(2), X)), M(K(2), onePlusX));
        AssertMeetsTheHistoricalFactoring(Add(M(K(-2), X), M(K(2), onePlusX)), negated, "2");
        AssertMeetsTheHistoricalFactoring(Add(M(X, K(-2)), M(K(2), onePlusX)), negated, "2");
        AssertMeetsTheHistoricalFactoring(Add(M(K(-2), X), M(onePlusX, K(2))), negated, "2");
        AssertMeetsTheHistoricalFactoring(Add(M(X, K(-2)), M(onePlusX, K(2))), negated, "2");
        AssertMeetsTheHistoricalFactoring(Add(M(K(2), onePlusX), M(K(-2), X)), negated, "2");
        AssertMeetsTheHistoricalFactoring(Add(M(onePlusX, K(2)), M(X, K(-2))), negated, "2");
        Assert.AreEqual("2", Text(S(Sub(M(K(2), onePlusX), M(K(2), X)))));

        // The historical engine, kept next to the corrected one.
        Assert.AreEqual("(-2 * x) + (2 * (1 + x))", Historical(() => Text(S(Add(M(K(-2), X), M(K(2), onePlusX))))));
        LoneSignHistory.Run(() => Assert.AreEqual("2", Historical(() => Text(S(negated)))));
        Assert.AreEqual("(-2 * x) + (2 * (1 + x))", Historical(() => Text(S(negated))));
    }

    /// <summary>The factor kinds of the permanent matrix: a name and the factories of the negative and the positive factor.</summary>
    /// <returns>The kinds.</returns>
    private static IEnumerable<(string Name, Func<Expression> U, Func<Expression> V)> FactorKinds()
    {
        yield return ("parameters", () => X, () => Y);
        yield return ("parameter and sum", () => X, () => Add(K(1), X));
        yield return ("sums", () => Add(X, Y), () => Add(X, Z));
        yield return ("mixed sums", () => Sub(X, Y), () => Sub(Z, Y));
        yield return ("products", () => M(X, Y), () => M(X, Z));
        yield return ("parameter and product", () => X, () => M(X, Y));
        yield return ("quotients", () => Expression.Divide(X, Y), () => Expression.Divide(Z, Y));
        yield return ("quotient and sum", () => Expression.Divide(X, Y), () => Add(K(1), Expression.Divide(X, Y)));
        yield return ("power and parameter", () => Expression.Power(X, K(2)), () => Z);
        yield return ("call and sum", () => Expression.Call(Truncate, X), () => Add(Y, Expression.Call(Truncate, X)));
    }

    /// <summary>
    /// The permanent matrix: every factor kind, every side of each coefficient, both orders of the terms, copied and shared factors,
    /// free and bound, three admitted magnitudes. The dual placement meets the historical factoring of the negated placement.
    /// </summary>
    [TestMethod]
    public void Matrix_DualPlacementsMeetTheHistoricalFactoring()
    {
        var failures = new List<string>();
        foreach ((string name, Func<Expression> u, Func<Expression> v) in FactorKinds())
        {
            foreach (double c in new[] { 2.0, 0.5, 1e300 })
            {
                foreach (bool shared in new[] { false, true })
                {
                    Expression su = u(), sv = v();
                    Expression U() => shared ? su : u();
                    Expression V() => shared ? sv : v();
                    for (int sides = 0; sides < 4; sides++)
                    {
                        Expression negative = (sides & 1) == 0 ? M(K(-c), U()) : M(U(), K(-c));
                        Expression positive = (sides & 2) == 0 ? M(K(c), V()) : M(V(), K(c));
                        Expression historicalNegative = Expression.Negate((sides & 1) == 0 ? M(K(c), U()) : M(U(), K(c)));
                        foreach (bool positiveFirst in new[] { false, true })
                        {
                            Expression dual = positiveFirst ? Add(positive, negative) : Add(negative, positive);
                            Expression negated = positiveFirst ? Add(positive, historicalNegative) : Add(historicalNegative, positive);
                            try
                            {
                                AssertMeetsTheHistoricalFactoring(dual, negated);
                            }
                            catch (AssertFailedException exception)
                            {
                                failures.Add($"{name} c={c} {(shared ? "shared" : "copies")} sides={sides} {(positiveFirst ? "positive first" : "negative first")}: {exception.Message}");
                            }
                        }
                    }
                }
            }
        }

        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures.Take(20)));
    }

    /// <summary>
    /// The factoring is counted once per pair it factors and never when it is switched off; the results of the switched-off engine
    /// are the historical ones.
    /// </summary>
    [TestMethod]
    public void Factoring_IsCountedAndSwitchable()
    {
        Expression source = Add(M(K(-2), X), M(K(2), Add(K(1), X)));
        Assert.IsTrue(Count(() => S(source)).Factorings > 0);
        Assert.AreEqual(0, Historical(() => Count(() => S(source)).Factorings));
        Assert.AreEqual((0L, 0L), Count(() => S(Add(M(K(-2), X), M(K(3), Add(K(1), X))))));

        // The dual convention switched off is the engine before mission DUAL: no factoring of this mission either.
        Assert.AreEqual(0, HistoricalSignConvention.Run(() => Count(() => S(source)).Factorings));
        Assert.AreEqual("(-2 * x) + (2 * (1 + x))", HistoricalSignConvention.Run(() => Text(S(source))));

        // Residual: a pair a historical comparison factors (a common factor) is never counted.
        Assert.AreEqual(0, Count(() => S(Add(M(K(-2), X), M(K(2), X)))).Factorings);
        Assert.AreEqual(0, Count(() => S(Add(M(K(-2), Add(X, Y)), M(K(2), Add(X, Y))))).Factorings);

        // Identical quotient factors reach the rule (a quotient is opaque to the canonicalization): the historical comparison finds the
        // common factor first, so the residual case is never asked (a priority recognition would count it, with the same result).
        Expression quotient = Add(M(K(-2), Expression.Divide(X, Y)), M(K(2), Expression.Divide(X, Y)));
        Assert.AreEqual("0", Text(S(quotient)));
        Assert.AreEqual(0, Count(() => S(quotient)).Factorings);
    }

    // ---------------------------------------------------------------- The domain

    /// <summary>
    /// Pairs outside the admitted domain keep the result of the engine without the factoring: equal coefficients, different
    /// magnitudes, nearly opposite values, <c>±1</c>, zeros, infinities, <c>NaN</c>, two types, a deep coefficient, a constant factor.
    /// </summary>
    [TestMethod]
    public void PairsOutsideTheDomain_KeepTheHistoricalResult()
    {
        Expression onePlusX = Add(K(1), X);
        Expression[] sources =
        [
            Add(M(K(2), X), M(K(2), onePlusX)),
            Add(M(K(-2), X), M(K(-2), onePlusX)),
            Add(M(K(-2), X), M(K(3), onePlusX)),
            Add(M(K(-2), X), M(K(2.0000000000000004), onePlusX)),
            Add(M(K(-1), X), M(K(1), onePlusX)),
            Add(M(K(-0.0), X), M(K(0.0), onePlusX)),
            Add(M(K(double.NegativeInfinity), X), M(K(double.PositiveInfinity), onePlusX)),
            Add(M(K(double.NaN), X), M(K(double.NaN), onePlusX)),
            Add(Expression.Negate(M(K(2), X)), M(K(-2), onePlusX)),
        ];
        foreach (Expression source in sources)
        {
            foreach (Expression input in new Expression[] { source, Bind(source) })
            {
                Expression branch = S(input);
                Expression reference = Historical(() => S(input));
                Assert.IsTrue(StrictlyEqual(reference, branch), $"{Text(source)}: {Text(Body(branch))} against {Text(Body(reference))}");
            }
        }

        // Two coefficient types never pair, nor a minimal integer, nor the refused types (the recognition alone).
        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(Expression.Constant(int.MinValue), i), Expression.Multiply(Expression.Constant(int.MinValue), j)));
        Assert.IsTrue(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(Expression.Constant(int.MaxValue), i), Expression.Multiply(Expression.Constant(-int.MaxValue), j)));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.MultiplyChecked(Expression.Constant(2), i), Expression.Multiply(Expression.Constant(-2), j)));
        ParameterExpression m = Expression.Parameter(typeof(decimal), "m"), n = Expression.Parameter(typeof(decimal), "n");
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(Expression.Constant(2m), m), Expression.Multiply(Expression.Constant(-2m), n)));
        ParameterExpression p = Expression.Parameter(typeof(int?), "p"), q = Expression.Parameter(typeof(int?), "q");
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(Expression.Constant(2, typeof(int?)), p), Expression.Multiply(Expression.Constant(-2, typeof(int?)), q)));
        ParameterExpression f = Expression.Parameter(typeof(float), "f");
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(Expression.Constant(2f), f), Expression.Multiply(Expression.Convert(Expression.Constant(-2.0), typeof(float)), f)));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(K(2), X), Expression.Multiply(Expression.Constant(-2.0, typeof(double)), K(3))));

        // Equal, nearly opposite or different magnitudes are never opposites.
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(K(2), X), Expression.Multiply(K(2), Y)));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(K(-2), X), Expression.Multiply(K(-2), Y)));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(K(-2), X), Expression.Multiply(K(2.0000000000000004), Y)));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(K(-2), X), Expression.Multiply(K(3), Y)));

        // The coefficient is never searched inside a factor: a nested product or a quotient holding -2 is not a direct coefficient.
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(Expression.Multiply(K(-2), X), Y), Expression.Multiply(K(2), Z)));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Divide(Expression.Multiply(K(-2), X), Y), Expression.Multiply(K(2), Z)));
        Assert.IsTrue(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(f, Expression.Constant(-2.5f)), Expression.Multiply(Expression.Constant(2.5f), f)));
        Assert.IsTrue(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(K(-double.MaxValue), X), Expression.Multiply(K(double.MaxValue), Y)));
        Assert.IsTrue(ExpressionSimplifier.RecognizesOppositeCoefficients(Expression.Multiply(K(-double.Epsilon), X), Expression.Multiply(K(double.Epsilon), Y)));
    }

    /// <summary>
    /// The integer types compute the same ring element: <c>(-c * u) + (c * v)</c> and the factored result agree on every sample,
    /// the minimal and maximal values of the factors and wrapping products included, for coefficients near the limits.
    /// </summary>
    [TestMethod]
    public void IntegerTypes_ComputeTheSameRingElement()
    {
        Check<int>(2, int.MaxValue, [0, 1, -1, 12345, int.MaxValue, int.MinValue, int.MaxValue / 2 + 1]);
        Check<long>(3L, long.MaxValue, [0L, 1L, -1L, 98765L, long.MaxValue, long.MinValue, long.MaxValue / 3 + 1]);
        Check<short>((short)2, short.MaxValue, [0, 1, -1, 123, short.MaxValue, short.MinValue, 16384]);

        static void Check<T>(T small, T large, T[] samples)
            where T : struct
        {
            ParameterExpression u = Expression.Parameter(typeof(T), "u"), v = Expression.Parameter(typeof(T), "v");
            foreach (T c in new[] { small, large })
            {
                Expression negative = Expression.Constant(Negate(c), typeof(T));
                Expression positive = Expression.Constant(c, typeof(T));
                Expression one = Expression.Constant(Convert.ChangeType(1, typeof(T)), typeof(T));
                foreach (Expression body in new[]
                {
                    Expression.Add(Expression.Multiply(negative, u), Expression.Multiply(positive, Expression.Add(one, v))),
                    Expression.Add(Expression.Multiply(positive, v), Expression.Multiply(u, negative)),
                })
                {
                    var source = Expression.Lambda(body, u, v);
                    var result = (LambdaExpression)S(source);
                    // The sum factor keeps the pair away from the global factoring: the residual case factors it. Two parameters are
                    // factored by the canonicalization already (C3c), as on master.
                    if (body is BinaryExpression { Right: BinaryExpression { Right: BinaryExpression { NodeType: ExpressionType.Add } } }) Assert.IsTrue(Count(() => S(source)).Factorings > 0, Text(body));
                    Assert.IsTrue(StrictlyEqual(result, S(result)), Text(result));
                    Delegate expected = source.Compile(), actual = result.Compile();
                    foreach (T a in samples)
                    {
                        foreach (T b in samples)
                        {
                            Assert.AreEqual(expected.DynamicInvoke(a, b), actual.DynamicInvoke(a, b), $"{Text(body)} -> {Text(result)} at {a}, {b}");
                        }
                    }
                }
            }
        }

        static T Negate<T>(T value) => value switch
        {
            int i => (T)(object)(-i),
            long l => (T)(object)(-l),
            short s => (T)(object)(short)(-s),
            _ => throw new NotSupportedException(),
        };
    }

    /// <summary>
    /// The floating-point types: the factored result computes the bits of the historical difference on every special sample
    /// (subnormals, signed zeros, epsilon, extreme values, adjacent magnitudes, overflow, absorption, <c>NaN</c>, infinities); the
    /// factoring is the reassociation latitude S3 of the historical difference, not a new IEEE-754 identity.
    /// </summary>
    [TestMethod]
    public void FloatingTypes_ComputeTheBitsOfTheHistoricalDifference()
    {
        foreach (double c in new[] { 2.0, 1e300, double.Epsilon, 1.0000000000000002, 0.1, double.MaxValue })
        {
            Expression dual = Add(M(K(-c), X), M(K(c), Add(K(1), Y)));
            Expression negated = Add(Expression.Negate(M(K(c), X)), M(K(c), Add(K(1), Y)));
            AssertMeetsTheHistoricalFactoring(dual, negated);
        }

        ParameterExpression f = Expression.Parameter(typeof(float), "f"), g = Expression.Parameter(typeof(float), "g");
        foreach (float c in new[] { 2f, 3e38f, float.Epsilon, 0.1f })
        {
            Expression one = Expression.Constant(1f);
            var dual = Expression.Lambda(Expression.Add(Expression.Multiply(Expression.Constant(-c), f), Expression.Multiply(Expression.Constant(c), Expression.Add(one, g))), f, g);
            var negated = Expression.Lambda(Expression.Add(Expression.Negate(Expression.Multiply(Expression.Constant(c), f)), Expression.Multiply(Expression.Constant(c), Expression.Add(one, g))), f, g);
            var result = (LambdaExpression)S(dual);
            var reference = (LambdaExpression)S(negated);
            Assert.IsTrue(StrictlyEqual(reference.Body, result.Body), $"{Text(result)} against {Text(reference)}");
            var e = (Func<float, float, float>)reference.Compile();
            var a = (Func<float, float, float>)result.Compile();
            foreach (float x in new[] { 0f, -0f, 1f, float.Epsilon, float.MaxValue, -float.MaxValue, 1e-38f, float.NaN, float.PositiveInfinity, 16777216f })
            {
                foreach (float y in new[] { 0f, -0f, 1f, -1f, float.MaxValue, float.NegativeInfinity, 1e7f })
                {
                    float expected = e(x, y), actual = a(x, y);
                    if (float.IsNaN(expected) && float.IsNaN(actual)) continue;
                    Assert.AreEqual(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(actual), $"{x}, {y}");
                }
            }
        }
    }

    // ---------------------------------------------------------------- The priority of the historical factorings

    /// <summary>
    /// The historical factorings keep their priority: a common factor cancels (<c>(-2 * x) + 2 * x</c>), a common factor of two
    /// products is still factored by it, and the pairs F3 relates are left to the canonicalization (one call, F3's form).
    /// </summary>
    [TestMethod]
    public void HistoricalFactorings_KeepTheirPriority()
    {
        foreach ((Expression source, string expected) in new (Expression, string)[]
        {
            (Add(M(K(-2), X), M(K(2), X)), "0"),
            (Add(M(K(2), X), M(K(-2), X)), "0"),
            (Add(M(K(-2), Add(X, Y)), M(K(2), Add(X, Y))), "0"),
            (Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(X, Y))), "0"),
            (Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(Y, X))), "4 * ((0 - x) + y)"),
            (Add(M(K(-2), M(X, Y)), M(K(2), M(X, Z))), "2 * (x * ((0 - y) + z))"),
            // Review R7 of #745: the residue -2 + 2*y gives up its divisor 2, as the residue (0 - y) + z of the previous line.
            (Add(M(K(-2), X), M(K(2), M(X, Y))), "2 * (x * (-1 + y))"),
            (Add(M(K(-2), X), M(K(2), Y)), "2 * ((0 - x) + y)"),
        })
        {
            foreach (Expression input in new Expression[] { source, Bind(source) })
            {
                Expression once = S(input);
                Assert.AreEqual(expected, Text(Body(once)), Text(source));
                Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(source));
                Assert.AreEqual(expected, Historical(() => Text(Body(S(input)))), "historical " + Text(source));
            }
        }

        // The form before review R7, with the common divisor switched off.
        ExpressionSimplifier.CoefficientGcdDisabled = true;
        try
        {
            Assert.AreEqual("x * (-2 + (2 * y))", Text(S(Add(M(K(-2), X), M(K(2), M(X, Y))))));
        }
        finally
        {
            ExpressionSimplifier.CoefficientGcdDisabled = false;
        }

        // F3 owns the pair: the recognition declines, nothing is counted.
        Assert.AreEqual(0, Count(() => S(Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(Y, X))))).Factorings);
    }

    /// <summary>
    /// Mixed sums and F2: the dual placements of §14 give the factoring of their negated placements, in one call; the orientation F2
    /// gives the negated product of a mixed sum is unchanged.
    /// </summary>
    [TestMethod]
    public void MixedSumFactors_MeetTheirNegatedPlacement()
    {
        AssertMeetsTheHistoricalFactoring(Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(Z, Y))), Add(Expression.Negate(M(K(2), Sub(X, Y))), M(K(2), Sub(Z, Y))), "2 * ((0 - x) + z)");
        AssertMeetsTheHistoricalFactoring(Add(M(K(-2), Add(X, Y)), M(K(2), Add(X, Z))), Add(Expression.Negate(M(K(2), Add(X, Y))), M(K(2), Add(X, Z))), "2 * ((0 - y) + z)");
        Assert.AreEqual("2 * ((0 - x) + y)", Text(S(Expression.Negate(M(K(2), Sub(X, Y))))));
        Assert.AreEqual("a + (2 * ((0 - x) + y))", Text(S(Sub(A, M(K(2), Sub(X, Y))))));
    }

    /// <summary>
    /// Sums of 15, 16 and 17 terms as factors (the bounds of K and F3 are not widened): every result is a fixed point that computes
    /// the bits of the negated placement's result, and the agreement with that placement holds.
    /// </summary>
    [TestMethod]
    public void LongSumFactors_StayFixedPoints()
    {
        ParameterExpression[] terms = Enumerable.Range(0, 18).Select(index => Expression.Parameter(typeof(double), "t" + index)).ToArray();
        foreach (int count in new[] { 15, 16, 17 })
        {
            Expression u = terms.Take(count).Aggregate((Expression)K(1), (sum, t) => Add(sum, t));
            Expression v = terms.Skip(1).Take(count).Aggregate((Expression)K(2), (sum, t) => Add(sum, t));
            foreach (Expression source in new[] { Add(M(K(-2), u), M(K(2), v)), Add(M(K(2), v), M(K(-2), u)) })
            {
                Expression result = S(source);
                Expression reference = S(Add(Expression.Negate(M(K(2), u)), M(K(2), v)));
                Assert.IsTrue(StrictlyEqual(reference, result), $"{count}: {Text(result)} against {Text(reference)}");
                Assert.IsTrue(StrictlyEqual(result, S(result)), $"{count}: not a fixed point");
            }
        }
    }

    /// <summary>
    /// A refused chain whose canonicalization rebuilds the pair at the bottom of its spine is finished in the same call (the
    /// pre-test of the binary finishing knows the pair): no new multi-pass case.
    /// </summary>
    [TestMethod]
    public void RefusedChains_AreFinishedInTheSameCall()
    {
        foreach ((Expression source, string expected) in new (Expression, string)[]
        {
            (Add(Add(A, M(K(-2), X)), M(K(2), Add(K(1), X))), "2 + a"),
            (Add(Sub(A, M(K(2), X)), M(K(2), Add(K(1), X))), "2 + a"),
            (Add(Add(A, M(K(-2), X)), M(K(2), Add(Y, Z))), "a + (2 * ((0 - x) + (y + z)))"),
            (Add(Add(A, M(K(-2), X)), M(K(2), Expression.Divide(Y, Z))), "a + (2 * ((0 - x) + (y / z)))"),
        })
        {
            foreach (Expression input in new Expression[] { source, Bind(source) })
            {
                Expression once = S(input);
                Assert.AreEqual(expected, Text(Body(once)), Text(source));
                Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(source));
            }
        }

        // The historical engine kept the pair unfactored, a fixed point too.
        Assert.AreEqual("a + ((-2 * x) + (2 * (1 + x)))", Historical(() => Text(S(Add(Add(A, M(K(-2), X)), M(K(2), Add(K(1), X)))))));
    }

    /// <summary>
    /// The P3 dependency (§33.9), lifted by mission SIGN-P3 (§34): a factored difference whose coefficient keeps a common factor
    /// (<c>(z * (1 + x)) - (z * x)</c>) is now finished in the same call, for the three placements at once (<c>2 * z</c>), free and bound.
    /// With the extraction switched off, the three placements keep the historical limit: one first result, then <c>2 * z</c>.
    /// </summary>
    [TestMethod]
    public void FactoredDifference_IsFinishedInOneCallInEveryPlacement()
    {
        Expression zx = M(Z, X), zOnePlusX = M(Z, Add(K(1), X));
        Expression[] placements =
        [
            Add(M(K(-2), zx), M(K(2), zOnePlusX)),
            Add(Expression.Negate(M(K(2), zx)), M(K(2), zOnePlusX)),
            Sub(M(K(2), zOnePlusX), M(K(2), zx)),
        ];
        foreach (bool bound in new[] { false, true })
        {
            Expression historicalFirst = ExpressionSimplifierFactoredCoefficientTests.Historical(() => S(bound ? Bind(placements[1]) : placements[1]));
            foreach (Expression source in placements)
            {
                Expression once = S(bound ? Bind(source) : source);
                Assert.AreEqual("2 * z", Text(Body(once)), Text(source));
                Assert.IsTrue(StrictlyEqual(once, S(once)), Text(source));

                // The switched-off engine: the same first result for the three placements, then 2 * z.
                Expression historicalOnce = ExpressionSimplifierFactoredCoefficientTests.Historical(() => S(bound ? Bind(source) : source));
                Expression historicalTwice = ExpressionSimplifierFactoredCoefficientTests.Historical(() => S(historicalOnce));
                Assert.IsTrue(StrictlyEqual(historicalFirst, historicalOnce), $"{Text(source)}: {Text(Body(historicalOnce))} against {Text(Body(historicalFirst))}");
                Assert.IsFalse(StrictlyEqual(historicalOnce, historicalTwice), Text(source));
                Assert.IsTrue(StrictlyEqual(once, historicalTwice), Text(source));
            }
        }

        // The historical engine kept the dual placement unfactored, a fixed point.
        Assert.AreEqual("(-2 * (z * x)) + (2 * (z * (1 + x)))", Historical(() => Text(S(placements[0]))));
    }

    // ---------------------------------------------------------------- Policies, user code and derived simplifiers

    /// <summary>
    /// Under every <c>NaN</c> policy and the permissive one, the dual placement gives the result of the negated placement: a common
    /// factor or a factor holding <c>NaN</c>, a product evaluating to <c>NaN</c>; the decision of the <c>NaN</c> fold is not bypassed.
    /// </summary>
    [TestMethod]
    public void NaNPolicies_GiveTheResultOfTheNegatedPlacement()
    {
        ExpressionSimplifierOptions[] policies =
        [
            ExpressionSimplifierOptions.Default,
            new() { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical },
            new() { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical, TrustPolicy = ExpressionTrustPolicy.TrustDeclarations },
            new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive },
            new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None },
        ];
        (Expression U, Expression V)[] factors =
        [
            (Add(K(double.NaN), X), Add(K(double.NaN), Y)),
            (X, Add(K(double.NaN), X)),
            (Add(K(double.NaN), X), Y),
            (Expression.Divide(X, Y), Add(K(1), Expression.Divide(X, Y))),
            (Expression.Call(Truncate, X), Add(K(1), Expression.Call(Truncate, X))),
        ];
        foreach (ExpressionSimplifierOptions policy in policies)
        {
            foreach ((Expression u, Expression v) in factors)
            {
                foreach (bool bound in new[] { false, true })
                {
                    Expression dual = Add(M(K(-2), u), M(K(2), v));
                    Expression negated = Add(Expression.Negate(M(K(2), u)), M(K(2), v));
                    Expression result = new ExpressionSimplifier { Options = policy }.Simplify(bound ? Bind(dual) : dual);
                    Expression reference = new ExpressionSimplifier { Options = policy }.Simplify(bound ? Bind(negated) : negated);
                    string label = $"{policy.NaNFoldingMode}/{policy.TrustPolicy}/{policy.AggressiveSimplification} {(bound ? "bound" : "free")} {Text(dual)}";
                    Assert.IsTrue(StrictlyEqual(Body(reference), Body(result)), $"{label}: {Text(Body(result))} against {Text(Body(reference))}");
                    AssertSameBits(reference, result, label);
                }
            }
        }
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
    /// The user-code guard of DUAL and OCE-I: an operation of the public comparer (historical policy) whose input holds a value with
    /// a user equality keeps the historical result and counts a suspension; a simplification (algebraic policy) is not suspended by
    /// that equality, only by a value whose conversion may run user code.
    /// </summary>
    [TestMethod]
    public void UserCodeGuard_KeepsTheHistoricalResultWhereUserCodeIsReachable()
    {
        Expression Pair(object value) => Add(Add(M(K(-2), X), M(K(2), Add(K(1), X))), Carrier(value));

        Expression guarded = Pair(new UserEquality());
        string historical = Historical(() => Text(HistoricalComparisonPolicy.Simplify(guarded)));
        Assert.AreEqual(historical, Text(HistoricalComparisonPolicy.Simplify(guarded)));
        (long factorings, long suspensions) = Count(() => HistoricalComparisonPolicy.Simplify(Pair(new UserEquality())));
        Assert.AreEqual(0, factorings);
        Assert.IsTrue(suspensions > 0);

        // Algebraic policy: the user equality is never called, the factoring applies; a numeric-like value suspends it.
        StringAssert.StartsWith(Text(S(guarded)), "2 + ");
        Assert.AreEqual(Historical(() => Text(S(Pair(new System.Numerics.BigInteger(5))))), Text(S(Pair(new System.Numerics.BigInteger(5)))));
        Assert.IsTrue(Count(() => S(Pair(new System.Numerics.BigInteger(5)))).Suspensions > 0);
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
    /// the finalization: their results are those of the engine with the factoring switched off, and nothing is counted.
    /// </summary>
    [TestMethod]
    public void DerivedSimplifiers_KeepTheHistoricalRules()
    {
        Expression[] sources =
        [
            Add(M(K(-2), X), M(K(2), Add(K(1), X))),
            Add(Add(A, M(K(-2), X)), M(K(2), Add(K(1), X))),
            Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(Z, Y))),
        ];
        foreach (Func<ExpressionSimplifier> factory in new Func<ExpressionSimplifier>[] { () => new DerivedSimplifier(), () => new ObservingSimplifier() })
        {
            foreach (Expression source in sources)
            {
                Expression branch = factory().Simplify(source);
                Expression reference = Historical(() => factory().Simplify(source));
                Assert.IsTrue(StrictlyEqual(reference, branch), $"{factory().GetType().Name} {Text(source)}: {Text(branch)} against {Text(reference)}");
                Assert.AreEqual(0, Count(() => factory().Simplify(source)).Factorings);
            }
        }
    }

    // ---------------------------------------------------------------- Review of PR #736 (R1 to R3)

    /// <summary>
    /// Review R1: the pre-test of the binary finishing selects an opposite pair only where the residual case can rewrite it: an added
    /// pair the rule admits; never a difference, never a group whose two terms have different signs, never a pair F3 relates, never a
    /// pair outside the domain. The historical comparisons of the pre-test are unchanged.
    /// </summary>
    [TestMethod]
    public void BinaryFinishingPretest_SelectsOnlyPairsTheRuleRewrites()
    {
        Expression negative = M(K(-2), X), positive = M(K(2), Add(K(1), X));
        Assert.IsTrue(ExpressionSimplifier.BinaryFinishingPretestForTesting(negative, positive, added: true));
        Assert.IsTrue(ExpressionSimplifier.BinaryFinishingPretestForTesting(positive, negative, added: true));
        Assert.IsFalse(ExpressionSimplifier.BinaryFinishingPretestForTesting(negative, positive, added: false), "a difference");
        Assert.IsFalse(ExpressionSimplifier.BinaryFinishingPretestForTesting(M(K(-2), Sub(X, Y)), M(K(2), Sub(Y, X)), added: true), "an F3 pair");
        Assert.IsFalse(ExpressionSimplifier.BinaryFinishingPretestForTesting(M(K(-2), X), M(K(3), Y), added: true), "different magnitudes");
        Assert.IsFalse(Historical(() => ExpressionSimplifier.BinaryFinishingPretestForTesting(negative, positive, added: true)), "switched off");

        // A group: its first two terms meet as an addition only when both are logically added (signs tracked through subtractions).
        Assert.IsTrue(ExpressionSimplifier.BinaryFinishingGroupPretestForTesting(Add(negative, positive)));
        Assert.IsTrue(ExpressionSimplifier.BinaryFinishingGroupPretestForTesting(Sub(Add(negative, positive), Y)));
        Assert.IsFalse(ExpressionSimplifier.BinaryFinishingGroupPretestForTesting(Sub(negative, positive)), "second term subtracted");
        Assert.IsFalse(ExpressionSimplifier.BinaryFinishingGroupPretestForTesting(Add(Sub(K(0), negative), positive)), "first term subtracted (0 - t)");
        Assert.IsFalse(ExpressionSimplifier.BinaryFinishingGroupPretestForTesting(Add(Sub(Y, negative), positive)), "a subtracted first pair");
        // The historical comparisons (a shared factor) do not depend on the context.
        Assert.IsTrue(ExpressionSimplifier.BinaryFinishingPretestForTesting(M(K(2), X), M(K(2), Y), added: false));
        Assert.IsTrue(ExpressionSimplifier.BinaryFinishingPretestForTesting(M(K(2), X), M(K(3), X), added: true));
    }

    /// <summary>The refused chains of review R1: a quotient head and pieces placed in both orders and both associations.</summary>
    /// <returns>A name and the chain.</returns>
    private static IEnumerable<(string Name, Expression Chain)> RefusedChains()
    {
        Expression q = Expression.Divide(A, Y);
        Expression quotient = Expression.Divide(X, Z);
        Expression negative = M(K(-2), X), positive = M(K(2), Add(K(1), X));
        Expression f3a = M(K(-2), Sub(X, Y)), f3b = M(K(2), Sub(Y, X));
        Expression guard = Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(new System.Numerics.BigInteger(5), typeof(object)), typeof(double?)), K(1)));
        Expression sumA = M(Y, Add(K(1), Z)), sumB = M(A, Add(K(1), Z));
        (string, Expression[])[] pieces =
        [
            ("terminal addition", [negative, positive]),
            ("terminal subtraction", [negative, Expression.Negate(positive)]),
            ("refused pair", [negative, M(K(3), Add(K(1), X))]),
            ("F3 pair", [f3a, f3b]),
            ("guarded pair", [negative, positive, guard]),
            ("historical group above", [quotient, quotient, negative, positive]),
            ("historical sum factor above", [sumA, sumB, negative, positive]),
            ("historical sum factor and F3 pair", [sumA, sumB, f3a, f3b]),
            ("historical sum factor and guard", [sumA, sumB, negative, positive, guard]),
            ("mixed signs", [quotient, Expression.Negate(negative), positive]),
            ("subtracted opposite pair", [M(K(2), X), Expression.Negate(M(K(-2), Add(K(1), X)))]),
        ];
        foreach ((string name, Expression[] terms) in pieces)
        {
            foreach (Expression[] order in new[] { terms, Enumerable.Reverse(terms).ToArray() })
            {
                Expression left = q;
                foreach (Expression term in order) left = term is UnaryExpression { NodeType: ExpressionType.Negate } negation ? Sub(left, negation.Operand) : Add(left, term);
                yield return (name + " left", left);
                Expression right = order[^1];
                for (int index = order.Length - 2; index >= 0; index--) right = Add(order[index], right);
                yield return (name + " right", Add(q, right));
            }
        }
    }

    /// <summary>
    /// Review R1: on the refused chains, the engine with the factoring gives fixed points in one call, and every chain the binary
    /// finishing of <c>master</c> finished is still finished or replaced by a factored fixed point: no historical finishing is lost.
    /// Chains whose pieces the factoring cannot rewrite (a difference, a refused or F3 pair, a guarded operation, mixed signs) give the
    /// result of <c>master</c>, with the same candidates and finishings.
    /// </summary>
    [TestMethod]
    public void RefusedChains_LoseNoHistoricalFinishing()
    {
        var failures = new List<string>();
        foreach ((string name, Expression chain) in RefusedChains())
        {
            (Expression on, long onCandidates, long onFinishings) = Finish(chain);
            (Expression off, long offCandidates, long offFinishings) = Historical(() => Finish(chain));
            if (!StrictlyEqual(on, S(on))) failures.Add($"{name}: not a fixed point {Text(on)}");
            bool same = StrictlyEqual(on, off);
            bool rewritable = name.StartsWith("terminal addition", StringComparison.Ordinal) || name.StartsWith("historical group", StringComparison.Ordinal)
                || name.StartsWith("historical sum factor above", StringComparison.Ordinal);
            if (!rewritable && !same) failures.Add($"{name}: {Text(on)} against {Text(off)}");
            if (!rewritable && (onCandidates != offCandidates || onFinishings != offFinishings)) failures.Add($"{name}: candidates {onCandidates}/{offCandidates}, finishings {onFinishings}/{offFinishings}");
            if (offFinishings > 0 && onFinishings == 0 && same) failures.Add($"{name}: historical finishing lost");
        }

        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures));

        // Simplifies once and reads the counters of the binary finishing.
        static (Expression Result, long Candidates, long Finishings) Finish(Expression chain)
        {
            var statistics = new FlattenAdmissionStatistics();
            ExpressionSimplifier.AdmissionStatistics = statistics;
            try
            {
                return (S(chain), statistics.BinaryCandidates, statistics.BinaryFinishings);
            }
            finally
            {
                ExpressionSimplifier.AdmissionStatistics = null;
            }
        }
    }

    /// <summary>
    /// Review R2: the F3 refusal of the factoring is conservative. Where F3 relates the sums but does not merge them (a <c>short</c>
    /// sum, which F3 never analyzes; homonymous free parameters, which tie in the canonical order), the result is the one of
    /// <c>master</c>, which had no rule for the pair: no factoring is lost. 15-, 16- and 17-term sums (the bound of F3's collection)
    /// meet the negated placement (<see cref="LongSumFactors_StayFixedPoints"/>).
    /// </summary>
    [TestMethod]
    public void F3Refusal_IsConservative()
    {
        ParameterExpression s = Expression.Parameter(typeof(short), "s"), t = Expression.Parameter(typeof(short), "t");
        Expression shortPair = Expression.Lambda(Expression.Add(
            Expression.Multiply(Expression.Constant((short)-2), Expression.Subtract(s, t)),
            Expression.Multiply(Expression.Constant((short)2), Expression.Subtract(t, s))), s, t);
        ParameterExpression x1 = Expression.Parameter(typeof(double), "x"), x2 = Expression.Parameter(typeof(double), "x");
        Expression homonyms = Add(M(K(-2), Sub(x1, x2)), M(K(2), Sub(x2, x1)));
        foreach (Expression source in new[] { shortPair, homonyms, Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(Y, X))) })
        {
            Expression branch = S(source);
            Expression reference = Historical(() => S(source));
            Assert.IsTrue(StrictlyEqual(reference, branch), $"{Text(source)}: {Text(branch)} against {Text(reference)}");
            Assert.AreEqual(0, Count(() => S(source)).Factorings, Text(source));
        }
    }

    /// <summary>
    /// Review R3: the user-code guard comes before the F3 test. In an operation of the public comparer holding a value with a user
    /// equality, a pair of related sum factors is suspended without any collection: the user calls, the result and the counters are
    /// those of the switched-off engine.
    /// </summary>
    [TestMethod]
    public void UserCodeGuard_ComesBeforeTheF3Test()
    {
        var user = new CountingEquality();
        Expression pair = Add(M(K(-2), Sub(X, Y)), M(K(2), Sub(Z, Y)));
        Expression source = Add(Expression.Call(Truncate, pair), Carrier(user));
        user.Calls = 0;
        Expression historical = Historical(() => HistoricalComparisonPolicy.Simplify(source));
        int historicalCalls = user.Calls;
        user.Calls = 0;
        (long factorings, long suspensions) = Count(() => HistoricalComparisonPolicy.Simplify(source));
        Assert.AreEqual(historicalCalls, user.Calls, "user calls");
        Assert.IsTrue(StrictlyEqual(historical, HistoricalComparisonPolicy.Simplify(source)));
        Assert.AreEqual(0, factorings);
        Assert.IsTrue(suspensions > 0);
    }

    /// <summary>A value whose equality is user code, counting its calls.</summary>
    private sealed class CountingEquality
    {
        /// <summary>The number of calls of <see cref="Equals(object?)"/> and <see cref="GetHashCode"/>.</summary>
        public int Calls;

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            Calls++;
            return ReferenceEquals(this, obj);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            Calls++;
            return 1;
        }
    }
}