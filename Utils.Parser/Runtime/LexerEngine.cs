using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using Utils.Parser.Diagnostics;
using Utils.Parser.Model;
using Utils.Parser.Source;

namespace Utils.Parser.Runtime;

/// <summary>
/// Converts a <see cref="TextReader"/> into a sequence of <see cref="Token"/> values
/// using the lexer rules in a <see cref="ParserDefinition"/>.
/// </summary>
/// <remarks>
/// This class is not thread-safe: the active rule references belong to the engine. Each concurrent tokenization must
/// use a separate <see cref="LexerEngine"/> instance; <see cref="CompiledGrammar"/> does so for every call. The mode
/// stack and the pending <c>more</c> text belong to each enumeration, so several enumerations of one engine may be
/// interleaved on a thread, or abandoned, without affecting each other. Once an enumeration ends or is disposed, the
/// engine no longer references its input.
/// </remarks>
public sealed class LexerEngine
{
    /// <summary>
    /// Initializes a lexer engine with an optional runtime policy and <see cref="ParserResourceLimits.Default"/>.
    /// </summary>
    /// <param name="definition">Resolved grammar definition.</param>
    /// <param name="runtimeFeaturePolicy">Optional runtime policy; <see cref="ParserRuntimeFeaturePolicy.Default"/> when <see langword="null"/>.</param>
    public LexerEngine(ParserDefinition definition, ParserRuntimeFeaturePolicy? runtimeFeaturePolicy = null)
        : this(new Preparation(definition), runtimeFeaturePolicy, ParserResourceLimits.Default)
    {
    }

    /// <summary>
    /// Initializes a lexer engine with an optional runtime policy and explicit resource limits.
    /// </summary>
    /// <param name="definition">Resolved grammar definition.</param>
    /// <param name="runtimeFeaturePolicy">Optional runtime policy; <see cref="ParserRuntimeFeaturePolicy.Default"/> when <see langword="null"/>.</param>
    /// <param name="resourceLimits">Limits applied to each tokenization; every tokenization owns a private budget.</param>
    public LexerEngine(ParserDefinition definition, ParserRuntimeFeaturePolicy? runtimeFeaturePolicy, ParserResourceLimits resourceLimits)
        : this(new Preparation(definition), runtimeFeaturePolicy, resourceLimits ?? throw new ArgumentNullException(nameof(resourceLimits)))
    {
    }

    /// <summary>
    /// Initializes a lexer engine over grammar-invariant tables prepared once and shared with other engines of the same
    /// definition. The new engine owns its mutable tokenization state.
    /// </summary>
    /// <param name="preparation">The shared, immutable lexer preparation.</param>
    /// <param name="runtimeFeaturePolicy">Optional runtime policy; <see cref="ParserRuntimeFeaturePolicy.Default"/> when <see langword="null"/>.</param>
    /// <param name="resourceLimits">Limits applied to each tokenization.</param>
    internal LexerEngine(Preparation preparation, ParserRuntimeFeaturePolicy? runtimeFeaturePolicy, ParserResourceLimits resourceLimits)
    {
        _definition = preparation.Definition;
        _caseInsensitive = preparation.CaseInsensitive;
        _keywordTrieByMode = preparation.KeywordTrieByMode;
        _candidateRulesByMode = preparation.CandidateRulesByMode;
        _runtimeFeaturePolicy = runtimeFeaturePolicy ?? ParserRuntimeFeaturePolicy.Default;
        _resourceLimits = resourceLimits;
    }

    /// <summary>
    /// The grammar-invariant lexer tables of one definition: the case sensitivity, the keyword trie of every mode and the
    /// non-literal candidate rules of every mode. They are pure functions of the immutable definition, built once and
    /// never mutated afterwards, so one preparation can be shared by any number of engines, including engines used
    /// concurrently on different threads.
    /// </summary>
    internal sealed class Preparation
    {
        /// <summary>Builds the tables of <paramref name="definition"/>.</summary>
        /// <param name="definition">The resolved definition.</param>
        public Preparation(ParserDefinition definition)
        {
            Definition = definition;
            CaseInsensitive = definition.EffectiveOptions.CaseInsensitive;
            KeywordTrieByMode = BuildKeywordTries(definition, CaseInsensitive);
            CandidateRulesByMode = BuildCandidateRules(definition);
        }

        /// <summary>Gets the definition the tables were built from.</summary>
        public ParserDefinition Definition { get; }

        /// <summary>Gets whether literal matching ignores case.</summary>
        public bool CaseInsensitive { get; }

        /// <summary>Gets the keyword trie of every mode (read-only after construction).</summary>
        public IReadOnlyDictionary<string, KeywordLookup> KeywordTrieByMode { get; }

        /// <summary>Gets the candidate rules of every mode (read-only after construction).</summary>
        public IReadOnlyDictionary<string, Rule[]> CandidateRulesByMode { get; }
    }

    /// <summary>The resolved grammar definition.</summary>
    private readonly ParserDefinition _definition;

    /// <summary>Resource limits applied to every tokenization of this engine.</summary>
    private readonly ParserResourceLimits _resourceLimits;

    /// <summary>The runtime policy whose lexer action executor and predicate evaluator this engine invokes.</summary>
    private readonly ParserRuntimeFeaturePolicy _runtimeFeaturePolicy;
    private const string DefaultChannel = "DEFAULT_CHANNEL";
    private const string HiddenChannel = "HIDDEN";

    /// <summary>Whether literal matching ignores case (shared preparation).</summary>
    private readonly bool _caseInsensitive;

    /// <summary>The keyword trie of every mode (shared preparation, never mutated).</summary>
    private readonly IReadOnlyDictionary<string, KeywordLookup> _keywordTrieByMode;

