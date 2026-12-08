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

            // Same policy: a nested public operation with inputs has a decision of its own, linked (OCE-I review, P2), with the answers
            // the shared decision gave.
            Assert.IsTrue(Nested(Historical, valueEquality, resolveFirst, Historical, plain, out shared), "H(value) -> H(plain)" + label);
            Assert.IsFalse(shared);
            Assert.IsFalse(Nested(Algebraic, valueEquality, resolveFirst, Algebraic, plain, out shared), "A(value) -> A(plain)" + label);
            Assert.IsFalse(shared);
            Assert.IsTrue(Nested(Algebraic, conversion, resolveFirst, Algebraic, plain, out _), "A(conversion) -> A(plain)" + label);
        }

        Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
        Assert.IsFalse(ExpressionResourceBudget.UserCodeReachable);
    }

    /// <summary>A holder of the members the hostile reflection objects impersonate.</summary>
    public sealed class Cell
    {
        /// <summary>A field.</summary>
        public double Value = 1;

        /// <summary>A property.</summary>
        public double Property => Value;

        /// <summary>An indexer.</summary>
        /// <param name="index">The index.</param>
        /// <returns>The value.</returns>
        public double this[int index] => Value + index;

        /// <summary>Returns an array.</summary>
        /// <returns>A one-element array.</returns>
        public static double[] Array() => [1.0];
    }

    /// <summary>
    /// A user <see cref="ConstructorInfo"/> impersonating a real constructor; once armed, every member throws, and its
    /// <see cref="DeclaringType"/> (from which a <see cref="NewExpression"/> computes its type) is counted.
    /// </summary>
    /// <param name="real">The impersonated constructor.</param>
    private sealed class ImpersonatingConstructor(ConstructorInfo real) : ConstructorInfo
    {
        /// <summary>Gets or sets whether the members throw.</summary>
        public bool Armed { get; set; }

        /// <summary>Gets the number of calls made while armed.</summary>
        public int ArmedCalls { get; private set; }

        /// <summary>Counts and refuses a call when armed.</summary>
        /// <typeparam name="T">The value type.</typeparam>
        /// <param name="value">The forwarded value.</param>
        /// <returns><paramref name="value"/>.</returns>
        private T Hit<T>(T value)
        {
            if (!Armed) return value;
            ArmedCalls++;
            throw new InvalidOperationException("A member of an impersonating constructor was called.");
        }

        /// <inheritdoc/>
        public override MethodAttributes Attributes => Hit(real.Attributes);

        /// <inheritdoc/>
        public override RuntimeMethodHandle MethodHandle => Hit(real.MethodHandle);

        /// <inheritdoc/>
        public override Type? DeclaringType => Hit(real.DeclaringType);

        /// <inheritdoc/>
        public override string Name => Hit(real.Name);

        /// <inheritdoc/>
        public override Type? ReflectedType => Hit(real.ReflectedType);

        /// <inheritdoc/>
        public override object[] GetCustomAttributes(bool inherit) => Hit(real.GetCustomAttributes(inherit));

        /// <inheritdoc/>
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => Hit(real.GetCustomAttributes(attributeType, inherit));

        /// <inheritdoc/>
        public override MethodImplAttributes GetMethodImplementationFlags() => Hit(real.GetMethodImplementationFlags());

        /// <inheritdoc/>
        public override ParameterInfo[] GetParameters() => Hit(real.GetParameters());

        /// <inheritdoc/>
        public override object Invoke(BindingFlags invokeAttr, Binder? binder, object?[]? parameters, System.Globalization.CultureInfo? culture)
            => Hit(real.Invoke(invokeAttr, binder, parameters, culture));

        /// <inheritdoc/>
        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, System.Globalization.CultureInfo? culture)
            => Hit(real.Invoke(obj, invokeAttr, binder, parameters, culture));

        /// <inheritdoc/>
        public override bool IsDefined(Type attributeType, bool inherit) => Hit(real.IsDefined(attributeType, inherit));

        /// <inheritdoc/>
        public override bool Equals(object? obj) => Hit(ReferenceEquals(this, obj));

        /// <inheritdoc/>
        public override int GetHashCode() => Hit(real.GetHashCode());
    }

    /// <summary>
    /// OCE-I review, P1 and P3: the trees whose result type the framework computes from a hostile reflection object, directly (a call,
    /// a field, a property, an indexer, a creation) or through another node (a conditional, a block, an array access, a member
    /// initialization, an assignment), each next to a safe child holding a convertible value. Every hostile object is armed after
    /// the tree is built; the classification walk, under the three category sets the engine asks, reads none of its members, not even
    /// the computed type reads (<c>ReturnType</c>, <c>FieldType</c>, <c>PropertyType</c>, <c>DeclaringType</c>), finds the foreign
    /// metadata, still finds the conversion of the safe child, suspends the convention, never trusts the identity fast path, and the
    /// algebraic relation refuses the node before reading its type; the session stays usable.
    /// </summary>
    [TestMethod]
    public void ClassificationAndRelation_NeverReadComputedTypesOfForeignMetadata()
    {
        var cell = new Cell();
        Expression cellConstant = Expression.Constant(cell);
        Expression conversion = Term(2, new System.Numerics.BigInteger(3));
        var cases = new List<(string Name, Expression Hostile, Action Arm, Func<int> Calls)>();
        var disarm = new List<Action>();

        void AddMethod(string name, Func<ImpersonatingMethod, Expression> build, MethodInfo real)
        {
            var hostile = new ImpersonatingMethod(real);
            cases.Add((name, build(hostile), () => hostile.Trap.Armed = true, () => hostile.Trap.ArmedCalls + hostile.Trap.TypeReads));
            disarm.Add(() => hostile.Trap.Armed = false);
        }

        AddMethod("call", m => Expression.Call(m, X), Sin);
        AddMethod("conditional", m => Expression.Condition(Expression.Constant(true), Expression.Call(m, X), X), Sin);
        AddMethod("block", m => Expression.Block(X, Expression.Call(m, X)), Sin);
        AddMethod("array access", m => Expression.ArrayAccess(Expression.Call(m), Expression.Constant(0)), typeof(Cell).GetMethod(nameof(Cell.Array))!);

        var field = new ImpersonatingField(typeof(Cell).GetField(nameof(Cell.Value))!);
        cases.Add(("field", Expression.Field(cellConstant, field), () => field.Trap.Armed = true, () => field.Trap.ArmedCalls + field.Trap.TypeReads));
        disarm.Add(() => field.Trap.Armed = false);
        var property = new ImpersonatingProperty(typeof(Cell).GetProperty(nameof(Cell.Property))!);
        cases.Add(("property", Expression.Property(cellConstant, property), () => property.Trap.Armed = true, () => property.Trap.ArmedCalls + property.Trap.TypeReads));
        disarm.Add(() => property.Trap.Armed = false);
        var indexer = new ImpersonatingProperty(typeof(Cell).GetProperty("Item")!);
        cases.Add(("indexer", Expression.Property(cellConstant, indexer, Expression.Constant(1)), () => indexer.Trap.Armed = true, () => indexer.Trap.ArmedCalls + indexer.Trap.TypeReads));
        disarm.Add(() => indexer.Trap.Armed = false);
        var constructor = new ImpersonatingConstructor(typeof(Cell).GetConstructor(Type.EmptyTypes)!);
        cases.Add(("creation", Expression.New(constructor), () => constructor.Armed = true, () => constructor.ArmedCalls));
        disarm.Add(() => constructor.Armed = false);
        var initialized = new ImpersonatingConstructor(typeof(Cell).GetConstructor(Type.EmptyTypes)!);
        cases.Add(("member initialization", Expression.MemberInit(Expression.New(initialized), Expression.Bind(typeof(Cell).GetField(nameof(Cell.Value))!, Expression.Constant(3.0))), () => initialized.Armed = true, () => initialized.ArmedCalls));
        disarm.Add(() => initialized.Armed = false);

        try
        {
            CheckClassification(cases, conversion);
        }
        finally
        {
            // The framework caches the parameters of the methods it validated, keyed by the method: an armed impersonation left in
            // that cache would be compared with the next method of the same hash.
            foreach (Action action in disarm) action();
        }

        Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
        Assert.AreEqual("0", new ExpressionSimplifier().Simplify(Expression.Subtract(X, X)).ToString(), "the session stays usable");
    }

    /// <summary>The body of <see cref="ClassificationAndRelation_NeverReadComputedTypesOfForeignMetadata"/>, the objects armed in turn.</summary>
    /// <param name="cases">The cases.</param>
    /// <param name="conversion">The safe child holding a convertible value.</param>
    private static void CheckClassification(List<(string Name, Expression Hostile, Action Arm, Func<int> Calls)> cases, Expression conversion)
    {
        foreach ((string name, Expression hostile, Action arm, Func<int> calls) in cases)
        {
            Expression tree = Expression.Block(conversion, hostile);
            arm();
            foreach (ExpressionUserCodeRisk asked in new[] { ExpressionUserCodeRisk.All, ExpressionUserCodeRisk.Algebraic, ExpressionUserCodeRisk.ForeignMetadata })
            {
                ExpressionUserCodeRisk found = ExpressionUserCodeReach.Scan(tree, asked, out _);
                Assert.AreNotEqual(ExpressionUserCodeRisk.None, found & asked, name + " " + asked);
                Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(tree, ExpressionUserCodeRisk.ForeignMetadata), name);
                Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(tree, ExpressionUserCodeRisk.Conversion), name + ": the safe child's conversion");
            }

            (bool reachable, bool trusted, bool foreign, bool equal) = Within(new ExpressionSimplifier(), tree, () =>
            (
                ExpressionResourceBudget.UserCodeReachable,
                ExpressionResourceBudget.AlgebraicIdentityTrusted,
                ExpressionResourceBudget.ActiveSession!.UserCode!.Resolve(ExpressionUserCodeRisk.ForeignMetadata),
                ExpressionComparer.RuleCandidatesEqualAfterSimplification(hostile, hostile)));
            Assert.IsTrue(reachable, name + ": the convention is suspended");
            Assert.IsFalse(trusted, name + ": the identity fast path is not trusted");
            Assert.IsTrue(foreign, name);
            Assert.IsFalse(equal, name + ": the algebraic relation refuses the node");
            Assert.AreEqual(0, calls(), name + ": no member of the hostile object was read");
        }
    }

    /// <summary>
    /// OCE-I review, P2: an algebraic operation whose input holds a conversion (and no foreign metadata) has resolved its guard
    /// positively; a public algebraic operation nested in it, whose own input holds a foreign method, is suspended, finds the foreign
    /// metadata, does not trust the identity fast path, and its relation refuses the node. Before the review the nested operation
    /// shared the enclosing positive decision, which answered the foreign-metadata question from the enclosing input alone (no) and
    /// trusted the fast path. The public path that opens such a nested operation inside a simplification is a hook of a derived
    /// simplifier or a conversion calling the public simplifier; A-10's effect gate keeps the rules from such a node all the same, so
    /// the trust was a defense in depth that was missing, not an observable wrong rewrite.
    /// </summary>
    [TestMethod]
    public void NestedOperation_WithForeignMetadata_UnderAPositiveDecision_IsNotTrusted()
    {
        var method = new ImpersonatingMethod(Sin);
        Expression hostile = Expression.Call(method, X);
        Expression nestedInput = Expression.Add(hostile, hostile);
        Expression enclosingInput = Expression.Add(X, Term(2, new System.Numerics.BigInteger(3)));
        method.Trap.Armed = true;
        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            var outcome = Within(new ExpressionSimplifier(), enclosingInput, () =>
            {
                bool enclosingReachable = ExpressionResourceBudget.UserCodeReachable;
                bool enclosingTrusted = ExpressionResourceBudget.AlgebraicIdentityTrusted;
                ExpressionResourceBudget.UserCodeDecision? enclosing = ExpressionResourceBudget.ActiveSession!.UserCode;
                (bool Reachable, bool Foreign, bool Trusted, bool FastDecided, bool Equal, bool Shared) nested = Within(new ExpressionSimplifier(), nestedInput, () =>
                (
                    ExpressionResourceBudget.UserCodeReachable,
                    ExpressionResourceBudget.ActiveSession!.UserCode!.Resolve(ExpressionUserCodeRisk.ForeignMetadata),
                    ExpressionResourceBudget.AlgebraicIdentityTrusted,
                    ExpressionComparer.TryRuleFastPath(hostile, hostile, out _),
                    ExpressionComparer.RuleCandidatesEqualAfterSimplification(hostile, hostile),
                    ReferenceEquals(enclosing, ExpressionResourceBudget.ActiveSession!.UserCode)));
                return (enclosingReachable, enclosingTrusted, nested, ExpressionResourceBudget.AlgebraicIdentityTrusted);
            });

            Assert.IsTrue(outcome.enclosingReachable, "the conversion suspends the enclosing operation");
            Assert.IsTrue(outcome.enclosingTrusted, "the enclosing input holds no foreign metadata");
            Assert.IsTrue(outcome.nested.Reachable);
            Assert.IsTrue(outcome.nested.Foreign, "the nested input's foreign metadata is found");
            Assert.IsFalse(outcome.nested.Trusted, "the identity fast path is not trusted for the nested input");
            Assert.IsFalse(outcome.nested.FastDecided);
            Assert.IsFalse(outcome.nested.Equal);
            Assert.IsFalse(outcome.nested.Shared, "a decision of its own, linked to the enclosing one");
            Assert.IsTrue(outcome.Item4, "the enclosing decision is restored afterwards");
            Assert.AreEqual(0, method.Trap.ArmedCalls + method.Trap.TypeReads);

            // P5: the enclosing input is walked twice (the guard stops at the conversion, the trust needs the walk completed), the
            // nested input once (its guard answered at once by the enclosing positive answer, its foreign-metadata question by its own
            // walk); nothing is walked again after the nested operation.
            Assert.AreEqual(3, statistics.UserCodeReachScans);
        }
        finally
        {
            method.Trap.Armed = false;
            ExpressionSimplifier.MetadataStatistics = null;
        }
    }

    /// <summary>
    /// OCE-I review, P2.4: the answers per category set of a nested decision over the transitions of policies, the enclosing decision
    /// pending, negative or positive for a conversion, a value equality or foreign metadata, the nested input plain or holding another
    /// category; and its restoration after an exception and after a refusal.
    /// </summary>
    [TestMethod]
    public void NestedDecisions_AnswerPerCategory()
    {
        Expression plain = Expression.Add(X, Expression.Constant(1.0));
        Expression value = Expression.Add(X, Term(2, new BusinessValue(1)));
        Expression conversion = Expression.Add(X, Term(2, new System.Numerics.BigInteger(3)));
        var method = new ImpersonatingMethod(Sin);
        Expression foreign = Expression.Add(X, Expression.Call(method, X));
        (string Name, Expression Input, ExpressionUserCodeRisk Risks)[] inputs =
        [
            ("plain", plain, ExpressionUserCodeRisk.None),
            ("value", value, ExpressionUserCodeRisk.ValueEquality),
            ("conversion", conversion, ExpressionUserCodeRisk.Conversion | ExpressionUserCodeRisk.ValueEquality),
            ("foreign", foreign, ExpressionUserCodeRisk.ForeignMetadata),
        ];
        object[] owners = [new ExpressionSimplifier(), ExpressionComparer.Default];
        ExpressionUserCodeRisk[] questions = [ExpressionUserCodeRisk.All, ExpressionUserCodeRisk.Algebraic, ExpressionUserCodeRisk.ForeignMetadata, ExpressionUserCodeRisk.Conversion, ExpressionUserCodeRisk.ValueEquality];
        method.Trap.Armed = true;
        try
        {
            foreach (object outerOwner in owners)
            {
                foreach (object innerOwner in owners)
                {
                    foreach ((string outerName, Expression outerInput, ExpressionUserCodeRisk outerRisks) in inputs)
                    {
                        foreach ((string innerName, Expression innerInput, ExpressionUserCodeRisk innerRisks) in inputs)
                        {
                            foreach (bool resolveFirst in new[] { false, true })
                            {
                                foreach (ExpressionUserCodeRisk question in questions)
                                {
                                    bool answer = Within(outerOwner, outerInput, () =>
                                    {
                                        if (resolveFirst) _ = ExpressionResourceBudget.UserCodeReachable;
                                        return Within(innerOwner, innerInput, () => ExpressionResourceBudget.ActiveSession!.UserCode!.Resolve(question));
                                    });
                                    bool expected = ((outerRisks | innerRisks) & question) != ExpressionUserCodeRisk.None;
                                    Assert.AreEqual(expected, answer, $"{outerOwner.GetType().Name}({outerName}) -> {innerOwner.GetType().Name}({innerName}), {question}, resolved first: {resolveFirst}");
                                }
                            }
                        }
                    }
                }
            }

            // Restoration after an exception and after a refusal of the nested operation.
            Within(new ExpressionSimplifier(), conversion, () =>
            {
                ExpressionResourceBudget.UserCodeDecision? before = ExpressionResourceBudget.ActiveSession!.UserCode;
                Assert.ThrowsExactly<InvalidOperationException>(() => Within<int>(new ExpressionSimplifier(), foreign, () => throw new InvalidOperationException("nested")));
                Assert.AreSame(before, ExpressionResourceBudget.ActiveSession!.UserCode);
                Assert.ThrowsExactly<ExpressionResourceLimitException>(() => ExpressionResourceBudget.Run(new ExpressionResourceLimits { MaxNodes = 2 }, new ExpressionSimplifier(), foreign, null, 0, static _ => 0));
                Assert.AreSame(before, ExpressionResourceBudget.ActiveSession!.UserCode);
                Assert.IsTrue(ExpressionResourceBudget.UserCodeReachable);
                Assert.IsFalse(ExpressionResourceBudget.ActiveSession!.UserCode!.Resolve(ExpressionUserCodeRisk.ForeignMetadata));
                return 0;
            });
            Assert.AreEqual(0, method.Trap.ArmedCalls + method.Trap.TypeReads);
        }
        finally
        {
            method.Trap.Armed = false;
        }
    }

    /// <summary>
    /// OCE-I review, P3.2 and P3.3: a constant declared with a foreign type object is classified without looking that type up (its
    /// value classified by its runtime type), and a parameter of a foreign type is refused by the algebraic relation, even against
    /// itself; the historical relation keeps the identity of a parameter.
    /// </summary>
    [TestMethod]
    public void ForeignDeclaredTypes_OfConstantsAndParameters()
    {
        var delegator = new TypeDelegator(typeof(object));
        ParameterExpression foreignParameter = Expression.Parameter(delegator, "p");
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(foreignParameter, ExpressionUserCodeRisk.ForeignMetadata));
        Assert.IsFalse(Within(new ExpressionSimplifier(), null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(foreignParameter, foreignParameter)));
        Assert.IsTrue(Within(ExpressionComparer.Default, null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(foreignParameter, foreignParameter)));
        ParameterExpression runtime = Expression.Parameter(typeof(double), "p");
        Assert.IsTrue(Within(new ExpressionSimplifier(), null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(runtime, runtime)));
        Assert.IsFalse(Within(new ExpressionSimplifier(), null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(runtime, Expression.Parameter(typeof(double), "p"))));

        var hostileType = new HostileType(typeof(object));
        ConstantExpression foreignConstant = Expression.Constant(new BusinessValue(1), hostileType);
        hostileType.Armed = true;
        ExpressionUserCodeRisk risks = ExpressionUserCodeReach.Scan(foreignConstant, ExpressionUserCodeRisk.None, out bool complete);
        Assert.IsTrue(complete);
        Assert.AreEqual(ExpressionUserCodeRisk.ForeignMetadata | ExpressionUserCodeRisk.ValueEquality, risks);
        Assert.IsFalse(Within(new ExpressionSimplifier(), null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(foreignConstant, foreignConstant)));
        Assert.AreEqual(0, hostileType.ArmedCalls, "the declared type's own equality and hash are never called");
    }

    /// <summary>A user type object whose equality and hash throw once armed (a declared type of a constant).</summary>
    /// <param name="delegatingType">The type it delegates to.</param>
    private sealed class HostileType(Type delegatingType) : TypeDelegator(delegatingType)
    {
        /// <summary>Gets or sets whether the equality and hash throw.</summary>
        public bool Armed { get; set; }

        /// <summary>Gets the number of calls made while armed.</summary>
        public int ArmedCalls { get; private set; }

        /// <summary>Counts and refuses a call when armed.</summary>
        private void Hit()
        {
            if (!Armed) return;
            ArmedCalls++;
            throw new InvalidOperationException("The equality of a hostile type object was called.");
        }

        /// <inheritdoc/>
        public override bool Equals(object? o)
        {
            Hit();
            return ReferenceEquals(this, o);
        }

        /// <inheritdoc/>
        public override bool Equals(Type? o)
        {
            Hit();
            return ReferenceEquals(this, o);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            Hit();
            return 1;
        }
    }

    /// <summary>
    /// OCE-I review P9: the resolution of computed types (<c>TypeReadRisk</c>) inspects each node of the chains at most once per walk and
    /// per comparison. Before the review a chain of n nested blocks cost n(n+1)/2 steps for n visits (80,601 steps for 401 nodes at
    /// n = 400; 161,200 in the algebraic comparison of two copies; 321,601 on a DAG of conditionals over shared blocks). Nested blocks,
    /// conditionals, coalescings and a DAG at two sizes: the steps stay within twice the distinct nodes (walk) and four times the nodes
    /// per side (comparison), and double when the size doubles.
    /// </summary>
    [TestMethod]
    public void TypeResolution_IsLinearOnChains()
    {
        ParameterExpression nullable = Expression.Parameter(typeof(double?), "n");
        Expression Blocks(int n) { Expression e = X; for (int i = 0; i < n; i++) e = Expression.Block(X, e); return e; }
        Expression Conditionals(int n) { Expression e = X; for (int i = 0; i < n; i++) e = Expression.Condition(Expression.Constant(true), e, X); return e; }
        // One constant node for both copies: two boxes of 1.0 declared double? are two opaque values for the algebraic relation.
        Expression one = Expression.Constant(1.0, typeof(double?));
        Expression Coalescings(int n) { Expression e = one; for (int i = 0; i < n; i++) e = Expression.Coalesce(nullable, e); return e; }
        Expression Dag(int n) { Expression e = X; for (int i = 0; i < n; i++) { Expression shared = Expression.Block(e); e = Expression.Condition(Expression.Constant(true), shared, shared); } return e; }
        var families = new (string Name, Func<int, Expression> Make, bool Compare)[] { ("blocks", Blocks, true), ("conditionals", Conditionals, true), ("coalescings", Coalescings, true), ("dag", Dag, false) };

        foreach ((string name, Func<int, Expression> make, bool compare) in families)
        {
            long previousSteps = 0;
            foreach (int n in new[] { 200, 400 })
            {
                var statistics = new SimplificationMetadataStatistics();
                ExpressionSimplifier.MetadataStatistics = statistics;
                long walkSteps, compareSteps = 0;
                try
                {
                    Expression tree = make(n);
                    _ = ExpressionUserCodeReach.Scan(tree, ExpressionUserCodeRisk.All, out bool complete);
                    Assert.IsTrue(complete);
                    walkSteps = statistics.TypeReadRiskSteps;
                    Assert.IsTrue(walkSteps <= 2 * statistics.UserCodeReachVisits + 2, $"{name} {n}: {walkSteps} steps for {statistics.UserCodeReachVisits} visits");
                    if (compare)
                    {
                        statistics.TypeReadRiskSteps = 0;
                        Expression copy = make(n);
                        Assert.IsTrue(ExpressionResourceBudget.Run(ExpressionResourceLimits.Unlimited, new ExpressionSimplifier(), null, null, (tree, copy), static s => ExpressionComparer.RuleCandidatesEqualAfterSimplification(s.tree, s.copy)));
                        compareSteps = statistics.TypeReadRiskSteps;
                        Assert.IsTrue(compareSteps <= 4L * (n + 2), $"{name} {n}: {compareSteps} comparison steps");
                    }
                }
                finally
                {
                    ExpressionSimplifier.MetadataStatistics = null;
                }

                if (previousSteps > 0) Assert.IsTrue(walkSteps <= 2.2 * previousSteps, $"{name}: {previousSteps} -> {walkSteps}");
                previousSteps = walkSteps;
            }
        }
    }

    /// <summary>A user type object for an array type whose element-type query throws once armed (a declared type of a parameter).</summary>
    /// <param name="arrayType">The array type it delegates to.</param>
    private sealed class HostileArrayType(Type arrayType) : TypeDelegator(arrayType)
    {
        /// <summary>Gets or sets whether the element-type query throws.</summary>
        public bool Armed { get; set; }

        /// <summary>Gets the number of element-type queries made while armed.</summary>
        public int ArmedCalls { get; private set; }

        /// <inheritdoc/>
        public override int GetArrayRank() => 1;

        /// <inheritdoc/>
        public override Type? GetElementType()
        {
            if (Armed)
            {
                ArmedCalls++;
                throw new InvalidOperationException("The element type of a hostile type object was read.");
            }

            return base.GetElementType();
        }
    }

    /// <summary>
    /// OCE-I review P9.4: the type of an array access is computed with <see cref="Type.GetElementType"/> on the type of its operand; when
    /// that operand's type is a foreign type object (here a parameter of a hostile array type, also behind a block), the call is user
    /// code. The classification reports foreign metadata for the access without making the call, keeps the conversion of a safe child,
    /// the algebraic relation refuses the access, and the memo of a chain resolved first from its middle still applies the rule above it.
    /// </summary>
    [TestMethod]
    public void ArrayAccess_OverAForeignArrayType_IsNeverAskedItsElementType()
    {
        var hostile = new HostileArrayType(typeof(double[]));
        ParameterExpression array = Expression.Parameter(hostile, "a");
        Expression direct = Expression.ArrayAccess(array, Expression.Constant(0));
        Expression middle = Expression.Block(array);
        Expression throughBlock = Expression.ArrayAccess(middle, Expression.Constant(0));
        Expression tree = Expression.Block(Term(2, new System.Numerics.BigInteger(3)), Expression.Block(direct, throughBlock));
        hostile.Armed = true;

        foreach (ExpressionUserCodeRisk asked in new[] { ExpressionUserCodeRisk.All, ExpressionUserCodeRisk.Algebraic, ExpressionUserCodeRisk.ForeignMetadata })
        {
            Assert.AreNotEqual(ExpressionUserCodeRisk.None, ExpressionUserCodeReach.Scan(tree, asked, out _) & asked, asked.ToString());
        }

        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(tree, ExpressionUserCodeRisk.Conversion));
        Assert.AreEqual(ExpressionUserCodeRisk.ForeignMetadata, ExpressionUserCodeReach.TypeReadRisk(direct));
        ExpressionUserCodeReach.TypeReadRiskMemo? memo = null;
        Assert.AreEqual(ExpressionUserCodeRisk.None, ExpressionUserCodeReach.TypeReadRisk(middle, ref memo), "the block's type is the foreign type object itself, read without any call");
        Assert.AreEqual(ExpressionUserCodeRisk.ForeignMetadata, ExpressionUserCodeReach.TypeReadRisk(throughBlock, ref memo), "the access above a memoized block still asks the element type");
        Assert.IsFalse(Within(new ExpressionSimplifier(), null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(direct, direct)));
        Assert.AreEqual(0, hostile.ArmedCalls);
    }

    /// <summary>
    /// Final review V1: a block or a conditional typed explicitly with a hostile array type object over an operand of the runtime type
    /// <c>double[]</c> is constructible; an array access over it asks the element type of the typed node's own (hostile) type, not of
    /// the child the chain follows. The classification and the algebraic relation report foreign metadata without that call, with the
    /// resolution made from the access directly and after the typed operand's chain was already memoized.
    /// </summary>
    [TestMethod]
    public void ArrayAccess_OverAnExplicitlyTypedOperand_IsNeverAskedItsElementType()
    {
        var hostile = new HostileArrayType(typeof(double[]));
        ParameterExpression array = Expression.Parameter(typeof(double[]), "a");
        Expression[] operands = [Expression.Block(hostile, array), Expression.Condition(Expression.Constant(true), array, array, hostile)];
        foreach (Expression operand in operands)
        {
            Expression access = Expression.ArrayAccess(operand, Expression.Constant(0));
            Expression tree = Expression.Block(Term(2, new System.Numerics.BigInteger(3)), access);
            hostile.Armed = true;
            try
            {
                Assert.AreEqual(ExpressionUserCodeRisk.ForeignMetadata, ExpressionUserCodeReach.TypeReadRisk(access), operand.NodeType + ": direct");
                ExpressionUserCodeReach.TypeReadRiskMemo? memo = null;
                Assert.AreEqual(ExpressionUserCodeRisk.None, ExpressionUserCodeReach.TypeReadRisk(operand, ref memo), operand.NodeType + ": the typed operand's type is stored");
                Assert.AreEqual(ExpressionUserCodeRisk.ForeignMetadata, ExpressionUserCodeReach.TypeReadRisk(access, ref memo), operand.NodeType + ": over a memoized suffix");
                foreach (ExpressionUserCodeRisk asked in new[] { ExpressionUserCodeRisk.All, ExpressionUserCodeRisk.Algebraic, ExpressionUserCodeRisk.ForeignMetadata })
                {
                    Assert.AreNotEqual(ExpressionUserCodeRisk.None, ExpressionUserCodeReach.Scan(tree, asked, out _) & asked, operand.NodeType + " " + asked);
                }

                Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(tree, ExpressionUserCodeRisk.Conversion));
                Assert.IsFalse(Within(new ExpressionSimplifier(), null, () => ExpressionComparer.RuleCandidatesEqualAfterSimplification(access, access)));
                Assert.AreEqual(0, hostile.ArmedCalls, operand.NodeType.ToString());
            }
            finally
            {
                hostile.Armed = false;
            }
        }
    }

    /// <summary>
    /// OCE-I review P10: a chain of 100,000 linked decisions resolved on a 256 KB stack, iteratively: no positive answer, a positive one
    /// near the bottom, one at the far end, a category no decision holds, the answers recorded along the chain (a repeated question
    /// stops at once), linear work per new category set (<c>DecisionChainSteps</c>), the own inputs of each decision walked once.
    /// </summary>
    [TestMethod]
    public void DecisionChains_AreResolvedIterativelyAndLinearly()
    {
        const int Depth = 100_000;
        Expression plain = Expression.Add(X, Expression.Constant(1.0));
        Expression conversion = Expression.Add(X, Term(2, new System.Numerics.BigInteger(3)));
        Expression value = Expression.Add(X, Term(2, new BusinessValue(1)));
        string? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                failure = CheckChains(Depth, plain, conversion, value);
            }
            catch (Exception exception)
            {
                failure = exception.ToString();
            }
        }, 256 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromMinutes(2)));
        Assert.IsNull(failure, failure);
    }

    /// <summary>The body of <see cref="DecisionChains_AreResolvedIterativelyAndLinearly"/>, run on a small stack.</summary>
    /// <param name="depth">The depth of the chains.</param>
    /// <param name="plain">An input without risk.</param>
    /// <param name="conversion">An input with a conversion.</param>
    /// <param name="value">An input with a value equality.</param>
    /// <returns><see langword="null"/>, or the first failure.</returns>
    private static string? CheckChains(int depth, Expression plain, Expression conversion, Expression value)
    {
        ExpressionResourceBudget.UserCodeDecision Chain(Expression bottomInput, Expression? farInput, int nearPosition)
        {
            ExpressionResourceBudget.UserCodeDecision? decision = null;
            for (int i = 0; i < depth; i++)
            {
                Expression input = i == 0 && farInput is not null ? farInput : i == depth - 1 - nearPosition ? bottomInput : plain;
                decision = new ExpressionResourceBudget.UserCodeDecision(input, null, decision);
            }

            return decision!;
        }

        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            ExpressionResourceBudget.UserCodeDecision none = Chain(plain, null, 0);
            if (none.Resolve(ExpressionUserCodeRisk.Algebraic)) return "no risk: positive";
            if (statistics.DecisionChainSteps > 2L * depth + 2) return "no risk: " + statistics.DecisionChainSteps + " steps";
            if (statistics.UserCodeReachScans != depth) return "no risk: " + statistics.UserCodeReachScans + " walks";
            long before = statistics.DecisionChainSteps;
            if (none.Resolve(ExpressionUserCodeRisk.Algebraic) || statistics.DecisionChainSteps - before != 1) return "no risk: the negative answer is not recorded";
            if (none.Resolve(ExpressionUserCodeRisk.ValueEquality)) return "no risk: another category positive";
            if (none.IsKnownPossible(ExpressionUserCodeRisk.ForeignMetadata)) return "no risk: known possible over the whole chain";

            statistics.DecisionChainSteps = 0;
            ExpressionResourceBudget.UserCodeDecision near = Chain(conversion, null, 1);
            if (!near.Resolve(ExpressionUserCodeRisk.Algebraic) || statistics.DecisionChainSteps > 2L * depth + 2) return "near: " + statistics.DecisionChainSteps + " steps";

            statistics.DecisionChainSteps = 0;
            ExpressionResourceBudget.UserCodeDecision far = Chain(plain, conversion, 0);
            if (!far.Resolve(ExpressionUserCodeRisk.Conversion)) return "far: not found";
            if (far.Resolve(ExpressionUserCodeRisk.ForeignMetadata)) return "far: foreign metadata invented";
            if (!far.Resolve(ExpressionUserCodeRisk.All)) return "far: All";
            if (statistics.DecisionChainSteps > 6L * depth) return "far: " + statistics.DecisionChainSteps + " steps for three category sets";
            before = statistics.DecisionChainSteps;
            if (!far.IsKnownPossible(ExpressionUserCodeRisk.Conversion) || !far.Resolve(ExpressionUserCodeRisk.Conversion) || statistics.DecisionChainSteps - before != 1) return "far: the positive answer is not recorded";

            ExpressionResourceBudget.UserCodeDecision mixed = Chain(value, conversion, 2);
            if (!mixed.Resolve(ExpressionUserCodeRisk.ValueEquality) || !mixed.Resolve(ExpressionUserCodeRisk.Conversion) || mixed.Resolve(ExpressionUserCodeRisk.ForeignMetadata)) return "mixed: wrong category";
            return null;
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }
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
