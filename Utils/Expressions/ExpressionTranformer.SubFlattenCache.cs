using System;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace Utils.Expressions;

/// <summary>
/// The sub-flatten cache of <see cref="ExpressionTransformer"/> (mission FLATTEN-SUBCACHE, <see cref="CacheSubFlattenAttribute"/>): while
/// a rule declaring a group runs (or a transformer of this assembly activates it explicitly), the extractions of that group's chains are
/// kept by node identity and reused, and a consumer may associate an opaque analysis with a node. Generic: the engine knows the groups,
/// the extractions, the node identities, the scopes and the budgets, never what a consumer stores (see
/// <c>docs/expressions/FlattenArchitecture.md</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Lifetime.</b> A cache belongs to one public operation and one plan: it lives in the operation's session
/// (<see cref="ExpressionResourceBudget.Session.SubFlattenCache"/>), which every nested public operation detaches and restores (an
/// independent simplification, a comparison started by a rule, a re-entrant call from user code start without it), and it is created by
/// the outermost activation and dropped when that activation ends, whatever the outcome (a <c>finally</c>). A nested activation of the
/// same plan (a sum inside a factor of a sum) shares it: its entries stay until the outermost activation ends. An activation of another
/// plan (another transformer type joining the operation) installs a cache of its own for its duration and never reads the other one.
/// </para>
/// <para>
/// <b>Laziness and bounds.</b> No table is allocated before a first entry; an extraction is retained only for a group with an active
/// declaration. At most <see cref="SubFlattenCacheMaxEntries"/> extractions and <see cref="SubFlattenCacheMaxRetainedTerms"/> terms in all
/// are retained (a comb of products would otherwise retain the quadratic total of its prefixes), and at most
/// <see cref="SubFlattenCacheMaxAnnotations"/> annotations; past a bound an extraction is still made and used, only not retained.
/// </para>
/// <para>
/// <b>Budgets.</b> A retained extraction is read at one structural visit per term (plus one for the lookup): a chain whose extraction
/// visited every occurrence of a shared node still costs, when reused, at least one visit per occurrence, so the protections against
/// exponential DAGs keep their order; only the crossed nodes are not walked again.
/// </para>
/// <para>
/// <b>Immutability.</b> A retained terms array is never handed to a rule: each rule receives a copy (the historical path without a cache
/// keeps handing the engine's own array to the last rule). Internal consumers read it through a read-only span.
/// </para>
/// </remarks>
public abstract partial class ExpressionTransformer
{
    /// <summary>The largest number of extractions one sub-flatten cache retains.</summary>
    internal const int SubFlattenCacheMaxEntries = 4096;

    /// <summary>The largest total number of terms one sub-flatten cache retains.</summary>
    internal const long SubFlattenCacheMaxRetainedTerms = 1 << 16;

    /// <summary>The largest number of consumer annotations one sub-flatten cache retains.</summary>
    internal const int SubFlattenCacheMaxAnnotations = 4096;

    /// <summary>Backing field of <see cref="SubFlattenCacheDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_subFlattenCacheDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the sub-flatten scopes are ignored (no cache is ever created, every extraction is physical):
    /// the engine as before mission FLATTEN-SUBCACHE, to compare the cache's transparency. Audits and tests only; <see langword="false"/>
    /// by default.
    /// </summary>
    internal static bool SubFlattenCacheDisabled
    {
        get => t_subFlattenCacheDisabled;
        set => t_subFlattenCacheDisabled = value;
    }

    /// <summary>The retained extractions and annotations of one operation and one plan. Mutable, private to one thread.</summary>
    private sealed class SubFlattenCache
    {
        /// <summary>The retained extractions, per group index, created on first entry.</summary>
        private Dictionary<Expression, FlattenedChain>?[]? _chains;

        /// <summary>The consumer annotations, per group index, created on first entry.</summary>
        private Dictionary<Expression, object>?[]? _annotations;

        /// <summary>The number of retained extractions.</summary>
        private int _entries;

        /// <summary>The number of retained annotations.</summary>
        private int _annotationCount;

        /// <summary>The total number of retained terms.</summary>
        private long _retainedTerms;

        /// <summary>Initializes a cache for <paramref name="plan"/>.</summary>
        /// <param name="plan">The plan whose groups and crossings the entries follow.</param>
        public SubFlattenCache(TransformPlan plan)
        {
            Plan = plan;
            Active = new int[plan.FlattenGroupCount];
        }

