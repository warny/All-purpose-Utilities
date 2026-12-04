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
/// Mission OCE-I (<c>docs/expressions/SimplifierFlatten.md</c> §31): the hostile-code invariants of the integrated algebraic relation
/// and of the operation policies. The algebraic relation refuses metadata foreign to the runtime without running any of it, its
/// identity fast path never bypasses that refusal, the guard of the dual convention is inherited between operations of different
/// policies only by category, and the policy, the decision and the budgets are restored after an exception or a refusal, per thread.
/// </summary>
[TestClass]
public class ExpressionAlgebraicConstantEqualitySecurityTests
{
    /// <summary>The parameter of the trees.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>A second parameter.</summary>
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary><see cref="Math.Sin(double)"/>.</summary>
    private static readonly MethodInfo Sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;

    /// <summary>The allow-listed carrier method.</summary>
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary>A value whose only user code is its equality, counting its calls.</summary>
    /// <param name="id">The identifier the equality compares.</param>
    /// <param name="value">A value the equality ignores.</param>
    private sealed class BusinessValue(int id, double value = 0)
    {
        /// <summary>The number of calls of its equality and hash, all threads.</summary>
        public static int Calls;

        /// <summary>The identifier.</summary>
        public readonly int Id = id;

        /// <summary>A value the equality ignores.</summary>
        public readonly double Value = value;

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            Interlocked.Increment(ref Calls);
            return obj is BusinessValue other && other.Id == Id;
        }

