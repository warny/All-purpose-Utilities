using System;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT-GROUPS (<c>docs/expressions/FlattenArchitecture.md</c>, "Pair rules"): the generic preselection of the signature
/// rules of a flatten group for pairs of operands. The engine classifies the rules of the group's buckets from their declarations only
/// (selective, generic, unselectable), computes the fits of an operand with the parameter checks of the dispatch, never calls a custom
/// signature attribute, and dispatches a preselected pair through the shared dispatch.
/// </summary>
[TestClass]
public class ExpressionTransformerFlattenPairRulesTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly System.Reflection.MethodInfo SinMethod = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!;
    private static readonly System.Reflection.MethodInfo CosMethod = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;

    /// <summary>A custom parameter attribute that counts its constructions and its matches.</summary>
    [AttributeUsage(AttributeTargets.Parameter)]
    private sealed class CountingCallAttribute : ExpressionSignatureAttribute
    {
        /// <summary>The number of constructions.</summary>
        public static int Constructions;

        /// <summary>The number of calls of <see cref="Match"/>.</summary>
        public static int Matches;

        /// <summary>Initializes the attribute on calls.</summary>
        public CountingCallAttribute()
            : base(ExpressionType.Call)
        {
            Constructions++;
        }

        /// <inheritdoc/>
        public override bool Match(Expression e)
        {
            Matches++;
            return base.Match(e);
        }
    }

    /// <summary>A transformer with a multiplicative flatten group and selective, generic and constant rules.</summary>
    private class PairTransformer : ExpressionTransformer
    {
        /// <inheritdoc/>
        public override Expression Transform(Expression expression) => TransformCore(expression);

        /// <inheritdoc/>
        protected override Expression PrepareExpression(Expression e) => TransformCore(e);

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters) => CopyExpression(e, parameters);

        /// <summary>The flatten rule, which always declines.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Multiply, ExpressionType.Divide)]
        protected Expression? Products(Expression source, FlattenedTerm[] terms) => null;

        /// <summary>A generic rule: an unconstrained operand.</summary>
        /// <param name="e">The node.</param>
        /// <param name="left">The left operand.</param>
        /// <param name="right">The right operand.</param>
        /// <returns><see langword="null"/>.</returns>
        [ExpressionSignature(ExpressionType.Multiply)]
        protected Expression? Generic(BinaryExpression e, Expression left, Expression right) => null;

        /// <summary>A selective rule on two sines.</summary>
        /// <param name="e">The node.</param>
        /// <param name="left">A sine.</param>
        /// <param name="right">A cosine.</param>
        /// <returns>A marker constant.</returns>
        [ExpressionSignature(ExpressionType.Divide)]
        protected Expression? SinOverCos(BinaryExpression e,
            [ExpressionCallSignature(typeof(double), nameof(double.Sin))] MethodCallExpression left,
            [ExpressionCallSignature(typeof(double), nameof(double.Cos))] MethodCallExpression right) => Expression.Constant(42.0);

        /// <summary>A selective rule narrowed by node classes only.</summary>
        /// <param name="e">The node.</param>
        /// <param name="left">A constant.</param>
        /// <param name="right">A constant.</param>
        /// <returns><see langword="null"/>.</returns>
        [ExpressionSignature(ExpressionType.Multiply)]
        protected Expression? Constants(BinaryExpression e, ConstantExpression left, ConstantExpression right) => null;
    }

    /// <summary>The same with a rule constrained by a custom attribute: the preselection is not complete.</summary>
    private sealed class CustomPairTransformer : PairTransformer
    {
        /// <summary>A rule with a custom parameter attribute.</summary>
        /// <param name="e">The node.</param>
        /// <param name="left">A call.</param>
        /// <param name="right">A call.</param>
        /// <returns><see langword="null"/>.</returns>
        [ExpressionSignature(ExpressionType.Multiply)]
        protected Expression? Custom(BinaryExpression e, [CountingCall] MethodCallExpression left, MethodCallExpression right) => null;
    }

    /// <summary>The rules are classified from their declarations: selective, generic, in plan order; the preselection is complete.</summary>
    [TestMethod]
    public void Rules_AreClassifiedByTheirDeclarations()
    {
        ExpressionTransformer.FlattenPairRules rules = new PairTransformer().FlattenPairRulesOf(Expression.Multiply(A, B))!;
        Assert.IsTrue(rules.IsComplete);
        Assert.IsTrue(rules.HasSelectiveRules);
        CollectionAssert.AreEqual(new[] { "Constants" }, rules.SelectiveDirect.Select(method => method.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "SinOverCos" }, rules.SelectiveInverse.Select(method => method.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "Generic" }, rules.GenericRules.Select(method => method.Name).ToArray());
        Assert.IsNull(new PairTransformer().FlattenPairRulesOf(Expression.Add(A, B)));
    }

    /// <summary>
    /// C4: a rule constrained by a custom attribute is unselectable: the preselection is not complete, and building it neither constructs
    /// nor calls the attribute.
    /// </summary>
    [TestMethod]
    public void CustomAttributes_AreNeverCalled()
    {
        CountingCallAttribute.Constructions = 0;
        CountingCallAttribute.Matches = 0;
        var transformer = new CustomPairTransformer();
        ExpressionTransformer.FlattenPairRules rules = transformer.FlattenPairRulesOf(Expression.Multiply(A, B))!;
        Assert.IsFalse(rules.IsComplete);
        Assert.IsFalse(rules.SelectiveDirect.Any(method => method.Name == "Custom"));
        ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, transformer, null, null, rules, state =>
        {
            transformer.FlattenPairFit(state, Expression.Call(SinMethod, A), ExpressionType.Multiply, 0);
            return 0;
        });
        Assert.AreEqual(0, CountingCallAttribute.Matches);
        Assert.AreEqual(0, CountingCallAttribute.Constructions);
    }

    /// <summary>The fits of an operand are the parameter checks of the dispatch, as bit masks over the selective rules.</summary>
    [TestMethod]
    public void Fits_AreTheParameterChecks()
    {
        var transformer = new PairTransformer();
        ExpressionTransformer.FlattenPairRules rules = transformer.FlattenPairRulesOf(Expression.Multiply(A, B))!;
        Expression sin = Expression.Call(SinMethod, A), cos = Expression.Call(CosMethod, A);
        (ulong, ulong, ulong, ulong) fits = ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, transformer, null, null, 0, _ => (
            transformer.FlattenPairFit(rules, sin, ExpressionType.Divide, 0),
            transformer.FlattenPairFit(rules, sin, ExpressionType.Divide, 1),
            transformer.FlattenPairFit(rules, cos, ExpressionType.Divide, 1),
            transformer.FlattenPairFit(rules, Expression.Constant(2.0), ExpressionType.Multiply, 0)));
        Assert.AreEqual((1UL, 0UL, 1UL, 1UL), fits);

        // J1: each parameter check is charged to the structural budget (one visit per selective rule of the operator).
        long charged = ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, transformer, null, null, 0, state =>
        {
            long before = ExpressionResourceBudget.StructuralVisits;
            transformer.FlattenPairFit(rules, sin, ExpressionType.Divide, 0);
            return ExpressionResourceBudget.StructuralVisits - before;
        });
        Assert.AreEqual(rules.SelectiveInverse.Length, charged);
        Assert.ThrowsExactly<ArgumentException>(() => ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, transformer, null, null, 0,
            _ => transformer.FlattenPairFit(rules, sin, ExpressionType.Add, 0)));
    }

    /// <summary>
    /// D3: a preselected pair is dispatched through the shared dispatch (one transformation visit, the rules of the mask only); an empty
    /// mask dispatches nothing; outside an operation the call is refused.
    /// </summary>
    [TestMethod]
    public void PreselectedPairs_UseTheSharedDispatch()
    {
        var transformer = new PairTransformer();
        ExpressionTransformer.FlattenPairRules rules = transformer.FlattenPairRulesOf(Expression.Multiply(A, B))!;
        Expression sin = Expression.Call(SinMethod, A), cos = Expression.Call(CosMethod, A);
        (bool applied, Expression? result, long visits) = ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, transformer, null, null, 0, _ =>
        {
            bool ok = transformer.TryApplyFlattenPairRules(rules, ExpressionType.Divide, sin, cos, 1UL, out Expression? output);
            return (ok, output, ExpressionResourceBudget.TransformVisits);
        });
        Assert.IsTrue(applied);
        Assert.AreEqual(42.0, ((ConstantExpression)result!).Value);
        Assert.AreEqual(1, visits);

        bool none = ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, transformer, null, null, 0,
            state => transformer.TryApplyFlattenPairRules(rules, ExpressionType.Divide, sin, cos, 0UL, out _));
        Assert.IsFalse(none);
        Assert.ThrowsExactly<InvalidOperationException>(() => transformer.TryApplyFlattenPairRules(rules, ExpressionType.Divide, sin, cos, 1UL, out _));
    }

    /// <summary>A preselection belongs to one plan: another transformer type refuses it.</summary>
    [TestMethod]
    public void Preselection_BelongsToItsPlan()
    {
        ExpressionTransformer.FlattenPairRules foreign = new PairTransformer().FlattenPairRulesOf(Expression.Multiply(A, B))!;
        var other = new CustomPairTransformer();
        Assert.ThrowsExactly<ArgumentException>(() => ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, other, null, null, 0,
            _ => other.FlattenPairFit(foreign, Expression.Call(SinMethod, A), ExpressionType.Divide, 0)));
    }
}
