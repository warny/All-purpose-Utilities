using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Utils.Expressions;

namespace ExpressionSimplifierAudit;

/// <summary>
/// An oracle of the evaluations a <c>NaN</c> may absorb, built from the structure of the source alone (mission NAN, review P1.2),
/// independently of the engine's own decision (<c>CanAbsorbIntoNaN</c>). It reduces the source: every node whose value is
/// necessarily <c>NaN</c> by IEEE-754 arithmetic is replaced by a <c>NaN</c> constant, from the leaves up. The evaluations left in
/// the reduced tree are those no absorbing operation covers: the aggressive mode may drop the others, and only them.
/// </summary>
/// <remarks>
/// <para>
/// A node is necessarily <c>NaN</c> when it is a <c>NaN</c> constant; a closed subtree of constants, ordinary operators,
/// conversions and framework numeric functions whose value, computed by the framework, is <c>NaN</c> (<c>0 / 0</c>,
/// <c>(-1) ^ 0.5</c>); an ordinary unchecked, method-less <see cref="double"/>/<see cref="float"/> addition, subtraction,
/// multiplication or division with a necessarily-<c>NaN</c> operand; or an ordinary additive (multiplicative) chain whose constant
/// terms (factors) combine to <c>NaN</c> (<c>Infinity - Infinity</c>, <c>0 * Infinity</c>), whatever the other terms are. Powers,
/// remainders, comparisons, functions, custom, lifted and checked operators never absorb.
/// </para>
/// <para>
/// A closed subtree is replaced by its value whatever it is (so <c>(1 - 1) / (1 / 1)</c> becomes <c>0</c> and its parent sees a
/// constant), and the identities of the symbolic-equivalence contract (S3) that the specification grants on inert terms (parameters,
/// constants and ordinary arithmetic, no call, member or effect) are applied as stated by the contract, not as the engine implements
/// them: <c>t - t -&gt; 0</c> for structurally identical inert <c>t</c>, <c>t * 0 -&gt; 0</c>, <c>0 * t -&gt; 0</c> and
/// <c>0 / t -&gt; 0</c> for an inert <c>t</c>. So <c>(x - x) / (0 / x)</c> is <c>0 / 0</c>, a necessarily-<c>NaN</c> node under the
/// contract.
/// </para>
/// <para>
/// No user code is evaluated: a closed subtree is computed only when every node is a constant, an ordinary operator, a primitive
/// conversion or a public static method of <see cref="Math"/>, <see cref="MathF"/>, <see cref="double"/> or <see cref="float"/>.
/// </para>
/// </remarks>
internal static class NaNAbsorptionOracle
{
    /// <summary>The types whose static numeric functions a closed subtree may call.</summary>
    private static readonly Type[] FrameworkTypes = [typeof(Math), typeof(MathF), typeof(double), typeof(float)];

    /// <summary>Reduces <paramref name="source"/>: every necessarily-<c>NaN</c> node becomes a <c>NaN</c> constant of its type.</summary>
    /// <param name="source">The source tree.</param>
    /// <returns>The reduced tree, the very same instance when nothing is absorbed.</returns>
    public static Expression Reduce(Expression source) => new Reducer().Visit(source);

    /// <summary>Whether <paramref name="expression"/> is a <see cref="double"/> or <see cref="float"/> <c>NaN</c> constant.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns><see langword="true"/> for a <c>NaN</c> constant.</returns>
    public static bool IsNaN(Expression expression)
        => expression is ConstantExpression { Value: double d } ? double.IsNaN(d) : expression is ConstantExpression { Value: float f } && float.IsNaN(f);

    /// <summary>The bottom-up reduction.</summary>
    private sealed class Reducer : ExpressionVisitor
    {
        /// <inheritdoc/>
        protected override Expression VisitBinary(BinaryExpression node)
        {
            Expression visited = base.VisitBinary(node);
            if (visited is not BinaryExpression binary) return visited;
            if (TryEvaluateClosed(binary, out Expression? value)) return value;
            if (IsAbsorbing(binary))
            {
                if (IsNaN(binary.Left) || IsNaN(binary.Right)) return NaN(binary.Type);
                if (ChainConstantsAreNaN(binary)) return NaN(binary.Type);
                if (TryApplyContractIdentity(binary, out Expression? zero)) return zero;
            }

            return binary;
        }

        /// <inheritdoc/>
        protected override Expression VisitUnary(UnaryExpression node)
        {
            Expression visited = base.VisitUnary(node);
            if (visited is UnaryExpression { NodeType: ExpressionType.Negate, Method: null } negation
                && (negation.Type == typeof(double) || negation.Type == typeof(float))
                && IsNaN(negation.Operand))
            {
                return NaN(negation.Type);
            }

            return TryEvaluateClosed(visited, out Expression? value) ? value : visited;
        }