    /// <summary>
    /// The rule references being matched, by rule and offset (per-engine mutable state). Entries are added and removed
    /// within one token match, which never yields, so the set is empty between two tokens of any enumeration.
    /// </summary>
    private readonly HashSet<(string RuleName, int Offset)> _activeRuleRefs = [];

    /// <summary>
    /// The mutable state of one tokenization: each
    /// <see cref="Tokenize(TextReader, LexerEngineOptions?, DiagnosticBag?, string?)"/> enumeration owns its own, so
    /// enumerations of one engine that are interleaved on a thread (or abandoned before their end) never see each
    /// other's modes or pending <c>more</c> text.
    /// </summary>
    private sealed class TokenizationState
    {
        /// <summary>Initialises the state of a tokenization starting in <paramref name="defaultMode"/>.</summary>
        /// <param name="defaultMode">The initial lexer mode.</param>
        public TokenizationState(LexerMode defaultMode) => Modes.Push(defaultMode);

        /// <summary>The mode stack; its top is the current mode.</summary>
        public Stack<LexerMode> Modes { get; } = new();

        /// <summary>The text accumulated by <c>more</c> commands since the last emitted token.</summary>
        public StringBuilder MoreText { get; } = new();

        /// <summary>The start position of the pending <c>more</c> text, or -1.</summary>
        public int MoreStartPos { get; set; } = -1;
    }

    /// <summary>Gets the resource limits applied to every tokenization of this engine.</summary>
    public ParserResourceLimits ResourceLimits => _resourceLimits;

    /// <summary>
    /// Gets the resource counters of the last tokenization that started on this engine, for internal diagnostics and
    /// resource probes only. The counters keep growing while that tokenization is being enumerated.
    /// </summary>
    internal ParserResourceBudget? LastResourceBudget { get; private set; }

    /// <summary>
    /// Tokenizes the full input stream with a strict forward-only reader.
    /// </summary>
    /// <param name="reader">Input text reader.</param>
    /// <param name="options">Optional lexer options.</param>
    /// <param name="diagnostics">Optional diagnostics sink.</param>
    /// <param name="filePath">Optional source file path for diagnostics.</param>
    /// <returns>Token stream including non-default channels.</returns>
    /// <exception cref="ParserResourceLimitException">
    /// Thrown during enumeration when the tokenization exceeds one of <see cref="ResourceLimits"/> (input characters,
    /// emitted tokens, matching steps, matching depth) or the remaining execution stack is insufficient. Each
    /// enumeration owns a private budget, enforced while tokens are produced rather than after they are materialized.
    /// </exception>
    public IEnumerable<Token> Tokenize(
        TextReader reader,
        LexerEngineOptions? options = null,
        DiagnosticBag? diagnostics = null,
        string? filePath = null)
    {
        options ??= new LexerEngineOptions();
        TextReaderBuffer? inputForOffset = null;
        var budget = new ParserResourceBudget(_resourceLimits, ParserResourcePhase.Lexer, () => inputForOffset?.Position);
        var input = new TextReaderBuffer(reader, budget);
        inputForOffset = input;
        LastResourceBudget = budget;
        try
        {
            foreach (Token token in TokenizeBuffered(input, budget, options, diagnostics, filePath))
            {
                yield return token;
            }
        }
        finally
        {
            // LastResourceBudget outlives the enumeration (a CompiledGrammar keeps its last engine for diagnostics): drop
            // the budget's only path to the reader so that the input text is not retained once the tokenization ends.
            inputForOffset = null;
        }
    }

    /// <summary>Produces the tokens of one tokenization, with its private <see cref="TokenizationState"/>.</summary>
    /// <param name="input">The buffered input of the tokenization.</param>
    /// <param name="budget">The budget of the tokenization.</param>
    /// <param name="options">The lexer options.</param>
    /// <param name="diagnostics">Optional diagnostics sink.</param>
    /// <param name="filePath">Optional source file path for diagnostics.</param>
    /// <returns>Token stream including non-default channels.</returns>
    private IEnumerable<Token> TokenizeBuffered(
        TextReaderBuffer input,
        ParserResourceBudget budget,
        LexerEngineOptions options,
        DiagnosticBag? diagnostics,
        string? filePath)
    {
        var emittedTokens = new List<Token>();

        ValidateExtensions(options.Extensions, diagnostics, filePath);

        var state = new TokenizationState(GetDefaultMode());

        while (!input.IsEnd)
        {
            var mode = state.Modes.Peek();

            foreach (Token extensionToken in RunTryReadTokensExtensions(options.Extensions, input, emittedTokens, mode.Name, diagnostics, filePath))
            {
                budget.ChargeToken();
                emittedTokens.Add(extensionToken);
                yield return extensionToken;
            }

            if (input.IsEnd)
            {
                break;
            }

            var (match, rule, commands, actions) = MatchLongest(input, mode, filePath, budget);
            if (match is null)
            {
                int bad = input.Peek(0);
                var text = bad < 0 ? string.Empty : ((char)bad).ToString();
                var span = new SourceSpan(input.Position, 1, input.Line, input.Column, filePath);
                diagnostics?.AddWithContext(ParserDiagnostics.ParseFailure, span.Position, span.Length, null, null, $"Unrecognized character '{text}'.");
                input.Consume();
                var errorToken = new Token(span, "ERROR", mode.Name, DefaultChannel, text);
                budget.ChargeToken();
                emittedTokens.Add(errorToken);
                yield return errorToken;
                continue;
            }

            string tokenText = BuildText(input, match.Length);
            input.Consume(match.Length);
            var token = new Token(match, rule!.Name, mode.Name, DefaultChannel, tokenText);

            LexerActionExecutionResult actionResult = ExecuteLexerActions(actions, ref token);
            ApplyLexerActionMode(state, actionResult, token, diagnostics);
            bool skip = ExecuteLexerCommands(state, commands, ref token, diagnostics);
            if (rule.IsFragment || skip)
            {
                continue;
            }

            if (state.MoreText.Length > 0)
            {
                var combinedSpan = new SourceSpan(state.MoreStartPos, token.Span.Position + token.Span.Length - state.MoreStartPos, token.Span.Line, token.Span.Column, filePath);
                token = token with { Span = combinedSpan, Text = state.MoreText + token.Text };
                state.MoreText.Clear();
                state.MoreStartPos = -1;
            }

            ValidateTokenEmission(token, diagnostics, filePath);

            budget.ChargeToken();
            emittedTokens.Add(token);
            yield return token;

            foreach (Token extensionToken in RunAfterTokenExtensions(options.Extensions, token, input, emittedTokens, mode.Name, diagnostics, filePath))
            {
                budget.ChargeToken();
                emittedTokens.Add(extensionToken);
                yield return extensionToken;
            }
        }

        foreach (Token endToken in RunEndOfInputExtensions(options.Extensions, input, emittedTokens, state.Modes.Peek().Name, diagnostics, filePath))
        {
            budget.ChargeToken();
            emittedTokens.Add(endToken);
            yield return endToken;
        }

    }

