using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Mission OCE (<c>docs/expressions/OpaqueConstantEqualityArchitecture.md</c>): the hostile-code invariants of the comparisons of
/// opaque constants on <c>master</c>, which any comparison architecture must keep. The simplifier never calls the
/// <see cref="object.GetHashCode"/> of a constant value (its groupings and keys hash values by identity), so a hostile hash can
/// neither throw out of a simplification nor observe it; the public hash propagates the exception of a hostile hash and returns no
/// fallback; the exception of a hostile <see cref="object.Equals(object?)"/> reached by a rule propagates out of the simplification,
/// unchanged, and leaves the thread able to simplify again.
/// <para>
/// Mission OCE-I: only the historical policy (the public comparer and its own simplification) still calls a value's equality, so the
/// propagation of its exception is checked there; a public simplification never calls it.
/// </para>
/// </summary>
[TestClass]
public class ExpressionOpaqueConstantEqualitySecurityTests
{
    /// <summary>The policies the invariants are checked under.</summary>
    private static readonly ExpressionSimplifierOptions[] Policies =
    [
        ExpressionSimplifierOptions.Default,
        new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations },
        new() { AggressiveSimplification = true },
        new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None },
        new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive },
    ];

    /// <summary>The allow-listed <see cref="Math.Truncate(double)"/>, the inert carrier of an opaque value.</summary>
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary>Marker exception of the hostile values.</summary>
    private sealed class HostileException(string message) : Exception(message);

    /// <summary>A value whose <see cref="GetHashCode"/> throws and counts its calls; its equality is reference identity.</summary>
    private sealed class HostileHash
    {
        /// <summary>Gets the number of hash calls.</summary>
        public int HashCalls { get; private set; }

        /// <inheritdoc/>
        public override bool Equals(object? obj) => ReferenceEquals(this, obj);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            HashCalls++;
            throw new HostileException("hash");
        }
    }

    /// <summary>A value whose <see cref="Equals(object?)"/> throws.</summary>
    private sealed class HostileEquals
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj) => throw new HostileException("equals");

        /// <inheritdoc/>
        public override int GetHashCode() => 1;
    }

    /// <summary>The inert term <c>coefficient * Truncate((value as double?) ?? 1)</c>.</summary>
    /// <param name="coefficient">The coefficient.</param>
    /// <param name="value">The opaque value.</param>
    /// <returns>The term.</returns>
    private static Expression Term(double coefficient, object value)
        => Expression.Multiply(Expression.Constant(coefficient), Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), Expression.Constant(1.0))));

    /// <summary>The chains the invariants are checked on: subtracted and added, the first term sorting last, a shared value.</summary>
    /// <param name="values">The opaque values.</param>
    /// <returns>The chains.</returns>
    private static IEnumerable<Expression> Chains(IReadOnlyList<object> values)
    {
        Expression Chain(Func<Expression, Expression, BinaryExpression> operation, bool firstLast)
        {
            Expression result = Term(firstLast ? 100 : 2, values[0]);
            for (int i = 1; i < values.Count; i++) result = operation(result, Term(i + 2, values[i]));
            return result;
        }

        yield return Chain(Expression.Subtract, false);
        yield return Chain(Expression.Subtract, true);
        yield return Chain(Expression.Add, true);
        yield return Expression.Add(Expression.Negate(Term(3, values[0])), Chain(Expression.Subtract, true));
    }

    /// <summary>
    /// A hostile <see cref="object.GetHashCode"/> is never called by a simplification, under every policy, on chains whose opaque
    /// terms are compared, grouped and factored; the public hash calls it and propagates its exception (no fallback hash).
    /// </summary>
    [TestMethod]
    public void HostileHash_IsNeverCalledBySimplification_AndPropagatesFromThePublicHash()
    {
        HostileHash[] values = [.. Enumerable.Range(0, 5).Select(_ => new HostileHash())];
        HostileHash shared = values[1];
        object[] withShared = [values[0], shared, values[2], shared, values[3]];
        foreach (ExpressionSimplifierOptions policy in Policies)
        {
            foreach (Expression chain in Chains(values).Concat(Chains(withShared)))
            {
                _ = new ExpressionSimplifier { Options = policy }.Simplify(chain);
            }
        }

        Assert.AreEqual(0, values.Sum(value => value.HashCalls));
        Expression lone = Term(2, values[4]);
        Assert.ThrowsExactly<HostileException>(() => ExpressionComparer.Default.GetHashCode(lone));
        Assert.AreEqual(1, values[4].HashCalls);
    }

    /// <summary>
    /// The exception of a hostile <see cref="object.Equals(object?)"/> reached by a rule propagates out of the simplification of the
    /// historical policy (the simplification of the public comparer, <see cref="HistoricalComparisonPolicy"/>) under every policy, never
    /// swallowed nor translated, and the thread simplifies a plain tree afterwards with its default limits (no operation left open).
    /// The exposed shape is the one of <c>master</c>, checked exactly rather than by unwrapping every layer: the rules are invoked by
    /// reflection, so the simplification throws one <see cref="TargetInvocationException"/> (the historical invocation layer, exact
    /// type) whose inner exception is the user's own exception instance (exact type and message, no further inner exception). Any
    /// other wrapping (a resource exception, a second invocation layer, another exception type) fails.
    /// <para>
    /// Mission OCE-I: a public simplification decides its algebraic identities by reference and never calls the hostile equality,
    /// so nothing is thrown (and nothing is swallowed: the call is not made); its result keeps every term.
    /// </para>
    /// </summary>
    [TestMethod]
    public void HostileEquals_PropagatesAndLeavesNoOperationOpen()
    {
        object[] values = [.. Enumerable.Range(0, 4).Select(_ => (object)new HostileEquals())];
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        foreach (ExpressionSimplifierOptions policy in Policies)
        {
            var simplifier = new ExpressionSimplifier { Options = policy };
            Exception? caught = null;
            try
            {
                _ = HistoricalComparisonPolicy.Simplify(Chains(values).First(), policy);
            }
            catch (Exception exception)
            {
                caught = exception;
            }

            Assert.IsNotNull(caught, policy.ToString());
            Assert.AreEqual(typeof(TargetInvocationException), caught.GetType(), policy + ": the one historical invocation layer");
            Assert.IsNotInstanceOfType(caught, typeof(ExpressionResourceLimitException), policy.ToString());
            Exception? inner = caught.InnerException;
            Assert.IsNotNull(inner, policy.ToString());
            Assert.AreEqual(typeof(HostileException), inner.GetType(), policy + ": the user's exception, not translated");
            Assert.AreEqual("equals", inner.Message, policy.ToString());
            Assert.IsNull(inner.InnerException, policy + ": depth 2 exactly");
            Assert.IsFalse(ExpressionResourceBudget.IsActive, policy.ToString());
            Assert.AreEqual("0", simplifier.Simplify(Expression.Subtract(Expression.Multiply(Expression.Constant(2.0), x), Expression.Multiply(Expression.Constant(2.0), x))).ToString());

            foreach (Expression chain in Chains(values))
            {
                Expression simplified = simplifier.Simplify(chain);
                Assert.AreEqual(values.Length, simplified.ToString().Split("Truncate").Length - 1, policy + ": " + simplified);
            }

            Assert.IsFalse(ExpressionResourceBudget.IsActive, policy.ToString());
        }
    }

    /// <summary>
    /// Mission OCE-I, phase R: the public comparer keeps calling the hostile equality, and its exception propagates, never replaced
    /// by an answer. Its exposed shape depends on the path that reaches the call: the final comparison of
    /// <see cref="ExpressionComparer.Equals(Expression?, Expression?)"/> calls it directly (the user's exception, bare), while a rule of
    /// the comparer's own preliminary simplification calls it through the reflective invocation of the rules (one
    /// <see cref="TargetInvocationException"/> over the user's exception), exactly as the simplification of <c>master</c> did. The
    /// operation is closed afterwards and the comparer answers again.
    /// </summary>
    [TestMethod]
    public void HostileEquals_PropagatesFromThePublicComparer()
    {
        Exception direct = Assert.ThrowsExactly<HostileException>(() => ExpressionComparer.Default.Equals(Expression.Constant(new HostileEquals()), Expression.Constant(new HostileEquals())));
        Assert.AreEqual("equals", direct.Message);
        Assert.IsNull(direct.InnerException);
        Assert.IsFalse(ExpressionResourceBudget.IsActive);

        object[] values = [.. Enumerable.Range(0, 4).Select(_ => (object)new HostileEquals())];
        TargetInvocationException throughRule = Assert.ThrowsExactly<TargetInvocationException>(() => ExpressionComparer.Default.Equals(Chains(values).First(), Expression.Constant(0.0)));
        Assert.AreEqual(typeof(HostileException), throughRule.InnerException!.GetType());
        Assert.IsNull(throughRule.InnerException.InnerException);
        Assert.IsFalse(ExpressionResourceBudget.IsActive);
        Assert.IsTrue(ExpressionComparer.Default.Equals(Expression.Constant(1.0), Expression.Constant(1)));
    }
}
