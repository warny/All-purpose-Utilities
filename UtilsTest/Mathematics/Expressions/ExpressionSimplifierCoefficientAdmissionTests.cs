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
/// R16 (mission FLATTEN-SUBCACHE-FINAL-R16, <c>docs/expressions/SimplifierFlatten.md</c> §39.8): the admission of a factored coefficient
/// holding inert calls of constant arguments (gen#402) shares the bounded walk of the K admission. It took the decisions of a full
/// collection of the additive terms; it now stops at the first term past <see cref="ExpressionSimplifier.FinishedCoefficientTerms"/>, at
/// the first term refused and at <see cref="ExpressionSimplifier.CoefficientWalkNodes"/> visits, the bound being shared by both
/// coefficients. The tests check the cost of the walk (its visits), not only its decisions.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierCoefficientAdmissionTests
{
    /// <summary>The number of user calls made by <see cref="Probe"/>.</summary>
    [ThreadStatic]
    private static int t_probeCalls;

    /// <summary>A user method the effect analysis does not know: its calls are never inert.</summary>
    /// <param name="value">The argument.</param>
    /// <returns><paramref name="value"/>.</returns>
    public static double Probe(double value)
    {
        t_probeCalls++;
        return value;
    }

    /// <summary>A custom addition operator: a node built with it is no ordinary arithmetic.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    public static double CustomAdd(double left, double right) => left + right;

    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression[] Ps = Enumerable.Range(0, 400).Select(i => Expression.Parameter(typeof(double), "p" + i)).ToArray();
    private static readonly MethodInfo CosMethod = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;
    private static readonly MethodInfo SinMethod = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;
    private static readonly MethodInfo ProbeMethod = typeof(ExpressionSimplifierCoefficientAdmissionTests).GetMethod(nameof(Probe))!;
    private static readonly MethodInfo CustomAddMethod = typeof(ExpressionSimplifierCoefficientAdmissionTests).GetMethod(nameof(CustomAdd))!;

    private const int Limit = ExpressionSimplifier.FinishedCoefficientTerms;

    private static ParameterExpression P(int index) => Ps[index % Ps.Length];

    private static Expression ConstantCos => Expression.Call(CosMethod, Expression.Constant(0.5));

    /// <summary>A right-associated sum of <paramref name="count"/> terms built by <paramref name="leaf"/>.</summary>
    private static Expression RightChain(int count, Func<int, Expression> leaf)
    {
        Expression sum = leaf(count - 1);
        for (int i = count - 2; i >= 0; i--) sum = Expression.Add(leaf(i), sum);
        return sum;
    }

    /// <summary>A left-associated sum of <paramref name="count"/> terms built by <paramref name="leaf"/>.</summary>
    private static Expression LeftChain(int count, Func<int, Expression> leaf)
    {
        Expression sum = leaf(0);
        for (int i = 1; i < count; i++) sum = Expression.Add(sum, leaf(i));
        return sum;
    }

    /// <summary>A balanced sum of the terms <paramref name="low"/> to <paramref name="high"/> (excluded).</summary>
    private static Expression Balanced(int low, int high, Func<int, Expression> leaf)
        => high - low == 1 ? leaf(low) : Expression.Add(Balanced(low, (low + high) / 2, leaf), Balanced((low + high) / 2, high, leaf));

    /// <summary>A sum of parameters whose last term is the constant call <c>Cos(0.5)</c>.</summary>
    private static Expression WithCall(int count, int offset = 0) => RightChain(count, i => i == count - 1 ? ConstantCos : P(offset + i));

    /// <summary>
    /// The admission of <c>cc55c337</c> (the collection of gen#402), kept as the oracle of the decisions: every additive term of both
    /// coefficients is collected (through ordinary additions, subtractions and negations), then at most
    /// <see cref="ExpressionSimplifier.FinishedCoefficientTerms"/> added terms, each atomic or an inert call of constant arguments.
    /// </summary>
    private static bool Oracle(Expression left, Expression right)
    {
        var terms = new List<(Expression Term, bool Negative)>();
        Collect(terms, left, false);
        Collect(terms, right, false);
        return terms.Count <= Limit && terms.All(static t => !t.Negative && (IsAtomic(t.Term, 3) || IsConstantCall(t.Term)));
    }

    private static void Collect(List<(Expression, bool)> terms, Expression node, bool negative)
    {
        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.Add, Method: null } add:
                Collect(terms, add.Left, negative);
                Collect(terms, add.Right, negative);
                return;
            case BinaryExpression { NodeType: ExpressionType.Subtract, Method: null } subtract:
                Collect(terms, subtract.Left, negative);
                Collect(terms, subtract.Right, !negative);
                return;
            case UnaryExpression { NodeType: ExpressionType.Negate, Method: null } negate:
                Collect(terms, negate.Operand, !negative);
                return;
            default:
                terms.Add((node, negative));
                return;
        }
    }

    private static bool IsAtomic(Expression term, int depth) => term switch
    {
        ParameterExpression or ConstantExpression => true,
        BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide, Method: null } binary
            => depth > 0 && IsAtomic(binary.Left, depth - 1) && IsAtomic(binary.Right, depth - 1),
        _ => false,
    };

    /// <summary>The inert calls of these tests are <c>double.Cos</c> and <c>Math.Sin</c>; <see cref="Probe"/> is not inert.</summary>
    private static bool IsConstantCall(Expression term)
        => term is MethodCallExpression call && (call.Method == CosMethod || call.Method == SinMethod) && call.Arguments.All(static a => a is ConstantExpression);

    /// <summary>The walk with the constant-call policy of gen#402.</summary>
    private static bool Walk(Expression left, Expression right, out int visited)
        => ExpressionSimplifier.HasFewCoefficientTerms(left, right, true, out visited, out _, out _);

    /// <summary>D1: 15, 16 and 17 terms, every split, three shapes, a constant call among them: the decisions of the collection.</summary>
    [TestMethod]
    [DataRow(Limit - 1)]
    [DataRow(Limit)]
    [DataRow(Limit + 1)]
    public void Walk_DecidesAtTheBoundary(int total)
    {
        var shapes = new Func<int, Func<int, Expression>, Expression>[] { RightChain, LeftChain, (n, leaf) => Balanced(0, n, leaf) };
        foreach (var shape in shapes)
        {
            for (int left = 1; left < total; left++)
            {
                int leftCount = left;
                Expression l = shape(leftCount, i => i == leftCount - 1 ? ConstantCos : P(i));
                Expression r = shape(total - leftCount, i => P(100 + i));
                bool decision = ExpressionSimplifier.HasFewCoefficientTerms(l, r, true, out int visited, out _, out bool calls);
                Assert.AreEqual(total <= Limit, decision, $"{total} terms, {left} on the left");
                Assert.AreEqual(Oracle(l, r), decision);
                Assert.IsTrue(visited <= ExpressionSimplifier.CoefficientWalkNodes, visited.ToString());
                if (decision) Assert.IsTrue(calls, "the constant call is reported");

                // The historical policy refuses the call.
                Assert.IsFalse(ExpressionSimplifier.HasFewCoefficientTerms(l, r, false, out _, out _, out _));
            }
        }
    }

    /// <summary>
    /// D1: coefficients far past the bound (up to 100,000 terms, three shapes): refused after a number of visits that does not depend
    /// on their size. The collection of <c>cc55c337</c> put every term in a list first.
    /// </summary>
    [TestMethod]
    public void Walk_RefusalCostDoesNotGrowWithTheSize()
    {
        var shapes = new (string Name, Func<int, Expression> Build)[]
        {
            ("right", n => RightChain(n, i => i == n - 1 ? ConstantCos : P(i))),
            ("left", n => LeftChain(n, i => i == 0 ? ConstantCos : P(i))),
            ("balanced", n => Balanced(0, n, i => i == 0 ? ConstantCos : P(i))),
        };
        foreach ((string name, Func<int, Expression> build) in shapes)
        {
            var costs = new List<int>();
            foreach (int size in new[] { Limit + 1, 50, 1_000, 100_000 })
            {
                Assert.IsFalse(Walk(build(size), ConstantCos, out int visited), $"{name} {size}");
                Assert.IsTrue(visited <= ExpressionSimplifier.CoefficientWalkNodes, $"{name} {size}: {visited}");
                costs.Add(visited);
            }

            Assert.AreEqual(costs[1], costs[3], $"{name}: the cost of a refusal grows with the size ({string.Join(", ", costs)})");
        }
    }

    /// <summary>D2: the bound applies to the terms of both coefficients together.</summary>
    [TestMethod]
    [DataRow(Limit - 1, 1, true)]
    [DataRow(Limit, 1, false)]
    [DataRow(1, Limit, false)]
    [DataRow(1, Limit - 1, true)]
    [DataRow(Limit / 2, Limit / 2, true)]
    [DataRow(Limit / 2 + 1, Limit / 2, false)]
    [DataRow(Limit, Limit, false)]
    public void Walk_SharesTheBoundBetweenCoefficients(int left, int right, bool expected)
    {
        Expression l = WithCall(left), r = WithCall(right, 100);
        Assert.AreEqual(expected, Walk(l, r, out int visited), $"{left} + {right}");
        Assert.AreEqual(expected, Oracle(l, r));
        Assert.IsTrue(visited <= ExpressionSimplifier.CoefficientWalkNodes);
    }

    /// <summary>
    /// D3: a term the admission refuses (a call of a parameter, a user call, a negation, a subtraction, a custom addition, a product
    /// holding a sum) at the start, the middle or the end of a right chain of 16 terms: the walk stops on it, after exactly the visits
    /// that lead to it, and does not look at the rest.
    /// </summary>
    [TestMethod]
    public void Walk_StopsAtTheFirstRefusedTerm()
    {
        var refused = new (string Name, Func<Expression> Build)[]
        {
            ("call of a parameter", () => Expression.Call(CosMethod, X)),
            ("user call", () => Expression.Call(ProbeMethod, Expression.Constant(1.0))),
            ("negation", () => Expression.Negate(X)),
            ("subtraction", () => Expression.Subtract(X, Ps[300])),
            ("custom addition", () => Expression.Add(X, Ps[300], CustomAddMethod)),
            ("product holding a sum", () => Expression.Multiply(X, Expression.Add(Ps[300], Ps[301]))),
            ("product holding a constant call", () => Expression.Multiply(X, ConstantCos)),
        };
        const int count = Limit;
        foreach ((string name, Func<Expression> build) in refused)
        {
            foreach (int position in new[] { 0, count / 2, count - 1 })
            {
                Expression coefficient = RightChain(count, i => i == position ? build() : i == count / 2 + 1 ? ConstantCos : P(i));

                // Visits of a right chain: the term i comes at visit 2i + 2, the last one at 2n - 1.
                int expected = position == count - 1 ? 2 * count - 1 : 2 * position + 2;
                Assert.IsFalse(Walk(coefficient, P(399), out int visited), $"{name} at {position}");
                Assert.AreEqual(expected, visited, $"{name} at {position}: the walk went on after the refusal");
                Assert.IsFalse(Oracle(coefficient, P(399)), $"{name}: the oracle admits it");
            }
        }
    }

    /// <summary>
    /// D4: a shared additive DAG (<c>s0 = p0 + Cos(0.5)</c>, <c>s(k+1) = s(k) + s(k)</c>, 2^(k+1) occurrences): every occurrence is one
    /// term, and the walk stops at the bound without expanding the DAG, whatever its depth.
    /// </summary>
    [TestMethod]
    public void Walk_IsBoundedOnASharedDag()
    {
        foreach (int depth in new[] { 1, 2, 3, 4, 10, 40, 1000 })
        {
            Expression shared = Expression.Add(P(0), ConstantCos);
            for (int i = 0; i < depth; i++) shared = Expression.Add(shared, shared);
            bool decision = Walk(shared, P(1), out int visited);
            long occurrences = depth < 62 ? (2L << depth) + 1 : long.MaxValue;
            Assert.AreEqual(occurrences <= Limit, decision, $"depth {depth}");
            Assert.IsTrue(visited <= ExpressionSimplifier.CoefficientWalkNodes, $"depth {depth}: {visited}");
        }
    }

    /// <summary>
    /// The decisions of the collection (the oracle), on 3,000 random coefficients of 1 to 40 terms mixing parameters, constants,
    /// products, quotients, constant calls, calls of parameters, user calls, negations, subtractions and custom additions.
    /// </summary>
    [TestMethod]
    public void Walk_KeepsTheDecisionsOfTheCollection()
    {
        var random = new Random(16);
        Expression Leaf(int index) => random.Next(14) switch
        {
            0 => Expression.Constant((double)index),
            1 => Expression.Multiply(Expression.Constant(2.0), P(index)),
            2 => Expression.Divide(P(index), P(index + 1)),
            3 => Expression.Multiply(P(index), Expression.Add(P(index + 1), Expression.Constant(1.0))),
            4 => ConstantCos,
            5 => Expression.Call(SinMethod, Expression.Constant((double)index)),
            6 => Expression.Call(SinMethod, P(index)),
            7 => Expression.Call(ProbeMethod, Expression.Constant(1.0)),
            8 => Expression.Negate(P(index)),
            9 => Expression.Subtract(P(index), P(index + 1)),
            10 => Expression.Add(P(index), P(index + 1), CustomAddMethod),
            _ => P(index),
        };
        Expression Tree(int count, ref int next)
        {
            if (count == 1) return Leaf(next++);
            int split = random.Next(1, count);
            Expression left = Tree(split, ref next);
            return Expression.Add(left, Tree(count - split, ref next));
        }

        int admitted = 0;
        for (int round = 0; round < 3000; round++)
        {
            int next = 0;
            int size = random.Next(4) == 0 ? random.Next(1, 40) : random.Next(1, 10);
            Expression l = Tree(size, ref next), r = Tree(random.Next(1, 8), ref next);
            bool decision = Walk(l, r, out int visited);
            Assert.AreEqual(Oracle(l, r), decision, $"round {round}: {l} | {r}");
            Assert.IsTrue(visited <= ExpressionSimplifier.CoefficientWalkNodes);
            if (decision) admitted++;
        }

        Assert.IsTrue(admitted > 30, $"too few admitted coefficients to compare ({admitted})");
    }

    /// <summary>
    /// D1/F2 through the public engine: <c>x * (p0 + … + p(n-1) + Cos(0.5)) + x * Cos(0.5)</c>. The admission of the coefficient costs
    /// at most <see cref="ExpressionSimplifier.CoefficientWalkNodes"/> visits whatever <c>n</c> (the collection of <c>cc55c337</c> put
    /// <c>n + 2</c> terms in a list); 16 terms are admitted, 17 or more refused; the values are kept.
    /// </summary>
    [TestMethod]
    [DataRow(Limit - 2, true)]
    [DataRow(Limit - 1, false)]
    [DataRow(Limit, false)]
    [DataRow(50, false)]
    [DataRow(400, false)]
    public void Engine_RefusalCostDoesNotGrowWithTheCoefficient(int count, bool admitted)
    {
        Expression source = Expression.Add(Expression.Multiply(X, Expression.Add(RightChain(count, P), ConstantCos)), Expression.Multiply(X, ConstantCos));
        FlattenAdmissionStatistics statistics = Measure(source, out Expression once);
        Assert.AreEqual(1, statistics.CoefficientAdmissions);
        Assert.AreEqual(admitted ? 1 : 0, statistics.CoefficientConstantCallAdmissions);
        Assert.AreEqual(admitted ? 2 * (count + 2) - 2 : ExpressionSimplifier.CoefficientWalkNodes, statistics.CoefficientAdmissionVisits);
        AssertSameValues(source, once);
        if (admitted) Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), "not a fixed point");
    }

    /// <summary>D2 through the public engine: the coefficients of both terms share the bound.</summary>
    [TestMethod]
    [DataRow(7, 7, true)]
    [DataRow(8, 7, false)]
    [DataRow(1, 14, false)]
    [DataRow(14, 1, false)]
    [DataRow(1, 13, true)]
    public void Engine_SharesTheBoundBetweenCoefficients(int left, int right, bool admitted)
    {
        Expression source = Expression.Add(
            Expression.Multiply(X, Expression.Add(RightChain(left, P), ConstantCos)),
            Expression.Multiply(X, Expression.Add(RightChain(right, i => P(100 + i)), ConstantCos)));
        FlattenAdmissionStatistics statistics = Measure(source, out Expression once);
        Assert.AreEqual(1, statistics.CoefficientAdmissions);
        Assert.AreEqual(admitted ? 1 : 0, statistics.CoefficientConstantCallAdmissions, $"{left} + {right}");
        Assert.IsTrue(statistics.CoefficientAdmissionVisits <= ExpressionSimplifier.CoefficientWalkNodes);
        AssertSameValues(source, once);
    }

    /// <summary>
    /// D3/D6 through the public engine: a coefficient holding a user call is never admitted and the simplification calls no user code
    /// (the result calls it as often as the source); a call of a parameter is refused after the visits that lead to it.
    /// </summary>
    [TestMethod]
    public void Engine_RefusesUserCallsAndCallsOfParameters()
    {
        Expression userCall = Expression.Call(ProbeMethod, Expression.Constant(1.0));
        Expression source = Expression.Add(Expression.Multiply(X, Expression.Add(P(0), userCall)), Expression.Multiply(X, ConstantCos));
        t_probeCalls = 0;
        FlattenAdmissionStatistics statistics = Measure(source, out Expression once);
        Assert.AreEqual(0, t_probeCalls, "the simplification called user code");
        Assert.AreEqual(0, statistics.CoefficientConstantCallAdmissions);
        AssertSameValues(source, once);
        t_probeCalls = 0;
        Evaluate(source, 1.25);
        int sourceCalls = t_probeCalls;
        t_probeCalls = 0;
        Evaluate(once, 1.25);
        Assert.AreEqual(sourceCalls, t_probeCalls, "the number of user calls changed");

        Expression callOfParameter = Expression.Add(Expression.Multiply(X, Expression.Add(P(0), Expression.Call(CosMethod, P(1)))), Expression.Multiply(X, ConstantCos));
        ExpressionSimplifier.CompositeCoefficientTermsDisabled = true;
        try
        {
            statistics = Measure(callOfParameter, out once);
        }
        finally
        {
            ExpressionSimplifier.CompositeCoefficientTermsDisabled = false;
        }

        Assert.AreEqual(1, statistics.CoefficientAdmissions);
        Assert.AreEqual(0, statistics.CoefficientAdmitted);
        Assert.AreEqual(3, statistics.CoefficientAdmissionVisits, "the walk went on after the call of a parameter");
        AssertSameValues(callOfParameter, once);

        // Mission M1 (KM): the inert call of a parameter is a composite term, admitted after the same visits, the coefficient merged only.
        statistics = Measure(callOfParameter, out once);
        Assert.AreEqual(1, statistics.CoefficientAdmissions);
        Assert.AreEqual(1, statistics.CoefficientAdmitted);
        Assert.AreEqual(1, statistics.CoefficientCompositeAdmissions);
        Assert.AreEqual(1, statistics.CoefficientConstantCallAdmissions, "the other coefficient is a constant call");
        AssertSameValues(callOfParameter, once);
    }

    /// <summary>
    /// D4 through the public engine: a shared DAG never reaches the walk widened. Its identical operands are merged by the preparation
    /// (<c>s + s</c> becomes <c>2 * s</c>) before the factoring; a deep one is refused by the node limit of the default budgets. Either
    /// way no admission visits more than <see cref="ExpressionSimplifier.CoefficientWalkNodes"/> nodes.
    /// </summary>
    [TestMethod]
    public void Engine_SharedDagsStayBounded()
    {
        foreach (int depth in new[] { 3, 5, 10, 20, 40 })
        {
            Expression shared = Expression.Add(P(0), ConstantCos);
            for (int i = 0; i < depth; i++) shared = Expression.Add(shared, shared);
            Expression source = Expression.Add(Expression.Multiply(X, shared), Expression.Multiply(X, ConstantCos));
            var statistics = new FlattenAdmissionStatistics();
            ExpressionSimplifier.AdmissionStatistics = statistics;
            try
            {
                new ExpressionSimplifier().Simplify(source);
            }
            catch (ExpressionResourceLimitException)
            {
                // The default limits refuse the logical size of a deep DAG.
            }
            finally
            {
                ExpressionSimplifier.AdmissionStatistics = null;
            }

            Assert.IsTrue(statistics.CoefficientAdmissionVisits <= ExpressionSimplifier.CoefficientWalkNodes * Math.Max(1, statistics.CoefficientAdmissions), $"depth {depth}");
        }
    }

    /// <summary>
    /// Mission M2 (H): the common factors of an admitted coefficient are not searched when it holds an inert call of constant arguments
    /// (gen#402: the K refusal of calls protects the probes of diff#3627), nor when it holds a composite term beside a term
    /// <c>c * (sum)</c>, which the global factoring cannot see into; both keep the historical monomials, with no completion counted.
    /// A coefficient of parameters and composite terms only is completed.
    /// </summary>
    [TestMethod]
    public void Engine_CompletionSkipsConstantCallsAndCoefficientTimesSumTerms()
    {
        Expression sine = Expression.Call(SinMethod, P(1));
        Expression constantCall = Expression.Add(Expression.Multiply(X, Expression.Add(Expression.Add(P(0), sine), ConstantCos)), Expression.Multiply(X, P(0)));
        Expression timesSum = Expression.Add(
            Expression.Multiply(X, Expression.Add(Expression.Add(Expression.Constant(1.0), sine), Expression.Multiply(Expression.Constant(2.0), Expression.Add(P(2), P(3))))),
            Expression.Multiply(X, P(2)));
        Expression completed = Expression.Add(Expression.Multiply(X, Expression.Add(Expression.Constant(1.0), sine)), Expression.Multiply(X, Expression.Multiply(P(2), sine)));

        foreach ((Expression source, bool expected) in new[] { (constantCall, false), (timesSum, false), (completed, true) })
        {
            FlattenAdmissionStatistics statistics = Measure(source, out Expression once);
            Assert.AreEqual(1, statistics.CoefficientAdmitted, source.ToString());
            Assert.AreEqual(expected ? 1 : 0, statistics.CoefficientCompletions, source.ToString());
            AssertSameValues(source, once);
        }
    }

    /// <summary>
    /// Review R10 of #745: the constant-call guard of H on the coefficients K does not shape, whose shape stays at its default: a
    /// coefficient holding a subtraction (<c>(cos(0.5) - x) + y*cos(0.5)</c>, NotAdded), a difference of the two products, and two
    /// non-additive coefficients. A pair holding a call of constant arguments is never completed and keeps the result of the engine
    /// without H, whatever the path; the same pairs over a call of a parameter are completed.
    /// </summary>
    [TestMethod]
    public void Engine_ConstantCallGuardHoldsOnTheUnshapedCoefficients()
    {
        Expression sine = Expression.Call(SinMethod, P(1));
        Expression Subtraction(Expression call) => Expression.Add(Expression.Multiply(X, Expression.Subtract(call, P(0))), Expression.Multiply(X, Expression.Multiply(P(2), call)));
        Expression Difference(Expression call) => Expression.Subtract(Expression.Multiply(X, Expression.Multiply(call, P(0))), Expression.Multiply(X, call));
        Expression Singles(Expression call) => Expression.Add(Expression.Multiply(X, Expression.Multiply(call, P(0))), Expression.Multiply(X, Expression.Multiply(call, P(2))));
        Expression Negated(Expression call) => Expression.Add(Expression.Multiply(X, Expression.Add(Expression.Negate(P(0)), call)), Expression.Multiply(X, Expression.Multiply(P(2), call)));

        foreach (Func<Expression, Expression> shape in new Func<Expression, Expression>[] { Subtraction, Difference, Singles, Negated })
        {
            Expression source = shape(ConstantCos);
            FlattenAdmissionStatistics statistics = Measure(source, out Expression once);
            Assert.AreEqual(0, statistics.CoefficientCompletions, source.ToString());
            ExpressionSimplifier.CoefficientCommonFactorsDisabled = true;
            Expression historical;
            try
            {
                historical = new ExpressionSimplifier().Simplify(source);
            }
            finally
            {
                ExpressionSimplifier.CoefficientCommonFactorsDisabled = false;
            }

            Assert.AreEqual(historical.ToString(), once.ToString(), source.ToString());
            AssertSameValues(source, once);
        }

        // The same paths over a call of a parameter: the subtraction and the negated term are completed (the other two are factored by
        // the historical path already).
        foreach (Expression source in new[] { Subtraction(sine), Negated(sine) })
        {
            FlattenAdmissionStatistics statistics = Measure(source, out Expression once);
            Assert.AreEqual(1, statistics.CoefficientCompletions, source.ToString());
            AssertSameValues(source, once);
        }
    }

    /// <summary>
    /// Review R12 of #745, classification: the walk of K tells a call of constant arguments inside an admitted composite term
    /// (<c>p1 * cos(0.5)</c>, <c>cos(0.5) / p1</c>, <c>Sin(p1 * cos(0.5))</c>) apart from a term that is itself a constant call (the
    /// historical <see cref="ExpressionSimplifier.CoefficientShape.HasConstantCalls"/>, unchanged); a composite term over <c>Sin(p1)</c>
    /// holds none; a composite term the walk refuses (a conversion) leaves the coefficient refused.
    /// </summary>
    [TestMethod]
    public void Shape_TellsTheConstantCallsOfTheCompositeTerms()
    {
        Expression sine = Expression.Call(SinMethod, P(1));
        ExpressionSimplifier.CoefficientShape Shape(Expression left, Expression right) => ExpressionSimplifier.ShapeFactoredCoefficient(left, right, typeof(double), true, true);

        foreach (Expression composite in new Expression[]
        {
            Expression.Multiply(P(1), ConstantCos),
            Expression.Divide(ConstantCos, P(1)),
            Expression.Call(SinMethod, Expression.Multiply(P(1), ConstantCos)),
        })
        {
            ExpressionSimplifier.CoefficientShape shape = Shape(Expression.Add(P(0), composite), P(2));
            Assert.IsTrue(shape.Admitted && shape.HasCompositeTerms, composite.ToString());
            Assert.IsTrue(shape.HasNestedConstantCalls, composite.ToString());
            Assert.IsFalse(shape.HasConstantCalls, composite.ToString());
        }

        ExpressionSimplifier.CoefficientShape standalone = Shape(Expression.Add(P(0), ConstantCos), P(2));
        Assert.IsTrue(standalone.Admitted && standalone.HasConstantCalls && !standalone.HasNestedConstantCalls && !standalone.HasCompositeTerms);

        ExpressionSimplifier.CoefficientShape overSine = Shape(Expression.Add(P(0), Expression.Multiply(P(2), sine)), P(3));
        Assert.IsTrue(overSine.Admitted && overSine.HasCompositeTerms && !overSine.HasNestedConstantCalls && !overSine.HasConstantCalls);

        Expression converted = Expression.Convert(Expression.Convert(ConstantCos, typeof(float)), typeof(double));
        ExpressionSimplifier.CoefficientShape refused = Shape(Expression.Add(P(0), Expression.Multiply(P(1), converted)), P(2));
        Assert.IsFalse(refused.Admitted || refused.HasCompositeTerms || refused.HasNestedConstantCalls);
    }

    /// <summary>
    /// Review R12 of #745, engine: a coefficient admitted by K with a composite term holding a call of constant arguments
    /// (<c>x*(p0 + p1*cos(0.5)) + x*(p2*cos(0.5))</c>) was completed by H (<c>p0 + (p1 + p2) * cos(0.5)</c> in one call); it now keeps the
    /// historical monomials, the result of the engine without H, whatever the composite (product, quotient, call of a product, several
    /// composites, constant and non-constant calls mixed); the next calls reach the same fixed point as without H. The same shapes over
    /// <c>Sin(p1)</c> are still completed, a standalone constant call keeps its historical admission, and a refused composite term its
    /// refusal.
    /// </summary>
    [TestMethod]
    public void Engine_ConstantCallGuardHoldsInsideCompositeTerms()
    {
        Expression cos = ConstantCos, sine = Expression.Call(SinMethod, P(1));
        Expression Pair(Expression left, Expression right) => Expression.Add(Expression.Multiply(X, left), Expression.Multiply(X, right));
        Expression Sum(Expression left, Expression right) => Expression.Add(left, right);
        Expression Product(Expression left, Expression right) => Expression.Multiply(left, right);
        Expression converted = Expression.Convert(Expression.Convert(cos, typeof(float)), typeof(double));

        var guarded = new (string Name, Expression Source, int Admitted)[]
        {
            ("product", Pair(Sum(P(0), Product(P(1), cos)), Product(P(2), cos)), 1),
            ("quotient", Pair(Sum(P(0), Expression.Divide(cos, P(1))), Sum(P(1), Expression.Divide(cos, P(2)))), 1),
            ("nested call", Pair(Sum(P(0), Expression.Call(SinMethod, Product(P(1), cos))), Product(P(2), cos)), 1),
            ("several composites", Pair(Sum(P(0), Product(P(1), cos)), Sum(P(3), Product(P(2), cos))), 1),
            ("mixed calls", Pair(Sum(P(0), Product(P(2), cos)), Sum(Product(P(3), sine), Product(P(2), sine))), 1),
            ("standalone call", Pair(Sum(Sum(P(0), sine), cos), P(0)), 1),
            ("refused composite", Pair(Sum(P(0), Product(P(1), converted)), Product(P(2), cos)), 0),
        };
        foreach ((string name, Expression source, int admitted) in guarded)
        {
            FlattenAdmissionStatistics statistics = Measure(source, out Expression once);
            Assert.AreEqual(1, statistics.CoefficientAdmissions, name);
            Assert.AreEqual(admitted, statistics.CoefficientAdmitted, name);
            Assert.AreEqual(0, statistics.CoefficientCompletions, name);
            (Expression historical, Expression historicalFixedPoint) = WithoutCoefficientCommonFactors(source);
            Assert.AreEqual(historical.ToString(), once.ToString(), name);
            Assert.AreEqual(historicalFixedPoint.ToString(), FixedPoint(once).ToString(), name);
            AssertSameValues(source, once);
        }

        // The standalone constant call keeps its historical counter (gen#402); the composite paths count no constant-call admission.
        Assert.AreEqual(1, Measure(guarded[5].Source, out _).CoefficientConstantCallAdmissions);
        Assert.AreEqual(0, Measure(guarded[0].Source, out _).CoefficientConstantCallAdmissions);

        // The same composite over Sin(p1) is completed in one call.
        Expression completedSource = Pair(Sum(P(0), Product(P(2), sine)), Product(P(3), sine));
        FlattenAdmissionStatistics completed = Measure(completedSource, out Expression completedOnce);
        Assert.AreEqual(1, completed.CoefficientCompletions);
        Assert.AreEqual(completedOnce.ToString(), FixedPoint(completedOnce).ToString());
        AssertSameValues(completedSource, completedOnce);
    }

    /// <summary>Simplifies <paramref name="source"/> once with H switched off, and gives that result and its fixed point.</summary>
    private static (Expression Once, Expression FixedPoint) WithoutCoefficientCommonFactors(Expression source)
    {
        ExpressionSimplifier.CoefficientCommonFactorsDisabled = true;
        try
        {
            Expression once = new ExpressionSimplifier().Simplify(source);
            return (once, FixedPoint(once));
        }
        finally
        {
            ExpressionSimplifier.CoefficientCommonFactorsDisabled = false;
        }
    }

    /// <summary>Simplifies <paramref name="expression"/> until it no longer changes (at most four calls).</summary>
    private static Expression FixedPoint(Expression expression)
    {
        for (int call = 0; call < 4; call++)
        {
            Expression next = new ExpressionSimplifier().Simplify(expression);
            if (ExpressionComparer.StructuralEqualsRaw(next, expression)) return next;
            expression = next;
        }

        return expression;
    }

    /// <summary>Simplifies <paramref name="source"/> once while recording the admission counters.</summary>
    private static FlattenAdmissionStatistics Measure(Expression source, out Expression once)
    {
        var statistics = new FlattenAdmissionStatistics();
        ExpressionSimplifier.AdmissionStatistics = statistics;
        try
        {
            once = new ExpressionSimplifier().Simplify(source);
        }
        finally
        {
            ExpressionSimplifier.AdmissionStatistics = null;
        }

        return statistics;
    }

    /// <summary>Evaluates <paramref name="expression"/> with <c>x</c> and every <c>p(i)</c> bound to deterministic values.</summary>
    private static double Evaluate(Expression expression, double seed)
    {
        var parameters = new ParameterExpression[Ps.Length + 1];
        parameters[0] = X;
        System.Array.Copy(Ps, 0, parameters, 1, Ps.Length);
        var values = new object[parameters.Length];
        for (int i = 0; i < values.Length; i++) values[i] = seed + (i % 7) * 0.375 - (i % 3);
        return (double)Expression.Lambda(expression, parameters).Compile().DynamicInvoke(values)!;
    }

    /// <summary>Asserts that <paramref name="simplified"/> has the values of <paramref name="source"/> at two points.</summary>
    private static void AssertSameValues(Expression source, Expression simplified)
    {
        foreach (double seed in new[] { 1.25, -2.5 })
        {
            double expected = Evaluate(source, seed), actual = Evaluate(simplified, seed);
            Assert.AreEqual(expected, actual, 1e-9 * Math.Max(1, Math.Abs(expected)), $"{simplified}");
        }
    }
}
