using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// The integration of flat products and quotients (<c>docs/expressions/FlattenArchitecture.md</c> §22): constant factors, powers of the
/// variable, one function left, and the refusals. An antiderivative is checked by its numerical derivative.
/// </summary>
[TestClass]
public class ExpressionIntegrationProductTests
{
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");

    /// <summary>A function whose behavior the analysis does not know.</summary>
    /// <param name="value">The argument.</param>
    /// <returns>The argument plus one.</returns>
    private static double Unknown(double value) => value + 1;

    /// <summary>A function declared deterministic.</summary>
    /// <param name="value">The argument.</param>
    /// <returns>The argument plus one.</returns>
    [Deterministic]
    private static double Declared(double value) => value + 1;

    /// <summary>Integrates a body over <c>x</c>.</summary>
    /// <param name="body">The body.</param>
    /// <returns>The antiderivative, a function of <c>(x, a, b)</c>.</returns>
    private static Expression<Func<double, double, double, double>> Integrate(Expression body)
        => (Expression<Func<double, double, double, double>>)new ExpressionIntegration<double>(X).Integrate(Expression.Lambda<Func<double, double, double, double>>(body, X, A, B));

    /// <summary>Asserts the derivative of the antiderivative is the source, on both sides of zero when the source is defined there.</summary>
    /// <param name="body">The source.</param>
    private static void AssertIntegrates(Expression body)
    {
        var source = Expression.Lambda<Func<double, double, double, double>>(body, X, A, B).Compile();
        var integral = Integrate(body).Compile();
        int checkedPoints = 0;
        foreach (double x in new[] { 0.6, 1.3, 2.2, -0.7, -1.9 })
        {
            double expected = source(x, 0.7, -2.1);
            if (!double.IsFinite(expected)) continue;
            const double step = 1e-4;
            double slope = (integral(x - 2 * step, 0.7, -2.1) - 8 * integral(x - step, 0.7, -2.1) + 8 * integral(x + step, 0.7, -2.1) - integral(x + 2 * step, 0.7, -2.1)) / (12 * step);
            Assert.AreEqual(expected, slope, 1e-6 * (1 + Math.Abs(expected)), $"{body} at {x}");
            checkedPoints++;
        }

        Assert.IsTrue(checkedPoints >= 3, $"{body}: {checkedPoints} points");
    }

    /// <summary>Reads the body of a lambda over the shared parameters.</summary>
    /// <param name="function">The function of <c>(x, a, b)</c>.</param>
    /// <returns>Its body, over <c>x</c>, <c>a</c> and <c>b</c>.</returns>
    private static Expression Body(Expression<Func<double, double, double, double>> function)
        => new Substitution(function.Parameters.Zip([X, A, B]).ToDictionary(pair => pair.First, pair => pair.Second)).Visit(function.Body);

    /// <summary>Replaces parameters.</summary>
    /// <param name="map">The replacements.</param>
    private sealed class Substitution(Dictionary<ParameterExpression, ParameterExpression> map) : ExpressionVisitor
    {
        /// <summary>Replaces a mapped parameter.</summary>
        /// <param name="node">The parameter.</param>
        /// <returns>Its replacement, or itself.</returns>
        protected override Expression VisitParameter(ParameterExpression node) => map.GetValueOrDefault(node, node);
    }

    /// <summary>Factors that do not read the variable leave the integral, wherever they are; all these sources were refused before.</summary>
    [TestMethod]
    public void ConstantFactors_AreExtracted_WhateverTheirPlace()
    {
        foreach (Expression<Func<double, double, double, double>> source in new Expression<Func<double, double, double, double>>[]
        {
            (x, a, b) => a * x, (x, a, b) => x * a, (x, a, b) => 2 * (a * x), (x, a, b) => a * b * x, (x, a, b) => a * (x * b) * 3,
            (x, a, b) => a * Math.Pow(x, 3), (x, a, b) => a * double.Sin(x), (x, a, b) => double.Sin(x) * a * 2, (x, a, b) => x / a, (x, a, b) => a / x,
            (x, a, b) => a * x / b, (x, a, b) => 1 / (2 * x), (x, a, b) => x / (2 * a), (x, a, b) => 2 / x / a, (x, a, b) => a / (b / x),
            (x, a, b) => a * (x + 1), (x, a, b) => (x + a) / b, (x, a, b) => double.Sin(a) * x, (x, a, b) => (a + b) * double.Exp(2 * x), (x, a, b) => a * -x,
        })
        {
            AssertIntegrates(Body(source));
        }
    }

