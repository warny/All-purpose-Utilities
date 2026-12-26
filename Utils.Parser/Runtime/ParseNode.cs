using System.Collections.Immutable;
using Utils.Parser.Model;
using Utils.Parser.Source;

namespace Utils.Parser.Runtime;

/// <summary>
/// Abstract base for all nodes in a parse tree produced by <see cref="ParserEngine"/>.
/// Every node records the source span it covers, the active lexer mode, and the grammar
/// rule that produced it.
/// </summary>
/// <param name="Span">Source range covered by this node.</param>
/// <param name="ModeName">Name of the active lexer mode when this node was produced.</param>
/// <param name="Rule">Grammar rule that produced this node.</param>
public abstract record ParseNode(
    SourceSpan Span,
    string ModeName,
    Rule Rule
);

/// <summary>
/// A leaf node corresponding to a single token produced by the lexer.
/// </summary>
/// <param name="Span"><inheritdoc cref="ParseNode" path="/param[@name='Span']"/></param>
/// <param name="ModeName"><inheritdoc cref="ParseNode" path="/param[@name='ModeName']"/></param>
/// <param name="Rule"><inheritdoc cref="ParseNode" path="/param[@name='Rule']"/></param>
/// <param name="Token">The token matched by the lexer.</param>
public record LexerNode(
    SourceSpan Span,
    string ModeName,
    Rule Rule,
    Token Token
) : ParseNode(Span, ModeName, Rule);

/// <summary>
/// An interior node produced by a parser rule, containing zero or more child nodes.
/// </summary>
/// <param name="Span"><inheritdoc cref="ParseNode" path="/param[@name='Span']"/></param>
/// <param name="ModeName"><inheritdoc cref="ParseNode" path="/param[@name='ModeName']"/></param>
/// <param name="Rule"><inheritdoc cref="ParseNode" path="/param[@name='Rule']"/></param>
/// <param name="Children">Ordered list of child nodes matched by this rule's alternative.</param>
public record ParserNode(
    SourceSpan Span,
    string ModeName,
    Rule Rule,
    IReadOnlyList<ParseNode> Children
) : ParseNode(Span, ModeName, Rule)
{
    /// <summary>Stores the immutable child snapshot.</summary>
    private IReadOnlyList<ParseNode> _children = Children.ToImmutableArray();

    /// <summary>Gets the immutable ordered snapshot of child nodes.</summary>
    public virtual IReadOnlyList<ParseNode> Children
    {
        get => _children;
        init => _children = value.ToImmutableArray();
    }

    /// <summary>Determines whether another parser node has the same value and ordered children.</summary>
    /// <param name="other">The parser node to compare with this instance.</param>
    /// <returns><see langword="true"/> when the node values and ordered children are equal; otherwise, <see langword="false"/>.</returns>
    public virtual bool Equals(ParserNode? other)
    {
        return other is not null
            && base.Equals(other)
            && Children.SequenceEqual(other.Children);
    }

    /// <summary>Returns a hash code based on the node value and its ordered children.</summary>
    /// <returns>A hash code for this parser node.</returns>
    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(base.GetHashCode());
        foreach (ParseNode child in Children)
        {
            hash.Add(child);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// A synthetic wrapper node produced by a quantifier (<c>?</c>, <c>*</c>, <c>+</c>)
/// that appears as one element inside a sequence.
/// Contains one child per repetition of the quantifier's body.
/// The <see cref="ParseNode.Rule"/> is the owning parser rule (same as the enclosing sequence).
/// </summary>
/// <remarks>
/// This type is a subtype of <see cref="ParserNode"/> so that it integrates transparently
/// with existing rule-name handlers and integer-index navigation.
/// Name-based navigation (<see cref="ParseTreeNavigator.TryChild(string)"/>,
/// <see cref="ParseTreeNavigator.Children(string)"/>) looks <em>through</em> these wrappers
/// to expose the inner named rule nodes directly.
/// </remarks>
/// <param name="Span"><inheritdoc cref="ParseNode" path="/param[@name='Span']"/></param>
/// <param name="ModeName"><inheritdoc cref="ParseNode" path="/param[@name='ModeName']"/></param>
/// <param name="Rule"><inheritdoc cref="ParseNode" path="/param[@name='Rule']"/></param>
/// <param name="Children">One child per matched repetition of the quantifier body.</param>
public record QuantifierNode(
    SourceSpan Span,
    string ModeName,
    Rule Rule,
    IReadOnlyList<ParseNode> Children
) : ParserNode(Span, ModeName, Rule, Children);

/// <summary>
/// A synthetic node inserted when parsing fails at a given position.
/// An error node is never thrown as an exception; it is always embedded in the tree
/// so that partial results remain accessible.
/// <see cref="ParseNode.Rule"/> holds the rule that was being attempted when the failure occurred.
/// </summary>
/// <param name="Span"><inheritdoc cref="ParseNode" path="/param[@name='Span']"/></param>
/// <param name="ModeName"><inheritdoc cref="ParseNode" path="/param[@name='ModeName']"/></param>
/// <param name="Message">Human-readable description of the parse failure.</param>
/// <param name="AttemptedRule">The rule that was being attempted when parsing failed, or <c>null</c>.</param>
public record ErrorNode(
    SourceSpan Span,
    string ModeName,
    string Message,
    Rule? AttemptedRule = null
) : ParseNode(Span, ModeName, AttemptedRule!);
