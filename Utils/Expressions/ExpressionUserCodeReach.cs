using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Utils.Mathematics.Expressions;
using Utils.Objects;

namespace Utils.Expressions;

/// <summary>
/// Decides whether simplifying or comparing a tree can run user code (review of mission DUAL, <c>docs/expressions/SimplifierFlatten.md</c>
/// §29.14): whether it holds a value, a reflection object or a node whose code the engine may call while it simplifies or compares.
/// </summary>
/// <remarks>
/// <para>
/// <b>The user code the engine reaches.</b> The simplifier never evaluates the tree (see the remarks of <c>ExpressionSimplifier</c>,
/// "User code during simplification"). The code of a tree it may run while simplifying or comparing is:
/// </para>
/// <list type="bullet">
/// <item>the <see cref="object.Equals(object?)"/> and <see cref="object.GetHashCode"/> of constant values, which
/// <see cref="ExpressionComparer"/> calls (<c>ConstantsEqual</c>, <c>HashConstantValue</c>) unless the declared type of the constant is
/// a native numeric type (exact numeric model), the value is <see langword="null"/> or known safe
/// (<see cref="ExpressionComparer.IsKnownSafeConstantValue(object)"/>);</item>
/// <item>the conversion of a numeric-like value (<c>INumber&lt;T&gt;</c>, <see cref="IConvertible"/>) that the matching of a
/// <see cref="ConstantNumericAttribute"/> rule parameter performs (<c>Convert.ToDouble</c>);</item>
/// <item>the equality of the reflection objects of the nodes (<c>object.Equals(x.Method, y.Method)</c>, the members of bindings, the
/// <c>x.Type != y.Type</c> of every pair of nodes), which is the runtime's for runtime reflection objects and user code for any other
/// (a subclass of <see cref="MethodInfo"/>, of <see cref="Type"/>, a builder);</item>
/// <item>the members of an extension node, or of a node class this walk does not know.</item>
/// </list>
/// <para>
/// <b>Categories (mission OCE-I).</b> The user code found is classified (<see cref="ExpressionUserCodeRisk"/>): the value equality
/// of a constant (its <c>Equals</c> and <c>GetHashCode</c>, which only the historical policy of the public comparer calls), the
/// conversion of a numeric-like value, a reflection or type object foreign to the runtime, an extension or unknown node. The guard of
/// an operation counts the categories its comparison policy can reach: every one in an operation of the public comparer, all but the
/// value equality in a simplification, whose algebraic decisions compare opaque values by reference. A walk records every category it
/// meets and stops at the first one of the categories asked; a complete walk decides all of them.
/// </para>
/// <para>
/// <b>Classification of a value</b> (by its runtime type, which <see cref="object.GetType"/>, not virtual, gives without running any of
/// its code). No user code: a primitive, <see cref="decimal"/>, and a reference type that neither overrides <c>Equals(object)</c> nor
/// <c>GetHashCode()</c> (anywhere below <see cref="object"/>: an inherited override counts) nor implements <see cref="IConvertible"/>
/// or <c>INumber&lt;T&gt;</c>. A possible value equality: every value type other than the primitives and <see cref="decimal"/> (the
/// inherited <see cref="ValueType.Equals(object?)"/> compares the fields with their own methods, and a field may hold a user
/// reference), every type with such an override, a method hiding one (<see langword="new"/>, conservatively). A possible conversion: a
/// type implementing <see cref="IConvertible"/> (which the <c>ConstantNumeric</c> matching converts) or, conservatively,
/// <c>INumber&lt;T&gt;</c>, a structure included. A foreign type object, and any type whose methods cannot be resolved without
/// ambiguity or error, has both: the classification never throws, it answers "possible". No method of the
/// value is run to classify it. The decisions per type are kept in a <see cref="ConditionalWeakTable{TKey, TValue}"/> whose values do
/// not reference their key, so a collectible type is not kept alive.
/// </para>
/// <para>
/// <b>Bounds of the walk.</b> Every node kind of the framework is walked through the properties that hold expressions and reflection
/// objects; an extension node, or a node of a class this walk does not know, is assumed to reach user code without any of its members
/// being read (ETC R4). Every node and every auxiliary object that holds others without being an expression (a member binding, an
/// element initializer, a switch case, a catch block) is expanded once (a reference set), so the walk is linear in the distinct
/// objects and the links between them: shared sub-trees, and shared nested member bindings (which hold no expression between two
/// levels, and made the walk exponential before the review), are visited once. It is iterative, so a deep input cannot exhaust the
/// stack. It consumes no budget, and is bounded by the input itself.
/// </para>
/// <para>
/// <b>Work (mission OCE-I and its reviews).</b> A walk runs only when a decision needs it: every public operation that brings inputs has
/// a decision of its own (its own inputs are classified, the decisions of the operations it is nested in are consulted, never shared),
/// and a decision walks its inputs at most once per category set asked, stopping at the first risk of that set; a complete walk decides
/// every category, so a second question of another set walks again only when the first one stopped early (in practice the guard of
/// the policy, then the foreign metadata of the identity fast path). The visits of the walk count the distinct objects
/// (<c>UserCodeReachScans</c>, <c>UserCodeReachVisits</c>). Each node whose type is read first resolves the chain the framework
/// computes that type from (<see cref="TypeReadRisk(Expression, ref TypeReadRiskMemo?)"/>), with a memo local to the walk, so the
/// resolutions inspect each node of the chains at most once per walk (<c>TypeReadRiskSteps</c>): the work of a walk is linear in the
/// distinct objects and the links between them, steps of the chains included. The type is then read from the node itself, by the
/// framework, whose own computation of a derived type (a block, a conditional, an array access…) follows the same chain again: that
/// cost, O(depth of the chain) per read, belongs to the framework (every consumer reading <see cref="Expression.Type"/> pays it, the
/// public comparer included) and is bounded by the validated depth of the input; it is not counted by the engine.
/// </para>
/// </remarks>
internal static class ExpressionUserCodeReach
{
    /// <summary>The risks of the runtime type of a constant value (held weakly, so a collectible type can still be unloaded).</summary>
    private static readonly ConditionalWeakTable<Type, StrongBox<ExpressionUserCodeRisk>> TypeDecisions = new();

