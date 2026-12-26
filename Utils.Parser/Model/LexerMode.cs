using System.Collections.Immutable;

namespace Utils.Parser.Model;

/// <summary>
/// A named lexer mode containing an ordered list of lexer rules.
/// The default mode is always named <c>DEFAULT_MODE</c>.
/// Additional modes are declared via <c>mode NAME;</c> in the grammar.
/// Rules are ordered by <see cref="Rule.DeclarationOrder"/> to ensure correct
/// maximal-munch priority during tokenization.
/// </summary>
/// <param name="Name">Name of this mode (e.g. <c>"DEFAULT_MODE"</c>, <c>"Argument"</c>).</param>
/// <param name="Rules">Lexer rules belonging to this mode, ordered by declaration order.</param>
public record LexerMode(
    string Name,
    IReadOnlyList<Rule> Rules
)
{
    /// <summary>Stores the immutable ordered snapshot of lexer rules.</summary>
    private IReadOnlyList<Rule> _rules = Rules.ToImmutableArray();

    /// <summary>Gets the immutable ordered snapshot of lexer rules.</summary>
    public IReadOnlyList<Rule> Rules
    {
        get => _rules;
        init => _rules = value.ToImmutableArray();
    }
}
