namespace Utils.Expressions;

/// <summary>
/// Opt-in counters of the generic Flatten extractions and of the sub-flatten cache (mission FLATTEN-SUBCACHE,
/// <see cref="CacheSubFlattenAttribute"/>), for audits and tests: installed on the current thread through
/// <see cref="ExpressionTransformer.CacheStatistics"/>. Without an installed instance nothing is counted, so the
/// uninstrumented path pays one thread-static read per counted event only. Data only.
/// </summary>
internal sealed class FlattenCacheStatistics
{
    /// <summary>The physical extractions of a chain (<c>FlattenedChain.Extract</c>), every group and every caller.</summary>
    public long Extractions;

    /// <summary>The nodes those extractions examined (crossed nodes and operands, every occurrence of a shared node).</summary>
    public long ExtractedNodes;

    /// <summary>The extractions requested through the central access while a cache scope of the group was active.</summary>
    public long CacheRequests;

    /// <summary>The requests answered by a retained extraction.</summary>
    public long CacheHits;

    /// <summary>The requests that found no compatible retained extraction.</summary>
    public long CacheMisses;

    /// <summary>The extractions retained by a cache.</summary>
    public long CacheStores;

    /// <summary>The extractions not retained because a bound of the cache was reached.</summary>
    public long StoreRefusals;

    /// <summary>The largest number of terms retained by one cache at a time.</summary>
    public long MaxRetainedTerms;

    /// <summary>The requests that needed the provenance of a chain (its reconstruction).</summary>
    public long ProvenanceRequests;

    /// <summary>The retained extractions replaced by one carrying the provenance.</summary>
    public long ProvenanceUpgrades;

    /// <summary>The activations of a cache scope (a rule declaring <see cref="CacheSubFlattenAttribute"/>, or an internal activation).</summary>
    public long ScopeActivations;

    /// <summary>The caches created (an activation that found no cache of its plan in the operation).</summary>
    public long CacheCreations;

    /// <summary>The copies of a terms array handed to a rule.</summary>
    public long ArrayCopies;

    /// <summary>The consumer annotations stored (an analysis a consumer associates with a node, opaque to the engine).</summary>
    public long AnnotationStores;

    /// <summary>The consumer annotations found again.</summary>
    public long AnnotationHits;

    /// <summary>The consumer annotations looked up without success.</summary>
    public long AnnotationMisses;

    /// <summary>The consumer annotations not stored because a bound of the cache was reached.</summary>
    public long AnnotationRefusals;
}
