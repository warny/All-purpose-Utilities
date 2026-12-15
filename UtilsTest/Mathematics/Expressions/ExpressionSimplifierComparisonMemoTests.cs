using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Validates the S5 P9 selective strict structural memo of comparer-triggered simplifications: strict key
/// identity, eligibility, reuse, re-entrancy, exception handling, session lifetime and isolation.
/// </summary>
[TestClass]
public class ExpressionSimplifierComparisonMemoTests
{
    /// <summary>Returns the sum of two values for a custom-operator expression.</summary>
    /// <param name="left">The left value.</param>
    /// <param name="right">The right value.</param>
    /// <returns>The sum.</returns>
    public static double CustomAdd(double left, double right) => left + right;

    /// <summary>A constant value whose <see cref="Equals(object?)"/> counts its invocations and returns <see langword="false"/>.</summary>
    private sealed class CountingConstant
    {
        /// <summary>Gets the number of <see cref="Equals(object?)"/> invocations.</summary>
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

    /// <summary>Marker exception thrown by <see cref="HostileConstant"/>.</summary>
    private sealed class HostileConstantException : Exception { }

    /// <summary>A constant value whose <see cref="Equals(object?)"/> always throws.</summary>
    private sealed class HostileConstant
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj) => throw new HostileConstantException();

