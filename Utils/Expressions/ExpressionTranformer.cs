using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using static System.Reflection.BindingFlags;
using Utils.Objects;
using Utils.Reflection;

namespace Utils.Expressions;

/// <summary>
/// Provides an abstract base class to transform or rewrite LINQ expression trees.
/// Subclasses may override the transformation logic for specific expression signatures.
/// </summary>
public abstract partial class ExpressionTransformer
{
    /// <summary>
    /// A reference to the <see cref="System.Linq.Expressions.Expression"/> type, used to validate that
    /// a candidate transform method's return type is compatible.
    /// </summary>
    private static readonly Type _typeOfExpression = typeof(Expression);

    /// <summary>
    /// The sentinel value <see cref="ExpressionSignatureAttribute"/> uses for its <c>ExpressionType</c>
    /// to mean "matches any node type" (see <see cref="ExpressionSignatureAttribute.Match(Expression)"/>).
    /// </summary>
    private const ExpressionType WildcardExpressionType = (ExpressionType)(-1);

    /// <summary>
    /// The <see cref="ExpressionSignatureAttribute"/>-derived types shipped in this file, whose
    /// <see cref="ExpressionSignatureAttribute.Match(Expression)"/> override is known — by manual
    /// inspection, see the class-level remarks on <see cref="ExpressionSignatureAttribute"/> — to never
    /// accept a node whose <see cref="Expression.NodeType"/> differs from the <see cref="ExpressionType"/>
    /// declared to the attribute's constructor (or to accept every node type, for the wildcard sentinel).
    /// <see cref="BuildPlan"/> and <see cref="BuildRule"/> use this to decide, respectively, whether a
    /// method-level rule can be safely bucketed by its declared <see cref="ExpressionType"/> and whether a
    /// parameter-level constraint's attribute instance can be safely cached and reused. A third-party
    /// <see cref="ExpressionSignatureAttribute"/> subclass not in this set is not assumed to honor either
    /// invariant, and is instead handled the way the pre-indexing implementation always handled every
    /// rule: evaluated as a candidate for every node type, with a fresh attribute instance re-fetched on
    /// every parameter check.
    /// </summary>
    private static readonly HashSet<Type> _knownSignatureAttributeTypes =
    [
        typeof(ExpressionSignatureAttribute),
        typeof(ExpressionCallSignatureAttribute),
        typeof(ConstantNumericAttribute),
        typeof(ReturnTypeAttribute),
    ];

    /// <summary>
    /// Whether <paramref name="attributeType"/> is one of the <see cref="ExpressionSignatureAttribute"/>
    /// implementations shipped in this file (see <see cref="_knownSignatureAttributeTypes"/>), and
    /// therefore safe to bucket by declared <see cref="ExpressionType"/> and to cache/reuse as a single
    /// instance.
    /// </summary>
    /// <param name="attributeType">The runtime type of an <see cref="ExpressionSignatureAttribute"/> instance.</param>
    /// <returns><see langword="true"/> if known-safe; otherwise <see langword="false"/>.</returns>
    private static bool IsKnownSignatureAttributeType(Type attributeType) => _knownSignatureAttributeTypes.Contains(attributeType);

    /// <summary>
    /// Every value of <see cref="System.Linq.Expressions.ExpressionType"/>, used to eagerly build one
    /// candidate bucket per node type when a transformer's <see cref="TransformPlan"/> is constructed.
    /// </summary>
    private static readonly ExpressionType[] _allExpressionTypes = Enum.GetValues<ExpressionType>();

    /// <summary>
    /// Precomputed, immutable metadata for a single parameter of a transform rule method: its declared
    /// type and (if present) its own <see cref="ExpressionSignatureAttribute"/>-derived constraint.
    /// Replaces repeated <c>ParameterInfo.GetCustomAttributes&lt;T&gt;()</c> calls on every dispatch with
    /// a one-time lookup performed while building the owning <see cref="TransformPlan"/> — but only for
    /// the four <see cref="ExpressionSignatureAttribute"/>-derived attribute types shipped in this file
    /// (<see cref="ExpressionSignatureAttribute"/> itself, <see cref="ExpressionCallSignatureAttribute"/>,
    /// <see cref="ConstantNumericAttribute"/>, <see cref="ReturnTypeAttribute"/>), which are known to be
    /// safe to instantiate once and reuse across every dispatch (their fields are set once in their
    /// constructor and never reassigned, so <c>Match</c> depends only on those fields and the expression
    /// being tested). A parameter carrying a custom, third-party <see cref="ExpressionSignatureAttribute"/>
    /// subclass cannot be assumed stateless this way — a consumer's <c>Match</c> override could legally
    /// depend on mutable instance state — so its instance is deliberately <em>not</em> cached here;
    /// <see cref="UncachedSignatureParameter"/> lets <see cref="CheckParameter"/> keep re-fetching (and
    /// therefore re-constructing) a fresh attribute instance on every check, exactly as the pre-indexing
    /// implementation always did for every parameter attribute.
    /// </summary>
    private readonly struct TransformParameter
    {
        /// <summary>The parameter's declared CLR type.</summary>
        public Type ParameterType { get; }

        /// <summary>
        /// The parameter's own <see cref="ExpressionSignatureAttribute"/>-derived constraint, cached once
        /// because its runtime type is one of the four shipped in this file; <see langword="null"/> when
        /// the parameter carries no such attribute, or when it carries one whose type is not known to be
        /// safe to cache (see <see cref="UncachedSignatureParameter"/>).
        /// </summary>
        public ExpressionSignatureAttribute? Signature { get; }

        /// <summary>
        /// Set instead of <see cref="Signature"/> when the parameter carries an
        /// <see cref="ExpressionSignatureAttribute"/>-derived attribute whose runtime type is not one of
        /// the four shipped in this file: <see cref="CheckParameter"/> re-reads this
        /// <see cref="System.Reflection.ParameterInfo"/>'s attribute on every check instead of reusing a
        /// cached instance, since a custom subclass could be stateful. <see langword="null"/> whenever
        /// <see cref="Signature"/> is set, or when the parameter carries no attribute at all.
        /// </summary>
        public ParameterInfo? UncachedSignatureParameter { get; }

        /// <summary>Initializes a new <see cref="TransformParameter"/>.</summary>
        /// <param name="parameterType">The parameter's declared CLR type.</param>
        /// <param name="signature">The parameter's own signature constraint, if its type is known to be safe to cache.</param>
        /// <param name="uncachedSignatureParameter">
        /// The parameter's <see cref="System.Reflection.ParameterInfo"/>, set only when it carries a
        /// signature constraint whose type is not known to be safe to cache.
        /// </param>
        public TransformParameter(Type parameterType, ExpressionSignatureAttribute? signature, ParameterInfo? uncachedSignatureParameter)
        {
            ParameterType = parameterType;
            Signature = signature;
            UncachedSignatureParameter = uncachedSignatureParameter;
            ExcludesOpaqueNodes = parameterType != typeof(Expression)
                && parameterType.Assembly == typeof(Expression).Assembly
                && typeof(Expression).IsAssignableFrom(parameterType);
        }

        /// <summary>
        /// Whether this parameter's type is a framework node class (<see cref="ConstantExpression"/>,
        /// <see cref="BinaryExpression"/>, …): an argument assignable to it is never an extension node (ETC R4), so the opacity
        /// test of <see cref="CheckParameter"/> can be skipped on the hot rule-matching path. Computed once.
        /// </summary>
        public bool ExcludesOpaqueNodes { get; }
    }

    /// <summary>
    /// The shape of the argument list a transform rule method expects, precomputed once so
    /// <see cref="TryInvokeTransformMethod"/> can dispatch on a simple enum instead of re-inspecting
    /// parameter count and types on every call.
    /// </summary>
    private enum InvocationKind
    {
        /// <summary>
        /// The method declares no parameters. It can never actually be reached (a rule always needs at
        /// least the node parameter, and <see cref="TryTransform(TransformContext, TransformRule[], ExpressionTraceSession?, out Expression?)"/> reads the first logical argument before
        /// invocation is attempted), preserved only to mirror this pre-existing (unreachable) case.
        /// </summary>
        None,

        /// <summary>The method declares exactly one parameter: the node itself.</summary>
        Single,

        /// <summary>
        /// The method's second parameter is exactly <c>Expression[]</c>: it receives the full prepared
        /// sub-expression array instead of positional typed parameters.
        /// </summary>
        ExpressionArray,

        /// <summary>The method declares more than one parameter, matched and passed positionally.</summary>
        Positional,

        /// <summary>
        /// A <see cref="FlattenAttribute"/> rule: it receives the flattened chain (<c>FlattenedTerm[]</c>), preceded by the
        /// source node when it declares two parameters, and followed by its group's <see cref="FlattenRuleDispatcher"/> when it
        /// declares three. Never a candidate of the per-node-type buckets.
        /// </summary>
        Flattened,
    }

    /// <summary>
    /// Precomputed, immutable metadata for a single <see cref="ExpressionSignatureAttribute"/>-annotated
    /// transform rule method: everything <see cref="TryTransform(TransformContext, TransformRule[], ExpressionTraceSession?, out Expression?)"/> and
    /// <see cref="TryInvokeTransformMethod"/> need without re-reading reflection metadata on the hot path.
    /// </summary>
    private sealed class TransformRule
    {
        /// <summary>The annotated transform rule method.</summary>
        public MethodInfo Method { get; }

        /// <summary>
        /// The method-level <see cref="ExpressionSignatureAttribute"/> that makes this a candidate rule; <see langword="null"/>
        /// exactly for a <see cref="FlattenAttribute"/> rule (<see cref="InvocationKind.Flattened"/>), which is never placed in
        /// the per-node-type buckets and therefore never matched by signature.
        /// </summary>
        public ExpressionSignatureAttribute? Signature { get; }

        /// <summary>Precomputed metadata for every parameter of <see cref="Method"/>, in declaration order.</summary>
        public TransformParameter[] Parameters { get; }

        /// <summary>The precomputed invocation shape of <see cref="Method"/>.</summary>
        public InvocationKind Kind { get; }

        /// <summary>Whether <see cref="Method"/>'s return type is assignable to <see cref="Expression"/>.</summary>
        public bool ReturnsExpression { get; }

        /// <summary>
        /// The identity of this rule in trace events, built once with the plan (<see cref="BuildPlan"/>) so that tracing never
        /// reads reflection metadata per transformation.
        /// </summary>
        public ExpressionTransformRuleInfo Info { get; set; } = null!;

        /// <summary>
        /// The flatten groups whose extractions this flatten rule keeps while it runs (<see cref="CacheSubFlattenAttribute"/>,
        /// mission FLATTEN-SUBCACHE), resolved once with the plan; <see langword="null"/> for a rule that declares none and for every
        /// signature rule.
        /// </summary>
        public FlattenGroup[]? SubFlattenGroups { get; set; }

        /// <summary>
        /// Whether the transformer audited this rule for admission outside the effect gate (<see cref="IsAuditedRule"/>):
        /// 0 not asked yet, 1 audited, 2 not audited. Computed on first use and kept with the plan, which belongs to one
        /// transformer type, as the answer does; a benign race computes the same value twice.
        /// </summary>
        public int OutsideGateAdmission;

        /// <summary>
        /// Whether <see cref="Method"/>'s shape is one <see cref="DetermineFastInvokerEligibility"/>
        /// considers safe to fast-path — computed once, cheaply (no reflection beyond inspecting metadata
        /// already fetched for <see cref="Method"/> and <see cref="Parameters"/>), when this rule is built.
        /// Does not by itself mean a <see cref="System.Reflection.MethodInvoker"/> has been built yet — see
        /// <see cref="FastInvoker"/>, which defers that (comparatively expensive) step to first use.
        /// </summary>
        private readonly bool _fastInvokerEligible;

        private MethodInvoker? _fastInvoker;
        private volatile bool _fastInvokerInitialized;

        /// <summary>
        /// A cached <see cref="System.Reflection.MethodInvoker"/> for <see cref="Method"/>, used by
        /// <see cref="TryInvokeTransformMethod"/> as a faster, allocation-reduced alternative to
        /// <see cref="MethodBase.Invoke(object, object[])"/> — <see langword="null"/> when
        /// <see cref="Method"/>'s shape isn't one <see cref="DetermineFastInvokerEligibility"/>
        /// considers safe to fast-path, in which case every dispatch falls back to <see cref="Method"/>.Invoke
        /// exactly as before this optimization.
        /// </summary>
        /// <remarks>
        /// <see cref="System.Reflection.MethodInvoker.Create(MethodBase)"/> is deferred to the first actual
        /// read of this property rather than performed eagerly while building the owning
        /// <see cref="TransformPlan"/> (i.e. for every eligible rule, whether or not it is ever actually
        /// invoked): a transformer type can declare far more rules than a given call ever dispatches
        /// through, so eagerly constructing an invoker for every one of them measurably regressed
        /// construction-time cost and allocations (see the PR description that introduced this laziness)
        /// for no corresponding end-to-end benefit.
        /// <para>
        /// This uses a hand-rolled double-checked pattern — a <see langword="volatile"/>
        /// <c>_fastInvokerInitialized</c> flag guarding a plain <c>_fastInvoker</c> field, the flag written
        /// only after the field — rather than <see cref="System.Threading.LazyInitializer.EnsureInitialized{T}(ref T, ref bool, ref object?, Func{T})"/>:
        /// that overload requires a <see cref="Func{TResult}"/> factory, and a property getter would have to
        /// allocate a fresh closure over <c>this</c> on every single read to supply one — even on the
        /// overwhelmingly common already-initialized read that never actually invokes it — defeating the
        /// point of caching. <see cref="ExpressionTransformer.CreateFastInvokerCore"/> is a pure,
        /// side-effect-free function of <see cref="Method"/>, so a benign race that runs it more than once
        /// under contention is acceptable (both threads compute an equivalent result; the CLR guarantees
        /// the reference-field write itself is atomic, so no reader ever observes a torn value) — the
        /// volatile flag exists only to distinguish "not yet computed" from "computed as null" (an eligible
        /// method whose <c>Create</c> call itself failed), which a plain nullable field alone could not.
        /// </para>
        /// </remarks>
        public MethodInvoker? FastInvoker
        {
            get
            {
                if (!_fastInvokerEligible)
                {
                    return null;
                }

                if (_fastInvokerInitialized)
                {
                    return _fastInvoker;
                }

                MethodInvoker? invoker = CreateFastInvokerCore(Method);
                _fastInvoker = invoker;
                _fastInvokerInitialized = true;
                return invoker;
            }
        }

        /// <summary>Initializes a new <see cref="TransformRule"/> with its precomputed dispatch metadata.</summary>
        public TransformRule(
            MethodInfo method,
            ExpressionSignatureAttribute? signature,
            TransformParameter[] parameters,
            InvocationKind kind,
            bool returnsExpression,
            bool fastInvokerEligible)
        {
            Method = method;
            Signature = signature;
            Parameters = parameters;
            Kind = kind;
            ReturnsExpression = returnsExpression;
            _fastInvokerEligible = fastInvokerEligible;
        }
    }

    /// <summary>
    /// Precomputed dispatch plan for a concrete transformer type: for every possible
    /// <see cref="ExpressionType"/>, the ordered list of candidate rules that could apply to a node of
    /// that type. A rule appears in exactly one bucket — the one matching its declared
    /// <see cref="ExpressionType"/> — only when its attribute's runtime type is known-safe (see
    /// <see cref="IsKnownSignatureAttributeType"/>); it appears in every bucket when it is a wildcard rule
    /// (<see cref="WildcardExpressionType"/>) or when its attribute's runtime type is not known-safe (a
    /// custom/third-party <see cref="ExpressionSignatureAttribute"/> subclass could legally override
    /// <c>Match</c> to accept other node types than the one declared, so it is conservatively kept a
    /// candidate everywhere, exactly as the pre-indexing linear scan evaluated every rule for every node).
    /// Within a bucket, rules keep the exact relative order they were declared in (the order
    /// <see cref="Type.GetMethods(BindingFlags)"/> returned), because that order is an implicit part of
    /// existing transformer behavior: a rule returning <see langword="null"/> defers to the next one, so
    /// reordering candidates would change which rule "wins". A bucket exists for every real
    /// <see cref="ExpressionType"/> value, even an empty one; a node whose <c>NodeType</c> is not one of
    /// those real values at all (nothing stops a third-party <see cref="Expression"/> subclass from
    /// overriding the <see langword="virtual"/> <c>NodeType</c> property with an arbitrary value) instead
    /// gets every rule, unfiltered — see <see cref="TransformPlan.GetCandidates"/>. Built once per
    /// concrete transformer type and shared by every instance; immutable once constructed, so it is safe
    /// to read concurrently without locking.
    /// </summary>
    private sealed class TransformPlan
    {
        private readonly Dictionary<ExpressionType, TransformRule[]> _rulesByNodeType;
        private readonly TransformRule[] _allRules;

        /// <summary>Initializes a new <see cref="TransformPlan"/> from its precomputed buckets.</summary>
        /// <param name="rulesByNodeType">
        /// One entry for every real <see cref="ExpressionType"/> value (see <see cref="_allExpressionTypes"/>),
        /// even when its candidate array is empty — <see cref="GetCandidates"/> relies on a successful
        /// dictionary lookup, not just a non-empty result, to distinguish "a real node type with no
        /// candidate rules" from "not a real node type at all" (see <paramref name="allRules"/>).
        /// </param>
        /// <param name="allRules">
        /// Every rule, in original declaration order, unfiltered by node type — the fallback
        /// <see cref="GetCandidates"/> returns for an <see cref="ExpressionType"/> outside
        /// <paramref name="rulesByNodeType"/>'s keys.
        /// </param>
        /// <param name="flattenGroups">
        /// The validated groups of <see cref="FlattenAttribute"/> rules (see <see cref="FlattenGroup"/>); empty when the
        /// transformer declares none, which keeps <see cref="HasFlattenRules"/> false and the historical path unchanged.
        /// </param>
        public TransformPlan(Dictionary<ExpressionType, TransformRule[]> rulesByNodeType, TransformRule[] allRules, FlattenGroup[] flattenGroups)
        {
            _rulesByNodeType = rulesByNodeType;
            _allRules = allRules;
            HasFlattenRules = flattenGroups.Length > 0;
            FlattenGroupCount = flattenGroups.Length;
            _flattenOperators = BuildFlattenOperatorIndex(flattenGroups);
        }

        /// <summary>Gets the number of flatten groups, the size of each instance's dispatcher table.</summary>
        public int FlattenGroupCount { get; }

        /// <summary>
        /// The descriptor of each declared flatten operator, indexed by node type value (see
        /// <see cref="BuildFlattenOperatorIndex"/>); empty when the transformer declares no flatten rule.
        /// </summary>
        private readonly FlattenOperator?[] _flattenOperators;

        /// <summary>Gets whether the transformer declares at least one <see cref="FlattenAttribute"/> rule.</summary>
        public bool HasFlattenRules { get; }

        /// <summary>
        /// Returns the descriptor of the flatten operator <paramref name="nodeType"/>, or <see langword="null"/> when no flatten
        /// rule declares it.
        /// </summary>
        /// <param name="nodeType">The node type of a framework <see cref="BinaryExpression"/> or <see cref="UnaryExpression"/>.</param>
        /// <returns>The descriptor, or <see langword="null"/>.</returns>
        public FlattenOperator? GetFlattenOperator(ExpressionType nodeType)
        {
            int index = (int)nodeType;
            return (uint)index < (uint)_flattenOperators.Length ? _flattenOperators[index] : null;
        }

        /// <summary>
        /// Returns the ordered candidate rules for <paramref name="nodeType"/>. This is a coarse filter
        /// only: callers must still evaluate each candidate's <see cref="TransformRule.Signature"/>
        /// <c>Match</c> before invoking it, since specialized attributes (e.g. one restricting a call to
        /// a specific method name) apply constraints this index does not encode.
        /// </summary>
        /// <param name="nodeType">The <see cref="ExpressionType"/> of the node being transformed.</param>
        /// <returns>
        /// The candidate rules for that node type when it is one of the real <see cref="ExpressionType"/>
        /// values (an empty array if none apply); otherwise every rule, unfiltered. <see cref="Expression"/>
        /// is publicly derivable and its <c>NodeType</c> property is <see langword="virtual"/>, so nothing
        /// stops a third-party <see cref="Expression"/> subclass from returning a value outside
        /// <see cref="Enum.GetValues{TEnum}"/>'s real <see cref="ExpressionType"/> values (this includes
        /// values a future .NET version might add and this library doesn't know about yet). The
        /// pre-indexing linear scan would still evaluate every rule's <c>Match</c> against such a node —
        /// including wildcard rules, which this index would otherwise wrongly starve of a bucket entirely
        /// since one was never pre-populated for a value outside the real enum — so this falls back to
        /// the complete, unfiltered rule list to preserve that behavior exactly.
        /// </returns>
        public TransformRule[] GetCandidates(ExpressionType nodeType)
            => _rulesByNodeType.TryGetValue(nodeType, out TransformRule[]? candidates)
                ? candidates
                : _allRules;
    }

    /// <summary>
    /// This transformer type's precomputed dispatch plan, shared with every other instance of the same
    /// concrete type via <see cref="_transformPlanCache"/>.
    /// </summary>
    private readonly TransformPlan _transformPlan;

    /// <summary>
    /// Caches the built <see cref="TransformPlan"/> per concrete transformer type, since it only
    /// depends on the type and never on instance state. This lets subclasses cheaply construct a fresh
    /// instance per operation (e.g. to isolate per-call state instead of mutating a shared field)
    /// without repeating the reflection scan and plan construction on every construction.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, TransformPlan> _transformPlanCache = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ExpressionTransformer"/> class.
    /// During construction, it retrieves (or, on first use of the concrete type, builds and caches) the
    /// <see cref="TransformPlan"/> gathering every method marked with
    /// <see cref="ExpressionSignatureAttribute"/> from the derived type.
    /// </summary>
    protected ExpressionTransformer()
        : this(ExpressionResourceLimits.Default)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ExpressionTransformer"/> class with explicit resource limits,
    /// applied to every operation this instance starts (see <see cref="ResourceLimits"/>).
    /// </summary>
    /// <param name="resourceLimits">The resource limits of this instance.</param>
    /// <exception cref="ArgumentNullException"><paramref name="resourceLimits"/> is <see langword="null"/>.</exception>
    protected ExpressionTransformer(ExpressionResourceLimits resourceLimits)
    {
        ArgumentNullException.ThrowIfNull(resourceLimits);
        ResourceLimits = resourceLimits;
        _transformPlan = _transformPlanCache.GetOrAdd(GetType(), static t => BuildPlan(t));
        _hasFlattenRules = _transformPlan.HasFlattenRules;
    }

    /// <summary>
    /// Copy of <see cref="TransformPlan.HasFlattenRules"/>, so that the historical path of <see cref="TransformCore(Expression)"/>
    /// costs a single field read for a transformer that declares no <see cref="FlattenAttribute"/> rule.
    /// </summary>
    private readonly bool _hasFlattenRules;

    /// <summary>
    /// Gets the resource limits of this instance (ETC R1a-Security). They apply when this instance starts an operation:
    /// the first <see cref="TransformCore(Expression)"/> or <see cref="ReplaceArguments"/> call made while no expression
    /// operation runs on the thread validates its input against <see cref="ExpressionResourceLimits.MaxDepth"/> and
    /// <see cref="ExpressionResourceLimits.MaxNodes"/> and bounds the whole call by the visit budgets. Inside a running
    /// operation, the active limits are kept: an instance can never loosen them.
    /// </summary>
    /// <remarks>
    /// Only the engine methods of this class are protected. A subclass whose public <see cref="Transform"/> never calls
    /// <see cref="TransformCore(Expression)"/> (or <see cref="ReplaceArguments"/>) runs its own code outside these
    /// limits.
    /// </remarks>
    protected ExpressionResourceLimits ResourceLimits { get; private protected init; }

    /// <summary>
    /// Gets or sets whether this instance is an engine-internal helper that always joins the running operation instead
    /// of starting a nested one (for example the simplifier the comparer uses internally), so that its default limits
    /// never tighten the limits of the public call it serves. Never set on a user-visible instance.
    /// </summary>
    internal bool JoinsRunningOperation { get; init; }

    /// <summary>
    /// Scans <paramref name="transformerType"/> for <see cref="ExpressionSignatureAttribute"/>-annotated
    /// methods, precomputes a <see cref="TransformRule"/> for each, and buckets them by
    /// <see cref="ExpressionType"/> while preserving their original relative order. A rule is bucketed
    /// solely by its declared <see cref="ExpressionSignatureAttribute.ExpressionType"/> only when that
    /// attribute's runtime type is known-safe (see <see cref="IsKnownSignatureAttributeType"/>) — i.e.
    /// its <c>Match</c> override is known to never accept a node type other than the declared one.
    /// A rule using the wildcard sentinel, <em>or</em> a custom/third-party attribute type we cannot make
    /// that guarantee about, is conservatively added to every bucket, exactly as the pre-indexing linear
    /// scan evaluated every such rule against every node.
    /// </summary>
    /// <param name="transformerType">The concrete transformer type to scan.</param>
    /// <returns>The resulting <see cref="TransformPlan"/>.</returns>
    private static TransformPlan BuildPlan(Type transformerType)
    {
        // One scan of the instance methods, in the order GetMethods returns them: the signature rules keep exactly their
        // historical order; the flatten rules (FlattenAttribute, never an ExpressionSignatureAttribute) are collected in the
        // same pass and validated by BuildFlattenGroups.
        var rules = new List<TransformRule>();
        List<MethodInfo>? flattenMethods = null;
        foreach (MethodInfo method in transformerType.GetMethods(Public | NonPublic | InvokeMethod | Instance))
        {
            ExpressionSignatureAttribute? signature = method.GetCustomAttributes<ExpressionSignatureAttribute>().FirstOrDefault();
            if (method.IsDefined(typeof(FlattenAttribute), inherit: true))
            {
                if (signature is not null) throw InvalidFlattenRule(transformerType, method, "it is also marked with an ExpressionSignatureAttribute");
                (flattenMethods ??= []).Add(method);
                continue;
            }

            if (method.IsDefined(typeof(FlattenUnaryAttribute), inherit: true)) throw InvalidFlattenRule(transformerType, method, OrphanFlattenUnaryReason);
            if (method.IsDefined(typeof(CacheSubFlattenAttribute), inherit: true)) throw InvalidFlattenRule(transformerType, method, OrphanSubFlattenReason);
            if (signature is not null) rules.Add(BuildRule(method, signature));
        }

        ThrowOnStaticFlattenRule(transformerType);
        FlattenGroup[] flattenGroups = [];
        TransformRule[] flattenRules = [];
        IReadOnlyList<ExpressionType>[] flattenOperations = [];
        if (flattenMethods is not null) flattenGroups = BuildFlattenGroups(transformerType, flattenMethods, out flattenRules, out flattenOperations);

        // The trace identity of each rule (an overloaded method name is completed with the parameter types). Flatten rules
        // count in the overload detection and are numbered in their own sequence (see ExpressionTransformRuleInfo).
        Dictionary<string, int> nameCounts = rules.Select(static rule => rule.Method.Name)
            .Concat(flattenRules.Select(static rule => rule.Method.Name))
            .GroupBy(static name => name)
            .ToDictionary(static group => group.Key, static group => group.Count());
        for (int i = 0; i < rules.Count; i++)
        {
            TransformRule rule = rules[i];
            rule.Info = new ExpressionTransformRuleInfo(rule.Method, transformerType, rule.Signature!.ExpressionType, i, nameCounts[rule.Method.Name] > 1);
        }

        AssignFlattenRuleInfos(transformerType, flattenRules, flattenOperations, nameCounts);

        var rulesByNodeType = new Dictionary<ExpressionType, List<TransformRule>>();
        foreach (ExpressionType nodeType in _allExpressionTypes)
        {
            rulesByNodeType[nodeType] = new List<TransformRule>();
        }

        foreach (TransformRule rule in rules)
        {
            bool isUnrestrictedCandidate = rule.Signature!.ExpressionType == WildcardExpressionType
                || !IsKnownSignatureAttributeType(rule.Signature.GetType());

            if (isUnrestrictedCandidate)
            {
                foreach (List<TransformRule> bucket in rulesByNodeType.Values)
                {
                    bucket.Add(rule);
                }
            }
            else if (rulesByNodeType.TryGetValue(rule.Signature.ExpressionType, out List<TransformRule>? bucket))
            {
                bucket.Add(rule);
            }
            // else: ExpressionType is a value outside the real ExpressionType enum (nothing stops a
            // caller from writing e.g. [ExpressionSignature((ExpressionType)123456)]) and isn't the
            // wildcard sentinel either. No bucket exists for it, so the rule matches no node type at
            // all — exactly what the pre-indexing Match() comparison against a real e.NodeType would
            // have produced, just without ever needing to evaluate it.
        }

        // Every real ExpressionType gets an entry here, even an empty one: GetCandidates relies on the
        // dictionary lookup itself (not merely a non-empty result) to tell "a real node type with no
        // candidate rules" (fast, correct empty result) apart from "not a real node type at all" (falls
        // back to the unfiltered allRules array below). Skipping empty buckets here would make every
        // real-but-ruleless ExpressionType wrongly take that fallback too.
        var result = new Dictionary<ExpressionType, TransformRule[]>();
        foreach (KeyValuePair<ExpressionType, List<TransformRule>> bucket in rulesByNodeType)
        {
            result[bucket.Key] = bucket.Value.ToArray();
        }

        // Each flatten group shares the buckets of the operators it declares: its dispatcher selects from the same arrays.
        foreach (FlattenGroup group in flattenGroups) group.AttachCoveredRules(result);

        return new TransformPlan(result, rules.ToArray(), flattenGroups);
    }

