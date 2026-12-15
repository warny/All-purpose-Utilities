using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;
using static UtilsTest.Security.Expressions.ExpressionResourceTestTrees;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Resource invariants of mission FLATTEN-MULT-GLOBAL (<c>docs/expressions/SimplifierFlatten.md</c> §37): the multiplicative admission
/// is bounded by its leaf limit and stays linear on refused chains (known refusals), shared nodes and nested powers cannot make it or
/// the normalization exponential, exponents are bounded, a budget refusal leaves no state behind, deep inputs end with a result or a
/// controlled refusal on a 256 KiB stack, and concurrent simplifications agree.
/// </summary>
[TestClass]
public class ExpressionSimplifierGlobalMultiplicativeResourceTests
{
    /// <summary>The stack size of the worker threads.</summary>
    private const int SmallStack = 256 * 1024;

    /// <summary>The maximum duration of a worker thread.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>A left comb of <paramref name="count"/> distinct parameters between two occurrences of <see cref="X"/>.</summary>
    /// <param name="count">The number of parameters between the two occurrences.</param>
    /// <param name="last">The last factor, or <see langword="null"/> for none.</param>
    /// <returns>The product.</returns>
    private static Expression Comb(int count, Expression? last = null)
    {
        Expression product = X;
        for (int index = 0; index < count; index++) product = Expression.Multiply(product, Expression.Parameter(typeof(double), "p" + index));
        product = Expression.Multiply(product, X);
        return last is null ? product : Expression.Multiply(product, last);
    }

