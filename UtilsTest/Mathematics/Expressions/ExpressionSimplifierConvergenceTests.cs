using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission M1 — CONVERGENCE (<c>docs/expressions/SimplifierFlatten.md</c> §42): the residual <c>/ 1</c> left after a special constant
/// (R2), the reciprocals prepared from negative powers (R3), the small inert calls of a factored coefficient (KM) and the single charged
/// walk of the coefficient (L-19).
/// </summary>
/// <remarks>
/// The oracle of every positive case is the engine with the switch of the change off (<see cref="ExpressionSimplifier.UnitDivisorFinishingDisabled"/>,
/// <see cref="ExpressionSimplifier.ReciprocalMergeDisabled"/>, <see cref="ExpressionSimplifier.CompositeCoefficientTermsDisabled"/>):
/// the branch gives in one call the fixed point the switched-off engine reaches in several, structure for structure, with the same
/// values; the negative cases give the result of the switched-off engine.
/// </remarks>
[TestClass]
public class ExpressionSimplifierConvergenceTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, X, Y, Z];
    private static readonly MethodInfo Sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;
    private static readonly MethodInfo Cos = typeof(Math).GetMethod(nameof(Math.Cos), [typeof(double)])!;
    private static readonly MethodInfo Pow = typeof(Math).GetMethod(nameof(Math.Pow), [typeof(double), typeof(double)])!;
    private static readonly MethodInfo ProbeMethod = typeof(ExpressionSimplifierConvergenceTests).GetMethod(nameof(Probe), BindingFlags.Public | BindingFlags.Static)!;
    private static readonly MethodInfo UserDivide = typeof(ExpressionSimplifierConvergenceTests).GetMethod(nameof(Halve), BindingFlags.Public | BindingFlags.Static)!;

    /// <summary>
    /// An extension node the engine never reads: the operation holding it can reach user code (category <c>OpaqueNode</c>), so every
    /// mechanism guarded by <c>UserCodeReachable</c> stays off in it.
    /// </summary>
    private sealed class OpaqueNode : Expression
    {
        /// <inheritdoc />
        public override ExpressionType NodeType => ExpressionType.Extension;

        /// <inheritdoc />
        public override Type Type => typeof(double);

        /// <inheritdoc />
        public override bool CanReduce => false;
    }

    /// <summary>A user division operator that is not the IEEE division: half the quotient.</summary>
    /// <param name="left">The dividend.</param>
    /// <param name="right">The divisor.</param>
    /// <returns>Half of <paramref name="left"/> divided by <paramref name="right"/>.</returns>
    public static double Halve(double left, double right) => left / right / 2;

    /// <summary>The calls of <see cref="Probe"/> on this thread.</summary>
    [ThreadStatic]
    private static int t_probeCalls;

    /// <summary>The sample points (a, b, x, y, z), zeros, infinities and NaN included.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, -1.25, 1.5, -2.25, 3.75],
        [-5.5, 4.0, -7.0, 11.0, 0.125],
        [0.0, -0.0, -0.0, 1e308, -1e308],
        [double.Epsilon, -double.Epsilon, 1e-300, double.MaxValue, 2.0],
        [2.0, 2.0, 0.0, -2.0, 0.1],
        [double.PositiveInfinity, 1.0, double.NegativeInfinity, double.NaN, -0.5],
        [1.0, double.NaN, double.NaN, 0.0, double.PositiveInfinity],
    ];

    /// <summary>A user method the simplification must never call.</summary>
    /// <param name="value">The argument.</param>
    /// <returns>The argument.</returns>
    public static double Probe(double value)
    {
        t_probeCalls++;
        return value;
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

    /// <summary>A power.</summary>
    /// <param name="left">The base.</param>
    /// <param name="exponent">The exponent.</param>
    /// <returns>The power.</returns>
    private static Expression P(Expression left, double exponent) => Expression.Power(left, K(exponent));

    /// <summary>A call of a one-argument method.</summary>
    /// <param name="method">The method.</param>
    /// <param name="argument">The argument.</param>
    /// <returns>The call.</returns>
    private static Expression C(MethodInfo method, Expression argument) => Expression.Call(method, argument);

    /// <summary>Strict structural identity: <see cref="ExpressionComparer.StructuralEqualsRaw"/> and the same formatted text.</summary>
    /// <param name="x">The first tree.</param>
    /// <param name="y">The second tree.</param>
    /// <returns><see langword="true"/> when both are the same structure.</returns>
    private static bool StrictlyEqual(Expression x, Expression y) => ExpressionComparer.StructuralEqualsRaw(x, y) && Text(x) == Text(y);

    /// <summary>Runs <paramref name="action"/> with one of the M1 switches set on this thread.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="property">The name of the switch property.</param>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T Off<T>(string property, Func<T> action)
    {
        PropertyInfo info = typeof(ExpressionSimplifier).GetProperty(property, BindingFlags.NonPublic | BindingFlags.Static)!;
        object? previous = info.GetValue(null);
        info.SetValue(null, true);
        try
        {
            return action();
        }
        finally
        {
            info.SetValue(null, previous);
        }
    }

    /// <summary>The fixed point of the built-in engine and the number of calls it took (at most eight).</summary>
    /// <param name="source">The source.</param>
    /// <returns>The fixed point and the calls.</returns>
    private static (Expression FixedPoint, int Calls) FixedPoint(Expression source)
    {
        Expression current = S(source);
        for (int calls = 1; calls <= 8; calls++)
        {
            Expression next = S(current);
            if (StrictlyEqual(current, next)) return (current, calls);
            current = next;
        }

        Assert.Fail("no fixed point: " + Text(source));
        return (current, 0);
    }

    /// <summary>
    /// Asserts that two trees over the sample parameters give the same values: every NaN equal, zeros (with their sign) and non-finite
    /// values bit for bit, finite values within the rounding of a merge of coefficients (1e-12 relative, as <c>c1 / d + c2 / d</c>
    /// merged into <c>(c1 + c2) / d</c> by the historical rules).
    /// </summary>
    /// <param name="expected">The source.</param>
    /// <param name="actual">The result.</param>
    private static void AssertSameValues(Expression expected, Expression actual)
    {
        Delegate source = Expression.Lambda(Expression.Convert(expected, typeof(double)), Parameters).Compile();
        Delegate result = Expression.Lambda(Expression.Convert(actual, typeof(double)), Parameters).Compile();
        foreach (double[] sample in Samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double left = (double)source.DynamicInvoke(arguments)!;
            double right = (double)result.DynamicInvoke(arguments)!;
            bool same = double.IsNaN(left) ? double.IsNaN(right)
                : !double.IsFinite(left) || !double.IsFinite(right) || left == 0 || right == 0 ? BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right)
                : Math.Abs(left - right) <= 1e-12 * Math.Max(Math.Abs(left), Math.Abs(right));
            Assert.IsTrue(same, $"{Text(expected)} -> {Text(actual)} at ({string.Join(", ", sample)}): {left} against {right}");
        }
    }

    /// <summary>
    /// Asserts the convergence contract of one source: one call of the engine is its fixed point, the fixed point the engine reaches
    /// with <paramref name="switchName"/> set, in more calls, with the same values.
    /// </summary>
    /// <param name="switchName">The switch of the change.</param>
    /// <param name="source">The source.</param>
    private static void AssertConvergesInOneCall(string switchName, Expression source)
    {
        Expression once = S(source);
        Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(source) + " -> " + Text(once));
        (Expression reference, int calls) = Off(switchName, () => FixedPoint(source));
        Assert.IsTrue(calls > 1, "the switched-off engine converges in one call: " + Text(source));
        Assert.IsTrue(StrictlyEqual(reference, once), $"{Text(source)}: {Text(once)} against {Text(reference)}");
        AssertSameValues(source, once);
    }

    /// <summary>Asserts that one call of the engine gives the result of the engine with <paramref name="switchName"/> set.</summary>
    /// <param name="switchName">The switch of the change.</param>
    /// <param name="source">The source.</param>
    private static void AssertUnchanged(string switchName, Expression source)
    {
        Expression once = S(source);
        Expression reference = Off(switchName, () => S(source));
        Assert.IsTrue(StrictlyEqual(reference, once), $"{Text(source)}: {Text(once)} against {Text(reference)}");
        AssertSameValues(source, once);
    }

    // ---------------------------------------------------------------- R2: unit divisor after a special constant

    /// <summary>
    /// R2: the 18 cases <c>(a / 0) / (-1 / d)</c> of the stability campaign give <c>-(±Infinity * d)</c> in one call, without the
    /// residual <c>/ 1</c> the finishing left when it declined the non-finite operand; free and bound.
    /// </summary>
    [TestMethod]
    public void R2_UnitDivisorAfterASpecialConstant_IsRemovedInOneCall()
    {
        foreach (double numerator in new[] { 1.0, -1.0, 2.0, -2.0, 0.5, 1e300 })
        {
            foreach (ParameterExpression divisor in new[] { X, Y, Z })
            {
                Expression source = Div(Div(K(numerator), K(0)), Div(K(-1), divisor));
                AssertConvergesInOneCall(nameof(ExpressionSimplifier.UnitDivisorFinishingDisabled), source);
                string text = Text(S(source));
                Assert.IsFalse(text.Contains("/ 1", StringComparison.Ordinal), text);
                Assert.AreEqual((numerator > 0 ? "-(Infinity * " : "-(-Infinity * ") + divisor.Name + ")", text);
                Assert.IsTrue(LoneSignHistory.Run(() => Off(nameof(ExpressionSimplifier.UnitDivisorFinishingDisabled), () => Text(S(source)))).Contains("/ 1", StringComparison.Ordinal), "the historical form");

                LambdaExpression bound = Expression.Lambda(source, Parameters);
                Expression boundOnce = S(bound);
                Assert.IsTrue(StrictlyEqual(boundOnce, S(boundOnce)), "bound: " + Text(boundOnce));
            }
        }
    }

    /// <summary>
    /// R2 keeps every other special form: NaN folds as before, a divisor other than the constant 1 is never touched, the special
    /// constants stay refused by the finishing (no re-preparation), and the change is local to the division it finishes.
    /// </summary>
    [TestMethod]
    public void R2_OtherSpecialForms_KeepTheHistoricalResult()
    {
        foreach (Expression source in new[]
        {
            Div(Div(K(0), K(0)), Div(K(-1), X)),
            Div(Div(K(1), K(0)), Div(X, K(1))),
            Div(Div(K(1), K(0)), Div(K(1), X)),
            Div(Div(K(1), K(0)), Div(K(2), X)),
            Div(M(K(double.PositiveInfinity), X), K(2)),
            Div(Div(K(-1), K(0)), Div(K(-1), Add(X, Y))),
            Add(Div(Div(K(1), K(0)), Div(K(-1), X)), Y),
        })
        {
            Expression once = S(source);
            Assert.IsTrue(StrictlyEqual(once, S(once)), Text(source) + " -> " + Text(once));
            AssertSameValues(source, once);
        }

        AssertUnchanged(nameof(ExpressionSimplifier.UnitDivisorFinishingDisabled), Div(Div(K(0), K(0)), Div(K(-1), X)));
        AssertUnchanged(nameof(ExpressionSimplifier.UnitDivisorFinishingDisabled), Div(Div(K(1), K(0)), Div(K(1), X)));
        AssertUnchanged(nameof(ExpressionSimplifier.UnitDivisorFinishingDisabled), Div(Div(K(1), K(0)), Div(K(2), X)));
    }

    // ---------------------------------------------------------------- R3: reciprocals prepared from negative powers

    /// <summary>
    /// R3: a reciprocal <c>1 / d</c> prepared from <c>d ** -1</c> is a monomial of phase A, merged with the identical reciprocals and
    /// multiples of the chain in the same call.
    /// </summary>
    [TestMethod]
    public void R3_PreparedReciprocals_AreMergedInOneCall()
    {
        string name = nameof(ExpressionSimplifier.ReciprocalMergeDisabled);
        (Expression Source, string Expected)[] cases =
        [
            (Add(P(X, -1), P(X, -1)), "2 / x"),

            (Add(Add(P(X, -1), P(Y, -1)), P(X, -1)), "(1 / y) + (2 / x)"),
            (Add(Add(P(X, -1), P(X, -1)), Y), "y + (2 / x)"),
        ];
        foreach ((Expression source, string expected) in cases)
        {
            AssertConvergesInOneCall(name, source);
            Assert.AreEqual(expected, Text(S(source)), Text(source));
        }

        // Beyond the fixed point of master, (1 / x) + (2 / x), which the historical rules never merge: one call, the merged form.
        Expression three = Add(Add(P(X, -1), P(X, -1)), P(X, -1));
        Assert.AreEqual("3 / x", Text(S(three)));
        Assert.IsTrue(StrictlyEqual(S(three), S(S(three))));
        Assert.AreEqual("(1 / x) + (2 / x)", Text(Off(name, () => FixedPoint(three)).FixedPoint), "the fixed point of master");
        AssertSameValues(three, S(three));

        // t - t is 0 on master too (an S3 identity of the default policy, NaN at x = 0): the same result, not a matter of the merge.
        Expression opposite = Sub(P(X, -1), P(X, -1));
        Assert.IsTrue(StrictlyEqual(LoneSignHistory.Run(() => Off(name, () => S(opposite))), S(opposite)), Text(S(opposite)));

        // Already one call on master (the binary rules merge them): identical with the merge on.
        foreach (Expression source in new[]
        {
            Add(P(X, -1), Div(K(1), X)),
            Add(M(K(2), P(X, -1)), M(K(3), P(X, -1))),
            Add(P(X, -2), P(X, -2)),
            Add(Expression.Call(Pow, X, K(-1)), P(X, -1)),
            Add(P(Add(X, Y), -1), P(Add(X, Y), -1)),
            Add(P(X, -0.5), P(X, -0.5)),
        })
        {
            Expression once = S(source);
            Assert.IsTrue(StrictlyEqual(once, S(once)), Text(source) + " -> " + Text(once));
            AssertSameValues(source, once);
        }
    }

    /// <summary>
    /// R3 merges exact coefficients only and never factors a reciprocal: an inexact sum of coefficients (2^53 + 1), a reciprocal of a
    /// special constant, a quotient whose numerator is not exactly 1 and a reciprocal multiplied by a parameter keep the result of the
    /// engine without the merge.
    /// </summary>
    [TestMethod]
    public void R3_OutsideTheMerge_KeepsTheHistoricalResult()
    {
        string name = nameof(ExpressionSimplifier.ReciprocalMergeDisabled);
        foreach (Expression source in new[]
        {
            Add(M(K(9007199254740992), P(X, -1)), P(X, -1)),
            Add(P(X, -1), P(K(0), -1)),
            Add(P(X, -1), M(Div(K(0), K(0)), P(X, -1))),
            Add(M(P(X, -1), Y), P(X, -1)),
            Add(Div(K(1), X), Div(A, X)),
            Add(Div(K(2), X), Div(K(3), X)),
            Add(Div(X, K(2)), Div(X, K(2))),
            // Quotients separated in the chain reach phase A: a numerator other than 1, an integer numerator, a user operator.
            Add(Add(Div(K(2), X), Y), Div(K(2), X)),
            Add(Add(Div(K(2), X), Y), Div(K(3), X)),
            Add(Add(P(X, -1), Y), Div(K(2), X)),
            Add(Add(Expression.Divide(K(1), X, UserDivide), Y), Expression.Divide(K(1), X, UserDivide)),
        })
        {
            AssertUnchanged(name, source);
        }

        // Integer division: 1 / i is never a reciprocal of the merge.
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        Expression integer = Expression.Add(Expression.Divide(Expression.Constant(1), i), Expression.Divide(Expression.Constant(1), i));
        Expression integerOnce = S(integer);
        Assert.IsTrue(StrictlyEqual(Off(name, () => S(integer)), integerOnce), Text(integerOnce));
    }

    // ---------------------------------------------------------------- KM: inert calls of a factored coefficient

    /// <summary>
    /// KM: a factored coefficient holding small inert composite terms (<c>2 * sin(x) + 2 * (1 + sin(x))</c>, a product or a quotient of a
    /// sum) is ordered and merged in the same call, the fixed point the engine reached in two calls; free and bound.
    /// </summary>
    [TestMethod]
    public void KM_InertCallTerms_AreFinishedInOneCall()
    {
        string name = nameof(ExpressionSimplifier.CompositeCoefficientTermsDisabled);
        Expression sin = C(Sin, X);
        foreach (Expression source in new[]
        {
            Add(M(K(2), sin), M(K(2), Add(K(1), sin))),
            Add(M(K(2), Add(K(1), sin)), M(K(2), sin)),
            Add(M(K(2), C(Cos, X)), M(K(2), Add(K(1), C(Cos, X)))),
            Add(M(A, sin), M(A, Add(K(1), sin))),
            Add(M(K(2), C(Sin, Add(X, Y))), M(K(2), Add(K(1), C(Sin, Add(X, Y))))),
            Add(M(K(3), sin), M(K(3), Add(Y, sin))),
            Add(Add(A, B), C(Sin, Add(Z, Y))),
            Add(M(K(2), M(Y, Add(K(1), X))), M(K(2), Add(Z, M(Y, Add(K(1), X))))),
        }.Where(source => Off(name, () => FixedPoint(source)).Calls > 1))
        {
            AssertConvergesInOneCall(name, source);
        }

        Assert.AreEqual("2 * (1 + (2 * Math.Sin(x)))", Text(S(Add(M(K(2), sin), M(K(2), Add(K(1), sin))))));
        // A repeated quotient is an opaque monomial: ordered, not merged, so the merge stays the next call's, at the same fixed point.
        Expression quotients = Add(M(K(2), Div(Z, Add(A, B))), M(K(2), Add(K(1), Div(Z, Add(A, B)))));
        (Expression quotientFixedPoint, int quotientCalls) = FixedPoint(quotients);
        (Expression quotientReference, int quotientReferenceCalls) = Off(name, () => FixedPoint(quotients));
        Assert.IsTrue(StrictlyEqual(quotientReference, quotientFixedPoint), $"{Text(quotientFixedPoint)} against {Text(quotientReference)}");
        Assert.IsTrue(quotientCalls <= quotientReferenceCalls);
        AssertSameValues(quotients, quotientFixedPoint);
        LambdaExpression bound = Expression.Lambda(Add(M(K(2), sin), M(K(2), Add(K(1), sin))), Parameters);
        Expression boundOnce = S(bound);
        Assert.IsTrue(StrictlyEqual(boundOnce, S(boundOnce)), Text(boundOnce));
    }

    /// <summary>
    /// KM refuses a product whose sum factor is also a sub-sum of the coefficient, since the merge would flatten it
    /// (<c>(a + b) + y * (a + b)</c> keeps its factoring into <c>(1 + y) * (a + b)</c>); a call of a user method is never admitted, and
    /// the simplification does not call it.
    /// </summary>
    [TestMethod]
    public void KM_ProductsAndUserCalls_KeepTheHistoricalResult()
    {
        string name = nameof(ExpressionSimplifier.CompositeCoefficientTermsDisabled);
        Expression probe = C(ProbeMethod, X);
        Expression Parse = Expression.Call(typeof(double).GetMethod(nameof(double.Parse), [typeof(string), typeof(IFormatProvider)])!, Expression.Constant("1.5"), Expression.Constant(System.Globalization.CultureInfo.InvariantCulture, typeof(IFormatProvider)));
        foreach (Expression source in new[]
        {
            Add(M(K(2), Add(A, B)), M(K(2), M(Y, Add(A, B)))),
            Add(M(K(2), probe), M(K(2), Add(K(1), probe))),
            // A runtime call that may throw is not inert: never merged (its evaluations are kept).
            Add(M(K(2), Parse), M(K(2), Add(K(1), Parse))),
            Add(M(K(2), C(Sin, probe)), M(K(2), Add(K(1), C(Sin, probe)))),
        })
        {
            t_probeCalls = 0;
            AssertUnchanged(name, source);
            t_probeCalls = 0;
            S(source);
            Assert.AreEqual(0, t_probeCalls, "the simplification called user code: " + Text(source));
        }

        // The sum factor equals a deeper addition of the spine, not its root: the guard kept the historical node, gathered by the next call.
        // Mission M2 (review R4): E recognizes the sum once the merge flattened it, so the second call's fixed point comes in one call; with
        // the recognition switched off, the guard refuses as before.
        Expression deeper = Add(M(K(2), Add(Z, Add(A, B))), M(K(2), M(Y, Add(A, B))));
        ExpressionSimplifier.CompositeGroupRecognitionDisabled = true;
        try
        {
            AssertUnchanged(name, deeper);
        }
        finally
        {
            ExpressionSimplifier.CompositeGroupRecognitionDisabled = false;
        }

        AssertConvergesInOneCall(name, deeper);

        // A composite term past the extraction bound (40 nested calls, which no rule shortens) is not admitted.
        Expression deep = X;
        for (int index = 0; index < 40; index++) deep = C(Sin, deep);
        AssertUnchanged(name, Add(M(K(2), deep), M(K(2), Add(K(1), deep))));

        // Composite terms are ordered and merged, their common factor never searched by M1: x * sin(x) and y * sin(x) stay two terms.
        // Mission M2 (H) searches it: the factor sin(x) of the two terms is extracted in the same call, the fixed point of the M1 engine.
        Expression common = Add(M(K(2), M(X, C(Sin, X))), M(K(2), Add(M(Y, C(Sin, X)), K(1))));
        Expression m1Common = Off(nameof(ExpressionSimplifier.CoefficientCommonFactorsDisabled), () => S(common));
        Assert.AreEqual("2 * (1 + ((x * Math.Sin(x)) + (y * Math.Sin(x))))", Text(m1Common));
        Assert.AreEqual("2 * (1 + ((x + y) * Math.Sin(x)))", Text(S(common)));
        Assert.IsTrue(StrictlyEqual(S(common), Off(nameof(ExpressionSimplifier.CoefficientCommonFactorsDisabled), () => S(m1Common))), "the fixed point of the M1 engine");
        AssertSameValues(common, S(common));

        // (a + b) + z is reassociated into a + (b + z) by the factory, so no addition of the spine is the sum factor: KM orders the
        // coefficient (no factoring is lost, neither engine extracts a + b), one call, the same values.
        Expression reassociated = Add(M(K(2), Add(Add(A, B), Z)), M(K(2), M(Y, Add(A, B))));
        Assert.IsTrue(StrictlyEqual(S(reassociated), S(S(reassociated))), Text(S(reassociated)));
        AssertSameValues(reassociated, S(reassociated));

        // An inert call term while the operation can reach user code elsewhere (an opaque extension node, OCE-I): KM stays off. A user
        // method of the tree is not such code (the engine never calls it), so only the opaque node is the trigger; structural only, since
        // an opaque node does not compile.
        Expression pair = Add(M(K(2), C(Sin, X)), M(K(2), Add(K(1), C(Sin, X))));
        // A runtime call with an effect (console input) is not inert: never merged, its two evaluations kept (structural only, since the
        // source would read the console).
        Expression read = Expression.Call(typeof(double).GetMethod(nameof(double.Parse), [typeof(string), typeof(IFormatProvider)])!,
            Expression.Call(typeof(Console).GetMethod(nameof(Console.ReadLine), Type.EmptyTypes)!),
            Expression.Constant(System.Globalization.CultureInfo.InvariantCulture, typeof(IFormatProvider)));
        Expression effectful = Add(M(K(2), read), M(K(2), Add(K(1), read)));
        Assert.IsTrue(StrictlyEqual(Off(name, () => S(effectful)), S(effectful)), Text(S(effectful)));

        foreach (Expression source in new Expression[] { Add(pair, new OpaqueNode()), Add(new OpaqueNode(), pair) })
        {
            Expression once = S(source);
            Expression reference = Off(name, () => S(source));
            Assert.IsTrue(StrictlyEqual(reference, once), $"{Text(source)}: {Text(once)} against {Text(reference)}");
            Assert.IsFalse(StrictlyEqual(S(pair), Off(name, () => S(pair))), "KM applies without the opaque node");
        }
    }

    /// <summary>
    /// Decision D-1 (phase G): diff#3627 (<c>float</c>), the one differential seed KM changes. Its whole source, simplified under the four
    /// <c>NaN</c> fold modes and the permissive policy, gives <c>-1f + (z + (y + (y / -0f)))</c>, the exact algebraic value: on a grid of
    /// ordinary, extreme, infinite and <c>NaN</c> values every point is either the value of the source (within float rounding) or a
    /// point where the source is not finite (it overflows or meets <c>∞ - ∞</c>) — the <c>extreme</c> class; the result is never finite
    /// and different where the source is finite. With a user call in place of <c>z</c>, KM does not apply and the source keeps the
    /// historical result.
    /// </summary>
    [TestMethod]
    public void KM_Diff3627_IsTheExactValueAndAnExtremeDifferenceOnly()
    {
        ParameterExpression x = Expression.Parameter(typeof(float), "x"), y = Expression.Parameter(typeof(float), "y"), z = Expression.Parameter(typeof(float), "z");
        Expression one = Expression.Constant(1f), two = Expression.Constant(2f), minusTwo = Expression.Constant(-2f), zero = Expression.Constant(0f);
        Expression Source(Expression zz) => Expression.Add(
            Expression.Add(
                Expression.Multiply(Expression.Subtract(zz, Expression.Multiply(x, zz)), zz),
                Expression.Multiply(Expression.Subtract(one, Expression.Subtract(zz, Expression.Multiply(x, zz))), zz)),
            Expression.Add(
                Expression.Divide(y, Expression.Multiply(Expression.Divide(two, Expression.Divide(one, two)), Expression.Multiply(zero, minusTwo))),
                Expression.Add(Expression.Multiply(minusTwo, Expression.Add(y, Expression.Constant(-1f))), Expression.Multiply(Expression.Subtract(one, minusTwo), Expression.Add(y, Expression.Constant(-1f))))));
        Expression source = Source(z);
        var policies = new List<ExpressionSimplifierOptions?> { null, new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None } };
        foreach (ExpressionNaNFoldingMode mode in Enum.GetValues<ExpressionNaNFoldingMode>()) policies.Add(new ExpressionSimplifierOptions { NaNFoldingMode = mode });
        float[] values = [0f, -0f, 1f, -1f, 0.5f, 3f, -7.25f, 1e19f, -1e19f, 3e38f, float.MaxValue, float.Epsilon, float.PositiveInfinity, float.NegativeInfinity, float.NaN];
        Func<float, float, float, float> original = Expression.Lambda<Func<float, float, float, float>>(source, x, y, z).Compile();
        foreach (ExpressionSimplifierOptions? options in policies)
        {
            Expression result = options is null ? S(source) : new ExpressionSimplifier { Options = options }.Simplify(source);
            Assert.AreEqual("-1f + (z + (y + (y / -0f)))", Text(result), options?.ToString() ?? "default");
            Func<float, float, float, float> simplified = Expression.Lambda<Func<float, float, float, float>>(result, x, y, z).Compile();
            int extreme = 0;
            foreach (float vx in values)
            {
                foreach (float vy in values)
                {
                    foreach (float vz in values)
                    {
                        float expected = original(vx, vy, vz), actual = simplified(vx, vy, vz);
                        bool same = float.IsNaN(expected) ? float.IsNaN(actual)
                            : !float.IsFinite(expected) || !float.IsFinite(actual) ? expected.Equals(actual)
                            : Math.Abs(expected - actual) <= 1e-5 * Math.Max(1, Math.Max(Math.Abs(expected), Math.Abs(actual)));
                        if (same) continue;
                        Assert.IsFalse(float.IsFinite(expected) && !float.IsNaN(expected) && float.IsFinite(actual), $"({vx}, {vy}, {vz}): {expected} against {actual}");
                        extreme++;
                    }
                }
            }

            Assert.IsTrue(extreme > 0, "the extreme class is reached on the grid");
        }

        // A user call in place of z: no composite term, the result of the engine without KM, the user code not called.
        Expression withCall = Source(Expression.Call(ProbeMethod, Expression.Convert(z, typeof(double))) is var call ? Expression.Convert(call, typeof(float)) : z);
        t_probeCalls = 0;
        Expression userResult = S(withCall);
        Assert.AreEqual(0, t_probeCalls);
        Assert.IsTrue(StrictlyEqual(Off(nameof(ExpressionSimplifier.CompositeCoefficientTermsDisabled), () => S(withCall)), userResult), Text(userResult));
    }
    // ---------------------------------------------------------------- L-19: the single charged walk

    /// <summary>The former decision of the <c>added</c> condition: no subtraction or negation reachable, fewer than two constants.</summary>
    /// <param name="expression">A coefficient.</param>
    /// <param name="negation">Whether a subtraction or a negation was found.</param>
    /// <param name="constants">The constants counted.</param>
    private static void FormerScan(Expression expression, ref bool negation, ref int constants)
    {
        switch (expression)
        {
            case BinaryExpression { NodeType: ExpressionType.Add } addition:
                FormerScan(addition.Left, ref negation, ref constants);
                FormerScan(addition.Right, ref negation, ref constants);
                break;
            case BinaryExpression { NodeType: ExpressionType.Subtract }:
                negation = true;
                break;
            case UnaryExpression { NodeType: ExpressionType.Negate }:
                negation = true;
                break;
            case ConstantExpression { Value: double }:
                constants++;
                break;
        }
    }

    /// <summary>Builds a random coefficient of sums, differences, negations, constants, parameters, products and calls.</summary>
    /// <param name="random">The generator.</param>
    /// <param name="depth">The remaining depth.</param>
    /// <returns>The coefficient.</returns>
    private static Expression RandomCoefficient(Random random, int depth)
    {
        int choice = depth == 0 ? random.Next(4) : random.Next(9);
        return choice switch
        {
            0 => Parameters[random.Next(Parameters.Length)],
            1 => K(random.Next(-2, 3)),
            2 => M(K(2), Parameters[random.Next(Parameters.Length)]),
            3 => C(Sin, Parameters[random.Next(Parameters.Length)]),
            4 => Expression.Negate(RandomCoefficient(random, depth - 1)),
            5 => Sub(RandomCoefficient(random, depth - 1), RandomCoefficient(random, depth - 1)),
            _ => Add(RandomCoefficient(random, depth - 1), RandomCoefficient(random, depth - 1)),
        };
    }

    /// <summary>
    /// L-19: the single walk decides the <c>added</c> condition as the former two walks of each coefficient did, on 4,000 random
    /// coefficients, and its K part is the historical admission (<see cref="ExpressionSimplifier.HasFewCoefficientTerms(Expression, Expression, bool, out int, out bool, out bool)"/>).
    /// </summary>
    [TestMethod]
    public void L19_SingleWalk_DecidesAsTheFormerWalks()
    {
        var random = new Random(4019);
        for (int sample = 0; sample < 4000; sample++)
        {
            Expression left = RandomCoefficient(random, random.Next(1, 7));
            Expression right = RandomCoefficient(random, random.Next(1, 7));
            bool negation = false;
            int constants = 0;
            FormerScan(left, ref negation, ref constants);
            FormerScan(right, ref negation, ref constants);
            bool formerAdded = !negation && constants < 2;

            ExpressionSimplifier.CoefficientShape shape = ExpressionSimplifier.ShapeFactoredCoefficient(left, right, typeof(double), true, false);
            Assert.AreEqual(formerAdded, shape.Added, $"{Text(left)} + {Text(right)}");
            if (!formerAdded) continue;

            bool admitted = ExpressionSimplifier.HasFewCoefficientTerms(left, right, true, out int visited, out bool hasProducts, out bool hasConstantCalls);
            Assert.AreEqual(admitted, shape.Admitted, $"{Text(left)} + {Text(right)}");
            Assert.AreEqual(visited, shape.AdmissionVisits, $"{Text(left)} + {Text(right)}");
            Assert.AreEqual(hasProducts, shape.HasProducts);
            Assert.AreEqual(hasConstantCalls, shape.HasConstantCalls);
        }
    }

    /// <summary>
    /// L-19: the walk stops at the first negation or second constant, and scans a shared spine <c>s_k = s_(k-1) + s_(k-1)</c> in time
    /// linear in k (2^40 occurrences, about 3k visits), deep chains of 200,000 additions on a 64 KiB stack included.
    /// </summary>
    [TestMethod]
    public void L19_SingleWalk_StopsEarlyAndNeverExpandsADag()
    {
        Expression dag = X;
        for (int k = 0; k < 40; k++) dag = Add(dag, dag);
        Expression constantDag = Add(X, K(1));
        for (int k = 0; k < 40; k++) constantDag = Add(constantDag, constantDag);
        Expression deep = X;
        for (int k = 0; k < 200_000; k++) deep = Add(deep, Parameters[k % Parameters.Length]);

        var results = new ExpressionSimplifier.CoefficientShape[5];
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                results[0] = ExpressionSimplifier.ShapeFactoredCoefficient(dag, Sub(Y, Z), typeof(double), true, true);
                results[1] = ExpressionSimplifier.ShapeFactoredCoefficient(dag, Y, typeof(double), true, true);
                results[2] = ExpressionSimplifier.ShapeFactoredCoefficient(constantDag, Y, typeof(double), true, true);
                results[3] = ExpressionSimplifier.ShapeFactoredCoefficient(Sub(Y, Z), deep, typeof(double), true, true);
                results[4] = ExpressionSimplifier.ShapeFactoredCoefficient(deep, Y, typeof(double), true, true);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 64 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)));
        Assert.IsNull(failure, failure?.ToString());

        Assert.IsFalse(results[0].Added, "the subtraction after the shared spine");
        Assert.IsTrue(results[0].AdmissionVisits + results[0].ScanVisits <= ExpressionSimplifier.CoefficientWalkNodes + 3 * 40 + 8, results[0].ToString());
        Assert.IsTrue(results[1].Added);
        Assert.IsFalse(results[1].Admitted);
        Assert.IsTrue(results[1].AdmissionVisits + results[1].ScanVisits <= ExpressionSimplifier.CoefficientWalkNodes + 3 * 40 + 8, results[1].ToString());
        Assert.IsFalse(results[2].Added, "a constant of a shared addition counts twice");
        Assert.IsTrue(results[2].AdmissionVisits + results[2].ScanVisits <= ExpressionSimplifier.CoefficientWalkNodes + 3 * 40 + 8, results[2].ToString());
        Assert.IsFalse(results[3].Added);
        Assert.AreEqual(1, results[3].AdmissionVisits + results[3].ScanVisits, "the first node settles it");
        Assert.IsTrue(results[4].Added, "200,000 additions without a negation");
        Assert.IsFalse(results[4].Admitted);
        Assert.AreEqual(ExpressionSimplifier.CoefficientWalkNodes, results[4].AdmissionVisits);
    }

    /// <summary>
    /// L-19: each visit of the single walk consumes exactly one structural visit of the active operation, in its bounded first part and
    /// in the scan past it (the former walks consumed none).
    /// </summary>
    [TestMethod]
    public void L19_SingleWalk_ChargesEveryVisit()
    {
        Expression wide = Enumerable.Range(0, 40).Aggregate((Expression)A, (sum, i) => Add(sum, i % 7 == 0 ? M(K(2), B) : Parameters[i % Parameters.Length]));
        (Expression Left, Expression Right)[] pairs =
        [
            (Add(A, B), Add(X, Y)),
            (wide, Add(X, Sub(Y, Z))),
            (wide, Add(X, K(1))),
            (Add(K(1), wide), Add(X, K(1))),
            (Sub(A, B), wide),
        ];
        foreach ((Expression left, Expression right) in pairs)
        {
            (long charged, ExpressionSimplifier.CoefficientShape shape) = ExpressionResourceBudget.Run(ExpressionResourceLimits.Unlimited, null, null, null, (left, right), static state =>
            {
                long before = ExpressionResourceBudget.StructuralVisits;
                ExpressionSimplifier.CoefficientShape result = ExpressionSimplifier.ShapeFactoredCoefficient(state.left, state.right, typeof(double), true, true);
                return (ExpressionResourceBudget.StructuralVisits - before, result);
            });
            Assert.AreEqual(shape.AdmissionVisits + shape.ScanVisits, charged, $"{Text(left)} + {Text(right)}: {shape}");
            Assert.IsTrue(charged > 0);
        }
    }
    /// <summary>
    /// L-19 through the public engine: the canonicalization of a factored coefficient counts its scan visits, and a coefficient whose
    /// K walk proved it holds fewer than two constants is not walked again by the aggregation (the result is unchanged).
    /// </summary>
    [TestMethod]
    public void L19_Engine_CountsTheScanAndKeepsTheResult()
    {
        Expression wide = Enumerable.Range(0, 24).Aggregate((Expression)A, (sum, i) => Add(sum, Expression.Parameter(typeof(double), "u" + i)));
        Expression source = Add(M(K(2), Add(wide, Sub(X, Y))), M(K(2), Add(B, Z)));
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

        Assert.IsTrue(statistics.CoefficientScanVisits > 0, "the scan past the K bound is counted");
        Assert.IsTrue(StrictlyEqual(once, S(source)), Text(once));
    }
}
