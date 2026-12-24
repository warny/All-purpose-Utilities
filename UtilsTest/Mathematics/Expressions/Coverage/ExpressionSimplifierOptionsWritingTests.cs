using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions.Coverage;

/// <summary>
/// The single options object of the simplifier: its two writings (object initializer, chained methods), the ways to give it to a
/// simplifier, and the options it gained (the opt-in factorings, the quotes, the limits).
/// </summary>
[TestClass]
public class ExpressionSimplifierOptionsWritingTests
{
    /// <summary>A free parameter.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>Another free parameter.</summary>
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>The factored form of <see cref="Quadratic"/>.</summary>
    private const string Factored = "((-3 + x) * (-2 + x))";

    /// <summary>A constant.</summary>
    /// <param name="value">Its value.</param>
    /// <returns>The node.</returns>
    private static Expression K(double value) => Expression.Constant(value);

    /// <summary><c>x ** 2 - 5 * x + 6</c>.</summary>
    /// <returns>A new tree.</returns>
    private static Expression Quadratic()
        => Expression.Add(Expression.Subtract(Expression.Power(X, K(2)), Expression.Multiply(K(5), X)), K(6));

    /// <summary><c>6 * x + 9 * y</c>.</summary>
    /// <returns>A new tree.</returns>
    private static Expression Linear() => Expression.Add(Expression.Multiply(K(6), X), Expression.Multiply(K(9), Y));

    /// <summary>A derived simplifier without any rule of its own.</summary>
    private sealed class DerivedSimplifier : ExpressionSimplifier
    {
    }

    /// <summary>A constant whose comparison runs another simplifier, as user code may.</summary>
    /// <param name="action">The code to run.</param>
    private sealed class Reentrant(Action action)
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            action();
            return obj is Reentrant;
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 1;