        /// <summary>Gets the plan whose groups and crossings the entries follow.</summary>
        public TransformPlan Plan { get; }

        /// <summary>Gets the number of active declarations of each group, by group index.</summary>
        public int[] Active { get; }

        /// <summary>Gets the total number of retained terms.</summary>
        public long RetainedTerms => _retainedTerms;

        /// <summary>Gets the retained extraction of <paramref name="node"/> for <paramref name="group"/>.</summary>
        /// <param name="group">The group.</param>
        /// <param name="node">The root of the chain, by identity.</param>
        /// <param name="chain">The retained extraction.</param>
        /// <returns><see langword="true"/> when one is retained.</returns>
        public bool TryGetChain(FlattenGroup group, Expression node, out FlattenedChain? chain)
        {
            chain = null;
            return _chains?[group.Index] is { } table && table.TryGetValue(node, out chain);
        }

        /// <summary>Retains <paramref name="chain"/> for <paramref name="node"/>, replacing <paramref name="replaced"/> when given.</summary>
        /// <param name="group">The group.</param>
        /// <param name="node">The root of the chain.</param>
        /// <param name="chain">The extraction.</param>
        /// <param name="replaced">The entry it replaces (the same chain without its provenance), or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> when retained; <see langword="false"/> when a bound is reached.</returns>
        public bool TryStore(FlattenGroup group, Expression node, FlattenedChain chain, FlattenedChain? replaced)
        {
            long terms = _retainedTerms - (replaced?.Terms.Length ?? 0) + chain.Terms.Length;
            if (replaced is null && _entries >= SubFlattenCacheMaxEntries || terms > SubFlattenCacheMaxRetainedTerms) return false;
            _chains ??= new Dictionary<Expression, FlattenedChain>?[Active.Length];
            (_chains[group.Index] ??= new Dictionary<Expression, FlattenedChain>(ReferenceEqualityComparer.Instance))[node] = chain;
            if (replaced is null) _entries++;
            _retainedTerms = terms;
            return true;
        }

        /// <summary>Gets the annotation a consumer associated with <paramref name="node"/> for <paramref name="group"/>.</summary>
        /// <param name="group">The group.</param>
        /// <param name="node">The node, by identity.</param>
        /// <param name="annotation">The annotation.</param>
        /// <returns><see langword="true"/> when one is retained.</returns>
        public bool TryGetAnnotation(FlattenGroup group, Expression node, out object? annotation)
        {
            annotation = null;
            return _annotations?[group.Index] is { } table && table.TryGetValue(node, out annotation);
        }

        /// <summary>Associates <paramref name="annotation"/> with <paramref name="node"/> for <paramref name="group"/>.</summary>
        /// <param name="group">The group.</param>
        /// <param name="node">The node.</param>
        /// <param name="annotation">The annotation, opaque to the engine.</param>
        /// <returns><see langword="true"/> when retained; <see langword="false"/> when the bound is reached.</returns>
        public bool TryStoreAnnotation(FlattenGroup group, Expression node, object annotation)
        {
            _annotations ??= new Dictionary<Expression, object>?[Active.Length];
            Dictionary<Expression, object> table = _annotations[group.Index] ??= new Dictionary<Expression, object>(ReferenceEqualityComparer.Instance);
            if (table.ContainsKey(node))
            {
                table[node] = annotation;
                return true;
            }

            if (_annotationCount >= SubFlattenCacheMaxAnnotations) return false;
            table.Add(node, annotation);
            _annotationCount++;
            return true;
        }
    }

