using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-POWER, L-20: the observed comparison memo (S5 P15) admits the predefined operators whose node carries a method
/// (the <see cref="double"/> power and its <see cref="Math.Pow(double, double)"/>, the <c>decimal</c> arithmetic and negation), with
/// the test of P9, and still refuses every user-defined operator, conversion lambda and lifted operator.
/// </summary>
[TestClass]
public class ExpressionSimplifierObservedPowerMemoTests
{
    /// <summary>The <see cref="Math.Sin(double)"/> method.</summary>
    private static readonly MethodInfo Sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;

    /// <summary>The <see cref="Math.Pow(double, double)"/> method.</summary>
    private static readonly MethodInfo MathPow = typeof(Math).GetMethod(nameof(Math.Pow), [typeof(double), typeof(double)])!;

    /// <summary>A custom power of the same signature as <see cref="Math.Pow(double, double)"/>.</summary>
    /// <param name="left">The base.</param>
    /// <param name="right">The exponent.</param>
    /// <returns>The power.</returns>
    public static double Pow(double left, double right) => Math.Pow(left, right);

    /// <summary>A custom <c>decimal</c> addition.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    public static decimal AddDecimal(decimal left, decimal right) => left + right;

    /// <summary>A custom <c>decimal</c> negation.</summary>
    /// <param name="value">The operand.</param>
    /// <returns>The opposite.</returns>
    public static decimal NegateDecimal(decimal value) => -value;

    /// <summary>The method of <see cref="Pow(double, double)"/>.</summary>
    private static readonly MethodInfo CustomPow = typeof(ExpressionSimplifierObservedPowerMemoTests).GetMethod(nameof(Pow))!;

    /// <summary>
    /// The eligibility table of phase A2, now with the power: P9 is unchanged (calls stay ineligible there), and P15 admits the
    /// ordinary power whatever its exponent (integer, fractional, symbolic), alone, with a call and under a call.
    /// </summary>
    [TestMethod]
    public void Powers_AreObservedEligible()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression y = Expression.Parameter(typeof(double), "y");
        ParameterExpression z = Expression.Parameter(typeof(double), "z");
        Expression sin = Expression.Call(Sin, z);
        (Expression Tree, bool P9, bool P15)[] table =
        [
            (Expression.Multiply(x, y), true, true),
            (Expression.Power(x, Expression.Constant(2.0)), true, true),
            (Expression.Power(x, y), true, true),
            (sin, false, true),
            (Expression.Multiply(x, sin), false, true),
            (Expression.Multiply(Expression.Power(x, Expression.Constant(2.0)), sin), false, true),
            (Expression.Multiply(Expression.Power(x, Expression.Constant(0.5)), sin), false, true),
            (Expression.Multiply(Expression.Power(x, y), sin), false, true),
            (Expression.Power(sin, Expression.Constant(0.5)), false, true),
            (Expression.Call(MathPow, x, y), false, true),
        ];

