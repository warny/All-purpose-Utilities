using System.Collections.Immutable;

namespace Utils.Parser.Model;

/// <summary>
/// Indicates the kind of grammar declared in a <c>.g4</c> file.
/// </summary>
public enum GrammarType
{
    /// <summary>Grammar contains both lexer and parser rules (<c>grammar Foo;</c>).</summary>
    Combined,
    /// <summary>Grammar contains only lexer rules (<c>lexer grammar Foo;</c>).</summary>
    Lexer,
    /// <summary>Grammar contains only parser rules (<c>parser grammar Foo;</c>).</summary>
    Parser
}

/// <summary>
/// Represents the key/value pairs declared in an <c>options { ... }</c> block,
/// such as <c>tokenVocab=MyLexer</c> or <c>superClass=MyBase</c>.
/// </summary>
public record GrammarOptions(IReadOnlyDictionary<string, string> Values)
{
    private IReadOnlyDictionary<string, string> _values = Values.ToImmutableDictionary(StringComparer.Ordinal);

    /// <summary>Gets an immutable ordinal snapshot of grammar option values.</summary>
    public IReadOnlyDictionary<string, string> Values
    {
        get => _values;
        init => _values = value.ToImmutableDictionary(StringComparer.Ordinal);
    }
}

/// <summary>
/// Represents normalized and runtime-consumable grammar options.
/// </summary>
public sealed record EffectiveGrammarOptions
{
    /// <summary>Gets the optional token vocabulary dependency grammar name.</summary>
    public string? TokenVocab { get; init; }

    /// <summary>Gets the optional parser base class declared through <c>superClass</c>.</summary>
    public string? ParserSuperClass { get; init; }

    /// <summary>Gets the optional lexer base class declared through <c>superClass</c>.</summary>
    public string? LexerSuperClass { get; init; }

    /// <summary>Gets a value indicating whether matching is case-insensitive.</summary>
    public bool CaseInsensitive { get; init; }
}

/// <summary>
/// Represents a named action block declared at grammar level,
/// such as <c>@header { import ... }</c> or <c>@members { int count = 0; }</c>.
/// </summary>
/// <param name="Name">Action name: <c>"header"</c>, <c>"members"</c>, or a custom name.</param>
/// <param name="RawCode">Raw code content of the action block (without surrounding braces).</param>
/// <param name="Target">
/// Optional scope target for scoped actions like <c>@header::lexer { }</c>.
/// <c>null</c> when not scoped.
/// </param>
public record GrammarAction(
    string Name,
    string RawCode,
    string? Target = null
);

/// <summary>
/// Represents a grammar import directive: <c>import CommonLexer;</c>
/// or an aliased import: <c>import alias=CommonLexer;</c>.
/// </summary>
/// <param name="GrammarName">Name of the imported grammar.</param>
/// <param name="Alias">Optional local alias assigned to the imported grammar.</param>
public record GrammarImport(
    string GrammarName,
    string? Alias = null
);
