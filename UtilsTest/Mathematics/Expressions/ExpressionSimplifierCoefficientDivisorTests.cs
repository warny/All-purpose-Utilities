using System;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission M2 — FACTORING-COMPLETENESS, phase D (<c>docs/expressions/SimplifierFlatten.md</c> §43): the global factoring of a whole
/// factorable chain gives up the greatest common divisor of its <see cref="double"/> coefficients when they are finite integers of
/// magnitude at most 2^53; a linear chain, a part of a refused chain, the other types and the other coefficients keep the historical
/// result. Every result is a fixed point and evaluates like its source.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierCoefficientDivisorTests
{
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression[] Variables = [X, Y, Z, A, B];

    /// <summary>A constant of <see cref="double"/>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>The product of <paramref name="factors"/>, left-associated.</summary>
    /// <param name="factors">The factors.</param>
    /// <returns>The product.</returns>
    private static Expression Mul(params Expression[] factors) => factors.Aggregate(Expression.Multiply);

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The simplified expression.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>
    /// Asserts that one call gives <paramref name="expected"/>, a structural fixed point, which evaluates like the source on integral
    /// samples (bit for bit: every coefficient and quotient is an exact integer) and on fractional ones (within a relative 1e-12, the
    /// reassociation latitude of the symbolic contract).
    /// </summary>
    /// <param name="source">The source over <see cref="Variables"/>.</param>
    /// <param name="expected">The expected text.</param>
    private static void AssertOneCall(Expression source, string expected)
    {
        Expression once = S(source);
        Assert.AreEqual(expected, Text(once), Text(source));
        Expression twice = S(once);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, twice), $"Not a fixed point: {Text(once)} -> {Text(twice)}");

        Func<double[], double> Compile(Expression body)
        {
            ParameterExpression values = Expression.Parameter(typeof(double[]), "values");
            Expression bound = new Rebinder(values).Visit(body);
            return Expression.Lambda<Func<double[], double>>(bound, values).Compile();
        }

        Func<double[], double> left = Compile(source), right = Compile(once);
        double[][] integral = [[1, 2, 3, 4, 5], [-7, 11, 0, 3, -2], [100, -1000, 17, 9, 1]];
        foreach (double[] sample in integral)
        {
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(left(sample)), BitConverter.DoubleToInt64Bits(right(sample)), Text(source));
        }

        double[][] fractional = [[0.3, -1.7, 2.9, 0.125, 5.5], [1e-3, 7.25, -0.6, 3.3, -2.2]];
        foreach (double[] sample in fractional)
        {
            double expectedValue = left(sample), actual = right(sample);
            Assert.IsTrue(Math.Abs(expectedValue - actual) <= 1e-12 * Math.Max(1, Math.Abs(expectedValue)), $"{Text(source)}: {expectedValue} vs {actual}");
        }
    }

    /// <summary>Rebinds the variables to the elements of an array parameter.</summary>
    private sealed class Rebinder(ParameterExpression values) : ExpressionVisitor
    {
        /// <summary>Replaces a variable by its element.</summary>
        /// <param name="node">The parameter.</param>
        /// <returns>The element access, or the node when it is not a variable.</returns>
        protected override Expression VisitParameter(ParameterExpression node)
        {
            int index = System.Array.IndexOf(Variables, node);
            return index < 0 ? node : Expression.ArrayIndex(values, Expression.Constant(index));
        }
    }

    /// <summary>Runs <paramref name="check"/> with the common divisor switched off.</summary>
    /// <param name="check">The check.</param>
    private static void WithoutDivisor(Action check)
    {
        ExpressionSimplifier.CoefficientGcdDisabled = true;
        try
        {
            check();
        }
        finally
        {
            ExpressionSimplifier.CoefficientGcdDisabled = false;
        }
    }

    /// <summary>
    /// The holders of a symbolic factor give up the divisor of their residues (D3), with a subtraction, a constant residue, and a
    /// chain whose coefficients are all divisible after the merge of its repeated terms.
    /// </summary>
    [TestMethod]
    public void WholeFactorableChains_GiveUpTheDivisor()
    {
        AssertOneCall(Expression.Add(Expression.Add(Mul(K(6), A, X), Mul(K(9), A, Y)), B), "b + (3 * (a * ((2 * x) + (3 * y))))");
        AssertOneCall(Expression.Add(Expression.Subtract(Mul(K(6), A, X), Mul(K(9), A, Y)), B), "b + (3 * (a * ((2 * x) + (-3 * y))))");
        AssertOneCall(Expression.Add(Expression.Add(Mul(K(6), A, X), Mul(K(9), A, Y)), Mul(K(12), A)), "3 * (a * (4 + ((2 * x) + (3 * y))))");
        AssertOneCall(Expression.Add(Expression.Add(Mul(K(6), X), Mul(K(9), Y)), Expression.Add(Mul(K(6), Z), Mul(K(9), A))), "3 * ((2 * (x + z)) + (3 * (y + a)))");
    }

    /// <summary>
    /// Review R7 of #745: the constant term of a residue sum takes part in the decision to search the divisor, beside a single
    /// magnitude of the other terms (<c>6*a*x + 9*a + b</c>: the residue <c>6*x + 9</c> gives <c>3</c>), and holds a magnitude equal to
    /// theirs (<c>6*a*x + 6*a</c>: <c>6</c>, a constant holding no candidate). Coprime or fractional values keep the historical result; a
    /// whole chain <c>c*x + d</c> keeps the contract of the linear chains; the switch restores the historical residues.
    /// </summary>
    [TestMethod]
    public void ResidueConstants_TakePartInTheDivisor()
    {
        Expression Residue(double coefficient, double constant) => Expression.Add(Expression.Add(Mul(K(coefficient), A, X), Mul(K(constant), A)), B);
        AssertOneCall(Residue(6, 9), "b + (3 * (a * (3 + (2 * x))))");
        AssertOneCall(Residue(6, 6), "b + (6 * (a * (1 + x)))");
        AssertOneCall(Expression.Add(Expression.Subtract(Mul(K(4), A, X), Mul(K(6), A)), B), "b + (2 * (a * (-3 + (2 * x))))");
        AssertOneCall(Expression.Add(Mul(K(2), A, X), Mul(K(2), A)), "2 * (a * (1 + x))");

        foreach (double constant in new[] { 7.0, 9.5 })
        {
            Expression source = Residue(6, constant);
            string historical = null!;
            WithoutDivisor(() => historical = Text(S(source)));
            Assert.AreEqual(historical, Text(S(source)), constant.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        AssertOneCall(Expression.Add(Mul(K(6), X), K(6)), "6 + (6 * x)");
        AssertOneCall(Expression.Add(Mul(K(6), X), K(9)), "9 + (6 * x)");
        WithoutDivisor(() => AssertOneCall(Residue(6, 9), "b + (a * (9 + (6 * x)))"));
    }

    /// <summary>The switch restores the historical results: the holders keep their coefficients.</summary>
    [TestMethod]
    public void Switch_RestoresTheHistoricalResult()
    {
        WithoutDivisor(() =>
        {
            AssertOneCall(Expression.Add(Expression.Add(Mul(K(6), A, X), Mul(K(9), A, Y)), B), "b + (a * ((6 * x) + (9 * y)))");
            AssertOneCall(Expression.Add(Expression.Add(Mul(K(6), X), Mul(K(9), Y)), Expression.Add(Mul(K(6), Z), Mul(K(9), A))), "(6 * (x + z)) + (9 * (y + a))");
        });
    }

    /// <summary>
    /// The domain (D4): a coefficient that is fractional, beyond 2^53 or of another type keeps the historical result; a divisor of 1
    /// (a residue without coefficient, coprime coefficients) changes nothing.
    /// </summary>
    [TestMethod]
    public void OutsideTheDomain_NothingChanges()
    {
        Expression Holders(Expression first, Expression second) => Expression.Add(Expression.Add(Mul(first, A, X), Mul(second, A, Y)), B);
        foreach ((double first, double second) in new[] { (1.5, 3.0), (2.5, 4.0), (9007199254740994.0, 2.0), (6.0, 10.0 + 5.0 - 14.0), (4.0, 9.0) })
        {
            Expression source = Holders(K(first), K(second));
            string historical = null!;
            WithoutDivisor(() => historical = Text(S(source)));
            Assert.AreEqual(historical, Text(S(source)), $"{first}, {second}");
        }

        // 2^53 itself is in the domain: the quotient 2^52 is exact.
        AssertOneCall(Holders(K(9007199254740992.0), K(2)), "b + (2 * (a * (y + (4503599627370496 * x))))");

        foreach (Type type in new[] { typeof(int), typeof(long), typeof(float), typeof(decimal) })
        {
            ParameterExpression a = Expression.Parameter(type, "a"), x = Expression.Parameter(type, "x"), y = Expression.Parameter(type, "y");
            Expression source = Expression.Add(
                Expression.Multiply(Expression.Multiply(Expression.Constant(Convert.ChangeType(6, type), type), a), x),
                Expression.Multiply(Expression.Multiply(Expression.Constant(Convert.ChangeType(9, type), type), a), y));
            string historical = null!;
            WithoutDivisor(() => historical = Text(S(source)));
            Assert.AreEqual(historical, Text(S(source)), type.Name);
        }
    }

    /// <summary>
    /// A linear chain keeps the level by level result, its contract (§3): no rule applies to distinct linear terms, so the divisor
    /// is not offered to it.
    /// </summary>
    [TestMethod]
    public void LinearChains_KeepTheLevelByLevelResult()
    {
        AssertOneCall(Expression.Add(Mul(K(6), X), Mul(K(9), Y)), "(6 * x) + (9 * y)");
        AssertOneCall(Expression.Add(Expression.Add(Mul(K(6), X), Mul(K(9), Y)), Mul(K(15), Z)), "(6 * x) + ((9 * y) + (15 * z))");
    }

    /// <summary>
    /// A part of a refused chain gives up no divisor, whichever path simplifies it: its terms depend on the grouping, so its divisor
    /// would make the result depend on it, and the comparer's whole-chain form of such a part is not reused for it.
    /// </summary>
    [TestMethod]
    public void PartsOfARefusedChain_GiveUpNoDivisor()
    {
        ParameterExpression[] p = [.. Enumerable.Range(0, 7).Select(i => Expression.Parameter(typeof(double), "x" + i))];
        Expression Neg(Expression term) => Expression.Subtract(K(0), term);
        Expression inner = Expression.Add(Neg(Mul(K(8), p[6])), Mul(K(100), p[0]));
        Expression source = Expression.Add(Neg(Mul(K(7), Expression.Add(p[3], p[5]))), inner);

        // Alone, the inner chain is a whole chain.
        Assert.AreEqual("4 * ((-2 * x6) + (25 * x0))", Text(S(inner)));

        foreach (bool historical in new[] { true, false })
        {
            ExpressionSimplifier.DualSignConventionDisabled = historical;
            try
            {
                Expression once = S(source);
                string expected = null!;
                WithoutDivisor(() => expected = Text(S(source)));
                Assert.AreEqual(expected, Text(once), historical ? "historical convention" : "dual convention");
                Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), Text(once));
            }
            finally
            {
                ExpressionSimplifier.DualSignConventionDisabled = false;
            }
        }
    }

    /// <summary>
    /// Coefficients of one magnitude are the historical equal-coefficient candidate's: no divisor is offered for them
    /// (<c>2*a*x + 2*a*y + b</c>, <c>-3*x*z + 3*y*z</c>), while distinct magnitudes offer one.
    /// </summary>
    [TestMethod]
    public void EqualMagnitudes_OfferNoDivisor()
    {
        long Divisors(Expression source)
        {
            var statistics = new FlattenAdmissionStatistics();
            ExpressionSimplifier.AdmissionStatistics = statistics;
            try
            {
                S(source);
            }
            finally
            {
                ExpressionSimplifier.AdmissionStatistics = null;
            }

            return statistics.CoefficientDivisors;
        }

        Assert.AreEqual(0, Divisors(Expression.Add(Expression.Add(Mul(K(2), A, X), Mul(K(2), A, Y)), B)));
        Assert.AreEqual(0, Divisors(Expression.Add(Mul(K(-3), X, Z), Mul(K(3), Y, Z))));
        Assert.IsTrue(Divisors(Expression.Add(Expression.Add(Mul(K(6), A, X), Mul(K(9), A, Y)), B)) > 0);
    }
    /// <summary>
    /// The divisors a nested operation offers return with its result into the caller's count: a detached operation starts at zero, and
    /// closing it adds its offers to the caller's instead of restoring the caller's alone, so the caller never reuses the comparer's form of
    /// a chain a divisor may have rewritten.
    /// </summary>
    [TestMethod]
    public void NestedOperations_AddTheirDivisorsToTheCallers()
    {
        System.Reflection.FieldInfo offers = typeof(ExpressionSimplifier).GetField("t_commonDivisorOffers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        long saved = (long)offers.GetValue(null)!;
        try
        {
            offers.SetValue(null, 2L);
            using (ExpressionSimplifier.DetachComparisonMemo(retain: false))
            {
                Assert.AreEqual(0L, (long)offers.GetValue(null)!);
                offers.SetValue(null, 3L);
            }

            Assert.AreEqual(5L, (long)offers.GetValue(null)!);
        }
        finally
        {
            offers.SetValue(null, saved);
        }
    }
    /// <summary>Counts the transformation visits.</summary>
    private sealed class VisitCounter : IExpressionTransformTracer
    {
        /// <summary>Gets the number of treatments entered.</summary>
        public long Visits { get; private set; }

        /// <inheritdoc/>
        public void OnEvent(in ExpressionTransformEvent traceEvent)
        {
            if (traceEvent.Kind == ExpressionTransformEventKind.TransformEnter) Visits++;
        }
    }

    /// <summary>Simplifies <paramref name="source"/> without limits and returns its visits and comparer simplifications.</summary>
    /// <param name="source">The tree.</param>
    /// <returns>The result, the transformation visits and the simplifications requested from the comparer.</returns>
    private static (string Result, long Visits, long ComparerSimplifications) Cost(Expression source)
    {
        var counter = new VisitCounter();
        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            using (ExpressionTransformTracing.Begin(counter))
            {
                return (Text(new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(source)), counter.Visits, statistics.ComparerSimplifications);
            }
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }
    }

    /// <summary>
    /// An operation that offers no divisor reuses the comparer's forms of the parts of its refused chains as the engine without the
    /// divisor does: the guard of those forms costs nothing where the divisor never applies (<c>x0/q - (2*x1 + 2*y1) - …</c>, the family
    /// <c>scfactneg</c> of the audit, cost 25 % more visits and crossed the structural budget at n = 256 when the guard ran on every part).
    /// </summary>
    [TestMethod]
    public void OperationsWithoutDivisor_KeepTheCostOfTheEngineWithoutIt()
    {
        foreach (int n in new[] { 4, 8, 12 })
        {
            Expression source = Expression.Divide(Expression.Parameter(typeof(double), "x0"), Expression.Parameter(typeof(double), "q"));
            for (int i = 1; i < n; i++)
            {
                source = Expression.Add(source, Expression.Negate(Expression.Add(
                    Mul(K(2), Expression.Parameter(typeof(double), "x" + i)),
                    Mul(K(2), Expression.Parameter(typeof(double), "y" + i)))));
            }

            (string Result, long Visits, long ComparerSimplifications) withDivisor = Cost(source);
            (string Result, long Visits, long ComparerSimplifications) withoutDivisor = default;
            WithoutDivisor(() => withoutDivisor = Cost(source));
            Assert.AreEqual(withoutDivisor, withDivisor, $"n = {n}");
        }
    }
}