    /// <summary>
    /// An active sub-flatten scope (see <see cref="EnterSubFlattenScope(FlattenGroup[])"/>): disposing it ends the activation, and the
    /// outermost one drops the cache it created. A default value is an activation that did nothing (no operation, no group).
    /// </summary>
    internal readonly struct SubFlattenScope : IDisposable
    {
        /// <summary>The session of the operation, or <see langword="null"/> for an activation that did nothing.</summary>
        private readonly ExpressionResourceBudget.Session? _session;

        /// <summary>The cache the activation used.</summary>
        private readonly object? _cache;

        /// <summary>The value of the session's cache before the activation.</summary>
        private readonly object? _previous;

        /// <summary>The groups activated.</summary>
        private readonly object? _groups;

        /// <summary>Initializes an activation.</summary>
        /// <param name="session">The session of the operation.</param>
        /// <param name="cache">The cache used.</param>
        /// <param name="previous">The value of the session's cache before the activation.</param>
        /// <param name="groups">The groups activated.</param>
        internal SubFlattenScope(ExpressionResourceBudget.Session session, object cache, object? previous, object groups)
        {
            _session = session;
            _cache = cache;
            _previous = previous;
            _groups = groups;
        }

        /// <summary>Ends the activation: the groups' counts decrease and a cache this activation created is dropped.</summary>
        public void Dispose()
        {
            if (_session is null) return;
            var cache = (SubFlattenCache)_cache!;
            foreach (FlattenGroup group in (FlattenGroup[])_groups!) cache.Active[group.Index]--;

            // The outermost activation of the plan installed the cache: it is dropped (and a cache of another plan it hid is back).
            if (!ReferenceEquals(_previous, cache)) _session.SubFlattenCache = _previous;
        }
    }

    /// <summary>
    /// Activates the retention of the extractions of <paramref name="groups"/> for the current operation and this transformer's plan
    /// (a rule declaring them is about to run). Joins the cache of the operation when it belongs to this plan; otherwise installs one
    /// for the duration of the scope (hiding a cache of another plan). Without a running operation nothing is activated.
    /// </summary>
    /// <param name="groups">The groups to retain.</param>
    /// <returns>The scope, to dispose in a <c>finally</c>.</returns>
    private SubFlattenScope EnterSubFlattenScope(FlattenGroup[] groups)
    {
        if (t_subFlattenCacheDisabled || ExpressionResourceBudget.ActiveSession is not { } session) return default;
        object? previous = session.SubFlattenCache;
        if (previous is not SubFlattenCache cache || !ReferenceEquals(cache.Plan, _transformPlan))
        {
            cache = new SubFlattenCache(_transformPlan);
            session.SubFlattenCache = cache;
            if (t_cacheStatistics is { } created) created.CacheCreations++;
        }

        foreach (FlattenGroup group in groups) cache.Active[group.Index]++;
        if (t_cacheStatistics is { } statistics) statistics.ScopeActivations++;
        return new SubFlattenScope(session, cache, previous, groups);
    }

    /// <summary>
    /// Activates explicitly the retention of the group whose direct operation is <paramref name="directOperation"/>, for a treatment
    /// of a transformer of this assembly that consumes that group's extractions outside a rule declaring it (the finishing of a refused
    /// chain, for example). Nothing is activated when the plan declares no such group or no operation is running.
    /// </summary>
    /// <param name="directOperation">The direct operation of the group.</param>
    /// <returns>The scope, to dispose in a <c>finally</c>.</returns>
    internal SubFlattenScope EnterSubFlattenScope(ExpressionType directOperation)
        => FindFlattenGroup(directOperation) is { } group ? EnterSubFlattenScope([group]) : default;

    /// <summary>Gets the group of the plan whose direct operation is <paramref name="directOperation"/>.</summary>
    /// <param name="directOperation">A direct operation.</param>
    /// <returns>The group, or <see langword="null"/>.</returns>
    private FlattenGroup? FindFlattenGroup(ExpressionType directOperation)
        => _transformPlan.GetFlattenOperator(directOperation) is { Arity: 2, Group: { } group } && group.Direct == directOperation ? group : null;

    /// <summary>Gets the cache of the operation when it belongs to this plan and retains <paramref name="group"/>.</summary>
    /// <param name="group">A group of the plan.</param>
    /// <returns>The cache, or <see langword="null"/>.</returns>
    private SubFlattenCache? ActiveSubFlattenCache(FlattenGroup group)
        => ExpressionResourceBudget.ActiveSession?.SubFlattenCache is SubFlattenCache cache
            && ReferenceEquals(cache.Plan, _transformPlan)
            && cache.Active[group.Index] > 0
                ? cache
                : null;

