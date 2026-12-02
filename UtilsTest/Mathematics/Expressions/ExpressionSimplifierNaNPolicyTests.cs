using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission NAN: the three <see cref="ExpressionNaNFoldingMode"/> values and their permission matrix
/// (docs/expressions/SimplificationPolicies.md §18). Every drop is checked by evaluation: a dropped operand no longer runs, no
/// longer throws, and a kept one runs exactly as in the source.
/// </summary>
[TestClass]
[TestCategory("S5-NaN")]
public class ExpressionSimplifierNaNPolicyTests
{
    /// <summary>A free <see cref="double"/> parameter.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>A free <see cref="int"/> parameter.</summary>
    private static readonly ParameterExpression I = Expression.Parameter(typeof(int), "i");

    /// <summary>A free <see cref="Calculator"/> parameter (a receiver that may be null).</summary>
    private static readonly ParameterExpression C = Expression.Parameter(typeof(Calculator), "c");

    /// <summary>A free <see cref="double"/> variable an assignment writes.</summary>
    private static readonly ParameterExpression W = Expression.Parameter(typeof(double), "w");

    /// <summary>The parameters of every compiled function, in this order.</summary>
    private static readonly ParameterExpression[] Parameters = [X, I, C, W];

    /// <summary>The calls of the instrumented functions on this thread.</summary>
    [ThreadStatic]
    private static List<string>? _calls;

    /// <summary>Records a call.</summary>
    /// <param name="name">The function.</param>
    private static void Called(string name) => (_calls ??= []).Add(name);

    /// <summary>A declared deterministic function that throws for a negative argument (it records its call for the tests only).</summary>
    /// <param name="x">The argument.</param>
    /// <returns><c>2 * x</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="x"/> is negative.</exception>
    [Deterministic]
    public static double Checked(double x)
    {
        Called(nameof(Checked));
        return x < 0 ? throw new ArgumentOutOfRangeException(nameof(x)) : 2 * x;
    }

    /// <summary>A declared deterministic function returning a reference type (it allocates).</summary>
    /// <param name="x">The argument.</param>
    /// <returns>A boxed value.</returns>
    [Deterministic]
    public static object Boxed(double x) => x;

    /// <summary>An unknown function that records its call.</summary>
    /// <param name="x">The argument.</param>
    /// <returns><paramref name="x"/>.</returns>
    public static double Unknown(double x)
    {
        Called(nameof(Unknown));
        return x;
    }

    /// <summary>A sealed type with a declared deterministic instance method.</summary>
    public sealed class Calculator
    {
        /// <summary>A declared deterministic instance method that throws for a negative argument.</summary>
        /// <param name="x">The argument.</param>
        /// <returns><c>x + 1</c>.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="x"/> is negative.</exception>
        [Deterministic]
        public double Shift(double x)
        {
            Called(nameof(Shift));
            return x < 0 ? throw new ArgumentOutOfRangeException(nameof(x)) : x + 1;
        }

        /// <summary>Gets a calculator, recording the read (an unknown getter).</summary>
        public static Calculator Instance
        {
            get
            {
                Called(nameof(Instance));
                return new Calculator();
            }
        }
    }

    /// <summary>The <c>NaN</c> constant.</summary>
    private static ConstantExpression NaN => Expression.Constant(double.NaN);

    /// <summary>Gets a method of this class.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The method.</returns>
    private static MethodInfo Method(string name) => typeof(ExpressionSimplifierNaNPolicyTests).GetMethod(name)!;

    /// <summary>The options of one mode, every other axis at its default unless given.</summary>
    /// <param name="mode">The mode.</param>
    /// <param name="trust">Whether declarations are trusted.</param>
    /// <returns>The options.</returns>
    private static ExpressionSimplifierOptions Mode(ExpressionNaNFoldingMode mode, bool trust = false)
        => new() { NaNFoldingMode = mode, TrustPolicy = trust ? ExpressionTrustPolicy.TrustDeclarations : ExpressionTrustPolicy.Verified };

