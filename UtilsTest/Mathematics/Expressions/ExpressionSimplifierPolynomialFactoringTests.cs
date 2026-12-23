using System;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission M4 — polynomial factoring (<c>docs/expressions/SimplifierFlatten.md</c> §47), opt-in
/// (<see cref="ExpressionSimplifier.PolynomialFactoringEnabled"/>, D7). The default engine keeps the historical result (Horner, the global
/// factoring; every historical assertion runs on it); under the switch the factored form is pinned, checked as a fixed point and on exact
/// integral samples (where the expanded and factored computations are both exact).
/// </summary>
[TestClass]
public class ExpressionSimplifierPolynomialFactoringTests
{
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>The polynomial <c>Σ cᵢ xⁱ</c> written as the sum of its monomials, highest first (<c>c * x ** k</c>).</summary>
    /// <param name="coefficients">The coefficients, constant first.</param>
    /// <returns>The sum.</returns>
    private static Expression Poly(params double[] coefficients)
    {
        Expression? sum = null;
        for (int k = coefficients.Length - 1; k >= 0; k--)
        {
            if (coefficients[k] == 0) continue;
            Expression power = k == 0 ? Expression.Constant(1.0) : k == 1 ? X : Expression.Power(X, Expression.Constant((double)k));
            Expression term = k == 0 ? Expression.Constant(coefficients[k]) : coefficients[k] == 1 ? power : Expression.Multiply(Expression.Constant(coefficients[k]), power);
            sum = sum is null ? term : Expression.Add(sum, term);
        }

        return sum!;
    }

    /// <summary>A sparse polynomial <c>Σ c * x ** k</c>.</summary>
    /// <param name="terms">The (exponent, coefficient) pairs.</param>
    /// <returns>The sum.</returns>
    private static Expression Sparse(params (int Exponent, double Coefficient)[] terms)
        => terms.Select(t => t.Exponent == 0 ? (Expression)Expression.Constant(t.Coefficient) : Expression.Multiply(Expression.Constant(t.Coefficient), Expression.Power(X, Expression.Constant((double)t.Exponent)))).Aggregate(Expression.Add);

    /// <summary>Simplifies with M4 on, asserting a fixed point after <paramref name="calls"/> calls.</summary>
    /// <param name="source">The source.</param>
    /// <param name="calls">The calls to the fixed point (1 by default).</param>
    /// <returns>The result of one call.</returns>
    private static Expression On(Expression source, int calls = 1)
    {
        ExpressionSimplifier.PolynomialFactoringEnabled = true;
        try
        {
            Expression first = S(source), current = first;
            for (int i = 1; i < calls; i++) current = S(current);
            Assert.AreEqual(Text(current), Text(S(current)), "not a fixed point: " + Text(source));
            return first;
        }
        finally
        {
            ExpressionSimplifier.PolynomialFactoringEnabled = false;
        }
    }

    /// <summary>Asserts the values agree on small integers, where both computations are exact.</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">The result.</param>
    private static void AssertSameValues(Expression source, Expression result)
    {
        var left = Expression.Lambda<Func<double, double>>(source, X).Compile();
        var right = Expression.Lambda<Func<double, double>>(result, X).Compile();
        foreach (double x in new[] { -7.0, -3.0, -1.0, 0.0, 0.5, 1.0, 2.0, 3.0, 4.0, 11.0 })
        {
            Assert.AreEqual(left(x), right(x), $"{Text(source)} -> {Text(result)} at {x}");
        }
    }

    /// <summary>Asserts the factored form under M4 and the historical result by default.</summary>
    /// <param name="source">The source.</param>
    /// <param name="expected">The factored form.</param>
    /// <param name="historical">The default result.</param>
    private static void AssertFactored(Expression source, string expected, string historical)
    {
        Expression result = On(source);
        Assert.AreEqual(expected, Text(result), Text(source));
        AssertSameValues(source, result);
        Assert.AreEqual(historical, Text(S(source)), "default: " + Text(source));
    }

    /// <summary>D4: degree 2 by its exact discriminant, rational roots and double roots included.</summary>
    [TestMethod]
    public void Quadratics_SplitByTheirDiscriminant()
    {
        AssertFactored(Poly(6, -5, 1), "(-3 + x) * (-2 + x)", "6 + (x * (-5 + x))");
        AssertFactored(Poly(4, -6, 2), "2 * ((-2 + x) * (-1 + x))", "2 * (2 + (x * (-3 + x)))");
        AssertFactored(Poly(-1, 0, 4), "(-1 + (2 * x)) * (1 + (2 * x))", "-1 + (4 * (x ** 2))");
        AssertFactored(Poly(1, 2, 1), "(1 + x) ** 2", "1 + (x * (2 + x))");
        AssertFactored(Poly(4, -12, 9), "(-2 + (3 * x)) ** 2", "4 + (3 * (x * (-4 + (3 * x))))");
        AssertFactored(Poly(-6, 5, -1), "-((-3 + x) * (-2 + x))", Text(S(Poly(-6, 5, -1))));
    }

