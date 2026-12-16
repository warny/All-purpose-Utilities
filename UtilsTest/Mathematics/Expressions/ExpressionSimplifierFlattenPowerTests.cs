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
/// Mission FLATTEN-POWER (<c>docs/expressions/SimplifierFlatten.md</c> §41): the three ordinary representations of a power
/// (<see cref="Expression.Power(Expression, Expression)"/>, <see cref="Math.Pow(double, double)"/>, <see cref="double.Pow(double, double)"/>)
/// are treated alike (L-21), and the raw fractional or symbolic powers are atomic factors of the multiplicative normal form (L-16b).
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierFlattenPowerTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression[] Parameters = [A, B, X, Y, Z];

    private static readonly MethodInfo SinMethod = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!;
    private static readonly MethodInfo MathPowMethod = typeof(Math).GetMethod(nameof(Math.Pow), [typeof(double), typeof(double)])!;
    private static readonly MethodInfo DoublePowMethod = typeof(double).GetMethod(nameof(double.Pow), [typeof(double), typeof(double)])!;
    private static readonly MethodInfo MathFPowMethod = typeof(MathF).GetMethod(nameof(MathF.Pow), [typeof(float), typeof(float)])!;
    private static readonly MethodInfo FloatPowMethod = typeof(float).GetMethod(nameof(float.Pow), [typeof(float), typeof(float)])!;

    /// <summary>The number of evaluations of <see cref="Observe"/>.</summary>
    [ThreadStatic]
    private static int s_observations;

    /// <summary>A user method that counts its evaluations: observable for the effect analysis.</summary>
    /// <param name="value">The argument.</param>
    /// <returns><paramref name="value"/> plus one.</returns>
    public static double Observe(double value)
    {
        s_observations++;
        return value + 1;
    }

    /// <summary>A user power: the same signature as <see cref="Math.Pow(double, double)"/>, never the intrinsic.</summary>
    /// <param name="left">The base.</param>
    /// <param name="right">The exponent.</param>
    /// <returns>The power.</returns>
    public static double Pow(double left, double right) => Math.Pow(left, right);

    private static Expression Mul(Expression left, Expression right) => Expression.Multiply(left, right);

    private static Expression Div(Expression left, Expression right) => Expression.Divide(left, right);

    private static Expression C(double value) => Expression.Constant(value);

    private static Expression Power(Expression left, Expression right) => Expression.Power(left, right);

    private static Expression MathPow(Expression left, Expression right) => Expression.Call(MathPowMethod, left, right);

    private static Expression DoublePow(Expression left, Expression right) => Expression.Call(DoublePowMethod, left, right);

    private static Expression Sin(Expression argument) => Expression.Call(SinMethod, argument);

    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    private static Expression S(Expression source) => new ExpressionSimplifier().Simplify(source);

    /// <summary>The three ordinary representations of <c>left ** right</c>.</summary>
    private static readonly Func<Expression, Expression, Expression>[] Representations = [Power, MathPow, DoublePow];

    /// <summary>
    /// Asserts that <paramref name="source"/> reaches its fixed point in one call and returns that fixed point's text.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <returns>The text of the first result.</returns>
    private static string OneCall(Expression source)
    {
        Expression first = S(source);
        Expression second = S(first);
        Assert.AreEqual(Text(first), Text(second), "not a fixed point after one call: " + Text(source));
        return Text(first);
    }

    // ---------------------------------------------------------------- L-21: classification and preparation of the Pow calls

    /// <summary>
    /// C1/C2: <c>Pow</c> was already a total floating function. The intrinsic power methods of <see cref="double"/> are inert, as the
    /// ordinary power node is; the <see cref="float"/> ones are inert too (a classification, not a conversion: no <c>float</c> power
    /// node is built); a user method of the same name and signature is observable.
    /// </summary>
    [TestMethod]
    public void PowMethods_AreClassifiedByProvenanceNotByName()
    {
        ParameterExpression f = Expression.Parameter(typeof(float), "f");
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Power(X, C(2)))));
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(MathPow(X, C(2)))));
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(DoublePow(X, Y))));
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Expression.Call(MathFPowMethod, f, f))));
        Assert.IsTrue(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Expression.Call(FloatPowMethod, f, f))));

        MethodInfo user = typeof(ExpressionSimplifierFlattenPowerTests).GetMethod(nameof(Pow))!;
        Assert.IsFalse(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Expression.Call(user, X, C(2)))));
        Assert.IsFalse(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(Expression.Power(X, C(2), user))));

        // The float calls stay calls: the conversion rules are declared for double only.
        Expression floatCall = Expression.Call(MathFPowMethod, f, Expression.Constant(2f));
        Assert.AreEqual(ExpressionType.Call, new ExpressionSimplifier().Simplify(floatCall).NodeType);
    }

    /// <summary>
    /// C3: the inertness of the call never hides the effects of its arguments: an observable argument makes the call observable,
    /// and the simplification keeps its evaluations (count and order) in a product.
    /// </summary>
    [TestMethod]
    public void PowArguments_KeepTheirEffects()
    {
        MethodInfo observe = typeof(ExpressionSimplifierFlattenPowerTests).GetMethod(nameof(Observe))!;
        foreach (Func<Expression, Expression, Expression> pow in Representations)
        {
            Expression[] sources =
            [
                Mul(pow(Expression.Call(observe, X), C(2)), Y),
                Mul(pow(X, Expression.Call(observe, Y)), Mul(X, Y)),
                Mul(pow(Expression.Call(observe, X), Expression.Call(observe, Y)), pow(Expression.Call(observe, X), C(0.5))),
            ];
            foreach (Expression source in sources)
            {
                Assert.IsFalse(ExpressionEffectAnalysis.IsInert(ExpressionEffectAnalysis.Analyze(source)), Text(source));
                Expression result = S(source);
                var parameters = new[] { X, Y };
                Func<double, double, double> expected = Expression.Lambda<Func<double, double, double>>(source, parameters).Compile();
                Func<double, double, double> actual = Expression.Lambda<Func<double, double, double>>(result, parameters).Compile();
                s_observations = 0;
                double e = expected(0.7, 1.3);
                int expectedCount = s_observations;
                s_observations = 0;
                double a = actual(0.7, 1.3);
                Assert.AreEqual(expectedCount, s_observations, "evaluations of " + Text(source) + " -> " + Text(result));
                Assert.AreEqual(e, a, 1e-12 * Math.Max(1, Math.Abs(e)), Text(source) + " -> " + Text(result));
            }
        }
    }

    /// <summary>
    /// C5 (L-21): the conversion of a <c>Pow</c> call runs the power rules on the arguments the call prepared, without preparing them a
    /// second time: the prepared arguments are transformed exactly as often as the operands of the power node (the former conversion,
    /// <c>TransformCore(Expression.Power(left, right))</c>, transformed each of them once more).
    /// </summary>
    [TestMethod]
    public void PowCalls_PrepareTheirArgumentsOnce()
    {
        int? reference = null;
        foreach (Func<Expression, Expression, Expression> pow in Representations)
        {
            Expression source = pow(Sin(Expression.Add(X, C(0))), Expression.Add(Y, C(0)));
            var collector = new ExpressionTraceCollector();
            Expression result;
            using (ExpressionTransformTracing.Begin(collector))
            {
                result = S(source);
            }

            Assert.AreEqual("Double.Sin(x) ** y", Text(result));
            ExpressionTransformEvent[] events = collector.GetEvents();
            int preparedArguments = events.Count(e => e.Kind == ExpressionTransformEventKind.TransformEnter && e.Input is not null
                && (Text(e.Input) == "Double.Sin(x)" || Text(e.Input) == "y"));
            reference ??= preparedArguments;
            Assert.AreEqual(reference, preparedArguments, "a prepared argument was transformed again: " + Text(source));
        }
    }

    /// <summary>
    /// J1 (L-21): the three representations give the same result, in isolation and in products and quotients, each in one call; an
    /// integer exponent is distributed in the normal form whatever the representation.
    /// </summary>
    [TestMethod]
    public void PowRepresentations_AreTreatedAlike()
    {
        Func<Func<Expression, Expression, Expression>, Expression>[] templates =
        [
            pow => pow(A, C(2)),
            pow => Mul(pow(A, C(2)), B),
            pow => Div(pow(A, C(2)), B),
            pow => Div(B, pow(A, C(2))),
            pow => Mul(pow(A, C(2)), A),
            pow => Mul(Mul(pow(A, C(2)), Sin(Z)), A),
            pow => Mul(pow(A, C(2)), C(3)),
            pow => Mul(A, Mul(B, Mul(pow(X, C(2)), Sin(Z)))),
            pow => pow(Mul(A, B), C(2)),
            pow => Mul(pow(A, C(2)), pow(A, C(3))),
        ];
        foreach (Func<Func<Expression, Expression, Expression>, Expression> template in templates)
        {
            string reference = OneCall(template(Power));
            Assert.AreEqual(reference, OneCall(template(MathPow)), "Math.Pow: " + reference);
            Assert.AreEqual(reference, OneCall(template(DoublePow)), "double.Pow: " + reference);
        }
    }
}
