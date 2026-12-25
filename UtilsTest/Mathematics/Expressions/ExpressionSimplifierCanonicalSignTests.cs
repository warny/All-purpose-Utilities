using System;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission M3 — canonical signs (<c>docs/expressions/SimplifierFlatten.md</c> §45): a negative leading coefficient absorbs the
/// negation of its product or quotient (L-11: <c>(-2) * (-x)</c> gave <c>-(-2 * x)</c>), and two signs cancel across a constant
/// denominator, a lone one keeping its place (P2). Each case is checked against the historical engine (<see cref="ExpressionSimplifier.CanonicalSignConventionDisabled"/>),
/// as a fixed point, and bit for bit on the values.
/// </summary>
[TestClass]
public class ExpressionSimplifierCanonicalSignTests
{
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>Sample points (x, y), signed zeros and non-finite values included.</summary>
    private static readonly double[][] Samples =
    [
        [1.5, -2.25], [-0.0, 0.0], [0.0, -3.0], [double.PositiveInfinity, 2.0], [double.NaN, 1.0], [1e308, -1e-308], [-7.0, double.NegativeInfinity],
    ];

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

    /// <summary>Simplifies on the historical engine.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression Historical(Expression expression)
    {
        Expression result = expression;
        CanonicalSignHistory.Run(() => result = S(expression));
        return result;
    }