    /// <summary>D3/D5: the identities of degree 3 and the rational roots of the cubics, then the quadratic step.</summary>
    [TestMethod]
    public void Cubics_SplitByTheirRoots()
    {
        AssertFactored(Poly(-8, 0, 0, 1), "(-2 + x) * (4 + (x * (2 + x)))", "-8 + (x ** 3)");
        AssertFactored(Poly(27, 0, 0, 1), "(3 + x) * (9 + (x * (-3 + x)))", "27 + (x ** 3)");
        AssertFactored(Poly(1, 3, 3, 1), "(1 + x) ** 3", Text(S(Poly(1, 3, 3, 1))));
        AssertFactored(Poly(-6, 11, -6, 1), "(-3 + x) * ((-2 + x) * (-1 + x))", Text(S(Poly(-6, 11, -6, 1))));
        AssertFactored(Poly(2, -3, -3, 2), "(-2 + x) * ((-1 + (2 * x)) * (1 + x))", Text(S(Poly(2, -3, -3, 2))));
        AssertFactored(Poly(1, -1, -1, 1), "(1 + x) * ((-1 + x) ** 2)", Text(S(Poly(1, -1, -1, 1))));
        AssertFactored(Poly(0, -1, 1, 6), "x * ((-1 + (3 * x)) * (1 + (2 * x)))", Text(S(Poly(0, -1, 1, 6))));
    }

    /// <summary>D6/D9: the substitution <c>u = x ** g</c>, the integer roots of higher degrees, the bound ±10 and the lowest power.</summary>
    [TestMethod]
    public void HigherDegrees_SplitByIntegerRoots()
    {
        AssertFactored(Poly(4, 0, -5, 0, 1), "(-2 + x) * ((-1 + x) * ((1 + x) * (2 + x)))", Text(S(Poly(4, 0, -5, 0, 1))));
        AssertFactored(Poly(-1, 0, 0, 0, 1), "(-1 + x) * ((1 + x) * (1 + (x ** 2)))", "-1 + (x ** 4)");
        AssertFactored(Poly(1, -4, 6, -4, 1), "(-1 + x) ** 4", Text(S(Poly(1, -4, 6, -4, 1))));
        AssertFactored(Poly(0, -6, 5, 5, -5, 1), "x * ((-3 + x) * ((-2 + x) * ((-1 + x) * (1 + x))))", Text(S(Poly(0, -6, 5, 5, -5, 1))));
        AssertFactored(Poly(0, 0, 10000, -200, 1), "(x ** 2) * ((-100 + x) ** 2)", Text(S(Poly(0, 0, 10000, -200, 1))));
        AssertFactored(Poly(-10000, 0, 1), "(-100 + x) * (100 + x)", "-10000 + (x ** 2)");

        // Degree 2 is exact whatever the root (the discriminant).
        AssertFactored(Poly(-10201, 0, 1), "(-101 + x) * (101 + x)", "-10201 + (x ** 2)");
        Expression outside = Poly(0, 0, 10201, -202, 1);
        Assert.AreEqual("(x ** 2) * ((-101 + x) ** 2)", Text(On(outside)));

        // Beyond degree 4, an integer root outside -10..10 is not searched (the owner's bound): (x - 11) * (x ** 4 + x + 1).
        Expression quintic = Poly(-11, -10, -1, 0, -11, 1);
        Assert.AreEqual(Text(S(quintic)), Text(On(quintic)));

        // Degree 3 keeps its integer roots beyond 10 through the bounded divisors of D5 (x ** 3 - 8000 = (x - 20) * (...)).
        Expression cubic = Poly(-8000, 0, 0, 1);
        Assert.AreEqual("(-20 + x) * (400 + (x * (20 + x)))", Text(On(cubic)));
    }