    private void ValidateExtensions(IReadOnlyList<ILexerExtension> extensions, DiagnosticBag? diagnostics, string? filePath)
    {
        if (_definition.DeclaredTokens.Count > 0 && _definition.ExtensionBindings.Count == 0)
        {
            ThrowValidation(diagnostics, filePath, 1, 1, null, "UP2001", "tokens { ... } requires superClass / extension binding.");
        }

        if (_definition.ExtensionBindings.Count > 0 && extensions.Count == 0)
        {
            ThrowValidation(diagnostics, filePath, 1, 1, null, "UP2002", "superClass extension binding exists but no ILexerExtension is configured.");
        }
    }

    private IEnumerable<Token> RunTryReadTokensExtensions(IReadOnlyList<ILexerExtension> extensions, TextReaderBuffer input, IReadOnlyList<Token> emittedTokens, string modeName, DiagnosticBag? diagnostics, string? filePath)
    {
        foreach (ILexerExtension extension in extensions)
        {
            int startPosition = input.Position;
            var context = new LexerExtensionContext(_definition, input, emittedTokens, modeName);
            var tokens = extension.TryReadTokens(context);
            if (tokens is null)
            {
                ThrowValidation(diagnostics, filePath, input.Line, input.Column, null, "UP2102", $"Extension '{extension.GetType().Name}' returned null from TryReadTokens.");
            }

            int consumedFromExtension = 0;
            bool emitted = false;
            foreach (Token token in tokens)
            {
                emitted = true;
                ValidateTokenEmission(token, diagnostics, filePath);
                int end = token.Span.Position + token.Span.Length;
                consumedFromExtension = Math.Max(consumedFromExtension, end - startPosition);
                yield return token;
            }

            if (emitted)
            {
                if (consumedFromExtension <= 0)
                {
                    ThrowValidation(diagnostics, filePath, input.Line, input.Column, null, "UP2103", $"Extension '{extension.GetType().Name}' emitted token(s) without consuming input.");
                }

                input.Consume(consumedFromExtension);
            }
        }
    }

    private IEnumerable<Token> RunAfterTokenExtensions(IReadOnlyList<ILexerExtension> extensions, Token token, TextReaderBuffer input, IReadOnlyList<Token> emittedTokens, string modeName, DiagnosticBag? diagnostics, string? filePath)
    {
        foreach (ILexerExtension extension in extensions)
        {
            var context = new LexerExtensionContext(_definition, input, emittedTokens, modeName);
            var extra = extension.OnAfterToken(token, context);
            if (extra is null)
            {
                ThrowValidation(diagnostics, filePath, token.Span.Line, token.Span.Column, token.Span, "UP2104", $"Extension '{extension.GetType().Name}' returned null from OnAfterToken.");
            }

            foreach (Token extraToken in extra)
            {
                ValidateTokenEmission(extraToken, diagnostics, filePath);
                yield return extraToken;
            }
        }
    }

    private IEnumerable<Token> RunEndOfInputExtensions(IReadOnlyList<ILexerExtension> extensions, TextReaderBuffer input, IReadOnlyList<Token> emittedTokens, string modeName, DiagnosticBag? diagnostics, string? filePath)
    {
        foreach (ILexerExtension extension in extensions)
        {
            var context = new LexerExtensionContext(_definition, input, emittedTokens, modeName);
            var extra = extension.OnEndOfInput(context);
            if (extra is null)
            {
                ThrowValidation(diagnostics, filePath, input.Line, input.Column, null, "UP2105", $"Extension '{extension.GetType().Name}' returned null from OnEndOfInput.");
            }

            foreach (Token extraToken in extra)
            {
                ValidateTokenEmission(extraToken, diagnostics, filePath);
                yield return extraToken;
            }
        }
    }

    private void ValidateTokenEmission(Token token, DiagnosticBag? diagnostics, string? filePath)
    {
        if (token.Span.Position < 0 || token.Span.Length < 0 || token.Span.Line < 1 || token.Span.Column < 1)
        {
            ThrowValidation(diagnostics, filePath, Math.Max(1, token.Span.Line), Math.Max(1, token.Span.Column), token.Span, "UP2106", $"Invalid token span for '{token.RuleName}'.");
        }

        if (!_definition.AllRules.ContainsKey(token.RuleName) && !_definition.DeclaredTokens.Contains(token.RuleName) && token.RuleName != "ERROR")
        {
            ThrowValidation(diagnostics, filePath, token.Span.Line, token.Span.Column, token.Span, "UP2100", $"Unknown emitted token '{token.RuleName}'.");
        }

        if (!_definition.DeclaredChannels.Contains(token.Channel) && token.Channel is not (DefaultChannel or HiddenChannel))
        {
            ThrowValidation(diagnostics, filePath, token.Span.Line, token.Span.Column, token.Span, "UP2101", $"Unknown channel '{token.Channel}'.");
        }
    }