    /// <summary>The native numeric types, whose constants the comparer compares by their exact value, never by their own methods.</summary>
    private static readonly HashSet<Type> NumericTypes = [.. Types.Number];

    /// <summary>The class of the runtime's own <see cref="Type"/> objects.</summary>
    private static readonly Type RuntimeTypeClass = typeof(object).GetType();

    /// <summary>The risks of the values: what the comparer or a rule may run on a constant value.</summary>
    private const ExpressionUserCodeRisk ValueRisks = ExpressionUserCodeRisk.ValueEquality | ExpressionUserCodeRisk.Conversion;

    /// <summary>Determines whether simplifying or comparing <paramref name="root"/> can run user code, of any category.</summary>
    /// <param name="root">The tree, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the tree holds a value, a reflection object or a node that may run user code.</returns>
    internal static bool MayReachUserCode(Expression? root) => MayReachUserCode(root, ExpressionUserCodeRisk.All);

    /// <summary>Determines whether <paramref name="root"/> holds user code of one of the categories of <paramref name="risks"/>.</summary>
    /// <param name="root">The tree, or <see langword="null"/>.</param>
    /// <param name="risks">The categories that count.</param>
    /// <returns><see langword="true"/> when one is found.</returns>
    internal static bool MayReachUserCode(Expression? root, ExpressionUserCodeRisk risks)
        => (Scan(root, risks, out _) & risks) != ExpressionUserCodeRisk.None;