    /// <summary>
    /// M4-Q: a quartic without an integer root in -10..10 splits into a factor of degree 1 or 2 interpolated from its values at the integers
    /// of -10..10 (Kronecker): two quadratics (x ** 4 + 4, x ** 4 + x ** 2 + 1), a square, a linear factor whose root lies beyond 10 or is
    /// rational, and an irreducible quartic keeps the default result.
    /// </summary>
    [TestMethod]
    public void Quartics_SplitByTheirValues()
    {
        AssertFactored(Poly(4, 0, 0, 0, 1), "(2 + (x * (-2 + x))) * (2 + (x * (2 + x)))", "4 + (x ** 4)");
        AssertFactored(Poly(1, 0, 1, 0, 1), "(1 + (x * (-1 + x))) * (1 + (x * (1 + x)))", Text(S(Poly(1, 0, 1, 0, 1))));
        AssertFactored(Poly(1, 2, 3, 2, 1), "(1 + (x * (1 + x))) ** 2", Text(S(Poly(1, 2, 3, 2, 1))));
        AssertFactored(Poly(6, 3, 5, 1, 1), "(2 + (x * (1 + x))) * (3 + (x ** 2))", Text(S(Poly(6, 3, 5, 1, 1))));

        // A linear factor whose root lies beyond 10 (101) or is rational (1 / 2): found from the values at -10..10, not from the root.
        AssertFactored(Poly(-101, -100, 1, -101, 1), "(-101 + x) * (1 + (x * (1 + (x ** 2))))", Text(S(Poly(-101, -100, 1, -101, 1))));
        AssertFactored(Poly(-1, 1, 2, -1, 2), "(-1 + (2 * x)) * (1 + (x * (1 + (x ** 2))))", Text(S(Poly(-1, 1, 2, -1, 2))));

        // Irreducible over the rationals, or with every value at -10..10 beyond 10^6 (nothing to factor within the bound): the default.
        foreach (Expression irreducible in new[] { Poly(3, 0, 0, 0, 1), Poly(2, 0, 0, 0, 1), Poly(1, 1, 1, 1, 1), Poly(4_000_000, 0, 0, 0, 1) })
        {
            Assert.AreEqual(Text(S(irreducible)), Text(On(irreducible)), Text(irreducible));
        }
    }
    /// <summary>
    /// D8 and the bounds: no rational root (<c>x ** 2 + 1</c>, <c>x ** 3 - 2</c>; <c>x ** 4 + 4</c> splits since M4-Q), a growth beyond three terms (<c>x ** 7 - 1</c> by <c>x - 1</c>), a second parameter, a fractional or
    /// special coefficient keep the default result.
    /// </summary>
    [TestMethod]
    public void Refusals_KeepTheDefaultResult()
    {
        Expression[] sources =
        [
            Poly(1, 0, 1),
            Poly(-2, 0, 0, 1),
            Sparse((7, 1), (0, -1)),
            Expression.Add(Poly(6, -5, 1), Y),
            Poly(6, -5.5, 1),
            Poly(6, double.NaN, 1),
            Poly(1, 1, 1),
        ];
        foreach (Expression source in sources)
        {
            ExpressionSimplifier.PolynomialFactoringEnabled = true;
            string on;
            try
            {
                on = Text(S(source));
            }
            finally
            {
                ExpressionSimplifier.PolynomialFactoringEnabled = false;
            }

            Assert.AreEqual(Text(S(source)), on, Text(source));
        }

        Assert.AreEqual("((-1 + (x ** 25)) ** 2) * ((1 + (x ** 25)) ** 2)", Text(On(Sparse((100, 1), (50, -2), (0, 1)))));

        // A sparse high degree splits by the substitutions alone, without densifying (u ** 2 - 1 four times; x ** 25 - 1 keeps its two terms).
        Assert.AreEqual("(-1 + (x ** 25)) * ((1 + (x ** 25)) * ((1 + (x ** 50)) * (1 + (x ** 100))))", Text(On(Sparse((200, 1), (0, -1)))));
    }

    /// <summary>A polynomial factor of a product, and a factor kept irreducible whose Horner residue the next call factors (§47.5).</summary>
    [TestMethod]
    public void Contexts_AndTheSecondCallResidue()
    {
        Assert.AreEqual("y * ((-3 + x) * (-2 + x))", Text(On(Expression.Multiply(Poly(6, -5, 1), Y))));
        Expression twelve = Sparse((12, 1), (0, -1));
        Expression once = On(twelve, calls: 2);
        AssertSameValues(twelve, once);
    }

    /// <summary>The switch is off by default (D7: the numeric contract waits for the owner's arbitration).</summary>
    [TestMethod]
    public void Switch_IsOffByDefault() => Assert.IsFalse(ExpressionSimplifier.PolynomialFactoringEnabled);
}
