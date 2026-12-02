using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission NAN: the recognition, the finalization and the convergence of the <c>NaN</c> fold (docs/expressions/SimplifierFlatten.md
/// §28). An operation whose result is necessarily <c>NaN</c> folds at the first call, wherever the <c>NaN</c> comes from (the
/// source, a constant fold, an aggregation, a reassociation, a node a rule rebuilt), for <see cref="double"/> and <see cref="float"/>,
/// and only for the absorbing operators.
/// </summary>
[TestClass]
[TestCategory("S5-NaN")]
public class ExpressionSimplifierNaNFoldingTests
{
    /// <summary>A free <see cref="double"/> parameter.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>A second free <see cref="double"/> parameter.</summary>
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>A third free <see cref="double"/> parameter.</summary>
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");

    /// <summary>A free <see cref="float"/> parameter.</summary>
    private static readonly ParameterExpression XF = Expression.Parameter(typeof(float), "xf");

    /// <summary>The evaluation log of <see cref="Logged"/>.</summary>
    [ThreadStatic]
    private static List<int>? _log;

    /// <summary>An unknown function that logs its tag and returns its argument.</summary>
    /// <param name="tag">The tag logged.</param>
    /// <param name="value">The value returned.</param>
    /// <returns><paramref name="value"/>.</returns>
    public static double Logged(int tag, double value)
    {
        (_log ??= []).Add(tag);
        return value;
    }

    /// <summary>Builds a call of <see cref="Logged"/>.</summary>
    /// <param name="tag">The tag.</param>
    /// <param name="value">The argument.</param>
    /// <returns>The call.</returns>
    private static Expression Log(int tag, Expression value)
        => Expression.Call(typeof(ExpressionSimplifierNaNFoldingTests).GetMethod(nameof(Logged))!, Expression.Constant(tag), value);

    /// <summary>The <see cref="double"/> <c>NaN</c> constant.</summary>
    private static ConstantExpression NaN => Expression.Constant(double.NaN);

    /// <summary>The <see cref="float"/> <c>NaN</c> constant.</summary>
    private static ConstantExpression NaNF => Expression.Constant(float.NaN);

    /// <summary><c>Math.Sin(<paramref name="x"/>)</c>.</summary>
    /// <param name="x">The argument.</param>
    /// <returns>The call.</returns>
    private static Expression Sin(Expression x) => Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, x);

    /// <summary>Simplifies with a default simplifier.</summary>
    /// <param name="e">The source.</param>
    /// <returns>The result.</returns>
    private static Expression Simplify(Expression e) => new ExpressionSimplifier().Simplify(e);

    /// <summary>Whether <paramref name="e"/> is a <c>NaN</c> constant of type <paramref name="type"/>.</summary>
    /// <param name="e">The expression.</param>
    /// <param name="type">The type.</param>
    /// <returns><see langword="true"/> for such a constant.</returns>
    private static bool IsNaN(Expression e, Type type)
        => e is ConstantExpression constant && constant.Type == type && constant.Value switch
        {
            double d => double.IsNaN(d),
            float f => float.IsNaN(f),
            _ => false,
        };

    /// <summary>Formats a tree.</summary>
    /// <param name="e">The tree.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression e) => ExpressionTraceFormatter.Format(e);

    /// <summary>
    /// A <c>NaN</c> absorbs every numeric constant, of every class (signed zeros, infinities, subnormals, extremes, other
    /// <c>NaN</c> payloads), and every parameter, through the four operators on both sides, for both types.
    /// </summary>
    [TestMethod]
    public void NaN_WithNumericOperand_Folds()
    {
        double[] doubles = [0.0, -0.0, 1.0, -1.0, double.PositiveInfinity, double.NegativeInfinity, double.Epsilon, double.MaxValue, double.MinValue, BitConverter.Int64BitsToDouble(0x7FF8_0000_0000_0042)];
        float[] floats = [0f, -0f, float.PositiveInfinity, float.NegativeInfinity, float.Epsilon, float.MaxValue];
        var operands = new List<(ConstantExpression Nan, Expression Other)>();
        operands.AddRange(doubles.Select(d => (NaN, (Expression)Expression.Constant(d))));
        operands.Add((NaN, X));
        operands.AddRange(floats.Select(f => (NaNF, (Expression)Expression.Constant(f))));
        operands.Add((NaNF, XF));
        foreach ((ConstantExpression nan, Expression other) in operands)
        {
            foreach (Func<Expression, Expression, BinaryExpression> make in new Func<Expression, Expression, BinaryExpression>[] { Expression.Add, Expression.Subtract, Expression.Multiply, Expression.Divide })
            {
                Assert.IsTrue(IsNaN(Simplify(make(nan, other)), nan.Type), $"{Text(make(nan, other))}");
                Assert.IsTrue(IsNaN(Simplify(make(other, nan)), nan.Type), $"{Text(make(other, nan))}");
            }
        }
    }

    /// <summary>
    /// Inert arithmetic, which the historical whitelist refused when it held a power, is absorbed by the default policy
    /// (mission NAN): <c>NaN + x ^ y</c>, <c>NaN * -(x ^ (y - 1))</c>, and the chains holding them.
    /// </summary>
    [TestMethod]
    public void NaN_WithInertArithmetic_Folds()
    {
        Expression power = Expression.Power(X, Y);
        Expression[] sources =
        [
            Expression.Add(NaN, power),
            Expression.Multiply(Expression.Negate(Expression.Power(X, Expression.Subtract(Y, Expression.Constant(1.0)))), NaN),
            Expression.Subtract(Expression.Add(X, power), Expression.Add(NaN, Expression.Multiply(Y, Z))),
            Expression.Divide(Expression.Add(power, NaN), Expression.Add(X, Y)),
        ];
        foreach (Expression source in sources)
        {
            Assert.IsTrue(IsNaN(Simplify(source), typeof(double)), Text(source));
        }
    }

    /// <summary>A total trusted function, nested or over inert arithmetic, is absorbed by the default policy.</summary>
    [TestMethod]
    public void NaN_WithPureIntrinsicFunction_Folds()
    {
        MethodInfo abs = typeof(Math).GetMethod(nameof(Math.Abs), [typeof(double)])!;
        Expression[] sources =
        [
            Expression.Add(NaN, Sin(X)),
            Expression.Multiply(Expression.Call(abs, Sin(Expression.Power(X, Y))), NaN),
            Expression.Subtract(Expression.Add(Sin(X), Expression.Call(abs, Y)), NaN),
            Expression.Convert(Expression.Add(NaNF, Expression.Convert(Sin(X), typeof(float))), typeof(double)),
        ];
        foreach (Expression source in sources)
        {
            Expression simplified = Simplify(source);
            Assert.IsTrue(IsNaN(simplified, typeof(double)) || simplified is UnaryExpression { Operand: ConstantExpression }, $"{Text(source)} -> {Text(simplified)}");
        }
    }

    /// <summary>
    /// A <c>NaN</c> produced by the simplification itself (a constant fold, an aggregation of constants, a product of constants)
    /// is absorbed like a source <c>NaN</c>, in the same call: <c>0/0</c>, <c>Infinity - Infinity</c>, <c>Infinity + -Infinity</c>,
    /// <c>0 * Infinity</c>, separated by other terms. (A zero next to a parameter is not such a case: <c>0 * x -&gt; 0</c> is a
    /// symbolic identity of the S3 contract, which the fold does not change.)
    /// </summary>
    [TestMethod]
    public void NaN_GeneratedByConstantFolding_Propagates()
    {
        ConstantExpression inf = Expression.Constant(double.PositiveInfinity), negInf = Expression.Constant(double.NegativeInfinity), zero = Expression.Constant(0.0);
        Expression[] sources =
        [
            Expression.Add(Expression.Divide(zero, zero), Expression.Multiply(X, Y)),
            Expression.Subtract(Expression.Add(X, inf), Expression.Add(Y, inf)),
            Expression.Add(Expression.Add(inf, Sin(X)), Expression.Add(Y, negInf)),
            Expression.Multiply(Expression.Multiply(X, Expression.Multiply(zero, inf)), Expression.Power(Y, X)),
            Expression.Multiply(Expression.Multiply(Expression.Constant(2.0), X), Expression.Multiply(Expression.Divide(zero, zero), Y)),
        ];
        foreach (Expression source in sources)
        {
            Expression simplified = Simplify(source);
            Assert.IsTrue(IsNaN(simplified, typeof(double)), $"{Text(source)} -> {Text(simplified)}");
        }

        // With an observable term, the produced NaN absorbs the inert terms of the canonicalization and keeps the call.
        Expression[] pinned =
        [
            Expression.Subtract(Expression.Add(Expression.Add(Log(1, X), inf), Y), inf),
            Expression.Multiply(Expression.Multiply(Expression.Multiply(Log(1, X), zero), Y), inf),
        ];
        foreach (Expression source in pinned)
        {
            Expression simplified = Simplify(source);
            Assert.AreEqual(1, CountNaNNodes(simplified), $"{Text(source)} -> {Text(simplified)}");
            Assert.AreEqual(1, CountCalls(simplified), Text(simplified));
            Assert.IsFalse(Text(simplified).Contains('y'), $"{Text(source)} -> {Text(simplified)}");
        }
    }

    /// <summary>
    /// The two cases of the mission are fixed points after one call: gen#983 (a reassociation, <c>SubstractionWithAddition</c>,
    /// that rebuilt <c>(NaN - 10) - R</c> and needed five calls) and gen#3391 (<c>DivisionOfDivision</c> transforming
    /// <c>NaN * x</c> inside its rule, then wrapping it, <c>fixed@2</c> under the dual convention).
    /// </summary>
    [TestMethod]
    public void NaN_ReassociatedExpression_IsFixedAfterOneCall()
    {
        ConstantExpression zero = Expression.Constant(0.0), one = Expression.Constant(1.0), two = Expression.Constant(2.0), ten = Expression.Constant(10.0);

        // gen#983: (2 * (-((0 / 0) / (2 * x)))) - ((((y + 10) + (z * x)) + ((z - 1) ** ((1 - x) / (1 / x)))) + ((0.5 * (x - 1E+300)) ** 1))
        Expression gen983 = Expression.Subtract(
            Expression.Multiply(two, Expression.Negate(Expression.Divide(Expression.Divide(zero, zero), Expression.Multiply(two, X)))),
            Expression.Add(
                Expression.Add(
                    Expression.Add(Expression.Add(Y, ten), Expression.Multiply(Z, X)),
                    Expression.Power(Expression.Subtract(Z, one), Expression.Divide(Expression.Subtract(one, X), Expression.Divide(one, X)))),
                Expression.Power(Expression.Multiply(Expression.Constant(0.5), Expression.Subtract(X, Expression.Constant(1e300))), one)));

        // gen#3391: ((x - (((10 ** 1) ** -1) * ((0 / 0) / (1 / x)))) - x) - ((y * 10) - ((0 + y) - ((x / x) - z)))
        Expression gen3391 = Expression.Subtract(
            Expression.Subtract(
                Expression.Subtract(X, Expression.Multiply(
                    Expression.Power(Expression.Power(ten, one), Expression.Constant(-1.0)),
                    Expression.Divide(Expression.Divide(zero, zero), Expression.Divide(one, X)))),
                X),
            Expression.Subtract(Expression.Multiply(Y, ten), Expression.Subtract(Expression.Add(zero, Y), Expression.Subtract(Expression.Divide(X, X), Z))));

        // The wrapper of gen#3391 alone: NaN / (1 / x) inside a sum with a call (a pinned term) and below a product.
        Expression wrapped = Expression.Multiply(Expression.Constant(0.1), Expression.Divide(NaN, Expression.Divide(one, X)));

        foreach (Expression source in new[] { gen983, gen3391, wrapped })
        {
            Expression first = Simplify(source);
            Assert.IsTrue(IsNaN(first, typeof(double)), $"{Text(source)} -> {Text(first)}");
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(first, Simplify(first)));
        }
    }

    /// <summary>
    /// A <c>NaN</c> node rebuilt after its own preparation is not mistaken for a refused fold (mission NAN, phase K): the rule
    /// <c>DivisionOfDivision</c> builds <c>NaN * x</c> that no fold has seen, and an enclosing sum with an observable term absorbs
    /// it in the same call, keeping the observable term only. The refusal of one instance is not reused by an instance of another
    /// policy within the same nested operation either.
    /// </summary>
    [TestMethod]
    public void NaN_RebuiltNode_IsNotMistakenForRefusedFold()
    {
        Expression rebuilt = Expression.Divide(NaN, Expression.Divide(Expression.Constant(1.0), X));
        Expression source = Expression.Add(Expression.Multiply(Y, rebuilt), Log(1, Z));
        Expression simplified = Simplify(source);
        Assert.AreEqual(1, CountNaNNodes(simplified), Text(simplified));
        Assert.IsTrue(simplified is BinaryExpression { NodeType: ExpressionType.Add } add && IsNaN(add.Left, typeof(double)), Text(simplified));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(simplified, Simplify(simplified)));

        _log = [];
        Assert.IsTrue(double.IsNaN(Expression.Lambda<Func<double, double, double, double>>(simplified, X, Y, Z).Compile()(1, 2, 3)));
        CollectionAssert.AreEqual(new[] { 1 }, _log);

        // A refused node recorded by the default instance is folded by an aggressive instance in the same operation.
        Expression refused = Expression.Add(NaN, Log(2, X));
        var aggressive = new ExpressionSimplifier { Options = new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive } };
        var nesting = new NestingSimplifier(aggressive, refused);
        Expression outer = nesting.Simplify(Expression.Add(Expression.Negate(Y), refused));
        Assert.IsFalse(IsNaN(outer, typeof(double)), Text(outer));
        Assert.IsTrue(nesting.Results.Count > 0 && nesting.Results.All(r => IsNaN(r, typeof(double))));
    }

    /// <summary>
    /// A prepared <c>NaN</c> operation is folded before its rules (mission NAN, phase I): <c>(x / y) / (0 / 0)</c>, where
    /// <c>DivisionOfDivision</c> used to build <c>x / (NaN * y)</c> for the next call, gives <c>NaN</c> at once for the built-in
    /// type, for every quotient shape; a derived simplifier keeps the historical order (its own rules, and the built-in ones, see the
    /// <c>NaN</c> node first).
    /// </summary>
    [TestMethod]
    public void NaN_DistributedByARule_IsFoldedFirst()
    {
        ConstantExpression zero = Expression.Constant(0.0);
        Expression nan = Expression.Divide(zero, zero);
        Expression[] sources =
        [
            Expression.Divide(Expression.Divide(X, Y), nan),
            Expression.Divide(nan, Expression.Divide(X, Y)),
            Expression.Divide(Expression.Divide(X, nan), Expression.Divide(Y, Z)),
            Expression.Multiply(Expression.Divide(X, Y), Expression.Divide(nan, Z)),
        ];
        foreach (Expression source in sources)
        {
            Expression simplified = Simplify(source);
            Assert.IsTrue(IsNaN(simplified, typeof(double)), $"{Text(source)} -> {Text(simplified)}");
        }

        var observing = new ObservingSimplifier();
        observing.Simplify(Expression.Divide(Expression.Divide(X, Y), NaN));
        Assert.IsTrue(observing.Seen.Any(e => e.Right is ConstantExpression right && IsNaN(right, typeof(double))), string.Join(", ", observing.Seen.Select(Text)));
    }

    /// <summary>
    /// A derived simplifier, which keeps the historical order of the rules and the fold, still folds at the first call a node a
    /// rule transforms and wraps (gen#3391's <c>0.1 * (NaN / (1 / x))</c>): the finalization of the kept node folds it.
    /// </summary>
    [TestMethod]
    public void NaN_FinalizedNode_IsFoldedForDerivedSimplifiers()
    {
        Expression wrapped = Expression.Multiply(Expression.Constant(0.1), Expression.Divide(NaN, Expression.Divide(Expression.Constant(1.0), X)));
        Expression simplified = new ObservingSimplifier().Simplify(wrapped);
        Assert.IsTrue(IsNaN(simplified, typeof(double)), Text(simplified));
    }

    /// <summary>
    /// A refusal is the decision of one instance: inside one operation, a conservative instance refuses <c>NaN + S(x)</c> (a
    /// declared function that may throw) and records it on the very node, then a nested mathematical instance simplifies the same
    /// node and folds it, and the reverse nesting gives each its own answer too.
    /// </summary>
    [TestMethod]
    public void NaN_RefusalRecords_AreNotShared()
    {
        MethodInfo scale = typeof(Coverage.BehaviorMethods).GetMethod(nameof(Coverage.BehaviorMethods.Scale))!;
        Expression shared = Expression.Add(NaN, Expression.Call(scale, X));
        var conservative = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations };
        var mathematical = conservative with { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical };
        Assert.IsFalse(IsNaN(new ExpressionSimplifier { Options = conservative }.Simplify(shared), typeof(double)));
        Assert.IsTrue(IsNaN(new ExpressionSimplifier { Options = mathematical }.Simplify(shared), typeof(double)));

        foreach ((ExpressionSimplifierOptions outer, ExpressionSimplifierOptions inner) in new[] { (conservative, mathematical), (mathematical, conservative) })
        {
            var nesting = new NestingSimplifier(new ExpressionSimplifier { Options = inner }, shared) { Options = outer };
            nesting.Simplify(Expression.Add(shared, Expression.Negate(Y)));
            Assert.IsTrue(nesting.Results.Count > 0, $"{outer} / {inner}");
            bool expected = inner.NaNFoldingMode == ExpressionNaNFoldingMode.Mathematical;
            Assert.IsTrue(nesting.Results.All(r => IsNaN(r, typeof(double)) == expected), $"{outer} / {inner}: {string.Join(", ", nesting.Results.Select(Text))}");
        }
    }

    /// <summary>
    /// The refusal recorded by one instance on a node is not read by another instance working on that very node: a conservative
    /// simplifier refuses <c>NaN + S(x)</c> (a declared function that may throw) and hands the kept node, from its finalization, to a
    /// nested mathematical simplifier, which folds it (a nested public operation starts with an empty metadata table, and a record
    /// is owned by its instance besides).
    /// </summary>
    [TestMethod]
    public void NaN_RefusalRecord_OfTheSameNode_IsNotShared()
    {
        MethodInfo scale = typeof(Coverage.BehaviorMethods).GetMethod(nameof(Coverage.BehaviorMethods.Scale))!;
        var conservative = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations };
        var mathematical = conservative with { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical };
        Expression source = Expression.Negate(Expression.Add(NaN, Expression.Call(scale, X)));
        foreach ((ExpressionSimplifierOptions outer, ExpressionSimplifierOptions inner) in new[] { (conservative, mathematical), (conservative, conservative) })
        {
            var handing = new HandingSimplifier(new ExpressionSimplifier { Options = inner }) { Options = outer };
            handing.Simplify(source);
            Assert.IsTrue(handing.Results.Count > 0, $"{outer} / {inner}");
            bool expected = inner.NaNFoldingMode == ExpressionNaNFoldingMode.Mathematical;
            Assert.IsTrue(handing.Results.All(r => IsNaN(r, typeof(double)) == expected), $"{outer} / {inner}: {string.Join(", ", handing.Results.Select(Text))}");
        }
    }

    /// <summary>A derived simplifier whose finalization of a negation simplifies the prepared operand with another instance.</summary>
    /// <param name="inner">The nested simplifier.</param>
    private sealed class HandingSimplifier(ExpressionSimplifier inner) : ExpressionSimplifier
    {
        /// <summary>Gets the nested results.</summary>
        public List<Expression> Results { get; } = [];

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            if (e.NodeType == ExpressionType.Negate) Results.Add(inner.Simplify(parameters[0]));
            return base.FinalizeExpression(e, parameters);
        }
    }

    /// <summary>
    /// A node a derived rule transforms and wraps is folded by its finalization: the rule returns <c>2 * T(NaN / y)</c>, and the
    /// division, kept by the finalization, folds there, so the wrapper folds at the parent.
    /// </summary>
    [TestMethod]
    public void NaN_NodeWrappedByADerivedRule_IsFoldedByTheFinalization()
    {
        Expression simplified = new WrappingSimplifier().Simplify(Expression.Negate(X));
        Assert.IsTrue(IsNaN(simplified, typeof(double)) || (simplified is UnaryExpression { Operand: ConstantExpression operand } && IsNaN(operand, typeof(double))), Text(simplified));
    }

    /// <summary>A derived simplifier whose rule on a negation of a parameter returns <c>2 * T(NaN / y)</c>.</summary>
    private sealed class WrappingSimplifier : ExpressionSimplifier
    {
        /// <summary>Wraps a transformed NaN division.</summary>
        /// <param name="e">The negation.</param>
        /// <param name="operand">Its operand.</param>
        /// <returns>The wrapped division, or <see langword="null"/>.</returns>
        [ExpressionSignature(ExpressionType.Negate)]
        public Expression Wrap(UnaryExpression e, ParameterExpression operand)
            => Expression.Multiply(Expression.Constant(2.0), TransformCore(Expression.Divide(Expression.Constant(double.NaN), Y)));
    }

    /// <summary>
    /// Review P2.3: a refusal is recorded by node reference only for the node's own operands. A derived finalization asks
    /// <c>NaN / F(x)</c> with its own operands (refused, recorded), then the same node with the prepared operands <c>NaN</c> and
    /// <c>2</c>: the second decision ignores the record of the first and folds.
    /// </summary>
    [TestMethod]
    public void NaN_RefusalRecord_DescribesTheNodesOwnOperands()
    {
        var simplifier = new SubstitutingSimplifier();
        Expression simplified = simplifier.Simplify(Expression.Divide(NaN, Log(1, X)));
        Assert.IsTrue(IsNaN(simplified, typeof(double)), Text(simplified));
        Assert.IsTrue(simplifier.FirstKept, "the node's own operands are refused first");
        Assert.IsTrue(simplifier.SecondFolded, "the decision on other operands ignores the record of the node");
    }

    /// <summary>
    /// A derived simplifier whose finalization of a division decides once with the node's operands, then with the divisor
    /// replaced by the constant <c>2</c>.
    /// </summary>
    private sealed class SubstitutingSimplifier : ExpressionSimplifier
    {
        /// <summary>Gets whether the first decision kept the node.</summary>
        public bool FirstKept { get; private set; }

        /// <summary>Gets whether the second decision, on other operands, folded the node.</summary>
        public bool SecondFolded { get; private set; }

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            if (e.NodeType != ExpressionType.Divide) return base.FinalizeExpression(e, parameters);
            FirstKept = base.FinalizeExpression(e, parameters) is not ConstantExpression;
            Expression second = base.FinalizeExpression(e, [parameters[0], Expression.Constant(2.0)]);
            SecondFolded = second is ConstantExpression;
            return second;
        }
    }

    /// <summary>
    /// Review P2.3: the refusal table keys a refusal by the pair of the node and the deciding instance, so a second instance
    /// recording a refusal for the same node neither overwrites nor reads the first instance's.
    /// </summary>
    [TestMethod]
    public void NaN_RefusalTable_KeysByNodeAndOwner()
    {
        var table = new ExpressionMetadataTable();
        Expression node = Expression.Add(NaN, X);
        object first = new(), second = new();
        table.SetNaNRefusal(node, first);
        Assert.IsTrue(table.HasNaNRefusal(node, first));
        Assert.IsFalse(table.HasNaNRefusal(node, second));
        table.SetNaNRefusal(node, second);
        Assert.IsTrue(table.HasNaNRefusal(node, first));
        Assert.IsTrue(table.HasNaNRefusal(node, second));
        Assert.IsFalse(table.HasNaNRefusal(Expression.Add(NaN, X), first), "by reference, not by structure");
    }

    /// <summary>A derived simplifier with a declining rule on divisions that records the nodes it sees.</summary>
    private sealed class ObservingSimplifier : ExpressionSimplifier
    {
        /// <summary>Gets the divisions seen.</summary>
        public List<BinaryExpression> Seen { get; } = [];

        /// <summary>Records and declines.</summary>
        /// <param name="e">The division.</param>
        /// <param name="left">The dividend.</param>
        /// <param name="right">The divisor.</param>
        /// <returns><see langword="null"/>.</returns>
        [ExpressionSignature(ExpressionType.Divide)]
        public Expression Observe(BinaryExpression e, Expression left, Expression right)
        {
            Seen.Add(e);
            return null!;
        }
    }

    /// <summary>Counts the <c>NaN</c> constants of a tree.</summary>
    /// <param name="e">The tree.</param>
    /// <returns>The count.</returns>
    private static int CountNaNNodes(Expression e)
    {
        var counter = new NaNCounter();
        counter.Visit(e);
        return counter.Count;
    }

    /// <summary>Counts the method calls of a tree.</summary>
    /// <param name="e">The tree.</param>
    /// <returns>The count.</returns>
    private static int CountCalls(Expression e)
    {
        var counter = new NaNCounter();
        counter.Visit(e);
        return counter.Calls;
    }

    /// <summary>Counts the <c>NaN</c> constants and the method calls of a tree.</summary>
    private sealed class NaNCounter : ExpressionVisitor
    {
        /// <summary>Gets the number of calls.</summary>
        public int Calls { get; private set; }

        /// <inheritdoc/>
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            Calls++;
            return base.VisitMethodCall(node);
        }

        /// <summary>Gets the count.</summary>
        public int Count { get; private set; }

        /// <inheritdoc/>
        protected override Expression VisitConstant(ConstantExpression node)
        {
            if (IsNaN(node, node.Type)) Count++;
            return node;
        }
    }

    /// <summary>A derived simplifier whose rule on negations runs another simplifier on another tree, and declines.</summary>
    /// <param name="inner">The nested simplifier.</param>
    /// <param name="innerSource">The tree it simplifies.</param>
    private sealed class NestingSimplifier(ExpressionSimplifier inner, Expression innerSource) : ExpressionSimplifier
    {
        /// <summary>Gets the nested results.</summary>
        public List<Expression> Results { get; } = [];

        /// <summary>Runs the nested simplification and declines.</summary>
        /// <param name="e">The negation.</param>
        /// <param name="operand">Its operand.</param>
        /// <returns><see langword="null"/>.</returns>
        [ExpressionSignature(ExpressionType.Negate)]
        public Expression Nest(UnaryExpression e, Expression operand)
        {
            Results.Add(inner.Simplify(innerSource));
            return null!;
        }
    }

    /// <summary>
    /// A power is never folded, in any mode: <c>NaN ^ 0</c> and <c>1 ^ NaN</c> are <c>1</c>. The simplified trees evaluate as
    /// the source does on the exceptional inputs.
    /// </summary>
    [TestMethod]
    public void NaN_PowerExceptions_ArePreserved()
    {
        foreach (ExpressionNaNFoldingMode mode in Enum.GetValues<ExpressionNaNFoldingMode>())
        {
            var simplifier = new ExpressionSimplifier { Options = new() { NaNFoldingMode = mode } };
            foreach (Expression source in new Expression[] { Expression.Power(NaN, X), Expression.Power(X, NaN), Expression.Add(Expression.Power(NaN, X), Y) })
            {
                Expression simplified = simplifier.Simplify(source);
                Assert.IsFalse(IsNaN(simplified, typeof(double)), $"{mode}: {Text(source)} -> {Text(simplified)}");
                var function = Expression.Lambda<Func<double, double, double>>(simplified, X, Y).Compile();
                var original = Expression.Lambda<Func<double, double, double>>(source, X, Y).Compile();
                foreach (double x in new[] { 0.0, 1.0, 2.0 })
                {
                    Assert.AreEqual(original(x, 0.0), function(x, 0.0), $"{mode}: {Text(source)} at {x}");
                }
            }
        }
    }

    /// <summary>
    /// The terms the conservative policy keeps keep their order, their number and their exceptions: <c>x + NaN + F(1) + y + F(2)</c>
    /// gives <c>NaN + (F(1) + F(2))</c> and evaluates <c>F(1)</c> then <c>F(2)</c>; a product keeps its factors the same way.
    /// </summary>
    [TestMethod]
    public void NaN_RefusedFold_PreservesEvaluationOrder()
    {
        Expression sum = Expression.Add(Expression.Add(Expression.Add(Expression.Add(X, NaN), Log(1, X)), Y), Log(2, X));
        Expression product = Expression.Multiply(Expression.Multiply(Expression.Multiply(Log(3, X), Y), NaN), Log(4, X));
        foreach ((Expression source, int[] expected) in new[] { (sum, new[] { 1, 2 }), (product, new[] { 3, 4 }) })
        {
            Expression simplified = Simplify(source);
            Assert.AreEqual(1, CountNaNNodes(simplified), Text(simplified));
            Assert.AreEqual(2, CountCalls(simplified), Text(simplified));
            Assert.IsFalse(Text(simplified).Contains('y'), $"the inert terms are absorbed: {Text(simplified)}");
            _log = [];
            Assert.IsTrue(double.IsNaN(Expression.Lambda<Func<double, double, double>>(simplified, X, Y).Compile()(1, 2)));
            CollectionAssert.AreEqual(expected, _log, Text(simplified));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(simplified, Simplify(simplified)), Text(simplified));
        }
    }

    /// <summary>
    /// The aggressive mode folds only the absorbing operators: a power, a remainder, a comparison, <c>Math.Min</c>/<c>Math.Max</c>,
    /// a custom operator, a lifted (nullable) operator and a <c>NaN</c> inside a function keep a <c>NaN</c>-free or non-constant
    /// result where the identity does not hold, and the unknown call is kept.
    /// </summary>
    [TestMethod]
    public void AggressiveNaN_DoesNotFoldNonAbsorbingOperators()
    {
        var aggressive = new ExpressionSimplifier { Options = new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive } };
        Expression call = Log(1, X);
        MethodInfo min = typeof(Math).GetMethod(nameof(Math.Min), [typeof(double), typeof(double)])!;
        MethodInfo custom = typeof(ExpressionSimplifierNaNFoldingTests).GetMethod(nameof(CustomAdd))!;
        ParameterExpression nullable = Expression.Parameter(typeof(double?), "n");
        Expression[] sources =
        [
            Expression.Power(NaN, call),
            Expression.Modulo(call, NaN),
            Expression.Convert(Expression.LessThan(NaN, call), typeof(double)),
            Expression.Call(min, NaN, call),
            Expression.Add(NaN, call, custom),
            Expression.Convert(Expression.Add(Expression.Convert(NaN, typeof(double?)), Expression.Convert(call, typeof(double?))), typeof(double)),
        ];
        foreach (Expression source in sources)
        {
            Expression simplified = aggressive.Simplify(source);
            Assert.IsFalse(simplified is ConstantExpression, $"{Text(source)} -> {Text(simplified)}");
            StringAssert.Contains(Text(simplified), "Logged", Text(simplified));
        }
    }

    /// <summary>A user addition used as a custom operator: absorbs nothing.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>Zero.</returns>
    public static double CustomAdd(double left, double right) => 0.0;

    /// <summary>
    /// <see cref="ExpressionSimplifierOptions.NaNFoldingMode"/> is read by the <c>NaN</c> fold alone: an instance whose options
    /// differ from the default by that property only keeps the historical rule admission (<c>F() * 0</c>, <c>F() + 0</c> and
    /// <c>0 / F()</c> keep the call exactly as the default does), while a change of another axis runs the audited rules.
    /// </summary>
    [TestMethod]
    public void NaNFoldingMode_DoesNotChangeOtherRuleAdmissions()
    {
        Expression call = Log(1, X);
        Expression[] sources =
        [
            Expression.Multiply(call, Expression.Constant(0.0)),
            Expression.Add(call, Expression.Constant(0.0)),
            Expression.Divide(Expression.Constant(0.0), call),
            Expression.Multiply(Expression.Constant(1.0), call),
        ];
        foreach (ExpressionNaNFoldingMode mode in Enum.GetValues<ExpressionNaNFoldingMode>())
        {
            var simplifier = new ExpressionSimplifier { Options = new() { NaNFoldingMode = mode } };
            Assert.IsTrue(simplifier.UsesHistoricalAdmission, mode.ToString());
            foreach (Expression source in sources)
            {
                Assert.AreEqual(Text(Simplify(source)), Text(simplifier.Simplify(source)), $"{mode}: {Text(source)}");
            }
        }

        Assert.IsFalse(new ExpressionSimplifier { Options = new() { AggressiveSimplification = true, NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive } }.UsesHistoricalAdmission);
    }

    /// <summary>
    /// The option is validated by its <c>init</c> accessor (a <c>with</c> expression included), takes part in the record's equality
    /// and hash, and defaults to <see cref="ExpressionNaNFoldingMode.Conservative"/>.
    /// </summary>
    [TestMethod]
    public void InvalidNaNFoldingMode_IsRejected()
    {
        Assert.AreEqual(ExpressionNaNFoldingMode.Conservative, ExpressionSimplifierOptions.Default.NaNFoldingMode);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpressionSimplifierOptions { NaNFoldingMode = (ExpressionNaNFoldingMode)3 });
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ExpressionSimplifierOptions.Default with { NaNFoldingMode = (ExpressionNaNFoldingMode)(-1) });
        var aggressive = new ExpressionSimplifierOptions { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive };
        Assert.AreNotEqual(ExpressionSimplifierOptions.Default, aggressive);
        Assert.AreEqual(aggressive, ExpressionSimplifierOptions.Default with { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive });
        Assert.AreEqual(aggressive.GetHashCode(), (ExpressionSimplifierOptions.Default with { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive }).GetHashCode());
        Assert.AreEqual(ExpressionSimplifierOptions.Default, aggressive with { NaNFoldingMode = ExpressionNaNFoldingMode.Conservative });
    }

    /// <summary>
    /// Instances of different modes are isolated: concurrent simplifications of one tree on many threads, alternating the three
    /// modes, each give the result of their own mode, and the comparer keeps the default.
    /// </summary>
    [TestMethod]
    public void NaN_Policies_AreIsolated()
    {
        Expression source = Expression.Add(NaN, Expression.Multiply(Log(1, X), Expression.Add(NaN, Sin(X))));
        ExpressionSimplifier[] simplifiers = Enum.GetValues<ExpressionNaNFoldingMode>().Select(mode => new ExpressionSimplifier { Options = new() { NaNFoldingMode = mode } }).ToArray();
        string[] expected = simplifiers.Select(s => Text(s.Simplify(source))).ToArray();
        Assert.IsFalse(IsNaN(simplifiers[0].Simplify(source), typeof(double)));
        Assert.IsTrue(IsNaN(simplifiers[2].Simplify(source), typeof(double)));

        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        System.Threading.Tasks.Parallel.For(0, 96, index =>
        {
            string actual = Text(simplifiers[index % 3].Simplify(source));
            if (actual != expected[index % 3]) failures.Enqueue($"{index}: {actual}");
        });
        Assert.IsTrue(failures.IsEmpty, string.Join("; ", failures));
        Assert.IsFalse(ExpressionComparer.Default.Equals(source, NaN));
    }

    /// <summary>
    /// The comparer simplifies with the default policy whatever instance ran before (mission NAN, phase L): <c>NaN + F(x)</c> never
    /// equals <c>NaN</c> for it, even right after an aggressive instance folded it, while the conservative folds of the default
    /// (<c>NaN + x ^ y</c>) are part of its equality and hash; the S5 P16 reuse of its forms inside a factoring gives the same result
    /// under every mode.
    /// </summary>
    [TestMethod]
    public void NaN_ComparerReuse_RespectsPolicy()
    {
        Expression refused = Expression.Add(NaN, Log(1, X));
        Expression inert = Expression.Add(NaN, Expression.Power(X, Y));
        var aggressive = new ExpressionSimplifier { Options = new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive } };
        Assert.IsTrue(IsNaN(aggressive.Simplify(refused), typeof(double)));
        Assert.IsFalse(ExpressionComparer.Default.Equals(refused, NaN));
        Assert.IsTrue(ExpressionComparer.Default.Equals(inert, NaN));
        Assert.AreEqual(ExpressionComparer.Default.GetHashCode(NaN), ExpressionComparer.Default.GetHashCode(inert));

        // A factoring over inert arithmetic holding NaN (the P16 reuse of the comparer's forms): one result for every mode.
        Expression factoring = Expression.Add(Expression.Multiply(X, Expression.Add(Y, Expression.Power(Z, NaN))), Expression.Multiply(X, Expression.Add(Y, Expression.Power(Z, NaN))));
        string reference = Text(Simplify(factoring));
        foreach (ExpressionNaNFoldingMode mode in Enum.GetValues<ExpressionNaNFoldingMode>())
        {
            Assert.AreEqual(reference, Text(new ExpressionSimplifier { Options = new() { NaNFoldingMode = mode } }.Simplify(factoring)), mode.ToString());
        }
    }
}
