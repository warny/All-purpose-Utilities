using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Mission FLATTEN-SUBCACHE: the generic sub-flatten cache of <see cref="ExpressionTransformer"/> declared by
/// <see cref="CacheSubFlattenAttribute"/>. The probes are transformers of their own (no simplifier rule involved): an additive rule
/// declaring the multiplicative group reads the factors of its terms through the engine's internal extraction, a multiplicative rule
/// records (and may corrupt) the arrays it receives. Declarations, activation, reuse, provenance, immutability, DAG occurrences,
/// bounds, budgets and isolation are checked through the engine's opt-in counters.
/// </summary>
[TestClass]
public class ExpressionTransformerSubFlattenCacheTests
{
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");
    private static readonly ParameterExpression B = Expression.Parameter(typeof(double), "b");
    private static readonly ParameterExpression C = Expression.Parameter(typeof(double), "c");
    private static readonly ParameterExpression D = Expression.Parameter(typeof(double), "d");

    /// <summary>
    /// The base of the probes: copies every node, and lets a test run code inside the additive rule (<see cref="InsideSum"/>) and
    /// see every multiplicative chain a rule receives (<see cref="Products"/>).
    /// </summary>
    private abstract class Probe : ExpressionTransformer
    {
        /// <summary>Gets or sets the code run inside the additive rule, with the terms it received.</summary>
        public Action<Probe, FlattenedTerm[]>? InsideSum { get; set; }

        /// <summary>Gets or sets the code run by the multiplicative rule on the array it received, before it declines.</summary>
        public Action<FlattenedTerm[]>? OnProduct { get; set; }

        /// <summary>Gets whether the multiplicative group was retained each time the multiplicative rule ran.</summary>
        public List<bool> RetainedInProducts { get; } = [];

        /// <inheritdoc/>
        public override Expression Transform(Expression expression) => TransformCore(expression);

        /// <inheritdoc/>
        protected override Expression PrepareExpression(Expression e) => TransformCore(e);

        /// <inheritdoc/>
        protected override Expression FinalizeExpression(Expression e, Expression[] parameters) => CopyExpression(e, parameters);

        /// <summary>Transforms a node from inside a rule (the preparation a real rule makes).</summary>
        /// <param name="e">The node.</param>
        /// <returns>The result.</returns>
        public Expression Prepare(Expression e) => TransformCore(e);

        /// <summary>Exposes the engine's internal extraction.</summary>
        /// <param name="node">A node.</param>
        /// <returns>The terms, copied, or <see langword="null"/> when the node roots no chain.</returns>
        public FlattenedTerm[]? Extract(Expression node) => TryExtractFlattenedChain(node, out ReadOnlySpan<FlattenedTerm> terms) ? terms.ToArray() : null;

        /// <summary>Exposes <see cref="ExpressionTransformer.RebuildFlattenedChain"/>.</summary>
        /// <param name="source">The root of a chain.</param>
        /// <param name="operands">The new operands.</param>
        /// <returns>The rebuilt chain.</returns>
        public Expression Rebuild(Expression source, IReadOnlyList<Expression> operands) => RebuildFlattenedChain(source, operands);

        /// <summary>Whether the multiplicative group is retained now (a fresh product extracted twice is read again from the cache).</summary>
        public bool ProductsRetained => Retained(Expression.Multiply(Expression.Parameter(typeof(double), "t"), Expression.Parameter(typeof(double), "u")));

        /// <summary>Whether the additive group is retained now (a fresh sum extracted twice is read again from the cache).</summary>
        public bool SumsRetained => Retained(Expression.Add(Expression.Parameter(typeof(double), "t"), Expression.Parameter(typeof(double), "u")));

        /// <summary>
        /// Whether the group of <paramref name="probe"/> is retained now: the probe, a node no other code holds, is extracted twice, and
        /// the second extraction is a reuse only when the group is retained. The counters of the caller are kept aside meanwhile.
        /// </summary>
        /// <param name="probe">A fresh chain root.</param>
        /// <returns><see langword="true"/> when the group is retained.</returns>
        private bool Retained(Expression probe)
        {
            FlattenCacheStatistics? caller = CacheStatistics;
            var statistics = new FlattenCacheStatistics();
            CacheStatistics = statistics;
            try
            {
                Extract(probe);
                Extract(probe);
            }
            finally
            {
                CacheStatistics = caller;
            }

            return statistics.CacheHits > 0;
        }

