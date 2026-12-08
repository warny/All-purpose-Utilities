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
/// The obligations of the review of PR #732 (mission DUAL, <c>docs/expressions/SimplifierFlatten.md</c> §29.14): the user-code
/// guard (P1.2), the prepared operands of the construction site (P2.1), the final cancellations under the convention (P2.2) and the
/// derivation of the magnitude keys (P2.3).
/// </summary>
[TestClass]
[TestCategory("S5-Audit")]
public class ExpressionSimplifierDualSignConventionReviewTests
{
    private static readonly ParameterExpression Q = Expression.Parameter(typeof(double), "q");
    private static readonly ParameterExpression W = Expression.Parameter(typeof(double), "w");
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");
    private static readonly ParameterExpression I = Expression.Parameter(typeof(int), "i");
    private static readonly ParameterExpression J = Expression.Parameter(typeof(int), "j");
    private static readonly ParameterExpression K0 = Expression.Parameter(typeof(int), "k");
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;
    private static readonly MethodInfo Sin = typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!;

    /// <summary>Simplifies with a new built-in simplifier.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The result.</returns>
    private static Expression S(Expression expression) => new ExpressionSimplifier().Simplify(expression);

    /// <summary>
    /// Simplifies under the historical comparison policy (<see cref="HistoricalComparisonPolicy"/>, mission OCE-I): the simplification
    /// of the public comparer, whose guard keeps every category of user code, the value equalities included.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The simplified expression.</returns>
    private static Expression H(Expression expression) => HistoricalComparisonPolicy.Simplify(expression);

    /// <summary>Formats with the engine's safe formatter.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression expression) => ExpressionTraceFormatter.Format(expression);

    /// <summary>A <see cref="double"/> constant.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The constant.</returns>
    private static ConstantExpression K(double value) => Expression.Constant(value);

    /// <summary>An ordinary product.</summary>
    /// <param name="x">The left operand.</param>
    /// <param name="y">The right operand.</param>
    /// <returns>The product.</returns>
    private static Expression M(Expression x, Expression y) => Expression.Multiply(x, y);

