using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-MULT-GROUPS (<c>docs/expressions/SimplifierFlatten.md</c> §40): the multiplicative chains holding inert raw calls are
/// normalized once, and the selective signature rules of the multiplicative group (both operands narrowed by a declared signature) are
/// applied to the pairs of atomic factors their declarations preselect, whatever the distance of the factors in the source tree.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierMultiplicativeRuleGroupsTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, X, Y, Z];

    private static readonly MethodInfo SinMethod = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!;
    private static readonly MethodInfo CosMethod = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;
    private static readonly MethodInfo TanMethod = typeof(double).GetMethod(nameof(double.Tan), [typeof(double)])!;
    private static readonly MethodInfo MathSinMethod = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;

    /// <summary>Sample points, one value per parameter of <see cref="Parameters"/>, inside the domains of the trigonometric identities.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, 1.5, 0.3, -0.4, 1.1],
        [-2.5, 3.25, 1.2, 0.9, -0.7],
        [1.75, -0.5, -0.6, 2.1, 0.2],
    ];

    private static Expression Mul(Expression left, Expression right) => Expression.Multiply(left, right);

    private static Expression Div(Expression left, Expression right) => Expression.Divide(left, right);

    private static Expression Pow(Expression left, double right) => Expression.Power(left, Expression.Constant(right));

    private static Expression C(double value) => Expression.Constant(value);

    private static Expression Sin(Expression argument) => Expression.Call(SinMethod, argument);

    private static Expression Cos(Expression argument) => Expression.Call(CosMethod, argument);

    private static Expression Tan(Expression argument) => Expression.Call(TanMethod, argument);

    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    private static Expression S(Expression source) => new ExpressionSimplifier().Simplify(source);

    /// <summary>Runs <paramref name="action"/> with the treatment of the mission switched off (the engine of <c>master</c> <c>53ca4948</c>).</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T WithoutGroups<T>(Func<T> action)
    {
        ExpressionSimplifier.MultiplicativeCallGroupsDisabled = true;
        try
        {
            return action();
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeCallGroupsDisabled = false;
        }
    }

    /// <summary>Simplifies with the admission counters installed.</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">Receives the result.</param>
    /// <returns>The counters.</returns>
    private static FlattenAdmissionStatistics Measure(Expression source, out Expression result)
    {
        FlattenAdmissionStatistics? previous = ExpressionSimplifier.AdmissionStatistics;
        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            result = S(source);
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = previous;
        }

        return statistics;
    }

    /// <summary>Asserts that a result computes the values of its source within the S3 latitude, on <see cref="Samples"/>.</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">The result.</param>
    private static void AssertSameValues(Expression source, Expression result)
    {
        Delegate expected = Expression.Lambda(source, Parameters).Compile();
        Delegate actual = Expression.Lambda(result, Parameters).Compile();
        foreach (double[] sample in Samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double e = (double)expected.DynamicInvoke(arguments)!, a = (double)actual.DynamicInvoke(arguments)!;
            bool same = e.Equals(a) || double.IsFinite(e) && double.IsFinite(a) && Math.Abs(e - a) <= 1e-9 * Math.Max(1, Math.Max(Math.Abs(e), Math.Abs(a)));
            Assert.IsTrue(same, $"{Text(source)} -> {Text(result)}: {e} against {a}");
        }
    }

    /// <summary>Simplifies, checks the expected form, the fixed point and the values.</summary>
    /// <param name="source">The source.</param>
    /// <param name="expected">The expected form.</param>
    private static void AssertSimplifiesTo(Expression source, string expected)
    {
        Expression once = S(source);
        Assert.AreEqual(expected, Text(once), Text(source));
        Assert.AreEqual(Text(once), Text(S(once)), "fixed point after one call: " + Text(source));
        AssertSameValues(source, once);
    }

    /// <summary>The right comb <c>x1 * (x2 * (… * bottom))</c> of the family L-16.</summary>
    /// <param name="n">The number of parameters above the bottom.</param>
    /// <param name="bottom">The innermost operand.</param>
    /// <returns>The product.</returns>
    private static Expression RightComb(int n, Expression bottom)
        => Enumerable.Range(1, n).Reverse().Aggregate(bottom, (acc, i) => Mul(Expression.Parameter(typeof(double), "x" + i), acc));

    // ---------------------------------------------------------------- Inventory and preselection (phases B, C, K1)

    /// <summary>
    /// B4 and K1: every rule of the buckets of the multiplicative group is classified. The selective rules (both operands narrowed by a
    /// declared signature) are offered the preselected pairs; the generic ones (an unconstrained operand) are covered by the normal form.
    /// A rule added to either bucket fails this test until it is classified.
    /// </summary>
    [TestMethod]
    public void Inventory_ClassifiesEveryMultiplicativeRule()
    {
        var simplifier = new ExpressionSimplifier();
        ExpressionTransformer.FlattenPairRules rules = simplifier.FlattenPairRulesOf(Mul(X, Y))!;
        Assert.IsNotNull(rules);
        Assert.IsTrue(rules.IsComplete);
        Assert.AreEqual(ExpressionType.Multiply, rules.Direct);
        Assert.AreEqual(ExpressionType.Divide, rules.Inverse);

        CollectionAssert.AreEqual(
            new[] { "MultiplicationOfConstants", "Multiplication", "Multiplication", "MultiplicationOfCosAndTanNumber", "MultiplicationOfTanAndCosNumber" },
            rules.SelectiveDirect.Select(method => method.Name).ToArray(),
            string.Join(", ", rules.SelectiveDirect.Select(method => method.Name)));
        CollectionAssert.AreEqual(
            new[] { "DivisionOfConstants", "DivisionOfDivision", "DivisionOfCosAndSinNumber", "DivisionOfSinAndCosNumber", "DivisionOfSinAndTanNumber" },
            rules.SelectiveInverse.Select(method => method.Name).ToArray(),
            string.Join(", ", rules.SelectiveInverse.Select(method => method.Name)));

        // The generic rules and the treatment of the normal form that covers each role (§40.3).
        var covered = new Dictionary<string, string>
        {
            ["MultiplicationWithZeroOrOne"] = "coefficients (a zero constant refuses the chain, a unit is dropped)",
            ["DivideWithZeroOrOne"] = "coefficients",
            ["DivideWithZero"] = "a zero constant refuses the chain",
            ["Multiplication"] = "coefficients",
            ["MultiplicationWithNegate"] = "sign",
            ["DivisionWithNegate"] = "sign",
            ["MultiplicationOfEqualsElements"] = "parameter exponents and MergeAtomicFactors",
            ["DivisionOfDivision"] = "inversions of the Flatten extraction",
        };
        foreach (MethodInfo method in rules.GenericRules)
        {
            Assert.IsTrue(covered.ContainsKey(method.Name), "unclassified generic rule " + method.Name);
        }

        Assert.AreEqual(14, rules.GenericRules.Length, string.Join(", ", rules.GenericRules.Select(method => method.Name)));
    }

    /// <summary>The preselection is built once per plan: every instance of the type shares it.</summary>
    [TestMethod]
    public void Preselection_IsSharedByThePlan()
    {
        ExpressionTransformer.FlattenPairRules first = new ExpressionSimplifier().FlattenPairRulesOf(Mul(X, Y))!;
        ExpressionTransformer.FlattenPairRules second = new ExpressionSimplifier().FlattenPairRulesOf(Div(X, Y))!;
        Assert.AreSame(first, second);
        Assert.IsNull(new ExpressionSimplifier().FlattenPairRulesOf(Expression.Add(X, Y))?.SelectiveDirect.FirstOrDefault(method => method.Name.StartsWith("Multiplication")));
    }

    /// <summary>A derived simplifier has no multiplicative group (the flatten rule is private): no preselection, raw calls keep the levels.</summary>
    [TestMethod]
    public void DerivedSimplifier_KeepsTheLevels()
    {
        var derived = new DerivedSimplifier();
        Assert.IsNull(derived.FlattenPairRulesOf(Mul(X, Y)));
        Expression source = Div(Mul(Mul(Sin(X), A), B), Cos(X));
        Assert.AreEqual(Text(WithoutGroups(() => new DerivedSimplifier().Simplify(source))), Text(derived.Simplify(source)));
    }

    /// <summary>A custom parameter signature: a preselection holding a rule constrained by it is incomplete.</summary>
    [AttributeUsage(AttributeTargets.Parameter)]
    private sealed class AnyCallAttribute : ExpressionSignatureAttribute
    {
        /// <summary>Initializes the attribute on calls.</summary>
        public AnyCallAttribute()
            : base(ExpressionType.Call)
        {
        }
    }

    /// <summary>A simplifier derived with a multiplicative flatten group of its own and a rule constrained by a custom attribute.</summary>
    private sealed class DerivedGroupSimplifier : ExpressionSimplifier
    {
        /// <summary>The number of chains its flatten rule received.</summary>
        public int Chains;

        /// <summary>The derived multiplicative flatten rule, which declines.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Multiply, ExpressionType.Divide)]
        private Expression? Products(Expression source, FlattenedTerm[] terms)
        {
            Chains++;
            return null;
        }

        /// <summary>A rule constrained by a custom attribute.</summary>
        /// <param name="e">The node.</param>
        /// <param name="left">A call.</param>
        /// <param name="right">A call.</param>
        /// <returns><see langword="null"/>.</returns>
        [ExpressionSignature(ExpressionType.Multiply)]
        private Expression? Custom(BinaryExpression e, [AnyCall] MethodCallExpression left, MethodCallExpression right) => null;
    }

    /// <summary>
    /// G6 of the review, the premises of its equivalence: the raw-call admission (<c>AdmitsRawCalls</c>) is read only by the multiplicative
    /// admission, which only the exact type <see cref="ExpressionSimplifier"/> reaches (its plan is complete: <see cref="Inventory_ClassifiesEveryMultiplicativeRule"/>).
    /// A derived simplifier declaring a multiplicative group and an unselectable rule has an incomplete preselection, never reaches that
    /// admission (the engine's default one decides) and never pairs a factor; so the completeness test of <c>AdmitsRawCalls</c> cannot
    /// decide anything (a mutant removing it is equivalent), while the one of <c>ApplyPairRules</c> is kept for the finishing paths.
    /// </summary>
    [TestMethod]
    public void IncompletePreselections_NeverReachTheMultiplicativeAdmission()
    {
        var derived = new DerivedGroupSimplifier();
        ExpressionTransformer.FlattenPairRules rules = derived.FlattenPairRulesOf(Mul(X, Y))!;
        Assert.IsNotNull(rules);
        Assert.IsFalse(rules.IsComplete);

        // The derived type's own chains go to its own rule through the engine's admission, whatever the switch of the mission (the
        // counters of the operation would also count the comparer's simplifications, which use the exact built-in type).
        Expression source = Div(Mul(Mul(A, Sin(X)), B), Cos(X));
        string expected = Text(WithoutGroups(() => new DerivedGroupSimplifier().Simplify(source)));
        Assert.AreEqual(expected, Text(derived.Simplify(source)));
        Assert.IsTrue(derived.Chains > 0, "the derived flatten rule receives its chains through the engine's admission");
    }

    /// <summary>A simplifier derived without rules of its own.</summary>
    private sealed class DerivedSimplifier : ExpressionSimplifier
    {
    }

    // ---------------------------------------------------------------- Founding examples (phase G)

    /// <summary>G1: the founding example of the brief, in one call.</summary>
    [TestMethod]
    public void FoundingExample_GroupsEveryFactor()
    {
        Expression source = Mul(Div(Mul(Mul(Mul(Mul(Mul(Mul(C(2), A), Sin(X)), B), Cos(X)), Pow(A, 2)), Sin(Y)), Cos(Y)), C(3));
        AssertSimplifiesTo(source, "6 * (b * ((a ** 3) * (Double.Cos(x) * (Double.Sin(x) * Double.Tan(y)))))");
    }

    /// <summary>G2: distant compatible factors are brought together.</summary>
    [TestMethod]
    public void DistantFactors_AreGrouped()
    {
        AssertSimplifiesTo(Div(Mul(Mul(A, Sin(X)), B), Cos(X)), "a * (b * Double.Tan(x))");
        AssertSimplifiesTo(Mul(Mul(Mul(Cos(X), A), B), Tan(X)), "a * (b * Double.Sin(x))");
        AssertSimplifiesTo(Div(Mul(A, Sin(X)), Mul(B, Cos(X))), "(a * Double.Tan(x)) / b");
        AssertSimplifiesTo(Div(Mul(A, Sin(X)), Mul(Cos(X), B)), "(a * Double.Tan(x)) / b");
        AssertSimplifiesTo(Mul(Mul(Tan(X), A), Cos(X)), "a * Double.Sin(x)");
        AssertSimplifiesTo(Mul(Div(Sin(X), Tan(X)), A), "a * Double.Cos(x)");
    }

    /// <summary>G2 and F3: the occurrences a rule does not consume stay.</summary>
    [TestMethod]
    public void Residues_AreKept()
    {
        AssertSimplifiesTo(Div(Mul(Mul(Sin(X), A), Sin(X)), Cos(X)), "a * (Double.Sin(x) * Double.Tan(x))");
        AssertSimplifiesTo(Div(Pow(Sin(X), 3), Pow(Cos(X), 2)), "(Double.Tan(x) ** 2) * Double.Sin(x)");
        AssertSimplifiesTo(Div(Pow(Sin(X), 2), Pow(Cos(X), 3)), "(Double.Tan(x) ** 2) / Double.Cos(x)");
    }

    /// <summary>G3: inverted orientations, the result entering the form with its real orientation.</summary>
    [TestMethod]
    public void InvertedOrientations_AreKept()
    {
        AssertSimplifiesTo(Div(Cos(X), Sin(X)), "1 / Double.Tan(x)");
        AssertSimplifiesTo(Div(A, Mul(Cos(X), Tan(X))), "a / Double.Sin(x)");
        AssertSimplifiesTo(Div(A, Div(Sin(X), Cos(X))), "a / Double.Tan(x)");
        AssertSimplifiesTo(Div(C(1), Div(Cos(X), Sin(X))), "Double.Tan(x)");
        AssertSimplifiesTo(Div(Div(Mul(Sin(X), Sin(Y)), Cos(X)), Cos(Y)), "Double.Tan(x) * Double.Tan(y)");
    }

    /// <summary>G5 and G7: several applicable rules, in a deterministic order, and the applications end.</summary>
    [TestMethod]
    public void SeveralRules_EndDeterministically()
    {
        AssertSimplifiesTo(Mul(Mul(Sin(X), Cos(X)), Tan(X)), "Double.Sin(x) ** 2");
        AssertSimplifiesTo(Div(Mul(Cos(X), Tan(X)), Sin(X)), "1");
        AssertSimplifiesTo(Mul(Mul(Cos(X), Tan(X)), Div(Cos(Y), Sin(Y))), "Double.Sin(x) / Double.Tan(y)");
    }

    /// <summary>
    /// G6: the factors a result adds are classified and offered in turn. <c>Sin(x) ** 2 / (Cos(x) * Tan(x))</c>: <c>Sin / Cos</c> gives a
    /// <c>Tan</c>, the remaining <c>Sin / Tan</c> gives a <c>Cos</c>, and the two results give <c>Sin(x)</c>; without the reclassification
    /// the results would stay apart.
    /// </summary>
    [TestMethod]
    public void Results_AreOfferedAgain()
    {
        AssertSimplifiesTo(Div(Pow(Sin(X), 2), Mul(Cos(X), Tan(X))), "Double.Sin(x)");
    }

    /// <summary>
    /// I2 of the review: the residues of the brief. <c>Cos(x) ** 4 * Tan(x) ** 2</c> consumes two pairs (<c>Sin(x) ** 2</c>) and keeps
    /// <c>Cos(x) ** 2</c>; <c>Sin(x) * Cos(x) / Sin(x)</c> cancels the sine before any pair (no dispatch).
    /// </summary>
    [TestMethod]
    public void Residues_OfTheReview()
    {
        AssertSimplifiesTo(Mul(Pow(Cos(X), 4), Pow(Tan(X), 2)), "(Double.Cos(x) ** 2) * (Double.Sin(x) ** 2)");
        FlattenAdmissionStatistics statistics = Measure(Div(Mul(Sin(X), Cos(X)), Sin(X)), out Expression result);
        Assert.AreEqual("Double.Cos(x)", Text(result));
        Assert.AreEqual(0, statistics.PairAttempts);
    }

    /// <summary>
    /// G14 of the review: the progress condition of the pair rules, isolated. A result may hold fewer atomic occurrences than the two
    /// factors it consumes, never as many or more (the condition of termination, §40.5).
    /// </summary>
    [TestMethod]
    public void ProgressCondition_RefusesResultsThatDoNotShrink()
    {
        Assert.IsTrue(ExpressionSimplifier.PairResultMakesProgress(0, 1));
        Assert.IsTrue(ExpressionSimplifier.PairResultMakesProgress(1, 1));
        Assert.IsFalse(ExpressionSimplifier.PairResultMakesProgress(2, 1), "as many occurrences as the pair");
        Assert.IsFalse(ExpressionSimplifier.PairResultMakesProgress(3, 1), "more occurrences than the pair");
        Assert.IsTrue(ExpressionSimplifier.PairResultMakesProgress(3, 2));
        Assert.IsFalse(ExpressionSimplifier.PairResultMakesProgress(4, 2));
        Assert.IsTrue(ExpressionSimplifier.PairResultMakesProgress(ExpressionSimplifier.MultiplicativeMaxExponent, ExpressionSimplifier.MultiplicativeMaxExponent));
        Assert.IsFalse(ExpressionSimplifier.PairResultMakesProgress(2 * ExpressionSimplifier.MultiplicativeMaxExponent, ExpressionSimplifier.MultiplicativeMaxExponent));
    }

    /// <summary>
    /// G16 of the review: the netting before the pairs. Direct and inverted occurrences of one factor cancel before any pair is offered,
    /// so the brief's shapes reach their forms without a dispatch on the cancelled side; without the netting, a cancelled occurrence would
    /// still be paired (<c>Sin(x) * Cos(x) / (Sin(x) * Tan(x))</c> would dispatch <c>Cos / Sin</c> and <c>Sin / Tan</c>).
    /// </summary>
    [TestMethod]
    public void Netting_PrecedesThePairs()
    {
        (Expression Source, string Expected, long Attempts)[] cases =
        [
            (Div(Mul(Sin(X), Cos(X)), Mul(Sin(X), Tan(X))), "Double.Cos(x) / Double.Tan(x)", 0),
            (Div(Pow(Sin(X), 3), Mul(Pow(Sin(X), 2), Cos(X))), "Double.Tan(x)", 1),
            (Div(Mul(Sin(X), Tan(X)), Mul(Sin(X), Cos(X))), "Double.Tan(x) / Double.Cos(x)", 0),
        ];
        foreach ((Expression source, string expected, long attempts) in cases)
        {
            FlattenAdmissionStatistics statistics = Measure(source, out Expression result);
            Assert.AreEqual(expected, Text(result), Text(source));
            Assert.AreEqual(attempts, statistics.PairAttempts, Text(source));
            Assert.AreEqual(Text(result), Text(S(result)));
            AssertSameValues(source, result);
        }
    }

    /// <summary>
    /// F2 of the review: a result equal to a factor whose merged exponent would pass <c>2^53</c> stays apart (the second merge is partial);
    /// the form keeps both, a fixed point computing the values of its source.
    /// </summary>
    [TestMethod]
    public void PartialSecondMerge_KeepsBothFactors()
    {
        double bound = 9007199254740992; // 2^53
        Expression source = Div(Mul(Mul(Pow(Tan(X), bound), Sin(X)), A), Cos(X));
        Expression once = S(source);
        Assert.AreEqual(Text(once), Text(S(once)));
        StringAssert.Contains(Text(once), "Double.Tan(x) ** 9007199254740992");
    }

    /// <summary>The single-node cases keep the historical results (K3).</summary>
    [TestMethod]
    public void BinaryCases_KeepTheHistoricalResults()
    {
        foreach (Expression source in new[] { Div(Sin(X), Cos(X)), Div(Cos(X), Sin(X)), Mul(Cos(X), Tan(X)), Mul(Tan(X), Cos(X)), Div(Sin(X), Tan(X)) })
        {
            Assert.AreEqual(Text(WithoutGroups(() => S(source))), Text(S(source)), Text(source));
        }
    }

    /// <summary>
    /// C3 and K2: factors of one signature with distinct arguments are offered only to the rules that fit them; a rule that fits validates
    /// the arguments itself (here, distinct: nothing applies), and factors of no common rule cost no dispatch.
    /// </summary>
    [TestMethod]
    public void Preselection_OffersOnlyFittingPairs()
    {
        // Sin and Cos fit no common multiplication rule: no pair is dispatched.
        FlattenAdmissionStatistics statistics = Measure(Mul(Mul(Mul(Sin(X), A), Cos(Y)), B), out Expression result);
        Assert.AreEqual(0, statistics.PairAttempts);
        Assert.AreEqual("a * (b * (Double.Cos(y) * Double.Sin(x)))", Text(result));

        // Sin(x) / Cos(y): one dispatch, declined by the rule (distinct arguments).
        statistics = Measure(Div(Mul(Sin(X), A), Cos(Y)), out result);
        Assert.AreEqual(1, statistics.PairAttempts);
        Assert.AreEqual(0, statistics.PairApplied);
        Assert.AreEqual("(a * Double.Sin(x)) / Double.Cos(y)", Text(result));

        // Parameters and powers of parameters are never classified: only atomic factors are.
        statistics = Measure(Mul(Mul(Mul(A, Pow(B, 2)), Sin(X)), X), out _);
        Assert.AreEqual(0, statistics.PairClassifications);
    }

    /// <summary>F6: many factors of distinct signatures without a common rule cost no dispatch and no comparer simplification.</summary>
    [TestMethod]
    public void DistinctCalls_AreClassifiedLinearly()
    {
        Expression source = Enumerable.Range(0, 64).Select(i => (Expression)Mul(Sin(Expression.Parameter(typeof(double), "s" + i)), Expression.Parameter(typeof(double), "p" + i))).Aggregate(Mul);
        FlattenAdmissionStatistics statistics = Measure(source, out _);
        Assert.AreEqual(0, statistics.PairAttempts);
        Assert.AreEqual(64, statistics.PairCandidates);
    }

    /// <summary>
    /// B3: a raw call is prepared once (its own call rules run then) and classified by its prepared form: <c>Math.Sin</c> keeps its
    /// method (no conversion rule rewrites it) and fits no trigonometric slot, as at the levels; <c>Math.Pow</c> becomes a power, whose
    /// call keeps the levels as on <c>master</c> (the effect analysis does not prove it inert).
    /// </summary>
    [TestMethod]
    public void MathCalls_AreClassifiedAfterTheirPreparation()
    {
        Expression mathSin = Div(Mul(A, Expression.Call(MathSinMethod, X)), Cos(X));
        Assert.AreEqual(Text(WithoutGroups(() => S(mathSin))), Text(S(mathSin)));
        AssertSimplifiesTo(mathSin, "(a * Math.Sin(x)) / Double.Cos(x)");

        Expression mathPow = Mul(Mul(A, Expression.Call(typeof(Math).GetMethod(nameof(Math.Pow))!, A, C(2))), Sin(B));
        // Math.Pow is not proven inert (the effect analysis does not list it): its chain keeps the levels and the result of master, first
        // and second call alike (a pre-existing two-call case, L-21).
        Expression first = S(mathPow);
        Assert.AreEqual(Text(WithoutGroups(() => S(mathPow))), Text(first));
        Assert.AreEqual(Text(WithoutGroups(() => S(first))), Text(S(first)));
    }

    // ---------------------------------------------------------------- L-16 (phases A, H, J, K6)

    /// <summary>
    /// K6: the family L-16 <c>x1 * (x2 * (… * ((x0 ** 2) * Sin(z))))</c> is normalized in a linear work: forty levels fit a budget of 100
    /// transformation visits and 60 structural visits per factor (the levels needed 16,400 transformation visits at twelve), and no
    /// comparer simplification runs. A mutation that refuses the raw call again, or compares a factor with a rebuilt suffix, exceeds it.
    /// </summary>
    [TestMethod]
    public void L16_IsLinear()
    {
        foreach (int n in new[] { 8, 16, 40, 200 })
        {
            Expression source = RightComb(n, Mul(Pow(X, 2), Sin(Z)));
            var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Default with { MaxTransformVisits = 100, MaxStructuralVisits = 60L * (n + 2) });
            ExpressionComparer.BeginDiagnosticCapture();
            Expression once;
            try
            {
                once = simplifier.Simplify(source);
                Assert.AreEqual(0, ExpressionComparer.EndDiagnosticCapture().Count, "no comparer simplification");
            }
            catch
            {
                ExpressionComparer.EndDiagnosticCapture();
                throw;
            }

            // The second call (the topcall shape of FLATTEN-SUBCACHE) is linear too.
            Assert.AreEqual(Text(once), Text(simplifier.Simplify(once)));
        }
    }

    /// <summary>The control: with the treatment switched off, twelve levels already exceed the budget that forty levels fit in.</summary>
    [TestMethod]
    public void L16_ControlIsExponential()
    {
        Expression source = RightComb(12, Mul(Pow(X, 2), Sin(Z)));
        var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Default with { MaxTransformVisits = 100 });
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => WithoutGroups(() => simplifier.Simplify(source)));
    }

    /// <summary>Every association of the L-16 family gives one form in one call, the first call of a left comb included.</summary>
    [TestMethod]
    public void L16_AssociationsAgree()
    {
        var factors = Enumerable.Range(1, 10).Select(i => (Expression)Expression.Parameter(typeof(double), "x" + i)).ToList();
        Expression bottom = Mul(Pow(X, 2), Sin(Z));
        Expression right = factors.AsEnumerable().Reverse().Aggregate(bottom, (acc, f) => Mul(f, acc));
        Expression left = factors.Aggregate(bottom, Mul);
        Expression balanced = Balanced(factors.Append(bottom).ToList());
        string reference = Text(S(right));
        Assert.AreEqual(reference, Text(S(left)));
        Assert.AreEqual(reference, Text(S(balanced)));
    }

    /// <summary>A balanced product.</summary>
    /// <param name="items">The factors.</param>
    /// <returns>The product.</returns>
    private static Expression Balanced(IReadOnlyList<Expression> items)
        => items.Count == 1 ? items[0] : Mul(Balanced(items.Take(items.Count / 2).ToList()), Balanced(items.Skip(items.Count / 2).ToList()));

    /// <summary>K5: each raw call is prepared exactly once (one treatment of the call), even when it is a candidate of several rules.</summary>
    [TestMethod]
    public void RawCalls_ArePreparedOnce()
    {
        Expression sin = Sin(Expression.Add(X, C(0))), cos = Cos(Expression.Add(X, C(0))), tan = Tan(Expression.Add(Y, C(0)));
        Expression source = Mul(Div(Mul(Mul(sin, A), tan), cos), Cos(Y));
        var collector = new ExpressionTraceCollector();
        Expression result;
        using (ExpressionTransformTracing.Begin(collector))
        {
            result = S(source);
        }

        ExpressionTransformEvent[] events = collector.GetEvents();
        foreach (Expression call in new[] { sin, cos, tan })
        {
            int treatments = events.Count(e => e.Kind == ExpressionTransformEventKind.TransformEnter && ReferenceEquals(e.Input, call));
            Assert.AreEqual(1, treatments, Text(call));
        }

        Assert.AreEqual("a * (Double.Sin(y) * Double.Tan(x))", Text(result));
    }

    // ---------------------------------------------------------------- Contracts (phase I)

    /// <summary>A user method that counts its evaluations: observable for the effect analysis.</summary>
    /// <param name="value">The argument.</param>
    /// <returns><paramref name="value"/> plus one.</returns>
    public static double Observe(double value)
    {
        s_observations++;
        return value + 1;
    }

    /// <summary>The number of evaluations of <see cref="Observe"/>.</summary>
    [ThreadStatic]
    private static int s_observations;

    /// <summary>E5 and I2: an observable call keeps its chain on the levels (the historical form), and the simplification runs it never.</summary>
    [TestMethod]
    public void ObservableCalls_KeepTheHistoricalForm()
    {
        Expression observe = Expression.Call(typeof(ExpressionSimplifierMultiplicativeRuleGroupsTests).GetMethod(nameof(Observe))!, X);
        Expression source = Div(Mul(Mul(Mul(Sin(Y), observe), A), Sin(Y)), Cos(Y));
        s_observations = 0;
        Expression result = S(source);
        Assert.AreEqual(0, s_observations);
        Assert.AreEqual(Text(WithoutGroups(() => S(source))), Text(result));

        // The evaluations of the result: one per evaluation of the source.
        var compiled = Expression.Lambda<Func<double, double, double, double, double, double>>(result, Parameters).Compile();
        compiled(0.75, 1.5, 0.3, -0.4, 1.1);
        Assert.AreEqual(1, s_observations);
    }

    /// <summary>A constant whose equality is user code.</summary>
    private sealed class CountingConstant
    {
        /// <summary>The number of calls of <see cref="Equals(object?)"/>.</summary>
        public int EqualsCalls;

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            EqualsCalls++;
            return ReferenceEquals(this, obj);
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 7;
    }

    /// <summary>
    /// I2: an operation that may reach user code (the historical comparison policy, where an opaque value's <c>Equals</c> is user code)
    /// keeps the historical forms (PR #732); a public simplification compares opaque values by reference (OCE-I), so the chain is treated
    /// and no user code runs.
    /// </summary>
    [TestMethod]
    public void UserCodeReach_KeepsTheHistoricalForm()
    {
        var value = new CountingConstant();
        Expression carrier = SafeOpaqueTerm.Carrier(value);
        Expression source = Div(Mul(Mul(Sin(X), carrier), A), Cos(X));
        Expression expected = WithoutGroups(() => HistoricalComparisonPolicy.Simplify(source));
        Assert.AreEqual(Text(expected), Text(HistoricalComparisonPolicy.Simplify(source)));

        value.EqualsCalls = 0;
        Assert.AreEqual("a * (Double.Tan(x) * Math.Truncate((<CountingConstant> as Nullable`1) ?? 1))", Text(S(source)));
        Assert.AreEqual(0, value.EqualsCalls);
    }

    /// <summary>I4: other types and operators keep the levels (the multiplicative group is <see cref="double"/> only).</summary>
    [TestMethod]
    public void OtherTypes_KeepTheLevels()
    {
        ParameterExpression f = Expression.Parameter(typeof(float), "f");
        MethodInfo sinF = typeof(float).GetMethod(nameof(float.Sin), [typeof(float)])!;
        MethodInfo cosF = typeof(float).GetMethod(nameof(float.Cos), [typeof(float)])!;
        Expression source = Expression.Divide(Expression.Multiply(Expression.Multiply(Expression.Call(sinF, f), f), f), Expression.Call(cosF, f));
        Assert.AreEqual(Text(WithoutGroups(() => S(source))), Text(S(source)));
    }

    /// <summary>I1: special constants keep the identities and the <c>NaN</c> policy of the levels.</summary>
    [TestMethod]
    public void SpecialConstants_KeepTheLevels()
    {
        foreach (Expression source in new[]
        {
            Div(Mul(Mul(Sin(X), C(0)), A), Cos(X)),
            Div(Mul(Mul(Sin(X), C(double.NaN)), A), Cos(X)),
            Div(Mul(Mul(Sin(X), C(double.PositiveInfinity)), A), Cos(X)),
            Div(Mul(Sin(Expression.Subtract(X, X)), A), Cos(X)),
            Div(Mul(Sin(X), Expression.Add(C(1e308), C(1e308))), Cos(X)),
            Div(Mul(Mul(Sin(X), Expression.Add(A, Expression.Negate(A))), B), Cos(X)),
        })
        {
            Expression once = S(source);
            Assert.AreEqual(Text(once), Text(S(once)), Text(source));
            AssertSameValues(source, once);
        }
    }

    /// <summary>
    /// A factor prepared into a special constant (here an infinity) is folded by the special-product finishing; the pairs of the other
    /// factors are applied in the same call (a guard that skipped them left <c>Infinity * (Sin(x) / Cos(x))</c> to the next call).
    /// </summary>
    [TestMethod]
    public void SpecialConstants_DoNotBlockThePairs()
    {
        Expression once = S(Div(Mul(Sin(X), Expression.Add(C(1e308), C(1e308))), Cos(X)));
        StringAssert.Contains(Text(once), "Double.Tan(x)");
        Assert.AreEqual(Text(once), Text(S(once)));
    }

    /// <summary>
    /// A special constant occurring on both sides is never cancelled by the pairs: <c>((y - y) / Sin(1)) / (y - y)</c> is <c>NaN</c>
    /// (<c>0 / 0</c>), as on <c>master</c>, never <c>1 / Sin(1)</c> (gen#1362 and gen#915 of the convergence campaign).
    /// </summary>
    [TestMethod]
    public void SpecialConstants_AreNeverCancelled()
    {
        Expression yy = Expression.Subtract(Y, Y);
        foreach (Expression source in new[]
        {
            Div(Div(yy, Sin(C(1))), yy),
            Div(Mul(Div(yy, Cos(X)), Sin(X)), yy),
            Mul(Div(Mul(Sin(X), C(double.NaN)), Cos(X)), Div(A, Expression.Add(C(0), C(double.NaN)))),
        })
        {
            Expression once = S(source);
            Assert.AreEqual(Text(WithoutGroups(() => S(source))) == "NaN" ? "NaN" : Text(once), Text(once), Text(source));
            AssertSameValues(source, once);
        }
    }

    /// <summary>F3 and R13: multiplicities at the exponent bound are exact, never developed into occurrences.</summary>
    [TestMethod]
    public void Multiplicities_AreExactAtTheBound()
    {
        double bound = 9007199254740992; // 2^53
        Expression source = Div(Mul(Pow(Sin(X), bound), A), Pow(Cos(X), bound));
        Expression once = S(source);
        Assert.AreEqual("a * (Double.Tan(x) ** 9007199254740992)", Text(once));
        Assert.AreEqual(Text(once), Text(S(once)));

        // Beyond the bound the occurrences are not merged, each exponent exact.
        Expression beyond = Div(Mul(Mul(Pow(Sin(X), bound), Sin(X)), A), Cos(X));
        Expression result = S(beyond);
        Assert.AreEqual(Text(result), Text(S(result)));
    }

    /// <summary>K7: stability over seeded products of calls, parameters, powers and quotients, in random associations.</summary>
    [TestMethod]
    public void RandomProducts_AreFixedPoints()
    {
        var random = new Random(4021);
        Expression[] atoms = [A, B, X, Sin(X), Cos(X), Tan(X), Sin(Y), Cos(Y), Tan(Y), Pow(Sin(X), 2), Pow(A, 3), C(2), C(0.5)];
        for (int round = 0; round < 300; round++)
        {
            int count = random.Next(2, 9);
            var factors = new List<(Expression Factor, bool Inverted)>();
            for (int i = 0; i < count; i++) factors.Add((atoms[random.Next(atoms.Length)], random.Next(4) == 0));
            Expression source = Build(factors, random);
            Expression once = S(source);
            Assert.AreEqual(Text(once), Text(S(once)), "not a fixed point: " + Text(source));
            AssertSameValues(source, once);
        }

        static Expression Build(List<(Expression Factor, bool Inverted)> factors, Random random)
        {
            if (factors.Count == 1) return factors[0].Inverted ? Div(C(1), factors[0].Factor) : factors[0].Factor;
            int split = random.Next(1, factors.Count);
            Expression left = Build(factors.Take(split).ToList(), random);
            List<(Expression Factor, bool Inverted)> rest = factors.Skip(split).ToList();
            if (rest.All(f => f.Inverted) && random.Next(2) == 0)
            {
                return Div(left, Build(rest.Select(f => (f.Factor, false)).ToList(), random));
            }

            return Mul(left, Build(rest, random));
        }
    }

    /// <summary>The switch restores the engine of <c>master</c>: a raw call refuses the chain and no pair rule applies globally.</summary>
    [TestMethod]
    public void Switch_RestoresTheLevels()
    {
        Expression source = Div(Mul(Mul(A, Sin(X)), B), Cos(X));
        FlattenAdmissionStatistics statistics = WithoutGroups(() => Measure(source, out _));
        Assert.AreEqual(0, statistics.PairClassifications);
        Assert.AreNotEqual("a * (b * Double.Tan(x))", Text(WithoutGroups(() => S(source))));
    }
}