        /// <inheritdoc/>
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            Expression visited = base.VisitMethodCall(node);
            return TryEvaluateClosed(visited, out Expression? value) ? value : visited;
        }
    }

    /// <summary>Whether <paramref name="binary"/> is an ordinary IEEE operation returning <c>NaN</c> for a <c>NaN</c> operand.</summary>
    /// <param name="binary">The node.</param>
    /// <returns><see langword="true"/> for <c>+ - * /</c> of <see cref="double"/>/<see cref="float"/>, method-less, unchecked, not lifted.</returns>
    private static bool IsAbsorbing(BinaryExpression binary)
        => binary.Method is null
            && !binary.IsLifted
            && binary.NodeType is ExpressionType.Add or ExpressionType.Subtract or ExpressionType.Multiply or ExpressionType.Divide
            && (binary.Type == typeof(double) || binary.Type == typeof(float))
            && binary.Left.Type == binary.Type
            && binary.Right.Type == binary.Type;

    /// <summary>
    /// Whether the constant terms of the additive chain (or the constant factors of the multiplicative chain) rooted at
    /// <paramref name="binary"/> combine to <c>NaN</c>: the chain's value is then <c>NaN</c> whatever its other terms are.
    /// </summary>
    /// <param name="binary">An absorbing node.</param>
    /// <returns><see langword="true"/> when the constants of the chain give <c>NaN</c>.</returns>
    private static bool ChainConstantsAreNaN(BinaryExpression binary)
    {
        if (binary.NodeType is ExpressionType.Add or ExpressionType.Subtract)
        {
            var constants = new List<double>();
            CollectSigned(binary, false, constants);
            if (constants.Count < 2) return false;
            double sum = 0;
            foreach (double value in constants) sum += value;
            return double.IsNaN(sum);
        }

        if (binary.NodeType == ExpressionType.Multiply)
        {
            var constants = new List<double>();
            CollectFactors(binary, constants);
            if (constants.Count < 2) return false;
            double product = 1;
            foreach (double value in constants) product *= value;
            return double.IsNaN(product);
        }

        return false;
    }

    /// <summary>Collects the signed constant terms of an ordinary additive chain.</summary>
    /// <param name="node">A term or a chain node.</param>
    /// <param name="negative">Whether the node is subtracted.</param>
    /// <param name="constants">The constants.</param>
    private static void CollectSigned(Expression node, bool negative, List<double> constants)
    {
        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.Add } add when IsAbsorbing(add):
                CollectSigned(add.Left, negative, constants);
                CollectSigned(add.Right, negative, constants);
                break;
            case BinaryExpression { NodeType: ExpressionType.Subtract } subtract when IsAbsorbing(subtract):
                CollectSigned(subtract.Left, negative, constants);
                CollectSigned(subtract.Right, !negative, constants);
                break;
            case ConstantExpression { Value: double d }:
                constants.Add(negative ? -d : d);
                break;
            case ConstantExpression { Value: float f }:
                constants.Add(negative ? -f : f);
                break;
        }
    }

    /// <summary>Collects the constant factors of an ordinary multiplicative chain.</summary>
    /// <param name="node">A factor or a chain node.</param>
    /// <param name="constants">The constants.</param>
    private static void CollectFactors(Expression node, List<double> constants)
    {
        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.Multiply } multiply when IsAbsorbing(multiply):
                CollectFactors(multiply.Left, constants);
                CollectFactors(multiply.Right, constants);
                break;
            case ConstantExpression { Value: double d }:
                constants.Add(d);
                break;
            case ConstantExpression { Value: float f }:
                constants.Add(f);
                break;
        }
    }

    /// <summary>
    /// The identities the S3 contract grants on inert terms, as the contract states them: <c>t - t -&gt; 0</c>,
    /// <c>t * 0 -&gt; 0</c>, <c>0 * t -&gt; 0</c>, <c>0 / t -&gt; 0</c>.
    /// </summary>
    /// <param name="binary">An absorbing node, its operands reduced and neither a <c>NaN</c> constant.</param>
    /// <param name="zero">Receives the zero constant of the node's type.</param>
    /// <returns><see langword="true"/> when an identity applies.</returns>
    private static bool TryApplyContractIdentity(BinaryExpression binary, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expression? zero)
    {
        zero = null;
        bool applies = binary.NodeType switch
        {
            ExpressionType.Subtract => IsInert(binary.Left) && IsInert(binary.Right) && AuditText.Format(binary.Left) == AuditText.Format(binary.Right),
            ExpressionType.Multiply => (IsZero(binary.Left) && IsInert(binary.Right)) || (IsZero(binary.Right) && IsInert(binary.Left)),
            ExpressionType.Divide => IsZero(binary.Left) && IsInert(binary.Right),
            _ => false,
        };
        if (applies) zero = binary.Type == typeof(float) ? Expression.Constant(0f) : Expression.Constant(0.0);
        return applies;
    }

    /// <summary>Whether <paramref name="expression"/> is a zero constant.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns><see langword="true"/> for <c>0</c> or <c>-0</c>.</returns>
    private static bool IsZero(Expression expression)
        => expression is ConstantExpression { Value: double d } ? d == 0 : expression is ConstantExpression { Value: float f } && f == 0;

    /// <summary>Whether <paramref name="expression"/> is inert: parameters, constants and ordinary arithmetic only.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns><see langword="true"/> for an inert term.</returns>
    private static bool IsInert(Expression expression) => expression switch
    {
        ParameterExpression or ConstantExpression => true,
        UnaryExpression { NodeType: ExpressionType.Negate, Method: null } unary => IsInert(unary.Operand),
        BinaryExpression binary => binary.Method is null && binary.NodeType is ExpressionType.Add or ExpressionType.Subtract or ExpressionType.Multiply or ExpressionType.Divide or ExpressionType.Power
            && IsInert(binary.Left) && IsInert(binary.Right),
        _ => false,
    };

    /// <summary>
    /// Computes a closed node (every operand a constant) when it only involves ordinary operators, primitive conversions and
    /// framework numeric functions, and replaces it by its value.
    /// </summary>
    /// <param name="node">The node, its children already reduced.</param>
    /// <param name="value">Receives the constant.</param>
    /// <returns><see langword="true"/> when the node is closed and computed.</returns>
    private static bool TryEvaluateClosed(Expression node, out Expression value)
    {
        value = node;
        if (node.Type != typeof(double) && node.Type != typeof(float)) return false;
        bool closed = node switch
        {
            BinaryExpression binary => (binary.Method is null || Array.IndexOf(FrameworkTypes, binary.Method.DeclaringType) >= 0) && binary.Left is ConstantExpression && binary.Right is ConstantExpression,
            UnaryExpression unary => unary.Method is null && unary.NodeType is ExpressionType.Convert or ExpressionType.Negate && unary.Operand is ConstantExpression { Value: not null } operand && operand.Type.IsPrimitive,
            MethodCallExpression call => call.Object is null && Array.IndexOf(FrameworkTypes, call.Method.DeclaringType) >= 0 && call.Method.IsPublic
                && call.Arguments.All(argument => argument is ConstantExpression { Value: not null } constant && constant.Type.IsPrimitive),
            _ => false,
        };
        if (!closed) return false;
        object? result;
        try
        {
            result = Expression.Lambda(node).Compile().DynamicInvoke();
        }
        catch (TargetInvocationException)
        {
            return false;
        }

        if (result is null) return false;
        value = Expression.Constant(result, node.Type);
        return true;
    }

    /// <summary>A <c>NaN</c> constant of <paramref name="type"/>.</summary>
    /// <param name="type"><see cref="double"/> or <see cref="float"/>.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression NaN(Type type) => type == typeof(float) ? Expression.Constant(float.NaN) : Expression.Constant(double.NaN);

    /// <summary>Whether <paramref name="inner"/> is a subsequence of <paramref name="outer"/> (same order, possibly fewer entries).</summary>
    /// <param name="inner">The shorter sequence.</param>
    /// <param name="outer">The longer sequence.</param>
    /// <returns><see langword="true"/> for a subsequence.</returns>
    public static bool IsSubsequence(IReadOnlyList<string> inner, IReadOnlyList<string> outer)
    {
        int index = 0;
        foreach (string entry in outer)
        {
            if (index < inner.Count && inner[index] == entry) index++;
        }

        return index == inner.Count;
    }
}

/// <summary>Deterministic functions of the <c>NaN</c> scenarios of the effect campaign (mission NAN, review P1.2).</summary>
public static class NaNScenarioFunctions
{
    /// <summary>A declared deterministic function that throws for a negative argument and logs nothing (it has no effect).</summary>
    /// <param name="x">The argument.</param>
    /// <returns><c>2 * x</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="x"/> is negative.</exception>
    [Deterministic]
    public static double Checked(double x) => x < 0 ? throw new ArgumentOutOfRangeException(nameof(x)) : 2 * x;
}
