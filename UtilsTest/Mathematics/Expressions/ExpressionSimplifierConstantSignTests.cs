using System;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// The sign convention decided by the owner (<c>docs/expressions/SimplifierFlatten.md</c> §45.1): the constant of a product or quotient carries
/// its sign (<c>-(4 * x)</c> is <c>-4 * x</c>, as <c>-(4)</c> is <c>-4</c>); without a constant the negation keeps its place. Every numeric type,
/// every placement of the sign, the values and the exclusions.
/// </summary>
[TestClass]
public class ExpressionSimplifierConstantSignTests
{
    /// <summary>A derived simplifier: its sums keep their historical forms, and so do its lone signs.</summary>
    private sealed class DerivedSimplifier : ExpressionSimplifier
    {
    }

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>A constant of a numeric type.</summary>
    /// <param name="type">The type.</param>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(Type type, int value) => Expression.Constant(Convert.ChangeType(value, type), type);

    /// <summary>Evaluates a tree of two parameters: the value, or the type of the exception.</summary>
    /// <param name="body">The tree.</param>
    /// <param name="x">The first parameter.</param>
    /// <param name="y">The second parameter.</param>
    /// <param name="left">The value of <paramref name="x"/>.</param>
    /// <param name="right">The value of <paramref name="y"/>.</param>
    /// <returns>The outcome.</returns>
    private static object Evaluate(Expression body, ParameterExpression x, ParameterExpression y, object left, object right)
    {
        Delegate compiled = Expression.Lambda(body, x, y).Compile();
        try
        {
            return compiled.DynamicInvoke(left, right)!;
        }
        catch (System.Reflection.TargetInvocationException error)
        {
            return error.InnerException!.GetType();
        }
    }

    /// <summary>The sample values of a type, the least and greatest ones included.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The values.</returns>
    private static object[] Samples(Type type)
        => type == typeof(double) ? [0.0, -0.0, 1.5, -3.0, 1e308, double.Epsilon, double.PositiveInfinity, double.NegativeInfinity, double.NaN]
            : type == typeof(float) ? [0f, -0f, 1.5f, -3f, 1e38f, float.Epsilon, float.PositiveInfinity, float.NegativeInfinity, float.NaN]
            : type == typeof(decimal) ? [0m, 1.5m, -3m, 7m]
            : type == typeof(int) ? [0, 1, -1, 7, -3, int.MaxValue, int.MinValue, 715827883]
            : type == typeof(long) ? [0L, 1L, -1L, 7L, -3L, long.MaxValue, long.MinValue]
            : [(short)0, (short)1, (short)-1, (short)7, (short)-3, short.MaxValue, short.MinValue];

    /// <summary>Asserts two trees have the same outcome on every pair of samples (the same exception too).</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">The result.</param>
    /// <param name="x">The first parameter.</param>
    /// <param name="y">The second parameter.</param>
    private static void AssertSameValues(Expression source, Expression result, ParameterExpression x, ParameterExpression y)
    {
        foreach (object left in Samples(x.Type))
        {
            foreach (object right in Samples(x.Type))
            {
                Assert.AreEqual(Evaluate(source, x, y, left, right), Evaluate(result, x, y, left, right), $"{Text(source)} -> {Text(result)} at ({left}, {right})");
            }
        }
    }

    /// <summary>The owner's example: the negation of a constant is the opposite constant, in every signed type.</summary>
    [TestMethod]
    public void NegatedConstant_IsTheOppositeConstant()
    {
        foreach (Type type in new[] { typeof(double), typeof(float), typeof(decimal), typeof(int), typeof(long), typeof(short) })
        {
            var result = (ConstantExpression)S(Expression.Negate(K(type, 4)));
            Assert.AreEqual(Convert.ChangeType(-4, type), result.Value);
            Assert.AreEqual(type, result.Type);
        }
    }

