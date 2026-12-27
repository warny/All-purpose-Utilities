using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Security invariants of the recognitions of mission M2 (<c>docs/expressions/SimplifierFlatten.md</c> §43): the dispersed sum factors (E,
/// G) and the merge of the <c>c * (sum)</c> pairs of a factored coefficient (H) never read an extension node, never expand a shared
/// additive or multiplicative DAG (their work is bounded by a constant per chain), and leave the result unchanged past their bounds.
/// </summary>
[TestClass]
public class ExpressionSimplifierDispersedSumFactorSecurityTests
{
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");

    /// <summary>An extension node whose every member throws once armed.</summary>
    private sealed class ArmedExtension : Expression
    {
        /// <summary>Gets or sets whether the members throw.</summary>
        public bool Armed { get; set; }

        /// <summary>Throws when armed.</summary>
        /// <typeparam name="T">The value type.</typeparam>
        /// <param name="value">The value returned while not armed.</param>
        /// <returns><paramref name="value"/>.</returns>
        private T Hit<T>(T value) => Armed ? throw new InvalidOperationException("A member of an extension node was called.") : value;

        /// <inheritdoc/>
        public override ExpressionType NodeType => Hit(ExpressionType.Extension);

        /// <inheritdoc/>
        public override Type Type => Hit(typeof(double));

        /// <inheritdoc/>
        public override bool CanReduce => Hit(false);

        /// <inheritdoc/>
        public override string ToString() => Hit("extension");
    }

    /// <summary>Runs <see cref="ExpressionTransformer.FinishRefusedChain"/> on a result inside an unlimited operation of a new simplifier.</summary>
    /// <param name="result">The result of the levels.</param>
    /// <returns>The finished result and the structural visits of the operation.</returns>
    private static (Expression Result, long Visits) Finish(Expression result)
    {
        var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited);
        return ExpressionResourceBudget.Run(ExpressionResourceLimits.Unlimited, simplifier, null, null, (simplifier, result), static state =>
            (state.simplifier.FinishRefusedChain(state.result, state.result), ExpressionResourceBudget.StructuralVisits));
    }

    /// <summary>
    /// A chain holding an armed extension node, as a term, as a factor of the composite term or as a term of its sum, is never read: the
    /// recognition answers by type tests and returns the result itself.
    /// </summary>
    [TestMethod]
    public void HostileNodes_AreNeverRead()
    {
        var extension = new ArmedExtension();
        Expression quotient = Expression.Divide(Y, A);
        Expression[] results =
        [
            Expression.Add(quotient, Expression.Add(X, Expression.Add(extension, Expression.Multiply(A, Expression.Add(X, extension))))),
            Expression.Add(quotient, Expression.Add(X, Expression.Add(Y, Expression.Multiply(extension, Expression.Add(X, Y))))),
            Expression.Add(quotient, Expression.Add(extension, Expression.Multiply(A, Expression.Add(X, Y)))),
        ];
        extension.Armed = true;
        try
        {
            foreach (Expression result in results) Assert.AreSame(result, Finish(result).Result);
        }
        finally
        {
            extension.Armed = false;
        }
    }

    /// <summary>
    /// A shared additive DAG of 2^40 occurrences beside a composite term, and a composite term whose factor is a shared product of 2^40
    /// occurrences, are refused after a constant number of visits: the bounded collections never expand them.
    /// </summary>
    [TestMethod]
    public void SharedDags_AreNeverExpanded()
    {
        Expression sum = X, product = X;
        for (int level = 0; level < 40; level++)
        {
            sum = Expression.Add(sum, sum);
            product = Expression.Multiply(product, product);
        }

        Expression quotient = Expression.Divide(Y, A);
        Expression composite = Expression.Multiply(A, Expression.Add(X, Y));
        foreach (Expression result in new[]
        {
            Expression.Add(quotient, Expression.Add(sum, composite)),
            Expression.Add(quotient, Expression.Add(X, Expression.Add(Y, Expression.Multiply(product, Expression.Add(X, Y))))),
            Expression.Add(quotient, Expression.Add(X, Expression.Add(Y, Expression.Multiply(A, Expression.Add(X, sum))))),
        })
        {
            (Expression finished, long visits) = Finish(result);
            Assert.AreSame(result, finished);
            Assert.IsTrue(visits < 10_000, $"{visits} visits");
        }
    }

    /// <summary>
    /// The bounded collection of E never walks more than <c>4 * maximum</c> nodes: a chain of two terms under seventy negations is refused
    /// for sixteen terms at most, while the same chain under three negations is collected. Called directly: the levels remove the double
    /// negations before E reads a chain, so the cap is a resource bound the public simplification does not reach.
    /// </summary>
    [TestMethod]
    public void BoundedCollection_ChargesEveryNode()
    {
        MethodInfo collect = typeof(ExpressionSimplifier).GetMethod("TryCollectBoundedAdditiveTerms", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool Collect(int negations)
        {
            Expression term = X;
            for (int index = 0; index < negations; index++) term = Expression.Negate(term);
            return (bool)collect.Invoke(null, [Expression.Add(term, Y), 16, new List<(Expression Term, bool IsNegative)>()])!;
        }

        Assert.IsTrue(Collect(3));
        Assert.IsFalse(Collect(70), "seventy negations were walked");
    }
}
