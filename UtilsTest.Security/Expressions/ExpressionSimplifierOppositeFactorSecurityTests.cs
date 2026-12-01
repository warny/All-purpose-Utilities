using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Security invariants of the recognition of opposite sum factors (mission F3, <c>docs/expressions/SimplifierFlatten.md</c> §27):
/// it never reads an extension node or a custom reflection object beyond what the engine without F3 reads, never moves or shares
/// an observable evaluation, keeps the values, the evaluation order and the exceptions under every policy, runs no additive
/// canonicalization for a refused candidate, and stays within the budgets and the execution stack.
/// </summary>
[TestClass]
public class ExpressionSimplifierOppositeFactorSecurityTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression Q = Expression.Parameter(typeof(double), "q");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>The policies the invariants are checked under.</summary>
    private static readonly ExpressionSimplifierOptions[] Policies =
    [
        ExpressionSimplifierOptions.Default,
        new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations },
        new() { AggressiveSimplification = true },
        new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None },
    ];

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>An ordinary product.</summary>
    /// <param name="left">The left factor.</param>
    /// <param name="right">The right factor.</param>
    /// <returns>The product.</returns>
    private static Expression M(Expression left, Expression right) => Expression.Multiply(left, right);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>Runs <paramref name="action"/> with F3 switched off (the engine of <c>master</c> <c>7ac4a329</c>).</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T Off<T>(Func<T> action)
    {
        ExpressionSimplifier.OppositeFactorRecognitionDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.OppositeFactorRecognitionDisabled = false;
        }
    }

    /// <summary>The products <c>2 * (a - b)</c> and <c>4 * (b - a)</c> of two operands, the opposite pair F3 merges when inert.</summary>
    /// <param name="first">The first operand.</param>
    /// <param name="second">The second operand.</param>
    /// <returns>Their sum, preceded by <c>q</c>.</returns>
    private static Expression OppositePair(Expression first, Expression second)
        => Expression.Add(Q, Expression.Add(M(K(2), Expression.Subtract(first, second)), M(K(4), Expression.Subtract(second, first))));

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

    /// <summary>A plain subtraction, impersonated as a user-defined operator method.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns>The difference.</returns>
    public static double Minus(double x, double y) => x - y;

    /// <summary>
    /// Hostile operands in every position F3 reads (a term of a sum factor, another factor, the operator of the product, the operator
    /// of the sum): F3 reads no member of an armed extension node and no member of an impersonating method that the engine without
    /// F3 does not read, and gives its result or its exception.
    /// </summary>
    [TestMethod]
    public void HostileOperands_AreNeverReadBeyondTheEngineWithoutF3()
    {
        var extension = new ArmedExtension();
        var callMethod = new ImpersonatingMethod(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!);
        var timesMethod = new ImpersonatingMethod(typeof(ExpressionSimplifierOppositeFactorSecurityTests).GetMethod(nameof(Times))!);
        var minusMethod = new ImpersonatingMethod(typeof(ExpressionSimplifierOppositeFactorSecurityTests).GetMethod(nameof(Minus))!);
        Expression call = Expression.Call(callMethod, X);
        Expression[] sources =
        [
            OppositePair(extension, Y),
            OppositePair(call, Y),
            Expression.Add(Q, Expression.Add(M(extension, Expression.Subtract(X, Y)), M(extension, Expression.Subtract(Y, X)))),
            Expression.Add(Q, Expression.Add(M(call, Expression.Subtract(X, Y)), M(K(2), M(call, Expression.Subtract(Y, X))))),
            Expression.Add(Q, Expression.Add(Expression.Multiply(K(2), Expression.Subtract(X, Y), timesMethod), M(K(4), Expression.Subtract(Y, X)))),
            Expression.Add(Q, Expression.Add(M(K(2), Expression.Subtract(X, Y, minusMethod)), M(K(4), Expression.Subtract(Y, X, minusMethod)))),
            Expression.Subtract(Expression.Subtract(Expression.Subtract(Q, M(K(2), Expression.Subtract(extension, Y))), M(K(2), Expression.Subtract(extension, Y))), M(K(2), Expression.Subtract(Y, extension))),
        ];

        foreach (Expression source in sources)
        {
            (Expression? reference, Type? referenceFailure, Expression? branch, Type? branchFailure) = (null, null, null, null);
            extension.Armed = true;
            foreach (ImpersonatingMethod method in new[] { callMethod, timesMethod, minusMethod })
            {
                method.Trap.Reset();
                method.Trap.Armed = true;
            }

            try
            {
                int extensionBefore = extension.Calls;
                (reference, referenceFailure) = Off(() => Run(source));
                int extensionReads = extension.Calls - extensionBefore;
                int[] methodReads = [Reads(callMethod), Reads(timesMethod), Reads(minusMethod)];
                callMethod.Trap.Reset();
                timesMethod.Trap.Reset();
                minusMethod.Trap.Reset();
                extensionBefore = extension.Calls;
                (branch, branchFailure) = Run(source);
                Assert.AreEqual(extensionReads, extension.Calls - extensionBefore, "extension reads");
                CollectionAssert.AreEqual(methodReads, new[] { Reads(callMethod), Reads(timesMethod), Reads(minusMethod) }, "method reads");
            }
            finally
            {
                // An armed impersonating method must not stay in the framework's caches (see ExpressionFlattenResourceTests).
                callMethod.Trap.Armed = false;
                timesMethod.Trap.Armed = false;
                minusMethod.Trap.Armed = false;
                extension.Armed = false;
            }

            Assert.AreEqual(referenceFailure, branchFailure, "exception");
            if (reference is not null) Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, branch), "result");
        }

        static int Reads(ImpersonatingMethod method) => method.Trap.ArmedCalls + method.Trap.TypeReads;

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
    /// The recognition refuses a factor the factories may not read: an extension node or a call of an impersonating reflection
    /// object among the other factors refuses the term (<c>IsMergeableFactor</c>, type tests only). Defense in depth: the inert
    /// terms of a canonicalization never hold them. Both stay unarmed here: the shared recognition of F2 checks that the product is
    /// ordinary arithmetic (<c>IsLifted</c> reads the operand types), as <c>master</c> does when it rebuilds such a node; the reads
    /// under armed members are compared with the engine without F3 in <see cref="HostileOperands_AreNeverReadBeyondTheEngineWithoutF3"/>.
    /// </summary>
    [TestMethod]
    public void Recognition_RefusesUnreadableFactors()
    {
        var extension = new ArmedExtension();
        var method = new ImpersonatingMethod(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!);
        Expression call = Expression.Call(method, X);
        Assert.IsTrue(ExpressionSimplifier.RecognizesOppositeCandidateForTesting(M(K(2), M(A, Expression.Subtract(X, Y)))));
        Assert.IsTrue(ExpressionSimplifier.RecognizesOppositeCandidateForTesting(M(K(2), M(Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, X), Expression.Subtract(X, Y)))));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCandidateForTesting(M(K(2), M(extension, Expression.Subtract(X, Y)))));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCandidateForTesting(M(K(2), M(call, Expression.Subtract(X, Y)))));
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCandidateForTesting(M(K(2), M(K(3), Expression.Subtract(X, Y)))), "two numeric constants");
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCandidateForTesting(M(K(double.NaN), Expression.Subtract(X, Y))), "a non-finite coefficient");
        Assert.IsFalse(ExpressionSimplifier.RecognizesOppositeCandidateForTesting(M(Expression.Subtract(A, B), Expression.Subtract(X, Y))), "two sum factors");
    }

    /// <summary>
    /// The collections F3 adds are charged to the structural budget: pairs of products whose sums differ only in their last term
    /// are collected and refused, and the minimal structural budget of the simplification is higher with F3 than without.
    /// </summary>
    [TestMethod]
    public void RefusedCollections_AreChargedToTheStructuralBudget()
    {
        Expression chain = Q;
        for (int index = 0; index < 20; index++)
        {
            ParameterExpression p = Expression.Parameter(typeof(double), "p" + index), r = Expression.Parameter(typeof(double), "r" + index);
            chain = Expression.Add(chain, M(K(2), Expression.Add(Expression.Subtract(X, Y), p)));
            chain = Expression.Add(chain, M(K(4), Expression.Add(Expression.Subtract(Y, X), r)));
        }

        long Minimal()
        {
            long low = 1, high = 1L << 26;
            while (low + 1 < high)
            {
                long middle = (low + high) / 2;
                try
                {
                    new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = middle }).Simplify(chain);
                    high = middle;
                }
                catch (ExpressionResourceLimitException)
                {
                    low = middle;
                }
            }

            return high;
        }

        // The collection itself, in an operation of a tiny structural budget: one visit per node, so a sum of sixteen terms is
        // refused under 20 visits and related under 1,000.
        ParameterExpression[] terms = new ParameterExpression[16];
        for (int index = 0; index < terms.Length; index++) terms[index] = Expression.Parameter(typeof(double), "s" + index);
        Expression sum = terms[0], opposite = Expression.Negate(terms[0]);
        for (int index = 1; index < terms.Length; index++)
        {
            sum = Expression.Subtract(sum, terms[index]);
            opposite = Expression.Add(opposite, terms[index]);
        }

        ExpressionSimplifier.SumRelation Relate(long visits)
            => ExpressionResourceBudget.Run(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = visits }, null, null, null, (sum, opposite), static state => ExpressionSimplifier.RelateSumFactorsForTesting(state.sum, state.opposite));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, Relate(1_000));
        long lowest = 1, highest = 1_000;
        while (lowest + 1 < highest)
        {
            long middle = (lowest + highest) / 2;
            try
            {
                Relate(middle);
                highest = middle;
            }
            catch (ExpressionResourceLimitException)
            {
                lowest = middle;
            }
        }

        // 31 nodes in the sum, 32 in its opposite: each is visited once by its collection, whatever the hashes cost besides.
        Assert.IsTrue(highest > 63, $"the collections are charged: minimal budget {highest}");
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => Relate(highest - 1));

        long with = Minimal();
        long without = Off(Minimal);
        Assert.IsTrue(with > without, $"the refused collections are charged: {with} against {without}");
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(() => new ExpressionSimplifier().Simplify(chain)), new ExpressionSimplifier().Simplify(chain)), "nothing merges");
    }

    /// <summary>
    /// Checked, lifted, decimal, unsigned and custom-operator arithmetic is never merged: the results are those of the engine without
    /// F3.
    /// </summary>
    [TestMethod]
    public void CheckedLiftedDecimalAndCustomArithmetic_KeepTheEngineWithoutF3()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        ParameterExpression p = Expression.Parameter(typeof(int?), "p"), r = Expression.Parameter(typeof(int?), "r");
        ParameterExpression u = Expression.Parameter(typeof(uint), "u"), v = Expression.Parameter(typeof(uint), "v");
        ParameterExpression m = Expression.Parameter(typeof(decimal), "m"), n = Expression.Parameter(typeof(decimal), "n");
        var minusMethod = typeof(ExpressionSimplifierOppositeFactorSecurityTests).GetMethod(nameof(Minus))!;
        Expression[] sources =
        [
            Expression.Add(Expression.MultiplyChecked(Expression.Constant(2), Expression.Subtract(i, j)), Expression.MultiplyChecked(Expression.Constant(4), Expression.Subtract(j, i))),
            Expression.Add(Expression.Multiply(Expression.Constant(2), Expression.SubtractChecked(i, j)), Expression.Multiply(Expression.Constant(4), Expression.SubtractChecked(j, i))),
            Expression.AddChecked(Expression.Multiply(Expression.Constant(2), Expression.Subtract(i, j)), Expression.Multiply(Expression.Constant(4), Expression.Subtract(j, i))),
            Expression.Add(Expression.Multiply(Expression.Constant(2, typeof(int?)), Expression.Subtract(p, r)), Expression.Multiply(Expression.Constant(4, typeof(int?)), Expression.Subtract(r, p))),
            Expression.Add(Expression.Multiply(Expression.Constant(2u), Expression.Subtract(u, v)), Expression.Multiply(Expression.Constant(4u), Expression.Subtract(v, u))),
            Expression.Add(Expression.Multiply(Expression.Constant(2m), Expression.Subtract(m, n)), Expression.Multiply(Expression.Constant(4m), Expression.Subtract(n, m))),
            Expression.Add(M(K(2), Expression.Subtract(X, Y, minusMethod)), M(K(4), Expression.Subtract(Y, X, minusMethod))),
        ];
        foreach (Expression source in sources)
        {
            Expression reference = Off(() => new ExpressionSimplifier().Simplify(source));
            Expression branch = new ExpressionSimplifier().Simplify(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, branch), $"{Text(source)}: {Text(reference)} against {Text(branch)}");
        }
    }

    /// <summary>Records the evaluations of the observable members.</summary>
    public static class Probe
    {
        /// <summary>Backing field of <see cref="Log"/>.</summary>
        [ThreadStatic]
        private static List<string>? t_log;

        /// <summary>Backing field of <see cref="State"/>.</summary>
        [ThreadStatic]
        private static double t_state;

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

        /// <summary>Gets or sets a mutable state read by the expressions.</summary>
        public static double State
        {
            get => t_state;
            set => t_state = value;
        }

        /// <summary>An observable call that mutates <see cref="State"/>.</summary>
        /// <param name="value">The value returned.</param>
        /// <returns><paramref name="value"/>.</returns>
        public static double Call(double value)
        {
            Log.Add("call " + value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            t_state += value;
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
    }

    /// <summary>
    /// Observable evaluations (a getter with an effect, calls mutating a state, a read of that state, a throwing call) inside opposite
    /// sum factors: under every policy, the simplified tree computes the same value, logs the same evaluations in the same order and
    /// throws the same exception as its source; an observable factor is never merged, so its evaluations are never shared or dropped.
    /// </summary>
    [TestMethod]
    public void ObservableEvaluations_AreKeptUnderEveryPolicy()
    {
        Expression getter = Expression.Property(null, typeof(Probe).GetProperty(nameof(Probe.Getter))!);
        Expression state = Expression.Property(null, typeof(Probe).GetProperty(nameof(Probe.State))!);
        Expression Call(double value) => Expression.Call(typeof(Probe).GetMethod(nameof(Probe.Call))!, K(value));
        Expression thrower = Expression.Call(typeof(Probe).GetMethod(nameof(Probe.Throw))!, X);
        Expression[] bodies =
        [
            OppositePair(getter, Y),
            OppositePair(Call(1), Y),
            OppositePair(state, Y),
            Expression.Add(Q, Expression.Add(M(Call(2), Expression.Subtract(state, Y)), M(K(4), Expression.Subtract(Y, state)))),
            Expression.Add(Q, Expression.Add(M(K(2), Expression.Subtract(X, Y)), Expression.Add(Call(3), M(K(4), Expression.Subtract(Y, X))))),
            OppositePair(thrower, getter),
            Expression.Add(Expression.Subtract(Expression.Subtract(Q, M(K(2), Expression.Subtract(Call(5), Y))), M(K(2), Expression.Subtract(Call(5), Y))), M(K(2), Expression.Subtract(Call(5), Y))),
            Expression.Add(Q, Expression.Add(M(K(2), Expression.Divide(X, Expression.Subtract(A, B))), M(K(4), Expression.Divide(X, Expression.Subtract(B, A))))),
        ];
        ParameterExpression[] parameters = [A, B, Q, X, Y];
        object[] arguments = [1.5, 1.5, 3.0, 0.5, 7.0];
        foreach (ExpressionSimplifierOptions policy in Policies)
        {
            foreach (Expression body in bodies)
            {
                LambdaExpression source = Expression.Lambda(body, parameters);
                LambdaExpression simplified = (LambdaExpression)new ExpressionSimplifier { Options = policy }.Simplify(source);
                LambdaExpression reference = Off(() => (LambdaExpression)new ExpressionSimplifier { Options = policy }.Simplify(source));
                (object? sourceValue, string? sourceFailure, string sourceLog) = Evaluate(source, arguments);
                (object? value, string? failure, string log) = Evaluate(simplified, arguments);
                Assert.AreEqual(sourceFailure, failure, $"{policy}: {Text(body)} -> {Text(simplified)}");
                Assert.AreEqual(sourceLog, log, $"{policy}: {Text(body)} -> {Text(simplified)}");
                Assert.AreEqual(sourceValue, value, $"{policy}: {Text(body)} -> {Text(simplified)}");
                if (body != bodies[^1] && body != bodies[^4]) Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, simplified), $"{policy}: an observable factor is not merged: {Text(simplified)}");
            }
        }

        // Compiles and invokes the lambda, returning its value or exception and the evaluation log of the probes.
        static (object? Value, string? Failure, string Log) Evaluate(LambdaExpression lambda, object[] arguments)
        {
            Probe.Log.Clear();
            Probe.State = 0;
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

    /// <summary>Counts the additive canonicalizations of one simplification on this thread.</summary>
    /// <param name="source">The source.</param>
    /// <param name="enabled">Whether F3 is on.</param>
    /// <returns>The number of canonicalizations and the F3 comparisons.</returns>
    private static (long Canonicalizations, long Comparisons) Measure(Expression source, bool enabled)
    {
        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        ExpressionSimplifier.OppositeFactorRecognitionDisabled = !enabled;
        try
        {
            new ExpressionSimplifier().Simplify(source);
            return (statistics.AdditiveCanonicalizations, statistics.OppositeFactorComparisons);
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
            ExpressionSimplifier.OppositeFactorRecognitionDisabled = false;
        }
    }

    /// <summary>
    /// A refused recognition runs no additive canonicalization: opposite pairs whose sums hold an observable call, a getter, a throwing
    /// call, a NaN, a non-finite coefficient or a quotient factor run exactly the canonicalizations of the engine without F3 and give its
    /// result. F3 itself never canonicalizes a sum (it reuses an orientation present in the group).
    /// </summary>
    [TestMethod]
    public void RefusedRecognitions_RunNoExtraCanonicalization()
    {
        Expression getter = Expression.Property(null, typeof(Probe).GetProperty(nameof(Probe.Getter))!);
        Expression call = Expression.Call(typeof(Probe).GetMethod(nameof(Probe.Call))!, K(5));
        Expression thrower = Expression.Call(typeof(Probe).GetMethod(nameof(Probe.Throw))!, X);
        Expression[] sources =
        [
            OppositePair(getter, Y),
            OppositePair(call, Y),
            OppositePair(thrower, Y),
            OppositePair(Expression.Add(X, K(double.NaN)), Y),
            Expression.Add(Q, Expression.Add(M(K(double.PositiveInfinity), Expression.Subtract(X, Y)), M(K(4), Expression.Subtract(Y, X)))),
            Expression.Add(Q, Expression.Add(Expression.Divide(Expression.Subtract(X, Y), A), Expression.Divide(Expression.Subtract(Y, X), A))),
        ];
        foreach (Expression source in sources)
        {
            Assert.AreEqual(Measure(source, enabled: false).Canonicalizations, Measure(source, enabled: true).Canonicalizations, Text(source));
            Expression reference = Off(() => new ExpressionSimplifier().Simplify(source));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, new ExpressionSimplifier().Simplify(source)), Text(source));
        }

        // The control: the inert pair is merged, with no additional canonicalization.
        Expression inert = OppositePair(X, Y);
        Assert.IsTrue(Measure(inert, enabled: true).Canonicalizations <= Measure(inert, enabled: false).Canonicalizations);
        Assert.IsTrue(Measure(inert, enabled: true).Comparisons > 0);
    }

    /// <summary>
    /// The budgets: a strongly shared additive DAG as a sum factor (2^24 occurrences, 25 distinct nodes) on both sides of an
    /// opposite pair is never walked beyond the node cap of the collection, whatever the limits; a long chain of opposite products is
    /// refused cleanly just below its minimal structural budget and succeeds at it with the same result.
    /// </summary>
    [TestMethod]
    public void Budgets_RefuseCleanly_AndSharedSumsAreNeverUnfolded()
    {
        Expression dag = Expression.Subtract(X, Y);
        for (int index = 0; index < 24; index++) dag = Expression.Add(dag, dag);
        Expression opposite = Expression.Subtract(Y, X);
        for (int index = 0; index < 24; index++) opposite = Expression.Add(opposite, opposite);
        Expression dagPair = Expression.Add(Q, Expression.Add(M(K(2), dag), M(K(4), opposite)));
        var limited = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = 200_000, MaxTransformVisits = 200_000 });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            limited.Simplify(dagPair);
        }
        catch (ExpressionResourceLimitException)
        {
        }

        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());

        Expression t = M(K(2), Expression.Subtract(X, Y)), u = M(K(2), Expression.Subtract(Y, X));
        Expression chain = Q;
        for (int index = 0; index < 200; index++) chain = Expression.Add(chain, index % 3 == 0 ? u : t);
        Expression expected = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(chain);
        long low = 1, high = 1L << 26;
        while (low + 1 < high)
        {
            long middle = (low + high) / 2;
            try
            {
                new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = middle }).Simplify(chain);
                high = middle;
            }
            catch (ExpressionResourceLimitException)
            {
                low = middle;
            }
        }

        var refused = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = high - 1 });
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => refused.Simplify(chain));
        var exact = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = high });
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, exact.Simplify(chain)));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, exact.Simplify(chain)));
    }

    /// <summary>
    /// The analysis is bounded: many products of distinct sums with no partner compare with at most
    /// <see cref="ExpressionSimplifier.OppositeFactorGroups"/> groups each, and a group of many opposite occurrences is merged in one
    /// canonicalization.
    /// </summary>
    [TestMethod]
    public void OppositeFactorRecognition_IsResourceBounded()
    {
        const int Count = 64;
        ParameterExpression[] p = Enumerable.Range(0, Count).Select(index => Expression.Parameter(typeof(double), "p" + index)).ToArray();
        Expression distinct = Q;
        for (int index = 0; index < Count; index++) distinct = Expression.Add(distinct, M(K(2), Expression.Subtract(p[index], Y)));

        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            new ExpressionSimplifier().Simplify(distinct);
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }

        Assert.AreEqual(0, statistics.OppositeFactorMerges);
        Assert.IsTrue(statistics.OppositeFactorComparisons <= (long)ExpressionSimplifier.OppositeFactorGroups * Count * Count, statistics.OppositeFactorComparisons.ToString());

        // Many occurrences of one logical factor, half of them opposite, shared: they cancel, the comparisons stay linear per level.
        Expression t = M(K(2), Expression.Subtract(X, Y)), u = M(K(2), Expression.Subtract(Y, X));
        Expression chain = Q;
        for (int index = 0; index < Count; index++) chain = Expression.Add(chain, index % 2 == 0 ? t : u);
        statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            Assert.AreEqual("q", Text(new ExpressionSimplifier().Simplify(chain)));
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }

        Assert.IsTrue(statistics.OppositeFactorComparisons <= 4L * Count * ExpressionSimplifier.OppositeFactorGroups, statistics.OppositeFactorComparisons.ToString());
    }

    /// <summary>
    /// A deep chain of opposite products on a small stack: every walk F3 adds is iterative, so the simplification either completes
    /// or refuses with the engine's exception, never a stack overflow.
    /// </summary>
    [TestMethod]
    public void DeepChains_AreGuardedOnASmallStack()
    {
        Expression t = M(K(2), Expression.Subtract(X, Y)), u = M(K(4), Expression.Subtract(Y, X));
        Expression source = Q;
        for (int index = 0; index < 3000; index++) source = index % 2 == 0 ? Expression.Add(source, t) : Expression.Subtract(Expression.Negate(source), u);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(source);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(180)), "timeout");
        Assert.IsTrue(failure is null or ExpressionResourceLimitException, failure?.ToString());
    }
}
