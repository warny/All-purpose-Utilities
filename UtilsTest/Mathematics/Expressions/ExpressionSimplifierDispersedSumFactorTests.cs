using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission M2 — FACTORING-COMPLETENESS, phases E and G (<c>docs/expressions/SimplifierFlatten.md</c> §43): a composite term <c>k * S</c>
/// whose sum <c>S</c> has its terms dispersed in the chain, one exact ratio for all, gathers them: <c>x + (y + a*(x + y))</c> gives
/// <c>(1 + a) * (x + y)</c> whatever the grouping (O4), <c>(x + y)*a - (x + y)</c> gives <c>(-1 + a) * (x + y)</c> (O5), and the result
/// of the global factoring of <c>a*x + a*y + x + y</c> is finished alike (G6). The composite terms of one sum merge their coefficients.
/// Every result is a fixed point and evaluates like its source; the switch, the observable calls and the inexact ratios keep the
/// historical result.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierDispersedSumFactorTests
{
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression[] Variables = [X, Y, Z, A, B];
    private static readonly MethodInfo Sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;

    /// <summary>The number of calls of <see cref="Observed"/> since the last reset.</summary>
    [ThreadStatic]
    private static int t_observedCalls;

    /// <summary>A user method whose calls are observable: never factorable, never merged.</summary>
    /// <param name="value">The argument.</param>
    /// <returns>The argument.</returns>
    public static double Observed(double value)
    {
        t_observedCalls++;
        return value;
    }

    /// <summary>A constant of <see cref="double"/>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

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

    /// <summary>A product.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    private static Expression M(Expression left, Expression right) => Expression.Multiply(left, right);

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The simplified expression.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>Simplifies with the recognition switched off.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The historical result.</returns>
    private static Expression Historical(Expression source)
    {
        ExpressionSimplifier.CompositeGroupRecognitionDisabled = true;
        try
        {
            return S(source);
        }
        finally
        {
            ExpressionSimplifier.CompositeGroupRecognitionDisabled = false;
        }
    }

    /// <summary>
    /// Asserts that one call gives <paramref name="expected"/>, a structural fixed point, which evaluates like the source within a relative
    /// 1e-12 (the distributive identity is within the reassociation latitude of the symbolic contract).
    /// </summary>
    /// <param name="source">The source over <see cref="Variables"/>.</param>
    /// <param name="expected">The expected text.</param>
    private static void AssertOneCall(Expression source, string expected)
    {
        Expression once = S(source);
        Assert.AreEqual(expected, Text(once), Text(source));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"Not a fixed point: {Text(once)}");
        AssertSameValues(source, once);
    }

    /// <summary>Asserts that <paramref name="once"/> evaluates like <paramref name="source"/> on a few samples.</summary>
    /// <param name="source">The source over <see cref="Variables"/>.</param>
    /// <param name="once">Its simplified form.</param>
    private static void AssertSameValues(Expression source, Expression once)
    {
        Delegate left = Expression.Lambda(source, Variables).Compile();
        Delegate right = Expression.Lambda(once, Variables).Compile();
        foreach (object[] sample in new[] { new object[] { 0.3, 2.0, -1.5, 0.75, 4.0 }, new object[] { -1.2, 0.5, 3.0, -2.0, 0.125 }, new object[] { 2.9, -4.0, 0.25, 1.5, -3.0 } })
        {
            double expectedValue = (double)left.DynamicInvoke(sample)!, actual = (double)right.DynamicInvoke(sample)!;
            Assert.IsTrue(Math.Abs(expectedValue - actual) <= 1e-12 * Math.Max(1, Math.Abs(expectedValue)), $"{Text(source)}: {expectedValue} vs {actual}");
        }
    }

    /// <summary>
    /// O4: every grouping of <c>x</c>, <c>y</c> and <c>a*(x + y)</c> gives <c>(1 + a) * (x + y)</c> in one call, the levels having seen
    /// only <c>x + (y + a*(x + y))</c> or <c>(x + a*(x + y)) + y</c>.
    /// </summary>
    [TestMethod]
    public void EveryGrouping_GathersTheSumFactor()
    {
        Expression composite = M(A, Add(X, Y));
        var sources = new List<Expression>
        {
            Add(X, Add(Y, composite)), Add(Add(X, Y), composite), Add(Add(X, composite), Y), Add(X, Add(composite, Y)),
            Add(composite, Add(Y, X)), Add(Add(composite, X), Y), Add(Y, Add(X, composite)),
        };
        foreach (Expression source in sources) AssertOneCall(source, "(1 + a) * (x + y)");

        // Another term alongside stays outside the sum factor.
        AssertOneCall(Add(X, Add(Y, Add(composite, B))), "b + ((1 + a) * (x + y))");

        // A common ratio other than 1, and a constant term of the sum.
        AssertOneCall(Add(M(K(3), X), Add(M(K(3), Y), composite)), "(3 + a) * (x + y)");
        AssertOneCall(Add(X, Add(K(1), M(A, Add(X, K(1))))), "(1 + a) * (1 + x)");

        // A factorable call among the terms of the sum.
        Expression sin = Expression.Call(Sin, Z);
        AssertOneCall(Add(X, Add(sin, M(A, Add(X, sin)))), "(1 + a) * (x + Math.Sin(z))");
    }

    /// <summary>O5: a subtracted sum factor gives the negative ratio, whatever the side of the sum in the product.</summary>
    [TestMethod]
    public void SubtractedTerms_GiveTheNegativeRatio()
    {
        AssertOneCall(Sub(M(Add(X, Y), A), Add(X, Y)), "(-1 + a) * (x + y)");
        AssertOneCall(Sub(Sub(M(A, Add(X, Y)), X), Y), "(-1 + a) * (x + y)");
        AssertOneCall(Add(Sub(K(0), X), Add(Sub(K(0), Y), M(Z, Add(X, Y)))), "(-1 + z) * (x + y)");
    }

    /// <summary>
    /// G6: the global factoring of <c>a*x + a*y + x + y</c> extracts <c>a</c> from two terms; the sum factor left with the other two is
    /// gathered in the same call. The composite terms of one sum merge their coefficients (<c>b*x + b*y + 2*x + 2*y</c>).
    /// </summary>
    [TestMethod]
    public void GlobalFactoring_IsFinished()
    {
        AssertOneCall(Add(Add(Add(M(A, X), M(A, Y)), X), Y), "(1 + a) * (x + y)");
        AssertOneCall(Add(Add(Add(X, Y), M(A, X)), M(A, Y)), "(1 + a) * (x + y)");
        AssertOneCall(Add(Add(Add(Add(M(A, X), M(A, Y)), X), Y), Z), "z + ((1 + a) * (x + y))");
        AssertOneCall(Add(Add(Add(M(B, X), M(B, Y)), M(K(2), X)), M(K(2), Y)), "(2 + b) * (x + y)");

        // Two sum factors sharing a term: the first one in the canonical order takes it (greedy, deterministic).
        Expression shared = Add(Add(Add(Add(X, Y), Z), M(A, Add(X, Y))), M(B, Add(Y, Z)));
        AssertOneCall(shared, "z + ((b * (y + z)) + ((1 + a) * (x + y)))");
    }

    /// <summary>
    /// The two cases of the stability campaign the first version of E left multi-pass, each a fixed point after one call: nested#671, two
    /// composite terms of one sum whose merged coefficient has a common factor (<c>x*S + 2*x²*S</c> gives <c>x * (S * (1 + 2*x))</c>, the
    /// coefficient factored and the product in canonical order), and gen#1142 bound, a factored coefficient holding the dispersed terms of
    /// a sum with the ratio <c>-1</c> (<c>z * (-10 - x + y*(10 + x))</c> gives <c>z * ((-1 + y) * (10 + x))</c>).
    /// </summary>
    [TestMethod]
    public void CampaignCases_AreFixedPointsInOneCall()
    {
        Expression s = Add(K(-3), Add(Sub(K(0), X), Y));
        AssertOneCall(Add(M(X, s), M(M(K(2), Expression.Power(X, K(2))), s)), "x * ((-3 + ((0 - x) + y)) * (1 + (2 * x)))");

        Expression body = Add(M(Z, Add(M(K(10), K(-1)), Expression.Negate(X))), M(Expression.Negate(M(Y, Z)), Add(M(K(10), K(-1)), Expression.Negate(X))));
        LambdaExpression bound = Expression.Lambda(body, Z, X, Y);
        Expression once = S(bound);
        Assert.AreEqual("(z, x, y) => z * ((-1 + y) * (10 + x))", Text(once));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"Not a fixed point: {Text(once)}");
        AssertSameValues(body, ((LambdaExpression)once).Body);
    }

    /// <summary>
    /// Review R8 of #745: the reduction of the KM sub-sum guard, through K, on coefficients whose sum the merge of the monomials or the
    /// pair of coefficients alters (<c>z*(a + b + a) + z*(y*(a + b))</c>: the merged <c>2*a + b</c> holds no <c>a + b</c> any more, E
    /// recognizes nothing). Every case gives in one call a fixed point no larger than the fixed point the guard kept (recognition switched
    /// off, the guard refusing), and computes the source's values: lifting the guard loses no factoring the historical engine kept.
    /// </summary>
    [TestMethod]
    public void SpineSubSumReduction_LosesNoFactoringOfTheGuard()
    {
        Expression sum = Add(A, B), composite = M(Y, sum);
        foreach (Expression source in new[]
        {
            Add(M(Z, Add(sum, A)), M(Z, composite)),
            Add(M(Z, sum), M(Z, Add(A, composite))),
            Add(M(Z, sum), M(Z, Add(composite, A))),
            Add(M(Z, Add(sum, B)), M(Z, Add(A, composite))),
            Add(M(Z, Add(M(K(2), A), M(K(2), B))), M(Z, composite)),
            Add(M(Z, Add(Sub(A, A), B)), M(Z, composite)),
            Add(M(Z, Add(sum, X)), M(Z, composite)),
            Add(M(Z, sum), M(Z, Add(composite, composite))),
        })
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"{Text(source)}: not a fixed point: {Text(once)}");
            Expression guarded = Historical(source);
            for (int call = 0; call < 4; call++) guarded = Historical(guarded);
            Assert.IsTrue(CountNodes(once) <= CountNodes(guarded), $"{Text(source)}: {Text(once)} against {Text(guarded)}");
            AssertSameValues(source, once);
        }

        // The case of the review: the merged sum has no sum factor; the guarded engine reaches the same form after two calls.
        Expression review = Add(M(Z, sum), M(Z, Add(A, composite)));
        Assert.AreEqual("z * (b + ((2 * a) + (y * (a + b))))", Text(S(review)));
        Assert.AreEqual(Text(S(review)), Text(Historical(Historical(review))));
    }

    /// <summary>Counts the nodes of a tree.</summary>
    /// <param name="expression">The tree.</param>
    /// <returns>Its node count (a call counts its arguments).</returns>
    private static int CountNodes(Expression expression) => expression switch
    {
        BinaryExpression binary => 1 + CountNodes(binary.Left) + CountNodes(binary.Right),
        UnaryExpression unary => 1 + CountNodes(unary.Operand),
        MethodCallExpression call => 1 + call.Arguments.Sum(CountNodes),
        _ => 1,
    };

    /// <summary>
    /// Review R4, the reduction of the KM sub-sum guard: a factored coefficient holding a sub-sum <c>a + b</c> and a composite term
    /// <c>y * (a + b)</c> was kept as the historical node, gathered by the next call; E now recognizes the sum once the canonicalization
    /// flattened it, so the second call's fixed point comes in one call. A sum E does not recognize (nine terms) keeps the guard and the
    /// historical result; with the recognition switched off the guard refuses as before.
    /// </summary>
    [TestMethod]
    public void SpineSubSum_IsAdmittedWhenERecognizesIt()
    {
        Expression sum = Add(A, B);
        AssertOneCall(Add(M(K(2), sum), Add(M(K(2), Z), M(K(2), M(Y, sum)))), "2 * (z + ((1 + y) * (a + b)))");
        AssertOneCall(Add(M(K(2), sum), Add(M(K(2), Add(A, X)), M(K(2), M(Y, sum)))), "2 * (b + (x + ((2 * a) + (y * (a + b)))))");

        Expression historical = Historical(Add(M(K(2), sum), Add(M(K(2), Z), M(K(2), M(Y, sum)))));
        Assert.AreEqual("2 * ((a + b) + (z + (y * (a + b))))", Text(historical));

        // Nine terms: past the sums E recognizes, the guard keeps the coefficient as before.
        ParameterExpression[] terms = new ParameterExpression[9];
        for (int index = 0; index < terms.Length; index++) terms[index] = Expression.Parameter(typeof(double), "a" + (index + 1));
        Expression Long()
        {
            Expression result = terms[0];
            for (int index = 1; index < terms.Length; index++) result = Add(result, terms[index]);
            return result;
        }

        Expression longSource = Add(M(K(2), Long()), Add(M(K(2), Z), M(K(2), M(Y, Long()))));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(S(longSource), Historical(longSource)), Text(S(longSource)));
    }

    /// <summary>The switch restores the historical results, every one a fixed point already.</summary>
    [TestMethod]
    public void Switch_RestoresTheHistoricalResult()
    {
        Assert.AreEqual("x + (y + (a * (x + y)))", Text(Historical(Add(X, Add(Y, M(A, Add(X, Y)))))));
        Assert.AreEqual("(0 - x) + ((0 - y) + (a * (x + y)))", Text(Historical(Sub(M(Add(X, Y), A), Add(X, Y)))));
        Assert.AreEqual("x + (y + (a * (x + y)))", Text(Historical(Add(Add(Add(M(A, X), M(A, Y)), X), Y))));
    }

    /// <summary>
    /// A sum holding an observable call is never gathered (its evaluations are kept, the method is not called by the simplification); terms
    /// whose ratios differ, or a sum term missing from the chain, keep the historical result.
    /// </summary>
    [TestMethod]
    public void OutsideTheDomain_NothingChanges()
    {
        Expression observed = Expression.Call(typeof(ExpressionSimplifierDispersedSumFactorTests).GetMethod(nameof(Observed))!, Y);
        foreach (Expression source in new[]
        {
            Add(X, Add(observed, M(A, Add(X, observed)))),
            Add(M(X, Add(observed, K(1))), M(Z, Add(observed, K(1)))),
            Add(M(K(2), X), Add(M(K(3), Y), M(A, Add(X, Y)))),
            Add(X, Add(Z, M(A, Add(X, Y)))),
        })
        {
            t_observedCalls = 0;
            Expression once = S(source);
            Assert.AreEqual(0, t_observedCalls, "the simplification called user code: " + Text(source));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Historical(source), once), $"{Text(source)}: {Text(once)} against {Text(Historical(source))}");
        }
    }

    /// <summary>
    /// The ratio must be exact for every term: with <c>S = 49*x + y</c> and the terms <c>x</c> and <c>(1/49)*y</c>, the ratio of <c>y</c> is
    /// <c>1/49</c>, but <c>(1/49) * 49</c> is not <c>1</c> in <see cref="double"/>, so <c>x</c> is not <c>(1/49) * (49*x)</c> bit for bit and the
    /// sum is not gathered. The historical result is kept.
    /// </summary>
    [TestMethod]
    public void InexactRatios_AreNotGathered()
    {
#pragma warning disable MSTEST0032 // Checks the arithmetic premise of the test.
        Assert.AreNotEqual(1.0, 1.0 / 49 * 49);
#pragma warning restore MSTEST0032
        Expression source = Add(X, Add(M(K(1.0 / 49), Y), M(A, Add(M(K(49), X), Y))));
        Expression once = S(source);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Historical(source), once), $"{Text(once)} against {Text(Historical(source))}");
    }

    /// <summary>
    /// The comparer's simplifications keep the historical result, as the binary finishing does: inside them the dispersed sum is not
    /// gathered, so the comparer's forms of <c>x + (y + a*(x + y))</c> and <c>(1 + a) * (x + y)</c> stay distinct, as on the engine of
    /// <c>master</c>, while the simplification of the first gives the second.
    /// </summary>
    [TestMethod]
    public void ComparerSimplifications_KeepTheHistoricalForm()
    {
        Expression source = Add(X, Add(Y, M(A, Add(X, Y))));
        Expression gathered = M(Add(K(1), A), Add(X, Y));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(gathered, S(source)), Text(S(source)));
        bool historical = false;
        ExpressionSimplifier.CompositeGroupRecognitionDisabled = true;
        try
        {
            historical = ExpressionComparer.Default.Equals(source, gathered);
        }
        finally
        {
            ExpressionSimplifier.CompositeGroupRecognitionDisabled = false;
        }

        Assert.AreEqual(historical, ExpressionComparer.Default.Equals(source, gathered));
    }
    /// <summary>
    /// An extension node the engine never reads: the operation holding it can reach user code (category <c>OpaqueNode</c>), so every
    /// mechanism guarded by <c>UserCodeReachable</c> stays off in it.
    /// </summary>
    private sealed class OpaqueNode : Expression
    {
        /// <inheritdoc />
        public override ExpressionType NodeType => ExpressionType.Extension;

        /// <inheritdoc />
        public override Type Type => typeof(double);

        /// <inheritdoc />
        public override bool CanReduce => false;
    }

    /// <summary>
    /// Never while user code is reachable in the operation (the guard of DUAL, OCE-I and SIGN-P3): a chain whose sum factor is dispersed,
    /// beside an extension node elsewhere in the tree, keeps the historical result; without the node the sum is gathered.
    /// </summary>
    [TestMethod]
    public void ReachableUserCode_KeepsTheHistoricalResult()
    {
        Expression chain = Add(X, Add(Y, M(A, Add(X, Y))));
        AssertOneCall(Add(Z, chain), "z + ((1 + a) * (x + y))");
        foreach (Expression source in new[] { Add(new OpaqueNode(), chain), M(new OpaqueNode(), chain), Add(chain, M(K(2), new OpaqueNode())) })
        {
            Expression once = S(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Historical(source), once), $"{Text(source)}: {Text(once)} against {Text(Historical(source))}");
        }
    }

    /// <summary>
    /// The bounded collection of E never walks more than <c>4 * maximum</c> nodes: a chain of two terms under seventy negations is refused
    /// for sixteen terms at most, while the same chain under three negations is collected. Called directly: the levels remove the double
    /// negations before E reads a chain, so the cap is a resource bound the public simplification does not reach.
    /// </summary>
    [TestMethod]
    public void BoundedCollection_ChargesEveryNode()
    {
        MethodInfo collect = typeof(ExpressionSimplifier).GetMethod("TryCollectBoundedAdditiveTerms", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool Collect(int negations)
        {
            Expression term = X;
            for (int index = 0; index < negations; index++) term = Expression.Negate(term);
            return (bool)collect.Invoke(null, [Add(term, Y), 16, new List<(Expression Term, bool IsNegative)>()])!;
        }

        Assert.IsTrue(Collect(3));
        Assert.IsFalse(Collect(70), "seventy negations were walked");
    }

    /// <summary>
    /// Review R4, the limits of the reduction of the KM sub-sum guard: a factored coefficient holding two composite terms whose sum factors
    /// are sub-sums of it keeps the refusal (only one term is handed to E), and the comparer's simplifications keep the historical guard,
    /// so the public comparer answers as with the recognition switched off.
    /// </summary>
    [TestMethod]
    public void SpineSubSumReduction_StaysWithinOneTermOutsideTheComparer()
    {
        Expression ab = Add(A, B);
        Expression nine = Enumerable.Range(1, 9).Select(i => (Expression)Expression.Parameter(typeof(double), "a" + i)).Aggregate(Add);
        Expression two = Add(M(K(2), ab), Add(M(K(2), nine), Add(M(K(2), M(Y, ab)), M(K(2), M(Z, nine)))));
        long Admitted(bool recognition)
        {
            var statistics = new FlattenAdmissionStatistics();
            ExpressionSimplifier.AdmissionStatistics = statistics;
            ExpressionSimplifier.CompositeGroupRecognitionDisabled = !recognition;
            try
            {
                S(two);
            }
            finally
            {
                ExpressionSimplifier.CompositeGroupRecognitionDisabled = false;
                ExpressionSimplifier.AdmissionStatistics = null;
            }

            return statistics.CoefficientAdmitted;
        }

        Assert.AreEqual(Admitted(recognition: false), Admitted(recognition: true), "a second refusing term was handed over");

        Expression one = Add(M(K(2), ab), Add(M(K(2), Z), M(K(2), M(Y, ab))));
        Expression gathered = S(one);
        bool historical;
        ExpressionSimplifier.CompositeGroupRecognitionDisabled = true;
        try
        {
            historical = ExpressionComparer.Default.Equals(one, gathered);
        }
        finally
        {
            ExpressionSimplifier.CompositeGroupRecognitionDisabled = false;
        }

        Assert.AreEqual(historical, ExpressionComparer.Default.Equals(one, gathered));

        // The coefficients the comparer's simplifications admit are those of the historical guard.
        long ComparerAdmitted(bool recognition)
        {
            var statistics = new FlattenAdmissionStatistics();
            ExpressionSimplifier.AdmissionStatistics = statistics;
            ExpressionSimplifier.CompositeGroupRecognitionDisabled = !recognition;
            try
            {
                _ = ExpressionComparer.Default.Equals(one, M(K(2), Z));
            }
            finally
            {
                ExpressionSimplifier.CompositeGroupRecognitionDisabled = false;
                ExpressionSimplifier.AdmissionStatistics = null;
            }

            return statistics.CoefficientAdmitted;
        }

        Assert.AreEqual(ComparerAdmitted(recognition: false), ComparerAdmitted(recognition: true), "the comparer admitted a spine sub-sum");
    }
}