        /// <summary>The multiplicative rule: records, runs <see cref="OnProduct"/>, declines.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Multiply, ExpressionType.Divide)]
        protected Expression? Product(Expression source, FlattenedTerm[] terms)
        {
            RetainedInProducts.Add(ProductsRetained);
            OnProduct?.Invoke(terms);
            return null;
        }

        /// <summary>Runs <see cref="InsideSum"/> and declines.</summary>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        protected Expression? RunInsideSum(FlattenedTerm[] terms)
        {
            InsideSum?.Invoke(this, terms);
            return null;
        }
    }

    /// <summary>An additive rule declaring the multiplicative group.</summary>
    private sealed class Caching : Probe
    {
        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        [CacheSubFlatten(ExpressionType.Multiply)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => RunInsideSum(terms);
    }

    /// <summary>The same additive rule without the declaration.</summary>
    private sealed class NotCaching : Probe
    {
        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => RunInsideSum(terms);
    }

    /// <summary>
    /// Reciprocal declarations: the additive rule retains the products, a second multiplicative rule retains the sums. A dependency is
    /// a retention, never an execution: both are allowed.
    /// </summary>
    private sealed class Reciprocal : Probe
    {
        /// <summary>Whether the sums were retained while the second multiplicative rule ran.</summary>
        public bool SumsRetainedInProduct { get; private set; }

        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        [CacheSubFlatten(ExpressionType.Multiply)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => RunInsideSum(terms);

        /// <summary>A second rule of the multiplicative group, retaining the sums.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Multiply, ExpressionType.Divide)]
        [CacheSubFlatten(ExpressionType.Add)]
        private Expression? ProductRetainingSums(Expression source, FlattenedTerm[] terms)
        {
            SumsRetainedInProduct |= SumsRetained;
            return null;
        }
    }

    /// <summary>
    /// D2: a nested activation of another group (a product rule retaining the sums, run while the sum rule prepares a term) retains it
    /// for its own duration only: back in the sum rule, the sums are no longer retained and the products still are.
    /// </summary>
    [TestMethod]
    public void NestedActivations_EndWithTheirScope()
    {
        Expression product = Expression.Multiply(A, B);
        var probe = new Reciprocal();
        bool sumsAfter = true, productsAfter = false;
        probe.InsideSum = (p, _) =>
        {
            p.Prepare(product);
            sumsAfter = p.SumsRetained;
            productsAfter = p.ProductsRetained;
        };
        probe.Transform(Expression.Add(product, C));
        Assert.IsTrue(probe.SumsRetainedInProduct, "the sums are retained while the product rule runs");
        Assert.IsFalse(sumsAfter, "the nested activation ended with its scope");
        Assert.IsTrue(productsAfter, "the enclosing activation is intact");
    }

    /// <summary>Runs <paramref name="action"/> with fresh engine counters and returns them.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The counters.</returns>
    private static FlattenCacheStatistics Count(Action action)
    {
        var statistics = new FlattenCacheStatistics();
        ExpressionTransformer.CacheStatistics = statistics;
        try
        {
            action();
        }
        finally
        {
            ExpressionTransformer.CacheStatistics = null;
        }

        return statistics;
    }

    /// <summary>A balanced sum of <paramref name="terms"/> from <paramref name="start"/> (inclusive) to <paramref name="end"/> (exclusive).</summary>
    /// <param name="terms">The terms.</param>
    /// <param name="start">The first index.</param>
    /// <param name="end">The index after the last.</param>
    /// <returns>The sum.</returns>
    private static Expression Balanced(Expression[] terms, int start, int end)
        => end - start == 1 ? terms[start] : Expression.Add(Balanced(terms, start, (start + end) / 2), Balanced(terms, (start + end) / 2, end));

    /// <summary>Renders terms as <c>Operation:operand</c>.</summary>
    /// <param name="terms">The terms.</param>
    /// <returns>The rendering.</returns>
    private static string Render(IEnumerable<FlattenedTerm> terms) => string.Join(" ", terms.Select(static term => $"{term.Operation}:{term.Operand}"));

    // ---------------------------------------------------------------- 17.1: declarations

    /// <summary>A sub-flatten declaration on a method without <see cref="FlattenAttribute"/>.</summary>
    private sealed class Orphan : Probe
    {
        /// <summary>Not a flatten rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [CacheSubFlatten(ExpressionType.Multiply)]
        private Expression? Lost(Expression source, FlattenedTerm[] terms) => null;
    }

