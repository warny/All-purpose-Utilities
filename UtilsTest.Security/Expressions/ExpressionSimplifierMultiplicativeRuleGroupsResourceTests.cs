using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;
using static UtilsTest.Security.Expressions.ExpressionResourceTestTrees;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Resource invariants of mission FLATTEN-MULT-GROUPS (<c>docs/expressions/SimplifierFlatten.md</c> §40): the pairs of atomic factors
/// dispatched to the selective rules are bounded per normal form, a collisional group costs a bounded number of rule invocations, the
/// family L-16 stays linear on a small stack, a budget refusal leaves no state behind, and concurrent simplifications agree.
/// </summary>
[TestClass]
public class ExpressionSimplifierMultiplicativeRuleGroupsResourceTests
{
    /// <summary>The stack size of the worker threads.</summary>
    private const int SmallStack = 256 * 1024;

    /// <summary>The maximum duration of a worker thread.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly MethodInfo SinMethod = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!;
    private static readonly MethodInfo CosMethod = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>Simplifies with the admission counters installed.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The counters.</returns>
    private static FlattenAdmissionStatistics Measure(Expression source)
    {
        FlattenAdmissionStatistics? previous = ExpressionSimplifier.AdmissionStatistics;
        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            new ExpressionSimplifier().Simplify(source);
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = previous;
        }

