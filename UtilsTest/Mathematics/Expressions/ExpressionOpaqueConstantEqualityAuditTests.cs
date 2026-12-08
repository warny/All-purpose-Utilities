using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission OCE (<c>docs/expressions/OpaqueConstantEqualityArchitecture.md</c>, <c>docs/expressions/SimplifierFlatten.md</c> §30):
/// characterization of the comparisons of opaque constants on <c>master</c>. The rules decide algebraic identities with the public
/// equality, which calls the <see cref="object.Equals(object?)"/> of the constant values; the additive grouping compares them by
/// reference. A business equality (two objects equal by an identifier, different in the state the tree reads) is therefore treated
/// as a proof of substitutability wherever the effect analysis admits the operands (field reads), and the simplified tree evaluates
/// differently. The defect was pinned here as it was (<c>_KnownDefect</c>) by the audit.
/// <para>
/// Mission OCE-I (integration of D1g, <c>docs/expressions/SimplifierFlatten.md</c> §31): by an explicit decision, the 42 cases of the
/// defect are now asserted corrected: a public simplification decides its algebraic identities with the algebraic relation (opaque
/// constants by reference), so the reads of two business-equal objects keep their values under every policy. The historical trees
/// are still produced, and pinned, on the path that keeps the historical policy, the simplification of the public comparer, which
/// is a comparison relation and never a proof of substitutability.
/// </para>
/// </summary>
[TestClass]
public class ExpressionOpaqueConstantEqualityAuditTests
{
    /// <summary>The parameter of the shapes.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>The policies the shapes are checked under.</summary>
    private static readonly ExpressionSimplifierOptions[] Policies =
    [
        ExpressionSimplifierOptions.Default,
        new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations },
        new() { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None },
    ];

    /// <summary>A measurement whose equality compares its identifier only (the example of the mission).</summary>
    public sealed class Measurement
    {
        /// <summary>The identifier, the only state the equality reads.</summary>
        public readonly int Id;

        /// <summary>A read-only value the equality ignores.</summary>
        public readonly double Value;

        /// <summary>A mutable value the equality ignores.</summary>
        public double Mutable;

        /// <summary>Initializes a measurement.</summary>
        /// <param name="id">The identifier.</param>
        /// <param name="value">The value.</param>
        public Measurement(int id, double value)
        {
            Id = id;
            Value = value;
            Mutable = value;
        }

        /// <summary>Gets the value through a getter (user code for the effect analysis).</summary>
        public double Property => Value;

        /// <summary>Gets the value through a declared deterministic getter.</summary>
        public double DeterministicProperty
        {
            [Deterministic]
            get => Value;
        }

        /// <summary>Returns the value through a declared deterministic method.</summary>
        /// <returns>The value.</returns>
        [Deterministic]
        public double Read() => Value;

        /// <summary>Returns the value of <paramref name="measurement"/> through a declared deterministic static method.</summary>
        /// <param name="measurement">The measurement.</param>
        /// <returns>The value.</returns>
        [Deterministic]
        public static double ReadStatic(Measurement measurement) => measurement.Value;

        /// <summary>Adds 10 to <see cref="Mutable"/> (a side effect) and returns 0.</summary>
        /// <param name="measurement">The measurement.</param>
        /// <returns>Zero.</returns>
        public static double Bump(Measurement measurement)
        {
            measurement.Mutable += 10;
            return 0;
        }

        /// <summary>Converts to the value (a custom conversion operator).</summary>
        /// <param name="measurement">The measurement.</param>
        public static explicit operator double(Measurement measurement) => measurement.Value;

        /// <inheritdoc/>
        public override bool Equals(object? obj) => obj is Measurement other && Id == other.Id;

        /// <inheritdoc/>
        public override int GetHashCode() => Id;
    }

    /// <summary>A structure whose equality compares its identifier only.</summary>
    public readonly struct MeasurementValue
    {
        /// <summary>The identifier.</summary>
        public readonly int Id;

        /// <summary>The value the equality ignores.</summary>
        public readonly double Value;

        /// <summary>Initializes the structure.</summary>
        /// <param name="id">The identifier.</param>
        /// <param name="value">The value.</param>
        public MeasurementValue(int id, double value)
        {
            Id = id;
            Value = value;
        }

        /// <inheritdoc/>
        public override bool Equals(object? obj) => obj is MeasurementValue other && Id == other.Id;

        /// <inheritdoc/>
        public override int GetHashCode() => Id;
    }

    /// <summary>Builds one of the shapes over two accesses.</summary>
    /// <param name="shape">The shape.</param>
    /// <param name="first">The first access.</param>
    /// <param name="second">The second access.</param>
    /// <returns>The shape.</returns>
    private static Expression Shape(string shape, Expression first, Expression second) => shape switch
    {
        "difference" => Expression.Subtract(first, second),
        "sum" => Expression.Add(first, second),
        "quotient" => Expression.Divide(first, second),
        "product" => Expression.Multiply(first, second),
        "cancellation" => Expression.Subtract(Expression.Add(X, first), second),
        "factoring" => Expression.Add(Expression.Multiply(X, first), Expression.Multiply(X, second)),
        "subtractedFactoring" => Expression.Subtract(Expression.Multiply(first, X), Expression.Multiply(second, X)),
        "powerQuotient" => Expression.Divide(Expression.Power(first, X), Expression.Power(second, X)),
        "sine" => Expression.Subtract(Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin))!, first), Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin))!, second)),
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };

    /// <summary>Builds the access of <paramref name="kind"/> on <paramref name="receiver"/>.</summary>
    /// <param name="kind">The kind of access.</param>
    /// <param name="receiver">The constant receiver.</param>
    /// <returns>The access.</returns>
    private static Expression Access(string kind, Expression receiver) => kind switch
    {
        "readonlyField" => Expression.Field(receiver, nameof(Measurement.Value)),
        "mutableField" => Expression.Field(receiver, nameof(Measurement.Mutable)),
        "structField" => Expression.Field(receiver, nameof(MeasurementValue.Value)),
        "property" => Expression.Property(receiver, nameof(Measurement.Property)),
        "deterministicProperty" => Expression.Property(receiver, nameof(Measurement.DeterministicProperty)),
        "deterministicCall" => Expression.Call(receiver, typeof(Measurement).GetMethod(nameof(Measurement.Read))!),
        "deterministicStaticCall" => Expression.Call(typeof(Measurement).GetMethod(nameof(Measurement.ReadStatic))!, receiver),
        "conversion" => Expression.Convert(receiver, typeof(double)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Two constants equal by their identifier, holding the values 1 and 2.</summary>
    /// <param name="kind">The kind of access (selects the structure for <c>structField</c>).</param>
    /// <returns>The two constants.</returns>
    private static (Expression First, Expression Second) Pair(string kind) => kind == "structField"
        ? (Expression.Constant(new MeasurementValue(1, 1.0)), Expression.Constant(new MeasurementValue(1, 2.0)))
        : (Expression.Constant(new Measurement(1, 1.0)), Expression.Constant(new Measurement(1, 2.0)));

    /// <summary>Evaluates <paramref name="expression"/> with <c>x = 3</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The value.</returns>
    private static double Evaluate(Expression expression) => Expression.Lambda<Func<double, double>>(expression, X).Compile()(3.0);

    /// <summary>
    /// The defect of <c>master</c>, corrected by mission OCE-I: under every policy, the reads of a field of two constants equal by
    /// their identifier were merged, cancelled or factored as if they were one evaluation, because the rules
    /// (<c>SubstractionOfEqualsElements</c>, <c>AdditionOfEqualsElements</c>, <c>MultiplicationOfEqualsElements</c>, the factor probes)
    /// proved the equality of the operands with the public equality, which calls the business <c>Equals</c>, while the effect
    /// analysis admits a field read of a non-null constant. A public simplification now compares the two objects by reference: the
    /// simplified tree keeps the value of the source, evaluated independently of any comparer, and differs from the historical tree.
    /// The historical tree is still the one of the historical policy (the simplification of the public comparer), pinned here: the
    /// public relation keeps conflating the reads, as a comparison.
    /// </summary>
    /// <param name="kind">The kind of access.</param>
    /// <param name="shape">The shape.</param>
    /// <param name="expected">The simplified tree on <c>master</c>, under every policy, still the tree of the historical policy.</param>
    /// <param name="sourceValue">The value of the source.</param>
    /// <param name="simplifiedValue">The value of the simplified tree on <c>master</c> (wrong), still the value of the historical policy.</param>
    [TestMethod]
    [DataRow("readonlyField", "difference", "0", -1.0, 0.0)]
    [DataRow("readonlyField", "sum", "(2 * value(UtilsTest.Mathematics.Expressions.ExpressionOpaqueConstantEqualityAuditTests+Measurement).Value)", 3.0, 2.0)]
    [DataRow("readonlyField", "product", "(value(UtilsTest.Mathematics.Expressions.ExpressionOpaqueConstantEqualityAuditTests+Measurement).Value ** 2)", 2.0, 1.0)]
    [DataRow("readonlyField", "factoring", "(2 * (x * value(UtilsTest.Mathematics.Expressions.ExpressionOpaqueConstantEqualityAuditTests+Measurement).Value))", 9.0, 6.0)]
    [DataRow("readonlyField", "subtractedFactoring", "0", -3.0, 0.0)]
    [DataRow("readonlyField", "sine", "0", -0.0678264420177852, 0.0)]
    [DataRow("mutableField", "difference", "0", -1.0, 0.0)]
    [DataRow("mutableField", "sum", "(2 * value(UtilsTest.Mathematics.Expressions.ExpressionOpaqueConstantEqualityAuditTests+Measurement).Mutable)", 3.0, 2.0)]
    [DataRow("mutableField", "product", "(value(UtilsTest.Mathematics.Expressions.ExpressionOpaqueConstantEqualityAuditTests+Measurement).Mutable ** 2)", 2.0, 1.0)]
    [DataRow("mutableField", "factoring", "(2 * (x * value(UtilsTest.Mathematics.Expressions.ExpressionOpaqueConstantEqualityAuditTests+Measurement).Mutable))", 9.0, 6.0)]
    [DataRow("mutableField", "subtractedFactoring", "0", -3.0, 0.0)]
    [DataRow("mutableField", "sine", "0", -0.0678264420177852, 0.0)]
    [DataRow("structField", "difference", "0", -1.0, 0.0)]
    [DataRow("structField", "factoring", "(2 * (x * value(UtilsTest.Mathematics.Expressions.ExpressionOpaqueConstantEqualityAuditTests+MeasurementValue).Value))", 9.0, 6.0)]
    public void BusinessEquality_FieldReads_KeepTheirValues(string kind, string shape, string expected, double sourceValue, double simplifiedValue)
    {
        (Expression first, Expression second) = Pair(kind);
        Expression source = Shape(shape, Access(kind, first), Access(kind, second));
        Assert.AreEqual(sourceValue, Evaluate(source), 1e-12, "source");

        Assert.AreNotEqual(sourceValue, simplifiedValue, "the defect of master: the value changes");
        foreach (ExpressionSimplifierOptions policy in Policies)
        {
            Expression simplified = new ExpressionSimplifier { Options = policy }.Simplify(source);
            Assert.AreEqual(sourceValue, Evaluate(simplified), 1e-12, "corrected: " + simplified + " " + policy);
            Assert.AreNotEqual(expected, simplified.ToString(), policy.ToString());

            Expression historical = HistoricalComparisonPolicy.Simplify(source, policy);
            Assert.AreEqual(expected, historical.ToString(), "the historical policy: " + policy);
            Assert.AreEqual(simplifiedValue, Evaluate(historical), 1e-12, policy.ToString());
        }
    }

    /// <summary>
    /// The shapes the defect does not reach on <c>master</c>: every access the effect analysis classifies as user code (a getter,
    /// declared or not, a declared method, a custom conversion) pins its operands under every policy, the additive grouping compares
    /// the constants by reference (the cancellation shape), and the quotient and power rules do not merge distinct field reads.
    /// The simplified tree keeps the value of the source. These invariants must survive any comparison architecture.
    /// </summary>
    [TestMethod]
    public void BusinessEquality_OtherShapes_KeepTheirValues()
    {
        string[] pinnedKinds = ["property", "deterministicProperty", "deterministicCall", "deterministicStaticCall", "conversion"];
        string[] shapes = ["difference", "sum", "quotient", "product", "cancellation", "factoring", "subtractedFactoring", "powerQuotient", "sine"];
        var checkedCases = 0;
        foreach (ExpressionSimplifierOptions policy in Policies)
        {
            foreach (string kind in pinnedKinds)
            {
                foreach (string shape in shapes)
                {
                    (Expression first, Expression second) = Pair(kind);
                    Expression source = Shape(shape, Access(kind, first), Access(kind, second));
                    Expression simplified = new ExpressionSimplifier { Options = policy }.Simplify(source);
                    Assert.AreEqual(Evaluate(source), Evaluate(simplified), 1e-12, kind + " " + shape + " " + policy);
                    checkedCases++;
                }
            }

            foreach (string kind in new[] { "readonlyField", "mutableField", "structField" })
            {
                foreach (string shape in new[] { "quotient", "cancellation", "powerQuotient" })
                {
                    (Expression first, Expression second) = Pair(kind);
                    Expression source = Shape(shape, Access(kind, first), Access(kind, second));
                    Expression simplified = new ExpressionSimplifier { Options = policy }.Simplify(source);
                    Assert.AreEqual(Evaluate(source), Evaluate(simplified), 1e-12, kind + " " + shape + " " + policy);
                    checkedCases++;
                }
            }
        }

        Assert.AreEqual(3 * ((5 * 9) + (3 * 3)), checkedCases);
    }

    /// <summary>
    /// Two occurrences of one mutable object: the identity of the constant does not make two reads of its field one evaluation when
    /// a side effect runs between them (the call is pinned, so the reads keep their order and occurrences), and two reads with no
    /// evaluation between them are merged with the value of the source.
    /// </summary>
    [TestMethod]
    public void SameObject_ReadsAroundASideEffect_KeepTheirValues()
    {
        var shared = new Measurement(5, 1.0);
        Expression constant = Expression.Constant(shared);
        Expression read = Expression.Field(constant, nameof(Measurement.Mutable));
        Expression bump = Expression.Call(typeof(Measurement).GetMethod(nameof(Measurement.Bump))!, constant);
        Expression withEffect = Expression.Subtract(Expression.Add(read, bump), read);
        Expression withoutEffect = Expression.Subtract(read, read);

        foreach (ExpressionSimplifierOptions policy in Policies)
        {
            var simplifier = new ExpressionSimplifier { Options = policy };
            shared.Mutable = 1.0;
            double source = Evaluate(withEffect);
            Expression simplified = simplifier.Simplify(withEffect);
            shared.Mutable = 1.0;
            Assert.AreEqual(source, Evaluate(simplified), policy.ToString());
            Assert.AreEqual(-10.0, source);
            Assert.AreEqual("0", simplifier.Simplify(withoutEffect).ToString(), policy.ToString());
        }
    }

    /// <summary>
    /// The comparison domains of <c>master</c>, kept by mission OCE-I for the public comparer: it calls the business equality and
    /// hash of the values; the raw structural equality of the additive grouping compares them by reference and hashes them by
    /// identity, so it never conflates two distinct objects, and stays reflexive on one object.
    /// </summary>
    [TestMethod]
    public void ComparisonDomains_PublicUsesUserEquality_RawUsesReferences()
    {
        var first = new Measurement(1, 1.0);
        Expression a = Expression.Constant(first);
        Expression b = Expression.Constant(new Measurement(1, 2.0));
        Expression aAgain = Expression.Constant(first);

        Assert.IsTrue(ExpressionComparer.Default.Equals(a, b));
        Assert.AreEqual(ExpressionComparer.Default.GetHashCode(a), ExpressionComparer.Default.GetHashCode(b));
        Assert.IsFalse(ExpressionComparer.StructuralEqualsRaw(a, b));
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(a, aAgain));
        Assert.AreEqual(ExpressionComparer.StructuralHashRaw(a), ExpressionComparer.StructuralHashRaw(aAgain));
        Assert.IsTrue(ExpressionComparer.Default.Equals(Expression.Field(a, nameof(Measurement.Value)), Expression.Field(b, nameof(Measurement.Value))));
    }

    /// <summary>A value whose equality is never reflexive, logging its calls.</summary>
    private sealed class NeverEqual(string id, List<string> log)
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            log.Add(id);
            return false;
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 7;
    }

    /// <summary>
    /// A documented limit of the public comparer, not of one architecture: with a user equality that is not reflexive, the public
    /// comparison of a tree with itself through another node (or with a structural copy) is not reflexive either, and a hash set
    /// keeps both. The comparer cannot guarantee a property the user equality violates. The very same instance is equal by the
    /// fast path, without any call.
    /// </summary>
    [TestMethod]
    public void PublicComparer_NonReflexiveUserEquality_IsNotReflexiveOnCopies()
    {
        var log = new List<string>();
        var value = new NeverEqual("v", log);
        Expression tree = Expression.Constant(value);
        Expression copy = Expression.Constant(value);

        Assert.IsTrue(ExpressionComparer.Default.Equals(tree, tree));
        Assert.AreEqual(0, log.Count);
        Assert.IsFalse(ExpressionComparer.Default.Equals(tree, copy));
        Assert.AreEqual(1, log.Count);
        Assert.AreEqual(2, new HashSet<Expression>([tree, copy], ExpressionComparer.Default).Count);
    }
}