    /// <summary>Asserts the bits of the source and of the result agree on every sample (NaN against NaN).</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">The result.</param>
    private static void AssertSameBits(Expression source, Expression result)
    {
        var left = Expression.Lambda<Func<double, double, double>>(source, X, Y).Compile();
        var right = Expression.Lambda<Func<double, double, double>>(result, X, Y).Compile();
        foreach (double[] sample in Samples)
        {
            double expected = left(sample[0], sample[1]);
            double actual = right(sample[0], sample[1]);
            bool same = double.IsNaN(expected) ? double.IsNaN(actual) : BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual);
            Assert.IsTrue(same, $"{Text(source)} -> {Text(result)} at ({sample[0]}, {sample[1]}): {expected} against {actual}");
        }
    }

    /// <summary>
    /// The convention matrix: the negation of a product or quotient with a negative leading coefficient is carried by the coefficient;
    /// since the decision of §45.1 a positive one takes a lone negation too (<c>LoneSign</c> is the form of the convention before it).
    /// </summary>
    [TestMethod]
    public void ConventionMatrix_IsPinned()
    {
        (Expression Source, string Expected, string LoneSign, string Historical)[] cases =
        [
            (Expression.Multiply(K(-2), Expression.Negate(X)), "2 * x", "2 * x", "-(-2 * x)"),
            (Expression.Negate(Expression.Multiply(K(-2), X)), "2 * x", "2 * x", "-(-2 * x)"),
            (Expression.Negate(Expression.Multiply(X, K(-2))), "2 * x", "2 * x", "-(-2 * x)"),
            // §45.1: the dividend of c / u carries the sign, in the sums as well.
            (Expression.Negate(Expression.Divide(K(-3), X)), "3 / x", "-(-3 / x)", "-(-3 / x)"),
            (Expression.Subtract(Expression.Constant(0.0), Expression.Divide(Expression.Divide(X, K(0)), K(-2))), "-((x / 0) / -2)", "-((x / 0) / -2)", "-((x / 0) / -2)"),
            (Expression.Negate(Expression.Multiply(K(4), X)), "-4 * x", "-(4 * x)", "-(4 * x)"),
            (Expression.Multiply(K(-4), X), "-4 * x", "-4 * x", "-4 * x"),
            (Expression.Divide(Expression.Negate(X), Y), "-(x / y)", "-(x / y)", "-(x / y)"),
            (Expression.Divide(X, Expression.Negate(Y)), "-(x / y)", "-(x / y)", "-(x / y)"),
            (Expression.Divide(Expression.Negate(X), K(-2)), "x / 2", "x / 2", "-(x / -2)"),
            (Expression.Negate(Expression.Divide(X, K(-2))), "x / 2", "x / 2", "-(x / -2)"),
            // Review of #746: two signs cancel, whichever side holds them; a sign written in a constant stays there.
            (Expression.Divide(Expression.Multiply(K(-3), X), K(-2)), "(3 * x) / 2", "(3 * x) / 2", "(-3 * x) / -2"),
            (Expression.Divide(K(-3), Expression.Multiply(K(-2), X)), "3 / (2 * x)", "3 / (2 * x)", "-3 / (-2 * x)"),
            (Expression.Divide(X, K(-2)), "x / -2", "x / -2", "x / -2"),
            (Expression.Negate(Expression.Divide(Expression.Add(X, Y), K(-2))), "(x + y) / 2", "(x + y) / 2", "-((x + y) / -2)"),
            (Expression.Subtract(Y, Expression.Divide(Expression.Add(X, K(1)), K(-2))), "y + ((1 + x) / 2)", "y + ((1 + x) / 2)", "y + (0 - ((1 + x) / -2))"),
            (Expression.Negate(Expression.Divide(Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin))!, X), K(-2))), "Math.Sin(x) / 2", "Math.Sin(x) / 2", "-(Math.Sin(x) / -2)"),
            (Expression.Add(Y, Expression.Divide(X, K(-2))), "y + (x / -2)", "y + (x / -2)", "y + (x / -2)"),
            (Expression.Subtract(Y, Expression.Divide(X, K(-2))), "y + (x / 2)", "y + (x / 2)", "y + (0 - (x / -2))"),
        ];
        foreach ((Expression source, string expected, string loneSign, string historical) in cases)
        {
            Expression result = S(source);
            Assert.AreEqual(expected, Text(result), Text(source));
            Assert.AreEqual(Text(result), Text(S(result)), "not a fixed point: " + Text(source));
            Assert.AreEqual(loneSign, LoneSignHistory.Run(() => Text(S(source))), Text(source));
            Assert.AreEqual(historical, Text(Historical(source)), Text(source));
            AssertSameBits(source, result);
        }
    }

    /// <summary>
    /// The exclusions: a NaN or infinite coefficient keeps its negation (left to the special-constant policies), and so do an integer
    /// coefficient <see cref="int.MinValue"/> (its negation wraps). A decimal product carries its sign since the decision of §45.1.
    /// </summary>
    [TestMethod]
    public void Exclusions_KeepTheirNegation()
    {
        foreach (double special in new[] { double.NaN, double.NegativeInfinity })
        {
            Expression source = Expression.Negate(Expression.Multiply(K(special), X));
            Assert.AreEqual(Text(Historical(source)), Text(S(source)), Text(source));
        }

        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        Expression wrapped = Expression.Negate(Expression.Multiply(Expression.Constant(int.MinValue), i));
        Assert.AreEqual(Text(Historical(wrapped)), Text(S(wrapped)));

        Expression integral = Expression.Negate(Expression.Multiply(Expression.Constant(-3), i));
        Assert.AreEqual("3 * i", Text(S(integral)));
        var compiled = Expression.Lambda<Func<int, int>>(S(integral), i).Compile();
        var reference = Expression.Lambda<Func<int, int>>(integral, i).Compile();
        foreach (int value in new[] { 0, 1, -7, int.MaxValue, int.MinValue }) Assert.AreEqual(reference(value), compiled(value));

        ParameterExpression m = Expression.Parameter(typeof(decimal), "m");
        Expression money = Expression.Negate(Expression.Multiply(Expression.Constant(-3m), m));
        LoneSignHistory.Run(() => Assert.AreEqual(Text(Historical(money)), Text(S(money))));
        Assert.AreEqual("3m * m", Text(S(money)));
    }

    /// <summary>The convention needs the DUAL convention: under <see cref="ExpressionSimplifier.DualSignConventionDisabled"/> it is off.</summary>
    [TestMethod]
    public void Convention_FollowsTheDualSwitch()
    {
        Expression source = Expression.Multiply(K(-2), Expression.Negate(X));
        HistoricalSignConvention.Run(() => Assert.AreEqual("-(-2 * x)", Text(S(source))));
        ExpressionSimplifier.CanonicalSignConventionDisabled = true;
        try
        {
            Assert.IsTrue(ExpressionSimplifier.CanonicalSignConventionDisabled);
        }
        finally
        {
            ExpressionSimplifier.CanonicalSignConventionDisabled = false;
        }
    }

    /// <summary>The convention is the same whatever the association of the source (two negations, one coefficient).</summary>
    [TestMethod]
    public void Associations_GiveOneForm()
    {
        Expression[] sources =
        [
            Expression.Multiply(K(-2), Expression.Negate(X)),
            Expression.Multiply(Expression.Negate(X), K(-2)),
            Expression.Negate(Expression.Multiply(K(-2), X)),
            Expression.Multiply(K(2), X),
            Expression.Subtract(K(0), Expression.Multiply(K(-2), X)),
        ];
        Assert.AreEqual(1, sources.Select(source => Text(S(source))).Distinct().Count(), string.Join(" | ", sources.Select(source => Text(S(source)))));
    }
}
