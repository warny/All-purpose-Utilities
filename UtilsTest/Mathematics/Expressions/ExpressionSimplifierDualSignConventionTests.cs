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
/// The dual sign convention of the additive canonicalization (mission DUAL, <c>docs/expressions/SimplifierFlatten.md</c> §29): the
/// sign of a subtracted product with an admitted direct coefficient is carried by the coefficient, <c>a - (2 * x)</c> giving
/// <c>a + (-2 * x)</c>; added terms, terms without an admitted coefficient, pinned terms and lone negations keep their form.
/// </summary>
/// <remarks>
/// The tests assert the normalization (the signed terms of the canonical sums), its local properties (idempotence, commutation
/// with the inversion of a group), the independence of the association, the cooperation with the mechanisms that run before it
/// (cancellation, K, F, F3, the <c>NaN</c> fold), the domain of the admitted coefficients and their values, the switch, and the
/// order of the terms (the magnitude of the coefficient, so a subtracted chain keeps the order and the cost it had).
/// </remarks>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierDualSignConventionTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression C = Expression.Parameter(typeof(double), "c");
    private static readonly ParameterExpression D = Expression.Parameter(typeof(double), "d");
    private static readonly ParameterExpression E = Expression.Parameter(typeof(double), "e");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, C, D, E, X, Y, Z];

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Simplifies with the dual convention switched off on this thread (the engine of <c>master</c> <c>faad13a2</c>).</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression WithoutDual(Expression expression) => HistoricalSignConvention.Run(() => S(expression));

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

    /// <summary>A sum.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    private static Expression Add(Expression left, Expression right) => Expression.Add(left, right);

    /// <summary>A difference.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The difference.</returns>
    private static Expression Sub(Expression left, Expression right) => Expression.Subtract(left, right);

    /// <summary>A negation.</summary>
    /// <param name="operand">The operand.</param>
    /// <returns>The negation.</returns>
    private static Expression Neg(Expression operand) => Expression.Negate(operand);

    /// <summary>
    /// Collects the signed terms of a canonical sum (the right-associated chain of groups, a subtracted group written
    /// <c>0 - t</c> or <c>a - t</c>, a negated sum <c>-(…)</c>), as an additive parent would collect it.
    /// </summary>
    /// <param name="expression">The canonical sum.</param>
    /// <returns>The terms and their additive signs.</returns>
    private static List<(Expression Term, bool IsNegative)> SignedTerms(Expression expression)
    {
        var terms = new List<(Expression Term, bool IsNegative)>();
        void Collect(Expression node, bool negative)
        {
            switch (node)
            {
                case BinaryExpression { NodeType: ExpressionType.Add } add:
                    Collect(add.Left, negative);
                    Collect(add.Right, negative);
                    break;
                case BinaryExpression { NodeType: ExpressionType.Subtract } subtract:
                    Collect(subtract.Left, negative);
                    Collect(subtract.Right, !negative);
                    break;
                case UnaryExpression { NodeType: ExpressionType.Negate } negate:
                    Collect(negate.Operand, !negative);
                    break;
                case ConstantExpression { Value: 0.0 }:
                    break;
                default:
                    terms.Add((node, negative));
                    break;
            }
        }

        Collect(expression, false);
        return terms;
    }

    /// <summary>
    /// Asserts that every source gives, in one call, the structure of the first one (strict raw comparison), a fixed point that
    /// computes its source's values; free parameters and parameters bound by a lambda alike.
    /// </summary>
    /// <param name="expected">The expected text of the free result, or <see langword="null"/>.</param>
    /// <param name="sources">The sources over <see cref="Parameters"/>.</param>
    private static void AssertOneStructure(string? expected, params Expression[] sources)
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
                if (first is null)
                {
                    first = once;
                    if (expected is not null && !bound) Assert.AreEqual(expected, Text(once), Text(source));
                }
                else
                {
                    Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(first, once), $"{Text(sources[0])} -> {Text(first)}, but {Text(source)} -> {Text(once)}");
                }
            }
        }
    }

    /// <summary>
    /// Asserts that every source gives one structure when its parameters are bound by a lambda (the free parameters tie in the
    /// canonical order, the documented limitation L-3), a fixed point computing its source's values.
    /// </summary>
    /// <param name="sources">The sources over <see cref="Parameters"/>.</param>
    private static void AssertOneBoundStructure(params Expression[] sources)
    {
        Expression? first = null;
        foreach (Expression body in sources)
        {
            Expression once = S(Expression.Lambda(body, Parameters));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"Not a fixed point: {Text(body)} -> {Text(once)}");
            AssertSameValues(body, ((LambdaExpression)once).Body);
            first ??= once;
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(first, once), $"{Text(sources[0])} -> {Text(first)}, but {Text(body)} -> {Text(once)}");
        }
    }

    /// <summary>Asserts that two bodies over <see cref="Parameters"/> compute the same values, or values within the S3 latitude.</summary>
    /// <param name="source">The source body.</param>
    /// <param name="result">The simplified body.</param>
    private static void AssertSameValues(Expression source, Expression result)
    {
        Delegate before = Expression.Lambda(source, Parameters).Compile();
        Delegate after = Expression.Lambda(result, Parameters).Compile();
        double[][] samples = [[0.5, 1.5, 2.5, -1.25, 4, 0.75, -3, 2], [3, -2, 0.75, 2, -0.5, 1.25, 5, -1]];
        foreach (double[] sample in samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double p = (double)before.DynamicInvoke(arguments)!, q = (double)after.DynamicInvoke(arguments)!;
            Assert.AreNotEqual(
                ExpressionSimplifierSignEquivarianceTests.ValueAgreement.Different,
                ExpressionSimplifierSignEquivarianceTests.CompareValues(p, q, 1e-12),
                $"{Text(source)} -> {Text(result)}: {p} against {q}");
        }
    }

    // ---------------------------------------------------------------- The normalization

    /// <summary>
    /// The four combinations of the additive sign and of the sign of the coefficient, with the coefficient on the left and on the
    /// right of the source product, in a refused chain (a quotient) and an admitted one: the product is added and its coefficient is
    /// <c>σ · c</c>, on the left of the canonical product (the product canonicalization moves a constant to the left before any
    /// additive canonicalization), the other operand being the same instance.
    /// </summary>
    /// <param name="coefficient">The coefficient of the source product.</param>
    /// <param name="subtracted">Whether the product is subtracted.</param>
    /// <param name="left">Whether the coefficient is the left operand.</param>
    /// <param name="quotient">Whether the chain holds a quotient (refused by the linear family).</param>
    [TestMethod]
    [DataRow(2.0, false, true, true)]
    [DataRow(-2.0, false, true, true)]
    [DataRow(2.0, true, true, true)]
    [DataRow(-2.0, true, true, true)]
    [DataRow(2.0, false, false, true)]
    [DataRow(-2.0, false, false, true)]
    [DataRow(2.0, true, false, true)]
    [DataRow(-2.0, true, false, true)]
    [DataRow(6.5, true, true, false)]
    [DataRow(-6.5, true, false, false)]
    [DataRow(-6.5, false, true, false)]
    public void DualConvention_NormalizesEveryAdmittedCoefficientSign(double coefficient, bool subtracted, bool left, bool quotient)
    {
        Expression product = left ? Mul(K(coefficient), Y) : Mul(Y, K(coefficient));
        Expression other = quotient ? Expression.Divide(A, B) : A;
        Expression source = subtracted ? Sub(other, product) : Add(other, product);

        Expression once = S(source);
        AssertSameValues(source, once);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), Text(once));
        (Expression term, bool isNegative) = SignedTerms(once).Single(t => t.Term is BinaryExpression { NodeType: ExpressionType.Multiply });
        Assert.IsFalse(isNegative, $"{Text(source)} -> {Text(once)}");
        var multiply = (BinaryExpression)term;
        var constant = (ConstantExpression)multiply.Left;
        Assert.AreEqual(subtracted ? -coefficient : coefficient, (double)constant.Value!, Text(once));
        Assert.AreSame(Y, multiply.Right);
    }

    /// <summary>The examples of the contract of the mission, and the forms a parameter, a quotient and a sum keep.</summary>
    [TestMethod]
    public void DualConvention_ContractExamples()
    {
        Assert.AreEqual("a + (-2 * x)", Text(S(Sub(A, Mul(K(2), X)))));
        Assert.AreEqual("a + (2 * x)", Text(S(Sub(A, Mul(K(-2), X)))));
        Assert.AreEqual("a + (-2 * x)", Text(S(Add(A, Mul(K(-2), X)))));
        Assert.AreEqual("(0 - x) + a", Text(S(Sub(A, X))));
        Assert.AreEqual("a + (0 - (x / y))", Text(S(Sub(A, Expression.Divide(X, Y)))));
        Assert.AreEqual("a + (0 - (x * y))", Text(S(Sub(A, Mul(X, Y)))));
        Assert.AreEqual("a + (-2 * (x * y))", Text(S(Sub(A, Mul(X, Mul(K(2), Y))))));
    }

    /// <summary>
    /// Idempotence: every result is a fixed point, and the second call moves no sign (its canonicalizations normalize nothing),
    /// so <c>ν(ν(t)) = ν(t)</c> on the terms the engine builds.
    /// </summary>
    [TestMethod]
    public void DualConvention_IsIdempotent()
    {
        Expression q = Expression.Divide(B, E);
        Expression[] sources =
        [
            Sub(Sub(A, Mul(K(2), C)), Mul(K(3), D)),
            Sub(q, Add(Mul(K(-2), C), Mul(D, K(4)))),
            Sub(Sub(Sub(q, Mul(K(2), X)), Mul(K(3), Y)), Mul(K(4), Z)),
            Add(Sub(A, Mul(K(2), Add(X, Y))), Mul(K(-6.5), C)),
            Sub(Neg(q), Sub(Mul(K(-2), C), D)),
            Sub(A, Mul(K(2), Mul(X, Y))),
        ];
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            var statistics = new SimplificationMetadataStatistics();
            ExpressionSimplifier.MetadataStatistics = statistics;
            Expression twice;
            try
            {
                twice = S(once);
            }
            finally
            {
                ExpressionSimplifier.MetadataStatistics = null;
            }

            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, twice), $"{Text(once)} -> {Text(twice)}");
            Assert.AreEqual(0, statistics.DualNormalizedTerms, Text(once));
        }
    }

    /// <summary>
    /// Commutation with the inversion of a group, <c>ν ∘ N ∘ ν = ν ∘ N</c>: a leaf written directly, under one, two and three
    /// subtracted groups whose inner signs keep its net sign, and inverted twice by negations, gives one structure, for both signs of
    /// the coefficient and of the net sign.
    /// </summary>
    [TestMethod]
    public void DualConvention_CommutesWithGroupInversion()
    {
        Expression q = Expression.Divide(B, E);
        foreach (double coefficient in new[] { -2.0, 2.0, -6.5, 6.5 })
        {
            Expression leaf = Mul(K(coefficient), C);
            AssertOneStructure(
                null,
                Add(Add(Sub(A, q), leaf), D),
                Add(Sub(A, Sub(q, leaf)), D),
                Add(Sub(A, Sub(q, Sub(D, Sub(D, leaf)))), D),
                Add(Sub(A, Sub(q, Add(Sub(D, D), leaf))), D),
                Add(Sub(A, q), Add(Neg(Neg(leaf)), D)),
                Add(Sub(A, Add(q, Neg(leaf))), D));
            AssertOneStructure(
                null,
                Add(Sub(Sub(A, q), leaf), D),
                Add(Sub(A, Add(q, leaf)), D),
                Add(Sub(A, Sub(q, Sub(D, Add(D, leaf)))), D),
                Add(Add(Sub(A, q), Neg(leaf)), D),
                Sub(Sub(A, q), Sub(leaf, D)));
        }
    }

    /// <summary>
    /// Independence of the association and of the admissible permutations: every left comb, right comb and balanced tree of every
    /// order of the same signed terms gives one structure (bound parameters; the free ones tie, L-3), in a refused chain, an
    /// admitted chain and the chain of the negated-sum mechanism N (§25.12), which the dual convention now reaches through a lone
    /// product (<c>(-(y / 0)) - ((2 * z) - (-2 * y))</c>).
    /// </summary>
    [TestMethod]
    public void DualConvention_IsIndependentOfAssociation()
    {
        (Expression Leaf, bool Negative)[][] sets =
        [
            [(A, false), (Expression.Divide(B, E), true), (Mul(K(-2), C), false), (Mul(K(3), D), true)],
            [(A, false), (Mul(K(2), C), true), (Mul(D, K(-3)), true), (Mul(K(4), X), false)],
            [(Mul(K(-2), Y), false), (Expression.Divide(Y, K(0)), true), (Mul(K(2), Z), true)],
            [(Expression.Divide(B, E), false), (Mul(K(-2), X), false), (Mul(K(-2), Y), false), (Mul(K(2), Z), true)],
        ];
        foreach ((Expression Leaf, bool Negative)[] set in sets)
        {
            var sources = new List<Expression>();
            foreach ((Expression Leaf, bool Negative)[] order in Permutations(set))
            {
                sources.Add(LeftComb(order));
                sources.Add(RightComb(order));
                sources.Add(Balanced(order));
            }

            AssertOneBoundStructure([.. sources]);
        }

        // The chain of the mechanism N with free parameters too: the two forms the free ties may give (y + z, z + y) are the only ones.
        Expression[] n =
        [
            Sub(Mul(K(-2), Y), Add(Expression.Divide(Y, K(0)), Mul(K(2), Z))),
            Sub(Neg(Expression.Divide(Y, K(0))), Sub(Mul(K(2), Z), Mul(K(-2), Y))),
            Add(Neg(Expression.Divide(Y, K(0))), Add(Mul(K(-2), Y), Mul(K(-2), Z))),
        ];
        foreach (Expression source in n) Assert.IsFalse(S(source) is UnaryExpression { NodeType: ExpressionType.Negate }, Text(S(source)));
    }

    /// <summary>Every order of <paramref name="items"/>.</summary>
    /// <typeparam name="T">The item type.</typeparam>
    /// <param name="items">The items.</param>
    /// <returns>The permutations.</returns>
    private static IEnumerable<T[]> Permutations<T>(T[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }

        for (int index = 0; index < items.Length; index++)
        {
            T[] rest = [.. items.Take(index), .. items.Skip(index + 1)];
            foreach (T[] tail in Permutations(rest)) yield return [items[index], .. tail];
        }
    }

    /// <summary>The left comb of signed leaves: <c>((±t1 ± t2) ± t3) ± …</c>.</summary>
    /// <param name="order">The signed leaves.</param>
    /// <returns>The tree.</returns>
    private static Expression LeftComb((Expression Leaf, bool Negative)[] order)
    {
        Expression tree = order[0].Negative ? Neg(order[0].Leaf) : order[0].Leaf;
        foreach ((Expression leaf, bool negative) in order.Skip(1)) tree = negative ? Sub(tree, leaf) : Add(tree, leaf);
        return tree;
    }

    /// <summary>The right comb of signed leaves: the first leaf, then one group holding the others, its inner signs relative to it.</summary>
    /// <param name="order">The signed leaves.</param>
    /// <returns>The tree.</returns>
    private static Expression RightComb((Expression Leaf, bool Negative)[] order)
    {
        if (order.Length == 1) return order[0].Negative ? Neg(order[0].Leaf) : order[0].Leaf;
        Expression head = order[0].Negative ? Neg(order[0].Leaf) : order[0].Leaf;

        // The group is subtracted when its first leaf is: every sign inside it is then inverted once more.
        bool groupNegative = order[1].Negative;
        (Expression Leaf, bool Negative)[] inner = order.Skip(1).Select(t => (t.Leaf, t.Negative ^ groupNegative)).ToArray();
        Expression group = RightComb(inner);
        return groupNegative ? Sub(head, group) : Add(head, group);
    }

    /// <summary>The balanced tree of signed leaves: two halves, the second one subtracted when its first leaf is.</summary>
    /// <param name="order">The signed leaves.</param>
    /// <returns>The tree.</returns>
    private static Expression Balanced((Expression Leaf, bool Negative)[] order)
    {
        if (order.Length == 1) return order[0].Negative ? Neg(order[0].Leaf) : order[0].Leaf;
        int half = order.Length / 2;
        Expression left = Balanced(order.Take(half).ToArray());
        bool negative = order[half].Negative;
        Expression right = Balanced(order.Skip(half).Select(t => (t.Leaf, t.Negative ^ negative)).ToArray());
        return negative ? Sub(left, right) : Add(left, right);
    }

    // ---------------------------------------------------------------- Cooperation with the earlier mechanisms

    /// <summary>
    /// The cancellations decided before the normalization: a shared product and its copies, added and subtracted in every order,
    /// cancel or merge exactly as their logical coefficients say (<c>q - t + t - t</c> is <c>q - t</c>).
    /// </summary>
    [TestMethod]
    public void DualConvention_PreservesSharedProductCancellation()
    {
        Expression q = Expression.Divide(B, E);
        Expression shared = Mul(K(2), Sub(X, Y));
        Expression Copy() => Mul(K(2), Sub(X, Y));
        foreach (Func<Expression> t in new Func<Expression>[] { () => shared, Copy })
        {
            AssertOneStructure(null, Sub(q, t()), Sub(Add(Sub(q, t()), t()), t()), Add(Sub(Sub(q, t()), t()), t()), Sub(q, Sub(Add(t(), t()), t())));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(S(q), S(Add(Sub(q, t()), t()))), Text(S(Add(Sub(q, t()), t()))));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(S(q), S(Sub(Add(Sub(Add(q, t()), t()), t()), t()))));
        }

        Expression twice = Mul(K(-2), Mul(C, D));
        AssertOneStructure(null, Add(Sub(A, twice), twice), A);
    }

    /// <summary>
    /// The finishing of a factored coefficient (K): a coefficient of added terms and a subtracted one are finished in the call that
    /// factors them, a fixed point, whatever the sign the dual convention then moves.
    /// </summary>
    [TestMethod]
    public void DualConvention_PreservesCoefficientFinishing()
    {
        Expression[] sources =
        [
            Add(Mul(K(2), Add(B, Z)), Mul(K(2), Add(C, Z))),
            Sub(Mul(K(2), Add(B, Z)), Mul(K(2), Add(C, Z))),
            Sub(Expression.Divide(A, E), Add(Mul(K(2), Add(B, Z)), Mul(K(2), Add(C, Z)))),
            Add(Sub(Mul(D, Add(B, K(1))), Mul(D, Add(C, K(1)))), Mul(D, K(3))),
        ];
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"{Text(source)} -> {Text(once)} -> {Text(S(once))}");
            AssertSameValues(source, once);
        }

        Assert.AreEqual("2 * (b + (c + (2 * z)))", Text(S(sources[0])));
    }

    /// <summary>
    /// A refused chain of subtracted factored products (<c>q - 2*(x1 + z) - 2*(x2 + z) - …</c>, the <c>dualfactored</c> family): the
    /// levels write each subtracted product with its sign in its coefficient, and a factoring rule writes a lone factored product
    /// of subtracted residues as a negation; the sum <c>(-2 * u) + (-(2 * v))</c> of a level is built as <c>(-2 * u) + (-2 * v)</c>, so
    /// the binary factoring of equal coefficients merges it in the same call. Every size gives one factored product, a fixed
    /// point, with the values of the source; the result is the second call of the engine without that construction.
    /// </summary>
    [TestMethod]
    public void DualConvention_FactoredChainsConvergeInOneCall()
    {
        foreach (int n in new[] { 3, 5, 8, 12 })
        {
            ParameterExpression[] xs = Enumerable.Range(1, n).Select(i => Expression.Parameter(typeof(double), "p" + i)).ToArray();
            Expression source = xs.Aggregate((Expression)Expression.Divide(A, B), (chain, x) => Sub(chain, Mul(K(2), Add(x, Z))));
            LambdaExpression lambda = Expression.Lambda(source, [A, B, Z, .. xs]);
            var once = (LambdaExpression)S(lambda);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"n = {n}: {Text(once)} -> {Text(S(once))}");
            Assert.AreEqual(2, SignedTerms(once.Body).Count, $"n = {n}: {Text(once)}");
            Delegate before = lambda.Compile(), after = once.Compile();
            object[] arguments = Enumerable.Range(0, n + 3).Select(i => (object)(0.5 + i * 0.75)).ToArray();
            Assert.AreEqual(before.DynamicInvoke(arguments), after.DynamicInvoke(arguments), $"n = {n}");
        }

        // The construction applies to the pair whose coefficients are equal once the sign is moved (-2 and -2); the pair whose
        // coefficients are equal in the difference (2 and 2, nested#80 of the S5 corpus) keeps the difference that factors it.
        Assert.AreEqual("-2 * (x + y)", Text(S(Add(Mul(K(-2), X), Neg(Mul(K(2), Y))))));
        Assert.AreEqual("-2 * (x + y)", Text(S(Sub(Mul(K(-2), X), Mul(K(2), Y)))));
        Assert.AreEqual("1E+300", Text(S(Add(Mul(K(1e300), Add(K(1), X)), Neg(Mul(K(1e300), X))))));
        Assert.AreEqual("2", Text(S(Add(Neg(Mul(K(2), X)), Mul(K(2), Add(K(1), X))))));
    }

    /// <summary>A derived simplifier without overrides (it keeps the historical rules and canonicalization).</summary>
    private sealed class DerivedSimplifier : ExpressionSimplifier
    {
    }

    /// <summary>
    /// The construction of <c>AdditionWithNegate</c> belongs to the convention: a derived simplifier keeps the historical rule
    /// (<c>(-2 * x) + (-(2 * y))</c> stays a difference, <c>(-2 * x) + (0 - (2 * y))</c>), and so does the built-in type with the
    /// convention switched off (the result of <c>master</c> <c>faad13a2</c>).
    /// </summary>
    [TestMethod]
    public void DualConvention_ConstructionSiteKeepsDerivedAndSwitchedOffEngines()
    {
        Expression pair = Add(Mul(K(-2), X), Neg(Mul(K(2), Y)));
        Expression refused = Add(Expression.Divide(B, E), Add(Mul(K(-2), Add(X, Z)), Neg(Mul(K(2), Add(Y, Z)))));
        Assert.AreEqual("(-2 * x) + (0 - (2 * y))", Text(new DerivedSimplifier().Simplify(pair)));
        Assert.AreEqual("(b / e) + ((-2 * (x + z)) + (0 - (2 * (y + z))))", Text(new DerivedSimplifier().Simplify(refused)));
        Assert.AreEqual("(b / e) + ((-2 * (x + z)) + (0 - (2 * (y + z))))", Text(WithoutDual(refused)));
        Assert.AreEqual("(b / e) + (-2 * (x + (y + (2 * z))))", Text(S(refused)));
    }

    /// <summary>
    /// The recognition of opposite sum factors (F3) and the orientation of factored products (F2): the three shapes F2 left
    /// unmerged and the opposite pair give the structure of the merged term, with <c>t = 2 * (x - y)</c>.
    /// </summary>
    [TestMethod]
    public void DualConvention_PreservesOppositeFactorRecognition()
    {
        Expression q = Expression.Divide(B, E);
        Expression t = Mul(K(2), Sub(X, Y));
        AssertOneStructure(null, Sub(q, t), Add(Sub(Sub(q, t), t), t), Add(Sub(q, Add(t, t)), t), Sub(Add(q, t), Add(t, t)));
        Expression opposite = Add(Mul(K(4), Sub(Y, X)), Mul(K(2), Sub(X, Y)));
        AssertOneStructure(null, opposite, Mul(K(2), Sub(Y, X)));
        Assert.AreEqual("2 * ((0 - x) + y)", Text(S(opposite)));

        // The merge of identical monomials gives an added product with a negative coefficient, which F2 does not orient (§26.4):
        // -2 * ((0 - y) + x), the result of the engine without the dual convention (a limitation of master, unchanged).
        foreach (Expression merged in new[] { Add(Mul(K(2), Sub(X, Y)), Mul(K(-4), Sub(X, Y))), Sub(Mul(K(2), Sub(X, Y)), Mul(K(4), Sub(X, Y))) })
        {
            Assert.AreEqual("-2 * ((0 - y) + x)", Text(S(merged)));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(WithoutDual(merged), S(merged)));
        }
    }

    /// <summary>
    /// The <c>NaN</c> fold is decided before the normalization and is not changed by it: a sum holding a <c>NaN</c> term gives the
    /// result of the engine without the dual convention, under the three <c>NaN</c> modes, and a <c>NaN</c> coefficient is never
    /// moved.
    /// </summary>
    [TestMethod]
    public void DualConvention_PreservesNaNFolding()
    {
        Expression[] sources =
        [
            Add(Sub(X, Mul(K(2), Y)), K(double.NaN)),
            Sub(Sub(X, Mul(K(double.NaN), Y)), Mul(K(3), Z)),
            Sub(Expression.Divide(X, Y), Expression.Divide(K(0), K(0))),
            Sub(Mul(K(2), Expression.Call(typeof(Math).GetMethod(nameof(Math.Sqrt))!, Neg(Mul(Y, Y)))), Add(K(double.NaN), Mul(K(2), Z))),
        ];
        foreach (ExpressionNaNFoldingMode mode in new[] { ExpressionNaNFoldingMode.Conservative, ExpressionNaNFoldingMode.Mathematical, ExpressionNaNFoldingMode.Aggressive })
        {
            var options = new ExpressionSimplifierOptions { NaNFoldingMode = mode };
            foreach (Expression source in sources)
            {
                Expression branch = new ExpressionSimplifier { Options = options }.Simplify(source);
                Expression reference = HistoricalSignConvention.Run(() => new ExpressionSimplifier { Options = options }.Simplify(source));

                if (Text(reference).Contains("NaN", StringComparison.Ordinal) && reference is ConstantExpression)
                {
                    Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, branch), $"{mode}: {Text(source)}: {Text(reference)} against {Text(branch)}");
                }

                Assert.IsFalse(Text(branch).Contains("-NaN", StringComparison.Ordinal), Text(branch));
            }
        }

        Assert.AreEqual("NaN", Text(S(sources[0])));
    }

    // ---------------------------------------------------------------- The domain

    /// <summary>
    /// The coefficients outside the admitted domain keep the result of the engine without the dual convention: zeros of both signs,
    /// <c>±1</c>, infinities and <c>NaN</c>, the minimal integers, <see cref="decimal"/>, unsigned, nullable and boxed constants,
    /// a coefficient that is not a direct operand, checked and lifted products.
    /// </summary>
    [TestMethod]
    public void DualConvention_PreservesNonAdmittedCoefficients()
    {
        var sources = new List<Expression>();
        foreach (double special in new[] { 0.0, -0.0, 1.0, -1.0, double.PositiveInfinity, double.NegativeInfinity, double.NaN })
        {
            sources.Add(Sub(Expression.Divide(A, B), Mul(K(special), Y)));
        }

        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        sources.Add(Sub(i, Mul(Expression.Constant(int.MinValue), j)));
        ParameterExpression l = Expression.Parameter(typeof(long), "l"), m = Expression.Parameter(typeof(long), "m");
        sources.Add(Sub(l, Mul(Expression.Constant(long.MinValue), m)));
        ParameterExpression s = Expression.Parameter(typeof(short), "s"), t = Expression.Parameter(typeof(short), "t");
        sources.Add(Sub(s, Mul(Expression.Constant(short.MinValue), t)));
        ParameterExpression dm = Expression.Parameter(typeof(decimal), "dm"), dn = Expression.Parameter(typeof(decimal), "dn");
        sources.Add(Sub(dm, Mul(Expression.Constant(2m), dn)));
        ParameterExpression u = Expression.Parameter(typeof(uint), "u"), v = Expression.Parameter(typeof(uint), "v");
        sources.Add(Sub(u, Mul(Expression.Constant(2u), v)));
        ParameterExpression p = Expression.Parameter(typeof(int?), "p"), r = Expression.Parameter(typeof(int?), "r");
        sources.Add(Sub(p, Mul(Expression.Constant(2, typeof(int?)), r)));
        sources.Add(Sub(i, Expression.MultiplyChecked(Expression.Constant(2), j)));
        // Mission FLATTEN-MULT-GLOBAL: (2 / x) * y and (2 * x) / y are now the admitted coefficients 2 * (y / x) and 2 * (x / y) (§37.7),
        // no longer non-admitted ones.
        // Mission FLATTEN-MULT-GLOBAL (§37): (2 * x) ** 2 is now distributed into the admitted coefficient 4 * (x ** 2), so the power
        // that stays outside the convention is a fractional one, which is never distributed.
        sources.Add(Sub(A, Expression.Power(Mul(K(2), X), K(0.5))));
        foreach (Expression source in sources)
        {
            Expression branch = S(source), reference = WithoutDual(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(reference, branch), $"{Text(source)}: {Text(reference)} against {Text(branch)}");
        }
    }

    /// <summary>
    /// The admitted values and their boundaries: the normalized result computes exactly the value of the source, bit for bit on
    /// the floating-point types (subnormal, extreme finite and <c>NaN</c>-free values) and in the modular arithmetic of the
    /// integers (<c>MinValue + 1</c>, <c>MaxValue</c>, <c>-2</c>, <c>2</c>), and its coefficient is the exact opposite.
    /// </summary>
    [TestMethod]
    public void DualConvention_BoundaryValuesAreExact()
    {
        foreach (double value in new[] { 2.0, -2.0, double.Epsilon, -double.Epsilon, double.MaxValue, -double.MaxValue, 1e300, -1e-300, 0.5 })
        {
            AssertExactNormalization(typeof(double), value, [1.5, 3.25, -7.0, double.MaxValue, 1e-310]);
        }

        foreach (float value in new[] { 2f, -2f, float.Epsilon, float.MaxValue, -float.MaxValue })
        {
            AssertExactNormalization(typeof(float), value, [1.5f, 3.25f, -7f, float.MaxValue]);
        }

        foreach (int value in new[] { 2, -2, int.MaxValue, int.MinValue + 1 })
        {
            AssertExactNormalization(typeof(int), value, [7, -11, int.MaxValue, int.MinValue]);
        }

        foreach (long value in new[] { 2L, -2L, long.MaxValue, long.MinValue + 1 })
        {
            AssertExactNormalization(typeof(long), value, [7L, -11L, long.MaxValue, long.MinValue]);
        }

        foreach (short value in new[] { (short)2, (short)-2, short.MaxValue, (short)(short.MinValue + 1) })
        {
            AssertExactNormalization(typeof(short), value, [(short)7, (short)-11, short.MaxValue, short.MinValue]);
        }
    }

    /// <summary>
    /// Asserts that <c>x - (c * y)</c> gives <c>x + ((-c) * y)</c> (or <c>(-c) * y + x</c>) and computes the source's values exactly
    /// on every pair of <paramref name="samples"/>.
    /// </summary>
    /// <param name="type">The arithmetic type.</param>
    /// <param name="coefficient">The coefficient.</param>
    /// <param name="samples">The values of <c>x</c> and <c>y</c>.</param>
    private static void AssertExactNormalization(Type type, object coefficient, object[] samples)
    {
        ParameterExpression x = Expression.Parameter(type, "x"), y = Expression.Parameter(type, "y");
        LambdaExpression source = Expression.Lambda(Sub(x, Mul(Expression.Constant(coefficient, type), y)), x, y);
        var simplified = (LambdaExpression)S(source);
        (Expression term, bool isNegative) = SignedTerms(simplified.Body).Single(t => t.Term is BinaryExpression { NodeType: ExpressionType.Multiply });
        Assert.IsFalse(isNegative, $"{type.Name} {coefficient}: {Text(simplified)}");
        object opposite = ((ConstantExpression)((BinaryExpression)term).Left).Value!;
        object expectedOpposite = Expression.Lambda(Expression.Negate(Expression.Constant(coefficient, type))).Compile().DynamicInvoke()!;
        Assert.AreEqual(expectedOpposite, opposite, $"{type.Name} {coefficient}");
        Delegate before = source.Compile(), after = simplified.Compile();
        foreach (object first in samples)
        {
            foreach (object second in samples)
            {
                object? p = before.DynamicInvoke(first, second), q = after.DynamicInvoke(first, second);
                if (p is double dp && q is double dq) Assert.AreEqual(BitConverter.DoubleToInt64Bits(dp), BitConverter.DoubleToInt64Bits(dq), $"{coefficient}: {first}, {second}");
                else if (p is float fp && q is float fq) Assert.AreEqual(BitConverter.SingleToInt32Bits(fp), BitConverter.SingleToInt32Bits(fq), $"{coefficient}: {first}, {second}");
                else Assert.AreEqual(p, q, $"{type.Name} {coefficient}: {first}, {second}");
            }
        }
    }

    /// <summary>
    /// C2 is not part of the engine: a lone negation keeps its node (<c>-(2 * x)</c>, <c>-(-2 * x)</c>), and so does the negation of
    /// a sum reduced to one product with a negative coefficient; inside a sum the sign is carried by the coefficient.
    /// </summary>
    [TestMethod]
    public void DualConvention_DoesNotIntroduceC2()
    {
        LoneSignHistory.Run(() => Assert.AreEqual("-(2 * x)", Text(S(Neg(Mul(K(2), X))))));
        Assert.AreEqual("-2 * x", Text(S(Neg(Mul(K(2), X)))));
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => Assert.AreEqual("-(-2 * x)", Text(S(Neg(Mul(K(-2), X))))));
        Assert.AreEqual("2 * x", Text(S(Neg(Mul(K(-2), X)))));
        Assert.AreEqual("-(x * y)", Text(S(Neg(Mul(X, Y)))));
        // Mission M3 (L-11): a negative leading coefficient absorbs the negation; the historical form under the switch.
        CanonicalSignHistory.Run(() => Assert.AreEqual("-(-2 * (x + y))", Text(S(Neg(Sub(Mul(K(-2), X), Mul(K(2), Y)))))));
        Assert.AreEqual("2 * (x + y)", Text(S(Neg(Sub(Mul(K(-2), X), Mul(K(2), Y))))));
        Assert.AreEqual("a + (-2 * x)", Text(S(Add(A, Neg(Mul(K(2), X))))));
        Assert.AreEqual("-2 * x", Text(S(Sub(K(0), Mul(K(2), X)))));
        Assert.AreEqual("2 * x", Text(S(Sub(K(0), Mul(K(-2), X)))));
    }

    // ---------------------------------------------------------------- Order, switch, isolation

    /// <summary>
    /// The order of the terms is the order of the magnitudes, the sign breaking the ties as the additive sign did: a subtracted
    /// chain keeps the order it had (each new term at the tail), and its other placement (added negative coefficients) gives the
    /// same structure.
    /// </summary>
    [TestMethod]
    public void DualConvention_OrdersTheTermsByMagnitude()
    {
        Expression subtracted = Sub(Sub(Sub(Mul(K(2), A), Mul(K(3), B)), Mul(K(4), C)), Mul(K(5), D));
        Expression added = Add(Add(Add(Mul(K(2), A), Mul(K(-3), B)), Mul(K(-4), C)), Mul(K(-5), D));
        AssertOneStructure("(2 * a) + ((-3 * b) + ((-4 * c) + (-5 * d)))", subtracted, added);
        Assert.AreEqual("(2 * a) + ((0 - (3 * b)) + ((0 - (4 * c)) + (0 - (5 * d))))", Text(WithoutDual(subtracted)));
    }

    /// <summary>
    /// The switch restores the engine of <c>master</c>, for this thread only: another thread keeps the convention, an operation nested
    /// in a comparison keeps the switch of its thread, and the switch is restored by its owner.
    /// </summary>
    [TestMethod]
    public void DualConvention_SwitchIsPerThreadAndRestoresMaster()
    {
        Expression source = Sub(A, Mul(K(2), X));
        Assert.IsFalse(ExpressionSimplifier.DualSignConventionDisabled);
        ExpressionSimplifier.DualSignConventionDisabled = true;
        try
        {
            Assert.AreEqual("a + (0 - (2 * x))", Text(S(source)));
            string? other = null;
            var thread = new Thread(() => other = Text(S(source)));
            thread.Start();
            thread.Join();
            Assert.AreEqual("a + (-2 * x)", other);
            Assert.IsTrue(ExpressionSimplifier.DualSignConventionDisabled);
        }
        finally
        {
            ExpressionSimplifier.DualSignConventionDisabled = false;
        }

        Assert.AreEqual("a + (-2 * x)", Text(S(source)));
    }

    /// <summary>
    /// The comparer: the two placements of a value are equal, the opposite values are not, and the hash agrees with the equality.
    /// </summary>
    [TestMethod]
    public void DualConvention_ComparerIsConsistent()
    {
        Expression subtracted = Sub(Expression.Divide(A, B), Mul(K(2), X));
        Expression added = Add(Expression.Divide(A, B), Mul(K(-2), X));
        Expression opposite = Add(Expression.Divide(A, B), Mul(K(2), X));
        Assert.IsTrue(ExpressionComparer.Default.Equals(subtracted, added));
        Assert.AreEqual(ExpressionComparer.Default.GetHashCode(subtracted), ExpressionComparer.Default.GetHashCode(added));
        Assert.IsFalse(ExpressionComparer.Default.Equals(subtracted, opposite));
        Assert.IsFalse(ExpressionComparer.Default.Equals(Mul(K(2), X), Mul(K(-2), X)));
    }
}
