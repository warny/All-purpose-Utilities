using System;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission M2 — FACTORING-COMPLETENESS, phase B (<c>docs/expressions/SimplifierFlatten.md</c> §43): an integer power of a factorable call
/// is a multiplicity of its base for the global factoring, as an integer power of a parameter is, so <c>Sin(x) ** 2 + Sin(x)</c> shares
/// <c>Sin(x)</c>. The identity <c>sin² + cos² = 1</c>, the exponents that are not integers in <c>[2, 2^53]</c> and the calls that are not
/// factorable keep the historical result. Every result is a fixed point and evaluates like its source.
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierAtomicBaseMultiplicityTests
{
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression[] Variables = [X, A, B];
    private static readonly MethodInfo Sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;
    private static readonly MethodInfo Cos = typeof(Math).GetMethod(nameof(Math.Cos), [typeof(double)])!;

    /// <summary>A static method the global factoring does not know: its calls are never factorable.</summary>
    /// <param name="value">The argument.</param>
    /// <returns>Its square root.</returns>
    public static double Unknown(double value) => Math.Sqrt(value);

    /// <summary>A constant of <see cref="double"/>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>The power <paramref name="base"/> ** <paramref name="exponent"/>.</summary>
    /// <param name="base">The base.</param>
    /// <param name="exponent">The constant exponent.</param>
    /// <returns>The power.</returns>
    private static Expression Pow(Expression @base, double exponent) => Expression.Power(@base, K(exponent));

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The simplified expression.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>The text of the historical result (the switch on).</summary>
    /// <param name="source">The source.</param>
    /// <returns>The text.</returns>
    private static string Historical(Expression source)
    {
        ExpressionSimplifier.AtomicBaseMultiplicityDisabled = true;
        try
        {
            return Text(S(source));
        }
        finally
        {
            ExpressionSimplifier.AtomicBaseMultiplicityDisabled = false;
        }
    }

    /// <summary>
    /// Asserts that one call gives <paramref name="expected"/>, a structural fixed point, which evaluates like the source within a relative
    /// 1e-12 (a power rebuilt as a product of powers is within the reassociation latitude of the symbolic contract).
    /// </summary>
    /// <param name="source">The source over <see cref="Variables"/>.</param>
    /// <param name="expected">The expected text.</param>
    private static void AssertOneCall(Expression source, string expected)
    {
        Expression once = S(source);
        Assert.AreEqual(expected, Text(once), Text(source));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), $"Not a fixed point: {Text(once)}");
        Func<double, double, double, double> left = Expression.Lambda<Func<double, double, double, double>>(source, Variables).Compile();
        Func<double, double, double, double> right = Expression.Lambda<Func<double, double, double, double>>(once, Variables).Compile();
        foreach ((double x, double a, double b) in new[] { (0.3, 2.0, -1.5), (-1.2, 0.5, 3.0), (2.9, -4.0, 0.25) })
        {
            double expectedValue = left(x, a, b), actual = right(x, a, b);
            Assert.IsTrue(Math.Abs(expectedValue - actual) <= 1e-12 * Math.Max(1, Math.Abs(expectedValue)), $"{Text(source)}: {expectedValue} vs {actual}");
        }
    }

    /// <summary>The powers of a call share the call, of the smallest multiplicity, with a coefficient or a parameter alongside.</summary>
    [TestMethod]
    public void PowersOfACall_ShareTheCall()
    {
        Expression sin = Expression.Call(Sin, X);
        AssertOneCall(Expression.Add(Pow(sin, 2), sin), "(1 + Math.Sin(x)) * Math.Sin(x)");
        AssertOneCall(Expression.Subtract(Pow(sin, 2), sin), "(-1 + Math.Sin(x)) * Math.Sin(x)");
        AssertOneCall(Expression.Add(Pow(sin, 3), Pow(sin, 2)), "(1 + Math.Sin(x)) * (Math.Sin(x) ** 2)");
        AssertOneCall(Expression.Add(Expression.Add(Expression.Multiply(Pow(sin, 2), A), Expression.Multiply(Pow(sin, 3), B)), sin), "(1 + ((a + (b * Math.Sin(x))) * Math.Sin(x))) * Math.Sin(x)");
        AssertOneCall(Expression.Add(Expression.Multiply(X, Pow(sin, 2)), Expression.Multiply(X, sin)), "x * ((1 + Math.Sin(x)) * Math.Sin(x))");
    }

    /// <summary>The switch restores the historical results.</summary>
    [TestMethod]
    public void Switch_RestoresTheHistoricalResult()
    {
        Expression sin = Expression.Call(Sin, X);
        Assert.AreEqual("(Math.Sin(x) ** 2) + Math.Sin(x)", Historical(Expression.Add(Pow(sin, 2), sin)));
        Assert.AreEqual("(Math.Sin(x) ** 2) + (Math.Sin(x) ** 3)", Historical(Expression.Add(Pow(sin, 3), Pow(sin, 2))));
    }

    /// <summary>
    /// A chain holding the squares of a sine and of a cosine stays refused: the identity <c>sin² + cos² = 1</c> applies level by level,
    /// alone or with another term.
    /// </summary>
    [TestMethod]
    public void SineAndCosineSquares_KeepTheIdentity()
    {
        // The identity rule (AdditionOfCos2andSin2Number) reads the functions of the INumber type: double.Sin and double.Cos.
        MethodInfo doubleSin = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!, doubleCos = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;
        Expression sin = Expression.Call(doubleSin, X), cos = Expression.Call(doubleCos, X);
        Assert.AreEqual("1", Text(S(Expression.Add(Pow(sin, 2), Pow(cos, 2)))));
        Expression withTerm = Expression.Add(Expression.Add(Pow(sin, 2), Pow(cos, 2)), A);
        Assert.AreEqual(Historical(withTerm), Text(S(withTerm)));
        Expression withPower = Expression.Add(Expression.Add(Pow(sin, 2), Pow(cos, 2)), Pow(sin, 3));
        Assert.AreEqual(Historical(withPower), Text(S(withPower)));

        // The squares of Math.Sin and Math.Cos are refused alike (any sine and cosine squares, whatever the type that declares them).
        Expression mathSquares = Expression.Add(Pow(Expression.Call(Sin, X), 2), Pow(Expression.Call(Cos, X), 2));
        Assert.AreEqual(Historical(mathSquares), Text(S(mathSquares)));
    }

    /// <summary>
    /// An exponent that is not an integer of <c>[2, 2^53]</c> and a call the global factoring does not know keep the historical result; 2^53
    /// itself is factored exactly (the residue keeps 2^53 - 1).
    /// </summary>
    [TestMethod]
    public void OutsideTheDomain_NothingChanges()
    {
        Expression sin = Expression.Call(Sin, X);
        foreach (double exponent in new[] { 2.5, -2.0, 9007199254740994.0 })
        {
            Expression source = Expression.Add(Pow(sin, exponent), sin);
            Assert.AreEqual(Historical(source), Text(S(source)), exponent.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Expression unknown = Expression.Call(typeof(ExpressionSimplifierAtomicBaseMultiplicityTests).GetMethod(nameof(Unknown))!, X);
        Expression unknownSource = Expression.Add(Pow(unknown, 2), unknown);
        Assert.AreEqual(Historical(unknownSource), Text(S(unknownSource)));

        Expression exact = S(Expression.Add(Pow(sin, 9007199254740992.0), sin));
        Assert.AreEqual("(1 + (Math.Sin(x) ** 9007199254740991)) * Math.Sin(x)", Text(exact));
    }

    /// <summary>
    /// An extension node the engine never reads: the operation holding it can reach user code (category <c>OpaqueNode</c>), so every
    /// mechanism guarded by <c>UserCodeReachable</c> stays off in it.
    /// </summary>
    private sealed class OpaqueNode : Expression
    {
        /// <inheritdoc />
        public override ExpressionType NodeType => ExpressionType.Extension;

        /// <inheritdoc />
        public override Type Type => typeof(double);

        /// <inheritdoc />
        public override bool CanReduce => false;
    }

    /// <summary>Calls the private <c>IsAtomicBase</c> of the engine.</summary>
    /// <param name="expression">A factor.</param>
    /// <returns>Whether it is an atomic base.</returns>
    private static bool IsAtomicBase(Expression expression)
        => (bool)typeof(ExpressionSimplifier).GetMethod("IsAtomicBase", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [expression])!;

    /// <summary>
    /// The gates of an atomic base: never while user code is reachable in the operation (an extension node beside the powers keeps the
    /// historical result), only an inert call of a runtime method or an inert sum. Each gate is checked on its own: the call of a user
    /// method and a call whose argument assigns are not bases, though the operation guard already refuses the first.
    /// </summary>
    [TestMethod]
    public void Gates_RefuseUserCodeEffectsAndForeignMethods()
    {
        Expression sin = Expression.Call(Sin, X);
        Expression withNode = Expression.Add(Expression.Add(Pow(sin, 2), sin), new OpaqueNode());
        Assert.AreEqual(Historical(withNode), Text(S(withNode)));
        Assert.AreNotEqual(Historical(Expression.Add(Expression.Add(Pow(sin, 2), sin), A)), Text(S(Expression.Add(Expression.Add(Pow(sin, 2), sin), A))));

        Assert.IsTrue(IsAtomicBase(sin));
        Assert.IsTrue(IsAtomicBase(Expression.Add(X, A)));
        Assert.IsFalse(IsAtomicBase(Expression.Call(typeof(ExpressionSimplifierAtomicBaseMultiplicityTests).GetMethod(nameof(Unknown))!, X)), "a user method is a base");
        Assert.IsFalse(IsAtomicBase(Expression.Call(Sin, Expression.Assign(B, X))), "a call whose argument assigns is a base");
    }

    /// <summary>
    /// A factorable power of a call counts as the one call a factorable term may hold: <c>Sin(x)**2 * Sin(a) + Sin(x)</c> (two calls in a
    /// term) keeps the historical result. The power must be of an exponent of at least 2 (called directly: the levels fold
    /// <c>Sin(x)**1</c> and <c>Sin(x)**0</c> before the global factoring reads them).
    /// </summary>
    [TestMethod]
    public void CallPowers_CountAsOneCallOfAnExponentOfAtLeastTwo()
    {
        Expression sin = Expression.Call(Sin, X);
        Expression twoCalls = Expression.Add(Expression.Multiply(Pow(sin, 2), Expression.Call(Sin, A)), sin);
        Assert.AreEqual(Historical(twoCalls), Text(S(twoCalls)));

        MethodInfo admit = typeof(ExpressionSimplifier).GetMethod("IsFactorableCallPower", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool Admit(double exponent)
        {
            var power = (BinaryExpression)Pow(sin, exponent);
            return (bool)admit.Invoke(null, [power, (MethodCallExpression)sin, (ConstantExpression)power.Right, typeof(double), 0])!;
        }

        Assert.IsTrue(Admit(2));
        Assert.IsFalse(Admit(1), "the exponent 1 was admitted");
        Assert.IsFalse(Admit(0), "the exponent 0 was admitted");
    }
}