        return statistics;
    }

    /// <summary>
    /// <c>Sin(y1) * … * Sin(yn) / (Cos(w1) * … * Cos(wn))</c>: every sine fits the left slot and every cosine the right slot of the rule
    /// <c>Sin / Cos</c>, with distinct arguments (no pair applies). The dispatches stop at <c>MultiplicativePairMaxAttempts</c>, so the
    /// rule invocations do not grow with the square of the factors.
    /// </summary>
    /// <param name="n">The number of sines and of cosines.</param>
    [TestMethod]
    [DataRow(8)]
    [DataRow(40)]
    [DataRow(200)]
    public void CollisionalGroups_AreBounded(int n)
    {
        Expression numerator = Enumerable.Range(0, n).Select(i => (Expression)Expression.Call(SinMethod, Expression.Parameter(typeof(double), "y" + i))).Aggregate(Expression.Multiply);
        Expression denominator = Enumerable.Range(0, n).Select(i => (Expression)Expression.Call(CosMethod, Expression.Parameter(typeof(double), "w" + i))).Aggregate(Expression.Multiply);
        FlattenAdmissionStatistics statistics = Measure(Expression.Divide(numerator, denominator));
        Assert.AreEqual(Math.Min(n * n, ExpressionSimplifier.MultiplicativePairMaxAttempts), statistics.PairAttempts);
        Assert.AreEqual(0, statistics.PairApplied);
        Assert.AreEqual(n * n > ExpressionSimplifier.MultiplicativePairMaxAttempts ? 1 : 0, statistics.PairBoundReached);
    }

    /// <summary>
    /// J1 and J3: every pair of candidates examined is counted, dispatched or not, and the examinations stop at
    /// <c>MultiplicativePairMaxExaminations</c>: <c>n</c> sines of distinct arguments fit a slot of the quotient rules but no common rule of
    /// a product, so their <c>n (n - 1) / 2</c> pairs are examined without a single dispatch, up to the bound.
    /// </summary>
    /// <param name="n">The number of sines.</param>
    [TestMethod]
    [DataRow(8)]
    [DataRow(100)]
    [DataRow(400)]
    public void Examinations_AreCountedAndBounded(int n)
    {
        Expression product = Enumerable.Range(0, n).Select(i => (Expression)Expression.Call(SinMethod, Expression.Parameter(typeof(double), "y" + i))).Aggregate(Expression.Multiply);
        FlattenAdmissionStatistics statistics = Measure(product);
        long pairs = (long)n * (n - 1) / 2;
        Assert.AreEqual(Math.Min(pairs, ExpressionSimplifier.MultiplicativePairMaxExaminations), statistics.PairExaminations);
        Assert.AreEqual(0, statistics.PairAttempts);
        Assert.AreEqual(pairs > ExpressionSimplifier.MultiplicativePairMaxExaminations ? 1 : 0, statistics.PairBoundReached);

        // Each examination is charged: against a product of the same shape whose calls fit no slot (square roots: no candidate, no
        // examination), the smallest structural budget grows by at least the examinations.
        if (n == 100)
        {
            Expression control = Enumerable.Range(0, n).Select(i => (Expression)Expression.Call(typeof(double).GetMethod(nameof(double.Sqrt), [typeof(double)])!, Expression.Parameter(typeof(double), "y" + i))).Aggregate(Expression.Multiply);
            Assert.AreEqual(0, Measure(control).PairExaminations);
            Assert.IsTrue(MinimalStructuralBudget(product) - MinimalStructuralBudget(control) >= statistics.PairExaminations, "examinations are charged");
        }
    }

    /// <summary>The smallest structural budget one simplification of <paramref name="source"/> fits in (bisection).</summary>
    /// <param name="source">The source.</param>
    /// <returns>The budget.</returns>
    private static long MinimalStructuralBudget(Expression source)
    {
        long low = 1, high = 1 << 22;
        while (low < high)
        {
            long middle = (low + high) / 2;
            try
            {
                new ExpressionSimplifier(ExpressionResourceLimits.Default with { MaxStructuralVisits = middle }).Simplify(source);
                high = middle;
            }
            catch (ExpressionResourceLimitException)
            {
                low = middle + 1;
            }
        }

        return low;
    }

    /// <summary>The L-16 family of 600 levels ends with a result in linear work on a 256 KiB stack, and its second call too.</summary>
    [TestMethod]
    public void L16_DeepCombs_EndOnASmallStack()
    {
        RunOnThread(() =>
        {
            Expression bottom = Expression.Multiply(Expression.Power(X, Expression.Constant(2.0)), Expression.Call(SinMethod, Z));
            Expression source = Enumerable.Range(1, 600).Reverse().Aggregate(bottom, (acc, i) => Expression.Multiply(Expression.Parameter(typeof(double), "x" + i), acc));
            var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Default with { MaxTransformVisits = 100, MaxStructuralVisits = 40_000 });
            Expression once;
            try
            {
                once = simplifier.Simplify(source);
            }
            catch (ExpressionResourceLimitException exception) when (exception.Kind is ExpressionResourceLimitKind.Nodes or ExpressionResourceLimitKind.Depth)
            {
                // The shape limits of the default budgets refuse the input itself: a controlled refusal.
                return;
            }

            Assert.AreEqual(Text(once), Text(simplifier.Simplify(once)));
        }, SmallStack, Timeout);
    }

    /// <summary>A budget refusal inside the pair rules leaves no refused chain state and no open operation, and the next call agrees.</summary>
    [TestMethod]
    public void BudgetRefusals_LeaveNothingBehind()
    {
        Expression source = Expression.Divide(
            Expression.Multiply(Expression.Multiply(Expression.Call(SinMethod, X), Expression.Parameter(typeof(double), "a")), Expression.Call(SinMethod, Z)),
            Expression.Multiply(Expression.Call(CosMethod, X), Expression.Call(CosMethod, Z)));
        string expected = Text(new ExpressionSimplifier().Simplify(source));
        Assert.AreEqual("a * (Double.Tan(x) * Double.Tan(z))", expected);
        foreach (bool structural in new[] { true, false })
        {
            int refusals = 0;
            for (long budget = 1; budget < 2_000; budget++)
            {
                ExpressionResourceLimits limits = structural
                    ? ExpressionResourceLimits.Default with { MaxStructuralVisits = budget }
                    : ExpressionResourceLimits.Default with { MaxTransformVisits = budget };
                try
                {
                    Assert.AreEqual(expected, Text(new ExpressionSimplifier(limits).Simplify(source)), $"budget {budget}: partial result");
                    break;
                }
                catch (ExpressionResourceLimitException)
                {
                    refusals++;
                    Assert.IsFalse(ExpressionTransformer.WithinRefusedChain, "a refusal leaves the refused chain state cleared");
                    Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
                }
            }

            Assert.IsTrue(refusals > 0, structural ? "structural budget never refused" : "transformation budget never refused");
        }
    }

    /// <summary>Concurrent simplifications of chains with pair rules agree with a sequential one (the preselection is shared, immutable).</summary>
    [TestMethod]
    public void ConcurrentSimplifications_Agree()
    {
        Expression[] sources = Enumerable.Range(0, 16).Select(i =>
        {
            ParameterExpression p = Expression.Parameter(typeof(double), "p" + i);
            return (Expression)Expression.Divide(Expression.Multiply(Expression.Multiply(Expression.Call(SinMethod, p), X), Expression.Call(SinMethod, Z)), Expression.Call(CosMethod, p));
        }).ToArray();
        string[] expected = sources.Select(source => Text(new ExpressionSimplifier().Simplify(source))).ToArray();
        var actual = new string[sources.Length * 8];
        Parallel.For(0, actual.Length, i => actual[i] = Text(new ExpressionSimplifier().Simplify(sources[i % sources.Length])));
        for (int i = 0; i < actual.Length; i++) Assert.AreEqual(expected[i % sources.Length], actual[i]);
    }
}