    /// <summary>
    /// Precomputes a <see cref="TransformRule"/> for a single annotated transform method: its
    /// per-parameter metadata (type and any <see cref="ExpressionSignatureAttribute"/>-derived
    /// constraint), its invocation shape, and whether its return type is a valid <see cref="Expression"/>.
    /// </summary>
    /// <param name="method">The annotated transform rule method.</param>
    /// <param name="signature">The method-level <see cref="ExpressionSignatureAttribute"/>.</param>
    /// <returns>The resulting <see cref="TransformRule"/>.</returns>
    private static TransformRule BuildRule(MethodInfo method, ExpressionSignatureAttribute signature)
    {
        ParameterInfo[] parameterInfos = method.GetParameters();
        var parameters = new TransformParameter[parameterInfos.Length];

        // ExpressionSignatureAttribute declares [AttributeUsage(..., Inherited = true)], so a parameter
        // of an override can inherit its constraint from the corresponding parameter of the base virtual
        // method it overrides even when the override itself carries no attribute at all.
        // ParameterInfo.GetCustomAttributesData() below never walks that inheritance chain — unlike
        // GetCustomAttributes<T>() (used by CheckParameter's dynamic fallback), which does. For an
        // override, therefore, every parameter unconditionally falls back to that dynamic path instead
        // of being (mis)classified from data that can't see an inherited attribute; only a method that
        // doesn't override anything has no inheritance chain for GetCustomAttributesData() to miss.
        bool isOverride = method.GetBaseDefinition() != method;

        for (int i = 0; i < parameterInfos.Length; i++)
        {
            ParameterInfo parameterInfo = parameterInfos[i];

            if (isOverride)
            {
                parameters[i] = new TransformParameter(parameterInfo.ParameterType, null, parameterInfo);
                continue;
            }

            // Inspect CustomAttributeData first: it exposes the attribute's runtime type (AttributeType)
            // without invoking its constructor. Only known-safe attribute types (see
            // IsKnownSignatureAttributeType) are then actually instantiated here, since a custom/
            // third-party attribute's constructor could have observable side effects or throw — it must
            // only ever be constructed where the pre-indexing implementation constructed it: inside
            // CheckParameter, on demand, once per check.
            CustomAttributeData? signatureAttributeData = parameterInfo.GetCustomAttributesData()
                .FirstOrDefault(data => typeof(ExpressionSignatureAttribute).IsAssignableFrom(data.AttributeType));

            if (signatureAttributeData is null)
            {
                parameters[i] = new TransformParameter(parameterInfo.ParameterType, null, null);
            }
            else if (IsKnownSignatureAttributeType(signatureAttributeData.AttributeType))
            {
                ExpressionSignatureAttribute? paramSignature = parameterInfo
                    .GetCustomAttributes<ExpressionSignatureAttribute>()
                    .FirstOrDefault();
                parameters[i] = new TransformParameter(parameterInfo.ParameterType, paramSignature, null);
            }
            else
            {
                parameters[i] = new TransformParameter(parameterInfo.ParameterType, null, parameterInfo);
            }
        }

        InvocationKind kind = parameters.Length switch
        {
            > 1 when parameters[1].ParameterType == typeof(Expression[]) => InvocationKind.ExpressionArray,
            > 1 => InvocationKind.Positional,
            1 => InvocationKind.Single,
            _ => InvocationKind.None,
        };

        bool returnsExpression = _typeOfExpression.IsAssignableFrom(method.ReturnType);
        bool fastInvokerEligible = DetermineFastInvokerEligibility(method, parameters, kind);

        return new TransformRule(method, signature, parameters, kind, returnsExpression, fastInvokerEligible);
    }

    /// <summary>
    /// The maximum number of arguments <see cref="DetermineFastInvokerEligibility"/> considers for the
    /// <see cref="System.Reflection.MethodInvoker"/> fast path. A standalone benchmark comparing every
    /// invocation shape this class actually uses (see the PR description that introduced this constant)
    /// measured the fixed-argument <c>MethodInvoker.Invoke</c> overloads (1 through 4 arguments) 1.35x to
    /// 3.2x faster than <see cref="MethodBase.Invoke(object, object[])"/>, and allocation-free for the two
    /// shapes (<see cref="InvocationKind.Single"/>, <see cref="InvocationKind.ExpressionArray"/>) that
    /// previously allocated a fresh invocation array on every call. The same benchmark measured the
    /// <c>Span&lt;object?&gt;</c> overload — the only <see cref="System.Reflection.MethodInvoker"/> overload
    /// available for 5+ arguments — SLOWER than <see cref="MethodBase.Invoke(object, object[])"/> for a
    /// 5-argument call, so rules with more parameters than this deliberately stay on the historical
    /// <see cref="MethodBase.Invoke(object, object[])"/> path instead of routing through that slower
    /// overload. In practice, no shipped rule (across <c>Utils</c>, <c>Utils.Mathematics</c>, and their
    /// test doubles) declares more than 3 parameters (the widest shape is a <see cref="BinaryExpression"/>
    /// rule: node, left, right); this constant is set to 4 — matching the widest context this class ever
    /// builds, the 4-slot <see cref="ExpressionType.Conditional"/> context (node, test, ifTrue, ifFalse) —
    /// as forward-looking headroom rather than the narrowest value that happens to cover today's rules.
    /// </summary>
    private const int MaxFastInvokerParameterCount = 4;