    /// <summary>The largest exponent of a power of <see cref="X"/> in a tree (walked: the formatter truncates deep trees).</summary>
    /// <param name="expression">The tree.</param>
    /// <returns>The exponent, <c>0</c> when no power of <see cref="X"/> occurs.</returns>
    private static double PowerOfX(Expression expression)
    {
        double found = 0;
        var work = new Stack<Expression>();
        work.Push(expression);
        while (work.Count > 0)
        {
            switch (work.Pop())
            {
                case BinaryExpression { NodeType: ExpressionType.Power, Left: ParameterExpression p, Right: ConstantExpression { Value: double k } } when ReferenceEquals(p, X):
                    found = Math.Max(found, k);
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

        return found;
    }

    /// <summary>The largest constant exponent of a power in a tree (walked).</summary>
    /// <param name="expression">The tree.</param>
    /// <returns>The largest exponent, <c>0</c> without a constant exponent.</returns>
    private static double LargestExponent(Expression expression)
    {
        double found = 0;
        var work = new Stack<Expression>();
        work.Push(expression);
        while (work.Count > 0)
        {
            switch (work.Pop())
            {
                case BinaryExpression { NodeType: ExpressionType.Power, Right: ConstantExpression { Value: double k } } power:
                    found = Math.Max(found, Math.Abs(k));
                    work.Push(power.Left);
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

        return found;
    }

    /// <summary>A balanced product of the leaves <paramref name="leaves"/> (its level by level treatment stays cheap at any size).</summary>
    /// <param name="leaves">The leaves.</param>
    /// <param name="start">The first index.</param>
    /// <param name="end">The index after the last.</param>
    /// <returns>The product.</returns>
    private static Expression Balanced(IReadOnlyList<Expression> leaves, int start, int end)
    {
        if (end - start == 1) return leaves[start];
        int middle = (start + end) / 2;
        return Expression.Multiply(Balanced(leaves, start, middle), Balanced(leaves, middle, end));
    }

    /// <summary>The leaves <c>x, p0, …, p(count - 1), x</c>.</summary>
    /// <param name="count">The number of distinct parameters between the two occurrences of <see cref="X"/>.</param>
    /// <returns>The leaves.</returns>
    private static List<Expression> Leaves(int count)
    {
        var leaves = new List<Expression> { X };
        for (int index = 0; index < count; index++) leaves.Add(Expression.Parameter(typeof(double), "p" + index));
        leaves.Add(X);
        return leaves;
    }

    /// <summary>
    /// The leaf bound: a chain of <see cref="ExpressionSimplifier.MultiplicativeChainMaxLeaves"/> leaves is normalized (its two
    /// distant <c>x</c> merged), one more leaf keeps the level by level treatment (the two <c>x</c> stay apart). Balanced products: the
    /// level by level treatment of a left comb of a thousand distinct factors is itself far beyond the time of a test (§37.12).
    /// </summary>
    [TestMethod]
    public void LeafBound_IsExact()
    {
        int bound = ExpressionSimplifier.MultiplicativeChainMaxLeaves;
        RunOnThread(() =>
        {
            List<Expression> at = Leaves(bound - 2), above = Leaves(bound - 1);
            Assert.AreEqual(2, PowerOfX(new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(Balanced(at, 0, at.Count))), "at the bound: merged");
            Assert.AreEqual(0, PowerOfX(new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(Balanced(above, 0, above.Count))), "above the bound: kept");
        }, 16 * 1024 * 1024, Timeout);
    }

    /// <summary>
    /// A refused chain is walked once: its cause (a call at the bottom of a comb, at its top, or a size above the bound) is recorded on
    /// the path of every multiplicative node that contains it, so the nodes the level by level treatment offers afterwards are refused by
    /// one lookup. The visits of the multiplicative walks grow linearly with the size (twice the size: at most 2.6 times the visits),
    /// where re-walking every level would be quadratic.
    /// </summary>
    /// <remarks>
    /// Mission FLATTEN-MULT-GROUPS (§40): an inert raw call (<c>Math.Sin</c>) no longer refuses its chain, which is normalized once; the
    /// refusal cause of this test is an observable call (<see cref="Observe"/>), which still refuses it, and the chain of the inert call is
    /// checked separately: its real simplification walks it linearly.
    /// </remarks>
    [TestMethod]
    public void RefusedChains_AreWalkedOnce()
    {
        Expression call = Expression.Call(typeof(ExpressionSimplifierGlobalMultiplicativeResourceTests).GetMethod(nameof(Observe))!, Y);
        Expression inertCall = Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, Y);
        static Expression BottomCall(Expression call, int count)
        {
            Expression product = Expression.Multiply(call, X);
            for (int index = 0; index < count; index++) product = Expression.Multiply(product, Expression.Parameter(typeof(double), "p" + index));
            return Expression.Multiply(product, X);
        }

        RunOnThread(() =>
        {
            // Below the bound, a call at the bottom of a comb: every node contains it, each is refused by one lookup.
            long small = AdmissionOfEveryNode(BottomCall(call, 400)), large = AdmissionOfEveryNode(BottomCall(call, 800));
            Assert.IsTrue(large <= small * 26 / 10, $"400: {small} visits, 800: {large}");

            // A call at the top of a comb: only the root contains it. The product below it is a raw operand the root's walk proved
            // admissible, admitted with the full bound and normalized at once (mission FLATTEN-SUBCACHE, L-15 fixed): the walks of a real
            // simplification are linear (before: 12,372 visits at 100 factors, 64,622 at 200).
            long topSmall = WalkVisits(Comb(200, call)), topLarge = WalkVisits(Comb(400, call));
            Assert.IsTrue(topLarge <= topSmall * 26 / 10, $"200: {topSmall} walk visits, 400: {topLarge}");

            // An inert call at the bottom: the chain is admitted and normalized once, its walks linear.
            long inertSmall = WalkVisits(BottomCall(inertCall, 400)), inertLarge = WalkVisits(BottomCall(inertCall, 800));
            Assert.IsTrue(inertLarge <= inertSmall * 26 / 10, $"400: {inertSmall} walk visits, 800: {inertLarge}");

            long balancedSmall = AdmissionOfEveryNode(Balanced(Leaves(1500), 0, 1502)), balancedLarge = AdmissionOfEveryNode(Balanced(Leaves(3000), 0, 3002));
            Assert.IsTrue(balancedLarge <= balancedSmall * 26 / 10, $"1500: {balancedSmall} visits, 3000: {balancedLarge}");
        }, 16 * 1024 * 1024, Timeout);
    }

    /// <summary>A user method: unknown code, observable for the effect analysis, so a call of it refuses its multiplicative chain.</summary>
    /// <param name="value">The argument.</param>
    /// <returns><paramref name="value"/>.</returns>
    public static double Observe(double value) => value;

    /// <summary>The visits of the multiplicative walks of one unlimited simplification of <paramref name="tree"/>.</summary>
    /// <param name="tree">The tree.</param>
    /// <returns>The walk visits.</returns>
    private static long WalkVisits(Expression tree)
    {
        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(tree);
            return statistics.MultiplicativeWalkVisits;
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = null;
        }
    }
    /// <summary>
    /// Inside one operation, offers to the admission the root of <paramref name="tree"/>, then every multiplicative node below it in
    /// pre-order, as the level by level treatment of a refused root offers them, and returns the structural visits of all those
    /// admissions (the walks, the recordings and the lookups).
    /// </summary>
    /// <param name="tree">A multiplicative tree.</param>
    /// <returns>The structural visits.</returns>
    private static long AdmissionOfEveryNode(Expression tree)
    {
        var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited);
        return ExpressionResourceBudget.Run(ExpressionResourceLimits.Unlimited, simplifier, null, null, (simplifier, tree), static state =>
        {
            long before = ExpressionResourceBudget.StructuralVisits;
            var work = new Stack<Expression>();
            work.Push(state.tree);
            while (work.Count > 0)
            {
                Expression node = work.Pop();
                if (node is not BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } binary) continue;
                state.simplifier.FlattenAdmission(binary);
                work.Push(binary.Right);
                work.Push(binary.Left);
            }

            return ExpressionResourceBudget.StructuralVisits - before;
        });
    }