    /// <summary>The powers of the variable are gathered: products, quotients, roots, exponent <c>-1</c>, powers that cancel out.</summary>
    [TestMethod]
    public void PowersOfTheVariable_AreGathered()
    {
        foreach (Expression<Func<double, double, double, double>> source in new Expression<Func<double, double, double, double>>[]
        {
            (x, a, b) => x * x, (x, a, b) => x * x * x, (x, a, b) => 2 * x * x, (x, a, b) => x * (3 * x), (x, a, b) => x * a * x * b,
            (x, a, b) => x * Math.Pow(x, 2), (x, a, b) => a / (x * x), (x, a, b) => a * x / (x * x), (x, a, b) => a * x / x,
            (x, a, b) => -x * x, (x, a, b) => x * double.Sqrt(x), (x, a, b) => a / (x * double.Sqrt(x)), (x, a, b) => x * double.Sin(x) / x,
        })
        {
            AssertIntegratesWherePossible(Body(source));
        }

        Assert.AreEqual("(a * Log(Abs(x)))", ((LambdaExpression)new ExpressionSimplifier().Simplify(Integrate(Expression.Divide(Expression.Multiply(A, X), Expression.Multiply(X, X))))).Body.ToString());

        // sqrt(x) is NaN for a negative x: such a source is checked on the positive points only.
        static void AssertIntegratesWherePossible(Expression body)
        {
            if (body.ToString().Contains("Sqrt", StringComparison.Ordinal))
            {
                var source = Expression.Lambda<Func<double, double, double, double>>(body, X, A, B).Compile();
                Assert.IsTrue(double.IsNaN(source(-1, 1, 1)));
            }

            AssertIntegrates(body);
        }
    }

    /// <summary>An expression that does not read the variable is integrated as a constant.</summary>
    [TestMethod]
    public void IndependentExpressions_AreConstants()
    {
        double captured = 3;
        foreach (Expression<Func<double, double, double, double>> source in new Expression<Func<double, double, double, double>>[]
        {
            (x, a, b) => a * b, (x, a, b) => a / b, (x, a, b) => double.Sin(a), (x, a, b) => Math.Pow(b, 2), (x, a, b) => double.Exp(a + b) / 2, (x, a, b) => captured * a,
        })
        {
            Expression body = Body(source);
            AssertIntegrates(body);
            Assert.AreEqual(source.Compile()(9, 0.7, -2.1) * 5, Integrate(body).Compile()(5, 0.7, -2.1), 1e-9, body.ToString());
        }
    }

    /// <summary>
    /// The refusals: two functions of the variable, a square root squared (it is not <c>x</c> for a negative one), a call whose behavior is
    /// not known; a method declared deterministic is accepted.
    /// </summary>
    [TestMethod]
    public void Refusals_ArePinned()
    {
        foreach (Expression<Func<double, double, double, double>> source in new Expression<Func<double, double, double, double>>[]
        {
            (x, a, b) => x * double.Sin(x), (x, a, b) => double.Sin(x) * double.Cos(x), (x, a, b) => double.Sin(x) / x, (x, a, b) => double.Sqrt(x) * double.Sqrt(x),
            (x, a, b) => Unknown(a) * x, (x, a, b) => Unknown(a), (x, a, b) => Random.Shared.NextDouble() * x, (x, a, b) => a * (x * (x + 1)),
        })
        {
            Assert.ThrowsExactly<NotSupportedException>(() => Integrate(Body(source)), source.ToString());
        }

        AssertIntegrates(Body((x, a, b) => Declared(a) * x));
        AssertIntegrates(Body((x, a, b) => Declared(b)));
    }

    /// <summary>A user extension node: visiting or reducing it fails the test.</summary>
    private sealed class ArmedNode : Expression
    {
        /// <inheritdoc/>
        public override ExpressionType NodeType => ExpressionType.Extension;

        /// <inheritdoc/>
        public override Type Type => typeof(double);

        /// <inheritdoc/>
        public override bool CanReduce => throw new AssertFailedException("reduced");

        /// <inheritdoc/>
        protected override Expression Accept(ExpressionVisitor visitor) => throw new AssertFailedException("visited");
    }

