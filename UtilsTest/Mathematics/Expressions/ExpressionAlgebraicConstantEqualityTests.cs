using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission OCE-I (<c>docs/expressions/OpaqueConstantEqualityArchitecture.md</c> §13, <c>docs/expressions/SimplifierFlatten.md</c> §31):
/// the contract of the integrated architecture D1g. A simplification decides its algebraic identities with the algebraic relation
/// (opaque constants by reference, no user <c>Equals</c>), the public comparer keeps its historical relation and its historical
/// preliminary simplification, the policy belongs to the operation (selected from its owner, restored when it ends), and the guard
/// of the dual convention of an algebraic operation counts only the user code that remains. Ports the six contract tests of the
/// experimental branch (<c>OceVariantContractTests</c>) without any variant switch, and adds the tests of the four algebraic sites,
/// of the operation boundaries and of the memo isolation (mutation M05).
/// </summary>
[TestClass]
public class ExpressionAlgebraicConstantEqualityTests
{
    /// <summary>The parameter of the shapes.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>The allow-listed carrier method.</summary>
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary><see cref="Math.Sin(double)"/>.</summary>
    private static readonly MethodInfo Sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;

    /// <summary><see cref="double.Sin(double)"/>, the function of the INumber trigonometric rules.</summary>
    private static readonly MethodInfo DoubleSin = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!;

    /// <summary><see cref="double.Cos(double)"/>.</summary>
    private static readonly MethodInfo DoubleCos = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;

    /// <summary><see cref="float.Sin(float)"/>.</summary>
    private static readonly MethodInfo SingleSin = typeof(float).GetMethod(nameof(float.Sin), [typeof(float)])!;

    /// <summary><see cref="float.Cos(float)"/>.</summary>
    private static readonly MethodInfo SingleCos = typeof(float).GetMethod(nameof(float.Cos), [typeof(float)])!;

    /// <summary>A measurement equal by its identifier only, counting the calls of its equality and hash.</summary>
    public sealed class Measurement(int id, double value)
    {
        /// <summary>The identifier, the only state the equality reads.</summary>
        public readonly int Id = id;

        /// <summary>The value the equality ignores.</summary>
        public readonly double Value = value;

        /// <summary>A single-precision value the equality ignores.</summary>
        public readonly float Single = (float)value;

        /// <summary>The number of calls of its equality and hash on this thread.</summary>
        [ThreadStatic]
        public static int Calls;

