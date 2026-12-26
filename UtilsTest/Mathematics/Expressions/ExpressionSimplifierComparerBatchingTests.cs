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
/// Regression coverage for roadmap stage S5's "P3" change (see
/// <c>Utils/TODO-2026-09-12-expression-simplifier-roadmap.md</c>, stage S5): <c>ExpressionSimplifier</c>'s
/// high-fan-out factoring rules (<c>AdditionOfEqualsElements</c>, <c>SubstractionOfEqualsElements</c>) now
/// reuse a per-invocation <c>FactorEqualityProbe</c> so each of the up to four candidate operands is
/// simplified via the PUBLIC <see cref="ExpressionComparer"/> contract at most once per rule call, instead
/// of once per pairwise comparison it participates in.
/// </summary>
/// <remarks>
/// <para>
/// <b>Second-pass characterization (the hazard this change must not break).</b> A matching rule can return
/// a newly-built expression that <c>TransformCore</c> returns immediately, without re-simplifying it to a
/// fixed point (see <see cref="ExpressionSimplifier"/>'s own remarks). When that not-yet-fixed-point
/// expression later participates in another rule's equality check via the PUBLIC
/// <see cref="ExpressionComparer.Equals(Expression?, Expression?)"/>, the comparer's OWN internal
/// <c>Simplify()</c> call on each operand is what actually recognizes the equality - a "second pass" the
/// naive alternative, <see cref="ExpressionComparer.StructuralEqualsRaw(Expression?, Expression?)"/>, does
/// NOT perform (it never simplifies its operands, and uses the safe-constant policy instead of the public
/// comparer's non-safe one - see that method's remarks and this roadmap stage's "Critical warning").
/// <see cref="SecondPassAdd_UnfoldedCoefficient_RecognizesEqualityAfterSimplifying"/> and its sibling tests
/// below reproduce this exact mechanism directly against <c>AdditionOfEqualsElements</c>/
/// <c>SubstractionOfEqualsElements</c> (the two rules actually modified by this stage), by hand-building an
/// operand that already contains a not-yet-folded <c>Add</c>/<c>Subtract</c> coefficient - exactly the shape
/// these two rules themselves produce when one is fed the OTHER's unfixed-point return value in a deeper
/// source expression (see <c>Utils/TODO-2026-09-12-expression-simplifier-roadmap.md</c> for the worked
/// <c>((2*x + 3*x) + 5*z)</c> end-to-end example this direct-reflection shape is drawn from). Manually
/// verified (once, during development, not automated here) that
/// <see cref="SecondPassAdd_UnfoldedCoefficient_RecognizesEqualityAfterSimplifying"/> FAILS when
/// <c>AdditionOfEqualsElements</c>'s four comparisons are naively substituted with
/// <see cref="ExpressionComparer.StructuralEqualsRaw(Expression?, Expression?)"/> (the rule then returns
/// <see langword="null"/> instead of factoring, because <c>StructuralEqualsRaw</c> never folds the
/// <c>Add(2, 3)</c> coefficient before comparing it to <c>Constant(5)</c>) - proving this test guards the
/// exact distinction this stage's "Critical warning" describes.
/// </para>
/// <para>
/// <b>Why direct reflection, not the public <c>Simplify(Expression)</c> pipeline.</b> Reproducing the
/// second-pass shape through the full bottom-up <c>Transform</c> pipeline requires several levels of
/// specific nesting and is sensitive to unrelated sibling rules (<c>SubstractionWithNegate</c>,
/// <c>MultiplicationWithZeroOrOne</c>, ...) intercepting the shape before it reaches the rule under test.
/// Reflecting directly into the protected <c>AdditionOfEqualsElements</c>/<c>SubstractionOfEqualsElements</c>
/// methods (matching this project's own precedent - see
/// <see cref="ExpressionSimplifierAdditiveSortScaleTests"/>'s reflection into
/// <c>CanonicalizeAdditiveExpression</c>) isolates exactly the code this stage changed and removes that
/// fragility; <see cref="BoundLambdaEndToEnd_SecondPassFactoring_ProducesSameShapeAsFreeParameters"/> below
/// separately proves the same shape is reachable through the public pipeline for a bound-lambda scenario (with an
/// opaque coefficient since S5 P14, which folds a constant coefficient pair in the first pass).
/// </para>
/// </remarks>
[TestClass]
public class ExpressionSimplifierComparerBatchingTests
{
    /// <summary>The protected <c>ExpressionSimplifier.AdditionOfEqualsElements(BinaryExpression, Expression, Expression)</c> method under test.</summary>
    private static readonly MethodInfo AdditionOfEqualsElementsMethod = typeof(ExpressionSimplifier).GetMethod(
        "AdditionOfEqualsElements", BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>The protected <c>ExpressionSimplifier.SubstractionOfEqualsElements(BinaryExpression, Expression, Expression)</c> method under test.</summary>
    private static readonly MethodInfo SubstractionOfEqualsElementsMethod = typeof(ExpressionSimplifier).GetMethod(
        "SubstractionOfEqualsElements", BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>
    /// Invokes <see cref="AdditionOfEqualsElementsMethod"/> directly on <paramref name="simplifier"/>, inside an operation of the public
    /// comparer (<see cref="InvokeRule"/>).
    /// </summary>
    /// <param name="simplifier">The simplifier instance to invoke the method on.</param>
    /// <param name="left">The addition's left operand.</param>
    /// <param name="right">The addition's right operand.</param>
    /// <returns>The rule's result, or <see langword="null"/> if it did not fire.</returns>
    private static Expression? InvokeAdditionOfEqualsElements(ExpressionSimplifier simplifier, Expression left, Expression right)
        => InvokeRule(AdditionOfEqualsElementsMethod, simplifier, Expression.Add(left, right), left, right);

    /// <summary>
    /// Invokes <see cref="SubstractionOfEqualsElementsMethod"/> directly on <paramref name="simplifier"/>, inside an operation of the
    /// public comparer (<see cref="InvokeRule"/>).
    /// </summary>
    /// <param name="simplifier">The simplifier instance to invoke the method on.</param>
    /// <param name="left">The subtraction's left operand.</param>
    /// <param name="right">The subtraction's right operand.</param>
    /// <returns>The rule's result, or <see langword="null"/> if it did not fire.</returns>
    private static Expression? InvokeSubstractionOfEqualsElements(ExpressionSimplifier simplifier, Expression left, Expression right)
        => InvokeRule(SubstractionOfEqualsElementsMethod, simplifier, Expression.Subtract(left, right), left, right);

    /// <summary>
    /// Invokes a factoring rule inside an operation of the public comparer. A rule compares its candidates with the policy of the
    /// running operation (mission OCE-I) and refuses to run outside one; these characterizations were written against the historical
    /// relation, which a rule invoked outside any operation used before OCE-I (it fell back to the public comparer), so they keep it by
    /// running in an operation of the comparer, whose policy is historical. The rule's own nested transformations still open their
    /// own operations on <paramref name="simplifier"/>, as before.
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <param name="simplifier">The simplifier instance to invoke the rule on.</param>
    /// <param name="node">The node the rule receives.</param>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The rule's result, or <see langword="null"/> if it did not fire.</returns>
    private static Expression? InvokeRule(MethodInfo rule, ExpressionSimplifier simplifier, Expression node, Expression left, Expression right)
        => ExpressionResourceBudget.Run(
            ExpressionResourceLimits.Default,
            ExpressionComparer.Default,
            null,
            null,
            (Rule: rule, Simplifier: simplifier, Node: node, Left: left, Right: right),
            static state => (Expression?)state.Rule.Invoke(state.Simplifier, [state.Node, state.Left, state.Right]));

    // ------------------------------------------------------------------------------------------
    // Second-pass dependency: the rule's own equality probe must still recognize an unfolded
    // coefficient's value, exactly like the pre-existing per-comparison ExpressionComparer.Default.Equals
    // calls this stage replaced.
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>AdditionOfEqualsElements(Add((2+3)*x, 5*z))</c>, where <c>(2+3)</c> is a hand-built, NOT-yet-folded
    /// <see cref="ExpressionType.Add"/> node (never a <see cref="ConstantExpression"/>): the rule must still
    /// recognize <c>(2+3)</c> and <c>5</c> as the same coefficient (after simplifying <c>(2+3)</c> to
    /// <c>5</c>) and factor to <c>(x+z) * (2+3)</c>, swapping so the recognized-equal coefficients become the
    /// new <c>Add</c>'s operands. See this class's remarks for why <c>(2+3)</c> is built this way and why the
    /// naive <see cref="ExpressionComparer.StructuralEqualsRaw(Expression?, Expression?)"/> substitution
    /// would instead return <see langword="null"/> here (manually verified, not automated).
    /// </summary>
    [TestMethod]
    public void SecondPassAdd_UnfoldedCoefficient_RecognizesEqualityAfterSimplifying()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression z = Expression.Parameter(typeof(double), "z");

        Expression unfoldedCoefficient = Expression.Add(Expression.Constant(2.0), Expression.Constant(3.0));
        Expression left = Expression.Multiply(unfoldedCoefficient, x);
        Expression right = Expression.Multiply(Expression.Constant(5.0), z);

        Expression? result = InvokeAdditionOfEqualsElements(simplifier, left, right);

        Assert.IsNotNull(result, "The rule must recognize (2+3) and 5 as equal after simplifying the unfolded coefficient.");
        var multiply = (BinaryExpression)result!;
        Assert.AreEqual(ExpressionType.Multiply, multiply.NodeType);

        // Mission C3c: the factored product is canonical, so its operands follow the canonical order of their keys.
        bool coefficientFirst = ReferenceEquals(unfoldedCoefficient, multiply.Left);
        var sumOfVariables = (BinaryExpression)(coefficientFirst ? multiply.Right : multiply.Left);
        Assert.AreEqual(ExpressionType.Add, sumOfVariables.NodeType);
        Assert.IsTrue(ReferenceEquals(x, sumOfVariables.Left));
        Assert.IsTrue(ReferenceEquals(z, sumOfVariables.Right));
        Assert.IsTrue(ReferenceEquals(unfoldedCoefficient, coefficientFirst ? multiply.Left : multiply.Right), "The still-unfolded (2+3) coefficient must survive as the factored-out term, unmodified by the equality probe itself.");
    }

    /// <summary>
    /// Subtraction analogue of <see cref="SecondPassAdd_UnfoldedCoefficient_RecognizesEqualityAfterSimplifying"/>:
    /// <c>SubstractionOfEqualsElements(Subtract((2-3)*x, (-1)*z))</c> must recognize <c>(2-3)</c> and
    /// <c>-1</c> as equal after simplification and factor to <c>(x-z) * (2-3)</c>.
    /// </summary>
    [TestMethod]
    public void SecondPassSubtract_UnfoldedCoefficient_RecognizesEqualityAfterSimplifying()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression z = Expression.Parameter(typeof(double), "z");

        Expression unfoldedCoefficient = Expression.Subtract(Expression.Constant(2.0), Expression.Constant(3.0));
        Expression left = Expression.Multiply(unfoldedCoefficient, x);
        Expression right = Expression.Multiply(Expression.Constant(-1.0), z);

        Expression? result = InvokeSubstractionOfEqualsElements(simplifier, left, right);

        Assert.IsNotNull(result, "The rule must recognize (2-3) and -1 as equal after simplifying the unfolded coefficient.");
        var multiply = (BinaryExpression)result!;
        Assert.AreEqual(ExpressionType.Multiply, multiply.NodeType);

        // Mission C3c: the factored product is canonical, so its operands follow the canonical order of their keys.
        bool coefficientFirst = ReferenceEquals(unfoldedCoefficient, multiply.Left);
        // Mission C3d: the coefficient x - z of the factored product is the canonical sum of the coefficients, (0 - z) + x.
        var differenceOfVariables = (BinaryExpression)(coefficientFirst ? multiply.Right : multiply.Left);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Expression.Add(Expression.Subtract(Expression.Constant(0.0), z), x), differenceOfVariables), differenceOfVariables.ToString());
        Assert.IsTrue(ReferenceEquals(x, ((BinaryExpression)differenceOfVariables).Right));
        Assert.IsTrue(ReferenceEquals(z, ((BinaryExpression)((BinaryExpression)differenceOfVariables).Left).Right));
        Assert.IsTrue(ReferenceEquals(unfoldedCoefficient, coefficientFirst ? multiply.Left : multiply.Right));
    }

    /// <summary>
    /// The final cancellation check in <c>SubstractionOfEqualsElements</c> (<c>if (Equals(leftleft,
    /// rightleft)) return 0;</c>, reached AFTER the swap performed by the earlier branches) must also
    /// recognize an unfolded coefficient: <c>SubstractionOfEqualsElements(Subtract((2-3)*x, (-1)*x))</c>
    /// must fully cancel to the numeric constant <c>0</c>, not fall through to a <c>Multiply(Subtract(...),
    /// ...)</c> factoring result.
    /// </summary>
    [TestMethod]
    public void SecondPassSubtract_UnfoldedCoefficient_CancelsToZero()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");

        Expression unfoldedCoefficient = Expression.Subtract(Expression.Constant(2.0), Expression.Constant(3.0));
        Expression left = Expression.Multiply(unfoldedCoefficient, x);
        Expression right = Expression.Multiply(Expression.Constant(-1.0), x);

        Expression? result = InvokeSubstractionOfEqualsElements(simplifier, left, right);

        Assert.IsNotNull(result);
        var constant = (ConstantExpression)result!;
        Assert.AreEqual(0.0, (double)constant.Value!);
    }

    /// <summary>
    /// End-to-end (public <c>Simplify(Expression)</c>) confirmation that the second-pass factoring shape
    /// from <see cref="SecondPassAdd_UnfoldedCoefficient_RecognizesEqualityAfterSimplifying"/> is reachable
    /// through ordinary nested source expressions, not only via direct reflection:
    /// <c>((a + b)*x - b*x) + a*z</c> simplifies to <c>(x + z) * ((a + b) - b)</c>. The inner <c>(a + b)*x - b*x</c>
    /// factors first, to the still-unfolded <c>((a + b) - b)*x</c> (per <c>TransformCore</c> "returns immediately" -
    /// see this class's remarks), and that unfixed-point result becomes the outer <c>AdditionOfEqualsElements</c>
    /// call's own <c>left</c> operand; the outer probe must simplify <c>(a + b) - b</c> to <c>a</c> to recognize it as
    /// the right term's coefficient.
    /// </summary>
    /// <remarks>
    /// Until S5 P14 this scenario used constant coefficients, <c>(2*x + 3*x) + 5*z -&gt; (x + z) * (2 + 3)</c>.
    /// P14 folds a constant coefficient pair in the first pass, so the unfolded coefficient is now reached with an
    /// opaque one that contains no constant at all, so that no constant folding or aggregation can remove it.
    /// <c>(a + b) - b</c> is structurally different from <c>a</c> before simplification (checked below; an operand
    /// swap such as <c>a + 2</c> against <c>2 + a</c> would not do, because the raw comparison already treats
    /// addition as commutative), so the factoring proves the comparison-simplification path, and the result keeping
    /// the raw <c>(a + b) - b</c> proves the coefficient reached the comparison unfolded. The diagnostic capture
    /// confirms that the factor probe simplified that subtraction for comparison. The scenario gives the same tree
    /// before and after P14; the constant variant moved to
    /// <c>ExpressionSimplifierFactoringCoefficientTests.Simplify_NestedFactoringWithConstantCoefficients_FoldsInFirstPass</c>.
    /// </remarks>
    [TestMethod]
    public void EndToEnd_NestedAdditionOfEqualsElements_ProducesSecondPassFactoredShape()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression z = Expression.Parameter(typeof(double), "z");
        ParameterExpression a = Expression.Parameter(typeof(double), "a");
        ParameterExpression b = Expression.Parameter(typeof(double), "b");
        Expression source = BuildOpaqueSecondPassSource(x, z, a, b);

        Assert.IsFalse(
            ExpressionComparer.StructuralEqualsRaw(Expression.Subtract(Expression.Add(a, b), b), a),
            "Precondition: the unfolded coefficient differs from the right term's coefficient before simplification.");

        Expression result = simplifier.Simplify(source);

        AssertOpaqueSecondPassShape(result, x, z, a, b);
        // Mission C3d: the built-in type builds the canonical coefficient itself, so its outer comparison no longer simplifies the
        // unfolded coefficient; a derived simplifier keeps the historical rules and still proves the comparison-simplification path.
        AssertFactorProbeSimplifiedUnfoldedCoefficient(() => new MinimalDerivedSimplifier().Simplify(source));
    }

    // ------------------------------------------------------------------------------------------
    // Ordinary factor-match and near-miss branches (positive/negative controls)
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Positive control: the ordinary, no-second-pass-needed shape <c>a*x + b*x</c> (with the SAME
    /// <see cref="ParameterExpression"/> instance used on both sides) must still factor to
    /// <c>(a+b)*x</c>, exactly like before this stage's change.
    /// </summary>
    /// <remarks>
    /// Until S5 P14 this control used the constant coefficients <c>2</c> and <c>3</c> and asserted the unevaluated
    /// <c>(2+3)</c>; P14 folds that pair, so the control keeps its structural assertions on the opaque coefficients
    /// <c>a</c> and <c>b</c>, which the rule combines unchanged before and after P14. The folded constant case is
    /// covered by <c>ExpressionSimplifierFactoringCoefficientTests</c>.
    /// </remarks>
    [TestMethod]
    public void OrdinaryFactorMatch_SameReferenceVariable_StillFactors()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression a = Expression.Parameter(typeof(double), "a");
        ParameterExpression b = Expression.Parameter(typeof(double), "b");
        Expression left = Expression.Multiply(a, x);
        Expression right = Expression.Multiply(b, x);

        Expression? result = InvokeAdditionOfEqualsElements(simplifier, left, right);

        Assert.IsNotNull(result);
        var multiply = (BinaryExpression)result!;
        Assert.AreEqual(ExpressionType.Multiply, multiply.NodeType);

        // Mission C3c: the canonical product x * (a + b), the parameter first (it was (a + b) * x, which a second call reordered).
        Assert.IsTrue(ReferenceEquals(x, multiply.Left));
        var coefficient = (BinaryExpression)multiply.Right;
        Assert.AreEqual(ExpressionType.Add, coefficient.NodeType);
        Assert.IsTrue(ReferenceEquals(a, coefficient.Left));
        Assert.IsTrue(ReferenceEquals(b, coefficient.Right));
    }

    /// <summary>
    /// Negative control: when none of the four candidate comparisons match (different coefficients AND
    /// different variables on each side), <c>AdditionOfEqualsElements</c> must return <see langword="null"/>,
    /// exactly like before this stage's change.
    /// </summary>
    [TestMethod]
    public void NearMiss_NoCandidateMatches_ReturnsNull()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression a = Expression.Parameter(typeof(double), "a");
        ParameterExpression b = Expression.Parameter(typeof(double), "b");
        Expression left = Expression.Multiply(Expression.Constant(2.0), a);
        Expression right = Expression.Multiply(Expression.Constant(3.0), b);

        Expression? result = InvokeAdditionOfEqualsElements(simplifier, left, right);

        Assert.IsNull(result);
    }

    // ------------------------------------------------------------------------------------------
    // Unsupported-node-kind conservatism/reflexivity
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Same-instance reflexivity for an unsupported node kind (<see cref="ConditionalExpression"/>, not one
    /// of the seven structural kinds <see cref="ExpressionComparer"/> understands): using the EXACT SAME
    /// <see cref="ConditionalExpression"/> instance as both <c>leftright</c> and <c>rightright</c> must still
    /// factor successfully, because the top-level <see cref="ExpressionComparer.TryFastPathEquals"/> check
    /// (reused unchanged by the probe) recognizes reference equality before ever attempting a structural
    /// comparison this comparer does not understand.
    /// </summary>
    [TestMethod]
    public void UnsupportedNodeKind_SameInstance_StillFactorsViaReferenceFastPath()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression test = Expression.Parameter(typeof(bool), "test");
        Expression sharedUnsupported = Expression.Condition(test, Expression.Constant(1.0), Expression.Constant(2.0));

        Expression left = Expression.Multiply(Expression.Constant(2.0), sharedUnsupported);
        Expression right = Expression.Multiply(Expression.Constant(3.0), sharedUnsupported);

        Expression? result = InvokeAdditionOfEqualsElements(simplifier, left, right);

        Assert.IsNotNull(result, "Two references to the SAME unsupported-node instance must still be recognized as equal via the reference-equality fast path.");
        var multiply = (BinaryExpression)result!;
        Assert.IsTrue(ReferenceEquals(sharedUnsupported, multiply.Right));
    }

    /// <summary>
    /// Conservatism for an unsupported node kind: two DISTINCT but structurally identical instances of a family the
    /// comparer does not understand (here an extension node, an R4 family; a block until ETC R2, an index access until ETC R3)
    /// must NOT be conflated - <c>AdditionOfEqualsElements</c> must return <see langword="null"/>. Conditionals were the example
    /// before ETC R1c; they are compared structurally since (C-04), and two identical pure conditionals are now factored. (This
    /// calls the rule directly, past the effect gate of ETC R1b: an index access, compared structurally since ETC R3, is still
    /// never merged by the simplifier itself because it is not inert, see <c>ExpressionTreeR3EffectTests</c>.)
    /// </summary>
    [TestMethod]
    public void UnsupportedNodeKind_DistinctInstances_AreNotConflated()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression test = Expression.Parameter(typeof(bool), "test");
        Expression left = Expression.Multiply(Expression.Constant(2.0), new Coverage.ReducibleCatalogExtension(Expression.Condition(test, Expression.Constant(1.0), Expression.Constant(2.0))));
        Expression right = Expression.Multiply(Expression.Constant(3.0), new Coverage.ReducibleCatalogExtension(Expression.Condition(test, Expression.Constant(1.0), Expression.Constant(2.0))));

        Expression? result = InvokeAdditionOfEqualsElements(simplifier, left, right);

        Assert.IsNull(result, "Two distinct, structurally-identical unsupported-node instances must not be conflated.");

        Expression conditionalLeft = Expression.Multiply(Expression.Constant(2.0), Expression.Condition(test, Expression.Constant(1.0), Expression.Constant(2.0)));
        Expression conditionalRight = Expression.Multiply(Expression.Constant(3.0), Expression.Condition(test, Expression.Constant(1.0), Expression.Constant(2.0)));
        Assert.IsNotNull(InvokeAdditionOfEqualsElements(simplifier, conditionalLeft, conditionalRight), "Two identical pure conditionals are one term since R1c.");
    }

    // ------------------------------------------------------------------------------------------
    // Opaque/hostile constants: the public, non-safe comparer policy - never StructuralEqualsRaw's safe
    // policy - and exception behavior must both be preserved exactly.
    // ------------------------------------------------------------------------------------------

    /// <summary>Marker exception used by <see cref="HostileConstant"/> to prove its <see cref="object.Equals(object)"/> is actually invoked (the non-safe policy), and that the resulting exception propagates unmodified.</summary>
    private sealed class HostileConstantException : Exception { }

    /// <summary>A reference-type constant value whose <see cref="object.Equals(object?)"/> records a call and then throws, so a test can prove it was invoked exactly once and that the exception was not swallowed.</summary>
    private sealed class HostileConstant
    {
        /// <summary>The number of times <see cref="object.Equals(object)"/> has been called.</summary>
        public int EqualsCallCount { get; private set; }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            EqualsCallCount++;
            throw new HostileConstantException();
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 0;
    }

    /// <summary>
    /// <c>AdditionOfEqualsElements</c> must still use the PUBLIC, non-safe constant policy (never
    /// <see cref="ExpressionComparer.StructuralEqualsRaw(Expression?, Expression?)"/>'s safe-constant
    /// policy): comparing two method-call terms that each embed a DIFFERENT <see cref="HostileConstant"/>
    /// instance must actually invoke <see cref="HostileConstant.Equals(object?)"/> (proving the non-safe
    /// policy is still in effect) exactly once (proving the new per-invocation cache does not cause it to
    /// run MORE than the single, unmodified comparison would have), and the resulting exception must
    /// propagate out of the rule unmodified (preserving pre-existing exception behavior), not be swallowed
    /// or converted into a <see langword="null"/> "rule did not fire" result.
    /// </summary>
    [TestMethod]
    public void HostileConstant_NonSafePolicyInvokesUserEqualsOnceAndPropagatesException()
    {
        var simplifier = new ExpressionSimplifier();
        var hostileLeft = new HostileConstant();
        var hostileRight = new HostileConstant();

        // leftleft/rightleft (2 vs 3) and any leftleft/rightright, leftright/rightleft cross-comparisons
        // never reach the hostile constants (NodeType mismatch short-circuits first); only the final
        // leftright-vs-rightright comparison (both MethodCallExpression, same Method) recurses into the
        // hostile constants' own Equals.
        Expression left = Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(hostileLeft));
        Expression right = Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(hostileRight));

        TargetInvocationException thrown = Assert.ThrowsExactly<TargetInvocationException>(
            () => InvokeAdditionOfEqualsElements(simplifier, left, right));

        Assert.IsInstanceOfType<HostileConstantException>(thrown.InnerException);
        Assert.AreEqual(1, hostileLeft.EqualsCallCount, "The hostile constant's Equals must be invoked exactly once - not zero (which would mean the safe policy was silently substituted) and not more than once (which would mean the new cache re-ran the comparison redundantly).");
    }

    // ------------------------------------------------------------------------------------------
    // Bound lambda parameters / S4 scope isolation
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// The second-pass factoring shape from
    /// <see cref="EndToEnd_NestedAdditionOfEqualsElements_ProducesSecondPassFactoredShape"/> must produce
    /// the SAME shape when the parameters are BOUND lambda parameters instead of free parameters: the S4
    /// ambient lexical-scope stack is open around the whole call, and each nested
    /// <see cref="ExpressionComparer.SimplifyForComparison(Expression)"/> call the probe performs must
    /// still establish its own independent, self-contained top-level scope boundary (see
    /// <see cref="ExpressionSimplifier"/>'s "Independent top-level calls" remarks) rather than leaking the
    /// ambient bound-parameter scope into - or losing it from - the cached simplified forms.
    /// </summary>
    /// <remarks>
    /// Uses the opaque coefficient <c>(a + b) - b</c> for the reason given on
    /// <see cref="EndToEnd_NestedAdditionOfEqualsElements_ProducesSecondPassFactoredShape"/> (S5 P14 folds the
    /// former constant coefficient <c>2 + 3</c>). A second lambda reuses the parameter names with distinct
    /// instances, so a leaked or confused scope would surface as a wrong reference below.
    /// </remarks>
    [TestMethod]
    public void BoundLambdaEndToEnd_SecondPassFactoring_ProducesSameShapeAsFreeParameters()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression z = Expression.Parameter(typeof(double), "z");
        ParameterExpression a = Expression.Parameter(typeof(double), "a");
        ParameterExpression b = Expression.Parameter(typeof(double), "b");

        Expression body = BuildOpaqueSecondPassSource(x, z, a, b);
        Expression<Func<double, double, double, double, double>> source = Expression.Lambda<Func<double, double, double, double, double>>(body, x, z, a, b);

        var result = (Expression<Func<double, double, double, double, double>>)simplifier.Simplify(source);

        AssertOpaqueSecondPassShape(result.Body, x, z, a, b);
        CollectionAssert.AreEqual(new[] { x, z, a, b }, result.Parameters.ToArray());

        Func<double, double, double, double, double> compiledSource = source.Compile();
        Func<double, double, double, double, double> compiledResult = result.Compile();
        foreach ((double xv, double zv, double av, double bv) in new[] { (1.0, 2.0, 3.0, 4.0), (-3.5, 0.25, -2.0, 0.5), (0.0, 10.0, 0.5, -1.0) })
        {
            Assert.AreEqual(compiledSource(xv, zv, av, bv), compiledResult(xv, zv, av, bv), 1e-9);
        }

        // Same names, distinct instances, simplified by the same simplifier instance: each lambda keeps its own parameters.
        ParameterExpression otherX = Expression.Parameter(typeof(double), "x");
        ParameterExpression otherZ = Expression.Parameter(typeof(double), "z");
        ParameterExpression otherA = Expression.Parameter(typeof(double), "a");
        ParameterExpression otherB = Expression.Parameter(typeof(double), "b");
        var other = (LambdaExpression)simplifier.Simplify(Expression.Lambda(BuildOpaqueSecondPassSource(otherX, otherZ, otherA, otherB), otherX, otherZ, otherA, otherB));
        AssertOpaqueSecondPassShape(other.Body, otherX, otherZ, otherA, otherB);
        // Mission C3d: the built-in type builds the canonical coefficient itself, so its outer comparison no longer simplifies the
        // unfolded coefficient; a derived simplifier keeps the historical rules and still proves the comparison-simplification path.
        AssertFactorProbeSimplifiedUnfoldedCoefficient(() => new MinimalDerivedSimplifier().Simplify(source));
    }

    /// <summary>Builds <c>((a + b)*x - b*x) + a*z</c>, whose inner factoring yields the unfolded coefficient <c>(a + b) - b</c>.</summary>
    /// <param name="x">The factor of the inner difference.</param>
    /// <param name="z">The factor of the outer term.</param>
    /// <param name="a">The coefficient of the outer term.</param>
    /// <param name="b">The opaque part that cancels in the unfolded coefficient.</param>
    /// <returns>The source expression.</returns>
    private static Expression BuildOpaqueSecondPassSource(ParameterExpression x, ParameterExpression z, ParameterExpression a, ParameterExpression b)
        => Expression.Add(
            Expression.Subtract(Expression.Multiply(Expression.Add(a, b), x), Expression.Multiply(b, x)),
            Expression.Multiply(a, z));

    /// <summary>
    /// Asserts <c>a * (x + z)</c>: before mission C3d the result was <c>(x + z) * ((a + b) - b)</c>, the coefficient exactly as
    /// the inner factoring built it, which only the next call reduced to <c>a</c>; the inner factoring now builds the canonical
    /// coefficient <c>a</c> itself.
    /// </summary>
    /// <param name="result">The simplified expression.</param>
    /// <param name="x">The expected left variable.</param>
    /// <param name="z">The expected right variable.</param>
    /// <param name="a">The expected surviving coefficient parameter.</param>
    /// <param name="b">The expected cancelling coefficient parameter.</param>
    private static void AssertOpaqueSecondPassShape(Expression result, ParameterExpression x, ParameterExpression z, ParameterExpression a, ParameterExpression b)
    {
        // Mission C3d: the inner factoring builds the canonical coefficient of (a + b) - b, which is a, so the outer factoring
        // gives a * (x + z) in the first pass; the factor probe still simplified the unfolded coefficient for its comparison
        // (AssertFactorProbeSimplifiedUnfoldedCoefficient), which is what these scenarios prove.
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(Expression.Multiply(a, Expression.Add(x, z)), result), result.ToString());
        Assert.IsTrue(ReferenceEquals(a, ((BinaryExpression)result).Left));
        Assert.IsFalse(ReferenceEquals(b, ((BinaryExpression)result).Left), "the cancelling coefficient b is gone");
    }

    /// <summary>
    /// Runs <paramref name="simplify"/> under diagnostic capture and asserts that the factor probe simplified a
    /// subtraction (the unfolded coefficient; no other subtraction remains once the inner factoring has run) for
    /// comparison.
    /// </summary>
    /// <param name="simplify">The simplification to observe.</param>
    private static void AssertFactorProbeSimplifiedUnfoldedCoefficient(Action simplify)
    {
        ExpressionComparer.BeginDiagnosticCapture();
        try
        {
            simplify();
            var events = ExpressionComparer.EndDiagnosticCapture();
            Assert.IsTrue(
                events.Any(e => e.Origin == ExpressionComparer.ComparisonOrigin.FactorEqualityProbe && e.RootNodeType == ExpressionType.Subtract),
                "The factor probe must simplify the unfolded (a + b) - b coefficient for comparison.");
        }
        finally
        {
            if (ExpressionComparer.IsDiagnosticCaptureActive) ExpressionComparer.EndDiagnosticCapture();
        }
    }

    // ------------------------------------------------------------------------------------------
    // Derived ExpressionSimplifier subclass compatibility
    // ------------------------------------------------------------------------------------------

    /// <summary>A minimal <see cref="ExpressionSimplifier"/> subclass with no overrides, used to prove the modified protected rule methods behave identically for a derived type. Neither <c>AdditionOfEqualsElements</c> nor <c>SubstractionOfEqualsElements</c> is declared <see langword="virtual"/>, so a subclass cannot override their behavior; this test exists to pin that the inherited behavior is unchanged rather than to exercise any override.</summary>
    private sealed class MinimalDerivedSimplifier : ExpressionSimplifier
    {
    }

    /// <summary>
    /// The second-pass factoring shape from
    /// <see cref="SecondPassAdd_UnfoldedCoefficient_RecognizesEqualityAfterSimplifying"/> must be identical
    /// when invoked through a derived <see cref="ExpressionSimplifier"/> subclass with no overrides.
    /// </summary>
    [TestMethod]
    public void DerivedSimplifier_SecondPassFactoring_MatchesExactType()
    {
        var simplifier = new MinimalDerivedSimplifier();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression z = Expression.Parameter(typeof(double), "z");

        Expression unfoldedCoefficient = Expression.Add(Expression.Constant(2.0), Expression.Constant(3.0));
        Expression left = Expression.Multiply(unfoldedCoefficient, x);
        Expression right = Expression.Multiply(Expression.Constant(5.0), z);

        Expression? result = InvokeAdditionOfEqualsElements(simplifier, left, right);

        Assert.IsNotNull(result);
        var multiply = (BinaryExpression)result!;
        Assert.AreEqual(ExpressionType.Multiply, multiply.NodeType);
        var sumOfVariables = (BinaryExpression)multiply.Left;
        Assert.IsTrue(ReferenceEquals(x, sumOfVariables.Left));
        Assert.IsTrue(ReferenceEquals(z, sumOfVariables.Right));
        Assert.IsTrue(ReferenceEquals(unfoldedCoefficient, multiply.Right));
    }

    // ------------------------------------------------------------------------------------------
    // Review round 6: caching must never reduce how many times a NESTED Simplify() call's own user
    // code runs - not just the final structural comparison's user code (see this class's remarks on
    // HostileConstant_NonSafePolicyInvokesUserEqualsOnceAndPropagatesException, which only exercised the
    // final comparison, not a nested one reached while simplifying a cached candidate).
    // ------------------------------------------------------------------------------------------

    /// <summary>A reference-type constant value whose <see cref="object.Equals(object?)"/> records a call count and returns <see langword="false"/>, without throwing - used to observe an INVOCATION COUNT rather than an exception.</summary>
    private sealed class CountingConstant
    {
        /// <summary>The number of times <see cref="object.Equals(object)"/> has been called.</summary>
        public int EqualsCallCount { get; private set; }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            EqualsCallCount++;
            return false;
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 0;
    }

    /// <summary>
    /// Reproduces review round 6's finding directly: <c>AdditionOfEqualsElements(Add((2*Call(c1) + 3*Call(c2)) * x, 7*y))</c>,
    /// where <c>c1</c>/<c>c2</c> are <see cref="CountingConstant"/> instances embedded as method-call
    /// arguments INSIDE the first candidate's own subtree (<c>leftleft</c>, i.e. the not-yet-simplified inner
    /// <c>Add</c>). <c>leftleft</c> itself participates in two separate comparisons in this shape
    /// (<c>Equals(leftleft, rightleft)</c> then <c>Equals(leftleft, rightright)</c>, since neither of the
    /// earlier branches match). Simplifying <c>leftleft</c> reaches its OWN nested
    /// <c>AdditionOfEqualsElements</c> call, whose own equality probe compares the two method-call arguments
    /// and therefore invokes <c>c1.Equals(c2)</c> - once per INDEPENDENT simplification of <c>leftleft</c>.
    /// Before caching <c>leftleft</c>'s simplified form was made conditional on
    /// <c>FactorEqualityProbe.MightInvokeUserCodeWhenSimplified</c> (this review round), the second
    /// comparison reused the FIRST comparison's cached simplification instead of re-simplifying
    /// <c>leftleft</c>, so <c>c1.Equals(c2)</c> ran only ONCE - one fewer than the uncached, pre-P3 baseline,
    /// confirmed by hand-checking the shipped pre-fix build (reverted before commit, per this file's own
    /// established manual-verification pattern) and the TRUE pre-P3 baseline both invoke it exactly TWICE.
    /// This test pins the count at 2, matching both baselines, not 1.
    /// </summary>
    [TestMethod]
    public void NestedSimplifyReachingUserCode_InvokedOncePerComparison_NotOncePerCandidate()
    {
        var simplifier = new ExpressionSimplifier();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression y = Expression.Parameter(typeof(double), "y");
        var c1 = new CountingConstant();
        var c2 = new CountingConstant();

        // Not-yet-simplified: leftleft below is exactly this raw shape, mirroring how a nested rule's own
        // unfixed-point return value would look (see this class's "second-pass" remarks) - here hand-built
        // directly, since the point under test is what happens when THIS shape is simplified more than once,
        // not how it was produced.
        Expression inner = Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(c1)),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(c2)));

        Expression left = Expression.Multiply(inner, x);
        Expression right = Expression.Multiply(Expression.Constant(7.0), y);

        Expression? result = InvokeAdditionOfEqualsElements(simplifier, left, right);

        Assert.IsNull(result, "None of the four candidate comparisons should structurally match for this shape.");
        Assert.AreEqual(2, c1.EqualsCallCount,
            "c1.Equals must run once per comparison leftleft participates in (matching the pre-P3, uncached " +
            "baseline exactly), not once per DISTINCT candidate reference - a cache must never reduce how " +
            "many times a nested Simplify() call's own user code runs.");
        Assert.AreEqual(0, c2.EqualsCallCount, "c2.Equals is never the receiver of the nested comparison (c1.Equals(c2) is called, not c2.Equals(c1)), so it must never be invoked in this shape.");
    }

    // ------------------------------------------------------------------------------------------
    // Review round 7: classifying (not-cacheable-vs-cacheable) must happen for BOTH operands before
    // simplifying EITHER one, so a comparison that ultimately falls back to the public comparer
    // reproduces its exact x-then-y simplification ORDER - not merely its final exception TYPE. Round
    // 6 classified and simplified interleaved (x, then y), so a cacheable y whose OWN simplification
    // throws was simplified - and its exception observed - before a non-cacheable x was ever touched,
    // even though the public contract (and this type's own fallback call) always attempt x first.
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Reproduces round 7's finding directly. <c>x</c> is non-cacheable (an <c>Add</c> of two
    /// <c>Multiply</c>/<c>Call</c> terms, each embedding its own <see cref="HostileConstant"/> - the exact
    /// "inner" shape from <see cref="NestedSimplifyReachingUserCode_InvokedOncePerComparison_NotOncePerCandidate"/>,
    /// which simplifies by reaching its own nested <c>AdditionOfEqualsElements</c> call whose structural
    /// argument comparison invokes <c>hostileLeft.Equals(hostileRight)</c> and throws
    /// <see cref="HostileConstantException"/>). <c>y</c> is cacheable (<c>Convert(Divide(Constant(1), Constant(0)),
    /// double)</c>, only native numeric constants). The comparer's diagnostic capture records the root node type of
    /// every operand it simplifies, so the absence of a <see cref="ExpressionType.Convert"/> root proves that <c>y</c> was
    /// never simplified before <c>x</c>'s exception ended the comparison.
    /// </summary>
    /// <remarks>
    /// Until S5 P12 <c>y</c> was <c>Divide(Constant(1.0), Constant(0.0))</c>; floating-point division by zero now
    /// folds to <c>+inf</c> instead of throwing. Until S5A-04 the integral division threw while simplifying
    /// (<c>DivideWithZeroOrOne</c>), a different exception type from <c>x</c>'s, and the propagated type identified the
    /// operand attempted first; it now declines, the division staying for evaluation, so the capture is the observable.
    /// <para>
    /// <c>left</c>/<c>right</c> share the exact same <c>Constant(5.0)</c> instance as their <c>Multiply</c>
    /// left factor, so <c>equalityProbe.Equals(leftleft, rightleft)</c> - the first check
    /// <c>AdditionOfEqualsElements</c> performs - is satisfied by <see cref="ExpressionComparer.TryFastPathEquals"/>'s
    /// <see cref="object.ReferenceEquals(object?, object?)"/> shortcut alone, WITHOUT touching the probe's cache,
    /// making <c>equalityProbe.Equals(leftright=x, rightright=y)</c> (inside that same <c>if</c> condition's
    /// short-circuited <c>&amp;&amp;</c> chain) the very first substantive comparison the probe performs - so the
    /// exception this test observes can only have come from that one call.
    /// </para>
    /// </remarks>
    [TestMethod]
    public void NonCacheableThenCacheableOperand_FallsBackWithoutSimplifyingEitherFirst_PreservesXBeforeYOrder()
    {
        var simplifier = new ExpressionSimplifier();
        var hostileLeft = new HostileConstant();
        var hostileRight = new HostileConstant();

        // Non-cacheable: reachable HostileConstant instances make MightInvokeUserCodeWhenSimplified true, and
        // simplifying this shape reaches its own nested AdditionOfEqualsElements call whose structural
        // argument comparison invokes hostileLeft.Equals(hostileRight) - see this class's remarks on
        // NestedSimplifyReachingUserCode_InvokedOncePerComparison_NotOncePerCandidate for why.
        Expression x = Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(hostileLeft)),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(hostileRight)));

        // Cacheable (only native numeric constants reachable). Its own simplification threw DivideByZeroException
        // until S5A-04; it now completes (the division is kept for evaluation), so the comparer's diagnostic capture,
        // which records the root of every operand it simplifies, proves which operand was attempted: a Convert root
        // can only be y.
        Expression y = Expression.Convert(Expression.Divide(Expression.Constant(1), Expression.Constant(0)), typeof(double));
        new ExpressionSimplifier().Simplify(y); // S5A-04: y's own simplification no longer throws.

        Expression sharedFactor = Expression.Constant(5.0);
        Expression left = Expression.Multiply(sharedFactor, x);
        Expression right = Expression.Multiply(sharedFactor, y);

        TargetInvocationException? thrown = null;
        ExpressionComparer.BeginDiagnosticCapture();
        IReadOnlyList<ExpressionComparer.ComparisonDiagnosticEvent> events;
        try
        {
            thrown = Assert.ThrowsExactly<TargetInvocationException>(() => InvokeAdditionOfEqualsElements(simplifier, left, right));
        }
        finally
        {
            events = ExpressionComparer.EndDiagnosticCapture();
        }

        Assert.IsTrue(events.Count > 0, "Precondition: the capture observed the comparison, or the order check below is vacuous.");
        Assert.IsFalse(
            events.Any(e => e.RootNodeType == ExpressionType.Convert),
            "y must not be simplified before x: x's exception ends the comparison first.");

        Exception innermost = thrown.InnerException!;
        while (innermost is TargetInvocationException { InnerException: { } nestedInner })
        {
            innermost = nestedInner;
        }

        Assert.IsInstanceOfType<HostileConstantException>(
            innermost,
            "The propagated exception must be x's HostileConstantException, matching the true pre-P3 baseline " +
            "(and ExpressionComparer.Equals's own Simplify(x)-then-Simplify(y) order) where non-cacheable x is " +
            "always attempted before cacheable y. Observing y's DivideByZeroException instead would mean y was " +
            "simplified - a side-effecting operation - during classification, before the fallback decision was " +
            "even reached, which is exactly round 6's ordering bug.");
    }
}
