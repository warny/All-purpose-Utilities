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
    /// <remarks>
    /// Review P2: the constants are combined in the type of the chain, <see cref="float"/> or <see cref="double"/>, so a
    /// <see cref="float"/> chain overflows (and gives <c>Infinity - Infinity</c> or <c>0 * Infinity</c>) where a <see cref="double"/>
    /// computation would not. They are combined in collection order (left to right, the subtracted ones negated), the order the
    /// engine's own aggregation uses; another order is a reassociation the S3 contract allows (the oracle then states one of the
    /// admissible results, see <c>SimplifierFlatten.md</c> §28.15).
    /// </remarks>
    private static bool ChainConstantsAreNaN(BinaryExpression binary)
    {
        var constants = new List<ConstantExpression>();
        var signs = new List<bool>();
        if (binary.NodeType is ExpressionType.Add or ExpressionType.Subtract) CollectSigned(binary, false, constants, signs);
        else if (binary.NodeType == ExpressionType.Multiply) CollectFactors(binary, constants);
        else return false;
        if (constants.Count < 2) return false;

        bool additive = binary.NodeType != ExpressionType.Multiply;
        if (binary.Type == typeof(float))
        {
            float accumulator = additive ? 0f : 1f;
            for (int index = 0; index < constants.Count; index++)
            {
                float value = (float)constants[index].Value!;
                if (additive) accumulator = signs[index] ? accumulator - value : accumulator + value;
                else accumulator *= value;
            }

            return float.IsNaN(accumulator);
        }

        double total = additive ? 0.0 : 1.0;
        for (int index = 0; index < constants.Count; index++)
        {
            double value = (double)constants[index].Value!;
            if (additive) total = signs[index] ? total - value : total + value;
            else total *= value;
        }

        return double.IsNaN(total);
    }

    /// <summary>Collects the constant terms of an ordinary additive chain of one type, with whether each is subtracted.</summary>
    /// <param name="node">A term or a chain node.</param>
    /// <param name="negative">Whether the node is subtracted.</param>
    /// <param name="constants">The constants.</param>
    /// <param name="signs">Whether each constant is subtracted.</param>
    private static void CollectSigned(Expression node, bool negative, List<ConstantExpression> constants, List<bool> signs)
    {
        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.Add } add when IsAbsorbing(add):
                CollectSigned(add.Left, negative, constants, signs);
                CollectSigned(add.Right, negative, constants, signs);
                break;
            case BinaryExpression { NodeType: ExpressionType.Subtract } subtract when IsAbsorbing(subtract):
                CollectSigned(subtract.Left, negative, constants, signs);
                CollectSigned(subtract.Right, !negative, constants, signs);
                break;
            case ConstantExpression { Value: double or float } constant:
                constants.Add(constant);
                signs.Add(negative);
                break;
        }
    }

    /// <summary>Collects the constant factors of an ordinary multiplicative chain of one type.</summary>
    /// <param name="node">A factor or a chain node.</param>
    /// <param name="constants">The constants.</param>
    private static void CollectFactors(Expression node, List<ConstantExpression> constants)
    {
        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.Multiply } multiply when IsAbsorbing(multiply):
                CollectFactors(multiply.Left, constants);
                CollectFactors(multiply.Right, constants);
                break;
            case ConstantExpression { Value: double or float } constant:
                constants.Add(constant);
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
    /// <remarks>
    /// Review P1: <c>t - t</c> requires the two operands to be the same term, decided by the engine's raw structural equality
    /// (<c>ExpressionComparer.StructuralEqualsRaw</c>: no simplification, no user code, free parameters by reference, operators,
    /// types, methods and numeric constant values compared, lambda-bound parameters by position), never by their text: two distinct
    /// parameters named <c>x</c> print alike and are different terms.
    /// </remarks>
    private static bool TryApplyContractIdentity(BinaryExpression binary, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expression? zero)
    {
        zero = null;
        bool applies = binary.NodeType switch
        {
            ExpressionType.Subtract => IsInert(binary.Left) && IsInert(binary.Right) && EngineInternals.StructuralEqualsRaw(binary.Left, binary.Right),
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

    /// <summary>
    /// Whether <paramref name="expression"/> is inert in the oracle's domain (review P1): parameters and constants of
    /// <see cref="double"/> or <see cref="float"/>, combined by ordinary method-less negation, addition, subtraction, multiplication
    /// and division of the same type, which IEEE-754 never makes throw. An integral or decimal division, a checked, lifted or
    /// user-defined operator, a conversion, a call, a member read or any other node is not inert: its evaluation may throw or be
    /// observable.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <returns><see langword="true"/> for an inert term.</returns>
    private static bool IsInert(Expression expression) => expression switch
    {
        ParameterExpression parameter => IsFloating(parameter.Type),
        ConstantExpression constant => constant.Value is double or float && IsFloating(constant.Type),
        UnaryExpression { NodeType: ExpressionType.Negate, Method: null } unary => IsFloating(unary.Type) && !unary.IsLifted && IsInert(unary.Operand),
        BinaryExpression binary => IsAbsorbing(binary) && IsInert(binary.Left) && IsInert(binary.Right),
        _ => false,
    };

    /// <summary>Whether <paramref name="type"/> is <see cref="double"/> or <see cref="float"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns><see langword="true"/> for a binary floating-point type.</returns>
    private static bool IsFloating(Type type) => type == typeof(double) || type == typeof(float);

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

    /// <summary>One self-check of the oracle.</summary>
    /// <param name="Name">The check.</param>
    /// <param name="Expected">What the check expects.</param>
    /// <param name="Observed">What the oracle gave.</param>
    /// <param name="Passed">Whether it matches.</param>
    public sealed record SelfCheck(string Name, string Expected, string Observed, bool Passed);

    /// <summary>
    /// The self-checks of the oracle (review P1, P2), run by the effect campaign: structural identity of <c>t - t</c> (the same
    /// parameter twice, two distinct parameters of one name and type, which print alike), the inert domain (an integral division,
    /// a checked operation), the numeric domain of the aggregation (<see cref="float"/> chains overflow where <see cref="double"/>
    /// ones do not, signed zeros, subnormals, explicit <c>NaN</c>, <c>Infinity - Infinity</c>, <c>0 * Infinity</c>), and that an
    /// observable evaluation outside an absorbed region stays in the reduction (so its loss is reported).
    /// </summary>
    /// <returns>The results.</returns>
    public static IEnumerable<SelfCheck> SelfChecks()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression sameNameX = Expression.Parameter(typeof(double), "x");
        ParameterExpression xf = Expression.Parameter(typeof(float), "xf");
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        Expression next = Expression.Call(typeof(EffectLeaves).GetMethod(nameof(EffectLeaves.Next))!);
        Expression ZeroOverZero(Expression numerator) => Expression.Divide(numerator, Expression.Divide(Expression.Constant(0.0), x));
        Expression integerDivision = Expression.Convert(Expression.Divide(Expression.Constant(10), i), typeof(double));
        Expression Inf(double sign = 1) => Expression.Constant(sign * double.PositiveInfinity);
        var cases = new (string Name, Expression Tree, bool ExpectNaN)[]
        {
            ("same parameter twice: Next() * ((x - x) / (0 / x))", Expression.Multiply(next, ZeroOverZero(Expression.Subtract(x, x))), true),
            ("two parameters named x: Next() * ((x - x') / (0 / x))", Expression.Multiply(next, ZeroOverZero(Expression.Subtract(x, sameNameX))), false),
            ("integral division is not inert: Next() * ((d - d) / (0 / x)), d = (double)(10 / i)", Expression.Multiply(next, ZeroOverZero(Expression.Subtract(integerDivision, integerDivision))), false),
            ("checked addition is not inert", Expression.Multiply(next, ZeroOverZero(Expression.Subtract(Expression.AddChecked(x, x), Expression.AddChecked(x, x)))), false),
            ("float sum overflows: ((xf + MaxF) + MaxF) - Infinity", Expression.Subtract(Expression.Add(Expression.Add(xf, Expression.Constant(float.MaxValue)), Expression.Constant(float.MaxValue)), Expression.Constant(float.PositiveInfinity)), true),
            ("double sum of the same values: ((x + MaxF) + MaxF) - Infinity", Expression.Subtract(Expression.Add(Expression.Add(x, Expression.Constant((double)float.MaxValue)), Expression.Constant((double)float.MaxValue)), Inf()), false),
            ("double sum overflows: ((x + MaxD) + MaxD) - Infinity", Expression.Subtract(Expression.Add(Expression.Add(x, Expression.Constant(double.MaxValue)), Expression.Constant(double.MaxValue)), Inf()), true),
            ("float product overflows: ((xf * MaxF) * 10f) * 0f", Expression.Multiply(Expression.Multiply(Expression.Multiply(xf, Expression.Constant(float.MaxValue)), Expression.Constant(10f)), Expression.Constant(0f)), true),
            ("double product does not: ((x * MaxF) * 10) * 0", Expression.Multiply(Expression.Multiply(Expression.Multiply(x, Expression.Constant((double)float.MaxValue)), Expression.Constant(10.0)), Expression.Constant(0.0)), false),
            ("double product overflows: ((x * MaxD) * 10) * 0", Expression.Multiply(Expression.Multiply(Expression.Multiply(x, Expression.Constant(double.MaxValue)), Expression.Constant(10.0)), Expression.Constant(0.0)), true),
            ("signed zero: (x * -0) * Infinity", Expression.Multiply(Expression.Multiply(x, Expression.Constant(-0.0)), Inf()), true),
            ("subnormals underflow: ((x * Epsilon) * Epsilon) * Infinity", Expression.Multiply(Expression.Multiply(Expression.Multiply(x, Expression.Constant(double.Epsilon)), Expression.Constant(double.Epsilon)), Inf()), true),
            ("float subnormals underflow: ((xf * EpsilonF) * 0.5f) * InfinityF", Expression.Multiply(Expression.Multiply(Expression.Multiply(xf, Expression.Constant(float.Epsilon)), Expression.Constant(0.5f)), Expression.Constant(float.PositiveInfinity)), true),
            ("Infinity - Infinity: (x + Infinity) - Infinity", Expression.Subtract(Expression.Add(x, Inf()), Inf()), true),
            ("Infinity + -Infinity: (x + Infinity) + -Infinity", Expression.Add(Expression.Add(x, Inf()), Inf(-1)), true),
            ("0 * Infinity: (x * 0) * Infinity (a constant pair)", Expression.Multiply(Expression.Multiply(x, Expression.Constant(0.0)), Inf()), true),
            ("explicit NaN: (x * 2) + NaN", Expression.Add(Expression.Multiply(x, Expression.Constant(2.0)), Expression.Constant(double.NaN)), true),
            ("finite constants: (x + 1) - 2", Expression.Subtract(Expression.Add(x, Expression.Constant(1.0)), Expression.Constant(2.0)), false),
        };
        foreach ((string name, Expression tree, bool expectNaN) in cases)
        {
            bool nan = IsNaN(Reduce(tree));
            yield return new SelfCheck(name, expectNaN ? "NaN" : "not NaN", nan ? "NaN" : "not NaN", nan == expectNaN);
        }

        // The observable evaluation outside the false absorption stays in the reduction, so dropping it is reported.
        Expression masked = Expression.Multiply(next, ZeroOverZero(Expression.Subtract(x, sameNameX)));
        EffectLeaves.Reset();
        Expression.Lambda<Func<double, double, double>>(Reduce(masked), x, sameNameX).Compile()(1.0, 2.0);
        bool kept = EffectLeaves.Log.Contains("next");
        yield return new SelfCheck("the effect next to two parameters named x stays in the reduction", "next", string.Join(",", EffectLeaves.Log), kept);
    }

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