    /// <summary>
    /// A DAG of squared products (<c>s(k+1) = s(k) * s(k)</c>): below the leaf bound every path is counted (x and y keep their
    /// multiplicity, <c>2 ** k</c>); above it, the walk stops at the bound and records the shared nodes proven too large, so the
    /// admission costs a number of visits independent of the number of paths, and the simplification ends with the historical
    /// result or a controlled refusal under the default limits.
    /// </summary>
    [TestMethod]
    public void SharedProducts_AreBounded()
    {
        static Expression Squares(int levels)
        {
            Expression node = Expression.Multiply(X, Y);
            for (int level = 0; level < levels; level++) node = Expression.Multiply(node, node);
            return node;
        }

        Expression small = new ExpressionSimplifier().Simplify(Squares(8));
        Assert.AreEqual("(x ** 256) * (y ** 256)", Text(small));

        RunOnThread(() =>
        {
            foreach (int levels in new[] { 9, 12, 20, 40 })
            {
                try
                {
                    Assert.IsNotNull(new ExpressionSimplifier().Simplify(Squares(levels)));
                }
                catch (ExpressionResourceLimitException)
                {
                }
            }
        }, SmallStack, Timeout);
    }

    /// <summary>
    /// The exponents stay exact integers: a power beyond <c>2 ** 53</c>, or nested powers whose product exceeds it, keep the historical
    /// treatment, and a deep tower of squared products ends with a result or a controlled refusal on a small stack.
    /// </summary>
    [TestMethod]
    public void Exponents_AreBounded()
    {
        // Beyond 2 ** 53 the factors keep the historical treatment.
        Expression beyond = Expression.Multiply(X, Expression.Power(X, Expression.Constant(9007199254740994.0)));
        Expression simplifiedBeyond = new ExpressionSimplifier().Simplify(beyond);
        ExpressionSimplifier.MultiplicativeFlattenDisabled = true;
        try
        {
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(new ExpressionSimplifier().Simplify(beyond), simplifiedBeyond), Text(simplifiedBeyond));
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeFlattenDisabled = false;
        }

