using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;
using static UtilsTest.Security.Expressions.ExpressionResourceTestTrees;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Mission NAN: the <c>NaN</c> fold modes relax the behavioral equivalence of the simplified expression (what runs when it
/// runs), never the safety of the engine while it simplifies. Under every mode, the aggressive one included: no user code is
/// executed to decide, no member of an opaque node or of an impersonating reflection object is read beyond what the default
/// reads, the input validation and the resource limits apply, and the absorbed operand's control flow cannot break compilation.
/// </summary>
[TestClass]
public class ExpressionSimplifierNaNPolicySecurityTests
{
    /// <summary>The number of executions of <see cref="Counted"/>.</summary>
    private static int _executions;

    /// <summary>A user function counting its executions.</summary>
    /// <param name="x">The argument.</param>
    /// <returns><paramref name="x"/>.</returns>
    public static double Counted(double x)
    {
        System.Threading.Interlocked.Increment(ref _executions);
        return x;
    }

    /// <summary>A constant whose equality members count their calls.</summary>
    private sealed class CountingValue
    {
        /// <summary>Gets the number of calls of <see cref="Equals(object?)"/> and <see cref="GetHashCode"/>.</summary>
        public int Calls { get; private set; }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            Calls++;
            return ReferenceEquals(this, obj);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            Calls++;
            return 1;
        }
    }

    /// <summary>Unwraps an object as a <see cref="double"/> (a user function).</summary>
    /// <param name="value">The value.</param>
    /// <returns>Zero.</returns>
    public static double FromObject(object value) => Counted(0.0);

    /// <summary>An opaque extension node recording the members read on it.</summary>
    private sealed class RecordingNode : Expression
    {
        /// <summary>Gets the members read.</summary>
        public List<string> Reads { get; } = [];

        /// <inheritdoc/>
        public override ExpressionType NodeType
        {
            get
            {
                Reads.Add(nameof(NodeType));
                return ExpressionType.Extension;
            }
        }

        /// <inheritdoc/>
        public override Type Type
        {
            get
            {
                Reads.Add(nameof(Type));
                return typeof(double);
            }
        }

        /// <inheritdoc/>
        public override bool CanReduce
        {
            get
            {
                Reads.Add(nameof(CanReduce));
                return true;
            }
        }

        /// <inheritdoc/>
        public override Expression Reduce()
        {
            Reads.Add(nameof(Reduce));
            return Expression.Call(typeof(ExpressionSimplifierNaNPolicySecurityTests).GetMethod(nameof(Counted))!, Expression.Constant(1.0));
        }

        /// <inheritdoc/>
        protected override Expression VisitChildren(ExpressionVisitor visitor)
        {
            Reads.Add(nameof(VisitChildren));
            return this;
        }
    }

    /// <summary>The three modes, with every other axis at its default.</summary>
    /// <returns>The options.</returns>
    private static ExpressionSimplifierOptions[] Modes()
        => Enum.GetValues<ExpressionNaNFoldingMode>().Select(mode => new ExpressionSimplifierOptions { NaNFoldingMode = mode, TrustPolicy = ExpressionTrustPolicy.TrustDeclarations }).ToArray();

    /// <summary>The <c>NaN</c> constant.</summary>
    private static ConstantExpression NaN => Expression.Constant(double.NaN);

    /// <summary>
    /// Folding an absorbed operand never executes it: under every mode, <c>NaN + F(…)</c>, <c>NaN * Unwrap(constant)</c> and
    /// <c>NaN - Opaque</c> run no user function during the simplification, the custom constant's equality members are not called
    /// more than by the default, the opaque node is neither reduced nor visited and its members are not read more than by the
    /// default, and the aggressive mode drops all three.
    /// </summary>
    [TestMethod]
    public void AggressiveNaN_DoesNotInvokeUserCodeDuringSimplification()
    {
        MethodInfo counted = typeof(ExpressionSimplifierNaNPolicySecurityTests).GetMethod(nameof(Counted))!;
        MethodInfo fromObject = typeof(ExpressionSimplifierNaNPolicySecurityTests).GetMethod(nameof(FromObject))!;
        int defaultReads = -1, defaultCalls = -1;
        foreach (ExpressionSimplifierOptions options in Modes())
        {
            var value = new CountingValue();
            var node = new RecordingNode();
            Expression[] sources =
            [
                Expression.Add(NaN, Expression.Call(counted, Expression.Call(counted, P))),
                Expression.Multiply(NaN, Expression.Call(fromObject, Expression.Constant(value, typeof(object)))),
                Expression.Subtract(NaN, node),
            ];
            node.Reads.Clear();
            _executions = 0;
            var simplifier = new ExpressionSimplifier { Options = options };
            Expression[] results = sources.Select(simplifier.Simplify).ToArray();
            Assert.AreEqual(0, _executions, options.ToString());
            Assert.IsFalse(node.Reads.Contains(nameof(RecordingNode.Reduce)) || node.Reads.Contains("VisitChildren"), $"{options}: {string.Join(",", node.Reads)}");
            if (options.NaNFoldingMode == ExpressionNaNFoldingMode.Conservative)
            {
                defaultReads = node.Reads.Count;
                defaultCalls = value.Calls;
            }
            else
            {
                Assert.IsTrue(node.Reads.Count <= defaultReads, $"{options}: {string.Join(",", node.Reads)}");
                Assert.IsTrue(value.Calls <= defaultCalls, options.ToString());
            }

            bool aggressive = options.NaNFoldingMode == ExpressionNaNFoldingMode.Aggressive;
            Assert.IsTrue(results.All(r => (r is ConstantExpression { Value: double d } && double.IsNaN(d)) == aggressive), $"{options}: {string.Join(" | ", results.Select(r => ExpressionTraceFormatter.Format(r)))}");
        }
    }

    /// <summary>
    /// An impersonation of a trusted function (<c>Math.Round(x, digits)</c>, partial, admissible for the mathematical mode) is unknown
    /// code: the mathematical mode keeps it, the aggressive mode drops it, neither reads more of its members than the conservative
    /// default (the preparation of the call node reads them in every mode, residual limitation L-1 of A-10), and none evaluates it.
    /// </summary>
    [TestMethod]
    public void ImpersonatedDeterministicFunction_IsNeverTrusted()
    {
        var round = new ImpersonatingMethod(typeof(Math).GetMethod(nameof(Math.Round), [typeof(double), typeof(int)])!);
        Expression source = Expression.Add(NaN, Expression.Call(round, P, Expression.Constant(2)));
        int defaultReads = -1;
        foreach (ExpressionSimplifierOptions options in Modes())
        {
            round.Trap.Reset();
            Expression simplified = new ExpressionSimplifier { Options = options }.Simplify(source);
            bool folded = simplified is ConstantExpression;
            Assert.AreEqual(options.NaNFoldingMode == ExpressionNaNFoldingMode.Aggressive, folded, options.ToString());
            Assert.AreEqual(0, round.Trap.Evaluations, options.ToString());
            if (defaultReads < 0) defaultReads = round.Trap.Calls.Count;
            else Assert.IsTrue(round.Trap.Calls.Count <= defaultReads, $"{options}: {string.Join(",", round.Trap.Calls)}");
        }
    }

    /// <summary>A declared deterministic function (for the walk of the mathematical mode).</summary>
    /// <param name="x">The argument.</param>
    /// <returns><c>x</c>.</returns>
    [Deterministic]
    public static double Declared(double x) => x;

    /// <summary>
    /// The walk of the mathematical mode is charged to the structural budget, one visit per node: on <c>NaN + S(S(… S(p)))</c>
    /// (a declared function, trusted), it costs at least two structural visits per call more than the aggressive mode, which folds
    /// the same tree without analysis (one for the ordinary analysis, one for the walk), and a limit one visit below its cost is
    /// refused.
    /// </summary>
    [TestMethod]
    public void MathematicalWalk_IsCountedInTheBudget()
    {
        MethodInfo declared = typeof(ExpressionSimplifierNaNPolicySecurityTests).GetMethod(nameof(Declared))!;
        const int depth = 20;
        Expression tree = Expression.Add(NaN, Chain(depth, e => Expression.Call(declared, e)));
        var conservative = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations };
        var mathematical = conservative with { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical };
        long unanalyzedVisits = StructuralVisits(new ExpressionSimplifier(ExpressionResourceLimits.Unlimited) { Options = conservative with { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive } }, tree);
        long mathematicalVisits = StructuralVisits(new ExpressionSimplifier(ExpressionResourceLimits.Unlimited) { Options = mathematical }, tree);
        Assert.IsTrue(mathematicalVisits >= unanalyzedVisits + 2 * depth, $"{mathematicalVisits} against {unanalyzedVisits}");
        var exact = ExpressionResourceLimits.Default with { MaxStructuralVisits = mathematicalVisits };
        Assert.IsTrue(new ExpressionSimplifier(exact) { Options = mathematical }.Simplify(tree) is ConstantExpression);
        Assert.AreEqual(ExpressionResourceLimitKind.StructuralWork, Assert.ThrowsExactly<ExpressionResourceLimitException>(
            () => new ExpressionSimplifier(exact with { MaxStructuralVisits = mathematicalVisits - 1 }) { Options = mathematical }.Simplify(tree)).Kind);
    }

    /// <summary>Measures the structural visits of one simplification.</summary>
    /// <param name="simplifier">The simplifier.</param>
    /// <param name="tree">The tree.</param>
    /// <returns>The structural visits.</returns>
    private static long StructuralVisits(ExpressionSimplifier simplifier, Expression tree)
        => ExpressionResourceBudget.Run(ExpressionResourceLimits.Unlimited, null, null, null, (simplifier, tree), static state =>
        {
            long before = ExpressionResourceBudget.StructuralVisits;
            state.simplifier.Simplify(state.tree);
            return ExpressionResourceBudget.StructuralVisits - before;
        });

    /// <summary>
    /// Review P2.2: the historical whitelist of the fold is not charged to the budget, so it stops after a constant number of
    /// visits and leaves the decision to the charged behavior analysis. <c>NaN + (x1 + x2 + … + xn)</c> folds under every mode;
    /// with 16 terms the whitelist decides alone (no analysis), with 200 terms (more nodes than the whitelist visits) the conservative
    /// and mathematical modes analyze the operand once, and the aggressive mode never does.
    /// </summary>
    [TestMethod]
    public void WhitelistFastPath_IsBoundedThenCharged()
    {
        foreach ((int terms, bool analyzed) in new[] { (16, false), (200, true) })
        {
            ParameterExpression[] parameters = Enumerable.Range(0, terms).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
            Expression sum = parameters.Skip(1).Aggregate((Expression)parameters[0], Expression.Add);
            foreach (ExpressionSimplifierOptions options in Modes())
            {
                var statistics = new SimplificationMetadataStatistics();
                ExpressionSimplifier.MetadataStatistics = statistics;
                Expression simplified;
                try
                {
                    simplified = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited) { Options = options }.Simplify(Expression.Add(NaN, sum));
                }
                finally
                {
                    ExpressionSimplifier.MetadataStatistics = null;
                }

                Assert.IsTrue(simplified is ConstantExpression, $"{terms} {options}");
                bool expected = analyzed && options.NaNFoldingMode != ExpressionNaNFoldingMode.Aggressive;
                Assert.AreEqual(expected, statistics.NaNFoldAnalyses > 0, $"{terms} {options}: {statistics.NaNFoldAnalyses} analyses");
            }
        }
    }

    /// <summary>
    /// Review P2.2: <c>NaN + Sin(d)</c> over shared arithmetic DAGs whose occurrences grow exponentially with their distinct nodes
    /// (additive <c>d + d</c>, multiplicative <c>d * (d + 1)</c>), under every mode, with the node limit lifted so that the input
    /// passes the validation: each simplification folds or ends with a controlled refusal of a visit budget or of the stack guard
    /// (on the 256 KiB stack of the test, in Debug), within the time bound, and closes its operation; with the default limits the
    /// input is refused before any fold.
    /// </summary>
    [TestMethod]
    public void SharedArithmeticDags_StayBounded()
    {
        MethodInfo sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;
        var limits = ExpressionResourceLimits.Default with { MaxNodes = long.MaxValue, MaxDepth = 100_000 };
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                foreach (bool multiplicative in new[] { false, true })
                {
                    foreach (int depth in new[] { 8, 20 })
                    {
                        Expression dag = P;
                        for (int level = 0; level < depth; level++) dag = multiplicative ? Expression.Multiply(dag, Expression.Add(dag, Expression.Constant(1.0))) : Expression.Add(dag, dag);
                        Expression source = Expression.Add(NaN, Expression.Call(sin, dag));
                        foreach (ExpressionSimplifierOptions options in Modes())
                        {
                            var watch = System.Diagnostics.Stopwatch.StartNew();
                            try
                            {
                                new ExpressionSimplifier(limits) { Options = options }.Simplify(source);
                            }
                            catch (ExpressionResourceLimitException exception)
                            {
                                // A visit budget, or the stack guard on the small stack (Debug frames are larger).
                                Assert.IsTrue(exception.Kind is ExpressionResourceLimitKind.Work or ExpressionResourceLimitKind.StructuralWork or ExpressionResourceLimitKind.Stack, $"{exception.Kind}");
                            }

                            Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(30), $"{multiplicative} {depth} {options}: {watch.Elapsed}");
                            Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
                            if (depth == 20)
                            {
                                Assert.AreEqual(ExpressionResourceLimitKind.Nodes, Assert.ThrowsExactly<ExpressionResourceLimitException>(
                                    () => new ExpressionSimplifier { Options = options }.Simplify(source)).Kind);
                            }
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromMinutes(5)));
        if (failure is not null) throw failure;
    }

    /// <summary>
    /// No mode bypasses the structural security of the operation: an input over the node limit or the depth limit is refused before
    /// any fold, a transformation budget below the cost of the absorbed operand's preparation is refused, a hostile nesting on a
    /// small stack ends with a controlled stack refusal, and the thread simplifies again afterwards.
    /// </summary>
    [TestMethod]
    public void AggressiveNaN_DoesNotBypassStructuralSecurity()
    {
        var aggressive = new ExpressionSimplifierOptions { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive };
        Expression wide = Expression.Add(NaN, Chain(400, static e => Expression.Add(e, P)));
        var nodeLimit = ExpressionResourceLimits.Default with { MaxNodes = 100 };
        Assert.AreEqual(ExpressionResourceLimitKind.Nodes, Assert.ThrowsExactly<ExpressionResourceLimitException>(
            () => new ExpressionSimplifier(nodeLimit) { Options = aggressive }.Simplify(wide)).Kind);
        var depthLimit = ExpressionResourceLimits.Default with { MaxDepth = 50 };
        Assert.AreEqual(ExpressionResourceLimitKind.Depth, Assert.ThrowsExactly<ExpressionResourceLimitException>(
            () => new ExpressionSimplifier(depthLimit) { Options = aggressive }.Simplify(wide)).Kind);
        var workLimit = ExpressionResourceLimits.Default with { MaxTransformVisits = 20 };
        Assert.AreEqual(ExpressionResourceLimitKind.Work, Assert.ThrowsExactly<ExpressionResourceLimitException>(
            () => new ExpressionSimplifier(workLimit) { Options = aggressive }.Simplify(wide)).Kind);

        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                Expression deep = Chain(100_000, static e => Expression.Add(NaN, Expression.Multiply(e, P)));
                var exception = Assert.ThrowsExactly<ExpressionResourceLimitException>(() => new ExpressionSimplifier(ExpressionResourceLimits.Unlimited) { Options = aggressive }.Simplify(deep));
                Assert.AreEqual(ExpressionResourceLimitKind.Stack, exception.Kind);
                Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
                Assert.IsTrue(new ExpressionSimplifier { Options = aggressive }.Simplify(Expression.Add(NaN, P)) is ConstantExpression);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure is not null) throw failure;
    }

    /// <summary>
    /// An absorbed operand holding control flow (a labeled block with a jump, a try/catch/finally, a conditional, a short-circuit,
    /// an invoked lambda) is dropped whole by the aggressive mode: the result compiles, returns <c>NaN</c> and runs none of it,
    /// while a non-invoked lambda or a quote in a call argument stays a value of the kept operation.
    /// </summary>
    [TestMethod]
    public void AggressiveNaN_DroppedControlFlow_StillCompiles()
    {
        MethodInfo counted = typeof(ExpressionSimplifierNaNPolicySecurityTests).GetMethod(nameof(Counted))!;
        LabelTarget label = Expression.Label(typeof(double), "end");
        ParameterExpression local = Expression.Variable(typeof(double), "v");
        Expression[] operands =
        [
            Expression.Block(typeof(double), [local], Expression.Assign(local, Expression.Call(counted, P)), Expression.Goto(label, local), Expression.Label(label, Expression.Constant(0.0))),
            Expression.TryCatchFinally(Expression.Call(counted, P), Expression.Call(counted, P), Expression.Catch(typeof(Exception), Expression.Constant(0.0))),
            Expression.Condition(Expression.AndAlso(Expression.GreaterThan(P, Expression.Constant(0.0)), Expression.LessThan(Expression.Call(counted, P), Expression.Constant(5.0))), Expression.Call(counted, P), Expression.Constant(1.0)),
            Expression.Invoke(Expression.Lambda<Func<double, double>>(Expression.Call(counted, P), P), P),
        ];
        var aggressive = new ExpressionSimplifier { Options = new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive } };
        foreach (Expression operand in operands)
        {
            foreach (Expression source in new Expression[] { Expression.Add(NaN, operand), Expression.Divide(operand, NaN) })
            {
                Expression simplified = aggressive.Simplify(source);
                Func<double, double> function = Expression.Lambda<Func<double, double>>(simplified, P).Compile();
                _executions = 0;
                Assert.IsTrue(double.IsNaN(function(1.0)), ExpressionTraceFormatter.Format(simplified));
                Assert.AreEqual(0, _executions, ExpressionTraceFormatter.Format(simplified));
                _executions = 0;
                Expression.Lambda<Func<double, double>>(source, P).Compile()(1.0);
                Assert.IsTrue(_executions > 0, "the source runs the operand");
            }
        }
    }
}
