using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT-GLOBAL (<c>docs/expressions/SimplifierFlatten.md</c> §37): the global normalization of the multiplicative
/// chains. The occurrences of a parameter are merged whatever the association, the distance and the side of the quotient; integer
/// powers of products, quotients, powers and negations are distributed; direct and inverted occurrences cancel; the chain is rebuilt
/// once as a product of powers or a quotient of such products. Every check goes through the public simplification and compares trees
/// with strict structural identity; the values are compared with the source on sample points within the S3 latitude.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierGlobalMultiplicativeTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression C = Expression.Parameter(typeof(double), "c");
    private static readonly ParameterExpression D = Expression.Parameter(typeof(double), "d");
    private static readonly ParameterExpression E = Expression.Parameter(typeof(double), "e");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression[] Parameters = [A, B, C, D, E, X, Y];

    /// <summary>The sample points, one value per parameter of <see cref="Parameters"/>: no zero, both signs, moderate magnitudes.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, 1.5, -2.25, 3.75, 1.25, -0.5, 2.5],
        [-5.5, -7.0, 11.0, 0.125, 3.0, 1.75, -1.5],
        [3.0, 2.5, 4.5, -1.75, -2.0, 6.0, 0.5],
    ];

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Simplifies with the global multiplicative normalization switched off (the engine of #739).</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression Historical(Expression expression)
    {
        ExpressionSimplifier.MultiplicativeFlattenDisabled = true;
        try
        {
            return S(expression);
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeFlattenDisabled = false;
        }
    }

    /// <summary>Simplifies with the cancellation of direct and inverted occurrences switched off.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression WithoutCancellation(Expression expression)
    {
        ExpressionSimplifier.MultiplicativeCancellationDisabled = true;
        try
        {
            return S(expression);
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeCancellationDisabled = false;
        }
    }

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>A product.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    private static Expression Mul(Expression left, Expression right) => Expression.Multiply(left, right);

    /// <summary>A quotient.</summary>
    /// <param name="left">The dividend.</param>
    /// <param name="right">The divisor.</param>
    /// <returns>The quotient.</returns>
    private static Expression Div(Expression left, Expression right) => Expression.Divide(left, right);

    /// <summary>A power.</summary>
    /// <param name="left">The base.</param>
    /// <param name="right">The exponent.</param>
    /// <returns>The power.</returns>
    private static Expression Pow(Expression left, double right) => Expression.Power(left, K(right));

    /// <summary>A negation.</summary>
    /// <param name="operand">The operand.</param>
    /// <returns>The negation.</returns>
    private static Expression Neg(Expression operand) => Expression.Negate(operand);

    /// <summary>A sum.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    private static Expression Add(Expression left, Expression right) => Expression.Add(left, right);

    /// <summary>Strict structural identity: <see cref="ExpressionComparer.StructuralEqualsRaw"/> and the same formatted text.</summary>
    /// <param name="x">The first tree.</param>
    /// <param name="y">The second tree.</param>
    /// <returns><see langword="true"/> when both are the same structure.</returns>
    private static bool StrictlyEqual(Expression x, Expression y) => ExpressionComparer.StructuralEqualsRaw(x, y) && Text(x) == Text(y);

    /// <summary>The body of a bound result, or the result itself.</summary>
    /// <param name="expression">The result.</param>
    /// <returns>The body.</returns>
    private static Expression Body(Expression expression) => expression is LambdaExpression lambda ? lambda.Body : expression;

    /// <summary>Asserts that a result computes the values of its source on every sample, within the S3 latitude of a reassociation.</summary>
    /// <param name="source">The source tree, over <see cref="Parameters"/>.</param>
    /// <param name="result">The simplified tree (bound or free).</param>
    private static void AssertSameValues(Expression source, Expression result)
    {
        Delegate expected = Expression.Lambda(source, Parameters).Compile();
        Delegate actual = Expression.Lambda(Body(result), Parameters).Compile();
        foreach (double[] sample in Samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double e = (double)expected.DynamicInvoke(arguments)!;
            double a = (double)actual.DynamicInvoke(arguments)!;
            bool same = BitConverter.DoubleToInt64Bits(e) == BitConverter.DoubleToInt64Bits(a) || double.IsNaN(e) && double.IsNaN(a)
                || double.IsFinite(e) && double.IsFinite(a) && Math.Abs(e - a) <= 1e-9 * Math.Max(Math.Abs(e), Math.Abs(a));
            Assert.IsTrue(same, Text(result) + " at " + string.Join(", ", sample) + ": " + e + " against " + a);
        }
    }

    /// <summary>
    /// Asserts that one call gives <paramref name="expected"/>, a fixed point computing the values of the source, and that the bound
    /// form is a fixed point computing them too.
    /// </summary>
    /// <param name="source">The source, over <see cref="Parameters"/>.</param>
    /// <param name="expected">The text of the first free result.</param>
    private static void AssertNormalized(Expression source, string expected)
    {
        Expression free = S(source);
        Assert.AreEqual(expected, Text(free), Text(source));
        Assert.IsTrue(StrictlyEqual(free, S(free)), "free form not a fixed point: " + Text(free));
        AssertSameValues(source, free);

        Expression bound = S(Expression.Lambda(source, Parameters));
        Assert.IsTrue(StrictlyEqual(bound, S(bound)), "bound form not a fixed point: " + Text(bound));
        AssertSameValues(source, bound);
    }

    // ---------------------------------------------------------------- 2.1 to 2.5: the founding examples

    /// <summary>
    /// §2.1 of the brief: the four forms of <c>a² b² c²</c> share one normal form, whatever the association; on the engine of #739
    /// they gave three different results.
    /// </summary>
    [TestMethod]
    public void FoundingExample_FourFormsShareOneNormalForm()
    {
        Expression[] sources =
        [
            Mul(Mul(Mul(A, B), C), Mul(A, Mul(B, C))),
            Mul(A, Mul(B, Mul(C, Mul(A, Mul(B, C))))),
            Pow(Mul(Mul(A, B), C), 2),
            Mul(Mul(Pow(A, 2), Pow(B, 2)), Pow(C, 2)),
        ];
        foreach (Expression source in sources) AssertNormalized(source, "(a ** 2) * ((b ** 2) * (c ** 2))");

        Assert.AreEqual("(a * (b * c)) ** 2", Text(Historical(sources[0])));
        Assert.AreEqual("a * (b * (c * (a * (b * c))))", Text(Historical(sources[1])));
    }

    /// <summary>§2.2 to §2.5: distant factors, factors inside powers, direct and inverted factors, and the three mechanisms together.</summary>
    [TestMethod]
    public void FoundingExamples_DistantPowerAndInvertedFactors()
    {
        AssertNormalized(Mul(Mul(Mul(A, B), C), Mul(Mul(D, A), E)), "b * (c * (d * (e * (a ** 2))))");
        AssertNormalized(Mul(Pow(Mul(A, B), 2), Pow(Mul(A, C), 3)), "(b ** 2) * ((c ** 3) * (a ** 5))");
        AssertNormalized(Div(Mul(Mul(A, B), Div(C, D)), Mul(E, Div(A, B))), "(c * (b ** 2)) / (d * e)");
        AssertNormalized(Div(Mul(Pow(Mul(A, B), 3), Pow(Mul(A, C), 2)), Pow(B, 2)), "b * ((c ** 2) * (a ** 5))");
    }

    // ---------------------------------------------------------------- 16.1: independence of the association

    /// <summary>
    /// The same sequence of factors (repeated parameters, powers, quotients) under every association of a left comb, a right comb,
    /// a balanced tree and seeded random trees, free and bound: one normal form per binding.
    /// </summary>
    [TestMethod]
    public void Associations_ConvergeToOneForm()
    {
        (Expression Factor, bool Inverted)[] sequence =
        [
            (A, false), (B, false), (Pow(A, 2), false), (C, true), (B, false), (Pow(C, 3), false), (A, true), (D, false),
        ];

        var trees = new List<Expression> { LeftComb(sequence), RightComb(sequence), Balanced(sequence, 0, sequence.Length) };
        for (int seed = 1; seed <= 12; seed++) trees.Add(RandomTree(sequence, new Random(seed)));

        Expression reference = S(trees[0]);
        Expression boundReference = S(Expression.Lambda(trees[0], Parameters));
        foreach (Expression tree in trees)
        {
            Expression free = S(tree);
            Assert.IsTrue(StrictlyEqual(reference, free), Text(tree) + " gave " + Text(free) + " instead of " + Text(reference));
            Assert.IsTrue(StrictlyEqual(free, S(free)));
            AssertSameValues(tree, free);
            Expression bound = S(Expression.Lambda(tree, Parameters));
            Assert.IsTrue(StrictlyEqual(boundReference, bound), "bound: " + Text(bound) + " instead of " + Text(boundReference));
        }

        Assert.AreEqual("d * ((a ** 2) * ((b ** 2) * (c ** 2)))", Text(reference));
    }

    /// <summary>Builds the factor of an oriented entry as a product operand (an inverted factor as its reciprocal).</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The operand.</returns>
    private static Expression Operand((Expression Factor, bool Inverted) entry) => entry.Inverted ? Div(K(1), entry.Factor) : entry.Factor;

    /// <summary>The left comb of a sequence, each inverted factor divided instead of multiplied.</summary>
    /// <param name="sequence">The sequence.</param>
    /// <returns>The tree.</returns>
    private static Expression LeftComb((Expression Factor, bool Inverted)[] sequence)
    {
        Expression tree = Operand(sequence[0]);
        for (int i = 1; i < sequence.Length; i++) tree = sequence[i].Inverted ? Div(tree, sequence[i].Factor) : Mul(tree, sequence[i].Factor);
        return tree;
    }

    /// <summary>The right comb of a sequence.</summary>
    /// <param name="sequence">The sequence.</param>
    /// <returns>The tree.</returns>
    private static Expression RightComb((Expression Factor, bool Inverted)[] sequence)
    {
        Expression tree = Operand(sequence[^1]);
        for (int i = sequence.Length - 2; i >= 0; i--) tree = Mul(Operand(sequence[i]), tree);
        return tree;
    }

    /// <summary>The balanced tree of a range of a sequence.</summary>
    /// <param name="sequence">The sequence.</param>
    /// <param name="start">The first index.</param>
    /// <param name="end">The index after the last.</param>
    /// <returns>The tree.</returns>
    private static Expression Balanced((Expression Factor, bool Inverted)[] sequence, int start, int end)
    {
        if (end - start == 1) return Operand(sequence[start]);
        int middle = (start + end) / 2;
        return Mul(Balanced(sequence, start, middle), Balanced(sequence, middle, end));
    }

    /// <summary>A random association of a sequence, its inverted factors placed in random divisors.</summary>
    /// <param name="sequence">The sequence.</param>
    /// <param name="random">The seeded generator.</param>
    /// <returns>The tree.</returns>
    private static Expression RandomTree((Expression Factor, bool Inverted)[] sequence, Random random)
    {
        var nodes = sequence.Select(Operand).ToList();
        while (nodes.Count > 1)
        {
            int index = random.Next(nodes.Count - 1);
            nodes[index] = Mul(nodes[index], nodes[index + 1]);
            nodes.RemoveAt(index + 1);
        }

        return nodes[0];
    }

    /// <summary>The permutations of a factor set keep one value; the forms differ only by the order of the tied free parameters.</summary>
    [TestMethod]
    public void Permutations_KeepTheMergedExponents()
    {
        Expression[] factors = [A, B, A, Pow(B, 2), C];
        foreach (int[] order in new[] { new[] { 0, 1, 2, 3, 4 }, [4, 3, 2, 1, 0], [2, 0, 4, 1, 3], [1, 3, 0, 4, 2] })
        {
            Expression tree = order.Select(index => factors[index]).Aggregate(Mul);
            Expression once = S(tree);
            Assert.IsTrue(StrictlyEqual(once, S(once)));
            AssertSameValues(tree, once);
            StringAssert.Contains(Text(once), "a ** 2");
            StringAssert.Contains(Text(once), "b ** 3");
        }
    }

    // ---------------------------------------------------------------- 16.2: distant factors

    /// <summary>
    /// Two occurrences of one parameter separated by n other factors, at the ends of a comb, in two subtrees, under divisions, inside
    /// powers of products and of quotients, for growing n: always merged in one call.
    /// </summary>
    [TestMethod]
    public void DistantFactors_AreMergedAtEverySize()
    {
        foreach (int n in new[] { 1, 2, 8, 31, 32, 33, 64, 128 })
        {
            Expression middle = Enumerable.Range(0, n).Select(i => (Expression)Expression.Parameter(typeof(double), "m" + i)).Aggregate(Mul);
            Expression[] shapes =
            [
                Mul(Mul(X, middle), X),
                Mul(X, Mul(middle, X)),
                Div(Mul(X, middle), Div(K(1), X)),
                Mul(Pow(Mul(X, middle), 2), X),
                Mul(Pow(Div(X, middle), 2), Pow(X, 3)),
            ];
            int[] expected = [2, 2, 2, 3, 5];
            for (int i = 0; i < shapes.Length; i++)
            {
                Expression once = S(shapes[i]);
                Assert.IsTrue(StrictlyEqual(once, S(once)), n + ": not a fixed point");
                Assert.AreEqual(expected[i], ExponentOf(once, X), n + ": " + Text(shapes[i]).Length + " source characters");
            }
        }
    }

    /// <summary>The exponent of <paramref name="parameter"/> in a normal form (walked, since the formatter truncates deep trees).</summary>
    /// <param name="expression">A product of powers, or a quotient of such products.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The net exponent, numerator minus denominator.</returns>
    private static long ExponentOf(Expression expression, ParameterExpression parameter)
    {
        long total = 0;
        var work = new Stack<(Expression Node, int Sign)>();
        work.Push((expression, 1));
        while (work.Count > 0)
        {
            (Expression node, int sign) = work.Pop();
            switch (node)
            {
                case BinaryExpression { NodeType: ExpressionType.Multiply } product:
                    work.Push((product.Left, sign));
                    work.Push((product.Right, sign));
                    break;
                case BinaryExpression { NodeType: ExpressionType.Divide } quotient:
                    work.Push((quotient.Left, sign));
                    work.Push((quotient.Right, -sign));
                    break;
                case BinaryExpression { NodeType: ExpressionType.Power, Left: ParameterExpression p, Right: ConstantExpression { Value: double k } } when ReferenceEquals(p, parameter):
                    total += sign * (long)k;
                    break;
                case UnaryExpression { NodeType: ExpressionType.Negate } negation:
                    work.Push((negation.Operand, sign));
                    break;
                case ParameterExpression p when ReferenceEquals(p, parameter):
                    total += sign;
                    break;
            }
        }

        return total;
    }

    // ---------------------------------------------------------------- 16.3: distribution of the powers

    /// <summary>The distributions of the brief, at the root and inside chains, each a fixed point.</summary>
    [TestMethod]
    public void Powers_AreDistributed()
    {
        AssertNormalized(Pow(Mul(A, B), 2), "(a ** 2) * (b ** 2)");
        AssertNormalized(Pow(Mul(A, B), 3), "(a ** 3) * (b ** 3)");
        AssertNormalized(Pow(Mul(Mul(A, B), Mul(C, D)), 4), "(a ** 4) * ((b ** 4) * ((c ** 4) * (d ** 4)))");
        AssertNormalized(Pow(Div(A, B), 2), "(a ** 2) / (b ** 2)");
        AssertNormalized(Pow(Div(A, Div(B, C)), 2), "((a ** 2) * (c ** 2)) / (b ** 2)");
        AssertNormalized(Pow(Pow(Mul(A, B), 2), 3), "(a ** 6) * (b ** 6)");
        AssertNormalized(Pow(Pow(Div(A, B), 2), 3), "(a ** 6) / (b ** 6)");
        AssertNormalized(Pow(Mul(Pow(A, 2), Pow(B, 3)), 4), "(a ** 8) * (b ** 12)");
        AssertNormalized(Div(Pow(Mul(A, B), 2), A), "a * (b ** 2)");
        AssertNormalized(Mul(Pow(Div(A, B), 3), Pow(B, 2)), "(a ** 3) / b");
        AssertNormalized(Div(K(1), Pow(Mul(A, B), 2)), "1 / ((a ** 2) * (b ** 2))");
        AssertNormalized(Div(Pow(Mul(A, B), 2), Pow(Mul(A, C), 3)), "(b ** 2) / (a * (c ** 3))");

        // A power at the root is distributed without any enclosing product, and no rule rebuilds the power of the product.
        Expression distributed = S(Pow(Mul(A, B), 2));
        Assert.IsTrue(StrictlyEqual(distributed, S(distributed)));
        Assert.AreEqual("(a * b) ** 2", Text(Historical(Pow(Mul(A, B), 2))));
    }

    /// <summary>The powers of negations: an even exponent drops the sign, an odd one keeps it outside.</summary>
    [TestMethod]
    public void Powers_OfNegations_FollowTheParity()
    {
        AssertNormalized(Pow(Neg(A), 2), "a ** 2");
        AssertNormalized(Pow(Neg(A), 3), "-(a ** 3)");
        AssertNormalized(Mul(Neg(A), Neg(A)), "a ** 2");
        AssertNormalized(Mul(Neg(Mul(A, B)), A), "-(b * (a ** 2))");
        AssertNormalized(Pow(Mul(K(-2), X), 2), "4 * (x ** 2)");
        AssertNormalized(Pow(Mul(K(-2), X), 3), "-8 * (x ** 3)");
    }

    /// <summary>The coefficients: folded on each side, never moved across the quotient bar, kept outside a quotient of factors.</summary>
    [TestMethod]
    public void Coefficients_StayOnTheirSide()
    {
        AssertNormalized(Pow(Mul(K(2), X), 2), "4 * (x ** 2)");
        AssertNormalized(Div(Pow(Mul(K(2), X), 2), X), "4 * x");
        AssertNormalized(Mul(Pow(Mul(K(2), X), 2), Pow(Mul(K(3), X), 3)), "108 * (x ** 5)");
        AssertNormalized(Pow(Div(Mul(K(2), X), Mul(K(3), Y)), 2), "4 * ((x ** 2) / (9 * (y ** 2)))");

        // No global work (no repetition, no power to distribute): the historical treatment, x / 3 never becomes 0.333... * x.
        Assert.AreEqual("x / 3", Text(S(Div(X, K(3)))));
        Assert.AreEqual("(6 * x) / 3", Text(S(Div(Mul(K(6), X), K(3)))));
        Assert.AreEqual("x / 6", Text(S(Div(Div(X, K(2)), K(3)))));
        // D3 (review of #740): a product of a quotient is one quotient, whatever the association.
    }

    // ---------------------------------------------------------------- G: cancellations

    /// <summary>
    /// Direct and inverted occurrences cancel (§37.9), the decision of the owner kept behind
    /// <see cref="ExpressionSimplifier.MultiplicativeCancellationDisabled"/>, which keeps them apart but still merges each side.
    /// </summary>
    [TestMethod]
    public void Cancellations_AndTheirSwitch()
    {
        AssertNormalized(Div(Mul(A, B), Mul(C, A)), "b / c");
        AssertNormalized(Mul(Div(A, B), Div(B, C)), "a / c");
        AssertNormalized(Div(Pow(A, 3), Pow(A, 2)), "a");
        AssertNormalized(Div(Pow(A, 2), Pow(A, 3)), "1 / a");
        Assert.AreEqual("1", Text(S(Div(A, A))));
        Assert.AreEqual("1", Text(S(Div(Mul(A, B), Mul(A, B)))));
        Assert.AreEqual("a / a", Text(Historical(Div(A, A))));

        Assert.AreEqual("(a * b) / (a * c)", Text(WithoutCancellation(Div(Mul(A, B), Mul(C, A)))));
        Assert.AreEqual("(a ** 3) / (a ** 2)", Text(WithoutCancellation(Div(Mul(A, Pow(A, 2)), Pow(A, 2)))));
        Assert.AreEqual("a / a", Text(WithoutCancellation(Div(A, A))));
        Expression kept = WithoutCancellation(Div(Mul(A, B), Mul(C, A)));
        ExpressionSimplifier.MultiplicativeCancellationDisabled = true;
        try
        {
            Assert.IsTrue(StrictlyEqual(kept, S(kept)), "not a fixed point without cancellation");
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeCancellationDisabled = false;
        }
    }

    // ---------------------------------------------------------------- I: global factoring of powers

    /// <summary>
    /// I2 and I3 (§37.10): an integer power of a parameter is a multiplicity of its base for the factoring, whether the sum is factored
    /// as a whole chain or by the binary rule of a level (gen#3062: the factored coefficient <c>x ** 2 - x</c> of
    /// <c>2 * x ** 2 - 2 * x</c> took a second call), each in one call; <see cref="ExpressionSimplifier.PowerFactoringDisabled"/> gives
    /// the previous forms.
    /// </summary>
    [TestMethod]
    public void PowerFactoring_IsConsistentLevelByLevelAndGlobally()
    {
        AssertNormalized(Add(Pow(Mul(A, B), 2), Mul(A, C)), "a * (c + (a * (b ** 2)))");
        AssertNormalized(Add(Pow(A, 3), Pow(A, 2)), "(1 + a) * (a ** 2)");
        AssertNormalized(Add(Mul(Pow(A, 4), B), Mul(Pow(A, 2), C)), "(c + (b * (a ** 2))) * (a ** 2)");
        AssertNormalized(Expression.Subtract(Mul(Div(X, Div(K(1), X)), K(2)), Mul(X, K(2))), "2 * (x * (-1 + x))");
        // Review R7 of #745: the residue -2 + 2*x gives up its divisor 2, the form of the previous line.
        AssertNormalized(Expression.Subtract(Mul(K(2), Pow(X, 2)), Mul(K(2), X)), "2 * (x * (-1 + x))");

        ExpressionSimplifier.PowerFactoringDisabled = true;
        try
        {
            Assert.AreEqual("(a ** 2) + (a ** 3)", Text(S(Add(Pow(A, 3), Pow(A, 2)))));
        }
        finally
        {
            ExpressionSimplifier.PowerFactoringDisabled = false;
        }

        // The form before review R7, with the common divisor switched off.
        ExpressionSimplifier.CoefficientGcdDisabled = true;
        try
        {
            Assert.AreEqual("x * (-2 + (2 * x))", Text(S(Expression.Subtract(Mul(K(2), Pow(X, 2)), Mul(K(2), X)))));
        }
        finally
        {
            ExpressionSimplifier.CoefficientGcdDisabled = false;
        }
    }

    // ---------------------------------------------------------------- 16.4: adversarial numeric cases

    /// <summary>
    /// The numeric domain of the distributions (§37.6): a fractional, symbolic or non-integer exponent is never distributed or merged
    /// (<c>((-2) * (-8)) ** 0.5</c> stays <c>4</c>, never <c>NaN</c>), a zero exponent drops the factor (<c>x ** 0 = 1</c>), a negative
    /// one inverts it, an exponent beyond <c>2 ** 53</c> keeps the historical treatment (<c>y * (y ** 1E+300)</c> of §36.4 keeps its
    /// two factors), and a large exact exponent costs as little as a small one.
    /// </summary>
    [TestMethod]
    public void Exponents_StayInTheirDomain()
    {
        Assert.AreEqual("4", Text(S(Pow(Mul(K(-2), K(-8)), 0.5))));
        ParameterExpression m = Expression.Parameter(typeof(double), "m"), n = Expression.Parameter(typeof(double), "n");
        Assert.AreEqual("(a * b) ** 0.5", Text(S(Pow(Mul(A, B), 0.5))));
        Assert.AreEqual("(a * b) ** m", Text(S(Expression.Power(Mul(A, B), m))));
        Assert.AreEqual("(a ** m) ** n", Text(S(Expression.Power(Expression.Power(A, m), n))));
        Assert.AreEqual("1", Text(S(Pow(Mul(A, B), 0))));
        Assert.AreEqual("1 / ((a ** 2) * (b ** 2))", Text(S(Pow(Mul(A, B), -2))));
        Assert.AreEqual(Text(Historical(Mul(Y, Pow(Y, 1E+300)))), Text(S(Mul(Y, Pow(Y, 1E+300)))));

        // A fractional power inside a chain is a leaf of no shape of the normal form: the chain keeps the levels (never b ** 0).
        Assert.IsTrue(StrictlyEqual(Historical(Mul(Mul(A, A), Pow(B, 0.5))), S(Mul(Mul(A, A), Pow(B, 0.5)))));
        Assert.IsTrue(StrictlyEqual(Historical(Mul(Mul(A, A), Pow(Mul(A, B), 0.5))), S(Mul(Mul(A, A), Pow(Mul(A, B), 0.5)))));

        // Two exponents of 2 ** 53 - 1 would merge into 2 ** 54 - 2, which a double does not hold: the chain keeps the levels.
        Expression wide = Mul(Pow(Y, 9007199254740991), Mul(X, Pow(Y, 9007199254740991)));
        Expression wideOnce = S(wide);

        // 2 ** 53 - 1 + 1 is exact: merged; the source and the result agree at y = -1 (an even exponent).
        Expression exact = Mul(Y, Pow(Y, 9007199254740991));
        Assert.AreEqual("y ** 9007199254740992", Text(S(exact)));

        // The exponent is propagated, never expanded: a million costs the same visits as two.
        long small = Visits(Pow(Mul(A, B), 2)), large = Visits(Pow(Mul(A, B), 1_000_000));
        Assert.AreEqual("(a ** 1000000) * (b ** 1000000)", Text(S(Pow(Mul(A, B), 1_000_000))));
        Assert.IsTrue(large <= small + 2, $"exponent 2: {small} visits, 1000000: {large}");
    }

    /// <summary>
    /// A zero, an infinite or a <c>NaN</c> constant keeps the historical treatment (the identities and the <c>NaN</c> policy of the
    /// levels decide), even at the boundary: it is never taken for an atomic factor (<c>x / (x / 0)</c> stays, never <c>0</c>).
    /// </summary>
    [TestMethod]
    public void NonFiniteAndZeroConstants_KeepTheHistoricalTreatment()
    {
        Expression[] sources =
        [
            Mul(Mul(A, K(0)), A),
            Mul(Mul(A, K(double.PositiveInfinity)), A),
            Mul(Mul(A, K(double.NaN)), A),
            Div(X, Div(X, K(0))),
            Div(Mul(X, Div(Y, K(0))), X),
        ];
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            Assert.IsTrue(StrictlyEqual(once, S(once)), Text(source) + ": " + Text(once) + " is not a fixed point");
        }

        Assert.IsTrue(StrictlyEqual(S(Mul(Div(A, B), C)), S(Div(Mul(A, C), B))), "D3: (a / b) * c and (a * c) / b have one form");
        Assert.AreEqual("(a * c) / b", Text(S(Mul(Div(A, B), C))));
    }

    /// <summary>
    /// B4: an inert factor of another shape (a call, a sum, a conversion) is an atomic factor of the boundary finishing: it never keeps
    /// the parameters around it from being merged, and it is itself never merged nor compared; two atomic factors that may be equal
    /// (equal canonical keys) keep the levels' result.
    /// </summary>
    [TestMethod]
    public void AtomicFactors_DoNotBlockTheMerges()
    {
        Expression sin = Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, B);
        AssertNormalized(Mul(Mul(A, sin), A), "(a ** 2) * Math.Sin(b)");
        AssertNormalized(Mul(Mul(A, Add(B, C)), A), "(b + c) * (a ** 2)");
        Expression quotient = Div(Mul(Mul(A, sin), Add(B, C)), Mul(A, Add(C, K(2))));
        Expression cancelled = S(quotient);
        Assert.AreEqual(0, ExponentOf(cancelled, A), Text(cancelled));
        Assert.IsTrue(StrictlyEqual(cancelled, S(cancelled)), Text(cancelled));
        AssertSameValues(quotient, cancelled);

        // Two atomic factors of one canonical key (two sums of two free parameters) may be equal: the levels' result is kept.
        Expression tied = Div(Mul(Mul(A, sin), Add(B, C)), Mul(A, Add(C, D)));
        Expression kept = S(tied);
        Assert.AreEqual("((b + c) * Math.Sin(b)) / (c + d)", Text(kept));
        Assert.IsTrue(StrictlyEqual(kept, S(kept)), Text(kept));
        AssertSameValues(tied, kept);
        Expression twice = Mul(Mul(Add(B, C), X), Mul(Add(B, C), X));
        Expression once = S(twice);
        Assert.IsTrue(StrictlyEqual(once, S(once)), Text(once));
        AssertSameValues(twice, once);
    }

    // ---------------------------------------------------------------- 16.5: user code and effects

    /// <summary>The number of evaluations of <see cref="Counted"/>.</summary>
    [ThreadStatic]
    private static int t_calls;

    /// <summary>An observable user function.</summary>
    /// <returns>Two.</returns>
    public static double Counted()
    {
        t_calls++;
        return 2;
    }

    /// <summary>
    /// A user call is never a leaf of the normal form: <c>(a * b) ** f()</c>, <c>(f() * a) ** 2</c> and <c>(f() * a) ** 2 * (a * b)</c>
    /// keep the historical treatment, and the result evaluates <c>f</c> as often as the source.
    /// </summary>
    [TestMethod]
    public void UserCalls_AreNeverDistributedOrMerged()
    {
        Expression call = Expression.Call(typeof(ExpressionSimplifierGlobalMultiplicativeTests).GetMethod(nameof(Counted))!);
        Expression[] sources = [Expression.Power(Mul(A, B), call), Pow(Mul(call, A), 2), Mul(Pow(Mul(call, A), 2), Mul(A, B))];
        foreach (Expression source in sources)
        {
            Expression simplified = S(source);
            Assert.IsTrue(StrictlyEqual(Historical(source), simplified), Text(simplified));
            object[] arguments = Samples[0].Cast<object>().ToArray();
            t_calls = 0;
            Expression.Lambda(source, Parameters).Compile().DynamicInvoke(arguments);
            int expected = t_calls;
            t_calls = 0;
            Expression.Lambda(simplified, Parameters).Compile().DynamicInvoke(arguments);
            Assert.AreEqual(expected, t_calls, Text(simplified));
        }
    }

    /// <summary>
    /// R2 of the review of #740: an operation that may run user code (a constant whose conversion is user code, behind an inert carrier)
    /// keeps the historical forms on every path of the normalization: the chains, the products of quotients, the distribution of powers,
    /// the finishing of refused chains, the power and the quotient factoring. The same sources without the carrier are normalized.
    /// </summary>
    [TestMethod]
    public void UserCodeReach_KeepsTheHistoricalFormsOnEveryPath()
    {
        Expression carrier = Expression.Call(typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!,
            Expression.Coalesce(Expression.TypeAs(Expression.Constant(new System.Numerics.BigInteger(5), typeof(object)), typeof(double?)), K(1)));
        Expression[] sources =
        [
            Mul(Mul(A, B), Mul(C, A)),
            Mul(Div(A, B), C),
            Pow(Mul(A, B), 2),
            Div(Expression.Subtract(B, K(0)), B),
            Add(Pow(A, 2), A),
            Add(Div(Mul(A, B), C), Div(Mul(A, D), C)),
        ];
        foreach (Expression source in sources)
        {
            Expression guarded = Add(source, carrier);
            Assert.IsTrue(StrictlyEqual(AllSwitchedOff(guarded), S(guarded)), $"{Text(source)}: {Text(S(guarded))} against {Text(AllSwitchedOff(guarded))}");
            Assert.IsFalse(StrictlyEqual(AllSwitchedOff(source), S(source)), $"{Text(source)} is normalized without user code");
        }

        // Simplifies with the normalization, the power factoring and the quotient factoring switched off.
        static Expression AllSwitchedOff(Expression expression)
        {
            ExpressionSimplifier.MultiplicativeFlattenDisabled = ExpressionSimplifier.PowerFactoringDisabled = ExpressionSimplifier.QuotientFactoringDisabled = true;
            try
            {
                return S(expression);
            }
            finally
            {
                ExpressionSimplifier.MultiplicativeFlattenDisabled = ExpressionSimplifier.PowerFactoringDisabled = ExpressionSimplifier.QuotientFactoringDisabled = false;
            }
        }
    }
    /// <summary>
    /// An atomic factor that the preparation turns into a zero, an infinity or a <c>NaN</c> (<c>x * (0 + 0)</c>, campaign of the review
    /// of #740) is handed to the binary rules in the same call, as the next call did: <c>0</c>, never <c>0 * x</c>.
    /// </summary>
    [TestMethod]
    public void SpecialConstantsOfAtomicFactors_AreFinishedInOneCall()
    {
        Expression zero = Add(K(0), K(0));
        foreach ((Expression source, string expected) in new[]
        {
            (Mul(X, zero), "0"), (Div(zero, X), "0"), (Mul(zero, zero), "0"), (Div(Add(K(1), K(-1)), Div(X, Y)), "0"),
            // The unit DivisionOfDivision leaves at the boundary of a chain a special constant keeps refused: (∞ * x) / 1 is ∞ * x.
            (Div(Div(K(1), K(0)), Div(K(1), X)), "Infinity * x"), (Div(Div(K(-1), K(0)), Div(K(1), X)), "-Infinity * x"),
        })
        {
            Expression once = S(source);
            Assert.AreEqual(expected, Text(once), Text(source));
            Assert.IsTrue(StrictlyEqual(once, S(once)), Text(once));
        }

        Expression infinite = S(Div(K(2), Expression.Subtract(X, X)));
        Assert.IsTrue(StrictlyEqual(infinite, S(infinite)), Text(infinite));
    }
    // ---------------------------------------------------------------- 16.6: structural equality

    /// <summary>
    /// Parameters are grouped by identity: two parameters of one name are two bases, bound parameters merge like free ones, and a
    /// shared node of a DAG counts once per path.
    /// </summary>
    [TestMethod]
    public void Parameters_AreGroupedByIdentity()
    {
        ParameterExpression other = Expression.Parameter(typeof(double), "a");
        Expression twoNames = Mul(Mul(A, other), Mul(A, other));
        Expression once = S(twoNames);
        Assert.AreEqual("(a ** 2) * (a ** 2)", Text(once), "two parameters named a are two bases");
        Assert.AreEqual(2, ExponentOf(once, A));
        Assert.AreEqual(2, ExponentOf(once, other));

        Expression shared = Mul(A, B);
        Expression dag = Mul(Mul(shared, shared), Div(shared, B));
        Assert.AreEqual("(b ** 2) * (a ** 3)", Text(S(dag)));

        var lambda = Expression.Lambda<Func<double, double, double>>(Mul(Mul(A, B), Mul(B, A)), A, B);
        Assert.AreEqual("(a, b) => (a ** 2) * (b ** 2)", Text(S(lambda)));
    }

    // ---------------------------------------------------------------- other types, operators and the reference

    /// <summary>
    /// The other numeric types, the custom, checked and lifted operators and the integral divisions keep the historical treatment:
    /// only ordinary <see cref="double"/> chains are normalized.
    /// </summary>
    [TestMethod]
    public void OtherTypesAndOperators_KeepTheHistoricalTreatment()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i"), f = Expression.Parameter(typeof(float), "f");
        ParameterExpression m = Expression.Parameter(typeof(decimal), "m"), n = Expression.Parameter(typeof(int?), "n");
        Expression[] sources =
        [
            Expression.Multiply(Expression.Multiply(i, Expression.Constant(2)), i),
            Expression.Divide(Expression.Multiply(i, i), i),
            Expression.Multiply(Expression.Multiply(f, f), f),
            Expression.Multiply(Expression.Multiply(m, m), m),
            Expression.Multiply(Expression.Multiply(n, n), n),
            Expression.MultiplyChecked(Expression.MultiplyChecked(i, i), i),
            Mul(Expression.Multiply(A, A, typeof(ExpressionSimplifierGlobalMultiplicativeTests).GetMethod(nameof(UserMultiply))!), A),
        ];
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            Assert.IsTrue(StrictlyEqual(once, S(once)), Text(source) + ": " + Text(once) + " is not a fixed point");
        }

        Assert.IsTrue(StrictlyEqual(S(Mul(Div(A, B), C)), S(Div(Mul(A, C), B))), "D3: (a / b) * c and (a * c) / b have one form");
        Assert.AreEqual("(a * c) / b", Text(S(Mul(Div(A, B), C))));
    }

    /// <summary>A user multiplication operator.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns>The product.</returns>
    public static double UserMultiply(double x, double y) => x * y;

    /// <summary>
    /// Review R1 of #740: the chains without repetition and without power to distribute are admitted too (the global-work admission
    /// condition is removed), so their form no longer depends on the association: each result is a fixed point in one call, and a product
    /// of a quotient is one quotient (D3).
    /// </summary>
    [TestMethod]
    public void ChainsWithoutRepetition_AreNormalizedInOneCall()
    {
        Expression[] sources =
        [
            Mul(Mul(A, B), C), Mul(Div(A, B), C), Div(Mul(A, C), B), Div(Div(A, B), Div(C, D)), Div(A, Div(B, C)),
            Mul(Mul(K(2), X), K(3)), Div(X, K(3)), Mul(Neg(A), B), Mul(Pow(A, 2), B), Mul(K(2), Div(X, Y)),
        ];
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            Assert.IsTrue(StrictlyEqual(once, S(once)), Text(source) + ": " + Text(once) + " is not a fixed point");
        }

        Assert.IsTrue(StrictlyEqual(S(Mul(Div(A, B), C)), S(Div(Mul(A, C), B))), "D3: (a / b) * c and (a * c) / b have one form");
        Assert.AreEqual("(a * c) / b", Text(S(Mul(Div(A, B), C))));
    }

    /// <summary>The structural visits of one simplification of <paramref name="source"/>, read from the default limits' budget.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The smallest structural budget the simplification fits in.</returns>
    private static long Visits(Expression source)
    {
        long low = 1, high = 1 << 20;
        while (low < high)
        {
            long middle = (low + high) / 2;
            try
            {
                new ExpressionSimplifier(ExpressionResourceLimits.Default with { MaxStructuralVisits = middle }).Simplify(source);
                high = middle;
            }
            catch (ExpressionResourceLimitException)
            {
                low = middle + 1;
            }
        }

        return low;
    }

    // ---------------------------------------------------------------- Review of #740: R5, R6, R7 and §5

    /// <summary>The sine of <paramref name="operand"/>, an inert atomic factor (a total function of the effect analysis).</summary>
    /// <param name="operand">The operand.</param>
    /// <returns>The call.</returns>
    private static Expression Sin(Expression operand) => Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin))!, operand);

    /// <summary>
    /// R5: the global factoring counts the multiplicity of a base across the factors of a term (<c>a * b * a</c> holds <c>a²</c>), so
    /// <c>(a * b * a) + a²</c> and its variants factor the common power in one call, whatever the association.
    /// </summary>
    [TestMethod]
    public void Factoring_CountsTheMultiplicityOfABase()
    {
        AssertNormalized(Add(Mul(Mul(A, B), A), Pow(A, 2)), "(1 + b) * (a ** 2)");
        AssertNormalized(Add(Mul(A, Mul(B, A)), Pow(A, 2)), "(1 + b) * (a ** 2)");
        AssertNormalized(Add(Mul(Mul(Pow(A, 2), B), Pow(A, 3)), Pow(A, 4)), "(1 + (b * a)) * (a ** 4)");
        AssertNormalized(Expression.Subtract(Mul(A, Mul(B, A)), Pow(A, 2)), "(-1 + b) * (a ** 2)");
        AssertNormalized(Add(Mul(Mul(A, B), A), Mul(Mul(A, C), A)), "(b + c) * (a ** 2)");
    }

    /// <summary>
    /// R6: equivalent inert atomic factors are merged as one base (a parameter fast path, then a structural preselection by key and a
    /// comparison: the keys are never a proof), in both directions of the quotient.
    /// </summary>
    [TestMethod]
    public void EquivalentAtomicFactors_AreMerged()
    {
        AssertNormalized(Mul(Mul(Sin(X), Y), Sin(X)), "y * (Math.Sin(x) ** 2)");
        AssertNormalized(Div(Mul(Sin(X), Y), Sin(X)), "y");
        AssertNormalized(Mul(Mul(Add(X, C), Y), Add(C, X)), "y * ((x + c) ** 2)");
        AssertNormalized(Mul(Sin(X), Sin(Y)), "Math.Sin(x) * Math.Sin(y)");
    }

    /// <summary>
    /// R7: the global factoring reads the quotients through the multiplicative representation: a factor common to the numerators of
    /// quotients with one denominator is set aside, the denominator kept whole. A quotient of two parameters alone keeps the linear and
    /// grouped quotient families (§15, §16).
    /// </summary>
    [TestMethod]
    public void Quotients_AreFactored()
    {
        AssertNormalized(Add(Div(Mul(A, B), C), Div(Mul(A, D), C)), "(a * (b + d)) / c");
        AssertNormalized(Add(Mul(X, Div(C, D)), Mul(Y, Div(C, D))), "(c * (x + y)) / d");
        AssertNormalized(Add(Mul(Div(A, B), C), Mul(Div(A, B), D)), "(a * (c + d)) / b");
        AssertNormalized(Add(Div(Mul(A, B), Mul(C, D)), Div(Mul(A, E), Mul(C, D))), "(a * (b + e)) / (c * d)");
        AssertNormalized(Expression.Subtract(Div(Mul(A, B), C), Div(Mul(A, K(2)), C)), "(a * (-2 + b)) / c");
        Assert.IsTrue(StrictlyEqual(Historical(Add(Div(A, C), Div(B, C))), S(Add(Div(A, C), Div(B, C)))), "a / c + b / c keeps its family");
    }

    /// <summary>
    /// §5 of the review: the distribution of an integer power is exact algebra but not IEEE-equivalent at the extremes, within the S3
    /// latitude: <c>(a * b)²</c> with <c>a = 1e200</c>, <c>b = 1e-200</c> is 1 on the source and <c>∞ * 0 = NaN</c> after distribution
    /// (<c>a²</c> overflows, <c>b²</c> underflows). The characterization pins that divergence, and that moderate values agree.
    /// </summary>
    [TestMethod]
    public void Distribution_DivergesFromIeeeAtTheExtremes()
    {
        Expression source = Pow(Mul(A, B), 2);
        Expression once = S(source);
        Assert.AreEqual("(a ** 2) * (b ** 2)", Text(once));
        var original = Expression.Lambda<Func<double, double, double>>(source, A, B).Compile();
        var distributed = Expression.Lambda<Func<double, double, double>>(once, A, B).Compile();
        Assert.AreEqual(1.0, original(1e200, 1e-200), 1e-12);
        Assert.IsTrue(double.IsNaN(distributed(1e200, 1e-200)), "a² overflows and b² underflows: ∞ * 0");
        Assert.AreEqual(double.PositiveInfinity, original(1e200, 1e200));
        Assert.AreEqual(double.PositiveInfinity, distributed(1e200, 1e200));
        Assert.AreEqual(original(3.5, -0.25), distributed(3.5, -0.25), 1e-12);

        // The quotient: (a / b)² is 1 on the source and ∞ / ∞ = NaN after distribution.
        Expression quotient = Pow(Div(A, B), 2);
        var q = Expression.Lambda<Func<double, double, double>>(quotient, A, B).Compile();
        var qd = Expression.Lambda<Func<double, double, double>>(S(quotient), A, B).Compile();
        Assert.AreEqual(1.0, q(1e200, 1e200), 1e-12);
        Assert.IsTrue(double.IsNaN(qd(1e200, 1e200)), Text(S(quotient)));
    }}