    /// <summary>
    /// Walks <paramref name="root"/> until a risk of <paramref name="stopRisks"/> is found, or to the end, and returns every risk met
    /// on the way (mission OCE-I: one walk can answer several categories).
    /// </summary>
    /// <param name="root">The tree, or <see langword="null"/>.</param>
    /// <param name="stopRisks">The categories whose first occurrence stops the walk.</param>
    /// <param name="complete">Receives whether the whole tree was walked: every category not returned is then absent.</param>
    /// <returns>The risks met.</returns>
    internal static ExpressionUserCodeRisk Scan(Expression? root, ExpressionUserCodeRisk stopRisks, out bool complete)
    {
        complete = true;
        if (root is null) return ExpressionUserCodeRisk.None;

        var walk = new Walk(stopRisks);
        ExpressionUserCodeRisk found = walk.Run(root, out complete);
        if (ExpressionSimplifier.MetadataStatistics is { } statistics)
        {
            statistics.UserCodeReachScans++;
            statistics.UserCodeReachVisits += walk.Visits;
        }

        return found;
    }

    /// <summary>Determines whether the comparer, or a rule, may run user code on <paramref name="constant"/> (see the type remarks).</summary>
    /// <param name="constant">The constant.</param>
    /// <returns><see langword="true"/> when its value may run user code when compared, hashed or converted.</returns>
    internal static bool MayRunUserCode(ConstantExpression constant) => ConstantRisks(constant) != ExpressionUserCodeRisk.None;

    /// <summary>
    /// The risks of <paramref name="constant"/>'s value (mission OCE-I): <see cref="ExpressionUserCodeRisk.ValueEquality"/> when its
    /// <c>Equals</c> or <c>GetHashCode</c> may be user code, <see cref="ExpressionUserCodeRisk.Conversion"/> when a conversion of
    /// it may be. Nothing for <see langword="null"/>, a constant of a native numeric type and a known-safe value.
    /// </summary>
    /// <param name="constant">The constant.</param>
    /// <returns>The risks of its value.</returns>
    internal static ExpressionUserCodeRisk ConstantRisks(ConstantExpression constant)
    {
        // The declared type is a field of the node; a foreign one is never looked up in a hash set (its GetHashCode and Equals
        // are user code): the value is then classified by its runtime type alone, conservatively (OCE-I review, P3.2).
        if (IsForeign(constant.Type))
        {
            return constant.Value is { } foreignValue && !ExpressionComparer.IsKnownSafeConstantValue(foreignValue)
                ? TypeRisks(foreignValue.GetType())
                : ExpressionUserCodeRisk.None;
        }

        if (constant.Value is not { } value || NumericTypes.Contains(constant.Type)) return ExpressionUserCodeRisk.None;
        if (ExpressionComparer.IsKnownSafeConstantValue(value)) return ExpressionUserCodeRisk.None;
        return TypeRisks(value.GetType());
    }

    /// <summary>Determines whether a reflection object is foreign to the runtime, so that its own equality is user code.</summary>
    /// <param name="member">The reflection object, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for a non-runtime object.</returns>
    private static bool IsForeign(MemberInfo? member) => member is not null && !ExpressionReflectionProvenance.IsRuntime(member);

    /// <summary>Determines whether a type object is foreign to the runtime (a <see cref="Type"/> subclass, a builder).</summary>
    /// <param name="type">The type object, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for a non-runtime type object.</returns>
    internal static bool IsForeign(Type? type) => type is not null && !ReferenceEquals(type.GetType(), RuntimeTypeClass);

    /// <summary>The risk of a reflection object: <see cref="ExpressionUserCodeRisk.ForeignMetadata"/> when it is foreign.</summary>
    /// <param name="member">The reflection object, or <see langword="null"/>.</param>
    /// <returns>The risk.</returns>
    private static ExpressionUserCodeRisk Risk(MemberInfo? member) => IsForeign(member) ? ExpressionUserCodeRisk.ForeignMetadata : ExpressionUserCodeRisk.None;

    /// <summary>The risk of a type object: <see cref="ExpressionUserCodeRisk.ForeignMetadata"/> when it is foreign.</summary>
    /// <param name="type">The type object, or <see langword="null"/>.</param>
    /// <returns>The risk.</returns>
    private static ExpressionUserCodeRisk Risk(Type? type) => IsForeign(type) ? ExpressionUserCodeRisk.ForeignMetadata : ExpressionUserCodeRisk.None;

