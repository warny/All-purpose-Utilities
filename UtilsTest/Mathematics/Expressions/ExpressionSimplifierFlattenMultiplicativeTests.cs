using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT (<c>docs/expressions/SimplifierFlatten.md</c> §36): the multiplicative chains (inversions, coefficients,
/// signs, equal bases), the convergence of the free-parameter ties (L-3) and of the products divided by quotients (Q-R1), and their
/// refusals (other numeric types, custom operators, reachable user code). Every check goes through the public simplification and
/// compares trees with strict structural identity (<see cref="ExpressionComparer.StructuralEqualsRaw"/> and the formatted text).
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierFlattenMultiplicativeTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression C = Expression.Parameter(typeof(double), "c");
    private static readonly ParameterExpression D = Expression.Parameter(typeof(double), "d");
    private static readonly ParameterExpression W = Expression.Parameter(typeof(double), "w");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, C, D, W, X, Y, Z];

    /// <summary>The sample points, one value per parameter of <see cref="Parameters"/>: no zero, both signs.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, 1.5, -2.25, 3.75, 1.25, -0.5, 2.5, 4.0],
        [-5.5, -7.0, 11.0, 0.125, 3.0, 1.75, -1.5, 0.25],
        [3.0, 2.5, 4.5, -1.75, -2.0, 6.0, 0.5, -3.5],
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

    /// <summary>A call of a static one-argument method of <see cref="double"/>.</summary>
    /// <param name="name">The method name.</param>
    /// <param name="argument">The argument.</param>
    /// <returns>The call.</returns>
    private static Expression Call(string name, Expression argument) => Expression.Call(typeof(double).GetMethod(name, [typeof(double)])!, argument);

    /// <summary>Strict structural identity: <see cref="ExpressionComparer.StructuralEqualsRaw"/> and the same formatted text.</summary>
    /// <param name="x">The first tree.</param>
    /// <param name="y">The second tree.</param>
    /// <returns><see langword="true"/> when both are the same structure.</returns>
    private static bool StrictlyEqual(Expression x, Expression y) => ExpressionComparer.StructuralEqualsRaw(x, y) && Text(x) == Text(y);

    /// <summary>The body of a bound result, or the result itself.</summary>
    /// <param name="expression">The result.</param>
    /// <returns>The body.</returns>
    private static Expression Body(Expression expression) => expression is LambdaExpression lambda ? lambda.Body : expression;

    /// <summary>Asserts that a result computes the values of its source on every sample, within the S3 latitude of a reassociation.</summary>
    /// <param name="source">The source tree, over <see cref="Parameters"/>.</param>
    /// <param name="result">The simplified tree (bound or free).</param>
    private static void AssertSameValues(Expression source, Expression result)
    {
        Delegate expected = Expression.Lambda(source, Parameters).Compile();
        Delegate actual = Expression.Lambda(Body(result), Parameters).Compile();
        foreach (double[] sample in Samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double e = (double)expected.DynamicInvoke(arguments)!;
            double a = (double)actual.DynamicInvoke(arguments)!;
            bool same = BitConverter.DoubleToInt64Bits(e) == BitConverter.DoubleToInt64Bits(a) || double.IsNaN(e) && double.IsNaN(a)
                || double.IsFinite(e) && double.IsFinite(a) && Math.Abs(e - a) <= 1e-12 * Math.Max(Math.Abs(e), Math.Abs(a));
            Assert.IsTrue(same, Text(result) + " at " + string.Join(", ", sample) + ": " + e + " against " + a);
        }
    }

    /// <summary>
    /// Asserts the convergence contract of §12.2 of the mission: <c>r1 = S(e)</c>, <c>r2 = S(r1)</c> are structurally identical, free
    /// and bound, the text of the free result is <paramref name="expected"/>, and <c>r1</c> computes the source's values.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="expected">The expected text of the free result.</param>
    private static void AssertOneCall(Expression source, string expected)
    {
        Expression free = S(source);
        Assert.AreEqual(expected, Text(free), Text(source));
        Assert.IsTrue(StrictlyEqual(free, S(free)), "free form not a fixed point: " + Text(free));
        AssertSameValues(source, free);

        Expression bound = S(Expression.Lambda(source, Parameters));
        Assert.IsTrue(StrictlyEqual(bound, S(bound)), "bound form not a fixed point: " + Text(bound));
        AssertSameValues(source, bound);
    }

    // ---------------------------------------------------------------- 12.1: inversions of mixed chains (table A2)

    /// <summary>
    /// Phase A2: the inversions of mixed chains of products and quotients over <see cref="double"/>, handled by the division rules
    /// (<c>DivisionOfDivision</c>) level by level: each result puts the direct factors in the dividend and the inverted ones in the
    /// divisor, double inversions included, in one call.
    /// </summary>
    [TestMethod]
    public void MixedChains_PropagateTheInversion_InOneCall()
    {
        AssertOneCall(Mul(Mul(A, B), C), "a * (b * c)");
        AssertOneCall(Mul(Div(A, B), C), "c * (a / b)");
        AssertOneCall(Div(Mul(A, B), C), "(a * b) / c");
        AssertOneCall(Div(A, Mul(B, C)), "a / (b * c)");
        AssertOneCall(Div(Div(A, B), C), "a / (b * c)");
        AssertOneCall(Div(A, Div(B, C)), "(a * c) / b");
        AssertOneCall(Div(Div(A, B), Div(C, D)), "(a * d) / (b * c)");
        AssertOneCall(Div(A, Div(Div(B, C), D)), "(a * (c * d)) / b");
        AssertOneCall(Div(A, Div(B, Div(C, D))), "(a * c) / (b * d)");
    }

    /// <summary>
    /// Phase B3: coefficients placed at different levels and signs on both sides. The constants of one product are folded at once
    /// (<c>(2 * x) * 3</c> and <c>2 * (x * 3)</c> give <c>6 * x</c>), the signs stay where the rules left them (the placements of
    /// §35.2, unchanged by this mission), and the quotients of constants fold exactly.
    /// </summary>
    [TestMethod]
    public void Coefficients_AreNormalizedWhateverTheirLevel()
    {
        AssertOneCall(Mul(Mul(K(2), X), K(3)), "6 * x");
        AssertOneCall(Mul(K(2), Mul(X, K(3))), "6 * x");
        AssertOneCall(Div(Mul(K(2), X), Mul(K(3), Y)), "(2 * x) / (3 * y)");
        AssertOneCall(Div(Mul(K(2), X), Mul(K(-3), Y)), "(2 * x) / (-3 * y)");
        AssertOneCall(Div(Mul(K(-2), X), Mul(K(-3), Y)), "(-2 * x) / (-3 * y)");
        AssertOneCall(Neg(Mul(K(2), X)), "-(2 * x)");
        AssertOneCall(Neg(Div(Mul(K(2), X), Y)), "-((2 * x) / y)");
        AssertOneCall(Neg(Div(X, Mul(K(2), Y))), "-(x / (2 * y))");
        AssertOneCall(Div(Div(X, K(2)), K(3)), "x / 6");
    }

    /// <summary>
    /// The fixed point the historical engine (<see cref="ExpressionSimplifier.EqualBaseFactorMergeDisabled"/>) reaches by simplifying
    /// again and again (at most eight calls).
    /// </summary>
    /// <param name="source">The source.</param>
    /// <returns>The historical fixed point.</returns>
    private static Expression HistoricalFixedPoint(Expression source)
    {
        ExpressionSimplifier.EqualBaseFactorMergeDisabled = true;
        try
        {
            Expression current = S(source);
            for (int call = 0; call < 8; call++)
            {
                Expression next = S(current);
                if (StrictlyEqual(current, next)) return current;
                current = next;
            }

            Assert.Fail("no historical fixed point for " + Text(source));
            return current;
        }
        finally
        {
            ExpressionSimplifier.EqualBaseFactorMergeDisabled = false;
        }
    }

    /// <summary>
    /// Phase B4 and Q-R1: the canonical product makes in one call the merges of factors of one base that the binary rule made at
    /// the next calls, at the tail of the product, and no other: each source gives in one call the fixed point the historical engine
    /// reached after several calls (free and bound). Two factors of one base that the canonical order does not bring to the tail
    /// stay apart, as they always did (<c>x * (x * y)</c>, S5A-09): the merge reaches exactly the historical fixed point, the power
    /// rules keep their domain.
    /// </summary>
    [TestMethod]
    public void EqualBases_GiveTheHistoricalFixedPointInOneCall()
    {
        Expression[] sources =
        [
            Mul(Mul(X, X), Y), Mul(X, Mul(X, Y)), Mul(Mul(X, Y), X), Mul(Y, Mul(X, X)), Mul(Mul(Y, X), X), Mul(X, Mul(Y, X)),
            Mul(Mul(X, Y), Y), Mul(Mul(X, Pow(X, K(2))), Y), Mul(Pow(X, K(2)), Mul(Y, Pow(X, K(3)))), Mul(Mul(X, Y), Mul(X, Y)),
            Mul(Mul(X, X), Mul(Z, X)), Div(Mul(Y, X), Div(K(3), Pow(X, K(2)))), Div(Mul(X, Y), Div(K(3), Pow(X, K(2)))),
        ];
        foreach (Expression source in sources)
        {
            foreach (Expression input in new[] { source, Expression.Lambda(source, Parameters) })
            {
                Expression once = S(input);
                Expression expected = HistoricalFixedPoint(input);
                Assert.IsTrue(StrictlyEqual(expected, once), Text(input) + " gave " + Text(once) + " instead of " + Text(expected));
                Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(once));
                AssertSameValues(source, once);
            }
        }

        // The forms themselves: merged at the tail, kept elsewhere.
        Assert.AreEqual("x * (y ** 2)", Text(S(Mul(Mul(X, Y), Y))));
        Assert.AreEqual("z * (x ** 3)", Text(S(Mul(Mul(X, X), Mul(Z, X)))));
        Assert.AreEqual("x * (x * y)", Text(S(Mul(X, Mul(X, Y)))));
    }

    /// <summary>
    /// Phase D, Q-R1 at several levels of nesting: a product divided by a quotient, the quotient nested once more, and the same
    /// chain under a further product, each in one call (free and bound); the historical engine needed a second call for each.
    /// </summary>
    [TestMethod]
    public void ProductsDividedByQuotients_ConvergeInOneCall()
    {
        AssertOneCall(Div(Mul(Y, X), Div(K(3), Pow(X, K(2)))), "(y * (x ** 3)) / 3");
        AssertOneCall(Div(Mul(Y, X), Div(Div(K(3), X), X)), "(y * (x ** 3)) / 3");

        // The other association: the canonical order puts y between x and x ** 2, the historical fixed point, never merged.
        AssertOneCall(Div(Mul(X, Y), Div(K(3), Pow(X, K(2)))), "(x * (y * (x ** 2))) / 3");
        // A product of a quotient keeps the quotient as a factor (the limit of §36: no rule writes it as one quotient).
        AssertOneCall(Mul(X, Div(Mul(Y, X), Div(K(3), Pow(X, K(2))))), "x * ((y * (x ** 3)) / 3)");

        ExpressionSimplifier.EqualBaseFactorMergeDisabled = true;
        try
        {
            Expression historical = S(Div(Mul(Y, X), Div(Div(K(3), X), X)));
            Assert.IsFalse(StrictlyEqual(historical, S(historical)), "historical engine: two calls expected for " + Text(historical));
        }
        finally
        {
            ExpressionSimplifier.EqualBaseFactorMergeDisabled = false;
        }
    }

    // ---------------------------------------------------------------- 12.2: convergence of the ties (L-3)

    /// <summary>
    /// Phase C, L-3: two subtracted free parameters of one type followed by a term Flatten refuses (a quotient, a power, a call, a
    /// logarithm, a product of a sum) are a fixed point after one call, each association keeping its source order; on
    /// <c>master</c> <c>49202e0a</c> each of these alternated with its swapped form.
    /// </summary>
    [TestMethod]
    public void TiedSubtractedParameters_AreFixedPoints()
    {
        Expression[] lasts =
        [
            Div(Z, W), Pow(Z, W), Call(nameof(double.Sin), Z), Call(nameof(double.Log), Z), Mul(Z, Add(X, Y)), Div(Div(Z, K(0.5)), Div(K(0.5), W)),
        ];
        foreach (Expression last in lasts)
        {
            foreach ((ParameterExpression first, ParameterExpression second) in new[] { (X, Y), (Y, X) })
            {
                Expression source = Add(Sub(K(0), first), Add(Sub(K(0), second), last));
                Expression once = S(source);
                Assert.IsTrue(StrictlyEqual(once, S(once)), "not a fixed point: " + Text(once));
                Assert.IsTrue(Text(once).IndexOf("(0 - " + first.Name + ")", StringComparison.Ordinal) < Text(once).IndexOf("(0 - " + second.Name + ")", StringComparison.Ordinal), "source order lost: " + Text(once));
                AssertSameValues(source, once);
            }
        }
    }

    /// <summary>
    /// Phase C: the left-associated sources of the historical cycle families (§35.6 and the 52 free cycles of the baseline): a
    /// subtracted chain ended by a quotient, by a power, by quotients sharing a divisor, and a sum with a call, each a fixed point
    /// after one call.
    /// </summary>
    [TestMethod]
    public void HistoricalCycleFamilies_ConvergeInOneCall()
    {
        Expression[] sources =
        [
            Sub(Sub(Sub(Z, X), Y), Div(X, Z)),
            Sub(Sub(Div(X, K(0.5)), Z), Y),
            Sub(K(1), Sub(Div(A, W), Sub(Div(B, W), Div(C, W)))),
            Sub(K(1), Sub(Div(A, X), Sub(Div(B, Y), Div(C, Z)))),
            Add(Div(K(1), Y), Neg(Add(X, Z))),
            Add(Sub(Sub(K(-1), Y), Z), Call(nameof(double.Sin), Call(nameof(double.Cos), Z))),
            Add(Sub(Y, Z), Sub(Call(nameof(double.Log), Y), X)),
            Sub(Sub(Pow(K(1e300), X), Z), X),
        ];
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            Assert.IsTrue(StrictlyEqual(once, S(once)), Text(source) + " gave " + Text(once) + ", then " + Text(S(once)));
            AssertSameValues(source, once);

            ExpressionSimplifier.LeadingSubtrahendOrderDisabled = true;
            try
            {
                Expression historical = S(source);
                Assert.IsFalse(StrictlyEqual(historical, S(historical)), "historical cycle expected for " + Text(source));
            }
            finally
            {
                ExpressionSimplifier.LeadingSubtrahendOrderDisabled = false;
            }
        }
    }

    // ---------------------------------------------------------------- 12.3: adversarial cases

    /// <summary>
    /// The equal-base merge reads <see cref="double"/> factors only, as the binary rule does (<see cref="Expression.Power(Expression,
    /// Expression)"/> exists for <see cref="double"/> only): integral, <see cref="float"/> and <see cref="decimal"/> products keep their
    /// factors, and a product with a custom operator is one atomic factor.
    /// </summary>
    [TestMethod]
    public void EqualBases_OtherTypesAndCustomOperators_AreKept()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        ParameterExpression j = Expression.Parameter(typeof(int), "j");
        Assert.AreEqual("i * (i * j)", Text(S(Mul(Mul(i, i), j))));

        ParameterExpression f = Expression.Parameter(typeof(float), "f");
        ParameterExpression g = Expression.Parameter(typeof(float), "g");
        Assert.AreEqual("f * (f * g)", Text(S(Mul(Mul(f, f), g))));

        ParameterExpression m = Expression.Parameter(typeof(decimal), "m");
        ParameterExpression n = Expression.Parameter(typeof(decimal), "n");
        Expression decimalResult = S(Mul(Mul(m, m), n));
        Assert.IsFalse(Text(decimalResult).Contains("**", StringComparison.Ordinal), Text(decimalResult));

        Expression custom = Expression.Multiply(X, X, typeof(ExpressionSimplifierFlattenMultiplicativeTests).GetMethod(nameof(CustomMultiply), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static));
        Expression customResult = S(Mul(custom, X));
        Assert.IsTrue(customResult is BinaryExpression { NodeType: ExpressionType.Multiply }, Text(customResult));
        Assert.IsTrue(ContainsMethod(customResult), "the custom operator survives: " + Text(customResult));
    }

    /// <summary>A custom multiplication operator, distinct from the intrinsic one (it is never merged).</summary>
    /// <param name="left">The left value.</param>
    /// <param name="right">The right value.</param>
    /// <returns>The product.</returns>
    private static double CustomMultiply(double left, double right) => left * right;

    /// <summary>Tells whether a tree holds a binary node with a custom method.</summary>
    /// <param name="expression">The tree.</param>
    /// <returns><see langword="true"/> when one node carries a method.</returns>
    private static bool ContainsMethod(Expression expression) => expression switch
    {
        BinaryExpression { Method: not null } => true,
        BinaryExpression binary => ContainsMethod(binary.Left) || ContainsMethod(binary.Right),
        UnaryExpression unary => ContainsMethod(unary.Operand),
        _ => false,
    };

    /// <summary>
    /// A shared factor of a DAG keeps its multiplicity: <c>s * s</c> with a shared <c>s = x * y</c> is the square the binary rule
    /// builds, and <c>s * (s * y)</c> keeps every occurrence of <c>x</c> and <c>y</c> (five factors), the two <c>y</c> at the tail merged.
    /// </summary>
    [TestMethod]
    public void EqualBases_SharedNodes_KeepTheirMultiplicity()
    {
        Expression shared = Mul(X, Y);
        AssertOneCall(Mul(shared, shared), "(x * y) ** 2");
        AssertOneCall(Mul(shared, Mul(shared, Y)), "x * (y * (x * (y ** 2)))");
    }

    /// <summary>
    /// The user-code guard (mission DUAL, decision kept by the owner): when user code is reachable in the operation, the order of a
    /// rewritten <c>(-a) + s</c> and the equal-base merge keep the historical engine, so the comparisons that may run user code keep
    /// their number and order. Here the reachable code is the conversion of a value implementing <see cref="IConvertible"/>, behind the inert carrier
    /// <c>Math.Truncate((value as double?) ?? 1)</c> of the DUAL review (it evaluates to <c>1</c>).
    /// </summary>
    [TestMethod]
    public void ReachableUserCode_KeepsTheHistoricalEngine()
    {
        Expression carrier = Expression.Call(typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!,
            Expression.Coalesce(Expression.TypeAs(Expression.Constant(new ConvertibleOne(), typeof(object)), typeof(double?)), K(1)));
        Expression[] sources =
        [
            Add(Sub(K(0), X), Add(Sub(K(0), Y), Div(Z, carrier))),
            Div(Mul(Mul(X, Y), Y), carrier),
        ];
        foreach (Expression source in sources)
        {
            Expression current = S(source);
            ExpressionSimplifier.LeadingSubtrahendOrderDisabled = true;
            ExpressionSimplifier.EqualBaseFactorMergeDisabled = true;
            Expression historical;
            try
            {
                historical = S(source);
            }
            finally
            {
                ExpressionSimplifier.LeadingSubtrahendOrderDisabled = false;
                ExpressionSimplifier.EqualBaseFactorMergeDisabled = false;
            }

            Assert.IsTrue(StrictlyEqual(historical, current), Text(source) + ": " + Text(current) + " instead of " + Text(historical));
        }
    }

    /// <summary>A value whose conversion is user code (<see cref="IConvertible"/>), evaluating to <c>1</c>.</summary>
    private sealed class ConvertibleOne : IConvertible
    {
        /// <inheritdoc/>
        public TypeCode GetTypeCode() => TypeCode.Object;

        /// <inheritdoc/>
        public bool ToBoolean(IFormatProvider? provider) => true;

        /// <inheritdoc/>
        public byte ToByte(IFormatProvider? provider) => 1;

        /// <inheritdoc/>
        public char ToChar(IFormatProvider? provider) => '1';

        /// <inheritdoc/>
        public DateTime ToDateTime(IFormatProvider? provider) => DateTime.UnixEpoch;

        /// <inheritdoc/>
        public decimal ToDecimal(IFormatProvider? provider) => 1m;

        /// <inheritdoc/>
        public double ToDouble(IFormatProvider? provider) => 1.0;

        /// <inheritdoc/>
        public short ToInt16(IFormatProvider? provider) => 1;

        /// <inheritdoc/>
        public int ToInt32(IFormatProvider? provider) => 1;

        /// <inheritdoc/>
        public long ToInt64(IFormatProvider? provider) => 1;

        /// <inheritdoc/>
        public sbyte ToSByte(IFormatProvider? provider) => 1;

        /// <inheritdoc/>
        public float ToSingle(IFormatProvider? provider) => 1f;

        /// <inheritdoc/>
        public string ToString(IFormatProvider? provider) => "1";

        /// <inheritdoc/>
        public object ToType(Type conversionType, IFormatProvider? provider) => Convert.ChangeType(1.0, conversionType, provider);

        /// <inheritdoc/>
        public ushort ToUInt16(IFormatProvider? provider) => 1;

        /// <inheritdoc/>
        public uint ToUInt32(IFormatProvider? provider) => 1;

        /// <inheritdoc/>
        public ulong ToUInt64(IFormatProvider? provider) => 1;
    }

    /// <summary>
    /// The marks of both corrections are thread-static and restored in <see langword="finally"/>: simplifications running at the
    /// same time on several threads give the results of a lone simplification.
    /// </summary>
    [TestMethod]
    public void ConcurrentSimplifications_GiveTheSequentialResults()
    {
        Expression[] sources =
        [
            Add(Sub(K(0), X), Add(Sub(K(0), Y), Div(Z, W))),
            Add(Sub(K(0), Y), Add(Sub(K(0), X), Pow(Z, W))),
            Div(Mul(Y, X), Div(K(3), Pow(X, K(2)))),
            Add(Sub(Sub(K(-1), Y), Z), Call(nameof(double.Sin), Z)),
        ];
        string[] expected = sources.Select(source => Text(S(source))).ToArray();
        var simplifier = new ExpressionSimplifier();
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        System.Threading.Tasks.Parallel.For(0, 200, iteration =>
        {
            int index = iteration % sources.Length;
            string actual = Text(simplifier.Simplify(sources[index]));
            if (actual != expected[index]) failures.Add(actual);
        });
        Assert.AreEqual(0, failures.Count, string.Join(" | ", failures.Take(3)));
    }

    // ---------------------------------------------------------------- 12.4: factorings

    /// <summary>
    /// Non-regression of the factorings of the earlier missions: the cancellation of identical quotient factors under the dual
    /// convention (review P2.2 of DUAL), whatever the association, and the factoring of a product added twice.
    /// </summary>
    [TestMethod]
    public void Factorings_DoNotDependOnTheAssociation()
    {
        Expression quotient() => Div(X, Y);
        AssertOneCall(Add(Sub(Mul(K(5), W), Mul(K(2), quotient())), Mul(K(2), quotient())), "5 * w");
        AssertOneCall(Add(Mul(K(5), W), Sub(Mul(K(2), quotient()), Mul(K(2), quotient()))), "5 * w");
        AssertOneCall(Sub(Mul(K(5), W), Sub(Mul(K(2), quotient()), Mul(K(2), quotient()))), "5 * w");
    }
}