        /// <inheritdoc/>
        public override int GetHashCode() => 0;
    }

    /// <summary>A constant value whose <see cref="Equals(object?)"/> runs a callback, then returns <see langword="false"/>.</summary>
    private sealed class CallbackConstant
    {
        /// <summary>The callback run by <see cref="Equals(object?)"/>.</summary>
        private readonly Action _callback;

        /// <summary>Initializes the constant.</summary>
        /// <param name="callback">The callback run by <see cref="Equals(object?)"/>.</param>
        public CallbackConstant(Action callback) => _callback = callback;

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            _callback();
            return false;
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 0;
    }

    /// <summary>Asserts that the current thread holds no comparison-memo state.</summary>
    private static void AssertNoMemoState()
    {
        Assert.AreEqual(0, ExpressionSimplifier.ComparisonMemoDepth);
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoActive);
        Assert.IsFalse(ExpressionSimplifier.HasComparisonMemo);
        Assert.IsFalse(ExpressionSimplifier.HasObservedComparisonMemo);
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoRetained);
    }

    /// <summary>Builds coefficient terms 2, 3, 4, ... whose coefficient/parameter order alternates by parity.</summary>
    /// <param name="parameters">The free parameters.</param>
    /// <returns>The terms.</returns>
    private static Expression[] AlternatingTerms(ParameterExpression[] parameters)
        => parameters.Select((x, i) => i % 2 == 0
            ? (Expression)Expression.Multiply(Expression.Constant((double)(i + 2)), x)
            : Expression.Multiply(x, Expression.Constant((double)(i + 2)))).ToArray();

    /// <summary>Folds <paramref name="items"/> into a left-associated chain.</summary>
    /// <param name="items">The chain items.</param>
    /// <param name="operation">The binary factory.</param>
    /// <returns>The left-associated chain.</returns>
    private static Expression LeftChain(Expression[] items, Func<Expression, Expression, BinaryExpression> operation)
    {
        Expression accumulator = items[0];
        for (int i = 1; i < items.Length; i++) accumulator = operation(accumulator, items[i]);
        return accumulator;
    }

    /// <summary>Creates <paramref name="count"/> distinct free double parameters.</summary>
    /// <param name="count">The number of parameters.</param>
    /// <returns>The parameters <c>x0</c>, <c>x1</c>, ...</returns>
    private static ParameterExpression[] Parameters(int count)
        => Enumerable.Range(0, count).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();

    // ------------------------------------------------------------------------------------------
    // Strict key identity
    // ------------------------------------------------------------------------------------------

    /// <summary>Rebuilt, structurally identical trees share a key, and a session reuses the completed result.</summary>
    [TestMethod]
    public void RebuiltIdenticalTrees_ShareKeyAndReuseResult()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression first = Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0));
        Expression rebuilt = Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0));
        Assert.IsTrue(ExpressionSimplifier.ComparisonMemoKeysEqual(first, rebuilt));

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            Expression firstResult = ExpressionComparer.SimplifyForComparison(first);
            int entries = ExpressionSimplifier.ComparisonMemoEntryCount;
            Expression secondResult = ExpressionComparer.SimplifyForComparison(rebuilt);

            Assert.AreSame(firstResult, secondResult, "A strictly identical rebuilt tree must reuse the completed result.");
            Assert.IsTrue(entries >= 1);
            Assert.AreEqual(entries, ExpressionSimplifier.ComparisonMemoEntryCount, "A memo hit must not add entries.");
        }

        AssertNoMemoState();
    }

    /// <summary>Distinct parameters sharing a name never share a key or a result.</summary>
    [TestMethod]
    public void DistinctParametersWithSameName_DoNotShareKey()
    {
        ParameterExpression first = Expression.Parameter(typeof(double), "x");
        ParameterExpression second = Expression.Parameter(typeof(double), "x");
        Expression left = Expression.Add(first, Expression.Constant(1.0));
        Expression right = Expression.Add(second, Expression.Constant(1.0));
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(left, right));

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            Expression leftResult = ExpressionComparer.SimplifyForComparison(left);
            Expression rightResult = ExpressionComparer.SimplifyForComparison(right);

            Assert.AreNotSame(leftResult, rightResult);
            Assert.AreEqual(2, ExpressionSimplifier.ComparisonMemoEntryCount);
            Assert.IsTrue(ExpressionComparer.Default.Equals(right, rightResult));
        }
    }

    /// <summary>Operand orientation is part of the key even for commutative ordinary arithmetic.</summary>
    [TestMethod]
    public void OperandOrientation_IsPartOfKey()
    {
        ParameterExpression a = Expression.Parameter(typeof(double), "a");
        ParameterExpression b = Expression.Parameter(typeof(double), "b");

        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Add(a, b), Expression.Add(b, a)));
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Multiply(a, b), Expression.Multiply(b, a)));
        Assert.IsTrue(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Add(a, b), Expression.Add(a, b)));
    }

    /// <summary>Binary association is part of the key.</summary>
    [TestMethod]
    public void BinaryAssociation_IsPartOfKey()
    {
        ParameterExpression a = Expression.Parameter(typeof(double), "a");
        ParameterExpression b = Expression.Parameter(typeof(double), "b");
        ParameterExpression c = Expression.Parameter(typeof(double), "c");

        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(
            Expression.Add(Expression.Add(a, b), c),
            Expression.Add(a, Expression.Add(b, c))));
    }

    /// <summary>Node type, static type and constant type are part of the key.</summary>
    [TestMethod]
    public void NodeTypeAndStaticType_ArePartOfKey()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression i = Expression.Parameter(typeof(int), "i");

        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Add(x, x), Expression.Subtract(x, x)));
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(1.0), Expression.Constant(1.0f)));
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(1), Expression.Constant(1L)));
        Assert.IsTrue(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Add(i, Expression.Constant(1)), Expression.Add(i, Expression.Constant(1))));
    }

    /// <summary>
    /// IEEE-754 signed zeros are distinct keys, and a session returns each sign's own simplification (P6 reused
    /// the signed-zero-normalizing exact numeric value and could return one sign's result for the other).
    /// </summary>
    [TestMethod]
    public void SignedZeros_AreDistinctKeys_AndKeepTheirOwnResult()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression positive = Expression.Multiply(Expression.Constant(0.0), x);
        Expression negative = Expression.Multiply(Expression.Constant(-0.0), x);
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(positive, negative));
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(0.0f), Expression.Constant(-0.0f)));

        double expectedPositive = Evaluate(new ExpressionSimplifier().Simplify(positive), x);
        double expectedNegative = Evaluate(new ExpressionSimplifier().Simplify(negative), x);
        Assert.IsTrue(double.IsPositive(expectedPositive) && expectedPositive == 0.0);
        Assert.IsTrue(double.IsNegative(expectedNegative) && expectedNegative == 0.0);

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            double positiveResult = Evaluate(ExpressionComparer.SimplifyForComparison(positive), x);
            double negativeResult = Evaluate(ExpressionComparer.SimplifyForComparison(negative), x);

            Assert.AreEqual(BitConverter.DoubleToInt64Bits(expectedPositive), BitConverter.DoubleToInt64Bits(positiveResult));
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(expectedNegative), BitConverter.DoubleToInt64Bits(negativeResult));
            Assert.AreEqual(2, ExpressionSimplifier.ComparisonMemoEntryCount);
        }
    }

    /// <summary>NaN keys follow the exact bit representation: identical payloads match, distinct payloads do not.</summary>
    [TestMethod]
    public void NaNRepresentations_FollowExactBits()
    {
        double quietNaN = BitConverter.Int64BitsToDouble(0x7FF8000000000000);
        double payloadNaN = BitConverter.Int64BitsToDouble(0x7FF8000000000001);
        Assert.IsTrue(double.IsNaN(quietNaN) && double.IsNaN(payloadNaN));

        Assert.IsTrue(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(quietNaN), Expression.Constant(quietNaN)));
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(quietNaN), Expression.Constant(payloadNaN)));

        float singleNaN = BitConverter.Int32BitsToSingle(0x7FC00000);
        float singlePayloadNaN = BitConverter.Int32BitsToSingle(0x7FC00001);
        Assert.IsTrue(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(singleNaN), Expression.Constant(singleNaN)));
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(singleNaN), Expression.Constant(singlePayloadNaN)));
    }

    /// <summary>Decimal scale is representation-significant and therefore part of the key.</summary>
    [TestMethod]
    public void DecimalScale_IsPartOfKey()
    {
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(1.0m), Expression.Constant(1.00m)));
        Assert.IsTrue(ExpressionSimplifier.ComparisonMemoKeysEqual(Expression.Constant(1.50m), Expression.Constant(1.50m)));
    }

    // ------------------------------------------------------------------------------------------
    // Eligibility
    // ------------------------------------------------------------------------------------------

    /// <summary>Custom operator metadata makes an operand ineligible, so it is never memoized.</summary>
    [TestMethod]
    public void CustomOperator_IsIneligible()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        MethodInfo method = typeof(ExpressionSimplifierComparisonMemoTests).GetMethod(nameof(CustomAdd))!;
        Expression custom = Expression.Add(x, Expression.Constant(1.0), method);
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(custom));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Multiply(Expression.Constant(2.0), custom)));

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            Expression first = ExpressionComparer.SimplifyForComparison(custom);
            Expression second = ExpressionComparer.SimplifyForComparison(custom);

            Assert.AreNotSame(first, second);
            Assert.AreEqual(0, ExpressionSimplifier.ComparisonMemoEntryCount);
        }
    }

    /// <summary>Lifted nullable arithmetic is ineligible.</summary>
    [TestMethod]
    public void LiftedNullableArithmetic_IsIneligible()
    {
        ParameterExpression x = Expression.Parameter(typeof(double?), "x");
        Expression lifted = Expression.Add(x, Expression.Constant(1.0, typeof(double?)));
        Assert.IsTrue(((BinaryExpression)lifted).IsLifted);
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(lifted));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Negate(x)));
    }

    /// <summary>Unsupported node kinds, conversions, checked arithmetic and opaque constants are ineligible.</summary>
    [TestMethod]
    public void UnsupportedNodes_AreIneligible()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        MethodInfo sin = typeof(Math).GetMethod(nameof(Math.Sin))!;

        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Call(sin, x)));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Add(Expression.Call(sin, x), x)));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Condition(Expression.Constant(true), x, x)));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Property(Expression.Constant("text"), nameof(string.Length))));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Convert(x, typeof(float))));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.AddChecked(Expression.Parameter(typeof(int), "i"), Expression.Constant(1))));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(SafeOpaqueTerm.Carrier(new CountingConstant())));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Constant(1.0, typeof(object))));
        Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Lambda(Expression.Add(x, x), x)));
        Assert.IsTrue(ExpressionSimplifier.IsComparisonMemoEligible(Expression.Negate(Expression.Power(x, Expression.Constant(2.0)))));
    }

    // ------------------------------------------------------------------------------------------
    // Lambda and lexical-scope isolation
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Lambdas are never memoized, alpha-equivalence comparisons keep their result inside an activated session,
    /// and a body operand over bound parameters simplifies exactly as outside the session.
    /// </summary>
    [TestMethod]
    public void LambdasAndBoundParameters_KeepComparerSemantics()
    {
        ParameterExpression p = Expression.Parameter(typeof(double), "p");
        ParameterExpression q = Expression.Parameter(typeof(double), "q");
        LambdaExpression first = Expression.Lambda(Expression.Add(Expression.Multiply(Expression.Constant(2.0), p), q), p, q);
        LambdaExpression swapped = Expression.Lambda(Expression.Add(Expression.Multiply(Expression.Constant(2.0), q), p), q, p);
        LambdaExpression different = Expression.Lambda(Expression.Add(Expression.Multiply(Expression.Constant(2.0), q), p), p, q);
        bool expectedSwapped = ExpressionComparer.Default.Equals(first, swapped);
        bool expectedDifferent = ExpressionComparer.Default.Equals(first, different);
        string expectedBody = new ExpressionSimplifier().Simplify(first.Body).ToString();

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            Assert.AreEqual(expectedSwapped, ExpressionComparer.Default.Equals(first, swapped));
            Assert.AreEqual(expectedDifferent, ExpressionComparer.Default.Equals(first, different));
            Assert.AreEqual(expectedBody, ExpressionComparer.SimplifyForComparison(first.Body).ToString());
            Assert.AreEqual(expectedBody, ExpressionComparer.SimplifyForComparison(first.Body).ToString());
        }

        Assert.IsTrue(expectedSwapped);
        Assert.IsFalse(expectedDifferent);
    }

    // ------------------------------------------------------------------------------------------
    // Nested factoring, re-entrancy and exceptions
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Re-entrant population: an outer miss starts with an empty, unallocated memo; nested factoring comparisons
    /// allocate and populate it before the outer simplification returns. The outer insertion must re-read the
    /// shared state (P6 dereferenced a stale null dictionary here) and its result must then be reusable.
    /// </summary>
    [TestMethod]
    public void ReentrantPopulation_DuringOuterMiss_InsertsSafely()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        Expression source = LeftChain(AlternatingTerms(Parameters(6)), Expression.Subtract);
        string expected = new ExpressionSimplifier().Simplify(source).ToString();

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            Assert.IsFalse(ExpressionSimplifier.HasComparisonMemo);
            Expression result = ExpressionComparer.SimplifyForComparison(source);

            Assert.IsTrue(ExpressionSimplifier.ComparisonMemoEntryCount > 1, "Nested comparisons must have populated the memo.");
            Assert.AreEqual(expected, result.ToString());
            Assert.AreSame(result, ExpressionComparer.SimplifyForComparison(source));
            Assert.AreEqual(1, ExpressionSimplifier.ComparisonMemoDepth);
        }

        AssertNoMemoState();
    }

    /// <summary>
    /// An eligible integral division by zero, whose simplification threw until S5A-04 and was therefore never cached, now
    /// simplifies, keeps its division for evaluation, and is cached like any other operand.
    /// </summary>
    /// <remarks>
    /// This test checked that the exception was never cached (until S5 P12 with <c>x / 0.0</c>). No eligible operand, which
    /// holds only native arithmetic, raises an exception of its own while simplifying any more; the remaining refusal, the
    /// transformation budget, is a resource-exhaustion invariant and is checked in <c>UtilsTest.Security</c>
    /// (<c>ExpressionComparisonMemoResourceLimitTests.RefusedSimplification_IsNeverCached</c>).
    /// </remarks>
    [TestMethod]
    public void DeferredDivisionByZero_IsCachedLikeAnyOperand()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        Expression divideByZero = Expression.Divide(i, Expression.Constant(0));
        Assert.IsTrue(ExpressionSimplifier.IsComparisonMemoEligible(divideByZero));
        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            Expression simplified = ExpressionComparer.SimplifyForComparison(divideByZero);
            Assert.AreEqual(ExpressionType.Divide, simplified.NodeType);
            Assert.AreEqual(1, ExpressionSimplifier.ComparisonMemoEntryCount);
            Assert.AreSame(simplified, ExpressionComparer.SimplifyForComparison(divideByZero));
        }

        AssertNoMemoState();
    }

    /// <summary>The comparer keeps its x-before-y simplification and exception ordering inside an activated session.</summary>
    /// <remarks>
    /// Until S5A-04 the second operand threw through an integral division by zero, so the propagated exception type showed which
    /// operand ran first. It now simplifies without throwing (the division is kept for evaluation), so the comparer's diagnostic
    /// capture, which records the root of every operand it simplifies, is the observable: a <see cref="ExpressionType.Convert"/>
    /// root is that operand.
    /// </remarks>
    [TestMethod]
    public void ComparerExceptionOrder_IsPreservedInSession()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        Expression hostile = Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(new HostileConstant())),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(new HostileConstant())));
        Expression dividesByZero = Expression.Convert(Expression.Divide(i, Expression.Constant(0)), typeof(double));

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            Assert.IsFalse(SimplifiedRoots(() => AssertThrowsRuleException<HostileConstantException>(() => ExpressionComparer.Default.Equals(hostile, dividesByZero))).Contains(ExpressionType.Convert), "x throws before y is simplified");
            Assert.IsTrue(SimplifiedRoots(() => AssertThrowsRuleException<HostileConstantException>(() => ExpressionComparer.Default.Equals(dividesByZero, hostile))).Contains(ExpressionType.Convert), "x is simplified, then y throws");
        }

        AssertNoMemoState();
    }

    /// <summary>Runs <paramref name="action"/> under the comparer's diagnostic capture and returns the root node types it simplified.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The root node types, in order.</returns>
    private static ExpressionType[] SimplifiedRoots(Action action)
    {
        ExpressionComparer.BeginDiagnosticCapture();
        IReadOnlyList<ExpressionComparer.ComparisonDiagnosticEvent> events;
        try
        {
            action();
        }
        finally
        {
            events = ExpressionComparer.EndDiagnosticCapture();
        }

        return events.Select(e => e.RootNodeType).ToArray();
    }

    /// <summary>
    /// A natural (production-signal) activation on a deep near-miss chain containing user-code constants keeps
    /// the user code's invocation count of the unmemoized baseline: operands that can reach user code are never
    /// eligible, so memo hits only ever skip user-code-free work. The expected count was measured on the
    /// pre-P9 baseline commit <c>133861c5</c> with the same expression.
    /// </summary>
    [TestMethod]
    public void NaturalActivation_UserCodeInvocationCount_MatchesBaseline()
    {
        // Mission OCE-I: the trigger of this scenario is a user Equals reached by a rule, which only the historical policy calls;
        // the scenario runs the same simplification inside an operation of the public comparer (HistoricalComparisonPolicy).
        var c0 = new CountingConstant();
        var c1 = new CountingConstant();
        ParameterExpression[] parameters = Parameters(12);
        Expression[] terms = AlternatingTerms(parameters);
        terms[0] = Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(c0));
        terms[1] = Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(c1));

        HistoricalComparisonPolicy.Simplify(LeftChain(terms, Expression.Subtract));

        Assert.AreEqual(BaselineSpyB12C0, c0.EqualsCallCount);
        Assert.AreEqual(BaselineSpyB12C1, c1.EqualsCallCount);
        AssertNoMemoState();
    }

    /// <summary>A user-code exception thrown inside a naturally activated deep session propagates and releases the session.</summary>
    [TestMethod]
    public void NaturalActivation_UserCodeException_ReleasesSession()
    {
        // Mission OCE-I: the trigger of this scenario is a user Equals reached by a rule, which only the historical policy calls;
        // the scenario runs the same simplification inside an operation of the public comparer (HistoricalComparisonPolicy).
        ParameterExpression[] parameters = Parameters(12);
        Expression[] terms = AlternatingTerms(parameters);
        terms[0] = Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(new HostileConstant()));
        terms[1] = Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(new HostileConstant()));

        AssertThrowsRuleException<HostileConstantException>(() => HistoricalComparisonPolicy.Simplify(LeftChain(terms, Expression.Subtract)));
        AssertNoMemoState();
    }

    // ------------------------------------------------------------------------------------------
    // End-to-end results, lifetime and inactive path
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Deep additive, subtractive and multiplicative chains (naturally activating the memo through nested
    /// factoring comparisons) keep their exact baseline results, evaluate like their sources, and release all
    /// session state afterwards.
    /// </summary>
    [TestMethod]
    public void NestedFactoringChains_KeepBaselineResults_AndReleaseState()
    {
        ParameterExpression[] parameters = Parameters(12);
        Expression additive = LeftChain(AlternatingTerms(parameters), Expression.Add);
        Expression subtractive = LeftChain(AlternatingTerms(parameters), Expression.Subtract);
        Expression multiplicative = LeftChain(parameters.Cast<Expression>().ToArray(), Expression.Multiply);

        Expression additiveResult = new ExpressionSimplifier().Simplify(additive);
        AssertNoMemoState();
        Expression subtractiveResult = new ExpressionSimplifier().Simplify(subtractive);
        AssertNoMemoState();
        Expression multiplicativeResult = new ExpressionSimplifier().Simplify(multiplicative);
        AssertNoMemoState();

        Assert.AreEqual(BaselineA12, additiveResult.ToString());
        Assert.AreEqual(BaselineG12, multiplicativeResult.ToString());

        double[] values = Enumerable.Range(0, parameters.Length).Select(i => 0.5 + i * 0.75).ToArray();
        Assert.AreEqual(Evaluate(additive, parameters, values), Evaluate(additiveResult, parameters, values), 1e-9);
        Assert.AreEqual(Evaluate(subtractive, parameters, values), Evaluate(subtractiveResult, parameters, values), 1e-9);
        Assert.AreEqual(Evaluate(multiplicative, parameters, values), Evaluate(multiplicativeResult, parameters, values), 1e-6);
    }

    /// <summary>Without an activated session, small comparer simplifications never allocate or consult a memo.</summary>
    [TestMethod]
    public void InactivePath_NeverAllocatesOrReuses()
    {
        AssertNoMemoState();
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression operand = Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0));

        Expression first = ExpressionComparer.SimplifyForComparison(operand);
        Expression second = ExpressionComparer.SimplifyForComparison(operand);

        Assert.AreNotSame(first, second, "No memo may be consulted outside an activated session.");
        AssertNoMemoState();

        Expression small = LeftChain(AlternatingTerms(Parameters(4)), Expression.Subtract);
        new ExpressionSimplifier().Simplify(small);
        AssertNoMemoState();
    }

    /// <summary>
    /// S5 P19d: inside one public simplification, a completed comparer simplification serves the later sessions of the same
    /// operation (two comparer calls made at depth 0 from user code return the same object), and the memo is released with
    /// the operation. Outside any operation the P9 lifetime is kept (see <see cref="InactivePath_NeverAllocatesOrReuses"/>).
    /// </summary>
    [TestMethod]
    public void RetainedMemo_ServesLaterSessionsOfTheOperation_AndIsReleasedWithIt()
    {
        // Mission OCE-I: the trigger of this scenario is a user Equals reached by a rule, which only the historical policy calls;
        // the scenario runs the same simplification inside an operation of the public comparer (HistoricalComparisonPolicy).
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression operand = Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0));
        bool sawDepthZero = false;
        bool reused = false;
        var spy = new CallbackConstant(() =>
        {
            if (ExpressionSimplifier.ComparisonMemoDepth != 0) return;
            sawDepthZero = true;
            Expression first = ExpressionComparer.SimplifyForComparison(operand);
            reused |= ReferenceEquals(first, ExpressionComparer.SimplifyForComparison(operand));
        });
        Expression source = Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(spy)),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(new CountingConstant())));

        AssertNoMemoState();
        HistoricalComparisonPolicy.Simplify(source);

        Assert.IsTrue(sawDepthZero, "The spy must run between two comparer sessions.");
        Assert.IsTrue(reused, "The second session must reuse the first session's result.");
        AssertNoMemoState();
    }

    /// <summary>
    /// S5 P19d review: a public <see cref="ExpressionComparer.Equals(Expression?, Expression?)"/> made from user code between
    /// two comparison sessions of an operation, while the operation's retained memo holds entries, is an independent
    /// operation: its comparer simplifications never reuse the caller's entries, it releases its own memo with its session,
    /// and the caller's retained memo is restored intact afterwards.
    /// </summary>
    [TestMethod]
    public void PublicEquals_FromUserCode_IsDetachedFromTheRetainedMemo()
    {
        // Mission OCE-I: the trigger of this scenario is a user Equals reached by a rule, which only the historical policy calls;
        // the scenario runs the same simplification inside an operation of the public comparer (HistoricalComparisonPolicy).
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression operand = Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0));
        Expression? callerResult = null;
        bool innerRan = false;
        bool innerReusedCallerEntry = true;
        bool innerRetained = true;
        bool callerRestored = false;
        var innerSpy = new CallbackConstant(() =>
        {
            innerRan = true;
            innerRetained = ExpressionSimplifier.IsComparisonMemoRetained;
            innerReusedCallerEntry = ReferenceEquals(callerResult, ExpressionComparer.SimplifyForComparison(operand));
        });
        Func<Expression> inner = () => Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(innerSpy)),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(new CountingConstant())));
        bool outerRan = false;
        var outerSpy = new CallbackConstant(() =>
        {
            if (outerRan || ExpressionSimplifier.ComparisonMemoDepth != 0) return;
            outerRan = true;
            callerResult = ExpressionComparer.SimplifyForComparison(operand);
            int entries = ExpressionSimplifier.ComparisonMemoEntryCount;
            Assert.AreSame(callerResult, ExpressionComparer.SimplifyForComparison(operand), "the caller's memo is retained");

            ExpressionComparer.Create(ExpressionResourceLimits.Default).Equals(inner(), inner());

            callerRestored = ExpressionSimplifier.IsComparisonMemoRetained
                && ExpressionSimplifier.ComparisonMemoDepth == 0
                && ExpressionSimplifier.ComparisonMemoEntryCount == entries
                && ReferenceEquals(callerResult, ExpressionComparer.SimplifyForComparison(operand));
        });
        Expression source = Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(outerSpy)),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(new CountingConstant())));

        AssertNoMemoState();
        HistoricalComparisonPolicy.Simplify(source);

        Assert.IsTrue(outerRan, "The outer spy must run between two comparer sessions.");
        Assert.IsTrue(innerRan, "The inner spy must run inside the public comparison.");
        Assert.IsFalse(innerRetained, "A public comparison outside a Transform frame keeps the P9 lifetime.");
        Assert.IsFalse(innerReusedCallerEntry, "The public comparison must not reuse the caller's entry.");
        Assert.IsTrue(callerRestored, "The caller's retained memo is restored intact.");
        AssertNoMemoState();
    }

    /// <summary>
    /// S5 P19d review (R1 counterpart): the engine-internal comparison <see cref="ExpressionComparer.RuleCandidatesEqual"/>
    /// keeps joining the running operation and its retained memo. Between two sessions of an operation whose memo holds both
    /// operands, it reuses their entries (fewer structural visits than the detached public comparison of fresh copies, no new
    /// entry, same result), while the public comparison does the whole work again; the isolation of the public entry point is
    /// therefore not obtained by disabling the memo of every comparison.
    /// </summary>
    [TestMethod]
    public void RuleCandidatesEqual_KeepsReusingTheRetainedMemo_WhilePublicEqualsDoesNot()
    {
        // Mission OCE-I: the trigger of this scenario is a user Equals reached by a rule, which only the historical policy calls;
        // the scenario runs the same simplification inside an operation of the public comparer (HistoricalComparisonPolicy).
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression Left() => Expression.Add(
            Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0)),
            Expression.Multiply(Expression.Constant(3.0), x));
        Expression Right() => Expression.Multiply(
            Expression.Add(Expression.Constant(1.0), Expression.Multiply(Expression.Constant(5.0), x)),
            Expression.Constant(2.0));
        bool ran = false;
        long internalCost = -1;
        long publicCost = -1;
        bool internalResult = false;
        bool publicResult = true;
        int entriesBefore = -1;
        int entriesAfterInternal = -1;
        var spy = new CallbackConstant(() =>
        {
            if (ran || ExpressionSimplifier.ComparisonMemoDepth != 0) return;
            ran = true;
            ExpressionComparer.SimplifyForComparison(Left());
            ExpressionComparer.SimplifyForComparison(Right());
            entriesBefore = ExpressionSimplifier.ComparisonMemoEntryCount;

            long before = ExpressionResourceBudget.StructuralVisits;
            internalResult = ExpressionComparer.RuleCandidatesEqual(Left(), Right());
            internalCost = ExpressionResourceBudget.StructuralVisits - before;
            entriesAfterInternal = ExpressionSimplifier.ComparisonMemoEntryCount;

            before = ExpressionResourceBudget.StructuralVisits;
            publicResult = ExpressionComparer.Default.Equals(Left(), Right());
            publicCost = ExpressionResourceBudget.StructuralVisits - before;
        });
        Expression source = Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(spy)),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(new CountingConstant())));

        HistoricalComparisonPolicy.Simplify(source);

        Assert.IsTrue(ran, "The spy must run between two comparer sessions.");
        Assert.IsTrue(entriesBefore >= 2, $"the operation's memo holds both operands ({entriesBefore})");
        Assert.AreEqual(entriesBefore, entriesAfterInternal, "the internal comparison is served by the existing entries");
        Assert.AreEqual(publicResult, internalResult);
        Assert.IsTrue(internalCost < publicCost, $"internal {internalCost} must reuse the memo, public {publicCost} must not");
        AssertNoMemoState();
    }

    /// <summary>
    /// S5 P19d: the memo of an operation that throws is released with it, and the next operation starts without memo state.
    /// </summary>
    [TestMethod]
    public void RetainedMemo_IsReleasedWhenTheOperationThrows()
    {
        // Mission OCE-I: the trigger of this scenario is a user Equals reached by a rule, which only the historical policy calls;
        // the scenario runs the same simplification inside an operation of the public comparer (HistoricalComparisonPolicy).
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression operand = Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0));
        var spy = new CallbackConstant(() =>
        {
            if (ExpressionSimplifier.ComparisonMemoDepth != 0) return;
            ExpressionComparer.SimplifyForComparison(operand);
            throw new InvalidOperationException("spy");
        });
        Expression source = Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(spy)),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(new CountingConstant())));

        Exception? failure = null;
        try
        {
            HistoricalComparisonPolicy.Simplify(source);
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        Assert.IsNotNull(failure, "The spy must have thrown through the simplification.");
        AssertNoMemoState();
    }

    /// <summary>
    /// An independent public simplification started from user code while a session is active neither sees nor
    /// populates the caller's memo, and the caller's session is restored intact afterwards. Since S5 P19d the
    /// independent operation may activate a memo of its own (its arithmetic comparisons activate it from depth 1), so the
    /// test checks that this memo never holds the caller's entry, instead of checking that no memo exists.
    /// </summary>
    [TestMethod]
    public void IndependentPublicCall_FromUserCode_IsDetachedFromCallerSession()
    {
        // Mission OCE-I: the trigger of this scenario is a user Equals reached by a rule, which only the historical policy calls;
        // the scenario runs the same simplification inside an operation of the public comparer (HistoricalComparisonPolicy).
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression cached = Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0));
        Expression? cachedResult = null;
        int observedDepth = -1;
        bool observedRetained = false;
        bool observedCallerEntry = true;
        int callbacks = 0;
        var spy = new CallbackConstant(() =>
        {
            callbacks++;
            observedDepth = ExpressionSimplifier.ComparisonMemoDepth;
            observedRetained = ExpressionSimplifier.IsComparisonMemoRetained;
            observedCallerEntry = ReferenceEquals(cachedResult, ExpressionComparer.SimplifyForComparison(cached));
        });
        Expression independent = Expression.Add(
            Expression.Multiply(Expression.Constant(2.0), SafeOpaqueTerm.Carrier(spy)),
            Expression.Multiply(Expression.Constant(3.0), SafeOpaqueTerm.Carrier(new CountingConstant())));

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            cachedResult = ExpressionComparer.SimplifyForComparison(cached);
            int entries = ExpressionSimplifier.ComparisonMemoEntryCount;
            Assert.IsTrue(entries >= 1);

            HistoricalComparisonPolicy.Simplify(independent);

            Assert.IsTrue(callbacks > 0, "The spy must have observed the independent call.");
            Assert.AreEqual(0, observedDepth);
            Assert.IsTrue(observedRetained, "The independent call runs in its own operation frame.");
            Assert.IsFalse(observedCallerEntry, "The independent call must not reuse the caller's entry.");
            Assert.IsFalse(ExpressionSimplifier.IsComparisonMemoRetained, "The caller's retention flag is restored.");
            Assert.AreEqual(1, ExpressionSimplifier.ComparisonMemoDepth);
            Assert.IsTrue(ExpressionSimplifier.IsComparisonMemoActive);
            Assert.AreEqual(entries, ExpressionSimplifier.ComparisonMemoEntryCount);
            Assert.AreSame(cachedResult, ExpressionComparer.SimplifyForComparison(cached));
        }

        AssertNoMemoState();
    }

    /// <summary>
    /// Two genuinely overlapping sessions on distinct threads never share entries: each thread reuses only its
    /// own results while both sessions are open. All waits are bounded.
    /// </summary>
    [TestMethod]
    public void ConcurrentSessions_OnDistinctThreads_AreIsolated()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Func<Expression> build = () => Expression.Add(Expression.Multiply(Expression.Constant(2.0), x), Expression.Constant(1.0));
        TimeSpan timeout = TimeSpan.FromSeconds(30);
        using var barrier = new Barrier(2);
        var results = new Expression?[2, 2];
        var entryCounts = new int[2, 2];
        var barrierReached = new bool[2, 2];
        var failures = new Exception?[2];

        Thread[] threads = Enumerable.Range(0, 2).Select(index => new Thread(() =>
        {
            try
            {
                using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
                {
                    results[index, 0] = ExpressionComparer.SimplifyForComparison(build());
                    entryCounts[index, 0] = ExpressionSimplifier.ComparisonMemoEntryCount;
                    barrierReached[index, 0] = barrier.SignalAndWait(timeout);
                    results[index, 1] = ExpressionComparer.SimplifyForComparison(build());
                    entryCounts[index, 1] = ExpressionSimplifier.ComparisonMemoEntryCount;
                    barrierReached[index, 1] = barrier.SignalAndWait(timeout);
                }
            }
            catch (Exception exception)
            {
                failures[index] = exception;
            }
        })).ToArray();

        foreach (Thread thread in threads) thread.Start();
        foreach (Thread thread in threads) Assert.IsTrue(thread.Join(timeout), "A worker thread did not finish in time.");

        for (int index = 0; index < 2; index++)
        {
            Assert.IsNull(failures[index], failures[index]?.ToString());
            Assert.IsTrue(barrierReached[index, 0] && barrierReached[index, 1], "Both sessions must genuinely overlap.");
            Assert.AreSame(results[index, 0], results[index, 1], "Each thread must reuse its own completed result.");
            Assert.IsTrue(entryCounts[index, 0] >= 1);
            Assert.AreEqual(entryCounts[index, 0], entryCounts[index, 1], "The second lookup must be a hit, adding no entry.");
        }

        Assert.AreNotSame(results[0, 0], results[1, 0], "A thread must never receive another thread's memo entry.");
        AssertNoMemoState();
    }

    // ------------------------------------------------------------------------------------------
    // Helpers and baseline values
    // ------------------------------------------------------------------------------------------

    /// <summary>Baseline (commit <c>133861c5</c>) result of the 12-term additive near-miss chain.</summary>
    private const string BaselineA12 = "((2 * x0) + ((3 * x1) + ((4 * x2) + ((5 * x3) + ((6 * x4) + ((7 * x5) + ((8 * x6) + ((9 * x7) + ((10 * x8) + ((11 * x9) + ((12 * x10) + (13 * x11))))))))))))";

    /// <summary>Baseline (commit <c>133861c5</c>) result of the 12-factor multiplication chain.</summary>
    private const string BaselineG12 = "(x0 * (x1 * (x2 * (x3 * (x4 * (x5 * (x6 * (x7 * (x8 * (x9 * (x10 * x11)))))))))))";

    /// <summary>Baseline (commit <c>133861c5</c>) invocation count of the first counting constant.</summary>
    private const int BaselineSpyB12C0 = 3;

    /// <summary>Baseline (commit <c>133861c5</c>) invocation count of the second counting constant.</summary>
    private const int BaselineSpyB12C1 = 0;

    /// <summary>
    /// Asserts that <paramref name="action"/> throws <typeparamref name="TException"/>, either directly or wrapped in the
    /// <see cref="TargetInvocationException"/> produced by the simplifier's reflective rule invocation.
    /// </summary>
    /// <typeparam name="TException">The expected exception type.</typeparam>
    /// <param name="action">The action expected to throw.</param>
    private static void AssertThrowsRuleException<TException>(Action action) where TException : Exception
    {
        Exception thrown = Assert.Throws<Exception>(action);
        while (thrown is TargetInvocationException { InnerException: not null } wrapper) thrown = wrapper.InnerException;
        Assert.IsInstanceOfType<TException>(thrown);
    }

    /// <summary>Compiles and evaluates a one-parameter expression at <c>x = 3</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="x">Its parameter.</param>
    /// <returns>The value.</returns>
    private static double Evaluate(Expression expression, ParameterExpression x)
        => Expression.Lambda<Func<double, double>>(expression, x).Compile()(3.0);

    /// <summary>Compiles and evaluates an expression over several parameters.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="parameters">Its parameters.</param>
    /// <param name="values">The parameter values.</param>
    /// <returns>The value.</returns>
    private static double Evaluate(Expression expression, ParameterExpression[] parameters, double[] values)
        => (double)Expression.Lambda(expression, parameters).Compile().DynamicInvoke(values.Cast<object>().ToArray())!;
}