        // Nested powers whose product exceeds 2 ** 53: the inner power (2 ** 30) is distributed, the outer one is kept, and no exponent
        // beyond the bound is ever built; the result is a fixed point.
        Expression nested = Expression.Multiply(X, Expression.Power(Expression.Power(Expression.Multiply(X, Y), Expression.Constant(1073741824.0)), Expression.Constant(1073741824.0)));
        Expression simplifiedNested = new ExpressionSimplifier().Simplify(nested);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(simplifiedNested, new ExpressionSimplifier().Simplify(simplifiedNested)), Text(simplifiedNested));
        Assert.IsTrue(LargestExponent(simplifiedNested) <= 9007199254740992.0, Text(simplifiedNested));

        Expression tower = Expression.Multiply(X, Y);
        for (int level = 0; level < 3_000; level++) tower = Expression.Power(Expression.Multiply(tower, X), Expression.Constant(2.0));
        RunOnThread(() =>
        {
            try
            {
                Assert.IsNotNull(new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(tower));
            }
            catch (ExpressionResourceLimitException)
            {
            }
            catch (InsufficientExecutionStackException)
            {
            }
        }, SmallStack, Timeout);
    }

    /// <summary>
    /// A refusal raised inside the multiplicative admission or the normalization (structural or transformation budget) is the
    /// controlled refusal and leaves nothing behind: no refused chain state, no open operation, and the next simplification on the
    /// thread gives the result of a fresh one.
    /// </summary>
    [TestMethod]
    public void BudgetRefusals_LeaveNothingBehind()
    {
        Expression source = Expression.Add(
            Expression.Multiply(Expression.Power(Expression.Multiply(X, Y), Expression.Constant(2.0)), Expression.Divide(X, Y)),
            Expression.Multiply(Expression.Multiply(X, Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, Y)), X));
        string expected = Text(new ExpressionSimplifier().Simplify(source));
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
                    Assert.AreEqual(expected, Text(new ExpressionSimplifier().Simplify(source)), $"after a refusal at {budget}");
                }
            }

            Assert.IsTrue(refusals > 0, structural ? "structural budget never refused" : "transformation budget never refused");
        }
    }

    /// <summary>
    /// The admission walk charges the structural budget: the admission of a chain of n leaves costs at least its 2n - 1 nodes, and a
    /// structural budget below that is refused by the controlled exception.
    /// </summary>
    [TestMethod]
    public void AdmissionWalk_ChargesTheBudget()
    {
        Expression chain = Comb(30);
        long visits = AdmissionOfEveryNode(chain);
        Assert.IsTrue(visits >= 2 * 32 - 1, $"{visits} structural visits for 63 nodes");
        var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited);
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => ExpressionResourceBudget.Run(
            ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = 20 }, simplifier, null, null, (simplifier, chain),
            static state => state.simplifier.FlattenAdmission((BinaryExpression)state.chain)));
    }

    /// <summary>Concurrent simplifications of normalized chains on one shared instance and on fresh instances agree with a sequential one.</summary>
    [TestMethod]
    public void ConcurrentSimplifications_Agree()
    {
        Expression[] sources = Enumerable.Range(1, 16).Select(n => Comb(n, Expression.Power(Expression.Multiply(X, Y), Expression.Constant((double)n)))).ToArray();
        string[] expected = sources.Select(source => Text(new ExpressionSimplifier().Simplify(source))).ToArray();
        var shared = new ExpressionSimplifier();
        Parallel.For(0, 256, new ParallelOptions { MaxDegreeOfParallelism = 8 }, index =>
        {
            int i = index % sources.Length;
            ExpressionSimplifier simplifier = index % 2 == 0 ? shared : new ExpressionSimplifier();
            Assert.AreEqual(expected[i], Text(simplifier.Simplify(sources[i])));
        });
    }
}