    /// <summary>Whether a simplified tree is a <c>NaN</c> constant.</summary>
    /// <param name="e">The tree.</param>
    /// <returns><see langword="true"/> for a <c>NaN</c> constant.</returns>
    private static bool IsNaN(Expression e) => e is ConstantExpression { Value: double d } && double.IsNaN(d);

    /// <summary>The outcome of an evaluation: <c>NaN</c>, a value or the exception type, and the calls in order.</summary>
    /// <param name="e">The tree.</param>
    /// <param name="x">The value of <c>x</c>.</param>
    /// <param name="i">The value of <c>i</c>.</param>
    /// <param name="c">The receiver.</param>
    /// <returns>The outcome and the calls.</returns>
    private static (string Outcome, string Calls) Run(Expression e, double x, int i, Calculator? c)
    {
        Delegate function = Expression.Lambda(e, Parameters).Compile();
        _calls = [];
        string outcome;
        try
        {
            object? value = function.DynamicInvoke(x, i, c, 0.0);
            outcome = value is double d && double.IsNaN(d) ? "NaN" : Convert.ToString(value, CultureInfo.InvariantCulture)!;
        }
        catch (TargetInvocationException exception)
        {
            outcome = "throws " + exception.InnerException!.GetType().Name;
        }

        return (outcome, string.Join(",", _calls));
    }

    /// <summary>
    /// Asserts the fold of <c>NaN + t</c> and <c>t * NaN</c> under <paramref name="options"/>: folded exactly when
    /// <paramref name="folds"/>, and then the folded tree no longer runs anything; otherwise it evaluates as the source on every
    /// input (value or exception, and calls).
    /// </summary>
    /// <param name="operand">The operand <c>t</c>.</param>
    /// <param name="options">The policy.</param>
    /// <param name="folds">Whether the policy drops it.</param>
    private static void AssertFold(Expression operand, ExpressionSimplifierOptions options, bool folds)
    {
        foreach (Expression source in new Expression[] { Expression.Add(NaN, operand), Expression.Multiply(operand, NaN) })
        {
            Expression simplified = new ExpressionSimplifier { Options = options }.Simplify(source);
            string context = $"{options}: {ExpressionTraceFormatter.Format(source)} -> {ExpressionTraceFormatter.Format(simplified)}";
            Assert.AreEqual(folds, IsNaN(simplified), context);
            foreach ((double x, int i, Calculator? c) in new (double, int, Calculator?)[] { (1, 2, new Calculator()), (-1, 0, null) })
            {
                (string sourceOutcome, string sourceCalls) = Run(source, x, i, c);
                (string outcome, string calls) = Run(simplified, x, i, c);
                if (folds)
                {
                    Assert.AreEqual("NaN", outcome, context);
                    Assert.AreEqual(string.Empty, calls, context);
                }
                else
                {
                    Assert.AreEqual(sourceOutcome, outcome, context);
                    Assert.AreEqual(sourceCalls, calls, context);
                }
            }
        }
    }

    /// <summary>
    /// The conservative mode keeps the evaluations with an observable effect: an assignment, an unknown call, an unknown getter, a
    /// throw.
    /// </summary>
    [TestMethod]
    public void ConservativeNaN_PreservesObservableEvaluations()
    {
        ExpressionSimplifierOptions options = ExpressionSimplifierOptions.Default;
        AssertFold(Expression.Assign(W, X), options, false);
        AssertFold(Expression.Call(Method(nameof(Unknown)), X), options, false);
        AssertFold(Expression.Call(Calculator_Instance_Shift(), typeof(Calculator).GetMethod(nameof(Calculator.Shift))!, X), options, false);
        AssertFold(Expression.Throw(Expression.Constant(new InvalidOperationException()), typeof(double)), options, false);
    }

    /// <summary><c>Calculator.Instance.Shift</c>: the getter is unknown code.</summary>
    /// <returns>The receiver expression.</returns>
    private static Expression Calculator_Instance_Shift() => Expression.Property(null, typeof(Calculator).GetProperty(nameof(Calculator.Instance))!);

