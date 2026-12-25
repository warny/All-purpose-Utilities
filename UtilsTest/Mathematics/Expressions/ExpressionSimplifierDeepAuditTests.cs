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
/// S5 deep audit (2026-11-04, roadmap <c>Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md</c>): characterization of the anomalies
/// the audit confirmed on <c>master</c> <c>af2dc928</c>. Every test pins the behavior observed on that reference, so it passes
/// today and documents the defect; the correcting stage (P18 and following) must change the assertion of its anomaly in the same
/// commit as the fix, exactly as <c>AUD03_RuleLoop_IsAControlledRefusal</c> became <c>AUD03_RuleLoop_Terminates</c>. The positive
/// controls and invariant checks must keep passing. The heavy campaigns live in <c>tests/ExpressionSimplifierAudit</c>.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierDeepAuditTests
{
    /// <summary>The parameter <c>x</c>.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>The parameter <c>y</c>.</summary>
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>The parameter <c>z</c>.</summary>
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");

    /// <summary>The <see cref="double"/> methods used by the tests.</summary>
    private static readonly MethodInfo Sin = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!, Cos = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;

    /// <summary>Builds a <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression C(double value) => Expression.Constant(value);

    /// <summary>Simplifies with a new simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The simplified expression.</returns>
    private static Expression Simplify(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Formats an expression with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>Returns the innermost exception thrown by <paramref name="action"/>, or <see langword="null"/>.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The innermost exception, or <see langword="null"/>.</returns>
    private static Exception? Innermost(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception exception)
        {
            while (exception is TargetInvocationException { InnerException: { } inner }) exception = inner;
            return exception;
        }
    }

    /// <summary>Counts the transformation visits (treatments entered) of one simplification.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The number of visits.</returns>
    private static long Visits(Expression expression)
    {
        var counter = new VisitCounter();
        using (ExpressionTransformTracing.Begin(counter))
        {
            new ExpressionSimplifier(ExpressionResourceLimits.Unlimited).Simplify(expression);
        }

        return counter.Visits;
    }

    /// <summary>Builds <c>acc = wrap(acc, x_i)</c> from <c>x0</c> over <paramref name="n"/> fresh parameters.</summary>
    /// <param name="n">The number of parameters.</param>
    /// <param name="wrap">The wrapping shape.</param>
    /// <returns>The nested tree.</returns>
    private static Expression Nest(int n, Func<Expression, Expression, Expression> wrap)
    {
        ParameterExpression[] xs = Enumerable.Range(0, n).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        Expression acc = xs[0];
        for (int i = 1; i < n; i++) acc = wrap(acc, xs[i]);
        return acc;
    }

    /// <summary>
    /// S5A-01: <c>AdditionOfCos2andSin2Number</c> dereferenced the exponents of any two <see cref="double"/> powers as constants, so
    /// the sum of two powers with a symbolic exponent threw <see cref="NullReferenceException"/>, from <c>Simplify</c> and from
    /// the comparer, which simplifies first. Fixed (mission "trigonometric rule and division chains"): the exponents are
    /// pattern-matched and the rule declines. The identity itself still works (positive control).
    /// </summary>
    /// <param name="shape">The shape.</param>
    [TestMethod]
    [DataRow("x^y + z^2")]
    [DataRow("x^2 + z^y")]
    [DataRow("sin(x)^y + cos(x)^2")]
    [DataRow("x^y + x^z")]
    public void S5A01_SumOfPowersWithSymbolicExponent_Declines(string shape)
    {
        Expression source = shape switch
        {
            "x^y + z^2" => Expression.Add(Expression.Power(X, Y), Expression.Power(Z, C(2))),
            "x^2 + z^y" => Expression.Add(Expression.Power(X, C(2)), Expression.Power(Z, Y)),
            "sin(x)^y + cos(x)^2" => Expression.Add(Expression.Power(Expression.Call(Sin, X), Y), Expression.Power(Expression.Call(Cos, X), C(2))),
            _ => Expression.Add(Expression.Power(X, Y), Expression.Power(X, Z)),
        };

        Assert.IsNull(Innermost(() => Simplify(source)));
        Assert.IsNull(Innermost(() => ExpressionComparer.Default.GetHashCode(source)));
        Assert.AreEqual(ExpressionType.Add, Simplify(source).NodeType, Text(Simplify(source)));
        Assert.AreEqual("1", Text(Simplify(Expression.Add(Expression.Power(Expression.Call(Sin, X), C(2)), Expression.Power(Expression.Call(Cos, X), C(2))))));
    }

    /// <summary>
    /// S5A-02: the <c>*ConversionMath</c> rules rebuilt a <see cref="double"/> call by looking the method up with an all-double
    /// signature of the same arity, so the <see cref="double.Round(double, int)"/>, <see cref="double.Round(double, MidpointRounding)"/>
    /// and <see cref="double.Round(double, int, MidpointRounding)"/> overloads threw <see cref="InvalidOperationException"/> on a
    /// valid tree. Fixed (mission "S5 residual correctness"): a source call is rebuilt only with the very method it holds, so these
    /// overloads are kept as prepared, their arguments simplified and none converted. The one-argument overload and
    /// <see cref="Math.Round(double, int)"/> (not matched) are unchanged; the detailed controls are in
    /// <c>ExpressionSimplifierRoundOverloadTests</c>.
    /// </summary>
    [TestMethod]
    public void S5A02_DoubleRoundWithANonDoubleArgument_IsKept()
    {
        MethodInfo digitsMethod = typeof(double).GetMethod(nameof(double.Round), [typeof(double), typeof(int)])!;
        MethodInfo modeMethod = typeof(double).GetMethod(nameof(double.Round), [typeof(double), typeof(MidpointRounding)])!;
        MethodInfo bothMethod = typeof(double).GetMethod(nameof(double.Round), [typeof(double), typeof(int), typeof(MidpointRounding)])!;
        (Expression Source, MethodInfo Method, string Text)[] cases =
        [
            (Expression.Call(digitsMethod, X, Expression.Constant(2)), digitsMethod, "Double.Round(x, 2)"),
            (Expression.Call(modeMethod, X, Expression.Constant(MidpointRounding.AwayFromZero)), modeMethod, "Double.Round(x, MidpointRounding.AwayFromZero)"),
            (Expression.Call(bothMethod, X, Expression.Constant(2), Expression.Constant(MidpointRounding.ToEven)), bothMethod, "Double.Round(x, 2, MidpointRounding.ToEven)"),
        ];

        foreach ((Expression source, MethodInfo method, string text) in cases)
        {
            Assert.IsNull(Innermost(() => Simplify(source)), Text(source));
            var simplified = (MethodCallExpression)Simplify(source);
            Assert.AreSame(method, simplified.Method, text);
            Assert.AreEqual(text, Text(simplified));
            Assert.IsNull(Innermost(() => ExpressionComparer.Default.GetHashCode(source)), text);
            Assert.IsTrue(ExpressionComparer.Default.Equals(source, simplified), text);
        }

        Assert.AreEqual("Double.Round(x)", Text(Simplify(Expression.Call(typeof(double).GetMethod(nameof(double.Round), [typeof(double)])!, X))));
        Assert.AreEqual("Math.Round(x, 2)", Text(Simplify(Expression.Call(typeof(Math).GetMethod(nameof(Math.Round), [typeof(double), typeof(int)])!, X, Expression.Constant(2)))));
    }

    /// <summary>
    /// S5A-03, fixed by P18b: <c>IsOrdinaryFieldDivision</c> accepted <see cref="decimal"/> (<c>Types.FloatingPointNumber</c> lists it),
    /// so <c>DivisionOfDivision</c> reassociated decimal divisions by a non-zero constant. A decimal quotient can underflow to zero
    /// or overflow, so the rewrite removed a <see cref="DivideByZeroException"/> the source raises (<c>1 / (b / 3) -&gt; 3 / b</c>),
    /// added one it does not raise (<c>(a / 0.5) / b -&gt; a / (0.5 * b)</c>) or added an <see cref="OverflowException"/>
    /// (<c>a / (b / 3) -&gt; (3 * a) / b</c>); ETC R1b (C-06) promises that such exceptions are kept. Field reassociation is now
    /// limited to <see cref="double"/> and <see cref="float"/>: the decimal sources are kept and raise the source's outcomes, and the
    /// floating-point rewrites are unchanged (control).
    /// </summary>
    [TestMethod]
    public void S5A03_DecimalNestedDivision_KeepsTheExceptions()
    {
        ParameterExpression a = Expression.Parameter(typeof(decimal), "a"), b = Expression.Parameter(typeof(decimal), "b");
        decimal tiny = 0.0000000000000000000000000001m;

        // 1 / (b / 3): with b = 1e-28 the source divides by b / 3 == 0.
        Expression removed = Expression.Divide(Expression.Constant(1m), Expression.Divide(b, Expression.Constant(3m)));
        AssertDecimalOutcomes(removed, a, b, "1 / (b / 3)", (0m, tiny), "DivideByZeroException", "DivideByZeroException");

        // (a / 0.5) / b: the source's value is kept (the old rewrite underflowed its divisor to zero).
        Expression addedDivide = Expression.Divide(Expression.Divide(a, Expression.Constant(0.5m)), b);
        AssertDecimalOutcomes(addedDivide, a, b, "(a / 0.5) / b", (1m, tiny), "20000000000000000000000000000", "20000000000000000000000000000");

        // a / (b / 3): the source's value is kept (the old rewrite overflowed its numerator).
        Expression addedOverflow = Expression.Divide(a, Expression.Divide(b, Expression.Constant(3m)));
        AssertDecimalOutcomes(addedOverflow, a, b, "a / (b / 3)", (30000000000000000000000000000m, 3m), "30000000000000000000000000000", "30000000000000000000000000000");

        // The zero identity declines decimal for the same exception (control).
        Assert.AreEqual("0m / b", Text(Simplify(Expression.Divide(Expression.Constant(0m), b))));

        // Binary floating-point field reassociation is unchanged (control).
        Assert.AreEqual("3 / y", Text(Simplify(Expression.Divide(C(1), Expression.Divide(Y, C(3))))));
        Assert.AreEqual("3 * (x / y)", Text(Simplify(Expression.Divide(X, Expression.Divide(Y, C(3))))));
        ParameterExpression f = Expression.Parameter(typeof(float), "f"), g = Expression.Parameter(typeof(float), "g");
        Assert.AreEqual("3f / g", Text(Simplify(Expression.Divide(Expression.Constant(1f), Expression.Divide(g, Expression.Constant(3f))))));
        Assert.AreNotEqual("f / (g / 3f)", Text(Simplify(Expression.Divide(f, Expression.Divide(g, Expression.Constant(3f))))));
    }

    /// <summary>
    /// S5A-13, fixed by P18b: <c>ExpressionEffectAnalysis.IsSafeDivisor</c> treated a decimal division by any non-zero constant as
    /// unable to throw, but a divisor of magnitude below 1 can overflow (<c>decimal.MaxValue / 0.5m</c>), so
    /// <c>(a / 0.5m) - (a / 0.5m)</c> became <c>0</c>, removing the <see cref="OverflowException"/> of the source. Such a division is
    /// now a throwing evaluation for the rule gate: the difference is kept and still overflows. (The behavior analysis classifies
    /// the <c>decimal.op_Division</c> method the node carries, which is partial whatever the divisor, so it was never affected.) A divisor of magnitude 1 or more cannot overflow, so <c>a / 2m</c> and <c>a / -1m</c> stay inert and
    /// their difference still cancels (control).
    /// </summary>
    [TestMethod]
    public void S5A13_DecimalDivisionByASmallConstant_IsNotInert()
    {
        ParameterExpression a = Expression.Parameter(typeof(decimal), "a"), b = Expression.Parameter(typeof(decimal), "b");
        Expression body = Expression.Subtract(Expression.Divide(a, Expression.Constant(0.5m)), Expression.Divide(a, Expression.Constant(0.5m)));
        AssertDecimalOutcomes(body, a, b, "(a / 0.5) - (a / 0.5)", (decimal.MaxValue, 0m), "OverflowException", "OverflowException");

        Expression negative = Expression.Subtract(Expression.Divide(a, Expression.Constant(-0.5m)), Expression.Divide(a, Expression.Constant(-0.5m)));
        AssertDecimalOutcomes(negative, a, b, "(a / -0.5) - (a / -0.5)", (decimal.MaxValue, 0m), "OverflowException", "OverflowException");

        foreach (decimal divisor in new[] { 2m, -1m, 1m, -7.5m })
        {
            Expression control = Expression.Subtract(Expression.Divide(a, Expression.Constant(divisor)), Expression.Divide(a, Expression.Constant(divisor)));
            AssertDecimalOutcomes(control, a, b, "0", (decimal.MaxValue, 0m), "0", "0");
        }

        // The predicate and the rule gate's classification of the division operator.
        foreach ((decimal divisor, bool safe) in new[] { (0m, false), (0.5m, false), (-0.5m, false), (0.9999999999999999999999999999m, false), (1m, true), (-1m, true), (2m, true), (decimal.MinValue, true) })
        {
            string label = divisor.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(safe, ExpressionEffectAnalysis.IsSafeDivisor(divisor), label);
            ExpressionEffects effects = ExpressionEffectAnalysis.Analyze(Expression.Divide(a, Expression.Constant(divisor)));
            Assert.AreEqual(safe ? ExpressionEffects.ReadsMutableState : ExpressionEffects.ReadsMutableState | ExpressionEffects.MayThrow, effects, label);

            // The behavior analysis classifies the decimal operator method itself (partial whatever the divisor): unaffected.
            Assert.IsTrue(ExpressionBehaviorAnalysis.Analyze(Expression.Divide(a, Expression.Constant(divisor))).MayThrow, label);
        }
    }

    /// <summary>Checks the simplified form of a decimal body and the outcomes of the source and the simplified form at one point.</summary>
    /// <param name="body">The source body over <paramref name="a"/> and <paramref name="b"/>.</param>
    /// <param name="a">The first parameter.</param>
    /// <param name="b">The second parameter.</param>
    /// <param name="expectedForm">The expected simplified body.</param>
    /// <param name="point">The evaluation point.</param>
    /// <param name="expectedSource">The source outcome (value or exception type name).</param>
    /// <param name="expectedSimplified">The simplified outcome.</param>
    private static void AssertDecimalOutcomes(Expression body, ParameterExpression a, ParameterExpression b, string expectedForm, (decimal A, decimal B) point, string expectedSource, string expectedSimplified)
    {
        var source = Expression.Lambda<Func<decimal, decimal, decimal>>(body, a, b);
        var simplified = (Expression<Func<decimal, decimal, decimal>>)Simplify(source);
        Assert.AreEqual(expectedForm, Text(simplified.Body).Replace("m", ""));
        Assert.AreEqual(expectedSource, Outcome(source.Compile(), point));
        Assert.AreEqual(expectedSimplified, Outcome(simplified.Compile(), point));
    }

    /// <summary>Evaluates a decimal function and returns its value or its exception type name.</summary>
    /// <param name="function">The function.</param>
    /// <param name="point">The arguments.</param>
    /// <returns>The outcome.</returns>
    private static string Outcome(Func<decimal, decimal, decimal> function, (decimal A, decimal B) point)
    {
        try
        {
            return function(point.A, point.B).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception)
        {
            return exception.GetType().Name;
        }
    }

    /// <summary>
    /// S5A-04, fixed (mission "deferred arithmetic exceptions"): constant folding and the zero-divisor check threw while simplifying,
    /// even when the node sat in a conditional branch that the source never evaluates for some inputs, and the comparer, which
    /// simplifies first, threw too. A fold that would throw now declines: simplification completes, the throwing operation stays in
    /// the tree, and it raises its exception when, and only if, the branch is evaluated.
    /// </summary>
    [TestMethod]
    public void S5A04_ExceptionOfAnUnevaluatedBranch_IsDeferredToEvaluation()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        ParameterExpression m = Expression.Parameter(typeof(decimal), "m");
        (Expression Body, ParameterExpression Parameter, object Negative, object Positive, Type Exception)[] cases =
        [
            (Expression.Condition(Expression.GreaterThan(i, Expression.Constant(0)), Expression.Divide(Expression.Constant(1), Expression.Constant(0)), Expression.Constant(2)), i, -1, 1, typeof(DivideByZeroException)),
            (Expression.Condition(Expression.GreaterThan(i, Expression.Constant(0)), Expression.Divide(i, Expression.Constant(0)), Expression.Constant(2)), i, -1, 1, typeof(DivideByZeroException)),
            (Expression.Condition(Expression.GreaterThan(i, Expression.Constant(0)), Expression.Divide(Expression.Constant(int.MinValue), Expression.Constant(-1)), Expression.Constant(2)), i, -1, 1, typeof(OverflowException)),
            (Expression.Condition(Expression.GreaterThan(m, Expression.Constant(0m)), Expression.Multiply(Expression.Constant(decimal.MaxValue), Expression.Constant(2m)), Expression.Constant(0m)), m, -1m, 1m, typeof(OverflowException)),
        ];

        foreach ((Expression body, ParameterExpression parameter, object negative, object positive, Type exception) in cases)
        {
            LambdaExpression lambda = Expression.Lambda(body, parameter);
            LambdaExpression? simplified = null;
            Assert.IsNull(Innermost(() => simplified = (LambdaExpression)Simplify(lambda)), Text(body));
            Delegate source = lambda.Compile(), result = simplified!.Compile();
            Assert.AreEqual(Outcome(source, [negative]), Outcome(result, [negative]), Text(body));
            Assert.AreEqual("exception " + exception.Name, Outcome(source, [positive]), Text(body));
            Assert.AreEqual("exception " + exception.Name, Outcome(result, [positive]), Text(simplified));
            Assert.IsNull(Innermost(() => ExpressionComparer.Default.Equals(lambda, Expression.Lambda(body, parameter))), Text(body));
            Assert.IsTrue(ExpressionComparer.Default.Equals(lambda, Expression.Lambda(body, parameter)), Text(body));
        }
    }

    /// <summary>
    /// S5A-04, fixed (mission "deferred arithmetic exceptions"): the map of the contexts in which a child is not guaranteed to run,
    /// established by the re-audit of PR #707, for the three throwing folds (an integral zero divisor in <c>DivideWithZeroOrOne</c>,
    /// <c>int.MinValue / -1</c> and a decimal overflow in <c>FoldConstants</c>), under every policy. Every context raised the
    /// exception while simplifying; now simplification completes under each policy, and the simplified tree gives exactly the
    /// source's outcome on an input that skips the node and on an input that evaluates it: the same value, the same exception type,
    /// the same handler or filter decision. The constants outside any lazy context are the control: the node always runs, and its
    /// exception is raised by the evaluation of the simplified tree, never by the simplification.
    /// </summary>
    [TestMethod]
    public void S5A04_EveryLazyContext_DefersTheFoldExceptionToEvaluation()
    {
        ParameterExpression i = Expression.Parameter(typeof(int), "i");
        ParameterExpression n = Expression.Parameter(typeof(int?), "n");
        ParameterExpression b = Expression.Parameter(typeof(bool), "b");
        Expression raise = Expression.Throw(Expression.Constant(new InvalidOperationException("raised")), typeof(int));
        (Func<Expression> Node, Type Exception)[] throwing =
        [
            (() => Expression.Divide(i, Expression.Constant(0)), typeof(DivideByZeroException)),
            (() => Expression.Divide(Expression.Constant(int.MinValue), Expression.Constant(-1)), typeof(OverflowException)),
            (() => Expression.Convert(Expression.Multiply(Expression.Constant(decimal.MaxValue), Expression.Constant(2m)), typeof(int)), typeof(OverflowException)),
        ];

        foreach ((Func<Expression> node, Type exception) in throwing)
        {
            string thrown = "exception " + exception.Name;

            // The input that skips the node, then the input that evaluates it, with the source's outcome on the latter.
            (string Name, LambdaExpression Lambda, object?[] Safe, object?[] Failing, string Expected)[] contexts =
            [
                ("conditional", Expression.Lambda(Expression.Condition(b, node(), Expression.Constant(2)), b, i), [false, 1], [true, 1], thrown),
                ("and-also", Expression.Lambda(Expression.AndAlso(b, Expression.Equal(node(), Expression.Constant(0))), b, i), [false, 1], [true, 1], thrown),
                ("or-else", Expression.Lambda(Expression.OrElse(b, Expression.Equal(node(), Expression.Constant(0))), b, i), [true, 1], [false, 1], thrown),
                ("coalesce", Expression.Lambda(Expression.Coalesce(n, node()), n, i), [5, 1], [null, 1], thrown),
                ("switch case", Expression.Lambda(Expression.Switch(i, Expression.Constant(2), Expression.SwitchCase(node(), Expression.Constant(7))), i), [1], [7], thrown),
                ("switch default", Expression.Lambda(Expression.Switch(i, node(), Expression.SwitchCase(Expression.Constant(2), Expression.Constant(1))), i), [1], [5], thrown),
                // The preserved operation still throws, and the original handler still catches it.
                ("try body, caught", Expression.Lambda(Expression.TryCatch(Expression.Condition(b, node(), Expression.Constant(4)), Expression.Catch(typeof(ArithmeticException), Expression.Constant(2))), b, i), [false, 1], [true, 1], "value 2"),
                // The handler runs only when the body throws; the exception it raises then replaces the body's one.
                ("catch handler", Expression.Lambda(Expression.TryCatch(Expression.Condition(b, raise, Expression.Constant(2)), Expression.Catch(typeof(Exception), node())), b, i), [false, 1], [true, 1], thrown),
                // CLR semantics: an exception thrown by a filter is swallowed and the filter counts as false, so the handler is
                // skipped and the body's exception propagates.
                ("filter", Expression.Lambda(Expression.TryCatch(Expression.Condition(b, raise, Expression.Constant(2)), Expression.Catch(Expression.Parameter(typeof(Exception), "ex"), Expression.Constant(3), Expression.Equal(node(), Expression.Constant(0)))), b, i), [false, 1], [true, 1], "exception InvalidOperationException"),
                // Creating the inner delegate raises nothing; invoking it raises the exception.
                ("uninvoked lambda", Expression.Lambda(Expression.Lambda<Func<int>>(node()), i), [1], [1], "delegate, then " + thrown),
            ];

            foreach ((string name, LambdaExpression lambda, object?[] safe, object?[] failing, string expected) in contexts)
            {
                string label = name + ": " + Text(lambda);
                Delegate source = lambda.Compile();
                Assert.IsFalse(Outcome(source, safe).StartsWith("exception", StringComparison.Ordinal), label + " (the source skips the node)");
                Assert.AreEqual(expected, Outcome(source, failing, invokeResult: name == "uninvoked lambda"), label + " (the source evaluates the node)");
                foreach (ExpressionSimplifierOptions options in AllPolicies)
                {
                    LambdaExpression? simplified = null;
                    Assert.IsNull(Innermost(() => simplified = (LambdaExpression)new ExpressionSimplifier { Options = options }.Simplify(lambda)), label + " " + options);
                    Delegate result = simplified!.Compile();
                    Assert.AreEqual(Outcome(source, safe), Outcome(result, safe), label + " " + options + " -> " + Text(simplified));
                    Assert.AreEqual(expected, Outcome(result, failing, invokeResult: name == "uninvoked lambda"), label + " " + options + " -> " + Text(simplified));
                }
            }

            // Control: outside any lazy context the node always runs; the simplified tree raises its exception at evaluation.
            LambdaExpression always = Expression.Lambda(node(), i);
            Assert.AreEqual(thrown, Outcome(always.Compile(), [1]));
            LambdaExpression? folded = null;
            Assert.IsNull(Innermost(() => folded = (LambdaExpression)Simplify(always)), Text(always));
            Assert.AreEqual(thrown, Outcome(folded!.Compile(), [1]), Text(folded));
        }
    }

    /// <summary>
    /// S5A-04: every policy of the matrix of the mission "deferred arithmetic exceptions": the default, each trust policy, aggressive
    /// simplification, the exception categories preserved (<see cref="ExpressionExceptionPreservation.Arithmetic"/> left out, then
    /// none) and the most permissive combination. No policy lets a constant fold raise an arithmetic exception.
    /// </summary>
    internal static readonly ExpressionSimplifierOptions[] AllPolicies =
    [
        ExpressionSimplifierOptions.Default,
        new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.Verified },
        new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations },
        new ExpressionSimplifierOptions { AggressiveSimplification = true },
        new ExpressionSimplifierOptions { ExceptionPreservation = ExpressionExceptionPreservation.Runtime | ExpressionExceptionPreservation.UserCode },
        new ExpressionSimplifierOptions { ExceptionPreservation = ExpressionExceptionPreservation.None },
        new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None },
    ];

    /// <summary>
    /// Invokes a compiled lambda and describes its outcome: <c>value …</c>, <c>exception …</c> (innermost type name), or, for a
    /// delegate result invoked in turn, <c>delegate, then …</c>.
    /// </summary>
    /// <param name="function">The compiled lambda.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="invokeResult">Whether a delegate result is invoked (without arguments) and its outcome appended.</param>
    /// <returns>The outcome.</returns>
    internal static string Outcome(Delegate function, object?[] arguments, bool invokeResult = false)
    {
        object? value;
        try
        {
            value = function.DynamicInvoke(arguments);
        }
        catch (Exception exception)
        {
            while (exception is TargetInvocationException { InnerException: { } inner }) exception = inner;
            return "exception " + exception.GetType().Name;
        }

        if (invokeResult && value is Delegate created) return "delegate, then " + Outcome(created, []);
        return "value " + Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// S5A-05: rule priority and unfinalized rule results. <c>SubstractionWithAddition</c> (plan index 16) runs before
    /// <c>SubstractionOfEqualsElements</c> (20) and returns its reassociation without simplifying it, so <c>(x + y) - (x + y)</c> is
    /// not cancelled by one pass; the commutation of <c>Multiplication(e, t, c)</c> (22) runs before <c>MultiplicationWithNegate</c>
    /// (26) and the coefficient folding of the next pass. The second pass completes each of them, and the comparer, which
    /// simplifies once, does not identify the source with its second-pass result.
    /// </summary>
    /// <remarks>
    /// Since mission C3c the additive cases are factorable chains, simplified at once from all their terms: they cancel in the
    /// first pass, so the comparer identifies them with their result. Since mission C3d the commutation finishes the product it
    /// builds (<c>FinishProduct</c>), so the multiplicative cases reach their second-pass form in the first pass too.
    /// </remarks>
    [TestMethod]
    public void S5A05_RuleResultsLeftForTheNextPass()
    {
        (Expression Source, string First, string Second)[] cases =
        [
            (Expression.Subtract(Expression.Add(X, Y), Expression.Add(X, Y)), "0", "0"),
            (Expression.Subtract(Expression.Subtract(C(3), Z), Expression.Subtract(C(3), Z)), "0", "0"),
            (Expression.Multiply(Expression.Negate(X), C(2)), "-2 * x", "-2 * x"),
            (Expression.Multiply(Expression.Multiply(C(2), X), C(3)), "6 * x", "6 * x"),
        ];

        foreach ((Expression source, string first, string second) in cases)
        {
            Expression once = Simplify(source);
            Assert.AreEqual(first, Text(once));
            Assert.AreEqual(second, Text(Simplify(once)));
        }

        // Before the decision of §45.1 the lone sign stayed outside the product, in both passes.
        LoneSignHistory.Run(() => Assert.AreEqual("-(2 * x)", Text(Simplify(cases[2].Source))));
        LoneSignHistory.Run(() => Assert.AreEqual("-(2 * x)", Text(Simplify(Simplify(cases[2].Source)))));
        Assert.IsTrue(ExpressionComparer.Default.Equals(cases[0].Source, C(0)), "mission C3c: the first pass cancels");
        Assert.IsTrue(ExpressionComparer.Default.Equals(cases[3].Source, Expression.Multiply(C(6), X)), "mission C3d: the multiplicative case is finished in the first pass");
        Assert.AreEqual("0", Text(Simplify(Expression.Subtract(X, X))), "control: a direct difference cancels");
    }

    /// <summary>
    /// S5A-06: repeated public passes oscillate, with bound parameters too (so not only because free parameters of one type tie in
    /// the S4 order): <c>(x - y) - z</c> alternates with <c>x + ((0 - y) + (0 - z))</c> (period 2) and <c>((1 - x) - y) - z</c> has
    /// period 3 (roadmap P10: the subtraction and negation rules return shapes only a later pass recanonicalizes). Consequence: the
    /// comparer does not identify a tree with its own simplified form.
    /// </summary>
    /// <remarks>
    /// Fixed by mission C3c: the canonical chain <c>x + ((0 - y) + (0 - z))</c>, which the subtraction rules rewrote level by
    /// level, is a factorable chain, simplified at once into itself, so both shapes reach a fixed point at the first pass and
    /// the comparer identifies a tree with its simplified form.
    /// </remarks>
    [TestMethod]
    public void S5A06_RepeatedPasses_Oscillate()
    {
        Expression twoCycle = Expression.Lambda<Func<double, double, double, double>>(Expression.Subtract(Expression.Subtract(X, Y), Z), X, Y, Z);
        List<string> forms = Passes(twoCycle, 4);
        CollectionAssert.AreEqual(Enumerable.Repeat("(x, y, z) => x + ((0 - y) + (0 - z))", 4).ToArray(), forms);

        Expression threeCycle = Expression.Lambda<Func<double, double, double, double>>(Expression.Subtract(Expression.Subtract(Expression.Subtract(C(1), X), Y), Z), X, Y, Z);
        List<string> period3 = Passes(threeCycle, 4);
        Assert.AreEqual(period3[0], period3[1]);
        Assert.AreEqual(period3[0], period3[2]);
        Assert.AreEqual(period3[0], period3[3]);

        Assert.IsTrue(ExpressionComparer.Default.Equals(twoCycle, Simplify(twoCycle)), "Equals(e, Simplify(e)) holds on a fixed point");
    }

    /// <summary>Applies <paramref name="count"/> public passes and returns the text of each result.</summary>
    /// <param name="expression">The source.</param>
    /// <param name="count">The number of passes.</param>
    /// <returns>The forms.</returns>
    private static List<string> Passes(Expression expression, int count)
    {
        var forms = new List<string>();
        for (int pass = 0; pass < count; pass++)
        {
            expression = Simplify(expression);
            forms.Add(Text(expression));
        }

        return forms;
    }

    /// <summary>
    /// S5A-07: <c>AdditionWithZero(e, t, 0)</c> and <c>PowerByZeroOrOne</c> (exponent 1) return <c>TransformCore(t)</c> on an
    /// operand that is already prepared, whereas <c>AdditionWithZero(e, 0, t)</c> returns <c>t</c>. The extra pass multiplies the
    /// work of nested shapes and, the simplifier not being idempotent, even changes the result: <c>t + 0</c> and <c>0 + t</c>
    /// simplify differently. The work ratio was more than three at twelve terms; since S5 P19d the comparison memo serves the
    /// repeated comparer simplifications of the extra pass (830 visits against 557), so only the excess itself is pinned.
    /// Since mission C3c a chain holding the zero is a factorable chain, simplified at once: <c>t + 0</c> and <c>0 + t</c>
    /// give the same canonical result.
    /// </summary>
    [TestMethod]
    public void S5A07_ZeroAndOneIdentities_RetransformAPreparedOperand()
    {
        long plusZero = Visits(Nest(12, (acc, v) => Expression.Add(Expression.Multiply(acc, v), C(0))));
        long zeroPlus = Visits(Nest(12, (acc, v) => Expression.Add(C(0), Expression.Multiply(acc, v))));
        Expression powers = Nest(12, (acc, v) => Expression.Power(Expression.Multiply(acc, v), C(1)));
        long powerOne = Visits(powers);
        Assert.IsTrue(plusZero > zeroPlus * 5 / 4, $"t + 0: {plusZero} visits, 0 + t: {zeroPlus}");

        // Mission FLATTEN-MULT-GLOBAL (docs/expressions/SimplifierFlatten.md §37): the nested powers of products are one multiplicative
        // chain, normalized at once without transforming any power again; the excess of PowerByZeroOrOne stays on the engine of #739.
        Assert.IsTrue(powerOne < zeroPlus, $"t ^ 1: {powerOne} visits, 0 + t: {zeroPlus}");
        ExpressionSimplifier.MultiplicativeFlattenDisabled = true;
        try
        {
            long historicalPowerOne = Visits(powers);
            Assert.IsTrue(historicalPowerOne > zeroPlus * 5 / 4, $"t ^ 1: {historicalPowerOne} visits on the engine of #739, 0 + t: {zeroPlus}");
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeFlattenDisabled = false;
        }

        Expression difference = Expression.Subtract(Expression.Subtract(X, Y), Z);
        string right = Text(Simplify(Expression.Lambda<Func<double, double, double, double>>(Expression.Add(difference, C(0)), X, Y, Z)));
        string left = Text(Simplify(Expression.Lambda<Func<double, double, double, double>>(Expression.Add(C(0), difference), X, Y, Z)));
        Assert.AreEqual("(x, y, z) => x + ((0 - y) + (0 - z))", right);
        Assert.AreEqual(right, left);
    }

    /// <summary>
    /// S5A-08: nested negations of differences re-enter the engine on prepared operands at every level
    /// (<c>NegateWithSubstraction</c>, <c>SubstractionWithNegate</c>, <c>AdditionWithNegate</c>, comparer probes), and the work grows
    /// faster than any small polynomial: the default visit budget refuses the 70-node tree of n = 24. Measured by the audit campaign (isolated
    /// processes); the bounds below only pin the order of magnitude.
    /// </summary>
    /// <remarks>
    /// Since the flatten rule of the built-in simplifier (PR B, <c>docs/expressions/SimplifierFlatten.md</c>) the linear
    /// chains these re-entries build are canonicalized at once, which removes about a sixth of the visits (117,637 to 99,916
    /// at n = 20; 776,790 at n = 24, now under the default budget) without changing the growth: the budget of the refusal
    /// below went from 100,000 to 50,000 visits for the same tree.
    /// <para>
    /// Fixed by mission C3c: the canonical chains the re-entries build are factorable chains, simplified at once, so the levels no
    /// longer rewrite and compare them again; the work is about quadratic (181 visits at n = 8, 682 at n = 16) and the tree of
    /// n = 20 fits in the budget that refused it.
    /// </para>
    /// </remarks>
    [TestMethod]
    public void S5A08_NestedNegatedDifferences_GrowSuperPolynomially()
    {
        static Expression NegatedDifferences(int n) => Nest(n, (acc, v) => Expression.Negate(Expression.Subtract(acc, v)));
        long v8 = Visits(NegatedDifferences(8)), v16 = Visits(NegatedDifferences(16));
        Assert.IsTrue(v16 < 6 * v8, $"n = 8: {v8} visits, n = 16: {v16}");

        var limited = new ExpressionSimplifier(new ExpressionResourceLimits { MaxTransformVisits = 50_000 });
        Assert.IsNull(Innermost(() => limited.Simplify(NegatedDifferences(20))), "a 58-node tree fits in 50,000 visits");
    }

    /// <summary>
    /// S5A-12: a left-associated difference of free parameters of one type, <c>x0 - x1 - ... - x(n-1)</c>, grows exponentially,
    /// whereas the same tree with its parameters bound by a lambda grows polynomially: free parameters tie in the S4 order. The
    /// default visit budget (1,000,000) refuses the free chain from sixteen terms (31 nodes); the test uses a smaller budget.
    /// </summary>
    /// <remarks>
    /// Since the flatten rule of the built-in simplifier (PR B, <c>docs/expressions/SimplifierFlatten.md</c>) this source chain
    /// is a linear chain, canonicalized once from its terms: the built-in simplifier no longer treats it level by level (one
    /// visit for the chain and one per term), and gives the same result. The level by level treatment, which a derived
    /// simplifier keeps, still grows exponentially: the cause of S5A-12 (the canonical chain is not a fixed point) is open, and
    /// a canonical chain given back to the built-in simplifier (its <c>0 - t</c> terms are not linear) still pays it.
    /// <para>
    /// Fixed by mission C3c: the canonical chain is a factorable chain, simplified at once into itself, and the comparisons the
    /// rules of a level make simplify their operands that way too, so even the level by level treatment of a derived simplifier
    /// no longer grows exponentially (169 visits for the free chain of twelve terms, 182 for the bound one).
    /// </para>
    /// </remarks>
    [TestMethod]
    public void S5A12_DifferenceOfFreeParameters_GrowsExponentially()
    {
        ParameterExpression[] xs = Enumerable.Range(0, 12).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        Expression chain = xs.Aggregate<Expression>(Expression.Subtract);
        long free = LevelByLevelVisits(chain), bound = LevelByLevelVisits(Expression.Lambda(chain, xs));
        Assert.IsTrue(free < 2 * bound, $"free: {free} visits, bound: {bound}");

        ParameterExpression[] ys = Enumerable.Range(0, 14).Select(i => Expression.Parameter(typeof(double), "y" + i)).ToArray();
        var limits = new ExpressionResourceLimits { MaxTransformVisits = 100_000 };
        var limited = new LevelByLevelSimplifier(limits);
        Expression freeChain = ys.Aggregate<Expression>(Expression.Subtract);
        Assert.IsNotNull(limited.Simplify(freeChain), "x0 - ... - x13 (27 nodes) fits in 100,000 visits");
        Assert.IsNotNull(limited.Simplify(Expression.Lambda(freeChain, ys)), "the bound chain stays within the same budget");

        // The built-in simplifier: the source chain is flattened (n + 1 visits) and gives the level by level result; the
        // canonical chain it returns is a factorable chain, a fixed point simplified at once.
        Assert.AreEqual(xs.Length + 1, Visits(chain));
        ParameterExpression[] zs = xs.Take(8).ToArray();
        Expression small = zs.Aggregate<Expression>(Expression.Subtract);
        Expression canonical = Simplify(small);
        Assert.AreEqual(Text(new LevelByLevelSimplifier(ExpressionResourceLimits.Unlimited).Simplify(small)), Text(canonical));
        Assert.IsNotNull(new ExpressionSimplifier(limits).Simplify(freeChain), "the flattened source chain stays within the budget");
        Assert.AreEqual(Text(canonical), Text(Simplify(canonical)), "the canonical chain is a fixed point");
        Assert.IsTrue(Visits(canonical) <= 2 * (zs.Length + 1), $"second pass: {Visits(canonical)} visits");
    }

    /// <summary>A derived simplifier without any member: its plan does not hold the flatten rule of the built-in type, so it keeps the level by level treatment.</summary>
    private sealed class LevelByLevelSimplifier : ExpressionSimplifier
    {
        /// <summary>Merges identical monomials as the built-in type does (mission C3c), so that only the flatten rule differs.</summary>
        internal override bool MergesMonomials => true;

        /// <summary>Initializes the simplifier.</summary>
        /// <param name="limits">The resource limits.</param>
        public LevelByLevelSimplifier(ExpressionResourceLimits limits)
            : base(limits)
        {
        }
    }

    /// <summary>Counts the treatments of the level by level simplification of <paramref name="expression"/>, without limits.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The number of treatments entered.</returns>
    private static long LevelByLevelVisits(Expression expression)
    {
        var counter = new VisitCounter();
        using (ExpressionTransformTracing.Begin(counter))
        {
            new LevelByLevelSimplifier(ExpressionResourceLimits.Unlimited).Simplify(expression);
        }

        return counter.Visits;
    }

    /// <summary>
    /// S5A-14 (fixed by P19d): <c>AdditionOfEqualsElements</c> probes a constant other than 1 against the call below it, whose
    /// comparer simplification runs the same probe on every lower level. On <c>af8ce3f8</c> the work doubled with each level
    /// (589,817 visits at sixteen levels); the comparison memo now activates on calls and serves every later comparison of the
    /// operation (461 visits at sixteen, 1,685 at thirty-two). Nothing simplifies, so the result is the source.
    /// </summary>
    [TestMethod]
    public void S5A14_ConstantPlusCallNesting_GrowsPolynomially()
    {
        MethodInfo abs = typeof(Math).GetMethod(nameof(Math.Abs), [typeof(double)])!;
        static Expression ConstAbs(MethodInfo abs, int n)
        {
            Expression e = Expression.Call(Sin, X);
            for (int i = 0; i < n; i++) e = Expression.Add(C(2), Expression.Call(abs, e));
            return e;
        }

        long v16 = Visits(ConstAbs(abs, 16)), v32 = Visits(ConstAbs(abs, 32));
        Assert.IsTrue(v16 < 2_000, $"n = 16: {v16} visits");
        Assert.IsTrue(v32 < 5 * v16, $"n = 16: {v16} visits, n = 32: {v32}");
        Assert.AreEqual("2 + Math.Abs(2 + Math.Abs(Double.Sin(x)))", Text(Simplify(ConstAbs(abs, 2))));
        Assert.IsNotNull(Simplify(ConstAbs(abs, 64)), "the default limits accept sixty-four levels");
    }

    /// <summary>
    /// S5A-15 (fixed by P19d): at every level of a Horner chain the power rule compares <c>1 + y * (…)</c> with <c>y</c>, and the
    /// comparer simplification of the left base redoes every lower level. On <c>af8ce3f8</c> the work grew about as n^3.8 and the
    /// default structural budget refused sixty-four levels; the comparison memo now serves every later comparison of the
    /// operation (564 visits at sixteen levels, 2,148 at thirty-two, 8,388 at sixty-four).
    /// </summary>
    [TestMethod]
    public void S5A15_HornerChain_GrowsPolynomially()
    {
        static Expression Horner(int n)
        {
            Expression e = Expression.Multiply(X, Y);
            for (int i = 1; i < n; i++) e = Expression.Multiply(Expression.Add(e, C(1)), Y);
            return Expression.Add(e, C(1));
        }

        long v16 = Visits(Horner(16)), v32 = Visits(Horner(32));
        Assert.IsTrue(v16 < 2_000, $"n = 16: {v16} visits");
        Assert.IsTrue(v32 < 5 * v16, $"n = 16: {v16} visits, n = 32: {v32}");
        Assert.IsNotNull(Simplify(Horner(64)), "the default limits accept sixty-four levels");
    }

    /// <summary>
    /// S5A-09: one pass leaves simplifications that the next pass performs. The additive canonicalization groups equal terms
    /// without combining them (<c>x + (x + y)</c> gives <c>(x + x) + y</c>), and the power combination only sees direct operands
    /// (<c>x * (x * y)</c> is kept), so the comparer does not identify <c>x * (x * y)</c> with <c>y * x^2</c>.
    /// </summary>
    /// <remarks>
    /// The additive half is fixed by mission C3c: the canonicalization merges the terms holding the same factors, so
    /// <c>x + (x + y)</c> gives <c>y + 2 * x</c> at the first pass, a fixed point. The multiplicative half is fixed by mission
    /// FLATTEN-MULT-GLOBAL (<c>docs/expressions/SimplifierFlatten.md</c> §37): the occurrences of a parameter are merged wherever they
    /// are, so <c>x * (x * y)</c> gives <c>y * x^2</c> and the comparer identifies the two; the historical result stays under the switch.
    /// </remarks>
    [TestMethod]
    public void S5A09_EqualTermsGroupedButNotCombined()
    {
        var sum = Expression.Lambda<Func<double, double, double>>(Expression.Add(X, Expression.Add(X, Y)), X, Y);
        Expression once = Simplify(sum);
        Assert.AreEqual("(x, y) => y + (2 * x)", Text(once));
        Assert.AreEqual(Text(once), Text(Simplify(once)), "the first pass already combines the equal terms");

        var product = Expression.Lambda<Func<double, double, double>>(Expression.Multiply(X, Expression.Multiply(X, Y)), X, Y);
        var power = Expression.Lambda<Func<double, double, double>>(Expression.Multiply(Y, Expression.Power(X, C(2))), X, Y);
        Assert.AreEqual("(x, y) => y * (x ** 2)", Text(Simplify(product)));
        Assert.IsTrue(ExpressionComparer.Default.Equals(product, power));

        ExpressionSimplifier.MultiplicativeFlattenDisabled = true;
        try
        {
            Assert.AreEqual("(x, y) => x * (x * y)", Text(Simplify(product)));
        }
        finally
        {
            ExpressionSimplifier.MultiplicativeFlattenDisabled = false;
        }
    }

    /// <summary>
    /// S5A-10 (fixed): a double ordinary negation is removed by the first call, including the ones a rule builds; the detailed
    /// cases are in <see cref="ExpressionSimplifierDoubleNegationTests"/>.
    /// </summary>
    [TestMethod]
    public void S5A10_DoubleNegation_IsSimplified()
    {
        Expression source = Expression.Negate(Expression.Negate(X));
        Assert.AreEqual("x", Text(Simplify(source)));
        Assert.AreEqual("x * y", Text(Simplify(Expression.Multiply(Expression.Negate(X), Expression.Negate(Y)))));
    }

    /// <summary>
    /// Documented limitation (S4): free parameters of one type tie in the canonical order, so a sum of three of them keeps an
    /// order that depends on the source and the comparer does not identify <c>(x + y) + z</c> with <c>(z + y) + x</c> (two terms are
    /// still identified), while the same terms bound by a lambda are.
    /// </summary>
    [TestMethod]
    public void Limitation_FreeParametersOfOneType_AreNotCommuted()
    {
        Assert.IsTrue(ExpressionComparer.Default.Equals(Expression.Add(X, Y), Expression.Add(Y, X)));
        Expression xyz = Expression.Add(Expression.Add(X, Y), Z), zyx = Expression.Add(Expression.Add(Z, Y), X);
        Assert.IsFalse(ExpressionComparer.Default.Equals(xyz, zyx));
        Assert.IsTrue(ExpressionComparer.Default.Equals(Expression.Lambda(xyz, X, Y, Z), Expression.Lambda(zyx, X, Y, Z)));
    }

    /// <summary>
    /// Invariants that held on every audited input (about 1.4 million comparer checks in the campaign): reflexivity on a rebuilt
    /// copy, symmetry, transitivity and hash consistency of the public comparer, on a deterministic sample of the forms the audit
    /// found delicate (oscillating forms, rule results, factored products, constants of several types).
    /// </summary>
    [TestMethod]
    public void ComparerInvariants_HoldOnDelicateForms()
    {
        Expression difference = Expression.Subtract(Expression.Subtract(X, Y), Z);
        Expression[] pool =
        [
            difference,
            Simplify(difference),
            Simplify(Simplify(difference)),
            Expression.Subtract(Expression.Add(X, Y), Expression.Add(X, Y)),
            C(0),
            Expression.Add(Expression.Multiply(C(2), X), Expression.Multiply(C(3), X)),
            Expression.Multiply(C(5), X),
            Expression.Multiply(X, Expression.Multiply(X, Y)),
            Expression.Constant(1),
            C(1),
            Expression.Lambda(difference, X, Y, Z),
            Expression.Lambda(Simplify(difference), X, Y, Z),
        ];

        ExpressionComparer comparer = ExpressionComparer.Default;
        foreach (Expression a in pool)
        {
            foreach (Expression b in pool)
            {
                bool equal = comparer.Equals(a, b);
                Assert.AreEqual(equal, comparer.Equals(b, a), $"symmetry {Text(a)} / {Text(b)}");
                if (equal) Assert.AreEqual(comparer.GetHashCode(a), comparer.GetHashCode(b), $"hash {Text(a)} / {Text(b)}");
                foreach (Expression c in pool)
                {
                    if (equal && comparer.Equals(b, c)) Assert.IsTrue(comparer.Equals(a, c), $"transitivity {Text(a)} / {Text(b)} / {Text(c)}");
                }
            }
        }

        Assert.IsTrue(comparer.Equals(Expression.Constant(1), C(1)), "documented exact cross-type numeric model");
    }

    /// <summary>
    /// Observable effects (ETC R1b, C-06) held on every audited input (8,000 seeded trees with counting calls, constant calls,
    /// getters with effects and throwing calls, 5,262 of them rewritten): the evaluation log, the value and the exception of the
    /// simplified tree are those of the source. This deterministic sample keeps the shapes that rewrite most (factoring,
    /// cancellation, zero product, canonical reordering).
    /// </summary>
    [TestMethod]
    public void ObservableEffects_ArePreservedByEveryRewrite()
    {
        Expression next = Expression.Call(typeof(EffectLog).GetMethod(nameof(EffectLog.Next))!);
        Expression spy = Expression.Property(null, typeof(EffectLog).GetProperty(nameof(EffectLog.Spy))!);
        Expression fail = Expression.Call(typeof(EffectLog).GetMethod(nameof(EffectLog.Fail))!);
        Expression[] bodies =
        [
            Expression.Add(Expression.Multiply(C(2), next), Expression.Multiply(C(-2), next)),
            Expression.Subtract(next, next),
            Expression.Multiply(C(0), Expression.Add(C(4), next)),
            Expression.Add(Expression.Add(spy, X), Expression.Add(next, Y)),
            Expression.Subtract(Expression.Subtract(next, spy), next),
            Expression.Multiply(Expression.Multiply(next, C(2)), Expression.Multiply(spy, C(3))),
            Expression.Add(Expression.Multiply(next, X), Expression.Multiply(spy, X)),
            Expression.Multiply(C(0), fail),
            Expression.Subtract(Expression.Add(fail, next), next),
            Expression.Divide(Expression.Divide(next, spy), Expression.Divide(next, C(2))),
        ];

        foreach (Expression body in bodies)
        {
            var source = Expression.Lambda<Func<double, double, double>>(body, X, Y);
            var simplified = (Expression<Func<double, double, double>>)Simplify(source);
            Assert.AreEqual(Run(source.Compile()), Run(simplified.Compile()), Text(body) + " -> " + Text(simplified));
        }
    }

    /// <summary>Evaluates a function at (3, 7) and returns its value or exception, followed by its effect log.</summary>
    /// <param name="function">The function.</param>
    /// <returns>The outcome and the log.</returns>
    private static string Run(Func<double, double, double> function)
    {
        EffectLog.Reset();
        string outcome;
        try
        {
            outcome = function(3, 7).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception)
        {
            outcome = exception.GetType().Name;
        }

        return outcome + " | " + string.Join(",", EffectLog.Log);
    }

    /// <summary>Counts the treatments entered during a traced operation.</summary>
    private sealed class VisitCounter : IExpressionTransformTracer
    {
        /// <summary>Gets the number of treatments entered.</summary>
        public long Visits { get; private set; }

        /// <inheritdoc/>
        public void OnEvent(in ExpressionTransformEvent traceEvent)
        {
            if (traceEvent.Kind == ExpressionTransformEventKind.TransformEnter) Visits++;
        }
    }
}

/// <summary>Effectful members for <see cref="ExpressionSimplifierDeepAuditTests.ObservableEffects_ArePreservedByEveryRewrite"/>: every evaluation is logged.</summary>
public static class EffectLog
{
    /// <summary>The log of the current evaluation.</summary>
    public static readonly List<string> Log = new();

    /// <summary>The counter returned by <see cref="Next"/>.</summary>
    private static int s_counter;

    /// <summary>Resets the log and the counter.</summary>
    public static void Reset()
    {
        Log.Clear();
        s_counter = 0;
    }

    /// <summary>Returns 1, 2, 3, ... and logs the call.</summary>
    /// <returns>The next value.</returns>
    public static double Next()
    {
        Log.Add("next");
        return ++s_counter;
    }

    /// <summary>Gets 3 and logs the read.</summary>
    public static double Spy
    {
        get
        {
            Log.Add("spy");
            return 3.0;
        }
    }

    /// <summary>Logs the call and throws.</summary>
    /// <returns>Never returns.</returns>
    public static double Fail()
    {
        Log.Add("fail");
        throw new InvalidOperationException("Fail");
    }
}
