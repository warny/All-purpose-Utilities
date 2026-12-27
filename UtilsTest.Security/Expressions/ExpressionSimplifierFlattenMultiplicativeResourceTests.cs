using System;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;
using static UtilsTest.Security.Expressions.ExpressionResourceTestTrees;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Resource invariants of mission FLATTEN-MULT (<c>docs/expressions/SimplifierFlatten.md</c> §36): the equal-base merge of the
/// canonical product compares a bounded number of factors, the source order of a rewritten <c>(-a) + s</c> leaves no state behind
/// after a refusal, and deep inputs of both shapes end with a result or a controlled refusal on a 256 KiB stack.
/// </summary>
[TestClass]
public class ExpressionSimplifierFlattenMultiplicativeResourceTests
{
    /// <summary>The stack size of the worker threads.</summary>
    private const int SmallStack = 256 * 1024;

    /// <summary>The maximum duration of a worker thread.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression W = Expression.Parameter(typeof(double), "w");

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>
    /// The merge compares the bases of at most <see cref="ExpressionSimplifier.EqualBaseMergeMaxFactors"/> factors (its comparisons
    /// are quadratic in the factor count): one factor above the bound, the product keeps the historical canonicalization; at the
    /// bound it is merged.
    /// </summary>
    [TestMethod]
    public void EqualBaseMerge_IsBoundedByTheFactorCount()
    {
        static Expression Product(int factors)
        {
            // The free parameters tie in the canonical order, so the two x collected last stay at the tail, where the merge reads.
            Expression product = Expression.Parameter(typeof(double), "p0");
            for (int index = 1; index < factors - 2; index++) product = Expression.Multiply(product, Expression.Parameter(typeof(double), "p" + index));
            product = Expression.Multiply(Expression.Multiply(product, X), X);
            return product;
        }

        // The tail merge serves the chains the global multiplicative normalization of mission FLATTEN-MULT-GLOBAL (§37) refuses; these
        // products are admitted by it, so the bound of the merge is checked with the normalization switched off.
        int bound = ExpressionSimplifier.EqualBaseMergeMaxFactors;
        ExpressionSimplifier.MultiplicativeFlattenDisabled = true;
        try
        {
            Assert.IsTrue(HoldsPower(new ExpressionSimplifier().Simplify(Product(bound - 1))), "below the bound: merged");
            Assert.IsTrue(HoldsPower(new ExpressionSimplifier().Simplify(Product(bound))), "at the bound: merged");
            Assert.IsFalse(HoldsPower(new ExpressionSimplifier().Simplify(Product(bound + 1))), "above the bound: kept");
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeFlattenDisabled = false;
        }

        // The global normalization merges the two x whatever the size of the product, up to its leaf bound.
        Assert.IsTrue(HoldsPower(new ExpressionSimplifier().Simplify(Product(bound + 1))), "global normalization: merged");
    }

    /// <summary>Tells whether a product holds a power node (the formatter truncates deep trees, so the tree is walked).</summary>
    /// <param name="expression">The product.</param>
    /// <returns><see langword="true"/> when one factor is a power.</returns>
    private static bool HoldsPower(Expression expression)
    {
        while (expression is BinaryExpression { NodeType: ExpressionType.Multiply } product)
        {
            if (product.Left.NodeType == ExpressionType.Power) return true;
            expression = product.Right;
        }

        return expression.NodeType == ExpressionType.Power;
    }
    /// <summary>
    /// A refusal leaves no mark of the leading subtrahend behind, wherever it stops the simplification: every transformation budget
    /// from one visit to the first sufficient one is tried, the next simplification on the same thread gives the result of a fresh
    /// thread, and some of the refusals happen while the marked difference is transformed (read from the mark at the last event
    /// traced before the refusal).
    /// </summary>
    [TestMethod]
    public void LeadingSubtrahendMark_DoesNotLeakAfterARefusal()
    {
        Expression source = Expression.Add(Expression.Subtract(Expression.Constant(0.0), X),
            Expression.Add(Expression.Subtract(Expression.Constant(0.0), Y), Expression.Divide(Z, W)));
        string expected = Text(new ExpressionSimplifier().Simplify(source));

        int refusals = 0, markedRefusals = 0;
        bool completed = false;
        for (int visits = 1; visits < 400 && !completed; visits++)
        {
            var tracer = new MarkTracer();
            try
            {
                using (ExpressionTransformTracing.Begin(tracer))
                {
                    new ExpressionSimplifier(ExpressionResourceLimits.Default with { MaxTransformVisits = visits }).Simplify(source);
                }

                completed = true;
            }
            catch (ExpressionResourceLimitException)
            {
                refusals++;
                if (tracer.MarkedAtLastEvent) markedRefusals++;
                Assert.IsNull(MarkField.GetValue(null), $"the mark after a refusal at {visits} visits");
                Assert.AreEqual(expected, Text(new ExpressionSimplifier().Simplify(source)), $"after a refusal at {visits} visits");
            }
        }

        Assert.IsTrue(completed, "a sufficient budget was expected");
        Assert.IsTrue(markedRefusals > 0, $"no refusal of {refusals} happened while the difference was marked");
    }

