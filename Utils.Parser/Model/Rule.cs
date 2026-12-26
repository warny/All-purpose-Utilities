using System.Collections.Immutable;

namespace Utils.Parser.Model;

/// <summary>
/// Identifies whether a rule belongs to the lexer or parser.
/// </summary>
public enum RuleKind
{
    /// <summary>Lexer rule — matched against the character stream to produce tokens.</summary>
    Lexer,
    /// <summary>Parser rule — matched against the token stream to build parse-tree nodes.</summary>
    Parser,
    /// <summary>
    /// Kind has not yet been determined during resolution.
    /// Rules in this state are resolved by <c>RuleResolver</c> in a subsequent pass.
    /// </summary>
    Unresolved
}

/// <summary>
/// Key/value options attached to an individual rule:
/// <c>options { greedy=false; }</c>.
/// </summary>
public record RuleOptions(IReadOnlyDictionary<string, string> Values)
{
    /// <summary>Gets an immutable snapshot of the rule option values.</summary>
    private IReadOnlyDictionary<string, string> _values = Values.ToImmutableDictionary(StringComparer.Ordinal);

    /// <summary>Gets an immutable snapshot of the rule option values.</summary>
    public IReadOnlyDictionary<string, string> Values
    {
        get => _values;
        init => _values = value.ToImmutableDictionary(StringComparer.Ordinal);
    }
}

/// <summary>
/// A typed parameter declared on a parser rule:
/// <c>rule[int x, String y]</c>.
/// </summary>
/// <param name="Type">Declared parameter type (e.g. <c>"int"</c>).</param>
/// <param name="Name">Parameter name (e.g. <c>"x"</c>).</param>
public record RuleParameter(
    string Type,
    string Name
);

/// <summary>
/// A typed return value declared on a parser rule:
/// <c>rule returns [int value]</c>.
/// </summary>
/// <param name="Type">Declared return type (e.g. <c>"int"</c>).</param>
/// <param name="Name">Return value name (e.g. <c>"value"</c>).</param>
public record RuleReturn(
    string Type,
    string Name
);

/// <summary>
/// A parser rule local declaration preserved as passive metadata only.
/// </summary>
/// <param name="RawDeclaration">Raw local declaration text from the grammar, without semantic type binding.</param>
public record RuleLocal(
    string RawDeclaration
);

/// <summary>
/// A parser rule catch clause preserved as passive metadata only.
/// </summary>
/// <param name="RawArgument">Raw catch argument text from the grammar, without semantic type binding.</param>
/// <param name="RawAction">Raw catch action body from the grammar, without execution semantics.</param>
public record RuleCatchClause(
    string RawArgument,
    string RawAction
);

/// <summary>
/// Parser rule exception metadata preserved without runtime exception semantics.
/// </summary>
/// <param name="Throws">Raw exception names declared by a <c>throws</c> clause.</param>
/// <param name="CatchClauses">Raw catch clauses declared after the parser rule body.</param>
/// <param name="FinallyAction">Raw finally action body, or <c>null</c> when absent.</param>
public record RuleExceptionMetadata(
    IReadOnlyList<string> Throws,
    IReadOnlyList<RuleCatchClause> CatchClauses,
    string? FinallyAction
)
{
    /// <summary>Stores the immutable snapshot of declared exception names.</summary>
    private IReadOnlyList<string> _throws = Throws.ToImmutableArray();

    /// <summary>Gets the immutable snapshot of declared exception names.</summary>
    public IReadOnlyList<string> Throws
    {
        get => _throws;
        init => _throws = value.ToImmutableArray();
    }

    /// <summary>Stores the immutable snapshot of declared catch clauses.</summary>
    private IReadOnlyList<RuleCatchClause> _catchClauses = CatchClauses.ToImmutableArray();

    /// <summary>Gets the immutable snapshot of declared catch clauses.</summary>
    public IReadOnlyList<RuleCatchClause> CatchClauses
    {
        get => _catchClauses;
        init => _catchClauses = value.ToImmutableArray();
    }
}

/// <summary>
/// A single grammar rule — either a lexer rule (upper-case name by convention)
/// or a parser rule (lower-case name by convention).
/// </summary>
/// <param name="Name">Rule name as declared in the grammar (e.g. <c>"ID"</c>, <c>"expr"</c>).</param>
/// <param name="DeclarationOrder">
/// Zero-based position in the source file.
/// Used by <see cref="Utils.Parser.Runtime.LexerEngine"/> to break ties when two rules
/// match the same length: the rule with the lower declaration order wins.
/// </param>
/// <param name="IsFragment">
/// <c>true</c> when the <c>fragment</c> keyword is present.
/// Fragment rules are only usable from other lexer rules and are never emitted as tokens.
/// </param>
/// <param name="Content">The rule body as an <see cref="Alternation"/> of one or more alternatives.</param>
/// <param name="Options">Per-rule options block, or <c>null</c> when absent.</param>
/// <param name="Parameters">Typed parameters for parameterised parser rules, or <c>null</c>.</param>
/// <param name="Returns">Typed return specifications for parser rules with <c>returns</c>, or <c>null</c>.</param>
/// <param name="InitAction">Code executed before the rule body (<c>@init { }</c>), or <c>null</c>.</param>
/// <param name="AfterAction">Code executed after the rule body (<c>@after { }</c>), or <c>null</c>.</param>
/// <param name="Kind">
/// Whether this is a lexer or parser rule.
/// The default <see cref="RuleKind.Unresolved"/> value is valid before resolution.
/// </param>
/// <param name="Locals">Rule-level local declarations preserved as passive metadata, or <c>null</c> when absent.</param>
/// <param name="ExceptionMetadata">Rule-level exception metadata preserved as passive metadata, or <c>null</c> when absent.</param>
public record Rule(
    string Name,
    int DeclarationOrder,
    bool IsFragment,
    Alternation Content,
    RuleOptions? Options = null,
    IReadOnlyList<RuleParameter>? Parameters = null,
    IReadOnlyList<RuleReturn>? Returns = null,
    EmbeddedAction? InitAction = null,
    EmbeddedAction? AfterAction = null,
    RuleKind Kind = RuleKind.Unresolved,
    IReadOnlyList<RuleLocal>? Locals = null,
    RuleExceptionMetadata? ExceptionMetadata = null
)
{
    /// <summary>Stores the immutable snapshot of parameters, or <c>null</c> when absent.</summary>
    private IReadOnlyList<RuleParameter>? _parameters = Parameters?.ToImmutableArray();

    /// <summary>Gets the immutable snapshot of parameters, or <c>null</c> when absent.</summary>
    public IReadOnlyList<RuleParameter>? Parameters
    {
        get => _parameters;
        init => _parameters = value?.ToImmutableArray();
    }

    /// <summary>Stores the immutable snapshot of returns, or <c>null</c> when absent.</summary>
    private IReadOnlyList<RuleReturn>? _returns = Returns?.ToImmutableArray();

    /// <summary>Gets the immutable snapshot of returns, or <c>null</c> when absent.</summary>
    public IReadOnlyList<RuleReturn>? Returns
    {
        get => _returns;
        init => _returns = value?.ToImmutableArray();
    }

    /// <summary>Stores the immutable snapshot of locals, or <c>null</c> when absent.</summary>
    private IReadOnlyList<RuleLocal>? _locals = Locals?.ToImmutableArray();

    /// <summary>Gets the immutable snapshot of locals, or <c>null</c> when absent.</summary>
    public IReadOnlyList<RuleLocal>? Locals
    {
        get => _locals;
        init => _locals = value?.ToImmutableArray();
    }
}
