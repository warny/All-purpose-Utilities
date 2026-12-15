using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// The bounds and the partial cancellations of the K/N/F mission (<c>docs/expressions/SimplifierFlatten.md</c> §26): the bounded
/// walk of the K admission (<c>HasFewCoefficientTerms</c>), the orientation of F2 after partial cancellations, and the four
/// free-parameter cycles (L-3) the corrections expose.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierFactoringSignBoundsTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression Q = Expression.Parameter(typeof(double), "q");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, Q, X, Y, Z];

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

    /// <summary>A fresh <see cref="double"/> parameter.</summary>
    /// <param name="index">Its index, for its name.</param>
    /// <returns>The parameter.</returns>
    private static ParameterExpression P(int index) => Expression.Parameter(typeof(double), "p" + index.ToString("D5", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>A left-associated sum of <paramref name="count"/> fresh parameters, built iteratively.</summary>
    /// <param name="count">The number of terms.</param>
    /// <returns>The sum.</returns>
    private static Expression LeftChain(int count)
    {
        Expression chain = P(0);
        for (int i = 1; i < count; i++) chain = Expression.Add(chain, P(i));
        return chain;
    }

    /// <summary>A right-associated sum of <paramref name="count"/> fresh parameters, built iteratively.</summary>
    /// <param name="count">The number of terms.</param>
    /// <returns>The sum.</returns>
    private static Expression RightChain(int count)
    {
        Expression chain = P(count - 1);
        for (int i = count - 2; i >= 0; i--) chain = Expression.Add(P(i), chain);
        return chain;
    }

    /// <summary>A balanced sum of <paramref name="count"/> fresh parameters.</summary>
    /// <param name="count">The number of terms.</param>
    /// <param name="first">The index of the first parameter.</param>
    /// <returns>The sum.</returns>
    private static Expression Balanced(int count, int first = 0)
        => count == 1 ? P(first) : Expression.Add(Balanced(count / 2, first), Balanced(count - count / 2, first + count / 2));

    /// <summary>The reference decision of the K admission: at most 16 terms in both coefficients, every one atomic.</summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <returns>The decision a plain recursive count gives.</returns>
    private static bool Oracle(Expression left, Expression right)
    {
        static IEnumerable<Expression> Leaves(Expression e)
            => e is BinaryExpression { NodeType: ExpressionType.Add, Method: null } add ? Leaves(add.Left).Concat(Leaves(add.Right)) : [e];

        static bool Atomic(Expression e, int depth) => e switch
        {
            ParameterExpression or ConstantExpression => true,
            BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide, Method: null } b => depth > 0 && Atomic(b.Left, depth - 1) && Atomic(b.Right, depth - 1),
            _ => false,
        };

        List<Expression> leaves = Leaves(left).Concat(Leaves(right)).ToList();
        return leaves.Count <= ExpressionSimplifier.FinishedCoefficientTerms && leaves.All(leaf => Atomic(leaf, 3));
    }

    // ---------------------------------------------------------------- P1: the bounded walk of K

    /// <summary>
    /// The walk of the K admission at 15, 16 and 17 terms, in left-associated, right-associated and balanced shapes, split between
    /// the two coefficients in every way: the decision is the plain count of the terms, and the work never passes the cap.
    /// </summary>
    [TestMethod]
    [DataRow(15)]
    [DataRow(16)]
    [DataRow(17)]
    public void CoefficientWalk_DecidesOnTheTermCount(int total)
    {
        foreach (Func<int, Expression> shape in new Func<int, Expression>[] { LeftChain, RightChain, n => Balanced(n) })
        {
            for (int left = 1; left < total; left++)
            {
                Expression l = shape(left), r = shape(total - left);
                bool decision = ExpressionSimplifier.HasFewCoefficientTerms(l, r, out int visited);
                Assert.AreEqual(total <= ExpressionSimplifier.FinishedCoefficientTerms, decision, $"{total} terms, {left} on the left");
                Assert.AreEqual(Oracle(l, r), decision);
                Assert.IsTrue(visited <= ExpressionSimplifier.CoefficientWalkNodes, visited.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>
    /// Random coefficients of 1 to 40 terms, of random shapes and leaves (parameters, constants, products, quotients, a sum or a
    /// call nested in a product): the iterative walk takes the decisions of the plain recursive count.
    /// </summary>
    [TestMethod]
    public void CoefficientWalk_KeepsTheDecisionsOfTheCount()
    {
        var random = new Random(7);
        Expression Leaf(int index) => random.Next(8) switch
        {
            0 => K(index),
            1 => Expression.Multiply(K(2), P(index)),
            2 => Expression.Divide(P(index), P(index + 1)),
            3 => Expression.Multiply(P(index), Expression.Add(P(index + 1), K(1))),
            4 => Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, P(index)),
            5 => Expression.Multiply(Expression.Multiply(Expression.Multiply(P(index), P(index)), P(index)), Expression.Multiply(P(index), P(index))),
            _ => P(index),
        };
        Expression Tree(int count, ref int next)
        {
            if (count == 1) return Leaf(next++);
            int split = random.Next(1, count);
            Expression left = Tree(split, ref next);
            return Expression.Add(left, Tree(count - split, ref next));
        }

        for (int round = 0; round < 2000; round++)
        {
            int next = 0;
            Expression l = Tree(random.Next(1, 30), ref next), r = Tree(random.Next(1, 12), ref next);
            Assert.AreEqual(Oracle(l, r), ExpressionSimplifier.HasFewCoefficientTerms(l, r, out int visited), $"round {round}");
            Assert.IsTrue(visited <= ExpressionSimplifier.CoefficientWalkNodes);
        }
    }

    /// <summary>
    /// A shared additive DAG (<c>s = s + s</c>, 2^k occurrences of one leaf) and a chain of 200,000 additions, left-associated, on a
    /// 64 KiB stack: the walk reaches them, stops at the cap without recursion, and refuses them.
    /// </summary>
    [TestMethod]
    public void CoefficientWalk_IsBoundedOnDagsAndDeepChains()
    {
        Expression dag = P(0);
        for (int i = 0; i < 40; i++) dag = Expression.Add(dag, dag);
        Expression small = P(1);
        for (int i = 0; i < 3; i++) small = Expression.Add(small, small);

        Expression deep = LeftChain(200_000);
        Expression deepRight = RightChain(200_000);
        (bool Decision, int Visited)[] results = new (bool, int)[4];
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                results[0] = (ExpressionSimplifier.HasFewCoefficientTerms(dag, P(2), out int v0), v0);
                results[1] = (ExpressionSimplifier.HasFewCoefficientTerms(small, P(2), out int v1), v1);
                results[2] = (ExpressionSimplifier.HasFewCoefficientTerms(deep, P(2), out int v2), v2);
                results[3] = (ExpressionSimplifier.HasFewCoefficientTerms(P(2), deepRight, out int v3), v3);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 64 * 1024);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)));
        Assert.IsNull(failure, failure?.ToString());
        Assert.IsFalse(results[0].Decision);
        Assert.IsTrue(results[1].Decision, "8 occurrences of a shared leaf plus one term");
        Assert.IsFalse(results[2].Decision);
        Assert.IsFalse(results[3].Decision);
        foreach ((_, int visited) in results) Assert.IsTrue(visited <= ExpressionSimplifier.CoefficientWalkNodes, visited.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The K canonicalization through the public API: a factoring chain of 16 terms is refused cleanly just below its minimal
    /// structural budget, and the same instance then succeeds with the same result.
    /// </summary>
    [TestMethod]
    public void GrowingCoefficient_IsRefusedCleanlyByTheBudget()
    {
        ParameterExpression u = Expression.Parameter(typeof(double), "u"), v = Expression.Parameter(typeof(double), "v");
        Expression shared = Expression.Add(u, v);
        ParameterExpression[] coefficients = Enumerable.Range(0, 16).Select(P).ToArray();
        Expression chain = Expression.Multiply(coefficients[0], shared);
        for (int i = 1; i < coefficients.Length; i++) chain = Expression.Add(chain, Expression.Multiply(coefficients[i], shared));
        Expression source = Expression.Lambda(chain, [u, v, .. coefficients]);
        Expression expected = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(source);
        long low = 1, high = 1L << 24;
        while (low + 1 < high)
        {
            long middle = (low + high) / 2;
            try
            {
                new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = middle }).Simplify(source);
                high = middle;
            }
            catch (ExpressionResourceLimitException)
            {
                low = middle;
            }
        }

        var refused = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = high - 1 });
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => refused.Simplify(source));
        var exact = new ExpressionSimplifier(ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = high });
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, exact.Simplify(source)));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, exact.Simplify(source)));
    }

    // ---------------------------------------------------------------- P2.3: partial cancellations

    /// <summary>
    /// Partial cancellations of a factored product of a mixed sum <c>t = 2*(x - y)</c>, with a shared reference and with
    /// structural copies, free and bound, in several associations: <c>q + t - t - t</c> gives what <c>q - t</c> gives,
    /// <c>q + t + t - t</c> what <c>q + t</c> gives, and <c>q + t - t + t - t</c> gives <c>q</c>; every result is a fixed point with the
    /// source's values.
    /// </summary>
    [TestMethod]
    public void PartialCancellations_GiveTheRemainingOccurrence()
    {
        foreach (bool copies in new[] { false, true })
        {
            Expression shared = Expression.Multiply(K(2), Expression.Subtract(X, Y));
            Func<Expression> t = copies ? () => Expression.Multiply(K(2), Expression.Subtract(X, Y)) : () => shared;
            Expression q = Expression.Divide(A, Q);
            AssertOneStructure(
                Expression.Subtract(q, t()),
                Expression.Subtract(Expression.Subtract(Expression.Add(q, t()), t()), t()),
                Expression.Add(q, Expression.Subtract(Expression.Subtract(t(), t()), t())));
            AssertOneStructure(
                Expression.Add(q, t()),
                Expression.Subtract(Expression.Add(Expression.Add(q, t()), t()), t()),
                Expression.Add(q, Expression.Subtract(Expression.Add(t(), t()), t())));
            AssertOneStructure(
                q,
                Expression.Subtract(Expression.Add(Expression.Subtract(Expression.Add(q, t()), t()), t()), t()),
                Expression.Add(q, Expression.Subtract(Expression.Add(Expression.Subtract(t(), t()), t()), t())));
            AssertOneStructure(
                Expression.Subtract(q, t()),
                Expression.Add(q, Expression.Subtract(Expression.Subtract(t(), t()), t())));
        }
    }

    /// <summary>
    /// The limit of F2 between levels (§26.13), fixed by F3 (§27): a subtracted group that a level orients and that a later level
    /// meets again added gave two products of opposite sum factors, <c>2 * (x - y)</c> and <c>4 * (y - x)</c>, which no factoring
    /// related. F3 merges their coefficients, so the three sources give the structure of <c>q - t</c>, a fixed point with the
    /// source's values; with F3 switched off they keep the two terms of #728.
    /// </summary>
    [TestMethod]
    public void OrientedGroupMetAgainLater_IsMerged()
    {
        Expression t = Expression.Multiply(K(2), Expression.Subtract(X, Y));
        Expression q = Expression.Divide(A, Q);
        Expression[] sources =
        [
            Expression.Add(Expression.Subtract(Expression.Subtract(q, t), t), t),
            Expression.Add(Expression.Subtract(q, Expression.Add(t, t)), t),
            Expression.Subtract(Expression.Add(q, t), Expression.Add(t, t)),
        ];
        Expression expected = S(Expression.Subtract(q, t));
        Assert.AreEqual("(a / q) + (2 * ((0 - x) + y))", Text(expected));
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, once), Text(source) + " gave " + Text(once));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)));
            AssertSameValues(source, once);

            ExpressionSimplifier.OppositeFactorRecognitionDisabled = true;
            try
            {
                Assert.AreEqual("(a / q) + ((2 * ((0 - y) + x)) + (4 * ((0 - x) + y)))", Text(S(source)), "F3 off: the result of #728");
            }
            finally
            {
                ExpressionSimplifier.OppositeFactorRecognitionDisabled = false;
            }
        }
    }

    // ---------------------------------------------------------------- P3: the four free-parameter cycles

    /// <summary>
    /// The four free cycles the K/N/F corrections expose (gen#1807, gen#2243, gen#3089, gen#3771 of the S5 convergence corpus):
    /// with free parameters the result alternates between two forms that only swap two subtracted free parameters of one type
    /// (their keys tie in the canonical order, limitation L-3); with the parameters bound by a lambda the first call is a fixed
    /// point. A regression observable on these inputs (master hid the tie in a negated sum or a factored product), whose
    /// mechanism is the pre-existing L-3 one; the canonical order of free parameters is not changed here.
    /// </summary>
    /// <remarks>
    /// Mission FLATTEN-MULT (§36) lifted L-3: <c>AdditionWithNegate</c> keeps the source position of the negated term, so the first
    /// result is a fixed point, free as well as bound. The historical cycle is kept under
    /// <see cref="ExpressionSimplifier.LeadingSubtrahendOrderDisabled"/>.
    /// </remarks>
    [TestMethod]
    [DataRow("gen#1807")]
    [DataRow("gen#2243")]
    [DataRow("gen#3089")]
    [DataRow("gen#3771")]
    public void FreeParameterCycles_AreStableWhenBound(string label)
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        Expression source = CycleSource(label);
        ExpressionSimplifier.LeadingSubtrahendOrderDisabled = true;
        try
        {
            Expression historicalOnce = S(source);
            Expression historicalTwice = S(historicalOnce);
            Assert.IsFalse(ExpressionComparer.StructuralEqualsRaw(historicalOnce, historicalTwice), $"{label}: historical free cycle expected: {Text(historicalOnce)}");
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(historicalOnce, S(historicalTwice)), $"{label}: not of period 2");
            Assert.AreEqual(Text(historicalOnce).Length, Text(historicalTwice).Length, "the two forms only swap tied parameters");
        }
        finally
        {
            ExpressionSimplifier.LeadingSubtrahendOrderDisabled = false;
        }

        Expression once = S(source);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"{label}: not a fixed point: {Text(once)}");

        LambdaExpression bound = Expression.Lambda(source, X, Y, Z);
        Expression boundOnce = S(bound);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(boundOnce, S(boundOnce)), $"{label} bound: {Text(boundOnce)}");
    }

    /// <summary>The sources of the four free cycles, rebuilt from the S5 records.</summary>
    /// <param name="label">The record label.</param>
    /// <returns>The source over <c>x</c>, <c>y</c>, <c>z</c>.</returns>
    private static Expression CycleSource(string label)
    {
        static Expression Add(Expression l, Expression r) => Expression.Add(l, r);
        static Expression Sub(Expression l, Expression r) => Expression.Subtract(l, r);
        static Expression Mul(Expression l, Expression r) => Expression.Multiply(l, r);
        static Expression Div(Expression l, Expression r) => Expression.Divide(l, r);
        static Expression Pow(Expression l, Expression r) => Expression.Power(l, r);
        static Expression Neg(Expression e) => Expression.Negate(e);
        static Expression Call(string name, Expression argument) => Expression.Call(typeof(double).GetMethod(name, [typeof(double)])!, argument);
        return label switch
        {
            // (-2 - ((-(y * (z - y))) ** (((-2 - y) - x) - z))) + ((((Sqrt(1E+300) - (-x)) - ((y * y) + ((1 - y) * y))) - (x * x)) + y)
            "gen#1807" => Add(
                Sub(K(-2), Pow(Neg(Mul(Y, Sub(Z, Y))), Sub(Sub(Sub(K(-2), Y), X), Z))),
                Add(Sub(Sub(Sub(Call(nameof(double.Sqrt), K(1e300)), Neg(X)), Add(Mul(Y, Y), Mul(Sub(K(1), Y), Y))), Mul(X, X)), Y)),

            // Log((((x ** -2) ** z) * (x / (-z))) + ((z - (1 - (y - x))) * (x / (-z))))
            "gen#2243" => Call(nameof(double.Log), Add(
                Mul(Pow(Pow(X, K(-2)), Z), Div(X, Neg(Z))),
                Mul(Sub(Z, Sub(K(1), Sub(Y, X))), Div(X, Neg(Z))))),

            // (y * (0 - 1)) - (x - (z / x))
            "gen#3089" => Sub(Mul(Y, Sub(K(0), K(1))), Sub(X, Div(Z, X))),

            // (((((x ** 2) * (x ** 3)) * ((x * x) - (x * x))) + ((1 - x) / (1 / x))) / (z - ((y ** -1) - ((z * (z - -1)) - (10 / z)))))
            //   * ((-(x / y)) - ((-(x ** 3)) - ((-(y / x)) - ((10 * x) * ((y * 0.5) - (10 * 0.5))))))
            "gen#3771" => Mul(
                Div(
                    Add(Mul(Mul(Pow(X, K(2)), Pow(X, K(3))), Sub(Mul(X, X), Mul(X, X))), Div(Sub(K(1), X), Div(K(1), X))),
                    Sub(Z, Sub(Pow(Y, K(-1)), Sub(Mul(Z, Sub(Z, K(-1))), Div(K(10), Z))))),
                Sub(Neg(Div(X, Y)), Sub(Neg(Pow(X, K(3))), Sub(Neg(Div(Y, X)), Mul(Mul(K(10), X), Sub(Mul(Y, K(0.5)), Mul(K(10), K(0.5)))))))),
            _ => throw new ArgumentOutOfRangeException(nameof(label)),
        };
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>
    /// Asserts that every source gives, in one call, the structure of the first one, a fixed point computing the source's values,
    /// free and bound.
    /// </summary>
    /// <param name="sources">The sources over <see cref="Parameters"/>.</param>
    private static void AssertOneStructure(params Expression[] sources)
    {
        foreach (bool bound in new[] { false, true })
        {
            Expression? first = null;
            foreach (Expression body in sources)
            {
                Expression source = bound ? Expression.Lambda(body, Parameters) : body;
                Expression once = S(source);
                Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"Not a fixed point: {Text(source)} -> {Text(once)}");
                AssertSameValues(body, bound ? ((LambdaExpression)once).Body : once);
                if (first is null) first = once;
                else Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(first, once), $"{Text(sources[0])} -> {Text(first)}, but {Text(source)} -> {Text(once)}");
            }
        }
    }

    /// <summary>Asserts that two bodies over <see cref="Parameters"/> compute the same values, or values within the S3 latitude.</summary>
    /// <param name="source">The source body.</param>
    /// <param name="result">The simplified body.</param>
    private static void AssertSameValues(Expression source, Expression result)
    {
        Delegate before = Expression.Lambda(source, Parameters).Compile();
        Delegate after = Expression.Lambda(result, Parameters).Compile();
        double[][] samples = [[0.5, 1.5, 2.5, -1.25, 4, 3], [3, -2, 0.75, 2, -0.5, -1]];
        foreach (double[] sample in samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double p = (double)before.DynamicInvoke(arguments)!, r = (double)after.DynamicInvoke(arguments)!;
            Assert.AreNotEqual(ExpressionSimplifierSignEquivarianceTests.ValueAgreement.Different, ExpressionSimplifierSignEquivarianceTests.CompareValues(p, r, 1e-9), $"{Text(source)} -> {Text(result)}: {p} against {r}");
        }
    }
}