    /// <summary>The thread-static mark of the difference being transformed, which has no other observable state.</summary>
    private static readonly FieldInfo MarkField = typeof(ExpressionSimplifier).GetField("t_leadingSubtrahend", BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>A tracer that remembers whether a difference was marked when it received its last event before the refusal.</summary>
    private sealed class MarkTracer : IExpressionTransformTracer
    {
        /// <summary>Gets whether the mark was set at the last treatment entered.</summary>
        public bool MarkedAtLastEvent { get; private set; }

        /// <inheritdoc/>
        public void OnEvent(in ExpressionTransformEvent traceEvent)
        {
            if (traceEvent.Kind == ExpressionTransformEventKind.TransformEnter) MarkedAtLastEvent = MarkField.GetValue(null) is not null;
        }
    }

    /// <summary>
    /// Deep inputs on a 256 KiB thread without limits: a product of 3,000 factors of one base and a sum of 3,000 tied subtracted
    /// parameters ended by a quotient give a result or a controlled refusal, never a crash.
    /// </summary>
    [TestMethod]
    public void DeepInputs_EndWithAResultOrAControlledRefusal()
    {
        Expression product = X;
        for (int index = 0; index < 3_000; index++) product = Expression.Multiply(product, X);

        Expression sum = Expression.Divide(Z, W);
        for (int index = 0; index < 3_000; index++) sum = Expression.Add(Expression.Subtract(Expression.Constant(0.0), Expression.Parameter(typeof(double), "t" + index)), sum);

        foreach (Expression source in new[] { product, sum })
        {
            RunOnThread(() =>
            {
                try
                {
                    Assert.IsNotNull(new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(source));
                }
                catch (ExpressionResourceLimitException)
                {
                }
                catch (InsufficientExecutionStackException)
                {
                }
            }, SmallStack, Timeout);
        }
    }

    /// <summary>
    /// A refusal raised during the tail merge (a structural budget just too small for the keys and comparisons of the merge, or a
    /// transformation budget too small for the merged power) is the controlled resource refusal, never another exception or a
    /// partial result, and leaves nothing behind: the next simplification on the same thread gives the result of a fresh one.
    /// </summary>
    [TestMethod]
    public void TailMerge_RefusalIsControlledAndLeavesNothingBehind()
    {
        // The tail merge serves the chains the global multiplicative normalization (§37) refuses: checked with it switched off.
        ExpressionSimplifier.MultiplicativeFlattenDisabled = true;
        try
        {
            AssertTailMergeRefusals();
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeFlattenDisabled = false;
        }
    }

    /// <summary>The body of <see cref="TailMerge_RefusalIsControlledAndLeavesNothingBehind"/>, on the current thread's engine.</summary>
    private static void AssertTailMergeRefusals()
    {
        Expression source = Expression.Divide(Expression.Multiply(Y, X), Expression.Divide(Expression.Constant(3.0), Expression.Power(X, Expression.Constant(2.0))));
        string expected = Text(new ExpressionSimplifier().Simplify(source));
        Assert.AreEqual("(y * (x ** 3)) / 3", expected);

        foreach (bool structural in new[] { true, false })
        {
            int refusals = 0;
            for (long budget = 1; budget < 600; budget++)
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
                    Assert.AreEqual(expected, Text(new ExpressionSimplifier().Simplify(source)), $"after a refusal at {budget}");
                }
            }

            Assert.IsTrue(refusals > 0, structural ? "structural budget never refused" : "transformation budget never refused");
        }
    }}
