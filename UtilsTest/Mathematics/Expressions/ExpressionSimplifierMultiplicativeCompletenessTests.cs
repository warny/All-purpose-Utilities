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
/// Mission M2b — multiplicative completeness (<c>docs/expressions/SimplifierFlatten.md</c> §44): the occurrences of a composite power
/// base dispersed in a product (A2, L-16c), the inverse bases of the quotient expansion (A3, L-14) and the powers of sums (A4). Each
/// positive case is checked against the engine with its switch set (the historical result of <c>master</c> <c>79c946b9</c>), as a fixed
/// point after one call, and on the values of moderate sample points.
/// </summary>
[TestClass]
public class ExpressionSimplifierMultiplicativeCompletenessTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression Cp = Expression.Parameter(typeof(double), "c");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, Cp, X, Y, Z];
    private static readonly MethodInfo SinMethod = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;

    /// <summary>Moderate sample points (a, b, c, x, y, z): positive bases, so every real power is defined.</summary>
    private static readonly double[][] Samples =
    [
        [0.75, 1.25, 2.5, 1.5, 2.25, 3.75],
        [5.5, 4.0, 0.5, 0.125, 1.0, 0.25],
        [2.0, 3.0, 7.0, -1.5, -2.0, 0.1],
    ];

    /// <summary>An extension node the engine never reads: the operation holding it can reach user code.</summary>
    private sealed class OpaqueNode : Expression
    {
        /// <inheritdoc />
        public override ExpressionType NodeType => ExpressionType.Extension;

        /// <inheritdoc />
        public override Type Type => typeof(double);

        /// <inheritdoc />
        public override bool CanReduce => false;
    }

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

    /// <summary>A product.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    private static Expression M(Expression left, Expression right) => Expression.Multiply(left, right);

    /// <summary>A quotient.</summary>
    /// <param name="left">The dividend.</param>
    /// <param name="right">The divisor.</param>
    /// <returns>The quotient.</returns>
    private static Expression D(Expression left, Expression right) => Expression.Divide(left, right);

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

    /// <summary>A power.</summary>
    /// <param name="left">The base.</param>
    /// <param name="exponent">The exponent.</param>
    /// <returns>The power.</returns>
    private static Expression P(Expression left, Expression exponent) => Expression.Power(left, exponent);

    /// <summary>A power by a constant.</summary>
    /// <param name="left">The base.</param>
    /// <param name="exponent">The exponent.</param>
    /// <returns>The power.</returns>
    private static Expression P(Expression left, double exponent) => Expression.Power(left, K(exponent));

    /// <summary>The sine of <paramref name="argument"/>.</summary>
    /// <param name="argument">The argument.</param>
    /// <returns>The call.</returns>
    private static Expression Sin(Expression argument) => Expression.Call(SinMethod, argument);

    /// <summary>Runs <paramref name="action"/> with the named M2b switch set on this thread.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="property">The name of the switch property.</param>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    private static T Off<T>(string property, Func<T> action)
    {
        PropertyInfo info = typeof(ExpressionSimplifier).GetProperty(property, BindingFlags.NonPublic | BindingFlags.Static)!;
        object? previous = info.GetValue(null);
        info.SetValue(null, true);
        try
        {
            return action();
        }
        finally
        {
            info.SetValue(null, previous);
        }
    }

    /// <summary>One call, asserted to be a fixed point and to keep the values of the samples.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The result.</returns>
    private static Expression OneCall(Expression source)
    {
        Expression first = S(source);
        Assert.AreEqual(Text(first), Text(S(first)), "not a fixed point after one call: " + Text(source));
        AssertSameValues(source, first);
        return first;
    }

    /// <summary>Asserts that two trees give the same values on <see cref="Samples"/> (within the reassociation latitude of S3).</summary>
    /// <param name="expected">The source.</param>
    /// <param name="actual">The result.</param>
    private static void AssertSameValues(Expression expected, Expression actual)
    {
        Delegate source = Expression.Lambda(expected, Parameters).Compile();
        Delegate result = Expression.Lambda(actual, Parameters).Compile();
        foreach (double[] sample in Samples)
        {
            object[] arguments = sample.Cast<object>().ToArray();
            double left = (double)source.DynamicInvoke(arguments)!;
            double right = (double)result.DynamicInvoke(arguments)!;
            bool same = double.IsNaN(left) ? double.IsNaN(right) : !double.IsFinite(left) || !double.IsFinite(right) ? left.Equals(right) : Math.Abs(left - right) <= 1e-12 * Math.Max(1, Math.Max(Math.Abs(left), Math.Abs(right)));
            Assert.IsTrue(same, $"{Text(expected)} -> {Text(actual)} at ({string.Join(", ", sample)}): {left} against {right}");
        }
    }

    /// <summary>Every right, left and balanced association of <paramref name="factors"/>, in every order.</summary>
    /// <param name="factors">The factors.</param>
    /// <returns>The products.</returns>
    private static IEnumerable<Expression> Associations(Expression[] factors)
    {
        foreach (Expression[] order in Permutations(factors))
        {
            Expression right = order[^1];
            for (int i = order.Length - 2; i >= 0; i--) right = M(order[i], right);
            yield return right;

            Expression left = order[0];
            for (int i = 1; i < order.Length; i++) left = M(left, order[i]);
            yield return left;

            if (order.Length == 4) yield return M(M(order[0], order[1]), M(order[2], order[3]));
        }
    }

    /// <summary>The permutations of <paramref name="items"/>.</summary>
    /// <param name="items">The items.</param>
    /// <returns>Each permutation.</returns>
    private static IEnumerable<Expression[]> Permutations(Expression[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }

        for (int i = 0; i < items.Length; i++)
        {
            Expression[] rest = items.Where((_, index) => index != i).ToArray();
            foreach (Expression[] permutation in Permutations(rest)) yield return [items[i], .. permutation];
        }
    }

    // ---------------------------------------------------------------- A2: composite bases (L-16c)

    /// <summary>
    /// L-16c: the bare factors <c>a</c> and <c>b</c> of the base of <c>(a * b) ** x</c> join their power wherever they stand, in every order
    /// and association, adjacent or dispersed, with the bare base written as a node or as two factors; one form for all.
    /// </summary>
    [TestMethod]
    public void CompositeBase_JoinsItsPower_InEveryAssociation()
    {
        var forms = new HashSet<string>();
        foreach (Expression[] factors in new[]
        {
            new[] { P(M(A, B), X), Sin(Z), A, B },
            new[] { P(M(A, B), X), Sin(Z), M(A, B) },
        })
        {
            foreach (Expression source in Associations(factors))
            {
                Expression result = OneCall(source);
                StringAssert.Contains(Text(result), " ** (1 + x)", Text(source));

                // Bound parameters: one form whatever the order (free parameters tie in the canonical order, L-3).
                LambdaExpression bound = (LambdaExpression)S(Expression.Lambda(source, Parameters));
                forms.Add(Text(bound.Body));
            }
        }

        Assert.AreEqual(1, forms.Count, string.Join(" | ", forms));

        // The historical result, every factor apart, under the switch.
        Expression historical = Off(nameof(ExpressionSimplifier.CompositeBaseRecognitionDisabled), () => S(M(M(P(M(A, B), X), Sin(Z)), M(A, B))));
        StringAssert.Contains(Text(historical), "((a * b) ** x) * Math.Sin(z)");
        Assert.IsFalse(Text(historical).Contains("(1 + x)"), Text(historical));
    }

    /// <summary>
    /// Multiplicities: every available occurrence of the base is consumed (<c>a * a * b * b</c> gives two), a partial one leaves the extra
    /// factor (<c>a * a * b</c> gives one, <c>a</c> left), a missing part gives none; the base may be a quotient, and the power may stand in
    /// the denominator.
    /// </summary>
    [TestMethod]
    public void CompositeBase_ConsumesTheAvailableMultiplicity()
    {
        (Expression Source, string Expected)[] cases =
        [
            (M(M(M(M(A, A), B), B), P(M(A, B), X)), "(a * b) ** (2 + x)"),
            (M(M(M(A, A), B), P(M(A, B), X)), "a * ((a * b) ** (1 + x))"),
            (M(A, P(M(A, B), X)), "a * ((a * b) ** x)"),
            (M(D(M(P(D(A, B), X), Sin(Z)), B), A), "((a / b) ** (1 + x)) * Math.Sin(z)"),
            (D(Z, M(M(P(M(A, B), X), A), B)), "z / ((a * b) ** (1 + x))"),
            (M(M(P(M(A, Sin(Y)), X), Sin(Y)), A), "(a * Math.Sin(y)) ** (1 + x)"),
        ];
        foreach ((Expression source, string expected) in cases)
        {
            Assert.AreEqual(expected, Text(OneCall(source)), Text(source));
        }
    }

    /// <summary>
    /// Two bases sharing a factor are served greedily in the order of the form (deterministic: the first power takes <c>a</c>); a power of
    /// the same base twice merges every exponent; an unrelated atomic factor is never consumed.
    /// </summary>
    [TestMethod]
    public void CompositeBase_SharedFactors_AreServedOnce()
    {
        Expression shared = OneCall(M(M(M(M(P(M(A, B), X), P(M(A, Cp), Y)), A), B), Cp));
        StringAssert.Contains(Text(shared), "(a * b) ** (1 + x)");
        StringAssert.Contains(Text(shared), "(a * c) ** y");

        Assert.AreEqual("(a * b) ** (1 + (x + y))", Text(OneCall(M(M(M(P(M(A, B), X), P(M(A, B), Y)), A), B))));
        Assert.AreEqual("(a * b) ** (1 + x)", Text(OneCall(M(M(A, P(M(A, B), X)), B))));
        StringAssert.Contains(Text(OneCall(M(M(M(P(M(A, B), X), Sin(Z)), A), Sin(Y)))), "(a * b) ** x");
    }

    /// <summary>
    /// The exponents: a fractional or negative one merges as the binary rule merges <c>B * B ** e</c> (<c>(a * b) ** 0.5 * a * b</c> gives
    /// <c>(a * b) ** 1.5</c>), a power of a power is never merged with its base, and an exponent sum beyond 2^53 gives every occurrence
    /// back (the historical result).
    /// </summary>
    [TestMethod]
    public void CompositeBase_KeepsTheExponentContract()
    {
        Assert.AreEqual("(a * b) ** 1.5", Text(OneCall(M(M(P(M(A, B), 0.5), A), B))));
        Assert.AreEqual("(a * b) ** 0.5", Text(OneCall(M(M(P(M(A, B), -0.5), A), B))));

        string name = nameof(ExpressionSimplifier.CompositeBaseRecognitionDisabled);
        foreach (Expression source in new[]
        {
            M(M(P(P(M(A, B), X), 2), A), B),
            M(M(P(M(A, B), Add(K(9007199254740992), X)), A), B),
        })
        {
            Expression result = OneCall(source);
            Assert.AreEqual(Text(Off(name, () => S(source))), Text(result), Text(source));
        }
    }

    /// <summary>A shared base node and its rebuilt copy give the same result; an operation that may run user code keeps the historical one.</summary>
    [TestMethod]
    public void CompositeBase_SharedNodes_AndUserCode()
    {
        Expression ab = M(A, B);
        Assert.AreEqual(Text(OneCall(M(M(P(M(A, B), X), Sin(Z)), M(A, B)))), Text(OneCall(M(M(P(ab, X), Sin(Z)), ab))));

        string name = nameof(ExpressionSimplifier.CompositeBaseRecognitionDisabled);
        Expression guarded = M(M(M(M(P(M(A, B), X), Sin(Z)), A), B), new OpaqueNode());
        Assert.AreEqual(Text(Off(name, () => S(guarded))), Text(S(guarded)));
    }

    // ---------------------------------------------------------------- A3: inverse bases (L-14)

    /// <summary>
    /// L-14: <c>(a / b) ** 2 + a / b</c>, whose power the preparation distributes into <c>a ** 2 / b ** 2</c>, shares <c>a</c> and the inverse
    /// base <c>1 / b</c>: factored in one call, in either order and with a subtraction; the historical result under the switch.
    /// </summary>
    [TestMethod]
    public void QuotientPower_SharesTheInverseBase()
    {
        Expression q = D(A, B);
        (Expression Source, string Expected)[] cases =
        [
            (Add(P(q, 2), q), "(a * (1 + (a / b))) / b"),
            (Add(q, P(q, 2)), "(a * (1 + (a / b))) / b"),
            (Sub(P(q, 2), q), "(a * (-1 + (a / b))) / b"),
            (Add(P(q, 3), P(q, 2)), "((1 + (a / b)) * (a ** 2)) / (b ** 2)"),
            (Add(D(X, P(Y, 2)), D(Z, Y)), "(z + (x / y)) / y"),
        ];
        foreach ((Expression source, string expected) in cases)
        {
            Assert.AreEqual(expected, Text(OneCall(source)), Text(source));
        }

        Expression historical = Off(nameof(ExpressionSimplifier.InverseBaseMultiplicityDisabled), () => S(Add(P(q, 2), q)));
        Assert.AreEqual("(a / b) + ((a ** 2) / (b ** 2))", Text(historical));
    }

    /// <summary>
    /// The domain of A3: a chain of linear quotients alone stays with its families (unchanged), no factor cancels a numerator against a
    /// denominator (<c>b * x + x / b</c> keeps <c>b</c> and <c>1 / b</c> apart), and user code keeps the historical result.
    /// </summary>
    [TestMethod]
    public void QuotientPower_KeepsTheHistoricalDomain()
    {
        string name = nameof(ExpressionSimplifier.InverseBaseMultiplicityDisabled);
        foreach (Expression source in new[]
        {
            Add(D(X, Y), D(Z, Y)),
            Sub(Sub(K(1), D(X, Y)), D(Z, Y)),
            Add(D(A, B), D(Cp, X)),
            Add(P(D(A, B), 2), new OpaqueNode()),
        })
        {
            Assert.AreEqual(Text(Off(name, () => S(source))), Text(S(source)), Text(source));
        }

        Expression mixed = OneCall(Add(M(B, X), D(X, P(B, 2))));
        Assert.IsFalse(Text(mixed).Contains("b / b"), Text(mixed));
    }

    // ---------------------------------------------------------------- A4: powers of sums

    /// <summary>
    /// A4: the powers of a small sum share its multiplicity (<c>(a + b) ** 3 + (a + b) ** 2</c>), with a sum factor beside them
    /// (<c>(a + b) ** 2 + c * (a + b)</c>, numeric coefficients included), and the dispersed terms of the sum are regrouped first, so no
    /// factoring of the levels is lost (<c>(x + y) + a * (x + y) + (x + y) ** 2</c>).
    /// </summary>
    [TestMethod]
    public void SumPower_SharesItsMultiplicity()
    {
        Expression s = Add(A, B);
        (Expression Source, string Expected)[] cases =
        [
            (Add(P(s, 3), P(s, 2)), "(1 + (a + b)) * ((a + b) ** 2)"),
            (Add(P(s, 2), M(Cp, s)), "(a + b) * (a + (b + c))"),
            (Sub(P(s, 2), M(K(3), s)), "(-3 + (a + b)) * (a + b)"),
            (Add(Add(P(s, 2), M(K(2), P(s, 2))), K(0)), "3 * ((a + b) ** 2)"),
        ];
        foreach ((Expression source, string expected) in cases)
        {
            Assert.AreEqual(expected, Text(OneCall(source)), Text(source));
        }

        Expression xy = Add(X, Y);
        Expression regrouped = OneCall(Add(Add(xy, M(A, xy)), P(xy, 2)));
        Assert.AreEqual("(1 + (a + (x + y))) * (x + y)", Text(regrouped));

        string name = nameof(ExpressionSimplifier.SumPowerFactoringDisabled);
        Assert.AreEqual("((1 + a) * (x + y)) + ((x + y) ** 2)", Text(Off(name, () => S(Add(Add(xy, M(A, xy)), P(xy, 2))))));
        Assert.AreEqual("(c * (a + b)) + ((a + b) ** 2)", Text(Off(name, () => S(Add(P(s, 2), M(Cp, s))))));
    }

    /// <summary>
    /// The domain of A4: a sum factor without a power of a sum keeps the historical refusal (D-2: no sum is a first-class factor), so do a
    /// fractional power, a sum of more than eight terms, a sum holding a call of user code and an operation reaching user code.
    /// </summary>
    [TestMethod]
    public void SumPower_KeepsTheHistoricalDomain()
    {
        string name = nameof(ExpressionSimplifier.SumPowerFactoringDisabled);
        Expression s = Add(A, B);
        Expression wide = Enumerable.Range(0, 9).Select(i => (Expression)M(K(i + 2), X)).Aggregate(Add);
        foreach (Expression source in new[]
        {
            Add(M(Cp, s), M(X, s)),
            Add(Add(M(Cp, s), s), X),
            Add(P(s, 0.5), s),
            Add(P(wide, 2), M(Cp, wide)),
            Add(P(s, 2), new OpaqueNode()),
        })
        {
            Assert.AreEqual(Text(Off(name, () => S(source))), Text(S(source)), Text(source));
        }
    }

    /// <summary><see cref="ExpressionSimplifier.MultiplicativeCompletenessDisabled"/> sets and reads back the three switches of M2b.</summary>
    [TestMethod]
    public void Switches_ReadBack()
    {
        ExpressionSimplifier.MultiplicativeCompletenessDisabled = true;
        try
        {
            Assert.IsTrue(ExpressionSimplifier.CompositeBaseRecognitionDisabled);
            Assert.IsTrue(ExpressionSimplifier.InverseBaseMultiplicityDisabled);
            Assert.IsTrue(ExpressionSimplifier.SumPowerFactoringDisabled);
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeCompletenessDisabled = false;
        }

        Assert.IsFalse(ExpressionSimplifier.MultiplicativeCompletenessDisabled);
    }

    /// <summary>
    /// Review of #746: the mixed chains M2b must leave to the levels keep the result of <c>master</c>: a sum factor beside a power of
    /// another sum, a linear quotient beside a composite quotient of another divisor or whose factoring is larger, and the factors of a
    /// composite base an enclosing quotient cancels.
    /// </summary>
    [TestMethod]
    public void UnmatchedTerms_KeepTheHistoricalResult()
    {
        (Expression Source, string Expected)[] cases =
        [
            (D(M(P(D(A, B), 2), P(D(A, B), X)), P(D(A, B), 2)), "(a / b) ** x"),
            (Add(Add(A, B), M(Add(A, B), P(Add(X, Y), 2))), "(1 + ((x + y) ** 2)) * (a + b)"),
            (Add(D(A, P(X, 3)), D(A, B)), "(a / b) + (a / (x ** 3))"),
            (Add(D(Cp, M(A, B)), Add(D(Z, X), Z)), "z + ((c / (a * b)) + (z / x))"),
            (Add(Add(Z, D(Z, X)), D(Cp, M(X, B))), "z + ((c / (b * x)) + (z / x))"),
            (Add(P(Add(X, B), 2), Sub(A, M(A, Add(Y, K(1))))), "(0 - (a * y)) + ((b + x) ** 2)"),
        ];
        foreach ((Expression source, string expected) in cases)
        {
            Expression result = Bound(source);
            Assert.AreEqual(expected, Text(result), Text(source));
            Assert.AreEqual(Text(Off(nameof(ExpressionSimplifier.MultiplicativeCompletenessDisabled), () => Bound(source))), Text(result), "historical: " + Text(source));
            OneCall(source);
        }
    }

    /// <summary>
    /// Review of #746: a power of the same sum still admits the sum factor whatever the order of its terms, the negated product a group
    /// leaves is collected in the same call, and the factorable suffix below an unmatched term is still factored in one call.
    /// </summary>
    [TestMethod]
    public void MatchedTerms_AreFactoredInOneCall()
    {
        (Expression Source, string Expected)[] cases =
        [
            (Add(P(Add(A, B), 2), M(Cp, Add(B, A))), "(a + b) * (a + (b + c))"),
            (Add(P(Add(Y, K(1)), 2), Sub(A, M(A, Add(Y, K(1))))), "(0 - (a * y)) + ((1 + y) ** 2)"),
            (Add(D(X, P(Y, 2)), D(Z, Y)), "(z + (x / y)) / y"),
            (Add(Add(D(A, B), D(M(K(2), Z), X)), P(D(Y, X), 2)), "(a / b) + ((((y ** 2) / x) + (2 * z)) / x)"),
            (Sub(Sub(M(X, Add(A, B)), P(Add(X, Y), 3)), M(Z, Add(X, Y))), "(x * (a + b)) + (0 - ((x + y) * (z + ((x + y) ** 2))))"),
        ];
        foreach ((Expression source, string expected) in cases)
        {
            Assert.AreEqual(expected, Text(Bound(source)), Text(source));
            OneCall(source);
        }
    }

    /// <summary>
    /// Review of #746: a chain of sum factors without a power is refused once for its whole spine, the nodes below by one lookup: M2b adds
    /// a linear number of visits (it walked the chain again at every level: 400,000 more visits than <c>master</c> on 400 terms). The visits
    /// are counted inside an operation; outside one the counter is always zero.
    /// </summary>
    [TestMethod]
    public void SumFactorRefusals_AreRecordedForTheSpine()
    {
        static Expression Chain(int terms)
            => Enumerable.Range(0, terms).Select(n => M(Expression.Parameter(typeof(double), "p" + n), Add(A, B))).Aggregate(Add);
        static long Visits(int terms) => ExpressionResourceBudget.Run(ExpressionResourceLimits.Unlimited, null, null, null, Chain(terms), static chain =>
        {
            long before = ExpressionResourceBudget.StructuralVisits;
            S(chain);
            return ExpressionResourceBudget.StructuralVisits - before;
        });

        Assert.IsTrue(Visits(20) > 20, "the visits are counted");
        foreach (int terms in new[] { 40, 160 })
        {
            long added = Visits(terms) - Off(nameof(ExpressionSimplifier.MultiplicativeCompletenessDisabled), () => Visits(terms));
            Assert.IsTrue(added <= 8 * terms, $"{added} added visits for {terms} terms");
        }

        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            S(Chain(80));
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = null;
        }

        Assert.AreEqual(1, statistics.SumFactorRefusals);
        Assert.AreEqual(78, statistics.KnownFactorableRefusals);
    }

    /// <summary>Simplifies <paramref name="source"/> under a lambda binding every parameter in the order a, b, c, x, y, z, so the canonical order is fixed.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The body of the result.</returns>
    private static Expression Bound(Expression source) => ((LambdaExpression)S(Expression.Lambda(source, Parameters))).Body;
}