    /// <summary>
    /// The central access to the extraction of the chain rooted at <paramref name="node"/>: a retained extraction when the group is
    /// retained by an active scope and one compatible with the request exists (an extraction with its provenance answers a request
    /// without), otherwise a physical extraction, retained when the group is retained and the bounds allow it.
    /// </summary>
    /// <param name="node">The root of the chain.</param>
    /// <param name="root">Its descriptor.</param>
    /// <param name="group">Its group.</param>
    /// <param name="keepProvenance">Whether the reconstruction of the chain is needed.</param>
    /// <param name="retained">Whether the returned chain is retained by a cache (its arrays must then never reach a rule).</param>
    /// <returns>The chain.</returns>
    /// <exception cref="ExpressionResourceLimitException">The structural budget is exhausted.</exception>
    private FlattenedChain GetOrExtractFlattenedChain(Expression node, FlattenOperator root, FlattenGroup group, bool keepProvenance, out bool retained)
    {
        SubFlattenCache? cache = ActiveSubFlattenCache(group);
        if (cache is null)
        {
            retained = false;
            return FlattenedChain.Extract(this, node, root, group, keepProvenance);
        }

        FlattenCacheStatistics? statistics = t_cacheStatistics;
        if (statistics is not null)
        {
            statistics.CacheRequests++;
            if (keepProvenance) statistics.ProvenanceRequests++;
        }

        // The lookup, then one structural visit per term read: a reused extraction keeps the order of cost of its occurrences.
        ExpressionResourceBudget.ConsumeStructuralVisit();
        if (cache.TryGetChain(group, node, out FlattenedChain? kept) && (!keepProvenance || kept!.HasProvenance))
        {
            for (int i = 0; i < kept!.Terms.Length; i++) ExpressionResourceBudget.ConsumeStructuralVisit();
            if (statistics is not null) statistics.CacheHits++;
            retained = true;
            return kept;
        }

        if (statistics is not null) statistics.CacheMisses++;
        FlattenedChain chain = FlattenedChain.Extract(this, node, root, group, keepProvenance);
        retained = cache.TryStore(group, node, chain, kept);
        if (statistics is not null)
        {
            if (!retained) statistics.StoreRefusals++;
            else if (kept is null) statistics.CacheStores++;
            else statistics.ProvenanceUpgrades++;
            statistics.MaxRetainedTerms = Math.Max(statistics.MaxRetainedTerms, cache.RetainedTerms);
        }

        return chain;
    }

    /// <summary>
    /// Gets the annotation a consumer of this assembly associated with <paramref name="node"/> in the cache of the group of
    /// <paramref name="directOperation"/>, when that group is retained by an active scope of this plan. The engine never reads it.
    /// </summary>
    /// <param name="directOperation">The direct operation of the group.</param>
    /// <param name="node">The node, by identity.</param>
    /// <param name="annotation">The annotation.</param>
    /// <returns><see langword="true"/> when one is retained.</returns>
    internal bool TryGetSubFlattenAnnotation(ExpressionType directOperation, Expression node, out object? annotation)
    {
        annotation = null;
        if (FindFlattenGroup(directOperation) is not { } group || ActiveSubFlattenCache(group) is not { } cache) return false;
        bool found = cache.TryGetAnnotation(group, node, out annotation);
        if (t_cacheStatistics is { } statistics)
        {
            if (found) statistics.AnnotationHits++;
            else statistics.AnnotationMisses++;
        }

        return found;
    }

    /// <summary>
    /// Associates <paramref name="annotation"/> with <paramref name="node"/> in the cache of the group of <paramref name="directOperation"/>,
    /// when that group is retained by an active scope of this plan; otherwise nothing is kept. The engine never reads it; the consumer
    /// is responsible for its validity (it is dropped with the cache).
    /// </summary>
    /// <param name="directOperation">The direct operation of the group.</param>
    /// <param name="node">The node, by identity.</param>
    /// <param name="annotation">The annotation.</param>
    /// <returns><see langword="true"/> when retained.</returns>
    internal bool TryStoreSubFlattenAnnotation(ExpressionType directOperation, Expression node, object annotation)
    {
        if (FindFlattenGroup(directOperation) is not { } group || ActiveSubFlattenCache(group) is not { } cache) return false;
        bool stored = cache.TryStoreAnnotation(group, node, annotation);
        if (t_cacheStatistics is { } statistics)
        {
            if (stored) statistics.AnnotationStores++;
            else statistics.AnnotationRefusals++;
        }

        return stored;
    }

    /// <summary>Gets whether the group of <paramref name="directOperation"/> is retained by an active scope of this plan (tests and consumers).</summary>
    /// <param name="directOperation">The direct operation of the group.</param>
    /// <returns><see langword="true"/> when its extractions are retained.</returns>
    internal bool IsSubFlattenRetained(ExpressionType directOperation)
        => FindFlattenGroup(directOperation) is { } group && ActiveSubFlattenCache(group) is not null;
}
