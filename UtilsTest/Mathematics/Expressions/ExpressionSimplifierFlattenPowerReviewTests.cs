using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Review of PR #742 (mission FLATTEN-POWER-REVIEW, <c>docs/expressions/SimplifierFlatten.md</c> §41.10): the bounded walk of the merged
/// exponents (R1), one merge of the factors of one base per form (R2), the provenance of the raised powers (R3), the exactness of the
/// integer multiplicities around <c>2^53</c> (R4), the reintegration of the merge results (C7), and the numeric decisions D1 and D2.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierFlattenPowerReviewTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression W = Expression.Parameter(typeof(double), "w");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");

    /// <summary>The parameters of the evaluations, in the order of their values.</summary>
    private static readonly ParameterExpression[] Parameters = [A, B, W, X, Y, Z];

    private static readonly MethodInfo SinMethod = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!;
    private static readonly MethodInfo CosMethod = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;
    private static readonly MethodInfo TanMethod = typeof(double).GetMethod(nameof(double.Tan), [typeof(double)])!;

    /// <summary><c>2^53</c>, the bound of the exact integer multiplicities.</summary>
    private const double TwoPow53 = 9007199254740992;

    private static Expression Mul(Expression left, Expression right) => Expression.Multiply(left, right);

    private static Expression Div(Expression left, Expression right) => Expression.Divide(left, right);

    private static Expression Add(Expression left, Expression right) => Expression.Add(left, right);

    private static Expression Sub(Expression left, Expression right) => Expression.Subtract(left, right);

    private static Expression C(double value) => Expression.Constant(value);

    private static Expression Power(Expression left, Expression right) => Expression.Power(left, right);

    private static Expression Sin(Expression argument) => Expression.Call(SinMethod, argument);

    private static Expression Cos(Expression argument) => Expression.Call(CosMethod, argument);

    private static Expression Tan(Expression argument) => Expression.Call(TanMethod, argument);

    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    private static Expression S(Expression source) => new ExpressionSimplifier().Simplify(source);

    /// <summary>A left comb of <paramref name="factors"/>.</summary>
    /// <param name="factors">The factors.</param>
    /// <returns>The product.</returns>
    private static Expression Product(IEnumerable<Expression> factors) => factors.Aggregate(Mul);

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

    /// <summary>Asserts that <paramref name="source"/> reaches its fixed point in one call and returns it.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The first result.</returns>
    private static Expression OneCall(Expression source)
    {
        Expression first = S(source);
        Assert.AreEqual(Text(first), Text(S(first)), "not a fixed point after one call: " + Text(source));
        return first;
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

    /// <summary>Compiles <paramref name="expression"/> over <see cref="Parameters"/>.</summary>
    /// <param name="expression">The tree.</param>
    /// <returns>The delegate (the values in the order of <see cref="Parameters"/>).</returns>
    private static Func<double, double, double, double, double, double, double> Compile(Expression expression)
        => Expression.Lambda<Func<double, double, double, double, double, double, double>>(expression, Parameters).Compile();

    /// <summary>The number of transformation entries of one simplification whose input text is <paramref name="text"/>.</summary>
    /// <param name="source">The source.</param>
    /// <param name="text">The text of the transformed node.</param>
    /// <returns>The number of <see cref="ExpressionTransformEventKind.TransformEnter"/> events of that input.</returns>
    private static int Entries(Expression source, string text)
    {
        var collector = new ExpressionTraceCollector(1_000_000, ExpressionTraceRetention.KeepFirst);
        using (ExpressionTransformTracing.Begin(collector))
        {
            S(source);
        }

        return collector.GetEvents().Count(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.Input is not null && Text(e.Input) == text);
    }

    /// <summary>Runs <paramref name="body"/> inside one expression operation and returns the structural visits it consumed.</summary>
    /// <param name="body">The body.</param>
    /// <returns>The structural visits.</returns>
    private static long StructuralVisits(Action body)
        => ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, null, null, null, body, static b =>
        {
            long before = ExpressionResourceBudget.StructuralVisits;
            b();
            return ExpressionResourceBudget.StructuralVisits - before;
        });

    // ---------------------------------------------------------------- R1: the bounded walk of the exponents

    /// <summary>
    /// R1: the walk of the pieces of a merged exponent charges one structural visit per node, the sums included, and stops collecting the
    /// linear terms at the first term that is not linear, wherever it stands (first, middle, last); the remaining nodes are still walked
    /// for the exactness of the constants (R4), never collected.
    /// </summary>
    [TestMethod]
    public void ExponentWalk_ChargesEveryNodeAndStopsCollectingAtTheFirstRefusal()
    {
        ParameterExpression[] ys = Enumerable.Range(0, 40).Select(i => Expression.Parameter(typeof(double), "y" + i)).ToArray();
        Expression Sum(IEnumerable<Expression> terms) => terms.Aggregate(Add);
        Expression nonLinear = Mul(A, B);

        // A linear set: 40 parameters in 4 sums of 10 (9 sums each), a constant, a difference.
        List<Expression> linear = [C(3), Sum(ys.Take(10)), Sum(ys.Skip(10).Take(10)), Sub(Sum(ys.Skip(20).Take(10)), Sum(ys.Skip(30)))];
        int linearNodes = 1 + 4 * 19 + 1;
        (bool exact, List<(Expression Term, bool IsNegative)>? terms, long visits, FlattenAdmissionStatistics statistics) = Walk(linear, collectsLinear: true);
        Assert.IsTrue(exact);
        Assert.IsNotNull(terms);
        Assert.AreEqual(41, terms!.Count);
        Assert.AreEqual(linearNodes, visits, "one structural visit per node, the sums included");
        Assert.AreEqual(linearNodes, statistics.ExponentTermVisits);
        Assert.AreEqual(41, statistics.ExponentLinearTerms);
        Assert.AreEqual(10, terms.Count(t => t.IsNegative), "the subtracted sum keeps its signs");

        // The first term that is not linear stops the collection; the other nodes are walked (exactness) but never collected.
        foreach (int position in new[] { 0, 2, 4 })
        {
            List<Expression> pieces = [.. linear];
            pieces.Insert(position, nonLinear);
            (exact, terms, visits, statistics) = Walk(pieces, collectsLinear: true);
            Assert.IsTrue(exact);
            Assert.IsNull(terms, "a product is not a linear term");
            Assert.AreEqual(linearNodes + 1, visits, "the term that is not a sum is one node, never entered");
            int before = position switch { 0 => 0, 2 => 11, _ => 41 };
            Assert.AreEqual(before, statistics.ExponentLinearTerms, "terms collected before the refusal at piece " + position);
        }

        // A repeated parameter refuses the linear path at its second occurrence.
        (_, terms, _, statistics) = Walk([A, B, Add(Y, A), Z], collectsLinear: true);
        Assert.IsNull(terms);
        Assert.AreEqual(3, statistics.ExponentLinearTerms);

        // Two pieces: nothing is collected, the walk only checks the constants.
        (exact, terms, visits, statistics) = Walk([C(2), Add(A, C(1))], collectsLinear: false);
        Assert.IsTrue(exact);
        Assert.IsNull(terms);
        Assert.AreEqual(4, visits);
        Assert.AreEqual(0, statistics.ExponentLinearTerms);
    }

    /// <summary>
    /// R1 (B5): a shared exponent (a DAG of sums whose logical size is <c>2^20</c> leaves) is never developed: the walk refuses the linear
    /// path at the first shared sum and stops at <see cref="ExpressionSimplifier.ExponentWalkMaxNodes"/> nodes, the group then keeping
    /// its factors apart. A DAG of parameters is refused by its first repeated leaf. Through the engine the input validation bounds the
    /// logical size of the source (and so of any exponent) first.
    /// </summary>
    [TestMethod]
    public void ExponentWalk_NeverDevelopsASharedExponent()
    {
        Expression constants = Add(C(1), C(2));
        Expression parameters = Add(A, B);
        for (int i = 0; i < 20; i++)
        {
            constants = Add(constants, constants);
            parameters = Add(parameters, parameters);
        }

        (bool exact, List<(Expression Term, bool IsNegative)>? terms, long visits, FlattenAdmissionStatistics statistics) = Walk([constants, C(1), A], collectsLinear: true);
        Assert.IsFalse(exact, "a walk beyond the bound keeps the factors apart");
        Assert.IsNull(terms);
        Assert.AreEqual(ExpressionSimplifier.ExponentWalkMaxNodes, visits);
        Assert.AreEqual(1, statistics.ExponentWalkRefusals);
        Assert.IsTrue(statistics.ExponentLinearTerms <= 2, "the first shared sum ends the collection");

        (_, terms, _, statistics) = Walk([parameters, C(1), Y], collectsLinear: true);
        Assert.IsNull(terms);
        Assert.AreEqual(2, statistics.ExponentLinearTerms, "a, b, then the shared sum: a repetition");

        // Through the engine, a source is at most ExpressionResourceLimits.MaxNodes logical nodes (50,000 by default, validated before
        // any rule: the DAG above is refused at the entry), so an exponent the walk meets is bounded by the input as well. A shared
        // exponent of 2^13 logical leaves: x ** s * Sin(z) * x ** y is simplified, a fixed point after one call.
        Expression shared = Add(A, B);
        for (int i = 0; i < 12; i++) shared = Add(shared, shared);
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => S(Mul(Mul(Power(X, parameters), Sin(Z)), Power(X, Y))));
        Expression source = Mul(Mul(Power(X, shared), Sin(Z)), Power(X, Y));
        Expression first = S(source);
        Assert.AreEqual(Text(first), Text(S(first)), "not a fixed point: " + Text(first));
    }

    /// <summary>
    /// R1: the boundary of the walk: an exponent set of exactly <see cref="ExpressionSimplifier.ExponentWalkMaxNodes"/> nodes is walked
    /// whole, one more node is refused.
    /// </summary>
    [TestMethod]
    public void ExponentWalk_BoundIsInclusive()
    {
        int max = ExpressionSimplifier.ExponentWalkMaxNodes;
        List<Expression> pieces = Enumerable.Range(0, max).Select(i => (Expression)Expression.Parameter(typeof(double), "p" + i)).ToList();
        (bool exact, List<(Expression Term, bool IsNegative)>? terms, long visits, _) = Walk(pieces, collectsLinear: true);
        Assert.IsTrue(exact);
        Assert.AreEqual(max, terms!.Count);
        Assert.AreEqual(max, visits);

        pieces.Add(Expression.Parameter(typeof(double), "q"));
        (exact, terms, visits, _) = Walk(pieces, collectsLinear: true);
        Assert.IsFalse(exact);
        Assert.IsNull(terms);
        Assert.AreEqual(max, visits);
    }

    /// <summary>Runs <see cref="ExpressionSimplifier.WalkExponentPieces"/> inside one operation.</summary>
    /// <param name="pieces">The pieces.</param>
    /// <param name="collectsLinear">Whether the linear terms are collected.</param>
    /// <returns>The outcome, the terms, the structural visits and the counters.</returns>
    private static (bool Exact, List<(Expression Term, bool IsNegative)>? Terms, long Visits, FlattenAdmissionStatistics Statistics) Walk(List<Expression> pieces, bool collectsLinear)
    {
        FlattenAdmissionStatistics? previous = ExpressionSimplifier.AdmissionStatistics;
        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            bool exact = false;
            List<(Expression Term, bool IsNegative)>? terms = null;
            long visits = StructuralVisits(() => exact = ExpressionSimplifier.WalkExponentPieces(pieces, collectsLinear, out terms));
            return (exact, terms, visits, statistics);
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = previous;
        }
    }

    /// <summary>
    /// R1 (B6 of the brief) and B10: through the engine, a long product of powers of one base whose exponents are distinct parameters takes
    /// the linear path once (each exponent transformed once, as the operand of its power: the sum is canonicalized, never transformed
    /// again); a repeated or non-linear exponent takes the whole simplification of the sum, which merges what the linear path would not.
    /// </summary>
    [TestMethod]
    public void ExponentSums_TakeTheLinearPathOnce()
    {
        ParameterExpression[] ys = Enumerable.Range(0, 48).Select(i => Expression.Parameter(typeof(double), "y" + i)).ToArray();
        Expression source = Product(ys.Select(y => Power(X, y)).Append(Sin(Z)));
        FlattenAdmissionStatistics statistics = Measure(source, out Expression result);
        Assert.AreEqual(1, statistics.ExponentLinearSums);
        Assert.AreEqual(48, statistics.ExponentLinearTerms);
        Assert.AreEqual(1, statistics.PowerBaseMerges);
        Assert.AreEqual(Text(result), Text(S(result)));

        // B10: with the linear path, each exponent parameter is transformed exactly once (the preparation of its power); the whole
        // simplification of the sum would transform it once more.
        foreach (ParameterExpression y in new[] { ys[0], ys[23], ys[47] })
        {
            Assert.AreEqual(1, Entries(source, y.Name!), "transformations of " + y.Name);
        }

        // A repeated exponent parameter is not linear: the sum is simplified as a whole and merges it (2 * a).
        Expression repeated = Mul(Mul(Mul(Power(X, Add(A, B)), Sin(Z)), Power(X, Y)), Power(X, A));
        statistics = Measure(repeated, out result);
        Assert.AreEqual(0, statistics.ExponentLinearSums);
        StringAssert.Contains(Text(result), "2 * a");
        Assert.AreEqual(Text(result), Text(S(result)));
    }

    // ---------------------------------------------------------------- R2: one merge per form

    /// <summary>
    /// R2: the factors of a form are classified by base once, whatever the number of groups merged, and the reconstruction never
    /// classifies them again; a form whose powers merge with nothing is classified once and merges nothing.
    /// </summary>
    [TestMethod]
    public void PowerMerges_ClassifyEachFormOnce()
    {
        Expression xy = Add(X, Y);
        (Expression Source, long Merges)[] cases =
        [
            (Mul(Mul(Power(X, A), Sin(Z)), Power(X, B)), 1),
            (Mul(Power(X, A), Sin(Z)), 0),
            (Mul(Mul(Mul(Mul(Power(X, A), Y), Power(X, B)), Z), Power(X, W)), 1),
            (Mul(Mul(Mul(Power(xy, A), Sin(Z)), Power(xy, B)), Cos(Z)), 1),
            (Mul(Mul(Mul(Mul(Power(X, A), Sin(Z)), Power(Y, A)), Power(X, B)), Power(Y, B)), 2),
            (Div(Mul(Mul(Power(X, A), Sin(Z)), Power(X, B)), Mul(Power(Y, A), Power(Y, B))), 2),
        ];
        foreach ((Expression source, long merges) in cases)
        {
            FlattenAdmissionStatistics statistics = Measure(source, out Expression result);
            Assert.AreEqual(1, statistics.PowerMergeClassifications, "classifications of " + Text(source) + " -> " + Text(result));
            Assert.AreEqual(merges, statistics.PowerBaseMerges, "merges of " + Text(source));
            Assert.AreEqual(Text(result), Text(S(result)), "not a fixed point: " + Text(source));
        }
    }

    /// <summary>
    /// R2/R4: an occurrence of a base that <c>MergeAtomicFactors</c> left apart (its multiplicity and the others' exceed <c>2^53</c>
    /// together) belongs to the group of its base: the group is merged when its integer part stays exact
    /// (<c>(x + y) ** (2^53) * (x + y) * (x + y) ** a / (x + y)</c> gives <c>(x + y) ** (2^53 + a)</c>, one call) and kept apart otherwise,
    /// never merged by a second classification of the rebuilt form (which merged it once, rounding a multiplicity away).
    /// </summary>
    [TestMethod]
    public void ResidualOccurrences_JoinTheGroupOfTheirBase()
    {
        Expression xy = Add(X, Y);
        Expression cancelled = Div(Mul(Mul(Power(xy, C(TwoPow53)), xy), Power(xy, A)), xy);
        Assert.AreEqual("(x + y) ** (9007199254740992 + a)", Text(OneCall(cancelled)));

        Expression apart = Mul(Mul(Mul(Power(xy, C(TwoPow53)), Sin(Z)), xy), Power(xy, A));
        Expression result = OneCall(apart);
        Assert.AreEqual("(x + y) * (((x + y) ** 9007199254740992) * (((x + y) ** a) * Double.Sin(z)))", Text(result));
        AssertExactAtMinusOne(apart, result, new BigInteger(TwoPow53) + 1);
    }

    // ---------------------------------------------------------------- R4: exactness of the integer multiplicities

    /// <summary>
    /// R4 (B14): around <c>2^53</c>, a merge never rounds an integer multiplicity, in the first call or a later one. Each source is a fixed
    /// point after one call, and its value at a base of <c>-1</c> (the parity of the multiplicity) is the exact one for integer values of
    /// the symbolic exponent (BigInteger oracle), where every factor of the source is evaluated exactly.
    /// </summary>
    [TestMethod]
    public void IntegerMultiplicities_StayExactAroundTwoPow53()
    {
        Expression xy = Add(X, Y);
        (Expression Source, BigInteger Integer)[] cases =
        [
            (Mul(Mul(Power(X, C(TwoPow53 - 1)), X), Power(X, A)), new BigInteger(TwoPow53)),
            (Mul(Mul(Power(X, C(TwoPow53)), X), Power(X, A)), new BigInteger(TwoPow53) + 1),
            (Mul(Mul(Power(X, C(TwoPow53)), Power(X, C(2))), Power(X, A)), new BigInteger(TwoPow53) + 2),
            (Mul(Mul(Power(X, C(TwoPow53)), Power(X, C(3))), Power(X, A)), new BigInteger(TwoPow53) + 3),
            (Mul(Mul(Power(X, C(TwoPow53)), Power(X, C(TwoPow53))), Power(X, A)), 2 * new BigInteger(TwoPow53)),
            (Mul(Mul(Mul(Power(X, C(TwoPow53)), X), Power(X, A)), Power(X, B)), new BigInteger(TwoPow53) + 1),
            (Mul(Mul(Power(xy, C(TwoPow53)), xy), Power(xy, A)), new BigInteger(TwoPow53) + 1),
            (Mul(Mul(Power(xy, A), Power(xy, C(TwoPow53))), xy), new BigInteger(TwoPow53) + 1),
            (Mul(Mul(Power(xy, C(TwoPow53)), Power(xy, C(TwoPow53))), Power(xy, A)), 2 * new BigInteger(TwoPow53)),
            (Mul(Mul(Mul(Power(xy, C(TwoPow53)), Sin(Z)), xy), Power(xy, A)), new BigInteger(TwoPow53) + 1),
            (Mul(Mul(Power(Cos(W), C(TwoPow53)), Cos(W)), Power(Cos(W), A)), new BigInteger(TwoPow53) + 1),
            (Div(Mul(Mul(Power(X, C(TwoPow53)), X), Power(X, A)), Power(X, B)), new BigInteger(TwoPow53) + 1),
        ];
        foreach ((Expression source, BigInteger integer) in cases)
        {
            Expression result = OneCall(source);
            AssertExactAtMinusOne(source, result, integer);
        }

        // B14: the integer part of a group of non-power occurrences beyond 2^53 is never one rounded constant: the merge is refused.
        Expression beyond = Mul(Mul(Power(xy, A), Power(xy, C(TwoPow53))), xy);
        FlattenAdmissionStatistics statistics = Measure(beyond, out Expression kept);
        Assert.AreEqual(0, statistics.PowerBaseMerges, Text(kept));
        Assert.AreEqual("(x + y) * (((x + y) ** 9007199254740992) * ((x + y) ** a))", Text(kept));

        // The constants of an exponent count as well: x ** (2^53) * x ** (1 + a), the form an earlier call left, is never merged into
        // x ** (2^53 + a), and x ** (2^53) * x * x ** 0.5 keeps its fractional power apart.
        statistics = Measure(Mul(Power(X, C(TwoPow53)), Power(X, Add(C(1), A))), out kept);
        Assert.AreEqual(1, statistics.ExponentExactnessRefusals, Text(kept));
        Assert.AreEqual("(x ** 9007199254740992) * (x ** (1 + a))", Text(kept));
        Assert.AreEqual("(x ** 1.5) * (x ** 9007199254740992)", Text(OneCall(Mul(Mul(Power(X, C(TwoPow53)), X), Power(X, C(0.5))))));

        // Within the bound the merges are the historical ones: 2^53 - 1 + 1 is exact, and a constant beyond 2^53 is the binary rule's
        // (gen#1554: 1 + 1E+300 is folded as the adjacent merge folds it).
        Assert.AreEqual("x ** (9007199254740992 + a)", Text(OneCall(Mul(Mul(Power(X, C(TwoPow53 - 1)), X), Power(X, A)))));
        Expression extreme = Mul(Mul(Z, Y), Power(Z, Add(C(1e300), X)));
        Assert.AreEqual(Text(Historical(Mul(Y, Mul(Z, Power(Z, Add(C(1e300), X)))))), Text(OneCall(extreme)));
    }

    /// <summary>
    /// The oracle of <see cref="IntegerMultiplicities_StayExactAroundTwoPow53"/>: at a base of <c>-1</c> (<c>x = -1</c>, <c>y = 0</c>,
    /// <c>w = π</c>, <c>Cos(π) = -1</c>) and non-positive integer values of <c>a</c> and <c>b</c> (a symbolic exponent <c>2^53 + a</c> is
    /// evaluated exactly only up to <c>2^53</c>: beyond, its rounding is the double arithmetic of the binary rule, E6), the source and the
    /// result evaluate to
    /// <c>(-1) ** (integer + a [- b])</c>, computed exactly with <see cref="BigInteger"/>.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="result">Its simplification.</param>
    /// <param name="integer">The integer multiplicity of the base in the source.</param>
    private static void AssertExactAtMinusOne(Expression source, Expression result, BigInteger integer)
    {
        Assert.AreEqual(-1.0, Math.Cos(Math.PI));
        Func<double, double, double, double, double, double, double> expected = Compile(source), actual = Compile(result);
        bool divides = Text(source).Contains("/ (x ** b)", StringComparison.Ordinal);
        bool usesB = Text(source).Contains("** b", StringComparison.Ordinal);
        foreach (int a in new[] { 0, -1, -2, -7 })
        {
            foreach (int b in new[] { 0, -1, -4 })
            {
                BigInteger total = integer + a + (usesB ? (divides ? -b : b) : 0);
                double exact = total.IsEven ? 1 : -1;
                double e = expected(a, b, Math.PI, -1, 0, 0.5);
                double r = actual(a, b, Math.PI, -1, 0, 0.5);
                double sin = Text(source).Contains("Sin", StringComparison.Ordinal) ? Math.Sin(0.5) : 1;
                Assert.AreEqual(exact * sin, e, $"oracle of the source {Text(source)} at a={a}, b={b}");
                Assert.AreEqual(e, r, $"{Text(source)} -> {Text(result)} at a={a}, b={b}");
            }
        }
    }

    // ---------------------------------------------------------------- C7: reintegration of the merge results

    /// <summary>
    /// C7: a merge whose result is not a power of the base is offered once to the equal atomic factors and to the pair rules, so the
    /// trigonometric pairs and the cancellations of the binary rules apply in the same call (before the review: two calls); the results
    /// are those of the engine before L-16b. A pair result is not merged again with a power of its base (one round).
    /// </summary>
    [TestMethod]
    public void MergeResults_AreReintegratedOnce()
    {
        Expression[] sources =
        [
            Div(Mul(Power(Sin(X), A), Power(Sin(X), Sub(C(1), A))), Cos(X)),
            Div(Mul(Power(Sin(X), A), Power(Sin(X), Sub(C(2), A))), Cos(X)),
            Div(Mul(Power(Sin(X), A), Power(Sin(X), Sub(C(1), A))), Sin(X)),
            Mul(Mul(Mul(Power(Sin(X), A), Y), Power(Sin(X), Sub(C(1), A))), Sin(X)),
            Mul(Mul(Cos(X), Tan(X)), Power(Sin(X), A)),
        ];
        string[] expected = ["Double.Tan(x)", "Double.Sin(x) * Double.Tan(x)", "1", "y * (Double.Sin(x) ** 2)", "Double.Sin(x) ** (1 + a)"];
        for (int i = 0; i < sources.Length; i++)
        {
            Assert.AreEqual(expected[i], Text(OneCall(sources[i])), Text(sources[i]));
            Assert.AreEqual(Text(Historical(sources[i])), expected[i], "the engine before L-16b: " + Text(sources[i]));
        }

        FlattenAdmissionStatistics statistics = Measure(sources[0], out _);
        Assert.AreEqual(1, statistics.PowerMergeReintegrations);

        // A merged power needs no reintegration.
        statistics = Measure(Mul(Mul(Power(X, A), Sin(Z)), Power(X, B)), out _);
        Assert.AreEqual(0, statistics.PowerMergeReintegrations);
    }

    // ---------------------------------------------------------------- R3: provenance of the raised powers

    /// <summary>
    /// R3: a power that enters the form raised (<c>(x ** a) ** 2</c>) marks its class: the simple occurrences of the same power join it
    /// as integer multiplicities (<c>(x ** a) ** k</c>, the merge of the binary rule), and the class is never merged with another power
    /// of the base, whatever the order of the factors (on <c>master</c> the levels merged <c>x ** b * x ** a</c> when they were adjacent,
    /// a form of the association). The value is the source's on finite points; nothing is lost but that association-dependent merge.
    /// </summary>
    [TestMethod]
    public void RaisedPowers_KeepTheirClassWhateverTheOrder()
    {
        Expression xa = Power(X, A);
        (Expression Source, string Expected)[] cases =
        [
            (Mul(Mul(Power(xa, C(2)), xa), xa), "(x ** a) ** 4"),
            (Mul(Mul(Power(Power(X, A), C(2)), Power(X, A)), Power(X, A)), "(x ** a) ** 4"),
            (Mul(xa, Power(xa, C(2))), "(x ** a) ** 3"),
            (Mul(Power(xa, C(2)), Power(xa, C(3))), "(x ** a) ** 5"),
            (Mul(Mul(Mul(xa, xa), Power(xa, C(2))), xa), "(x ** a) ** 5"),
            (Mul(Power(xa, C(2)), Power(X, B)), "(x ** b) * ((x ** a) ** 2)"),
            (Mul(Mul(Power(xa, C(2)), xa), Power(X, B)), "(x ** b) * ((x ** a) ** 3)"),
            (Mul(Mul(Power(X, B), xa), Power(xa, C(2))), "(x ** b) * ((x ** a) ** 3)"),
            (Mul(Mul(xa, Power(X, B)), Power(xa, C(2))), "(x ** b) * ((x ** a) ** 3)"),
            (Mul(Mul(Mul(Power(xa, C(2)), Sin(Z)), xa), Power(X, B)), "(x ** b) * (((x ** a) ** 3) * Double.Sin(z))"),
            (Div(Power(xa, C(2)), xa), "x ** a"),
            (Div(xa, Power(xa, C(2))), "1 / (x ** a)"),
            (Div(Mul(Power(xa, C(2)), xa), Power(xa, C(2))), "x ** a"),
        ];
        double[] finite = [0.5, 2, 3];
        foreach ((Expression source, string text) in cases)
        {
            Expression result = OneCall(source);
            Assert.AreEqual(text, Text(result), Text(source));
            Func<double, double, double, double, double, double, double> expected = Compile(source), actual = Compile(result);
            foreach (double x in finite)
            {
                foreach (double a in new[] { -1.5, 0.5, 2 })
                {
                    double e = expected(a, 1.25, 0, x, 0, 0.5), r = actual(a, 1.25, 0, x, 0, 0.5);
                    Assert.AreEqual(e, r, 1e-12 * Math.Abs(e), $"{Text(source)} -> {Text(result)} at x={x}, a={a}");
                }
            }
        }

        // Without the cancellation the occurrences keep their sides (x ** a / x ** a stays).
        ExpressionSimplifier.MultiplicativeCancellationDisabled = true;
        try
        {
            Assert.AreEqual("((x ** a) ** 2) / (x ** a)", Text(S(Div(Power(xa, C(2)), xa))));
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeCancellationDisabled = false;
        }
    }

    // ---------------------------------------------------------------- D1, D2: zero powers and signed zeros

    /// <summary>
    /// D1: <c>w / (x / (0 ** z * y))</c> gives <c>0</c> (the zero power folded by the historical <c>PowerOfZeroOrOne</c> into a special
    /// factor of an admitted chain, finished by R11 as <c>(y - y) * z</c> is on <c>master</c>), under the default policy and every
    /// <c>NaN</c> fold mode; the result is <c>+0</c>. The domain is the historical algebraic one (<c>0 ** z</c> is <c>0</c> for every
    /// <c>z</c> on <c>master</c>): no IEEE-754 claim is made for <c>z ≤ 0</c>.
    /// </summary>
    [TestMethod]
    public void ZeroPowers_FinishAsTheHistoricalZeroFactor()
    {
        Expression source = Div(W, Div(X, Mul(Power(C(0), Z), Y)));
        foreach (ExpressionNaNFoldingMode mode in Enum.GetValues<ExpressionNaNFoldingMode>())
        {
            var simplifier = new ExpressionSimplifier { Options = ExpressionSimplifierOptions.Default with { NaNFoldingMode = mode } };
            Expression result = simplifier.Simplify(source);
            Assert.IsInstanceOfType<ConstantExpression>(result, mode + ": " + Text(result));
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(0.0), BitConverter.DoubleToInt64Bits((double)((ConstantExpression)result).Value!), mode.ToString());
        }

        // The historical rule alone: 0 ** z is 0, and 0 * y is 0 for an inert y, as on master.
        Assert.AreEqual("0", Text(S(Mul(Power(C(0), Z), Y))));

        // On the positive finite domain the source is 0 as well (w / (x / 0) = w / ∞ = 0 for finite w, x > 0).
        Func<double, double, double, double, double, double, double> evaluate = Compile(source);
        Assert.AreEqual(0.0, evaluate(0, 0, 3, 2, 5, 1.5));
    }

    /// <summary>
    /// D2: <c>0 ** x * (-1 * y)</c> gives <c>-0</c>, the sign of the coefficient kept by the special finishing (R11): the bits are those
    /// of <c>-0.0</c>, and the reciprocal of the product is <c>-∞ * (1 / y)</c>. The source evaluates to <c>-0</c> for a positive
    /// <c>y</c>, to <c>+0</c> for a negative one: the sign of a zero is the latitude of S3 (<c>signedZero</c>), not a value change.
    /// </summary>
    [TestMethod]
    public void SignedZeros_KeepTheSignOfTheCoefficient()
    {
        long negativeZero = BitConverter.DoubleToInt64Bits(-0.0), positiveZero = BitConverter.DoubleToInt64Bits(0.0);
        (Expression Source, long Bits)[] cases =
        [
            (Mul(Power(C(0), X), Mul(C(-1), Y)), negativeZero),
            (Mul(Mul(C(-2), Y), Power(C(0), X)), negativeZero),
            (Div(Mul(Power(C(0), X), Mul(C(-1), Y)), Z), negativeZero),
            (Mul(Mul(Power(C(0), X), Sin(Z)), Mul(C(-1), Y)), negativeZero),
            (Mul(Mul(Power(C(0), X), Mul(C(-1), Y)), Mul(C(-1), Z)), positiveZero),
            (Mul(Power(C(0), X), Y), positiveZero),
            (Mul(Sub(Y, Y), Mul(C(-1), Z)), negativeZero),
        ];
        foreach ((Expression source, long bits) in cases)
        {
            Expression result = OneCall(source);
            Assert.IsInstanceOfType<ConstantExpression>(result, Text(source) + " -> " + Text(result));
            Assert.AreEqual(bits, BitConverter.DoubleToInt64Bits((double)((ConstantExpression)result).Value!), Text(source));
        }

        Expression reciprocal = OneCall(Div(C(1), Mul(Power(C(0), X), Mul(C(-1), Y))));
        Assert.AreEqual("-Infinity * (1 / y)", Text(reciprocal));
        Func<double, double, double, double, double, double, double> evaluate = Compile(reciprocal);
        Assert.AreEqual(double.NegativeInfinity, evaluate(0, 0, 0, 2, 3, 0));
        Assert.AreEqual(double.NegativeInfinity, 1 / Compile(Mul(Power(C(0), X), Mul(C(-1), Y)))(0, 0, 0, 2, 3, 0), "the source is -0 for y > 0");
        Assert.AreEqual(double.PositiveInfinity, 1 / Compile(Mul(Power(C(0), X), Mul(C(-1), Y)))(0, 0, 0, 2, -3, 0), "the source is +0 for y < 0");
    }

    // ---------------------------------------------------------------- D5: the residual domain of the composite bases

    private static readonly MethodInfo MathPowMethod = typeof(Math).GetMethod(nameof(Math.Pow), [typeof(double), typeof(double)])!;
    private static readonly MethodInfo DoublePowMethod = typeof(double).GetMethod(nameof(double.Pow), [typeof(double), typeof(double)])!;

    /// <summary>The three ordinary representations of <c>left ** right</c>.</summary>
    private static readonly Func<Expression, Expression, Expression>[] Representations =
    [
        Power,
        (l, r) => Expression.Call(MathPowMethod, l, r),
        (l, r) => Expression.Call(DoublePowMethod, l, r),
    ];

    /// <summary>
    /// D5 (families J): a power of a composite base (a product, a quotient, a negation) stays refused by the chain normalization, so the
    /// residual domain of L-16b is exactly the composite bases: in a long chain a composite power is one more factor, merged with nothing
    /// (<c>x1 * (... * ((a * b) ** 0.5 * Sin(z)))</c>); an occurrence of its bare base adjacent to it is merged by the binary rules, as
    /// before L-16b (gen#2609); a bare occurrence of a negated base separated by other factors stays apart, as before L-16b (those of a product or a quotient base join their power since M2b, L-16c): these results are those of the
    /// engine before L-16b for the three representations, fixed points after one call, and keep the finite values. Two powers of one
    /// composite base are atomic factors (L-16b) and merge by base wherever they stand.
    /// </summary>
    [TestMethod]
    public void CompositeBases_KeepTheHistoricalDomain()
    {
        ParameterExpression[] xs = Enumerable.Range(1, 12).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        foreach (Func<Expression, Expression, Expression> pow in Representations)
        {
            Expression ab = Mul(A, B), quotient = Div(A, B), negated = Expression.Negate(A);
            Expression[] sources =
            [
                Product(xs.Cast<Expression>().Append(Mul(pow(ab, C(0.5)), Sin(Z)))),
                Product(xs.Cast<Expression>().Append(Mul(pow(quotient, Y), Sin(Z)))),
                Product(xs.Cast<Expression>().Append(Mul(pow(negated, Y), Sin(Z)))),
                Mul(negated, pow(negated, Y)),
                Mul(Mul(Mul(negated, Sin(Z)), X), pow(negated, Y)),
            ];
            foreach (Expression source in sources)
            {
                Expression result = OneCall(source);
                Assert.AreEqual(Text(Historical(source)), Text(result), Text(source));
                double e = Evaluate(source, xs), r = Evaluate(result, xs);
                if (double.IsNaN(e)) Assert.IsTrue(double.IsNaN(r), Text(source) + " -> " + Text(result));
                else Assert.AreEqual(e, r, 1e-12 * Math.Abs(e), Text(source) + " -> " + Text(result));
            }

            // Mission M2b (A2, L-16c): a separated bare occurrence of a product or quotient base joins its power (the contract change of
            // SimplifierFlatten.md §44); the historical result is kept under CompositeBaseRecognitionDisabled.
            Expression[] recognized =
            [
                Mul(ab, pow(ab, Y)),
                Mul(quotient, pow(quotient, Expression.Negate(Y))),
                Mul(Mul(pow(ab, Y), Sin(Z)), ab),
                Mul(Mul(Mul(X, pow(quotient, Y)), Sin(Z)), quotient),
            ];
            foreach (Expression source in recognized)
            {
                Expression result = OneCall(source);
                StringAssert.Contains(Text(result), "** (1 ", Text(source));
                ExpressionSimplifier.CompositeBaseRecognitionDisabled = true;
                try
                {
                    // The adjacent occurrence of a Power node was merged by the binary rule before M2b, its call representations were not.
                    if (pow == Representations[0] && ReferenceEquals(source, recognized[0])) continue;
                    Assert.AreEqual(Text(Historical(source)), Text(S(source)), Text(source));
                }
                finally
                {
                    ExpressionSimplifier.CompositeBaseRecognitionDisabled = false;
                }

                double e = Evaluate(source, xs), r = Evaluate(result, xs);
                Assert.AreEqual(e, r, 1e-12 * Math.Abs(e), Text(source) + " -> " + Text(result));
            }

            // Two separated powers of one composite base are atomic factors of the chain, merged by base (L-16b), with the value kept;
            // the separated bare occurrence stays apart (the residual domain).
            (Expression Source, string Expected)[] merged =
            [
                (Mul(Mul(pow(ab, Y), Sin(Z)), pow(ab, W)), "((a * b) ** (y + w)) * Double.Sin(z)"),
                (Mul(Mul(Mul(X, pow(quotient, Y)), Sin(Z)), pow(quotient, W)), "x * (((a / b) ** (y + w)) * Double.Sin(z))"),
            ];
            foreach ((Expression source, string expectedText) in merged)
            {
                Expression result = OneCall(source);
                Assert.AreEqual(expectedText, Text(result), Text(source));
                Assert.AreEqual(Evaluate(source, xs), Evaluate(result, xs), 1e-12, Text(source));
            }

            Expression separated = OneCall(Mul(Mul(pow(ab, Y), Sin(Z)), ab));
            StringAssert.Contains(Text(separated), " ** (1 + y)", Text(separated));
        }
    }

    /// <summary>Evaluates <paramref name="expression"/> at a fixed positive point of <see cref="Parameters"/> and <paramref name="extra"/>.</summary>
    /// <param name="expression">The tree.</param>
    /// <param name="extra">The additional parameters, each valued <c>1 + i / 8</c>.</param>
    /// <returns>The value.</returns>
    private static double Evaluate(Expression expression, ParameterExpression[] extra)
    {
        ParameterExpression[] all = [.. Parameters, .. extra];
        object[] values = [1.5, 2.5, 0.75, 1.25, 0.5, 0.3, .. extra.Select((_, i) => (object)(1 + i / 8.0))];
        return (double)Expression.Lambda(expression, all).Compile().DynamicInvoke(values)!;
    }

    // ---------------------------------------------------------------- Mutations B7 and B15

    /// <summary>
    /// B7: each comparison of two bases by <c>GroupEqualBases</c> is charged one structural visit besides the visits of the comparison
    /// itself. The cost of a run of <c>r</c> tied, unequal bases (equal keys and signatures) is linear in <c>r</c> but for the key
    /// comparisons of the sort and the <c>r (r - 1) / 2</c> base comparisons; fitting it on four sizes gives the cost of one base comparison,
    /// which is exactly one more than the visits of <see cref="ExpressionComparer.RuleCandidatesEqual"/> on two such bases.
    /// </summary>
    [TestMethod]
    public void BaseComparisons_AreChargedOneVisitEach()
    {
        ParameterExpression[] ps = Enumerable.Range(0, 64).Select(i => Expression.Parameter(typeof(double), "p" + i)).ToArray();

        // Tied, unequal bases: p_i + default(double). The canonical keys do not tell free parameters apart, and a node of an unknown
        // kind (a default) makes the parameter signature unknown, compatible with every other: every pair of a run is compared, and none
        // is equal (r (r - 1) / 2 comparisons).
        Expression Base(int i) => Add(ps[i], Expression.Default(typeof(double)));
        (long Visits, long Keys, long Comparisons) Run(int r)
        {
            var members = new List<ExpressionSimplifier.PowerGroupMember>();
            for (int i = 0; i < r; i++) members.Add(new ExpressionSimplifier.PowerGroupMember(i, -1, Base(i), A, 1));
            var statistics = new FlattenAdmissionStatistics();
            FlattenAdmissionStatistics? previous = ExpressionSimplifier.AdmissionStatistics;
            ExpressionSimplifier.AdmissionStatistics = statistics;
            try
            {
                var simplifier = new ExpressionSimplifier();
                long visits = StructuralVisits(() => simplifier.GroupEqualBases(members));
                return (visits, statistics.AtomicKeyComparisons, statistics.PowerBaseComparisons);
            }
            finally
            {
                ExpressionSimplifier.AdmissionStatistics = previous;
            }
        }

        long perComparison = StructuralVisits(() => ExpressionComparer.RuleCandidatesEqual(Base(0), Base(1)));
        var points = new[] { 8, 16, 24, 32 }.Select(r => (R: r, Measure: Run(r))).ToArray();
        Assert.IsTrue(points.All(p => p.Measure.Comparisons > 0), "the bases are compared");

        // visits = alpha * r + beta + kappa * keys + gamma * comparisons, solved exactly (Gaussian elimination over the rationals).
        double[,] m = new double[4, 5];
        for (int i = 0; i < 4; i++)
        {
            m[i, 0] = points[i].R;
            m[i, 1] = 1;
            m[i, 2] = points[i].Measure.Keys;
            m[i, 3] = points[i].Measure.Comparisons;
            m[i, 4] = points[i].Measure.Visits;
        }

        double[] solution = Solve(m);
        Assert.AreEqual(perComparison + 1, solution[3], 1e-6, $"visits per base comparison (the comparer takes {perComparison}): {string.Join(", ", solution)}");
    }

    /// <summary>Solves a 4 × 4 linear system given as an augmented matrix.</summary>
    /// <param name="m">The augmented matrix; consumed.</param>
    /// <returns>The solution.</returns>
    private static double[] Solve(double[,] m)
    {
        const int n = 4;
        for (int c = 0; c < n; c++)
        {
            int pivot = c;
            for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
            for (int k = 0; k <= n; k++) (m[c, k], m[pivot, k]) = (m[pivot, k], m[c, k]);
            for (int r = 0; r < n; r++)
            {
                if (r == c) continue;
                double f = m[r, c] / m[c, c];
                for (int k = 0; k <= n; k++) m[r, k] -= f * m[c, k];
            }
        }

        return Enumerable.Range(0, n).Select(i => m[i, n] / m[i, i]).ToArray();
    }

    /// <summary>
    /// B15: the merged power is finished from its prepared operands: once the merged power is entered, neither its base nor its exponent
    /// is transformed again (on <c>master</c> the binary rule re-entered both). Before it, the base is transformed once per raw power and
    /// once per side of its comparison (<see cref="ExpressionComparer.RuleCandidatesEqual"/> simplifies two distinct references), as at
    /// <c>c0a26a93</c>.
    /// </summary>
    [TestMethod]
    public void MergedPowers_PrepareTheirOperandsOnce()
    {
        Expression source = Mul(Mul(Power(Sin(W), A), Y), Power(Sin(W), B));
        Assert.AreEqual("y * (Double.Sin(w) ** (a + b))", Text(OneCall(source)));
        List<string> entries = EnteredTexts(source);
        int merged = entries.IndexOf("Double.Sin(w) ** (a + b)");
        Assert.IsTrue(merged > 0, string.Join(" | ", entries));
        CollectionAssert.DoesNotContain(entries.Skip(merged + 1).ToList(), "Double.Sin(w)", string.Join(" | ", entries));
        CollectionAssert.DoesNotContain(entries.Skip(merged + 1).ToList(), "a + b", string.Join(" | ", entries));
        Assert.AreEqual(4, entries.Count(e => e == "Double.Sin(w)"), string.Join(" | ", entries));
        Assert.AreEqual(1, entries.Count(e => e == "a + b"), "the exponent sum is transformed once");
    }

    /// <summary>The texts of the transformed nodes of one simplification, in the order of their entries.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The texts.</returns>
    private static List<string> EnteredTexts(Expression source)
    {
        var collector = new ExpressionTraceCollector(1_000_000, ExpressionTraceRetention.KeepFirst);
        using (ExpressionTransformTracing.Begin(collector))
        {
            S(source);
        }

        return collector.GetEvents().Where(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.Input is not null).Select(e => Text(e.Input!)).ToList();
    }
}
