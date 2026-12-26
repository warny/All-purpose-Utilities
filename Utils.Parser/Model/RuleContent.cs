using System.Collections.Immutable;

namespace Utils.Parser.Model;

/// <summary>
/// Abstract root for all grammar elements that can appear inside a rule body.
/// Concrete subtypes fall into three categories:
/// tokenizer content (character-level matching), composite structures
/// (sequences, alternations, quantifiers), and meta-instructions
/// (predicates, embedded actions, lexer commands).
/// </summary>
public abstract record RuleContent;

// ─── Tokenizer leaves (operate directly on the character stream) ──────────────

/// <summary>
/// Base for all character-level match operations used inside lexer rules.
/// </summary>
public abstract record TokenizerContent : RuleContent;

/// <summary>
/// Matches an exact literal string, e.g. <c>'class'</c> or <c>'=='</c>.
/// </summary>
/// <param name="Value">The exact string to match.</param>
public record LiteralMatch(
    string Value
) : TokenizerContent;

/// <summary>
/// Matches any single character within an inclusive range, e.g. <c>'a'..'z'</c>.
/// </summary>
/// <param name="From">Inclusive lower bound of the character range.</param>
/// <param name="To">Inclusive upper bound of the character range.</param>
public record RangeMatch(
    char From,
    char To
) : TokenizerContent;

/// <summary>
/// Matches a single character that is (or is not) a member of an explicit set,
/// e.g. <c>[a-zA-Z_]</c> or <c>[^0-9]</c>.
/// </summary>
/// <param name="Chars">Set of characters that constitute the match class.</param>
/// <param name="Negated"><c>true</c> when the <c>^</c> negation prefix is present.</param>
public record CharSetMatch(
    IReadOnlySet<char> Chars,
    bool Negated
) : TokenizerContent
{
    /// <summary>Stores the immutable character set captured at construction time.</summary>
    private IReadOnlySet<char> _chars = Chars.ToImmutableHashSet();

    /// <summary>Gets the immutable character set captured at construction time.</summary>
    public IReadOnlySet<char> Chars
    {
        get => _chars;
        init => _chars = value.ToImmutableHashSet();
    }
}

/// <summary>
/// Matches any single character (the <c>.</c> wildcard in lexer rules).
/// </summary>
public record AnyChar : TokenizerContent;

// ─── Reference leaves ─────────────────────────────────────────────────────────

/// <summary>
/// A reference to another rule, either lexer or parser depending on context.
/// Optionally carries a label (<c>x=child</c> or <c>xs+=child</c>) and raw call-site argument text
/// preserved from <c>callee[...]</c> syntax.
/// Labels and raw arguments are metadata only: they are not evaluated, not bound automatically,
/// and do not populate invocation-frame parameters.
/// </summary>
/// <param name="RuleName">Name of the referenced rule.</param>
/// <param name="Label">Optional label assignment, or <c>null</c> when unlabeled.</param>
/// <param name="RawArguments">
/// Raw argument text preserved from a <c>callee[...]</c> call-site argument clause, or <c>null</c> when absent.
/// The outer brackets are excluded. This text is not evaluated and is not passed to child rule frames.
/// Use <c>SetNextRuleParameter(...)</c> for explicit parameter seeding.
/// </param>
public record RuleRef(
    string RuleName,
    RuleLabel? Label = null,
    string? RawArguments = null
) : RuleContent
{
    /// <summary>
    /// Gets the label name from the optional <see cref="Label"/>, or <c>null</c> when unlabeled.
    /// Metadata only: no implicit variable, typed field, or automatic binding is generated.
    /// </summary>
    public string? LabelName => Label?.Label;

    /// <summary>
    /// Gets the label kind derived from the optional <see cref="Label"/>.
    /// Returns <see cref="Runtime.ParserRuleReferenceLabelKind.None"/> when the reference is unlabeled.
    /// Metadata only: no ANTLR-compatible label access is implemented.
    /// </summary>
    public Runtime.ParserRuleReferenceLabelKind LabelKind =>
        Label is null
            ? Runtime.ParserRuleReferenceLabelKind.None
            : Label.IsAdditive
                ? Runtime.ParserRuleReferenceLabelKind.List
                : Runtime.ParserRuleReferenceLabelKind.Assignment;
}

/// <summary>
/// A label attached to a rule reference inside a parser alternative.
/// </summary>
/// <param name="Label">Label identifier (the left-hand side of <c>=</c> or <c>+=</c>).</param>
/// <param name="RuleName">Name of the referenced rule.</param>
/// <param name="IsAdditive">
/// <c>true</c> for additive labels (<c>+=</c>, accumulates into a list);
/// <c>false</c> for scalar labels (<c>=</c>, captures a single value).
/// </param>
public record RuleLabel(
    string Label,
    string RuleName,
    bool IsAdditive
);

