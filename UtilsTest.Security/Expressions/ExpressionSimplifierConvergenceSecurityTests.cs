using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Security invariants of mission M1 — CONVERGENCE (<c>docs/expressions/SimplifierFlatten.md</c> §42): the unit-divisor finishing (R2),
/// the merge of prepared reciprocals (R3) and the inert call terms of a factored coefficient (KM) call no user code, read no foreign
/// reflection object beyond what the engine without them reads, keep the results under every policy and for derived simplifiers, and
/// the single coefficient walk (L-19) is charged against the structural budget and isolated per thread.
/// </summary>
[TestClass]
public class ExpressionSimplifierConvergenceSecurityTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly MethodInfo Sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;
    private static readonly MethodInfo ProbeMethod = typeof(ExpressionSimplifierConvergenceSecurityTests).GetMethod(nameof(Probe), BindingFlags.Public | BindingFlags.Static)!;
    private static readonly MethodInfo LookAlikeSin = typeof(ExpressionSimplifierConvergenceSecurityTests).GetMethod(nameof(LookAlike), BindingFlags.Public | BindingFlags.Static)!;

    /// <summary>The calls of <see cref="Probe"/> and <see cref="LookAlike"/> on this thread.</summary>
    [ThreadStatic]
    private static int t_userCalls;

    /// <summary>A user method the simplification must never call.</summary>
    /// <param name="value">The argument.</param>
    /// <returns>The argument.</returns>
    public static double Probe(double value)
    {
        t_userCalls++;
        return value;
    }

    /// <summary>A user static method shaped as <see cref="Math.Sin(double)"/> (its provenance is not the runtime, S5 A-10).</summary>
    /// <param name="value">The argument.</param>
    /// <returns>The sine.</returns>
    public static double LookAlike(double value)
    {
        t_userCalls++;
        return Math.Sin(value);
    }

    /// <summary>A derived simplifier, which keeps the historical rebuilt forms.</summary>
    private sealed class DerivedSimplifier : ExpressionSimplifier;

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>The pair <c>2 * t + 2 * (1 + t)</c>, the KM shape.</summary>
    /// <param name="term">The term.</param>
    /// <returns>The sum.</returns>
    private static Expression Pair(Expression term)
        => Expression.Add(Expression.Multiply(K(2), term), Expression.Multiply(K(2), Expression.Add(K(1), term)));

    /// <summary>Runs <paramref name="action"/> with every M1 change switched off on this thread.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T Historical<T>(Func<T> action)
    {
        ExpressionSimplifier.ConvergenceDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.ConvergenceDisabled = false;
        }
    }

    /// <summary>The policies of the engine (default, permissive and the NaN axes).</summary>
    private static readonly ExpressionSimplifierOptions?[] Policies =
    [
        null,
        new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None },
        new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations },
    ];

    /// <summary>Simplifies under a policy.</summary>
    /// <param name="options">The policy, or <see langword="null"/> for the default.</param>
    /// <param name="source">The source.</param>
    /// <returns>The result.</returns>
    private static Expression S(ExpressionSimplifierOptions? options, Expression source)
        => options is null ? new ExpressionSimplifier().Simplify(source) : new ExpressionSimplifier { Options = options }.Simplify(source);

    /// <summary>
    /// User code (a user method, a look-alike of <see cref="Math.Sin(double)"/>, a runtime call of a user call) in the shapes of R2, R3
    /// and KM, under every policy: the simplification calls none of it, and the result is that of the engine without M1.
    /// </summary>
    [TestMethod]
    public void UserCode_IsNeverCalledAndKeepsTheHistoricalResult()
    {
        Expression probe = Expression.Call(ProbeMethod, X);
        Expression lookAlike = Expression.Call(LookAlikeSin, X);
        Expression[] sources =
        [
            Pair(probe),
            Pair(lookAlike),
            Pair(Expression.Call(Sin, probe)),
            Expression.Add(Expression.Power(probe, K(-1)), Expression.Power(probe, K(-1))),
            Expression.Divide(Expression.Divide(K(1), K(0)), Expression.Divide(K(-1), probe)),
        ];
        foreach (ExpressionSimplifierOptions? options in Policies)
        {
            foreach (Expression source in sources)
            {
                t_userCalls = 0;
                Expression result = S(options, source);
                Assert.AreEqual(0, t_userCalls, "user code called: " + Text(source));
                Expression reference = Historical(() => S(options, source));
                Assert.AreEqual(0, t_userCalls, "user code called by the historical engine: " + Text(source));
                if (!ReferenceEquals(source, sources[^1]) && !ReferenceEquals(source, sources[^2]))
                {
                    Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, result), $"{Text(source)}: {Text(result)} against {Text(reference)}");
                }
            }
        }
    }

    /// <summary>
    /// The composite-term admission reads no impersonating reflection object: a call through an impersonating method is refused by the
    /// provenance check before its effects are analyzed, and the engine reads it as often as without M1.
    /// </summary>
    [TestMethod]
    public void CompositeTerms_RefuseImpersonatingMethodsWithoutReadingThem()
    {
        var method = new ImpersonatingMethod(Sin);
        Expression source = Pair(Expression.Call(method, X));
        (Expression? reference, Expression? branch) = (null, null);
        int referenceReads, branchReads;
        method.Trap.Reset();
        method.Trap.Armed = true;
        try
        {
            reference = Historical(() => Run(source));
            referenceReads = method.Trap.ArmedCalls + method.Trap.TypeReads;
            method.Trap.Reset();
            branch = Run(source);
            branchReads = method.Trap.ArmedCalls + method.Trap.TypeReads;
        }
        finally
        {
            // An armed impersonating method must not stay in the framework's caches (see ExpressionFlattenResourceTests).
            method.Trap.Armed = false;
        }

        Assert.AreEqual(referenceReads, branchReads, "impersonating method reads");
        if (reference is not null) Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, branch), $"{Text(reference)} against {Text(branch!)}");

        static Expression? Run(Expression source)
        {
            try
            {
                return new ExpressionSimplifier().Simplify(source);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// A derived simplifier keeps the rebuilt forms of the historical engine: the M1 switches do not change its results, and its
    /// coefficients are never canonicalized (the changes are those of the built-in engine only).
    /// </summary>
    [TestMethod]
    public void DerivedSimplifier_IsNotChanged()
    {
        foreach (Expression source in new[]
        {
            Pair(Expression.Call(Sin, X)),
            Expression.Divide(Expression.Divide(K(1), K(0)), Expression.Divide(K(-1), X)),
            Expression.Add(Expression.Add(Expression.Power(X, K(-1)), Expression.Power(X, K(-1))), Expression.Power(X, K(-1))),
        })
        {
            Expression derived = new DerivedSimplifier().Simplify(source);
            Expression reference = Historical(() => new DerivedSimplifier().Simplify(source));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, derived), $"{Text(source)}: {Text(derived)} against {Text(reference)}");
        }
    }

    /// <summary>
    /// L-19: the single walk of a factored coefficient consumes the structural budget. A coefficient whose additive spine is shared
    /// 2^30 times is refused cleanly by a small budget or simplified within it, never walked occurrence by occurrence, and the instance
    /// then simplifies a small pair as a fresh one does.
    /// </summary>
    [TestMethod]
    public void CoefficientWalk_IsChargedAndBounded()
    {
        Expression dag = Y;
        for (int index = 0; index < 30; index++) dag = Expression.Add(dag, dag);
        Expression source = Expression.Add(Expression.Multiply(K(2), Expression.Add(dag, Expression.Subtract(A, X))), Expression.Multiply(K(2), Expression.Add(A, X)));
        var limited = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = 200_000, MaxTransformVisits = 200_000 });
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                limited.Simplify(source);
            }
            catch (ExpressionResourceLimitException)
            {
                // A clean refusal by the budget.
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)), "the walk expanded the DAG");
        Assert.IsNull(failure, failure?.ToString());

        Expression small = Pair(Expression.Call(Sin, X));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(limited.Simplify(small), new ExpressionSimplifier().Simplify(small)));
    }

    /// <summary>The M1 switches are per thread: switching them off on one thread leaves another thread's results unchanged.</summary>
    [TestMethod]
    public void Switches_AreIsolatedPerThread()
    {
        Expression source = Pair(Expression.Call(Sin, X));
        string expected = Text(new ExpressionSimplifier().Simplify(source));
        string historical = Historical(() => Text(new ExpressionSimplifier().Simplify(source)));
        Assert.AreNotEqual(expected, historical, "KM changes this source");
        var results = new string[8];
        Thread[] threads = Enumerable.Range(0, 8).Select(index => new Thread(() =>
        {
            results[index] = index % 2 == 0 ? Historical(() => Text(new ExpressionSimplifier().Simplify(source))) : Text(new ExpressionSimplifier().Simplify(source));
        })).ToArray();
        foreach (Thread thread in threads) thread.Start();
        foreach (Thread thread in threads) Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)));
        for (int index = 0; index < results.Length; index++) Assert.AreEqual(index % 2 == 0 ? historical : expected, results[index]);
    }
}
