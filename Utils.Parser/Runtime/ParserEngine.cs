using Utils.Parser.Model;
using Utils.Parser.Diagnostics;
using Utils.Parser.Source;

namespace Utils.Parser.Runtime;

/// <summary>
/// Builds a parse tree from a flat token list using the rules in a
/// <see cref="ParserDefinition"/>.
/// This engine is the runtime authority for token consumption, diagnostics, parse-tree
/// construction, and final parse outcomes.
/// <para>
/// The engine is a recursive-descent parser with full backtracking.
/// It tries each alternative in priority order and rolls back the token position plus
/// configured parser execution state on parser attempt-boundary failure.
/// Left-recursive rules are handled by a cycle-detection stack that returns <c>null</c>
/// when the same rule is re-entered at the same token position.
/// </para>
/// <para>
/// Additional runtime guards stop repeated parser-state exploration and non-progressive
/// iterations in quantifiers and left-recursive extensions. Backtracking remains active
/// in this implementation and may be revisited in a future PR.
/// </para>
/// <para>
/// Semantic predicates (<see cref="ValidatingPredicate"/>, <see cref="GatingPredicate"/>)
/// and embedded actions (<see cref="EmbeddedAction"/>) are controlled by the configured
/// <see cref="ParserRuntimeFeaturePolicy"/>.
/// The default policy preserves conservative behavior:
/// semantic predicates return <see cref="SemanticPredicateEvaluationStatus.NotEvaluated"/>
/// and parser actions return <see cref="ParserActionExecutionOutcome.NotExecuted()"/>.
/// Custom injected policies may reject alternatives and may execute action handlers,
/// which can influence parse outcomes.
/// </para>
/// <para>
/// Scheduling and metadata components do not own parse decisions:
/// continuation descriptors are descriptive only, shared-prefix plans are informational only,
/// and neither metadata pipeline executes runtime continuations.
/// </para>
/// </summary>
/// <remarks>
/// This class is not thread-safe: the recursion frames, the state registry and the look-ahead cache belong to the
/// engine and are reset by every parse. Each concurrent parse must use a separate <see cref="ParserEngine"/> instance;
/// <see cref="CompiledGrammar"/> does so for every call.
/// </remarks>
public sealed class ParserEngine
{
    /// <summary>
    /// Parser definition that provides grammar rules, root rule, and runtime metadata.
    /// </summary>
    private readonly ParserDefinition _definition;

    /// <summary>
    /// Active recursion-guard frame set used to prevent re-entering the same rule at the same input position.
    /// </summary>
    private readonly HashSet<ParserFrameKey> _activeRuleFrames = new();

    /// <summary>
    /// Indicates whether parser token/literal matching is performed using case-insensitive comparison.
    /// </summary>
    private readonly bool _caseInsensitive;

    /// <summary>
    /// Registry for visited states and reusable per-invocation parse outcomes.
    /// </summary>
    private readonly ParserStateRegistry _stateRegistry = new();

    /// <summary>
    /// Sequential alternative-orchestration component used for local branch scheduling.
    /// </summary>
    private readonly AlternativeScheduler _alternativeScheduler;
    /// <summary>
    /// Look-ahead cache scoped to a single parse execution.
    /// Stored entries are advisory probe metadata and do not alter engine-owned parse authority
    /// or trailing-token final validation.
    /// </summary>
    private readonly ParserLookaheadCache _lookaheadCache = new();

    /// <summary>
    /// Local alternative-execution coordinator used by scheduling flow.
    /// </summary>
    private readonly ScheduledAlternativeExecutor _scheduledAlternativeExecutor;
    private readonly ParserLookaheadProbe _lookaheadProbe = new();
    private readonly SchedulingPreparation _schedulingPreparation;

    /// <summary>
    /// Policy component used to evaluate semantic predicates under runtime feature constraints.
    /// </summary>
    private readonly ISemanticPredicateEvaluator _semanticPredicateEvaluator;

    /// <summary>
    /// Policy component used to handle parser embedded actions under runtime feature constraints.
    /// </summary>
    private readonly IParserActionExecutor _parserActionExecutor;

    /// <summary>
    /// Policy component that captures and restores opaque parser execution state around parser backtracking attempt boundaries.
    /// </summary>
    private readonly IParserExecutionStateManager _executionStateManager;

    /// <summary>
    /// Policy component that executes rule lifecycle hooks (<c>@init</c> and <c>@after</c>) for parser rules.
    /// </summary>
    private readonly IParserRuleLifecycleExecutor _ruleLifecycleExecutor;

    /// <summary>
    /// Policy component that creates passive parser rule invocation frames for future metadata execution support.
    /// </summary>
    private readonly IParserRuleInvocationFrameManager _ruleInvocationFrameManager;

    /// <summary>
    /// Policy component invoked explicitly before and after parser rule calls.
    /// </summary>
    private readonly IParserRuleCallExecutionPolicy _ruleCallExecutionPolicy;

    /// <summary>
    /// Resource limits applied to every parse operation of this engine.
    /// </summary>
    private readonly ParserResourceLimits _resourceLimits;

    /// <summary>
    /// Initializes a parser engine with the conservative default runtime feature policy.
    /// </summary>
    /// <param name="definition">Resolved parser definition.</param>
    public ParserEngine(ParserDefinition definition)
        : this(definition, ParserRuntimeFeaturePolicy.Default)
    {
    }

    /// <summary>
    /// Initializes a parser engine with an explicit runtime feature policy and <see cref="ParserResourceLimits.Default"/>.
    /// </summary>
    /// <param name="definition">Resolved parser definition.</param>
    /// <param name="runtimeFeaturePolicy">Runtime feature policy for optional parser behavior.</param>
    public ParserEngine(ParserDefinition definition, ParserRuntimeFeaturePolicy runtimeFeaturePolicy)
        : this(definition, runtimeFeaturePolicy, ParserResourceLimits.Default)
    {
    }

    /// <summary>
    /// Initializes a parser engine with an explicit runtime feature policy and explicit resource limits.
    /// </summary>
    /// <param name="definition">Resolved parser definition.</param>
    /// <param name="runtimeFeaturePolicy">Runtime feature policy for optional parser behavior.</param>
    /// <param name="resourceLimits">Limits applied to each parse operation; every operation owns a private budget.</param>
    public ParserEngine(ParserDefinition definition, ParserRuntimeFeaturePolicy runtimeFeaturePolicy, ParserResourceLimits resourceLimits)
        : this(Prepare(definition, resourceLimits), runtimeFeaturePolicy, resourceLimits)
    {
    }

    /// <summary>
    /// Initializes a parser engine over grammar-invariant scheduling data prepared once and shared with other engines of
    /// the same definition. The new engine owns its mutable per-parse state (recursion frames, state registry, memo and
    /// look-ahead cache).
    /// </summary>
    /// <param name="preparation">The shared, immutable parser preparation.</param>
    /// <param name="runtimeFeaturePolicy">Runtime feature policy for optional parser behavior.</param>
    /// <param name="resourceLimits">Limits applied to each parse operation.</param>
    internal ParserEngine(Preparation preparation, ParserRuntimeFeaturePolicy runtimeFeaturePolicy, ParserResourceLimits resourceLimits)
    {
        _resourceLimits = resourceLimits ?? throw new ArgumentNullException(nameof(resourceLimits));
        _definition = preparation.Definition;
        var effectivePolicy = runtimeFeaturePolicy ?? throw new ArgumentNullException(nameof(runtimeFeaturePolicy));
        _semanticPredicateEvaluator = effectivePolicy.SemanticPredicateEvaluator ?? throw new ArgumentNullException(nameof(runtimeFeaturePolicy));
        _parserActionExecutor = effectivePolicy.ParserActionExecutor ?? throw new ArgumentNullException(nameof(runtimeFeaturePolicy));
        _executionStateManager = effectivePolicy.ExecutionStateManager ?? throw new ArgumentNullException(nameof(runtimeFeaturePolicy));
        _ruleLifecycleExecutor = effectivePolicy.RuleLifecycleExecutor ?? throw new ArgumentNullException(nameof(runtimeFeaturePolicy));
        _ruleInvocationFrameManager = effectivePolicy.RuleInvocationFrameManager ?? throw new ArgumentNullException(nameof(runtimeFeaturePolicy));
        _ruleCallExecutionPolicy = effectivePolicy.RuleCallExecutionPolicy ?? throw new ArgumentNullException(nameof(runtimeFeaturePolicy));
        _caseInsensitive = IsCaseInsensitive(_definition);
        _alternativeScheduler = new AlternativeScheduler(effectivePolicy.RuntimeObserver);
        _scheduledAlternativeExecutor = new ScheduledAlternativeExecutor(_stateRegistry, _lookaheadCache, _lookaheadProbe);
        _resolveRule = ResolveRule;
        _captureAttempt = CaptureAttempt;
        _restoreAttempt = RestoreAttempt;
        _schedulingPreparation = new SchedulingPreparation(_lookaheadProbe, _lookaheadCache, _resolveRule);
        _schedulingShapes = preparation.SchedulingShapes;
    }