/// <summary>
/// A lexer mode switch: <c>pushMode</c>, <c>popMode</c>, or <c>mode</c> directive.
/// </summary>
/// <param name="ModeName">Target mode name.</param>
/// <param name="Push"><c>true</c> for <c>pushMode</c>; <c>false</c> for <c>mode</c> or <c>popMode</c>.</param>
public record ModeSwitch(
    string ModeName,
    bool Push
) : RuleContent;

// ─── Semantic predicates ──────────────────────────────────────────────────────

/// <summary>
/// A validating semantic predicate <c>{ condition }?</c> placed before an element.
/// If the condition evaluates to <c>false</c> the enclosing alternative is rejected.
/// </summary>
/// <param name="Code">Raw predicate source code (without surrounding braces and the trailing <c>?</c>).</param>
public record ValidatingPredicate(
    string Code
) : RuleContent;

/// <summary>
/// A precedence predicate of the form <c>{ precpred(_ctx, n) }?</c>,
/// used by ANTLR4 to handle left-recursive rules.
/// The numeric level is parsed from the raw code rather than stored verbatim.
/// </summary>
/// <param name="Level">Precedence level extracted from the <c>precpred</c> call.</param>
public record PrecedencePredicate(
    int Level
) : RuleContent;

/// <summary>
/// A gating semantic predicate in ANTLR3 syntax: <c>{ condition }? =></c>.
/// Retained for compatibility with grammars that still use this older form.
/// </summary>
/// <param name="Code">Raw predicate source code.</param>
public record GatingPredicate(
    string Code
) : RuleContent;

// ─── Embedded actions ─────────────────────────────────────────────────────────

/// <summary>
/// Describes where in a grammar an embedded action or predicate was declared.
/// </summary>
public enum ActionContext
{
    /// <summary>Top-level grammar action: <c>@header { }</c>, <c>@members { }</c>.</summary>
    Grammar,
    /// <summary>Rule-level lifecycle action: <c>@init { }</c>, <c>@after { }</c>.</summary>
    Rule,
    /// <summary>Inline action embedded inside an alternative: <c>{ code }</c>.</summary>
    Alternative,
    /// <summary>Structured lexer command: <c>-> skip</c>, <c>-> channel(HIDDEN)</c>, <c>-> type(TOKEN)</c>.</summary>
    LexerCommand
}

/// <summary>
/// Describes where relative to the surrounding element an action appears.
/// </summary>
public enum ActionPosition
{
    /// <summary>Action precedes the element (e.g. <c>@init</c>).</summary>
    Before,
    /// <summary>Action follows the element (e.g. <c>@after</c>).</summary>
    After,
    /// <summary>Action is inlined directly inside an alternative.</summary>
    Inline
}

/// <summary>
/// A reference to a labelled value inside action code: <c>$e.text</c>, <c>$value</c>, <c>$ctx.start</c>.
/// </summary>
/// <param name="RuleLabel">Rule label prefix (the part before <c>.</c>), or <c>null</c> for direct references such as <c>$value</c>.</param>
/// <param name="Property">Property name (the part after <c>.</c>), or <c>null</c> when no property is accessed.</param>
public record LabelRef(
    string? RuleLabel,
    string? Property
);

/// <summary>
/// An opaque action block embedded in the grammar, captured with its context.
/// Label references (<c>$xxx</c>) are extracted from the raw code to allow
/// later resolution without re-parsing the action text.
/// </summary>
/// <param name="RawCode">Raw action source code (without surrounding braces).</param>
/// <param name="Context">Context in which the action was declared.</param>
/// <param name="Position">Position of the action relative to its surrounding element.</param>
/// <param name="Labels">Label references extracted from <see cref="RawCode"/>.</param>
public record EmbeddedAction(
    string RawCode,
    ActionContext Context,
    ActionPosition Position,
    IReadOnlyList<LabelRef> Labels
) : RuleContent
{
    /// <summary>Stores the immutable snapshot of label references.</summary>
    private IReadOnlyList<LabelRef> _labels = Labels.ToImmutableArray();

    /// <summary>Gets the immutable snapshot of label references.</summary>
    public IReadOnlyList<LabelRef> Labels
    {
        get => _labels;
        init => _labels = value.ToImmutableArray();
    }
}