    /// <summary>The conservative mode keeps unknown code: a declaration under the verified trust policy is unknown code.</summary>
    [TestMethod]
    public void ConservativeNaN_PreservesUnknownCode()
    {
        AssertFold(Expression.Call(Method(nameof(Unknown)), X), ExpressionSimplifierOptions.Default, false);
        AssertFold(Expression.Call(Method(nameof(Checked)), X), ExpressionSimplifierOptions.Default, false);
    }

    /// <summary>
    /// The conservative mode respects <see cref="ExpressionSimplifierOptions.ExceptionPreservation"/>: an integral division is kept
    /// while arithmetic exceptions are preserved, and dropped when they are not.
    /// </summary>
    [TestMethod]
    public void ConservativeNaN_RespectsExceptionPreservation()
    {
        Expression division = Expression.Convert(Expression.Divide(Expression.Constant(10), I), typeof(double));
        AssertFold(division, ExpressionSimplifierOptions.Default, false);
        AssertFold(division, new ExpressionSimplifierOptions { ExceptionPreservation = ExpressionExceptionPreservation.Runtime | ExpressionExceptionPreservation.UserCode }, true);
    }

    /// <summary>The conservative mode drops verified pure functions: <c>Sin</c>, <c>Abs</c>, <c>Exp</c> over inert arithmetic.</summary>
    [TestMethod]
    public void ConservativeNaN_DropsVerifiedPureFunctions()
    {
        foreach (string name in new[] { nameof(Math.Sin), nameof(Math.Abs), nameof(Math.Exp), nameof(Math.Sqrt) })
        {
            AssertFold(Expression.Call(typeof(Math).GetMethod(name, [typeof(double)])!, Expression.Power(X, Expression.Constant(2.0))), ExpressionSimplifierOptions.Default, true);
        }
    }

    /// <summary>
    /// The mathematical mode drops an admissible deterministic function that may throw: a declared method under
    /// <see cref="ExpressionTrustPolicy.TrustDeclarations"/>, and a trusted partial function (<c>Math.Round(x, i)</c>, which
    /// validates <c>i</c>) under the verified policy. The dropped call no longer runs nor throws.
    /// </summary>
    [TestMethod]
    public void MathematicalNaN_DropsDeterministicThrowingFunctions()
    {
        AssertFold(Expression.Call(Method(nameof(Checked)), X), Mode(ExpressionNaNFoldingMode.Mathematical, trust: true), true);
        Expression round = Expression.Call(typeof(Math).GetMethod(nameof(Math.Round), [typeof(double), typeof(int)])!, X, I);
        AssertFold(round, ExpressionSimplifierOptions.Default, false);
        AssertFold(round, Mode(ExpressionNaNFoldingMode.Mathematical), true);
    }