        foreach ((Expression tree, bool p9, bool p15) in table)
        {
            Assert.AreEqual(p9, ExpressionSimplifier.IsComparisonMemoEligible(tree), "P9 " + tree);
            Assert.AreEqual(p15, ExpressionSimplifier.IsObservedComparisonMemoEligible(tree), "P15 " + tree);
        }
    }

    /// <summary>
    /// The <c>decimal</c> operators and negation are admitted as P9 admits them; a user-defined operator of the same signature, a
    /// conversion operator and a lifted power stay refused.
    /// </summary>
    [TestMethod]
    public void OperatorMethods_AreAdmittedOnlyWhenPredefined()
    {
        ParameterExpression d = Expression.Parameter(typeof(decimal), "d");
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression n = Expression.Parameter(typeof(double?), "n");
        Expression decimalCall = Expression.Call(typeof(Math).GetMethod(nameof(Math.Abs), [typeof(decimal)])!, d);
        MethodInfo addDecimal = typeof(ExpressionSimplifierObservedPowerMemoTests).GetMethod(nameof(AddDecimal))!;
        MethodInfo negateDecimal = typeof(ExpressionSimplifierObservedPowerMemoTests).GetMethod(nameof(NegateDecimal))!;

        Expression[] eligible =
        [
            Expression.Add(d, decimalCall),
            Expression.Multiply(d, Expression.Constant(2m)),
            Expression.Negate(decimalCall),
            Expression.Power(Expression.Call(Sin, x), x),
        ];
        Expression[] ineligible =
        [
            Expression.Power(x, Expression.Constant(2.0), CustomPow),
            Expression.Power(Expression.Call(Sin, x), x, CustomPow),
            Expression.Add(d, decimalCall, addDecimal),
            Expression.Negate(decimalCall, negateDecimal),
            Expression.Multiply(Expression.Power(x, x, CustomPow), Expression.Call(Sin, x)),
            Expression.Power(n, n),
            Expression.Convert(x, typeof(decimal)),
            Expression.Add(d, Expression.Convert(x, typeof(decimal))),
        ];

        foreach (Expression expression in eligible) Assert.IsTrue(ExpressionSimplifier.IsObservedComparisonMemoEligible(expression), expression.ToString());
        foreach (Expression expression in ineligible) Assert.IsFalse(ExpressionSimplifier.IsObservedComparisonMemoEligible(expression), expression.ToString());
    }

    /// <summary>
    /// The keys of the new nodes are strict: two rebuilt powers over the same parameters share a key; distinct parameters of one
    /// name, swapped operands, another exponent bit pattern, another method or another node type never do; building and comparing
    /// them runs no user code.
    /// </summary>
    [TestMethod]
    public void PowerKeys_AreStrict()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression y = Expression.Parameter(typeof(double), "y");
        ParameterExpression otherX = Expression.Parameter(typeof(double), "x");
        Expression Build(ParameterExpression b, Expression e) => Expression.Multiply(Expression.Power(b, e), Expression.Call(Sin, y));
        long before = ExpressionComparer.UserCodeInvocationCount;

        Assert.IsTrue(ExpressionSimplifier.ObservedComparisonMemoKeysEqual(Build(x, y), Build(x, y)));
        Assert.IsTrue(ExpressionSimplifier.ObservedComparisonMemoKeysEqual(Build(x, Expression.Constant(0.5)), Build(x, Expression.Constant(0.5))));
        Assert.IsFalse(ExpressionSimplifier.ObservedComparisonMemoKeysEqual(Build(x, y), Build(otherX, y)), "Parameters are keyed by identity, never by name.");
        Assert.IsFalse(ExpressionSimplifier.ObservedComparisonMemoKeysEqual(Expression.Power(x, y), Expression.Power(y, x)), "Keys are oriented.");
        Assert.IsFalse(ExpressionSimplifier.ObservedComparisonMemoKeysEqual(Build(x, Expression.Constant(0.0)), Build(x, Expression.Constant(-0.0))), "Exponents are keyed by bits.");
        Assert.IsFalse(ExpressionSimplifier.ObservedComparisonMemoKeysEqual(Expression.Power(x, y), Expression.Call(MathPow, x, y)), "A power node is not a call.");
        Assert.IsFalse(ExpressionSimplifier.ObservedComparisonMemoKeysEqual(Expression.Power(x, y), Expression.Multiply(x, y)));
        Assert.IsFalse(ExpressionSimplifier.ObservedComparisonMemoKeysEqual(Expression.Power(x, y), Expression.Power(x, y, CustomPow)), "A custom operator has no key.");
        Assert.AreEqual(before, ExpressionComparer.UserCodeInvocationCount);
    }

    /// <summary>
    /// The budget of the keys is unchanged: a power nested past the 1,024-node per-path budget has no key, one within it has.
    /// </summary>
    [TestMethod]
    public void PowerKeys_KeepTheNodeBudget()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        Expression Nest(int depth) => Enumerable.Range(0, depth).Aggregate((Expression)Expression.Call(Sin, x), (acc, _) => Expression.Power(acc, x));

        // Each level is two nodes (the power and its exponent): 511 levels and the call with its argument fit in 1,024.
        Assert.IsTrue(ExpressionSimplifier.IsObservedComparisonMemoEligible(Nest(511)));
        Assert.IsFalse(ExpressionSimplifier.IsObservedComparisonMemoEligible(Nest(512)));
    }

    /// <summary>
    /// L-20 (phase B8): with the multiplicative groups of #741 off (the historical levels), family C of L-16
    /// (<c>x1 * (… * ((x0 ** 2) * Sin(z)))</c>) is no longer exponential: its suffixes are reused by P15, as the suffixes of family A
    /// (<c>x0 * Sin(z)</c>) are; switching P15 off gives the exponential back. The results agree with and without the memo.
    /// </summary>
    [TestMethod]
    public void FamilyC_OnTheLevels_IsNoLongerExponential()
    {
        Expression Build(int n)
        {
            ParameterExpression[] xs = [.. Enumerable.Range(0, n).Select(i => Expression.Parameter(typeof(double), "x" + i))];
            Expression bottom = Expression.Multiply(Expression.Power(xs[0], Expression.Constant(2.0)), Expression.Call(Sin, Expression.Parameter(typeof(double), "z")));
            return xs.Skip(1).Reverse().Aggregate(bottom, (acc, v) => Expression.Multiply(v, acc));
        }

        Expression source = Build(10);
        int withMemo = WithoutCallGroups(() => CountComparerSimplifications(source));
        int withoutMemo = WithoutCallGroups(() => WithoutObservedMemo(() => CountComparerSimplifications(source)));
        string memoResult = WithoutCallGroups(() => new ExpressionSimplifier().Simplify(source).ToString());
        string plainResult = WithoutCallGroups(() => WithoutObservedMemo(() => new ExpressionSimplifier().Simplify(source).ToString()));

        Assert.AreEqual(plainResult, memoResult);
        Assert.IsTrue(withoutMemo >= 1000, $"without P15 the levels stay exponential ({withoutMemo})");
        Assert.IsTrue(withMemo <= 200, $"P15 reuses the power suffixes ({withMemo})");
    }

    /// <summary>
    /// A power operand whose comparer simplification ran no user code is stored in the observed tier and reused for a rebuilt
    /// identical operand; with the memo off nothing is stored and the result is the same.
    /// </summary>
    [TestMethod]
    public void ActivatedSession_ReusesPowerBearingResult()
    {
        ParameterExpression x = Expression.Parameter(typeof(double), "x");
        ParameterExpression y = Expression.Parameter(typeof(double), "y");
        Expression Build() => Expression.Multiply(Expression.Power(x, y), Expression.Multiply(Expression.Call(Sin, x), Expression.Power(x, Expression.Constant(0.5))));

        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            Expression first = ExpressionComparer.SimplifyForComparison(Build());
            int entries = ExpressionSimplifier.ObservedComparisonMemoEntryCount;
            Expression second = ExpressionComparer.SimplifyForComparison(Build());
            Assert.IsTrue(entries >= 1);
            Assert.AreSame(first, second);
        }

        string withMemo;
        using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
        {
            withMemo = ExpressionComparer.SimplifyForComparison(Build()).ToString();
        }

        string withoutMemo = WithoutObservedMemo(() =>
        {
            using (ExpressionSimplifier.BeginActivatedComparisonMemoSessionForTesting())
            {
                Expression result = ExpressionComparer.SimplifyForComparison(Build());
                Assert.AreEqual(0, ExpressionSimplifier.ObservedComparisonMemoEntryCount);
                return result.ToString();
            }
        });

        Assert.AreEqual(withMemo, withoutMemo);
    }

    /// <summary>Runs <paramref name="measure"/> with the multiplicative rule groups of mission FLATTEN-MULT-GROUPS switched off.</summary>
    /// <typeparam name="T">The type of the measure.</typeparam>
    /// <param name="measure">The measure.</param>
    /// <returns>Its value.</returns>
    private static T WithoutCallGroups<T>(Func<T> measure)
    {
        ExpressionSimplifier.MultiplicativeCallGroupsDisabled = true;
        try
        {
            return measure();
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeCallGroupsDisabled = false;
        }
    }

    /// <summary>Runs <paramref name="measure"/> with the observed memo (S5 P15) switched off.</summary>
    /// <typeparam name="T">The type of the measure.</typeparam>
    /// <param name="measure">The measure.</param>
    /// <returns>Its value.</returns>
    private static T WithoutObservedMemo<T>(Func<T> measure)
    {
        ExpressionSimplifier.ObservedComparisonMemoDisabled = true;
        try
        {
            return measure();
        }
        finally
        {
            ExpressionSimplifier.ObservedComparisonMemoDisabled = false;
        }
    }

    /// <summary>Counts the comparer simplifications of one public simplification, through the diagnostic capture.</summary>
    /// <param name="source">The expression to simplify.</param>
    /// <returns>The number of comparer-triggered simplifications.</returns>
    private static int CountComparerSimplifications(Expression source)
    {
        ExpressionComparer.BeginDiagnosticCapture();
        try
        {
            new ExpressionSimplifier().Simplify(source);
        }
        finally
        {
            ExpressionComparer.EndDiagnosticCapture();
        }

        ExpressionComparer.BeginDiagnosticCapture();
        new ExpressionSimplifier().Simplify(source);
        return ExpressionComparer.EndDiagnosticCapture().Count;
    }
}
