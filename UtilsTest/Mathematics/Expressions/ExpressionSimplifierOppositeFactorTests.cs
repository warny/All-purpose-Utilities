using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// The recognition and the merge of opposite sum factors (mission F3, <c>docs/expressions/SimplifierFlatten.md</c> §27): two products
/// of the same other factors whose single sum factors are opposite merge their coefficients, with their orientation, inside one
/// canonicalization; identical, different and inadmissible factors keep the historical behavior.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierOppositeFactorTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression C = Expression.Parameter(typeof(double), "c");
    private static readonly ParameterExpression Q = Expression.Parameter(typeof(double), "q");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression[] Parameters = [A, B, C, Q, X, Y];

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Simplifies with F3 switched off: the engine of <c>master</c> <c>7ac4a329</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression Off(Expression expression)
    {
        ExpressionSimplifier.OppositeFactorRecognitionDisabled = true;
        try
        {
            return S(expression);
        }
        finally
        {
            ExpressionSimplifier.OppositeFactorRecognitionDisabled = false;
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

    /// <summary>An ordinary product.</summary>
    /// <param name="left">The left factor.</param>
    /// <param name="right">The right factor.</param>
    /// <returns>The product.</returns>
    private static Expression M(Expression left, Expression right) => Expression.Multiply(left, right);

    /// <summary>A fresh <c>x - y</c> (a structural copy, never a shared reference).</summary>
    /// <returns>The sum.</returns>
    private static Expression SumS() => Expression.Subtract(X, Y);

    /// <summary>A fresh <c>y - x</c>, the opposite of <see cref="SumS"/>.</summary>
    /// <returns>The sum.</returns>
    private static Expression SumR() => Expression.Subtract(Y, X);

    /// <summary>A fresh <c>t = 2 * (x - y)</c>.</summary>
    /// <returns>The product.</returns>
    private static Expression T() => M(K(2), SumS());

    /// <summary>Asserts a fixed point of the simplification with the source's values.</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">Its simplification.</param>
    private static void AssertFixedWithSameValues(Expression source, Expression result)
    {
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(result, S(result)), $"{Text(result)} is not a fixed point");
        Delegate before = Expression.Lambda(source, Parameters).Compile();
        Delegate after = Expression.Lambda(result, Parameters).Compile();
        double[][] samples = [[0.5, 1.5, 2.5, -1.25, 4, 3], [3, -2, 0.75, 2, -0.5, -1], [-7, 0.125, 9, 1, 2.5, 2.5]];
        foreach (double[] sample in samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double p = (double)before.DynamicInvoke(arguments)!, r = (double)after.DynamicInvoke(arguments)!;
            Assert.AreNotEqual(ExpressionSimplifierSignEquivarianceTests.ValueAgreement.Different, ExpressionSimplifierSignEquivarianceTests.CompareValues(p, r, 1e-9), $"{Text(source)} -> {Text(result)}: {p} against {r}");
        }
    }

    /// <summary>The shapes of a signed chain: left-associated, right-associated and balanced.</summary>
    private enum Shape
    {
        Left,
        Right,
        Balanced,
    }

    /// <summary>
    /// Builds the signed chain <c>±e0 ± e1 ± …</c> (the first term added) in a shape, with the same net sign for every term: a
    /// grouping is subtracted when its first term's sign differs from the enclosing one.
    /// </summary>
    /// <param name="terms">The signed terms.</param>
    /// <param name="shape">The association.</param>
    /// <returns>The chain.</returns>
    private static Expression Chain(IReadOnlyList<(bool IsNegative, Expression Term)> terms, Shape shape)
    {
        Assert.IsFalse(terms[0].IsNegative);
        return Build(0, terms.Count);

        Expression Build(int start, int count)
        {
            if (count == 1) return terms[start].Term;
            int split = shape switch
            {
                Shape.Left => count - 1,
                Shape.Right => 1,
                _ => count / 2,
            };
            Expression left = Build(start, split), right = Build(start + split, count - split);
            return terms[start].IsNegative == terms[start + split].IsNegative ? Expression.Add(left, right) : Expression.Subtract(left, right);
        }
    }

    // ---------------------------------------------------------------- the relation

    /// <summary>Identical factors stay identical: <c>t + t</c> and <c>t - t</c> keep their historical results.</summary>
    [TestMethod]
    public void IdenticalFactors_AreRecognizedAsIdentical()
    {
        Expression t = T();
        foreach (Expression source in new[] { Expression.Add(t, t), Expression.Add(T(), T()), Expression.Subtract(t, t), Expression.Subtract(T(), T()) })
        {
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(source), S(source)), Text(source));
        }

        Assert.AreEqual("4 * ((0 - y) + x)", Text(S(Expression.Add(T(), T()))));
        Assert.AreEqual("0", Text(S(Expression.Subtract(T(), T()))));
    }

    /// <summary>Opposite sums are never equal for the comparer, raw or simplified: F3 never makes an opposition an equality.</summary>
    [TestMethod]
    public void OppositeFactors_AreNotOrdinarilyEqual()
    {
        Assert.IsFalse(ExpressionComparer.StructuralEqualsRaw(SumS(), SumR()));
        Assert.IsFalse(ExpressionComparer.Default.Equals(SumS(), SumR()));
        Assert.IsFalse(ExpressionComparer.Default.Equals(T(), M(K(2), SumR())));
        Assert.IsTrue(ExpressionComparer.Default.Equals(T(), T()));
    }

    /// <summary>
    /// Opposite factors merge with their orientation: the result carries the merged magnitude on the orientation in which it is
    /// positive, whatever member comes first.
    /// </summary>
    [TestMethod]
    public void OppositeFactors_AreRecognizedWithTheirOrientation()
    {
        Expression expected = S(M(K(2), SumR()));
        Assert.AreEqual("2 * ((0 - x) + y)", Text(expected));
        foreach (Expression source in new[]
        {
            Expression.Add(M(K(4), SumR()), M(K(2), SumS())),
            Expression.Add(M(K(2), SumS()), M(K(4), SumR())),
        })
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, once), $"{Text(source)} gave {Text(once)}");
            AssertFixedWithSameValues(source, once);
        }

        Expression positive = S(Expression.Add(M(K(4), SumS()), M(K(2), SumR())));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(S(M(K(2), SumS())), positive), Text(positive));
    }

    /// <summary>Products whose other factors or sums differ are never merged: different factors are not an opposition.</summary>
    [TestMethod]
    public void DifferentFactors_AreNotRecognizedAsOpposite()
    {
        Expression[] sources =
        [
            Expression.Add(M(A, SumS()), M(B, SumR())),
            Expression.Add(M(A, M(B, SumS())), M(C, M(B, SumR()))),
            Expression.Add(M(K(2), Expression.Add(SumS(), K(1))), M(K(4), Expression.Add(SumR(), K(1)))),
            Expression.Add(M(K(2), Expression.Subtract(X, A)), M(K(4), Expression.Subtract(Y, X))),
            Expression.Add(M(K(2), Expression.Add(X, Y)), M(K(4), Expression.Subtract(Y, X))),
        ];
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(source), once), $"{Text(source)} gave {Text(once)}");
        }
    }

    /// <summary>
    /// The relation itself, on raw sums (<see cref="ExpressionSimplifier.RelateSumFactorsForTesting"/>): identical, opposite and
    /// different sums, associations and orders, constants, repeated terms counted per occurrence, and the inadmissible sums (a
    /// <c>NaN</c>, two constants, a sum longer than the bound or deeper than the node cap), which are never an opposition.
    /// </summary>
    [TestMethod]
    public void SumRelation_IsSameOppositeOrDifferent()
    {
        static ExpressionSimplifier.SumRelation R(Expression left, Expression right) => ExpressionSimplifier.RelateSumFactorsForTesting(left, right);
        Expression Sub(Expression l, Expression r) => Expression.Subtract(l, r);
        Expression Add(Expression l, Expression r) => Expression.Add(l, r);

        Assert.AreEqual(ExpressionSimplifier.SumRelation.Same, R(SumS(), SumS()));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, R(SumS(), SumR()));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(SumS(), Expression.Subtract(X, A)));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(SumS(), Expression.Add(X, Y)));

        // Associations, orders and negations: a + (0 - b) + c against (0 - a) + b + (0 - c), and -(a - b) - c.
        Expression s = Add(Add(A, Sub(K(0), B)), C);
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, R(s, Add(Sub(K(0), A), Sub(B, C))));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, R(s, Sub(Expression.Negate(Sub(A, B)), C)));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Same, R(s, Sub(Add(C, A), B)));

        // Constants: opposite with the terms, never alone.
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, R(Add(SumS(), K(1)), Sub(SumR(), K(1))));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(Add(SumS(), K(1)), Add(SumR(), K(1))));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(SumS(), Add(SumR(), K(1))));
        ParameterExpression i = Expression.Parameter(typeof(int), "i"), j = Expression.Parameter(typeof(int), "j");
        Expression min = Expression.Constant(int.MinValue);
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, R(Add(Sub(i, j), min), Add(Sub(j, i), min)), "MinValue is its own opposite (modular)");

        // Repeated terms count per occurrence: x + x - y is not the opposite of -x + y + y.
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(Sub(Add(X, X), Y), Add(Add(Sub(K(0), X), Y), Y)));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, R(Sub(Add(X, X), Y), Add(Sub(Sub(K(0), X), X), Y)));

        // Inadmissible: NaN, two constants, a non-finite constant, beyond the term bound or the node cap.
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(Add(SumS(), K(double.NaN)), Sub(SumR(), K(double.NaN))));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(Add(Add(SumS(), K(1)), K(2)), Sub(Sub(SumR(), K(1)), K(2))));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(Add(SumS(), K(double.PositiveInfinity)), Sub(SumR(), K(double.PositiveInfinity))));
        ParameterExpression[] p = Enumerable.Range(0, 17).Select(index => Expression.Parameter(typeof(double), "p" + index)).ToArray();
        Expression seventeen = p.Skip(1).Aggregate((Expression)p[0], (sum, next) => Expression.Subtract(sum, next));
        Expression seventeenOpposite = p.Skip(1).Aggregate((Expression)Expression.Negate(p[0]), (sum, next) => Expression.Add(sum, next));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(seventeen, seventeenOpposite));
        Expression sixteen = p.Take(16).Skip(1).Aggregate((Expression)p[0], (sum, next) => Expression.Subtract(sum, next));
        Expression sixteenOpposite = p.Take(16).Skip(1).Aggregate((Expression)Expression.Negate(p[0]), (sum, next) => Expression.Add(sum, next));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, R(sixteen, sixteenOpposite));
        Expression deep = Y;
        for (int index = 0; index < 200; index++) deep = Expression.Negate(deep);
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Different, R(Sub(X, deep), SumR()), "200 negations exceed the node cap");
        Expression shallow = Expression.Negate(Expression.Negate(Y));
        Assert.AreEqual(ExpressionSimplifier.SumRelation.Opposite, R(Sub(X, shallow), SumR()));
    }

    // ---------------------------------------------------------------- cancellations and multiplicities

    /// <summary>Opposite factors cancel in an addition: <c>t + u = 0</c>, <c>2*(x-y) + 2*(y-x) = 0</c>.</summary>
    [TestMethod]
    public void OppositeFactors_CancelInAddition()
    {
        Assert.AreEqual("0", Text(S(Expression.Add(T(), M(K(2), SumR())))));
        Expression shared = M(K(3), SumS());
        Expression opposite = M(K(3), SumR());
        Assert.AreEqual("q", Text(S(Expression.Add(Expression.Add(Q, shared), opposite))));
        Assert.AreEqual("q", Text(S(Expression.Add(Q, Expression.Add(opposite, shared)))));
    }

    /// <summary>
    /// Opposite factors do not cancel in a subtraction: <c>S - (-S) = 2*S</c>, never <c>0</c>; F orients the subtracted product, so the
    /// two terms are then identical and keep the historical merge (<c>t - u</c> is a pre-existing two-call form, unchanged).
    /// </summary>
    [TestMethod]
    public void OppositeFactors_DoNotCancelInSubtraction()
    {
        Expression source = Expression.Subtract(T(), M(K(2), SumR()));
        Expression once = S(source);
        Assert.AreNotEqual("0", Text(once));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(source), once));
        Assert.AreEqual("4 * ((0 - y) + x)", Text(S(once)));

        Expression mixed = Expression.Subtract(M(K(2), SumS()), M(K(3), SumR()));
        Assert.AreEqual("5 * ((0 - y) + x)", Text(S(mixed)));
        AssertFixedWithSameValues(mixed, S(mixed));
    }

    /// <summary>The numeric coefficients of the occurrences are summed with their signs.</summary>
    [TestMethod]
    public void OppositeFactors_MergeNumericCoefficients()
    {
        (Expression Source, string Expected)[] cases =
        [
            (Expression.Add(M(K(4), SumR()), M(K(2), SumS())), "2 * ((0 - x) + y)"),
            (Expression.Add(Expression.Add(M(K(2), SumS()), M(K(2), SumR())), M(K(3), SumS())), "3 * ((0 - y) + x)"),
            (Expression.Add(M(A, SumS()), M(K(2), M(A, SumR()))), "a * ((0 - x) + y)"),
            (Expression.Add(M(K(2), Expression.Add(SumS(), K(1))), M(K(4), Expression.Subtract(SumR(), K(1)))), "2 * (-1 + ((0 - x) + y))"),
            (Expression.Add(Q, Expression.Add(M(K(2.5), SumS()), M(K(0.5), SumR()))), "q + (2 * ((0 - y) + x))"),
        ];
        foreach ((Expression source, string expected) in cases)
        {
            Expression once = S(source);
            Assert.AreEqual(expected, Text(once), Text(source));
            AssertFixedWithSameValues(source, once);
        }
    }

    /// <summary>
    /// A merge that would leave the sum alone (a merged magnitude of <c>1</c> and no other factor) keeps the group: the enclosing
    /// level would collect the sum into its terms and a later level could no longer relate it, a result depending on the
    /// association. The three associations of <c>2s + 3r + 2s</c> give the same result.
    /// </summary>
    [TestMethod]
    public void UnitMerges_KeepTheGroupWhateverTheAssociation()
    {
        Expression twoS = M(K(2), SumS()), threeR = M(K(3), SumR());
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(Expression.Add(twoS, threeR)), S(Expression.Add(twoS, threeR))));
        Expression[] associations =
        [
            Expression.Add(Expression.Add(M(K(2), SumS()), M(K(3), SumR())), M(K(2), SumS())),
            Expression.Add(M(K(2), SumS()), Expression.Add(M(K(3), SumR()), M(K(2), SumS()))),
            Expression.Add(Expression.Add(M(K(2), SumS()), M(K(2), SumS())), M(K(3), SumR())),
        ];
        Expression first = S(associations[0]);
        foreach (Expression source in associations)
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(first, once), $"{Text(source)} gave {Text(once)}, {Text(first)} expected");
            AssertFixedWithSameValues(source, once);
        }
    }

    /// <summary>
    /// The multiplicities count per occurrence, shared references and copies alike: <c>2S + 2R + 2R</c> is <c>2R</c>, and three
    /// opposite occurrences against two do not all cancel.
    /// </summary>
    [TestMethod]
    public void OppositeFactors_PreserveMultiplicities()
    {
        Expression s2 = M(K(2), SumS()), r2 = M(K(2), SumR());
        Expression expected = S(M(K(2), SumR()));
        foreach (Expression source in new[]
        {
            Expression.Add(Expression.Add(Expression.Add(Q, s2), r2), r2),
            Expression.Add(Expression.Add(Expression.Add(Q, M(K(2), SumS())), M(K(2), SumR())), M(K(2), SumR())),
        })
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(S(Expression.Add(Q, expected)), once), $"{Text(source)} gave {Text(once)}");
            AssertFixedWithSameValues(source, once);
        }

        Expression five = Expression.Add(Expression.Add(Expression.Add(Expression.Add(Q, s2), s2), r2), Expression.Add(r2, r2));
        Expression fiveOnce = S(five);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(S(Expression.Add(Q, M(K(2), SumR()))), fiveOnce), Text(fiveOnce));
    }

    /// <summary>
    /// The partial cancellations of #728 and the three F2 regressions, with shared references and copies, in the three shapes:
    /// every chain gives the structure of its reduced chain.
    /// </summary>
    [TestMethod]
    public void OppositeFactors_AreIndependentOfAssociation()
    {
        (bool[] Signs, Expression Expected)[] families =
        [
            ([false, false, true, true], Expression.Subtract(Q, T())),
            ([false, false, false, true], Expression.Add(Q, T())),
            ([false, false, true, false, true], Q),
            ([false, true, true, false], Expression.Subtract(Q, T())),
            ([false, true, true, true, false, false], Expression.Subtract(Q, T())),
        ];
        foreach ((bool[] signs, Expression reduced) in families)
        {
            Expression expected = S(reduced);
            Expression shared = T();
            foreach (bool share in new[] { true, false })
            {
                var terms = new List<(bool, Expression)> { (false, Q) };
                for (int index = 1; index < signs.Length; index++) terms.Add((signs[index], share ? shared : T()));
                foreach (Shape shape in Enum.GetValues<Shape>())
                {
                    Expression source = Chain(terms, shape);
                    Expression once = S(source);
                    if (shape == Shape.Right && signs.Length == 4 && signs[2] && signs[3])
                    {
                        // q + (t - (t + t)): the binary factoring of t - 4 * (x - y) folds a negative coefficient, -2 * (x - y), a
                        // lone product F3 has no partner for. Pre-existing and identical with F3 off (§27.9).
                        Assert.AreEqual("q + (-2 * ((0 - y) + x))", Text(once));
                        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(source), once));
                        AssertFixedWithSameValues(source, once);
                        continue;
                    }

                    Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, once), $"{shape} {(share ? "shared" : "copies")} {Text(source)} gave {Text(once)}, {Text(expected)} expected");
                    AssertFixedWithSameValues(source, once);
                }
            }
        }
    }

    /// <summary>A group oriented by a level and met again by a later level, then negated as a whole: one structure.</summary>
    [TestMethod]
    public void OppositeSharedFactors_PreserveOccurrenceCounts()
    {
        Expression t = T();
        Expression expected = S(Expression.Subtract(Q, t));
        Expression[] sources =
        [
            Expression.Add(Expression.Subtract(Expression.Subtract(Q, t), t), t),
            Expression.Add(Expression.Subtract(Q, Expression.Add(t, t)), t),
            Expression.Subtract(Expression.Add(Q, t), Expression.Add(t, t)),
            Expression.Add(Expression.Subtract(Q, Expression.Add(t, t)), M(K(2), SumR())),
        ];
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, S(sources[0])));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, S(sources[1])));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, S(sources[2])));
        Assert.AreEqual("q + (6 * ((0 - x) + y))", Text(S(sources[3])));
        foreach (Expression source in sources) AssertFixedWithSameValues(source, S(source));
    }

    /// <summary>
    /// Bound parameters: the three regressions inside a lambda give the lambda of <c>q - t</c>; a sum over a bound parameter and a
    /// sum over a free parameter of the same name are different factors.
    /// </summary>
    [TestMethod]
    public void OppositeFactorRecognition_RespectsLexicalScopes()
    {
        ParameterExpression bx = Expression.Parameter(typeof(double), "x");
        Expression t = M(K(2), Expression.Subtract(bx, Y));
        Expression expected = S(Expression.Lambda(Expression.Subtract(Q, t), bx));
        foreach (Expression body in new[]
        {
            Expression.Add(Expression.Subtract(Expression.Subtract(Q, t), t), t),
            Expression.Add(Expression.Subtract(Q, Expression.Add(t, t)), t),
            Expression.Subtract(Expression.Add(Q, t), Expression.Add(t, t)),
        })
        {
            Expression once = S(Expression.Lambda(body, bx));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(expected, once), Text(once));
        }

        // x bound against x free: not the same factor, nothing merges.
        Expression mixedScopes = Expression.Lambda(Expression.Add(M(K(2), Expression.Subtract(bx, Y)), M(K(4), Expression.Subtract(Y, X))), bx);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(mixedScopes), S(mixedScopes)));
    }

    /// <summary>
    /// The integral types are modular: <c>MinValue * S + MinValue * (-S)</c> cancels, a merged coefficient whose magnitude is not
    /// representable (<c>int.MinValue</c>) keeps the group, and every result has the values of the source, overflows included.
    /// </summary>
    [TestMethod]
    public void OppositeFactorRecognition_HandlesMinimumIntegers()
    {
        ParameterExpression x = Expression.Parameter(typeof(int), "x"), y = Expression.Parameter(typeof(int), "y"), q = Expression.Parameter(typeof(int), "q");
        Expression Ks(int value) => Expression.Constant(value);
        Expression s = Expression.Subtract(x, y), r = Expression.Subtract(y, x);
        Expression[] sources =
        [
            Expression.Add(q, Expression.Add(M(Ks(int.MinValue), s), M(Ks(int.MinValue), Expression.Subtract(y, x)))),
            Expression.Add(q, Expression.Add(M(Ks(int.MinValue), s), M(Ks(2), r))),
            Expression.Add(q, Expression.Add(M(Ks(int.MinValue + 1), s), M(Ks(1), r))),
            Expression.Add(q, Expression.Add(M(Ks(int.MaxValue), s), M(Ks(int.MaxValue), r))),
            Expression.Add(q, Expression.Add(M(Ks(3), s), M(Ks(5), r))),
        ];
        Assert.AreEqual("q", Text(S(sources[0])));
        Assert.AreEqual("q", Text(S(sources[3])));
        Assert.AreEqual("q + (2 * ((0 - x) + y))", Text(S(sources[4])));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(sources[2]), S(sources[2])), "a merged MinValue keeps the group");
        int[][] samples = [[1, 2, 3], [int.MaxValue, int.MinValue, 7], [-5, 1_000_000, -2_000_000], [int.MinValue, 0, int.MaxValue]];
        foreach (Expression source in sources)
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), Text(once));
            var before = Expression.Lambda<Func<int, int, int, int>>(source, q, x, y).Compile();
            var after = Expression.Lambda<Func<int, int, int, int>>(once, q, x, y).Compile();
            foreach (int[] sample in samples) Assert.AreEqual(before(sample[0], sample[1], sample[2]), after(sample[0], sample[1], sample[2]), $"{Text(source)} -> {Text(once)}");
        }
    }

    /// <summary>
    /// The operands outside the domain keep the historical result: two sum factors, a quotient or a power of the sum, a checked sum,
    /// a decimal, an unsigned or a nullable sum, a non-finite coefficient or term, a sum longer than the bound.
    /// </summary>
    [TestMethod]
    public void OppositeFactorRecognition_RejectsUnsafeOperands()
    {
        var sources = new List<Expression>
        {
            Expression.Add(M(SumS(), Expression.Subtract(A, B)), M(SumR(), Expression.Subtract(B, A))),
            Expression.Add(Expression.Divide(T(), A), Expression.Divide(M(K(4), SumR()), A)),
            Expression.Add(M(K(2), Expression.Power(SumS(), K(2))), M(K(4), Expression.Power(SumR(), K(2)))),
            Expression.Add(M(K(2), Expression.SubtractChecked(X, Y)), M(K(4), Expression.SubtractChecked(Y, X))),
            Expression.Add(M(K(double.PositiveInfinity), SumS()), M(K(4), SumR())),
            Expression.Add(M(K(2), Expression.Add(SumS(), K(double.NaN))), M(K(4), Expression.Subtract(SumR(), K(double.NaN)))),
        };

        ParameterExpression dx = Expression.Parameter(typeof(decimal), "x"), dy = Expression.Parameter(typeof(decimal), "y");
        sources.Add(Expression.Add(M(Expression.Constant(2m), Expression.Subtract(dx, dy)), M(Expression.Constant(4m), Expression.Subtract(dy, dx))));
        ParameterExpression ux = Expression.Parameter(typeof(uint), "x"), uy = Expression.Parameter(typeof(uint), "y");
        sources.Add(Expression.Add(M(Expression.Constant(2u), Expression.Subtract(ux, uy)), M(Expression.Constant(4u), Expression.Subtract(uy, ux))));
        ParameterExpression nx = Expression.Parameter(typeof(int?), "x"), ny = Expression.Parameter(typeof(int?), "y");
        sources.Add(Expression.Add(M(Expression.Constant(2, typeof(int?)), Expression.Subtract(nx, ny)), M(Expression.Constant(4, typeof(int?)), Expression.Subtract(ny, nx))));

        // Seventeen terms: beyond OppositeSumTerms.
        ParameterExpression[] p = Enumerable.Range(0, 17).Select(index => Expression.Parameter(typeof(double), "p" + index)).ToArray();
        Expression longSum = p.Skip(1).Aggregate((Expression)p[0], (sum, next) => Expression.Subtract(sum, next));
        Expression longOpposite = p.Skip(1).Aggregate((Expression)Expression.Negate(p[0]), (sum, next) => Expression.Add(sum, next));
        sources.Add(Expression.Add(M(K(2), longSum), M(K(4), longOpposite)));

        foreach (Expression source in sources)
        {
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Off(source), S(source)), $"{Text(source)}: {Text(S(source))} against {Text(Off(source))}");
        }

        // Sixteen terms are within the bound.
        Expression sixteen = p.Take(16).Skip(1).Aggregate((Expression)p[0], (sum, next) => Expression.Subtract(sum, next));
        Expression sixteenOpposite = p.Take(16).Skip(1).Aggregate((Expression)Expression.Negate(p[0]), (sum, next) => Expression.Add(sum, next));
        Expression merged = S(Expression.Add(Q, Expression.Add(M(K(2), sixteen), M(K(4), sixteenOpposite))));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(S(Expression.Add(Q, M(K(2), sixteenOpposite))), merged), Text(merged));
    }

    /// <summary>
    /// The analysis is bounded: many products of distinct sums with no partner compare with at most
    /// <see cref="ExpressionSimplifier.OppositeFactorGroups"/> groups each, and a group of many opposite occurrences is merged in one
    /// canonicalization.
    /// </summary>
    [TestMethod]
    public void OppositeFactorRecognition_IsResourceBounded()
    {
        const int Count = 64;
        ParameterExpression[] p = Enumerable.Range(0, Count).Select(index => Expression.Parameter(typeof(double), "p" + index)).ToArray();
        Expression distinct = Q;
        for (int index = 0; index < Count; index++) distinct = Expression.Add(distinct, M(K(2), Expression.Subtract(p[index], Y)));

        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            S(distinct);
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }

        Assert.AreEqual(0, statistics.OppositeFactorMerges);
        Assert.IsTrue(statistics.OppositeFactorComparisons <= (long)ExpressionSimplifier.OppositeFactorGroups * Count * Count, statistics.OppositeFactorComparisons.ToString());

        // Many occurrences of one logical factor, half of them opposite, shared: they cancel, the comparisons stay linear per level.
        Expression t = T(), u = M(K(2), SumR());
        Expression chain = Q;
        for (int index = 0; index < Count; index++) chain = Expression.Add(chain, index % 2 == 0 ? t : u);
        statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            Assert.AreEqual("q", Text(S(chain)));
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }

        Assert.IsTrue(statistics.OppositeFactorComparisons <= 4L * Count * ExpressionSimplifier.OppositeFactorGroups, statistics.OppositeFactorComparisons.ToString());
    }

    /// <summary>The switch is per thread: another thread keeps F3 while this one runs the engine of <c>master</c>.</summary>
    [TestMethod]
    public void OppositeFactorRecognition_IsThreadIsolated()
    {
        Expression source = Expression.Add(Expression.Subtract(Expression.Subtract(Q, T()), T()), T());
        Expression merged = S(Expression.Subtract(Q, T()));
        using var ready = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        Expression? other = null;
        var thread = new Thread(() =>
        {
            ready.Wait();
            other = S(source);
            done.Set();
        });
        thread.Start();
        ExpressionSimplifier.OppositeFactorRecognitionDisabled = true;
        try
        {
            ready.Set();
            Assert.AreEqual("q + ((2 * ((0 - y) + x)) + (4 * ((0 - x) + y)))", Text(S(source)));
            Assert.IsTrue(done.Wait(TimeSpan.FromSeconds(30)));
        }
        finally
        {
            ExpressionSimplifier.OppositeFactorRecognitionDisabled = false;
        }

        thread.Join();
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(merged, other!));
        Assert.IsFalse(ExpressionSimplifier.OppositeFactorRecognitionDisabled);

        Expression[] results = new Expression[8];
        Parallel.For(0, results.Length, index => results[index] = S(source));
        foreach (Expression result in results) Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(merged, result));
    }

    /// <summary>
    /// The switch restores the engine of <c>master</c> <c>7ac4a329</c> exactly, and the merge never happens inside a simplification
    /// the comparer makes for a factor probe (diff#3627 keeps its historical first result).
    /// </summary>
    [TestMethod]
    public void Switch_RestoresTheBaseline()
    {
        Expression source = Expression.Add(M(K(4), SumR()), M(K(2), SumS()));
        Assert.AreEqual("(2 * ((0 - y) + x)) + (4 * ((0 - x) + y))", Text(Off(source)));
        Assert.AreEqual("2 * ((0 - x) + y)", Text(S(source)));
    }
}
