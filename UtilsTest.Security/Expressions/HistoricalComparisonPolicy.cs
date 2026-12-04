using System.Linq.Expressions;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Test support of mission OCE-I: runs a simplification under the historical comparison policy, the policy the public comparer keeps
/// for its own preliminary simplification (D1). Since OCE-I a public <see cref="ExpressionSimplifier.Simplify(Expression)"/> decides
/// its algebraic identities by reference and makes no user <see cref="object.Equals(object?)"/> call; the characterizations of the
/// historical user calls (P15, P16, DUAL) keep their exact expectations by running the very same simplification inside an operation
/// of the public comparer.
/// </summary>
/// <remarks>
/// <see cref="Simplify"/> opens an operation owned by <see cref="ExpressionComparer.Default"/> (historical policy, historical guard)
/// and runs the body of a public simplification (<c>TransformDetached</c>: the caller's comparison memo detached and retained for the
/// operation, a fresh lexical scope, the <c>NaN</c> fold of the root) on an engine-internal instance of the exact built-in simplifier,
/// which joins that operation: exactly what <see cref="ExpressionComparer.GetHashCode(Expression)"/> does before it hashes, without
/// the hash. The engine, its rules, its caches and its budgets are those of a public simplification; only the owner of the operation,
/// hence the comparison policy, differs (a copy of the helper of the Unit tests, with limits).
/// </remarks>
internal static class HistoricalComparisonPolicy
{
    /// <summary>Simplifies <paramref name="expression"/> under the historical comparison policy.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="options">The options of the simplifier, or <see langword="null"/> for the default ones.</param>
    /// <param name="limits">The limits of the operation (those a simplifier created with them would apply), or <see langword="null"/> for the default ones.</param>
    /// <returns>The simplified expression.</returns>
    public static Expression Simplify(Expression expression, ExpressionSimplifierOptions? options = null, ExpressionResourceLimits? limits = null)
    {
        var simplifier = new ExpressionSimplifier { Options = options ?? ExpressionSimplifierOptions.Default, JoinsRunningOperation = true };
        return ExpressionResourceBudget.Run(
            limits ?? ExpressionResourceLimits.Default,
            ExpressionComparer.Default,
            expression,
            null,
            (Simplifier: simplifier, Expression: expression),
            static state => state.Simplifier.TransformDetached(state.Expression));
    }
}