    /// <summary>
    /// Determines whether <paramref name="method"/>'s shape, for its precomputed <paramref name="kind"/>,
    /// is safe to fast-path via <see cref="System.Reflection.MethodInvoker"/> — the actual (comparatively
    /// expensive) <see cref="MethodInvoker.Create(MethodBase)"/> call is deferred to
    /// <see cref="TransformRule.FastInvoker"/>'s first read (see its remarks for why), so this method only
    /// performs cheap metadata inspection of data already fetched for <paramref name="method"/> and
    /// <paramref name="parameters"/>, no reflection calls of its own.
    /// </summary>
    /// <remarks>
    /// Returns <see langword="false"/> — meaning the historical <see cref="MethodBase.Invoke(object, object[])"/>
    /// path must be used instead — for any method shape this fast path cannot safely reproduce:
    /// <list type="bullet">
    /// <item><description>
    /// an open generic method or one still containing generic parameters: <see cref="MethodInvoker.Create"/>
    /// succeeds for these, but the resulting invoker's <c>Invoke</c> then throws
    /// <see cref="InvalidOperationException"/> UNWRAPPED — exactly like <see cref="MethodBase.Invoke(object, object[])"/>
    /// does for the same method, but our wrapping helper cannot tell that apart from a rule genuinely
    /// throwing <see cref="InvalidOperationException"/> itself, which must be wrapped;
    /// </description></item>
    /// <item><description>a VarArgs calling convention;</description></item>
    /// <item><description>a by-ref return type;</description></item>
    /// <item><description>any ref/out/pointer/by-ref-like parameter (copy-back and marshaling semantics differ from <see cref="MethodBase.Invoke(object, object[])"/>, and are not needed by any shipped rule);</description></item>
    /// <item><description>more than <see cref="MaxFastInvokerParameterCount"/> parameters (see that constant's remarks);</description></item>
    /// <item><description>an abstract method (never actually reachable here since <see cref="BuildPlan"/> only scans the concrete, instantiated transformer type, which cannot have any abstract members left — kept for defense in depth);</description></item>
    /// <item><description>
    /// for <see cref="InvocationKind.ExpressionArray"/> specifically, anything other than exactly 2 declared
    /// parameters: <see cref="TryInvokeTransformMethod"/> always invokes such a rule with exactly the node
    /// and its <c>Expression[]</c> sub-expressions, regardless of how many parameters the method actually
    /// declares, so a fast invoker built for a rule declaring 3 or more parameters (2nd one
    /// <c>Expression[]</c>, still bucketed as <see cref="InvocationKind.ExpressionArray"/> by the switch in
    /// <see cref="BuildRule"/>) would be invoked with fewer arguments than it expects.
    /// </description></item>
    /// </list>
    /// Even when this returns <see langword="true"/>, <see cref="TransformRule.FastInvoker"/> can still end
    /// up <see langword="null"/> at first use if <see cref="MethodInvoker.Create(MethodBase)"/> itself then
    /// throws for some other shape not enumerated above, rather than letting that surface as a transformer
    /// construction (or, now, first-dispatch) failure; <see cref="OutOfMemoryException"/> is deliberately
    /// left unhandled there.
    /// <para>
    /// Even for a method this returns <see langword="true"/> for, <see cref="System.Reflection.MethodInvoker"/>'s
    /// own documented remarks note that the target method "may be inlined for performance and not appear
    /// in stack traces" — unlike <see cref="MethodBase.Invoke(object, object[])"/>. The exception TYPE and
    /// wrapping structure the fast path reproduces (see <see cref="InvokeSingleRule"/> and its siblings)
    /// are therefore guaranteed identical to the historical behavior, but the exact
    /// stack-trace shape of an exception thrown through the fast path is not.
    /// </para>
    /// </remarks>
    /// <param name="method">The annotated transform rule method.</param>
    /// <param name="parameters">The method's precomputed per-parameter metadata.</param>
    /// <param name="kind">The method's precomputed invocation shape.</param>
    /// <returns><see langword="true"/> if safe to fast-path; otherwise <see langword="false"/>.</returns>
    private static bool DetermineFastInvokerEligibility(MethodInfo method, TransformParameter[] parameters, InvocationKind kind)
    {
        if (kind is not (InvocationKind.Single or InvocationKind.ExpressionArray or InvocationKind.Positional or InvocationKind.Flattened))
        {
            return false;
        }

        if (kind == InvocationKind.ExpressionArray && parameters.Length != 2)
        {
            return false;
        }

        if (method.IsAbstract
            || method.IsGenericMethodDefinition
            || method.ContainsGenericParameters
            || (method.CallingConvention & CallingConventions.VarArgs) != 0
            || method.ReturnType.IsByRef
            || parameters.Length == 0
            || parameters.Length > MaxFastInvokerParameterCount)
        {
            return false;
        }

        foreach (TransformParameter parameter in parameters)
        {
            Type parameterType = parameter.ParameterType;
            if (parameterType.IsByRef || parameterType.IsPointer || parameterType.IsByRefLike)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Actually constructs a <see cref="System.Reflection.MethodInvoker"/> for <paramref name="method"/>,
    /// called only once per rule (by <see cref="TransformRule.FastInvoker"/>, lazily, on its first read —
    /// see that property's remarks for why this is deferred rather than performed eagerly for every
    /// <see cref="DetermineFastInvokerEligibility"/>-approved rule while building the owning
    /// <see cref="TransformPlan"/>). Never called for a method <see cref="DetermineFastInvokerEligibility"/>
    /// rejected.
    /// </summary>
    /// <param name="method">The annotated transform rule method, already known eligible.</param>
    /// <returns>The constructed invoker, or <see langword="null"/> if <see cref="MethodInvoker.Create(MethodBase)"/> itself throws.</returns>
    private static MethodInvoker? CreateFastInvokerCore(MethodInfo method)
    {
        try
        {
            return MethodInvoker.Create(method);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    /// Prepares an expression for transformation. Subclasses can override this to apply
    /// initial logic before the main <see cref="TransformCore(Expression)"/> switch (e.g., caching).
    /// The default implementation returns the expression unchanged.
    /// </summary>
    /// <param name="e">The expression to prepare.</param>
    /// <returns>The prepared expression.</returns>
    protected virtual Expression PrepareExpression(Expression e) => e;

    /// <summary>
    /// Readonly context produced by <see cref="PrepareTransform"/> and consumed by
    /// <see cref="TryTransform(TransformContext, TransformRule[], ExpressionTraceSession?, out Expression?)"/>/<see cref="TryInvokeTransformMethod"/>. Its own fields cannot be
    /// reassigned, but the array returned by <see cref="MaterializeExpressionParameters"/> is not
    /// protected from mutation. Pure implementation detail of
    /// <see cref="TransformCore(Expression)"/>: never exposed outside this class.
    /// </summary>
    /// <remarks>
    /// For every node type except <see cref="UnaryExpression"/> and <see cref="BinaryExpression"/>, the
    /// backing <c>expressionParameters</c> field always holds a real (possibly empty) <see cref="Expression"/>
    /// array, exactly as before this type gained a lazy representation. For a <see cref="UnaryExpression"/>
    /// prepared by <see cref="PrepareUnary"/> or a <see cref="BinaryExpression"/> prepared by
    /// <see cref="PrepareBinary"/>, that field is instead <see langword="null"/>: a private sentinel meaning
    /// "the logical parameter(s) live directly on the rebuilt node — <c>((UnaryExpression)Expression).Operand</c>
    /// for Unary, <c>((BinaryExpression)Expression).Left</c>/<c>.Right</c> for Binary — and have not been
    /// array-materialized" — this lets <see cref="PrepareUnary"/>/<see cref="PrepareBinary"/> skip the
    /// <see cref="Expression"/>[1]/[2] allocation entirely on paths that only ever need positional or
    /// <see cref="InvocationKind.Single"/> access (see <see cref="GetExpressionParameter"/> and
    /// <see cref="GetInvocationArgument"/>). <see langword="null"/> is not used as a general lazy-list
    /// abstraction for any other node type: every other <c>Prepare*</c> method keeps constructing this
    /// struct through the array-accepting constructor below.
    /// </remarks>
    private readonly struct TransformContext
    {
        /// <summary>
        /// Private sentinel stored in <see cref="expressionParameters"/> by <see cref="Opaque"/>: an empty array whose
        /// identity (not its length) marks a node whose children were deliberately not prepared (ETC R1a). A supported
        /// node that legitimately has no children (a constant, a parameter, a rethrow, a parameterless call) stores
        /// <see cref="Array.Empty{T}"/> instead, so the two cases are never confused.
        /// </summary>
        private static readonly Expression[] OpaqueChildren = new Expression[0];

        /// <summary>
        /// The prepared sub-expressions of <see cref="Expression"/>, or <see langword="null"/> exactly
        /// when <see cref="Expression"/> is a <see cref="UnaryExpression"/> prepared by
        /// <see cref="PrepareUnary"/> or a <see cref="BinaryExpression"/> prepared by
        /// <see cref="PrepareBinary"/> without materializing an array — see the type-level remarks.
        /// </summary>
        private readonly Expression[]? expressionParameters;

        /// <summary>
        /// The expression to match/finalize: for node types that are rebuilt (Unary, Binary, MethodCall,
        /// Conditional, Invocation, Lambda) this is the rebuilt node; for Constant/Parameter/default it
        /// is the original node unchanged.
        /// </summary>
        public Expression Expression { get; }

        /// <summary>
        /// The logical parameter count of <see cref="Expression"/>: the real array's length when one was
        /// materialized, or — for a lazy context, see the type-level remarks — 2 for a
        /// <see cref="BinaryExpression"/> (<c>Left</c>/<c>Right</c>) or 1 for a <see cref="UnaryExpression"/>
        /// (<c>Operand</c>). Binary is checked first: it is the more allocation-sensitive hot path this
        /// struct was originally introduced for (see the PR that added binary laziness), so this ordering
        /// keeps its dispatch a single type test, same as before <see cref="UnaryExpression"/> gained the
        /// same lazy representation.
        /// </summary>
        private int ExpressionParameterCount => expressionParameters?.Length ?? (Expression is BinaryExpression ? 2 : 1);

        /// <summary>Gets the number of arguments in the historical positional invocation layout.</summary>
        public int InvocationArgumentCount => Expression is ConstantExpression ? 2 : ExpressionParameterCount + 1;

        /// <summary>
        /// Gets whether <see cref="Expression"/> belongs to a family this transformer does not traverse yet: its
        /// children were not prepared, so an empty child list here means "unknown", not "no children".
        /// </summary>
        public bool IsOpaque => ReferenceEquals(expressionParameters, OpaqueChildren);

        /// <summary>
        /// Private sentinel stored in <see cref="expressionParameters"/> by <see cref="Boundary"/> (ETC R4): a node that is a
        /// transformation boundary for this transformer and is returned as is, without rules or finalization.
        /// </summary>
        private static readonly Expression[] BoundaryChildren = new Expression[0];

        /// <summary>Gets whether <see cref="Expression"/> is a transformation boundary (a quoted expression of a simplifier that does not simplify quotes).</summary>
        public bool IsBoundary => ReferenceEquals(expressionParameters, BoundaryChildren);

        /// <summary>Creates the context of a node whose children are deliberately not prepared (see <see cref="IsOpaque"/>).</summary>
        /// <param name="expression">The original node, returned unchanged.</param>
        /// <returns>An opaque context exposing no sub-expression.</returns>
        public static TransformContext Opaque(Expression expression) => new(expression, OpaqueChildren);

        /// <summary>Creates the context of a transformation boundary (see <see cref="IsBoundary"/>).</summary>
        /// <param name="expression">The original node, returned unchanged.</param>
        /// <returns>A boundary context.</returns>
        public static TransformContext Boundary(Expression expression) => new(expression, BoundaryChildren);

        /// <summary>
        /// Initializes a new <see cref="TransformContext"/> with an already-prepared expression and its
        /// materialized sub-expressions.
        /// </summary>
        /// <param name="expression">The (possibly rebuilt) expression to match/finalize.</param>
        /// <param name="expressionParameters">The prepared sub-expressions of <paramref name="expression"/>.</param>
        public TransformContext(Expression expression, Expression[] expressionParameters)
        {
            Expression = expression;
            this.expressionParameters = expressionParameters;
        }

        /// <summary>
        /// Initializes a new lazy <see cref="TransformContext"/> for a prepared <see cref="BinaryExpression"/>
        /// whose two logical parameters (<c>Left</c>/<c>Right</c>) have not been array-materialized — see
        /// the type-level remarks.
        /// </summary>
        /// <param name="expression">The rebuilt binary expression to match/finalize.</param>
        public TransformContext(BinaryExpression expression)
        {
            Expression = expression;
            expressionParameters = null;
        }

        /// <summary>
        /// Initializes a new lazy <see cref="TransformContext"/> for a prepared <see cref="UnaryExpression"/>
        /// whose single logical parameter (<c>Operand</c>) has not been array-materialized — see the
        /// type-level remarks.
        /// </summary>
        /// <param name="expression">The rebuilt unary expression to match/finalize.</param>
        public TransformContext(UnaryExpression expression)
        {
            Expression = expression;
            expressionParameters = null;
        }

        /// <summary>
        /// Gets one logical sub-expression of <see cref="Expression"/> without requiring an array to have
        /// been materialized: reads the real array when one exists, or — for a lazy context — <c>Left</c>/
        /// <c>Right</c> directly off a <see cref="BinaryExpression"/>, or <c>Operand</c> directly off a
        /// <see cref="UnaryExpression"/>. Binary is checked first, matching <see cref="ExpressionParameterCount"/>'s
        /// ordering.
        /// </summary>
        /// <param name="index">The zero-based logical parameter index.</param>
        /// <returns>The sub-expression at <paramref name="index"/>.</returns>
        /// <exception cref="IndexOutOfRangeException">
        /// <paramref name="index"/> is outside the valid range, matching native array-indexing behavior.
        /// </exception>
        public Expression GetExpressionParameter(int index)
        {
            if (expressionParameters is not null)
            {
                return expressionParameters[index];
            }

            if (Expression is BinaryExpression binary)
            {
                return index switch
                {
                    0 => binary.Left,
                    1 => binary.Right,
                    _ => throw new IndexOutOfRangeException(),
                };
            }

            UnaryExpression unary = (UnaryExpression)Expression;
            return index switch
            {
                0 => unary.Operand,
                _ => throw new IndexOutOfRangeException(),
            };
        }

        /// <summary>
        /// Returns the real <see cref="Expression"/> array backing this context, materializing it now for
        /// a lazy context (allocating a fresh <c>[Left, Right]</c> array for a <see cref="BinaryExpression"/>,
        /// or <c>[Operand]</c> for a <see cref="UnaryExpression"/>), or returning the existing array by
        /// reference for every other context — the same array identity callers observed before this type
        /// gained a lazy representation.
        /// </summary>
        /// <returns>The materialized sub-expression array.</returns>
        public Expression[] MaterializeExpressionParameters()
        {
            if (expressionParameters is not null)
            {
                // The opaque sentinel never escapes: rules keep receiving the historical empty array.
                return IsOpaque ? Array.Empty<Expression>() : expressionParameters;
            }

            if (Expression is BinaryExpression binary)
            {
                return [binary.Left, binary.Right];
            }

            UnaryExpression unary = (UnaryExpression)Expression;
            return [unary.Operand];
        }

        /// <summary>Gets one argument from the historical positional invocation layout without allocating it.</summary>
        /// <param name="index">The zero-based invocation argument index.</param>
        /// <returns>The expression, constant value, or prepared sub-expression at <paramref name="index"/>.</returns>
        public object? GetInvocationArgument(int index)
        {
            if (index == 0)
                return Expression;

            if (Expression is ConstantExpression constant)
            {
                if (index == 1)
                    return constant.Value;

                throw new IndexOutOfRangeException();
            }

            return GetExpressionParameter(index - 1);
        }

        /// <summary>Materializes the historical positional argument array for reflection invocation.</summary>
        /// <returns>A new positional array containing the node followed by its logical arguments.</returns>
        public object[] MaterializeInvocationArguments()
        {
            object[] arguments = new object[InvocationArgumentCount];
            for (int i = 0; i < arguments.Length; i++)
                arguments[i] = GetInvocationArgument(i)!;

            return arguments;
        }
    }

    /// <summary>
    /// Public entry point for this transformer. Concrete transformers implement this to perform any
    /// one-time preparation their state requires (if any), then delegate to <see cref="TransformCore"/>
    /// to run the actual recursive rule-matching engine.
    /// </summary>
    /// <param name="expression">The expression to transform.</param>
    /// <returns>A possibly rewritten expression.</returns>
    public abstract Expression Transform(Expression expression);

    /// <summary>
    /// Applies transformation rules to a given expression, returning a (potentially) modified expression.
    /// This method checks for known signatures (via <see cref="ExpressionSignatureAttribute"/>-annotated methods)
    /// and if a match is found, invokes the corresponding transformation function.
    /// If no signature method matches, it calls <see cref="FinalizeExpression"/> by default.
    /// This is the internal recursive engine invoked by a subclass's public <see cref="Transform"/>
    /// override; it never re-enters <see cref="Transform"/> itself, so recursive continuations here
    /// cannot accidentally reset a transformer's per-call state.
    /// </summary>
    /// <param name="e">The expression to transform.</param>
    /// <returns>A possibly rewritten expression.</returns>
    /// <remarks>
    /// <para>
    /// Resource safety (ETC R1a-Security): when no expression operation runs on the thread, this call starts one with
    /// <see cref="ResourceLimits"/>: <paramref name="e"/> is validated first, and the whole call, including every
    /// recursion and nested comparison, is bounded by the visit budgets. Every call checks the execution stack before
    /// recursing; each node processed is counted once, by <see cref="TransformPrepared"/>.
    /// </para>
    /// <para>
    /// Tracing: inside a tracing scope (<see cref="ExpressionTransformTracing"/>) each call is a treatment of the trace, with
    /// the rule that requested it, the rule applied (identified by the plan's <see cref="ExpressionTransformRuleInfo"/>), the
    /// finalization and the outcome; the transformation itself is unchanged. Outside a scope the only cost is one field read.
    /// </para>
    /// </remarks>
    /// <exception cref="ExpressionResourceLimitException">A resource limit was exceeded, or the stack ran out.</exception>
    protected Expression TransformCore(Expression e)
    {
        // A new operation starts when none runs, or when this instance is entered from another one's operation (a
        // nested public call: it validates its input and can only tighten the limits). Recursion on the owning
        // instance, and engine-internal instances, join the running operation.
        ExpressionResourceBudget.Session? session = ExpressionResourceBudget.ActiveSession;
        if (session is null || (!JoinsRunningOperation && !ReferenceEquals(session.Owner, this)))
        {
            return ExpressionResourceBudget.Run(ResourceLimits, this, e, null, (Transformer: this, Expression: e), static state => state.Transformer.TransformCore(state.Expression));
        }

        // Every transformation descent goes through here: this is the stack check of the whole transformation recursion.
        ExpressionResourceBudget.EnsureStack();

        // Tracing (ExpressionTransformTracing): one field read when the operation is not traced.
        if (session.Trace is { } trace) return TransformTraced(trace, e);

        // Flatten rules (FlattenAttribute): one field read for a transformer that declares none. The flatten path has its
        // own single-argument entry, which keeps it apart from this method, the hot recursion of every transformer.
        if (_hasFlattenRules) return TransformWithFlattenUntraced(e);
        return TransformPrepared(PrepareTransform(e), null);
    }

    /// <summary>
    /// <see cref="TransformCore(Expression)"/> inside a traced operation: the same preparation, rules and finalization, inside
    /// a treatment of the trace (enter, rule and finalization events, exit or failure).
    /// </summary>
    /// <param name="trace">The tracing state of the operation.</param>
    /// <param name="e">The expression to transform.</param>
    /// <returns>The result <see cref="TransformCore(Expression)"/> returns for <paramref name="e"/>.</returns>
    /// <remarks>
    /// A failure is recorded by an exception filter that always declines: the exception propagates untouched, without any
    /// handler running on the (possibly exhausted) stack of the throw site.
    /// </remarks>
    private Expression TransformTraced(ExpressionTraceSession trace, Expression e)
    {
        int frame = trace.EnterTreatment(GetType(), e);
        try
        {
            if (_hasFlattenRules)
            {
                Expression flattenResult = TransformWithFlatten(e, trace, out Expression prepared, out bool boundary);
                trace.ExitTreatment(frame, e, prepared, flattenResult, boundary);
                return flattenResult;
            }

            TransformContext context = PrepareTransform(e);
            Expression result = TransformPrepared(context, trace);
            trace.ExitTreatment(frame, e, context.Expression, result, context.IsBoundary);
            return result;
        }
        catch (Exception exception) when (trace.TreatmentFailed(frame, exception))
        {
            // Never reached: the filter only records the failure.
            throw;
        }
    }

    /// <summary>
    /// <see cref="TransformCoreWithPreparedOperands"/> inside a traced operation (see <see cref="TransformTraced"/>).
    /// </summary>
    /// <param name="trace">The tracing state of the operation.</param>
    /// <param name="expression">The binary node to transform.</param>
    /// <param name="prepared">The node rebuilt from the prepared operands.</param>
    /// <returns>The result <see cref="TransformCoreWithPreparedOperands"/> returns.</returns>
    private Expression TransformPreparedOperandsTraced(ExpressionTraceSession trace, BinaryExpression expression, BinaryExpression prepared)
    {
        int frame = trace.EnterTreatment(GetType(), expression);
        try
        {
            var context = new TransformContext(prepared);
            Expression result = TransformPrepared(context, trace);
            trace.ExitTreatment(frame, expression, context.Expression, result, context.IsBoundary);
            return result;
        }
        catch (Exception exception) when (trace.TreatmentFailed(frame, exception))
        {
            // Never reached: the filter only records the failure.
            throw;
        }
    }

    /// <summary>
    /// Runs <see cref="TransformCore"/> on a binary node whose two operands are already prepared: the node is rebuilt
    /// from <paramref name="preparedLeft"/> and <paramref name="preparedRight"/> exactly as <see cref="PrepareBinary"/>
    /// rebuilds it, then the rules and <see cref="FinalizeExpression"/> run as in <see cref="TransformCore"/>. Only the
    /// two <see cref="PrepareExpression"/> calls are left out.
    /// </summary>
    /// <param name="expression">The binary node to transform.</param>
    /// <param name="preparedLeft">What <see cref="PrepareExpression"/> returns for <paramref name="expression"/>'s left operand.</param>
    /// <param name="preparedRight">What <see cref="PrepareExpression"/> returns for <paramref name="expression"/>'s right operand.</param>
    /// <returns>The result <see cref="TransformCore"/> returns for <paramref name="expression"/>.</returns>
    /// <remarks>
    /// The caller must guarantee that each prepared operand is the result <see cref="PrepareExpression"/> would build
    /// (same structure) and that skipping its preparation is not observable, so this is not an extensibility point.
    /// </remarks>
    internal Expression TransformCoreWithPreparedOperands(BinaryExpression expression, Expression preparedLeft, Expression preparedRight)
    {
        // A rule may re-enter this path without passing through TransformCore: check the stack here too.
        ExpressionResourceBudget.EnsureStack();
        return TransformCoreWithPreparedNode(expression, CopyBinaryExpression(expression, preparedLeft, preparedRight));
    }

    /// <summary>
    /// <see cref="TransformCoreWithPreparedOperands"/> for a caller that rebuilt the node itself
    /// (<see cref="CopyBinaryExpression"/> of <paramref name="expression"/> and its prepared operands), so that it knows the
    /// object the rules and <see cref="FinalizeExpression"/> receive (mission FLATTEN-MULT: the identity of a marked difference).
    /// </summary>
    /// <param name="expression">The binary node to transform, as the trace reports it.</param>
    /// <param name="prepared">The node rebuilt from the prepared operands, exactly as <see cref="CopyBinaryExpression"/> builds it.</param>
    /// <returns>The result <see cref="TransformCore"/> returns for <paramref name="expression"/>.</returns>
    /// <remarks>Same contract as <see cref="TransformCoreWithPreparedOperands"/>; not an extensibility point.</remarks>
    internal Expression TransformCoreWithPreparedNode(BinaryExpression expression, BinaryExpression prepared)
    {
        ExpressionResourceBudget.EnsureStack();
        if (ExpressionResourceBudget.ActiveTrace is { } trace) return TransformPreparedOperandsTraced(trace, expression, prepared);
        return TransformPrepared(new TransformContext(prepared), null);
    }

    /// <summary>
    /// The trace identity of the signature rule <paramref name="method"/> of this transformer's plan, for an engine entry that
    /// runs one rule directly on a prepared node and reports it in its own treatment (mission SIGN-P3,
    /// <c>ExpressionSimplifier.TryExtractCoefficientFactor</c>). Called only while an operation is traced.
    /// </summary>
    /// <param name="nodeType">The node type the rule is declared on.</param>
    /// <param name="method">The rule method (a runtime reflection object).</param>
    /// <returns>The rule's <see cref="ExpressionTransformRuleInfo"/>, or <see langword="null"/> when the plan holds no such rule.</returns>
    internal ExpressionTransformRuleInfo? FindRuleInfo(ExpressionType nodeType, MethodInfo method)
    {
        foreach (TransformRule rule in _transformPlan.GetCandidates(nodeType))
        {
            if (rule.Method.MethodHandle == method.MethodHandle) return rule.Info;
        }

        return null;
    }

    /// <summary>
    /// Applies the rules to a prepared node and, when none matches, <see cref="FinalizeExpression"/>: the part of
    /// <see cref="TransformCore"/> that follows <see cref="PrepareTransform"/>.
    /// </summary>
    /// <param name="context">The prepared node and its prepared sub-expressions.</param>
    /// <param name="trace">The tracing state of the operation, or <see langword="null"/> when it is not traced.</param>
    /// <returns>A possibly rewritten expression.</returns>
    /// <remarks>
    /// This is the single accounting point of the transformation budget: every execution of the engine on a node,
    /// whether it entered through <see cref="TransformCore(Expression)"/> or through a prepared-operand path such as
    /// <see cref="TransformCoreWithPreparedOperands"/>, passes here exactly once, so a future prepared path cannot
    /// bypass the count (the only other counting points are <see cref="TransformPreparedWithoutRules"/> and a
    /// <see cref="FlattenRuleDispatcher"/> call, each one visit per node).
    /// </remarks>
    private Expression TransformPrepared(TransformContext context, ExpressionTraceSession? trace)
    {
        // A node transformed while a rule admitted outside the gate runs (its re-entry or a comparison) gets its own admission.
        if (_ruleRunsOutsideGate) return TransformPreparedWithinOutsideGateRule(context, trace);

        ExpressionResourceBudget.ConsumeTransformVisit();

        // ETC R4 (C-05): a boundary (a quote the simplifier must not rewrite) is returned as is: no rule, not even a subclass
        // rule declared on ExpressionType.Quote, and no FinalizeExpression, so no override calling base.FinalizeExpression can
        // rebuild it either.
        if (context.IsBoundary) return context.Expression;

        // ETC R4: an extension node (the only opaque context) never reaches rule dispatch, which reads the node's virtual
        // NodeType to select candidates and match signatures: no rule, not even one declared on ExpressionType.Extension, runs
        // on it. FinalizeExpression still receives it, with an empty child list, as before.
        // Mission NAN: a prepared node whose result is already established (a NaN operation the policy lets absorb its other
        // operand) is returned before any rule can distribute or rebuild it; see TryShortCircuitPrepared.
        if (!context.IsOpaque && TryShortCircuitPrepared(context.Expression, out Expression? established))
        {
            trace?.Finalized(context.Expression, established);
            return established;
        }

        if (!context.IsOpaque && TryTransform(context, trace, out Expression? result))
        {
            // Preserves the pre-refactor behavior where a matching rule returning null (allowed for the
            // single-parameter and Expression[]-shaped overloads, see TryInvokeTransformMethod) made
            // Transform itself return null rather than falling back to FinalizeExpression.
            return result!;
        }

        return FinalizePrepared(context, trace);
    }

    /// <summary>
    /// <see cref="TransformPrepared"/> without the signature rules: a crossed node of a chain whose flatten rules took over
    /// the signature rules of their group and declined it (see <see cref="FlattenGroup.TakesOverCoveredRules"/>) is counted and
    /// finalized only. A method of its own, so that the hot path of every transformer is unchanged.
    /// </summary>
    /// <param name="context">The prepared crossed node: a framework binary or unary node, never a boundary nor opaque.</param>
    /// <param name="trace">The tracing state of the operation, or <see langword="null"/>.</param>
    /// <returns>The finalized node.</returns>
    /// <remarks>
    /// Only reached from <see cref="TransformWithFlatten"/>, which already cleared the admission state of a rule admitted
    /// outside the effect gate, so <see cref="RuleRunsOutsideGate"/> is never set here.
    /// </remarks>
    private Expression TransformPreparedWithoutRules(TransformContext context, ExpressionTraceSession? trace)
    {
        ExpressionResourceBudget.ConsumeTransformVisit();
        return FinalizePrepared(context, trace);
    }

    /// <summary>The finalization of <see cref="TransformPrepared"/>: <see cref="FinalizeExpression"/> and its trace event.</summary>
    /// <param name="context">The prepared node and its prepared sub-expressions.</param>
    /// <param name="trace">The tracing state of the operation, or <see langword="null"/>.</param>
    /// <returns>The finalized node.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Expression FinalizePrepared(TransformContext context, ExpressionTraceSession? trace)
    {
        // An untraversed node (PrepareDefault) is finalized with an empty child list, exactly as before ETC R1a (its opaque
        // context materializes Array.Empty), so every subclass observes the same FinalizeExpression calls;
        // CopyExpression's arity contract (C-02) then keeps it.
        Expression finalized = context.Expression is ConstantExpression
            ? FinalizeExpression(context.Expression, Array.Empty<Expression>())
            : FinalizeExpression(context.Expression, context.MaterializeExpressionParameters());
        trace?.Finalized(context.Expression, finalized);
        return finalized;
    }

    /// <summary>
    /// <see cref="TransformPrepared"/> for a node reached from a rule admitted outside the effect gate: clears
    /// <see cref="RuleRunsOutsideGate"/> while the node is transformed and restores it afterwards, even on failure.
    /// </summary>
    /// <param name="context">The prepared node and its prepared sub-expressions.</param>
    /// <param name="trace">The tracing state of the operation, or <see langword="null"/>.</param>
    /// <returns>The result of <see cref="TransformPrepared"/>.</returns>
    private Expression TransformPreparedWithinOutsideGateRule(TransformContext context, ExpressionTraceSession? trace)
    {
        _ruleRunsOutsideGate = false;
        try
        {
            return TransformPrepared(context, trace);
        }
        finally
        {
            _ruleRunsOutsideGate = true;
        }
    }

    /// <summary>
    /// Dispatches to the node-type-specific <c>Prepare*</c> method that prepares/recurses into
    /// sub-expressions via <see cref="PrepareExpression"/>, rebuilds the node where applicable, and
    /// assembles the expression parameter array later used by <see cref="TryTransform(TransformContext, TransformRule[], ExpressionTraceSession?, out Expression?)"/>.
    /// </summary>
    /// <remarks>
    /// ETC R1b (compatibility entry C-03): <see cref="MemberExpression"/>, <see cref="TypeBinaryExpression"/>,
    /// <see cref="NewExpression"/>, <see cref="NewArrayExpression"/> and <see cref="DefaultExpression"/> are traversed for
    /// every transformer: their children are prepared in <see cref="ExpressionVisitor"/> order, passed to the rules and to
    /// <see cref="FinalizeExpression"/>, and the node is rebuilt faithfully. The cases are type patterns over sealed or
    /// unrelated framework classes, so their order does not matter; every other family still reaches
    /// <see cref="PrepareDefault"/> and stays opaque.
    /// <para>
    /// ETC R2 (C-03 extended): <see cref="BlockExpression"/>, <see cref="TryExpression"/>, <see cref="SwitchExpression"/>,
    /// <see cref="LoopExpression"/>, <see cref="GotoExpression"/> and <see cref="LabelExpression"/> are traversed too, and
    /// <see cref="RuntimeVariablesExpression"/> and <see cref="DebugInfoExpression"/> have explicit policies. Their
    /// positional child layout (what the rules and <see cref="FinalizeExpression"/> receive, and what
    /// <see cref="CopyExpression"/> accepts) is documented on each <c>Prepare*</c> method.
    /// </para>
    /// <para>
    /// ETC R3 (C-03 extended): <see cref="MemberInitExpression"/>, <see cref="ListInitExpression"/> and
    /// <see cref="IndexExpression"/> are traversed too, with their bindings and initializers (<see cref="MemberAssignment"/>,
    /// <see cref="MemberMemberBinding"/>, <see cref="MemberListBinding"/>, <see cref="ElementInit"/>). Their positional child
    /// layout flattens the bindings and initializers in declaration order (see <see cref="PrepareMemberInit"/>,
    /// <see cref="PrepareListInit"/> and <see cref="PrepareIndex"/>).
    /// </para>
    /// <para>
    /// ETC R4 (C-03 extended): <see cref="DynamicExpression"/> is traversed too (<see cref="PrepareDynamic"/>: its arguments, in
    /// order; the binder and the delegate type are metadata). Only nodes of a class outside the framework expression object
    /// model (extension nodes, see <see cref="ExpressionOpacity"/>) still reach <see cref="PrepareDefault"/>; every case is a
    /// type pattern, so such a node is recognized without reading any of its members.
    /// </para>
    /// </remarks>
    private TransformContext PrepareTransform(Expression e) => e switch
    {
        ConstantExpression cc => PrepareConstant(cc),
        UnaryExpression ue => PrepareUnary(ue),
        BinaryExpression be => PrepareBinary(be),
        MethodCallExpression mce => PrepareMethodCall(mce),
        ConditionalExpression ce => PrepareConditional(ce),
        ParameterExpression pe => PrepareParameter(pe),
        InvocationExpression ie => PrepareInvocation(ie),
        LambdaExpression le => PrepareLambda(le),
        MemberExpression me => PrepareMember(me),
        TypeBinaryExpression tbe => PrepareTypeBinary(tbe),
        NewExpression ne => PrepareNew(ne),
        NewArrayExpression nae => PrepareNewArray(nae),
        DefaultExpression de => PrepareDefaultValue(de),
        BlockExpression block => PrepareBlock(block),
        TryExpression @try => PrepareTry(@try),
        SwitchExpression @switch => PrepareSwitch(@switch),
        LoopExpression loop => PrepareLoop(loop),
        GotoExpression @goto => PrepareGoto(@goto),
        LabelExpression label => PrepareLabel(label),
        RuntimeVariablesExpression runtimeVariables => PrepareRuntimeVariables(runtimeVariables),
        DebugInfoExpression debugInfo => PrepareDebugInfo(debugInfo),
        MemberInitExpression memberInit => PrepareMemberInit(memberInit),
        ListInitExpression listInit => PrepareListInit(listInit),
        IndexExpression index => PrepareIndex(index),
        DynamicExpression dynamic => PrepareDynamic(dynamic),
        _ => PrepareDefault(e),
    };

    /// <summary>
    /// Prepares a <see cref="ConstantExpression"/>: it has no sub-expressions, and the argument list
    /// passed to candidate transform methods is the node itself followed by its boxed <c>Value</c>.
    /// </summary>
    /// <param name="cc">The constant expression to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>.</returns>
    private TransformContext PrepareConstant(ConstantExpression cc)
        => new(cc, Array.Empty<Expression>());

    /// <summary>
    /// Prepares a <see cref="UnaryExpression"/> by preparing its <c>Operand</c> and rebuilding the
    /// node via <see cref="CopyUnaryExpression"/> so that candidate transform methods observe the
    /// prepared operand rather than the original one.
    /// </summary>
    /// <param name="ue">The unary expression to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>.</returns>
    /// <remarks>
    /// Unlike <see cref="PrepareMethodCall"/>, <see cref="PrepareConditional"/>, etc., this deliberately
    /// does not build an <see cref="Expression"/>[1] array: <see cref="CopyUnaryExpression"/> rebuilds the
    /// node directly from the local <c>operand</c> variable, and the unary-specific
    /// <see cref="TransformContext"/> constructor stores no array — see <see cref="TransformContext"/>'s
    /// remarks. The rebuilt node's own <c>Operand</c> becomes the logical storage for its one prepared
    /// child, materialized into a real array only if a rule or <see cref="FinalizeExpression"/> actually
    /// needs one (<see cref="TransformContext.MaterializeExpressionParameters"/>).
    /// </remarks>
    private TransformContext PrepareUnary(UnaryExpression ue)
    {
        // A rethrow (Throw without operand, possibly typed) has nothing to prepare: its null operand is never passed to
        // PrepareExpression (ETC-13) and the node is not rebuilt, so its declared Type is kept. The lazy context still
        // exposes the historical [null] child list to rules and FinalizeExpression.
        if (ue.Operand is null)
        {
            return new TransformContext(ue);
        }

        // ETC R4 (C-05): a quote is a strict boundary when this transformer says so (the simplifier by default): its quoted
        // lambda is not prepared, and the node is neither matched by rules nor finalized (see TransformPrepared).
        if (ue.NodeType == ExpressionType.Quote && TreatsQuotesAsBoundaries)
        {
            return TransformContext.Boundary(ue);
        }

        Expression operand = PrepareExpression(ue.Operand);
        UnaryExpression copied = RebuildUnaryExpression(ue, operand);
        return new TransformContext(copied);
    }

    /// <summary>
    /// Rebuilds a <see cref="UnaryExpression"/> from its (already prepared) <paramref name="operand"/>, preserving
    /// <see cref="UnaryExpression.Method"/> and <see cref="Expression.Type"/> (see <see cref="CopyUnaryExpression"/>).
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c>, not <c>protected</c>: this is deliberately not a new public/protected
    /// extensibility point for third-party <see cref="ExpressionTransformer"/> subclasses (which live in
    /// other assemblies and therefore cannot see or override an <see langword="internal"/> member) — only
    /// same-assembly code such as <see cref="Utils.Mathematics.Expressions.ExpressionSimplifier"/> can
    /// override it. Since ETC R1b (compatibility entry C-01) the faithful reconstruction is the default for every
    /// transformer; before, only the exact built-in simplifier type rebuilt faithfully (ETC-04).
    /// </remarks>
    /// <param name="expression">The original unary expression being rebuilt.</param>
    /// <param name="operand">The (already prepared) operand.</param>
    /// <returns>A unary expression with the same node type and the supplied operand.</returns>
    internal virtual UnaryExpression RebuildUnaryExpression(UnaryExpression expression, Expression operand)
        => CopyUnaryExpression(expression, operand);

    /// <summary>
    /// Prepares a <see cref="BinaryExpression"/> by preparing its <c>Left</c> and <c>Right</c>
    /// operands and rebuilding the node via <see cref="CopyExpression"/> (which preserves
    /// <see cref="BinaryExpression.Method"/>, <see cref="BinaryExpression.IsLiftedToNull"/>, and
    /// <see cref="BinaryExpression.Conversion"/>).
    /// </summary>
    /// <param name="be">The binary expression to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>.</returns>
    /// <remarks>
    /// Unlike most other <c>Prepare*</c> methods (only <see cref="PrepareUnary"/> shares this), this
    /// deliberately does not build an <see cref="Expression"/>[2] array: <see cref="CopyBinaryExpression"/>
    /// rebuilds the node directly from the local <c>left</c>/<c>right</c> variables, and the
    /// binary-specific <see cref="TransformContext"/> constructor stores no array — see
    /// <see cref="TransformContext"/>'s remarks. The rebuilt node's own <c>Left</c>/<c>Right</c> become the
    /// logical storage for its two prepared children, materialized into a real array only if a rule or
    /// <see cref="FinalizeExpression"/> actually needs one (<see cref="TransformContext.MaterializeExpressionParameters"/>).
    /// </remarks>
    private TransformContext PrepareBinary(BinaryExpression be)
    {
        Expression left = PrepareExpression(be.Left);
        Expression right = PrepareExpression(be.Right);
        BinaryExpression copied = CopyBinaryExpression(be, left, right);

        // Mission FLATTEN-MULT: the prepared node of a watched raw node is recorded (one thread-static read otherwise).
        if (t_preparedBinaryProbe is { } probe && ReferenceEquals(probe.Raw, be)) probe.Prepared = copied;
        return new TransformContext(copied);
    }

    /// <summary>
    /// Prepares a <see cref="MethodCallExpression"/> by preparing the instance receiver (if any) and
    /// every argument, then rebuilding the call inline (rather than through <see cref="CopyExpression"/>)
    /// so the prepared receiver is preserved; an unchanged call holding an opaque child is kept (see <see cref="RebuildMethodCall"/>).
    /// </summary>
    /// <param name="mce">The method-call expression to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>.</returns>
    private TransformContext PrepareMethodCall(MethodCallExpression mce)
    {
        // Transform the instance receiver alongside the arguments. The previous code
        // only prepared arguments, leaving mce.Object as the original (un-transformed)
        // expression. Rebuilding inline (rather than through CopyExpression) lets us
        // pass the transformed receiver without adding an extra parameter slot.
        Expression? transformedObject = mce.Object is null ? null : PrepareExpression(mce.Object);

        // Indexed loop instead of Select(...).ToArray(): mce.Arguments is a ReadOnlyCollection
        // (already IList-backed, so ToArray() would allocate the same exact-size array), but this
        // avoids the iterator/delegate overhead of Select for what is a hot path. The receiver above
        // is still prepared before any argument, and arguments are prepared strictly in order.
        int argumentCount = mce.Arguments.Count;
        Expression[] expressionParameters = argumentCount == 0
            ? Array.Empty<Expression>()
            : new Expression[argumentCount];
        for (int i = 0; i < argumentCount; i++)
        {
            expressionParameters[i] = PrepareExpression(mce.Arguments[i]);
        }

        MethodCallExpression copied = RebuildMethodCall(mce, transformedObject, expressionParameters);

        return new TransformContext(copied, expressionParameters);
    }

    /// <summary>
    /// Rebuilds a <see cref="MethodCallExpression"/> on <paramref name="receiver"/> and <paramref name="arguments"/> with the same
    /// <see cref="MethodCallExpression.Method"/>, through the framework factory, except for an unchanged call holding an opaque
    /// child, which is returned itself (see <see cref="KeepsUnchangedOpaqueParent"/>).
    /// </summary>
    /// <param name="original">The call being rebuilt.</param>
    /// <param name="receiver">Its (prepared, copied or substituted) receiver, <see langword="null"/> for a static method.</param>
    /// <param name="arguments">Its (prepared, copied or substituted) arguments.</param>
    /// <returns>The rebuilt call, or <paramref name="original"/> for an unchanged call holding an opaque child.</returns>
    /// <exception cref="ArgumentException">The receiver or an argument does not fit the method (raised by the framework factory).</exception>
    private static MethodCallExpression RebuildMethodCall(MethodCallExpression original, Expression? receiver, Expression[] arguments)
    {
        if (KeepsUnchangedOpaqueParent(original.Object, original, receiver, arguments)) return original;

        return receiver is null
            ? Expression.Call(original.Method, arguments)
            : Expression.Call(receiver, original.Method, arguments);
    }

    /// <summary>
    /// Whether a call or an invocation must be kept as is instead of rebuilt (ETC R4): its first child (receiver or invoked
    /// expression) and its arguments are the very instances it already holds, and one of them is an opaque extension node.
    /// </summary>
    /// <param name="originalFirst">The receiver or invoked expression of the node (<see langword="null"/> for a static call).</param>
    /// <param name="originalArguments">The node itself, read through <see cref="IArgumentProvider"/> (no argument collection is built).</param>
    /// <param name="first">The (prepared, copied or substituted) receiver or invoked expression.</param>
    /// <param name="arguments">The (prepared, copied or substituted) arguments.</param>
    /// <returns><see langword="true"/> to keep the node.</returns>
    /// <remarks>
    /// <para>
    /// The framework factories validate every direct child of the node they build, reading its <see cref="Expression.NodeType"/>
    /// and <see cref="Expression.Type"/>, an extension node's included. Rebuilding an unchanged node only to validate it again
    /// would read these virtual getters for nothing, so such a node is kept. An extension node deeper in the tree is not read by
    /// the rebuild of this node (its direct children are framework nodes), so only the direct children matter.
    /// </para>
    /// <para>
    /// Every other node keeps its historical rebuild, hence its historical identity: a node over ordinary children is rebuilt
    /// even when nothing changed (a derived simplifier's <c>base.FinalizeExpression</c> keeps returning a distinct copy, PR
    /// #582), and a node whose child really changed is rebuilt with that change, an opaque child validated by the factory as
    /// when the source tree was built (no public factory builds the node without it). The decision reads no member of a child:
    /// opacity is a chain of type tests (<see cref="ExpressionOpacity.IsOpaque"/>) and the comparison is by reference.
    /// </para>
    /// </remarks>
    private static bool KeepsUnchangedOpaqueParent(Expression? originalFirst, IArgumentProvider originalArguments, Expression? first, Expression[] arguments)
    {
        // The opacity scan comes first, so an ordinary node reads nothing of its original before its historical rebuild.
        bool opaque = first is not null && ExpressionOpacity.IsOpaque(first);
        for (int i = 0; !opaque && i < arguments.Length; i++)
        {
            opaque = arguments[i] is not null && ExpressionOpacity.IsOpaque(arguments[i]);
        }

        if (!opaque || !ReferenceEquals(first, originalFirst) || arguments.Length != originalArguments.ArgumentCount) return false;

        for (int i = 0; i < arguments.Length; i++)
        {
            if (!ReferenceEquals(arguments[i], originalArguments.GetArgument(i))) return false;
        }

        return true;
    }

    /// <summary>
    /// Prepares a <see cref="ConditionalExpression"/> by preparing its <c>Test</c>, <c>IfTrue</c>, and
    /// <c>IfFalse</c> branches and rebuilding the node via <see cref="CopyExpression"/>.
    /// </summary>
    /// <param name="ce">The conditional expression to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>.</returns>
    private TransformContext PrepareConditional(ConditionalExpression ce)
    {
        // A ternary has exactly three sub-expressions (Test, IfTrue, IfFalse). Without an
        // explicit case here it fell through to the default branch, which produced an empty
        // sub-expression array; CopyExpression's Conditional branch then indexed parameters[0..2]
        // and threw IndexOutOfRangeException (see TODO-2026-07-11-pass3.md item #43 note).
        Expression[] expressionParameters =
        [
            PrepareExpression(ce.Test),
            PrepareExpression(ce.IfTrue),
            PrepareExpression(ce.IfFalse)
        ];
        var copied = (ConditionalExpression)CopyExpression(ce, expressionParameters);
        return new TransformContext(copied, expressionParameters);
    }

    /// <summary>
    /// Prepares a <see cref="ParameterExpression"/>: it is a leaf node with no sub-expressions, so it
    /// is returned unchanged.
    /// </summary>
    /// <param name="pe">The parameter expression to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>.</returns>
    private TransformContext PrepareParameter(ParameterExpression pe)
        => new(pe, Array.Empty<Expression>());

    /// <summary>
    /// Prepares an <see cref="InvocationExpression"/> by preparing the invoked target expression and
    /// every argument, then rebuilding the node via <see cref="RebuildInvocationExpression"/> (an unchanged invocation holding an
    /// opaque child is kept).
    /// </summary>
    /// <param name="ie">The invocation expression to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>.</returns>
    private TransformContext PrepareInvocation(InvocationExpression ie)
    {
        Expression invokedExpression = PrepareExpression(ie.Expression);

        // Indexed loop instead of Select(...).ToArray(): the target is prepared before any
        // argument, and arguments are prepared strictly in order (see PrepareMethodCall for why
        // this avoids Select's iterator/delegate overhead without changing allocation counts).
        int argumentCount = ie.Arguments.Count;
        Expression[] expressionParameters = argumentCount == 0
            ? Array.Empty<Expression>()
            : new Expression[argumentCount];
        for (int i = 0; i < argumentCount; i++)
        {
            expressionParameters[i] = PrepareExpression(ie.Arguments[i]);
        }

        InvocationExpression copied = RebuildInvocationExpression(ie, invokedExpression, expressionParameters);

        return new TransformContext(copied, expressionParameters);
    }

    /// <summary>
    /// Rebuilds an <see cref="InvocationExpression"/> on <paramref name="invokedExpression"/> and <paramref name="arguments"/>
    /// through the framework factory, except for an unchanged invocation holding an opaque child, which is returned itself (see
    /// <see cref="KeepsUnchangedOpaqueParent"/>).
    /// </summary>
    /// <param name="original">The invocation being rebuilt.</param>
    /// <param name="invokedExpression">Its (prepared, copied or substituted) invoked expression.</param>
    /// <param name="arguments">Its (prepared, copied or substituted) arguments.</param>
    /// <returns>The rebuilt invocation, or <paramref name="original"/> for an unchanged invocation holding an opaque child.</returns>
    /// <exception cref="ArgumentException">An argument does not fit the delegate (raised by the framework factory).</exception>
    private static InvocationExpression RebuildInvocationExpression(InvocationExpression original, Expression invokedExpression, Expression[] arguments)
    {
        if (KeepsUnchangedOpaqueParent(original.Expression, original, invokedExpression, arguments)) return original;

        return Expression.Invoke(invokedExpression, arguments);
    }

    /// <summary>
    /// Prepares a <see cref="LambdaExpression"/> by preparing its parameters and recursively calling
    /// <see cref="TransformCore(Expression)"/> directly on its body (rather than <see cref="PrepareExpression"/>),
    /// then rebuilding the lambda.
    /// </summary>
    /// <param name="le">The lambda expression to prepare.</param>
    /// <returns>
    /// The resulting <see cref="TransformContext"/>. Its positional children (passed to the rules, to
    /// <see cref="FinalizeExpression"/> and accepted by <see cref="CopyExpression"/>, ETC R4) are the prepared parameter
    /// declarations, in order; the body is never a child: it is transformed here and already in the rebuilt lambda.
    /// </returns>
    private TransformContext PrepareLambda(LambdaExpression le)
    {
        // Parameters must all be prepared, in order, before TransformCore(le.Body) runs below (a subclass may rely on
        // that ordering). The array's runtime type stays ParameterExpression[] even though it is stored through the
        // Expression[]-typed TransformContext.expressionParameters field — code elsewhere (and the Expression.Lambda
        // call just below) still depends on that runtime type. A PrepareExpression override returning the wrong type
        // still throws InvalidCastException immediately, before the body is ever transformed (see PrepareVariables).
        ParameterExpression[] expressionParameters = PrepareVariables(le.Parameters);

        // OnEnterLambdaScope/OnExitLambdaScope bracket the body traversal so a same-assembly
        // subclass can track the currently-open lexical parameter scope for the single, synchronous
        // recursive descent through TransformCore(le.Body) below — see the hooks' remarks. The
        // finally block guarantees the scope is always closed, even if a rule or PrepareExpression
        // throws while preparing the body.
        OnEnterLambdaScope(le, expressionParameters);
        ExpressionTraceSession? trace = ExpressionResourceBudget.ActiveDetailedTrace;
        trace?.Scope(ExpressionTransformEventKind.ScopeEnter, ExpressionTraceScopeKind.Lambda, le);
        Expression preparedBody;
        try
        {
            preparedBody = TransformCore(le.Body);
        }
        finally
        {
            OnExitLambdaScope(le, expressionParameters);
            trace?.Scope(ExpressionTransformEventKind.ScopeExit, ExpressionTraceScopeKind.Lambda, le);
        }

        LambdaExpression copied = RebuildLambdaExpression(le, preparedBody, expressionParameters);

        return new TransformContext(copied, expressionParameters);
    }

    /// <summary>
    /// Called immediately before <see cref="TransformCore(Expression)"/> visits <paramref name="original"/>'s
    /// body, once its (already prepared) <paramref name="parameters"/> are known. Paired with
    /// <see cref="OnExitLambdaScope"/>, always called even if preparing the body throws.
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c>, not <c>protected</c>: like <see cref="RebuildUnaryExpression"/> and
    /// <see cref="RebuildLambdaExpression"/>, this is deliberately not a new public/protected
    /// extensibility point for third-party <see cref="ExpressionTransformer"/> subclasses. It exists so a
    /// same-assembly subclass can track the currently-open lexical parameter-binding scope for the single
    /// synchronous recursive descent currently running through this instance's <c>Transform</c>/
    /// <see cref="TransformCore(Expression)"/> call chain — without storing that state as shared mutable
    /// instance state (which would not be safe across concurrent or re-entrant calls on a shared
    /// instance). See <see cref="Utils.Mathematics.Expressions.ExpressionSimplifier"/>'s override, which
    /// pushes onto a <c>[ThreadStatic]</c> scope stack used only to seed the S4 structural canonical
    /// ordering key with the enclosing lambda scope it cannot otherwise observe (a canonicalization
    /// decision made several frames below this call, deep inside <c>FinalizeExpression</c>, has no other
    /// way to learn which lambdas currently enclose the node it is ordering).
    /// <para>
    /// The base implementation is a no-op, so every other <see cref="ExpressionTransformer"/> subclass's
    /// behavior is completely unchanged by this hook's existence.
    /// </para>
    /// </remarks>
    /// <param name="original">The lambda expression whose body is about to be prepared.</param>
    /// <param name="parameters">The lambda's (already prepared) parameters, in declaration order.</param>
    internal virtual void OnEnterLambdaScope(LambdaExpression original, ParameterExpression[] parameters) { }

    /// <summary>
    /// Paired with <see cref="OnEnterLambdaScope"/>: called once <paramref name="original"/>'s body has
    /// finished being prepared (successfully or not). The base implementation is a no-op.
    /// </summary>
    /// <param name="original">The lambda expression whose body was just prepared.</param>
    /// <param name="parameters">The same parameters passed to the paired <see cref="OnEnterLambdaScope"/> call.</param>
    internal virtual void OnExitLambdaScope(LambdaExpression original, ParameterExpression[] parameters) { }

    /// <summary>
    /// Called immediately before the statements of <paramref name="original"/> are prepared, once its (already prepared)
    /// <paramref name="variables"/> are known (ETC R2). Paired with <see cref="OnExitBlockScope"/>, always called even if
    /// preparing a statement throws. Called for every block, including a block without variable.
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c> like <see cref="OnEnterLambdaScope"/> (H-7): not an extensibility point for third-party
    /// subclasses. <see cref="Utils.Mathematics.Expressions.ExpressionSimplifier"/> overrides it so its S4 canonical ordering
    /// treats block variables as bound. The base implementation is a no-op.
    /// </remarks>
    /// <param name="original">The block whose statements are about to be prepared.</param>
    /// <param name="variables">The block's (already prepared) variables, in declaration order.</param>
    internal virtual void OnEnterBlockScope(BlockExpression original, ParameterExpression[] variables) { }

    /// <summary>
    /// Paired with <see cref="OnEnterBlockScope"/>: called once the statements of <paramref name="original"/> have been
    /// prepared (successfully or not). The base implementation is a no-op.
    /// </summary>
    /// <param name="original">The block whose statements were just prepared.</param>
    /// <param name="variables">The same variables passed to the paired <see cref="OnEnterBlockScope"/> call.</param>
    internal virtual void OnExitBlockScope(BlockExpression original, ParameterExpression[] variables) { }

    /// <summary>
    /// Called immediately before the filter and body of <paramref name="original"/> are prepared, once its (already
    /// prepared) <paramref name="variable"/> is known (ETC R2). Paired with <see cref="OnExitCatchScope"/>, always called
    /// even if preparing the filter or the body throws. Called for every handler, including one without variable.
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c> like <see cref="OnEnterLambdaScope"/> (H-7). The catch variable is in scope in the filter and
    /// the body only, never in the protected body, a sibling handler, the finally or the fault. The base implementation
    /// is a no-op.
    /// </remarks>
    /// <param name="original">The handler whose filter and body are about to be prepared.</param>
    /// <param name="variable">The handler's (already prepared) variable, or <see langword="null"/> when it declares none.</param>
    internal virtual void OnEnterCatchScope(CatchBlock original, ParameterExpression? variable) { }

    /// <summary>
    /// Paired with <see cref="OnEnterCatchScope"/>: called once the filter and body of <paramref name="original"/> have
    /// been prepared (successfully or not). The base implementation is a no-op.
    /// </summary>
    /// <param name="original">The handler whose filter and body were just prepared.</param>
    /// <param name="variable">The same variable passed to the paired <see cref="OnEnterCatchScope"/> call.</param>
    internal virtual void OnExitCatchScope(CatchBlock original, ParameterExpression? variable) { }

    /// <summary>
    /// Decides whether the rules may run on a prepared node (ETC R1b). Asked at most once per node, and only when a rule's
    /// signature and first parameter match it; when it returns <see langword="false"/>, no rule runs and the node goes to
    /// <see cref="FinalizeExpression"/>. The base implementation allows every rule.
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c> like the other reconstruction hooks (H-7): not an extensibility point for third-party
    /// subclasses. <see cref="Utils.Mathematics.Expressions.ExpressionSimplifier"/> overrides it to keep its symbolic rules
    /// away from operands whose evaluation is observable (C-06).
    /// </remarks>
    /// <param name="node">The prepared node.</param>
    /// <returns><see langword="true"/> if the rules may run.</returns>
    internal virtual bool AllowsRules(Expression node) => true;

    /// <summary>
    /// Decides whether the <see cref="FlattenAttribute"/> rules may receive the chain rooted at <paramref name="root"/>, asked
    /// once per chain root, on the raw root, before the extraction. The base implementation asks <see cref="AllowsRules"/>:
    /// inert operands make the whole chain inert.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>internal virtual</c> like <see cref="AllowsRules"/> (H-7): not an extensibility point for third-party subclasses.
    /// A chain that is not admitted is neither extracted nor given to a rule: its root is transformed historically, and the
    /// chains below it are offered when the traversal reaches them.
    /// </para>
    /// <para>
    /// A transformer of this assembly overrides it to decide by itself, before anything is extracted, which chains its
    /// flatten rules treat (<see cref="ExpressionRuleRejection.ChainNotAdmitted"/> otherwise). Its test must then imply what
    /// <see cref="AllowsRules"/> guarantees, since the effect gate is not asked. <see cref="AllowsRules"/> analyzes the
    /// operands recursively: one more walk per chain, and a chain depth bounded by the execution stack.
    /// </para>
    /// </remarks>
    /// <param name="root">The raw root of a chain: a crossed node of a declared operator.</param>
    /// <returns><see cref="ExpressionRuleRejection.None"/> to extract the chain and give it to its rules; otherwise the reason reported by a detailed trace.</returns>
    internal virtual ExpressionRuleRejection FlattenAdmission(Expression root)
        => AllowsRules(root) ? ExpressionRuleRejection.None : ExpressionRuleRejection.EffectGate;

    /// <summary>
    /// Finishes the result of a chain whose admission (<see cref="FlattenAdmission"/>) refused the root, when that root is the
    /// <em>boundary</em> of its chain: no node of the same group is transforming it as one of its crossed operands or through
    /// one of its rules (see <see cref="TransformWithFlatten"/>). Called once per such root, after its historical treatment.
    /// The base implementation returns <paramref name="result"/>.
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c> like <see cref="FlattenAdmission"/>: not an extensibility point for third-party subclasses. The
    /// built-in simplifier gives the result to the global factoring of its additive chains when the result, unlike the raw root,
    /// is a factorable chain (mission C3c, <c>docs/expressions/SimplifierFlatten.md</c> §21).
    /// </remarks>
    /// <param name="root">The raw root of the refused chain.</param>
    /// <param name="result">The result of its historical treatment.</param>
    /// <returns>The result of the root.</returns>
    internal virtual Expression FinishRefusedChain(Expression root, Expression result) => result;

    /// <summary>
    /// Decides, when <see cref="AllowsRules"/> refused a node, whether the rules audited by <see cref="IsAuditedRule"/> may
    /// still run on it, each checking the permissions of the evaluations it actually rewrites (S5 P18 Architecture C). Asked
    /// at most once per refused node. The base implementation refuses, so the refusal of <see cref="AllowsRules"/> stays final.
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c> like <see cref="AllowsRules"/> (H-7): not an extensibility point for third-party subclasses.
    /// While such a rule runs, <see cref="RuleRunsOutsideGate"/> is <see langword="true"/>.
    /// </remarks>
    /// <param name="node">The prepared node the gate refused.</param>
    /// <returns><see langword="true"/> if the audited rules may run.</returns>
    internal virtual bool AllowsAuditedRulesOutsideGate(Expression node) => false;

    /// <summary>
    /// Lets a transformer return the result of a prepared node before its rules are dispatched, when that result is already
    /// established from the prepared operands (mission NAN: the built-in simplifier's <c>NaN</c> fold). Called once per
    /// transformation visit of a node that is neither a boundary nor opaque, after the visit is counted; the base implementation
    /// declines.
    /// </summary>
    /// <param name="node">The prepared node (its operands are prepared).</param>
    /// <param name="result">Receives the result when the method returns <see langword="true"/>.</param>
    /// <returns><see langword="true"/> when the rules and the finalization must be skipped.</returns>
    /// <remarks>
    /// Not an extensibility point: an override must decide from type tests and the prepared operands only, run no user code and
    /// never read a member of an opaque node. The traced event of a short circuit is a finalization of the node.
    /// </remarks>
    internal virtual bool TryShortCircuitPrepared(Expression node, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expression? result)
    {
        result = null;
        return false;
    }

    /// <summary>
    /// Whether <paramref name="method"/>, a rule of this transformer's plan, declares the permissions of every evaluation it
    /// rewrites and checks them itself when <see cref="RuleRunsOutsideGate"/> is set, so that it may run on a node the effect
    /// gate refused (see <see cref="AllowsAuditedRulesOutsideGate"/>). The base implementation audits no rule. The answer must
    /// depend on the method only: it is cached with the plan.
    /// </summary>
    /// <param name="method">The rule method (a runtime reflection object of the plan).</param>
    /// <returns><see langword="true"/> for an audited rule.</returns>
    internal virtual bool IsAuditedRule(MethodInfo method) => false;

    /// <summary>
    /// Whether the rule running on this thread was admitted outside the effect gate (<see cref="AllowsAuditedRulesOutsideGate"/>),
    /// so its operands are not proven inert and it must check the permissions of what it rewrites. Set by the dispatch for
    /// the duration of such a rule's call, including the rules it calls directly, and cleared while any node is transformed
    /// (<see cref="TransformPrepared"/>), so the nested rules and finalizations of a rewrite see their own admission.
    /// </summary>
    [ThreadStatic]
    private static bool _ruleRunsOutsideGate;

    /// <summary>Gets whether the rule running on this thread was admitted outside the effect gate (see <see cref="_ruleRunsOutsideGate"/>).</summary>
    internal static bool RuleRunsOutsideGate => _ruleRunsOutsideGate;

    /// <summary>
    /// Gets whether a quoted expression (<see cref="ExpressionType.Quote"/>) is a strict transformation boundary for this
    /// transformer (ETC R4, compatibility entry C-05): when <see langword="true"/>, the quote is returned as is, its quoted
    /// lambda is never prepared, no rule runs on it and <see cref="FinalizeExpression"/> does not receive it. The base
    /// implementation returns <see langword="false"/>, so a generic transformer keeps traversing quotes as it always did.
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c> like the other reconstruction hooks (H-7): not an extensibility point for third-party
    /// subclasses. <see cref="Utils.Mathematics.Expressions.ExpressionSimplifier"/> overrides it from its init-only
    /// <see cref="Utils.Mathematics.Expressions.ExpressionSimplifier.SimplifyQuotedExpressions"/> option, so the policy of an
    /// instance is fixed at construction and identical for every call, nested or concurrent. This policy only concerns the
    /// transformation: substitution (<see cref="ReplaceArguments"/>) never enters a quote, whatever it says.
    /// </remarks>
    internal virtual bool TreatsQuotesAsBoundaries => false;

    /// <summary>
    /// Rebuilds a <see cref="LambdaExpression"/> from its (already prepared) <paramref name="body"/> and
    /// <paramref name="parameters"/>, preserving the delegate <see cref="LambdaExpression.Type"/>,
    /// <see cref="LambdaExpression.Name"/> and <see cref="LambdaExpression.TailCall"/>.
    /// </summary>
    /// <remarks>
    /// <c>internal virtual</c> for the same reason as <see cref="RebuildUnaryExpression"/>: not a new
    /// extensibility point for third-party subclasses. Since ETC R1b (compatibility entry C-01) this faithful
    /// reconstruction is the default for every transformer, at every nesting depth; before, the base rebuilt with the
    /// type-inferring <see cref="Expression.Lambda(Expression, ParameterExpression[])"/> (ETC-05) and only the exact
    /// built-in simplifier type kept the metadata. A body whose type no longer fits the delegate is rejected by the
    /// framework factory, instead of silently producing a lambda of another delegate type.
    /// </remarks>
    /// <param name="expression">The original lambda expression being rebuilt.</param>
    /// <param name="body">The (already prepared/transformed) body.</param>
    /// <param name="parameters">The (already prepared) parameters, in declaration order.</param>
    /// <returns>A lambda expression with the supplied body and parameters and the original metadata.</returns>
    internal virtual LambdaExpression RebuildLambdaExpression(LambdaExpression expression, Expression body, ParameterExpression[] parameters)
        => Expression.Lambda(expression.Type, body, expression.Name, expression.TailCall, parameters);

    /// <summary>
    /// Prepares a <see cref="MemberExpression"/> (ETC R1b): the receiver of an instance member is prepared and the access
    /// rebuilt on it with the same <see cref="MemberExpression.Member"/>; a static member has no child. The getter is never
    /// invoked.
    /// </summary>
    /// <param name="me">The member access to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>: one child for an instance member, none for a static member.</returns>
    private TransformContext PrepareMember(MemberExpression me)
    {
        if (me.Expression is null)
        {
            return new TransformContext(me, Array.Empty<Expression>());
        }

        Expression receiver = PrepareExpression(me.Expression);
        return new TransformContext(CopyMemberExpression(me, receiver), [receiver]);
    }

    /// <summary>
    /// Prepares a <see cref="TypeBinaryExpression"/> (<c>TypeIs</c>, <c>TypeEqual</c>, ETC R1b): the tested expression is
    /// prepared and the test rebuilt with the same node type and <see cref="TypeBinaryExpression.TypeOperand"/>.
    /// </summary>
    /// <param name="tbe">The type test to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>, with the tested expression as its single child.</returns>
    private TransformContext PrepareTypeBinary(TypeBinaryExpression tbe)
    {
        Expression[] children = [PrepareExpression(tbe.Expression)];
        return new TransformContext(CopyTypeBinaryExpression(tbe, children), children);
    }

    /// <summary>
    /// Prepares a <see cref="NewExpression"/> (ETC R1b): the constructor arguments are prepared in order and the creation
    /// rebuilt with the same constructor and <see cref="NewExpression.Members"/>. A creation without argument (including a
    /// constructor-less value-type default) has no child and is kept as is. The constructor is never run.
    /// </summary>
    /// <param name="ne">The creation to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>, with the arguments as children.</returns>
    private TransformContext PrepareNew(NewExpression ne)
    {
        Expression[] arguments = PrepareChildren(ne.Arguments);
        return new TransformContext(CopyNewExpression(ne, arguments), arguments);
    }

    /// <summary>
    /// Prepares a <see cref="NewArrayExpression"/> (ETC R1b): the elements (<c>NewArrayInit</c>) or bounds
    /// (<c>NewArrayBounds</c>) are prepared in evaluation order and the array creation rebuilt with the same element type,
    /// rank and node type.
    /// </summary>
    /// <param name="nae">The array creation to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>, with the elements or bounds as children.</returns>
    private TransformContext PrepareNewArray(NewArrayExpression nae)
    {
        Expression[] children = PrepareChildren(nae.Expressions);
        return new TransformContext(CopyNewArrayExpression(nae, children), children);
    }

    /// <summary>
    /// Prepares a <see cref="DefaultExpression"/> (ETC R1b): an explicit leaf with no child, returned unchanged (same
    /// instance, same <see cref="Expression.Type"/>). Unlike <see cref="PrepareDefault"/>, the context is not opaque.
    /// </summary>
    /// <param name="de">The default value to prepare.</param>
    /// <returns>The resulting leaf <see cref="TransformContext"/>.</returns>
    private TransformContext PrepareDefaultValue(DefaultExpression de)
        => new(de, Array.Empty<Expression>());

    /// <summary>Prepares each expression of <paramref name="children"/> through <see cref="PrepareExpression"/>, strictly in order.</summary>
    /// <param name="children">The children to prepare.</param>
    /// <returns>The prepared children, or <see cref="Array.Empty{T}"/> when there is none.</returns>
    private Expression[] PrepareChildren(ReadOnlyCollection<Expression> children)
    {
        int count = children.Count;
        if (count == 0) return Array.Empty<Expression>();

        var prepared = new Expression[count];
        for (int i = 0; i < count; i++)
        {
            prepared[i] = PrepareExpression(children[i]);
        }

        return prepared;
    }

    /// <summary>
    /// Prepares the variables declared by a binder (lambda parameters, block variables) or listed by a
    /// <see cref="RuntimeVariablesExpression"/>, strictly in order, through <see cref="PrepareExpression"/>. Every result must
    /// still be a <see cref="ParameterExpression"/>: a variable position never becomes an arbitrary expression.
    /// </summary>
    /// <param name="variables">The variables to prepare.</param>
    /// <returns>The prepared variables (a <see cref="ParameterExpression"/>[] at run time), or an empty array.</returns>
    /// <exception cref="InvalidCastException">
    /// <see cref="PrepareExpression"/> returned something else than a <see cref="ParameterExpression"/> for a variable; thrown
    /// before anything in the variables' scope is prepared, exactly as for lambda parameters before ETC R2.
    /// </exception>
    private ParameterExpression[] PrepareVariables(ReadOnlyCollection<ParameterExpression> variables)
    {
        int count = variables.Count;
        if (count == 0) return Array.Empty<ParameterExpression>();

        var prepared = new ParameterExpression[count];
        for (int i = 0; i < count; i++)
        {
            prepared[i] = (ParameterExpression)PrepareExpression(variables[i]);
        }

        return prepared;
    }

    /// <summary>
    /// Prepares a <see cref="BlockExpression"/> (ETC R2): the variables are prepared first (see <see cref="PrepareVariables"/>),
    /// then the statements in order through <see cref="PrepareExpression"/>, between <see cref="OnEnterBlockScope"/> and
    /// <see cref="OnExitBlockScope"/>. The block is rebuilt with its variables (same instances unless
    /// <see cref="PrepareExpression"/> replaced one) and its explicit <see cref="Expression.Type"/>.
    /// </summary>
    /// <param name="block">The block to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>, with the statements as children (variables are declarations, not children).</returns>
    /// <remarks>
    /// The statements go through <see cref="PrepareExpression"/>, not <see cref="TransformCore"/>: the direct lambda-body
    /// descent of <see cref="PrepareLambda"/> (H-4) is deliberately not extended to block bodies, so a transformer whose
    /// <see cref="PrepareExpression"/> is the identity leaves the statements as they are.
    /// </remarks>
    private TransformContext PrepareBlock(BlockExpression block)
    {
        ParameterExpression[] variables = PrepareVariables(block.Variables);
        Expression[] statements;
        OnEnterBlockScope(block, variables);
        ExpressionTraceSession? trace = ExpressionResourceBudget.ActiveDetailedTrace;
        trace?.Scope(ExpressionTransformEventKind.ScopeEnter, ExpressionTraceScopeKind.Block, block);
        try
        {
            statements = PrepareChildren(block.Expressions);
        }
        finally
        {
            OnExitBlockScope(block, variables);
            trace?.Scope(ExpressionTransformEventKind.ScopeExit, ExpressionTraceScopeKind.Block, block);
        }

        return new TransformContext(RebuildBlockExpression(block, variables, statements), statements);
    }

    /// <summary>
    /// Prepares a <see cref="TryExpression"/> (ETC R2) in structural order: the protected body, then each handler (its
    /// variable, then its filter and body between <see cref="OnEnterCatchScope"/> and <see cref="OnExitCatchScope"/>), then
    /// the finally, then the fault. Nothing is executed; a finally is never turned into a fault or the reverse.
    /// </summary>
    /// <param name="node">The try expression to prepare.</param>
    /// <returns>
    /// The resulting <see cref="TransformContext"/>. Its children follow the layout of <see cref="TryChildCount"/>: the body,
    /// then for each handler its filter (only when it has one) and its body, then the finally (when present), then the fault
    /// (when present). Catch variables and test types are metadata of the handlers, not children.
    /// </returns>
    private TransformContext PrepareTry(TryExpression node)
    {
        var children = new Expression[TryChildCount(node)];
        int next = 0;
        Expression body = children[next++] = PrepareExpression(node.Body);

        ReadOnlyCollection<CatchBlock> originalHandlers = node.Handlers;
        CatchBlock[] handlers = originalHandlers.Count == 0 ? Array.Empty<CatchBlock>() : new CatchBlock[originalHandlers.Count];
        for (int i = 0; i < handlers.Length; i++)
        {
            handlers[i] = PrepareCatchBlock(originalHandlers[i], children, ref next);
        }

        Expression? @finally = node.Finally is null ? null : children[next++] = PrepareExpression(node.Finally);
        Expression? fault = node.Fault is null ? null : children[next++] = PrepareExpression(node.Fault);

        return new TransformContext(RebuildTryExpression(node, body, handlers, @finally, fault), children);
    }

    /// <summary>
    /// Prepares one <see cref="CatchBlock"/> of <see cref="PrepareTry"/>: its variable (if any) must stay a
    /// <see cref="ParameterExpression"/>, then its filter and body are prepared inside the catch scope. Structural work is
    /// counted for the handler itself (ETC R2), since <see cref="CatchBlock"/> is not an expression node.
    /// </summary>
    /// <param name="handler">The handler.</param>
    /// <param name="children">The positional child list of the enclosing try expression, filled in place.</param>
    /// <param name="next">The next free position of <paramref name="children"/>, advanced in place.</param>
    /// <returns>The handler, rebuilt only when its variable, filter or body changed.</returns>
    /// <exception cref="InvalidCastException"><see cref="PrepareExpression"/> returned something else than a <see cref="ParameterExpression"/> for the variable.</exception>
    private CatchBlock PrepareCatchBlock(CatchBlock handler, Expression[] children, ref int next)
    {
        ExpressionResourceBudget.ConsumeStructuralVisit();
        ParameterExpression? variable = handler.Variable is null ? null : (ParameterExpression)PrepareExpression(handler.Variable);
        Expression? filter;
        Expression body;
        OnEnterCatchScope(handler, variable);
        ExpressionTraceSession? trace = ExpressionResourceBudget.ActiveDetailedTrace;
        trace?.Scope(ExpressionTransformEventKind.ScopeEnter, ExpressionTraceScopeKind.Catch, handler.Body);
        try
        {
            filter = handler.Filter is null ? null : children[next++] = PrepareExpression(handler.Filter);
            body = children[next++] = PrepareExpression(handler.Body);
        }
        finally
        {
            OnExitCatchScope(handler, variable);
            trace?.Scope(ExpressionTransformEventKind.ScopeExit, ExpressionTraceScopeKind.Catch, handler.Body);
        }

        return handler.Update(variable, filter, body);
    }

    /// <summary>
    /// Prepares a <see cref="SwitchExpression"/> (ETC R2) in structural order: the switch value, then for each case its test
    /// values in order and its body, then the default body. Cases and test values are neither sorted nor deduplicated,
    /// and the comparison method is kept and never run.
    /// </summary>
    /// <param name="node">The switch to prepare.</param>
    /// <returns>
    /// The resulting <see cref="TransformContext"/>. Its children follow the layout of <see cref="SwitchChildCount"/>: the
    /// switch value, then for each case its test values and its body, then the default body (when present).
    /// </returns>
    private TransformContext PrepareSwitch(SwitchExpression node)
    {
        var children = new Expression[SwitchChildCount(node)];
        int next = 0;
        Expression switchValue = children[next++] = PrepareExpression(node.SwitchValue);

        ReadOnlyCollection<SwitchCase> originalCases = node.Cases;
        SwitchCase[] cases = originalCases.Count == 0 ? Array.Empty<SwitchCase>() : new SwitchCase[originalCases.Count];
        for (int i = 0; i < cases.Length; i++)
        {
            // SwitchCase is not an expression node: its traversal is counted explicitly (ETC R2).
            ExpressionResourceBudget.ConsumeStructuralVisit();
            SwitchCase original = originalCases[i];
            Expression[] testValues = PrepareChildren(original.TestValues);
            testValues.CopyTo(children, next);
            next += testValues.Length;
            Expression body = children[next++] = PrepareExpression(original.Body);
            cases[i] = original.Update(testValues, body);
        }

        Expression? defaultBody = node.DefaultBody is null ? null : children[next++] = PrepareExpression(node.DefaultBody);

        return new TransformContext(RebuildSwitchExpression(node, switchValue, cases, defaultBody), children);
    }

    /// <summary>
    /// Prepares a <see cref="LoopExpression"/> (ETC R2): the body is prepared and the loop rebuilt with the very same
    /// <see cref="LoopExpression.BreakLabel"/> and <see cref="LoopExpression.ContinueLabel"/> instances.
    /// </summary>
    /// <param name="node">The loop to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>, with the body as its single child.</returns>
    private TransformContext PrepareLoop(LoopExpression node)
    {
        Expression[] children = [PrepareExpression(node.Body)];
        return new TransformContext(CopyLoopExpression(node, children), children);
    }

    /// <summary>
    /// Prepares a <see cref="GotoExpression"/> (ETC R2): its value, if any, is prepared and the jump rebuilt with the same
    /// kind, the same <see cref="GotoExpression.Target"/> instance and the same type.
    /// </summary>
    /// <param name="node">The jump to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>: the value as single child, or no child.</returns>
    private TransformContext PrepareGoto(GotoExpression node)
    {
        if (node.Value is null) return new TransformContext(node, Array.Empty<Expression>());

        Expression[] children = [PrepareExpression(node.Value)];
        return new TransformContext(CopyGotoExpression(node, children), children);
    }

    /// <summary>
    /// Prepares a <see cref="LabelExpression"/> (ETC R2): its default value, if any, is prepared and the label rebuilt with
    /// the same <see cref="LabelExpression.Target"/> instance.
    /// </summary>
    /// <param name="node">The label to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>: the default value as single child, or no child.</returns>
    private TransformContext PrepareLabel(LabelExpression node)
    {
        if (node.DefaultValue is null) return new TransformContext(node, Array.Empty<Expression>());

        Expression[] children = [PrepareExpression(node.DefaultValue)];
        return new TransformContext(CopyLabelExpression(node, children), children);
    }

    /// <summary>
    /// Prepares a <see cref="RuntimeVariablesExpression"/> (ETC R2): its variables are references, not declarations; each
    /// goes through <see cref="PrepareVariables"/> and must stay a <see cref="ParameterExpression"/>, in the same order. No
    /// scope is opened.
    /// </summary>
    /// <param name="node">The runtime-variables node to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>, with the variables as children.</returns>
    /// <exception cref="InvalidCastException"><see cref="PrepareExpression"/> returned something else than a <see cref="ParameterExpression"/> for a variable.</exception>
    private TransformContext PrepareRuntimeVariables(RuntimeVariablesExpression node)
    {
        ParameterExpression[] variables = PrepareVariables(node.Variables);
        return new TransformContext(CopyRuntimeVariablesExpression(node, variables), variables);
    }

    /// <summary>
    /// Prepares a <see cref="DebugInfoExpression"/> (ETC R2): an explicit leaf, returned unchanged with its document and
    /// source positions; the source document is never read.
    /// </summary>
    /// <param name="node">The debug information node.</param>
    /// <returns>The resulting leaf <see cref="TransformContext"/> (not opaque).</returns>
    private TransformContext PrepareDebugInfo(DebugInfoExpression node)
        => new(node, Array.Empty<Expression>());

    /// <summary>
    /// Prepares a <see cref="MemberInitExpression"/> (ETC R3) in structural order: the <see cref="MemberInitExpression.NewExpression"/>,
    /// then each binding in declaration order (see <see cref="PrepareBinding"/>). No constructor, setter, getter or <c>Add</c>
    /// method is run; bindings are neither reordered, merged nor dropped.
    /// </summary>
    /// <param name="node">The member initialization to prepare.</param>
    /// <returns>
    /// The resulting <see cref="TransformContext"/>. Its children follow the layout of <see cref="MemberInitChildCount"/>: the
    /// creation first, then for each binding in order its flattened expressions — the assigned value of a
    /// <see cref="MemberAssignment"/>, the flattened expressions of the nested bindings of a <see cref="MemberMemberBinding"/>,
    /// the arguments of each <see cref="ElementInit"/> of a <see cref="MemberListBinding"/>. Members, binding kinds and
    /// <c>Add</c> methods are metadata, never children.
    /// </returns>
    /// <exception cref="InvalidCastException"><see cref="PrepareExpression"/> returned something else than a <see cref="NewExpression"/> for the creation.</exception>
    private TransformContext PrepareMemberInit(MemberInitExpression node)
    {
        var children = new Expression[MemberInitChildCount(node)];
        int next = 0;

        // The creation position of a member initialization only accepts a NewExpression, like a variable position only
        // accepts a parameter (PrepareVariables): a PrepareExpression override cannot turn it into another node.
        var newExpression = (NewExpression)PrepareExpression(node.NewExpression);
        children[next++] = newExpression;
        MemberBinding[] bindings = PrepareBindings(node.Bindings, children, ref next);

        return new TransformContext(RebuildMemberInitExpression(node, newExpression, bindings), children);
    }

    /// <summary>
    /// Prepares a <see cref="ListInitExpression"/> (ETC R3) in structural order: the <see cref="ListInitExpression.NewExpression"/>,
    /// then each <see cref="ElementInit"/> in order, each one's arguments in order. Every initializer keeps its exact
    /// <see cref="ElementInit.AddMethod"/>; no <c>Add</c> method is rediscovered from the argument types, and none is run.
    /// </summary>
    /// <param name="node">The list initialization to prepare.</param>
    /// <returns>
    /// The resulting <see cref="TransformContext"/>. Its children follow the layout of <see cref="ListInitChildCount"/>: the
    /// creation first, then the arguments of each initializer, in order.
    /// </returns>
    /// <exception cref="InvalidCastException"><see cref="PrepareExpression"/> returned something else than a <see cref="NewExpression"/> for the creation.</exception>
    private TransformContext PrepareListInit(ListInitExpression node)
    {
        var children = new Expression[ListInitChildCount(node)];
        int next = 0;
        var newExpression = (NewExpression)PrepareExpression(node.NewExpression);
        children[next++] = newExpression;
        ElementInit[] initializers = PrepareElementInits(node.Initializers, children, ref next);

        return new TransformContext(RebuildListInitExpression(node, newExpression, initializers), children);
    }

    /// <summary>
    /// Prepares an <see cref="IndexExpression"/> (ETC R3): the receiver (when present), then the index arguments in order.
    /// The access is rebuilt with the same <see cref="IndexExpression.Indexer"/> (or as an array access when it has none), so
    /// its type, its arity and its writability as an assignment target are kept. No accessor is called.
    /// </summary>
    /// <param name="node">The index access to prepare.</param>
    /// <returns>The resulting <see cref="TransformContext"/>: the receiver (when present) followed by the arguments.</returns>
    private TransformContext PrepareIndex(IndexExpression node)
    {
        Expression? receiver = node.Object is null ? null : PrepareExpression(node.Object);
        Expression[] arguments = PrepareChildren(node.Arguments);
        Expression[] children = receiver is null ? arguments : [receiver, .. arguments];

        return new TransformContext(RebuildIndexExpression(node, receiver, arguments), children);
    }

    /// <summary>Prepares the bindings of a member initialization or of a <see cref="MemberMemberBinding"/>, in declaration order (ETC R3).</summary>
    /// <param name="bindings">The bindings.</param>
    /// <param name="children">The positional child list of the enclosing initialization, filled in place.</param>
    /// <param name="next">The next free position of <paramref name="children"/>, advanced in place.</param>
    /// <returns>The prepared bindings, each one the original instance when nothing in it changed.</returns>
    private MemberBinding[] PrepareBindings(ReadOnlyCollection<MemberBinding> bindings, Expression[] children, ref int next)
    {
        int count = bindings.Count;
        if (count == 0) return Array.Empty<MemberBinding>();

        var prepared = new MemberBinding[count];
        for (int i = 0; i < count; i++)
        {
            prepared[i] = PrepareBinding(bindings[i], children, ref next);
        }

        return prepared;
    }

    /// <summary>
    /// Prepares one <see cref="MemberBinding"/> (ETC R3). A binding is not an expression node, so its traversal is counted
    /// as one structural visit explicitly (stack check included): a deep nesting of <see cref="MemberMemberBinding"/>s is
    /// bounded like any other recursion of the engine.
    /// </summary>
    /// <param name="binding">The binding.</param>
    /// <param name="children">The positional child list of the enclosing initialization, filled in place.</param>
    /// <param name="next">The next free position of <paramref name="children"/>, advanced in place.</param>
    /// <returns>The binding, rebuilt with its member (and binding kind) only when one of its expressions changed.</returns>
    /// <exception cref="NotSupportedException"><paramref name="binding"/> is not one of the three framework binding classes.</exception>
    private MemberBinding PrepareBinding(MemberBinding binding, Expression[] children, ref int next)
    {
        ExpressionResourceBudget.ConsumeStructuralVisit();
        switch (binding)
        {
            case MemberAssignment assignment:
                return RebuildMemberAssignment(assignment, children[next++] = PrepareExpression(assignment.Expression));

            case MemberMemberBinding memberBinding:
                return RebuildMemberMemberBinding(memberBinding, PrepareBindings(memberBinding.Bindings, children, ref next));

            case MemberListBinding listBinding:
                return RebuildMemberListBinding(listBinding, PrepareElementInits(listBinding.Initializers, children, ref next));

            default:
                throw UnsupportedBinding(binding);
        }
    }

    /// <summary>Prepares the initializers of a list initialization or of a <see cref="MemberListBinding"/>, in order (ETC R3).</summary>
    /// <param name="initializers">The initializers.</param>
    /// <param name="children">The positional child list of the enclosing initialization, filled in place.</param>
    /// <param name="next">The next free position of <paramref name="children"/>, advanced in place.</param>
    /// <returns>The prepared initializers, each one with its original <see cref="ElementInit.AddMethod"/>.</returns>
    private ElementInit[] PrepareElementInits(ReadOnlyCollection<ElementInit> initializers, Expression[] children, ref int next)
    {
        int count = initializers.Count;
        if (count == 0) return Array.Empty<ElementInit>();

        var prepared = new ElementInit[count];
        for (int i = 0; i < count; i++)
        {
            // ElementInit is not an expression node: its traversal is counted explicitly (ETC R3).
            ExpressionResourceBudget.ConsumeStructuralVisit();
            ElementInit initializer = initializers[i];
            Expression[] arguments = PrepareChildren(initializer.Arguments);
            arguments.CopyTo(children, next);
            next += arguments.Length;
            prepared[i] = RebuildElementInit(initializer, arguments);
        }

        return prepared;
    }

    /// <summary>
    /// Prepares a <see cref="DynamicExpression"/> (ETC R4): its arguments are prepared in order and the node is rebuilt
    /// through <see cref="DynamicExpression.Update"/>, which keeps the very same <see cref="DynamicExpression.Binder"/> instance
    /// and the exact <see cref="DynamicExpression.DelegateType"/> (hence the result type), and returns the node itself when no
    /// argument changed. The binder is metadata, never a child: it is never invoked, no call site is created and no dynamic
    /// binding is performed.
    /// </summary>
    /// <param name="node">The dynamic operation to prepare.</param>
    /// <returns>
    /// The resulting <see cref="TransformContext"/>. Its children are the arguments, in order (the call site, first parameter of
    /// the delegate type, is not an expression and has no position).
    /// </returns>
    private TransformContext PrepareDynamic(DynamicExpression node)
    {
        Expression[] arguments = PrepareChildren(node.Arguments);
        return new TransformContext(RebuildDynamicExpression(node, arguments), arguments);
    }

    /// <summary>
    /// Prepares any expression node not handled by a more specific <c>Prepare*</c> method (since ETC R4, only a node of a class
    /// outside the framework expression object model: an extension node, see <see cref="ExpressionOpacity"/>): no
    /// sub-expression preparation is attempted, none of its members is read, and the node is passed through unchanged.
    /// </summary>
    /// <param name="e">The expression to prepare.</param>
    /// <returns>An opaque <see cref="TransformContext"/> (see <see cref="TransformContext.IsOpaque"/>).</returns>
    private TransformContext PrepareDefault(Expression e)
        => TransformContext.Opaque(e);

    /// <summary>
    /// Iterates the candidate rules for <c>context.Expression.NodeType</c> — from
    /// <see cref="_transformPlan"/>, in original declaration order (see <see cref="TransformPlan"/>) —
    /// looking for one whose <see cref="ExpressionSignatureAttribute"/> matches and whose first
    /// parameter accepts the node; delegates the invocation itself to
    /// <see cref="TryInvokeTransformMethod"/>. The plan only narrows the search to plausible candidates:
    /// <c>Signature.Match</c> is still evaluated for every one of them below, so specialized attributes
    /// (e.g. constraining a call to a specific method name) keep filtering exactly as before. Mirrors
    /// the original foreach loop's semantics, including which conditions continue to the next rule vs.
    /// return.
    /// </summary>
    /// <param name="context">The prepared node.</param>
    /// <param name="trace">The tracing state of the operation, or <see langword="null"/> when it is not traced.</param>
    /// <param name="result">The result of the rule that applied.</param>
    /// <returns><see langword="true"/> when a rule produced the result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryTransform(TransformContext context, ExpressionTraceSession? trace, out Expression? result)
        => TryTransform(context, _transformPlan.GetCandidates(context.Expression.NodeType), trace, out result);

    /// <summary>
    /// The dispatch of <see cref="TryTransform(TransformContext, ExpressionTraceSession?, out Expression?)"/> over a given
    /// selection of candidates: the traversal passes the plan's bucket of the node type, a <see cref="FlattenRuleDispatcher"/>
    /// the bucket its group covers (see <see cref="FlattenGroup.CandidatesOf"/>). Both are arrays of the plan, in declaration
    /// order, so the two paths share every condition: signature matching, return and first-parameter checks,
    /// <see cref="CheckParameter"/>, the invocation shapes and their <see langword="null"/> results, the fast invokers, the
    /// exception contract, the admission and the trace events.
    /// </summary>
    /// <param name="context">The prepared node.</param>
    /// <param name="candidates">The candidate rules, in declaration order.</param>
    /// <param name="trace">The tracing state of the operation, or <see langword="null"/> when it is not traced.</param>
    /// <param name="result">The result of the rule that applied.</param>
    /// <returns><see langword="true"/> when a rule produced the result.</returns>
    private bool TryTransform(TransformContext context, TransformRule[] candidates, ExpressionTraceSession? trace, out Expression? result)
    {
        Expression e = context.Expression;
        object[]? materializedInvocationArguments = null;

        // 0 not asked yet, 1 every rule may run (the gate allowed it), 2 only the audited rules may run (outside the gate).
        int admission = 0;

        foreach (TransformRule rule in candidates)
        {
            // Outside the gate, a rule that is not audited cannot run: skip it before matching its signature, traced or not (a
            // custom Match is user code, and tracing must not change which user code runs); a detailed trace reports its
            // rejection without matching it.
            if (admission == 2 && !IsAuditedRuleCached(rule))
            {
                if (trace is { Detailed: true }) trace.RuleRejected(rule.Info, e, ExpressionRuleRejection.EffectGate);
                continue;
            }

            // If the attribute doesn't match the expression, skip (the buckets only hold signature rules)
            if (!rule.Signature!.Match(e))
                continue;

            // The method must return an Expression (or derived) type
            if (!rule.ReturnsExpression)
            {
                throw new InvalidProgramException("Transform method must return an Expression type.");
            }

            // The first parameter must match the main expression
            object? firstArgument = materializedInvocationArguments is null
                ? context.Expression
                : materializedInvocationArguments[0];
            if (!rule.Parameters[0].ParameterType.IsInstanceOfType(firstArgument))
                continue;

            if (trace is { Detailed: true }) trace.RuleCandidate(rule.Info, e);

            // Asked once, only when a rule could actually run (ETC R1b): a refusal skips every rule of the node, unless the
            // transformer admits its audited rules outside the gate (S5 P18 Architecture C), which then run alone.
            if (admission == 0)
            {
                if (AllowsRules(e))
                {
                    admission = 1;
                }
                else if (AllowsAuditedRulesOutsideGate(e))
                {
                    admission = 2;
                }
                else
                {
                    if (trace is { Detailed: true }) trace.RuleRejected(rule.Info, e, ExpressionRuleRejection.EffectGate);
                    break;
                }
            }

            if (admission == 2 && !IsAuditedRuleCached(rule))
            {
                if (trace is { Detailed: true }) trace.RuleRejected(rule.Info, e, ExpressionRuleRejection.EffectGate);
                continue;
            }

            // The trace marks the rule as running, so that a nested treatment or a failure is attributed to it.
            trace?.BeginRule(rule.Info);
            object? invokeResult;
            ExpressionRuleRejection rejection;
            bool invoked = admission == 2
                ? TryInvokeOutsideGate(rule, context, ref materializedInvocationArguments, out invokeResult, out rejection)
                : TryInvokeTransformMethod(rule, context, ref materializedInvocationArguments, out invokeResult, out rejection);
            if (!invoked)
            {
                trace?.RuleDeclined(rule.Info, e, rejection);
                continue;
            }

            result = (Expression?)invokeResult;
            trace?.RuleApplied(rule.Info, e, result);
            return true;
        }

        result = null;
        return false;
    }

    /// <summary>Whether <paramref name="rule"/> is audited for admission outside the effect gate, asked once per rule of the plan.</summary>
    /// <param name="rule">A rule of this transformer's plan.</param>
    /// <returns>The cached answer of <see cref="IsAuditedRule"/>.</returns>
    private bool IsAuditedRuleCached(TransformRule rule)
    {
        int admission = rule.OutsideGateAdmission;
        if (admission == 0)
        {
            admission = IsAuditedRule(rule.Method) ? 1 : 2;
            rule.OutsideGateAdmission = admission;
        }

        return admission == 1;
    }

    /// <summary>
    /// Invokes an audited rule on a node the effect gate refused, with <see cref="RuleRunsOutsideGate"/> set for the duration
    /// of the call and restored afterwards, even on failure.
    /// </summary>
    /// <param name="rule">The audited rule.</param>
    /// <param name="context">The prepared node.</param>
    /// <param name="materializedInvocationArguments">The reflection argument array, once materialized.</param>
    /// <param name="result">The rule's result.</param>
    /// <param name="rejection">Why the rule produced no result.</param>
    /// <returns><see langword="true"/> when the rule produced a result.</returns>
    private bool TryInvokeOutsideGate(
        TransformRule rule,
        TransformContext context,
        ref object[]? materializedInvocationArguments,
        out object? result,
        out ExpressionRuleRejection rejection)
    {
        bool previous = _ruleRunsOutsideGate;
        _ruleRunsOutsideGate = true;
        try
        {
            return TryInvokeTransformMethod(rule, context, ref materializedInvocationArguments, out result, out rejection);
        }
        finally
        {
            _ruleRunsOutsideGate = previous;
        }
    }

    /// <summary>
    /// Reproduces the three original invocation branches (<c>Expression[]</c>-shaped overload,
    /// multi-parameter overload with per-parameter compatibility checks, single-parameter overload) and
    /// the "zero extra parameters" no-op case, now dispatching on the precomputed
    /// <see cref="TransformRule.Kind"/> instead of re-inspecting <see cref="ParameterInfo"/>. Returns
    /// <see langword="false"/> exactly where the original code executed <c>continue</c> against the
    /// outer foreach (incompatible parameter, invalid parameter, null result from the multi-parameter
    /// branch, or no usable parameter list). Does NOT wrap
    /// <see cref="MethodBase.Invoke(object, object[])"/> in a try/catch: any
    /// <see cref="System.Reflection.TargetInvocationException"/> thrown by the invoked rule propagates
    /// unchanged.
    /// </summary>
    /// <param name="rule">The candidate rule.</param>
    /// <param name="context">The prepared node.</param>
    /// <param name="materializedInvocationArguments">The reflection argument array, once materialized.</param>
    /// <param name="result">The rule's result.</param>
    /// <param name="rejection">Why the rule produced no result, when it returns <see langword="false"/> (for tracing).</param>
    /// <returns><see langword="true"/> when the rule produced a result.</returns>
    private bool TryInvokeTransformMethod(
        TransformRule rule,
        TransformContext context,
        ref object[]? materializedInvocationArguments,
        out object? result,
        out ExpressionRuleRejection rejection)
    {
        TransformParameter[] ruleParameters = rule.Parameters;
        rejection = ExpressionRuleRejection.ParameterMismatch;

        switch (rule.Kind)
        {
            case InvocationKind.ExpressionArray:
                // The second parameter is the array of sub-expressions. Materializes it on demand: for a
                // lazy BinaryExpression context this is the first point an Expression[2] is actually
                // required (an ExpressionArray rule always terminates dispatch once invoked — see
                // TransformRule.Kind's remarks — so there is no later fallback that could reuse a
                // pre-materialized array anyway).
                result = InvokeExpressionArrayRule(rule, context.Expression, context.MaterializeExpressionParameters());
                return true;

            case InvocationKind.Positional:
                // Validate each expression parameter against the method parameter types
                for (int i = 1; i < ruleParameters.Length; i++)
                {
                    object? argument = GetInvocationArgument(context, materializedInvocationArguments, i);
                    if (argument is Expression paramExpr)
                    {
                        if (!CheckParameter(paramExpr, ruleParameters[i]))
                        {
                            result = null;
                            return false;
                        }
                    }
                    else
                    {
                        // If it's not an Expression, check if we can assign directly
                        if (!ruleParameters[i].ParameterType.IsAssignableFrom(argument!.GetType()))
                        {
                            result = null;
                            return false;
                        }
                    }
                }

                result = InvokePositionalRule(rule, context, ref materializedInvocationArguments);
                rejection = ExpressionRuleRejection.Declined;
                return result is not null;

            case InvocationKind.Single:
                result = InvokeSingleRule(
                    rule,
                    materializedInvocationArguments is null ? context.Expression : materializedInvocationArguments[0]);
                return true;

            default:
                // No valid parameters => skip
                result = null;
                return false;
        }
    }

    /// <summary>
    /// Gets a positional argument from a previously materialized reflection array when present, or
    /// directly from the logical context otherwise. Reusing the array preserves any reflection-driven
    /// slot mutations for later candidate rules.
    /// </summary>
    /// <param name="context">The logical arguments for the current node.</param>
    /// <param name="materializedInvocationArguments">The cached reflection array, if one has been created.</param>
    /// <param name="index">The zero-based invocation argument index.</param>
    /// <returns>The argument at <paramref name="index"/>.</returns>
    private static object? GetInvocationArgument(
        TransformContext context,
        object[]? materializedInvocationArguments,
        int index)
        => materializedInvocationArguments is null
            ? context.GetInvocationArgument(index)
            : materializedInvocationArguments[index];

    /// <summary>
    /// Invokes a <see cref="InvocationKind.Single"/>-shaped rule: <paramref name="node"/> is the sole
    /// argument. Uses <see cref="TransformRule.FastInvoker"/> when available (no invocation array is
    /// allocated, unlike the <c>[node]</c> array literal the fallback below still builds); otherwise falls back to
    /// <see cref="MethodBase.Invoke(object, object[])"/> exactly as before this optimization.
    /// </summary>
    /// <param name="rule">The rule to invoke.</param>
    /// <param name="node">The node being transformed, i.e. the rule's sole argument.</param>
    /// <returns>The rule's return value.</returns>
    private object? InvokeSingleRule(TransformRule rule, object node)
    {
        if (rule.FastInvoker is MethodInvoker invoker)
        {
            try
            {
                return invoker.Invoke(this, node);
            }
            catch (Exception ex) when (!IsResourceFailure(ex))
            {
                // Reproduces MethodBase.Invoke's contract: any exception surfacing from the rule body
                // (guaranteed here, since DetermineFastInvokerEligibility already validated the argument shape) is
                // wrapped in a NEW TargetInvocationException, even when it is itself already one (see the
                // Transform_RuleThrowsTargetInvocationException_IsDoubleWrapped regression test) or an
                // OutOfMemoryException (see Transform_RuleThrowsOutOfMemoryException_WrappedInTargetInvocationException
                // — MethodBase.Invoke does not treat it specially either).
                throw new TargetInvocationException(ex);
            }
        }

        return InvokeRuleReflectively(rule, [node]);
    }

    /// <summary>
    /// Invokes an <see cref="InvocationKind.ExpressionArray"/>-shaped rule: <paramref name="expression"/>
    /// and <paramref name="expressionParameters"/> are its two arguments. Uses
    /// <see cref="TransformRule.FastInvoker"/> when available (no invocation array is allocated, unlike
    /// the <c>[expression, expressionParameters]</c> array literal the fallback below still builds); otherwise falls back to
    /// <see cref="MethodBase.Invoke(object, object[])"/> exactly as before this optimization.
    /// </summary>
    /// <param name="rule">The rule to invoke.</param>
    /// <param name="expression">The (possibly rebuilt) node being transformed.</param>
    /// <param name="expressionParameters">Its prepared sub-expressions.</param>
    /// <returns>The rule's return value.</returns>
    private object? InvokeExpressionArrayRule(TransformRule rule, Expression expression, Expression[] expressionParameters)
    {
        if (rule.FastInvoker is MethodInvoker invoker)
        {
            try
            {
                return invoker.Invoke(this, expression, expressionParameters);
            }
            catch (Exception ex) when (!IsResourceFailure(ex))
            {
                // See InvokeSingleRule's remarks: wraps exactly like MethodBase.Invoke, including
                // double-wrapping a rule-thrown TargetInvocationException and wrapping a rule-thrown
                // OutOfMemoryException.
                throw new TargetInvocationException(ex);
            }
        }

        return InvokeRuleReflectively(rule, [expression, expressionParameters]);
    }

    /// <summary>
    /// Invokes an <see cref="InvocationKind.Positional"/>-shaped rule with the arguments in
    /// <paramref name="context"/>. Uses <see cref="TransformRule.FastInvoker"/> only when the logical argument count
    /// exactly matches <see cref="TransformRule.Parameters"/>' length — the same node type can supply a
    /// different number of arguments than a given rule declares (e.g. a <see cref="MethodCallExpression"/>
    /// with a varying argument count), and a mismatch must keep reaching
    /// <see cref="MethodBase.Invoke(object, object[])"/> to reproduce its historical
    /// <see cref="TargetParameterCountException"/> (too many) — the "too few" case never reaches this
    /// method at all: it fails earlier, in <see cref="TryInvokeTransformMethod"/>'s per-parameter
    /// validation loop, with an <see cref="IndexOutOfRangeException"/>. Otherwise falls back to
    /// <see cref="MethodBase.Invoke(object, object[])"/> exactly as before this optimization.
    /// </summary>
    /// <param name="rule">The rule to invoke.</param>
    /// <param name="context">The logical positional arguments for the current node.</param>
    /// <param name="materializedInvocationArguments">The cached reflection argument array, if already required.</param>
    /// <returns>The rule's return value.</returns>
    private object? InvokePositionalRule(
        TransformRule rule,
        TransformContext context,
        ref object[]? materializedInvocationArguments)
    {
        if (rule.FastInvoker is MethodInvoker invoker && context.InvocationArgumentCount == rule.Parameters.Length)
        {
            try
            {
                switch (context.InvocationArgumentCount)
                {
                    case 2:
                        return invoker.Invoke(
                            this,
                            GetInvocationArgument(context, materializedInvocationArguments, 0),
                            GetInvocationArgument(context, materializedInvocationArguments, 1));
                    case 3:
                        return invoker.Invoke(
                            this,
                            GetInvocationArgument(context, materializedInvocationArguments, 0),
                            GetInvocationArgument(context, materializedInvocationArguments, 1),
                            GetInvocationArgument(context, materializedInvocationArguments, 2));
                    case 4:
                        return invoker.Invoke(
                            this,
                            GetInvocationArgument(context, materializedInvocationArguments, 0),
                            GetInvocationArgument(context, materializedInvocationArguments, 1),
                            GetInvocationArgument(context, materializedInvocationArguments, 2),
                            GetInvocationArgument(context, materializedInvocationArguments, 3));
                }
            }
            catch (Exception ex) when (!IsResourceFailure(ex))
            {
                // See InvokeSingleRule's remarks: wraps exactly like MethodBase.Invoke, including
                // double-wrapping a rule-thrown TargetInvocationException and wrapping a rule-thrown
                // OutOfMemoryException.
                throw new TargetInvocationException(ex);
            }
        }

        materializedInvocationArguments ??= context.MaterializeInvocationArguments();
        return InvokeRuleReflectively(rule, materializedInvocationArguments);
    }

    /// <summary>
    /// Whether <paramref name="exception"/> is a resource failure of the engine (ETC R1a-Security) that rule invocation
    /// must let through untouched: a budget refusal, or the stack guard's <see cref="InsufficientExecutionStackException"/>.
    /// </summary>
    /// <param name="exception">The exception leaving a rule.</param>
    /// <returns><see langword="true"/> for a resource failure.</returns>
    /// <remarks>
    /// Rule invocation historically wraps every exception of a rule in a new <see cref="TargetInvocationException"/>,
    /// from inside a <c>catch</c> block. Doing so for a stack-guard failure is unsafe: a catch handler runs on top of the
    /// still-deep stack, so wrapping again at every level of a recursion that goes through rules (inlining, symbolic
    /// derivation, any rule calling <see cref="TransformCore(Expression)"/>) consumes stack per level until the process
    /// overflows. A resource failure therefore propagates through rule invocation without being caught, and reaches the
    /// operation boundary unwrapped. Every other exception keeps the historical wrapping.
    /// </remarks>
    private static bool IsResourceFailure(Exception exception)
        => exception is ExpressionResourceLimitException or InsufficientExecutionStackException;

    /// <summary>
    /// Invokes <paramref name="rule"/> through reflection with <see cref="MethodBase.Invoke(object, object[])"/>'s
    /// exception contract (an exception of the rule body is wrapped once in a new
    /// <see cref="TargetInvocationException"/>; an argument the reflection layer rejects throws before the rule runs),
    /// except that a resource failure is never caught (see <see cref="IsResourceFailure"/>).
    /// </summary>
    /// <param name="rule">The rule.</param>
    /// <param name="arguments">The reflection arguments.</param>
    /// <returns>The rule's return value.</returns>
    private object? InvokeRuleReflectively(TransformRule rule, object?[] arguments)
    {
        if (!ArgumentsBindWithoutConversion(rule.Parameters, arguments))
        {
            // The reflection layer rejects (or converts) these arguments before the rule runs: keep its exact,
            // historical behavior. No recursion can start from here.
            return rule.Method.Invoke(this, arguments);
        }

        try
        {
            return rule.Method.Invoke(this, BindingFlags.DoNotWrapExceptions, binder: null, arguments, culture: null);
        }
        catch (Exception ex) when (!IsResourceFailure(ex))
        {
            throw new TargetInvocationException(ex);
        }
    }

    /// <summary>
    /// Whether reflection binds <paramref name="arguments"/> to <paramref name="parameters"/> as they are: same count,
    /// and each argument an instance of its parameter type (or <see langword="null"/> for a reference or nullable type).
    /// Only then can every exception of <see cref="MethodBase.Invoke(object, BindingFlags, Binder, object[], System.Globalization.CultureInfo)"/>
    /// come from the rule body.
    /// </summary>
    /// <param name="parameters">The rule parameters.</param>
    /// <param name="arguments">The reflection arguments.</param>
    /// <returns><see langword="true"/> when no reflection-level argument error or conversion can occur.</returns>
    private static bool ArgumentsBindWithoutConversion(TransformParameter[] parameters, object?[] arguments)
    {
        if (parameters.Length != arguments.Length) return false;

        for (int i = 0; i < parameters.Length; i++)
        {
            Type type = parameters[i].ParameterType;
            if (type.IsByRef || type.IsPointer || type.IsByRefLike) return false;

            object? argument = arguments[i];
            bool binds = argument is null
                ? !type.IsValueType || Nullable.GetUnderlyingType(type) is not null
                : type.IsInstanceOfType(argument);
            if (!binds) return false;
        }

        return true;
    }

    /// <summary>
    /// Called if no custom transformation method (annotated with <see cref="ExpressionSignatureAttribute"/>)
    /// is found. Allows final post-processing. The default implementation throws an exception.
    /// </summary>
    /// <param name="e">The expression being finalized.</param>
    /// <param name="parameters">The sub-expressions or operands for <paramref name="e"/>.</param>
    /// <returns>A finalized expression.</returns>
    /// <exception cref="Exception">Thrown by default to indicate that transformation cannot be completed.</exception>
    protected virtual Expression FinalizeExpression(Expression e, Expression[] parameters)
    {
        throw new Exception("The expression transformation cannot be finalized.");
    }

    /// <summary>
    /// Replaces all occurrences of <paramref name="oldParameters"/> within <paramref name="e"/>
    /// with the corresponding items in <paramref name="newParameters"/>.
    /// </summary>
    /// <param name="e">The expression in which parameter references are replaced.</param>
    /// <param name="oldParameters">The parameters to remove.</param>
    /// <param name="newParameters">The new expressions that replace <paramref name="oldParameters"/>.</param>
    /// <returns>A copy of <paramref name="e"/> where specified parameters are replaced.</returns>
    /// <remarks>
    /// When no expression operation runs on the thread, this call starts one with <see cref="ResourceLimits"/> and
    /// validates <paramref name="e"/> first (ETC R1a-Security); the substitution walk counts structural visits.
    /// </remarks>
    /// <exception cref="ExpressionResourceLimitException">A resource limit was exceeded, or the stack ran out.</exception>
    protected Expression ReplaceArguments(Expression e, ParameterExpression[] oldParameters, Expression[] newParameters)
    {
        if (!ExpressionResourceBudget.IsActive || (!JoinsRunningOperation && !ReferenceEquals(ExpressionResourceBudget.Owner, this)))
        {
            return ExpressionResourceBudget.Run(
                ResourceLimits,
                this,
                e,
                null,
                (Transformer: this, Expression: e, Old: oldParameters, New: newParameters),
                static state => state.Transformer.ReplaceArgumentsCore(state.Expression, state.Old, state.New));
        }

        return ReplaceArgumentsCore(e, oldParameters, newParameters);
    }

    /// <summary>
    /// Collection-based core of <see cref="ReplaceArguments"/>. Accepts <see cref="IReadOnlyList{T}"/>
    /// rather than arrays so a caller that already holds a
    /// <see cref="System.Collections.ObjectModel.ReadOnlyCollection{T}"/> (e.g.
    /// <see cref="LambdaExpression.Parameters"/>, <see cref="InvocationExpression.Arguments"/>) can
    /// pass it directly instead of copying it into an array first. <paramref name="oldParameters"/>
    /// and <paramref name="newParameters"/> are deliberately not validated up front: a node type this
    /// switch does not recognize (see the default fallthrough) returns <paramref name="e"/> unchanged
    /// without ever consulting either list, and <see cref="ReplaceArguments"/>'s historical
    /// null/short-array exception behavior for the protected array-based overload depends on that lazy
    /// access timing.
    /// </summary>
    /// <param name="e">The expression in which parameter references are replaced.</param>
    /// <param name="oldParameters">
    /// The parameters to remove; may be <see langword="null"/> if only node types that never read it are
    /// encountered.
    /// </param>
    /// <param name="newParameters">
    /// The replacement expressions; may be <see langword="null"/> if only node types that never read it
    /// are encountered.
    /// </param>
    /// <returns>A copy of <paramref name="e"/> where specified parameters are replaced.</returns>
    internal Expression ReplaceArgumentsCore(Expression e, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters)
        => Substitute(e, oldParameters, newParameters, null);

    /// <summary>
    /// The recursive walk of <see cref="ReplaceArgumentsCore"/>: capture-avoiding substitution of the free occurrences of
    /// <paramref name="oldParameters"/> (ETC R2, roadmap §5.3).
    /// </summary>
    /// <param name="e">The expression in which parameter references are replaced.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">
    /// The binder state of the enclosing scopes (shadowed declarations and alpha-renamed declarations), or
    /// <see langword="null"/> while no binder has been entered; created by the first binder.
    /// </param>
    /// <returns>A copy of <paramref name="e"/> where the free occurrences of the specified parameters are replaced.</returns>
    /// <remarks>
    /// <para>
    /// Binders (a lambda, the conversion lambda of a binary node, a block, a catch handler) are entered: a declaration of a
    /// replaced parameter hides it in its scope, and a declaration that a replacement would capture (it occurs free in a
    /// replacement inserted in its scope) is alpha-renamed to a fresh parameter (same type, <see cref="ParameterExpression.IsByRef"/>
    /// and name) together with the references it binds, through the binder state, never through a recursive call of the
    /// public substitution. Control-flow nodes are rebuilt with the very same label targets. A runtime variable may only be
    /// replaced by another parameter (C-07). A quoted expression is never entered, whatever the simplifier's quote option
    /// (C-05). Since ETC R3, member and list initializations and index accesses are entered too: they declare nothing, and they are rebuilt with their
    /// constructor, members, binding kinds, exact <c>Add</c> methods and indexer (an index access that is an assignment target
    /// stays one; a replacement that cannot be assigned to is rejected by the framework factory of the enclosing assignment).
    /// Since ETC R4, the arguments of a dynamic operation are entered too (it declares nothing; the binder is metadata, kept
    /// and never invoked). Entering a dynamic operation only substitutes its arguments: it never makes an invocation containing
    /// one eligible for inlining (that is <see cref="InvocationInliningAnalysis"/>'s decision).
    /// </para>
    /// <para>
    /// Every node walked counts one structural visit, stack check included (ETC R1a-Security); so do the catch handlers and
    /// switch cases, which are not expression nodes. Counting does not read either list, so the historical lazy access to
    /// <paramref name="oldParameters"/>/<paramref name="newParameters"/> is unchanged for the families walked before R2.
    /// </para>
    /// </remarks>
    private static Expression Substitute(Expression e, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        ExpressionResourceBudget.ConsumeStructuralVisit();
        switch (e)
        {
            case ParameterExpression pe:
                {
                    // An enclosing binder that declares pe hides it (or renamed it): its occurrence is bound there.
                    if (scope is not null && scope.TryResolve(pe, out ParameterExpression? bound)) return bound;

                    // Array.IndexOf is used directly whenever oldParameters actually is (or is a null
                    // reference of static type) ParameterExpression[] -- i.e. whenever this call
                    // originates from the protected array-based overload -- so that overload keeps its
                    // exact original first-match/equality/null-exception behavior. A non-null,
                    // non-array IReadOnlyList<ParameterExpression> (the new collection-based callers,
                    // e.g. LambdaExpression.Parameters) falls back to an equivalent manual scan.
                    int i = oldParameters is ParameterExpression[] array
                        ? Array.IndexOf(array, pe)
                        : oldParameters is null
                            ? Array.IndexOf<ParameterExpression>(null!, pe)
                            : IndexOfParameter(oldParameters, pe);

                    if (i < 0) return e;

                    // Same reasoning as above, mirrored for newParameters: a real Expression[] is
                    // indexed natively so a too-short array still throws IndexOutOfRangeException (not
                    // an interface-dispatch-flavored exception), and a null reference throws on the
                    // element access exactly like the historical array-typed overload did.
                    return newParameters is Expression[] newArray ? newArray[i] : newParameters![i];
                }
            case UnaryExpression { Operand: null }:
                // A rethrow has nothing to substitute; rebuilding it would lose a typed rethrow's Type (ETC-13).
                return e;

            case UnaryExpression { NodeType: ExpressionType.Quote }:
                // A quoted expression is data (C-05): it is never entered, whatever SimplifyQuotedExpressions, so it is never silently rewritten.
                return e;

            case UnaryExpression ue:
                return CopyExpression(ue, Substitute(ue.Operand, oldParameters, newParameters, scope));

            case BinaryExpression be:
                {
                    var left = Substitute(be.Left, oldParameters, newParameters, scope);
                    var right = Substitute(be.Right, oldParameters, newParameters, scope);
                    if (be.Conversion is null) return CopyExpression(be, left, right);

                    // ETC R2: the conversion lambda binds its own parameter; its free occurrences are substituted too.
                    var conversion = (LambdaExpression)Substitute(be.Conversion, oldParameters, newParameters, scope);
                    return Expression.MakeBinary(be.NodeType, left, right, be.IsLiftedToNull, be.Method, conversion);
                }
            case InvocationExpression ie:
                {
                    Expression invokedExpression = Substitute(ie.Expression, oldParameters, newParameters, scope);

                    int argumentCount = ie.Arguments.Count;
                    Expression[] arguments = argumentCount == 0
                        ? Array.Empty<Expression>()
                        : new Expression[argumentCount];
                    for (int i = 0; i < argumentCount; i++)
                    {
                        arguments[i] = Substitute(ie.Arguments[i], oldParameters, newParameters, scope);
                    }

                    return RebuildInvocationExpression(ie, invokedExpression, arguments);
                }
            case MethodCallExpression mce:
                {
                    Expression? replacedObject = mce.Object is null
                        ? null
                        : Substitute(mce.Object, oldParameters, newParameters, scope);

                    int argumentCount = mce.Arguments.Count;
                    Expression[] arguments = argumentCount == 0
                        ? Array.Empty<Expression>()
                        : new Expression[argumentCount];
                    for (int i = 0; i < argumentCount; i++)
                    {
                        arguments[i] = Substitute(mce.Arguments[i], oldParameters, newParameters, scope);
                    }

                    return RebuildMethodCall(mce, replacedObject, arguments);
                }
            case ConditionalExpression ce:
                return Expression.Condition(
                    Substitute(ce.Test, oldParameters, newParameters, scope),
                    Substitute(ce.IfTrue, oldParameters, newParameters, scope),
                    Substitute(ce.IfFalse, oldParameters, newParameters, scope),
                    ce.Type);

            // ETC R1b: scalar families without binder. Each rebuild keeps the node's metadata (member, constructor and
            // members, element type and rank, type operand) and returns the node itself when no child changed.
            case MemberExpression { Expression: not null } me:
                return CopyMemberExpression(me, Substitute(me.Expression, oldParameters, newParameters, scope));

            case TypeBinaryExpression tbe:
                return CopyTypeBinaryExpression(tbe, [Substitute(tbe.Expression, oldParameters, newParameters, scope)]);

            case NewExpression { Arguments.Count: > 0 } ne:
                return CopyNewExpression(ne, SubstituteEach(ne.Arguments, oldParameters, newParameters, scope));

            case NewArrayExpression { Expressions.Count: > 0 } nae:
                return CopyNewArrayExpression(nae, SubstituteEach(nae.Expressions, oldParameters, newParameters, scope));

            // ETC R2: binders and control flow.
            case LambdaExpression le:
                return SubstituteLambda(le, oldParameters, newParameters, scope);

            case BlockExpression block:
                return SubstituteBlock(block, oldParameters, newParameters, scope);

            case TryExpression @try:
                return SubstituteTry(@try, oldParameters, newParameters, scope);

            case SwitchExpression @switch:
                return SubstituteSwitch(@switch, oldParameters, newParameters, scope);

            case LoopExpression loop:
                return CopyLoopExpression(loop, [Substitute(loop.Body, oldParameters, newParameters, scope)]);

            case GotoExpression { Value: not null } @goto:
                return CopyGotoExpression(@goto, [Substitute(@goto.Value, oldParameters, newParameters, scope)]);

            case LabelExpression { DefaultValue: not null } label:
                return CopyLabelExpression(label, [Substitute(label.DefaultValue, oldParameters, newParameters, scope)]);

            case RuntimeVariablesExpression runtimeVariables:
                return SubstituteRuntimeVariables(runtimeVariables, oldParameters, newParameters, scope);

            // ETC R3: initializers and index accesses, rebuilt with their members, binding kinds, Add methods and indexer.
            case MemberInitExpression memberInit:
                return RebuildMemberInitExpression(
                    memberInit,
                    (NewExpression)Substitute(memberInit.NewExpression, oldParameters, newParameters, scope),
                    SubstituteBindings(memberInit.Bindings, oldParameters, newParameters, scope));

            case ListInitExpression listInit:
                return RebuildListInitExpression(
                    listInit,
                    (NewExpression)Substitute(listInit.NewExpression, oldParameters, newParameters, scope),
                    SubstituteElementInits(listInit.Initializers, oldParameters, newParameters, scope));

            case IndexExpression index:
                {
                    Expression? receiver = index.Object is null ? null : Substitute(index.Object, oldParameters, newParameters, scope);
                    return RebuildIndexExpression(index, receiver, SubstituteEach(index.Arguments, oldParameters, newParameters, scope));
                }

            // ETC R4: the arguments of a dynamic operation, in order. It declares nothing; the binder is metadata.
            case DynamicExpression dynamic:
                return RebuildDynamicExpression(dynamic, SubstituteEach(dynamic.Arguments, oldParameters, newParameters, scope));
        }
        return e;
    }

    /// <summary>
    /// Substitutes inside the bindings of a member initialization or of a <see cref="MemberMemberBinding"/> (ETC R3), in
    /// declaration order, each binding counted as one structural visit. Bindings declare nothing, so the enclosing scope is
    /// used unchanged.
    /// </summary>
    /// <param name="bindings">The bindings.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>.</param>
    /// <returns>The bindings, each one the original instance when nothing in it changed.</returns>
    /// <exception cref="NotSupportedException">A binding is not one of the three framework binding classes.</exception>
    private static MemberBinding[] SubstituteBindings(ReadOnlyCollection<MemberBinding> bindings, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        var replaced = new MemberBinding[bindings.Count];
        for (int i = 0; i < replaced.Length; i++)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            replaced[i] = bindings[i] switch
            {
                MemberAssignment assignment => RebuildMemberAssignment(assignment, Substitute(assignment.Expression, oldParameters, newParameters, scope)),
                MemberMemberBinding memberBinding => RebuildMemberMemberBinding(memberBinding, SubstituteBindings(memberBinding.Bindings, oldParameters, newParameters, scope)),
                MemberListBinding listBinding => RebuildMemberListBinding(listBinding, SubstituteElementInits(listBinding.Initializers, oldParameters, newParameters, scope)),
                _ => throw UnsupportedBinding(bindings[i]),
            };
        }

        return replaced;
    }

    /// <summary>
    /// Substitutes inside the arguments of a list of initializers (ETC R3), each initializer counted as one structural visit;
    /// every initializer keeps its <see cref="ElementInit.AddMethod"/>.
    /// </summary>
    /// <param name="initializers">The initializers.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>.</param>
    /// <returns>The initializers, each one the original instance when no argument changed.</returns>
    private static ElementInit[] SubstituteElementInits(ReadOnlyCollection<ElementInit> initializers, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        var replaced = new ElementInit[initializers.Count];
        for (int i = 0; i < replaced.Length; i++)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            ElementInit initializer = initializers[i];
            replaced[i] = RebuildElementInit(initializer, SubstituteEach(initializer.Arguments, oldParameters, newParameters, scope));
        }

        return replaced;
    }

    /// <summary>Applies <see cref="Substitute"/> to each child of <paramref name="children"/>, in order.</summary>
    /// <param name="children">The non-empty children to substitute.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>.</param>
    /// <returns>The substituted children.</returns>
    private static Expression[] SubstituteEach(IReadOnlyList<Expression> children, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        var replaced = new Expression[children.Count];
        for (int i = 0; i < replaced.Length; i++)
        {
            replaced[i] = Substitute(children[i], oldParameters, newParameters, scope);
        }

        return replaced;
    }

    /// <summary>Substitutes inside a lambda (ETC R2): its parameters are declarations in scope in its body.</summary>
    /// <param name="lambda">The lambda.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>.</param>
    /// <returns>The lambda itself when nothing changed; otherwise a lambda with the same delegate type, name and tail-call flag.</returns>
    private static Expression SubstituteLambda(LambdaExpression lambda, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        scope ??= new SubstitutionScope();
        int mark = scope.Mark;
        try
        {
            ParameterExpression[]? declarations = scope.EnterBinder(lambda.Parameters, [lambda.Body], oldParameters, newParameters);
            Expression body = Substitute(lambda.Body, oldParameters, newParameters, scope);
            if (declarations is null && ReferenceEquals(body, lambda.Body)) return lambda;

            return Expression.Lambda(lambda.Type, body, lambda.Name, lambda.TailCall, declarations ?? (IEnumerable<ParameterExpression>)lambda.Parameters);
        }
        finally
        {
            scope.Restore(mark);
        }
    }

    /// <summary>Substitutes inside a block (ETC R2): its variables are declarations in scope in all its statements.</summary>
    /// <param name="block">The block.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>.</param>
    /// <returns>The block itself when nothing changed; otherwise a block with the same result type.</returns>
    private static Expression SubstituteBlock(BlockExpression block, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        scope ??= new SubstitutionScope();
        int mark = scope.Mark;
        try
        {
            ParameterExpression[]? declarations = scope.EnterBinder(block.Variables, block.Expressions, oldParameters, newParameters);
            Expression[] statements = SubstituteEach(block.Expressions, oldParameters, newParameters, scope);
            return RebuildBlockExpression(block, declarations ?? [.. block.Variables], statements);
        }
        finally
        {
            scope.Restore(mark);
        }
    }

    /// <summary>
    /// Substitutes inside a try expression (ETC R2): the protected body, each handler (whose variable is a declaration in
    /// scope in its filter and body only), the finally and the fault; a finally stays a finally and a fault a fault.
    /// </summary>
    /// <param name="node">The try expression.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>.</param>
    /// <returns>The try expression itself when nothing changed; otherwise a rebuilt one with the same type.</returns>
    private static Expression SubstituteTry(TryExpression node, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        Expression body = Substitute(node.Body, oldParameters, newParameters, scope);
        var handlers = new CatchBlock[node.Handlers.Count];
        for (int i = 0; i < handlers.Length; i++)
        {
            handlers[i] = SubstituteCatchBlock(node.Handlers[i], oldParameters, newParameters, ref scope);
        }

        Expression? @finally = node.Finally is null ? null : Substitute(node.Finally, oldParameters, newParameters, scope);
        Expression? fault = node.Fault is null ? null : Substitute(node.Fault, oldParameters, newParameters, scope);
        return RebuildTryExpression(node, body, handlers, @finally, fault);
    }

    /// <summary>Substitutes inside one catch handler (ETC R2), counted as one structural visit: its variable is in scope in its filter and body.</summary>
    /// <param name="handler">The handler.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>; created when the handler declares a variable and none exists yet.</param>
    /// <returns>The handler itself when nothing changed; otherwise a handler with the same test type.</returns>
    private static CatchBlock SubstituteCatchBlock(CatchBlock handler, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, ref SubstitutionScope? scope)
    {
        ExpressionResourceBudget.ConsumeStructuralVisit();
        if (handler.Variable is null)
        {
            Expression? filter = handler.Filter is null ? null : Substitute(handler.Filter, oldParameters, newParameters, scope);
            return handler.Update(null, filter, Substitute(handler.Body, oldParameters, newParameters, scope));
        }

        scope ??= new SubstitutionScope();
        int mark = scope.Mark;
        try
        {
            ParameterExpression[]? declarations = scope.EnterBinder([handler.Variable], [handler.Filter, handler.Body], oldParameters, newParameters);
            Expression? filter = handler.Filter is null ? null : Substitute(handler.Filter, oldParameters, newParameters, scope);
            Expression body = Substitute(handler.Body, oldParameters, newParameters, scope);
            return handler.Update(declarations?[0] ?? handler.Variable, filter, body);
        }
        finally
        {
            scope.Restore(mark);
        }
    }

    /// <summary>Substitutes inside a switch (ETC R2): the value, each case's test values and body (each case counted as one structural visit), and the default body.</summary>
    /// <param name="node">The switch.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>.</param>
    /// <returns>The switch itself when nothing changed; otherwise a switch with the same type and comparison method.</returns>
    private static Expression SubstituteSwitch(SwitchExpression node, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        Expression switchValue = Substitute(node.SwitchValue, oldParameters, newParameters, scope);
        var cases = new SwitchCase[node.Cases.Count];
        for (int i = 0; i < cases.Length; i++)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            SwitchCase @case = node.Cases[i];
            cases[i] = @case.Update(SubstituteEach(@case.TestValues, oldParameters, newParameters, scope), Substitute(@case.Body, oldParameters, newParameters, scope));
        }

        Expression? defaultBody = node.DefaultBody is null ? null : Substitute(node.DefaultBody, oldParameters, newParameters, scope);
        return RebuildSwitchExpression(node, switchValue, cases, defaultBody);
    }

    /// <summary>
    /// Substitutes the variables of a <see cref="RuntimeVariablesExpression"/> (ETC R2, C-07): a variable is a reference that
    /// must stay a parameter, so a replacement by another parameter is applied and any other replacement is refused.
    /// </summary>
    /// <param name="node">The runtime-variables node.</param>
    /// <param name="oldParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="newParameters">See <see cref="ReplaceArgumentsCore"/>.</param>
    /// <param name="scope">See <see cref="Substitute"/>.</param>
    /// <returns>The node itself when no variable changed; otherwise a node over the replacing parameters.</returns>
    /// <exception cref="NotSupportedException">A variable would be replaced by an expression that is not a <see cref="ParameterExpression"/>.</exception>
    private static Expression SubstituteRuntimeVariables(RuntimeVariablesExpression node, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters, SubstitutionScope? scope)
    {
        Expression[] replaced = SubstituteEach(node.Variables, oldParameters, newParameters, scope);
        for (int i = 0; i < replaced.Length; i++)
        {
            if (replaced[i] is not ParameterExpression)
            {
                throw new NotSupportedException(
                    $"The runtime variable '{node.Variables[i].Name}' can only be replaced by another ParameterExpression, not by a '{ExpressionOpacity.Describe(replaced[i])}' expression (C-07).");
            }
        }

        return CopyRuntimeVariablesExpression(node, replaced);
    }

    /// <summary>
    /// Binder state of one capture-avoiding substitution (ETC R2): the declarations of the enclosing binders that hide a
    /// replaced parameter (mapped to themselves) or were alpha-renamed (mapped to their fresh parameter), innermost last, and
    /// the cached free variables of the replacements. Local to one substitution walk, never shared.
    /// </summary>
    private sealed class SubstitutionScope
    {
        /// <summary>The binding entries of the enclosing binders, innermost last: a declaration and the parameter its occurrences become.</summary>
        private readonly List<(ParameterExpression Declaration, ParameterExpression Binding)> _entries = [];

        /// <summary>The free variables of each replacement, computed on first need; <see langword="null"/> entries are not computed yet.</summary>
        private FreeVariables?[]? _replacementVariables;

        /// <summary>Gets the current depth of the entry stack, for <see cref="Restore"/>.</summary>
        public int Mark => _entries.Count;

        /// <summary>Removes the entries pushed after <paramref name="mark"/> (leaving a binder).</summary>
        /// <param name="mark">A value of <see cref="Mark"/>.</param>
        public void Restore(int mark) => _entries.RemoveRange(mark, _entries.Count - mark);

        /// <summary>Resolves a reference against the enclosing binders, innermost first.</summary>
        /// <param name="parameter">The reference.</param>
        /// <param name="binding">The parameter the reference becomes (itself when merely hidden), when an enclosing binder declares it.</param>
        /// <returns><see langword="true"/> if an enclosing binder declares <paramref name="parameter"/>.</returns>
        public bool TryResolve(ParameterExpression parameter, [NotNullWhen(true)] out ParameterExpression? binding)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_entries[i].Declaration, parameter))
                {
                    binding = _entries[i].Binding;
                    return true;
                }
            }

            binding = null;
            return false;
        }

        /// <summary>
        /// Enters a binder: each declaration that is a replaced parameter, or that an enclosing binder already maps, hides it
        /// in the binder's scope; each declaration a replacement inserted in that scope would capture is alpha-renamed to a
        /// fresh parameter (same type, <see cref="ParameterExpression.IsByRef"/> flag and name).
        /// </summary>
        /// <param name="declarations">The binder's declarations, in order.</param>
        /// <param name="scopeBodies">The expressions in the declarations' scope (absent ones are <see langword="null"/>).</param>
        /// <param name="oldParameters">The replaced parameters (may be <see langword="null"/>: nothing to hide or insert).</param>
        /// <param name="newParameters">The replacements (may be <see langword="null"/>: nothing to insert).</param>
        /// <returns>The declarations to rebuild the binder with when one was renamed; otherwise <see langword="null"/>.</returns>
        public ParameterExpression[]? EnterBinder(IReadOnlyList<ParameterExpression> declarations, IReadOnlyList<Expression?> scopeBodies, IReadOnlyList<ParameterExpression>? oldParameters, IReadOnlyList<Expression>? newParameters)
        {
            for (int k = 0; k < declarations.Count; k++)
            {
                ParameterExpression declaration = declarations[k];
                if ((oldParameters is not null && IndexOfParameter(oldParameters, declaration) >= 0) || TryResolve(declaration, out _))
                {
                    _entries.Add((declaration, declaration));
                }
            }

            if (oldParameters is null || newParameters is null) return null;

            ParameterExpression[]? renamed = null;
            for (int k = 0; k < declarations.Count; k++)
            {
                ParameterExpression declaration = declarations[k];
                if (!WouldCapture(declaration, scopeBodies, oldParameters, newParameters)) continue;

                ParameterExpression fresh = declaration.IsByRef
                    ? Expression.Parameter(declaration.Type.MakeByRefType(), declaration.Name)
                    : Expression.Parameter(declaration.Type, declaration.Name);
                _entries.Add((declaration, fresh));
                renamed ??= [.. declarations];
                renamed[k] = fresh;
            }

            return renamed;
        }

        /// <summary>
        /// Whether a replacement that occurs free in <paramref name="declaration"/>'s scope mentions <paramref name="declaration"/>
        /// (or cannot be inspected): inserting it there would capture the reference.
        /// </summary>
        /// <param name="declaration">The binder declaration.</param>
        /// <param name="scopeBodies">The expressions in its scope.</param>
        /// <param name="oldParameters">The replaced parameters.</param>
        /// <param name="newParameters">The replacements.</param>
        /// <returns><see langword="true"/> if the declaration must be renamed.</returns>
        private bool WouldCapture(ParameterExpression declaration, IReadOnlyList<Expression?> scopeBodies, IReadOnlyList<ParameterExpression> oldParameters, IReadOnlyList<Expression> newParameters)
        {
            int count = Math.Min(oldParameters.Count, newParameters.Count);
            _replacementVariables ??= new FreeVariables?[count];
            for (int i = 0; i < count; i++)
            {
                ParameterExpression replaced = oldParameters[i];

                // Only the first occurrence of a duplicated parameter is ever used, and a hidden parameter inserts nothing here.
                if (IndexOfParameter(oldParameters, replaced) != i || TryResolve(replaced, out _)) continue;

                FreeVariables variables = _replacementVariables[i] ??= FreeVariables.Of(newParameters[i]);
                if (!variables.Mentions(declaration)) continue;

                for (int b = 0; b < scopeBodies.Count; b++)
                {
                    if (scopeBodies[b] is { } body && FreeVariables.OccursFree(replaced, body)) return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// The free parameters of an expression (ETC R2), found by a read-only, binder-aware walk that never rebuilds or reduces a
    /// node; an extension node, whose children are unknown, makes the set "opaque" (it may mention anything).
    /// </summary>
    private sealed class FreeVariables : ExpressionVisitor
    {
        /// <summary>The free parameters found.</summary>
        private readonly HashSet<ParameterExpression> _free = new(ReferenceEqualityComparer.Instance);

        /// <summary>The declarations of the binders currently entered, with their nesting count.</summary>
        private readonly Dictionary<ParameterExpression, int> _declared = new(ReferenceEqualityComparer.Instance);

        /// <summary>The single parameter looked for by <see cref="OccursFree"/>, or <see langword="null"/> when collecting every free parameter.</summary>
        private readonly ParameterExpression? _target;

        /// <summary>Whether an extension node was met.</summary>
        private bool _opaque;

        /// <summary>Whether <see cref="_target"/> was found free (stops the walk).</summary>
        private bool _found;

        /// <summary>Initializes a walk.</summary>
        /// <param name="target">The parameter looked for, or <see langword="null"/> to collect every free parameter.</param>
        private FreeVariables(ParameterExpression? target) => _target = target;

        /// <summary>Collects the free parameters of <paramref name="expression"/>.</summary>
        /// <param name="expression">The expression.</param>
        /// <returns>The free variables.</returns>
        public static FreeVariables Of(Expression expression)
        {
            var walk = new FreeVariables(null);
            walk.Visit(expression);
            return walk;
        }

        /// <summary>
        /// Whether <paramref name="parameter"/> occurs free in <paramref name="expression"/> outside any quoted expression (which
        /// the substitution never enters), or whether <paramref name="expression"/> holds an extension node (unknown children).
        /// </summary>
        /// <param name="parameter">The parameter.</param>
        /// <param name="expression">The expression.</param>
        /// <returns><see langword="true"/> if a free occurrence may exist.</returns>
        public static bool OccursFree(ParameterExpression parameter, Expression expression)
        {
            var walk = new FreeVariables(parameter);
            walk.Visit(expression);
            return walk._found || walk._opaque;
        }

        /// <summary>Whether these free variables mention <paramref name="parameter"/>, or are opaque.</summary>
        /// <param name="parameter">The parameter.</param>
        /// <returns><see langword="true"/> if <paramref name="parameter"/> may occur free.</returns>
        public bool Mentions(ParameterExpression parameter) => _opaque || _free.Contains(parameter);

        /// <inheritdoc/>
        /// <remarks>Counts one structural visit per node and checks the stack before recursing (ETC R1a-Security).</remarks>
        public override Expression? Visit(Expression? node)
        {
            if (_found) return node;
            ExpressionResourceBudget.ConsumeStructuralVisit();

            // ETC R4: an extension node is recognized before the framework visitor calls its overridable Accept.
            if (node is not null && ExpressionOpacity.IsOpaque(node))
            {
                _opaque = true;
                return node;
            }

            return base.Visit(node);
        }

        /// <inheritdoc/>
        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (_declared.ContainsKey(node)) return node;
            if (_target is null) _free.Add(node);
            else if (ReferenceEquals(node, _target)) _found = true;

            return node;
        }

        /// <inheritdoc/>
        protected override Expression VisitLambda<T>(Expression<T> node)
        {
            Declare(node.Parameters);
            try
            {
                Visit(node.Body);
            }
            finally
            {
                Undeclare(node.Parameters);
            }

            return node;
        }

        /// <inheritdoc/>
        protected override Expression VisitBlock(BlockExpression node)
        {
            Declare(node.Variables);
            try
            {
                foreach (Expression statement in node.Expressions) Visit(statement);
            }
            finally
            {
                Undeclare(node.Variables);
            }

            return node;
        }

        /// <inheritdoc/>
        protected override CatchBlock VisitCatchBlock(CatchBlock node)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (node.Variable is null)
            {
                Visit(node.Filter);
                Visit(node.Body);
                return node;
            }

            ParameterExpression[] variable = [node.Variable];
            Declare(variable);
            try
            {
                Visit(node.Filter);
                Visit(node.Body);
            }
            finally
            {
                Undeclare(variable);
            }

            return node;
        }

        /// <inheritdoc/>
        protected override Expression VisitUnary(UnaryExpression node)
        {
            // The substitution never enters a quoted expression, so an occurrence there is never replaced: it cannot be captured.
            if (_target is not null && node.NodeType == ExpressionType.Quote) return node;
            return base.VisitUnary(node);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A plain <see cref="ExpressionVisitor"/> reaches a <see cref="DynamicExpression"/> here too: its <c>Accept</c>
        /// dispatches to <c>VisitDynamic</c> only for a dynamic-aware visitor. A dynamic operation is a framework node whose
        /// children are its arguments (the binder is metadata, never called), so they are walked like call arguments (ETC
        /// closure audit, AUD-02); only a real extension node makes the set opaque.
        /// </remarks>
        protected override Expression VisitExtension(Expression node)
        {
            if (node is DynamicExpression dynamic)
            {
                foreach (Expression argument in dynamic.Arguments) Visit(argument);
                return node;
            }

            _opaque = true;
            return node;
        }

        /// <inheritdoc/>
        protected override Expression VisitMemberInit(MemberInitExpression node)
        {
            Visit(node.NewExpression);
            ReadOnlyBindingWalk.VisitBindings(this, node.Bindings);
            return node;
        }

        /// <inheritdoc/>
        protected override Expression VisitListInit(ListInitExpression node)
        {
            Visit(node.NewExpression);
            ReadOnlyBindingWalk.VisitInitializers(this, node.Initializers);
            return node;
        }

        /// <inheritdoc/>
        protected override MemberBinding VisitMemberBinding(MemberBinding node)
        {
            ReadOnlyBindingWalk.VisitBinding(this, node);
            return node;
        }

        /// <inheritdoc/>
        protected override ElementInit VisitElementInit(ElementInit node)
        {
            ReadOnlyBindingWalk.VisitInitializer(this, node);
            return node;
        }

        /// <summary>Marks declarations as bound while their binder's scope is walked.</summary>
        /// <param name="declarations">The declarations.</param>
        private void Declare(IReadOnlyList<ParameterExpression> declarations)
        {
            foreach (ParameterExpression declaration in declarations)
            {
                _declared[declaration] = _declared.TryGetValue(declaration, out int count) ? count + 1 : 1;
            }
        }

        /// <summary>Unmarks declarations when their binder's scope has been walked.</summary>
        /// <param name="declarations">The declarations.</param>
        private void Undeclare(IReadOnlyList<ParameterExpression> declarations)
        {
            foreach (ParameterExpression declaration in declarations)
            {
                int count = _declared[declaration];
                if (count == 1) _declared.Remove(declaration);
                else _declared[declaration] = count - 1;
            }
        }
    }

    /// <summary>
    /// Linear scan matching <see cref="Array.IndexOf{T}(T[], T)"/>'s first-match-wins semantics and
    /// default equality comparer, for an <see cref="IReadOnlyList{T}"/> that is not itself an array
    /// (the collection-based callers of <see cref="ReplaceArgumentsCore"/> pass a
    /// <see cref="System.Collections.ObjectModel.ReadOnlyCollection{T}"/> here, e.g.
    /// <see cref="LambdaExpression.Parameters"/>).
    /// </summary>
    /// <param name="list">The list to search.</param>
    /// <param name="value">The value to find.</param>
    /// <returns>The index of the first matching element, or -1 if none is found.</returns>
    private static int IndexOfParameter(IReadOnlyList<ParameterExpression> list, ParameterExpression value)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (EqualityComparer<ParameterExpression>.Default.Equals(list[i], value))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Rebuilds a <see cref="BinaryExpression"/> from its (already prepared) <paramref name="left"/> and
    /// <paramref name="right"/> operands, preserving <see cref="BinaryExpression.Method"/>,
    /// <see cref="BinaryExpression.IsLiftedToNull"/>, and <see cref="BinaryExpression.Conversion"/>.
    /// </summary>
    /// <remarks>
    /// Uses <see cref="Expression.MakeBinary(ExpressionType, Expression, Expression, bool, MethodInfo, LambdaExpression)"/>
    /// rather than a type-specific factory (<see cref="Expression.Add(Expression, Expression)"/>, etc.),
    /// since those silently drop <see cref="BinaryExpression.Method"/>,
    /// <see cref="BinaryExpression.IsLiftedToNull"/>, and <see cref="BinaryExpression.Conversion"/>. This
    /// matters for user-defined operators (<c>Method</c>), <c>Coalesce</c> with a conversion lambda
    /// (<c>Conversion</c>), and lifted nullable operators (<c>IsLiftedToNull</c>). Shared by
    /// <see cref="PrepareBinary"/> (which calls this directly, without going through the params-array
    /// <see cref="CopyExpression"/> overload) and by <see cref="CopyExpression"/>'s own binary branch; <c>internal</c> for the
    /// simplifier's flatten rule, which rebuilds the levels of a segment exactly as the traversal does.
    /// </remarks>
    /// <param name="expression">The original binary expression being copied.</param>
    /// <param name="left">The (already prepared) left operand.</param>
    /// <param name="right">The (already prepared) right operand.</param>
    /// <returns>A binary expression with the same node type and metadata but the supplied operands.</returns>
    internal static BinaryExpression CopyBinaryExpression(BinaryExpression expression, Expression left, Expression right)
    {
        return Expression.MakeBinary(
            expression.NodeType,
            left,
            right,
            expression.IsLiftedToNull,
            expression.Method,
            expression.Conversion);
    }

    /// <summary>
    /// Rebuilds a <see cref="UnaryExpression"/> from its (already prepared) <paramref name="operand"/>, preserving
    /// <see cref="UnaryExpression.Method"/> and <see cref="Expression.Type"/>.
    /// </summary>
    /// <remarks>
    /// ETC R1b (compatibility entry C-01): uses <see cref="Expression.MakeUnary(ExpressionType, Expression, Type, MethodInfo)"/>,
    /// as <see cref="CopyBinaryExpression"/> uses <c>MakeBinary</c>. Before R1b, the per-node-type factories
    /// (<see cref="Expression.Negate(Expression)"/>, <see cref="Expression.Convert(Expression, Type)"/>, …) dropped an
    /// explicit operator or conversion method, and <see cref="Expression.Throw(Expression)"/> turned a typed throw into a
    /// <see langword="void"/> one (ETC-04); only the exact built-in simplifier rebuilt faithfully. The faithful rebuild is
    /// now shared by <see cref="PrepareUnary"/> (through <see cref="RebuildUnaryExpression"/>), <see cref="CopyExpression"/>
    /// and <see cref="ReplaceArgumentsCore"/>, for every transformer. <c>MakeUnary</c> ignores the type for the arithmetic
    /// and logical operators, so their static type is computed from the operand exactly as the historical factories did;
    /// for a lifted operator it lifts the method exactly as the original factory call did.
    /// </remarks>
    /// <param name="expression">The original unary expression being copied; never a rethrow (no operand).</param>
    /// <param name="operand">The (already prepared) operand.</param>
    /// <returns>A unary expression with the same node type, method and type, and the supplied operand.</returns>
    private static UnaryExpression CopyUnaryExpression(UnaryExpression expression, Expression operand)
        => (UnaryExpression)Expression.MakeUnary(expression.NodeType, operand, expression.Type, expression.Method);

    /// <summary>
    /// Creates a new expression of the same <see cref="ExpressionType"/> as <paramref name="e"/>,
    /// using the supplied <paramref name="parameters"/> as sub-expressions or arguments.
    /// If certain <see cref="ExpressionType"/> values are not supported by this switch,
    /// they are simply returned as-is or an exception is thrown.
    /// </summary>
    /// <remarks>
    /// Since ETC R1a (compatibility entry C-02), <c>New</c>, <c>NewArrayInit</c>, <c>NewArrayBounds</c>, <c>TypeIs</c>,
    /// <c>TypeEqual</c>, <c>Block</c> and <c>Loop</c> follow an arity contract: an empty list returns the node unchanged
    /// (it is the child list a transformer passes for a node it did not traverse, or there is no child to replace), a
    /// list of the node's arity rebuilds it with its metadata (members, variables, result type, labels), and any other
    /// length throws <see cref="ArgumentException"/>. A rethrow (a <c>Throw</c> without operand) is returned
    /// unchanged. Other families keep their historical behavior.
    /// <para>
    /// ETC R1b: every unary node is rebuilt faithfully (operator method and type kept, C-01), and <c>MemberAccess</c>
    /// follows the arity contract (one child for an instance member, none for a static member). New, NewArray, TypeBinary
    /// and MemberAccess return the node itself when every supplied child is the instance it already holds.
    /// </para>
    /// <para>
    /// ETC R2: <c>Try</c>, <c>Switch</c>, <c>Goto</c>, <c>Label</c>, <c>RuntimeVariables</c> and <c>DebugInfo</c> follow the
    /// same arity contract, with the positional layouts their <c>Prepare*</c> methods produce: a try expression's body, then
    /// each handler's filter (when present) and body, then its finally and fault (when present); a switch's value, then each
    /// case's test values and body, then its default body (when present); a jump's value and a label's default value when
    /// present; the runtime variables, which must stay <see cref="ParameterExpression"/>s; no child for debug information. The
    /// metadata that is not an expression (handler test types and variables, case structure, comparison method, label
    /// targets, jump kinds, result types) is taken from <paramref name="e"/>, never from the list, and label targets are
    /// never recreated. <c>Loop</c> and these families return the node itself when no child changed.
    /// </para>
    /// <para>
    /// ETC R3: <c>MemberInit</c>, <c>ListInit</c> and <c>Index</c> follow the same arity contract, with the positional layouts
    /// of <see cref="PrepareMemberInit"/>, <see cref="PrepareListInit"/> and <see cref="PrepareIndex"/>: the creation (which must
    /// stay a <see cref="NewExpression"/> of the same type), then the flattened expressions of the bindings or initializers in
    /// declaration order; the receiver (when present), then the index arguments. Members, binding kinds, <c>Add</c> methods and
    /// the indexer are taken from <paramref name="e"/>, never from the list, and never rediscovered; a binding is never
    /// dropped, an <c>Add</c> method never replaced, and a result whose type differs from <paramref name="e"/>'s is rejected
    /// with <see cref="ArgumentException"/>. These families return the node itself when no child changed.
    /// </para>
    /// <para>
    /// ETC R4: <c>Dynamic</c> follows the same arity contract with the layout of <see cref="PrepareDynamic"/> (the arguments, in
    /// order): the binder instance and the exact delegate type are taken from <paramref name="e"/>, never replaced or inferred,
    /// and the node itself is returned when no argument changed. <c>Lambda</c> completes C-02 with the layout of
    /// <see cref="PrepareLambda"/>: its parameter declarations, in order (never the body); the same declarations keep the node,
    /// other parameters of the same types and by-reference flags alpha-rename it, and anything else is refused (see
    /// <see cref="CopyLambdaExpression"/>). An extension node keeps an empty list and refuses any other one, without reading any
    /// of its members.
    /// </para>
    /// </remarks>
    /// <param name="e">The original expression to copy.</param>
    /// <param name="parameters">The sub-expressions to insert into the copied expression.</param>
    /// <returns>
    /// A new expression replicating the structure of <paramref name="e"/> with
    /// possibly different sub-expressions.
    /// </returns>
    protected static Expression CopyExpression(Expression e, params Expression[] parameters)
    {
        // Delegates to CopyBinaryExpression (see its remarks for why MakeBinary specifically is used)
        // so PrepareBinary can share the exact same reconstruction logic without going through this
        // params-array overload.
        if (e is BinaryExpression binaryExpr && parameters.Length >= 2)
        {
            return CopyBinaryExpression(binaryExpr, parameters[0], parameters[1]);
        }

        // Faithful unary rebuild (ETC R1b, C-01): keeps the operator method and a typed throw's type. A rethrow given no
        // operand (an empty list or the [null] list a transformer passes for it) is kept by the Throw case below.
        if (e is UnaryExpression unaryExpr && parameters.Length >= 1 && parameters[0] is not null)
        {
            return CopyUnaryExpression(unaryExpr, parameters[0]);
        }

        // Constants (recreated by every simplifier finalization) and parameters are the hottest families here: they take
        // their historical branch without the opacity test below.
        if (e is ConstantExpression constant)
        {
            return Expression.Constant(constant.Value, constant.Type);
        }

        if (e is ParameterExpression)
        {
            return e;
        }

        // ETC R4: an extension node is recognized by type tests before its virtual NodeType is read.
        if (ExpressionOpacity.IsOpaque(e))
        {
            return CopyOpaqueExpression(e, parameters);
        }

        return e.NodeType switch
        {
            ExpressionType.Add => Expression.Add(parameters[0], parameters[1]),
            ExpressionType.AddChecked => Expression.AddChecked(parameters[0], parameters[1]),
            ExpressionType.And => Expression.And(parameters[0], parameters[1]),
            ExpressionType.AndAlso => Expression.AndAlso(parameters[0], parameters[1]),
            ExpressionType.ArrayLength => Expression.ArrayLength(parameters[0]),
            ExpressionType.ArrayIndex => Expression.ArrayIndex(parameters[0], parameters[1]),
            ExpressionType.Call => CopyMethodCall((MethodCallExpression)e, parameters),
            ExpressionType.Coalesce => Expression.Coalesce(parameters[0], parameters[1]),
            ExpressionType.Conditional => Expression.Condition(parameters[0], parameters[1], parameters[2], ((ConditionalExpression)e).Type),
            ExpressionType.Constant => Expression.Constant(((ConstantExpression)e).Value, e.Type),
            ExpressionType.Convert => Expression.Convert(parameters[0], ((UnaryExpression)e).Type),
            ExpressionType.ConvertChecked => Expression.ConvertChecked(parameters[0], ((UnaryExpression)e).Type),
            ExpressionType.Divide => Expression.Divide(parameters[0], parameters[1]),
            ExpressionType.Equal => Expression.Equal(parameters[0], parameters[1]),
            ExpressionType.ExclusiveOr => Expression.ExclusiveOr(parameters[0], parameters[1]),
            ExpressionType.GreaterThan => Expression.GreaterThan(parameters[0], parameters[1]),
            ExpressionType.GreaterThanOrEqual => Expression.GreaterThanOrEqual(parameters[0], parameters[1]),
            ExpressionType.Invoke => RebuildInvocationExpression((InvocationExpression)e, ((InvocationExpression)e).Expression, parameters),
            ExpressionType.Lambda => CopyLambdaExpression((LambdaExpression)e, parameters),
            ExpressionType.LeftShift => Expression.LeftShift(parameters[0], parameters[1]),
            ExpressionType.LessThan => Expression.LessThan(parameters[0], parameters[1]),
            ExpressionType.LessThanOrEqual => Expression.LessThanOrEqual(parameters[0], parameters[1]),
            ExpressionType.ListInit => CopyListInitExpression((ListInitExpression)e, parameters),
            ExpressionType.MemberAccess => CopyMemberAccess((MemberExpression)e, parameters),
            ExpressionType.MemberInit => CopyMemberInitExpression((MemberInitExpression)e, parameters),
            ExpressionType.Modulo => Expression.Modulo(parameters[0], parameters[1]),
            ExpressionType.Multiply => Expression.Multiply(parameters[0], parameters[1]),
            ExpressionType.MultiplyChecked => Expression.MultiplyChecked(parameters[0], parameters[1]),
            ExpressionType.Negate => Expression.Negate(parameters[0]),
            ExpressionType.UnaryPlus => Expression.UnaryPlus(parameters[0]),
            ExpressionType.NegateChecked => Expression.NegateChecked(parameters[0]),
            ExpressionType.New => CopyNewExpression((NewExpression)e, parameters),
            ExpressionType.NewArrayInit or ExpressionType.NewArrayBounds => CopyNewArrayExpression((NewArrayExpression)e, parameters),
            ExpressionType.Not => Expression.Not(parameters[0]),
            ExpressionType.NotEqual => Expression.NotEqual(parameters[0], parameters[1]),
            ExpressionType.Or => Expression.Or(parameters[0], parameters[1]),
            ExpressionType.OrElse => Expression.OrElse(parameters[0], parameters[1]),
            ExpressionType.Parameter => e,
            ExpressionType.Power => Expression.Power(parameters[0], parameters[1]),
            ExpressionType.Quote => Expression.Quote(parameters[0]),
            ExpressionType.RightShift => Expression.RightShift(parameters[0], parameters[1]),
            ExpressionType.Subtract => Expression.Subtract(parameters[0], parameters[1]),
            ExpressionType.SubtractChecked => Expression.SubtractChecked(parameters[0], parameters[1]),
            ExpressionType.TypeAs => Expression.TypeAs(parameters[0], ((UnaryExpression)e).Type),
            ExpressionType.TypeIs or ExpressionType.TypeEqual => CopyTypeBinaryExpression((TypeBinaryExpression)e, parameters),
            ExpressionType.Assign => Expression.Assign(parameters[0], parameters[1]),
            ExpressionType.Block => CopyBlockExpression((BlockExpression)e, parameters),
            ExpressionType.DebugInfo => CopyLeafExpression(e, parameters),
            ExpressionType.Decrement => Expression.Decrement(parameters[0]),
            ExpressionType.Dynamic => CopyDynamicExpression((DynamicExpression)e, parameters),
            ExpressionType.Default => e,
            ExpressionType.Extension => e,
            ExpressionType.Goto => CopyGotoExpression((GotoExpression)e, parameters),
            ExpressionType.Increment => Expression.Increment(parameters[0]),
            ExpressionType.Index => CopyIndexExpression((IndexExpression)e, parameters),
            ExpressionType.Label => CopyLabelExpression((LabelExpression)e, parameters),
            ExpressionType.RuntimeVariables => CopyRuntimeVariablesExpression((RuntimeVariablesExpression)e, parameters),
            ExpressionType.Loop => CopyLoopExpression((LoopExpression)e, parameters),
            ExpressionType.Switch => CopySwitchExpression((SwitchExpression)e, parameters),
            ExpressionType.Throw when e is UnaryExpression { Operand: null } && (parameters.Length == 0 || parameters is [null]) => e,
            ExpressionType.Throw => Expression.Throw(parameters[0]),
            ExpressionType.Try => CopyTryExpression((TryExpression)e, parameters),
            ExpressionType.Unbox => Expression.Unbox(parameters[0], ((UnaryExpression)e).Type),
            ExpressionType.AddAssign => Expression.AddAssign(parameters[0], parameters[1]),
            ExpressionType.AndAssign => Expression.AndAssign(parameters[0], parameters[1]),
            ExpressionType.DivideAssign => Expression.DivideAssign(parameters[0], parameters[1]),
            ExpressionType.ExclusiveOrAssign => Expression.ExclusiveOrAssign(parameters[0], parameters[1]),
            ExpressionType.LeftShiftAssign => Expression.LeftShiftAssign(parameters[0], parameters[1]),
            ExpressionType.ModuloAssign => Expression.ModuloAssign(parameters[0], parameters[1]),
            ExpressionType.MultiplyAssign => Expression.MultiplyAssign(parameters[0], parameters[1]),
            ExpressionType.OrAssign => Expression.OrAssign(parameters[0], parameters[1]),
            ExpressionType.PowerAssign => Expression.PowerAssign(parameters[0], parameters[1]),
            ExpressionType.RightShiftAssign => Expression.RightShiftAssign(parameters[0], parameters[1]),
            ExpressionType.SubtractAssign => Expression.SubtractAssign(parameters[0], parameters[1]),
            ExpressionType.AddAssignChecked => Expression.AddAssignChecked(parameters[0], parameters[1]),
            ExpressionType.MultiplyAssignChecked => Expression.MultiplyAssignChecked(parameters[0], parameters[1]),
            ExpressionType.SubtractAssignChecked => Expression.SubtractAssignChecked(parameters[0], parameters[1]),
            ExpressionType.PreIncrementAssign => Expression.PreIncrementAssign(parameters[0]),
            ExpressionType.PreDecrementAssign => Expression.PreDecrementAssign(parameters[0]),
            ExpressionType.PostIncrementAssign => Expression.PostIncrementAssign(parameters[0]),
            ExpressionType.PostDecrementAssign => Expression.PostDecrementAssign(parameters[0]),
            ExpressionType.OnesComplement => Expression.OnesComplement(parameters[0]),
            ExpressionType.IsTrue => Expression.IsTrue(parameters[0]),
            ExpressionType.IsFalse => Expression.IsFalse(parameters[0]),
            _ => throw new NotSupportedException($"Expression type '{e.NodeType}' is not supported.")
        };
    }

    /// <summary>
    /// Rebuilds a <see cref="MethodCallExpression"/> preserving its instance receiver. The previous code
    /// always used the static <see cref="Expression.Call(MethodInfo, Expression[])"/> overload, which
    /// dropped <see cref="MethodCallExpression.Object"/> and therefore threw an
    /// <see cref="ArgumentException"/> ("Static method requires null instance, non-static method requires
    /// non-null instance") whenever an instance method call flowed through the transformer.
    /// </summary>
    /// <param name="original">The original method-call expression being copied.</param>
    /// <param name="arguments">The (already prepared) argument sub-expressions.</param>
    /// <returns>
    /// A method-call expression with the same method and instance and the supplied arguments; <paramref name="original"/> itself
    /// when every argument is the instance it already holds and one of them is opaque (ETC R4, see <see cref="RebuildMethodCall"/>).
    /// </returns>
    private static Expression CopyMethodCall(MethodCallExpression original, Expression[] arguments)
        => RebuildMethodCall(original, original.Object, arguments);

    /// <summary>
    /// Arity contract of <see cref="CopyExpression"/> for the families it rebuilds faithfully since ETC R1a (C-02):
    /// an empty list keeps the node as is (it is either the child list of a node the transformer did not traverse, or
    /// the list of a node that has no child to replace); a list of the node's own arity is an explicit reconstruction;
    /// any other length is rejected instead of producing a corrupted node.
    /// </summary>
    /// <param name="e">The node being copied.</param>
    /// <param name="parameters">The supplied children.</param>
    /// <param name="expected">The number of children of <paramref name="e"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="e"/> must be returned unchanged; <see langword="false"/> to rebuild it.</returns>
    /// <exception cref="ArgumentException">The length of <paramref name="parameters"/> is neither 0 nor <paramref name="expected"/>.</exception>
    private static bool KeepsUntraversedNode(Expression e, Expression[] parameters, int expected)
    {
        if (parameters.Length == 0) return true;
        if (parameters.Length == expected) return false;

        throw new ArgumentException(
            $"A '{e.NodeType}' expression has {expected} sub-expression(s), but {parameters.Length} were supplied.",
            nameof(parameters));
    }

    /// <summary>
    /// Rebuilds a <see cref="NewExpression"/> from its arguments, preserving <see cref="NewExpression.Members"/>. A
    /// constructor-less value-type default construction has no argument, so it is always returned unchanged.
    /// </summary>
    /// <param name="original">The node being copied.</param>
    /// <param name="arguments">The constructor arguments.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>).</returns>
    private static Expression CopyNewExpression(NewExpression original, Expression[] arguments)
    {
        if (KeepsUntraversedNode(original, arguments, original.Arguments.Count) || ChildrenUnchanged(original.Arguments, arguments)) return original;

        // Only a value-type default construction has no constructor, and it has no argument, so it was kept above.
        ConstructorInfo constructor = original.Constructor!;
        return original.Members is null
            ? Expression.New(constructor, arguments)
            : Expression.New(constructor, arguments, original.Members);
    }

    /// <summary>Rebuilds a <see cref="NewArrayExpression"/> (initializer or bounds) from its elements or bounds.</summary>
    /// <param name="original">The node being copied.</param>
    /// <param name="children">The elements (<see cref="ExpressionType.NewArrayInit"/>) or bounds (<see cref="ExpressionType.NewArrayBounds"/>).</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/> and <see cref="ChildrenUnchanged"/>).</returns>
    private static Expression CopyNewArrayExpression(NewArrayExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, original.Expressions.Count) || ChildrenUnchanged(original.Expressions, children)) return original;

        Type elementType = original.Type.GetElementType()!;
        return original.NodeType == ExpressionType.NewArrayInit
            ? Expression.NewArrayInit(elementType, children)
            : Expression.NewArrayBounds(elementType, children);
    }

    /// <summary>Rebuilds a <see cref="TypeBinaryExpression"/> (<c>TypeIs</c> or <c>TypeEqual</c>) from its operand.</summary>
    /// <param name="original">The node being copied.</param>
    /// <param name="children">The single operand.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when the operand is the same instance).</returns>
    private static Expression CopyTypeBinaryExpression(TypeBinaryExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, 1) || ReferenceEquals(children[0], original.Expression)) return original;

        return original.NodeType == ExpressionType.TypeIs
            ? Expression.TypeIs(children[0], original.TypeOperand)
            : Expression.TypeEqual(children[0], original.TypeOperand);
    }

    /// <summary>
    /// Rebuilds a <see cref="MemberExpression"/> on a new receiver (ETC R1b), with the same <see cref="MemberExpression.Member"/>;
    /// the same instance is returned when the receiver is unchanged. The getter is not invoked.
    /// </summary>
    /// <param name="original">The instance member access being copied.</param>
    /// <param name="receiver">The receiver.</param>
    /// <returns>The rebuilt member access, or <paramref name="original"/> when <paramref name="receiver"/> is its own receiver.</returns>
    private static MemberExpression CopyMemberExpression(MemberExpression original, Expression receiver)
        => ReferenceEquals(receiver, original.Expression) ? original : Expression.MakeMemberAccess(receiver, original.Member);

    /// <summary>
    /// Arity contract of <see cref="CopyExpression"/> for a <see cref="MemberExpression"/> (ETC R1b, extending C-02): an
    /// instance member has one child (its receiver), a static member none. An empty list keeps the node; a list of the
    /// node's arity rebuilds it on the supplied receiver; any other length is rejected.
    /// </summary>
    /// <param name="original">The member access being copied.</param>
    /// <param name="children">The supplied children.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/>.</returns>
    private static Expression CopyMemberAccess(MemberExpression original, Expression[] children)
    {
        int arity = original.Expression is null ? 0 : 1;
        if (KeepsUntraversedNode(original, children, arity)) return original;

        return CopyMemberExpression(original, children[0]);
    }

    /// <summary>
    /// Whether every supplied child is the very instance <paramref name="original"/> already holds at the same position,
    /// in which case a rebuild would only reproduce the node (the framework's <c>Update</c> methods return the same
    /// instance in that case too). Called only once the lengths are known to match.
    /// </summary>
    /// <param name="original">The node's own children.</param>
    /// <param name="children">The supplied children, of the same length.</param>
    /// <returns><see langword="true"/> if no child changed.</returns>
    private static bool ChildrenUnchanged(ReadOnlyCollection<Expression> original, Expression[] children)
    {
        for (int i = 0; i < children.Length; i++)
        {
            if (!ReferenceEquals(original[i], children[i])) return false;
        }

        return true;
    }

    /// <summary>Rebuilds a <see cref="BlockExpression"/> from its statements, preserving its variables and result type.</summary>
    /// <param name="original">The node being copied.</param>
    /// <param name="statements">The statements, the last one giving the result.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>).</returns>
    private static Expression CopyBlockExpression(BlockExpression original, Expression[] statements)
    {
        if (KeepsUntraversedNode(original, statements, original.Expressions.Count)) return original;

        return Expression.Block(original.Type, original.Variables, statements);
    }

    /// <summary>
    /// Rebuilds a <see cref="BlockExpression"/> from its (already prepared) variables and statements (ETC R2), with its
    /// explicit <see cref="Expression.Type"/>; the block itself is returned when nothing changed.
    /// </summary>
    /// <param name="original">The block being rebuilt.</param>
    /// <param name="variables">The variables, of the same count as <paramref name="original"/>'s.</param>
    /// <param name="statements">The statements, of the same count as <paramref name="original"/>'s.</param>
    /// <returns>The rebuilt block, or <paramref name="original"/>.</returns>
    private static BlockExpression RebuildBlockExpression(BlockExpression original, ParameterExpression[] variables, Expression[] statements)
    {
        if (VariablesUnchanged(original.Variables, variables) && ChildrenUnchanged(original.Expressions, statements)) return original;

        return Expression.Block(original.Type, variables, statements);
    }

    /// <summary>Rebuilds a <see cref="LoopExpression"/> from its body, preserving its break and continue labels.</summary>
    /// <param name="original">The node being copied.</param>
    /// <param name="children">The single body.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when the body is the same instance, ETC R2).</returns>
    private static Expression CopyLoopExpression(LoopExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, 1) || ReferenceEquals(children[0], original.Body)) return original;

        return Expression.Loop(children[0], original.BreakLabel, original.ContinueLabel);
    }

    /// <summary>
    /// Arity contract of <see cref="CopyExpression"/> for a supported node without child (ETC R2,
    /// <see cref="DebugInfoExpression"/>): an empty list keeps it, any other list is rejected.
    /// </summary>
    /// <param name="original">The leaf.</param>
    /// <param name="children">The supplied children.</param>
    /// <returns><paramref name="original"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="children"/> is not empty.</exception>
    private static Expression CopyLeafExpression(Expression original, Expression[] children)
    {
        KeepsUntraversedNode(original, children, 0);
        return original;
    }

    /// <summary>
    /// Rebuilds a <see cref="GotoExpression"/> from its value (ETC R2): one child when the jump carries a value, none
    /// otherwise; the kind, the <see cref="GotoExpression.Target"/> instance and the type are kept.
    /// </summary>
    /// <param name="original">The jump being copied.</param>
    /// <param name="children">The value, or no child.</param>
    /// <returns>The rebuilt jump, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when the value is the same instance).</returns>
    private static Expression CopyGotoExpression(GotoExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, original.Value is null ? 0 : 1) || ReferenceEquals(children[0], original.Value)) return original;

        return Expression.MakeGoto(original.Kind, original.Target, children[0], original.Type);
    }

    /// <summary>
    /// Rebuilds a <see cref="LabelExpression"/> from its default value (ETC R2): one child when the label has a default
    /// value, none otherwise; the <see cref="LabelExpression.Target"/> instance is kept.
    /// </summary>
    /// <param name="original">The label being copied.</param>
    /// <param name="children">The default value, or no child.</param>
    /// <returns>The rebuilt label, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when the default value is the same instance).</returns>
    private static Expression CopyLabelExpression(LabelExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, original.DefaultValue is null ? 0 : 1) || ReferenceEquals(children[0], original.DefaultValue)) return original;

        return Expression.Label(original.Target, children[0]);
    }

    /// <summary>
    /// Rebuilds a <see cref="RuntimeVariablesExpression"/> from its variables (ETC R2). Each child must be a
    /// <see cref="ParameterExpression"/>: a runtime variable is a reference to a variable and can never become another kind
    /// of expression (C-07).
    /// </summary>
    /// <param name="original">The node being copied.</param>
    /// <param name="children">The variables, in order.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when every variable is the same instance).</returns>
    /// <exception cref="ArgumentException">The list length does not match, or a child is not a <see cref="ParameterExpression"/>.</exception>
    private static Expression CopyRuntimeVariablesExpression(RuntimeVariablesExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, original.Variables.Count)) return original;

        var variables = new ParameterExpression[children.Length];
        bool unchanged = true;
        for (int i = 0; i < children.Length; i++)
        {
            variables[i] = children[i] as ParameterExpression
                ?? throw new ArgumentException($"A runtime variable must stay a ParameterExpression; position {i} received '{ExpressionOpacity.Describe(children[i])}'.", nameof(children));
            unchanged &= ReferenceEquals(variables[i], original.Variables[i]);
        }

        return unchanged ? original : Expression.RuntimeVariables(variables);
    }

    /// <summary>Counts the positional children of a <see cref="TryExpression"/> (ETC R2).</summary>
    /// <param name="node">The try expression.</param>
    /// <returns>
    /// One for the body, then for each handler one for its filter (only when it has one) and one for its body, then one for
    /// the finally and one for the fault when they are present.
    /// </returns>
    private static int TryChildCount(TryExpression node)
    {
        int count = 1;
        foreach (CatchBlock handler in node.Handlers)
        {
            count += handler.Filter is null ? 1 : 2;
        }

        if (node.Finally is not null) count++;
        if (node.Fault is not null) count++;
        return count;
    }

    /// <summary>
    /// Rebuilds a <see cref="TryExpression"/> from its positional children (ETC R2), laid out as described by
    /// <see cref="TryChildCount"/>. The handlers keep their test type and variable (metadata of the original handlers, never
    /// read from the list), and a finally or a fault stays what it was.
    /// </summary>
    /// <param name="original">The try expression being copied.</param>
    /// <param name="children">The positional children.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when no child changed).</returns>
    private static Expression CopyTryExpression(TryExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, TryChildCount(original))) return original;

        int next = 0;
        Expression body = children[next++];
        ReadOnlyCollection<CatchBlock> originalHandlers = original.Handlers;
        var handlers = new CatchBlock[originalHandlers.Count];
        for (int i = 0; i < handlers.Length; i++)
        {
            CatchBlock handler = originalHandlers[i];
            Expression? filter = handler.Filter is null ? null : children[next++];
            handlers[i] = handler.Update(handler.Variable, filter, children[next++]);
        }

        Expression? @finally = original.Finally is null ? null : children[next++];
        Expression? fault = original.Fault is null ? null : children[next];
        return RebuildTryExpression(original, body, handlers, @finally, fault);
    }

    /// <summary>
    /// Rebuilds a <see cref="TryExpression"/> from its (already prepared) parts (ETC R2) with <see cref="Expression.MakeTry"/>
    /// and the original <see cref="Expression.Type"/>; the node itself is returned when every part is the same instance.
    /// </summary>
    /// <param name="original">The try expression being rebuilt.</param>
    /// <param name="body">The protected body.</param>
    /// <param name="handlers">The handlers, of the same count and order as <paramref name="original"/>'s.</param>
    /// <param name="finally">The finally, <see langword="null"/> exactly when <paramref name="original"/> has none.</param>
    /// <param name="fault">The fault, <see langword="null"/> exactly when <paramref name="original"/> has none.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/>.</returns>
    private static TryExpression RebuildTryExpression(TryExpression original, Expression body, CatchBlock[] handlers, Expression? @finally, Expression? fault)
    {
        if (ReferenceEquals(body, original.Body)
            && ReferenceEquals(@finally, original.Finally)
            && ReferenceEquals(fault, original.Fault)
            && HandlersUnchanged(original.Handlers, handlers))
        {
            return original;
        }

        return Expression.MakeTry(original.Type, body, @finally, fault, handlers);
    }

    /// <summary>Whether every handler of <paramref name="handlers"/> is the instance <paramref name="original"/> holds at the same position.</summary>
    /// <param name="original">The original handlers.</param>
    /// <param name="handlers">The handlers, of the same count.</param>
    /// <returns><see langword="true"/> if no handler changed.</returns>
    private static bool HandlersUnchanged(ReadOnlyCollection<CatchBlock> original, CatchBlock[] handlers)
    {
        for (int i = 0; i < handlers.Length; i++)
        {
            if (!ReferenceEquals(original[i], handlers[i])) return false;
        }

        return true;
    }

    /// <summary>Counts the positional children of a <see cref="SwitchExpression"/> (ETC R2).</summary>
    /// <param name="node">The switch.</param>
    /// <returns>One for the switch value, then for each case its test values and one for its body, then one for the default body when present.</returns>
    private static int SwitchChildCount(SwitchExpression node)
    {
        int count = 1;
        foreach (SwitchCase @case in node.Cases)
        {
            count += @case.TestValues.Count + 1;
        }

        if (node.DefaultBody is not null) count++;
        return count;
    }

    /// <summary>
    /// Rebuilds a <see cref="SwitchExpression"/> from its positional children (ETC R2), laid out as described by
    /// <see cref="SwitchChildCount"/>; cases keep their order, the comparison method and the type are kept.
    /// </summary>
    /// <param name="original">The switch being copied.</param>
    /// <param name="children">The positional children.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when no child changed).</returns>
    private static Expression CopySwitchExpression(SwitchExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, SwitchChildCount(original))) return original;

        int next = 0;
        Expression switchValue = children[next++];
        ReadOnlyCollection<SwitchCase> originalCases = original.Cases;
        var cases = new SwitchCase[originalCases.Count];
        for (int i = 0; i < cases.Length; i++)
        {
            SwitchCase @case = originalCases[i];
            var testValues = new Expression[@case.TestValues.Count];
            Array.Copy(children, next, testValues, 0, testValues.Length);
            next += testValues.Length;
            cases[i] = @case.Update(testValues, children[next++]);
        }

        Expression? defaultBody = original.DefaultBody is null ? null : children[next];
        return RebuildSwitchExpression(original, switchValue, cases, defaultBody);
    }

    /// <summary>
    /// Rebuilds a <see cref="SwitchExpression"/> from its (already prepared) parts (ETC R2), keeping its type and its
    /// <see cref="SwitchExpression.Comparison"/> (possibly <see langword="null"/>); the node itself is returned when every part
    /// is the same instance.
    /// </summary>
    /// <param name="original">The switch being rebuilt.</param>
    /// <param name="switchValue">The switch value.</param>
    /// <param name="cases">The cases, of the same count and order as <paramref name="original"/>'s.</param>
    /// <param name="defaultBody">The default body, <see langword="null"/> exactly when <paramref name="original"/> has none.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/>.</returns>
    private static SwitchExpression RebuildSwitchExpression(SwitchExpression original, Expression switchValue, SwitchCase[] cases, Expression? defaultBody)
    {
        if (ReferenceEquals(switchValue, original.SwitchValue) && ReferenceEquals(defaultBody, original.DefaultBody) && CasesUnchanged(original.Cases, cases))
        {
            return original;
        }

        return Expression.Switch(original.Type, switchValue, defaultBody, original.Comparison, cases);
    }

    /// <summary>Whether every case of <paramref name="cases"/> is the instance <paramref name="original"/> holds at the same position.</summary>
    /// <param name="original">The original cases.</param>
    /// <param name="cases">The cases, of the same count.</param>
    /// <returns><see langword="true"/> if no case changed.</returns>
    private static bool CasesUnchanged(ReadOnlyCollection<SwitchCase> original, SwitchCase[] cases)
    {
        for (int i = 0; i < cases.Length; i++)
        {
            if (!ReferenceEquals(original[i], cases[i])) return false;
        }

        return true;
    }

    /// <summary>Counts the positional children of a <see cref="MemberInitExpression"/> (ETC R3).</summary>
    /// <param name="node">The member initialization.</param>
    /// <returns>One for the creation, then the flattened expressions of the bindings (see <see cref="BindingsChildCount"/>).</returns>
    private static int MemberInitChildCount(MemberInitExpression node) => 1 + BindingsChildCount(node.Bindings);

    /// <summary>Counts the positional children of a <see cref="ListInitExpression"/> (ETC R3).</summary>
    /// <param name="node">The list initialization.</param>
    /// <returns>One for the creation, then the arguments of every initializer.</returns>
    private static int ListInitChildCount(ListInitExpression node) => 1 + ElementInitsChildCount(node.Initializers);

    /// <summary>Counts the flattened expressions of a list of bindings (ETC R3), in declaration order.</summary>
    /// <param name="bindings">The bindings.</param>
    /// <returns>
    /// One per <see cref="MemberAssignment"/>, the count of the nested bindings of a <see cref="MemberMemberBinding"/>, the
    /// arguments of every initializer of a <see cref="MemberListBinding"/>.
    /// </returns>
    /// <exception cref="NotSupportedException">A binding is not one of the three framework binding classes.</exception>
    private static int BindingsChildCount(ReadOnlyCollection<MemberBinding> bindings)
    {
        // Nested member bindings recurse without going through a budgeted dispatcher: check the stack here.
        ExpressionResourceBudget.EnsureStack();
        int count = 0;
        foreach (MemberBinding binding in bindings)
        {
            count += binding switch
            {
                MemberAssignment => 1,
                MemberMemberBinding memberBinding => BindingsChildCount(memberBinding.Bindings),
                MemberListBinding listBinding => ElementInitsChildCount(listBinding.Initializers),
                _ => throw UnsupportedBinding(binding),
            };
        }

        return count;
    }

    /// <summary>Counts the arguments of a list of initializers (ETC R3).</summary>
    /// <param name="initializers">The initializers.</param>
    /// <returns>The total number of arguments.</returns>
    private static int ElementInitsChildCount(ReadOnlyCollection<ElementInit> initializers)
    {
        int count = 0;
        foreach (ElementInit initializer in initializers)
        {
            count += initializer.Arguments.Count;
        }

        return count;
    }

    /// <summary>Creates the exception reported for a <see cref="MemberBinding"/> subclass that is none of the three framework classes.</summary>
    /// <param name="binding">The binding.</param>
    /// <returns>The exception to throw.</returns>
    private static NotSupportedException UnsupportedBinding(MemberBinding binding)
        => new($"The member binding class '{binding.GetType()}' ({binding.BindingType}) is not supported: only MemberAssignment, MemberMemberBinding and MemberListBinding can be traversed.");

    /// <summary>
    /// Rebuilds a <see cref="MemberInitExpression"/> from its (already prepared) creation and bindings (ETC R3) with
    /// <see cref="Expression.MemberInit(NewExpression, IEnumerable{MemberBinding})"/>; the node itself is returned when nothing changed.
    /// </summary>
    /// <param name="original">The member initialization being rebuilt.</param>
    /// <param name="newExpression">The creation.</param>
    /// <param name="bindings">The bindings, of the same count, order and members as <paramref name="original"/>'s.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="newExpression"/> creates another type than <paramref name="original"/>.</exception>
    private static MemberInitExpression RebuildMemberInitExpression(MemberInitExpression original, NewExpression newExpression, MemberBinding[] bindings)
    {
        if (ReferenceEquals(newExpression, original.NewExpression) && BindingsUnchanged(original.Bindings, bindings)) return original;

        EnsureSameCreatedType(original, original.NewExpression, newExpression);
        return Expression.MemberInit(newExpression, bindings);
    }

    /// <summary>
    /// Rebuilds a <see cref="ListInitExpression"/> from its (already prepared) creation and initializers (ETC R3) with the
    /// <see cref="ElementInit"/> overload of <see cref="Expression.ListInit(NewExpression, IEnumerable{ElementInit})"/>, so every
    /// initializer keeps its exact <see cref="ElementInit.AddMethod"/> (no method is rediscovered from the argument types);
    /// the node itself is returned when nothing changed.
    /// </summary>
    /// <param name="original">The list initialization being rebuilt.</param>
    /// <param name="newExpression">The creation.</param>
    /// <param name="initializers">The initializers, of the same count, order and <c>Add</c> methods as <paramref name="original"/>'s.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="newExpression"/> creates another type than <paramref name="original"/>.</exception>
    private static ListInitExpression RebuildListInitExpression(ListInitExpression original, NewExpression newExpression, ElementInit[] initializers)
    {
        if (ReferenceEquals(newExpression, original.NewExpression) && ElementInitsUnchanged(original.Initializers, initializers)) return original;

        EnsureSameCreatedType(original, original.NewExpression, newExpression);
        return Expression.ListInit(newExpression, initializers);
    }

    /// <summary>
    /// Rejects a creation that no longer builds the type of the initialization it belongs to (ETC R3, C-02): the members
    /// and <c>Add</c> methods of the bindings and initializers belong to that type.
    /// </summary>
    /// <param name="node">The initialization being rebuilt.</param>
    /// <param name="original">Its original creation.</param>
    /// <param name="replacement">The creation supplied for the rebuild.</param>
    /// <exception cref="ArgumentException"><paramref name="replacement"/> creates another type than <paramref name="original"/>.</exception>
    private static void EnsureSameCreatedType(Expression node, NewExpression original, NewExpression replacement)
    {
        if (replacement.Type != original.Type)
        {
            throw new ArgumentException(
                $"A '{node.NodeType}' expression creates a '{original.Type}', but the supplied creation builds a '{replacement.Type}'.",
                nameof(replacement));
        }
    }

    /// <summary>Rebuilds a <see cref="MemberAssignment"/> with the same member (ETC R3); the binding itself is returned when the value is unchanged.</summary>
    /// <param name="original">The binding being rebuilt.</param>
    /// <param name="value">The assigned value; the framework factory rejects a value whose type cannot be assigned to the member.</param>
    /// <returns>The rebuilt binding, or <paramref name="original"/>.</returns>
    private static MemberAssignment RebuildMemberAssignment(MemberAssignment original, Expression value)
        => ReferenceEquals(value, original.Expression) ? original : Expression.Bind(original.Member, value);

    /// <summary>Rebuilds a <see cref="MemberMemberBinding"/> with the same member (ETC R3); the binding itself is returned when no nested binding changed.</summary>
    /// <param name="original">The binding being rebuilt.</param>
    /// <param name="bindings">The nested bindings, of the same count and order.</param>
    /// <returns>The rebuilt binding, or <paramref name="original"/>.</returns>
    private static MemberMemberBinding RebuildMemberMemberBinding(MemberMemberBinding original, MemberBinding[] bindings)
        => BindingsUnchanged(original.Bindings, bindings) ? original : Expression.MemberBind(original.Member, bindings);

    /// <summary>Rebuilds a <see cref="MemberListBinding"/> with the same member (ETC R3); the binding itself is returned when no initializer changed.</summary>
    /// <param name="original">The binding being rebuilt.</param>
    /// <param name="initializers">The initializers, of the same count, order and <c>Add</c> methods.</param>
    /// <returns>The rebuilt binding, or <paramref name="original"/>.</returns>
    private static MemberListBinding RebuildMemberListBinding(MemberListBinding original, ElementInit[] initializers)
        => ElementInitsUnchanged(original.Initializers, initializers) ? original : Expression.ListBind(original.Member, initializers);

    /// <summary>Rebuilds an <see cref="ElementInit"/> with its exact <see cref="ElementInit.AddMethod"/> (ETC R3); the initializer itself is returned when no argument changed.</summary>
    /// <param name="original">The initializer being rebuilt.</param>
    /// <param name="arguments">The arguments, of the same count.</param>
    /// <returns>The rebuilt initializer, or <paramref name="original"/>.</returns>
    private static ElementInit RebuildElementInit(ElementInit original, Expression[] arguments)
        => ChildrenUnchanged(original.Arguments, arguments) ? original : Expression.ElementInit(original.AddMethod, arguments);

    /// <summary>
    /// Rebuilds an <see cref="IndexExpression"/> on a (prepared) receiver and arguments (ETC R3): through the same
    /// <see cref="IndexExpression.Indexer"/>, or as an array access when it has none. The node itself is returned when nothing
    /// changed. The result is writable exactly when the original was (same indexer, or an array element).
    /// </summary>
    /// <param name="original">The index access being rebuilt.</param>
    /// <param name="receiver">The receiver, <see langword="null"/> exactly when <paramref name="original"/> has none.</param>
    /// <param name="arguments">The index arguments, of the same count.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/>.</returns>
    /// <exception cref="ArgumentException">The rebuilt access has another type than <paramref name="original"/> (an array receiver of another element type).</exception>
    private static IndexExpression RebuildIndexExpression(IndexExpression original, Expression? receiver, Expression[] arguments)
    {
        if (ReferenceEquals(receiver, original.Object) && ChildrenUnchanged(original.Arguments, arguments)) return original;

        IndexExpression rebuilt = original.Indexer is null
            ? Expression.ArrayAccess(receiver!, arguments)
            : Expression.Property(receiver, original.Indexer, arguments);
        if (rebuilt.Type != original.Type)
        {
            throw new ArgumentException(
                $"An 'Index' expression of type '{original.Type}' would be rebuilt with type '{rebuilt.Type}'.",
                nameof(receiver));
        }

        return rebuilt;
    }

    /// <summary>
    /// Rebuilds a <see cref="MemberInitExpression"/> from its positional children (ETC R3), laid out as described by
    /// <see cref="MemberInitChildCount"/>.
    /// </summary>
    /// <param name="original">The member initialization being copied.</param>
    /// <param name="children">The positional children.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when no child changed).</returns>
    /// <exception cref="ArgumentException">The list length does not match, or the first child is not a <see cref="NewExpression"/> of the same type.</exception>
    private static Expression CopyMemberInitExpression(MemberInitExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, MemberInitChildCount(original))) return original;

        NewExpression newExpression = CreationChild(original, children);
        int next = 1;
        MemberBinding[] bindings = CopyBindings(original.Bindings, children, ref next);
        return RebuildMemberInitExpression(original, newExpression, bindings);
    }

    /// <summary>
    /// Rebuilds a <see cref="ListInitExpression"/> from its positional children (ETC R3), laid out as described by
    /// <see cref="ListInitChildCount"/>; every initializer keeps its <c>Add</c> method.
    /// </summary>
    /// <param name="original">The list initialization being copied.</param>
    /// <param name="children">The positional children.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when no child changed).</returns>
    /// <exception cref="ArgumentException">The list length does not match, or the first child is not a <see cref="NewExpression"/> of the same type.</exception>
    private static Expression CopyListInitExpression(ListInitExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, ListInitChildCount(original))) return original;

        NewExpression newExpression = CreationChild(original, children);
        int next = 1;
        ElementInit[] initializers = CopyElementInits(original.Initializers, children, ref next);
        return RebuildListInitExpression(original, newExpression, initializers);
    }

    /// <summary>
    /// Rebuilds an <see cref="IndexExpression"/> from its positional children (ETC R3): the receiver when the access has one,
    /// then the index arguments.
    /// </summary>
    /// <param name="original">The index access being copied.</param>
    /// <param name="children">The positional children.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when no child changed).</returns>
    /// <exception cref="ArgumentException">The list length does not match, or the rebuilt access would change type.</exception>
    private static Expression CopyIndexExpression(IndexExpression original, Expression[] children)
    {
        int offset = original.Object is null ? 0 : 1;
        if (KeepsUntraversedNode(original, children, offset + original.Arguments.Count)) return original;

        Expression? receiver = original.Object is null ? null : children[0];
        var arguments = new Expression[original.Arguments.Count];
        Array.Copy(children, offset, arguments, 0, arguments.Length);
        return RebuildIndexExpression(original, receiver, arguments);
    }

    /// <summary>
    /// Rebuilds a <see cref="LambdaExpression"/> from its positional children (ETC R4, C-02 completed). The children of a lambda
    /// are its parameter declarations, in order: exactly the list <see cref="PrepareLambda"/> passes to the rules and to
    /// <see cref="FinalizeExpression"/>. The body is not a child (<see cref="PrepareLambda"/> transforms it separately through
    /// <see cref="TransformCore(Expression)"/>), so it is always taken from <paramref name="original"/>.
    /// </summary>
    /// <param name="original">The lambda being copied (in a finalizer, the lambda already rebuilt by <see cref="PrepareLambda"/>).</param>
    /// <param name="children">The positional children: the declarations.</param>
    /// <returns>
    /// <paramref name="original"/> for an empty list or when every child is the declaration it already has; otherwise the lambda
    /// alpha-renamed to the supplied declarations: every bound occurrence of a declaration follows it (capture-avoiding, through
    /// the substitution of <see cref="ReplaceArgumentsCore"/>), and the delegate type, name and tail-call flag are kept.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// The list length differs from the number of declarations; a child is not a <see cref="ParameterExpression"/>, or differs
    /// from its declaration by type or <see cref="ParameterExpression.IsByRef"/>; two children are the same parameter; a new
    /// declaration occurs free in the body (it would capture it); or an old declaration still occurs after renaming (it is read
    /// inside a quoted expression or an extension node, which the substitution never enters).
    /// </exception>
    private static Expression CopyLambdaExpression(LambdaExpression original, Expression[] children)
    {
        ReadOnlyCollection<ParameterExpression> declarations = original.Parameters;
        if (KeepsUntraversedNode(original, children, declarations.Count)) return original;

        ParameterExpression[]? renamed = null;
        for (int i = 0; i < children.Length; i++)
        {
            ParameterExpression declaration = declarations[i];
            if (children[i] is not ParameterExpression parameter)
            {
                throw new ArgumentException(
                    $"Position {i} of a 'Lambda' expression is a parameter declaration and must stay a ParameterExpression, not '{ExpressionOpacity.Describe(children[i])}'.",
                    nameof(children));
            }

            if (parameter.Type != declaration.Type || parameter.IsByRef != declaration.IsByRef)
            {
                throw new ArgumentException(
                    $"Position {i} of a 'Lambda' expression declares a '{declaration.Type}' parameter (by reference: {declaration.IsByRef}), not a '{parameter.Type}' one (by reference: {parameter.IsByRef}).",
                    nameof(children));
            }

            if (!ReferenceEquals(parameter, declaration)) (renamed ??= [.. declarations])[i] = parameter;
        }

        if (renamed is null) return original;

        for (int i = 0; i < renamed.Length; i++)
        {
            for (int j = i + 1; j < renamed.Length; j++)
            {
                if (ReferenceEquals(renamed[i], renamed[j]))
                {
                    throw new ArgumentException($"Positions {i} and {j} of a 'Lambda' expression declare the same parameter.", nameof(children));
                }
            }
        }

        // The walks below count structural visits: they join the running operation, or run inside an internal one.
        return ExpressionResourceBudget.RunInternal((Original: original, Renamed: renamed), static state => RenameLambda(state.Original, state.Renamed));
    }

    /// <summary>
    /// Alpha-renames the declarations of <paramref name="original"/> to <paramref name="renamed"/> (ETC R4): checks that no new
    /// declaration occurs free in the body, substitutes every free occurrence of the old declarations in the body (simultaneously,
    /// capture-avoiding), then checks that no old declaration that is not kept still occurs.
    /// </summary>
    /// <param name="original">The lambda.</param>
    /// <param name="renamed">The new declarations, validated by <see cref="CopyLambdaExpression"/>.</param>
    /// <returns>The renamed lambda, with the same delegate type, name and tail-call flag.</returns>
    /// <exception cref="ArgumentException">The renaming would capture a free variable, or cannot reach every occurrence.</exception>
    private static LambdaExpression RenameLambda(LambdaExpression original, ParameterExpression[] renamed)
    {
        ReadOnlyCollection<ParameterExpression> declarations = original.Parameters;
        FreeVariables sourceVariables = FreeVariables.Of(original.Body);
        foreach (ParameterExpression parameter in renamed)
        {
            if (IndexOfParameter(declarations, parameter) < 0 && sourceVariables.Mentions(parameter))
            {
                throw new ArgumentException(
                    $"The parameter '{parameter.Name}' may occur free in the body of the 'Lambda' expression: declaring it would capture it.",
                    nameof(renamed));
            }
        }

        Expression body = Substitute(original.Body, declarations, renamed, null);
        FreeVariables renamedVariables = FreeVariables.Of(body);
        foreach (ParameterExpression declaration in declarations)
        {
            if (Array.IndexOf(renamed, declaration) < 0 && renamedVariables.Mentions(declaration))
            {
                throw new ArgumentException(
                    $"The parameter '{declaration.Name}' cannot be renamed: it is read inside a quoted expression or an extension node, which substitution never enters.",
                    nameof(renamed));
            }
        }

        return Expression.Lambda(original.Type, body, original.Name, original.TailCall, renamed);
    }

    /// <summary>
    /// The C-02 contract of an extension node (ETC R4): its children are unknown to the engine (reading them would call
    /// <c>VisitChildren</c> or <c>Reduce</c>, user code), so an empty list keeps the node and any other list is refused, without
    /// reading any member of the node.
    /// </summary>
    /// <param name="original">The extension node.</param>
    /// <param name="children">The supplied children.</param>
    /// <returns><paramref name="original"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="children"/> is not empty.</exception>
    private static Expression CopyOpaqueExpression(Expression original, Expression[] children)
    {
        if (children.Length == 0) return original;

        throw new ArgumentException(
            $"An {ExpressionOpacity.Describe(original)} expression has no child the engine can replace, but {children.Length} were supplied.",
            nameof(children));
    }

    /// <summary>
    /// Rebuilds a <see cref="DynamicExpression"/> on <paramref name="arguments"/> (ETC R4) through
    /// <see cref="DynamicExpression.Update"/>: the same <see cref="DynamicExpression.Binder"/> instance and the exact
    /// <see cref="DynamicExpression.DelegateType"/> are kept (the framework factory validates each argument against the
    /// delegate's parameter types), and the node itself is returned when every argument is the instance it already holds.
    /// The binder is never invoked and no call site is created.
    /// </summary>
    /// <param name="original">The dynamic operation being rebuilt.</param>
    /// <param name="arguments">Its (prepared or substituted) arguments, one per argument of <paramref name="original"/>.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> when no argument changed.</returns>
    /// <exception cref="ArgumentException">An argument does not fit the delegate type (raised by the framework factory).</exception>
    private static DynamicExpression RebuildDynamicExpression(DynamicExpression original, Expression[] arguments)
        => original.Update(arguments);

    /// <summary>
    /// Rebuilds a <see cref="DynamicExpression"/> from its positional children (ETC R4, C-02): the arguments, in order. The
    /// binder and the delegate type are taken from <paramref name="original"/>, never inferred from the arguments.
    /// </summary>
    /// <param name="original">The dynamic operation being copied.</param>
    /// <param name="children">The positional children.</param>
    /// <returns>The rebuilt node, or <paramref name="original"/> (see <see cref="KeepsUntraversedNode"/>; also when no child changed).</returns>
    /// <exception cref="ArgumentException">The list length does not match, or an argument does not fit the delegate type.</exception>
    private static Expression CopyDynamicExpression(DynamicExpression original, Expression[] children)
    {
        if (KeepsUntraversedNode(original, children, original.Arguments.Count)) return original;

        return RebuildDynamicExpression(original, children);
    }

    /// <summary>Reads the creation of an initialization from the first positional child (ETC R3).</summary>
    /// <param name="original">The initialization being copied.</param>
    /// <param name="children">The positional children, of the expected length.</param>
    /// <returns>The creation.</returns>
    /// <exception cref="ArgumentException">The first child is not a <see cref="NewExpression"/>.</exception>
    private static NewExpression CreationChild(Expression original, Expression[] children)
        => children[0] as NewExpression
            ?? throw new ArgumentException(
                $"The first sub-expression of a '{original.NodeType}' expression must be a NewExpression, not '{ExpressionOpacity.Describe(children[0])}'.",
                nameof(children));

    /// <summary>Rebuilds bindings from the positional children of an initialization (ETC R3), in declaration order.</summary>
    /// <param name="bindings">The original bindings, whose members and kinds are kept.</param>
    /// <param name="children">The positional children.</param>
    /// <param name="next">The next position to read, advanced in place.</param>
    /// <returns>The rebuilt bindings.</returns>
    private static MemberBinding[] CopyBindings(ReadOnlyCollection<MemberBinding> bindings, Expression[] children, ref int next)
    {
        // Nested member bindings recurse outside any budgeted dispatcher (CopyExpression is static): check the stack here.
        ExpressionResourceBudget.EnsureStack();
        var copied = new MemberBinding[bindings.Count];
        for (int i = 0; i < copied.Length; i++)
        {
            copied[i] = bindings[i] switch
            {
                MemberAssignment assignment => RebuildMemberAssignment(assignment, children[next++]),
                MemberMemberBinding memberBinding => RebuildMemberMemberBinding(memberBinding, CopyBindings(memberBinding.Bindings, children, ref next)),
                MemberListBinding listBinding => RebuildMemberListBinding(listBinding, CopyElementInits(listBinding.Initializers, children, ref next)),
                _ => throw UnsupportedBinding(bindings[i]),
            };
        }

        return copied;
    }

    /// <summary>Rebuilds initializers from the positional children of an initialization (ETC R3), keeping each <c>Add</c> method.</summary>
    /// <param name="initializers">The original initializers.</param>
    /// <param name="children">The positional children.</param>
    /// <param name="next">The next position to read, advanced in place.</param>
    /// <returns>The rebuilt initializers.</returns>
    private static ElementInit[] CopyElementInits(ReadOnlyCollection<ElementInit> initializers, Expression[] children, ref int next)
    {
        var copied = new ElementInit[initializers.Count];
        for (int i = 0; i < copied.Length; i++)
        {
            ElementInit initializer = initializers[i];
            var arguments = new Expression[initializer.Arguments.Count];
            Array.Copy(children, next, arguments, 0, arguments.Length);
            next += arguments.Length;
            copied[i] = RebuildElementInit(initializer, arguments);
        }

        return copied;
    }

    /// <summary>Whether every binding of <paramref name="bindings"/> is the instance <paramref name="original"/> holds at the same position.</summary>
    /// <param name="original">The original bindings.</param>
    /// <param name="bindings">The bindings, of the same count.</param>
    /// <returns><see langword="true"/> if no binding changed.</returns>
    private static bool BindingsUnchanged(ReadOnlyCollection<MemberBinding> original, MemberBinding[] bindings)
    {
        for (int i = 0; i < bindings.Length; i++)
        {
            if (!ReferenceEquals(original[i], bindings[i])) return false;
        }

        return true;
    }

    /// <summary>Whether every initializer of <paramref name="initializers"/> is the instance <paramref name="original"/> holds at the same position.</summary>
    /// <param name="original">The original initializers.</param>
    /// <param name="initializers">The initializers, of the same count.</param>
    /// <returns><see langword="true"/> if no initializer changed.</returns>
    private static bool ElementInitsUnchanged(ReadOnlyCollection<ElementInit> original, ElementInit[] initializers)
    {
        for (int i = 0; i < initializers.Length; i++)
        {
            if (!ReferenceEquals(original[i], initializers[i])) return false;
        }

        return true;
    }

    /// <summary>Whether every variable of <paramref name="variables"/> is the instance <paramref name="original"/> holds at the same position.</summary>
    /// <param name="original">The original variables.</param>
    /// <param name="variables">The variables, of the same count.</param>
    /// <returns><see langword="true"/> if no variable changed.</returns>
    private static bool VariablesUnchanged(ReadOnlyCollection<ParameterExpression> original, ParameterExpression[] variables)
    {
        for (int i = 0; i < variables.Length; i++)
        {
            if (!ReferenceEquals(original[i], variables[i])) return false;
        }

        return true;
    }

    /// <summary>
    /// Checks whether the given expression matches the type specified by <paramref name="parameter"/>,
    /// and if it carries its own <see cref="ExpressionSignatureAttribute"/>-derived constraint, verifies
    /// that as well.
    /// </summary>
    /// <param name="e">The expression to validate.</param>
    /// <param name="parameter">The precomputed parameter metadata to validate against.</param>
    /// <returns>True if <paramref name="e"/> is valid for the parameter; otherwise false.</returns>
    private static bool CheckParameter(Expression e, TransformParameter parameter)
    {
        // Check if the expression type is compatible with the parameter
        if (!parameter.ParameterType.IsAssignableFrom(e.GetType()))
            return false;

        // If the parameter has its own known-safe ExpressionSignatureAttribute, ensure it matches
        // using the cached instance. ETC R4: an extension node never satisfies a node-type constraint, so its virtual
        // NodeType (read by Match) is never consulted. A parameter typed with a framework node class already excluded it
        // above, so the hot rule parameters (ConstantExpression, BinaryExpression...) skip the opacity test.
        if (parameter.Signature is not null)
            return (parameter.ExcludesOpaqueNodes || !ExpressionOpacity.IsOpaque(e)) && parameter.Signature.Match(e);

        // A custom/third-party attribute type: re-fetch (and therefore re-construct) a fresh instance
        // on every check, exactly like the pre-indexing implementation always did, since such an
        // attribute could legally be stateful (see TransformParameter.UncachedSignatureParameter).
        if (parameter.UncachedSignatureParameter is not null)
        {
            ExpressionSignatureAttribute? signature = parameter.UncachedSignatureParameter
                .GetCustomAttributes<ExpressionSignatureAttribute>()
                .FirstOrDefault();
            return signature is null || (!ExpressionOpacity.IsOpaque(e) && signature.Match(e));
        }

        // No signature attribute at all.
        return true;
    }
}