        /// <summary>An operator reading its operand.</summary>
        /// <param name="value">The operand.</param>
        /// <returns>1.</returns>
        public static implicit operator double(Reentrant value) => 1;
    }

    /// <summary>Every property has a chained method of its name, and both writings give the same value; the receiver is unchanged.</summary>
    [TestMethod]
    public void BothWritings_GiveTheSameOptions()
    {
        var limits = new ExpressionResourceLimits { MaxDepth = 64 };
        var initialized = new ExpressionSimplifierOptions
        {
            TrustPolicy = ExpressionTrustPolicy.TrustDeclarations,
            AggressiveSimplification = true,
            ExceptionPreservation = ExpressionExceptionPreservation.UserCode,
            NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical,
            PolynomialFactoring = true,
            CommonDivisorFactoring = true,
            SimplifyQuotedExpressions = true,
            ResourceLimits = limits,
        };
        ExpressionSimplifierOptions chained = new ExpressionSimplifierOptions()
            .TrustPolicy(ExpressionTrustPolicy.TrustDeclarations)
            .AggressiveSimplification()
            .ExceptionPreservation(ExpressionExceptionPreservation.UserCode)
            .NaNFoldingMode(ExpressionNaNFoldingMode.Mathematical)
            .PolynomialFactoring()
            .CommonDivisorFactoring()
            .SimplifyQuotedExpressions()
            .ResourceLimits(limits);
        Assert.AreEqual(initialized, chained);

        ExpressionSimplifierOptions reset = chained.PolynomialFactoring(false).CommonDivisorFactoring(false).AggressiveSimplification(false).SimplifyQuotedExpressions(false).ResourceLimits(null);
        Assert.IsFalse(reset.PolynomialFactoring || reset.CommonDivisorFactoring || reset.AggressiveSimplification || reset.SimplifyQuotedExpressions);
        Assert.IsNull(reset.ResourceLimits);
        Assert.AreEqual(initialized, chained, "the receiver is unchanged");

        PropertyInfo[] properties = typeof(ExpressionSimplifierOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        MethodInfo[] methods = typeof(ExpressionSimplifierOptionsExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static);
        CollectionAssert.AreEquivalent(properties.Select(p => p.Name + ":" + p.PropertyType).ToArray(), methods.Select(m => m.Name + ":" + m.GetParameters()[1].ParameterType).ToArray());
    }

    /// <summary>The chained methods validate as the initializers, and refuse a null receiver.</summary>
    [TestMethod]
    public void ChainedMethods_Validate()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpressionSimplifierOptions().TrustPolicy((ExpressionTrustPolicy)9));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpressionSimplifierOptions().ExceptionPreservation((ExpressionExceptionPreservation)8));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpressionSimplifierOptions().NaNFoldingMode((ExpressionNaNFoldingMode)9));
        Assert.ThrowsExactly<ArgumentNullException>(() => ((ExpressionSimplifierOptions)null!).PolynomialFactoring());
    }

    /// <summary>Every way to give the options to a simplifier is equivalent, <c>new(…)</c> without a type name included.</summary>
    [TestMethod]
    public void EveryConstruction_AppliesTheOptions()
    {
        ExpressionSimplifier[] simplifiers =
        [
            new ExpressionSimplifier(new() { PolynomialFactoring = true }),
            new ExpressionSimplifier(new ExpressionSimplifierOptions { PolynomialFactoring = true }),
            new ExpressionSimplifier(new ExpressionSimplifierOptions().PolynomialFactoring()),
            new ExpressionSimplifier(ExpressionSimplifierOptions.Default with { PolynomialFactoring = true }),
            new ExpressionSimplifier { Options = new() { PolynomialFactoring = true } },
            new ExpressionSimplifier(ExpressionResourceLimits.Default) { Options = new ExpressionSimplifierOptions().PolynomialFactoring() },
        ];
        foreach (ExpressionSimplifier simplifier in simplifiers) Assert.AreEqual(Factored, simplifier.Simplify(Quadratic()).ToString().Replace("**", "^"));
        Assert.ThrowsExactly<ArgumentNullException>(() => new ExpressionSimplifier((ExpressionSimplifierOptions)null!));
    }

    /// <summary>The factorings are off by default, independent, and leave the admission of the rules unchanged.</summary>
    [TestMethod]
    public void Factorings_AreOptIn()
    {
        string quadratic = new ExpressionSimplifier().Simplify(Quadratic()).ToString(), linear = new ExpressionSimplifier().Simplify(Linear()).ToString();
        Assert.AreNotEqual(Factored, quadratic);
        Assert.AreEqual("((6 * x) + (9 * y))", linear);

        var polynomials = new ExpressionSimplifier(new() { PolynomialFactoring = true });
        Assert.AreEqual(Factored, polynomials.Simplify(Quadratic()).ToString());
        Assert.AreEqual(linear, polynomials.Simplify(Linear()).ToString());

        var divisors = new ExpressionSimplifier(new() { CommonDivisorFactoring = true });
        Assert.AreEqual("(3 * ((2 * x) + (3 * y)))", divisors.Simplify(Linear()).ToString());
        Assert.AreEqual(quadratic, divisors.Simplify(Quadratic()).ToString());

        var all = new ExpressionSimplifier(new() { PolynomialFactoring = true, CommonDivisorFactoring = true, SimplifyQuotedExpressions = true, ResourceLimits = ExpressionResourceLimits.Unlimited });
        Assert.IsTrue(all.UsesHistoricalAdmission);
        Assert.IsFalse(new ExpressionSimplifier(new() { AggressiveSimplification = true }).UsesHistoricalAdmission);

        var both = new ExpressionSimplifierOptions { PolynomialFactoring = true, CommonDivisorFactoring = true };
        foreach (Expression source in new[] { Quadratic(), Linear() })
        {
            Assert.AreEqual(new DerivedSimplifier().Simplify(source).ToString(), new DerivedSimplifier { Options = both }.Simplify(source).ToString(), "built-in simplifier only");
        }
    }

    /// <summary>The factorings belong to the call of their instance: the next calls, the comparer and the other threads are unaffected.</summary>
    [TestMethod]
    public void Factorings_DoNotLeak()
    {
        var factoring = new ExpressionSimplifier(new() { PolynomialFactoring = true, CommonDivisorFactoring = true });
        string plain = new ExpressionSimplifier().Simplify(Quadratic()).ToString();
        Assert.AreEqual(Factored, factoring.Simplify(Quadratic()).ToString());
        Assert.AreEqual(plain, new ExpressionSimplifier().Simplify(Quadratic()).ToString());

        var tight = new ExpressionSimplifier(new() { PolynomialFactoring = true, ResourceLimits = new() { MaxStructuralVisits = 5 } });
        Assert.ThrowsExactly<ExpressionResourceLimitException>(() => tight.Simplify(Quadratic()));
        Assert.AreEqual(plain, new ExpressionSimplifier().Simplify(Quadratic()).ToString(), "after a refusal");

        Parallel.For(0, 200, n => Assert.AreEqual(n % 2 == 0 ? Factored : plain, (n % 2 == 0 ? factoring : new ExpressionSimplifier()).Simplify(Quadratic()).ToString()));
    }

    /// <summary>A simplifier called by user code during another simplification applies its own options, on the same nodes too.</summary>
    [TestMethod]
    public void NestedSimplifiers_KeepTheirOwnOptions()
    {
        Expression shared = Quadratic();
        string plain = new ExpressionSimplifier().Simplify(shared).ToString();
        foreach (bool outer in new[] { false, true })
        {
            int runs = 0;
            var inner = new ExpressionSimplifier(new() { PolynomialFactoring = !outer });
            Expression Opaque() => Expression.Convert(Expression.Constant(new Reentrant(() =>
            {
                runs++;
                Assert.AreEqual(outer ? plain : Factored, inner.Simplify(shared).ToString());
            })), typeof(double));

            Expression sum = Expression.Add(Expression.Add(Opaque(), Opaque()), Expression.Call(typeof(Math).GetMethod(nameof(Math.Exp))!, shared));
            bool same = ExpressionComparer.Default.Equals(Expression.Add(Opaque(), X), Expression.Add(Opaque(), X));
            Assert.IsTrue(same && runs > 0);
            string result = new ExpressionSimplifier(new() { PolynomialFactoring = outer }).Simplify(sum).ToString();
            StringAssert.Contains(result, "Exp(" + (outer ? Factored : plain) + ")");
        }
    }

    /// <summary>The options give the results of the audited switches, on random sums.</summary>
    [TestMethod]
    public void Options_GiveTheResultsOfTheAuditedSwitches()
    {
        var random = new Random(747);
        Expression Tree(int depth) => depth == 0
            ? random.Next(3) switch { 0 => X, 1 => Y, _ => K(random.Next(-9, 10)) }
            : random.Next(5) switch
            {
                0 => Expression.Add(Tree(depth - 1), Tree(depth - 1)),
                1 => Expression.Subtract(Tree(depth - 1), Tree(depth - 1)),
                2 => Expression.Multiply(Tree(depth - 1), Tree(depth - 1)),
                3 => Expression.Divide(Tree(depth - 1), Tree(depth - 1)),
                _ => Expression.Power(Tree(depth - 1), K(random.Next(1, 4))),
            };

        var options = new ExpressionSimplifier(new() { PolynomialFactoring = true, CommonDivisorFactoring = true });
        int changed = 0;
        for (int round = 0; round < 1500; round++)
        {
            Expression tree = Tree(4);
            string expected;
            ExpressionSimplifier.PolynomialFactoringEnabled = ExpressionSimplifier.LinearChainDivisorEnabled = true;
            try
            {
                expected = new ExpressionSimplifier().Simplify(tree).ToString();
            }
            finally
            {
                ExpressionSimplifier.PolynomialFactoringEnabled = ExpressionSimplifier.LinearChainDivisorEnabled = false;
            }

            Assert.AreEqual(expected, options.Simplify(tree).ToString(), tree.ToString());
            if (expected != new ExpressionSimplifier().Simplify(tree).ToString()) changed++;
        }

        Assert.IsTrue(changed > 10, changed.ToString());
    }

    /// <summary>The quotes follow the options, unless the property of the simplifier is set, in any order.</summary>
    [TestMethod]
    public void Quotes_FollowTheOptions()
    {
        Expression quote = Expression.Quote(Expression.Lambda(Expression.Add(X, K(0)), X));
        Assert.AreSame(quote, new ExpressionSimplifier().Simplify(quote));
        Assert.AreNotSame(quote, new ExpressionSimplifier(new() { SimplifyQuotedExpressions = true }).Simplify(quote));
        Assert.IsFalse(new ExpressionSimplifier { SimplifyQuotedExpressions = false, Options = new() { SimplifyQuotedExpressions = true } }.SimplifyQuotedExpressions);
        Assert.IsTrue(new ExpressionSimplifier { SimplifyQuotedExpressions = true, Options = new() }.SimplifyQuotedExpressions);
    }

    /// <summary>The limits of the options are applied, whatever the way the options are given; without any, the constructor's are.</summary>
    [TestMethod]
    public void Limits_FollowTheOptions()
    {
        var shallow = new ExpressionResourceLimits { MaxDepth = 2 };
        ExpressionSimplifier[] limited =
        [
            new ExpressionSimplifier(new() { ResourceLimits = shallow }),
            new ExpressionSimplifier { Options = new() { ResourceLimits = shallow } },
            new ExpressionSimplifier(ExpressionResourceLimits.Unlimited) { Options = new() { ResourceLimits = shallow } },
            new ExpressionSimplifier(shallow) { Options = new() { PolynomialFactoring = true } },
            new DerivedSimplifier { Options = new() { ResourceLimits = shallow } },
        ];
        foreach (ExpressionSimplifier simplifier in limited) Assert.ThrowsExactly<ExpressionResourceLimitException>(() => simplifier.Simplify(Quadratic()));
    }
}
