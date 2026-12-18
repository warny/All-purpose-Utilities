using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Pins the simplification of purely numeric additive chains whose canonical form is <c>(0 - a) + R</c> (roadmap S5
/// P16) and bounds its comparer work. Re-simplifying such a form rewrites <c>0 - a</c> to <c>-a</c>, then
/// <c>-a + R</c> to <c>R - a</c> through <c>AdditionWithNegate</c>, which compared <c>a</c> with <c>R</c> (simplifying
/// both) and then prepared both again; that doubled the work at every term. The characterization tests (simplified
/// trees, subclass hooks, user calls and exceptions) were measured on the pre-P16 baseline (<c>9b4bc462</c>) and pass
/// unchanged on it; the work-bound tests fail on it.
/// </summary>
[TestClass]
public class ExpressionSimplifierNumericChainGrowthTests
{
    /// <summary>Returns the product of two values for a custom-operator expression.</summary>
    /// <param name="left">The left value.</param>
    /// <param name="right">The right value.</param>
    /// <returns>The product.</returns>
    public static double CustomMultiply(double left, double right) => left * right;

    /// <summary>The custom multiplication operator.</summary>
    private static readonly MethodInfo CustomMultiplyMethod = typeof(ExpressionSimplifierNumericChainGrowthTests).GetMethod(nameof(CustomMultiply))!;

    /// <summary>Marker exception thrown by a <see cref="LoggingConstant"/>.</summary>
    private sealed class LoggingConstantException : Exception
    {
        /// <summary>Initializes the exception.</summary>
        /// <param name="message">The message identifying the throwing call.</param>
        public LoggingConstantException(string message) : base(message) { }
    }

    /// <summary>
    /// An opaque constant whose <see cref="Equals(object?)"/> appends <c>self~other</c> to a shared log, runs an
    /// optional callback, throws when the shared log reaches a chosen length, and otherwise answers with reference
    /// equality.
    /// </summary>
    private sealed class LoggingConstant
    {
        /// <summary>The shared call log.</summary>
        private readonly List<string> _log;

        /// <summary>The 1-based shared call number that throws, or 0.</summary>
        private readonly int _throwAt;

        /// <summary>A callback run by every <see cref="Equals(object?)"/> call, or <see langword="null"/>.</summary>
        private readonly Action? _callback;

        /// <summary>Initializes the constant.</summary>
        /// <param name="id">The identifier written to the log.</param>
        /// <param name="log">The shared call log.</param>
        /// <param name="throwAt">The 1-based shared call number that throws, or 0.</param>
        /// <param name="callback">A callback run by every call, or <see langword="null"/>.</param>
        public LoggingConstant(string id, List<string> log, int throwAt = 0, Action? callback = null)
        {
            Id = id;
            _log = log;
            _throwAt = throwAt;
            _callback = callback;
        }

        /// <summary>Gets the identifier written to the log.</summary>
        public string Id { get; }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            _log.Add(Id + "~" + ((obj as LoggingConstant)?.Id ?? "?"));
            _callback?.Invoke();
            if (_log.Count == _throwAt) throw new LoggingConstantException(Id + "#" + _log.Count);
            return ReferenceEquals(this, obj);
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 17;
    }

    /// <summary>A subclass counting its preparation and finalization hooks, without changing their results.</summary>
    private sealed class CountingSimplifier : ExpressionSimplifier
    {
        /// <summary>Gets the number of <c>PrepareExpression</c> calls.</summary>
        public int PrepareCount { get; private set; }

        /// <summary>Gets the number of <c>FinalizeExpression</c> calls.</summary>
        public int FinalizeCount { get; private set; }

        /// <inheritdoc/>
        protected override Expression PrepareExpression(Expression e)
        {
            PrepareCount++;
            return base.PrepareExpression(e);
        }

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters)
        {
            FinalizeCount++;
            return base.FinalizeExpression(e, parameters);
        }
    }

    /// <summary>Creates <paramref name="n"/> parameters <c>x0..x(n-1)</c> of type <paramref name="type"/>.</summary>
    /// <param name="n">The number of parameters.</param>
    /// <param name="type">The parameter type.</param>
    /// <returns>The parameters.</returns>
    private static ParameterExpression[] Parameters(int n, Type type)
        => Enumerable.Range(0, n).Select(i => Expression.Parameter(type, "x" + i)).ToArray();

    /// <summary>Builds the constant <paramref name="value"/> of type <paramref name="type"/>.</summary>
    /// <param name="value">The value.</param>
    /// <param name="type">The constant type.</param>
    /// <returns>The constant.</returns>
    private static Expression Constant(double value, Type type)
        => Expression.Constant(Convert.ChangeType(value, type, CultureInfo.InvariantCulture), type);

    /// <summary>Builds the terms <c>100*x0, x1*3, 4*x2, x3*5, ...</c> (the order of the factors alternates).</summary>
    /// <param name="xs">The parameters.</param>
    /// <returns>The terms.</returns>
    private static Expression[] Terms(ParameterExpression[] xs)
    {
        Type type = xs[0].Type;
        var terms = new Expression[xs.Length];
        terms[0] = Expression.Multiply(Constant(100, type), xs[0]);
        for (int i = 1; i < xs.Length; i++)
        {
            terms[i] = i % 2 == 0
                ? Expression.Multiply(Constant(i + 2, type), xs[i])
                : Expression.Multiply(xs[i], Constant(i + 2, type));
        }

        return terms;
    }

    /// <summary>Combines <paramref name="items"/> left-associatively with <paramref name="combine"/>.</summary>
    /// <param name="items">The operands.</param>
    /// <param name="combine">The binary factory.</param>
    /// <returns>The chain.</returns>
    private static Expression Chain(IEnumerable<Expression> items, Func<Expression, Expression, BinaryExpression> combine)
        => items.Aggregate((accumulator, item) => combine(accumulator, item));

    /// <summary>
    /// The P16 chain <c>100*x0 - x1*3 - 4*x2 - ...</c>: its first term sorts last, so the canonical form is
    /// <c>(0 - 3*x1) + ((0 - 4*x2) + (... + 100*x0))</c>.
    /// </summary>
    /// <param name="n">The number of terms.</param>
    /// <param name="type">The numeric type.</param>
    /// <returns>The chain.</returns>
    private static Expression TailSortedChain(int n, Type? type = null)
        => Chain(Terms(Parameters(n, type ?? typeof(double))), Expression.Subtract);

    /// <summary>Simplifies <paramref name="expression"/> with a new built-in simplifier and returns its text.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The simplified expression's text.</returns>
    private static string Simplified(Expression expression) => Text(new ExpressionSimplifier().Simplify(expression));

    /// <summary>
    /// Simplifies under the historical comparison policy (<see cref="HistoricalComparisonPolicy"/>, mission OCE-I: the simplification
    /// the public comparer runs) and formats the result like <see cref="Simplified"/>.
    /// </summary>
    /// <param name="expression">The expression to simplify.</param>
    /// <returns>The simplified expression, formatted.</returns>
    private static string HistoricalSimplified(Expression expression) => Text(HistoricalComparisonPolicy.Simplify(expression));

    /// <summary>Formats a simplified expression with the invariant culture.</summary>
    /// <param name="result">The simplified expression.</param>
    /// <returns>Its text.</returns>
    private static string Text(Expression result)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            return result.ToString();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    /// <summary>Counts the comparer simplifications of one public simplification, through the diagnostic capture.</summary>
    /// <param name="source">The expression to simplify.</param>
    /// <returns>The number of comparer-triggered simplifications.</returns>
    /// <param name="historical">Whether the simplification runs under the historical comparison policy (<see cref="HistoricalComparisonPolicy"/>).</param>
    private static int CountComparerSimplifications(Expression source, bool historical = false)
    {
        ExpressionComparer.BeginDiagnosticCapture();
        try
        {
            Run();
        }
        finally
        {
            ExpressionComparer.EndDiagnosticCapture();
        }

        ExpressionComparer.BeginDiagnosticCapture();
        Run();
        return ExpressionComparer.EndDiagnosticCapture().Count;

        void Run()
        {
            if (historical) HistoricalComparisonPolicy.Simplify(source);
            else new ExpressionSimplifier().Simplify(source);
        }
    }

    /// <summary>Returns the innermost exception thrown by <paramref name="action"/>, or <see langword="null"/>.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The innermost exception, or <see langword="null"/> when nothing is thrown.</returns>
    private static Exception? Innermost(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception exception)
        {
            while (exception.InnerException is not null) exception = exception.InnerException;
            return exception;
        }
    }

    /// <summary>Returns a short stable digest of <paramref name="text"/>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The first 16 hexadecimal digits of its SHA-256 digest.</returns>
    private static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    // ------------------------------------------------------------------------------------------
    // Characterization: simplified trees (measured on 9b4bc462)
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// The first term sorted last: the canonical form is the chain of negative groups ending with it (historical engine); under
    /// the dual convention (mission DUAL, §29) each negative group is the product of the negated coefficient, in the same order.
    /// </summary>
    /// <param name="n">The number of terms.</param>
    /// <param name="expected">The simplified tree of the historical engine (<c>faad13a2</c>).</param>
    /// <param name="expectedDual">The simplified tree under the dual convention.</param>
    [TestMethod]
    [DataRow(2, "((0 - (3 * x1)) + (100 * x0))", "((-3 * x1) + (100 * x0))")]
    [DataRow(4, "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + (100 * x0))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + (100 * x0))))")]
    [DataRow(6, "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + ((0 - (7 * x5)) + (100 * x0))))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + ((-7 * x5) + (100 * x0))))))")]
    [DataRow(9, "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + ((0 - (7 * x5)) + ((0 - (8 * x6)) + ((0 - (9 * x7)) + ((0 - (10 * x8)) + (100 * x0)))))))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + ((-7 * x5) + ((-8 * x6) + ((-9 * x7) + ((-10 * x8) + (100 * x0)))))))))")]
    public void TailSortedChain_SimplifiedForm(int n, string expected, string expectedDual)
    {
        Assert.AreEqual(expected, HistoricalSignConvention.Run(() => Simplified(TailSortedChain(n))));
        Assert.AreEqual(expectedDual, Simplified(TailSortedChain(n)));
    }

    /// <summary>
    /// The shapes around the P16 chain: first term sorted first (negated head), source terms in reverse order,
    /// right-associated source, pure addition, equal and permuted coefficients, a lambda binding every parameter.
    /// </summary>
    /// <remarks>
    /// Since mission C3c these chains are factorable chains, simplified at once: the reversed and the right-associated sources
    /// give the canonical form of the left-associated one, the equal coefficients are factored out as a canonical product, and
    /// the two terms of <c>x3</c> of the negated lambda merge into <c>-7 * x3</c>. Since the C3c consistency fix
    /// (<c>docs/expressions/SimplifierFlatten.md</c> §21.3) <c>-7 * x3</c> and <c>-(7 * x5)</c> share the coefficient <c>7</c>,
    /// which the global factoring compares by magnitude: <c>0 - (7 * (x3 + x5))</c>. Every form is a fixed point. Under the dual
    /// convention (mission DUAL, §29) the sign of a product with a coefficient is carried by the coefficient (<c>-3 * x1</c>), in
    /// the order of the magnitudes, so the negated head no longer leaves a sum whose terms are all subtracted, and gives the flat
    /// sum; every form is still a fixed point.
    /// </remarks>
    /// <param name="shape">The shape.</param>
    /// <param name="expected">The simplified tree of the historical engine (<c>faad13a2</c>).</param>
    /// <param name="expectedDual">The simplified tree under the dual convention.</param>
    [TestMethod]
    [DataRow("negatedHead", "-((3 * x1) + ((4 * x2) + ((5 * x3) + ((6 * x4) + ((7 * x5) + ((8 * x6) + (100 * x0)))))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + ((-7 * x5) + ((-8 * x6) + (-100 * x0)))))))")]
    [DataRow("reversed", "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + ((0 - (7 * x5)) + ((0 - (8 * x6)) + (100 * x0)))))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + ((-7 * x5) + ((-8 * x6) + (100 * x0)))))))")]
    [DataRow("rightAssociated", "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + ((0 - (7 * x5)) + ((0 - (8 * x6)) + (100 * x0)))))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + ((-7 * x5) + ((-8 * x6) + (100 * x0)))))))")]
    [DataRow("addition", "((3 * x1) + ((4 * x2) + ((5 * x3) + ((6 * x4) + ((7 * x5) + ((8 * x6) + (100 * x0)))))))", "((3 * x1) + ((4 * x2) + ((5 * x3) + ((6 * x4) + ((7 * x5) + ((8 * x6) + (100 * x0)))))))")]
    [DataRow("equalCoefficients", "(3 * ((0 - x1) + ((0 - x2) + ((0 - x3) + ((0 - x4) + ((0 - x5) + ((0 - x6) + x0)))))))", "(3 * ((0 - x1) + ((0 - x2) + ((0 - x3) + ((0 - x4) + ((0 - x5) + ((0 - x6) + x0)))))))")]
    [DataRow("permutedCoefficients", "((2 * x0) + ((0 - (16 * x3)) + ((0 - (30 * x6)) + ((0 - (39 * x1)) + ((0 - (53 * x4)) + ((0 - (76 * x2)) + (0 - (90 * x5))))))))", "((2 * x0) + ((-16 * x3) + ((-30 * x6) + ((-39 * x1) + ((-53 * x4) + ((-76 * x2) + (-90 * x5)))))))")]
    [DataRow("lambda", "(x0, x1, x2, x3, x4, x5, x6) => ((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + ((0 - (7 * x5)) + ((0 - (8 * x6)) + (100 * x0)))))))", "(x0, x1, x2, x3, x4, x5, x6) => ((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + ((-7 * x5) + ((-8 * x6) + (100 * x0)))))))")]
    [DataRow("negatedInLambda", "(x0, x1, x2, x3, x4, x5, x6) => ((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (6 * x4)) + ((0 - (7 * (x3 + x5))) + ((0 - (8 * x6)) + (100 * x0))))))", "(x0, x1, x2, x3, x4, x5, x6) => ((-3 * x1) + ((-4 * x2) + ((-6 * x4) + ((-7 * (x3 + x5)) + ((-8 * x6) + (100 * x0))))))")]
    public void ChainShapes_SimplifiedForm(string shape, string expected, string expectedDual)
    {
        ParameterExpression[] xs = Parameters(7, typeof(double));
        Expression[] terms = Terms(xs);
        Expression source = shape switch
        {
            "negatedHead" => Chain(terms.Skip(1).Prepend(Expression.Negate(terms[0])), Expression.Subtract),
            "reversed" => Expression.Add(
                Chain(terms.Skip(1).Reverse().Skip(1).Prepend(Expression.Subtract(Expression.Constant(0.0), terms[^1])), Expression.Subtract),
                terms[0]),
            "rightAssociated" => Expression.Subtract(terms[0], terms.Skip(1).Reverse().Aggregate((accumulator, term) => Expression.Add(term, accumulator))),
            "addition" => Chain(terms, Expression.Add),
            "equalCoefficients" => Chain(xs.Select(x => (Expression)Expression.Multiply(Expression.Constant(3.0), x)), Expression.Subtract),
            "permutedCoefficients" => Chain(xs.Select((x, i) => (Expression)Expression.Multiply(Expression.Constant(2.0 + (i * 37 % 97)), x)), Expression.Subtract),
            "lambda" => Expression.Lambda(Chain(terms, Expression.Subtract), xs),
            "negatedInLambda" => Expression.Lambda(
                Expression.Add(Expression.Negate(Expression.Multiply(Expression.Constant(2.0), xs[3])), Chain(terms, Expression.Subtract)),
                xs),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        HistoricalSignConvention.Run(() =>
        {
            Assert.AreEqual(expected, Simplified(source));
            Expression historical = new ExpressionSimplifier().Simplify(source);
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(historical, new ExpressionSimplifier().Simplify(historical)), shape);
        });

        Assert.AreEqual(expectedDual, Simplified(source));
        Expression once = new ExpressionSimplifier().Simplify(source);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), shape);
    }

    /// <summary>
    /// Every order of the same four signed terms, in both associations: the digest of the 48 simplified trees. Since mission
    /// C3c every chain is simplified at once from its terms (a factorable chain), in its canonical form. The digest of the
    /// historical engine is that of <c>faad13a2</c>; the dual convention (mission DUAL) gives its own digest.
    /// </summary>
    [TestMethod]
    public void TermPermutations_SimplifiedForms()
    {
        ParameterExpression[] xs = Parameters(4, typeof(double));
        Expression[] terms = Terms(xs);
        List<string> Forms()
        {
            var forms = new List<string>();
            foreach (int[] order in Permutations([0, 1, 2, 3]))
            {
                Expression[] ordered = order.Select(i => terms[i]).ToArray();
                forms.Add(Simplified(Chain(ordered, Expression.Subtract)));
                forms.Add(Simplified(Expression.Subtract(ordered[0], ordered.Skip(1).Reverse().Aggregate((accumulator, term) => Expression.Subtract(term, accumulator)))));
            }

            return forms;
        }

        List<string> historical = HistoricalSignConvention.Run(Forms);
        Assert.AreEqual(48, historical.Count);
        Assert.AreEqual("CA6C37D46C52DC7D", Digest(string.Join("|", historical)));

        List<string> dual = Forms();
        Assert.AreEqual(48, dual.Count);
        Assert.AreEqual("4A5FD4D15CCF3AE6", Digest(string.Join("|", dual)));
    }

    /// <summary>Enumerates the permutations of <paramref name="items"/> in lexicographic order of positions.</summary>
    /// <param name="items">The items.</param>
    /// <returns>Every permutation.</returns>
    private static IEnumerable<int[]> Permutations(int[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }

        for (int i = 0; i < items.Length; i++)
        {
            int head = items[i];
            foreach (int[] rest in Permutations(items.Where((_, j) => j != i).ToArray()))
            {
                yield return rest.Prepend(head).ToArray();
            }
        }
    }

    /// <summary>
    /// Negated additions that cancel or factor, and ones that do not: the comparison of <c>AdditionWithNegate</c> and
    /// the factoring of the rewritten difference. Since mission C3c the factorable ones are simplified at once: the terms of
    /// <c>a</c> merge (<c>-7 * a</c>, <c>-9 * a</c>) and the subtracted terms follow the canonical order.
    /// </summary>
    /// <param name="shape">The shape.</param>
    /// <param name="expected">The simplified tree of the historical engine (<c>faad13a2</c>).</param>
    /// <param name="expectedDual">The simplified tree under the dual convention (mission DUAL: <c>-5 * b</c> carries its sign and
    /// is ordered by the magnitude of its coefficient).</param>
    [TestMethod]
    [DataRow("negatedLeftCancels", "0", "0")]
    [DataRow("negatedRightCancels", "0", "0")]
    // Mission C3d: the two chains hold distinct parameters of the same names, so nothing cancels; the reassociations now finish
    // their nodes, so the sum is one canonical chain instead of the unfinished reassociation the next call flattened. Since the
    // C3c consistency fix (SimplifierFlatten.md §21.3) the refused chain (a negated sum is not a factorable term) is factored at
    // its boundary, as the next call factored that canonical chain: each coefficient is held by two homonymous parameters.
    [DataRow("negatedChainCancels", "((3 * ((0 - x1) + x1)) + ((4 * ((0 - x2) + x2)) + ((5 * ((0 - x3) + x3)) + ((6 * ((0 - x4) + x4)) + (100 * ((0 - x0) + x0))))))", "((3 * ((0 - x1) + x1)) + ((4 * ((0 - x2) + x2)) + ((5 * ((0 - x3) + x3)) + ((6 * ((0 - x4) + x4)) + (100 * ((0 - x0) + x0))))))")]
    [DataRow("sumMinusPart", "a", "a")]
    [DataRow("differencePlusPart", "a", "a")]
    [DataRow("plusZero", "0", "0")]
    [DataRow("timesOne", "c", "c")]
    [DataRow("partiallyFactorable", "((-7 * a) + ((0 - (5 * b)) + (100 * c)))", "((-5 * b) + ((-7 * a) + (100 * c)))")]
    [DataRow("repeatedTerm", "((-9 * a) + (100 * c))", "((-9 * a) + (100 * c))")]
    [DataRow("notEqual", "((0 - a) + ((0 - c) + b))", "((0 - a) + ((0 - c) + b))")]
    public void NegatedAdditions_SimplifiedForm(string shape, string expected, string expectedDual)
    {
        ParameterExpression a = Expression.Parameter(typeof(double), "a");
        ParameterExpression b = Expression.Parameter(typeof(double), "b");
        ParameterExpression c = Expression.Parameter(typeof(double), "c");
        Expression three = Expression.Constant(3.0);
        Expression source = shape switch
        {
            "negatedLeftCancels" => Expression.Add(Expression.Negate(Expression.Multiply(three, a)), Expression.Multiply(a, three)),
            "negatedRightCancels" => Expression.Add(Expression.Subtract(a, b), Expression.Negate(Expression.Subtract(a, b))),
            "negatedChainCancels" => Expression.Add(Expression.Negate(TailSortedChain(5)), TailSortedChain(5)),
            "sumMinusPart" => Expression.Add(Expression.Negate(b), Expression.Add(a, b)),
            "differencePlusPart" => Expression.Add(Expression.Negate(Expression.Negate(b)), Expression.Subtract(a, b)),
            "plusZero" => Expression.Add(Expression.Negate(Expression.Add(a, Expression.Constant(0.0))), a),
            "timesOne" => Expression.Add(Expression.Negate(Expression.Multiply(a, Expression.Constant(1.0))), Expression.Add(a, c)),
            "partiallyFactorable" => Expression.Add(Expression.Negate(Expression.Multiply(Expression.Constant(4.0), a)),
                Expression.Subtract(Expression.Subtract(Expression.Multiply(Expression.Constant(100.0), c), Expression.Multiply(a, three)), Expression.Multiply(Expression.Constant(5.0), b))),
            "repeatedTerm" => Expression.Add(Expression.Negate(Expression.Multiply(three, a)),
                Expression.Subtract(Expression.Subtract(Expression.Multiply(Expression.Constant(100.0), c), Expression.Multiply(three, a)), Expression.Multiply(three, a))),
            "notEqual" => Expression.Add(Expression.Negate(a), Expression.Subtract(b, c)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        Assert.AreEqual(expected, HistoricalSignConvention.Run(() => Simplified(source)));
        Assert.AreEqual(expectedDual, Simplified(source));
        Expression once = new ExpressionSimplifier().Simplify(source);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), shape);
    }

    /// <summary>
    /// Repeated terms held by one shared reference and by structurally equal copies simplify to the same tree. Since mission
    /// C3c the repeated terms merge (<c>-12 * x1</c>, <c>-12 * x2</c>) and their common coefficient is factored out; since mission M2
    /// (phase D) the common divisor 4 of <c>-12</c> and <c>100</c> is factored out too.
    /// </summary>
    [TestMethod]
    public void RepeatedTerms_SharedReferencesAndCopies_SameForm()
    {
        ParameterExpression[] xs = Parameters(8, typeof(double));
        Expression[] shared = Terms(xs);
        Expression[] copies = Terms(xs);
        for (int i = 3; i < shared.Length; i++)
        {
            shared[i] = shared[i - 2];
            copies[i] = Expression.Multiply(((BinaryExpression)copies[i - 2]).Left, ((BinaryExpression)copies[i - 2]).Right);
        }

        // The historical results, without the common divisor of mission M2 (phase D).
        ExpressionSimplifier.CoefficientGcdDisabled = true;
        try
        {
            HistoricalSignConvention.Run(() =>
            {
                string historicalForm = Simplified(Chain(shared, Expression.Subtract));
                Assert.AreEqual("((0 - (12 * (x1 + x2))) + (100 * x0))", historicalForm);
                Assert.AreEqual(historicalForm, Simplified(Chain(copies, Expression.Subtract)));
            });

            string sharedForm = Simplified(Chain(shared, Expression.Subtract));
            Assert.AreEqual("((-12 * (x1 + x2)) + (100 * x0))", sharedForm);
            Assert.AreEqual(sharedForm, Simplified(Chain(copies, Expression.Subtract)));
        }
        finally
        {
            ExpressionSimplifier.CoefficientGcdDisabled = false;
        }

        // Mission M2 (D): the merged coefficients -12 and 100 have the divisor 4, which the whole chain gives up, under both conventions.
        foreach ((bool historical, string expected) in new[] { (true, "(4 * ((0 - (3 * (x1 + x2))) + (25 * x0)))"), (false, "(4 * ((-3 * (x1 + x2)) + (25 * x0)))") })
        {
            ExpressionSimplifier.DualSignConventionDisabled = historical;
            try
            {
                string form = Simplified(Chain(shared, Expression.Subtract));
                Assert.AreEqual(expected, form);
                Assert.AreEqual(form, Simplified(Chain(copies, Expression.Subtract)));
                Expression once = new ExpressionSimplifier().Simplify(Chain(shared, Expression.Subtract));
                Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, new ExpressionSimplifier().Simplify(once)), form);
            }
            finally
            {
                ExpressionSimplifier.DualSignConventionDisabled = false;
            }
        }
    }

    /// <summary>
    /// The P16 chain over every ordinary numeric type (the unsigned ones keep <c>0 - t</c>). Since ETC R1b (C-06) a decimal
    /// chain is not reassociated (decimal arithmetic may throw on overflow), so it keeps its source shape.
    /// </summary>
    /// <param name="typeName">The numeric type.</param>
    /// <param name="expected">The simplified tree of the historical engine (<c>faad13a2</c>).</param>
    /// <param name="expectedDual">The simplified tree under the dual convention (mission DUAL: unsigned and decimal coefficients are not admitted).</param>
    [TestMethod]
    [DataRow("Int32", "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + (100 * x0)))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + (100 * x0)))))")]
    [DataRow("Int64", "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + (100 * x0)))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + (100 * x0)))))")]
    [DataRow("UInt32", "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + (100 * x0)))))", "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + (100 * x0)))))")]
    [DataRow("Single", "((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + (100 * x0)))))", "((-3 * x1) + ((-4 * x2) + ((-5 * x3) + ((-6 * x4) + (100 * x0)))))")]
    [DataRow("Decimal", "(((((100 * x0) - (3 * x1)) - (4 * x2)) - (5 * x3)) - (6 * x4))", "(((((100 * x0) - (3 * x1)) - (4 * x2)) - (5 * x3)) - (6 * x4))")]
    public void TypedChains_SimplifiedForm(string typeName, string expected, string expectedDual)
    {
        Type type = Type.GetType("System." + typeName)!;
        Assert.AreEqual(expected, HistoricalSignConvention.Run(() => Simplified(TailSortedChain(5, type))));
        Assert.AreEqual(expectedDual, Simplified(TailSortedChain(5, type)));
    }

    /// <summary>
    /// Negated additions over non-finite, signed-zero and extreme constants: the comparison and the rewritten difference
    /// keep their IEEE-754 behavior. The decimal shape used to be rewritten (the rules reassociated additions that may
    /// overflow); since ETC R1b (C-06) its decimal operands are not inert, so it is returned with its source structure. Since
    /// mission C3c the two terms of <c>y</c> with an infinite coefficient merge as the binary factoring folds them
    /// (<c>-Infinity * y</c>, NaN for <c>y = 0</c> as the source).
    /// </summary>
    /// <param name="shape">The shape.</param>
    /// <param name="expected">The simplified tree of the historical engine (<c>faad13a2</c>), or the innermost exception type.</param>
    /// <param name="expectedDual">The same under the dual convention (mission DUAL: <c>-3 * z</c> carries its sign).</param>
    [TestMethod]
    // S5A-05 PR B: -(NaN) is now the folded NaN constant, so the two NaN terms are no longer cancelled as equal terms: the
    // result is NaN, the value of the source for every input (it was 0).
    [DataRow("nan", "NaN", "NaN")]
    [DataRow("infinity", "((-Infinity * y) + ((0 - (3 * z)) + (100 * x)))", "((-Infinity * y) + ((-3 * z) + (100 * x)))")]
    [DataRow("negativeZero", "((0 - (3 * z)) + (100 * x))", "((-3 * z) + (100 * x))")]
    [DataRow("decimalMax", "(-(79228162514264337593543950335 + x) + (((79228162514264337593543950335 + (79228162514264337593543950335 * x)) - (-7.25 * y)) - 79228162514264337593543950335))", "(-(79228162514264337593543950335 + x) + (((79228162514264337593543950335 + (79228162514264337593543950335 * x)) - (-7.25 * y)) - 79228162514264337593543950335))")]
    public void SpecialConstants_SimplifiedForm(string shape, string expected, string expectedDual)
    {
        Expression source;
        if (shape == "decimalMax")
        {
            ParameterExpression x = Expression.Parameter(typeof(decimal), "x");
            ParameterExpression y = Expression.Parameter(typeof(decimal), "y");
            Expression max = Expression.Constant(decimal.MaxValue);
            source = Expression.Add(Expression.Negate(Expression.Add(max, x)),
                Expression.Subtract(Expression.Subtract(Expression.Add(max, Expression.Multiply(max, x)), Expression.Multiply(Expression.Constant(-7.25m), y)), max));
        }
        else
        {
            double value = shape switch { "nan" => double.NaN, "infinity" => double.PositiveInfinity, _ => -0.0 };
            ParameterExpression x = Expression.Parameter(typeof(double), "x");
            ParameterExpression y = Expression.Parameter(typeof(double), "y");
            ParameterExpression z = Expression.Parameter(typeof(double), "z");
            Expression term = Expression.Multiply(Expression.Constant(value), y);
            source = Expression.Add(Expression.Negate(term),
                Expression.Subtract(Expression.Subtract(Expression.Multiply(Expression.Constant(100.0), x), Expression.Multiply(Expression.Constant(value), y)), Expression.Multiply(z, Expression.Constant(3.0))));
        }

        string Run()
        {
            string actual = "";
            Exception? exception = Innermost(() => actual = Simplified(source));
            return exception is null ? actual : exception.GetType().Name;
        }

        Assert.AreEqual(expected, HistoricalSignConvention.Run(Run));
        Assert.AreEqual(expectedDual, Run());
    }

    /// <summary>
    /// The P16 chain with a custom multiplication operator on every term: each term keeps its method. Since ETC R1b (C-06)
    /// a custom operator is user code, so the terms are no longer sorted: they keep their source order.
    /// </summary>
    [TestMethod]
    public void CustomOperatorChain_SimplifiedForm()
    {
        ParameterExpression[] xs = Parameters(6, typeof(double));
        Expression source = Chain(
            xs.Select((x, i) => (Expression)Expression.Multiply(Expression.Constant(i == 0 ? 100.0 : i + 2.0), x, CustomMultiplyMethod)),
            Expression.Subtract);

        Expression result = new ExpressionSimplifier().Simplify(source);

        Assert.AreEqual("((100 * x0) + ((0 - (3 * x1)) + ((0 - (4 * x2)) + ((0 - (5 * x3)) + ((0 - (6 * x4)) + (0 - (7 * x5)))))))", result.ToString());
        Assert.AreEqual(6, CountCustomMultiplications(result));
    }

    /// <summary>Counts the multiplications of <paramref name="expression"/> that use <see cref="CustomMultiply"/>.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The count.</returns>
    private static int CountCustomMultiplications(Expression expression) => expression switch
    {
        BinaryExpression binary => (binary.Method == CustomMultiplyMethod ? 1 : 0) + CountCustomMultiplications(binary.Left) + CountCustomMultiplications(binary.Right),
        UnaryExpression unary => CountCustomMultiplications(unary.Operand),
        _ => 0,
    };

    // ------------------------------------------------------------------------------------------
    // Characterization: subclasses, user code, exceptions, re-entrancy (measured on 9b4bc462)
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// A subclass observes every preparation and finalization of the historical path: its hooks run exactly as many times
    /// as before, and it builds the same trees as the historical engine. Mission DUAL: a derived simplifier keeps the historical
    /// additive canonicalization (<c>MergesMonomials</c>), so its trees are no longer those of the built-in type, which carries the
    /// signs of the products in their coefficients.
    /// </summary>
    /// <param name="n">The number of terms.</param>
    /// <param name="negatedTerm">Whether the chain is added to <c>-(2 * y)</c>, so that the subclass's own pass runs <c>AdditionWithNegate</c>.</param>
    /// <param name="expectedPrepare">The number of <c>PrepareExpression</c> calls.</param>
    /// <param name="expectedFinalize">The number of <c>FinalizeExpression</c> calls.</param>
    [TestMethod]
    [DataRow(4, false, 14, 13)]
    [DataRow(7, false, 26, 24)]
    [DataRow(4, true, 130, 129)]
    [DataRow(7, true, 982, 980)]
    public void Subclass_ObservesEveryPreparation(int n, bool negatedTerm, int expectedPrepare, int expectedFinalize)
    {
        var simplifier = new CountingSimplifier();
        Expression source = negatedTerm
            ? Expression.Add(Expression.Negate(Expression.Multiply(Expression.Constant(2.0), Expression.Parameter(typeof(double), "y"))), TailSortedChain(n))
            : TailSortedChain(n);

        string result = simplifier.Simplify(source).ToString();

        Assert.AreEqual(HistoricalSignConvention.Run(() => Simplified(source)), result);
        Assert.AreNotEqual(Simplified(source), result, "the built-in type carries the signs in the coefficients");
        Assert.AreEqual(expectedPrepare, simplifier.PrepareCount);
        Assert.AreEqual(expectedFinalize, simplifier.FinalizeCount);
    }

    /// <summary>
    /// Builds <c>-(3 * Id(negated)) + (100 * Id(values[0]) - 3 * Id(values[1]) - 4 * Id(values[2]) - ...)</c>: every term
    /// holds an opaque constant, so the factor comparisons reach the constants' own <see cref="object.Equals(object?)"/>.
    /// </summary>
    /// <param name="negated">The opaque value of the negated term.</param>
    /// <param name="values">The opaque values of the chain's terms.</param>
    /// <returns>The negated addition.</returns>
    private static Expression OpaqueNegatedAddition(object negated, object[] values)
    {
        static Expression Opaque(double coefficient, object value)
            => Expression.Multiply(Expression.Constant(coefficient), SafeOpaqueTerm.Carrier(value));
        Expression chain = Chain(values.Select((value, i) => Opaque(i == 0 ? 100 : i + 2, value)), Expression.Subtract);
        return Expression.Add(Expression.Negate(Opaque(3, negated)), chain);
    }

    /// <summary>Creates <paramref name="n"/> logging constants <c>c0..c(n-1)</c> sharing <paramref name="log"/>.</summary>
    /// <param name="n">The number of constants.</param>
    /// <param name="log">The shared call log.</param>
    /// <param name="throwAt">The 1-based shared call number that throws, or 0.</param>
    /// <returns>The constants.</returns>
    private static object[] LoggingConstants(int n, List<string> log, int throwAt = 0)
        => Enumerable.Range(0, n).Select(i => (object)new LoggingConstant("c" + i, log, throwAt)).ToArray();

    /// <summary>
    /// Opaque constants reached by the comparison of <c>AdditionWithNegate</c>: the sequence of their own
    /// <see cref="object.Equals(object?)"/> calls and the simplified tree.
    /// </summary>
    /// <param name="n">The number of chain terms.</param>
    /// <param name="sameValue">Whether the negated term holds the value of the chain's second term.</param>
    /// <param name="expectedDigest">The digest of the call log and the simplified tree.</param>
    /// <param name="expectedCalls">The number of calls.</param>
    [TestMethod]
    [DataRow(3, false, "7CA167CBDAAE6DE0", 23)]
    [DataRow(5, false, "7F5D265CD4120525", 563)]
    [DataRow(5, true, "67AB880A10CAF173", 563)]
    public void OpaqueNegatedAddition_UserCallsAndForm(int n, bool sameValue, string expectedDigest, int expectedCalls)
    {
        var log = new List<string>();
        object[] values = LoggingConstants(n, log);
        object negated = sameValue ? values[1] : new LoggingConstant("m", log);

        string result = HistoricalSimplified(OpaqueNegatedAddition(negated, values));

        Assert.AreEqual(expectedCalls, log.Count);
        Assert.AreEqual(expectedDigest, Digest(string.Join(";", log) + "|" + result));

        // Mission OCE-I: the public simplification compares the opaque constants by reference and calls nothing; the negated term
        // still merges with the chain term holding the same value (one object), never with one holding another object.
        log.Clear();
        string algebraic = Simplified(OpaqueNegatedAddition(negated, values));
        Assert.AreEqual(0, log.Count);
        Assert.AreEqual(n + (sameValue ? 0 : 1), algebraic.Split("Truncate").Length - 1, algebraic);
    }

    /// <summary>A constant throwing at its k-th <see cref="object.Equals(object?)"/> call: same call, same exception.</summary>
    /// <param name="throwAt">The throwing call.</param>
    /// <param name="expectedMessage">The message of the propagated exception, or <c>none</c>.</param>
    /// <param name="expectedCalls">The number of calls made.</param>
    [TestMethod]
    [DataRow(1, "c0#1", 1)]
    [DataRow(3, "c0#3", 3)]
    [DataRow(40, "c0#40", 40)]
    [DataRow(400, "c0#400", 400)]
    public void OpaqueNegatedAddition_ThrowingEquals(int throwAt, string expectedMessage, int expectedCalls)
    {
        var log = new List<string>();
        var negated = new LoggingConstant("m", log, throwAt);

        Exception? exception = Innermost(() => HistoricalSimplified(OpaqueNegatedAddition(negated, LoggingConstants(5, log, throwAt))));

        Assert.AreEqual(expectedMessage, exception is LoggingConstantException ? exception.Message : exception?.GetType().Name ?? "none");
        Assert.AreEqual(expectedCalls, log.Count);

        // Mission OCE-I: the public simplification never calls the throwing equality: nothing is thrown, nothing is swallowed.
        log.Clear();
        Assert.IsNull(Innermost(() => Simplified(OpaqueNegatedAddition(new LoggingConstant("m", log, throwAt), LoggingConstants(5, log, throwAt)))));
        Assert.AreEqual(0, log.Count);
    }

    /// <summary>
    /// A constant whose <see cref="object.Equals(object?)"/> re-enters the public simplifier on a P16 chain and the public
    /// comparer: the outer calls, the re-entrant results and the simplified tree are unchanged.
    /// </summary>
    [TestMethod]
    public void OpaqueNegatedAddition_ReentrantEquals()
    {
        var log = new List<string>();
        var inner = new List<string>();
        bool historicalNested = true;
        Action reenter = () =>
        {
            inner.Add(historicalNested ? HistoricalSimplified(TailSortedChain(5)) : Simplified(TailSortedChain(5)));
            inner.Add(ExpressionComparer.Default.Equals(TailSortedChain(4), TailSortedChain(4)).ToString());
        };
        var negated = new LoggingConstant("m", log, callback: reenter);

        string result = HistoricalSimplified(OpaqueNegatedAddition(negated, LoggingConstants(5, log)));

        Assert.AreEqual(563, log.Count);
        Assert.AreEqual("42C1BCB906E80466", Digest(string.Join(";", log) + "|" + string.Join(";", inner) + "|" + result));

        // Mission OCE-I (§12.2 of the record): a public simplification started from user code during a historical operation is
        // algebraic, so it returns the form of an outermost public simplification (the dual one), not the historical one; the
        // enclosing operation keeps its calls and its tree, and the re-entrant public comparison its answer.
        int reentrantCalls = inner.Count;
        log.Clear();
        inner.Clear();
        historicalNested = false;
        string again = HistoricalSimplified(OpaqueNegatedAddition(new LoggingConstant("m", log, callback: reenter), LoggingConstants(5, log)));
        Assert.AreEqual(563, log.Count);
        Assert.AreEqual(result, again);
        Assert.AreEqual(reentrantCalls, inner.Count);
        for (int i = 0; i < inner.Count; i += 2)
        {
            Assert.AreEqual(Simplified(TailSortedChain(5)), inner[i]);
            Assert.AreEqual("True", inner[i + 1]);
        }
    }

    /// <summary>The P9 strict keys of rebuilt P16 chains: equal for the same structure, distinct otherwise.</summary>
    [TestMethod]
    public void ComparisonMemoKeys_StructurallyIdenticalAndDistinctChains()
    {
        Expression first = TailSortedChain(6);
        ParameterExpression[] xs = CollectParameters(first);
        Expression rebuilt = Chain(Terms(xs), Expression.Subtract);
        Expression other = TailSortedChain(6);

        Assert.IsTrue(ExpressionSimplifier.IsComparisonMemoEligible(first));
        Assert.IsTrue(ExpressionSimplifier.ComparisonMemoKeysEqual(first, rebuilt));
        Assert.IsFalse(ExpressionSimplifier.ComparisonMemoKeysEqual(first, other));
        Assert.AreEqual(Simplified(first), Simplified(rebuilt));
    }

    /// <summary>Collects the parameters of <paramref name="expression"/> in the order <c>x0, x1, ...</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The parameters sorted by name.</returns>
    private static ParameterExpression[] CollectParameters(Expression expression)
    {
        var parameters = new HashSet<ParameterExpression>();
        void Visit(Expression e)
        {
            switch (e)
            {
                case ParameterExpression p: parameters.Add(p); break;
                case BinaryExpression b: Visit(b.Left); Visit(b.Right); break;
                case UnaryExpression u: Visit(u.Operand); break;
            }
        }

        Visit(expression);
        return parameters.OrderBy(p => int.Parse(p.Name![1..], CultureInfo.InvariantCulture)).ToArray();
    }


    /// <summary>
    /// Chains whose head is not inert arithmetic keep the second preparation, hence their comparer work, exactly: an
    /// opaque constant (never compared), its known-safe control, a call, and the decimal chain (its arithmetic can throw on
    /// overflow). The opaque chain still costs exactly its known-safe control (S5 P15). Measured on the baseline. Since ETC
    /// R1b (C-06) the decimal chain is no longer rewritten at all (its operands may throw), so it makes only the comparer
    /// work of preparing its leaves, far below the former 17,718. Since S5 P19d the comparison memo outlives each comparer
    /// session within the operation and activates on arithmetic from depth 1, so the three non-inert chains request 3,158 comparer
    /// simplifications instead of 17,718 - still exactly the same number for the three heads, and the opaque constant is
    /// still never called. Since mission C3c the canonical sub-chains the comparisons simplify are factorable chains,
    /// simplified at once (2,720 requests for both opaque heads, still equal), and the chain headed by the inert call
    /// <see cref="Math.Sin(double)"/> is itself a factorable chain, simplified at once (8 requests, as the decimal chain).
    /// <para>
    /// Mission DUAL (§29, review P1.2): the historical engine keeps these counts. Under the dual convention the known-safe chain
    /// carries the signs of its subtracted products in their coefficients, and its comparisons meet fewer distinct sub-chains
    /// (414 requests). The opaque head holds a constant whose comparison may call user code, so its operation keeps the
    /// historical canonicalization and its 2,720 requests: it no longer costs what its known-safe control costs, but what that
    /// control cost on the historical engine (an observable consequence of the user-code guard, listed in §29 for validation).
    /// </para>
    /// <para>
    /// Mission OCE-I (§31): a public simplification compares opaque values by reference, so its guard no longer counts an opaque
    /// value whose only user code is its equality: the opaque head costs its known-safe control again (414 requests, the P15 parity).
    /// The simplification of the public comparer keeps the historical policy and guard, hence the 2,720 requests, checked as well.
    /// </para>
    /// </summary>
    /// <param name="head">The head term.</param>
    /// <param name="expected">The number of comparer simplifications of the historical engine (<c>faad13a2</c>).</param>
    /// <param name="expectedDual">The number of comparer simplifications under the dual convention.</param>
    [TestMethod]
    [DataRow("opaque", 2_720, 414)]
    [DataRow("knownSafe", 2_720, 414)]
    [DataRow("call", 8, 8)]
    [DataRow("decimal", 8, 8)]
    public void NonInertChains_KeepTheirComparerWork(string head, int expected, int expectedDual)
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        var log = new List<string>();
        Expression source;
        if (head == "decimal")
        {
            source = TailSortedChain(8, typeof(decimal));
        }
        else
        {
            ParameterExpression[] xs = Parameters(8, typeof(double));
            Expression[] terms = Terms(xs);
            Expression value = head switch
            {
                "opaque" => SafeOpaqueTerm.Carrier(new LoggingConstant("h", log)),
                "knownSafe" => SafeOpaqueTerm.Carrier("safe"),
                _ => Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, xs[0]),
            };
            terms[0] = Expression.Multiply(Expression.Constant(100.0), value);
            source = Chain(terms, Expression.Subtract);
        }

        Assert.AreEqual(expected, HistoricalSignConvention.Run(() => CountComparerSimplifications(source)));
        Assert.AreEqual(expectedDual, CountComparerSimplifications(source));
        Assert.AreEqual(0, log.Count);

        // Mission DUAL's measure of the guard, kept on the path that keeps the historical policy (the public comparer's own
        // simplification): the opaque head costs the historical 2,720 requests there, its known-safe control 414.
        Assert.AreEqual(head == "opaque" ? 2_720 : expectedDual, CountComparerSimplifications(source, historical: true));
    }

    // ------------------------------------------------------------------------------------------
    // Work bounds (fail on 9b4bc462)
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// The comparer work of the P16 chain no longer doubles with each term: 12 terms cost under 20,000 comparer
    /// simplifications (101,414 before P16) and 16 terms under three times as many as 12 (991,350 before P16, about 9.8
    /// times; doubling per term would be 16 times). Since S5 P19d both sizes cost far less (2,388 and 5,916 instead of
    /// 17,108 and 30,664): the fixed work the memo removed made the former ratio (1.8) look flatter than the remaining
    /// growth (about n^3, 2.5 times), so the ratio bound moved from 2 to 3 and absolute bounds were added below the
    /// former values.
    /// </summary>
    [TestMethod]
    public void TailSortedChain_ComparerWorkIsPolynomial()
    {
        // Mission FLATTEN-MULT-GLOBAL: a mechanism of the level by level treatment of products, kept on the engine of #739 (§37.13).
        using var historicalMultiplicative = new HistoricalMultiplicativeScope();
        int twelve = CountComparerSimplifications(TailSortedChain(12));
        int sixteen = CountComparerSimplifications(TailSortedChain(16));

        Assert.IsTrue(twelve < 5_000, $"{twelve} comparer simplifications for 12 terms.");
        Assert.IsTrue(sixteen < 10_000, $"{sixteen} comparer simplifications for 16 terms.");
        Assert.IsTrue(sixteen < 3 * twelve, $"{sixteen} comparer simplifications for 16 terms, {twelve} for 12.");
    }

    /// <summary>
    /// Mission FLATTEN-SUBCACHE (20.2): on the default engine, whose multiplicative normalization treats the products of the chain at
    /// once, the comparer work of the tail-sorted chain is at most the bound <see cref="TailSortedChain_ComparerWorkIsPolynomial"/> pins
    /// on the engine of #739, and does not grow faster.
    /// </summary>
    [TestMethod]
    public void TailSortedChain_ComparerWorkIsPolynomial_OnTheDefaultEngine()
    {
        int twelve = CountComparerSimplifications(TailSortedChain(12));
        int sixteen = CountComparerSimplifications(TailSortedChain(16));

        Assert.IsTrue(twelve < 5_000, $"{twelve} comparer simplifications for 12 terms.");
        Assert.IsTrue(sixteen < 10_000, $"{sixteen} comparer simplifications for 16 terms.");
        Assert.IsTrue(sixteen <= 3 * twelve, $"{sixteen} comparer simplifications for 16 terms, {twelve} for 12.");
    }

    /// <summary>
    /// The integral chain benefits like the floating-point one: its operands are inert arithmetic (no integral division).
    /// </summary>
    [TestMethod]
    public void TailSortedIntegralChain_ComparerWorkIsBounded()
    {
        int events = CountComparerSimplifications(TailSortedChain(12, typeof(long)));

        Assert.IsTrue(events < 20_000, $"{events} comparer simplifications for 12 terms.");
    }
}