/// <summary>
/// Marks a method or parameter as having a signature requirement for a certain <see cref="ExpressionType"/>.
/// When used on a method, the method is considered for transformation if its attribute matches the current node type.
/// When used on a parameter, it further restricts which sub-expressions are permissible.
/// </summary>
/// <remarks>
/// The three <see cref="Match"/> overrides shipped in this file (<see cref="ExpressionCallSignatureAttribute"/>,
/// <see cref="ConstantNumericAttribute"/>, <see cref="ReturnTypeAttribute"/>) only ever return
/// <see langword="true"/> for expressions whose <see cref="Expression.NodeType"/> equals
/// <see cref="ExpressionType"/> (or for any node when <see cref="ExpressionType"/> is the wildcard sentinel
/// <c>-1</c>). A custom subclass is free to override <see cref="Match"/> with a broader or otherwise
/// different node-type semantics than <see cref="ExpressionType"/> declares — nothing here prevents that.
/// <see cref="ExpressionTransformer"/> buckets a method-level rule by its declared <see cref="ExpressionType"/>
/// only when the attribute's runtime type is one of the four listed above; a rule whose attribute is any
/// other (custom/third-party) type is conservatively kept a dispatch candidate for every node type, since
/// its <see cref="Match"/> override might accept node types other than the declared one. This preserves the
/// pre-indexing behavior (evaluate every annotated rule's <see cref="Match"/> for every node) for custom
/// attribute types, at the cost of the per-node-type filtering the four shipped types benefit from.
/// </remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Parameter, AllowMultiple = false, Inherited = true)]
public class ExpressionSignatureAttribute : Attribute
{
    /// <summary>
    /// Gets the <see cref="ExpressionType"/> that this signature attribute matches. If set to -1,
    /// any <see cref="ExpressionType"/> is permitted.
    /// </summary>
    public ExpressionType ExpressionType { get; }

