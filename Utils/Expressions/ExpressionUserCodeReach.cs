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
/// <b>Classification of a value</b> (by its runtime type, which <see cref="object.GetType"/>, not virtual, gives without running any of
/// its code). No user code: a primitive, <see cref="decimal"/>, and a reference type that neither overrides <c>Equals(object)</c> nor
/// <c>GetHashCode()</c> (anywhere below <see cref="object"/>: an inherited override counts) nor implements <see cref="IConvertible"/>
/// or <c>INumber&lt;T&gt;</c>. Possible user code: every value type other than the primitives and <see cref="decimal"/> (the inherited
/// <see cref="ValueType.Equals(object?)"/> compares the fields with their own methods, and a field may hold a user reference), every
/// type with such an override, a method hiding one (<see langword="new"/>, conservatively), a numeric-like type, and any type whose
/// methods cannot be resolved without ambiguity or error: the classification never throws, it answers "possible". No method of the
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
/// stack. It consumes no budget, and is bounded by the input itself: it runs only when a mechanism of the convention needs the
/// decision, at most once per operation chain that owns an input (the session shares the decision with the operations that inherit
/// it), and its work is reported by <c>UserCodeReachScans</c> and <c>UserCodeReachVisits</c>.
/// </para>
/// </remarks>
internal static class ExpressionUserCodeReach
{
    /// <summary>The decision per runtime type of a constant value (held weakly, so a collectible type can still be unloaded).</summary>
    private static readonly ConditionalWeakTable<Type, StrongBox<bool>> TypeDecisions = new();

    /// <summary>The native numeric types, whose constants the comparer compares by their exact value, never by their own methods.</summary>
    private static readonly HashSet<Type> NumericTypes = [.. Types.Number];

    /// <summary>The class of the runtime's own <see cref="Type"/> objects.</summary>
    private static readonly Type RuntimeTypeClass = typeof(object).GetType();

