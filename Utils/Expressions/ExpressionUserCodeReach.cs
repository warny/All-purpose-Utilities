using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Utils.Mathematics.Expressions;
using Utils.Objects;

namespace Utils.Expressions;

/// <summary>
/// Decides whether simplifying or comparing a tree can run user code (review P1.2 of mission DUAL,
/// <c>docs/expressions/SimplifierFlatten.md</c> §29): whether it holds a constant whose <see cref="object.Equals(object?)"/>
/// or <see cref="object.GetHashCode"/> the public comparer may call and that is not fixed framework behavior.
/// </summary>
/// <remarks>
/// <para>
/// <b>The only user code the engine reaches.</b> The simplifier never evaluates the tree (see the remarks of
/// <c>ExpressionSimplifier</c>, "User code during simplification"): the user code it runs while simplifying is the
/// <see cref="object.Equals(object?)"/> and <see cref="object.GetHashCode"/> of constant values that
/// <see cref="ExpressionComparer"/> calls (<c>ConstantsEqual</c>, <c>HashConstantValue</c>). The comparer never calls them for
/// a constant whose declared type is a native numeric type (exact numeric model), for a <see langword="null"/> value or for a
/// known-safe value (<see cref="ExpressionComparer.IsKnownSafeConstantValue(object)"/>). Of the other values, a primitive or a
/// <see cref="decimal"/> runs framework code only, and so does a reference type that overrides neither method (the methods of
/// <see cref="object"/>, reference identity); every other value may run user code: a value type (whose inherited
/// <see cref="ValueType.Equals(object?)"/> compares its fields with their own methods) or a type that overrides either method.
/// Custom reflection objects (<see cref="MethodInfo"/> or <see cref="Type"/> subclasses) are out of the contract, as for the
/// comparison memos (S5 P3, P9, P15).
/// </para>
/// <para>
/// <b>Exactness of the walk.</b> Every node kind of the framework is walked through the properties that hold expressions
/// (bindings and initializers included); an extension node, or a node of a class this walk does not know, is assumed to reach
/// user code without reading any of its members (ETC R4: no virtual member of an unknown node runs). Shared sub-trees are
/// visited once (a reference set), so the walk is linear in the number of distinct nodes; it is iterative, so a deep tree
/// cannot exhaust the stack. It consumes no budget: it runs at most once per public operation (the decision is kept by the
/// session), on an input already validated, so the budgets of an operation stay those of <c>master</c>.
/// </para>
/// </remarks>
internal static class ExpressionUserCodeReach
{
    /// <summary>The decision per runtime type of a constant value (held weakly, so a collectible type can still be unloaded).</summary>
    private static readonly ConditionalWeakTable<Type, StrongBox<bool>> TypeDecisions = new();

    /// <summary>The native numeric types, whose constants the comparer compares by their exact value, never by their own methods.</summary>
    private static readonly HashSet<Type> NumericTypes = [.. Types.Number];

    /// <summary>Determines whether simplifying or comparing <paramref name="root"/> can run user code.</summary>
    /// <param name="root">The tree, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the tree holds a constant (or a node) that may run user code when compared or hashed.</returns>
    internal static bool MayReachUserCode(Expression? root)
    {
        if (root is null) return false;

        var pending = new Stack<Expression>();
        var visited = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        Push(pending, visited, root);
        while (pending.Count > 0)
        {
            if (VisitNode(pending.Pop(), pending, visited)) return true;
        }

        return false;
    }

    /// <summary>Visits one node: decides it, or pushes its children.</summary>
    /// <param name="node">The node.</param>
    /// <param name="pending">The nodes left to visit.</param>
    /// <param name="visited">The nodes already pushed.</param>
    /// <returns><see langword="true"/> when the node may run user code.</returns>
    private static bool VisitNode(Expression node, Stack<Expression> pending, HashSet<Expression> visited)
    {
        switch (node)
        {
            case ConstantExpression constant:
                return MayRunUserCode(constant);
            case ParameterExpression or DefaultExpression or DebugInfoExpression or RuntimeVariablesExpression:
                return false;
            case BinaryExpression binary:
                Push(pending, visited, binary.Left);
                Push(pending, visited, binary.Right);
                Push(pending, visited, binary.Conversion);
                return false;
            case UnaryExpression unary:
                Push(pending, visited, unary.Operand);
                return false;
            case MethodCallExpression call:
                Push(pending, visited, call.Object);
                PushAll(pending, visited, call.Arguments);
                return false;
            case MemberExpression member:
                Push(pending, visited, member.Expression);
                return false;
            case LambdaExpression lambda:
                Push(pending, visited, lambda.Body);
                return false;
            case InvocationExpression invocation:
                Push(pending, visited, invocation.Expression);
                PushAll(pending, visited, invocation.Arguments);
                return false;
            case ConditionalExpression conditional:
                Push(pending, visited, conditional.Test);
                Push(pending, visited, conditional.IfTrue);
                Push(pending, visited, conditional.IfFalse);
                return false;
            case NewExpression creation:
                PushAll(pending, visited, creation.Arguments);
                return false;
            case NewArrayExpression array:
                PushAll(pending, visited, array.Expressions);
                return false;
            case MemberInitExpression memberInit:
                Push(pending, visited, memberInit.NewExpression);
                PushBindings(pending, visited, memberInit.Bindings);
                return false;
            case ListInitExpression listInit:
                Push(pending, visited, listInit.NewExpression);
                PushInitializers(pending, visited, listInit.Initializers);
                return false;
            case TypeBinaryExpression typeBinary:
                Push(pending, visited, typeBinary.Expression);
                return false;
            case BlockExpression block:
                PushAll(pending, visited, block.Expressions);
                return false;
            case IndexExpression index:
                Push(pending, visited, index.Object);
                PushAll(pending, visited, index.Arguments);
                return false;
            case SwitchExpression switchExpression:
                Push(pending, visited, switchExpression.SwitchValue);
                Push(pending, visited, switchExpression.DefaultBody);
                foreach (SwitchCase switchCase in switchExpression.Cases)
                {
                    PushAll(pending, visited, switchCase.TestValues);
                    Push(pending, visited, switchCase.Body);
                }

                return false;
            case TryExpression tryExpression:
                Push(pending, visited, tryExpression.Body);
                Push(pending, visited, tryExpression.Finally);
                Push(pending, visited, tryExpression.Fault);
                foreach (CatchBlock handler in tryExpression.Handlers)
                {
                    Push(pending, visited, handler.Filter);
                    Push(pending, visited, handler.Body);
                }

                return false;
            case LoopExpression loop:
                Push(pending, visited, loop.Body);
                return false;
            case GotoExpression jump:
                Push(pending, visited, jump.Value);
                return false;
            case LabelExpression label:
                Push(pending, visited, label.DefaultValue);
                return false;
            case DynamicExpression dynamic:
                PushAll(pending, visited, dynamic.Arguments);
                return false;
            default:
                // An extension node, or a node class this walk does not know: never read, assumed to reach user code.
                return true;
        }
    }