    /// <summary>A declaration naming the inverse operation of the multiplicative group.</summary>
    private sealed class NamesInverse : Probe
    {
        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        [CacheSubFlatten(ExpressionType.Divide)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => null;
    }

    /// <summary>A declaration naming an operation no group declares.</summary>
    private sealed class NamesUnknown : Probe
    {
        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        [CacheSubFlatten(ExpressionType.Or)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => null;
    }

    /// <summary>A declaration naming the rule's own group.</summary>
    private sealed class NamesOwnGroup : Probe
    {
        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        [CacheSubFlatten(ExpressionType.Add)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => null;
    }

    /// <summary>A declaration repeated.</summary>
    private sealed class NamesTwice : Probe
    {
        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        [CacheSubFlatten(ExpressionType.Multiply)]
        [CacheSubFlatten(ExpressionType.Multiply)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => null;
    }

    /// <summary>A static method carrying the declaration.</summary>
    private sealed class StaticDeclaration : Probe
    {
        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => null;

        /// <summary>A static method.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [CacheSubFlatten(ExpressionType.Multiply)]
        private static Expression? Static(Expression source, FlattenedTerm[] terms) => null;
    }

    /// <summary>A declaration naming a unary operator of the multiplicative group.</summary>
    private sealed class NamesUnary : ExpressionTransformer
    {
        /// <inheritdoc/>
        public override Expression Transform(Expression expression) => TransformCore(expression);

        /// <summary>The multiplicative rule with a unary inverter.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Multiply, ExpressionType.Divide, ExpressionType.Negate)]
        private Expression? Product(Expression source, FlattenedTerm[] terms) => null;

        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        [CacheSubFlatten(ExpressionType.Negate)]
        private Expression? Sum(Expression source, FlattenedTerm[] terms) => null;
    }

    /// <summary>
    /// 17.1: the invalid declarations fail the construction of the transformer, each with its reason; a declaration that names the
    /// direct operation of another group is valid.
    /// </summary>
    [TestMethod]
    public void InvalidDeclarations_FailThePlan()
    {
        (Func<object> Create, string Reason)[] cases =
        [
            (() => new Orphan(), "without a FlattenAttribute"),
            (() => new NamesInverse(), "the inverse operation"),
            (() => new NamesUnknown(), "the direct operation of no flatten group"),
            (() => new NamesOwnGroup(), "the rule's own group"),
            (() => new NamesTwice(), "more than once"),
            (() => new StaticDeclaration(), "must be an instance method"),
            (() => new NamesUnary(), "a unary operator"),
        ];
        foreach ((Func<object> create, string reason) in cases)
        {
            InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(() => create());
            StringAssert.Contains(exception.Message, reason);
        }

        Assert.IsNotNull(new Caching());
    }

    /// <summary>A base whose additive rule declares the cache.</summary>
    private class DeclaringBase : Probe
    {
        /// <summary>The additive rule.</summary>
        /// <param name="source">The root.</param>
        /// <param name="terms">The terms.</param>
        /// <returns><see langword="null"/>.</returns>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        [CacheSubFlatten(ExpressionType.Multiply)]
        protected virtual Expression? Sum(Expression source, FlattenedTerm[] terms) => RunInsideSum(terms);
    }

    /// <summary>An override without any attribute: the base's effective declaration applies.</summary>
    private sealed class PlainOverride : DeclaringBase
    {
        /// <inheritdoc/>
        protected override Expression? Sum(Expression source, FlattenedTerm[] terms) => RunInsideSum(terms);
    }

    /// <summary>An override with its own <see cref="FlattenAttribute"/> and no sub-flatten declaration: the base's is not merged.</summary>
    private sealed class RedeclaringOverride : DeclaringBase
    {
        /// <inheritdoc/>
        [Flatten(ExpressionType.Add, ExpressionType.Subtract)]
        protected override Expression? Sum(Expression source, FlattenedTerm[] terms) => RunInsideSum(terms);
    }

    /// <summary>An override that adds a sub-flatten declaration without a <see cref="FlattenAttribute"/>: rejected.</summary>
    private sealed class OrphanOverride : DeclaringBase
    {
        /// <inheritdoc/>
        [CacheSubFlatten(ExpressionType.Multiply)]
        protected override Expression? Sum(Expression source, FlattenedTerm[] terms) => RunInsideSum(terms);
    }