    /// <summary>
    /// Creates a new instance of <see cref="ExpressionSignatureAttribute"/> for a specific
    /// <see cref="ExpressionType"/>.
    /// </summary>
    /// <param name="expressionType">The node type to match, or -1 for any.</param>
    public ExpressionSignatureAttribute(ExpressionType expressionType)
    {
        ExpressionType = expressionType;
    }

    /// <summary>
    /// Indicates whether the given expression matches the requirements of this attribute.
    /// The default implementation checks <see cref="ExpressionType"/> or allows any if set to -1.
    /// </summary>
    /// <param name="e">The expression to match.</param>
    /// <returns>True if it matches; otherwise false.</returns>
    /// <remarks>
    /// This base implementation never matches a node type other than <see cref="ExpressionType"/> (or
    /// every type, for the wildcard sentinel <c>-1</c>) — see the class-level
    /// <see cref="ExpressionSignatureAttribute"/> remarks for how a subclass overriding this to widen
    /// that set is handled by <see cref="ExpressionTransformer"/>.
    /// </remarks>
    public virtual bool Match(Expression e)
    {
        return ExpressionType == (ExpressionType)(-1) || e.NodeType == ExpressionType;
    }
}

/// <summary>
/// Marks a method as matching only method-call expressions that invoke a specific function name
/// on a specific type. This is a specialized <see cref="ExpressionSignatureAttribute"/> for calls.
/// </summary>
public class ExpressionCallSignatureAttribute : ExpressionSignatureAttribute
{
    /// <summary>
    /// Gets the declaring type(s) that should match the method call.
    /// </summary>
    /// <remarks>
    /// This array reference is never reassigned after construction, but — like any get-only array
    /// property — its elements are not protected from external mutation. Nothing in this codebase
    /// mutates it after construction.
    /// </remarks>
    public Type[] Types { get; }