    /// <summary>
    /// The candidate rules of every mode, in declaration order, without fragments and pure-literal rules (those are
    /// matched by the keyword trie). Built once from the immutable definition (see <see cref="Preparation"/>) instead of
    /// being filtered and sorted again for every token.
    /// </summary>
    private readonly IReadOnlyDictionary<string, Rule[]> _candidateRulesByMode;

    /// <summary>Builds <see cref="_candidateRulesByMode"/>.</summary>
    /// <param name="parserDefinition">The definition.</param>
    /// <returns>The candidate rules per mode name.</returns>
    private static IReadOnlyDictionary<string, Rule[]> BuildCandidateRules(ParserDefinition parserDefinition)
    {
        var result = new Dictionary<string, Rule[]>(StringComparer.Ordinal);
        foreach (var mode in parserDefinition.Modes)
        {
            // The first mode of a name wins, as in GetDefaultMode and SetCurrentMode.
            if (result.ContainsKey(mode.Name))
            {
                continue;
            }

            result[mode.Name] = mode.Rules
                .OrderBy(static r => r.DeclarationOrder)
                .Where(static r => !r.IsFragment && !IsPureLiteralRule(r))
                .ToArray();
        }

        return result;
    }

    private (SourceSpan? Span, Rule? Rule, List<Model.LexerCommand> Commands, List<LexerActionOccurrence> Actions) MatchLongest(TextReaderBuffer input, LexerMode mode, string? filePath, ParserResourceBudget budget)
    {
        SourceSpan? best = null;
        Rule? bestRule = null;
        List<Model.LexerCommand> bestCommands = [];
        List<LexerActionOccurrence> bestActions = [];
        // Every mode on the mode stack comes from definition.Modes (default mode, mode, pushMode), so its name selects
        // exactly its precomputed candidates.
        Rule[] candidates = _candidateRulesByMode.TryGetValue(mode.Name, out var precomputed)
            ? precomputed
            : mode.Rules.OrderBy(static r => r.DeclarationOrder).Where(static r => !r.IsFragment && !IsPureLiteralRule(r)).ToArray();

        // One pair of scratch buffers serves every candidate rule: a failed candidate's commands and actions are cleared
        // before the next one, and only the current best candidate's entries are copied out, so no failed branch leaks.
        var commands = new List<Model.LexerCommand>();
        var actions = new List<LexerActionOccurrence>();

        if (_keywordTrieByMode.TryGetValue(mode.Name, out var trie) && !trie.IsEmpty)
        {
            var (span, rule) = trie.TryMatch(input, mode.Name, filePath);
            if (span is not null)
            {
                best = span;
                bestRule = rule;
            }
        }

        foreach (var rule in candidates) // array foreach: no enumerator allocation
        {
            commands.Clear();
            actions.Clear();
            if (TryMatchContent(input, rule.Content, 0, commands, actions, rule, budget, out int length) && length > 0)
            {
                if (best is null || length > best.Length)
                {
                    best = new SourceSpan(input.Position, length, input.Line, input.Column, filePath);
                    bestRule = rule;
                    bestCommands = new List<Model.LexerCommand>(commands);
                    bestActions = new List<LexerActionOccurrence>(actions);
                }
            }
        }

        return (best, bestRule, bestCommands, bestActions);
    }

    private readonly record struct LexerMatchResult(bool Matched, int Consumed);

    private delegate LexerMatchResult ContentMatcher(
        LexerEngine engine, TextReaderBuffer input, RuleContent content,
        int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext,
        ParserResourceBudget budget);

    /// <summary>Maps each concrete <see cref="RuleContent"/> type to its lexer match handler.</summary>
    private static readonly Dictionary<Type, ContentMatcher> ContentMatchers = new()
    {
        [typeof(LiteralMatch)] = static (e, input, c, offset, _, _, _, _, _) =>
            e.MatchLiteralContent(input, (LiteralMatch)c, offset),
        [typeof(RangeMatch)] = static (e, input, c, offset, _, _, _, _, _) =>
            e.MatchRangeContent(input, (RangeMatch)c, offset),
        [typeof(CharSetMatch)] = static (e, input, c, offset, _, _, _, _, _) =>
            e.MatchCharSetContent(input, (CharSetMatch)c, offset),
        [typeof(AnyChar)] = static (_, input, _, offset, _, _, _, _, _) =>
            MatchAnyCharContent(input, offset),
        [typeof(RuleRef)] = static (e, input, c, offset, commands, actions, _, _, budget) =>
            e.MatchRuleRefContent(input, (RuleRef)c, offset, commands, actions, budget),
        [typeof(Sequence)] = static (e, input, c, offset, commands, actions, rule, indexContext, budget) =>
            e.MatchSequenceContent(input, (Sequence)c, offset, commands, actions, rule, indexContext, budget),
        [typeof(Alternation)] = static (e, input, c, offset, commands, actions, rule, indexContext, budget) =>
            e.MatchAlternationContent(input, (Alternation)c, offset, commands, actions, rule, indexContext, budget),
        [typeof(Alternative)] = static (e, input, c, offset, commands, actions, rule, indexContext, budget) =>
            e.MatchAlternativeContent(input, (Alternative)c, offset, commands, actions, rule, indexContext, budget),
        [typeof(Quantifier)] = static (e, input, c, offset, commands, actions, rule, indexContext, budget) =>
            e.MatchQuantifierContent(input, (Quantifier)c, offset, commands, actions, rule, indexContext, budget),
        [typeof(Negation)] = static (e, input, c, offset, _, _, _, _, budget) =>
            e.MatchNegationContent(input, (Negation)c, offset, budget),
        [typeof(LexerCommand)] = static (_, _, c, _, commands, _, _, _, _) =>
            MatchLexerCommandContent((LexerCommand)c, commands),
        [typeof(EmbeddedAction)] = static (_, _, c, _, _, actions, rule, indexContext, _) =>
            MatchEmbeddedActionContent((EmbeddedAction)c, actions, rule, indexContext),
        [typeof(ValidatingPredicate)] = static (e, _, c, _, _, _, rule, indexContext, _) =>
            e.MatchValidatingPredicateContent((ValidatingPredicate)c, rule, indexContext),
    };

