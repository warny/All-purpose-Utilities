using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Security.Expressions;

/// <summary>
/// Security invariants of the consolidation (<c>docs/expressions/SimplifierFlatten.md</c> §44–§47): the composite-base recognition (M2b),
/// the canonical sign convention (M3), the linear divisor (C1) and the polynomial projection (M4) never call a user operator, never read
/// an extension node, keep their thread-static state on their thread, and keep a shared DAG linear.
/// </summary>
[TestClass]
public class ExpressionSimplifierConsolidationSecurityTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>The calls of the user operators on this thread.</summary>
    [ThreadStatic]
    private static int t_userCalls;

    /// <summary>A user multiplication with the signature of the runtime one.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    public static double UserMultiply(double left, double right)
    {
        t_userCalls++;
        return left * right;
    }

    /// <summary>A user power with the signature of <see cref="Math.Pow"/>.</summary>
    /// <param name="value">The base.</param>
    /// <param name="exponent">The exponent.</param>
    /// <returns>The power.</returns>
    public static double UserPower(double value, double exponent)
    {
        t_userCalls++;
        return Math.Pow(value, exponent);
    }

    /// <summary>A user addition.</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The sum.</returns>
    public static double UserAdd(double left, double right)
    {
        t_userCalls++;
        return left + right;
    }

    private static readonly MethodInfo Multiply = typeof(ExpressionSimplifierConsolidationSecurityTests).GetMethod(nameof(UserMultiply))!;
    private static readonly MethodInfo Power = typeof(ExpressionSimplifierConsolidationSecurityTests).GetMethod(nameof(UserPower))!;
    private static readonly MethodInfo Add = typeof(ExpressionSimplifierConsolidationSecurityTests).GetMethod(nameof(UserAdd))!;

    /// <summary>An extension node the engine never reads.</summary>
    private sealed class OpaqueNode : Expression
    {
        /// <inheritdoc />
        public override ExpressionType NodeType => ExpressionType.Extension;

        /// <inheritdoc />
        public override Type Type => typeof(double);

        /// <inheritdoc />
        public override bool CanReduce => false;
    }

    /// <summary>Simplifies with every opt-in capability of the consolidation on (C1, M4), on this thread.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression AllOn(Expression expression)
    {
        ExpressionSimplifier.LinearChainDivisorEnabled = true;
        ExpressionSimplifier.PolynomialFactoringEnabled = true;
        try
        {
            return new ExpressionSimplifier().Simplify(expression);
        }
        finally
        {
            ExpressionSimplifier.LinearChainDivisorEnabled = false;
            ExpressionSimplifier.PolynomialFactoringEnabled = false;
        }
    }

    /// <summary>
    /// User operators in the shapes the new mechanisms read (a composite power base, a polynomial term, a linear coefficient, a
    /// negated product) are never called by the simplification, and the results keep the user nodes.
    /// </summary>
    [TestMethod]
    public void UserOperators_AreNeverCalled()
    {
        Expression[] sources =
        [
            Expression.Multiply(Expression.Multiply(Expression.Power(Expression.Multiply(A, B, Multiply), X), A), B),
            Expression.Multiply(Expression.Multiply(Expression.Power(Expression.Multiply(A, B), X, Power), A), B),
            Expression.Add(Expression.Subtract(Expression.Power(X, Expression.Constant(2.0), Power), Expression.Multiply(Expression.Constant(5.0), X)), Expression.Constant(6.0)),
            Expression.Add(Expression.Add(Expression.Multiply(Expression.Constant(6.0), X, Multiply), Expression.Constant(9.0)), Expression.Constant(0.0)),
            Expression.Add(Expression.Multiply(Expression.Constant(6.0), X), Expression.Multiply(Expression.Constant(9.0), A), Add),
            Expression.Negate(Expression.Multiply(Expression.Constant(-2.0), X, Multiply)),
        ];
        foreach (Expression source in sources)
        {
            t_userCalls = 0;
            Expression result = AllOn(source);
            Assert.AreEqual(0, t_userCalls, ExpressionTraceFormatter.Format(source));
            Assert.IsTrue(ContainsMethod(result), ExpressionTraceFormatter.Format(result));
        }
    }

    /// <summary>An extension node in a polynomial chain, a composite base or a linear chain refuses every new mechanism without being read.</summary>
    [TestMethod]
    public void ExtensionNodes_AreNotRead()
    {
        var opaque = new OpaqueNode();
        Expression[] sources =
        [
            Expression.Add(Expression.Add(Expression.Power(X, Expression.Constant(2.0)), Expression.Multiply(Expression.Constant(-5.0), X)), opaque),
            Expression.Multiply(Expression.Multiply(Expression.Power(Expression.Multiply(A, opaque), X), A), opaque),
            Expression.Add(Expression.Multiply(Expression.Constant(6.0), X), Expression.Multiply(Expression.Constant(9.0), opaque)),
        ];
        foreach (Expression source in sources)
        {
            Expression result = AllOn(source);
            Assert.IsTrue(Contains(result, opaque), ExpressionTraceFormatter.Format(result));
        }
    }

    /// <summary>The opt-in switches are thread-local: set on one thread, they leave another thread on the default engine.</summary>
    [TestMethod]
    public void Switches_AreThreadLocal()
    {
        Expression source = Expression.Add(Expression.Add(Expression.Power(X, Expression.Constant(2.0)), Expression.Multiply(Expression.Constant(-5.0), X)), Expression.Constant(6.0));
        string reference = ExpressionTraceFormatter.Format(new ExpressionSimplifier().Simplify(source));
        string? other = null;
        ExpressionSimplifier.PolynomialFactoringEnabled = true;
        try
        {
            var thread = new Thread(() => other = ExpressionTraceFormatter.Format(new ExpressionSimplifier().Simplify(source)));
            thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)));
            Assert.AreNotEqual(reference, ExpressionTraceFormatter.Format(new ExpressionSimplifier().Simplify(source)));
        }
        finally
        {
            ExpressionSimplifier.PolynomialFactoringEnabled = false;
        }

        Assert.AreEqual(reference, other);
    }

    /// <summary>
    /// A shared DAG of composite bases and polynomial terms (every level the same node twice) is simplified in bounded work: the result
    /// is computed under a structural budget proportional to the distinct nodes, not to the occurrences.
    /// </summary>
    [TestMethod]
    public void SharedDags_StayBounded()
    {
        Expression shared = Expression.Multiply(Expression.Power(Expression.Multiply(A, B), X), Expression.Multiply(A, B));
        for (int level = 0; level < 24; level++) shared = Expression.Add(shared, shared);
        var limits = ExpressionResourceLimits.Default with { MaxStructuralVisits = 2_000_000 };
        ExpressionSimplifier.PolynomialFactoringEnabled = true;
        try
        {
            Expression result = new ExpressionSimplifier(limits).Simplify(shared);
            Assert.IsNotNull(result);
        }
        catch (ExpressionResourceLimitException)
        {
            // A refusal is the bounded outcome too: the work never grows with the 2^24 occurrences.
        }
        finally
        {
            ExpressionSimplifier.PolynomialFactoringEnabled = false;
        }
    }

    /// <summary>
    /// The search of degree 4 (M4-Q) stays bounded on hostile quartics: values with many divisors (720,720 = 2^4·3^2·5·7·11·13), values
    /// beyond 10^6 at every point, coefficients at 2^53. Each one finishes under the default limits, in well under a second, with at
    /// most 65,536 candidates of each degree charged to the structural budget.
    /// </summary>
    [TestMethod]
    public void QuarticSearch_StaysBounded()
    {
        Expression Quartic(double constant, double linear) => Expression.Add(Expression.Add(Expression.Power(X, Expression.Constant(4.0)), Expression.Multiply(Expression.Constant(linear), X)), Expression.Constant(constant));
        Expression[] sources = [Quartic(720_720, 0), Quartic(720_720, 1), Quartic(55_440, 2), Quartic(9_007_199_254_740_991, 1), Quartic(5_040, 7)];
        ExpressionSimplifier.PolynomialFactoringEnabled = true;
        try
        {
            foreach (Expression source in sources)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Expression result = new ExpressionSimplifier(ExpressionResourceLimits.Default).Simplify(source);
                watch.Stop();
                Console.WriteLine($"{ExpressionTraceFormatter.Format(source)} => {ExpressionTraceFormatter.Format(result)} ({watch.Elapsed.TotalMilliseconds:F1} ms)");
                Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(5), ExpressionTraceFormatter.Format(source));
            }
        }
        finally
        {
            ExpressionSimplifier.PolynomialFactoringEnabled = false;
        }
    }
    /// <summary>A user method with the signature of <see cref="Math.Cos"/>.</summary>
    /// <param name="value">The argument.</param>
    /// <returns>Its cosine.</returns>
    public static double UserCos(double value)
    {
        t_userCalls++;
        return Math.Cos(value);
    }

    /// <summary>
    /// M4-A/M4-S: a sub-function variable is only an inert runtime call. A user method of the same shape is never called nor projected,
    /// a call over an extension node is not read, and a separable sum over such calls keeps them.
    /// </summary>
    [TestMethod]
    public void PolynomialAtoms_AreRuntimeAndInert()
    {
        var opaque = new OpaqueNode();
        MethodInfo cos = typeof(Math).GetMethod(nameof(Math.Cos))!;
        MethodInfo user = typeof(ExpressionSimplifierConsolidationSecurityTests).GetMethod(nameof(UserCos))!;
        Expression Square(Func<Expression> u) => Expression.Add(Expression.Add(Expression.Power(u(), Expression.Constant(2.0)), Expression.Multiply(Expression.Constant(-2.0), u())), Expression.Constant(1.0));
        Expression Separable(Func<Expression> u) => Expression.Add(Expression.Add(Expression.Add(Expression.Power(X, Expression.Constant(2.0)), Expression.Multiply(Expression.Constant(2.0), X)), Square(u)), Expression.Constant(1.0));

        foreach (Func<Expression> atom in new Func<Expression>[] { () => Expression.Call(user, X), () => Expression.Call(cos, opaque) })
        {
            foreach (Expression source in new[] { Square(atom), Separable(atom) })
            {
                string historical = ExpressionTraceFormatter.Format(new ExpressionSimplifier().Simplify(source));
                t_userCalls = 0;
                ExpressionSimplifier.PolynomialFactoringEnabled = true;
                Expression result;
                try
                {
                    result = new ExpressionSimplifier().Simplify(source);
                }
                finally
                {
                    ExpressionSimplifier.PolynomialFactoringEnabled = false;
                }

                Assert.AreEqual(0, t_userCalls, ExpressionTraceFormatter.Format(source));
                Assert.AreEqual(historical, ExpressionTraceFormatter.Format(result), "an unsafe call became a polynomial variable");
                if (Contains(source, opaque)) Assert.IsTrue(Contains(result, opaque), ExpressionTraceFormatter.Format(result));
            }
        }
    }
    /// <summary>Whether <paramref name="expression"/> holds one of the user methods.</summary>
    /// <param name="expression">The tree.</param>
    /// <returns><see langword="true"/> when a user method is referenced.</returns>
    private static bool ContainsMethod(Expression expression)
    {
        var finder = new Finder(node => node is BinaryExpression { Method: { } method } && (method == Multiply || method == Power || method == Add));
        finder.Visit(expression);
        return finder.Found;
    }

    /// <summary>Whether <paramref name="expression"/> holds <paramref name="node"/>.</summary>
    /// <param name="expression">The tree.</param>
    /// <param name="node">The node.</param>
    /// <returns><see langword="true"/> when found.</returns>
    private static bool Contains(Expression expression, Expression node)
    {
        var finder = new Finder(candidate => ReferenceEquals(candidate, node));
        finder.Visit(expression);
        return finder.Found;
    }

    /// <summary>A visitor that records whether a node matches a predicate, without reducing extension nodes.</summary>
    private sealed class Finder(Func<Expression, bool> predicate) : ExpressionVisitor
    {
        /// <summary>Gets whether a node matched.</summary>
        public bool Found { get; private set; }

        /// <inheritdoc />
        public override Expression? Visit(Expression? node)
        {
            if (node is null || Found) return node;
            if (predicate(node))
            {
                Found = true;
                return node;
            }

            return node.NodeType == ExpressionType.Extension ? node : base.Visit(node);
        }
    }
}
