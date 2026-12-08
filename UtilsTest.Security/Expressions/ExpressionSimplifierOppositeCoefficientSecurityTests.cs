using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Security invariants of the factoring of opposite coefficients (mission SIGN-P1, <c>docs/expressions/SimplifierFlatten.md</c> §33):
/// the recognition of the pair reads no extension node and no foreign reflection object beyond what the engine without it reads,
/// calls no user equality, keeps the results and exceptions of hostile inputs, costs a constant amount per pair, stays within the
/// budgets and the execution stack, and is isolated per thread and per operation.
/// </summary>
[TestClass]
public class ExpressionSimplifierOppositeCoefficientSecurityTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>Runs <paramref name="action"/> with the factoring switched off on this thread (the engine of <c>98f6ec48</c>).</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T Historical<T>(Func<T> action)
    {
        bool previous = ExpressionSimplifier.OppositeCoefficientFactoringDisabled;
        ExpressionSimplifier.OppositeCoefficientFactoringDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.OppositeCoefficientFactoringDisabled = previous;
        }
    }

    /// <summary>The pair <c>(-2 * u) + (2 * v)</c>.</summary>
    /// <param name="u">The negative factor.</param>
    /// <param name="v">The positive factor.</param>
    /// <returns>The sum.</returns>
    private static Expression Pair(Expression u, Expression v) => Expression.Add(Expression.Multiply(K(-2), u), Expression.Multiply(K(2), v));

    /// <summary>An extension node whose every member throws once armed, counting the calls.</summary>
    private sealed class ArmedExtension : Expression
    {
        /// <summary>Gets or sets whether the members throw.</summary>
        public bool Armed { get; set; }

        /// <summary>Gets the number of calls made while armed.</summary>
        public int Calls { get; private set; }

        /// <summary>Counts a call and throws when armed.</summary>
        /// <typeparam name="T">The value type.</typeparam>
        /// <param name="value">The value returned while not armed.</param>
        /// <returns><paramref name="value"/>.</returns>
        private T Hit<T>(T value)
        {
            if (!Armed) return value;
            Calls++;
            throw new InvalidOperationException("A member of an extension node was called.");
        }

        /// <inheritdoc/>
        public override ExpressionType NodeType => Hit(ExpressionType.Extension);

        /// <inheritdoc/>
        public override Type Type => Hit(typeof(double));

        /// <inheritdoc/>
        public override bool CanReduce => Hit(false);

        /// <inheritdoc/>
        public override string ToString() => Hit("extension");
    }

    /// <summary>A plain multiplication, impersonated as a user-defined operator method.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns>The product.</returns>
    public static double Times(double x, double y) => x * y;

    /// <summary>A declared deterministic operator that is not the ordinary product: half the product.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns><c>x * y / 2</c>.</returns>
    [Deterministic]
    public static double HalfTimes(double x, double y) => x * y / 2;

    /// <summary>
    /// The recognition itself refuses a pair holding an armed extension operand (either side, either product), an impersonated or
    /// custom operator, a checked or a lifted product, reading no member of the extension, calling no member of the impersonating
    /// method and reading no type through a foreign method (a factor whose computed type comes from an impersonating method is
    /// never asked for it).
    /// </summary>
    [TestMethod]
    public void Recognition_RefusesHostilePairsWithoutReadingThem()
    {
        var extension = new ArmedExtension();
        var operatorMethod = new ImpersonatingMethod(typeof(ExpressionSimplifierOppositeCoefficientSecurityTests).GetMethod(nameof(Times))!);
        var callMethod = new ImpersonatingMethod(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!);
        Expression foreignCall = Expression.Call(callMethod, X);
        Expression ordinary = Expression.Multiply(K(2), Y);
        Expression foreignProduct = Expression.Multiply(K(-2), foreignCall);
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        ParameterExpression q = Expression.Parameter(typeof(int?), "q");
        (Expression Left, Expression Right)[] hostile =
        [
            (Expression.Multiply(K(-2), extension), ordinary),
            (Expression.Multiply(extension, K(-2)), ordinary),
            (Expression.Multiply(K(-2), X), Expression.Multiply(K(2), extension)),
            (Expression.Multiply(K(-2), X), Expression.Multiply(K(2), Y, operatorMethod)),
            (Expression.Multiply(K(-2), X, operatorMethod), ordinary),
            (Expression.Multiply(K(-2), X), Expression.Multiply(K(2), Y, typeof(ExpressionSimplifierOppositeCoefficientSecurityTests).GetMethod(nameof(HalfTimes)))),
            (Expression.MultiplyChecked(Expression.Constant(-2), i), Expression.Multiply(Expression.Constant(2), i)),
            (Expression.Multiply(Expression.Constant(-2, typeof(int?)), q), Expression.Multiply(Expression.Constant(2, typeof(int?)), q)),
        ];
        extension.Armed = true;
        operatorMethod.Trap.Reset();
        operatorMethod.Trap.Armed = true;
        callMethod.Trap.Reset();
        callMethod.Trap.Armed = true;
        try
        {
            foreach ((Expression left, Expression right) in hostile)
            {
                Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(left, right));
                Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCoefficients(right, left));
            }

            // An admitted pair whose factor is a call of a foreign method: recognized, without reading that method.
            Assert.IsTrue(ExpressionSimplifier.RecognizesOppositeCoefficients(foreignProduct, ordinary));
            Assert.AreEqual(0, extension.Calls, "extension reads");
            Assert.AreEqual(0, operatorMethod.Trap.ArmedCalls + operatorMethod.Trap.TypeReads, "operator method reads");
            Assert.AreEqual(0, callMethod.Trap.ArmedCalls + callMethod.Trap.TypeReads, "call method reads");
        }
        finally
        {
            operatorMethod.Trap.Armed = false;
            callMethod.Trap.Armed = false;
            extension.Armed = false;
        }
    }

    /// <summary>
    /// The engine on hostile pairs: the reads of the extension node and of the impersonating methods, the result and the exception
    /// are those of the engine with the factoring switched off.
    /// </summary>
    [TestMethod]
    public void Engine_ReadsAndResultsAreThoseOfTheHistoricalEngine()
    {
        var extension = new ArmedExtension();
        var callMethod = new ImpersonatingMethod(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!);
        var operatorMethod = new ImpersonatingMethod(typeof(ExpressionSimplifierOppositeCoefficientSecurityTests).GetMethod(nameof(Times))!);
        Expression call = Expression.Call(callMethod, X);
        Expression[] sources =
        [
            Pair(extension, Expression.Add(K(1), X)),
            Pair(X, Expression.Add(K(1), extension)),
            Pair(call, Expression.Add(K(1), call)),
            Expression.Add(Expression.Multiply(K(-2), X, operatorMethod), Expression.Multiply(K(2), Expression.Add(K(1), X))),
            Expression.Add(Expression.Divide(A, B), Pair(X, Expression.Add(K(1), call))),
            Expression.Add(Expression.Add(Expression.Divide(A, B), Expression.Multiply(K(-2), extension)), Expression.Multiply(K(2), Expression.Add(K(1), X))),
        ];

        foreach (Expression source in sources)
        {
            (Expression? reference, Type? referenceFailure, Expression? branch, Type? branchFailure) = (null, null, null, null);
            extension.Armed = true;
            callMethod.Trap.Reset();
            callMethod.Trap.Armed = true;
            operatorMethod.Trap.Reset();
            operatorMethod.Trap.Armed = true;
            try
            {
                int before = extension.Calls;
                (reference, referenceFailure) = Historical(() => Run(source));
                int referenceExtension = extension.Calls - before;
                int referenceCall = callMethod.Trap.ArmedCalls + callMethod.Trap.TypeReads;
                int referenceOperator = operatorMethod.Trap.ArmedCalls + operatorMethod.Trap.TypeReads;
                callMethod.Trap.Reset();
                operatorMethod.Trap.Reset();
                before = extension.Calls;
                (branch, branchFailure) = Run(source);
                Assert.AreEqual(referenceExtension, extension.Calls - before, "extension reads");
                Assert.AreEqual(referenceCall, callMethod.Trap.ArmedCalls + callMethod.Trap.TypeReads, "call method reads");
                Assert.AreEqual(referenceOperator, operatorMethod.Trap.ArmedCalls + operatorMethod.Trap.TypeReads, "operator method reads");
            }
            finally
            {
                // An armed impersonating method must not stay in the framework's caches (see ExpressionFlattenResourceTests).
                callMethod.Trap.Armed = false;
                operatorMethod.Trap.Armed = false;
                extension.Armed = false;
            }

            Assert.AreEqual(referenceFailure, branchFailure, "exception");
            if (reference is not null) Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, branch), $"{Text(reference)} against {Text(branch!)}");
        }

        // Simplifies with a new simplifier and returns the result, or the type of the exception thrown.
        static (Expression? Result, Type? Failure) Run(Expression source)
        {
            try
            {
                return (new ExpressionSimplifier().Simplify(source), null);
            }
            catch (Exception exception)
            {
                return (null, exception.GetType());
            }
        }
    }

    /// <summary>Finds the smallest structural budget under which <paramref name="source"/> is simplified.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The minimal budget.</returns>
    private static long MinimalStructuralBudget(Expression source)
    {
        long low = 1, high = 1L << 26;
        while (low + 1 < high)
        {
            long middle = (low + high) / 2;
            try
            {
                new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = middle }).Simplify(source);
                high = middle;
            }
            catch (ExpressionResourceLimitException)
            {
                low = middle;
            }
        }

        return high;
    }

    /// <summary>
    /// Resources: a refused chain of pairs needs no more structural budget than the historical engine, give or take a constant
    /// factor; a product nested 2,000 levels deep as a factor is never walked for a coefficient (small stack); a shared additive DAG
    /// of 2^24 occurrences as the sum factor of both products (the F3 test collects sums) is refused cleanly by the budget; the
    /// refused instance then simplifies a small pair as a fresh one does.
    /// </summary>
    [TestMethod]
    public void Factoring_IsResourceBounded()
    {
        Expression Chain(int n)
        {
            Expression chain = Expression.Divide(A, B);
            for (int index = 0; index < n; index++)
            {
                ParameterExpression p = Expression.Parameter(typeof(double), "p" + index);
                chain = Expression.Add(chain, Pair(p, Expression.Add(K(1), Expression.Parameter(typeof(double), "r" + index))));
            }

            return chain;
        }

        Expression source = Chain(40);
        long with = MinimalStructuralBudget(source);
        long without = Historical(() => MinimalStructuralBudget(source));
        Assert.IsTrue(with <= 2 * without + 1000, $"structural budget {with} against {without}");

        Expression deep = X;
        for (int index = 0; index < 2000; index++) deep = Expression.Multiply(deep, Expression.Parameter(typeof(double), "q" + (index % 5)));
        Expression deepSource = Expression.Add(Expression.Divide(A, B), Pair(deep, Expression.Add(K(1), Y)));
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                new ExpressionSimplifier().Simplify(deepSource);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(120)), "timeout");
        Assert.IsTrue(failure is null or ExpressionResourceLimitException, failure?.ToString());

        Expression dag = Expression.Subtract(X, Y);
        for (int index = 0; index < 24; index++) dag = Expression.Add(dag, dag);
        Expression dagSource = Pair(Expression.Add(dag, A), Expression.Add(dag, B));
        var limited = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = 100_000, MaxTransformVisits = 100_000 });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => limited.Simplify(dagSource));
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());

        Expression small = Pair(X, Expression.Add(K(1), X));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(limited.Simplify(small), new ExpressionSimplifier().Simplify(small)));
        Assert.AreEqual("2", Text(limited.Simplify(small)));
    }

    /// <summary>A constant whose equality runs a callback (a re-entrant simplification) and records what it observed.</summary>
    /// <param name="callback">The callback, or <see langword="null"/>.</param>
    private sealed class ReentrantConstant(Func<string>? callback)
    {
        /// <summary>Gets the results of the callback, in order.</summary>
        public List<string> Observed { get; } = [];

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            if (callback is not null) Observed.Add(callback());
            return false;
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 0;
    }

    /// <summary>
    /// Concurrency and re-entrance: threads with and without the factoring simplify the same shared tree at the same time, each with
    /// the result of its own switch; an operation of the public comparer holding a constant with a user equality keeps the historical
    /// result (the guard of DUAL/OCE-I), and a public simplification started from that equality is algebraic and observes its
    /// thread's switch.
    /// </summary>
    [TestMethod]
    public void Factoring_IsIsolatedPerThreadAndReentrant()
    {
        Expression source = Pair(X, Expression.Add(K(1), X));
        string factored = Text(new ExpressionSimplifier().Simplify(source));
        string master = Historical(() => Text(new ExpressionSimplifier().Simplify(source)));
        Assert.AreEqual("2", factored);
        Assert.AreNotEqual(factored, master);

        var results = new string[16];
        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, index =>
        {
            bool disabled = index % 2 == 0;
            bool previous = ExpressionSimplifier.OppositeCoefficientFactoringDisabled;
            ExpressionSimplifier.OppositeCoefficientFactoringDisabled = disabled;
            try
            {
                for (int round = 0; round < 20; round++)
                {
                    string text = Text(new ExpressionSimplifier().Simplify(source));
                    if (text != (disabled ? master : factored)) results[index] = "mismatch: " + text;
                }

                results[index] ??= "ok";
            }
            finally
            {
                ExpressionSimplifier.OppositeCoefficientFactoringDisabled = previous;
            }
        });
        CollectionAssert.AreEqual(Enumerable.Repeat("ok", results.Length).ToArray(), results);

        var reentrant = new ReentrantConstant(() => Text(new ExpressionSimplifier().Simplify(source)));
        MethodInfo truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;
        Expression Carrier(object value) => Expression.Call(truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), K(1)));
        Expression outer = Expression.Add(Expression.Add(Expression.Multiply(K(-3), Carrier(reentrant)), Expression.Multiply(K(3), Carrier(new ReentrantConstant(null)))), source);
        Expression historicalOuter = HistoricalComparisonPolicy.Simplify(outer);
        int first = reentrant.Observed.Count;
        Assert.IsTrue(first > 0, "the constant was compared");
        Assert.IsTrue(reentrant.Observed.All(text => text == factored), string.Join(" | ", reentrant.Observed));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Historical(() => HistoricalComparisonPolicy.Simplify(outer)), historicalOuter), "the guarded operation keeps the historical result");
        Assert.IsTrue(reentrant.Observed.Count > first, "the constant was compared again");
        Assert.IsTrue(reentrant.Observed.Skip(first).All(text => text == master), string.Join(" | ", reentrant.Observed.Skip(first)));
        Assert.IsFalse(ExpressionSimplifier.OppositeCoefficientFactoringDisabled);
    }

    /// <summary>A value whose equality is user code.</summary>
    private sealed class UserEquality
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj) => ReferenceEquals(this, obj);

        /// <inheritdoc/>
        public override int GetHashCode() => 1;
    }

    /// <summary>Finds the smallest structural budget under which an operation of the public comparer simplifies <paramref name="source"/>.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The minimal budget.</returns>
    private static long MinimalHistoricalPolicyBudget(Expression source)
    {
        long low = 1, high = 1L << 22;
        while (low + 1 < high)
        {
            long middle = (low + high) / 2;
            try
            {
                var simplifier = new ExpressionSimplifier { JoinsRunningOperation = true };
                ExpressionResourceBudget.Run(
                    ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = middle },
                    ExpressionComparer.Default,
                    source,
                    null,
                    (Simplifier: simplifier, Expression: source),
                    static state => state.Simplifier.TransformDetached(state.Expression));
                high = middle;
            }
            catch (ExpressionResourceLimitException)
            {
                low = middle;
            }
        }

        return high;
    }

    /// <summary>
    /// Review R3: an operation that keeps the historical forms (the public comparer's, holding a value with a user equality) pays
    /// nothing for this factoring beyond the recognition: the guard is consulted before the F3 test collects sum factors, so the
    /// minimal structural budget is the one of the switched-off engine, for related and unrelated 16-term sum factors and shared
    /// factors alike.
    /// </summary>
    [TestMethod]
    public void UserCodeGuard_PrecedesEveryCollection()
    {
        MethodInfo truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;
        Expression carrier = Expression.Call(truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(new UserEquality(), typeof(object)), typeof(double?)), K(1)));
        ParameterExpression[] p = Enumerable.Range(0, 17).Select(index => Expression.Parameter(typeof(double), "p" + index)).ToArray();
        Expression Sum(int from, int count, bool negated) => p.Skip(from).Take(count).Aggregate((Expression)K(1), (sum, t) => negated ? Expression.Subtract(sum, t) : Expression.Add(sum, t));
        Expression shared = Sum(0, 15, false);
        Expression[] pairs =
        [
            Pair(Sum(0, 15, false), Sum(0, 15, true)),
            Pair(Sum(0, 15, false), Sum(1, 15, false)),
            Pair(shared, Expression.Add(shared, Y)),
            Pair(Expression.Subtract(X, Y), Expression.Subtract(Y, X)),
        ];
        foreach (Expression pair in pairs)
        {
            Expression source = Expression.Add(Expression.Call(truncate, pair), carrier);
            long with = MinimalHistoricalPolicyBudget(source);
            long without = Historical(() => MinimalHistoricalPolicyBudget(source));
            Assert.AreEqual(without, with, Text(pair));
        }
    }
}