    /// <summary>
    /// The risk of reading <see cref="Expression.Type"/> of <paramref name="node"/> (OCE-I review, P1 and P3): the framework computes the
    /// result type of several node classes from a reflection object or from another node instead of storing it: a call
    /// (<c>ReturnType</c>), a member access (<c>FieldType</c>, <c>PropertyType</c>), an indexer (<c>PropertyType</c>), a creation
    /// (<c>DeclaringType</c> of its constructor), an array access (the element type of its array operand), a member or list
    /// initialization (its creation), a conditional (its first branch), a block (its last expression), an assignment (its target) and a
    /// coalescing (its right operand; conservatively, whether its type is stored or not). The chain is followed iteratively, by type
    /// tests and field reads only, until a node whose type is stored or constant: <see cref="ExpressionUserCodeRisk.ForeignMetadata"/>
    /// when it reaches a reflection object foreign to the runtime, <see cref="ExpressionUserCodeRisk.OpaqueNode"/> when it reaches an
    /// extension or unknown node (whose <c>Type</c> is user code), otherwise none: <see cref="Expression.Type"/> may then be read.
    /// </summary>
    /// <param name="node">The node whose type is about to be read.</param>
    /// <returns>The risk of that read.</returns>
    /// <remarks>
    /// The chain is a path of the tree, never a sub-tree: its length is bounded by the depth of <paramref name="node"/>, as the
    /// framework's own recursive computation of the type it protects.
    /// </remarks>
    internal static ExpressionUserCodeRisk TypeReadRisk(Expression node)
    {
        TypeReadRiskMemo? memo = null;
        return TypeReadRisk(node, ref memo);
    }

    /// <summary>
    /// <see cref="TypeReadRisk(Expression)"/> with a local memo of the resolutions already made by the same walk or comparison (OCE-I
    /// review P9): a chain already resolved from one of its nodes is never followed again, so a walk or a comparison inspects each node
    /// of the chains at most once (before, a chain of n nested blocks cost n(n+1)/2 steps for n visits).
    /// </summary>
    /// <param name="node">The node whose type is about to be read.</param>
    /// <param name="memo">The memo of the walk or comparison, created at the first chain of more than one node (so ordinary nodes, whose
    /// type is stored or read from their own reflection object, never allocate it).</param>
    /// <returns>The risk of that read.</returns>
    /// <remarks>
    /// <para>
    /// The chain is followed by type tests and field reads only. Its end is a node whose type is stored or read from its own reflection
    /// object: the risk of that object (foreign metadata), or of an opaque node, is the risk of every node of the chain. An array access
    /// computes its type with <see cref="Type.GetElementType"/> on the type of its operand: when the type at the end of the chain is a
    /// type object foreign to the runtime, that call is user code, so the array access and every node above it on the chain report
    /// foreign metadata (P9.4). The type at the end of the chain is read only when that end reads no foreign reflection object (a
    /// stored type, or a runtime method's or member's).
    /// </para>
    /// <para>
    /// The memo is keyed by node reference (<see cref="ReferenceEqualityComparer"/>: no user code, no structural key) and lives for one
    /// walk or one comparison; every node of a resolved chain records the risk of its own suffix, so a later resolution that reaches it
    /// stops there.
    /// </para>
    /// </remarks>
    internal static ExpressionUserCodeRisk TypeReadRisk(Expression node, ref TypeReadRiskMemo? memo)
    {
        SimplificationMetadataStatistics? statistics = ExpressionSimplifier.MetadataStatistics;
        if (statistics is not null) statistics.TypeReadRiskCalls++;
        Expression current = node;
        List<Expression>? chain = null;
        TypeReadRiskMemo.Entry end;
        while (true)
        {
            if (statistics is not null) statistics.TypeReadRiskSteps++;
            if (memo is not null && memo.TryGet(current, out end)) break;
            if (ExpressionOpacity.IsOpaque(current))
            {
                end = new TypeReadRiskMemo.Entry(ExpressionUserCodeRisk.OpaqueNode, false);
                break;
            }

            Expression? next = current switch
            {
                IndexExpression { Indexer: null, Object: { } array } => array,
                MemberInitExpression memberInit => memberInit.NewExpression,
                ListInitExpression listInit => listInit.NewExpression,
                ConditionalExpression conditional => conditional.IfTrue,
                BlockExpression block => block.Result,
                BinaryExpression { NodeType: ExpressionType.Assign } assignment => assignment.Left,
                BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce => coalesce.Right,
                _ => null,
            };
            if (next is null)
            {
                end = EndOfChain(current, chain is not null);
                break;
            }

            memo ??= new TypeReadRiskMemo();
            chain = memo.Chain;
            chain.Add(current);
            current = next;
        }

        if (chain is null || chain.Count == 0) return end.Risk;

        // Every node of the chain records the risk of its suffix, from the end upwards (an array access adds the risk of the element
        // type read on a foreign type object).
        TypeReadRiskMemo.Entry suffix = end;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            if (chain[i] is IndexExpression && suffix.EndTypeForeign) suffix = suffix with { Risk = suffix.Risk | ExpressionUserCodeRisk.ForeignMetadata };
            memo!.Set(chain[i], suffix);
        }