    /// <summary>
    /// 17.1 (inheritance): the declarations of the level carrying the effective <see cref="FlattenAttribute"/> are read alone, as for
    /// <see cref="FlattenUnaryAttribute"/>: an override without attributes keeps the base's, an override redeclaring the rule without a
    /// sub-flatten declaration has none, and an override adding one without a <see cref="FlattenAttribute"/> is rejected.
    /// </summary>
    [TestMethod]
    public void Inheritance_FollowsTheEffectiveDeclaration()
    {
        Expression sum = Expression.Add(Expression.Multiply(A, B), C);
        foreach ((Probe probe, bool retained) in new (Probe, bool)[] { (new PlainOverride(), true), (new RedeclaringOverride(), false), (new DeclaringBase(), true) })
        {
            bool seen = false;
            probe.InsideSum = (p, _) => seen = p.ProductsRetained;
            probe.Transform(sum);
            Assert.AreEqual(retained, seen, probe.GetType().Name);
        }

        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => new OrphanOverride()).Message, "without a FlattenAttribute");
    }

    // ---------------------------------------------------------------- 17.2: activation and reuse

    /// <summary>
    /// 17.2: the group is retained only while the declaring rule runs; a transformer without declaration, or with a declaration whose
    /// group is never extracted, creates no table entry; an extraction repeated inside the scope is read again from the cache.
    /// </summary>
    [TestMethod]
    public void Activation_IsScopedAndLazy_AndRepeatedExtractionsAreReused()
    {
        Expression product = Expression.Multiply(Expression.Multiply(A, B), C);
        Expression sum = Expression.Add(product, D);

        var caching = new Caching();
        string? first = null, second = null;
        caching.InsideSum = (p, _) =>
        {
            Assert.IsTrue(p.ProductsRetained);
            first = Render(p.Extract(product)!);
            second = Render(p.Extract(product)!);

            // A group the rule does not declare (its own additive group here) is never retained.
            Expression sum = Expression.Add(A, Expression.Add(B, C));
            p.Extract(sum);
            p.Extract(sum);
        };
        FlattenCacheStatistics withCache = Count(() => caching.Transform(sum));
        Assert.AreEqual(first, second);
        Assert.AreEqual("Multiply:a Multiply:b Multiply:c", first);
        Assert.AreEqual(1, withCache.CacheHits, "the second extraction is reused");
        Assert.AreEqual(2, withCache.CacheRequests, "only the declared group goes through the cache");
        Assert.AreEqual(1, withCache.CacheStores);
        Assert.IsTrue(caching.RetainedInProducts.Count > 0 && caching.RetainedInProducts.All(static retained => !retained), "outside the rule, nothing is retained");

        var notCaching = new NotCaching();
        notCaching.InsideSum = (p, _) =>
        {
            Assert.IsFalse(p.ProductsRetained);
            p.Extract(product);
            p.Extract(product);
        };
        FlattenCacheStatistics without = Count(() => notCaching.Transform(sum));
        Assert.AreEqual(0, without.ScopeActivations + without.CacheCreations + without.CacheRequests + without.CacheStores);

        // A declaration whose group is never extracted creates the scope only: no entry.
        var idle = new Caching();
        FlattenCacheStatistics unused = Count(() => idle.Transform(Expression.Add(A, B)));
        Assert.AreEqual(0, unused.CacheStores + unused.CacheRequests);

        // The switch of the audits: no scope at all, the same terms.
        ExpressionTransformer.SubFlattenCacheDisabled = true;
        try
        {
            var disabled = new Caching();
            string? disabledTerms = null;
            disabled.InsideSum = (p, _) => disabledTerms = Render(p.Extract(product)!);
            FlattenCacheStatistics off = Count(() => disabled.Transform(sum));
            Assert.AreEqual(first, disabledTerms);
            Assert.AreEqual(0, off.ScopeActivations + off.CacheStores);
        }
        finally
        {
            ExpressionTransformer.SubFlattenCacheDisabled = false;
        }
    }

    // ---------------------------------------------------------------- 17.4: immutability

