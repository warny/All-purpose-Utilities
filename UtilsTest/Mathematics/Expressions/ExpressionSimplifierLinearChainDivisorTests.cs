using System;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Flatten contract change C1 (<c>docs/expressions/SimplifierFlatten.md</c> §46): the common divisor of the coefficients of a linear
/// chain, opt-in (<see cref="ExpressionSimplifier.LinearChainDivisorEnabled"/>) pending the owner's arbitration. The default keeps the
/// historical contract (every historical assertion below runs on the default engine); the new behaviour is checked under the switch,
/// as a fixed point, bit for bit on exact samples and within the reassociation latitude elsewhere.
/// </summary>
[TestClass]
public class ExpressionSimplifierLinearChainDivisorTests
{
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary><c>c * p</c>.</summary>
    /// <param name="c">The coefficient.</param>
    /// <param name="p">The parameter.</param>
    /// <returns>The product.</returns>
    private static Expression T(double c, Expression p) => Expression.Multiply(K(c), p);

    /// <summary>Simplifies with C1 on.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression On(Expression expression)
    {
        ExpressionSimplifier.LinearChainDivisorEnabled = true;
        try
        {
            Expression result = S(expression);
            Assert.AreEqual(Text(result), Text(S(result)), "not a fixed point: " + Text(expression));
            return result;
        }
        finally
        {
            ExpressionSimplifier.LinearChainDivisorEnabled = false;
        }
    }

    /// <summary>Asserts the values agree on small integral samples (exact: every product and sum is an exact integer).</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">The result.</param>
    private static void AssertSameValues(Expression source, Expression result)
    {
        var left = Expression.Lambda<Func<double, double, double, double>>(source, X, Y, Z).Compile();
        var right = Expression.Lambda<Func<double, double, double, double>>(result, X, Y, Z).Compile();
        foreach (double[] s in new[] { new[] { 1.0, 2.0, 3.0 }, [-5.0, 7.0, 0.0], [1e6, -3.0, 11.0] })
        {
            Assert.AreEqual(left(s[0], s[1], s[2]), right(s[0], s[1], s[2]), $"{Text(source)} -> {Text(result)}");
        }
    }

    /// <summary>The examples of the mission: one form under C1, the historical one by default.</summary>
    [TestMethod]
    public void Divisor_IsFactoredUnderTheSwitch()
    {
        (Expression Source, string Expected, string Historical)[] cases =
        [
            (Expression.Add(T(6, X), T(9, Y)), "3 * ((2 * x) + (3 * y))", "(6 * x) + (9 * y)"),
            (Expression.Add(T(6, X), K(9)), "3 * (3 + (2 * x))", "9 + (6 * x)"),
            (Expression.Add(T(6, X), K(6)), "6 * (1 + x)", "6 + (6 * x)"),
            (Expression.Add(Expression.Add(T(6, X), T(9, Y)), T(12, Z)), "3 * ((2 * x) + ((3 * y) + (4 * z)))", null!),
            (Expression.Subtract(T(6, X), T(9, Y)), "3 * ((2 * x) + (-3 * y))", "(6 * x) + (-9 * y)"),
            (Expression.Add(Expression.Add(T(6, X), T(9, Y)), K(12)), "3 * (4 + ((2 * x) + (3 * y)))", null!),
            // Review of #746: a chain whose constants the levels fold, and a quotient -1 written as a subtraction, in one call.
            (Expression.Subtract(Expression.Subtract(Expression.Subtract(K(-2), K(2)), X), X), "2 * (-2 + (0 - x))", "-4 + (-2 * x)"),
        ];
        foreach ((Expression source, string expected, string historical) in cases)
        {
            Expression result = On(source);
            Assert.AreEqual(expected, Text(result), Text(source));
            AssertSameValues(source, result);
            if (historical is not null) Assert.AreEqual(historical, Text(S(source)), Text(source));
            else Assert.IsFalse(Text(S(source)).StartsWith("3 *", StringComparison.Ordinal), Text(S(source)));
        }
    }

    /// <summary>
    /// The domain: a coefficient 1 (a bare parameter), a fractional or special coefficient, a constant without divisor, a divisor 1 and
    /// a non-<see cref="double"/> chain keep the default result, and a long chain without divisor stops at its first term.
    /// </summary>
    [TestMethod]
    public void Domain_KeepsTheDefaultResult()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        ParameterExpression j = Expression.Parameter(typeof(int), "j");
        Expression[] sources =
        [
            Expression.Add(X, T(6, Y)),
            Expression.Add(T(0.5, X), T(1.5, Y)),
            Expression.Add(Expression.Add(T(6, X), T(9, Y)), K(1)),
            Expression.Add(T(6, X), T(35, Y)),
            Expression.Add(T(double.MaxValue, X), T(double.MaxValue / 2, Y)),
            Expression.Add(Expression.Multiply(Expression.Constant(6), i), Expression.Multiply(Expression.Constant(9), j)),
            Enumerable.Range(0, 40).Select(n => n == 0 ? (Expression)X : T(6 * (n + 1), Expression.Parameter(typeof(double), "p" + n))).Aggregate(Expression.Add),
        ];
        foreach (Expression source in sources)
        {
            string expected = Text(S(source));
            ExpressionSimplifier.LinearChainDivisorEnabled = true;
            try
            {
                Assert.AreEqual(expected, Text(S(source)), Text(source));
            }
            finally
            {
                ExpressionSimplifier.LinearChainDivisorEnabled = false;
            }
        }
    }

    /// <summary>The switch reads back and is off by default (the owner's arbitration, §46.4).</summary>
    [TestMethod]
    public void Switch_IsOffByDefault() => Assert.IsFalse(ExpressionSimplifier.LinearChainDivisorEnabled);
}