        /// <inheritdoc/>
        public override int GetHashCode() => Id;
    }

    /// <summary>A node of a binding DAG.</summary>
    public sealed class BindingNode
    {
        /// <summary>A value.</summary>
        public double Value;

        /// <summary>A nested node.</summary>
        public BindingNode Inner = null!;
    }

    /// <summary>The carrier term <c>c * Truncate((value as double?) ?? 1)</c>.</summary>
    /// <param name="c">The coefficient.</param>
    /// <param name="value">The opaque value.</param>
    /// <returns>The term.</returns>
    private static Expression Term(double c, object value)
        => Expression.Multiply(Expression.Constant(c), Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), Expression.Constant(1.0))));

    /// <summary>Runs <paramref name="body"/> inside an operation owned by <paramref name="owner"/> with <paramref name="root"/> as input.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="owner">The owner of the operation.</param>
    /// <param name="root">The input of the operation, or <see langword="null"/>.</param>
    /// <param name="body">The body.</param>
    /// <returns>The result of <paramref name="body"/>.</returns>
    private static T Within<T>(object owner, Expression? root, Func<T> body)
        => ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, owner, root, null, body, static b => b());

    /// <summary>
    /// The algebraic relation refuses a foreign method (an impersonation of <see cref="Math.Sin(double)"/>), even shared by both nodes,
    /// without calling any member of it, not even the <c>ReturnType</c> the result type of a call is computed from; the historical and
    /// raw relations are unchanged (the same
    /// reference is equal without a call, two impersonations call their own equality, which throws once armed).
    /// </summary>
    [TestMethod]
    public void AlgebraicRelation_RefusesForeignMethods_WithoutRunningThem()
    {
        var method = new ImpersonatingMethod(Sin);
        var other = new ImpersonatingMethod(Sin);
        Expression first = Expression.Call(method, X);
        Expression second = Expression.Call(method, X);
        Expression third = Expression.Call(other, X);
        Expression runtimeFirst = Expression.Call(Sin, X);
        Expression runtimeSecond = Expression.Call(Sin, X);
        method.Trap.Armed = true;
        other.Trap.Armed = true;
        var statistics = new SimplificationMetadataStatistics();
        try
        {
            ExpressionSimplifier.MetadataStatistics = statistics;
            Within(new ExpressionSimplifier(), null, () =>
            {
                Assert.IsFalse(ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, second));
                Assert.IsFalse(ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, third));
                Assert.IsFalse(ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, first), "refused even against itself");
                Assert.IsTrue(ExpressionComparer.RuleCandidatesEqualAfterSimplification(runtimeFirst, runtimeSecond), "a runtime method is compared");
                return 0;
            });
            Assert.AreEqual(0, method.Trap.ArmedCalls);
            Assert.AreEqual(0, other.Trap.ArmedCalls);
            Assert.AreEqual(0, method.Trap.TypeReads, "refused before the result type, computed from ReturnType, is read");
            Assert.AreEqual(0, other.Trap.TypeReads);
            Assert.AreEqual(3, statistics.ForeignMetadataRefusals, "the three refusals are counted");
            Assert.AreEqual(4, statistics.AlgebraicComparisons);
            ExpressionSimplifier.MetadataStatistics = null;

            Within(ExpressionComparer.Default, null, () =>
            {
                Assert.IsTrue(ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, second), "historical: the same reference");
                Assert.ThrowsExactly<InvalidOperationException>(() => ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, third), "historical: its own equality");
                return 0;
            });
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(first, second), "raw grouping unchanged");
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;

            // The framework caches the parameters of the methods it validated, keyed by the method: an armed impersonation left in
            // that cache would be compared with the next method of the same hash.
            method.Trap.Armed = false;
            other.Trap.Armed = false;
        }
    }

    /// <summary>
    /// The algebraic relation refuses the foreign method of an operator node (an impersonation of <c>decimal.op_Addition</c>), whose
    /// result type is stored in the node: only the comparison of the methods themselves can refuse it, without calling the
    /// impersonation's own equality (mutation M18); the historical relation calls it, which throws once armed.
    /// </summary>
    [TestMethod]
    public void AlgebraicRelation_RefusesForeignOperatorMethods_WithoutCallingTheirEquality()
    {
        MethodInfo addition = typeof(decimal).GetMethod("op_Addition", [typeof(decimal), typeof(decimal)])!;
        var method = new ImpersonatingMethod(addition);
        var other = new ImpersonatingMethod(addition);
        Expression first = Expression.Add(Expression.Constant(1m), Expression.Constant(2m), method);
        Expression second = Expression.Add(Expression.Constant(1m), Expression.Constant(2m), other);
        method.Trap.Armed = true;
        other.Trap.Armed = true;
        try
        {
            Within(new ExpressionSimplifier(), null, () =>
            {
                Assert.IsFalse(ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, second));
                Assert.IsFalse(ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, first), "refused even against itself");
                return 0;
            });
            Assert.AreEqual(0, method.Trap.ArmedCalls);
            Assert.AreEqual(0, other.Trap.ArmedCalls);

            Within(ExpressionComparer.Default, null, () =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, second), "historical: its own equality");
                return 0;
            });
        }
        finally
        {
            method.Trap.Armed = false;
            other.Trap.Armed = false;
        }
    }

    /// <summary>The algebraic relation refuses a foreign type object (a <see cref="TypeDelegator"/>); the historical one compares it as before.</summary>
    [TestMethod]
    public void AlgebraicRelation_RefusesForeignTypes()
    {
        var delegator = new TypeDelegator(typeof(string));
        Expression first = Expression.TypeIs(Expression.Constant("s"), delegator);
        Expression second = Expression.TypeIs(Expression.Constant("s"), delegator);
        Assert.IsFalse(Within(new ExpressionSimplifier(), null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, second)));
        Assert.IsTrue(Within(ExpressionComparer.Default, null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(first, second)));
        Assert.IsTrue(Within(new ExpressionSimplifier(), null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(
            Expression.TypeIs(Expression.Constant("s"), typeof(string)), Expression.TypeIs(Expression.Constant("s"), typeof(string)))));
    }

    /// <summary>
    /// Phase I: the identity fast path of the algebraic relation is trusted only in an operation of the exact simplifier whose input
    /// holds no foreign metadata; otherwise the two references are left to the structural walk (not decided), which refuses the
    /// foreign method. A historical operation keeps its fast path. Deciding the trust reads no member of the impersonation.
    /// </summary>
    [TestMethod]
    public void IdentityFastPath_NeverBypassesTheProvenanceRefusal()
    {
        var method = new ImpersonatingMethod(Sin);
        Expression hostile = Expression.Call(method, X);
        Expression plain = Expression.Add(X, Expression.Constant(1.0));
        Expression sum = Expression.Add(hostile, hostile);
        method.Trap.Armed = true;
        try
        {
            CheckFastPath(method, hostile, plain, sum);
        }
        finally
        {
            method.Trap.Armed = false;
        }

        // End to end (disarmed: the framework itself reads the members of a call it rebuilds, a residual limitation of A-10): a sum of
        // two references to the call is never merged into a multiple of it.
        Expression simplified = new ExpressionSimplifier().Simplify(sum);
        Assert.IsFalse(simplified.ToString().StartsWith("(2 *", StringComparison.Ordinal), simplified.ToString());
    }

    /// <summary>The body of <see cref="IdentityFastPath_NeverBypassesTheProvenanceRefusal"/>, with the impersonation armed.</summary>
    /// <param name="method">The armed impersonation.</param>
    /// <param name="hostile">A call of it.</param>
    /// <param name="plain">A plain tree.</param>
    /// <param name="sum">The sum of two references to <paramref name="hostile"/>.</param>
    private static void CheckFastPath(ImpersonatingMethod method, Expression hostile, Expression plain, Expression sum)
    {
        bool Decided(object owner, Expression? root, Expression candidate, out bool result)
        {
            (bool Decided, bool Result) outcome = Within(owner, root, () => (ExpressionComparer.TryRuleFastPath(candidate, candidate, out bool r), r));
            result = outcome.Result;
            return outcome.Decided;
        }

        Assert.IsFalse(Decided(new ExpressionSimplifier(), Expression.Add(hostile, hostile), hostile, out _), "foreign metadata in the input");
        Assert.IsTrue(Decided(new ExpressionSimplifier(), plain, plain, out bool equal) && equal, "a plain input");
        Assert.IsFalse(Decided(new DerivedSimplifier(), plain, plain, out _), "a derived simplifier may build trees of its own");
        Assert.IsTrue(Decided(ExpressionComparer.Default, Expression.Add(hostile, hostile), hostile, out equal) && equal, "historical: unchanged");
        Assert.AreEqual(0, method.Trap.ArmedCalls);

    }

    /// <summary>A derived simplifier without hooks.</summary>
    private sealed class DerivedSimplifier : ExpressionSimplifier;

    /// <summary>
    /// Phase K: the inheritance of the guard decision between operations of the four policy transitions. A decision is shared only
    /// between operations of one policy; across policies the nested operation decides on its own input and on the categories of its
    /// own policy in the enclosing input, whether the enclosing decision was made before or not.
    /// </summary>
    [TestMethod]
    public void GuardDecision_IsInheritedByCategoryAcrossPolicies()
    {
        Expression plain = Expression.Subtract(Expression.Multiply(Expression.Constant(2.0), X), Expression.Multiply(Expression.Constant(3.0), Y));
        Expression valueEquality = Expression.Add(plain, Term(4, new BusinessValue(1)));
        Expression conversion = Expression.Add(plain, Term(4, new System.Numerics.BigInteger(5)));
        object Algebraic() => new ExpressionSimplifier();
        object Historical() => ExpressionComparer.Default;

        bool Nested(Func<object> outerOwner, Expression outerInput, bool resolveOuterFirst, Func<object> innerOwner, Expression innerInput, out bool shared)
        {
            (bool Reachable, bool Shared) outcome = Within(outerOwner(), outerInput, () =>
            {
                if (resolveOuterFirst) _ = ExpressionResourceBudget.UserCodeReachable;
                ExpressionResourceBudget.UserCodeDecision? outerDecision = ExpressionResourceBudget.ActiveSession!.UserCode;
                return Within(innerOwner(), innerInput, () => (ExpressionResourceBudget.UserCodeReachable, ReferenceEquals(outerDecision, ExpressionResourceBudget.ActiveSession!.UserCode)));
            });
            shared = outcome.Shared;
            return outcome.Reachable;
        }

        foreach (bool resolveFirst in new[] { false, true })
        {
            string label = resolveFirst ? " (enclosing decision made first)" : " (enclosing decision pending)";

            // Historical -> algebraic.
            Assert.IsFalse(Nested(Historical, valueEquality, resolveFirst, Algebraic, plain, out bool shared), "H(value) -> A(plain)" + label);
            Assert.IsFalse(shared);
            Assert.IsTrue(Nested(Historical, conversion, resolveFirst, Algebraic, plain, out _), "H(conversion) -> A(plain)" + label);
            Assert.IsFalse(Nested(Historical, plain, resolveFirst, Algebraic, valueEquality, out _), "H(plain) -> A(value)" + label);
            Assert.IsTrue(Nested(Historical, plain, resolveFirst, Algebraic, conversion, out _), "H(plain) -> A(conversion)" + label);

            // Algebraic -> historical: a negative algebraic decision proves nothing for the historical categories.
            Assert.IsTrue(Nested(Algebraic, valueEquality, resolveFirst, Historical, plain, out shared), "A(value) -> H(plain)" + label);
            Assert.IsFalse(shared);
            Assert.IsTrue(Nested(Algebraic, plain, resolveFirst, Historical, valueEquality, out _), "A(plain) -> H(value)" + label);
            Assert.IsFalse(Nested(Algebraic, plain, resolveFirst, Historical, plain, out _), "A(plain) -> H(plain)" + label);

            // Same policy: shared with an exact owner.
            Assert.IsTrue(Nested(Historical, valueEquality, resolveFirst, Historical, plain, out shared), "H(value) -> H(plain)" + label);
            Assert.IsTrue(shared);
            Assert.IsFalse(Nested(Algebraic, valueEquality, resolveFirst, Algebraic, plain, out shared), "A(value) -> A(plain)" + label);
            Assert.IsTrue(shared);
            Assert.IsTrue(Nested(Algebraic, conversion, resolveFirst, Algebraic, plain, out _), "A(conversion) -> A(plain)" + label);
        }

        Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
        Assert.IsFalse(ExpressionResourceBudget.UserCodeReachable);
    }

    /// <summary>A derived simplifier whose finalization starts a public comparison under tight limits, then one that throws.</summary>
    private sealed class HookSimplifier : ExpressionSimplifier
    {
        /// <summary>What the hook observed.</summary>
        public List<string> Observed { get; } = [];

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            if (Observed.Count == 0)
            {
                ExpressionResourceBudget.Session session = ExpressionResourceBudget.ActiveSession!;
                ExpressionResourceBudget.UserCodeDecision? decision = session.UserCode;
                long visits = ExpressionResourceBudget.StructuralVisits;
                var tight = ExpressionComparer.Create(new ExpressionResourceLimits { MaxStructuralVisits = 3 });
                Expression left = Expression.Add(Term(2, new BusinessValue(1)), Term(3, new BusinessValue(2)));
                Expression right = Expression.Add(Term(2, new BusinessValue(1)), Term(3, new BusinessValue(2)));
                ExpressionResourceLimitException refusal = Assert.ThrowsExactly<ExpressionResourceLimitException>(() => tight.Equals(left, right));
                Observed.Add(refusal.Kind.ToString());
                Observed.Add(ExpressionResourceBudget.RunningComparisonPolicy.ToString());
                Observed.Add(ReferenceEquals(decision, session.UserCode).ToString());
                Observed.Add((ExpressionResourceBudget.StructuralVisits >= visits).ToString());
                Observed.Add(ExpressionComparer.Default.Equals(left, right).ToString());
                Observed.Add(ExpressionResourceBudget.RunningComparisonPolicy.ToString());
            }

            return base.FinalizeExpression(e, parameters);
        }
    }

    /// <summary>
    /// Phase V: a public comparison started from a hook of a simplification (another policy) under tight limits is refused without
    /// loosening the enclosing budget; the enclosing operation keeps its policy and its decision; an unlimited one then answers
    /// historically (business-equal values are equal for the comparer).
    /// </summary>
    [TestMethod]
    public void CrossPolicyReentrance_RefusedByItsBudget_RestoresTheOperation()
    {
        var simplifier = new HookSimplifier();
        BusinessValue.Calls = 0;
        _ = simplifier.Simplify(Expression.Add(X, Expression.Constant(1.0)));
        CollectionAssert.AreEqual(new[] { "StructuralWork", "Algebraic", "True", "True", "True", "Algebraic" }, simplifier.Observed);
        Assert.IsTrue(BusinessValue.Calls > 0, "the public comparison calls the business equality");
        Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
    }

    /// <summary>
    /// Phase L: the categorized walk stays linear on a DAG of nested member bindings (2^60 paths) and on a DAG of expressions, whatever
    /// the categories asked, and an algebraic decision over them is made with one walk.
    /// </summary>
    [TestMethod]
    public void CategorizedWalk_IsLinearOnDags()
    {
        MemberInfo inner = typeof(BindingNode).GetField(nameof(BindingNode.Inner))!;
        MemberInfo value = typeof(BindingNode).GetField(nameof(BindingNode.Value))!;
        MemberBinding binding = Expression.Bind(value, Expression.Constant(1.0));
        for (int level = 0; level < 60; level++) binding = Expression.MemberBind(inner, binding, binding);
        Expression bindings = Expression.MemberInit(Expression.New(typeof(BindingNode)), binding);

        Expression dag = Expression.Subtract(X, Expression.Multiply(Expression.Constant(2.0), Y));
        for (int level = 0; level < 60; level++) dag = Expression.Add(dag, dag);

        foreach (ExpressionUserCodeRisk risks in new[] { ExpressionUserCodeRisk.All, ExpressionUserCodeRisk.Algebraic, ExpressionUserCodeRisk.ForeignMetadata })
        {
            Assert.AreEqual(ExpressionUserCodeRisk.None, ExpressionUserCodeReach.Scan(bindings, risks, out bool complete) & risks);
            Assert.IsTrue(complete);
            Assert.AreEqual(ExpressionUserCodeRisk.None, ExpressionUserCodeReach.Scan(dag, risks, out complete));
            Assert.IsTrue(complete);
        }

        Expression small = Expression.Subtract(X, Expression.Multiply(Expression.Constant(2.0), Y));
        for (int level = 0; level < 8; level++) small = Expression.Add(small, small);
        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            Assert.IsFalse(Within(new ExpressionSimplifier(), small, () => ExpressionResourceBudget.UserCodeReachable && ExpressionResourceBudget.AlgebraicIdentityTrusted));
            Assert.IsTrue(Within(new ExpressionSimplifier(), small, () => !ExpressionResourceBudget.UserCodeReachable && ExpressionResourceBudget.AlgebraicIdentityTrusted));
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }

        Assert.AreEqual(2, statistics.UserCodeReachScans, "one walk per operation: the guard's walk completed and decided the identity trust too");
    }

    /// <summary>
    /// A deep chain of business-equal reads on a small stack: the algebraic simplification either completes with the value of the
    /// source or refuses with a resource exception, never crashes, and leaves no operation, policy or decision behind.
    /// </summary>
    [TestMethod]
    public void DeepChain_OnASmallStack_FailsClosed()
    {
        Expression chain = X;
        for (int i = 0; i < 3_000; i++)
        {
            chain = Expression.Subtract(chain, Expression.Field(Expression.Constant(new BusinessValue(1)), nameof(BusinessValue.Value)));
        }

        Exception? failure = null;
        bool done = false;
        int depthAfter = -1;
        var thread = new Thread(() =>
        {
            try
            {
                _ = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(chain);
                done = true;
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            depthAfter = ExpressionResourceBudget.OperationDepth;
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromMinutes(2)));
        Assert.IsTrue(done || failure is ExpressionResourceLimitException { Kind: ExpressionResourceLimitKind.Stack }, failure?.ToString());
        Assert.AreEqual(0, depthAfter);
    }

    /// <summary>
    /// Concurrency: threads simplify chains of business-equal reads (algebraic, no user call, values kept) while others compare them
    /// publicly (historical answers), at the same time; no policy or answer leaks between threads.
    /// </summary>
    [TestMethod]
    public void Policies_AreIsolatedBetweenConcurrentThreads()
    {
        Expression Read(int id, double value) => Expression.Field(Expression.Constant(new BusinessValue(id, value)), nameof(BusinessValue.Value));

        var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Parallel.For(0, 32, new ParallelOptions { MaxDegreeOfParallelism = 8 }, index =>
        {
            Expression difference = Expression.Subtract(Read(1, 1.0), Read(1, 2.0));
            for (int round = 0; round < 10; round++)
            {
                if (index % 2 == 0)
                {
                    Expression simplified = new ExpressionSimplifier().Simplify(difference);
                    double result = Expression.Lambda<Func<double>>(simplified).Compile()();
                    if (result != -1.0) errors.Enqueue("algebraic " + simplified);
                }
                else if (!ExpressionComparer.Default.Equals(difference, Expression.Constant(0.0)))
                {
                    errors.Enqueue("historical answer changed");
                }
            }
        });
        Assert.AreEqual(0, errors.Count, string.Join(" | ", errors));
    }
}