    /// <summary>Determines whether simplifying or comparing <paramref name="root"/> can run user code.</summary>
    /// <param name="root">The tree, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the tree holds a value, a reflection object or a node that may run user code.</returns>
    internal static bool MayReachUserCode(Expression? root, bool conversionOnly = false)
    {
        if (root is null) return false;

        var walk = new Walk { ConversionOnly = conversionOnly };
        bool found = walk.Run(root);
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
    internal static bool MayRunUserCode(ConstantExpression constant)
    {
        if (constant.Value is not { } value || NumericTypes.Contains(constant.Type)) return false;
        if (ExpressionComparer.IsKnownSafeConstantValue(value)) return false;
        return TypeMayRunUserCode(value.GetType());
    }

    /// <summary>
    /// Mission OCE (experimental): whether a rule may run user code on <paramref name="constant"/> when opaque constants are
    /// compared by reference: only the conversions of a numeric-like value (<see cref="IConvertible"/>, <c>INumber&lt;T&gt;</c>)
    /// that the matching of a <c>ConstantNumeric</c> rule parameter performs.
    /// </summary>
    /// <param name="constant">The constant.</param>
    /// <returns><see langword="true"/> when its value may run user code when converted.</returns>
    internal static bool MayRunConversionCode(ConstantExpression constant)
    {
        if (constant.Value is not { } value || NumericTypes.Contains(constant.Type)) return false;
        if (ExpressionComparer.IsKnownSafeConstantValue(value)) return false;
        Type type = value.GetType();
        if (type.IsPrimitive || type == typeof(decimal)) return false;
        if (IsForeign(type)) return true;
        try
        {
            if (typeof(IConvertible).IsAssignableFrom(type)) return true;
            foreach (Type contract in type.GetInterfaces())
            {
                if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(INumber<>)) return true;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return true;
        }

        return false;
    }

    /// <summary>Determines whether a reflection object is foreign to the runtime, so that its own equality is user code.</summary>
    /// <param name="member">The reflection object, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for a non-runtime object.</returns>
    private static bool IsForeign(MemberInfo? member) => member is not null && !ExpressionReflectionProvenance.IsRuntime(member);

    /// <summary>Determines whether a type object is foreign to the runtime (a <see cref="Type"/> subclass, a builder).</summary>
    /// <param name="type">The type object, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> for a non-runtime type object.</returns>
    private static bool IsForeign(Type? type) => type is not null && !ReferenceEquals(type.GetType(), RuntimeTypeClass);

    /// <summary>Determines whether the <c>Equals</c>, <c>GetHashCode</c> or conversions of a runtime type may be user code.</summary>
    /// <param name="type">The runtime type of a constant value.</param>
    /// <returns><see langword="true"/> unless the type is a primitive, <see cref="decimal"/>, or a reference type with none of them.</returns>
    private static bool TypeMayRunUserCode(Type type)
    {
        if (TypeDecisions.TryGetValue(type, out StrongBox<bool>? known)) return known.Value;

        bool decision;
        try
        {
            decision = ClassifyType(type);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // An ambiguity or a load failure of the reflection: classified conservatively, never propagated.
            decision = true;
        }

        TypeDecisions.AddOrUpdate(type, new StrongBox<bool>(decision));
        return decision;
    }

    /// <summary>The classification of <see cref="TypeMayRunUserCode"/>, which may throw on a broken type.</summary>
    /// <param name="type">The runtime type.</param>
    /// <returns>The decision.</returns>
    private static bool ClassifyType(Type type)
    {
        if (type.IsPrimitive || type == typeof(decimal)) return false;
        if (type.IsValueType || IsForeign(type)) return true;
        if (typeof(IConvertible).IsAssignableFrom(type)) return true;
        foreach (Type contract in type.GetInterfaces())
        {
            if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(INumber<>)) return true;
        }

        MethodInfo? equals = type.GetMethod(nameof(Equals), BindingFlags.Public | BindingFlags.Instance, null, [typeof(object)], null);
        MethodInfo? hash = type.GetMethod(nameof(GetHashCode), BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
        return equals?.DeclaringType != typeof(object) || hash?.DeclaringType != typeof(object);
    }

    /// <summary>One walk: the objects left to expand, the objects already met, and the work done.</summary>
    private sealed class Walk
    {
        /// <summary>The objects left to expand (expressions and auxiliary objects).</summary>
        private readonly Stack<object> _pending = new();

        /// <summary>The objects already pushed, by reference.</summary>
        private readonly HashSet<object> _visited = new(ReferenceEqualityComparer.Instance);

        /// <summary>Mission OCE (experimental, g): whether a constant counts only for its conversions.</summary>
        public bool ConversionOnly { get; init; }

        /// <summary>Gets the number of objects expanded.</summary>
        public long Visits { get; private set; }

        /// <summary>Walks <paramref name="root"/> until an object that may run user code is found.</summary>
        /// <param name="root">The tree.</param>
        /// <returns><see langword="true"/> when one is found.</returns>
        public bool Run(Expression root)
        {
            Push(root);
            while (_pending.Count > 0)
            {
                Visits++;
                object item = _pending.Pop();
                if (item is Expression node ? VisitNode(node) : VisitAuxiliary(item)) return true;
            }

            return false;
        }

        /// <summary>Visits one node: decides it, or pushes what it holds.</summary>
        /// <param name="node">The node.</param>
        /// <returns><see langword="true"/> when the node may run user code.</returns>
        private bool VisitNode(Expression node)
        {
            switch (node)
            {
                case ConstantExpression constant:
                    return IsForeign(constant.Type) || (ConversionOnly ? MayRunConversionCode(constant) : MayRunUserCode(constant));
                case ParameterExpression parameter:
                    return IsForeign(parameter.Type);
                case DefaultExpression @default:
                    return IsForeign(@default.Type);
                case DebugInfoExpression:
                    return false;
                case RuntimeVariablesExpression variables:
                    PushAll(variables.Variables);
                    return false;
                case BinaryExpression binary:
                    if (IsForeign(binary.Method)) return true;
                    Push(binary.Left);
                    Push(binary.Right);
                    Push(binary.Conversion);
                    return IsForeign(binary.Type);
                case UnaryExpression unary:
                    if (IsForeign(unary.Method)) return true;
                    Push(unary.Operand);
                    return IsForeign(unary.Type);
                case MethodCallExpression call:
                    if (IsForeign(call.Method)) return true;
                    Push(call.Object);
                    PushAll(call.Arguments);
                    return false;
                case MemberExpression member:
                    if (IsForeign(member.Member)) return true;
                    Push(member.Expression);
                    return false;
                case LambdaExpression lambda:
                    if (IsForeign(lambda.Type)) return true;
                    PushAll(lambda.Parameters);
                    Push(lambda.Body);
                    return false;
                case InvocationExpression invocation:
                    Push(invocation.Expression);
                    PushAll(invocation.Arguments);
                    return IsForeign(invocation.Type);
                case ConditionalExpression conditional:
                    Push(conditional.Test);
                    Push(conditional.IfTrue);
                    Push(conditional.IfFalse);
                    return IsForeign(conditional.Type);
                case NewExpression creation:
                    if (IsForeign(creation.Constructor) || IsForeign(creation.Type)) return true;
                    if (creation.Members is { } members)
                    {
                        foreach (MemberInfo created in members)
                        {
                            if (IsForeign(created)) return true;
                        }
                    }

                    PushAll(creation.Arguments);
                    return false;
                case NewArrayExpression array:
                    PushAll(array.Expressions);
                    return IsForeign(array.Type);
                case MemberInitExpression memberInit:
                    Push(memberInit.NewExpression);
                    foreach (MemberBinding binding in memberInit.Bindings) Push(binding);
                    return false;
                case ListInitExpression listInit:
                    Push(listInit.NewExpression);
                    foreach (ElementInit initializer in listInit.Initializers) Push(initializer);
                    return false;
                case TypeBinaryExpression typeBinary:
                    Push(typeBinary.Expression);
                    return IsForeign(typeBinary.TypeOperand);
                case BlockExpression block:
                    PushAll(block.Variables);
                    PushAll(block.Expressions);
                    return IsForeign(block.Type);
                case IndexExpression index:
                    if (IsForeign(index.Indexer)) return true;
                    Push(index.Object);
                    PushAll(index.Arguments);
                    return IsForeign(index.Type);
                case SwitchExpression switchExpression:
                    if (IsForeign(switchExpression.Comparison)) return true;
                    Push(switchExpression.SwitchValue);
                    Push(switchExpression.DefaultBody);
                    foreach (SwitchCase switchCase in switchExpression.Cases) Push(switchCase);
                    return IsForeign(switchExpression.Type);
                case TryExpression tryExpression:
                    Push(tryExpression.Body);
                    Push(tryExpression.Finally);
                    Push(tryExpression.Fault);
                    foreach (CatchBlock handler in tryExpression.Handlers) Push(handler);
                    return IsForeign(tryExpression.Type);
                case LoopExpression loop:
                    Push(loop.Body);
                    return IsForeign(loop.Type);
                case GotoExpression jump:
                    Push(jump.Value);
                    return IsForeign(jump.Type);
                case LabelExpression label:
                    Push(label.DefaultValue);
                    return IsForeign(label.Type);
                case DynamicExpression dynamic:
                    PushAll(dynamic.Arguments);
                    return IsForeign(dynamic.DelegateType);
                default:
                    // An extension node, or a node class this walk does not know: never read, assumed to reach user code.
                    return true;
            }
        }

        /// <summary>Visits an auxiliary object (a binding, an initializer, a switch case, a catch block): pushes what it holds.</summary>
        /// <param name="item">The auxiliary object.</param>
        /// <returns><see langword="true"/> when it holds a reflection object foreign to the runtime.</returns>
        private bool VisitAuxiliary(object item)
        {
            switch (item)
            {
                case MemberAssignment assignment:
                    if (IsForeign(assignment.Member)) return true;
                    Push(assignment.Expression);
                    return false;
                case MemberMemberBinding memberBinding:
                    if (IsForeign(memberBinding.Member)) return true;
                    foreach (MemberBinding nested in memberBinding.Bindings) Push(nested);
                    return false;
                case MemberListBinding listBinding:
                    if (IsForeign(listBinding.Member)) return true;
                    foreach (ElementInit initializer in listBinding.Initializers) Push(initializer);
                    return false;
                case ElementInit initializer:
                    if (IsForeign(initializer.AddMethod)) return true;
                    PushAll(initializer.Arguments);
                    return false;
                case SwitchCase switchCase:
                    PushAll(switchCase.TestValues);
                    Push(switchCase.Body);
                    return false;
                case CatchBlock handler:
                    if (IsForeign(handler.Test)) return true;
                    Push(handler.Variable);
                    Push(handler.Filter);
                    Push(handler.Body);
                    return false;
                default:
                    // A binding of a class this walk does not know: assumed to reach user code.
                    return true;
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