    /// <summary>A user extension node is not a constant, and none of its traversal members is called to decide it.</summary>
    [TestMethod]
    public void ExtensionFactor_IsRefusedWithoutBeingVisited()
    {
        var integration = new ExpressionIntegration<double>(X);
        Assert.ThrowsExactly<NotSupportedException>(() => integration.Transform(Expression.Multiply(new ArmedNode(), Expression.Multiply(A, X))));
        Assert.ThrowsExactly<NotSupportedException>(() => integration.Transform(new ArmedNode()));
    }

    /// <summary>The pairs the rules of one operator already treated keep the tree they gave.</summary>
    [TestMethod]
    public void HistoricalPairs_KeepTheirTree()
    {
        ConstantExpression two = Expression.Constant(2.0);
        Assert.AreEqual("(2 * (Pow(x, 2) / 2))", Integrate(Expression.Multiply(two, X)).Body.ToString());
        Assert.AreEqual("(2 * (Pow(x, 2) / 2))", Integrate(Expression.Multiply(X, two)).Body.ToString());
        Assert.AreEqual("((Pow(x, 2) / 2) / 2)", Integrate(Expression.Divide(X, two)).Body.ToString());
        Assert.AreEqual("(2 * Log(Abs(x)))", Integrate(Expression.Divide(two, X)).Body.ToString());
        Assert.AreEqual("(2 * Sqrt(x))", Integrate(Expression.Divide(Expression.Constant(1.0), Expression.Call(typeof(double).GetMethod(nameof(double.Sqrt))!, X))).Body.ToString());
    }

    /// <summary>
    /// Random products and quotients of constants, parameters and one integrable function, with random parentheses and order (fixed seed):
    /// every one is integrated, and the derivative of the result is the source.
    /// </summary>
    [TestMethod]
    public void RandomChains_AreIntegrated()
    {
        var random = new Random(20261225);
        for (int run = 0; run < 400; run++)
        {
            var factors = new List<Expression> { X };
            if (random.Next(2) == 0) factors[0] = Expression.Call(typeof(double).GetMethod(random.Next(2) == 0 ? nameof(double.Sin) : nameof(double.Exp))!, X);
            else for (int power = random.Next(3); power > 0; power--) factors.Add(X);
            for (int count = 1 + random.Next(4); count > 0; count--)
            {
                factors.Add(random.Next(3) switch { 0 => A, 1 => B, _ => Expression.Constant((double)(1 + random.Next(5))) });
            }

            Expression[] shuffled = [.. factors.OrderBy(_ => random.Next())];
            AssertIntegrates(Group(shuffled, random));
        }

        // A random grouping; only a group that does not read the variable is a divisor, so the source has an antiderivative.
        static Expression Group(Expression[] items, Random random)
        {
            if (items.Length == 1) return items[0];
            int cut = 1 + random.Next(items.Length - 1);
            Expression left = Group(items[..cut], random), right = Group(items[cut..], random);
            bool divides = random.Next(3) == 0 && !right.ToString().Contains('x', StringComparison.Ordinal);
            return divides ? Expression.Divide(left, right) : Expression.Multiply(left, right);
        }
    }

    /// <summary>A long chain is read once, without one stack frame per factor.</summary>
    [TestMethod]
    public void LongChain_IsIntegrated()
    {
        Expression chain = X;
        for (int index = 0; index < 500; index++) chain = Expression.Multiply(chain, index % 2 == 0 ? A : Expression.Divide(Expression.Constant(1.0), A));
        Func<double, double, double, double> integral = Integrate(chain).Compile();
        Assert.AreEqual(2.0, integral(2, 0.7, 1), 1e-9);
    }

    /// <summary>The <see cref="float"/> integration follows the same rule.</summary>
    [TestMethod]
    public void Float_IsIntegrated()
    {
        Expression<Func<float, float, float>> source = (x, a) => a * x * x / 3f;
        var integral = (Expression<Func<float, float, float>>)new ExpressionIntegration<float>("x").Integrate(source);
        Assert.AreEqual(2f * 27f / 9f, integral.Compile()(3f, 2f), 1e-4f);
    }

    /// <summary>The public extension methods give the simplified antiderivative.</summary>
    [TestMethod]
    public void Extensions_IntegrateProducts()
    {
        Expression<Func<double, double, double>> source = (x, a) => a * x * x;
        var integral = (Expression<Func<double, double, double>>)source.Integrate<double>("x");
        Assert.AreEqual(4 * 27.0 / 3, integral.Compile()(3, 4), 1e-9);
        Assert.IsTrue(source.TryIntegrate<double>("x").Success);
    }
}