    /// <summary>
    /// A lone sign goes to the constant of the product or quotient, in every type: one call, a fixed point, the same values (least values
    /// and divisions by zero included). A subtraction writes the same term as the addition of the negation.
    /// </summary>
    [TestMethod]
    public void LoneSign_IsCarriedByTheConstant_InEveryType()
    {
        foreach (Type type in new[] { typeof(double), typeof(float), typeof(decimal), typeof(int), typeof(long), typeof(short) })
        {
            ParameterExpression x = Expression.Parameter(type, "x"), y = Expression.Parameter(type, "y");
            (Expression Term, Expression Expected)[] cases =
            [
                (Expression.Multiply(K(type, 4), x), Expression.Multiply(K(type, -4), x)),
                (Expression.Multiply(K(type, -4), x), Expression.Multiply(K(type, 4), x)),
                (Expression.Divide(x, K(type, 4)), Expression.Divide(x, K(type, -4))),
                (Expression.Divide(x, K(type, -4)), Expression.Divide(x, K(type, 4))),
                (Expression.Divide(K(type, 4), x), Expression.Divide(K(type, -4), x)),
                (Expression.Divide(K(type, -4), x), Expression.Divide(K(type, 4), x)),
            ];
            foreach ((Expression term, Expression expected) in cases)
            {
                Expression source = Expression.Negate(term);
                Expression once = S(source);
                Assert.AreEqual(Text(expected), Text(once), $"{type.Name}: {Text(source)}");
                Assert.AreEqual(Text(once), Text(S(once)), $"{type.Name}: not a fixed point {Text(once)}");
                AssertSameValues(source, once, x, y);

                Expression difference = Expression.Subtract(y, term), sum = Expression.Add(y, source);
                // A decimal product is pinned in a sum (it may overflow) and keeps the subtraction of its source, as before.
                if (type != typeof(decimal)) Assert.AreEqual(Text(S(sum)), Text(S(difference)), $"{type.Name}: {Text(difference)}");
                AssertSameValues(difference, S(difference), x, y);
                AssertSameValues(sum, S(sum), x, y);
            }
        }
    }

    /// <summary>
    /// The placements of one sign around two constants or a symbolic divisor give one form; two signs cancel. The historical forms, before the
    /// decision of §45.1, stay pinned next to the new ones.
    /// </summary>
    [TestMethod]
    public void SignPlacements_GiveOneForm()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x"), y = Expression.Parameter(typeof(double), "y");
        ConstantExpression k2 = Expression.Constant(2.0), k3 = Expression.Constant(3.0), m2 = Expression.Constant(-2.0);
        (Expression[] Sources, string Expected, string First)[] cases =
        [
            ([Expression.Negate(Expression.Divide(y, Expression.Multiply(k2, x))), Expression.Divide(y, Expression.Negate(Expression.Multiply(k2, x))),
                Expression.Divide(y, Expression.Multiply(m2, x)), Expression.Divide(Expression.Negate(y), Expression.Multiply(k2, x))], "y / (-2 * x)", "-(y / (2 * x))"),
            ([Expression.Negate(Expression.Divide(y, Expression.Multiply(m2, x))), Expression.Negate(Expression.Divide(y, Expression.Negate(Expression.Multiply(k2, x))))], "y / (2 * x)", "-(y / (-2 * x))"),
            ([Expression.Negate(Expression.Divide(k3, Expression.Multiply(m2, x))), Expression.Divide(Expression.Constant(-3.0), Expression.Multiply(m2, x))], "3 / (2 * x)", "-(3 / (-2 * x))"),
            ([Expression.Negate(Expression.Divide(Expression.Multiply(k3, x), k2)), Expression.Divide(Expression.Negate(Expression.Multiply(k3, x)), k2)], "(-3 * x) / 2", "-((3 * x) / 2)"),
            ([Expression.Negate(Expression.Divide(Expression.Multiply(k2, x), y)), Expression.Divide(Expression.Negate(Expression.Multiply(k2, x)), y)], "-2 * (x / y)", "-(2 * (x / y))"),
            ([Expression.Negate(Expression.Multiply(k2, Expression.Add(x, y))), Expression.Multiply(m2, Expression.Add(x, y))], "-2 * (x + y)", "-(2 * (x + y))"),
        ];
        foreach ((Expression[] sources, string expected, string first) in cases)
        {
            foreach (Expression source in sources)
            {
                Expression once = S(source);
                Assert.AreEqual(expected, Text(once), Text(source));
                Assert.AreEqual(expected, Text(S(once)), Text(source));
                // The historical result, not the source: (2 * x) / y is written 2 * (x / y) in both conventions (contract S3).
                AssertSameValues(LoneSignHistory.Run(() => S(source)), once, x, y);
            }

            Assert.AreEqual(first, LoneSignHistory.Run(() => Text(S(sources[0]))), Text(sources[0]));
        }
    }

    /// <summary>
    /// An integral product may wrap to the least value, its own opposite, so only the divisor takes the sign of <c>(3 * i) / 2</c>, and a
    /// constant inside a symbolic divisor never does.
    /// </summary>
    [TestMethod]
    public void IntegralQuotient_NeverNegatesAWrappingProduct()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        const int wrapping = int.MinValue; // 3 * int.MinValue wraps to int.MinValue (3 is odd).
#pragma warning disable MSTEST0032 // Checks the arithmetic premise of the test.
        Assert.AreEqual(int.MinValue, unchecked(3 * wrapping));