    /// <summary>
    /// The derogation overrides <see cref="ExpressionSimplifierOptions.ExceptionPreservation"/> for the function's own exceptions
    /// only: with every category preserved (the default), the declared call is still dropped, and its user-code exception with it;
    /// the conservative mode with the same axes keeps it.
    /// </summary>
    [TestMethod]
    public void MathematicalNaN_OverridesPreservedFunctionExceptions()
    {
        Expression call = Expression.Call(Method(nameof(Checked)), X);
        var conservative = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations };
        Assert.AreEqual(ExpressionExceptionPreservation.All, conservative.ExceptionPreservation);
        AssertFold(call, conservative, false);
        AssertFold(call, conservative with { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical }, true);
    }

    /// <summary>The mathematical mode respects the trust policy: under <see cref="ExpressionTrustPolicy.Verified"/> a declaration is unknown code.</summary>
    [TestMethod]
    public void MathematicalNaN_RespectsDeclarationTrust()
    {
        AssertFold(Expression.Call(Method(nameof(Checked)), X), Mode(ExpressionNaNFoldingMode.Mathematical), false);
        AssertFold(Expression.Call(Method(nameof(Checked)), Expression.Call(Method(nameof(Checked)), X)), Mode(ExpressionNaNFoldingMode.Mathematical), false);
    }

    /// <summary>
    /// The mathematical mode keeps an admissible function whose argument has an observable effect (an assignment, a throw), and
    /// accepts nested admissible functions over inert arguments.
    /// </summary>
    [TestMethod]
    public void MathematicalNaN_PreservesObservableArguments()
    {
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Mathematical, trust: true);
        MethodInfo check = Method(nameof(Checked));
        AssertFold(Expression.Call(check, Expression.Assign(W, X)), options, false);
        AssertFold(Expression.Call(check, Expression.Throw(Expression.Constant(new InvalidOperationException()), typeof(double))), options, false);
        AssertFold(Expression.Call(check, Expression.Call(check, Expression.Add(X, Expression.Constant(1.0)))), options, true);
    }

    /// <summary>The mathematical mode keeps an admissible function whose argument is unknown code: <c>NaN + S(F())</c>.</summary>
    [TestMethod]
    public void MathematicalNaN_PreservesUnknownArguments()
    {
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Mathematical, trust: true);
        AssertFold(Expression.Call(Method(nameof(Checked)), Expression.Call(Method(nameof(Unknown)), X)), options, false);
        AssertFold(Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, Expression.Call(Method(nameof(Unknown)), X)), options, false);
    }

    /// <summary>
    /// The derogation lifts the function's own exceptions, not those of its arguments: <c>NaN + S((double)(10 / i))</c> keeps the
    /// division's arithmetic exception (it still throws for <c>i = 0</c>), and folds when that category is not preserved.
    /// </summary>
    [TestMethod]
    public void MathematicalNaN_PreservesArgumentExceptions()
    {
        Expression argument = Expression.Convert(Expression.Divide(Expression.Constant(10), I), typeof(double));
        Expression call = Expression.Call(Method(nameof(Checked)), argument);
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Mathematical, trust: true);
        AssertFold(call, options, false);
        AssertFold(call, options with { ExceptionPreservation = ExpressionExceptionPreservation.Runtime | ExpressionExceptionPreservation.UserCode }, true);
        Expression round = Expression.Call(typeof(Math).GetMethod(nameof(Math.Round), [typeof(double), typeof(int)])!, X, Expression.Divide(Expression.Constant(10), I));
        AssertFold(round, Mode(ExpressionNaNFoldingMode.Mathematical), false);
    }

    /// <summary>
    /// The receiver of a deterministic instance method keeps its obligations: a possibly null receiver keeps its runtime exception
    /// unless runtime exceptions are not preserved, an unknown getter as receiver is kept, a non-null constant receiver is dropped.
    /// </summary>
    [TestMethod]
    public void MathematicalNaN_PreservesObservableReceivers()
    {
        MethodInfo shift = typeof(Calculator).GetMethod(nameof(Calculator.Shift))!;
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Mathematical, trust: true);
        AssertFold(Expression.Call(C, shift, X), options, false);
        AssertFold(Expression.Call(C, shift, X), options with { ExceptionPreservation = ExpressionExceptionPreservation.Arithmetic | ExpressionExceptionPreservation.UserCode }, true);
        AssertFold(Expression.Call(Calculator_Instance_Shift(), shift, X), options with { ExceptionPreservation = ExpressionExceptionPreservation.None }, false);
        AssertFold(Expression.Call(Expression.Constant(new Calculator()), shift, X), options, true);
    }

    /// <summary>
    /// Determinism is not enough: a deterministic function is never dropped with a side effect of the expression it belongs to
    /// (a block that assigns its argument), nor with an allocation unless aggressive simplification allows it. In a sum, the
    /// deterministic term is absorbed and the assignment term kept.
    /// </summary>
    [TestMethod]
    public void MathematicalNaN_DoesNotDropDeterministicSideEffects()
    {
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Mathematical, trust: true);
        Expression withEffect = Expression.Block(Expression.Assign(W, X), Expression.Call(Method(nameof(Checked)), W));
        AssertFold(withEffect, options, false);
        AssertFold(withEffect, options with { AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None }, false);

        // In a sum each term is asked on its own: the deterministic call is absorbed, the assignment is kept and still runs.
        Expression sum = Expression.Add(NaN, Expression.Add(Expression.Call(Method(nameof(Checked)), X), Expression.Assign(W, X)));
        Expression simplified = new ExpressionSimplifier { Options = options }.Simplify(sum);
        Assert.AreEqual("NaN + (w = x)", ExpressionTraceFormatter.Format(simplified));
        Assert.AreEqual(("NaN", string.Empty), Run(simplified, -1, 0, null));

        Expression allocation = Expression.Unbox(Expression.Call(Method(nameof(Boxed)), X), typeof(double));
        var runtimeFree = options with { ExceptionPreservation = ExpressionExceptionPreservation.Arithmetic | ExpressionExceptionPreservation.UserCode };
        AssertFold(allocation, runtimeFree, false);
        AssertFold(allocation, runtimeFree with { AggressiveSimplification = true }, true);
    }

    /// <summary>
    /// Review P1.1: the unwrapping of a nullable operand by a lifted conversion is a runtime exception of the conversion site,
    /// not of the declared conversion method, so the mathematical derogation never lifts it. For <c>NaN + (double)m</c> with
    /// <c>m</c> of type <c>Meters?</c> and a declared conversion, checked or not: with runtime exceptions preserved, the conservative
    /// and the mathematical modes keep it (it still throws for <see langword="null"/>), the aggressive mode drops it; with runtime
    /// exceptions not preserved, the mathematical mode drops it, and so does the conservative mode once user-code exceptions are not
    /// preserved either. The same conversion of a <c>Meters</c> (not lifted) is dropped by the mathematical mode whatever is
    /// preserved. Both inputs, <see langword="null"/> and a value, are evaluated.
    /// </summary>
    [TestMethod]
    public void MathematicalNaN_PreservesNullableUnwrappingExceptions()
    {
        MethodInfo toDouble = typeof(Coverage.ExpressionBehaviorOperatorSiteTests.Meters).GetMethod("op_Explicit", [typeof(Coverage.ExpressionBehaviorOperatorSiteTests.Meters)])!;
        ParameterExpression nullable = Expression.Parameter(typeof(Coverage.ExpressionBehaviorOperatorSiteTests.Meters?), "m");
        ParameterExpression value = Expression.Parameter(typeof(Coverage.ExpressionBehaviorOperatorSiteTests.Meters), "v");
        var rows = new (ExpressionExceptionPreservation Preserved, ExpressionNaNFoldingMode Mode, bool LiftedFolds, bool DirectFolds)[]
        {
            (ExpressionExceptionPreservation.All, ExpressionNaNFoldingMode.Conservative, false, false),
            (ExpressionExceptionPreservation.All, ExpressionNaNFoldingMode.Mathematical, false, true),
            (ExpressionExceptionPreservation.All, ExpressionNaNFoldingMode.Aggressive, true, true),
            (ExpressionExceptionPreservation.Runtime, ExpressionNaNFoldingMode.Conservative, false, true),
            (ExpressionExceptionPreservation.Runtime, ExpressionNaNFoldingMode.Mathematical, false, true),
            (ExpressionExceptionPreservation.Arithmetic | ExpressionExceptionPreservation.UserCode, ExpressionNaNFoldingMode.Conservative, false, false),
            (ExpressionExceptionPreservation.Arithmetic | ExpressionExceptionPreservation.UserCode, ExpressionNaNFoldingMode.Mathematical, true, true),
            (ExpressionExceptionPreservation.None, ExpressionNaNFoldingMode.Conservative, true, true),
        };
        foreach (Func<Expression, Type, MethodInfo, UnaryExpression> convert in new Func<Expression, Type, MethodInfo, UnaryExpression>[] { Expression.Convert, Expression.ConvertChecked })
        {
            Expression lifted = Expression.Add(NaN, convert(nullable, typeof(double), toDouble));
            Expression direct = Expression.Add(NaN, convert(value, typeof(double), toDouble));
            foreach ((ExpressionExceptionPreservation preserved, ExpressionNaNFoldingMode mode, bool liftedFolds, bool directFolds) in rows)
            {
                var options = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, ExceptionPreservation = preserved, NaNFoldingMode = mode };
                string context = $"{options}";
                Expression simplifiedLifted = new ExpressionSimplifier { Options = options }.Simplify(lifted);
                Assert.AreEqual(liftedFolds, IsNaN(simplifiedLifted), $"lifted {context}: {ExpressionTraceFormatter.Format(simplifiedLifted)}");
                var function = Expression.Lambda<Func<Coverage.ExpressionBehaviorOperatorSiteTests.Meters?, double>>(simplifiedLifted, nullable).Compile();
                Assert.IsTrue(double.IsNaN(function(new Coverage.ExpressionBehaviorOperatorSiteTests.Meters(2.0))), context);
                if (liftedFolds) Assert.IsTrue(double.IsNaN(function(null)), context);
                else Assert.ThrowsExactly<InvalidOperationException>(() => function(null), context);

                Expression simplifiedDirect = new ExpressionSimplifier { Options = options }.Simplify(direct);
                Assert.AreEqual(directFolds, IsNaN(simplifiedDirect), $"direct {context}: {ExpressionTraceFormatter.Format(simplifiedDirect)}");
            }
        }
    }

    /// <summary>The aggressive mode drops observable calls: unknown, declared and lying functions no longer run.</summary>
    [TestMethod]
    public void AggressiveNaN_DropsObservableCalls()
    {
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Aggressive);
        AssertFold(Expression.Call(Method(nameof(Unknown)), X), options, true);
        AssertFold(Expression.Call(Method(nameof(Checked)), Expression.Call(Method(nameof(Unknown)), X)), options, true);
        AssertFold(Expression.Call(Calculator_Instance_Shift(), typeof(Calculator).GetMethod(nameof(Calculator.Shift))!, X), options, true);
    }

    /// <summary>The aggressive mode drops assignments: the written variable keeps its value.</summary>
    [TestMethod]
    public void AggressiveNaN_DropsAssignments()
    {
        ParameterExpression local = Expression.Variable(typeof(double), "v");
        Expression source = Expression.Block(typeof(double), [local], Expression.Assign(local, Expression.Constant(1.0)),
            Expression.Add(Expression.Add(NaN, Expression.Assign(local, X)), Expression.Constant(0.0)), local);
        Expression simplified = new ExpressionSimplifier { Options = Mode(ExpressionNaNFoldingMode.Aggressive) }.Simplify(source);
        Assert.AreEqual(1.0, Expression.Lambda<Func<double, double>>(simplified, X).Compile()(5.0));
        Assert.AreEqual(5.0, Expression.Lambda<Func<double, double>>(source, X).Compile()(5.0));
        AssertFold(Expression.Assign(W, X), Mode(ExpressionNaNFoldingMode.Aggressive), true);
    }

    /// <summary>The aggressive mode drops unknown code: an unknown call, an unknown getter, an invocation of a delegate.</summary>
    [TestMethod]
    public void AggressiveNaN_DropsUnknownCode()
    {
        Func<double, double> function = value =>
        {
            Called("delegate");
            return value;
        };
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Aggressive);
        AssertFold(Expression.Invoke(Expression.Constant(function), X), options, true);
        AssertFold(Expression.Call(Method(nameof(Unknown)), Expression.Call(Method(nameof(Unknown)), X)), options, true);
    }

    /// <summary>The aggressive mode drops throwing operands: a throw, an integral division, a checked conversion.</summary>
    [TestMethod]
    public void AggressiveNaN_DropsThrowingOperands()
    {
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Aggressive);
        AssertFold(Expression.Throw(Expression.New(typeof(InvalidOperationException)), typeof(double)), options, true);
        AssertFold(Expression.Convert(Expression.Divide(Expression.Constant(10), I), typeof(double)), options, true);
        AssertFold(Expression.Convert(Expression.ConvertChecked(Expression.Multiply(X, Expression.Constant(1e12)), typeof(int)), typeof(double)), options, true);
    }

    /// <summary>
    /// The aggressive mode overrides every exception category, with <see cref="ExpressionSimplifierOptions.ExceptionPreservation"/>
    /// at <see cref="ExpressionExceptionPreservation.All"/> and the verified trust policy: arithmetic, runtime and user-code
    /// exceptions all disappear with the absorbed operand.
    /// </summary>
    [TestMethod]
    public void AggressiveNaN_OverridesAllExceptionPreservation()
    {
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Aggressive);
        Assert.AreEqual(ExpressionExceptionPreservation.All, options.ExceptionPreservation);
        AssertFold(Expression.Convert(Expression.Divide(Expression.Constant(10), I), typeof(double)), options, true);
        AssertFold(Expression.Call(C, typeof(Calculator).GetMethod(nameof(Calculator.Shift))!, X), options, true);
        AssertFold(Expression.Call(Method(nameof(Checked)), X), options, true);
    }

    /// <summary>The aggressive mode drops allocations, without aggressive simplification.</summary>
    [TestMethod]
    public void AggressiveNaN_DropsAllocations()
    {
        ExpressionSimplifierOptions options = Mode(ExpressionNaNFoldingMode.Aggressive);
        Assert.IsFalse(options.AggressiveSimplification);
        AssertFold(Expression.Convert(Expression.ArrayLength(Expression.NewArrayBounds(typeof(double), I)), typeof(double)), options, true);
        AssertFold(Expression.Unbox(Expression.Call(Method(nameof(Boxed)), X), typeof(double)), options, true);
    }

    /// <summary>
    /// The permission matrix of the mission (§10), with the other axes at their conservative values: the expected drop of each
    /// family under each mode, checked by evaluation.
    /// </summary>
    [TestMethod]
    public void Matrix_FoldsExactlyWhatEachModeAllows()
    {
        MethodInfo sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;
        Expression clock = Expression.Convert(Expression.Call(typeof(System.Diagnostics.Stopwatch).GetMethod(nameof(System.Diagnostics.Stopwatch.GetTimestamp))!), typeof(double));
        var rows = new (string Name, Expression Operand, bool Conservative, bool Mathematical)[]
        {
            ("constant", Expression.Constant(3.0), true, true),
            ("parameter", X, true, true),
            ("inert arithmetic", Expression.Power(Expression.Add(X, X), X), true, true),
            ("widening conversion", Expression.Convert(I, typeof(double)), true, true),
            ("pure total function", Expression.Call(sin, X), true, true),
            ("nondeterministic read", clock, true, true),
            ("trusted partial function", Expression.Call(typeof(Math).GetMethod(nameof(Math.Round), [typeof(double), typeof(int)])!, X, I), false, true),
            ("declared throwing function (verified)", Expression.Call(Method(nameof(Checked)), X), false, false),
            ("unknown function", Expression.Call(Method(nameof(Unknown)), X), false, false),
            ("observable assignment", Expression.Assign(W, X), false, false),
            ("argument observable", Expression.Call(sin, Expression.Assign(W, X)), false, false),
            ("argument exception", Expression.Call(sin, Expression.Convert(Expression.Divide(Expression.Constant(10), I), typeof(double))), false, false),
            ("allocation", Expression.Convert(Expression.ArrayLength(Expression.NewArrayInit(typeof(double), X)), typeof(double)), false, false),
        };
        foreach ((string name, Expression operand, bool conservative, bool mathematical) in rows)
        {
            AssertFold(operand, Mode(ExpressionNaNFoldingMode.Conservative), conservative);
            AssertFold(operand, Mode(ExpressionNaNFoldingMode.Mathematical), mathematical);
            AssertFold(operand, Mode(ExpressionNaNFoldingMode.Aggressive), true);
        }
    }
}
