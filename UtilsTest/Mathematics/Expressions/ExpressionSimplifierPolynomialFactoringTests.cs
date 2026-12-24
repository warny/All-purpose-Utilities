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
    /// Asserts the values agree within a few ulps: a sub-function is not integral, so the expanded and factored computations round
    /// differently (D7, the reason M4 is opt-in).
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="result">The result.</param>
    private static void AssertCloseValues(Expression source, Expression result)
    {
        var left = Expression.Lambda<Func<double, double>>(source, X).Compile();
        var right = Expression.Lambda<Func<double, double>>(result, X).Compile();
        foreach (double x in new[] { -7.0, -3.0, -1.0, 0.0, 0.5, 1.0, 2.0, 3.0, 4.0, 11.0 })
        {
            double expected = left(x), actual = right(x);
            Assert.IsTrue(Math.Abs(expected - actual) <= 1e-12 * Math.Max(1.0, Math.Abs(expected)), $"{Text(source)} -> {Text(result)} at {x}: {expected} / {actual}");
        }
    }

    /// <summary>A user method with the shape of <see cref="Math.Cos"/>: never a polynomial variable (not a runtime method).</summary>
    /// <param name="value">The argument.</param>
    /// <returns>Its cosine.</returns>
    public static double UserCos(double value) => Math.Cos(value);

    /// <summary>The polynomial <c>Σ cᵢ uⁱ</c> in a sub-expression <paramref name="u"/> (a new node per occurrence, as a source writes it).</summary>
    /// <param name="u">Builds one occurrence of the variable.</param>
    /// <param name="coefficients">The coefficients, constant first.</param>
    /// <returns>The sum, highest power first.</returns>
    private static Expression PolyOf(Func<Expression> u, params double[] coefficients)
    {
        Expression? sum = null;
        for (int k = coefficients.Length - 1; k >= 0; k--)
        {
            if (coefficients[k] == 0) continue;
            Expression power = k == 0 ? Expression.Constant(1.0) : k == 1 ? u() : Expression.Power(u(), Expression.Constant((double)k));
            Expression term = k == 0 ? Expression.Constant(coefficients[k]) : coefficients[k] == 1 ? power : Expression.Multiply(Expression.Constant(coefficients[k]), power);
            sum = sum is null ? term : Expression.Add(sum, term);
        }

        return sum!;
    }

    private static Expression Cos() => Expression.Call(typeof(Math).GetMethod(nameof(Math.Cos))!, X);

    private static Expression Sin() => Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin))!, X);

    /// <summary>
    /// M4-A: identical sub-functions are a polynomial variable (<c>cos(x) ** 2 - 2 * cos(x) + 1 = (cos(x) - 1) ** 2</c>), with the same
    /// factorizations as a parameter; the default engine, and M4 with the atoms disabled, keep the historical result.
    /// </summary>
    [TestMethod]
    public void IdenticalSubFunctions_AreAVariable()
    {
        string cos = Text(Cos());
        Expression square = PolyOf(Cos, 1, -2, 1);
        Expression result = On(square);
        Assert.AreEqual($"(-1 + {cos}) ** 2", Text(result));
        AssertCloseValues(square, result);
        Assert.AreEqual("1 + ((-2 + " + cos + ") * " + cos + ")", Text(S(square)));

        Expression quadratic = PolyOf(Cos, 6, -5, 1);
        Assert.AreEqual($"(-3 + {cos}) * (-2 + {cos})", Text(On(quadratic)));
        AssertCloseValues(quadratic, On(quadratic));
        Expression quartic = PolyOf(Sin, 4, 0, 0, 0, 1);
        string sin = Text(Sin());
        Assert.AreEqual($"(2 + ((-2 + {sin}) * {sin})) * (2 + ((2 + {sin}) * {sin}))", Text(On(quartic)));
        AssertCloseValues(quartic, On(quartic));

        // The atoms disabled: the parameter-only projection of M4 (here, the default result).
        ExpressionSimplifier.PolynomialAtomsDisabled = true;
        try
        {
            Assert.AreEqual(Text(S(square)), Text(On(square)));
        }
        finally
        {
            ExpressionSimplifier.PolynomialAtomsDisabled = false;
        }
    }

    /// <summary>
    /// M4-A refusals: two distinct sub-functions (<c>Sin(x) ** 2 + Cos(x) ** 2</c> keeps its rule and gives <c>1</c>), a sub-function and its
    /// parameter, and a user method are never one variable.
    /// </summary>
    [TestMethod]
    public void DistinctOrUserSubFunctions_AreNotAVariable()
    {
        // The identity rule is written for double.Sin / double.Cos; the Math pair keeps its default form under M4 too.
        Expression DoubleCall(string name) => Expression.Call(typeof(double).GetMethod(name, [typeof(double)])!, X);
        Expression pythagoras = Expression.Add(Expression.Power(DoubleCall(nameof(double.Sin)), Expression.Constant(2.0)), Expression.Power(DoubleCall(nameof(double.Cos)), Expression.Constant(2.0)));
        Assert.AreEqual("1", Text(On(pythagoras)));
        Expression mathPythagoras = Expression.Add(Expression.Power(Sin(), Expression.Constant(2.0)), Expression.Power(Cos(), Expression.Constant(2.0)));
        Assert.AreEqual(Text(S(mathPythagoras)), Text(On(mathPythagoras)));

        Expression mixed = Expression.Add(Expression.Add(Expression.Power(Cos(), Expression.Constant(2.0)), Expression.Multiply(Expression.Constant(-2.0), X)), Expression.Constant(1.0));
        Assert.AreEqual(Text(S(mixed)), Text(On(mixed)));

        Expression User() => Expression.Call(typeof(ExpressionSimplifierPolynomialFactoringTests).GetMethod(nameof(UserCos))!, X);
        Expression user = PolyOf(User, 1, -2, 1);
        Assert.AreEqual(Text(S(user)), Text(On(user)));
    }
    /// <summary>
    /// M4-S: a separable sum of polynomials in distinct variables (no term mixes two of them) completes its squares when the shares
    /// <c>b² / (4a)</c> of its groups absorb its constants exactly: <c>x ** 2 + cos(x) ** 2 + 2 * x - 2 * cos(x) + 2</c> gives
    /// <c>(x + 1) ** 2 + (cos(x) - 1) ** 2</c>.
    /// </summary>
    [TestMethod]
    public void SeparableSums_CompleteTheirSquares()
    {
        string cos = Text(Cos());
        Expression Square(Expression u) => Expression.Power(u, Expression.Constant(2.0));
        Expression source = Expression.Add(Expression.Subtract(Expression.Add(Expression.Add(Square(X), Square(Cos())), Expression.Multiply(Expression.Constant(2.0), X)), Expression.Multiply(Expression.Constant(2.0), Cos())), Expression.Constant(2.0));
        Expression result = On(source);
        // The engine orders the sum canonically: the call square first.
        Assert.AreEqual($"((-1 + {cos}) ** 2) + ((1 + x) ** 2)", Text(result));
        AssertCloseValues(source, result);
        string historical = Text(S(source));
        Assert.AreNotEqual(Text(result), historical);

        // Two parameters, a leading coefficient and a negative group: 2 x² + 4 x - y² + 6 y - 7 = 2 (x + 1)² - (y - 3)².
        Expression two = Expression.Add(Expression.Add(Expression.Add(Expression.Add(Expression.Multiply(Expression.Constant(2.0), Square(X)), Expression.Multiply(Expression.Constant(4.0), X)), Expression.Negate(Square(Y))), Expression.Multiply(Expression.Constant(6.0), Y)), Expression.Constant(-7.0));
        Expression twoResult = new ExpressionSimplifier().Simplify(two);
        ExpressionSimplifier.PolynomialFactoringEnabled = true;
        try
        {
            twoResult = new ExpressionSimplifier().Simplify(two);
            Assert.AreEqual(Text(twoResult), Text(new ExpressionSimplifier().Simplify(twoResult)), "not a fixed point");
        }
        finally
        {
            ExpressionSimplifier.PolynomialFactoringEnabled = false;
        }

        var left = Expression.Lambda<Func<double, double, double>>(two, X, Y).Compile();
        var right = Expression.Lambda<Func<double, double, double>>(twoResult, X, Y).Compile();
        StringAssert.Contains(Text(twoResult), "(1 + x) ** 2");
        StringAssert.Contains(Text(twoResult), "(-3 + y) ** 2");
        foreach ((double x, double y) in new[] { (0.0, 0.0), (1.0, 2.0), (-3.0, 5.0), (7.0, -1.0) }) Assert.AreEqual(left(x, y), right(x, y));

        // The constants the shares leave are a constant term (owner's choice): + 3 gives the two squares + 1.
        Expression remainder = Expression.Add(Expression.Subtract(Expression.Add(Expression.Add(Square(X), Square(Cos())), Expression.Multiply(Expression.Constant(2.0), X)), Expression.Multiply(Expression.Constant(2.0), Cos())), Expression.Constant(3.0));
        Expression remainderResult = On(remainder);
        Assert.AreEqual($"1 + (((-1 + {cos}) ** 2) + ((1 + x) ** 2))", Text(remainderResult));
        AssertCloseValues(remainder, remainderResult);
        Assert.AreEqual("3 + ((x * (2 + x)) + ((-2 + " + cos + ") * " + cos + "))", Text(S(remainder)), "default");
    }

    /// <summary>
    /// M4-D (owner's request): a separable difference of two squares, no remainder, is a product:
    /// <c>x ** 2 + 2 x - cos(x) ** 2 + 2 cos(x) = (x + 1)² - (cos(x) - 1)² = (x - cos(x) + 2) (x + cos(x))</c>; square cofactors of the
    /// contents are taken (<c>4 (x + 1)² - y²</c>); a remainder, or contents whose ratio is no square, keep the sum of squares.
    /// </summary>
    [TestMethod]
    public void SeparableSquareDifferences_AreProducts()
    {
        string cos = Text(Cos());
        Expression Square(Expression u) => Expression.Power(u, Expression.Constant(2.0));
        Expression C(double value) => Expression.Constant(value);
        Expression Times(double value, Expression u) => Expression.Multiply(C(value), u);

        Expression source = Expression.Add(Expression.Subtract(Expression.Add(Square(X), Times(2, X)), Square(Cos())), Times(2, Cos()));
        Expression result = On(source);
        Assert.AreEqual($"(2 + (x + (0 - {cos}))) * (x + {cos})", Text(result));
        AssertCloseValues(source, result);
        Assert.AreEqual("(x * (2 + x)) + ((2 + (0 - " + cos + ")) * " + cos + ")", Text(S(source)), "default");

        ExpressionSimplifier.PolynomialSquareDifferenceDisabled = true;
        try
        {
            Assert.AreEqual($"(0 - ((-1 + {cos}) ** 2)) + ((1 + x) ** 2)", Text(On(source)));
        }
        finally
        {
            ExpressionSimplifier.PolynomialSquareDifferenceDisabled = false;
        }

        (Expression Source, string Expected)[] cases =
        [
            (Expression.Subtract(Expression.Add(Expression.Add(Square(X), Times(2, X)), C(1)), Square(Y)), "(1 + (x + y)) * (1 + ((0 - y) + x))"),
            (Expression.Subtract(Expression.Add(Expression.Add(Times(4, Square(X)), Times(8, X)), C(4)), Square(Y)), "(2 + (y + (2 * x))) * (2 + ((0 - y) + (2 * x)))"),
            (Expression.Add(Expression.Add(Expression.Subtract(Expression.Negate(Square(X)), Times(2, X)), Square(Y)), Times(2, Y)), "-((2 + (x + y)) * ((0 - y) + x))"),
            (Expression.Add(Expression.Add(Expression.Add(Square(X), Times(2, X)), Times(-2, Square(Y))), Times(4, Y)), "1 + ((-2 * ((-1 + y) ** 2)) + ((1 + x) ** 2))"),
        ];
        foreach ((Expression input, string expected) in cases)
        {
            ExpressionSimplifier.PolynomialFactoringEnabled = true;
            Expression output;
            try
            {
                output = new ExpressionSimplifier().Simplify(input);
                Assert.AreEqual(Text(output), Text(new ExpressionSimplifier().Simplify(output)), "not a fixed point: " + Text(input));
            }
            finally
            {
                ExpressionSimplifier.PolynomialFactoringEnabled = false;
            }

            Assert.AreEqual(expected, Text(output), Text(input));
            var left = Expression.Lambda<Func<double, double, double>>(input, X, Y).Compile();
            var right = Expression.Lambda<Func<double, double, double>>(output, X, Y).Compile();
            foreach ((double x, double y) in new[] { (0.0, 0.0), (1.0, 2.0), (-3.0, 5.0), (7.0, -1.0) }) Assert.AreEqual(left(x, y), right(x, y), Text(input));
        }
    }
    /// <summary>
    /// M4-S refusals: a share that is not an integer, a group of degree 3, and the separation disabled keep the default result.
    /// </summary>
    [TestMethod]
    public void SeparableSums_RefuseInexactCompletions()
    {
        Expression Square(Expression u) => Expression.Power(u, Expression.Constant(2.0));
        Expression Sum(Expression a, Expression b, double linearA, double linearB, double constant)
            => Expression.Add(Expression.Add(Expression.Add(Expression.Add(Square(a), Expression.Multiply(Expression.Constant(linearA), a)), Square(b)), Expression.Multiply(Expression.Constant(linearB), b)), Expression.Constant(constant));
        Expression[] sources =
        [
            Sum(X, Y, 1, 2, 1),
            Expression.Add(Sum(X, Y, 2, 2, 2), Expression.Power(Cos(), Expression.Constant(3.0))),
        ];
        foreach (Expression source in sources) Assert.AreEqual(Text(S(source)), Text(On(source)), Text(source));

        Expression exact = Sum(X, Cos(), 2, -2, 2);
        ExpressionSimplifier.PolynomialSeparationDisabled = true;
        try
        {
            Assert.AreEqual(Text(S(exact)), Text(On(exact)));
        }
        finally
        {
            ExpressionSimplifier.PolynomialSeparationDisabled = false;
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

    /// <summary>
    /// Review of #746: no completed square introduces a constant that hides the other terms; the share is bounded unless the source holds
    /// such a constant or the result is a product without it, and every constant written is exact.
    /// </summary>
    [TestMethod]
    public void SeparableSums_KeepSmallTermsVisible()
    {
        Expression Group(Expression u, double linear) => Expression.Add(Expression.Power(u, Expression.Constant(2.0)), Expression.Multiply(Expression.Constant(linear), u));
        Expression[] refused =
        [
            Expression.Add(Group(X, 2e9), Expression.Add(Y, Expression.Constant(1.0))),
            Expression.Add(Group(X, 2e8), Group(Y, 2)),
            Expression.Add(Group(X, 9007199254740990), Group(Y, 2)),
        ];
        foreach (Expression source in refused)
        {
            Expression result = On(source);
            Assert.AreEqual(Text(S(source)), Text(result), Text(source));
            var left = Expression.Lambda<Func<double, double, double>>(source, X, Y).Compile();
            var right = Expression.Lambda<Func<double, double, double>>(result, X, Y).Compile();
            foreach ((double x, double y) in new[] { (0.0, 0.0), (0.0, 5.0), (1e-3, 0.5) }) Assert.AreEqual(left(x, y), right(x, y), 1e-9, Text(source));
        }

        // The large shares cancel in the product: nothing but the coefficients of the source is written.
        Expression difference = On(Expression.Subtract(Group(X, 2e9), Group(Y, 2e9)));
        Assert.AreEqual("(2000000000 + (x + y)) * ((0 - y) + x)", Text(difference));
    }

    /// <summary>
    /// Review of #746: one completed square with a constant beside it is no simplification; two are, and one that absorbs the constants is.
    /// </summary>
    [TestMethod]
    public void SeparableSums_NeedTwoSquaresOrNoRemainder()
    {
        Expression square = Expression.Add(Expression.Power(X, Expression.Constant(2.0)), Expression.Multiply(Expression.Constant(2.0), X));
        Assert.AreEqual("y + (x * (2 + x))", Text(On(Expression.Add(square, Y))));
        Assert.AreEqual("y + ((1 + x) ** 2)", Text(On(Expression.Add(Expression.Add(square, Y), Expression.Constant(1.0)))));
    }

    /// <summary>Review of #746: <c>sin² + cos² = 1</c> is applied before a square is completed, whatever the other terms.</summary>
    [TestMethod]
    public void TrigonometricIdentity_ComesBeforeTheSquares()
    {
        Expression Call(string name) => Expression.Call(typeof(double).GetMethod(name, [typeof(double)])!, X);
        Expression Square(Expression u) => Expression.Power(u, Expression.Constant(2.0));
        Expression identity = Expression.Add(Square(Call(nameof(double.Sin))), Square(Call(nameof(double.Cos))));
        string cos = Text(Call(nameof(double.Cos)));
        Expression linear = Expression.Subtract(identity, Expression.Multiply(Expression.Constant(2.0), Call(nameof(double.Cos))));
        Assert.AreEqual($"1 + (-2 * {cos})", Text(On(linear)));
        Assert.AreEqual(Text(S(linear)), Text(On(linear)));
        Expression beside = Expression.Add(Expression.Add(identity, Square(Y)), Expression.Multiply(Expression.Constant(2.0), Y));
        Assert.AreEqual("(1 + y) ** 2", Text(On(beside)));
    }

    /// <summary>
    /// Review of #746: a polynomial is recognized in the first call from its raw monomials (<c>x * x</c>, <c>(x * -1) * x</c>) and from
    /// the constants the levels fold, and its factors are in the canonical order of the products.
    /// </summary>
    [TestMethod]
    public void FactoredForms_AreFixedPoints()
    {
        Expression One() => Expression.Constant(1.0);
        Expression MinusOne() => Expression.Constant(-1.0);
        Assert.AreEqual("(-1 + x) * (1 + x)", Text(On(Expression.Subtract(Expression.Multiply(X, X), One()))));
        Assert.AreEqual("-((-1 + x) * (1 + x))", Text(On(Expression.Add(Expression.Multiply(Expression.Multiply(X, MinusOne()), X), One()))));
        Assert.AreEqual("(-1 + x) * (1 + x)", Text(On(Expression.Add(Expression.Power(X, Expression.Constant(2.0)), Expression.Power(MinusOne(), One())))));
        AssertFactored(Poly(8, -8, -7, 7), "(-8 + (7 * (x ** 2))) * (-1 + x)", Text(S(Poly(8, -8, -7, 7))));

        var random = new Random(746);
        int factored = 0;
        for (int round = 0; round < 400; round++)
        {
            Expression source = Poly([.. Enumerable.Range(0, 5).Select(_ => (double)random.Next(-9, 10)), 1]);
            if (Text(On(source, calls: 2)) != Text(S(source))) factored++;
        }

        Assert.IsTrue(factored > 0);
    }

    /// <summary>
    /// Review of #746: the searches of M4 have an allowance per operation, so many irreducible quartics never exhaust the budget of an
    /// expression the engine simplifies without M4; each operation has its own.
    /// </summary>
    [TestMethod]
    public void Searches_AreBoundedPerOperation()
    {
        static Expression Sum(int count) => Enumerable.Range(0, count).Select(static n =>
        {
            ParameterExpression p = Expression.Parameter(typeof(double), "p" + n);
            Expression Term(double c, double k) => Expression.Multiply(Expression.Constant(c), Expression.Power(p, Expression.Constant(k)));
            Expression quartic = Expression.Add(Expression.Add(Expression.Add(Term(1, 4), Term(1, 3)), Term(3, 1)), Expression.Constant(720720.0));
            return (Expression)Expression.Call(typeof(Math).GetMethod(nameof(Math.Exp))!, quartic);
        }).Aggregate(Expression.Add);

        static long Visits(int count, bool enabled) => ExpressionResourceBudget.Run(ExpressionResourceLimits.Unlimited, null, null, null, (Source: Sum(count), Enabled: enabled), static state =>
        {
            long before = ExpressionResourceBudget.StructuralVisits;
            if (state.Enabled) On(state.Source); else S(state.Source);
            return ExpressionResourceBudget.StructuralVisits - before;
        });

        long one = Visits(1, true) - Visits(1, false);
        Assert.IsTrue(20 * one > 2 * ExpressionSimplifier.PolynomialSearchAllowance, $"{one} visits for one quartic: the bound would not be reached");
        // Beyond the allowance, M4 only reads the chains: a part of what the engine already spends on them.
        long without = Visits(20, false), added = Visits(20, true) - without;
        Assert.IsTrue(added <= ExpressionSimplifier.PolynomialSearchAllowance + without / 2, $"{added} added visits to {without}");
        Assert.AreEqual("(-1 + x) * (1 + x)", Text(On(Poly(-1, 0, 1))));
    }
}