    /// <summary>
    /// 17.4: a multiplicative rule that reverses, overwrites and re-orients the array it receives while the extraction is retained
    /// declines; the next consumer still reads the pristine extraction, and the rule received a copy.
    /// </summary>
    [TestMethod]
    public void RulesThatCorruptTheirArray_NeverReachTheCache()
    {
        Expression product = Expression.Multiply(Expression.Divide(A, B), C);
        Expression sum = Expression.Add(product, D);
        var probe = new Caching
        {
            OnProduct = terms =>
            {
                System.Array.Reverse(terms);
                terms[0] = new FlattenedTerm(ExpressionType.Divide, D, 0);
                terms[^1] = new FlattenedTerm(ExpressionType.Multiply, terms[^1].Operand, 7);
            },
        };
        string? after = null;
        probe.InsideSum = (p, _) =>
        {
            Assert.AreEqual("Multiply:a Divide:b Multiply:c", Render(p.Extract(product)!));
            p.Prepare(product);
            after = Render(p.Extract(product)!);
        };
        FlattenCacheStatistics statistics = Count(() => probe.Transform(sum));
        Assert.AreEqual("Multiply:a Divide:b Multiply:c", after);
        Assert.IsTrue(statistics.ArrayCopies > 0, "the rule received a copy of the retained array");
        Assert.IsTrue(statistics.CacheHits >= 2);
    }

    // ---------------------------------------------------------------- 17.5: provenance

    /// <summary>
    /// 17.5: a reconstruction after a simple extraction replaces the entry by one carrying the provenance, rebuilds the very
    /// parentheses and operators, and a simple request is then answered by it.
    /// </summary>
    [TestMethod]
    public void Provenance_IsUpgradedOnDemand()
    {
        Expression product = Expression.Divide(A, Expression.Multiply(B, C));
        Expression sum = Expression.Add(product, D);
        var probe = new Caching();
        Expression? rebuilt = null;
        probe.InsideSum = (p, _) =>
        {
            p.Extract(product);
            rebuilt = p.Rebuild(product, [D, B, A]);
            p.Extract(product);
        };
        FlattenCacheStatistics statistics = Count(() => probe.Transform(sum));
        Assert.AreEqual("(d / (b * a))", rebuilt!.ToString());
        Assert.AreEqual(1, statistics.ProvenanceUpgrades);
        Assert.AreEqual(1, statistics.CacheHits, "the simple request after the upgrade is answered by the provenance entry");
    }

    // ---------------------------------------------------------------- 17.6: DAG occurrences

    /// <summary>
    /// 17.6: the reuse of a shared sub-product keeps every occurrence: <c>p * p</c>, <c>p / p</c> and <c>p * (p * p)</c> with
    /// <c>p = a * b</c> give their four, four and six terms, read from the cache as extracted.
    /// </summary>
    [TestMethod]
    public void SharedNodes_KeepEveryOccurrence()
    {
        Expression p = Expression.Multiply(A, B);
        (Expression Product, string Terms)[] cases =
        [
            (Expression.Multiply(p, p), "Multiply:a Multiply:b Multiply:a Multiply:b"),
            (Expression.Divide(p, p), "Multiply:a Multiply:b Divide:a Divide:b"),
            (Expression.Multiply(p, Expression.Multiply(p, p)), "Multiply:a Multiply:b Multiply:a Multiply:b Multiply:a Multiply:b"),
        ];
        foreach ((Expression product, string expected) in cases)
        {
            var probe = new Caching();
            var seen = new List<string>();
            probe.InsideSum = (q, _) =>
            {
                seen.Add(Render(q.Extract(product)!));
                seen.Add(Render(q.Extract(product)!));
            };
            FlattenCacheStatistics statistics = Count(() => probe.Transform(Expression.Add(product, C)));
            CollectionAssert.AreEqual(new[] { expected, expected }, seen);
            Assert.AreEqual(1, statistics.CacheHits);
        }
    }

    // ---------------------------------------------------------------- Budgets and bounds (F1, F2)