    /// <summary>Determines whether the comparer may run user code on <paramref name="constant"/> (see the type remarks).</summary>
    /// <param name="constant">The constant.</param>
    /// <returns><see langword="true"/> when its value may run user code when compared or hashed.</returns>
    internal static bool MayRunUserCode(ConstantExpression constant)
    {
        if (constant.Value is not { } value || NumericTypes.Contains(constant.Type)) return false;
        if (ExpressionComparer.IsKnownSafeConstantValue(value)) return false;
        return TypeMayRunUserCode(value.GetType());
    }

    /// <summary>Determines whether the <see cref="object.Equals(object?)"/> or <see cref="object.GetHashCode"/> of a runtime type may be user code.</summary>
    /// <param name="type">The runtime type of a constant value.</param>
    /// <returns><see langword="true"/> unless the type is a primitive, <see cref="decimal"/>, or a reference type overriding neither method.</returns>
    private static bool TypeMayRunUserCode(Type type)
    {
        if (TypeDecisions.TryGetValue(type, out StrongBox<bool>? known)) return known.Value;

        bool decision;
        if (type.IsPrimitive || type == typeof(decimal))
        {
            decision = false;
        }
        else if (type.IsValueType)
        {
            decision = true;
        }
        else
        {
            MethodInfo? equals = type.GetMethod(nameof(Equals), BindingFlags.Public | BindingFlags.Instance, null, [typeof(object)], null);
            MethodInfo? hash = type.GetMethod(nameof(GetHashCode), BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            decision = equals?.DeclaringType != typeof(object) || hash?.DeclaringType != typeof(object);
        }

        TypeDecisions.AddOrUpdate(type, new StrongBox<bool>(decision));
        return decision;
    }

    /// <summary>Pushes a child not yet seen.</summary>
    /// <param name="pending">The nodes left to visit.</param>
    /// <param name="visited">The nodes already pushed.</param>
    /// <param name="child">The child, or <see langword="null"/>.</param>
    private static void Push(Stack<Expression> pending, HashSet<Expression> visited, Expression? child)
    {
        if (child is not null && visited.Add(child)) pending.Push(child);
    }

    /// <summary>Pushes the children not yet seen.</summary>
    /// <param name="pending">The nodes left to visit.</param>
    /// <param name="visited">The nodes already pushed.</param>
    /// <param name="children">The children.</param>
    private static void PushAll(Stack<Expression> pending, HashSet<Expression> visited, IReadOnlyList<Expression> children)
    {
        for (int i = 0; i < children.Count; i++) Push(pending, visited, children[i]);
    }

    /// <summary>Pushes the expressions of member bindings, nested bindings and list initializers included.</summary>
    /// <param name="pending">The nodes left to visit.</param>
    /// <param name="visited">The nodes already pushed.</param>
    /// <param name="bindings">The bindings.</param>
    private static void PushBindings(Stack<Expression> pending, HashSet<Expression> visited, IReadOnlyList<MemberBinding> bindings)
    {
        var pendingBindings = new Stack<MemberBinding>();
        for (int i = 0; i < bindings.Count; i++) pendingBindings.Push(bindings[i]);
        while (pendingBindings.Count > 0)
        {
            switch (pendingBindings.Pop())
            {
                case MemberAssignment assignment:
                    Push(pending, visited, assignment.Expression);
                    break;
                case MemberMemberBinding memberBinding:
                    foreach (MemberBinding nested in memberBinding.Bindings) pendingBindings.Push(nested);
                    break;
                case MemberListBinding listBinding:
                    PushInitializers(pending, visited, listBinding.Initializers);
                    break;
            }
        }
    }

    /// <summary>Pushes the arguments of list initializers.</summary>
    /// <param name="pending">The nodes left to visit.</param>
    /// <param name="visited">The nodes already pushed.</param>
    /// <param name="initializers">The initializers.</param>
    private static void PushInitializers(Stack<Expression> pending, HashSet<Expression> visited, IReadOnlyList<ElementInit> initializers)
    {
        for (int i = 0; i < initializers.Count; i++) PushAll(pending, visited, initializers[i].Arguments);
    }
}