    /// <summary>
    /// Gets the method name that should match the call.
    /// </summary>
    public string FunctionName { get; }

    /// <summary>
    /// Creates a new instance of <see cref="ExpressionCallSignatureAttribute"/> for calls
    /// to <paramref name="type"/>.<paramref name="functionName"/>.
    /// </summary>
    /// <param name="type">The declaring type of the target method.</param>
    /// <param name="functionName">The name of the method to match.</param>
    public ExpressionCallSignatureAttribute(Type type, string functionName)
        : base(ExpressionType.Call)
    {
        Types = [type];
        FunctionName = functionName;
    }

    /// <summary>
    /// Creates a new instance of <see cref="ExpressionCallSignatureAttribute"/> for calls
    /// to <paramref name="types"/>.<paramref name="functionName"/>.
    /// </summary>
    /// <param name="types">One or more declaring types of the target method.</param>
    /// <param name="functionName">The name of the method to match.</param>
    public ExpressionCallSignatureAttribute(Type[] types, string functionName)
        : base(ExpressionType.Call)
    {
        Types = types;
        FunctionName = functionName;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Evaluates the declaring-type constraint(s) in <see cref="Types"/> BEFORE the method-name
    /// comparison, and stops at the first matching type — exactly mirroring the historical
    /// <c>Types.Any(ec.Method.DeclaringType.IsDefinedBy)</c> traversal this indexed loop replaces.
    /// This ordering is observable: a null element in <see cref="Types"/> still throws (via
    /// <see cref="TypeEx.IsDefinedBy"/>'s own null-guard) even when <see cref="FunctionName"/> would
    /// not have matched the call. <see cref="Types"/> itself is read on every call rather than
    /// snapshotted, so external mutation of its elements remains observable, matching the historical
    /// behavior of reading the live array through <c>Enumerable.Any</c>. A null <see cref="Types"/>
    /// array raises the same <see cref="ArgumentNullException"/> (<c>ParamName</c> <c>"source"</c>)
    /// that <c>Enumerable.Any</c>'s own null-source guard used to raise, rather than letting the loop
    /// fail with an unrelated <see cref="NullReferenceException"/> on <c>types.Length</c>.
    /// <para>
    /// S5 A-10: a call whose method is not a runtime reflection object (a user subclass of
    /// <see cref="System.Reflection.MethodInfo"/>) never matches, and none of its members is read: its
    /// <c>DeclaringType</c> and <c>Name</c> are user code and could impersonate any function, so a rule
    /// would replace a user call by the function it imitates.
    /// </para>
    /// </remarks>
    public override bool Match(Expression e)
    {
        if (e is not MethodCallExpression ec) return false;

        Type[] types = Types;
        if (types is null) throw new ArgumentNullException("source");
        if (!ExpressionReflectionProvenance.IsRuntime(ec.Method)) return false;

        Type? declaringType = ec.Method.DeclaringType;
        for (int i = 0; i < types.Length; i++)
        {
            if (declaringType!.IsDefinedBy(types[i]))
            {
                return ec.Method.Name == FunctionName;
            }
        }

        return false;
    }
}

/// <summary>
/// A specialized attribute that indicates the expected parameter is a <see cref="ConstantExpression"/>
/// holding a numeric value, optionally restricted to a specific set of allowed numeric values.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = true)]
public class ConstantNumericAttribute : ExpressionSignatureAttribute
{
    /// <summary>
    /// The allowed numeric values, if any. If null, any numeric constant is allowed.
    /// </summary>
    public IReadOnlyList<double>? Values { get; }