    private bool TryMatchContent(TextReaderBuffer input, RuleContent content, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, ParserResourceBudget budget, out int consumed)
    {
        return TryMatchContent(input, content, offset, commands, actions, rule, LexerMatchIndexContext.Initial, budget, out consumed);
    }

    /// <summary>
    /// Dispatches one rule-content match. This is the guarded recursion boundary of the lexer: every recursive matching
    /// path (rule references, fragments, sequences, alternations, quantifiers, negations) passes through it, so it
    /// charges one lexer step and one depth level and checks the execution stack before matching.
    /// </summary>
    private bool TryMatchContent(TextReaderBuffer input, RuleContent content, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext, ParserResourceBudget budget, out int consumed)
    {
        if (ContentMatchers.TryGetValue(content.GetType(), out var matcher))
        {
            budget.ChargeStep();
            budget.EnterDepth();
            try
            {
                var result = matcher(this, input, content, offset, commands, actions, rule, indexContext, budget);
                consumed = result.Consumed;
                return result.Matched;
            }
            finally
            {
                budget.ExitDepth();
            }
        }

        consumed = 0;
        return false;
    }

    private bool TryMatchQuantifier(TextReaderBuffer input, Quantifier quant, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext, ParserResourceBudget budget, out int consumed)
    {
        int count = 0;
        int total = 0;

        // Nothing of the sequence follows a non-greedy quantifier that reaches this method: it stops at its minimum.
        // MatchNonGreedyContent extends the others until what follows them matches.
        while ((quant.Max is null || count < quant.Max.Value) && (quant.Greedy || count < quant.Min))
        {
            // Isolate each iteration so that commands from a failed attempt — or from
            // an attempt that matched zero characters — never reach the caller's list.
            var iterationCommands = commands is null ? null : new List<Model.LexerCommand>();
            var iterationActions = actions is null ? null : new List<LexerActionOccurrence>();
            if (!TryMatchContent(input, quant.Inner, offset + total, iterationCommands, iterationActions, rule, indexContext, budget, out int inner))
            {
                break;
            }

            if (inner == 0)
            {
                // A required repetition is satisfied by a match without progress (EOF), and so are the following ones: it is kept
                // once. An optional one adds nothing. Either way the loop ends, since repeating it would never end.
                if (count < quant.Min)
                {
                    commands?.AddRange(iterationCommands!);
                    actions?.AddRange(iterationActions!);
                    count = quant.Min;
                }

                break;
            }

            commands?.AddRange(iterationCommands!);
            actions?.AddRange(iterationActions!);
            total += inner;
            count++;
        }

        consumed = total;
        return count >= quant.Min;
    }

    /// <summary>Matches a literal string at <paramref name="offset"/> using the current case-sensitivity setting.</summary>
    private LexerMatchResult MatchLiteralContent(TextReaderBuffer input, LiteralMatch lit, int offset)
    {
        int consumed = TryMatchLiteral(input, lit.Value, offset, _caseInsensitive) ? lit.Value.Length : 0;
        return new(consumed > 0 || lit.Value.Length == 0, consumed);
    }

    /// <summary>Matches a single character within an inclusive character range.</summary>
    private LexerMatchResult MatchRangeContent(TextReaderBuffer input, RangeMatch range, int offset)
    {
        int ch = input.Peek(offset);
        bool matched = ch >= 0 && IsCharInRange((char)ch, range.From, range.To, _caseInsensitive);
        return new(matched, matched ? 1 : 0);
    }

    /// <summary>Matches a single character that is (or is not, when negated) a member of an explicit set.</summary>
    private LexerMatchResult MatchCharSetContent(TextReaderBuffer input, CharSetMatch set, int offset)
    {
        int ch = input.Peek(offset);
        if (ch >= 0)
        {
            bool inSet = IsCharInSet(set.Chars, (char)ch, _caseInsensitive);
            if (set.Negated ? !inSet : inSet)
            {
                return new(true, 1);
            }
        }

        return new(false, 0);
    }

    /// <summary>Matches any single character (the <c>.</c> wildcard) at <paramref name="offset"/>.</summary>
    private static LexerMatchResult MatchAnyCharContent(TextReaderBuffer input, int offset)
    {
        int consumed = input.Peek(offset) >= 0 ? 1 : 0;
        return new(consumed == 1, consumed);
    }

    /// <summary>
    /// Resolves and matches a rule reference, guarding against direct left-recursion
    /// via the active-rule-refs set.
    /// </summary>
    private LexerMatchResult MatchRuleRefContent(TextReaderBuffer input, RuleRef ruleRef, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, ParserResourceBudget budget)
    {
        if (!_definition.AllRules.TryGetValue(ruleRef.RuleName, out var referenced))
        {
            return new(ruleRef.RuleName == EndOfInput.Name && input.Peek(offset) < 0, 0);
        }

        var key = (ruleRef.RuleName, offset);
        if (!_activeRuleRefs.Add(key))
        {
            return new(false, 0);
        }

        try
        {
            bool matched = TryMatchContent(input, referenced.Content, offset, commands, actions, referenced, LexerMatchIndexContext.Initial, budget, out int consumed);
            return new(matched, consumed);
        }
        finally
        {
            _activeRuleRefs.Remove(key);
        }
    }