    /// <summary>
    /// Validates the arguments of the public constructor in their historical order (limits, then definition) and builds
    /// the preparation of <paramref name="definition"/>.
    /// </summary>
    /// <param name="definition">The resolved definition.</param>
    /// <param name="resourceLimits">The resource limits.</param>
    /// <returns>The preparation.</returns>
    private static Preparation Prepare(ParserDefinition definition, ParserResourceLimits resourceLimits)
    {
        ArgumentNullException.ThrowIfNull(resourceLimits);
        return new Preparation(definition);
    }

    /// <summary>
    /// The grammar-invariant scheduling data of one definition: the scheduling shape of every alternative list, keyed by
    /// list reference. It is a pure function of the immutable definition, built once and never mutated afterwards, so one
    /// preparation can be shared by any number of engines, including engines used concurrently on different threads.
    /// </summary>
    internal sealed class Preparation
    {
        /// <summary>Builds the scheduling shapes of <paramref name="definition"/>.</summary>
        /// <param name="definition">The resolved definition.</param>
        /// <exception cref="ArgumentNullException"><paramref name="definition"/> is <see langword="null"/>.</exception>
        public Preparation(ParserDefinition definition)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            SchedulingShapes = BuildSchedulingShapes(definition);
        }

        /// <summary>Gets the definition the shapes were built from.</summary>
        public ParserDefinition Definition { get; }