#pragma warning restore MSTEST0032

        Expression dividend = Expression.Negate(Expression.Divide(Expression.Multiply(Expression.Constant(3), i), Expression.Constant(4)));
        Assert.AreEqual("(3 * i) / -4", Text(S(dividend)));
        Assert.AreEqual(Evaluate(dividend, i, j, wrapping, 0), Evaluate(S(dividend), i, j, wrapping, 0), "3 * i wraps to int.MinValue");
        Expression divisor = Expression.Negate(Expression.Divide(j, Expression.Multiply(Expression.Constant(3), i)));
        Assert.AreEqual("-(j / (3 * i))", Text(S(divisor)));
        Assert.AreEqual(Evaluate(divisor, i, j, wrapping, int.MinValue), Evaluate(S(divisor), i, j, wrapping, int.MinValue));
        AssertSameValues(divisor, S(divisor), i, j);
    }

    /// <summary>
    /// The constants that carry no sign: the least integers (their negation wraps), an integral divisor of magnitude one
    /// (<c>int.MinValue / -1</c> overflows), the special floating-point constants. The values and the exceptions are those of the source.
    /// </summary>
    [TestMethod]
    public void Exclusions_KeepTheNegationAndTheExceptions()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        ConstantExpression least = Expression.Constant(int.MinValue), one = Expression.Constant(-1);
        foreach (Expression term in new Expression[] { Expression.Multiply(least, i), Expression.Divide(i, least), Expression.Divide(least, i), Expression.Divide(i, one) })
        {
            Expression source = Expression.Negate(term);
            Assert.AreEqual(LoneSignHistory.Run(() => Text(S(source))), Text(S(source)));
            AssertSameValues(source, S(source), i, j);
        }

        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Assert.AreEqual("-(Infinity * x)", Text(S(Expression.Negate(Expression.Multiply(Expression.Constant(double.PositiveInfinity), x)))));
    }

    /// <summary>Without a constant the place of the sign is the historical one.</summary>
    [TestMethod]
    public void WithoutAConstant_TheNegationKeepsItsPlace()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x"), y = Expression.Parameter(typeof(double), "y");
        foreach ((Expression source, string expected) in new (Expression, string)[]
        {
            (Expression.Negate(Expression.Multiply(x, y)), "-(x * y)"),
            (Expression.Negate(Expression.Divide(x, y)), "-(x / y)"),
            (Expression.Negate(x), "-x"),
        })
        {
            Assert.AreEqual(expected, Text(S(source)));
            Assert.AreEqual(expected, LoneSignHistory.Run(() => Text(S(source))));
        }
    }

    /// <summary>A derived simplifier keeps every historical form, whatever the type: the convention belongs to the built-in engine.</summary>
    [TestMethod]
    public void DerivedSimplifier_KeepsItsForms()
    {
        foreach (Type type in new[] { typeof(double), typeof(float), typeof(decimal), typeof(int), typeof(long), typeof(short) })
        {
            ParameterExpression x = Expression.Parameter(type, "x"), y = Expression.Parameter(type, "y");
            foreach (Expression term in new Expression[] { Expression.Multiply(K(type, 4), x), Expression.Divide(x, K(type, 4)), Expression.Divide(K(type, 4), x) })
            {
                foreach (Expression source in new Expression[] { Expression.Negate(term), Expression.Subtract(y, term), Expression.Add(y, Expression.Negate(term)) })
                {
                    string expected = LoneSignHistory.Run(() => Text(new DerivedSimplifier().Simplify(source)));
                    Assert.AreEqual(expected, Text(new DerivedSimplifier().Simplify(source)), $"{type.Name}: {Text(source)}");
                }
            }
        }
    }

    /// <summary>The comparer identifies the placements of the sign.</summary>
    [TestMethod]
    public void Comparer_IdentifiesThePlacements()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x"), y = Expression.Parameter(typeof(double), "y");
        Expression[] forms =
        [
            Expression.Negate(Expression.Divide(y, Expression.Multiply(Expression.Constant(2.0), x))),
            Expression.Divide(y, Expression.Multiply(Expression.Constant(-2.0), x)),
            Expression.Divide(Expression.Negate(y), Expression.Multiply(x, Expression.Constant(2.0))),
        ];
        foreach (Expression left in forms)
        {
            foreach (Expression right in forms)
            {
                Assert.IsTrue(ExpressionComparer.Default.Equals(left, right), $"{Text(left)} against {Text(right)}");
                Assert.AreEqual(ExpressionComparer.Default.GetHashCode(left), ExpressionComparer.Default.GetHashCode(right));
            }
        }
    }
}