    /// <summary>
    /// Matches all items in a sequence in order.
    /// Commands are accumulated in a local buffer and flushed to <paramref name="commands"/>
    /// only when the entire sequence succeeds — ensuring that a partially-matched but
    /// ultimately failed sequence never leaks commands into the caller's list.
    /// </summary>
    private LexerMatchResult MatchSequenceContent(TextReaderBuffer input, Sequence seq, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext, ParserResourceBudget budget)
        => MatchSequenceItems(input, seq, 0, offset, commands, actions, rule, indexContext, budget);

    /// <summary>Matches the items of a sequence from one of them, as described by <see cref="MatchSequenceContent"/>.</summary>
    /// <param name="input">The input to match.</param>
    /// <param name="seq">The sequence.</param>
    /// <param name="firstItem">The index of the first item to match.</param>
    /// <param name="offset">The offset of this item from the current position of the input.</param>
    /// <param name="commands">Receives the commands of the items when they all match, or null to ignore them.</param>
    /// <param name="actions">Receives the actions of the items when they all match, or null to ignore them.</param>
    /// <param name="rule">The rule that contains the sequence.</param>
    /// <param name="indexContext">The hook indexes of the sequence.</param>
    /// <param name="budget">The budget of the tokenization.</param>
    /// <returns>Whether the items match, and the number of characters they consume.</returns>
    private LexerMatchResult MatchSequenceItems(TextReaderBuffer input, Sequence seq, int firstItem, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext, ParserResourceBudget budget)
    {
        // Accumulate into a local buffer so that commands from partially-matched
        // items are never visible to the caller when the sequence ultimately fails.
        // Only flush to `commands` when every item has succeeded.
        var local = commands is null ? null : new List<Model.LexerCommand>();
        var localActions = actions is null ? null : new List<LexerActionOccurrence>();
        int total = 0;
        for (int index = firstItem; index < seq.Items.Count; index++)
        {
            RuleContent item = seq.Items[index];
            var itemIndexContext = indexContext with { ElementIndex = index };
            if (item is Quantifier { Greedy: false } quantifier && index < seq.Items.Count - 1)
            {
                // The items that follow are matched recursively, without passing through TryMatchContent: a depth level is
                // charged and the execution stack is checked here, for each non-greedy quantifier of the sequence.
                LexerMatchResult end;
                budget.EnterDepth();
                try
                {
                    end = MatchNonGreedyContent(input, seq, index, quantifier, offset + total, local, localActions, rule, indexContext, budget);
                }
                finally
                {
                    budget.ExitDepth();
                }

                if (!end.Matched)
                {
                    return new(false, 0);
                }

                total += end.Consumed;
                break;
            }

            if (!TryMatchContent(input, item, offset + total, local, localActions, rule, itemIndexContext, budget, out int part))
            {
                return new(false, 0);
            }

            total += part;
        }

        commands?.AddRange(local!);
        actions?.AddRange(localActions!);
        return new(true, total);
    }

    /// <summary>
    /// Matches a non-greedy quantifier and the items that follow it in its sequence: the quantifier is repeated as few times as
    /// possible, until these items match.
    /// </summary>
    /// <param name="input">The input to match.</param>
    /// <param name="seq">The sequence that contains the quantifier.</param>
    /// <param name="index">The index of the quantifier in the sequence.</param>
    /// <param name="quantifier">The quantifier.</param>
    /// <param name="offset">The offset of the quantifier from the current position of the input.</param>
    /// <param name="commands">Receives the commands of the repetitions and of the items that follow; the caller drops them on failure.</param>
    /// <param name="actions">Receives the actions of the repetitions and of the items that follow; the caller drops them on failure.</param>
    /// <param name="rule">The rule that contains the sequence.</param>
    /// <param name="indexContext">The hook indexes of the sequence.</param>
    /// <param name="budget">The budget of the tokenization.</param>
    /// <returns>Whether the quantifier and the items that follow it match, and the number of characters they consume.</returns>
    private LexerMatchResult MatchNonGreedyContent(TextReaderBuffer input, Sequence seq, int index, Quantifier quantifier, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext, ParserResourceBudget budget)
    {
        var quantifierIndexContext = indexContext with { ElementIndex = index };
        int total = 0;
        for (int count = 0; ; count++)
        {
            // A step is charged for each attempt, so that the work of a long repetition stays bounded.
            budget.ChargeStep();
            if (count >= quantifier.Min)
            {
                LexerMatchResult end = MatchSequenceItems(input, seq, index + 1, offset + total, commands, actions, rule, indexContext, budget);
                if (end.Matched)
                {
                    return new(true, total + end.Consumed);
                }
            }

            if (count == quantifier.Max
                || !TryMatchContent(input, quantifier.Inner, offset + total, commands, actions, rule, quantifierIndexContext, budget, out int inner))
            {
                return new(false, 0);
            }

            if (inner == 0)
            {
                // A repetition without progress (EOF) satisfies the minimum, and repeating it again would change nothing.
                if (count >= quantifier.Min)
                {
                    return new(false, 0);
                }

                count = quantifier.Min - 1;
            }

            total += inner;
        }
    }

