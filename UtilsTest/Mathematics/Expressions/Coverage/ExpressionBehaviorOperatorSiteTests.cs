using System;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;

namespace UtilsTest.Mathematics.Expressions.Coverage;

/// <summary>
/// Mission NAN, review P1.3: the behavior of a node bearing a method is the method's and what its site does besides calling it.
/// A lifted conversion whose result is not nullable unwraps its operand and throws for <see langword="null"/> before the method
/// runs; a user short-circuit operator also calls <c>op_False</c>/<c>op_True</c>. Before the review the analysis classified such
/// a node by its method alone, so a policy preserving runtime exceptions could drop the unwrapping exception. Independent of the
/// <c>NaN</c> fold: these tests ask the analysis and the permissions only.
/// </summary>
[TestClass]
public class ExpressionBehaviorOperatorSiteTests
{
    /// <summary>A value type with declared deterministic operators.</summary>
    public readonly struct Meters
    {
        /// <summary>Initializes a value.</summary>
        /// <param name="value">The value.</param>
        public Meters(double value) => Value = value;

        /// <summary>Gets the value.</summary>
        public double Value { get; }

        /// <summary>A declared deterministic conversion to <see cref="double"/>.</summary>
        /// <param name="meters">The value.</param>
        [Deterministic]
        public static explicit operator double(Meters meters) => meters.Value;

        /// <summary>A declared deterministic negation.</summary>
        /// <param name="meters">The value.</param>
        /// <returns>The opposite.</returns>
        [Deterministic]
        public static Meters operator -(Meters meters) => new(-meters.Value);

        /// <summary>A declared deterministic conjunction.</summary>
        /// <param name="left">The left value.</param>
        /// <param name="right">The right value.</param>
        /// <returns>The right value when both are true.</returns>
        [Deterministic]
        public static Meters operator &(Meters left, Meters right) => left.Value != 0 ? right : left;

        /// <summary>Whether the value is false (not declared: unknown code).</summary>
        /// <param name="meters">The value.</param>
        /// <returns><see langword="true"/> for zero.</returns>
        public static bool operator false(Meters meters) => meters.Value == 0;

        /// <summary>Whether the value is true (not declared: unknown code).</summary>
        /// <param name="meters">The value.</param>
        /// <returns><see langword="true"/> for non-zero.</returns>
        public static bool operator true(Meters meters) => meters.Value != 0;
    }

    /// <summary>The declared conversion method.</summary>
    private static readonly MethodInfo ToDouble = typeof(Meters).GetMethod("op_Explicit", [typeof(Meters)])!;

    /// <summary>
    /// A lifted conversion <c>Meters? -&gt; double</c> through the declared operator may throw a runtime exception (the unwrapping),
    /// checked or not, while the same conversion of a <c>Meters</c> does not; a conversion lifted to null (<c>Meters? -&gt; double?</c>)
    /// does not either. Under <see cref="ExpressionTrustPolicy.TrustDeclarations"/> with runtime exceptions preserved, only the
    /// unwrapping one may not be discarded; without runtime preservation it may.
    /// </summary>
    [TestMethod]
    public void LiftedConversion_UnwrapsAndMayThrow()
    {
        ParameterExpression nullable = Expression.Parameter(typeof(Meters?), "m");
        ParameterExpression value = Expression.Parameter(typeof(Meters), "v");
        var trustRuntime = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, ExceptionPreservation = ExpressionExceptionPreservation.Runtime };
        var trustNoRuntime = trustRuntime with { ExceptionPreservation = ExpressionExceptionPreservation.None };
        foreach (Func<Expression, Type, MethodInfo, UnaryExpression> convert in new Func<Expression, Type, MethodInfo, UnaryExpression>[] { Expression.Convert, Expression.ConvertChecked })
        {
            UnaryExpression lifted = convert(nullable, typeof(double), ToDouble);
            Assert.IsTrue(lifted.IsLifted && !lifted.IsLiftedToNull);
            ExpressionBehavior liftedBehavior = ExpressionBehaviorAnalysis.Analyze(lifted);
            Assert.AreNotEqual(ExpressionBehaviors.None, liftedBehavior.Flags & ExpressionBehaviors.MayThrowRuntime, liftedBehavior.ToString());
            Assert.IsFalse(ExpressionBehaviorPermissions.CanDiscard(liftedBehavior, trustRuntime));
            Assert.IsTrue(ExpressionBehaviorPermissions.CanDiscard(liftedBehavior, trustNoRuntime));
            Assert.ThrowsExactly<InvalidOperationException>(() => Expression.Lambda<Func<Meters?, double>>(lifted, nullable).Compile()(null));

            UnaryExpression direct = convert(value, typeof(double), ToDouble);
            ExpressionBehavior directBehavior = ExpressionBehaviorAnalysis.Analyze(direct);
            Assert.AreEqual(ExpressionBehaviors.None, directBehavior.Flags & ExpressionBehaviors.MayThrowRuntime);
            Assert.IsTrue(ExpressionBehaviorPermissions.CanDiscard(directBehavior, trustRuntime));

            UnaryExpression liftedToNull = convert(nullable, typeof(double?), ToDouble);
            Assert.IsTrue(liftedToNull.IsLiftedToNull);
            Assert.AreEqual(ExpressionBehaviors.None, ExpressionBehaviorAnalysis.Analyze(liftedToNull).Flags & ExpressionBehaviors.MayThrowRuntime);
            Assert.IsNull(Expression.Lambda<Func<Meters?, double?>>(liftedToNull, nullable).Compile()(null));
        }

        // A lifted operator lifted to null (the negation of a Meters?) propagates null without throwing.
        UnaryExpression negation = Expression.Negate(nullable, typeof(Meters).GetMethod("op_UnaryNegation")!);
        Assert.IsTrue(negation.IsLiftedToNull);
        Assert.AreEqual(ExpressionBehaviors.None, ExpressionBehaviorAnalysis.Analyze(negation).Flags & ExpressionBehaviors.MayThrowRuntime);
    }

    /// <summary>
    /// A user short-circuit (<c>AndAlso</c> over the declared <c>&amp;</c>) also runs <c>op_False</c>, which the node does not
    /// reference: the site is unknown code under every trust policy, so it is never discarded; the same declared <c>&amp;</c> as a
    /// plain <c>And</c> is a declared call.
    /// </summary>
    [TestMethod]
    public void UserShortCircuit_IsUnknownCode()
    {
        ParameterExpression left = Expression.Parameter(typeof(Meters), "a");
        ParameterExpression right = Expression.Parameter(typeof(Meters), "b");
        MethodInfo and = typeof(Meters).GetMethod("op_BitwiseAnd")!;
        var trust = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, ExceptionPreservation = ExpressionExceptionPreservation.None };

        ExpressionBehavior shortCircuit = ExpressionBehaviorAnalysis.Analyze(Expression.AndAlso(left, right, and));
        Assert.IsFalse(shortCircuit.IsFullyAnalyzed);
        Assert.IsFalse(ExpressionBehaviorPermissions.CanDiscard(shortCircuit, trust));

        ExpressionBehavior plain = ExpressionBehaviorAnalysis.Analyze(Expression.And(left, right, and));
        Assert.IsTrue(plain.IsFullyAnalyzed);
        Assert.IsTrue(ExpressionBehaviorPermissions.CanDiscard(plain, trust));
    }
}
