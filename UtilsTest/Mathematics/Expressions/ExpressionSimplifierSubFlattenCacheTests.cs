using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-SUBCACHE (<c>docs/expressions/SimplifierFlatten.md</c> §38): the built-in simplifier's additive rule declares
/// <c>[CacheSubFlatten(ExpressionType.Multiply)]</c>, and the global factoring reads one analysis per term (its factors, keys and the
/// multiplicity of each base, R9). The cache is functionally transparent: with it and without it, every case gives the same tree and the
/// same values, free and bound, under every policy.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierSubFlattenCacheTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression C = Expression.Parameter(typeof(double), "c");
    private static readonly ParameterExpression D = Expression.Parameter(typeof(double), "d");
    private static readonly ParameterExpression E = Expression.Parameter(typeof(double), "e");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression[] Parameters = [A, B, C, D, E, X, Y];

    /// <summary>Sample points, one value per parameter of <see cref="Parameters"/>.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, 1.5, -2.25, 3.75, 1.25, -0.5, 2.5],
        [-5.5, -7.0, 11.0, 0.125, 3.0, 1.75, -1.5],
    ];

    private static Expression Mul(Expression left, Expression right) => Expression.Multiply(left, right);

    private static Expression Div(Expression left, Expression right) => Expression.Divide(left, right);

    private static Expression Add(Expression left, Expression right) => Expression.Add(left, right);

    private static Expression Pow(Expression left, double right) => Expression.Power(left, Expression.Constant(right));

    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>The cases of the brief (§18).</summary>
    /// <returns>A name and the source.</returns>
    private static IEnumerable<(string Name, Expression Source)> Cases()
    {
        yield return ("abc+abd+abe", Add(Add(Mul(Mul(A, B), C), Mul(Mul(A, B), D)), Mul(Mul(A, B), E)));
        yield return ("(ab)^3+(ac)^2", Add(Pow(Mul(A, B), 3), Pow(Mul(A, C), 2)));
        yield return ("(ab)^2+ac", Add(Pow(Mul(A, B), 2), Mul(A, C)));
        yield return ("a^4 b+a^2 c", Add(Mul(Pow(A, 4), B), Mul(Pow(A, 2), C)));
        yield return ("ab/c+ad/c", Add(Div(Mul(A, B), C), Div(Mul(A, D), C)));
        yield return ("ab/(cd)+ae/(cd)", Add(Div(Mul(A, B), Mul(C, D)), Div(Mul(A, E), Mul(C, D))));
        yield return ("aba+a^2", Add(Mul(Mul(A, B), A), Pow(A, 2)));
        yield return ("a^2 b a^3+a^4", Add(Mul(Mul(Pow(A, 2), B), Pow(A, 3)), Pow(A, 4)));
        yield return ("(x+c)y(c+x)", Mul(Mul(Add(X, C), Y), Add(C, X)));
        yield return ("(ab)^3(ac)^2/b^2", Div(Mul(Pow(Mul(A, B), 3), Pow(Mul(A, C), 2)), Pow(B, 2)));
        yield return ("(a+b)(1E-300*1E-300)", Mul(Add(A, B), Mul(Expression.Constant(1E-300), Expression.Constant(1E-300))));
    }

    /// <summary>The policies the transparency is checked under.</summary>
    /// <returns>The options.</returns>
    private static IEnumerable<ExpressionSimplifierOptions> Policies()
    {
        yield return ExpressionSimplifierOptions.Default;
        yield return new ExpressionSimplifierOptions { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical };
        yield return new ExpressionSimplifierOptions { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive };
        yield return new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations };
        yield return new ExpressionSimplifierOptions { AggressiveSimplification = true };
    }

    /// <summary>Simplifies with the sub-flatten cache switched off (the engine of 208c9c5d for the extractions).</summary>
    /// <param name="simplifier">The simplifier.</param>
    /// <param name="source">The source.</param>
    /// <returns>The result.</returns>
    private static Expression WithoutCache(ExpressionSimplifier simplifier, Expression source)
    {
        ExpressionTransformer.SubFlattenCacheDisabled = true;
        try
        {
            return simplifier.Simplify(source);
        }
        finally
        {
            ExpressionTransformer.SubFlattenCacheDisabled = false;
        }
    }

    /// <summary>Asserts that a result computes the values of its source within the S3 latitude.</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">The result (free or bound).</param>
    private static void AssertSameValues(Expression source, Expression result)
    {
        Delegate expected = Expression.Lambda(source, Parameters).Compile();
        Delegate actual = Expression.Lambda(result is LambdaExpression lambda ? lambda.Body : result, Parameters).Compile();
        foreach (double[] sample in Samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double e = (double)expected.DynamicInvoke(arguments)!, a = (double)actual.DynamicInvoke(arguments)!;
            bool same = e.Equals(a) || double.IsFinite(e) && double.IsFinite(a) && Math.Abs(e - a) <= 1e-9 * Math.Max(Math.Abs(e), Math.Abs(a));
            Assert.IsTrue(same, $"{Text(result)}: {e} against {a}");
        }
    }

    /// <summary>
    /// §18 and L4: every case gives the same tree with and without the cache, free and bound, under every policy, a fixed point computing
    /// the values of its source.
    /// </summary>
    [TestMethod]
    public void Cache_IsFunctionallyTransparent()
    {
        foreach (ExpressionSimplifierOptions options in Policies())
        {
            foreach ((string name, Expression source) in Cases())
            {
                foreach (Expression input in new[] { source, Expression.Lambda(source, Parameters) })
                {
                    var simplifier = new ExpressionSimplifier { Options = options };
                    Expression with = simplifier.Simplify(input);
                    Expression without = WithoutCache(new ExpressionSimplifier { Options = options }, input);
                    Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(with, without), $"{options}: {name}: {Text(with)} against {Text(without)}");
                    Assert.AreEqual(Text(with), Text(without), name);
                    Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(with, new ExpressionSimplifier { Options = options }.Simplify(with)), $"{name}: not a fixed point {Text(with)}");
                    AssertSameValues(source, with);
                }
            }
        }
    }

    /// <summary>The founding examples of the brief (§2.1 to §2.3) give their factored forms in one call.</summary>
    [TestMethod]
    public void FoundingExamples_AreFactored()
    {
        Dictionary<string, Expression> cases = Cases().ToDictionary(static c => c.Name, static c => c.Source);
        // (a * b) * (c + d + e) in the canonical right-associated product.
        Assert.AreEqual("a * (b * (c + (d + e)))", Text(new ExpressionSimplifier().Simplify(cases["abc+abd+abe"])));
        Assert.AreEqual("((a * (b ** 3)) + (c ** 2)) * (a ** 2)", Text(new ExpressionSimplifier().Simplify(cases["(ab)^3+(ac)^2"])));
        Assert.AreEqual("(a * (b + d)) / c", Text(new ExpressionSimplifier().Simplify(cases["ab/c+ad/c"])));
    }

    /// <summary>
    /// R9: the global factoring builds one multiplicity table per analyzed term, never one per base and per factor: the queries equal the
    /// analyses, and the factors examined are the factors of the analyzed terms, whatever the number of rounds.
    /// </summary>
    [TestMethod]
    public void Multiplicities_AreComputedOncePerTerm()
    {
        foreach ((string name, Expression source) in Cases())
        {
            var statistics = new FlattenAdmissionStatistics();
            ExpressionSimplifier.AdmissionStatistics = statistics;
            try
            {
                new ExpressionSimplifier().Simplify(source);
            }
            finally
            {
                ExpressionSimplifier.AdmissionStatistics = null;
            }

            Assert.IsTrue(statistics.MultiplicityQueries <= statistics.MonomialAnalyses, $"{name}: {statistics.MultiplicityQueries} queries for {statistics.MonomialAnalyses} analyses");
        }
    }

    /// <summary>Simplifies <paramref name="source"/> and returns its admission counters.</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">Receives the result.</param>
    /// <returns>The counters.</returns>
    private static FlattenAdmissionStatistics Counted(Expression source, out Expression result)
    {
        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            result = new ExpressionSimplifier().Simplify(source);
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = null;
        }

        return statistics;
    }

    /// <summary>
    /// R8: the atomic factors are not compared pair by pair. Distinct sums of distinct parameters (their canonical keys are equal, the
    /// keys not telling free parameters apart) are told apart by the set of their parameters: no key and no comparison; two equal
    /// distant factors are merged; a collision of key and parameters (<c>a + 2b</c> and <c>b + 2a</c>) costs a comparison and is not
    /// merged.
    /// </summary>
    [TestMethod]
    public void AtomicFactors_AreNotComparedPairByPair()
    {
        ParameterExpression[] xs = Enumerable.Range(0, 24).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        Expression distinct = xs.Select(x => (Expression)Add(x, Expression.Constant(1.0))).Aggregate(Mul);
        FlattenAdmissionStatistics none = Counted(distinct, out Expression kept);
        Assert.AreEqual(0, none.AtomicStructuralComparisons, Text(kept));
        Assert.AreEqual(0, none.AtomicKeyComparisons);

        Expression equal = Mul(Mul(Add(X, C), xs.Take(10).Aggregate((Expression)Y, Mul)), Add(C, X));
        FlattenAdmissionStatistics merged = Counted(equal, out Expression result);
        StringAssert.Contains(Text(result), "** 2", "the distant equal factors are merged");
        Assert.IsTrue(merged.AtomicStructuralComparisons >= 1);

        Expression collision = Mul(Add(A, Mul(Expression.Constant(2.0), B)), Add(B, Mul(Expression.Constant(2.0), A)));
        FlattenAdmissionStatistics compared = Counted(collision, out Expression both);
        Assert.IsFalse(Text(both).Contains("** 2", StringComparison.Ordinal), Text(both));
        Assert.IsTrue(compared.AtomicStructuralComparisons >= 1, "a collision is decided by the comparison");
    }

    /// <summary>
    /// R10 and R11: a coefficient that vanishes or becomes <c>NaN</c> after an atomic factor was prepared, and an atomic factor prepared
    /// into a special constant, are finished by the binary rules in the same call, without preparing the atomic factors again: one call
    /// gives a fixed point computing the values of the source.
    /// </summary>
    [TestMethod]
    public void SpecialCoefficients_AreFinishedInOneCall()
    {
        Expression tiny = Mul(Expression.Constant(1E-300), Expression.Constant(1E-300));
        (string Name, Expression Source)[] cases =
        [
            ("(a+b)*(1E-300*1E-300)", Mul(Add(A, B), tiny)),
            ("(a+b)*(c+d)*(1E-300*1E-300)", Mul(Mul(Add(A, B), Add(C, D)), tiny)),
            ("((a+b)*(1E-300*1E-300))/c", Div(Mul(Add(A, B), tiny), C)),
            ("((a+b)*(1E-300*1E-300))**2", Pow(Mul(Add(A, B), tiny), 2)),
            ("(a+b)/(1E-300*1E-300)", Div(Add(A, B), tiny)),
            ("(a-a)*(b+c)", Mul(Expression.Subtract(A, A), Add(B, C))),
            ("(a+b)*(0*Infinity)", Mul(Add(A, B), Mul(Expression.Constant(0.0), Expression.Constant(double.PositiveInfinity)))),
        ];
        foreach ((string name, Expression source) in cases)
        {
            Expression once = new ExpressionSimplifier().Simplify(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), $"{name}: not a fixed point {Text(once)}");
            AssertSameValues(source, once);
        }

        Assert.AreEqual("0", Text(new ExpressionSimplifier().Simplify(cases[0].Source)));
    }

    /// <summary>
    /// R12: a product whose only regrouping is the folding of several constants (<c>((a * 2) * 3) * 4</c>, extreme or not) is also
    /// guarded: in an operation that may reach user code it keeps the historical form, every switch of the mission off.
    /// </summary>
    [TestMethod]
    public void ConstantRegroupings_AreGuarded()
    {
        Expression carrier = Expression.Call(typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!,
            Expression.Coalesce(Expression.TypeAs(Expression.Constant(new System.Numerics.BigInteger(5), typeof(object)), typeof(double?)), Expression.Constant(1.0)));
        Expression[] products =
        [
            Mul(Mul(Mul(A, Expression.Constant(2.0)), Expression.Constant(3.0)), Expression.Constant(4.0)),
            Mul(Mul(Mul(A, Expression.Constant(1E200)), B), Expression.Constant(1E200)),
            Mul(Mul(Expression.Constant(0.1), A), Mul(Expression.Constant(0.2), Expression.Constant(0.3))),
        ];
        foreach (Expression product in products)
        {
            Expression guarded = Add(product, carrier);
            ExpressionSimplifier.MultiplicativeFlattenDisabled = true;
            Expression historical;
            try
            {
                historical = new ExpressionSimplifier().Simplify(guarded);
            }
            finally
            {
                ExpressionSimplifier.MultiplicativeFlattenDisabled = false;
            }

            Expression actual = new ExpressionSimplifier().Simplify(guarded);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(historical, actual), $"{Text(product)}: {Text(actual)} against {Text(historical)}");
        }
    }

    /// <summary>The power <c>left ** right</c> of two expressions.</summary>
    /// <param name="left">The base.</param>
    /// <param name="right">The exponent.</param>
    /// <returns>The power.</returns>
    private static Expression Raise(Expression left, Expression right) => Expression.Power(left, right);

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>
    /// The multi-pass cases of the convergence corpus new against <c>master</c> after the review of #740 that this mission fixes (§38):
    /// one call gives the fixed point the second call gave. gen#1554 and nested#2106 (an atomic power merged with its parameter base),
    /// nested#1755 (a negated quotient factor), nested#2498 (the reciprocal of a distributed power), nested#2638 and nested#3683 (a
    /// constant times a quotient), nested#3519 (a subtracted coefficient holding a power and a quotient).
    /// </summary>
    [TestMethod]
    public void FormerMultiPassCases_TakeOneCall()
    {
        ParameterExpression x = X, y = Y, z = Expression.Parameter(typeof(double), "z");
        Expression powers = Raise(K(-1), x) is var p1 ? Add(p1, Raise(x, x)) : x;
        Expression constant = Add(Raise(K(1), K(1E300)), Raise(K(0.5), K(-1)));
        (string Name, Expression Source, string Expected)[] cases =
        [
            ("gen#1554", Mul(z, Expression.Subtract(Expression.Subtract(Raise(x, x), Raise(x, x)), Raise(z, Add(K(1E300), x)))), "-(z ** (1E+300 + x))"),
            ("nested#1755", Expression.Subtract(Mul(K(1), powers), Mul(Add(Raise(K(-2), K(0)), Raise(y, K(-1))), powers)), "-(((-1 ** x) + (x ** x)) / y)"),
            ("nested#2106", Div(Mul(Mul(y, K(2)), K(1)), Div(K(1), Add(Raise(y, K(1E300)), Raise(y, K(1E300))))), "4 * (y ** 1E+300)"),
            ("nested#2498", Raise(Div(Div(y, K(1)), Div(z, K(0.5))), K(-2)), "(z ** 2) / (0.25 * (y ** 2))"),
            ("nested#2638", Add(Raise(Raise(Raise(x, K(-1)), K(1)), K(2)), Raise(Raise(Raise(x, K(-1)), K(1)), K(2))), "2 / (x ** 2)"),
            ("nested#3519", Expression.Subtract(Mul(Expression.Subtract(Expression.Subtract(Expression.Subtract(K(-2), K(0.5)), K(0)), y), constant), Mul(Div(Div(y, K(1)), Div(x, y)), constant)), "-3 * (2.5 + (y * (1 + (y / x))))"),
            ("nested#3683", Add(Raise(Div(Div(K(-1), y), z), Add(Raise(K(-2), K(1)), Raise(K(-2), K(2)))), Raise(Div(Div(K(-1), y), z), K(2))), "2 / ((y ** 2) * (z ** 2))"),
        ];
        foreach ((string name, Expression source, string expected) in cases)
        {
            Expression once = new ExpressionSimplifier().Simplify(source);
            Assert.AreEqual(expected, Text(once), name);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), name + ": not a fixed point");
        }

        // The form before the decision of §45.1 (the constant carries the sign).
        LoneSignHistory.Run(() => Assert.AreEqual("-(3 * (2.5 + (y * (1 + (y / x)))))", Text(new ExpressionSimplifier().Simplify(cases[5].Source))));
    }

    /// <summary>2^53, the largest exponent a rebuilt power holds exactly.</summary>
    private const double N = 9007199254740992.0;

    /// <summary>
    /// The total exponent of <paramref name="parameter"/> in a product or quotient of its powers (numerator positive, denominator
    /// negative), as an exact integer: every exponent read is a double holding an integer, summed without rounding.
    /// </summary>
    /// <param name="expression">The tree.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The exact total exponent.</returns>
    private static System.Numerics.BigInteger TotalExponent(Expression expression, ParameterExpression parameter)
    {
        System.Numerics.BigInteger total = 0;
        var work = new Stack<(Expression Node, int Sign)>();
        work.Push((expression, 1));
        while (work.Count > 0)
        {
            (Expression node, int sign) = work.Pop();
            switch (node)
            {
                case ParameterExpression p when ReferenceEquals(p, parameter):
                    total += sign;
                    break;
                case BinaryExpression { NodeType: ExpressionType.Power, Left: ParameterExpression p, Right: ConstantExpression { Value: double e } } when ReferenceEquals(p, parameter):
                    total += sign * new System.Numerics.BigInteger(e);
                    break;
                case BinaryExpression { NodeType: ExpressionType.Multiply } product:
                    work.Push((product.Left, sign));
                    work.Push((product.Right, sign));
                    break;
                case BinaryExpression { NodeType: ExpressionType.Divide } quotient:
                    work.Push((quotient.Left, sign));
                    work.Push((quotient.Right, -sign));
                    break;
                case UnaryExpression { NodeType: ExpressionType.Negate } negation:
                    work.Push((negation.Operand, sign));
                    break;
            }
        }

        return total;
    }

    /// <summary>Evaluates <paramref name="expression"/> at <c>x = -1</c>, <c>a = 3</c>, <c>b = -5</c> (the parity of the exponents shows).</summary>
    /// <param name="expression">The tree, over <see cref="X"/>, <see cref="A"/> and <see cref="B"/>.</param>
    /// <returns>The value.</returns>
    private static double AtMinusOne(Expression expression)
        => Expression.Lambda<Func<double, double, double, double>>(expression is LambdaExpression lambda ? lambda.Body : expression, X, A, B).Compile()(-1, 3, -5);

    /// <summary>
    /// R13 (mission FLATTEN-SUBCACHE-FINAL): exponents whose sum reaches or passes 2^53, built from exponents each representable (the sum
    /// is never a double constant of the source). The normalization merges them up to 2^53 and keeps the powers apart beyond (M16); the
    /// total exponent of every result is the exact sum, the parity at <c>x = -1</c> is the source's, and the result is a fixed point.
    /// </summary>
    [TestMethod]
    public void ExponentSumsAround2Pow53_StayExact()
    {
        System.Numerics.BigInteger big = new(N);
        (Expression Source, System.Numerics.BigInteger Total)[] cases =
        [
            (Mul(Pow(X, N - 1), X), big),
            (Mul(X, Pow(X, N - 1)), big),
            (Mul(Pow(X, N), X), big + 1),
            (Mul(X, Pow(X, N)), big + 1),
            (Mul(Pow(X, N), Pow(X, 2)), big + 2),
            (Mul(Mul(Pow(X, N), A), Pow(X, 2)), big + 2),
            (Mul(Pow(X, N), Pow(X, N)), 2 * big),
            (Div(Mul(Pow(X, N), Pow(X, N)), X), 2 * big - 1),
            (Div(Pow(X, N), Div(A, Pow(X, 3))), big + 3),
        ];
        foreach ((Expression source, System.Numerics.BigInteger total) in cases)
        {
            Expression once = new ExpressionSimplifier().Simplify(source);
            Assert.AreEqual(total, TotalExponent(once, X), $"{Text(source)} gave {Text(once)}");
            Assert.AreEqual(AtMinusOne(source), AtMinusOne(once), Text(once));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), Text(once));
        }

        Assert.AreEqual("x * (x ** 9007199254740992)", Text(new ExpressionSimplifier().Simplify(Mul(Pow(X, N), X))), "M16: beyond 2^53 the powers stay apart");
    }

    /// <summary>
    /// R13 and M21: the global factoring reads multiplicities that pass 2^53 (several powers of one base the normalization kept apart);
    /// it factors at most 2^53 and the residue keeps the rest, so no occurrence is lost or rounded: the factored forms keep the total
    /// exponent of each term and the parity at <c>x = -1</c>.
    /// </summary>
    [TestMethod]
    public void MultiplicitiesBeyond2Pow53_AreFactoredExactly()
    {
        (Expression Source, string Expected)[] cases =
        [
            (Add(Mul(Mul(Pow(X, N), X), A), Mul(Mul(Pow(X, N), X), B)), "x * ((a + b) * (x ** 9007199254740992))"),
            (Add(Mul(Mul(Pow(X, N - 1), Pow(X, 2)), A), Mul(Mul(Pow(X, N), X), B)), "x * ((a + b) * (x ** 9007199254740992))"),
            (Add(Mul(Mul(Pow(X, N), X), A), Mul(Pow(X, N), B)), "(b + (a * x)) * (x ** 9007199254740992)"),
        ];
        foreach ((Expression source, string expected) in cases)
        {
            Expression once = new ExpressionSimplifier().Simplify(source);
            Assert.AreEqual(expected, Text(once), Text(source));
            Assert.AreEqual(AtMinusOne(source), AtMinusOne(once), Text(once));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), Text(once));
        }
    }

    /// <summary>
    /// R14 (mission FLATTEN-SUBCACHE-FINAL): a chain whose factors all cancel while the quotient of its coefficients vanishes or becomes
    /// NaN, each coefficient being admissible, is finished from its prepared parts after the atomic factors were prepared: no chain is
    /// declined into a second preparation, one call gives a fixed point, and the values are the source's (sample points where the atomic
    /// factors do not vanish), under every NaN policy.
    /// </summary>
    [TestMethod]
    public void LateSpecialQuotients_AreFinishedWithoutASecondPreparation()
    {
        Expression ab = Add(A, B), ba = Add(B, A), cd = Add(C, D);
        Expression tiny = Expression.Constant(1E-300), huge = Expression.Constant(1E300);
        (string Name, Expression Source)[] cases =
        [
            ("tiny/huge", Div(Mul(tiny, ab), Mul(huge, ab))),
            ("huge/tiny", Div(Mul(huge, ab), Mul(tiny, ab))),
            ("inf/inf", Div(Mul(Mul(huge, huge), ab), Mul(Mul(huge, huge), ab))),
            ("commuted atomic", Div(Mul(tiny, ab), Mul(huge, ba))),
            ("two atomic factors", Div(Mul(Mul(tiny, ab), cd), Mul(Mul(huge, cd), ab))),
            ("negated", Div(Expression.Negate(Mul(tiny, ab)), Mul(huge, ab))),
            ("powers", Div(Mul(tiny, Pow(ab, 2)), Mul(huge, Mul(ab, ab)))),
            ("nested quotient", Div(Mul(tiny, ab), Div(Mul(huge, ab), Expression.Constant(2.0)))),
            ("partial cancellation", Div(Mul(Mul(tiny, ab), cd), Mul(huge, ab))),
        ];
        foreach (ExpressionNaNFoldingMode mode in new[] { ExpressionNaNFoldingMode.Conservative, ExpressionNaNFoldingMode.Mathematical, ExpressionNaNFoldingMode.Aggressive })
        {
            foreach ((string name, Expression source) in cases)
            {
                var options = new ExpressionSimplifierOptions { NaNFoldingMode = mode };
                var statistics = new FlattenAdmissionStatistics();
                ExpressionSimplifier.AdmissionStatistics = statistics;
                Expression once;
                try
                {
                    once = new ExpressionSimplifier { Options = options }.Simplify(source);
                }
                finally
                {
                    ExpressionSimplifier.AdmissionStatistics = null;
                }

                Assert.AreEqual(0, statistics.MultiplicativeDeclined, $"{mode} {name}: declined after preparation ({Text(once)})");
                Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier { Options = options }.Simplify(once)), $"{mode} {name}: {Text(once)}");
                AssertSameValues(source, once);
            }
        }
    }

    /// <summary>
    /// L-17 (mission FLATTEN-SUBCACHE-FINAL): three of the four cases that still took two calls against <c>master</c> take one. gen#402 (a
    /// coefficient holding a constant call), nested#2586 and nested#2763 (a negative power of a chain whose distributed coefficient
    /// overflows: its normal form at once). gen#3666 stays open (§39): factoring its subtracted coefficient builds, at inner levels of other
    /// chains (family p3grow), terms holding a sum that the K finishing refuses by contract (diff#3627).
    /// </summary>
    [TestMethod]
    public void LastMultiPassCases_TakeOneCall()
    {
        ParameterExpression x = X, y = Y, z = Expression.Parameter(typeof(double), "z");
        Expression cos = Expression.Call(typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!, K(0.5));
        Expression twiceNegated = Expression.Negate(Expression.Negate(z));
        (string Name, Expression Source, string Expected)[] cases =
        [

            ("gen#402", Expression.Subtract(Mul(Mul(Expression.Subtract(x, Expression.Subtract(K(-2), Expression.Subtract(x, K(0.5)))), K(-1)), twiceNegated), Mul(cos, twiceNegated)), "-(z * (1.5 + ((2 * x) + Double.Cos(0.5))))"),
            ("nested#2586", Raise(Div(Div(K(-1), K(-1)), Div(K(1E300), z)), K(-2)), "Infinity / (z ** 2)"),
            ("nested#2763", Raise(Div(Div(K(1E300), K(-1)), Div(y, K(1))), K(-2)), "(y ** 2) / Infinity"),
        ];
        foreach ((string name, Expression source, string expected) in cases)
        {
            Expression once = new ExpressionSimplifier().Simplify(source);
            Assert.AreEqual(expected, Text(once), name);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), name + ": not a fixed point");
        }
    }}