    /// <summary>
    /// Tries each alternative in order using an isolated branch buffer.
    /// The branch buffer is merged into <paramref name="commands"/> only when
    /// an alternative succeeds; failed alternatives are discarded without side-effects.
    /// </summary>
    private LexerMatchResult MatchAlternationContent(TextReaderBuffer input, Alternation alternation, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext, ParserResourceBudget budget)
    {
        for (int index = 0; index < alternation.Alternatives.Count; index++)
        {
            Alternative alt = alternation.Alternatives[index];
            var branch = commands is null ? null : new List<Model.LexerCommand>();
            var branchActions = actions is null ? null : new List<LexerActionOccurrence>();
            var branchIndexContext = indexContext with { AlternativeIndex = index, ElementIndex = -1 };
            if (TryMatchContent(input, alt.Content, offset, branch, branchActions, rule, branchIndexContext, budget, out int altLen))
            {
                commands?.AddRange(branch!);
                actions?.AddRange(branchActions!);
                return new(true, altLen);
            }
        }

        return new(false, 0);
    }

    /// <summary>Delegates to the content of a single <see cref="Alternative"/>.</summary>
    private LexerMatchResult MatchAlternativeContent(TextReaderBuffer input, Alternative alternative, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext, ParserResourceBudget budget)
    {
        bool matched = TryMatchContent(input, alternative.Content, offset, commands, actions, rule, indexContext, budget, out int consumed);
        return new(matched, consumed);
    }

    /// <summary>Delegates to <see cref="TryMatchQuantifier"/> and wraps the result.</summary>
    private LexerMatchResult MatchQuantifierContent(TextReaderBuffer input, Quantifier quant, int offset, List<Model.LexerCommand>? commands, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext, ParserResourceBudget budget)
    {
        bool matched = TryMatchQuantifier(input, quant, offset, commands, actions, rule, indexContext, budget, out int consumed);
        return new(matched, consumed);
    }

    /// <summary>Implements the <c>~</c> negation operator: succeeds when the inner element does not match.</summary>
    private LexerMatchResult MatchNegationContent(TextReaderBuffer input, Negation neg, int offset, ParserResourceBudget budget)
    {
        if (!TryMatchContent(input, neg.Inner, offset, null, null, null, budget, out _) && input.Peek(offset) >= 0)
        {
            return new(true, 1);
        }

        return new(false, 0);
    }

    /// <summary>Records a structured lexer command and always succeeds with zero consumed characters.</summary>
    private static LexerMatchResult MatchLexerCommandContent(LexerCommand cmd, List<Model.LexerCommand>? commands)
    {
        commands?.Add(cmd);
        return new(true, 0);
    }

    /// <summary>Evaluates a lexer predicate during matching and rejects the current path unless it is explicitly satisfied.</summary>
    private LexerMatchResult MatchValidatingPredicateContent(ValidatingPredicate predicate, Rule? rule, LexerMatchIndexContext indexContext)
    {
        if (rule is null)
        {
            return new(false, 0);
        }

        var context = new LexerPredicateEvaluationContext(rule, predicate.Code, indexContext.AlternativeIndex, indexContext.ElementIndex);
        LexerPredicateEvaluationOutcome outcome = _runtimeFeaturePolicy.LexerPredicateEvaluator.Evaluate(context);
        return new(outcome == LexerPredicateEvaluationOutcome.True, 0);
    }

    /// <summary>Records a lexer inline action for execution after the owning token rule is accepted.</summary>
    private static LexerMatchResult MatchEmbeddedActionContent(EmbeddedAction action, List<LexerActionOccurrence>? actions, Rule? rule, LexerMatchIndexContext indexContext)
    {
        if (rule is not null)
        {
            actions?.Add(new LexerActionOccurrence(rule, action.RawCode, indexContext.AlternativeIndex, indexContext.ElementIndex));
        }

        return new(true, 0);
    }

    /// <summary>Executes accepted lexer inline actions through the explicit runtime policy.</summary>
    private LexerActionExecutionResult ExecuteLexerActions(IReadOnlyList<LexerActionOccurrence> actions, ref Token token)
    {
        var result = new LexerActionExecutionResult();
        foreach (var action in actions)
        {
            _runtimeFeaturePolicy.LexerActionExecutor.Execute(new LexerActionExecutionContext(action.Rule, action.ActionCode, action.AlternativeIndex, action.ElementIndex, token.Text, token.RuleName, token.Channel, token.ModeName, token.Span.Line, token.Span.Column), result);
        }

        if (result.TokenType is not null)
        {
            token = token with { RuleName = result.TokenType };
        }

        if (result.Channel is not null)
        {
            token = token with { Channel = result.Channel };
        }

        return result;
    }

    /// <summary>Applies the bounded lexer mode mutation requested by accepted lexer actions.</summary>
    private void ApplyLexerActionMode(TokenizationState state, LexerActionExecutionResult result, Token token, DiagnosticBag? diagnostics)
    {
        if (result.Mode is null)
        {
            return;
        }

        SetCurrentMode(state, result.Mode, token, diagnostics, "mode");
    }

    /// <summary>Replaces the current lexer mode after validating that the requested mode exists.</summary>
    private void SetCurrentMode(TokenizationState state, string modeName, Token token, DiagnosticBag? diagnostics, string commandName)
    {
        var mode = _definition.Modes.FirstOrDefault(m => m.Name == modeName);
        if (mode is null)
        {
            diagnostics?.AddWithContext(ParserDiagnostics.UnknownLexerMode, token.Span.Position, token.Span.Length, null, null, modeName, commandName);
            return;
        }

        state.Modes.Pop();
        state.Modes.Push(mode);
    }

    /// <summary>Describes deterministic hook indexes while matching lexer rule content.</summary>
    private readonly record struct LexerMatchIndexContext(int AlternativeIndex, int ElementIndex)
    {
        /// <summary>Gets the default context used before a lexer alternation or sequence assigns indexes.</summary>
        public static LexerMatchIndexContext Initial { get; } = new(-1, -1);
    }

    /// <summary>Describes a lexer action collected while matching an accepted token rule.</summary>
    private sealed record LexerActionOccurrence(Rule Rule, string ActionCode, int AlternativeIndex, int ElementIndex);