/// <summary>
/// A structured lexer command such as <c>-> skip</c>, <c>-> channel(HIDDEN)</c>,
/// or <c>-> pushMode(MyMode)</c>.
/// Unlike <see cref="EmbeddedAction"/>, these commands have direct runtime semantics
/// and are not opaque code.
/// </summary>
/// <param name="Type">Type of the lexer command.</param>
/// <param name="Argument">Optional argument (e.g. channel name, mode name, token type name).</param>
public record LexerCommand(
    LexerCommandType Type,
    string? Argument
) : RuleContent;

/// <summary>
/// Identifies the kind of a structured lexer command.
/// </summary>
public enum LexerCommandType
{
    /// <summary>Discard the matched text; the token is not emitted.</summary>
    Skip,
    /// <summary>Append matched text to the next token rather than emitting a separate token.</summary>
    More,
    /// <summary>Assign the token to a named channel (e.g. <c>HIDDEN</c>).</summary>
    Channel,
    /// <summary>Override the token type.</summary>
    Type,
    /// <summary>Save the current mode and switch to a new one.</summary>
    PushMode,
    /// <summary>Return to the previously saved mode.</summary>
    PopMode,
    /// <summary>Switch unconditionally to a named mode.</summary>
    Mode
}

// ─── Composite structures ─────────────────────────────────────────────────────

/// <summary>
/// An ordered sequence of grammar elements that must all match in order: <c>A B C</c>.
/// </summary>
public record Sequence(IReadOnlyList<RuleContent> Items) : RuleContent
{
    /// <summary>Stores the immutable ordered snapshot of sequence items.</summary>
    private IReadOnlyList<RuleContent> _items = Items.ToImmutableArray();

    /// <summary>Gets the immutable ordered snapshot of sequence items.</summary>
    public IReadOnlyList<RuleContent> Items
    {
        get => _items;
        init => _items = value.ToImmutableArray();
    }
}

/// <summary>
/// A quantified repetition: <c>*</c>, <c>+</c>, <c>?</c>, or <c>{n,m}</c>.
/// <see cref="Greedy"/> is <c>true</c> by default; setting it to <c>false</c>
/// enables non-greedy matching (the <c>??</c>, <c>*?</c>, <c>+?</c> suffixes).
/// </summary>
/// <param name="Inner">The element to be repeated.</param>
/// <param name="Min">Minimum number of repetitions (0 for <c>*</c> and <c>?</c>, 1 for <c>+</c>).</param>
/// <param name="Max">Maximum number of repetitions, or <c>null</c> for unbounded (<c>*</c>, <c>+</c>).</param>
/// <param name="Greedy"><c>true</c> for greedy matching (default); <c>false</c> for non-greedy.</param>
public record Quantifier(
    RuleContent Inner,
    int Min,
    int? Max,
    bool Greedy = true
) : RuleContent;

/// <summary>
/// Negation of an element (<c>~expr</c>): matches any single token or character
/// that does <em>not</em> match <see cref="Inner"/>.
/// </summary>
public record Negation(RuleContent Inner) : RuleContent;

/// <summary>
/// A single alternative inside an <see cref="Alternation"/>, with its priority,
/// associativity, content, and optional label.
/// </summary>
/// <param name="Priority">Zero-based ordinal within the enclosing alternation; lower value = higher priority.</param>
/// <param name="Assoc">Associativity used for left-recursive disambiguation.</param>
/// <param name="Content">Body of this alternative (typically a <see cref="Sequence"/>).</param>
/// <param name="Label">Alternative label declared with <c>#</c>, e.g. <c>expr # AddExpr</c>.</param>
public record Alternative(
    int Priority,
    Associativity Assoc,
    RuleContent Content,
    string? Label = null
) : RuleContent;

/// <summary>
/// A set of mutually exclusive alternatives: <c>A | B | C</c>.
/// This is the top-level content of every <see cref="Rule"/>.
/// </summary>
public record Alternation(IReadOnlyList<Alternative> Alternatives) : RuleContent
{
    /// <summary>Stores the immutable ordered snapshot of alternatives.</summary>
    private IReadOnlyList<Alternative> _alternatives = Alternatives.ToImmutableArray();

    /// <summary>Gets the immutable ordered snapshot of alternatives.</summary>
    public IReadOnlyList<Alternative> Alternatives
    {
        get => _alternatives;
        init => _alternatives = value.ToImmutableArray();
    }
}

/// <summary>
/// Left/right/no associativity for an alternative, used when resolving
/// left-recursive ambiguity.
/// </summary>
public enum Associativity
{
    /// <summary>Left-associative (default).</summary>
    Left,
    /// <summary>Right-associative (<c>assoc=right</c> option).</summary>
    Right,
    /// <summary>Non-associative.</summary>
    None
}
