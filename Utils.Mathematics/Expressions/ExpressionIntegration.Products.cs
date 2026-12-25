using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using Utils.Expressions;
using Utils.Objects;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The integration of the products and quotients, read as one flat chain of factors (<c>docs/expressions/FlattenArchitecture.md</c> §22):
/// the factors that do not depend on the integration variable leave the integral, the powers of the variable are gathered, and the one
/// factor left is integrated by the other rules, whatever the parentheses and the order of the source.
/// </summary>
public partial class ExpressionIntegration<T>
{
    /// <summary>The largest magnitude under which every integer is an exact <see cref="double"/>: the exponents above it are not added.</summary>
    private const double ExactIntegerLimit = 9007199254740992d;

    /// <summary>
    /// Whether each node read so far depends on the integration variable. A worker instance serves one call, so the table lives as long as
    /// the call: a factor nested in several products is read once.
    /// </summary>
    private readonly Dictionary<Expression, bool> dependencies = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Integrates a chain of products and quotients: <c>a * (x / b) * 2</c> is <c>*a *x /b *2</c>, whose integral is that of <c>x</c>,
    /// multiplied by <c>a</c> and <c>2</c> and divided by <c>b</c>.
    /// </summary>
    /// <param name="source">The untransformed root of the chain.</param>
    /// <param name="terms">The factors, each one multiplied or divided.</param>
    /// <returns>The antiderivative, or <see langword="null"/> to leave the chain to the rules of one operator.</returns>
    /// <remarks>
    /// <para>
    /// The chain is declined, and the historical rules decide, for a numeric constant times, or divided by, one other operand and for a
    /// constant divided by a function of the variable: these rules already give the antiderivative or the refusal.
    /// </para>
    /// <para>
    /// A product of two functions of the variable that are not powers of it (<c>x * sin(x)</c>) has no general rule and is declined. An
    /// independent factor is extracted only when evaluating it twice gives the same value without any effect
    /// (<see cref="IsExtractable"/>): a random number is not a constant.
    /// </para>
    /// </remarks>
    [Flatten(ExpressionType.Multiply, ExpressionType.Divide)]
    private Expression? Products(Expression source, FlattenedTerm[] terms)
    {
        if (source.Type != typeof(T) || BelongsToOneOperatorRules(terms)) return null;

        List<FlattenedTerm> constants = [];
        FlattenedTerm? function = null;
        double exponent = 0;
        bool negated = false, fractional = false, hasPower = false;
        foreach (FlattenedTerm term in terms)
        {
            if (!DependsOnVariable(term.Operand))
            {
                if (!IsExtractable(term.Operand)) return null;
                constants.Add(term);
            }
            else if (TryReadPower(term.Operand, out double power, out bool opposite))
            {
                if (!double.IsInteger(power))
                {
                    // sqrt(x) * sqrt(x) is NaN for a negative x, where x is not: at most one fractional exponent is gathered.
                    if (fractional) return null;
                    fractional = true;
                }

                exponent += term.Operation == ExpressionType.Divide ? -power : power;
                if (!(double.Abs(exponent) <= ExactIntegerLimit)) return null;
                negated ^= opposite;
                hasPower = true;
            }
            else if (function is null)
            {
                function = term;
            }
            else
            {
                return null;
            }
        }

        // A function next to a power of the variable is left to the rules only when the powers cancel out: (x * sin(x)) / x.
        if (function is not null && hasPower && exponent != 0) return null;

        Expression integral = function switch
        {
            { Operation: ExpressionType.Divide, Operand: var divisor } => TransformCore(Expression.Divide(NumericConstant(1d), divisor)),
            { Operand: var factor } => TransformCore(factor),
            null when exponent == 0 => parameter,
            null => IntegratePower(parameter, exponent),
        };
        return Scale(negated ? Expression.Negate(integral) : integral, constants);
    }

    /// <summary>Multiplies an antiderivative by the extracted factors, in their source order, then divides it by the extracted divisors.</summary>
    /// <param name="integral">The antiderivative of the factors left.</param>
    /// <param name="constants">The factors that do not depend on the integration variable.</param>
    /// <returns>The scaled antiderivative.</returns>
    private static Expression Scale(Expression integral, List<FlattenedTerm> constants)
    {
        Expression? coefficient = null;
        foreach (FlattenedTerm constant in constants)
        {
            if (constant.Operation == ExpressionType.Divide) continue;
            coefficient = coefficient is null ? constant.Operand : Expression.Multiply(coefficient, constant.Operand);
        }

        Expression result = coefficient is null ? integral : Expression.Multiply(coefficient, integral);
        foreach (FlattenedTerm constant in constants)
        {
            if (constant.Operation == ExpressionType.Divide) result = Expression.Divide(result, constant.Operand);
        }

        return result;
    }

    /// <summary>
    /// Whether the signature rules of <c>c * f</c>, <c>f * c</c>, <c>f / c</c> and <c>c / f(x)</c> treat the chain: two factors, one of
    /// them a numeric constant.
    /// </summary>
    /// <param name="terms">The factors.</param>
    /// <returns><see langword="true"/> for such a pair.</returns>
    private bool BelongsToOneOperatorRules(FlattenedTerm[] terms)
    {
        if (terms.Length != 2) return false;
        if (terms[1].Operand is ConstantExpression { Value: { } right } && NumberUtils.IsNumeric(right)) return true;
        if (terms[1].Operation == ExpressionType.Divide) return TryReadConstant(terms[0].Operand, out _) && DependsOnVariable(terms[1].Operand);
        return terms[0].Operand is ConstantExpression { Value: { } left } && NumberUtils.IsNumeric(left);
    }