        chain.Clear();
        return suffix.Risk;
    }

    /// <summary>The risk at the end of a type chain, and whether the type there is a foreign type object (read only when safe).</summary>
    /// <param name="end">A node whose type is stored or read from its own reflection object.</param>
    /// <param name="ofChain">Whether the node ends a chain of more than one node (otherwise its type is not read here: the caller reads
    /// it once, when the risk is none).</param>
    /// <returns>The entry of the end.</returns>
    private static TypeReadRiskMemo.Entry EndOfChain(Expression end, bool ofChain)
    {
        ExpressionUserCodeRisk risk = end switch
        {
            MethodCallExpression call => Risk(call.Method),
            MemberExpression member => Risk(member.Member),
            IndexExpression { Indexer: { } indexer } => Risk(indexer),
            NewExpression creation => Risk(creation.Constructor),
            _ => ExpressionUserCodeRisk.None,
        };
        return new TypeReadRiskMemo.Entry(risk, ofChain && risk == ExpressionUserCodeRisk.None && IsForeign(end.Type));
    }

    /// <summary>
    /// The local memo of <see cref="TypeReadRisk(Expression, ref TypeReadRiskMemo?)"/>: the risks of the type chains resolved by one walk
    /// or one comparison, by node reference, and a reusable list of the chain being followed.
    /// </summary>
    internal sealed class TypeReadRiskMemo
    {
        /// <summary>The resolved nodes.</summary>
        private readonly Dictionary<Expression, Entry> _entries = new(ReferenceEqualityComparer.Instance);

        /// <summary>Gets the nodes of the chain being followed.</summary>
        public List<Expression> Chain { get; } = [];

        /// <summary>Looks up a resolved node.</summary>
        /// <param name="node">The node.</param>
        /// <param name="entry">Its entry, when found.</param>
        /// <returns><see langword="true"/> when the node was resolved.</returns>
        public bool TryGet(Expression node, out Entry entry) => _entries.TryGetValue(node, out entry);

        /// <summary>Records a resolved node.</summary>
        /// <param name="node">The node.</param>
        /// <param name="entry">Its entry.</param>
        public void Set(Expression node, Entry entry) => _entries[node] = entry;

        /// <summary>The resolution of a node: the risk of reading its type, and whether the type at the end of its chain is foreign.</summary>
        /// <param name="Risk">The risk of reading the node's type.</param>
        /// <param name="EndTypeForeign">Whether the type object at the end of its chain is foreign to the runtime.</param>
        internal readonly record struct Entry(ExpressionUserCodeRisk Risk, bool EndTypeForeign);
    }

    /// <summary>
    /// The risk of the result type of <paramref name="node"/>: the risk of reading it (<see cref="TypeReadRisk(Expression, ref TypeReadRiskMemo?)"/>) when that read would
    /// reach user code, which is then never made; otherwise whether the type object read is foreign.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The risk.</returns>
    /// <param name="memo">The memo of the walk.</param>
    private static ExpressionUserCodeRisk TypeRisk(Expression node, ref TypeReadRiskMemo? memo)
    {
        ExpressionUserCodeRisk read = TypeReadRisk(node, ref memo);
        return read != ExpressionUserCodeRisk.None ? read : Risk(node.Type);
    }

    /// <summary>Determines the risks of the <c>Equals</c>, <c>GetHashCode</c> and conversions of a runtime type.</summary>
    /// <param name="type">The runtime type of a constant value.</param>
    /// <returns>None for a primitive, <see cref="decimal"/>, or a reference type with none of them.</returns>
    private static ExpressionUserCodeRisk TypeRisks(Type type)
    {
        if (TypeDecisions.TryGetValue(type, out StrongBox<ExpressionUserCodeRisk>? known)) return known.Value;

        ExpressionUserCodeRisk decision;
        try
        {
            decision = ClassifyType(type);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // An ambiguity or a load failure of the reflection: classified conservatively, never propagated.
            decision = ValueRisks;
        }

        TypeDecisions.AddOrUpdate(type, new StrongBox<ExpressionUserCodeRisk>(decision));
        return decision;
    }

    /// <summary>The classification of <see cref="TypeRisks"/>, which may throw on a broken type.</summary>
    /// <param name="type">The runtime type.</param>
    /// <returns>The risks.</returns>
    /// <remarks>
    /// Both categories are decided independently, from the type alone: a value type (the inherited <see cref="ValueType.Equals(object?)"/>
    /// compares the fields with their own methods) or a type that overrides or hides <c>Equals(object)</c> or <c>GetHashCode()</c>
    /// anywhere below <see cref="object"/> has a value equality that may be user code; a type implementing <see cref="IConvertible"/>
    /// (which <c>ConstantNumeric</c> matching converts with <c>Convert.ToDouble</c>) or <c>INumber&lt;T&gt;</c> (conservatively: a
    /// numeric-like type) may run user code when converted. A foreign type object has both.
    /// </remarks>
    private static ExpressionUserCodeRisk ClassifyType(Type type)
    {
        if (type.IsPrimitive || type == typeof(decimal)) return ExpressionUserCodeRisk.None;
        if (IsForeign(type)) return ValueRisks;

        ExpressionUserCodeRisk risks = ExpressionUserCodeRisk.None;
        if (typeof(IConvertible).IsAssignableFrom(type)) risks |= ExpressionUserCodeRisk.Conversion;
        foreach (Type contract in type.GetInterfaces())
        {
            if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(INumber<>)) risks |= ExpressionUserCodeRisk.Conversion;
        }

        if (type.IsValueType) return risks | ExpressionUserCodeRisk.ValueEquality;

        MethodInfo? equals = type.GetMethod(nameof(Equals), BindingFlags.Public | BindingFlags.Instance, null, [typeof(object)], null);
        MethodInfo? hash = type.GetMethod(nameof(GetHashCode), BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
        if (equals?.DeclaringType != typeof(object) || hash?.DeclaringType != typeof(object)) risks |= ExpressionUserCodeRisk.ValueEquality;
        return risks;
    }

    /// <summary>One walk: the objects left to expand, the objects already met, the risks found and the work done.</summary>
    /// <param name="stopRisks">The categories whose first occurrence stops the walk.</param>
    private sealed class Walk(ExpressionUserCodeRisk stopRisks)
    {
        /// <summary>The objects left to expand (expressions and auxiliary objects).</summary>
        private readonly Stack<object> _pending = new();

        /// <summary>The objects already pushed, by reference.</summary>
        private readonly HashSet<object> _visited = new(ReferenceEqualityComparer.Instance);

        /// <summary>The memo of the type chains this walk resolved (OCE-I review P9), created at its first chain.</summary>
        private TypeReadRiskMemo? _typeMemo;

        /// <summary>Gets the number of objects expanded.</summary>
        public long Visits { get; private set; }

        /// <summary>Walks <paramref name="root"/> until a risk of the stop categories is found, or to the end.</summary>
        /// <param name="root">The tree.</param>
        /// <param name="complete">Receives whether the walk reached the end.</param>
        /// <returns>The risks found.</returns>
        public ExpressionUserCodeRisk Run(Expression root, out bool complete)
        {
            ExpressionUserCodeRisk found = ExpressionUserCodeRisk.None;
            Push(root);
            while (_pending.Count > 0)
            {
                Visits++;
                object item = _pending.Pop();
                found |= item is Expression node ? VisitNode(node) : VisitAuxiliary(item);
                if ((found & stopRisks) != ExpressionUserCodeRisk.None)
                {
                    complete = false;
                    return found;
                }
            }

            complete = true;
            return found;
        }

        /// <summary>Visits one node: returns its own risks and pushes what it holds.</summary>
        /// <param name="node">The node.</param>
        /// <returns>The risks of the node itself (its metadata, its value).</returns>
        private ExpressionUserCodeRisk VisitNode(Expression node)
        {
            switch (node)
            {
                case ConstantExpression constant:
                    return TypeRisk(constant, ref _typeMemo) | ConstantRisks(constant);
                case ParameterExpression parameter:
                    return TypeRisk(parameter, ref _typeMemo);
                case DefaultExpression @default:
                    return TypeRisk(@default, ref _typeMemo);
                case DebugInfoExpression:
                    return ExpressionUserCodeRisk.None;
                case RuntimeVariablesExpression variables:
                    PushAll(variables.Variables);
                    return ExpressionUserCodeRisk.None;
                case BinaryExpression binary:
                    Push(binary.Left);
                    Push(binary.Right);
                    Push(binary.Conversion);
                    return Risk(binary.Method) | TypeRisk(binary, ref _typeMemo);
                case UnaryExpression unary:
                    Push(unary.Operand);
                    return Risk(unary.Method) | TypeRisk(unary, ref _typeMemo);
                case MethodCallExpression call:
                    Push(call.Object);
                    PushAll(call.Arguments);
                    return Risk(call.Method);
                case MemberExpression member:
                    Push(member.Expression);
                    return Risk(member.Member);
                case LambdaExpression lambda:
                    PushAll(lambda.Parameters);
                    Push(lambda.Body);
                    return TypeRisk(lambda, ref _typeMemo);
                case InvocationExpression invocation:
                    Push(invocation.Expression);
                    PushAll(invocation.Arguments);
                    return TypeRisk(invocation, ref _typeMemo);
                case ConditionalExpression conditional:
                    Push(conditional.Test);
                    Push(conditional.IfTrue);
                    Push(conditional.IfFalse);
                    return TypeRisk(conditional, ref _typeMemo);
                case NewExpression creation:
                {
                    ExpressionUserCodeRisk risks = Risk(creation.Constructor) | TypeRisk(creation, ref _typeMemo);
                    if (creation.Members is { } members)
                    {
                        foreach (MemberInfo created in members) risks |= Risk(created);
                    }

                    PushAll(creation.Arguments);
                    return risks;
                }
                case NewArrayExpression array:
                    PushAll(array.Expressions);
                    return TypeRisk(array, ref _typeMemo);
                case MemberInitExpression memberInit:
                    Push(memberInit.NewExpression);
                    foreach (MemberBinding binding in memberInit.Bindings) Push(binding);
                    return ExpressionUserCodeRisk.None;
                case ListInitExpression listInit:
                    Push(listInit.NewExpression);
                    foreach (ElementInit initializer in listInit.Initializers) Push(initializer);
                    return ExpressionUserCodeRisk.None;
                case TypeBinaryExpression typeBinary:
                    Push(typeBinary.Expression);
                    return Risk(typeBinary.TypeOperand);
                case BlockExpression block:
                    PushAll(block.Variables);
                    PushAll(block.Expressions);
                    return TypeRisk(block, ref _typeMemo);
                case IndexExpression index:
                    Push(index.Object);
                    PushAll(index.Arguments);
                    return Risk(index.Indexer) | TypeRisk(index, ref _typeMemo);
                case SwitchExpression switchExpression:
                    Push(switchExpression.SwitchValue);
                    Push(switchExpression.DefaultBody);
                    foreach (SwitchCase switchCase in switchExpression.Cases) Push(switchCase);
                    return Risk(switchExpression.Comparison) | TypeRisk(switchExpression, ref _typeMemo);
                case TryExpression tryExpression:
                    Push(tryExpression.Body);
                    Push(tryExpression.Finally);
                    Push(tryExpression.Fault);
                    foreach (CatchBlock handler in tryExpression.Handlers) Push(handler);
                    return TypeRisk(tryExpression, ref _typeMemo);
                case LoopExpression loop:
                    Push(loop.Body);
                    return TypeRisk(loop, ref _typeMemo);
                case GotoExpression jump:
                    Push(jump.Value);
                    return TypeRisk(jump, ref _typeMemo);
                case LabelExpression label:
                    Push(label.DefaultValue);
                    return TypeRisk(label, ref _typeMemo);
                case DynamicExpression dynamic:
                    PushAll(dynamic.Arguments);
                    return Risk(dynamic.DelegateType);
                default:
                    // An extension node, or a node class this walk does not know: never read, assumed to reach user code.
                    return ExpressionUserCodeRisk.OpaqueNode;
            }
        }

        /// <summary>Visits an auxiliary object (a binding, an initializer, a switch case, a catch block): pushes what it holds.</summary>
        /// <param name="item">The auxiliary object.</param>
        /// <returns>The risks of the object itself (a reflection object foreign to the runtime, an unknown binding class).</returns>
        private ExpressionUserCodeRisk VisitAuxiliary(object item)
        {
            switch (item)
            {
                case MemberAssignment assignment:
                    Push(assignment.Expression);
                    return Risk(assignment.Member);
                case MemberMemberBinding memberBinding:
                    foreach (MemberBinding nested in memberBinding.Bindings) Push(nested);
                    return Risk(memberBinding.Member);
                case MemberListBinding listBinding:
                    foreach (ElementInit initializer in listBinding.Initializers) Push(initializer);
                    return Risk(listBinding.Member);
                case ElementInit initializer:
                    PushAll(initializer.Arguments);
                    return Risk(initializer.AddMethod);
                case SwitchCase switchCase:
                    PushAll(switchCase.TestValues);
                    Push(switchCase.Body);
                    return ExpressionUserCodeRisk.None;
                case CatchBlock handler:
                    Push(handler.Variable);
                    Push(handler.Filter);
                    Push(handler.Body);
                    return Risk(handler.Test);
                default:
                    // A binding of a class this walk does not know: assumed to reach user code.
                    return ExpressionUserCodeRisk.OpaqueNode;
            }
        }

        /// <summary>Pushes an object not yet met.</summary>
        /// <param name="item">The object, or <see langword="null"/>.</param>
        private void Push(object? item)
        {
            if (item is not null && _visited.Add(item)) _pending.Push(item);
        }

        /// <summary>Pushes the expressions not yet met.</summary>
        /// <param name="items">The expressions.</param>
        private void PushAll<T>(IReadOnlyList<T> items) where T : Expression
        {
            for (int i = 0; i < items.Count; i++) Push(items[i]);
        }
    }
}

/// <summary>
/// The categories of user code the engine may reach while it simplifies or compares a tree (mission OCE-I,
/// <see cref="ExpressionUserCodeReach"/>). An operation's guard counts the categories of its comparison policy.
/// </summary>
[Flags]
internal enum ExpressionUserCodeRisk
{
    /// <summary>No user code.</summary>
    None = 0,

    /// <summary>The <c>Equals</c> or <c>GetHashCode</c> of a constant value: called by the public comparer only (historical policy).</summary>
    ValueEquality = 1,

    /// <summary>The conversion of a numeric-like value (<c>ConstantNumeric</c> matching): reachable under every policy.</summary>
    Conversion = 2,

    /// <summary>A reflection or type object that is not the runtime's: its equality and members are user code.</summary>
    ForeignMetadata = 4,

    /// <summary>An extension node, a node or binding class the walk does not know: never read, assumed to reach user code.</summary>
    OpaqueNode = 8,

    /// <summary>Every category: the guard of the historical policy.</summary>
    All = ValueEquality | Conversion | ForeignMetadata | OpaqueNode,

    /// <summary>The categories that remain in an algebraic operation, whose decisions call no value equality (D1g).</summary>
    Algebraic = Conversion | ForeignMetadata | OpaqueNode,
}
