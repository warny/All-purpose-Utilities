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
/// Security invariants of the dual sign convention (mission DUAL, <c>docs/expressions/SimplifierFlatten.md</c> §29): the
/// recognition of a direct coefficient never reads an extension node or a custom reflection object beyond what the engine without
/// the convention reads, never moves an observable evaluation, keeps the values, the evaluation order and the exceptions under
/// every policy, costs a constant amount per term and stays within the budgets, the execution stack and its thread.
/// </summary>
[TestClass]
public class ExpressionSimplifierDualSignConventionSecurityTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>The policies the invariants are checked under.</summary>
    private static readonly ExpressionSimplifierOptions[] Policies =
    [
        ExpressionSimplifierOptions.Default,
        new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations },
        new() { AggressiveSimplification = true },
        new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None },
        new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive },
    ];

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>Runs <paramref name="action"/> with the dual convention switched off on this thread (the engine before mission DUAL).</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T WithoutDual<T>(Func<T> action)
    {
        bool previous = ExpressionSimplifier.DualSignConventionDisabled;
        ExpressionSimplifier.DualSignConventionDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.DualSignConventionDisabled = previous;
        }
    }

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

    /// <summary>
    /// Subtracted products the recognition must refuse: an armed extension node as the factor or the coefficient, an impersonated
    /// operator method, a call of an impersonating method as the factor, checked and lifted products. The engine reads no member of
    /// the extension node and no member of the impersonating methods that the engine without the convention does not read, and its
    /// result (or exception) is that engine's.
    /// </summary>
    [TestMethod]
    public void DualConvention_RejectsHostileOperators()
    {
        var extension = new ArmedExtension();
        var callMethod = new ImpersonatingMethod(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!);
        var operatorMethod = new ImpersonatingMethod(typeof(ExpressionSimplifierDualSignConventionSecurityTests).GetMethod(nameof(Times))!);
        Expression quotient = Expression.Divide(A, B);
        Expression call = Expression.Call(callMethod, X);
        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        ParameterExpression p = Expression.Parameter(typeof(int?), "p"), q = Expression.Parameter(typeof(int?), "q");
        Expression[] sources =
        [
            Expression.Subtract(quotient, Expression.Multiply(K(2), extension)),
            Expression.Subtract(quotient, Expression.Multiply(extension, K(2))),
            Expression.Subtract(quotient, Expression.Multiply(K(2), Y, operatorMethod)),
            Expression.Subtract(quotient, Expression.Multiply(K(2), call)),
            Expression.Subtract(Expression.Subtract(quotient, Expression.Multiply(K(3), Y)), Expression.Multiply(K(2), extension)),

            // The orientation of a negated sum reads the coefficients of its terms before their effect analysis (CarriesDualSign).
            Expression.Negate(Expression.Add(quotient, Expression.Multiply(K(2), extension))),
            Expression.Negate(Expression.Add(quotient, Expression.Multiply(extension, K(2)))),
            Expression.Subtract(Expression.Negate(quotient), Expression.Multiply(extension, K(-2))),
            Expression.Negate(Expression.Add(quotient, Expression.Multiply(K(2), Y, operatorMethod))),
            Expression.Subtract(Expression.Negate(quotient), Expression.Subtract(Expression.Multiply(K(2), call), Expression.Multiply(K(-2), Y))),
            Expression.Subtract(i, Expression.MultiplyChecked(Expression.Constant(2), j)),
            Expression.Subtract(p, Expression.Multiply(Expression.Constant(2, typeof(int?)), q)),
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
                int extensionBefore = extension.Calls;
                (reference, referenceFailure) = WithoutDual(() => Run(source));
                int referenceExtensionCalls = extension.Calls - extensionBefore;
                int referenceCallReads = callMethod.Trap.ArmedCalls + callMethod.Trap.TypeReads;
                int referenceOperatorReads = operatorMethod.Trap.ArmedCalls + operatorMethod.Trap.TypeReads;
                callMethod.Trap.Reset();
                operatorMethod.Trap.Reset();
                extensionBefore = extension.Calls;
                (branch, branchFailure) = Run(source);
                Assert.AreEqual(referenceExtensionCalls, extension.Calls - extensionBefore, "extension reads");
                Assert.AreEqual(referenceCallReads, callMethod.Trap.ArmedCalls + callMethod.Trap.TypeReads, "call method reads");
                Assert.AreEqual(referenceOperatorReads, operatorMethod.Trap.ArmedCalls + operatorMethod.Trap.TypeReads, "operator method reads");
            }
            finally
            {
                // An armed impersonating method must not stay in the framework's caches (see ExpressionFlattenResourceTests).
                callMethod.Trap.Armed = false;
                operatorMethod.Trap.Armed = false;
                extension.Armed = false;
            }

            Assert.AreEqual(referenceFailure, branchFailure, "exception");
            if (reference is not null && source.Type != typeof(double)) Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, branch), "result");
        }

        // The products whose only other term is the quotient are refused as a whole: the result is the engine's without the convention.
        foreach (Expression source in sources.Take(4))
        {
            Expression reference = WithoutDual(() => new ExpressionSimplifier().Simplify(source));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, new ExpressionSimplifier().Simplify(source)), Text(source));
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

    /// <summary>
    /// The recognition itself, independently of the protections that keep hostile terms away from it on every path of the engine
    /// (C-06 pinning, the opacity refusals of the canonicalization): a checked product, a custom or impersonated operator, a lifted
    /// product and a product with an armed extension operand on either side are refused, reading no member of the extension and
    /// no member of the impersonating method but its provenance; the ordinary products are admitted.
    /// </summary>
    [TestMethod]
    public void DualConvention_RecognitionRefusesHostileProducts()
    {
        var extension = new ArmedExtension();
        var operatorMethod = new ImpersonatingMethod(typeof(ExpressionSimplifierDualSignConventionSecurityTests).GetMethod(nameof(Times))!);
        Expression left = Expression.Multiply(extension, K(2)), right = Expression.Multiply(K(2), extension);
        Expression impersonated = Expression.Multiply(K(2), Y, operatorMethod);
        Expression custom = Expression.Multiply(K(2), Y, typeof(ExpressionSimplifierDualSignConventionSecurityTests).GetMethod(nameof(HalfTimes)));
        Expression checkedProduct = Expression.MultiplyChecked(Expression.Constant(2), Expression.Parameter(typeof(int), "j"));
        Expression lifted = Expression.Multiply(Expression.Constant(2, typeof(int?)), Expression.Parameter(typeof(int?), "q"));
        extension.Armed = true;
        operatorMethod.Trap.Reset();
        operatorMethod.Trap.Armed = true;
        try
        {
            foreach (Expression hostile in new[] { left, right, impersonated, custom, checkedProduct, lifted })
            {
                Assert.IsFalse(ExpressionSimplifier.RecognizesDualCoefficient(hostile), hostile.NodeType.ToString());
            }

            Assert.AreEqual(0, extension.Calls, "extension reads");
            Assert.AreEqual(0, operatorMethod.Trap.ArmedCalls, "operator method calls");
        }
        finally
        {
            operatorMethod.Trap.Armed = false;
            extension.Armed = false;
        }

        Assert.IsTrue(ExpressionSimplifier.RecognizesDualCoefficient(Expression.Multiply(K(2), Y)));
        Assert.IsTrue(ExpressionSimplifier.RecognizesDualCoefficient(Expression.Multiply(Y, K(-6.5))));
        Assert.IsTrue(ExpressionSimplifier.RecognizesDualCoefficient(Expression.Multiply(Expression.Constant(int.MinValue + 1), Expression.Parameter(typeof(int), "i"))));
        Assert.IsFalse(ExpressionSimplifier.RecognizesDualCoefficient(Expression.Multiply(Expression.Constant(int.MinValue), Expression.Parameter(typeof(int), "i"))));
        Assert.IsFalse(ExpressionSimplifier.RecognizesDualCoefficient(Expression.Multiply(K(double.PositiveInfinity), Y)));
    }

    /// <summary>A declared deterministic operator that is not the ordinary product: half the product.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns><c>x * y / 2</c>.</returns>
    [Deterministic]
    public static double HalfTimes(double x, double y) => x * y / 2;

    /// <summary>
    /// Checked, custom (a declared deterministic operator that is not the ordinary product) and lifted products are never
    /// rewritten, under every policy, including those under which they are not pinned (trusted declarations, no exception
    /// preserved): the result is the one of the engine without the convention and computes the source's value. Under the
    /// default policy the pinning of C-06 already keeps them away from the convention; the recognition refuses them on its own.
    /// </summary>
    [TestMethod]
    public void DualConvention_NeverRewritesCheckedCustomOrLiftedProducts()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        ParameterExpression p = Expression.Parameter(typeof(int?), "p"), q = Expression.Parameter(typeof(int?), "q");
        MethodInfo halfTimes = typeof(ExpressionSimplifierDualSignConventionSecurityTests).GetMethod(nameof(HalfTimes))!;
        (LambdaExpression Source, object[] Arguments)[] cases =
        [
            (Expression.Lambda(Expression.Subtract(Expression.Divide(A, B), Expression.Multiply(K(2), Y, halfTimes)), A, B, Y), [1.5, 2.0, 3.0]),
            (Expression.Lambda(Expression.Subtract(Expression.Subtract(A, Expression.Multiply(K(3), X)), Expression.Multiply(K(2), Y, halfTimes)), A, X, Y), [1.5, 2.0, 3.0]),
            (Expression.Lambda(Expression.Subtract(i, Expression.MultiplyChecked(Expression.Constant(2), j)), i, j), [7, 11]),
            (Expression.Lambda(Expression.Subtract(Expression.Subtract(i, Expression.Multiply(Expression.Constant(3), i)), Expression.MultiplyChecked(Expression.Constant(2), j)), i, j), [7, 11]),
            (Expression.Lambda(Expression.Subtract(p, Expression.Multiply(Expression.Constant(2, typeof(int?)), q)), p, q), [7, 11]),
        ];
        ExpressionSimplifierOptions[] policies =
        [
            .. Policies,
            new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, ExceptionPreservation = ExpressionExceptionPreservation.None },
        ];
        foreach (ExpressionSimplifierOptions policy in policies)
        {
            foreach ((LambdaExpression source, object[] arguments) in cases)
            {
                var branch = (LambdaExpression)new ExpressionSimplifier { Options = policy }.Simplify(source);
                var reference = (LambdaExpression)WithoutDual(() => new ExpressionSimplifier { Options = policy }.Simplify(source));
                string checkedOrCustom = Text(source.Body);
                Assert.AreEqual(source.Compile().DynamicInvoke(arguments), branch.Compile().DynamicInvoke(arguments), $"{policy}: {checkedOrCustom} -> {Text(branch)}");

                // The checked, custom or lifted product itself is kept: the only terms the convention may move are the ordinary ones.
                foreach (Expression product in Products(reference.Body).Where(e => e.NodeType == ExpressionType.MultiplyChecked || e.Method is not null || e.IsLifted))
                {
                    Assert.IsTrue(Products(branch.Body).Any(e => ExpressionComparer.StructuralEqualsRaw(e, product)), $"{policy}: {checkedOrCustom}: {Text(product)} missing from {Text(branch)}");
                }
            }
        }

        // The binary nodes of a tree, depth first.
        static IEnumerable<BinaryExpression> Products(Expression expression)
        {
            var stack = new Stack<Expression>();
            stack.Push(expression);
            while (stack.Count > 0)
            {
                Expression node = stack.Pop();
                if (node is BinaryExpression binary)
                {
                    if (binary.NodeType is ExpressionType.Multiply or ExpressionType.MultiplyChecked) yield return binary;
                    stack.Push(binary.Left);
                    stack.Push(binary.Right);
                }
                else if (node is UnaryExpression unary)
                {
                    stack.Push(unary.Operand);
                }
            }
        }
    }

    /// <summary>Records the evaluations of the observable members.</summary>
    public static class Probe
    {
        /// <summary>Backing field of <see cref="Log"/>.</summary>
        [ThreadStatic]
        private static List<string>? t_log;

        /// <summary>Gets the evaluation log of the thread.</summary>
        public static List<string> Log => t_log ??= [];

        /// <summary>Gets an observable value (a getter with an effect).</summary>
        public static double Getter
        {
            get
            {
                Log.Add("get");
                return 3;
            }
        }

        /// <summary>An observable call.</summary>
        /// <param name="value">The value returned.</param>
        /// <returns><paramref name="value"/>.</returns>
        public static double Call(double value)
        {
            Log.Add("call " + value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return value;
        }

        /// <summary>A call that throws.</summary>
        /// <param name="value">Ignored.</param>
        /// <returns>Never.</returns>
        public static double Throw(double value)
        {
            Log.Add("throw");
            throw new InvalidOperationException("thrown");
        }

        /// <summary>A deterministic function that may throw (outside its domain).</summary>
        /// <param name="value">The argument.</param>
        /// <returns>Its square root.</returns>
        public static double Root(double value)
        {
            Log.Add("root");
            return value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : Math.Sqrt(value);
        }
    }

    /// <summary>
    /// Observable evaluations (a getter with an effect, calls, a throwing call, a function that may throw, an assignment) in
    /// subtracted products with a coefficient, next to products the convention normalizes: under every policy, the simplified tree
    /// computes the same value, logs the same evaluations in the same order and throws the same exception as its source.
    /// </summary>
    [TestMethod]
    public void DualConvention_PreservesPinnedEvaluations()
    {
        Expression getter = Expression.Property(null, typeof(Probe).GetProperty(nameof(Probe.Getter))!);
        Expression Call(double value) => Expression.Call(typeof(Probe).GetMethod(nameof(Probe.Call))!, K(value));
        Expression thrower = Expression.Call(typeof(Probe).GetMethod(nameof(Probe.Throw))!, X);
        Expression root = Expression.Call(typeof(Probe).GetMethod(nameof(Probe.Root))!, Y);
        ParameterExpression local = Expression.Variable(typeof(double), "local");
        Expression assignment = Expression.Block([local], Expression.Assign(local, Call(9)), local);
        Expression[] bodies =
        [
            Expression.Subtract(Expression.Subtract(A, Expression.Multiply(K(2), getter)), Expression.Multiply(K(3), X)),
            Expression.Subtract(Expression.Subtract(Expression.Multiply(K(2), Call(1)), Expression.Multiply(K(-3), X)), Expression.Multiply(K(4), Call(2))),
            Expression.Subtract(Expression.Multiply(K(5), X), Expression.Multiply(K(2), thrower)),
            Expression.Subtract(Expression.Subtract(Expression.Divide(A, B), Expression.Multiply(K(2), root)), Expression.Multiply(K(6), Y)),
            Expression.Subtract(Expression.Multiply(K(2), assignment), Expression.Multiply(K(7), X)),
            Expression.Negate(Expression.Subtract(Expression.Multiply(K(2), getter), Expression.Multiply(K(3), Call(3)))),
        ];
        ParameterExpression[] parameters = [A, B, X, Y];
        foreach (object[] arguments in new[] { new object[] { 1.5, 2.0, 0.5, 4.0 }, new object[] { 1.5, 2.0, 0.5, -4.0 } })
        {
            foreach (ExpressionSimplifierOptions policy in Policies)
            {
                foreach (Expression body in bodies)
                {
                    LambdaExpression source = Expression.Lambda(body, parameters);
                    LambdaExpression simplified = (LambdaExpression)new ExpressionSimplifier { Options = policy }.Simplify(source);
                    (object? sourceValue, string? sourceFailure, string sourceLog) = Evaluate(source, arguments);
                    (object? value, string? failure, string log) = Evaluate(simplified, arguments);
                    Assert.AreEqual(sourceFailure, failure, $"{policy}: {Text(body)} -> {Text(simplified)}");
                    Assert.AreEqual(sourceLog, log, $"{policy}: {Text(body)} -> {Text(simplified)}");
                    Assert.AreEqual(sourceValue, value, $"{policy}: {Text(body)} -> {Text(simplified)}");
                    Assert.AreEqual(body.Type, simplified.Body.Type);
                }
            }
        }

        // Compiles and invokes the lambda, returning its value or exception and the evaluation log of the probes.
        static (object? Value, string? Failure, string Log) Evaluate(LambdaExpression lambda, object[] arguments)
        {
            Probe.Log.Clear();
            try
            {
                object? value = lambda.Compile().DynamicInvoke(arguments);
                return (value, null, string.Join(",", Probe.Log));
            }
            catch (TargetInvocationException exception)
            {
                return (null, exception.InnerException!.GetType().Name, string.Join(",", Probe.Log));
            }
        }
    }

    /// <summary>Counts the subtracted products the convention normalized and kept during one simplification on this thread.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The counters, and the number of additive canonicalizations.</returns>
    private static (long Normalized, long Kept, long Canonicalizations) Count(Expression source)
    {
        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(source);
            return (statistics.DualNormalizedTerms, statistics.DualKeptTerms, statistics.AdditiveCanonicalizations);
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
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
    /// Resources: the recognition costs a constant amount per term (the normalizations of a chain grow linearly with its length,
    /// one per subtracted product of each canonicalization, and the structural budget of a refused chain is the one of the engine
    /// without the convention, give or take a constant factor); a product nested 2,000 levels deep is never walked for a
    /// coefficient (small stack); a shared additive DAG of 2^24 occurrences under a subtracted product is refused cleanly by the
    /// budget; a refused simplification leaves no state behind.
    /// </summary>
    [TestMethod]
    public void DualConvention_IsResourceBounded()
    {
        // Linear chains: an admitted one (parameters) and a refused one (a quotient head), 200 and 400 subtracted products.
        Expression Chain(int n, bool refused)
        {
            Expression chain = refused ? Expression.Divide(A, B) : A;
            for (int index = 0; index < n; index++) chain = Expression.Subtract(chain, Expression.Multiply(K(index + 2), Expression.Parameter(typeof(double), "p" + index)));
            return chain;
        }

        foreach (bool refused in new[] { false, true })
        {
            (long normalized200, _, long canonicalizations200) = Count(Chain(200, refused));
            (long normalized400, _, long canonicalizations400) = Count(Chain(400, refused));
            Assert.IsTrue(normalized200 > 0, "the chain is normalized");
            Assert.IsTrue(normalized400 <= 2 * normalized200 * (canonicalizations400 / (double)Math.Max(1, canonicalizations200)) + 400, $"{normalized200} -> {normalized400}");

            Expression source = Chain(200, refused);
            long with = MinimalStructuralBudget(source);
            long without = WithoutDual(() => MinimalStructuralBudget(source));
            Assert.IsTrue(with <= 2 * without + 1000, $"structural budget {with} against {without} (refused: {refused})");
        }

        // A product nested 2,000 levels deep, subtracted: the coefficient is never searched inside it, on a small stack.
        Expression deep = X;
        for (int index = 0; index < 2000; index++) deep = Expression.Multiply(deep, Expression.Parameter(typeof(double), "q" + (index % 5)));
        Expression deepSource = Expression.Subtract(Expression.Divide(A, B), Expression.Multiply(K(2), deep));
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

        // A shared additive DAG of 2^24 occurrences (25 distinct nodes) as the factor of a subtracted product: refused by the budget.
        Expression dag = Expression.Subtract(X, Y);
        for (int index = 0; index < 24; index++) dag = Expression.Add(dag, dag);
        Expression dagSource = Expression.Subtract(Expression.Divide(A, B), Expression.Multiply(K(2), dag));
        var limited = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = 100_000, MaxTransformVisits = 100_000 });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => limited.Simplify(dagSource));
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());

        // The same instance then succeeds on a small source, with the result of a fresh simplifier.
        Expression small = Expression.Subtract(Expression.Divide(A, B), Expression.Multiply(K(2), X));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(limited.Simplify(small), new ExpressionSimplifier().Simplify(small)));
    }

    /// <summary>
    /// Concurrency and re-entrance: threads with and without the convention simplify the same shared trees at the same time, each
    /// with the result of its own switch. A simplification made from user code during a simplification that can run user code
    /// belongs to that operation chain, which keeps the historical canonicalization (review P1.2): it observes the historical form
    /// whatever the switch; the same call outside any operation observes the switch of its thread.
    /// </summary>
    [TestMethod]
    public void DualConvention_IsIsolatedPerThreadAndReentrant()
    {
        Expression source = Expression.Subtract(Expression.Divide(A, B), Expression.Multiply(K(2), X));
        string dual = Text(new ExpressionSimplifier().Simplify(source));
        string master = Text(WithoutDual(() => new ExpressionSimplifier().Simplify(source)));
        Assert.AreNotEqual(dual, master);

        var results = new string[16];
        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, index =>
        {
            bool disabled = index % 2 == 0;
            bool previous = ExpressionSimplifier.DualSignConventionDisabled;
            ExpressionSimplifier.DualSignConventionDisabled = disabled;
            try
            {
                for (int round = 0; round < 20; round++)
                {
                    string text = Text(new ExpressionSimplifier().Simplify(source));
                    if (text != (disabled ? master : dual)) results[index] = "mismatch: " + text;
                }

                results[index] ??= "ok";
            }
            finally
            {
                ExpressionSimplifier.DualSignConventionDisabled = previous;
            }
        });
        CollectionAssert.AreEqual(Enumerable.Repeat("ok", results.Length).ToArray(), results);

        // Re-entrance: a constant whose Equals simplifies another tree on the same thread. Mission OCE-I: only the historical policy
        // calls that Equals, so the outer simplification runs inside an operation of the public comparer (HistoricalComparisonPolicy);
        // the nested public simplification is algebraic, its decision is linked to the enclosing one only for the categories of its
        // own policy (a value equality is not one), so it observes the form of its thread's switch, as an outermost call would. On
        // master, which shared the decision, it observed the historical form under both switches.
        var reentrant = new ReentrantConstant(() => Text(new ExpressionSimplifier().Simplify(source)));
        MethodInfo truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;
        Expression Carrier(object value) => Expression.Call(truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), K(1)));
        Expression outer = Expression.Subtract(Expression.Subtract(Expression.Multiply(K(2), Carrier(reentrant)), Expression.Multiply(K(3), Carrier(new ReentrantConstant(null)))), Expression.Multiply(K(4), X));
        HistoricalComparisonPolicy.Simplify(outer);
        int first = reentrant.Observed.Count;
        Assert.IsTrue(first > 0, "the constant was compared");
        Assert.IsTrue(reentrant.Observed.All(text => text == dual), string.Join(" | ", reentrant.Observed));
        WithoutDual(() => HistoricalComparisonPolicy.Simplify(outer));
        Assert.IsTrue(reentrant.Observed.Count > first, "the constant was compared again");
        Assert.IsTrue(reentrant.Observed.Skip(first).All(text => text == master), string.Join(" | ", reentrant.Observed.Skip(first)));
        Assert.IsFalse(ExpressionSimplifier.DualSignConventionDisabled);
    }

    /// <summary>
    /// Review P1.2: the walk that decides whether an operation can run user code is bounded and never reads an unknown node: a
    /// 100,000-deep chain (unlimited limits) is walked without exhausting the stack, a shared DAG of 2^60 occurrences in linear
    /// time, and an extension node whose every member throws is classified without any member being read.
    /// </summary>
    [TestMethod]
    public void UserCodeReach_IsBoundedAndReadsNoUnknownNode()
    {
        Exception? failure = null;
        bool deep = false;
        var thread = new Thread(() =>
        {
            try
            {
                MethodInfo truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;
                Expression user = Expression.Call(truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(new ReentrantConstant(null), typeof(object)), typeof(double?)), K(1)));
                Expression chain = user;
                for (int index = 0; index < 100_000; index++) chain = Expression.Add(chain, Expression.Multiply(K(2), Y));
                deep = ExpressionUserCodeReach.MayReachUserCode(chain);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(120)), "timeout");
        Assert.IsNull(failure, failure?.ToString());
        Assert.IsTrue(deep);

        Expression dag = Expression.Subtract(X, Y);
        for (int index = 0; index < 60; index++) dag = Expression.Add(dag, dag);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(dag));
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());

        var hostile = new ArmedExtension();
        Expression withExtension = Expression.Add(X, hostile);
        hostile.Armed = true;
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(withExtension));
        Assert.AreEqual(0, hostile.Calls);
    }

    /// <summary>A node of the shared-binding case of <see cref="UserCodeReach_SharedBindingsAreWalkedOnce"/>.</summary>
    public sealed class BindingNode
    {
        /// <summary>A value.</summary>
        public double Value;

        /// <summary>A nested node.</summary>
        public BindingNode Inner = null!;
    }

    /// <summary>
    /// Final review of PR #732, P3: member bindings hold no expression between two nesting levels, so the walk deduplicates them as
    /// it deduplicates nodes. A binding shared twice at each of 60 levels (2^60 unfolded occurrences) is walked in linear time; before
    /// the review the walk followed every occurrence (2^24 took a second). The input cannot be validated by an unfolded count under
    /// lifted limits, so this bound is the walk's own.
    /// </summary>
    [TestMethod]
    public void UserCodeReach_SharedBindingsAreWalkedOnce()
    {
        FieldInfo inner = typeof(BindingNode).GetField(nameof(BindingNode.Inner))!;
        FieldInfo value = typeof(BindingNode).GetField(nameof(BindingNode.Value))!;
        MemberBinding binding = Expression.Bind(value, Expression.Constant(1.0));
        for (int level = 0; level < 60; level++) binding = Expression.MemberBind(inner, binding, binding);
        Expression tree = Expression.MemberInit(Expression.New(typeof(BindingNode)), binding);

        // The walk runs on a background thread, so a regression fails the test instead of hanging it.
        bool? Within(Expression input)
        {
            bool? result = null;
            var thread = new Thread(() => result = ExpressionUserCodeReach.MayReachUserCode(input)) { IsBackground = true };
            thread.Start();
            return thread.Join(TimeSpan.FromSeconds(10)) ? result : null;
        }

        Assert.AreEqual(false, Within(tree), "the walk must end, in linear time");

        // The same shape with a user value at the bottom is found, as fast.
        MemberBinding user = Expression.Bind(typeof(BindingNode).GetField(nameof(BindingNode.Value))!,
            Expression.Convert(Expression.Constant(new ReentrantConstant(null), typeof(object)), typeof(double)));
        for (int level = 0; level < 60; level++) user = Expression.MemberBind(inner, user, user);
        Assert.AreEqual(true, Within(Expression.MemberInit(Expression.New(typeof(BindingNode)), user)));
    }

    /// <summary>
    /// Final review of PR #732, P2: the decision is restored with the session. An operation that may run user code and is refused by
    /// its budget leaves no decision behind: the next operation on the same thread, over a plain tree, takes the convention, and no
    /// operation runs afterwards.
    /// </summary>
    [TestMethod]
    public void UserCodeDecision_IsRestoredAfterRefusal()
    {
        MethodInfo truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;
        Expression Carrier(object item) => Expression.Call(truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(item, typeof(object)), typeof(double?)), K(1)));
        Expression opaque = X;
        for (int index = 0; index < 40; index++) opaque = Expression.Subtract(opaque, Expression.Multiply(K(index + 2), Carrier(new ReentrantConstant(null))));
        var tight = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxTransformVisits = 200 });
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => tight.Simplify(opaque));
        Assert.IsFalse(ExpressionResourceBudget.UserCodeReachable);
        Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);

        // Mission OCE-I: the guard of a value equality now belongs to the historical policy only; a refused historical operation
        // (the simplification of the public comparer, HistoricalComparisonPolicy) leaves no decision and no policy behind either.
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => HistoricalComparisonPolicy.Simplify(opaque, limits: ExpressionResourceLimits.Unlimited with { MaxTransformVisits = 200 }));
        Assert.IsFalse(ExpressionResourceBudget.UserCodeReachable);
        Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);

        Expression plain = Expression.Subtract(Expression.Divide(A, B), Expression.Multiply(K(2), X));
        StringAssert.Contains(Text(tight.Simplify(plain)), "-2 * x");
        Expression withUserEquality = Expression.Subtract(X, Expression.Multiply(K(2), Carrier(new ReentrantConstant(null))));
        StringAssert.Contains(Text(HistoricalComparisonPolicy.Simplify(withUserEquality)), "0 - (2 * ");
        StringAssert.Contains(Text(new ExpressionSimplifier().Simplify(withUserEquality)), "-2 * ");
    }

    /// <summary>
    /// Review P1.2: the user-code decision is per thread and per operation chain: threads simplifying trees with and without a
    /// constant whose comparison may call user code, at the same time, each get the form of their own input.
    /// </summary>
    [TestMethod]
    public void UserCodeGuard_IsIsolatedPerThread()
    {
        MethodInfo truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;
        Expression Carrier(object value) => Expression.Call(truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), K(1)));
        Expression Source(object value) => Expression.Subtract(Expression.Subtract(Expression.Multiply(K(100), Carrier(value)), Expression.Multiply(K(3), Carrier(value))), Expression.Multiply(K(4), X));
        // Mission OCE-I: the guard counts a value equality under the historical policy only (HistoricalComparisonPolicy, the
        // simplification of the public comparer); a public simplification of the same input takes the convention.
        string guarded = Text(HistoricalComparisonPolicy.Simplify(Source(new ReentrantConstant(null))));
        string algebraic = Text(new ExpressionSimplifier().Simplify(Source(new ReentrantConstant(null))));
        string plain = Text(new ExpressionSimplifier().Simplify(Source(new object())));
        StringAssert.Contains(guarded, "0 - (4 * x)");
        StringAssert.Contains(algebraic, "-4 * x");
        StringAssert.Contains(plain, "-4 * x");

        var results = new string[24];
        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, index =>
        {
            int kind = index % 3;
            for (int round = 0; round < 20; round++)
            {
                string text = kind switch
                {
                    0 => Text(HistoricalComparisonPolicy.Simplify(Source(new ReentrantConstant(null)))),
                    1 => Text(new ExpressionSimplifier().Simplify(Source(new ReentrantConstant(null)))),
                    _ => Text(new ExpressionSimplifier().Simplify(Source(new object()))),
                };
                string expected = kind switch { 0 => guarded, 1 => algebraic, _ => plain };
                if (text != expected) results[index] = "mismatch: " + text;
            }

            results[index] ??= "ok";
        });
        CollectionAssert.AreEqual(Enumerable.Repeat("ok", results.Length).ToArray(), results);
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
}
