using System;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Security invariants of the extraction of a further common factor from a factored coefficient (mission SIGN-P3,
/// <c>docs/expressions/SimplifierFlatten.md</c> §34): the admission reads no extension node and no foreign reflection object beyond
/// what the engine without it reads, keeps the results and exceptions of hostile inputs, costs a bounded amount per factoring, stays
/// within the budgets and the execution stack, and is isolated per thread.
/// </summary>
[TestClass]
public class ExpressionSimplifierFactoredCoefficientSecurityTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>
    /// Runs <paramref name="action"/> with the extraction switched off on this thread (the engine of <c>03234a6b</c>). Mission M2 (H): the
    /// common factors K searches in a coefficient reach the extraction's result by another path, so they are switched off with it, as in
    /// the Unit fixture (<c>ExpressionSimplifierFactoredCoefficientTests.Historical</c>).
    /// </summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T Historical<T>(Func<T> action)
    {
        bool previous = ExpressionSimplifier.FactoredCoefficientExtractionDisabled;
        bool previousCompletion = ExpressionSimplifier.CoefficientCommonFactorsDisabled;
        ExpressionSimplifier.FactoredCoefficientExtractionDisabled = true;
        ExpressionSimplifier.CoefficientCommonFactorsDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.FactoredCoefficientExtractionDisabled = previous;
            ExpressionSimplifier.CoefficientCommonFactorsDisabled = previousCompletion;
        }
    }

    /// <summary>The pair <c>(2 * (c * u)) + (2 * (c * v))</c>, whose coefficients share the factor <paramref name="common"/>.</summary>
    /// <param name="common">The common factor of the coefficients.</param>
    /// <param name="u">The left residue.</param>
    /// <param name="v">The right residue.</param>
    /// <returns>The sum.</returns>
    private static Expression Pair(Expression common, Expression u, Expression v)
        => Expression.Add(Expression.Multiply(K(2), Expression.Multiply(common, u)), Expression.Multiply(K(2), Expression.Multiply(common, v)));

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
    /// The engine on hostile coefficients (an armed extension as a factor or as the common factor, an impersonated product operator,
    /// a call through an impersonating method): the reads of the extension node and of the impersonating methods, the result and the
    /// exception are those of the engine with the extraction switched off.
    /// </summary>
    [TestMethod]
    public void Engine_ReadsAndResultsAreThoseOfTheHistoricalEngine()
    {
        var extension = new ArmedExtension();
        var callMethod = new ImpersonatingMethod(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!);
        var operatorMethod = new ImpersonatingMethod(typeof(ExpressionSimplifierFactoredCoefficientSecurityTests).GetMethod(nameof(Times))!);
        Expression call = Expression.Call(callMethod, X);
        Expression[] sources =
        [
            Pair(extension, Expression.Add(K(1), X), Expression.Add(K(1), Y)),
            Pair(Y, Expression.Add(K(1), extension), Expression.Add(K(1), X)),
            Pair(Y, Expression.Add(K(1), call), Expression.Add(K(1), X)),
            Pair(call, Expression.Add(K(1), X), Expression.Add(K(1), Y)),
            Expression.Add(Expression.Multiply(K(2), Expression.Multiply(Y, Expression.Add(K(1), X), operatorMethod)), Expression.Multiply(K(2), Expression.Multiply(Y, Expression.Add(K(1), A)))),
            Expression.Subtract(Expression.Multiply(K(2), Expression.Multiply(Z, Expression.Add(K(1), extension))), Expression.Multiply(K(2), Expression.Multiply(Z, extension))),
            Pair(Y, Expression.Add(K(1), Expression.Call(callMethod, Expression.Add(A, X))), Expression.Add(K(1), Expression.Call(callMethod, Expression.Add(B, X)))),
            Expression.Add(Expression.Multiply(K(2), Expression.Multiply(Y, call)), Expression.Multiply(K(2), Expression.Multiply(Y, Expression.Add(K(1), call)))),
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

    /// <summary>
    /// The admission walk is bounded whatever the shape: a product nested 100,000 levels deep, a left or right spine, and an additive or
    /// multiplicative DAG of 2^40 occurrences stop after at most <see cref="ExpressionSimplifier.ExtractionNodes"/> + 1 visits, on a
    /// 256 KB stack (each visit checks the stack), with no recursion; a pair within the bound is admitted with the exact count.
    /// </summary>
    [TestMethod]
    public void AdmissionWalk_IsBoundedOnEveryShape()
    {
        Expression leftSpine = X, rightSpine = X, additiveDag = X, multiplicativeDag = X;
        for (int index = 0; index < 100_000; index++)
        {
            leftSpine = Expression.Multiply(leftSpine, Y);
            rightSpine = Expression.Multiply(Y, rightSpine);
        }

        for (int index = 0; index < 40; index++)
        {
            additiveDag = Expression.Add(additiveDag, additiveDag);
            multiplicativeDag = Expression.Multiply(multiplicativeDag, multiplicativeDag);
        }

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (Expression large in new[] { leftSpine, rightSpine, additiveDag, multiplicativeDag, Expression.Negate(additiveDag) })
                {
                    Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(large, Y, out int visited));
                    Assert.IsTrue(visited <= ExpressionSimplifier.ExtractionNodes + 1, visited.ToString());
                    Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(Y, large, out visited));
                    Assert.IsTrue(visited <= ExpressionSimplifier.ExtractionNodes + 1, visited.ToString());
                }

                Assert.IsTrue(ExpressionSimplifier.HasFewExtractionNodes(Expression.Multiply(Y, Expression.Add(A, X)), Expression.Multiply(Y, B), out int small));
                Assert.AreEqual(8, small);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)), "timeout");
        Assert.IsNull(failure, failure?.ToString());
    }

    /// <summary>
    /// Review R4.3: the admission walk itself refuses a call whose method is not a runtime reflection object (an impersonating method),
    /// and an instance call, without reading the method beyond its object type: the trap of the impersonating method records no call
    /// and no type read. End to end, the effect gate already keeps such a call away from the binary rules; this pins the walk's own
    /// provenance check (defence in depth).
    /// </summary>
    [TestMethod]
    public void AdmissionWalk_RefusesForeignCallsWithoutReadingThem()
    {
        var method = new ImpersonatingMethod(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!);
        Expression foreign = Expression.Call(method, X);
        Expression instance = Expression.Call(Expression.Constant(new Random(1)), typeof(Random).GetMethod(nameof(Random.NextDouble))!);
        Expression foreignLeft = Expression.Multiply(Y, foreign), foreignRight = Expression.Multiply(Y, Expression.Add(K(1), foreign)), plain = Expression.Multiply(Y, B);
        method.Trap.Reset();
        method.Trap.Armed = true;
        try
        {
            Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(foreignLeft, plain, out _), "impersonating method");
            Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(plain, foreignRight, out _), "impersonating method, right side");
            Assert.AreEqual(0, method.Trap.ArmedCalls + method.Trap.TypeReads, "the impersonating method is never read");
        }
        finally
        {
            method.Trap.Armed = false;
        }

        Assert.IsFalse(ExpressionSimplifier.HasFewExtractionNodes(Expression.Multiply(Y, instance), Expression.Multiply(Y, B), out _), "instance call");
        Assert.IsTrue(ExpressionSimplifier.HasFewExtractionNodes(Expression.Multiply(Y, Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, X)), Expression.Multiply(Y, B), out _), "runtime static call");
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
    /// Resources: a chain whose factored coefficients grow level by level (the <c>p3grow</c> shape) needs no more structural budget than
    /// the historical engine, give or take a constant factor; a product nested 2,000 levels deep in a coefficient is simplified on a
    /// 256 KB stack or refused by a limit; a shared additive DAG of 2^24 occurrences as the common factor of both coefficients is refused
    /// cleanly by the budget, and the refused instance then simplifies a small pair as a fresh one does.
    /// </summary>
    [TestMethod]
    public void Extraction_IsResourceBounded()
    {
        Expression chain = Expression.Divide(A, B);
        Expression growing = Expression.Parameter(typeof(double), "g0");
        for (int index = 1; index <= 24; index++)
        {
            growing = Expression.Add(growing, Expression.Parameter(typeof(double), "g" + index));
            chain = Expression.Add(chain, Pair(Y, growing, Expression.Add(K(1), Expression.Parameter(typeof(double), "r" + index))));
        }

        long with = MinimalStructuralBudget(chain);
        long without = Historical(() => MinimalStructuralBudget(chain));
        Assert.IsTrue(with <= 2 * without + 1000, $"structural budget {with} against {without}");

        Expression deep = X;
        for (int index = 0; index < 2000; index++) deep = Expression.Multiply(deep, Expression.Parameter(typeof(double), "q" + (index % 5)));
        Expression deepSource = Expression.Add(Expression.Divide(A, B), Pair(Y, deep, Expression.Add(K(1), X)));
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
        Expression dagSource = Pair(dag, Expression.Add(K(1), A), Expression.Add(K(1), B));
        var limited = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = 100_000, MaxTransformVisits = 100_000 });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => limited.Simplify(dagSource));
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());

        Expression small = Expression.Subtract(Expression.Multiply(K(2), Expression.Multiply(Z, Expression.Add(K(1), X))), Expression.Multiply(K(2), Expression.Multiply(Z, X)));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(limited.Simplify(small), new ExpressionSimplifier().Simplify(small)));
        Assert.AreEqual("2 * z", Text(limited.Simplify(small)));
    }

    /// <summary>
    /// Review R3: the depth of an extraction is reset by every independent simplification, so the bound of four levels applies per
    /// factoring. The alternation extraction, comparison, independent simplification, extraction… stays bounded by the size of the
    /// inputs (a candidate of a pair of at most 32 nodes, strictly smaller at each alternation), and it shares the operation's budgets
    /// and stack checks: on nested pairs whose factors are themselves pairs (8 levels), the deepest alternation stays within the size
    /// bound (measured: 0, the candidates of a comparison are prepared, finished operands, and an unfinished candidate does not fit in a
    /// 32-node pair), the structural budget stays below the switched-off engine's, a reduced budget is refused cleanly, and a 256 KB
    /// stack is enough.
    /// </summary>
    [TestMethod]
    public void ExtractionAlternation_IsBoundedAndShareTheBudgets()
    {
        ParameterExpression y = Expression.Parameter(typeof(double), "y"), z = Expression.Parameter(typeof(double), "z");
        Expression Level(int depth, int seed)
        {
            if (depth == 0) return Expression.Add(Expression.Parameter(typeof(double), "a" + seed), Expression.Parameter(typeof(double), "b" + seed));
            Expression left = Level(depth - 1, 2 * seed), right = Level(depth - 1, 2 * seed + 1);
            ParameterExpression factor = depth % 2 == 0 ? y : z;
            return Expression.Add(Expression.Multiply(K(2), Expression.Multiply(factor, left)), Expression.Multiply(K(2), Expression.Multiply(factor, right)));
        }

        for (int depth = 1; depth <= 8; depth++)
        {
            Expression source = Level(depth, 1);
            var statistics = new SimplificationMetadataStatistics();
            ExpressionSimplifier.MetadataStatistics = statistics;
            try
            {
                new ExpressionSimplifier().Simplify(source);
            }
            finally
            {
                ExpressionSimplifier.MetadataStatistics = null;
            }

            Assert.IsTrue(statistics.CoefficientExtractionMaxAlternation <= ExpressionSimplifier.ExtractionNodes / 2, $"depth {depth}: alternation {statistics.CoefficientExtractionMaxAlternation}");
            long with = MinimalStructuralBudget(source);
            long without = Historical(() => MinimalStructuralBudget(source));
            Console.WriteLine($"depth {depth}: alternation {statistics.CoefficientExtractionMaxAlternation}, extractions {statistics.CoefficientExtractions}, structural budget {with} against {without}");
            Assert.IsTrue(with <= 2 * without + 1000, $"depth {depth}: structural budget {with} against {without}");
        }

        Expression deepest = Level(8, 1);
        var limited = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = MinimalStructuralBudget(deepest) - 1 });
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => limited.Simplify(deepest));
        Exception? failure = null;
        Expression? result = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = new ExpressionSimplifier().Simplify(deepest);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(120)), "timeout");
        Assert.IsTrue(failure is null or ExpressionResourceLimitException, failure?.ToString());
        if (result is not null) Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(result, new ExpressionSimplifier().Simplify(deepest)));
    }

    /// <summary>
    /// Concurrency: threads with and without the extraction simplify the same shared tree at the same time, each with the result of
    /// its own switch; the nesting depth of one thread never leaks into another.
    /// </summary>
    [TestMethod]
    public void Extraction_IsIsolatedPerThread()
    {
        Expression shared = Expression.Subtract(Expression.Multiply(K(2), Expression.Multiply(Z, Expression.Add(K(1), X))), Expression.Multiply(K(2), Expression.Multiply(Z, X)));
        string expected = Text(new ExpressionSimplifier().Simplify(shared));
        string historical = Historical(() => Text(new ExpressionSimplifier().Simplify(shared)));
        Assert.AreEqual("2 * z", expected);
        Assert.AreNotEqual(expected, historical);

        Parallel.For(0, 64, new ParallelOptions { MaxDegreeOfParallelism = 8 }, index =>
        {
            bool off = index % 2 == 0;
            string result = off ? Historical(() => Text(new ExpressionSimplifier().Simplify(shared))) : Text(new ExpressionSimplifier().Simplify(shared));
            Assert.AreEqual(off ? historical : expected, result, $"thread {index}");
        });

        Assert.IsFalse(ExpressionSimplifier.FactoredCoefficientExtractionDisabled);
    }
}