    /// <summary>
    /// F1: a reused extraction costs one structural visit per term read plus the lookup, never less, so the work of a DAG keeps the
    /// order of its occurrences; F2: past the entry bound, extractions are still made and used, only not retained.
    /// </summary>
    [TestMethod]
    public void Reuse_IsCharged_AndTheBoundsHold()
    {
        Expression p = Expression.Multiply(A, B);
        Expression dag = p;
        for (int i = 0; i < 6; i++) dag = Expression.Multiply(dag, dag);
        var probe = new Caching();
        long physical = 0, reused = 0;
        int count = 0;
        probe.InsideSum = (q, _) =>
        {
            long before = ExpressionResourceBudget.StructuralVisits;
            count = q.Extract(dag)!.Length;
            physical = ExpressionResourceBudget.StructuralVisits - before;
            before = ExpressionResourceBudget.StructuralVisits;
            q.Extract(dag);
            reused = ExpressionResourceBudget.StructuralVisits - before;
        };
        probe.Transform(Expression.Add(dag, C));
        Assert.AreEqual(128, count);
        Assert.IsTrue(reused >= count + 1, $"reused {reused} for {count} terms");
        Assert.IsTrue(reused < physical, $"reused {reused}, physical {physical}");

        // More distinct products than the entry bound.
        int products = ExpressionTransformer.SubFlattenCacheMaxEntries + 10;
        Expression[] factors = Enumerable.Range(0, products).Select(i => (Expression)Expression.Multiply(Expression.Parameter(typeof(double), "x" + i), A)).ToArray();
        var wide = new Caching();
        int extracted = 0;
        wide.InsideSum = (q, _) =>
        {
            foreach (Expression factor in factors) extracted += q.Extract(factor)!.Length;
        };
        Expression wideSum = Balanced(factors, 0, factors.Length);
        FlattenCacheStatistics statistics = Count(() => wide.Transform(wideSum));
        Assert.AreEqual(2 * products, extracted);
        Assert.AreEqual(ExpressionTransformer.SubFlattenCacheMaxEntries, statistics.CacheStores);
        Assert.AreEqual(10, statistics.StoreRefusals);
    }

    // ---------------------------------------------------------------- 17.3: isolation

    /// <summary>
    /// 17.3: a public operation started inside the scope (another instance, the same type) does not see the caller's cache; the
    /// caller's scope is intact afterwards; an exception thrown inside the rule releases the scope and leaves no operation running;
    /// concurrent threads keep their own caches.
    /// </summary>
    [TestMethod]
    public void Scopes_AreIsolated_AndReleased()
    {
        Expression product = Expression.Multiply(A, B);
        Expression sum = Expression.Add(product, C);
        var outer = new Caching();
        bool innerSaw = true, outerAfter = false;
        long innerHits = -1;
        outer.InsideSum = (p, _) =>
        {
            p.Extract(product);
            var inner = new NotCaching { InsideSum = (q, _) => innerSaw = q.ProductsRetained };
            ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, inner, sum, null, (inner, sum), static state => state.inner.Transform(state.sum));

            // An independent operation of the same plan creates a cache of its own: the caller's entry is not found there.
            var twin = new Caching
            {
                InsideSum = (q, _) =>
                {
                    var statistics = new FlattenCacheStatistics();
                    ExpressionTransformer.CacheStatistics = statistics;
                    try
                    {
                        q.Extract(product);
                    }
                    finally
                    {
                        ExpressionTransformer.CacheStatistics = null;
                    }

                    innerHits = statistics.CacheHits;
                },
            };
            ExpressionResourceBudget.Run(ExpressionResourceLimits.Default, twin, sum, null, (twin, sum), static state => state.twin.Transform(state.sum));
            outerAfter = p.ProductsRetained;
        };
        outer.Transform(sum);
        Assert.IsFalse(innerSaw, "an independent operation never reads its caller's cache");
        Assert.AreEqual(0, innerHits, "an independent operation of the same plan starts with an empty cache");
        Assert.IsTrue(outerAfter, "the caller's scope survives the nested operation");

        var throwing = new Caching { InsideSum = static (_, _) => throw new InvalidProgramException("inside the rule") };
        Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => throwing.Transform(sum));
        Assert.AreEqual(0, ExpressionResourceBudget.OperationDepth);
        var after = new Caching();
        bool retainedAgain = false;
        after.InsideSum = (p, _) => retainedAgain = p.ProductsRetained;
        after.Transform(sum);
        Assert.IsTrue(retainedAgain);

        string[] results = new string[8];
        Parallel.For(0, results.Length, index =>
        {
            var probe = new Caching();
            Expression local = Expression.Multiply(Expression.Parameter(typeof(double), "t" + index), A);
            probe.InsideSum = (p, _) => results[index] = Render(p.Extract(local)!) + "|" + Render(p.Extract(local)!);
            probe.Transform(Expression.Add(local, C));
        });
        for (int index = 0; index < results.Length; index++) Assert.AreEqual($"Multiply:t{index} Multiply:a|Multiply:t{index} Multiply:a", results[index]);
    }
}