    /// <summary>
    /// Creates a new instance allowing any numeric constant.
    /// </summary>
    public ConstantNumericAttribute()
        : base(ExpressionType.Constant)
    {
        Values = null;
    }

    /// <summary>
    /// Creates a new instance allowing only the specified numeric values.
    /// </summary>
    /// <param name="values">The allowed numeric values.</param>
    public ConstantNumericAttribute(params double[] values)
        : base(ExpressionType.Constant)
    {
        Values = values.ToImmutableArray();
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>Convert.ToDouble(cc.Value)</c> is deliberately re-evaluated for each candidate in
    /// <see cref="Values"/> rather than hoisted out of the loop: <see cref="NumberUtils.IsNumeric(object)"/>
    /// accepts any runtime type implementing <c>INumber&lt;TSelf&gt;</c>, not just CLR primitives, so a
    /// third-party numeric type's conversion could in principle have observable per-call side effects.
    /// This mirrors the historical per-element <c>Convert.ToDouble</c> call inside
    /// <c>Values.Any(v => v == Convert.ToDouble(cc.Value))</c>.
    /// A numeric value that does not implement <see cref="IConvertible"/> (for example
    /// <see cref="System.Numerics.BigInteger"/>) cannot equal any of <see cref="Values"/>: <c>Convert.ToDouble</c>
    /// would only throw <see cref="InvalidCastException"/> for it, so the match fails instead (S5 P11), without
    /// running any of that type's code.
    /// </remarks>
    public override bool Match(Expression e)
    {
        if (e is not ConstantExpression cc) return false;
        if (!NumberUtils.IsNumeric(cc.Value)) return false;

        // If no specific allowed values, any numeric constant is fine
        IReadOnlyList<double>? values = Values;
        if (values is null) return true;
        if (cc.Value is not IConvertible) return false;

        // Otherwise, ensure the constant's value is among the specified set
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] == Convert.ToDouble(cc.Value))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// A specialized attribute that indicates the matched expression's return type
/// must be assignable to a specified type. Useful for restricting the
/// type of an operand beyond its <see cref="ExpressionType"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = true)]
public class ReturnTypeAttribute : ExpressionSignatureAttribute
{
    /// <summary>
    /// Gets the required return type (or interface) for the matched expression.
    /// </summary>
    public Type ReturnType { get; }

    /// <summary>
    /// Creates an attribute requiring the expression type to be assignable to <paramref name="returnType"/>.
    /// </summary>
    /// <param name="returnType">The required return type or base class.</param>
    public ReturnTypeAttribute(Type returnType)
        : base((ExpressionType)(-1))
    {
        ReturnType = returnType;
    }

    /// <inheritdoc />
    public override bool Match(Expression e)
    {
        return ReturnType.IsAssignableFrom(e.Type);
    }
}