    private bool ExecuteLexerCommands(TokenizationState state, List<Model.LexerCommand> commands, ref Token token, DiagnosticBag? diagnostics)
    {
        bool skip = false;
        bool more = false;
        foreach (var cmd in commands)
        {
            switch (cmd.Type)
            {
                case LexerCommandType.Skip:
                    skip = true;
                    break;
                case LexerCommandType.More:
                    more = true;
                    break;
                case LexerCommandType.PushMode:
                    if (cmd.Argument is not null)
                    {
                        var mode = _definition.Modes.FirstOrDefault(m => m.Name == cmd.Argument);
                        if (mode is null)
                        {
                            diagnostics?.AddWithContext(ParserDiagnostics.UnknownLexerMode, token.Span.Position, token.Span.Length, null, null, cmd.Argument, "pushMode");
                        }
                        else
                        {
                            state.Modes.Push(mode);
                        }
                    }

                    break;
                case LexerCommandType.PopMode:
                    if (state.Modes.Count > 1)
                    {
                        state.Modes.Pop();
                    }

                    break;
                case LexerCommandType.Mode:
                    if (cmd.Argument is not null)
                    {
                        SetCurrentMode(state, cmd.Argument, token, diagnostics, "mode");
                    }

                    break;
                case LexerCommandType.Channel:
                    if (cmd.Argument is not null)
                    {
                        token = token with { Channel = cmd.Argument };
                    }

                    break;
                case LexerCommandType.Type:
                    if (cmd.Argument is not null)
                    {
                        token = token with { RuleName = cmd.Argument };
                    }

                    break;
            }
        }

        if (more)
        {
            if (state.MoreStartPos < 0)
            {
                state.MoreStartPos = token.Span.Position;
            }

            state.MoreText.Append(token.Text);
            return true;
        }

        return skip;
    }

    private LexerMode GetDefaultMode() =>
        _definition.Modes.FirstOrDefault(static mode => mode.Name == "DEFAULT_MODE") ?? _definition.Modes[0];

    private static bool IsPureLiteralRule(Rule rule) => rule.Content.Alternatives.All(static alternative => alternative.Content is LiteralMatch);

    private static bool TryMatchLiteral(TextReaderBuffer stream, string value, int offset, bool caseInsensitive)
    {
        for (int i = 0; i < value.Length; i++)
        {
            int source = stream.Peek(offset + i);
            if (source < 0 || !CharsEqual((char)source, value[i], caseInsensitive))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CharsEqual(char left, char right, bool caseInsensitive) =>
        caseInsensitive ? char.ToUpperInvariant(left) == char.ToUpperInvariant(right) : left == right;

    private static bool IsCharInRange(char value, char start, char end, bool caseInsensitive)
    {
        if (!caseInsensitive)
        {
            return value >= start && value <= end;
        }

        char normalizedValue = char.ToUpperInvariant(value);
        char normalizedStart = char.ToUpperInvariant(start);
        char normalizedEnd = char.ToUpperInvariant(end);
        return normalizedValue >= normalizedStart && normalizedValue <= normalizedEnd;
    }

    private static bool IsCharInSet(IReadOnlySet<char> chars, char value, bool caseInsensitive)
    {
        if (chars.Contains(value))
        {
            return true;
        }

        if (!caseInsensitive)
        {
            return false;
        }

        return chars.Contains(char.ToUpperInvariant(value)) || chars.Contains(char.ToLowerInvariant(value));
    }

    private static IReadOnlyDictionary<string, KeywordLookup> BuildKeywordTries(ParserDefinition parserDefinition, bool caseInsensitive)
    {
        var result = new Dictionary<string, KeywordLookup>(StringComparer.Ordinal);
        foreach (var mode in parserDefinition.Modes)
        {
            var trie = new KeywordLookup(caseInsensitive);
            foreach (var rule in mode.Rules)
            {
                if (rule.IsFragment || !IsPureLiteralRule(rule))
                {
                    continue;
                }

                foreach (var alt in rule.Content.Alternatives)
                {
                    trie.Add(((LiteralMatch)alt.Content).Value, rule);
                }
            }

            result[mode.Name] = trie;
        }

        return result;
    }

    private static string FormatError(string? filePath, int line, int column, string code, string message)
    {
        var path = string.IsNullOrWhiteSpace(filePath) ? "<input>" : filePath;
        return $"{path}({line},{column}): error {code}: {message}";
    }

    private static string BuildText(TextReaderBuffer input, int length)
    {
        if (length <= 0)
        {
            return string.Empty;
        }

        var chars = new char[length];
        for (int index = 0; index < length; index++)
        {
            int value = input.Peek(index);
            chars[index] = value < 0 ? '\0' : (char)value;
        }

        return new string(chars);
    }

    [DoesNotReturn]
    private static void ThrowValidation(
        DiagnosticBag? diagnostics,
        string? filePath,
        int line,
        int column,
        SourceSpan? span,
        string code,
        string message)
    {
        string formatted = FormatError(filePath, line, column, code, message);
        int? spanStart = IsValidDiagnosticSpan(span) ? span.Position : null;
        int? spanLength = IsValidDiagnosticSpan(span) ? span.Length : null;

        diagnostics?.AddWithContext(
            ParserDiagnostics.ParseFailure,
            spanStart,
            spanLength,
            null,
            null,
            formatted);
        throw new LexerValidationException(formatted);
    }

    /// <summary>
    /// Determines whether a lexer source span can be safely converted to a diagnostic span.
    /// </summary>
    /// <param name="span">Optional lexer source span to validate.</param>
    /// <returns><see langword="true"/> when the span has non-negative offset and length values; otherwise, <see langword="false"/>.</returns>
    private static bool IsValidDiagnosticSpan([NotNullWhen(true)] SourceSpan? span)
    {
        return span is not null && span.Position >= 0 && span.Length >= 0;
    }
}
