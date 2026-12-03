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
/// Mission OCE, experimental branch only: the contract of the algebraic comparison policy (variants <c>D1*</c>, <c>D2*</c>, <c>D3*</c>
/// of <see cref="OceAuditVariant"/>), used to measure which mutations the contract tests detect. Every test is inconclusive outside
/// an algebraic variant.
/// </summary>
[TestClass]
public class OceVariantContractTests
{
    /// <summary>The parameter of the shapes.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>The allow-listed carrier method.</summary>
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary>Skips the test outside an algebraic variant.</summary>
    private static void RequireAlgebraic()
    {
        if (!OceAuditVariant.Algebraic) Assert.Inconclusive("Not an algebraic variant: " + OceAuditVariant.Name);
    }

    /// <summary>A measurement equal by its identifier only.</summary>
    public sealed class Measurement(int id, double value)
    {
        /// <summary>The identifier.</summary>
        public readonly int Id = id;

        /// <summary>The value the equality ignores.</summary>
        public readonly double Value = value;

        /// <summary>The number of calls of its equality and hash.</summary>
        public static int Calls;

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            Calls++;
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
    private static Expression Term(double c, object value)
        => Expression.Multiply(Expression.Constant(c), Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), Expression.Constant(1.0))));

    /// <summary>A subtracted chain of carrier terms over <paramref name="values"/>.</summary>
    private static Expression Chain(IReadOnlyList<object> values)
    {
        Expression result = Term(100, values[0]);
        for (int i = 1; i < values.Count; i++) result = Expression.Subtract(result, Term(i + 2, values[i]));
        return result;
    }

    /// <summary>Evaluates with <c>x = 3</c>.</summary>
    private static double Evaluate(Expression e) => Expression.Lambda<Func<double, double>>(e, X).Compile()(3.0);

    /// <summary>A simplification makes no user call: the opaque constants are compared by reference.</summary>
    [TestMethod]
    public void Simplification_CallsNoUserEquality()
    {
        RequireAlgebraic();
        Measurement.Calls = 0;
        object[] values = [.. Enumerable.Range(0, 7).Select(i => (object)new Measurement(i, i))];
        _ = new ExpressionSimplifier().Simplify(Chain(values));
        _ = new ExpressionSimplifier().Simplify(Expression.Add(Expression.Negate(Term(3, values[1])), Chain(values)));
        Assert.AreEqual(0, Measurement.Calls);
    }

    /// <summary>A business equality is never a proof of substitutability: field reads of two equal objects keep their values.</summary>
    [TestMethod]
    public void BusinessEquality_IsNotAProofOfSubstitutability()
    {
        RequireAlgebraic();
        Expression a = Expression.Field(Expression.Constant(new Measurement(1, 1.0)), nameof(Measurement.Value));
        Expression b = Expression.Field(Expression.Constant(new Measurement(1, 2.0)), nameof(Measurement.Value));
        Expression[] shapes =
        [
            Expression.Subtract(a, b),
            Expression.Add(a, b),
            Expression.Multiply(a, b),
            Expression.Add(Expression.Multiply(X, a), Expression.Multiply(X, b)),
            Expression.Subtract(Expression.Multiply(a, X), Expression.Multiply(b, X)),
            Expression.Subtract(Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin))!, a), Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin))!, b)),
        ];
        foreach (Expression shape in shapes)
        {
            Assert.AreEqual(Evaluate(shape), Evaluate(new ExpressionSimplifier().Simplify(shape)), 1e-12, shape.ToString());
        }

        // The same object is still one value: its reads merge.
        Assert.AreEqual("0", new ExpressionSimplifier().Simplify(Expression.Subtract(a, a)).ToString());
    }

    /// <summary>Two free parameters of the same name and type stay distinct.</summary>
    [TestMethod]
    public void HomonymousFreeParameters_StayDistinct()
    {
        RequireAlgebraic();
        ParameterExpression first = Expression.Parameter(typeof(double), "p");
        ParameterExpression second = Expression.Parameter(typeof(double), "p");
        Expression simplified = new ExpressionSimplifier().Simplify(Expression.Subtract(first, second));
        Assert.AreNotEqual("0", simplified.ToString());
        Assert.AreEqual("0", new ExpressionSimplifier().Simplify(Expression.Subtract(first, first)).ToString());
    }

    /// <summary>A derived simplifier whose finalization calls the public comparer, recording its answers.</summary>
    private sealed class ReentrantSimplifier : ExpressionSimplifier
    {
        /// <summary>The pair the hook compares.</summary>
        public (Expression Left, Expression Right) Pair;

        /// <summary>The answers of the public comparer.</summary>
        public List<bool> Answers { get; } = [];

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            if (Answers.Count < 3) Answers.Add(ExpressionComparer.Default.Equals(Pair.Left, Pair.Right));
            return base.FinalizeExpression(e, parameters);
        }
    }

    /// <summary>
    /// A public comparison started inside a simplification (here by a derived simplifier's hook) applies the policy of the public
    /// comparer, never the algebraic policy of the operation it is nested in: under D1 it keeps the historical answer.
    /// </summary>
    [TestMethod]
    public void ReentrantPublicComparison_DoesNotInheritTheAlgebraicPolicy()
    {
        RequireAlgebraic();
        Expression a = Expression.Field(Expression.Constant(new Measurement(1, 1.0)), nameof(Measurement.Value));
        Expression b = Expression.Field(Expression.Constant(new Measurement(1, 2.0)), nameof(Measurement.Value));
        Expression difference = Expression.Subtract(a, b);
        bool outside = ExpressionComparer.Default.Equals(difference, Expression.Constant(0.0));
        var simplifier = new ReentrantSimplifier { Pair = (difference, Expression.Constant(0.0)) };
        _ = simplifier.Simplify(Expression.Add(X, Expression.Constant(1.0)));
        Assert.IsTrue(simplifier.Answers.Count > 0);
        Assert.IsTrue(simplifier.Answers.All(answer => answer == outside), string.Join(",", simplifier.Answers) + " outside " + outside);
        Assert.AreEqual(OceAuditVariant.AlgebraicInComparer ? false : true, outside);
    }

    /// <summary>
    /// The guard of the dual convention still suspends it for the user code that remains: an extension node, a convertible value.
    /// </summary>
    [TestMethod]
    public void Guard_StillCoversTheRemainingUserCode()
    {
        RequireAlgebraic();
        if (!OceAuditVariant.NarrowGuard) Assert.Inconclusive("Guard not narrowed.");
        ParameterExpression y = Expression.Parameter(typeof(double), "y");
        Expression plain = Expression.Subtract(Expression.Multiply(Expression.Constant(2.0), X), Expression.Multiply(Expression.Constant(3.0), y));
        string dual = new ExpressionSimplifier().Simplify(plain).ToString();
        Assert.IsTrue(dual.Contains("-3 * y", StringComparison.Ordinal), dual);
        Expression withExtension = Expression.Add(plain, new Opaque());
        string guarded = new ExpressionSimplifier().Simplify(withExtension).ToString();
        Assert.IsTrue(guarded.Contains("0 - (3 * y)", StringComparison.Ordinal), guarded);
        Expression withConvertible = Expression.Add(plain, Term(5, new Version(1, 0)));
        string opaqueOnly = new ExpressionSimplifier().Simplify(withConvertible).ToString();
        Assert.IsTrue(opaqueOnly.Contains("-3 * y", StringComparison.Ordinal), "an opaque value without conversion takes the convention: " + opaqueOnly);
        Expression withNumeric = Expression.Add(plain, Term(5, new System.Numerics.BigInteger(4)));
        string numeric = new ExpressionSimplifier().Simplify(withNumeric).ToString();
        Assert.IsTrue(numeric.Contains("0 - (3 * y)", StringComparison.Ordinal), "a numeric-like value keeps the guard: " + numeric);
    }

    /// <summary>The public equality and hash of one comparer agree on trees holding opaque values (equal trees hash equally).</summary>
    [TestMethod]
    public void PublicEqualityAndHash_AreConsistent()
    {
        RequireAlgebraic();
        var pairs = new List<(Expression, Expression)>();
        for (int n = 2; n <= 5; n++)
        {
            object[] left = [.. Enumerable.Range(0, n).Select(i => (object)new Measurement(i, i))];
            object[] right = [.. Enumerable.Range(0, n).Select(i => (object)new Measurement(i, i + 10))];
            pairs.Add((Chain(left), Chain(right)));
            pairs.Add((Chain(left), Chain(left)));
        }

        foreach ((Expression x, Expression y) in pairs)
        {
            if (ExpressionComparer.Default.Equals(x, y))
            {
                Assert.AreEqual(ExpressionComparer.Default.GetHashCode(x), ExpressionComparer.Default.GetHashCode(y), x + " / " + y);
            }
        }
    }
}