    /// <summary>
    /// Reads a power of the integration variable, or its opposite: <c>x</c>, <c>-x</c>, <c>x ** c</c>, <c>Pow(x, c)</c> of <see cref="Math"/> or
    /// of <typeparamref name="T"/>, and <c>Sqrt(x)</c>, with a finite numeric constant <c>c</c>.
    /// </summary>
    /// <param name="factor">The factor.</param>
    /// <param name="exponent">Receives the exponent.</param>
    /// <param name="opposite">Receives whether the factor is the opposite of the power.</param>
    /// <returns><see langword="true"/> for such a factor.</returns>
    private bool TryReadPower(Expression factor, out double exponent, out bool opposite)
    {
        opposite = false;
        while (factor is UnaryExpression { NodeType: ExpressionType.Negate, Method: null } negation)
        {
            opposite = !opposite;
            factor = negation.Operand;
        }

        exponent = 1;
        switch (factor)
        {
            case ParameterExpression candidate:
                return IsTargetParameter(candidate);
            case BinaryExpression { NodeType: ExpressionType.Power, Left: ParameterExpression variable } power:
                return IsTargetParameter(variable) && IsMathMethod(power.Method, nameof(Math.Pow)) && TryReadConstant(power.Right, out exponent);
            case MethodCallExpression { Object: null, Arguments: [ParameterExpression variable, var right] } call when IsMathMethod(call.Method, nameof(Math.Pow)):
                return IsTargetParameter(variable) && TryReadConstant(right, out exponent);
            case MethodCallExpression { Object: null, Arguments: [ParameterExpression variable] } call when IsMathMethod(call.Method, nameof(Math.Sqrt)):
                exponent = 0.5;
                return IsTargetParameter(variable);
            default:
                return false;
        }
    }

    /// <summary>Whether a method is a function of <see cref="Math"/> or of <typeparamref name="T"/>, by its name.</summary>
    /// <param name="method">The method, or <see langword="null"/>.</param>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/> for this function.</returns>
    private static bool IsMathMethod(MethodInfo? method, string name)
        => method is not null && method.Name == name && (method.DeclaringType == typeof(Math) || method.DeclaringType == typeof(T));

    /// <summary>Reads a finite numeric constant, possibly under a conversion (<c>x ** 2</c> of a parsed source).</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="value">Receives the value.</param>
    /// <returns><see langword="true"/> for such a constant.</returns>
    private static bool TryReadConstant(Expression expression, out double value)
    {
        value = 0;
        if (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked, Method: null } conversion) expression = conversion.Operand;
        if (expression is not ConstantExpression { Value: { } constant } || !NumberUtils.IsNumeric(constant)) return false;
        value = System.Convert.ToDouble(constant);
        return double.IsFinite(value);
    }

    /// <summary>
    /// Whether a subtree that does not depend on the variable is a constant of the integration: its evaluation is deterministic, without
    /// side effect, and fully analyzed (<see cref="ExpressionBehaviorAnalysis"/>). A user method qualifies when it is declared
    /// <see cref="DeterministicAttribute"/>.
    /// </summary>
    /// <param name="expression">The subtree.</param>
    /// <returns><see langword="true"/> when it may be taken out of the integral.</returns>
    private bool IsExtractable(Expression expression)
    {
        if (expression is ConstantExpression or ParameterExpression) return true;
        ExpressionBehavior behavior = ExpressionBehaviorAnalysis.Analyze(expression, ResourceLimits);
        return behavior.IsDeterministic && behavior.IsSideEffectFree;
    }

    /// <summary>Whether a subtree reads the integration variable.</summary>
    /// <param name="expression">The subtree.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private bool DependsOnVariable(Expression expression)
    {
        var reader = new DependencyReader(parameter, dependencies);
        reader.Visit(expression);
        return dependencies[expression];
    }

    /// <summary>Records, for every node of a subtree, whether it reads the integration variable; a known node is not visited again.</summary>
    /// <param name="variable">The integration variable.</param>
    /// <param name="known">The table, completed in place.</param>
    /// <remarks>
    /// A user node (any class outside the framework's assembly) is recorded as dependent without any of its members being called: the
    /// expression holding it is refused, as before.
    /// </remarks>
    private sealed class DependencyReader(ParameterExpression variable, Dictionary<Expression, bool> known) : ExpressionVisitor
    {
        /// <summary>Whether a node visited since the last reset reads the variable.</summary>
        private bool found;

        /// <summary>Visits a node unless the table holds it, and merges its answer into that of its parent.</summary>
        /// <param name="node">The node.</param>
        /// <returns>The node.</returns>
        public override Expression? Visit(Expression? node)
        {
            if (node is null) return null;
            if (!known.TryGetValue(node, out bool depends))
            {
                System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
                bool outer = found;
                found = ReferenceEquals(node, variable) || !IsFrameworkNode(node);
                if (!found) base.Visit(node);
                depends = found;
                known[node] = depends;
                found = outer;
            }

            found |= depends;
            return node;
        }

        /// <summary>Whether a node belongs to the framework, by its class alone.</summary>
        /// <param name="node">The node.</param>
        /// <returns><see langword="false"/> for a user extension node.</returns>
        private static bool IsFrameworkNode(Expression node) => node.GetType().Assembly == typeof(ExpressionVisitor).Assembly;
    }
}
