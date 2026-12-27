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
    private static readonly MethodInfo TanMethod = typeof(double).GetMethod(nameof(double.Tan), [typeof(double)])!;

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
        // R1: the dispatches stop at the bound; R3: an interrupted search leaves the form as it was.
        bool oversized = n * n > ExpressionSimplifier.MultiplicativePairMaxAttempts;
        Assert.AreEqual(Math.Min(n * n, ExpressionSimplifier.MultiplicativePairMaxAttempts), statistics.PairAttempts);
        Assert.AreEqual(0, statistics.PairApplied);
        Assert.AreEqual(oversized ? 1 : 0, statistics.PairBoundReached);
    }

    /// <summary>The product of <paramref name="count"/> calls of <paramref name="method"/> on distinct parameters named after <paramref name="prefix"/>.</summary>
    /// <param name="method">The method.</param>
    /// <param name="prefix">The prefix of the parameter names.</param>
    /// <param name="count">The number of calls.</param>
    /// <returns>The product.</returns>
    private static Expression Calls(MethodInfo method, string prefix, int count)
        => Enumerable.Range(0, count).Select(i => (Expression)Expression.Call(method, Expression.Parameter(typeof(double), prefix + i))).Aggregate(Expression.Multiply);

    /// <summary>
    /// R1 (review of #741): at most <c>MultiplicativePairMaxAttempts</c> dispatches per normal form, checked before each one. <c>s</c> sines
    /// over <c>c</c> cosines of distinct arguments need <c>s c</c> dispatches (one compatible orientation each, every one declined): 255 and
    /// 256 end naturally; past 256 the dispatch due is refused, the search interrupted (<c>PairBoundReached</c> counts only an
    /// interruption) and the form restored.
    /// </summary>
    /// <param name="sines">The number of sines.</param>
    /// <param name="cosines">The number of cosines.</param>
    [TestMethod]
    [DataRow(15, 17)]
    [DataRow(16, 16)]
    [DataRow(1, 257)]
    [DataRow(17, 17)]
    public void Dispatches_AreStrictlyBounded(int sines, int cosines)
    {
        FlattenAdmissionStatistics statistics = Measure(Expression.Divide(Calls(SinMethod, "y", sines), Calls(CosMethod, "w", cosines)));
        int potential = sines * cosines, bound = ExpressionSimplifier.MultiplicativePairMaxAttempts;
        Assert.AreEqual(Math.Min(potential, bound), statistics.PairAttempts);
        Assert.AreEqual(0, statistics.PairApplied);
        Assert.AreEqual(potential > bound ? 1 : 0, statistics.PairBoundReached);
    }

    /// <summary>
    /// R1: with the cancellation switched off a factor holds both orientations, so a sine and a cosine have two compatible orientations
    /// (<c>Sin / Cos</c> and <c>Cos / Sin</c>), two dispatches for one pair: 12 by 12 factors need 288 and stop at exactly 256 (the former
    /// check per pair let a pair started at 255 dispatch twice); 11 by 11 need 242, all made.
    /// </summary>
    [TestMethod]
    public void Dispatches_CountEveryOrientation()
    {
        ExpressionSimplifier.MultiplicativeCancellationDisabled = true;
        try
        {
            foreach ((int n, long attempts, long bound) in new[] { (12, 256L, 1L), (11, 242L, 0L) })
            {
                Expression both = Expression.Multiply(Calls(SinMethod, "y", n), Calls(CosMethod, "w", n));
                FlattenAdmissionStatistics statistics = Measure(Expression.Divide(both, both));
                Assert.AreEqual(attempts, statistics.PairAttempts, $"n = {n}");
                Assert.AreEqual(bound, statistics.PairBoundReached, $"n = {n}");
            }
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeCancellationDisabled = false;
        }
    }

    /// <summary>
    /// R1 and R3: the bound is checked before every dispatch, including those of the factors a result adds, and an interrupted search
    /// restores the form. <c>Cos(z) * Tan(z)</c> (one dispatch, applied) with 15 sines over 17 cosines (255) need 256; the result
    /// <c>Sin(z)</c> then fits the 17 cosines and its first dispatch is refused: 256 dispatches, the search interrupted, and the form restored,
    /// so the result keeps <c>Cos(z) * Tan(z)</c> and every other factor.
    /// </summary>
    [TestMethod]
    public void Dispatches_OfResultsAreBounded()
    {
        Expression source = Expression.Multiply(
            Expression.Multiply(Expression.Call(CosMethod, Z), Expression.Call(TanMethod, Z)),
            Expression.Divide(Calls(SinMethod, "y", 15), Calls(CosMethod, "w", 17)));
        FlattenAdmissionStatistics statistics = Measure(source);
        Assert.AreEqual(ExpressionSimplifier.MultiplicativePairMaxAttempts, statistics.PairAttempts);
        Assert.AreEqual(1, statistics.PairApplied);
        Assert.AreEqual(1, statistics.PairBoundReached);
        Expression result = new ExpressionSimplifier().Simplify(source);
        Assert.AreEqual((0, 1, 1, 15, 17), (Count(result, SinMethod, "z"), Count(result, CosMethod, "z"), Count(result, TanMethod, "z"), Count(result, SinMethod, "y"), Count(result, CosMethod, "w")));
        Assert.AreEqual(Text(result), Text(new ExpressionSimplifier().Simplify(result)), "fixed point after one call");
    }

    /// <summary>
    /// R3 (review of #741): a valid pair <c>Sin(z) / Cos(z)</c> among 17 sines over 17 cosines of distinct arguments, in every order and
    /// association: the search is interrupted, the form restored, the pair not applied, and the result is a fixed point after one call (an
    /// interrupted search used to reach <c>Tan(z)</c> only at the second call when <c>Cos(z)</c> came first and <c>Sin(z)</c> last).
    /// </summary>
    [TestMethod]
    public void OversizedGroups_AreLeftWholeInEveryOrder()
    {
        var factors = new System.Collections.Generic.List<Expression> { Expression.Divide(Expression.Constant(1.0), Expression.Call(CosMethod, Z)) };
        for (int i = 0; i < 17; i++) factors.Add(Expression.Call(SinMethod, Expression.Parameter(typeof(double), "y" + i)));
        for (int i = 0; i < 17; i++) factors.Add(Expression.Divide(Expression.Constant(1.0), Expression.Call(CosMethod, Expression.Parameter(typeof(double), "w" + i))));
        factors.Add(Expression.Call(SinMethod, Z));
        foreach (System.Collections.Generic.List<Expression> order in new[] { factors, Enumerable.Reverse(factors).ToList() })
        {
            foreach (Expression source in new[] { order.Aggregate(Expression.Multiply), order.AsEnumerable().Reverse().Aggregate((acc, f) => Expression.Multiply(f, acc)) })
            {
                Expression once = new ExpressionSimplifier().Simplify(source);
                Assert.AreEqual(Text(once), Text(new ExpressionSimplifier().Simplify(once)), "fixed point after one call");
                Assert.AreEqual(0, Count(once, TanMethod, "z"));
                Assert.AreEqual((18, 18), (Count(once, SinMethod, ""), Count(once, CosMethod, "")));
            }
        }
    }

    /// <summary>
    /// R3 (review of #741): near the dispatch bound (15 or 16 sines over 15 or 16 cosines of distinct arguments, and a valid pair
    /// <c>Sin(z) / Cos(z)</c> at the start, the middle or the end), every order and association gives a fixed point after one call, and,
    /// with the parameters bound, the same decision on the valid pair: the candidates are offered in canonical order and an interrupted
    /// search is undone. With 15 sines over 16 cosines the dispatches the search needs straddle the bound depending on when the valid pair
    /// consumes its factors, so an order that is not canonical decides differently from the next call. With free parameters the canonical
    /// keys tie (L-3) and the decision may follow the source order, without a second call.
    /// </summary>
    [TestMethod]
    public void NearTheBound_TheDecisionDoesNotDependOnTheOrder()
    {
        foreach ((int sines, int cosines) in new[] { (15, 15), (16, 16), (15, 16), (16, 15) })
        {
            int noise = sines + cosines;
            foreach ((int cosine, int sine) in new[] { (0, 0), (0, noise + 1), (noise, 0), (8, sines), (sines, noise + 1), (noise, sines) })
            {
                var factors = new System.Collections.Generic.List<Expression>();
                for (int i = 0; i < sines; i++) factors.Add(Expression.Call(SinMethod, Expression.Parameter(typeof(double), "y" + i)));
                for (int i = 0; i < cosines; i++) factors.Add(Expression.Divide(Expression.Constant(1.0), Expression.Call(CosMethod, Expression.Parameter(typeof(double), "w" + i))));
                factors.Insert(cosine, Expression.Divide(Expression.Constant(1.0), Expression.Call(CosMethod, Z)));
                factors.Insert(Math.Min(sine, factors.Count), Expression.Call(SinMethod, Z));
                // The parameters, in one fixed order, for the bound variant (a lambda binding them identifies them, L-3).
                ParameterExpression[] parameters = Parameters(factors);
                int? decision = null;
                foreach (System.Collections.Generic.List<Expression> order in new[] { factors, Enumerable.Reverse(factors).ToList() })
                {
                    foreach (Expression source in new[] { order.Aggregate(Expression.Multiply), order.AsEnumerable().Reverse().Aggregate((acc, f) => Expression.Multiply(f, acc)) })
                    {
                        // Free parameters: a fixed point after one call in every order (the canonical keys do not tell free parameters
                        // apart, so ties keep the order of the source and the decision may follow it, as every product of free
                        // parameters does: L-3).
                        Expression once = new ExpressionSimplifier().Simplify(source);
                        Assert.AreEqual(Text(once), Text(new ExpressionSimplifier().Simplify(once)), $"{sines} by {cosines}, cosine {cosine}, sine {sine}: fixed point after one call");

                        // Bound parameters: the same decision in every order and association.
                        var lambda = (LambdaExpression)new ExpressionSimplifier().Simplify(Expression.Lambda(source, parameters));
                        Assert.AreEqual(Text(lambda), Text(new ExpressionSimplifier().Simplify(lambda)), $"{sines} by {cosines}, cosine {cosine}, sine {sine}: bound fixed point");
                        int tangents = Count(lambda.Body, TanMethod, "z");
                        decision ??= tangents;
                        Assert.AreEqual(decision, tangents, $"{sines} by {cosines}, cosine {cosine}, sine {sine}: the same decision in every order (bound)");
                    }
                }
            }
        }
    }

    /// <summary>
    /// R3 and R4: <c>n</c> matching pairs <c>Sin(yi) / Cos(yi)</c> are all applied, whatever <c>n</c> within the leaf bound: a pair consumes
    /// its factors, so each cosine dispatches once (the review's first correction, which counted the potential pairs before dispatching,
    /// refused the group from 17 pairs on).
    /// </summary>
    /// <param name="n">The number of pairs.</param>
    [TestMethod]
    [DataRow(8)]
    [DataRow(32)]
    [DataRow(200)]
    public void MatchingPairs_AreAllApplied(int n)
    {
        ParameterExpression[] ys = Enumerable.Range(0, n).Select(i => Expression.Parameter(typeof(double), "y" + i)).ToArray();
        Expression source = Expression.Divide(
            ys.Select(y => (Expression)Expression.Call(SinMethod, y)).Aggregate(Expression.Multiply),
            ys.Select(y => (Expression)Expression.Call(CosMethod, y)).Aggregate(Expression.Multiply));
        FlattenAdmissionStatistics statistics = Measure(source);
        Assert.AreEqual(n, statistics.PairApplied);
        Assert.AreEqual(n, statistics.PairAttempts);
        Assert.AreEqual(0, statistics.PairBoundReached);
        Expression result = new ExpressionSimplifier().Simplify(source);
        Assert.AreEqual(n, Count(result, TanMethod, "y"));
        Assert.AreEqual(Text(result), Text(new ExpressionSimplifier().Simplify(result)), "fixed point after one call");
    }

    /// <summary>The distinct parameters of <paramref name="factors"/>, in their first order (by reference).</summary>
    /// <param name="factors">The factors.</param>
    /// <returns>The parameters.</returns>
    private static ParameterExpression[] Parameters(System.Collections.Generic.IEnumerable<Expression> factors)
    {
        var found = new System.Collections.Generic.List<ParameterExpression>();
        var work = new System.Collections.Generic.Stack<Expression>(factors.Reverse());
        while (work.Count > 0)
        {
            switch (work.Pop())
            {
                case ParameterExpression parameter:
                    if (!found.Contains(parameter)) found.Add(parameter);
                    break;
                case MethodCallExpression call:
                    foreach (Expression argument in call.Arguments) work.Push(argument);
                    break;
                case BinaryExpression binary:
                    work.Push(binary.Right);
                    work.Push(binary.Left);
                    break;
            }
        }

        return [.. found];
    }

    /// <summary>The calls of <paramref name="method"/> on a parameter whose name starts with <paramref name="prefix"/>, every occurrence.</summary>
    /// <param name="e">The tree.</param>
    /// <param name="method">The method.</param>
    /// <param name="prefix">The prefix.</param>
    /// <returns>The count (a walk: the formatter truncates deep trees).</returns>
    private static int Count(Expression e, MethodInfo method, string prefix)
    {
        int count = 0;
        var work = new System.Collections.Generic.Stack<Expression>();
        work.Push(e);
        while (work.Count > 0)
        {
            switch (work.Pop())
            {
                case MethodCallExpression call:
                    if (call.Method == method && call.Arguments[0] is ParameterExpression { Name: { } name } && name.StartsWith(prefix, StringComparison.Ordinal)) count++;
                    foreach (Expression argument in call.Arguments) work.Push(argument);
                    break;
                case BinaryExpression binary:
                    work.Push(binary.Left);
                    work.Push(binary.Right);
                    break;
                case UnaryExpression unary:
                    work.Push(unary.Operand);
                    break;
            }
        }

        return count;
    }

    /// <summary>
    /// J1, J3 and R4: only the pairs of candidates that share a rule are examined (a sine is never examined against a sine), each counted,
    /// dispatched or not, and the examinations stop at <c>MultiplicativePairMaxExaminations</c>: <c>n</c> sines times <c>n</c> cosines, all
    /// direct, give <c>n²</c> compatible pairs of the quotient rules and no dispatch (no rule of a product fits them); 256 ends exactly at the
    /// bound, 257 is interrupted.
    /// </summary>
    /// <param name="n">The number of sines and of cosines.</param>
    [TestMethod]
    [DataRow(8)]
    [DataRow(100)]
    [DataRow(256)]
    [DataRow(257)]
    public void Examinations_AreCountedAndBounded(int n)
    {
        Expression product = Expression.Multiply(Calls(SinMethod, "y", n), Calls(CosMethod, "w", n));
        FlattenAdmissionStatistics statistics = Measure(product);
        long pairs = (long)n * n;
        Assert.AreEqual(Math.Min(pairs, ExpressionSimplifier.MultiplicativePairMaxExaminations), statistics.PairExaminations);
        Assert.AreEqual(0, statistics.PairAttempts);
        Assert.AreEqual(pairs > ExpressionSimplifier.MultiplicativePairMaxExaminations ? 1 : 0, statistics.PairBoundReached);

        // R4: sines alone share no rule: no examination at all.
        Assert.AreEqual(0, Measure(Calls(SinMethod, "y", n)).PairExaminations);

        // Each examination is charged: against a product of the same shape whose calls fit no slot (square roots: no candidate, no
        // examination), the smallest structural budget grows by at least the examinations and the partner entries read.
        if (n == 100)
        {
            MethodInfo sqrt = typeof(double).GetMethod(nameof(double.Sqrt), [typeof(double)])!;
            Expression control = Expression.Multiply(Calls(sqrt, "y", n), Calls(sqrt, "w", n));
            Assert.AreEqual(0, Measure(control).PairExaminations);
            // The partners collected are charged as well: the difference covers both.
            Assert.IsTrue(statistics.PairPartnerVisits > 0);
            Assert.IsTrue(MinimalStructuralBudget(product) - MinimalStructuralBudget(control) >= statistics.PairExaminations + statistics.PairPartnerVisits, "examinations are charged");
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

    /// <summary>The right comb <c>x1 * (x2 * (… * ((x ** 2) * Sin(z))))</c> of the family L-16.</summary>
    /// <param name="n">The number of parameters above the bottom.</param>
    /// <returns>The product.</returns>
    private static Expression RightComb(int n)
        => Enumerable.Range(1, n).Reverse().Aggregate(
            (Expression)Expression.Multiply(Expression.Power(X, Expression.Constant(2.0)), Expression.Call(SinMethod, Z)),
            (acc, i) => Expression.Multiply(Expression.Parameter(typeof(double), "x" + i), acc));

    /// <summary>
    /// K6: the family L-16 <c>x1 * (x2 * (… * ((x0 ** 2) * Sin(z))))</c> is normalized in a linear work: forty levels fit a budget of 100
    /// transformation visits and 60 structural visits per factor (the levels needed 16,400 transformation visits at twelve), and no
    /// comparer simplification runs. A mutation that refuses the raw call again, or compares a factor with a rebuilt suffix, exceeds it.
    /// </summary>
    [TestMethod]
    public void L16_IsLinear()
    {
        foreach (int n in new[] { 8, 16, 40, 200 })
        {
            Expression source = RightComb(n);
            var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Default with { MaxTransformVisits = 100, MaxStructuralVisits = 60L * (n + 2) });
            ExpressionComparer.BeginDiagnosticCapture();
            Expression once;
            try
            {
                once = simplifier.Simplify(source);
                Assert.AreEqual(0, ExpressionComparer.EndDiagnosticCapture().Count, "no comparer simplification");
            }
            catch
            {
                ExpressionComparer.EndDiagnosticCapture();
                throw;
            }

            // The second call (the topcall shape of FLATTEN-SUBCACHE) is linear too.
            Assert.AreEqual(Text(once), Text(simplifier.Simplify(once)));
        }
    }

    /// <summary>The control: with the treatment switched off, twelve levels already exceed the budget that forty levels fit in.</summary>
    [TestMethod]
    public void L16_ControlIsExponential()
    {
        Expression source = RightComb(12);
        var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Default with { MaxTransformVisits = 100 });
        ExpressionSimplifier.MultiplicativeCallGroupsDisabled = true;
        try
        {
            Assert.ThrowsExactly<ExpressionResourceLimitException>(() => simplifier.Simplify(source));
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeCallGroupsDisabled = false;
        }
    }
}