    /// <summary>The carrier of an opaque value: <c>Math.Truncate((value as double?) ?? 1)</c>, inert, evaluating to 1.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The carrier.</returns>
    private static Expression Carrier(object value)
        => Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), K(1)));

    // ---------------------------------------------------------------- P2.2: final cancellations

    /// <summary>The term families of review P2.2: products of an admitted coefficient and of every kind of factor.</summary>
    /// <returns>The name, the factory of a fresh copy, and the parameter of the other terms (its type is the type of the sum).</returns>
    private static IEnumerable<(string Name, Func<Expression> Make, ParameterExpression Other)> Families()
    {
        yield return ("2x", () => M(K(2), X), Q);
        yield return ("x*2", () => M(X, K(2)), Q);
        yield return ("-2x", () => M(K(-2), X), Q);
        yield return ("2(x+y)", () => M(K(2), Expression.Add(X, Y)), Q);
        yield return ("2(x-y)", () => M(K(2), Expression.Subtract(X, Y)), Q);
        yield return ("2(x/y)", () => M(K(2), Expression.Divide(X, Y)), Q);
        yield return ("-3(x/y)", () => M(K(-3), Expression.Divide(X, Y)), Q);
        yield return ("2(x*y)", () => M(K(2), M(X, Y)), Q);
        yield return ("2x*y", () => M(M(K(2), X), Y), Q);
        yield return ("2(x*y*z)", () => M(K(2), M(M(X, Y), Z)), Q);
        yield return ("2sin(x)", () => M(K(2), Expression.Call(Sin, X)), Q);
        yield return ("2(x^2)", () => M(K(2), Expression.Power(X, K(2))), Q);
        yield return ("2((x+y)/z)", () => M(K(2), Expression.Divide(Expression.Add(X, Y), Z)), Q);
        yield return ("2(x/(y+z))", () => M(K(2), Expression.Divide(X, Expression.Add(Y, Z))), Q);
        yield return ("2((x-y)*(y+z))", () => M(K(2), M(Expression.Subtract(X, Y), Expression.Add(Y, Z))), Q);
        yield return ("2(double)i", () => M(K(2), Expression.Convert(I, typeof(double))), Q);
        yield return ("int 3i", () => M(Expression.Constant(3), I), K0);
        yield return ("int 3(i+j)", () => M(Expression.Constant(3), Expression.Add(I, J)), K0);
    }

    /// <summary>
    /// The shapes of review P2.2: the source holding the pair <c>t</c>, <c>-t</c> and the same source without it. The source is built
    /// with one shared occurrence of <c>t</c> or with structural copies.
    /// </summary>
    /// <returns>The name and the builder of the source and of its expected reduction.</returns>
    private static IEnumerable<(string Name, Func<Func<Expression>, bool, ParameterExpression, (Expression Source, Expression Reduced)> Build)> Shapes()
    {
        static Expression Other(ParameterExpression q) => q.Type == typeof(int) ? J : W;
        static Expression Five(ParameterExpression q) => q.Type == typeof(int) ? M(Expression.Constant(5), J) : M(K(5), W);
        static Expression Opaque(ParameterExpression q)
        {
            Expression carrier = Carrier(new object());
            return q.Type == typeof(int) ? Expression.Convert(carrier, typeof(int)) : carrier;
        }

        yield return ("t-t", (t, shared, q) =>
        {
            Expression a = t();
            return (Expression.Subtract(a, shared ? a : t()), Expression.Constant(Convert.ChangeType(0, q.Type), q.Type));
        });
        yield return ("q+t-t", (t, shared, q) => { Expression a = t(); return (Expression.Subtract(Expression.Add(q, a), shared ? a : t()), q); });
        yield return ("q-t+t", (t, shared, q) => { Expression a = t(); return (Expression.Add(Expression.Subtract(q, a), shared ? a : t()), q); });
        yield return ("q+t-t-t", (t, shared, q) =>
        {
            Expression a = t();
            return (Expression.Subtract(Expression.Subtract(Expression.Add(q, a), shared ? a : t()), shared ? a : t()), Expression.Subtract(q, shared ? a : t()));
        });
        yield return ("q-t-t+t", (t, shared, q) =>
        {
            Expression a = t();
            return (Expression.Add(Expression.Subtract(Expression.Subtract(q, a), shared ? a : t()), shared ? a : t()), Expression.Subtract(q, shared ? a : t()));
        });
        yield return ("q+(t-t)", (t, shared, q) => { Expression a = t(); return (Expression.Add(q, Expression.Subtract(a, shared ? a : t())), q); });
        yield return ("(q-t)-(w-t)", (t, shared, q) =>
        {
            Expression a = t();
            return (Expression.Subtract(Expression.Subtract(q, a), Expression.Subtract(Other(q), shared ? a : t())), Expression.Subtract(q, Other(q)));
        });
        yield return ("refused (q+t-t)+o", (t, shared, q) =>
        {
            Expression a = t(), o = Opaque(q);
            return (Expression.Add(Expression.Subtract(Expression.Add(q, a), shared ? a : t()), o), Expression.Add(q, o));
        });
        yield return ("refused (q-t+t)+o", (t, shared, q) =>
        {
            Expression a = t(), o = Opaque(q);
            return (Expression.Add(Expression.Add(Expression.Subtract(q, a), shared ? a : t()), o), Expression.Add(q, o));
        });
        yield return ("linear 5w-t+t", (t, shared, q) =>
        {
            Expression a = t();
            return (Expression.Add(Expression.Subtract(Five(q), a), shared ? a : t()), Five(q));
        });
        yield return ("factorable 2q+2w-t+t", (t, shared, q) =>
        {
            Expression a = t();
            Expression head = q.Type == typeof(int)
                ? Expression.Add(M(Expression.Constant(2), q), M(Expression.Constant(2), J))
                : Expression.Add(M(K(2), q), M(K(2), W));
            return (Expression.Add(Expression.Subtract(head, a), shared ? a : t()), head);
        });
    }

    /// <summary>
    /// Review P2.2: under the dual convention, the pair <c>t</c>, <c>-t</c> cancels in every shape, for every factor kind, whether
    /// <c>t</c> is shared or copied, free or bound: the result is the simplification of the source without the pair, as on the
    /// historical engine. Before the review a factor the monomial merge does not take (a quotient, a conversion, a sum in a chain
    /// proven distinct) left <c>(-2 * (x / y)) + (2 * (x / y))</c>, the subtracted occurrence having been normalized before the
    /// grouping of the final cancellation.
    /// </summary>
    [TestMethod]
    public void FinalCancellations_AreThoseOfTheHistoricalEngine()
    {
        var failures = new List<string>();
        int checkedCases = 0;
        foreach ((string family, Func<Expression> make, ParameterExpression other) in Families())
        {
            foreach ((string shape, var build) in Shapes())
            {
                foreach (bool shared in new[] { false, true })
                {
                    (Expression source, Expression reduced) = build(make, shared, other);
                    foreach (bool bound in new[] { false, true })
                    {
                        ParameterExpression[] parameters = other.Type == typeof(int) ? [I, J, K0] : [Q, W, X, Y, Z, I];
                        Expression Wrap(Expression body) => bound ? Expression.Lambda(body, parameters) : body;
                        string dual = Text(S(Wrap(source)));
                        string expected = Text(S(Wrap(reduced)));
                        string historical = HistoricalSignConvention.Run(() => Text(S(Wrap(source))));
                        string historicalExpected = HistoricalSignConvention.Run(() => Text(S(Wrap(reduced))));
                        checkedCases++;
                        if (historical != historicalExpected) continue;
                        if (dual != expected) failures.Add($"{family} {shape} {(shared ? "shared" : "copies")} {(bound ? "bound" : "free")}: {dual} instead of {expected}");
                    }
                }
            }
        }

        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures.Take(20)));
        Assert.IsTrue(checkedCases > 700);
    }

    /// <summary>
    /// Review P2.2: the final cancellation groups the products of one factor by the magnitude of their coefficient, so the value
    /// classes cancel whatever their physical sign: <c>(2 * f) + (-2 * f)</c> is the cancellation <c>(2 * f) - (2 * f)</c>, which
    /// the historical engine reaches through the binary factoring of the level; a product of another factor is kept.
    /// </summary>
    [TestMethod]
    public void FinalCancellation_GroupsByValueClass()
    {
        Expression f = Expression.Divide(X, Y);
        Assert.AreEqual("q", Text(S(Expression.Add(Expression.Add(Q, M(K(2), f)), M(K(-2), f)))));
        Assert.AreEqual("q", Text(S(Expression.Add(Expression.Add(Q, M(K(-2), f)), M(K(2), Expression.Divide(X, Y))))));
        Assert.AreEqual("q + (2 * (x / y))", Text(S(Expression.Add(Expression.Add(Expression.Add(Q, M(K(2), f)), M(K(-2), f)), M(K(2), f)))));

        // Another magnitude (the binary factoring sums the coefficients), the other side (the product is prepared with its coefficient first), another factor (kept).
        Assert.AreEqual("q + (0 - (x / y))", Text(S(Expression.Add(Expression.Add(Q, M(K(2), f)), M(K(-3), f)))));
        Assert.AreEqual("q", Text(S(Expression.Add(Expression.Add(Q, M(K(2), f)), M(f, K(-2))))), "the preparation of the product puts its coefficient first");
        // Another factor: no cancellation. Mission SIGN-P1 (§33) factors the opposite coefficients of the pair as its negated
        // placement is factored; the historical result (kept unfactored) is pinned with that factoring switched off.
        Expression otherFactor = Expression.Add(Expression.Add(Q, M(K(2), f)), M(K(-2), Expression.Divide(Y, X)));
        Expression otherNegated = Expression.Add(Expression.Add(Q, M(K(2), f)), Expression.Negate(M(K(2), Expression.Divide(Y, X))));
        Assert.AreEqual("q + (2 * ((0 - (y / x)) + (x / y)))", Text(S(otherFactor)));
        Assert.AreEqual(Text(S(otherNegated)), Text(S(otherFactor)));
        Assert.AreEqual("q + ((-2 * (y / x)) + (2 * (x / y)))", ExpressionSimplifierOppositeCoefficientTests.Historical(() => Text(S(otherFactor))));

        // The historical engine reaches the same result through the binary factoring of the level.
        Assert.AreEqual("q", HistoricalSignConvention.Run(() => Text(S(Expression.Add(Expression.Add(Q, M(K(2), f)), M(K(-2), f))))));
    }

    // ---------------------------------------------------------------- P2.3: derivation of the magnitude keys

    /// <summary>The factors and scopes of review P2.3: free, bound, homonymous and composite factors under several scopes.</summary>
    /// <returns>A name, a factor and the enclosing scopes it is keyed under.</returns>
    private static IEnumerable<(string Name, Expression Factor, ParameterExpression[][] Scopes)> KeyFactors()
    {
        ParameterExpression x2 = Expression.Parameter(typeof(double), "x");
        yield return ("free x", X, []);
        yield return ("bound x", X, [[X, Y]]);
        yield return ("bound x, outer scope", X, [[Z], [X, Y]]);
        yield return ("homonym x (free)", x2, []);
        yield return ("homonym x (bound)", x2, [[X, x2]]);
        yield return ("sum", Expression.Add(X, Y), [[X, Y]]);
        yield return ("quotient", Expression.Divide(X, Expression.Add(Y, Z)), []);
        yield return ("product", M(X, M(Y, Z)), [[Y], [X, Z]]);
        yield return ("call", Expression.Call(Sin, X), []);
        yield return ("power", Expression.Power(X, K(2)), [[X]]);
    }

    /// <summary>
    /// Review P2.3: for a product with a negative admitted coefficient, the key derived by replacing the coefficient
    /// (<see cref="ExpressionCanonicalOrder.TryDeriveWithBinaryOperand"/>) orders exactly as the key built from the product of the
    /// magnitude, coefficient on the left or on the right, for every admitted type, free, bound, homonymous and composite factors,
    /// under several scopes; the original key is unchanged and still orders as the negative product.
    /// </summary>
    [TestMethod]
    public void DerivedMagnitudeKeys_OrderAsTheBuiltKeys()
    {
        var probes = new List<Expression> { X, Y, M(K(3), X), M(X, K(3)), M(K(-3), X), Expression.Add(X, Y), K(2) };
        foreach ((string name, Expression doubleFactor, ParameterExpression[][] scopes) in KeyFactors())
        {
            foreach ((Type type, object negative, object magnitude) in new (Type, object, object)[]
            {
                (typeof(double), -2.5, 2.5), (typeof(float), -2.5f, 2.5f), (typeof(int), -7, 7), (typeof(long), -7L, 7L), (typeof(short), (short)-7, (short)7),
            })
            {
                Expression factor = type == typeof(double) ? doubleFactor : Expression.Parameter(type, "u");
                foreach (bool left in new[] { true, false })
                {
                    ConstantExpression negativeConstant = Expression.Constant(negative, type);
                    ConstantExpression magnitudeConstant = Expression.Constant(magnitude, type);
                    Expression negativeProduct = left ? M(negativeConstant, factor) : M(factor, negativeConstant);
                    Expression magnitudeProduct = left ? M(magnitudeConstant, factor) : M(factor, magnitudeConstant);
                    string label = $"{name} {type.Name} {(left ? "left" : "right")}";

                    ExpressionCanonicalOrder.KeyNode real = ExpressionCanonicalOrder.BuildKeyFromSnapshot(negativeProduct, scopes);
                    Assert.IsTrue(ExpressionCanonicalOrder.TryDeriveWithBinaryOperand(real, left, magnitudeConstant, scopes, out ExpressionCanonicalOrder.KeyNode? derived), label);
                    ExpressionCanonicalOrder.KeyNode built = ExpressionCanonicalOrder.BuildKeyFromSnapshot(magnitudeProduct, scopes);

                    Assert.AreEqual(0, derived!.CompareTo(built), label);
                    Assert.AreEqual(0, built.CompareTo(derived), label);
                    Assert.AreNotEqual(0, real.CompareTo(derived), label);
                    Assert.AreEqual(0, real.CompareTo(ExpressionCanonicalOrder.BuildKeyFromSnapshot(negativeProduct, scopes)), label + ": the original key is unchanged");

                    if (type != typeof(double)) continue;
                    foreach (Expression probe in probes)
                    {
                        ExpressionCanonicalOrder.KeyNode probeKey = ExpressionCanonicalOrder.BuildKeyFromSnapshot(probe, scopes);
                        Assert.AreEqual(Math.Sign(built.CompareTo(probeKey)), Math.Sign(derived.CompareTo(probeKey)), $"{label} against {Text(probe)}");
                        Assert.AreEqual(Math.Sign(probeKey.CompareTo(built)), Math.Sign(probeKey.CompareTo(derived)), $"{Text(probe)} against {label}");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Review P2.3: a key that is not the key of a binary node is never derived, and the derivation of a shared product's key leaves
    /// the key of every other use of that product unchanged.
    /// </summary>
    [TestMethod]
    public void DerivedKeys_NeverAlterTheKeysOfTheirNode()
    {
        ParameterExpression[][] scopes = [];
        Assert.IsFalse(ExpressionCanonicalOrder.TryDeriveWithBinaryOperand(ExpressionCanonicalOrder.BuildKeyFromSnapshot(X, scopes), true, K(2), scopes, out _));
        Assert.IsFalse(ExpressionCanonicalOrder.TryDeriveWithBinaryOperand(ExpressionCanonicalOrder.BuildKeyFromSnapshot(K(-2), scopes), true, K(2), scopes, out _));

        Expression shared = M(K(-2), Expression.Divide(X, Y));
        ExpressionCanonicalOrder.KeyNode before = ExpressionCanonicalOrder.BuildKeyFromSnapshot(shared, scopes);
        int hashBefore = ExpressionComparer.Default.GetHashCode(shared);

        // The engine derives the magnitude key of the shared product in each sum; its own structure, equality and hash are unchanged.
        Expression sum = Expression.Add(Expression.Add(Q, shared), M(shared, Expression.Subtract(W, shared)));
        Expression once = S(sum);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(once, S(once)), Text(once));
        Assert.AreEqual(0, before.CompareTo(ExpressionCanonicalOrder.BuildKeyFromSnapshot(shared, scopes)));
        Assert.AreEqual(hashBefore, ExpressionComparer.Default.GetHashCode(shared));
        Assert.IsTrue(ExpressionComparer.Default.Equals(shared, M(K(-2), Expression.Divide(X, Y))));
        Assert.IsFalse(ExpressionComparer.Default.Equals(shared, M(K(2), Expression.Divide(X, Y))));
        Assert.AreNotEqual(ExpressionComparer.Default.GetHashCode(shared), ExpressionComparer.Default.GetHashCode(M(K(2), Expression.Divide(X, Y))));
    }

    /// <summary>
    /// Review P2.3: the magnitude key derived for an added product with a negative coefficient orders that term only; it is never
    /// stored as the key of the product in the operation's metadata table. The same instance <c>-2 * x</c> is a term of the sum and
    /// the argument of <c>sin</c> in the same canonicalization: the function-like terms are ordered by the real keys of their
    /// arguments, <c>sin(-2 * x)</c> before <c>sin(2 * x)</c>, as on the historical engine; a stored magnitude key would tie them and
    /// keep the collection order.
    /// </summary>
    [TestMethod]
    public void DerivedKeys_AreNeverStoredAsTheKeysOfTheirNode()
    {
        Expression negative = M(K(-2), X);
        Expression positive = M(K(2), X);
        Expression source = Expression.Add(Expression.Add(Q, negative), Expression.Add(Expression.Call(Sin, positive), Expression.Call(Sin, negative)));

        string dual = Text(S(source));
        string historical = HistoricalSignConvention.Run(() => Text(S(source)));
        int Order(string text) => Math.Sign(text.IndexOf("Sin(-2 * x)", StringComparison.Ordinal) - text.IndexOf("Sin(2 * x)", StringComparison.Ordinal));

        Assert.IsTrue(dual.Contains("Sin(-2 * x)", StringComparison.Ordinal) && dual.Contains("Sin(2 * x)", StringComparison.Ordinal), dual);
        Assert.AreEqual(-1, Order(historical), historical);
        Assert.AreEqual(Order(historical), Order(dual), dual);
        Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(S(source), S(S(source))), dual);
    }

    // ---------------------------------------------------------------- P2.1: prepared operands of the construction site

    /// <summary>
    /// Review P2.1: the construction site of <c>AdditionWithNegate</c> gives, through the prepared-operand path (free parameters, the
    /// comparison kept the prepared form of the other operand), the tree the unprepared path gives (inside a lambda without
    /// parameters, where the comparison keeps no form): the kept form is what preparing the operand again builds.
    /// </summary>
    /// <param name="n">The number of subtracted factored products.</param>
    [TestMethod]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(5)]
    [DataRow(8)]
    public void ConstructionSite_PreparedAndUnpreparedPathsAgree(int n)
    {
        ParameterExpression[] xs = Enumerable.Range(1, n).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        Expression factored = Expression.Divide(Q, W);
        foreach (Expression x in xs) factored = Expression.Subtract(factored, M(K(2), Expression.Add(x, Z)));
        Expression[] sources =
        [
            factored,
            Expression.Add(M(K(-2), X), Expression.Negate(M(K(2), Y))),
            Expression.Add(Expression.Negate(M(K(2), Y)), M(K(-2), X)),
            Expression.Add(M(K(-1e300), Expression.Add(K(1), X)), Expression.Negate(M(K(1e300), X))),
        ];
        foreach (Expression source in sources)
        {
            Expression prepared = S(source);
            Expression unprepared = ((LambdaExpression)S(Expression.Lambda(source))).Body;
            Assert.AreEqual(Text(unprepared), Text(prepared), Text(source));
            Assert.IsTrue(ExpressionComparer.StructuralEqualsRaw(prepared, S(prepared)), Text(prepared));
        }
    }

    // ---------------------------------------------------------------- P1.2: user code

    /// <summary>A value whose equality is user code (an override), counting its calls.</summary>
    private sealed class UserEquality
    {
        /// <summary>The number of calls of <see cref="Equals(object?)"/> and <see cref="GetHashCode"/>.</summary>
        public int Calls;

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            Calls++;
            return ReferenceEquals(this, obj);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            Calls++;
            return 1;
        }
    }

    /// <summary>A value overriding <see cref="GetHashCode"/> only.</summary>
    private sealed class UserHash
    {
        /// <inheritdoc/>
        public override int GetHashCode() => 3;

        /// <inheritdoc/>
        public override bool Equals(object? obj) => base.Equals(obj);
    }

    /// <summary>A value with the equality of <see cref="object"/> (reference identity, no user code).</summary>
    private sealed class PlainValue
    {
    }

    /// <summary>A record: its equality is generated, user code.</summary>
    /// <param name="Value">A value.</param>
    private sealed record RecordValue(int Value);

    /// <summary>An extension node.</summary>
    private sealed class Extension : Expression
    {
        /// <inheritdoc/>
        public override ExpressionType NodeType => ExpressionType.Extension;

        /// <inheritdoc/>
        public override Type Type => typeof(double);
    }

    /// <summary>
    /// Review P1.2: the walk that decides whether an operation can run user code: a constant whose comparison may call user code
    /// (an override of <c>Equals</c> or <c>GetHashCode</c>, a record, a structure), wherever it is in the tree, or an extension node;
    /// never a numeric constant, a known-safe value, a primitive, <see cref="decimal"/> or a value with the equality of
    /// <see cref="object"/>.
    /// </summary>
    [TestMethod]
    public void UserCodeReach_ClassifiesConstantsAndNodes()
    {
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(null));
        foreach (object value in new object[] { 1.5, 2, "text", true, 'c', DayOfWeek.Monday, 1.5m, new object(), new PlainValue(), new int[1] })
        {
            Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(M(K(2), Carrier(value))), value.GetType().Name);
        }

        foreach (object value in new object[] { new UserEquality(), new UserHash(), new RecordValue(1), DateTime.UnixEpoch, (1, 2), Guid.Empty })
        {
            Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(M(K(2), Carrier(value))), value.GetType().Name);
        }

        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(Expression.Add(X, new Extension())));
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(Expression.Constant(null, typeof(UserEquality))));

        // Every node kind is walked: the constant is found below a binding, an initializer, a switch case, a handler, a block.
        Expression user = Expression.Constant(new UserEquality(), typeof(object));
        ParameterExpression local = Expression.Variable(typeof(object), "local");
        Expression[] holders =
        [
            Expression.MemberInit(Expression.New(typeof(Holder)), Expression.Bind(typeof(Holder).GetField(nameof(Holder.Value))!, user)),
            Expression.MemberInit(Expression.New(typeof(Holder)), Expression.MemberBind(typeof(Holder).GetField(nameof(Holder.Inner))!, Expression.Bind(typeof(Holder).GetField(nameof(Holder.Value))!, user))),
            Expression.ListInit(Expression.New(typeof(List<object>)), user),
            Expression.Switch(X, K(0), Expression.SwitchCase(Expression.Condition(Expression.Equal(user, user), K(1), K(2)), K(1))),
            Expression.TryCatch(K(1), Expression.Catch(typeof(Exception), Expression.Block(user, K(2)))),
            Expression.Block([local], Expression.Assign(local, user), K(1)),
            Expression.Lambda(Expression.Invoke(Expression.Lambda(user))),
            Expression.NewArrayInit(typeof(object), user),
            Expression.Loop(Expression.Break(Expression.Label(typeof(object)), user), Expression.Label(typeof(object))),
        ];
        foreach (Expression holder in holders) Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(holder), holder.NodeType.ToString());
    }

    /// <summary>A base type overriding <see cref="Equals(object?)"/> and <see cref="GetHashCode"/>.</summary>
    private class OverridingBase
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj) => ReferenceEquals(this, obj);

        /// <inheritdoc/>
        public override int GetHashCode() => 7;
    }

    /// <summary>A type inheriting the overrides of its base.</summary>
    private sealed class InheritingOverride : OverridingBase
    {
    }

    /// <summary>A type hiding <see cref="object.Equals(object?)"/> instead of overriding it.</summary>
    private sealed class HidingEquals
    {
        /// <summary>Hides the equality of <see cref="object"/> (never called through a virtual call).</summary>
        /// <param name="obj">The other object.</param>
        /// <returns>Always <see langword="false"/>.</returns>
        public new bool Equals(object? obj) => false;
    }

    /// <summary>A type with a typed equality only (<see cref="IEquatable{T}"/>), whose <c>Equals(object)</c> is the one of <see cref="object"/>.</summary>
    private sealed class TypedEqualityOnly : IEquatable<TypedEqualityOnly>
    {
        /// <inheritdoc/>
        public bool Equals(TypedEqualityOnly? other) => ReferenceEquals(this, other);
    }

    /// <summary>A structure holding a user reference (its inherited <see cref="ValueType.Equals(object?)"/> compares it).</summary>
    /// <param name="Value">The reference.</param>
    private readonly record struct Wrapper(UserEquality Value);

    /// <summary>A structure without any override holding a user reference: the inherited <see cref="ValueType.Equals(object?)"/> calls its <c>Equals</c>.</summary>
    private struct PlainWrapper
    {
        /// <summary>The reference.</summary>
        public UserEquality Value;
    }

    /// <summary>A reference type with the equality of <see cref="object"/> whose conversions are user code.</summary>
    private sealed class ConvertibleValue : IConvertible
    {
        /// <inheritdoc/>
        public TypeCode GetTypeCode() => TypeCode.Object;

        /// <inheritdoc/>
        public bool ToBoolean(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public byte ToByte(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public char ToChar(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public DateTime ToDateTime(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public decimal ToDecimal(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public double ToDouble(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public short ToInt16(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public int ToInt32(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public long ToInt64(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public sbyte ToSByte(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public float ToSingle(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public string ToString(IFormatProvider? provider) => "convertible";

        /// <inheritdoc/>
        public object ToType(Type conversionType, IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public ushort ToUInt16(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public uint ToUInt32(IFormatProvider? provider) => throw new InvalidOperationException();

        /// <inheritdoc/>
        public ulong ToUInt64(IFormatProvider? provider) => throw new InvalidOperationException();
    }

    /// <summary>
    /// Final review of PR #732, P1: the classification follows the paths of the comparer and of the rules: an inherited override, a
    /// hiding method (conservatively), a structure holding a user reference, a convertible or numeric-like reference type, a value
    /// declared <see cref="object"/>, a boxed primitive, and a type object foreign to the runtime; a typed equality alone
    /// (<see cref="IEquatable{T}"/>) is not called by the comparer, which calls <c>Equals(object)</c>.
    /// </summary>
    [TestMethod]
    public void UserCodeReach_FollowsTheComparerAndTheRules()
    {
        Expression Holding(object value) => M(K(2), Carrier(value));
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(Holding(new InheritingOverride())));
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(Holding(new HidingEquals())));
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(Holding(new Wrapper(new UserEquality()))));
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(Holding(new PlainWrapper { Value = new UserEquality() })));
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(Holding(new ConvertibleValue())));
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(Holding(new System.Numerics.Complex(1, 2))));
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(Holding(new TypedEqualityOnly())));
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(Holding(42)));
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(Expression.Constant(2.5, typeof(object))));
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(Expression.Constant(2.5m)));

        // A type object foreign to the runtime: the comparer's x.Type != y.Type runs its equality.
        Assert.IsTrue(ExpressionUserCodeReach.MayReachUserCode(Expression.TypeIs(Expression.Constant("s"), new System.Reflection.TypeDelegator(typeof(string)))));
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(Expression.TypeIs(Expression.Constant("s"), typeof(string))));

        // The guard follows: a chain over a convertible value keeps the historical form, over a typed-equality value takes the convention.
        Expression Chain(object value) => Expression.Subtract(Expression.Subtract(M(K(100), Carrier(value)), M(K(3), Carrier(value))), M(K(4), X));
        StringAssert.Contains(Text(S(Chain(new ConvertibleValue()))), "0 - (4 * x)");
        StringAssert.Contains(Text(S(Chain(new TypedEqualityOnly()))), "-4 * x");
    }

    /// <summary>
    /// Final review of PR #732, P4: the cost of the guard. An operation without a term the convention would rewrite walks nothing; an
    /// operation walks its input once, however many comparisons and nested operations it makes; the walk visits each distinct object
    /// once.
    /// </summary>
    [TestMethod]
    public void UserCodeReach_IsDecidedOncePerOperationChain()
    {
        (long Scans, long Visits) Measure(Expression source)
        {
            var statistics = new SimplificationMetadataStatistics();
            ExpressionSimplifier.MetadataStatistics = statistics;
            try
            {
                S(source);
            }
            finally
            {
                ExpressionSimplifier.MetadataStatistics = null;
            }

            return (statistics.UserCodeReachScans, statistics.UserCodeReachVisits);
        }

        // No candidate: no walk.
        Assert.AreEqual(0, Measure(Expression.Add(Expression.Add(Q, W), M(K(2), X))).Scans);

        // A refused chain of subtracted factored products: many comparisons and nested operations, one walk of the input.
        ParameterExpression[] xs = Enumerable.Range(1, 12).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        Expression factored = Expression.Divide(Q, W);
        foreach (Expression x in xs) factored = Expression.Subtract(factored, M(K(2), Expression.Add(x, Z)));
        (long scans, long visits) = Measure(factored);
        Assert.AreEqual(1, scans);
        Assert.AreEqual(DistinctNodes(factored), visits, "one visit per distinct node of the input");

        // A chain over plain objects (no user code) whose comparisons simplify sub-chains with subtracted products: the nested
        // comparer operations share the decision of the simplification, one walk in all.
        Expression plainChain = Expression.Subtract(Expression.Subtract(M(K(100), Carrier(new object())), M(K(3), Carrier(new object()))), M(K(4), X));
        for (int index = 5; index < 12; index++) plainChain = Expression.Subtract(plainChain, M(K(index), Expression.Parameter(typeof(double), "p" + index)));
        Assert.AreEqual(1, Measure(plainChain).Scans);

        // A shared DAG of 2^40 occurrences: one walk, a visit per distinct node.
        Expression dag = Expression.Subtract(X, M(K(2), Y));
        for (int level = 0; level < 40; level++) dag = Expression.Add(dag, dag);
        Assert.IsFalse(ExpressionUserCodeReach.MayReachUserCode(dag));
    }

    /// <summary>Counts the distinct nodes of a tree (by reference).</summary>
    /// <param name="root">The tree.</param>
    /// <returns>The number of distinct nodes.</returns>
    private static int DistinctNodes(Expression root)
    {
        var seen = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<Expression>([root]);
        while (pending.Count > 0)
        {
            Expression node = pending.Pop();
            if (!seen.Add(node)) continue;
            if (node is BinaryExpression binary) { pending.Push(binary.Left); pending.Push(binary.Right); }
        }

        return seen.Count;
    }
    /// <summary>A holder for the binding and initializer cases of <see cref="UserCodeReach_ClassifiesConstantsAndNodes"/>.</summary>
    public sealed class Holder
    {
        /// <summary>A value.</summary>
        public object? Value;

        /// <summary>A nested holder.</summary>
        public Holder Inner = null!;
    }

    /// <summary>
    /// Review P1.2: an operation whose input holds a constant whose comparison may call user code keeps the historical
    /// canonicalization (and counts the suspension); one whose opaque value has the equality of <see cref="object"/> takes the
    /// convention.
    /// </summary>
    [TestMethod]
    public void UserCodeGuard_KeepsTheHistoricalFormOnlyWhereUserCodeIsReachable()
    {
        Expression Chain(object first, object second) => Expression.Subtract(Expression.Subtract(M(K(100), Carrier(first)), M(K(3), Carrier(second))), M(K(4), X));

        var user = new UserEquality();
        Expression guarded = Chain(user, new UserEquality());
        Assert.AreEqual(HistoricalSignConvention.Run(() => Text(H(Chain(user, new UserEquality())))), Text(H(guarded)));
        StringAssert.Contains(Text(H(guarded)), "0 - (4 * x)");

        // Mission OCE-I: a public simplification calls no value equality, so its guard does not count one: the same chain takes the
        // convention there; a value that may run user code when converted still suspends it.
        StringAssert.Contains(Text(S(guarded)), "-4 * x");
        StringAssert.Contains(Text(S(Chain(new System.Numerics.BigInteger(5), new UserEquality()))), "0 - (4 * x)");

        Expression plain = Chain(new PlainValue(), new PlainValue());
        StringAssert.Contains(Text(S(plain)), "-4 * x");
        StringAssert.Contains(Text(S(plain)), "-3 * ");

        // The suspension is counted, once per canonicalization that had a candidate.
        var statistics = new SimplificationMetadataStatistics();
        ExpressionSimplifier.MetadataStatistics = statistics;
        try
        {
            H(Chain(new UserEquality(), new UserEquality()));
        }
        finally
        {
            ExpressionSimplifier.MetadataStatistics = null;
        }

        Assert.IsTrue(statistics.DualSuspensions > 0);
        Assert.AreEqual(0, statistics.DualNormalizedTerms);
    }

    /// <summary>
    /// Review P1.2: the decision belongs to the operation chain. A public call made by user code while such an operation runs (a
    /// constant's own <c>Equals</c> simplifying a plain tree) gets the historical form, as on <c>master</c>; the same call made
    /// outside any operation gets the convention. A derived simplifier's nested public call decides on its own input.
    /// </summary>
    [TestMethod]
    public void UserCodeGuard_IsInheritedByNestedOperations()
    {
        Expression plain = Expression.Subtract(Expression.Subtract(M(K(2), Y), M(K(3), Z)), M(K(4), W));
        string dual = Text(S(plain));
        string historical = HistoricalSignConvention.Run(() => Text(S(plain)));
        Assert.AreNotEqual(dual, historical);

        // Mission OCE-I: only an operation of the public comparer still calls the constants' equality, so the re-entrant call is
        // made from its simplification (historical policy). The public simplification started by that user code is algebraic: a
        // decision of another policy is never shared, and its link to the enclosing decision only counts the categories of the
        // algebraic policy, which a value equality is not; it takes the convention (on master it got the historical form).
        var observed = new List<string>();
        var reentrant = new ReentrantValue(() => observed.Add(Text(S(plain))));
        H(Expression.Subtract(Expression.Subtract(M(K(100), Carrier(reentrant)), M(K(3), Carrier(new ReentrantValue(null)))), M(K(4), X)));
        Assert.IsTrue(observed.Count > 0, "the constant was compared");
        CollectionAssert.AreEqual(Enumerable.Repeat(dual, observed.Count).ToArray(), observed);

        // When the enclosing input also holds a value that may run user code when converted (a category of the algebraic policy),
        // the link suspends the convention of the nested public simplification: the historical form.
        observed.Clear();
        H(Expression.Subtract(Expression.Subtract(M(K(100), Carrier(reentrant)), M(K(3), Carrier(new ReentrantValue(null)))), M(K(4), Carrier(new System.Numerics.BigInteger(7)))));
        Assert.IsTrue(observed.Count > 0, "the constant was compared");
        CollectionAssert.AreEqual(Enumerable.Repeat(historical, observed.Count).ToArray(), observed);

        // A derived simplifier: its nested public calls decide on their own input. A value equality is not user code an algebraic
        // operation reaches (OCE-I), so the tree holding one takes the convention like the plain one; a convertible value keeps the
        // historical form.
        Expression userTree = Expression.Subtract(M(K(2), Carrier(new UserEquality())), M(K(3), Y));
        var derived = new NestingSimplifier(plain, userTree);
        derived.Simplify(Expression.Add(Q, W));
        Assert.AreEqual(dual, derived.PlainResult);
        Assert.AreEqual(Text(S(userTree)), derived.UserResult);
        Assert.AreNotEqual(HistoricalSignConvention.Run(() => Text(S(userTree))), derived.UserResult);
        Expression convertibleTree = Expression.Subtract(M(K(2), Carrier(new System.Numerics.BigInteger(3))), M(K(3), Y));
        var convertible = new NestingSimplifier(plain, convertibleTree);
        convertible.Simplify(Expression.Add(Q, W));
        Assert.AreEqual(HistoricalSignConvention.Run(() => Text(S(convertibleTree))), convertible.UserResult);

        // A derived simplifier whose own input may run user code of the algebraic categories (a convertible value): its nested plain
        // call is linked to that decision (historical form); a value equality alone no longer links it.
        var guarded = new NestingSimplifier(plain, plain);
        guarded.Simplify(Expression.Subtract(Expression.Subtract(M(K(100), Carrier(new System.Numerics.BigInteger(9))), M(K(3), Carrier(new UserEquality()))), M(K(4), X)));
        Assert.AreEqual(historical, guarded.PlainResult);
        var unguarded = new NestingSimplifier(plain, plain);
        unguarded.Simplify(Expression.Subtract(Expression.Subtract(M(K(100), Carrier(new UserEquality())), M(K(3), Carrier(new UserEquality()))), M(K(4), X)));
        Assert.AreEqual(dual, unguarded.PlainResult);
    }

    /// <summary>A value whose <see cref="Equals(object?)"/> runs a callback (re-entrant user code).</summary>
    private sealed class ReentrantValue(Action? callback)
    {
        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            callback?.Invoke();
            return ReferenceEquals(this, obj);
        }

        /// <inheritdoc/>
        public override int GetHashCode() => 5;
    }

    /// <summary>A derived simplifier whose preparation makes two nested public calls, once.</summary>
    private sealed class NestingSimplifier(Expression plain, Expression user) : ExpressionSimplifier
    {
        /// <summary>The nested result of the plain tree.</summary>
        public string? PlainResult { get; private set; }

        /// <summary>The nested result of the tree holding user code.</summary>
        public string? UserResult { get; private set; }

        /// <inheritdoc/>
        protected override Expression PrepareExpression(Expression e)
        {
            if (PlainResult is null)
            {
                PlainResult = Text(new ExpressionSimplifier().Simplify(plain));
                UserResult = Text(new ExpressionSimplifier().Simplify(user));
            }

            return base.PrepareExpression(e);
        }
    }
}