        /// <summary>The comparison policy of the running operation at each call of its equality, on this thread.</summary>
        [ThreadStatic]
        internal static List<ExpressionComparisonPolicy?>? PoliciesSeen;

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            Calls++;
            PoliciesSeen?.Add(ExpressionResourceBudget.ActiveSession?.ComparisonPolicy);
            return obj is Measurement other && Id == other.Id;
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            Calls++;
            return Id;
        }
    }

    /// <summary>An extension node, never read by the engine.</summary>
    private sealed class Opaque : Expression
    {
        /// <inheritdoc/>
        public override ExpressionType NodeType => ExpressionType.Extension;

        /// <inheritdoc/>
        public override Type Type => typeof(double);
    }

    /// <summary>The carrier term <c>c * Truncate((value as double?) ?? 1)</c>.</summary>
    /// <param name="c">The coefficient.</param>
    /// <param name="value">The opaque value.</param>
    /// <returns>The term.</returns>
    private static Expression Term(double c, object value)
        => Expression.Multiply(Expression.Constant(c), Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), Expression.Constant(1.0))));

    /// <summary>A subtracted chain of carrier terms over <paramref name="values"/>.</summary>
    /// <param name="values">The opaque values.</param>
    /// <returns>The chain.</returns>
    private static Expression Chain(IReadOnlyList<object> values)
    {
        Expression result = Term(100, values[0]);
        for (int i = 1; i < values.Count; i++) result = Expression.Subtract(result, Term(i + 2, values[i]));
        return result;
    }

    /// <summary>The read of <see cref="Measurement.Value"/> through a new constant node holding <paramref name="measurement"/>.</summary>
    /// <param name="measurement">The receiver.</param>
    /// <returns>The field read.</returns>
    private static Expression Read(Measurement measurement) => Expression.Field(Expression.Constant(measurement), nameof(Measurement.Value));

    /// <summary>Evaluates with <c>x = 3</c>.</summary>
    /// <param name="e">The expression.</param>
    /// <returns>The value.</returns>
    private static double Evaluate(Expression e) => Expression.Lambda<Func<double, double>>(e, X).Compile()(3.0);

    /// <summary>Evaluates a single-precision expression with <c>x = 3</c>.</summary>
    /// <param name="e">The expression.</param>
    /// <returns>The value.</returns>
    private static float EvaluateSingle(Expression e) => Expression.Lambda<Func<double, float>>(e, X).Compile()(3.0);

    /// <summary>Simplifies with a fresh simplifier.</summary>
    /// <param name="e">The expression.</param>
    /// <returns>The simplified expression.</returns>
    private static Expression Simplify(Expression e) => new ExpressionSimplifier().Simplify(e);

    // ------------------------------------------------------------------------------------------------------------------------------
    // The six contracts of the experimental branch.
    // ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>A simplification makes no user call: the opaque constants are compared by reference.</summary>
    [TestMethod]
    public void Simplification_CallsNoUserEquality()
    {
        Measurement.Calls = 0;
        object[] values = [.. Enumerable.Range(0, 7).Select(i => (object)new Measurement(i, i))];
        _ = Simplify(Chain(values));
        _ = Simplify(Expression.Add(Expression.Negate(Term(3, values[1])), Chain(values)));
        object[] equal = [.. Enumerable.Range(0, 7).Select(i => (object)new Measurement(1, i))];
        _ = Simplify(Chain(equal));
        Assert.AreEqual(0, Measurement.Calls);
    }

    /// <summary>A business equality is never a proof of substitutability: field reads of two equal objects keep their values.</summary>
    [TestMethod]
    public void BusinessEquality_IsNotAProofOfSubstitutability()
    {
        Expression a = Read(new Measurement(1, 1.0));
        Expression b = Read(new Measurement(1, 2.0));
        Expression[] shapes =
        [
            Expression.Subtract(a, b),
            Expression.Add(a, b),
            Expression.Multiply(a, b),
            Expression.Add(Expression.Multiply(X, a), Expression.Multiply(X, b)),
            Expression.Subtract(Expression.Multiply(a, X), Expression.Multiply(b, X)),
            Expression.Subtract(Expression.Call(Sin, a), Expression.Call(Sin, b)),
        ];
        Measurement.Calls = 0;
        foreach (Expression shape in shapes)
        {
            Assert.AreEqual(Evaluate(shape), Evaluate(Simplify(shape)), 1e-12, shape.ToString());
        }

        Assert.AreEqual(0, Measurement.Calls);

        // The same object is still one value: its reads merge.
        Assert.AreEqual("0", Simplify(Expression.Subtract(a, a)).ToString());
    }

    /// <summary>Two free parameters of the same name and type stay distinct (mutation M04).</summary>
    [TestMethod]
    public void HomonymousFreeParameters_StayDistinct()
    {
        ParameterExpression first = Expression.Parameter(typeof(double), "p");
        ParameterExpression second = Expression.Parameter(typeof(double), "p");
        Assert.AreNotEqual("0", Simplify(Expression.Subtract(first, second)).ToString());
        Assert.AreEqual("0", Simplify(Expression.Subtract(first, first)).ToString());
        Assert.AreNotEqual("(p ** 2)", Simplify(Expression.Multiply(first, second)).ToString());
    }

    /// <summary>A derived simplifier whose finalization calls the public comparer, recording its answers and its policy.</summary>
    private sealed class ReentrantSimplifier : ExpressionSimplifier
    {
        /// <summary>The pair the hook compares.</summary>
        public (Expression Left, Expression Right) Pair;

        /// <summary>The answers of the public comparer.</summary>
        public List<bool> Answers { get; } = [];

        /// <summary>The policy of the hook's own operation, at each call.</summary>
        public List<ExpressionComparisonPolicy> HookPolicies { get; } = [];

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            if (Answers.Count < 3)
            {
                HookPolicies.Add(ExpressionResourceBudget.RunningComparisonPolicy);
                Answers.Add(ExpressionComparer.Default.Equals(Pair.Left, Pair.Right));
                HookPolicies.Add(ExpressionResourceBudget.RunningComparisonPolicy);
            }

            return base.FinalizeExpression(e, parameters);
        }
    }

    /// <summary>
    /// A public comparison started inside a simplification (a derived simplifier's hook) applies the historical policy of the public
    /// comparer, never the algebraic policy of the operation it is nested in (mutation M12): it keeps the historical answer, and the
    /// simplification's policy is restored when it returns.
    /// </summary>
    [TestMethod]
    public void ReentrantPublicComparison_KeepsTheHistoricalPolicy()
    {
        Expression difference = Expression.Subtract(Read(new Measurement(1, 1.0)), Read(new Measurement(1, 2.0)));
        bool outside = ExpressionComparer.Default.Equals(difference, Expression.Constant(0.0));
        Assert.IsTrue(outside, "the historical public answer (kept on purpose, §24 of the mission)");

        var simplifier = new ReentrantSimplifier { Pair = (difference, Expression.Constant(0.0)) };
        Measurement.PoliciesSeen = [];
        try
        {
            _ = simplifier.Simplify(Expression.Add(X, Expression.Constant(1.0)));
            Assert.IsTrue(simplifier.Answers.Count > 0);
            Assert.IsTrue(simplifier.Answers.All(answer => answer), string.Join(",", simplifier.Answers));
            Assert.IsTrue(simplifier.HookPolicies.All(policy => policy == ExpressionComparisonPolicy.Algebraic));
            Assert.IsTrue(Measurement.PoliciesSeen.Count > 0, "the public comparison calls the business equality");
            Assert.IsTrue(Measurement.PoliciesSeen.All(policy => policy == ExpressionComparisonPolicy.PublicLegacy));
        }
        finally
        {
            Measurement.PoliciesSeen = null;
        }
    }

    /// <summary>
    /// The guard of the dual convention still suspends it for the user code that remains (mutations M08, M09, M14): an extension node,
    /// a numeric-like value; an opaque value whose only user code is its equality no longer does.
    /// </summary>
    [TestMethod]
    public void Guard_StillCoversTheRemainingUserCode()
    {
        ParameterExpression y = Expression.Parameter(typeof(double), "y");
        Expression plain = Expression.Subtract(Expression.Multiply(Expression.Constant(2.0), X), Expression.Multiply(Expression.Constant(3.0), y));
        string dual = Simplify(plain).ToString();
        Assert.IsTrue(dual.Contains("-3 * y", StringComparison.Ordinal), dual);
        string guarded = Simplify(Expression.Add(plain, new Opaque())).ToString();
        Assert.IsTrue(guarded.Contains("0 - (3 * y)", StringComparison.Ordinal), guarded);
        string opaqueOnly = Simplify(Expression.Add(plain, Term(5, new Version(1, 0)))).ToString();
        Assert.IsTrue(opaqueOnly.Contains("-3 * y", StringComparison.Ordinal), "an opaque value without conversion takes the convention: " + opaqueOnly);
        string business = Simplify(Expression.Add(plain, Term(5, new Measurement(1, 1)))).ToString();
        Assert.IsTrue(business.Contains("-3 * y", StringComparison.Ordinal), "a business equality no longer suspends it: " + business);
        string numeric = Simplify(Expression.Add(plain, Term(5, new System.Numerics.BigInteger(4)))).ToString();
        Assert.IsTrue(numeric.Contains("0 - (3 * y)", StringComparison.Ordinal), "a numeric-like value keeps the guard: " + numeric);
    }

    /// <summary>The public equality and hash of one comparer agree on trees holding opaque values (equal trees hash equally, M13).</summary>
    [TestMethod]
    public void PublicEqualityAndHash_AreConsistent()
    {
        var pairs = new List<(Expression, Expression)>();
        for (int n = 2; n <= 5; n++)
        {
            object[] left = [.. Enumerable.Range(0, n).Select(i => (object)new Measurement(i, i))];
            object[] right = [.. Enumerable.Range(0, n).Select(i => (object)new Measurement(i, i + 10))];
            pairs.Add((Chain(left), Chain(right)));
            pairs.Add((Chain(left), Chain(left)));
        }

        int equalPairs = 0;
        foreach ((Expression x, Expression y) in pairs)
        {
            if (ExpressionComparer.Default.Equals(x, y))
            {
                equalPairs++;
                Assert.AreEqual(ExpressionComparer.Default.GetHashCode(x), ExpressionComparer.Default.GetHashCode(y), x + " / " + y);
            }
        }

        Assert.AreEqual(pairs.Count, equalPairs, "business-equal chains stay equal for the public comparer");
    }

    // ------------------------------------------------------------------------------------------------------------------------------
    // The four algebraic sites.
    // ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>FactorEqualityProbe</c> (sums, differences, binary factorings, cancellations): reads of two business-equal objects are never
    /// merged, cancelled or factored; reads of one object are, through a shared node or a structural copy of its constant.
    /// </summary>
    [TestMethod]
    public void FactorProbe_KeepsDistinctObjectsApart_AndMergesOneObject()
    {
        var first = new Measurement(1, 1.0);
        var second = new Measurement(1, 2.0);
        Measurement.Calls = 0;
        Func<Expression, Expression, Expression>[] shapes =
        [
            (a, b) => Expression.Add(a, b),
            (a, b) => Expression.Subtract(a, b),
            (a, b) => Expression.Add(Expression.Multiply(X, a), Expression.Multiply(X, b)),
            (a, b) => Expression.Subtract(Expression.Multiply(a, X), Expression.Multiply(b, X)),
            (a, b) => Expression.Subtract(Expression.Add(Expression.Multiply(Expression.Constant(2.0), a), X), Expression.Multiply(Expression.Constant(2.0), b)),
            (a, b) => Expression.Add(Expression.Multiply(Expression.Constant(3.0), a), Expression.Multiply(Expression.Constant(4.0), b)),
        ];
        foreach (Func<Expression, Expression, Expression> shape in shapes)
        {
            Expression distinct = shape(Read(first), Read(second));
            Assert.AreEqual(Evaluate(distinct), Evaluate(Simplify(distinct)), 1e-12, distinct.ToString());

            Expression shared = Read(first);
            Expression sameNode = shape(shared, shared);
            Expression copy = shape(Read(first), Read(first));
            Expression simplifiedShared = Simplify(sameNode);
            Expression simplifiedCopy = Simplify(copy);
            Assert.AreEqual(Evaluate(sameNode), Evaluate(simplifiedShared), 1e-12, sameNode.ToString());
            Assert.AreEqual(simplifiedShared.ToString(), simplifiedCopy.ToString(), "a structural copy of one object is the same value");
            Assert.AreNotEqual(Simplify(distinct).ToString(), simplifiedCopy.ToString(), "two objects are never merged like one: " + distinct);
        }

        Assert.AreEqual(0, Measurement.Calls);
        Assert.AreEqual("0", Simplify(Expression.Subtract(Read(first), Read(first))).ToString());
        Assert.AreEqual("(2 * value(UtilsTest.Mathematics.Expressions.ExpressionAlgebraicConstantEqualityTests+Measurement).Value)", Simplify(Expression.Add(Read(first), Read(first))).ToString());
    }

    /// <summary>
    /// <c>AdditionWithNegate</c> (<c>EqualsKeepingSimplifiedForms</c>): <c>a + (-b)</c> and <c>(-a) + b</c> of two business-equal objects
    /// whose values differ are not cancelled; of one object they are; plain arithmetic still reuses its prepared forms (S5 P16).
    /// </summary>
    [TestMethod]
    public void NegatedAddition_CancelsOneObjectOnly()
    {
        var first = new Measurement(1, 1.0);
        var second = new Measurement(1, 2.0);
        Measurement.Calls = 0;
        Expression[] distinct =
        [
            Expression.Add(Read(first), Expression.Negate(Read(second))),
            Expression.Add(Expression.Negate(Read(first)), Read(second)),
        ];
        foreach (Expression shape in distinct)
        {
            Expression simplified = Simplify(shape);
            Assert.AreNotEqual("0", simplified.ToString(), shape.ToString());
            Assert.AreEqual(Evaluate(shape), Evaluate(simplified), 1e-12, shape.ToString());
        }

        Assert.AreEqual("0", Simplify(Expression.Add(Read(first), Expression.Negate(Read(first)))).ToString());
        Assert.AreEqual("0", Simplify(Expression.Add(Expression.Negate(Read(first)), Read(first))).ToString());
        Assert.AreEqual("0", Simplify(Expression.Add(Expression.Multiply(Expression.Constant(2.0), X), Expression.Negate(Expression.Multiply(Expression.Constant(2.0), X)))).ToString());
        Assert.AreEqual(0, Measurement.Calls);
    }

    /// <summary>
    /// <c>MultiplicationOfEqualsElements</c>: the product of two reads of business-equal objects is not the square of one read; the
    /// product of two reads of one object is.
    /// </summary>
    [TestMethod]
    public void Product_SquaresOneObjectOnly()
    {
        var first = new Measurement(1, 3.0);
        var second = new Measurement(1, 5.0);
        Measurement.Calls = 0;
        Expression distinct = Expression.Multiply(Read(first), Read(second));
        Expression simplified = Simplify(distinct);
        Assert.IsFalse(simplified.ToString().Contains("**", StringComparison.Ordinal), simplified.ToString());
        Assert.AreEqual(15.0, Evaluate(simplified), 1e-12);

        Expression same = Simplify(Expression.Multiply(Read(first), Read(first)));
        Assert.AreEqual("(value(UtilsTest.Mathematics.Expressions.ExpressionAlgebraicConstantEqualityTests+Measurement).Value ** 2)", same.ToString());
        Assert.AreEqual(9.0, Evaluate(same), 1e-12);
        Assert.AreEqual(0, Measurement.Calls);
    }

    /// <summary>
    /// The trigonometric identities of the INumber rules (<c>AdditionOfCos2andSin2Number</c>, <c>TryMatchTrigonometricPair</c>):
    /// <c>sin²(a) + cos²(b)</c> and <c>sin(a) / cos(b)</c> over reads of two business-equal objects whose values differ are not rewritten
    /// (here <c>sin²(0) + cos²(π/2)</c>, clearly not 1); over two reads of one object they are, for <see cref="double"/> and, for the
    /// quotient, <see cref="float"/> (ordinary powers are <see cref="double"/> only). On <c>master</c> both distinct shapes were
    /// rewritten (<c>1</c>, <c>Tan(a)</c>).
    /// </summary>
    [TestMethod]
    public void TrigonometricIdentities_ApplyToOneObjectOnly()
    {
        var first = new Measurement(1, 0.0);
        var second = new Measurement(1, Math.PI / 2);
        Measurement.Calls = 0;
        Expression two = Expression.Constant(2.0);
        Expression Pythagoras(Expression a, Expression b)
            => Expression.Add(Expression.Power(Expression.Call(DoubleSin, a), two), Expression.Power(Expression.Call(DoubleCos, b), two));

        Expression distinct = Pythagoras(Read(first), Read(second));
        Expression simplifiedDistinct = Simplify(distinct);
        Assert.AreEqual(0.0, Evaluate(distinct), 1e-12, "sin²(0) + cos²(π/2): clearly not 1");
        Assert.AreEqual(Evaluate(distinct), Evaluate(simplifiedDistinct), 1e-12, simplifiedDistinct.ToString());
        Assert.AreNotEqual("1", simplifiedDistinct.ToString());
        Assert.AreEqual("1", Simplify(Pythagoras(Read(first), Read(first))).ToString(), "one object: the identity applies");

        Expression tangentDistinct = Expression.Divide(Expression.Call(DoubleSin, Read(second)), Expression.Call(DoubleCos, Read(first)));
        Expression simplifiedTangent = Simplify(tangentDistinct);
        Assert.IsFalse(simplifiedTangent.ToString().Contains("Tan", StringComparison.Ordinal), simplifiedTangent.ToString());
        Assert.AreEqual(Evaluate(tangentDistinct), Evaluate(simplifiedTangent), 1e-12);
        Assert.AreEqual("Tan(value(UtilsTest.Mathematics.Expressions.ExpressionAlgebraicConstantEqualityTests+Measurement).Value)", Simplify(Expression.Divide(Expression.Call(DoubleSin, Read(first)), Expression.Call(DoubleCos, Read(first)))).ToString());

        Expression SingleRead(Measurement m) => Expression.Field(Expression.Constant(m), nameof(Measurement.Single));
        Expression singleDistinct = Expression.Divide(Expression.Call(SingleSin, SingleRead(second)), Expression.Call(SingleCos, SingleRead(first)));
        Expression simplifiedSingle = Simplify(singleDistinct);
        Assert.IsFalse(simplifiedSingle.ToString().Contains("Tan", StringComparison.Ordinal), simplifiedSingle.ToString());
        Assert.AreEqual(EvaluateSingle(singleDistinct), EvaluateSingle(simplifiedSingle), 1e-6f);
        Assert.IsTrue(Simplify(Expression.Divide(Expression.Call(SingleSin, SingleRead(first)), Expression.Call(SingleCos, SingleRead(first)))).ToString().Contains("Tan", StringComparison.Ordinal));
        Assert.AreEqual(0, Measurement.Calls);
    }

    // ------------------------------------------------------------------------------------------------------------------------------
    // Operation boundaries and policies.
    // ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The policy an operation selects from its owner, and its restoration (phases B to D).</summary>
    [TestMethod]
    public void OperationPolicy_IsSelectedByTheOwner_AndRestored()
    {
        ExpressionResourceLimits limits = ExpressionResourceLimits.Default;
        ExpressionComparisonPolicy? Policy() => ExpressionResourceBudget.ActiveSession?.ComparisonPolicy;

        Assert.IsNull(Policy());
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = ExpressionResourceBudget.RunningComparisonPolicy);
        Assert.ThrowsExactly<InvalidOperationException>(() => ExpressionComparer.RuleCandidatesEqual(X, Expression.Constant(1.0)), "an algebraic decision never falls back to the public comparer");

        var results = new List<(string, ExpressionComparisonPolicy?)>();
        ExpressionResourceBudget.Run(limits, new ExpressionSimplifier(), null, null, 0, _ =>
        {
            results.Add(("simplifier", Policy()));
            ExpressionResourceBudget.Run(limits, null, null, null, 0, _ =>
            {
                results.Add(("internal walk in a simplification", Policy()));
                return 0;
            });
            ExpressionResourceBudget.Run(limits, new ExpressionSimplifier { JoinsRunningOperation = true }, null, null, 0, _ =>
            {
                results.Add(("comparer-internal instance in a simplification", Policy()));
                return 0;
            });
            ExpressionResourceBudget.Run(limits, ExpressionComparer.Default, null, null, 0, _ =>
            {
                results.Add(("comparer in a simplification", Policy()));
                ExpressionResourceBudget.Run(limits, new ReentrantSimplifier(), null, null, 0, _ =>
                {
                    results.Add(("derived simplifier in a comparison", Policy()));
                    return 0;
                });
                results.Add(("comparer after the nested simplification", Policy()));
                return 0;
            });
            results.Add(("simplifier after the nested comparison", Policy()));
            return 0;
        });
        ExpressionResourceBudget.Run(limits, null, null, null, 0, _ =>
        {
            results.Add(("outermost internal walk", Policy()));
            return 0;
        });
        ExpressionResourceBudget.Run(limits, new ExpressionSimplifier { JoinsRunningOperation = true }, null, null, 0, _ =>
        {
            results.Add(("outermost comparer-internal instance", Policy()));
            return 0;
        });

        CollectionAssert.AreEqual(
            new (string, ExpressionComparisonPolicy?)[]
            {
                ("simplifier", ExpressionComparisonPolicy.Algebraic),
                ("internal walk in a simplification", ExpressionComparisonPolicy.Algebraic),
                ("comparer-internal instance in a simplification", ExpressionComparisonPolicy.Algebraic),
                ("comparer in a simplification", ExpressionComparisonPolicy.PublicLegacy),
                ("derived simplifier in a comparison", ExpressionComparisonPolicy.Algebraic),
                ("comparer after the nested simplification", ExpressionComparisonPolicy.PublicLegacy),
                ("simplifier after the nested comparison", ExpressionComparisonPolicy.Algebraic),
                ("outermost internal walk", ExpressionComparisonPolicy.PublicLegacy),
                ("outermost comparer-internal instance", ExpressionComparisonPolicy.PublicLegacy),
            },
            results);
        Assert.IsNull(Policy());
    }

    /// <summary>A derived simplifier whose finalization throws once armed.</summary>
    private sealed class ThrowingSimplifier : ExpressionSimplifier
    {
        /// <summary>Whether the hook throws.</summary>
        public bool Armed;

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            if (Armed) throw new InvalidOperationException("hook");
            return base.FinalizeExpression(e, parameters);
        }
    }

    /// <summary>
    /// The policy is restored after an exception and after a budget refusal of a nested operation, and the same instance can be reused
    /// afterwards; a nested public comparison under tight limits is refused without loosening the enclosing budget.
    /// </summary>
    [TestMethod]
    public void OperationPolicy_IsRestoredAfterExceptionAndRefusal()
    {
        ExpressionResourceLimits limits = ExpressionResourceLimits.Default;
        var throwing = new ThrowingSimplifier { Armed = true };
        var observed = new List<ExpressionComparisonPolicy>();
        ExpressionResourceBudget.Run(limits, ExpressionComparer.Default, null, null, 0, _ =>
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => throwing.Simplify(Expression.Add(X, Expression.Constant(1.0))));
            observed.Add(ExpressionResourceBudget.RunningComparisonPolicy);

            var tight = ExpressionComparer.Create(new ExpressionResourceLimits { MaxNodes = 2 });
            Assert.ThrowsExactly<ExpressionResourceLimitException>(() => tight.Equals(Chain([new Measurement(1, 1)]), Chain([new Measurement(1, 2)])));
            observed.Add(ExpressionResourceBudget.RunningComparisonPolicy);
            return 0;
        });

        ExpressionResourceBudget.Run(limits, new ExpressionSimplifier(), null, null, 0, _ =>
        {
            var tight = ExpressionComparer.Create(new ExpressionResourceLimits { MaxNodes = 2 });
            Assert.ThrowsExactly<ExpressionResourceLimitException>(() => tight.GetHashCode(Chain([new Measurement(1, 1)])));
            observed.Add(ExpressionResourceBudget.RunningComparisonPolicy);
            return 0;
        });

        CollectionAssert.AreEqual(new[] { ExpressionComparisonPolicy.PublicLegacy, ExpressionComparisonPolicy.PublicLegacy, ExpressionComparisonPolicy.Algebraic }, observed);
        Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
        throwing.Armed = false;
        Assert.AreEqual(new ExpressionSimplifier().Simplify(Expression.Add(X, Expression.Constant(1.0))).ToString(), throwing.Simplify(Expression.Add(X, Expression.Constant(1.0))).ToString());
    }

    /// <summary>Two threads run operations of different policies at the same time; each sees only its own (the session is per thread).</summary>
    [TestMethod]
    public void OperationPolicy_IsIsolatedPerThread()
    {
        using var inside = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        ExpressionComparisonPolicy? other = null;
        var thread = new Thread(() => ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, ExpressionComparer.Default, null, null, 0, _ =>
        {
            inside.Set();
            release.Wait(TimeSpan.FromSeconds(30));
            other = ExpressionResourceBudget.RunningComparisonPolicy;
            return 0;
        }))
        { IsBackground = true };
        thread.Start();
        Assert.IsTrue(inside.Wait(TimeSpan.FromSeconds(30)));
        ExpressionComparisonPolicy mine = ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, new ExpressionSimplifier(), null, null, 0, _ =>
        {
            release.Set();
            Thread.Sleep(20);
            return ExpressionResourceBudget.RunningComparisonPolicy;
        });
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)));
        Assert.AreEqual(ExpressionComparisonPolicy.Algebraic, mine);
        Assert.AreEqual(ExpressionComparisonPolicy.PublicLegacy, other);
    }

    // ------------------------------------------------------------------------------------------------------------------------------
    // Memo isolation (mutation M05).
    // ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Mutation M05 of #733: a public comparison started inside an algebraic operation must not be served by the operation's memo. The
    /// operation records the algebraic form of <c>m1.Value - m2.Value</c> (kept: two objects) in its observed comparison memo; a
    /// re-entrant public comparison of a copy of the operand with the same strict key must still answer historically (the business
    /// equality cancels the difference: <see langword="true"/>), which it cannot do from the recorded form. The operation's entry is
    /// restored intact afterwards, and the comparison's hash is the historical one too.
    /// </summary>
    [TestMethod]
    public void PublicComparison_InsideAnAlgebraicOperation_IsNotServedByItsMemo()
    {
        var m1 = new Measurement(1, 1.0);
        var m2 = new Measurement(1, 2.0);
        Expression Operand() => Expression.Subtract(Expression.Field(Expression.Constant(m1), nameof(Measurement.Value)), Expression.Field(Expression.Constant(m2), nameof(Measurement.Value)));
        Expression zero = Expression.Constant(0.0);
        int historicalHash = ExpressionComparer.Default.GetHashCode(zero);

        ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, new ExpressionSimplifier(), null, null, 0, _ =>
        {
            using ExpressionSimplifier.ComparisonMemoScope scope = ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting();
            Expression operand = Operand();
            Assert.IsTrue(ExpressionSimplifier.IsObservedComparisonMemoEligible(operand));
            Expression algebraic = ExpressionComparer.SimplifyForComparison(operand);
            Assert.AreNotEqual("0", algebraic.ToString(), "the algebraic form keeps the difference of two objects");
            int entries = ExpressionSimplifier.ObservedComparisonMemoEntryCount;
            Assert.IsTrue(entries >= 1, "the algebraic form is recorded under its strict key");
            Assert.AreSame(algebraic, ExpressionComparer.SimplifyForComparison(Operand()), "a copy with the same strict key is served by the memo");

            Assert.IsTrue(ExpressionComparer.Default.Equals(Operand(), zero), "the re-entrant public comparison answers historically");
            Assert.AreEqual(historicalHash, ExpressionComparer.Default.GetHashCode(Operand()), "and hashes historically");

            Assert.AreEqual(entries, ExpressionSimplifier.ObservedComparisonMemoEntryCount, "the operation's memo is restored intact");
            Assert.AreSame(algebraic, ExpressionComparer.SimplifyForComparison(Operand()));
            Assert.AreEqual(ExpressionComparisonPolicy.Algebraic, ExpressionResourceBudget.RunningComparisonPolicy);
            return 0;
        });
    }

    /// <summary>A derived simplifier whose finalization simplifies a fixed operand for comparison, once, recording the form.</summary>
    private sealed class ComparingSimplifier : ExpressionSimplifier
    {
        /// <summary>The operand the hook simplifies.</summary>
        public Expression? Operand;

        /// <summary>The form the hook obtained.</summary>
        public Expression? Form;

        /// <summary>Whether the hook found a comparison memo when it ran.</summary>
        public bool SawMemo;

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            if (Form is null && Operand is not null)
            {
                SawMemo = ExpressionSimplifier.HasObservedComparisonMemo || ExpressionSimplifier.HasComparisonMemo;
                Form = ExpressionComparer.SimplifyForComparison(Operand);
            }

            return base.FinalizeExpression(e, parameters);
        }
    }

    /// <summary>
    /// The reverse direction: a historical operation records the historical form of an operand in its memo (the dual convention is
    /// suspended there by the business equality of a constant never compared); a public simplification started inside it is algebraic
    /// and must compute the algebraic (dual) form of a copy of that operand, never the recorded historical one, and the historical memo
    /// is restored afterwards.
    /// </summary>
    [TestMethod]
    public void PublicSimplification_InsideAHistoricalOperation_IsNotServedByItsMemo()
    {
        ParameterExpression y = Expression.Parameter(typeof(double), "y");
        var head = new Measurement(1, 1.0);
        Expression Operand() => Expression.Subtract(
            Expression.Subtract(Term(100, head), Expression.Multiply(Expression.Constant(3.0), y)),
            Expression.Multiply(Expression.Constant(5.0), X));

        string algebraicReference = ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, new ExpressionSimplifier(), null, null, 0, ignored =>
        {
            using ExpressionSimplifier.ComparisonMemoScope scope = ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting();
            return ExpressionComparer.SimplifyForComparison(Operand()).ToString();
        });

        ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, ExpressionComparer.Default, Operand(), null, 0, ignored =>
        {
            using ExpressionSimplifier.ComparisonMemoScope scope = ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting();
            Expression historical = ExpressionComparer.SimplifyForComparison(Operand());
            Assert.AreNotEqual(algebraicReference, historical.ToString(), "the two policies give different forms of this operand");
            int entries = ExpressionSimplifier.ObservedComparisonMemoEntryCount;
            Assert.IsTrue(entries >= 1, "the historical form is recorded");
            Assert.AreSame(historical, ExpressionComparer.SimplifyForComparison(Operand()), "a copy with the same strict key is served by the memo");

            var nested = new ComparingSimplifier { Operand = Operand() };
            _ = nested.Simplify(Expression.Add(X, Expression.Constant(1.0)));
            Assert.IsFalse(nested.SawMemo, "the nested public simplification starts with no memo");
            Assert.AreEqual(algebraicReference, nested.Form!.ToString(), "the nested simplification computes the algebraic form");

            Assert.AreEqual(entries, ExpressionSimplifier.ObservedComparisonMemoEntryCount);
            Assert.AreSame(historical, ExpressionComparer.SimplifyForComparison(Operand()), "the historical memo is restored intact");
            return 0;
        });
    }

    // ------------------------------------------------------------------------------------------------------------------------------
    // The public comparer keeps its historical relation (phase S).
    // ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The public comparer, its explicit-limit instances and <c>ExpressionUtils.Equals</c> keep the historical answers, hashes and user
    /// calls: business-equal constants, their field reads and the difference of their reads are equal, they hash alike, and a
    /// dictionary or a set merges them. The historical answer is a comparison, not a proof of substitutability.
    /// </summary>
    [TestMethod]
    public void PublicComparer_KeepsTheHistoricalRelation()
    {
        var m1 = new Measurement(1, 1.0);
        var m2 = new Measurement(1, 2.0);
        ExpressionComparer[] comparers = [ExpressionComparer.Default, ExpressionComparer.Create(ExpressionResourceLimits.Default)];
        foreach (ExpressionComparer comparer in comparers)
        {
            Measurement.Calls = 0;
            Assert.IsTrue(comparer.Equals(Expression.Constant(m1), Expression.Constant(m2)));
            Assert.IsTrue(comparer.Equals(Read(m1), Read(m2)));
            Assert.IsTrue(comparer.Equals(Expression.Subtract(Read(m1), Read(m2)), Expression.Constant(0.0)));
            Assert.AreEqual(comparer.GetHashCode(Read(m1)), comparer.GetHashCode(Read(m2)));
            Assert.IsTrue(Measurement.Calls > 0, "the public comparer calls the business equality and hash");
            Expression[] constants = [Expression.Constant(m1), Expression.Constant(m2)];
            Assert.AreEqual(1, new HashSet<Expression>(constants, comparer).Count);
            var dictionary = new Dictionary<Expression, int>(comparer) { [Read(m1)] = 1 };
            Assert.IsTrue(dictionary.ContainsKey(Read(m2)));
        }

        Assert.IsTrue(Utils.Expressions.ExpressionUtils.Equals(Read(m1), Read(m2)));
        Assert.AreNotEqual(Evaluate(Read(m1)), Evaluate(Read(m2)), "equal for the comparer, not substitutable");
    }

    /// <summary>
    /// The test helper <see cref="HistoricalComparisonPolicy"/> runs exactly the simplification of the public comparer: the user calls
    /// of <see cref="ExpressionComparer.GetHashCode(Expression)"/> on a chain are those of the helper, followed by the hash calls of the
    /// final structural hash; a public simplification of the same chain makes none.
    /// </summary>
    [TestMethod]
    public void PublicComparerHash_MakesTheHistoricalSimplificationCalls()
    {
        var log = new List<string>();
        object[] values = [.. Enumerable.Range(0, 6).Select(i => (object)new LoggedValue("v" + i, log))];
        Expression chain = Chain(values);

        _ = HistoricalComparisonPolicy.Simplify(chain);
        string[] simplification = [.. log];
        Assert.IsTrue(simplification.Length > 0);
        Assert.IsTrue(simplification.All(entry => entry.StartsWith("Equals", StringComparison.Ordinal)));

        log.Clear();
        _ = ExpressionComparer.Default.GetHashCode(chain);
        CollectionAssert.AreEqual(simplification, log.Take(simplification.Length).ToArray(), string.Join(" ", log));
        Assert.IsTrue(log.Skip(simplification.Length).All(entry => entry.StartsWith("GetHashCode", StringComparison.Ordinal)), string.Join(" ", log));

        log.Clear();
        _ = Simplify(chain);
        Assert.AreEqual(0, log.Count);
    }

    /// <summary>A value whose equality (by identifier class) and hash log their calls.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="log">The log.</param>
    private sealed class LoggedValue(string id, List<string> log)
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            log.Add("Equals " + id + "~" + (obj as LoggedValue)?.Id);
            return ReferenceEquals(this, obj);
        }

        /// <summary>Gets the identifier.</summary>
        public string Id => id;

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            log.Add("GetHashCode " + id);
            return id.Length;
        }
    }

    // ------------------------------------------------------------------------------------------------------------------------------
    // The refinement p is not integrated (phase G).
    // ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Boxed integral primitives and decimals are not known-safe values: two distinct boxes of one value are two opaque values for
    /// the algebraic relation (a missed merge, never a wrong one), one box is one value; <c>1.0m</c> and <c>1.00m</c> are never merged.
    /// </summary>
    [TestMethod]
    public void BoxedPrimitives_AreComparedByReference()
    {
        object box = 5;
        Expression twice = Expression.Add(Term(2, box), Term(3, box));
        Expression distinctBoxes = Expression.Add(Term(2, (object)5), Term(3, (object)5));
        Assert.IsFalse(ExpressionComparer.IsKnownSafeConstantValue(5));
        Assert.IsFalse(ExpressionComparer.IsKnownSafeConstantValue(1.0m));
        string merged = Simplify(twice).ToString();
        string kept = Simplify(distinctBoxes).ToString();
        Assert.IsTrue(merged.StartsWith("(5 * ", StringComparison.Ordinal), merged);
        Assert.AreNotEqual(merged, kept);
        Assert.AreEqual(Evaluate(distinctBoxes), Evaluate(Simplify(distinctBoxes)), 1e-12);

        Expression scales = Expression.Subtract(Term(2, 1.0m), Term(2, 1.00m));
        Assert.AreNotEqual("0", Simplify(scales).ToString());
    }
}