        /// <summary>Gets the scheduling shapes keyed by alternative-list reference (read-only after construction).</summary>
        public IReadOnlyDictionary<object, SchedulingShape> SchedulingShapes { get; }
    }

    /// <summary>Cached delegate of <see cref="ResolveRule"/>, so scheduling does not allocate one per invocation.</summary>
    private readonly Func<string, Rule?> _resolveRule;

    /// <summary>Cached delegate of <see cref="CaptureAttempt"/>.</summary>
    private readonly Func<ParseContext, ParserAttemptSnapshot> _captureAttempt;

    /// <summary>Cached delegate of <see cref="RestoreAttempt"/>.</summary>
    private readonly Action<ParseContext, ParserAttemptSnapshot> _restoreAttempt;

    /// <summary>
    /// Grammar-invariant scheduling inputs of every alternative list of the definition, keyed by list reference and built
    /// once per <see cref="Preparation"/> (possibly shared with other engines). The map is never mutated afterwards;
    /// input-dependent and state-dependent scheduling data (look-ahead probes, shared-prefix candidates, continuation
    /// descriptors) are still prepared per invocation.
    /// </summary>
    private readonly IReadOnlyDictionary<object, SchedulingShape> _schedulingShapes;

    /// <summary>
    /// The grammar-invariant part of scheduling one alternative list: its stable priority order and the structural
    /// descriptors of that order. Both are pure functions of the immutable grammar model.
    /// </summary>
    /// <param name="Ordered">The alternatives in ascending priority order (stable).</param>
    /// <param name="StructuralDescriptors">The structural descriptors of <paramref name="Ordered"/>.</param>
    internal sealed record SchedulingShape(IReadOnlyList<Alternative> Ordered, IReadOnlyList<AlternativeStructuralDescriptor> StructuralDescriptors);

    /// <summary>
    /// Builds the scheduling shape of every alternative list reachable from the definition: rule bodies, nested
    /// alternations and the base and recursive alternatives of left-recursive rules.
    /// </summary>
    /// <param name="definition">The resolved definition.</param>
    /// <returns>The shapes keyed by alternative-list reference.</returns>
    private static IReadOnlyDictionary<object, SchedulingShape> BuildSchedulingShapes(ParserDefinition definition)
    {
        var shapes = new Dictionary<object, SchedulingShape>(ReferenceEqualityComparer.Instance);
        var extractor = new AlternativeStructuralPrefixExtractor();
        var pending = new Stack<RuleContent>();

        void AddShape(IReadOnlyList<Alternative> alternatives)
        {
            if (shapes.ContainsKey(alternatives))
            {
                return;
            }

            var ordered = alternatives.OrderBy(static a => a.Priority).ToList().AsReadOnly();
            shapes.Add(alternatives, new SchedulingShape(ordered, extractor.ExtractAll(ordered)));
            foreach (var alternative in alternatives)
            {
                pending.Push(alternative.Content);
            }
        }

        foreach (var rule in definition.AllRules.Values)
        {
            AddShape(rule.Content.Alternatives);
        }

        foreach (var info in definition.LeftRecursiveRules.Values)
        {
            AddShape(info.BaseAlternatives);
            AddShape(info.RecursiveAlternatives);
        }

        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case Alternation alternation:
                    AddShape(alternation.Alternatives);
                    break;
                case Alternative alternative:
                    pending.Push(alternative.Content);
                    break;
                case Sequence sequence:
                    foreach (var item in sequence.Items)
                    {
                        pending.Push(item);
                    }

                    break;
                case Quantifier quantifier:
                    pending.Push(quantifier.Inner);
                    break;
                case Negation negation:
                    pending.Push(negation.Inner);
                    break;
            }
        }

        return shapes;
    }

    /// <summary>
    /// Gets the scheduling shape of an alternative list: the precomputed one for lists of the definition, otherwise a
    /// freshly computed one (never stored, so the shared map stays immutable).
    /// </summary>
    /// <param name="alternatives">The alternatives.</param>
    /// <returns>The shape.</returns>
    private SchedulingShape GetSchedulingShape(IEnumerable<Alternative> alternatives)
    {
        if (_schedulingShapes.TryGetValue(alternatives, out var shape))
        {
            return shape;
        }

        var ordered = alternatives.OrderBy(static a => a.Priority).ToList();
        return new SchedulingShape(ordered, new AlternativeStructuralPrefixExtractor().ExtractAll(ordered));
    }

    /// <summary>
    /// Gets the resource limits applied to every parse operation of this engine.
    /// </summary>
    public ParserResourceLimits ResourceLimits => _resourceLimits;

    /// <summary>
    /// Gets the resource counters of the last parse operation that ended on this engine, for internal diagnostics and
    /// resource probes only.
    /// </summary>
    internal ParserResourceUsage? LastResourceUsage { get; private set; }

    /// <summary>
    /// Parses <paramref name="tokens"/> starting from <paramref name="startRule"/>
    /// (or the definition's root rule when <c>null</c>) and returns the root
    /// <see cref="ParseNode"/>.
    /// If parsing fails completely an <see cref="ErrorNode"/> is returned rather than
    /// throwing an exception.
    /// </summary>
    /// <param name="tokens">Flat list of tokens produced by <see cref="LexerEngine"/>.</param>
    /// <param name="startRule">Override for the start rule, or <c>null</c> to use the definition's root.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    /// <returns>Root parse-tree node.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when no start rule is available (neither <paramref name="startRule"/>
    /// nor <see cref="ParserDefinition.RootRule"/> is set).
    /// </exception>
    /// <exception cref="ParserResourceLimitException">
    /// Thrown when the parse exceeds one of <see cref="ResourceLimits"/> or the remaining execution stack is insufficient.
    /// It is never converted into an <see cref="ErrorNode"/>; the engine releases its per-parse state before it propagates.
    /// </exception>
    public ParseNode Parse(IEnumerable<Token> tokens, Rule? startRule = null, DiagnosticBag? diagnostics = null)
    {
        var tokenList = FilterDefaultChannel(tokens);
        var root = startRule ?? _definition.RootRule
            ?? throw new InvalidOperationException("No root rule defined");

        _activeRuleFrames.Clear();
        _stateRegistry.Clear();
        _lookaheadCache.Clear();
        var context = new ParseContext(tokenList, _resourceLimits);
        try
        {
            return ParseFromRoot(context, root, diagnostics);
        }
        finally
        {
            // Per-parse state is released when the operation ends, successfully or not: the registry, memo and look-ahead
            // entries are parse-lifecycle scoped and must not keep the input's parse states alive after the parse, nor
            // the capacity a large input made them grow to (ParserStateRetention).
            LastResourceUsage = context.Budget.Snapshot();
            ParserStateRetention.Clear(_activeRuleFrames);
            _stateRegistry.Clear();
            _lookaheadCache.Clear();
        }
    }

    /// <summary>
    /// Returns the default-channel tokens of <paramref name="tokens"/> in order, reusing the caller's list when it is
    /// already a read-only list of default-channel tokens only.
    /// </summary>
    /// <remarks>
    /// Tokens supplied directly to the parser are bounded by <see cref="ParserResourceLimits.MaxTokens"/>, like the
    /// tokens a tokenization emits: every received token counts, whatever its channel, so the work spent examining the
    /// input is bounded too. A list is refused from its count before it is examined; a lazy sequence is counted while it
    /// is enumerated and refused before the first token over the limit is examined or stored, so it is never fully
    /// materialized first.
    /// </remarks>
    /// <param name="tokens">The token stream.</param>
    /// <returns>The default-channel tokens.</returns>
    /// <exception cref="ParserResourceLimitException">More tokens than <see cref="ParserResourceLimits.MaxTokens"/> were supplied.</exception>
    private IReadOnlyList<Token> FilterDefaultChannel(IEnumerable<Token> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        var maxTokens = _resourceLimits.MaxTokens;
        if (tokens is IReadOnlyList<Token> list)
        {
            if (list.Count > maxTokens)
            {
                throw RefuseSuppliedTokens(maxTokens, list[maxTokens]);
            }

            var allDefault = true;
            for (var index = 0; index < list.Count; index++)
            {
                if (list[index].Channel != "DEFAULT_CHANNEL")
                {
                    allDefault = false;
                    break;
                }
            }

            if (allDefault)
            {
                return list;
            }
        }

        var filtered = new List<Token>();
        var received = 0;
        foreach (var token in tokens)
        {
            if (received >= maxTokens)
            {
                throw RefuseSuppliedTokens(maxTokens, token);
            }

            received++;
            if (token.Channel == "DEFAULT_CHANNEL")
            {
                filtered.Add(token);
            }
        }

        return filtered;
    }

    /// <summary>Builds the refusal of a token input longer than <see cref="ParserResourceLimits.MaxTokens"/>.</summary>
    /// <param name="maxTokens">The limit.</param>
    /// <param name="firstOverLimit">The first token over the limit, whose start is reported as the offset.</param>
    /// <returns>The exception to throw.</returns>
    private static ParserResourceLimitException RefuseSuppliedTokens(int maxTokens, Token firstOverLimit)
        => new(ParserResourceLimitKind.Tokens, ParserResourcePhase.Parser, maxTokens, (long)maxTokens + 1, firstOverLimit?.Span.Position);

    /// <summary>
    /// Parses from the root rule and applies the global outcome gates (root failure and trailing tokens).
    /// </summary>
    /// <param name="context">The cursor and budget of the parse operation.</param>
    /// <param name="root">The start rule.</param>
    /// <param name="diagnostics">Optional diagnostic sink.</param>
    /// <returns>The root node, or an <see cref="ErrorNode"/>.</returns>
    private ParseNode ParseFromRoot(ParseContext context, Rule root, DiagnosticBag? diagnostics)
    {
        var result = ParseRule(context, root, precedence: 0, diagnostics);

        if (result is null)
        {
            diagnostics?.Add(ParserDiagnostics.ParseFailure, "Failed to parse from root rule");
            return new ErrorNode(new SourceSpan(0, 0), "DEFAULT_MODE",
                "Failed to parse from root rule", root);
        }

        // A locally completed branch can still be globally rejected.
        // Global success requires both a selected parse outcome and full input consumption.
        // Trailing-token rejection is therefore a global-outcome gate owned by ParserEngine.
        if (!context.IsEnd)
        {
            var trailing = context.Peek()!;
            diagnostics?.AddWithContext(
                ParserDiagnostics.TrailingTokensAfterParse,
                trailing.Span.Position,
                trailing.Span.Length,
                null,
                null,
                trailing.Text);
            return new ErrorNode(result.Span, result.ModeName,
                $"Unexpected token '{trailing.Text}' at position {trailing.Span.Position}", root);
        }

        diagnostics?.Add(ParserDiagnostics.DefaultBehaviorApplied, "Parser completed without recovery.");
        return result;
    }

    /// <summary>
    /// Attempts to match <paramref name="rule"/> at the current context position.
    /// Tries each alternative in ascending priority order and returns the first match,
    /// or <c>null</c> when no alternative matches.
    /// Returns <c>null</c> immediately when a left-recursive cycle is detected
    /// (same rule re-entered at the same token position).
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="rule">Parser rule to attempt.</param>
    /// <param name="precedence">Minimum precedence level accepted for this parse attempt.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    private ParseNode? ParseRule(ParseContext context, Rule rule, int precedence, DiagnosticBag? diagnostics = null)
    {
        // Guarded recursion boundary: every recursive parser cycle passes through ParseRule or TryParseContent, so the
        // stack and depth checks here bound the frames between two checks by a grammar-independent constant.
        // The level is entered here rather than in a wrapper method so the guard adds no stack frame per rule level.
        var budget = context.Budget;
        budget.ChargeStep();
        budget.EnterDepth();
        try
        {
            diagnostics?.AddWithContext(ParserDiagnostics.EnteringRule, null, null, rule.Name, null, rule.Name);
            var initialPosition = context.Position;
            // Registry-backed completion cache:
            // this supersedes the previous local parse-memo dictionary and keeps reuse decisions centralized.
            // Safety depends on RuleInvocationKey identity:
            //   (rule name, input position, minimum precedence, semantic execution-state key).
            // The semantic execution-state key isolates completed-result reuse for stateful generated contexts.
            // Parser attempt-boundary rollback restores this key before later parser work probes the cache.
            // Completed rule results also carry post-rule snapshots so memoization hits can restore the state
            // produced by the original invocation without replaying actions. Action buffering, quantifier rollback,
            // left-recursive extension rollback, and negation-probe isolation are all active. Lifecycle hooks fire
            // at rule entry (@init) and after a successful result (@after) through the configured RuleLifecycleExecutor.
            var invocationKey = new RuleInvocationKey(rule.Name, initialPosition, precedence, _executionStateManager.GetCurrentStateKey());
            if (_stateRegistry.TryGetReusableResult(invocationKey, out var reusableResult))
            {
                context.RestorePosition(reusableResult.EndPosition);
                if (reusableResult.ExecutionStateSnapshot is not null)
                {
                    _executionStateManager.Restore(reusableResult.ExecutionStateSnapshot);
                }

                diagnostics?.AddWithContext(ParserDiagnostics.ParseMemoHit, null, null, rule.Name, null, rule.Name);
                return reusableResult.IsFailure ? null : reusableResult.Node;
            }
            diagnostics?.AddWithContext(ParserDiagnostics.ParseMemoMiss, null, null, rule.Name, null, rule.Name);
            var frameKey = new ParserFrameKey(rule.Name, context.Position);
            if (!_activeRuleFrames.Add(frameKey))
            {
                return null;
            }

            try
            {
                var invocationDescriptor = ParserRuleInvocationDescriptor.FromRule(rule);
                var invocationFrame = _ruleInvocationFrameManager.Enter(rule.Name, initialPosition, invocationDescriptor);
                var lifecycleContext = new ParserRuleLifecycleContext(rule.Name, initialPosition, invocationFrame);
                var succeeded = false;

                try
                {
                    _ruleLifecycleExecutor.Execute(ParserRuleLifecyclePhase.Init, rule.Name, lifecycleContext);

                    ParseNode? parsed;
                    if (_definition.LeftRecursiveRules.TryGetValue(rule.Name, out var leftRecursiveInfo))
                    {
                        diagnostics?.AddWithContext(
                            ParserDiagnostics.LeftRecursivePrecedencePartiallySupported,
                            null,
                            null,
                            rule.Name,
                            null,
                            rule.Name);
                        parsed = ParseLeftRecursiveRule(context, leftRecursiveInfo, precedence, diagnostics);
                    }
                    else
                    {
                        parsed = TryParseScheduledAlternatives(context, rule.Content.Alternatives, rule, precedence, diagnostics, ScheduledAlternativeCursorKinds.RuleRoot, -1);
                    }

                    if (parsed is not null)
                    {
                        _ruleLifecycleExecutor.Execute(ParserRuleLifecyclePhase.After, rule.Name, lifecycleContext);
                        succeeded = true;
                    }

                    _ruleInvocationFrameManager.PrepareCallResultForSnapshot(invocationFrame, succeeded);
                    var resultExecutionStateSnapshot = _executionStateManager.Capture();
                    _stateRegistry.AddCompletedResult(invocationKey, new ParserRuleResult(parsed, context.Position, parsed is null, resultExecutionStateSnapshot), context.Budget);

                    return parsed;
                }
                finally
                {
                    _ruleInvocationFrameManager.Exit(invocationFrame, succeeded);
                }
            }
            finally
            {
                _activeRuleFrames.Remove(frameKey);
                if (context.Position < initialPosition)
                {
                    context.RestorePosition(initialPosition);
                }
                diagnostics?.AddWithContext(ParserDiagnostics.LeavingRule, null, null, rule.Name, null, rule.Name);
            }
        }
        finally
        {
            budget.ExitDepth();
        }
    }

    private ParseNode? ParseLeftRecursiveRule(
        ParseContext context,
        LeftRecursiveRuleInfo info,
        int minimumPrecedence,
        DiagnosticBag? diagnostics)
    {
        var seed = TryParseScheduledAlternatives(
            context,
            info.BaseAlternatives,
            info.Rule,
            minimumPrecedence,
            diagnostics,
            ScheduledAlternativeCursorKinds.LeftRecursiveSeed,
            -1);
        if (seed is null)
        {
            return null;
        }

        var current = seed;
        var currentEndPosition = context.Position;
        var visitedStates = new HashSet<ParserStateKey>();
        while (true)
        {
            var extension = TryExtendLeft(context, info, current, minimumPrecedence, visitedStates, diagnostics);
            if (extension is null)
            {
                break;
            }

            // Guard against infinite loops: if the extension did not consume any tokens,
            // further iterations cannot make progress either.
            if (!context.HasStrictProgress(currentEndPosition))
            {
                var span = ResolveDiagnosticSpan(context);
                diagnostics?.AddWithContext(
                    ParserDiagnostics.ParserStateCycleDetected,
                    span.Start,
                    span.Length,
                    info.Rule.Name,
                    null);
                diagnostics?.AddWithContext(
                    ParserDiagnostics.NonProgressiveLeftRecursionStopped,
                    span.Start,
                    span.Length,
                    info.Rule.Name,
                    null);
                diagnostics?.AddWithContext(
                    ParserDiagnostics.ParserStateRejected,
                    span.Start,
                    span.Length,
                    info.Rule.Name,
                    null,
                    info.Rule.Name,
                    $"left recursion non-progressive at position {context.Position}");
                break;
            }

            currentEndPosition = context.Position;
            current = extension;
        }

        return current;
    }

    private ParseNode? TryExtendLeft(
        ParseContext context,
        LeftRecursiveRuleInfo info,
        ParseNode current,
        int minimumPrecedence,
        HashSet<ParserStateKey> visitedStates,
        DiagnosticBag? diagnostics)
    {
        var startPosition = context.Position;
        ParseBranch? bestBranch = null;
        var recursiveAlternatives = GetSchedulingShape(info.RecursiveAlternatives).Ordered;

        for (int index = 0; index < recursiveAlternatives.Count; index++)
        {
            // Each left-recursive extension attempt consumes parser work, whether or not it extends the seed.
            context.Budget.ChargeStep();
            var alternative = recursiveAlternatives[index];
            var stateKey = new ParserStateKey(info.Rule.Name, startPosition, index, index, minimumPrecedence);
            // Registry state is currently preparatory for future active-state parsing.
            // We keep recording here, but branch rejection remains driven by local state
            // checks to avoid false positives across legitimate shared invocations.
            _stateRegistry.TryEnterState(new ParserStateKey(
                info.Rule.Name,
                startPosition,
                index,
                index,
                minimumPrecedence), context.Budget);
            if (!visitedStates.Add(stateKey))
            {
                var span = ResolveDiagnosticSpan(context);
                diagnostics?.AddWithContext(
                    ParserDiagnostics.ParserStateCycleDetected,
                    span.Start,
                    span.Length,
                    info.Rule.Name,
                    null);
                diagnostics?.AddWithContext(
                    ParserDiagnostics.ParserStateRejected,
                    span.Start,
                    span.Length,
                    info.Rule.Name,
                    null,
                    info.Rule.Name,
                    $"repeated state {stateKey}");
                continue;
            }

            var precedenceLevel = recursiveAlternatives.Count - index;
            if (precedenceLevel < minimumPrecedence || !CheckPrecedence(alternative, minimumPrecedence))
            {
                continue;
            }

            var saved = CaptureAttempt(context);
            var candidate = TryParseRecursiveAlternative(
                context,
                info.Rule,
                alternative,
                index,
                current,
                precedenceLevel,
                diagnostics);
            if (candidate is null)
            {
                RestoreAttempt(context, saved);
                continue;
            }

            var completedAttempt = CaptureAttempt(context);

            var branch = new ParseBranch
            {
                Rule = info.Rule,
                Alternative = alternative,
                InputPosition = startPosition,
                Cursor = new RuleContentCursor { Index = 0, Kind = "recursive-extension" },
                PartialNode = candidate,
                EndPosition = context.Position,
                IsComplete = true,
                ExecutionStateSnapshot = completedAttempt.ExecutionStateSnapshot
            };

            if (bestBranch is null || IsBetterBranch(branch, bestBranch))
            {
                if (bestBranch is not null)
                {
                    diagnostics?.AddWithContext(ParserDiagnostics.ParseBranchPruned, null, null, info.Rule.Name, null, info.Rule.Name);
                }

                bestBranch = branch;
            }
            else
            {
                diagnostics?.AddWithContext(ParserDiagnostics.ParseBranchPruned, null, null, info.Rule.Name, null, info.Rule.Name);
            }

            RestoreAttempt(context, saved);
        }

        if (bestBranch is null)
        {
            context.RestorePosition(startPosition);
            return null;
        }

        if (bestBranch.ExecutionStateSnapshot is not null)
        {
            RestoreAttempt(context, new ParserAttemptSnapshot(bestBranch.EndPosition, bestBranch.ExecutionStateSnapshot));
        }
        else
        {
            context.RestorePosition(bestBranch.EndPosition);
        }

        return bestBranch.PartialNode;
    }

    private ParseNode? TryParseRecursiveAlternative(
        ParseContext context,
        Rule ownerRule,
        Alternative alternative,
        int alternativeIndex,
        ParseNode leftSeed,
        int precedenceLevel,
        DiagnosticBag? diagnostics)
    {
        var children = new List<ParseNode> { leftSeed };

        var tailContent = RemoveLeadingSelfReference(ownerRule.Name, alternative.Content);
        if (tailContent is null)
        {
            return null;
        }

        var tailNodes = TryParseLeftRecursiveTail(
            context,
            tailContent,
            ownerRule,
            alternativeIndex,
            alternative.Assoc,
            precedenceLevel,
            diagnostics);
        if (tailNodes is null)
        {
            return null;
        }

        children.AddRange(tailNodes);
        var endToken = context.Peek(-1);
        var end = endToken is null ? leftSeed.Span.Position + leftSeed.Span.Length : endToken.Span.Position + endToken.Span.Length;
        var span = new SourceSpan(leftSeed.Span.Position, Math.Max(0, end - leftSeed.Span.Position));
        context.Budget.ChargeNode();
        return new ParserNode(span, leftSeed.ModeName, ownerRule, children);
    }

    /// <summary>
    /// Returns <c>true</c> when the alternative either has no precedence predicate
    /// or its predicate level satisfies <paramref name="currentPrecedence"/>.
    /// </summary>
    /// <param name="alt">Alternative to check.</param>
    /// <param name="currentPrecedence">Minimum acceptable precedence level.</param>
    private bool CheckPrecedence(Alternative alt, int currentPrecedence)
    {
        var predLevel = FindPrecedenceLevel(alt.Content);
        if (predLevel is null)
            return true; // No predicate — always accepted.

        return predLevel.Value >= currentPrecedence;
    }

    /// <summary>
    /// Searches <paramref name="content"/> for the first <see cref="PrecedencePredicate"/>
    /// and returns its level, or <c>null</c> when none is found.
    /// Only the first level of sequences is examined (matching ANTLR4 semantics).
    /// </summary>
    /// <param name="content">Grammar element to inspect.</param>
    private int? FindPrecedenceLevel(RuleContent content)
    {
        switch (content)
        {
            case PrecedencePredicate pp:
                return pp.Level;
            case Sequence seq:
                foreach (var item in seq.Items)
                {
                    var level = FindPrecedenceLevel(item);
                    if (level is not null) return level;
                }
                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Delegates to <see cref="TryParseContent"/> for the content of a single alternative.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="alt">Alternative to attempt.</param>
    /// <param name="rule">Parent rule (carried to child nodes).</param>
    /// <param name="precedence">Precedence level in effect for the enclosing rule.</param>
    /// <param name="alternativeIndex">Structural index of the alternative being matched.</param>
    /// <param name="elementIndex">Structural index of the element inside its alternative.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    private ParseNode? TryParseAlternative(
        ParseContext context,
        Alternative alt,
        Rule rule,
        int precedence = 0,
        int alternativeIndex = -1,
        int elementIndex = -1,
        DiagnosticBag? diagnostics = null)
    {
        return TryParseContent(context, alt.Content, rule, precedence, alternativeIndex, elementIndex, diagnostics);
    }

    private delegate ParseNode? ContentParser(
        ParserEngine engine,
        ParseContext context,
        RuleContent content,
        Rule rule,
        int precedence,
        int alternativeIndex,
        int elementIndex,
        DiagnosticBag? diagnostics);

    /// <summary>Maps each concrete <see cref="RuleContent"/> type to its parse handler.</summary>
    private static readonly Dictionary<Type, ContentParser> ContentParsers = new()
    {
        [typeof(RuleRef)] = static (e, ctx, c, rule, prec, altIdx, elIdx, diag) =>
            e.TryParseRuleRef(ctx, (RuleRef)c, rule, prec, altIdx, elIdx, diag),
        [typeof(Sequence)] = static (e, ctx, c, rule, prec, altIdx, _, diag) =>
            e.TryParseSequence(ctx, (Sequence)c, rule, prec, altIdx, diag),
        [typeof(Alternation)] = static (e, ctx, c, rule, prec, altIdx, elIdx, diag) =>
            e.TryParseAlternation(ctx, (Alternation)c, rule, prec, altIdx, elIdx, diag),
        [typeof(Alternative)] = static (e, ctx, c, rule, prec, altIdx, elIdx, diag) =>
            e.TryParseAlternative(ctx, (Alternative)c, rule, prec, altIdx, elIdx, diag),
        [typeof(Quantifier)] = static (e, ctx, c, rule, prec, altIdx, _, diag) =>
            e.TryParseQuantifier(ctx, (Quantifier)c, rule, prec, altIdx, diag),
        [typeof(LiteralMatch)] = static (e, ctx, c, rule, _, _, _, _) =>
            e.TryParseLiteral(ctx, (LiteralMatch)c, rule),
        [typeof(Negation)] = static (e, ctx, c, rule, prec, altIdx, _, diag) =>
            e.TryParseNegation(ctx, (Negation)c, rule, prec, altIdx, diag),
        [typeof(ValidatingPredicate)] = static (e, ctx, c, rule, _, altIdx, elIdx, diag) =>
        {
            var vp = (ValidatingPredicate)c;
            return e.EvaluateSemanticPredicate(ctx, rule, vp, vp.Code, altIdx, elIdx, diag);
        },
        [typeof(GatingPredicate)] = static (e, ctx, c, rule, _, altIdx, elIdx, diag) =>
        {
            var gp = (GatingPredicate)c;
            return e.EvaluateSemanticPredicate(ctx, rule, gp, gp.Code, altIdx, elIdx, diag);
        },
        [typeof(PrecedencePredicate)] = static (e, ctx, _, rule, _, _, _, _) =>
            CreateEmptyNode(ctx, rule),
        [typeof(EmbeddedAction)] = static (e, ctx, c, rule, _, altIdx, elIdx, diag) =>
            e.HandleEmbeddedAction(ctx, rule, (EmbeddedAction)c, altIdx, elIdx, diag),
    };

    /// <summary>
    /// Dispatches to the appropriate handler based on the concrete type of
    /// <paramref name="content"/>.
    /// Predicates and embedded actions are delegated to the configured runtime policy.
    /// Default policy keeps conservative behavior by returning empty successful matches when
    /// predicates are not evaluated and actions are not executed.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="content">Grammar element to match.</param>
    /// <param name="rule">Rule in whose context the element is being matched.</param>
    /// <param name="precedence">Precedence level in effect for the enclosing rule.</param>
    /// <param name="alternativeIndex">Structural index of the alternative being matched.</param>
    /// <param name="elementIndex">Structural index of the element inside its alternative.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    private ParseNode? TryParseContent(
        ParseContext context,
        RuleContent content,
        Rule rule,
        int precedence = 0,
        int alternativeIndex = -1,
        int elementIndex = -1,
        DiagnosticBag? diagnostics = null)
    {
        if (!ContentParsers.TryGetValue(content.GetType(), out var parser))
        {
            return null;
        }

        // Guarded recursion boundary for content nesting (sequence, alternation, quantifier, negation, rule
        // reference): it bounds recursion that does not go through ParseRule and recursion that consumes no input.
        var budget = context.Budget;
        budget.ChargeStep();
        budget.EnterDepth();
        try
        {
            return parser(this, context, content, rule, precedence, alternativeIndex, elementIndex, diagnostics);
        }
        finally
        {
            budget.ExitDepth();
        }
    }


    /// <summary>
    /// Handles embedded parser actions using the configured executor policy.
    /// </summary>
    private ParseNode HandleEmbeddedAction(
        ParseContext context,
        Rule rule,
        EmbeddedAction action,
        int alternativeIndex,
        int elementIndex,
        DiagnosticBag? diagnostics)
    {
        var executionContext = new ParserActionExecutionContext(
            rule,
            action,
            action.RawCode,
            context.Position,
            alternativeIndex,
            elementIndex);

        var execution = _parserActionExecutor.Execute(executionContext);
        if (execution.Status == ParserActionExecutionStatus.NotExecuted)
        {
            if (execution.Diagnostic is null)
            {
                diagnostics?.AddWithContext(ParserDiagnostics.InlineActionStoredNotExecuted, null, null, rule.Name, null);
            }
            else
            {
                diagnostics?.AddWithContext(
                    execution.Diagnostic,
                    null,
                    null,
                    rule.Name,
                    execution.Exception,
                    execution.DiagnosticArguments.ToArray());
            }
        }

        return CreateEmptyNode(context, rule);
    }

    /// <summary>
    /// Evaluates a semantic predicate using the configured evaluator.
    /// </summary>
    private ParseNode? EvaluateSemanticPredicate(
        ParseContext context,
        Rule rule,
        RuleContent predicate,
        string predicateCode,
        int alternativeIndex,
        int elementIndex,
        DiagnosticBag? diagnostics)
    {
        var evaluationContext = new SemanticPredicateEvaluationContext(
            rule,
            predicate,
            predicateCode,
            context.Position,
            alternativeIndex,
            elementIndex);

        var evaluation = _semanticPredicateEvaluator.Evaluate(evaluationContext);
        switch (evaluation.Status)
        {
            case SemanticPredicateEvaluationStatus.Satisfied:
                return CreateEmptyNode(context, rule);
            case SemanticPredicateEvaluationStatus.Rejected:
                return null;
            case SemanticPredicateEvaluationStatus.NotEvaluated:
                if (evaluation.Diagnostic is null)
                {
                    diagnostics?.AddWithContext(ParserDiagnostics.SemanticPredicateNotEnforced, null, null, rule.Name, null);
                }
                else
                {
                    diagnostics?.AddWithContext(
                        evaluation.Diagnostic,
                        null,
                        null,
                        rule.Name,
                        evaluation.Exception,
                        evaluation.DiagnosticArguments.ToArray());
                }

                return CreateEmptyNode(context, rule);
            default:
                throw new InvalidOperationException($"Unsupported semantic predicate evaluation status: {evaluation.Status}.");
        }
    }

    /// <summary>
    /// Resolves a rule reference, either consuming a matching token (for lexer rules)
    /// or recursing into the referenced parser rule.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="ruleRef">Reference to resolve.</param>
    /// <param name="parentRule">The rule in which this reference appears.</param>
    /// <param name="minimumPrecedence">Minimum precedence level accepted for the alternative.</param>
    /// <param name="alternativeIndex">Structural index of the alternative being matched.</param>
    /// <param name="elementIndex">Structural index of the element inside its alternative.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    private ParseNode? TryParseRuleRef(
        ParseContext context,
        RuleRef ruleRef,
        Rule parentRule,
        int minimumPrecedence,
        int alternativeIndex,
        int elementIndex,
        DiagnosticBag? diagnostics = null)
    {
        if (!_definition.AllRules.TryGetValue(ruleRef.RuleName, out var referencedRule))
            return ruleRef.RuleName == EndOfInput.Name ? TryMatchEndOfInput(context, diagnostics) : null;

        // The tuple (RuleName, Position) alone is not enough to reject a shared call:
        // different callers can legitimately invoke the same rule at the same input position.
        // We therefore keep lightweight continuation metadata for future state-based parsing.
        _stateRegistry.AddContinuation(
            new RuleInvocationKey(ruleRef.RuleName, context.Position, minimumPrecedence, _executionStateManager.GetCurrentStateKey()),
            new ContinuationKey(parentRule.Name, alternativeIndex, elementIndex, context.Position, minimumPrecedence),
            context.Budget);

        if (referencedRule.Kind == RuleKind.Lexer)
        {
            // Direct token match: the next token must have been produced by this lexer rule.
            var token = context.Peek();
            if (token is null) return null;

            if (token.RuleName == ruleRef.RuleName)
            {
                context.Consume();
                diagnostics?.AddWithContext(
                    ParserDiagnostics.TokenMatched,
                    token.Span.Position,
                    token.Span.Length,
                    ruleRef.RuleName,
                    null,
                    ruleRef.RuleName,
                    token.Text);
                context.Budget.ChargeNode();
                return new LexerNode(token.Span, token.ModeName, referencedRule, token);
            }
            return null;
        }

        return ParseParserRuleReference(context, ruleRef, referencedRule, precedence: 0, diagnostics);
    }

    /// <summary>
    /// Tells whether a node is kept in the children of its parent: predicates and actions give empty nodes that are omitted.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns><see langword="true"/> when the node covers some text, has children, or is the end of the input.</returns>
    private static bool HasContent(ParseNode node) =>
        node.Span.Length > 0 || node is ParserNode { Children.Count: > 0 } || ReferenceEquals(node.Rule, EndOfInput.Rule);

    /// <summary>
    /// Matches the built-in <c>EOF</c>: succeeds without consuming anything when every token has been read.
    /// </summary>
    /// <param name="context">Current parser context.</param>
    /// <param name="diagnostics">Optional diagnostic sink.</param>
    /// <returns>An empty node placed after the last token, or <c>null</c> when tokens remain.</returns>
    private static LexerNode? TryMatchEndOfInput(ParseContext context, DiagnosticBag? diagnostics)
    {
        if (!context.IsEnd) return null;

        SourceSpan span = context.Peek(-1) is { } last ? EndOf(last) : new SourceSpan(0, 0);
        var token = new Token(span, EndOfInput.Name, "DEFAULT_MODE", "DEFAULT_CHANNEL", string.Empty);
        diagnostics?.AddWithContext(ParserDiagnostics.TokenMatched, span.Position, span.Length, EndOfInput.Name, null, EndOfInput.Name, string.Empty);
        context.Budget.ChargeNode();
        return new LexerNode(span, token.ModeName, EndOfInput.Rule, token);
    }

    /// <summary>
    /// Computes the empty span that follows a token, counting the line endings of its text (<c>\n</c>, <c>\r\n</c> or <c>\r</c>) as
    /// the lexer does.
    /// </summary>
    /// <param name="token">The token.</param>
    /// <returns>The empty span placed after its last character.</returns>
    private static SourceSpan EndOf(Token token)
    {
        SourceSpan start = token.Span;
        int position = start.Position + start.Length;
        int lastLineEnding = token.Text.LastIndexOfAny(LineEndings);

        // The text of a token can be replaced by a lexer action: it then says nothing about the source.
        if (lastLineEnding < 0 || token.Text.Length != start.Length)
            return start with { Position = position, Length = 0, Column = start.Column + start.Length };

        int lines = 0;
        for (int index = 0; index <= lastLineEnding; index++)
        {
            if (token.Text[index] == '\r' || token.Text[index] == '\n' && (index == 0 || token.Text[index - 1] != '\r')) lines++;
        }

        return start with { Position = position, Length = 0, Line = start.Line + lines, Column = token.Text.Length - lastLineEnding };
    }

    /// <summary>The characters that end a line.</summary>
    private static readonly char[] LineEndings = ['\r', '\n'];

    /// <summary>
    /// Parses a parser rule reference while invoking the configured policy and annotating the completed call.
    /// </summary>
    /// <param name="context">Current parser context.</param>
    /// <param name="ruleRef">Current parser rule reference.</param>
    /// <param name="referencedRule">Resolved target parser rule.</param>
    /// <param name="precedence">Minimum precedence required for the target invocation.</param>
    /// <param name="diagnostics">Optional diagnostic sink.</param>
    /// <returns>The parsed node, or <c>null</c> when the referenced rule does not match.</returns>
    private ParseNode? ParseParserRuleReference(
        ParseContext context,
        RuleRef ruleRef,
        Rule referencedRule,
        int precedence,
        DiagnosticBag? diagnostics)
    {
        // Raw arguments and labels remain passive metadata unless the explicitly installed call policy requests managed seeds.
        var callContext = CreateRuleCallExecutionContext(ruleRef, referencedRule);
        _ruleCallExecutionPolicy.BeforeRuleCall(callContext);

        ParseNode? parserResult = null;
        try
        {
            parserResult = ParseRule(context, referencedRule, precedence, diagnostics);

            // Annotate the parent frame's last child call result with current call-site metadata.
            // This must happen after ParseRule returns (whether from a fresh parse or a memoized hit),
            // so that the parent always sees the current call site's metadata rather than stale
            // values from a memoized execution-state snapshot. Metadata-only: not evaluated, not bound.
            if (parserResult is not null)
            {
                _ruleInvocationFrameManager.AnnotateLastChildCallRawArguments(ruleRef.RawArguments);
                _ruleInvocationFrameManager.AnnotateLastChildCallLabel(ruleRef.LabelName, ruleRef.LabelKind);
                _ruleInvocationFrameManager.TryBindLastCompletedChildCallToCurrentLabel();
                callContext.CompletedCallResult = _ruleInvocationFrameManager.Current?.LastCompletedChildCall;
                callContext.Succeeded = true;
            }

            return parserResult;
        }
        finally
        {
            _ruleCallExecutionPolicy.AfterRuleCall(callContext);
        }
    }

    /// <summary>
    /// Creates passive policy metadata for a parser rule reference without evaluating its raw arguments.
    /// </summary>
    /// <param name="ruleRef">Current parser rule reference.</param>
    /// <param name="referencedRule">Resolved target parser rule.</param>
    /// <returns>A passive execution context for the configured rule-call policy.</returns>
    private ParserRuleCallExecutionContext CreateRuleCallExecutionContext(RuleRef ruleRef, Rule referencedRule)
    {
        IReadOnlyList<string>? positionalRawArguments = ruleRef.RawArguments is null
            ? null
            : ParserRawArgumentSplitter.SplitTopLevel(ruleRef.RawArguments);

        return new ParserRuleCallExecutionContext
        {
            CallerFrame = _ruleInvocationFrameManager.Current,
            RuleName = ruleRef.RuleName,
            RawArguments = ruleRef.RawArguments,
            LabelName = ruleRef.LabelName,
            LabelKind = ruleRef.LabelKind,
            PositionalRawArguments = positionalRawArguments,
            NamedRawArguments = TrySplitNamedRawArguments(ruleRef.RawArguments),
            TargetRuleDescriptor = ParserRuleInvocationDescriptor.FromRule(referencedRule),
            ParameterSeedWriter = values =>
                _ruleInvocationFrameManager.TrySetPendingChildParameters(ruleRef.RuleName, values),
        };
    }

    /// <summary>
    /// Attempts to split raw arguments as named metadata without making malformed or positional text affect parsing.
    /// </summary>
    /// <param name="rawArguments">Uninterpreted raw argument text, or <c>null</c>.</param>
    /// <returns>Named raw arguments when all slices are named; otherwise, <c>null</c>.</returns>
    private static IReadOnlyDictionary<string, string>? TrySplitNamedRawArguments(string? rawArguments)
    {
        if (rawArguments is null)
        {
            return null;
        }

        try
        {
            return ParserRawNamedArgumentSplitter.SplitNamedTopLevel(rawArguments);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Attempts to match every item in a sequence in order.
    /// Returns a <see cref="ParserNode"/> containing all non-empty child nodes on success,
    /// or <c>null</c> if any item fails to match (the cursor is not restored here;
    /// callers must save/restore the position).
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="seq">Sequence to match.</param>
    /// <param name="rule">Owning rule for the returned node.</param>
    /// <param name="minimumPrecedence">Minimum precedence level accepted for the alternative.</param>
    /// <param name="alternativeIndex">Structural index of the alternative being matched.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    private ParseNode? TryParseSequence(
        ParseContext context,
        Sequence seq,
        Rule rule,
        int minimumPrecedence,
        int alternativeIndex,
        DiagnosticBag? diagnostics = null)
    {
        var children = new List<ParseNode>();
        var startPos = context.Position;
        var startToken = context.Peek();

        for (int itemIndex = 0; itemIndex < seq.Items.Count; itemIndex++)
        {
            var item = seq.Items[itemIndex];
            if (item is EmbeddedAction embeddedAction)
            {
                _ = HandleEmbeddedAction(context, rule, embeddedAction, alternativeIndex, itemIndex, diagnostics);
                continue;
            }

            if (item is Model.LexerCommand)
                continue;

            // S-06: the former per-call visited-state set keyed by (rule, position, alternative, itemIndex, precedence)
            // was removed: itemIndex strictly increases within one call, so a key could never repeat and the check
            // could never reject; it only allocated one hash set per sequence attempt. Non-progressive repetition is
            // still stopped by the quantifier and left-recursion guards, and recursion by the depth budget.
            var node = TryParseContent(context, item, rule, minimumPrecedence, alternativeIndex, itemIndex, diagnostics);
            if (node is null)
                return null;

            // Omit empty nodes (predicates, actions) from the child list.
            if (HasContent(node))
                children.Add(node);
        }

        var span = ComputeSpan(startToken, context, startPos);
        context.Budget.ChargeNode();
        return new ParserNode(span, startToken?.ModeName ?? "DEFAULT_MODE", rule, children);
    }

    /// <summary>
    /// Tries each alternative of an <see cref="Alternation"/> in priority order,
    /// saving and restoring the cursor between attempts.
    /// Returns the first successful match, or <c>null</c> when all alternatives fail.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="alternation">Alternation to evaluate.</param>
    /// <param name="rule">Owning rule (carried to child matches).</param>
    /// <param name="precedence">Precedence level in effect for the enclosing rule.</param>
    /// <param name="alternativeIndex">Structural index of the alternative being matched.</param>
    /// <param name="elementIndex">Structural index of the element inside its alternative.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    private ParseNode? TryParseAlternation(
        ParseContext context,
        Alternation alternation,
        Rule rule,
        int precedence = 0,
        int alternativeIndex = -1,
        int elementIndex = -1,
        DiagnosticBag? diagnostics = null)
    {
        return TryParseScheduledAlternatives(context, alternation.Alternatives, rule, precedence, diagnostics, ScheduledAlternativeCursorKinds.Alternation, elementIndex >= 0 ? elementIndex : alternativeIndex);
    }

    // cursorKind/cursorIndex identify the scheduling context for look-ahead observations.
    // They deliberately distinguish rule-root, left-recursive seed, and nested alternation
    // attempts so conservative negative look-ahead reuse cannot cross parser-shape boundaries.
    private ParseNode? TryParseScheduledAlternatives(
        ParseContext context,
        IEnumerable<Alternative> alternatives,
        Rule rule,
        int precedence,
        DiagnosticBag? diagnostics,
        string cursorKind,
        int cursorIndex)
    {
        var startPosition = context.Position;
        var startToken = context.Peek();
        // The priority order and structural descriptors are grammar-invariant and precomputed at construction;
        // look-ahead probes and the metadata derived from them still depend on the input position and are prepared here.
        var shape = GetSchedulingShape(alternatives);
        var orderedAlternatives = shape.Ordered;
        Func<Alternative, bool> checkPrecedence = candidate => CheckPrecedence(candidate, precedence);
        var prepared = _schedulingPreparation.Prepare(
            rule,
            orderedAlternatives,
            new SchedulingPreparationContext(
                context,
                startPosition,
                precedence,
                cursorKind,
                cursorIndex,
                _caseInsensitive,
                checkPrecedence),
            shape.StructuralDescriptors);
        var scheduling = _alternativeScheduler.Run(
            rule,
            orderedAlternatives,
            startPosition,
            precedence,
            diagnostics,
            precomputedDescriptors: prepared.StructuralDescriptors,
            precomputedContinuationMetadata: prepared.ContinuationDescriptors,
            precomputedLookaheadProbes: prepared.LookaheadProbes,
            precomputedSharedPrefixCandidates: prepared.SharedPrefixCandidates,
            parseAlternative: (alternative, alternativeIndex) => _scheduledAlternativeExecutor.Execute(
                context,
                rule,
                alternative,
                alternativeIndex,
                startPosition,
                precedence,
                cursorKind,
                cursorIndex,
                diagnostics,
                checkPrecedence: checkPrecedence,
                resolveRule: _resolveRule,
                caseInsensitive: _caseInsensitive,
                containsPredicateOrAction: ContainsPredicateOrAction,
                resolveDiagnosticSpan: ResolveDiagnosticSpan,
                captureAttempt: _captureAttempt,
                restoreAttempt: _restoreAttempt,
                parseAlternative: candidate => TryParseContent(context, candidate.Content, rule, precedence, alternativeIndex, -1, diagnostics)));

        if (scheduling.SelectedState is null)
        {
            return null;
        }

        var winner = scheduling.SelectedState;
        if (winner.ExecutionStateSnapshot is not null)
        {
            RestoreAttempt(context, new ParserAttemptSnapshot(winner.EndPosition ?? winner.CurrentInputPosition, winner.ExecutionStateSnapshot));
        }
        else
        {
            context.RestorePosition(winner.EndPosition ?? winner.CurrentInputPosition);
        }

        if (winner.PartialNode is ParserNode parserNode && ReferenceEquals(parserNode.Rule, rule))
        {
            return parserNode;
        }

        var span = ComputeSpan(startToken, context, startPosition);
        context.Budget.ChargeNode();
        return new ParserNode(span, winner.PartialNode.ModeName, rule, [winner.PartialNode]);
    }


    /// <summary>
    /// Captures the token cursor and opaque parser execution state before or after a parser attempt boundary.
    /// This helper covers managed parser execution state only; continuation replay, action buffering,
    /// lexer embedded code, and external side-effect rollback remain out of scope.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor whose position is part of the snapshot.</param>
    /// <returns>Captured parser attempt snapshot.</returns>
    private ParserAttemptSnapshot CaptureAttempt(ParseContext context)
    {
        return new ParserAttemptSnapshot(context.Position, _executionStateManager.Capture());
    }

    /// <summary>
    /// Restores the token cursor and opaque parser execution state for a parser backtracking attempt boundary.
    /// After this method returns, <see cref="IParserExecutionStateManager.GetCurrentStateKey"/> must reflect the restored state
    /// so completed-result memoization uses the restored semantic key.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor to restore.</param>
    /// <param name="snapshot">Snapshot previously captured by <see cref="CaptureAttempt"/>.</param>
    private void RestoreAttempt(ParseContext context, ParserAttemptSnapshot snapshot)
    {
        context.RestorePosition(snapshot.InputPosition);
        _executionStateManager.Restore(snapshot.ExecutionStateSnapshot);
    }

    /// <summary>
    /// Resolves a rule by name from the parser definition.
    /// </summary>
    private Rule? ResolveRule(string ruleName)
    {
        return _definition.AllRules.TryGetValue(ruleName, out var rule) ? rule : null;
    }

    private static bool IsBetterBranch(ParseBranch candidate, ParseBranch current)
    {
        if (candidate.EndPosition != current.EndPosition)
        {
            return candidate.EndPosition > current.EndPosition;
        }

        return candidate.Alternative.Priority < current.Alternative.Priority;
    }

    internal static bool HasDistinctSemantics(Alternative left, Alternative right)
    {
        return !string.Equals(left.Label, right.Label, StringComparison.Ordinal)
            || left.Assoc != right.Assoc
            || ContainsPredicateOrAction(left.Content)
            || ContainsPredicateOrAction(right.Content);
    }

    private static bool ContainsPredicateOrAction(RuleContent content)
    {
        return content switch
        {
            ValidatingPredicate or GatingPredicate or EmbeddedAction => true,
            Sequence seq => seq.Items.Any(ContainsPredicateOrAction),
            Alternation alt => alt.Alternatives.Any(a => ContainsPredicateOrAction(a.Content)),
            Quantifier q => ContainsPredicateOrAction(q.Inner),
            Negation n => ContainsPredicateOrAction(n.Inner),
            Alternative a => ContainsPredicateOrAction(a.Content),
            _ => false
        };
    }

    /// <summary>
    /// Matches a quantified element as many times as allowed by its bounds.
    /// Returns a <see cref="ParserNode"/> when the minimum repeat count is satisfied,
    /// or <c>null</c> otherwise.
    /// Zero-length matches are detected and break the loop to prevent infinite recursion.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="quant">Quantifier to evaluate.</param>
    /// <param name="rule">Owning rule for the returned node.</param>
    /// <param name="minimumPrecedence">Minimum precedence level accepted for the alternative.</param>
    /// <param name="alternativeIndex">Structural index of the alternative being matched.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    private ParseNode? TryParseQuantifier(
        ParseContext context,
        Quantifier quant,
        Rule rule,
        int minimumPrecedence,
        int alternativeIndex,
        DiagnosticBag? diagnostics = null)
    {
        var children = new List<ParseNode>();
        var quantifierStartSnapshot = CaptureAttempt(context);
        var startPos = context.Position;
        var startToken = context.Peek();

        int count = 0;
        int previousPosition = context.Position;
        while (quant.Max is null || count < quant.Max.Value)
        {
            // Each quantifier iteration attempt consumes parser work, including the final failing attempt.
            context.Budget.ChargeStep();
            var saved = CaptureAttempt(context);
            var node = TryParseContent(context, quant.Inner, rule, minimumPrecedence, alternativeIndex, alternativeIndex, diagnostics);
            if (node is null)
            {
                RestoreAttempt(context, saved);
                break;
            }

            // The end of the input is a real match without progress: it is kept, once, and nothing can follow it.
            if (context.Position <= previousPosition && HasContent(node))
            {
                children.Add(node);
                count = Math.Max(count + 1, quant.Min);
                break;
            }

            // Guard against zero-length matches.
            if (context.Position <= previousPosition)
            {
                RestoreAttempt(context, saved);
                var diagnosticSpan = ResolveDiagnosticSpan(context);
                diagnostics?.AddWithContext(
                    ParserDiagnostics.NonProgressiveQuantifierStopped,
                    diagnosticSpan.Start,
                    diagnosticSpan.Length,
                    rule.Name,
                    null);
                diagnostics?.AddWithContext(
                    ParserDiagnostics.ParserStateRejected,
                    diagnosticSpan.Start,
                    diagnosticSpan.Length,
                    rule.Name,
                    null,
                    rule.Name,
                    $"quantifier inner matched without progress at position {saved.InputPosition}");
                break;
            }

            children.Add(node);
            count++;
            previousPosition = context.Position;

            if (!quant.Greedy && count >= quant.Min)
                break;
        }

        if (count < quant.Min)
        {
            RestoreAttempt(context, quantifierStartSnapshot);
            return null;
        }

        var span = ComputeSpan(startToken, context, startPos);
        context.Budget.ChargeNode();
        return new QuantifierNode(span, startToken?.ModeName ?? "DEFAULT_MODE", rule, children);
    }

    /// <summary>
    /// Matches the next token against a literal string.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="lit">Literal to match.</param>
    /// <param name="rule">Owning rule for the returned node.</param>
    private ParseNode? TryParseLiteral(ParseContext context, LiteralMatch lit, Rule rule)
    {
        var token = context.Peek();
        if (token is null) return null;

        if (string.Equals(
            token.Text,
            lit.Value,
            _caseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            context.Consume();
            context.Budget.ChargeNode();
            return new LexerNode(token.Span, token.ModeName, rule, token);
        }

        return null;
    }

    /// <summary>Returns <c>true</c> when the grammar declares <c>caseInsensitive = true</c>.</summary>
    private static bool IsCaseInsensitive(ParserDefinition definition) =>
        definition.EffectiveOptions.CaseInsensitive;

    /// <summary>
    /// Implements the <c>~</c> negation operator at the token level: consumes the
    /// next token when the inner element does <em>not</em> match.
    /// </summary>
    /// <param name="context">Mutable token-stream cursor.</param>
    /// <param name="neg">Negation element to evaluate.</param>
    /// <param name="rule">Owning rule for the returned node.</param>
    /// <param name="minimumPrecedence">Minimum precedence level accepted for the alternative.</param>
    /// <param name="alternativeIndex">Structural index of the alternative being matched.</param>
    /// <param name="diagnostics">Optional collector that receives the diagnostics produced by the operation.</param>
    private ParseNode? TryParseNegation(
        ParseContext context,
        Negation neg,
        Rule rule,
        int minimumPrecedence,
        int alternativeIndex,
        DiagnosticBag? diagnostics = null)
    {
        var token = context.Peek();
        if (token is null) return null;

        var saved = CaptureAttempt(context);
        var matched = TryParseContent(context, neg.Inner, rule, minimumPrecedence, alternativeIndex, alternativeIndex, diagnostics);
        RestoreAttempt(context, saved);

        if (matched is null)
        {
            // Negation succeeds: consume one token.
            var consumed = context.Consume();
            context.Budget.ChargeNode();
            return new LexerNode(consumed.Span, consumed.ModeName, rule, consumed);
        }

        return null;
    }

    private static RuleContent? RemoveLeadingSelfReference(string ruleName, RuleContent content)
    {
        switch (content)
        {
            case RuleRef ruleRef when string.Equals(ruleRef.RuleName, ruleName, StringComparison.Ordinal):
                return new Sequence([]);
            case Sequence sequence when sequence.Items.Count > 0:
            {
                if (sequence.Items[0] is RuleRef leading &&
                    string.Equals(leading.RuleName, ruleName, StringComparison.Ordinal))
                {
                    return new Sequence(sequence.Items.Skip(1).ToList());
                }

                return null;
            }
            default:
                return null;
        }
    }

    private List<ParseNode>? TryParseLeftRecursiveTail(
        ParseContext context,
        RuleContent tailContent,
        Rule ownerRule,
        int alternativeIndex,
        Associativity associativity,
        int precedenceLevel,
        DiagnosticBag? diagnostics)
    {
        if (tailContent is Sequence sequence)
        {
            var result = new List<ParseNode>();
            for (int itemIndex = 0; itemIndex < sequence.Items.Count; itemIndex++)
            {
                var item = sequence.Items[itemIndex];
                ParseNode? node;
                if (item is RuleRef rr &&
                    string.Equals(rr.RuleName, ownerRule.Name, StringComparison.Ordinal) &&
                    _definition.AllRules.TryGetValue(rr.RuleName, out var recursiveRule))
                {
                    var minimumRightPrecedence = GetRightPrecedenceThreshold(associativity, precedenceLevel);
                    node = ParseParserRuleReference(
                        context,
                        rr,
                        recursiveRule,
                        minimumRightPrecedence,
                        diagnostics);
                }
                else
                {
                    node = TryParseContent(context, item, ownerRule, precedenceLevel, alternativeIndex, itemIndex, diagnostics);
                }

                if (node is null)
                {
                    return null;
                }

                if (HasContent(node))
                {
                    result.Add(node);
                }
            }

            return result;
        }

        var tailNode = TryParseContent(context, tailContent, ownerRule, precedenceLevel, alternativeIndex, alternativeIndex, diagnostics);
        return tailNode is null ? null : [tailNode];
    }

    private static int GetRightPrecedenceThreshold(Associativity associativity, int precedenceLevel)
    {
        if (associativity == Associativity.Right)
        {
            return precedenceLevel;
        }

        return precedenceLevel + 1;
    }

    private static (int? Start, int? Length) ResolveDiagnosticSpan(ParseContext context)
    {
        var token = context.Peek() ?? context.Peek(-1);
        return (token?.Span.Position, token?.Span.Length);
    }

    /// <summary>
    /// Creates a zero-length, empty <see cref="ParserNode"/> at the current position.
    /// Used for predicates and embedded actions that succeed without consuming input.
    /// </summary>
    /// <param name="context">Token-stream cursor (position is not advanced).</param>
    /// <param name="rule">Owning rule for the returned node.</param>
    private static ParseNode CreateEmptyNode(ParseContext context, Rule rule)
    {
        context.Budget.ChargeNode();
        var token = context.Peek();
        var pos = token?.Span.Position ?? 0;
        var modeName = token?.ModeName ?? "DEFAULT_MODE";
        return new ParserNode(new SourceSpan(pos, 0), modeName, rule, []);
    }

    /// <summary>
    /// Computes the <see cref="SourceSpan"/> that covers all tokens consumed since
    /// <paramref name="startPosition"/>. Returns a zero-length span when no tokens
    /// were consumed or <paramref name="startToken"/> is <c>null</c>.
    /// </summary>
    /// <param name="startToken">The first token in the range, or <c>null</c>.</param>
    /// <param name="context">Current cursor (used to locate the last consumed token).</param>
    /// <param name="startPosition">Token-list index at the start of the range.</param>
    private static SourceSpan ComputeSpan(Token? startToken, ParseContext context, int startPosition)
    {
        if (startToken is null)
            return new SourceSpan(0, 0);

        var endToken = context.Peek(-1);
        if (endToken is not null && context.Position > startPosition)
        {
            var end = endToken.Span.Position + endToken.Span.Length;
            return new SourceSpan(startToken.Span.Position, end - startToken.Span.Position);
        }

        return new SourceSpan(startToken.Span.Position, 0);
    }
}
