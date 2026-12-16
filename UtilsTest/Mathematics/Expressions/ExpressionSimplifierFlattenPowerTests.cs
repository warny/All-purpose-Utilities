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
/// Mission FLATTEN-POWER (<c>docs/expressions/SimplifierFlatten.md</c> §41): the three ordinary representations of a power
/// (<see cref="Expression.Power(Expression, Expression)"/>, <see cref="Math.Pow(double, double)"/>, <see cref="double.Pow(double, double)"/>)
/// are treated alike (L-21), and the raw fractional or symbolic powers are atomic factors of the multiplicative normal form (L-16b).
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierFlattenPowerTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, X, Y, Z];

    private static readonly MethodInfo SinMethod = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!;
    private static readonly MethodInfo MathPowMethod = typeof(Math).GetMethod(nameof(Math.Pow), [typeof(double), typeof(double)])!;
    private static readonly MethodInfo DoublePowMethod = typeof(double).GetMethod(nameof(double.Pow), [typeof(double), typeof(double)])!;
    private static readonly MethodInfo MathFPowMethod = typeof(MathF).GetMethod(nameof(MathF.Pow), [typeof(float), typeof(float)])!;
    private static readonly MethodInfo FloatPowMethod = typeof(float).GetMethod(nameof(float.Pow), [typeof(float), typeof(float)])!;

    /// <summary>The number of evaluations of <see cref="Observe"/>.</summary>
    [ThreadStatic]
    private static int s_observations;

    /// <summary>A user method that counts its evaluations: observable for the effect analysis.</summary>
    /// <param name="value">The argument.</param>
    /// <returns><paramref name="value"/> plus one.</returns>
    public static double Observe(double value)
    {
        s_observations++;
        return value + 1;
    }

    /// <summary>A user power: the same signature as <see cref="Math.Pow(double, double)"/>, never the intrinsic.</summary>
    /// <param name="left">The base.</param>
    /// <param name="right">The exponent.</param>
    /// <returns>The power.</returns>
    public static double Pow(double left, double right) => Math.Pow(left, right);

    private static Expression Mul(Expression left, Expression right) => Expression.Multiply(left, right);

    private static Expression Div(Expression left, Expression right) => Expression.Divide(left, right);

    private static Expression C(double value) => Expression.Constant(value);

    private static Expression Power(Expression left, Expression right) => Expression.Power(left, right);

    private static Expression MathPow(Expression left, Expression right) => Expression.Call(MathPowMethod, left, right);

    private static Expression DoublePow(Expression left, Expression right) => Expression.Call(DoublePowMethod, left, right);

    private static Expression Sin(Expression argument) => Expression.Call(SinMethod, argument);

    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    private static Expression S(Expression source) => new ExpressionSimplifier().Simplify(source);

    /// <summary>The three ordinary representations of <c>left ** right</c>.</summary>
    private static readonly Func<Expression, Expression, Expression>[] Representations = [Power, MathPow, DoublePow];

    /// <summary>
    /// Asserts that <paramref name="source"/> reaches its fixed point in one call and returns that fixed point's text.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <returns>The text of the first result.</returns>
    private static string OneCall(Expression source)
    {
        Expression first = S(source);
        Expression second = S(first);
        Assert.AreEqual(Text(first), Text(second), "not a fixed point after one call: " + Text(source));
        return Text(first);
    }

    // ---------------------------------------------------------------- L-21: classification and preparation of the Pow calls

    /// <summary>
    /// C1/C2: <c>Pow</c> was already a total floating function. The intrinsic power methods of <see cref="double"/> are inert, as the
    /// ordinary power node is; the <see cref="float"/> ones are inert too (a classification, not a conversion: no <c>float</c> power
    /// node is built); a user method of the same name and signature is observable.
    /// </summary>
    [TestMethod]
    public void PowMethods_AreClassifiedByProvenanceNotByName()
    {
        ParameterExpression f = Expression.Parameter(typeof(float), "f");
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Power(X, C(2)))));
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(MathPow(X, C(2)))));
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(DoublePow(X, Y))));
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Expression.Call(MathFPowMethod, f, f))));
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Expression.Call(FloatPowMethod, f, f))));

        MethodInfo user = typeof(ExpressionSimplifierFlattenPowerTests).GetMethod(nameof(Pow))!;
        Assert.IsFalse(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Expression.Call(user, X, C(2)))));
        Assert.IsFalse(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Expression.Power(X, C(2), user))));

        // The float calls stay calls: the conversion rules are declared for double only.
        Expression floatCall = Expression.Call(MathFPowMethod, f, Expression.Constant(2f));
        Assert.AreEqual(ExpressionType.Call, new ExpressionSimplifier().Simplify(floatCall).NodeType);
    }

    /// <summary>
    /// C3: the inertness of the call never hides the effects of its arguments: an observable argument makes the call observable,
    /// and the simplification keeps its evaluations (count and order) in a product.
    /// </summary>
    [TestMethod]
    public void PowArguments_KeepTheirEffects()
    {
        MethodInfo observe = typeof(ExpressionSimplifierFlattenPowerTests).GetMethod(nameof(Observe))!;
        foreach (Func<Expression, Expression, Expression> pow in Representations)
        {
            Expression[] sources =
            [
                Mul(pow(Expression.Call(observe, X), C(2)), Y),
                Mul(pow(X, Expression.Call(observe, Y)), Mul(X, Y)),
                Mul(pow(Expression.Call(observe, X), Expression.Call(observe, Y)), pow(Expression.Call(observe, X), C(0.5))),
            ];
            foreach (Expression source in sources)
            {
                Assert.IsFalse(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(source)), Text(source));
                Expression result = S(source);
                var parameters = new[] { X, Y };
                Func<double, double, double> expected = Expression.Lambda<Func<double, double, double>>(source, parameters).Compile();
                Func<double, double, double> actual = Expression.Lambda<Func<double, double, double>>(result, parameters).Compile();
                s_observations = 0;
                double e = expected(0.7, 1.3);
                int expectedCount = s_observations;
                s_observations = 0;
                double a = actual(0.7, 1.3);
                Assert.AreEqual(expectedCount, s_observations, "evaluations of " + Text(source) + " -> " + Text(result));
                Assert.AreEqual(e, a, 1e-12 * Math.Max(1, Math.Abs(e)), Text(source) + " -> " + Text(result));
            }
        }
    }

    /// <summary>
    /// C5 (L-21): the conversion of a <c>Pow</c> call runs the power rules on the arguments the call prepared, without preparing them a
    /// second time: the prepared arguments are transformed exactly as often as the operands of the power node (the former conversion,
    /// <c>TransformCore(Expression.Power(left, right))</c>, transformed each of them once more).
    /// </summary>
    [TestMethod]
    public void PowCalls_PrepareTheirArgumentsOnce()
    {
        int? reference = null;
        foreach (Func<Expression, Expression, Expression> pow in Representations)
        {
            Expression source = pow(Sin(Expression.Add(X, C(0))), Expression.Add(Y, C(0)));
            var collector = new ExpressionTraceCollector();
            Expression result;
            using (ExpressionTransformTracing.Begin(collector))
            {
                result = S(source);
            }

            Assert.AreEqual("Double.Sin(x) ** y", Text(result));
            ExpressionTransformEvent[] events = collector.GetEvents();
            int preparedArguments = events.Count(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.Input is not null
                && (Text(e.Input) == "Double.Sin(x)" || Text(e.Input) == "y"));
            reference ??= preparedArguments;
            Assert.AreEqual(reference, preparedArguments, "a prepared argument was transformed again: " + Text(source));
        }
    }

    /// <summary>
    /// J1 (L-21): the three representations give the same result, in isolation and in products and quotients, each in one call; an
    /// integer exponent is distributed in the normal form whatever the representation.
    /// </summary>
    [TestMethod]
    public void PowRepresentations_AreTreatedAlike()
    {
        Func<Func<Expression, Expression, Expression>, Expression>[] templates =
        [
            pow => pow(A, C(2)),
            pow => Mul(pow(A, C(2)), B),
            pow => Div(pow(A, C(2)), B),
            pow => Div(B, pow(A, C(2))),
            pow => Mul(pow(A, C(2)), A),
            pow => Mul(Mul(pow(A, C(2)), Sin(Z)), A),
            pow => Mul(pow(A, C(2)), C(3)),
            pow => Mul(A, Mul(B, Mul(pow(X, C(2)), Sin(Z)))),
            pow => pow(Mul(A, B), C(2)),
            pow => Mul(pow(A, C(2)), pow(A, C(3))),
        ];
        foreach (Func<Func<Expression, Expression, Expression>, Expression> template in templates)
        {
            string reference = OneCall(template(Power));
            Assert.AreEqual(reference, OneCall(template(MathPow)), "Math.Pow: " + reference);
            Assert.AreEqual(reference, OneCall(template(DoublePow)), "double.Pow: " + reference);
        }
    }

    // ---------------------------------------------------------------- L-16b: raw fractional and symbolic powers

    /// <summary>Simplifies <paramref name="source"/> with the raw powers refused (the engine before L-16b).</summary>
    /// <param name="source">The source.</param>
    /// <returns>The result.</returns>
    private static Expression Historical(Expression source)
    {
        ExpressionSimplifier.MultiplicativeRawPowersDisabled = true;
        try
        {
            return S(source);
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeRawPowersDisabled = false;
        }
    }

    /// <summary>Simplifies <paramref name="source"/> and returns the admission counters.</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">Receives the result.</param>
    /// <returns>The counters.</returns>
    private static FlattenAdmissionStatistics Measure(Expression source, out Expression result)
    {
        FlattenAdmissionStatistics? previous = ExpressionSimplifier.AdmissionStatistics;
        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            result = S(source);
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = previous;
        }

        return statistics;
    }

    /// <summary>The number of transformation entries of one simplification of <paramref name="source"/>.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The number of <see cref="ExpressionTransformEventKind.TransformEnter"/> events.</returns>
    private static int Visits(Expression source)
    {
        var collector = new ExpressionTraceCollector(1_000_000, ExpressionTraceRetention.KeepFirst);
        using (ExpressionTransformTracing.Begin(collector))
        {
            S(source);
        }

        return collector.GetEvents().Count(e => e.Kind == ExpressionTransformEventKind.TransformEnter);
    }

    /// <summary>A left comb of <paramref name="factors"/>.</summary>
    /// <param name="factors">The factors.</param>
    /// <returns>The product.</returns>
    private static Expression Product(IEnumerable<Expression> factors) => factors.Aggregate(Mul);

    /// <summary>
    /// D/E8: a raw fractional or symbolic power is an atomic factor of the normal form, and the factors of one base are merged wherever
    /// they stand, in one call and whatever the representation of the powers: the merges the binary rule made for adjacent factors.
    /// </summary>
    [TestMethod]
    public void DistantPowers_MergeAsAdjacentOnes()
    {
        (Func<Func<Expression, Expression, Expression>, Expression> Source, string Expected)[] cases =
        [
            (pow => Mul(Mul(pow(X, A), Sin(Z)), pow(X, B)), "(x ** (a + b)) * Double.Sin(z)"),
            (pow => Mul(Mul(pow(X, A), Y), pow(X, B)), "y * (x ** (a + b))"),
            (pow => Mul(Mul(X, Y), pow(X, C(0.5))), "y * (x ** 1.5)"),
            (pow => Mul(Mul(pow(X, C(0.5)), Sin(Z)), X), "(x ** 1.5) * Double.Sin(z)"),
            (pow => Mul(Mul(pow(X, C(2)), Y), pow(X, A)), "y * (x ** (2 + a))"),
            (pow => Mul(Mul(pow(Sin(Z), A), Y), pow(Sin(Z), B)), "y * (Double.Sin(z) ** (a + b))"),
            (pow => Mul(Mul(pow(Expression.Add(X, Y), A), Z), pow(Expression.Add(Y, X), B)), "z * ((x + y) ** (a + b))"),
            (pow => Mul(Mul(pow(X, A), pow(X, B)), pow(X, Expression.Subtract(C(0), A))), "x ** b"),
            (pow => Mul(Mul(pow(X, A), Y), pow(X, Expression.Subtract(Expression.Subtract(C(0), A), C(2)))), "y / (x ** 2)"),
            (pow => Mul(Mul(pow(X, C(0.5)), Y), pow(X, C(0.5))), "y * x"),
        ];
        foreach ((Func<Func<Expression, Expression, Expression>, Expression> source, string expected) in cases)
        {
            foreach (Func<Expression, Expression, Expression> pow in Representations)
            {
                Assert.AreEqual(expected, OneCall(source(pow)), Text(source(pow)));
            }
        }
    }

    /// <summary>
    /// D5: the merges of adjacent factors are the historical ones: with the factors next to each other, the result is the result of the
    /// engine that refuses the raw powers (the binary rule merging them level by level).
    /// </summary>
    [TestMethod]
    public void AdjacentPowers_KeepTheHistoricalMerges()
    {
        Expression[] sources =
        [
            Mul(A, Power(A, X)),
            Mul(Power(A, X), Power(A, Y)),
            Mul(A, Power(A, C(0.5))),
            Mul(Power(A, X), Power(A, X)),
            Mul(Power(A, C(0.5)), Power(A, C(0.5))),
            Mul(Power(Expression.Add(A, B), X), Power(Expression.Add(A, B), Y)),
            Mul(Sin(Z), Power(Sin(Z), X)),
            Mul(Power(A, Expression.Add(X, C(0.5))), A),
            Mul(Power(A, Expression.Add(X, Y)), Power(A, Expression.Add(Y, Z))),
            Mul(Y, Mul(Power(A, X), Power(A, Y))),
            Div(Power(A, X), Power(A, X)),
            Mul(Mul(Power(A, X), Power(A, Y)), Power(A, Z)),
            // A composite base keeps the levels (campaign gen#2609): its factor would be crossed by the chain and the merge lost.
            Mul(Div(Z, B), Power(Div(Z, B), Expression.Negate(X))),
            Mul(Mul(Z, B), Power(Mul(Z, B), X)),
            Mul(Expression.Negate(Z), Power(Expression.Negate(Z), X)),
            Mul(Power(Power(X, A), B), Power(X, A)),
            // A merged power keeps the place of the group (campaign family powfrac).
            Mul(Mul(Power(A, C(0.5)), Power(B, C(1.5))), A),
        ];
        foreach (Expression source in sources)
        {
            Assert.AreEqual(Text(Historical(source)), OneCall(source), Text(source));
        }
    }

    /// <summary>
    /// E9: a power of a power is never merged with its base, the identity the rule never applies (<c>(x ** a) ** 2</c> is not
    /// <c>x ** (2 * a)</c> for a negative <c>x</c>); two occurrences of one power do merge, as the rule merges them.
    /// </summary>
    [TestMethod]
    public void PowersOfPowers_AreNeverMergedWithTheirBase()
    {
        Assert.AreEqual("(x ** a) ** 2", OneCall(Power(Power(X, A), C(2))));
        Assert.AreEqual("b * ((x ** a) ** 2)", OneCall(Mul(Power(Power(X, A), C(2)), B)));
        Assert.AreEqual("(x ** a) ** 3", OneCall(Mul(Power(Power(X, A), C(2)), Power(X, A))));
        Assert.AreEqual("(x ** 0.5) ** 2", OneCall(Power(Power(X, C(0.5)), C(2))));
        Assert.AreEqual("(x ** 2) ** 0.5", OneCall(Power(Power(X, C(2)), C(0.5))));
        Assert.AreEqual("x ** (2 * a)", OneCall(Mul(Power(X, A), Power(X, A))));
        Assert.AreEqual("y * (x ** (2 * a))", OneCall(Mul(Mul(Power(X, A), Y), Power(X, A))));
        // A power of a product by a non-integer exponent is never distributed (D4).
        Assert.AreEqual("(x * y) ** a", OneCall(Power(Mul(X, Y), A)));
        Assert.AreEqual("z * ((x * y) ** 0.5)", OneCall(Mul(Power(Mul(X, Y), C(0.5)), Z)));
    }

    /// <summary>
    /// The signature and the canonical key only preselect the bases: free parameters tie in the key, so <c>x - y</c> and <c>y - x</c>
    /// share the key and the signature; only the comparison of the binary rule merges, and it keeps them apart.
    /// </summary>
    [TestMethod]
    public void TiedBases_AreComparedNotMergedByKey()
    {
        Expression xy = Expression.Subtract(X, Y);
        Expression yx = Expression.Subtract(Y, X);
        Expression distinct = Mul(Mul(Power(xy, A), Z), Power(yx, B));
        Assert.AreEqual(Text(Historical(distinct)), OneCall(distinct));
        StringAssert.Contains(OneCall(distinct), "** a");
        StringAssert.Contains(OneCall(distinct), "** b");

        Expression equal = Mul(Mul(Power(xy, A), Z), Power(Expression.Subtract(X, Y), B));
        FlattenAdmissionStatistics statistics = Measure(equal, out _);
        Assert.IsTrue(statistics.PowerBaseComparisons >= 1, "bases compared: " + statistics.PowerBaseComparisons);
        Assert.AreEqual(1, statistics.PowerBaseMerges);
    }

    /// <summary>
    /// E10: the two sides of a quotient are never merged into one power (<c>a ** x / a ** y</c> is not <c>a ** (x - y)</c>, which the
    /// rules never write); a factor of one side merges with the factors of the same side only.
    /// </summary>
    [TestMethod]
    public void Quotients_KeepTheirSidesApart()
    {
        Assert.AreEqual("(x ** a) / (x ** b)", OneCall(Div(Power(X, A), Power(X, B))));
        Assert.AreEqual("(x ** a) / x", OneCall(Div(Power(X, A), X)));
        Assert.AreEqual("x / (x ** a)", OneCall(Div(X, Power(X, A))));
        Assert.AreEqual("1", OneCall(Div(Power(X, A), Power(X, A))));
        Assert.AreEqual("y / (x ** (a + b))", OneCall(Div(Y, Mul(Power(X, A), Power(X, B)))));
        Assert.AreEqual("(y * (x ** (a + y))) / (z * (x ** b))", OneCall(Mul(Div(Mul(Power(X, A), Y), Mul(Power(X, B), Z)), Power(X, Y))));
        // A factor of the other side cancels with its equal, as the binary rules cancel it.
        Assert.AreEqual("(y * (x ** a)) / z", OneCall(Mul(Div(Mul(Power(X, A), Y), Mul(Power(X, B), Z)), Power(X, B))));
        Assert.AreEqual("y * (x ** b)", OneCall(Div(Mul(Mul(Power(X, A), Power(X, B)), Y), Power(X, A))));
    }

    /// <summary>
    /// B/D: families E to I of the mission (a power of one base whose exponent is fractional or symbolic, times calls, on the levels of a
    /// long product) are no longer exponential: the first call is a fixed point, and the transformation visits grow linearly with the
    /// length of the product (each power prepared once). The raw powers are counted by the admission.
    /// </summary>
    [TestMethod]
    public void LongProductsOfRawPowers_AreTreatedOnce()
    {
        Func<Expression, Expression>[] factors =
        [
            x => Power(x, C(0.5)),
            x => Power(x, Y),
            x => MathPow(x, C(0.5)),
            x => MathPow(x, Y),
            x => DoublePow(x, Y),
        ];
        foreach (Func<Expression, Expression> factor in factors)
        {
            int Count(int n)
            {
                ParameterExpression[] xs = Enumerable.Range(0, n).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
                Expression source = Mul(Product(xs.Select(x => factor(x))), Sin(Z));
                Expression result = S(source);
                Assert.AreEqual(Text(result), Text(S(result)), "not a fixed point: " + Text(source));
                return Visits(source);
            }

            int small = Count(8);
            int large = Count(32);
            Assert.IsTrue(large <= 4 * small, $"{Text(factor(X))}: {small} visits for 8 factors, {large} for 32");
        }

        FlattenAdmissionStatistics statistics = Measure(Mul(Mul(Power(X, A), Sin(Z)), Power(X, B)), out _);
        Assert.IsTrue(statistics.RawPowerAdmissions >= 2, "raw powers admitted: " + statistics.RawPowerAdmissions);
        Assert.AreEqual(1, statistics.PowerBaseMerges);
    }

    /// <summary>
    /// E11/I: a long product of powers of one base sums the exponents once (a linear chain of distinct parameters), not one growing sum
    /// per factor: the visits grow linearly with the number of powers.
    /// </summary>
    [TestMethod]
    public void ExponentSums_AreLinear()
    {
        int Count(int n)
        {
            ParameterExpression[] ys = Enumerable.Range(0, n).Select(i => Expression.Parameter(typeof(double), "y" + i)).ToArray();
            ParameterExpression[] xs = Enumerable.Range(0, n).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
            Expression source = Product(ys.Zip(xs, (y, x) => new[] { Power(X, y), x }).SelectMany(p => p));
            Expression result = S(source);
            Assert.AreEqual(Text(result), Text(S(result)), "not a fixed point at " + n);
            return Visits(source);
        }

        int small = Count(32);
        int large = Count(128);
        Assert.IsTrue(large <= 5 * small, $"{small} visits for 32 powers, {large} for 128");
    }

    /// <summary>
    /// D/H: only the ordinary inert powers are atomic factors. A power by a user method, a power whose operand runs user code, and the
    /// powers of a chain while the switch is on keep the historical treatment, the same result as the engine before L-16b.
    /// </summary>
    [TestMethod]
    public void NonOrdinaryPowers_KeepTheHistoricalTreatment()
    {
        MethodInfo user = typeof(ExpressionSimplifierFlattenPowerTests).GetMethod(nameof(Pow))!;
        MethodInfo observe = typeof(ExpressionSimplifierFlattenPowerTests).GetMethod(nameof(Observe))!;
        Expression[] sources =
        [
            Mul(Mul(Expression.Power(X, A, user), Sin(Z)), Expression.Power(X, B, user)),
            Mul(Mul(Power(X, Expression.Call(observe, A)), Sin(Z)), Power(X, B)),
            Mul(Mul(Power(Expression.Call(observe, X), A), Y), Power(Expression.Call(observe, X), B)),
            Mul(Mul(Expression.Call(user, X, A), Y), Expression.Call(user, X, B)),
        ];
        foreach (Expression source in sources)
        {
            FlattenAdmissionStatistics statistics = Measure(source, out Expression result);
            Assert.AreEqual(0, statistics.RawPowerAdmissions, Text(source));
            Assert.AreEqual(Text(Historical(source)), Text(result), Text(source));
        }

        Expression ordinary = Mul(Mul(Power(X, A), Sin(Z)), Power(X, B));
        Assert.AreEqual("(x ** a) * ((x ** b) * Double.Sin(z))", Text(Historical(ordinary)));
    }

    /// <summary>
    /// G: the merges keep the numeric contract of the binary rule. On sample points (zeros, negative bases, infinities, NaN, subnormals)
    /// the merged form of distant factors evaluates as the historical merge of the same factors made adjacent, and the integer part of
    /// a merged exponent is never rounded below the bound (2^53).
    /// </summary>
    [TestMethod]
    public void MergedPowers_EvaluateAsTheHistoricalMerge()
    {
        (Expression Distant, Expression Adjacent)[] pairs =
        [
            (Mul(Mul(Power(X, A), Y), Power(X, B)), Mul(Y, Mul(Power(X, A), Power(X, B)))),
            (Mul(Mul(X, Y), Power(X, C(0.5))), Mul(Y, Mul(X, Power(X, C(0.5))))),
            (Mul(Mul(Power(X, C(0.5)), Y), Power(X, C(0.5))), Mul(Y, Mul(Power(X, C(0.5)), Power(X, C(0.5))))),
            (Mul(Mul(Power(X, A), Y), Power(X, A)), Mul(Y, Mul(Power(X, A), Power(X, A)))),
        ];
        double[] values = [0, -0.0, 1, -1, 2, -4, 0.5, double.Epsilon, double.PositiveInfinity, double.NegativeInfinity, double.NaN, 1e300];
        var parameters = new[] { X, Y, A, B };
        foreach ((Expression distant, Expression adjacent) in pairs)
        {
            Expression merged = S(distant);
            Expression historical = Historical(adjacent);
            Func<double, double, double, double, double> actual = Expression.Lambda<Func<double, double, double, double, double>>(merged, parameters).Compile();
            Func<double, double, double, double, double> expected = Expression.Lambda<Func<double, double, double, double, double>>(historical, parameters).Compile();
            foreach (double x in values)
            {
                foreach (double a in values)
                {
                    foreach (double b in new[] { 0.5, -1, 3 })
                    {
                        double e = expected(x, 1.5, a, b);
                        double r = actual(x, 1.5, a, b);
                        Assert.IsTrue(e.Equals(r) || Math.Abs(e - r) <= 1e-12 * Math.Abs(e), $"{Text(distant)} -> {Text(merged)} at x={x}, a={a}, b={b}: {r} instead of {e} ({Text(historical)})");
                    }
                }
            }
        }

        // ((-1) * (-1)) ** 0.5: a power of a product is not distributed, whatever its constants.
        Expression negativeProduct = Power(Mul(C(-1), Mul(C(-1), X)), C(0.5));
        Assert.AreEqual(Text(Historical(negativeProduct)), OneCall(negativeProduct));

        // An exponent at the bound: the integer part stays exact (2^53 - 1 + 1 = 2^53).
        double bound = 9007199254740991;
        Expression atBound = Mul(Mul(X, Y), Power(X, Expression.Add(A, C(bound))));
        Assert.AreEqual(Text(Historical(Mul(Y, Mul(X, Power(X, Expression.Add(A, C(bound))))))), OneCall(atBound));
    }

    /// <summary>
    /// H/I: a shared power (one node object several times, a DAG) and a chain whose bases need comparisons are merged as their copies,
    /// and a merge that folds to a special constant is finished as the binary rule's merge was.
    /// </summary>
    [TestMethod]
    public void SharedAndSpecialPowers_AreMergedAsCopies()
    {
        Expression shared = Power(Expression.Add(X, Y), A);
        Assert.AreEqual(OneCall(Mul(Mul(Power(Expression.Add(X, Y), A), Z), Power(Expression.Add(X, Y), A))), OneCall(Mul(Mul(shared, Z), shared)));
        Assert.AreEqual("z * ((x + y) ** (2 * a))", OneCall(Mul(Mul(shared, Z), shared)));

        // 0.5 ** x * 0.5 ** (2000 - x) folds to 0: the product is 0 * y, as the binary merge of the adjacent factors gives it.
        Expression special = Mul(Mul(Power(C(0.5), X), Y), Power(C(0.5), Expression.Subtract(C(2000), X)));
        Assert.AreEqual(Text(Historical(Mul(Y, Mul(Power(C(0.5), X), Power(C(0.5), Expression.Subtract(C(2000), X)))))), OneCall(special));
    }
}
