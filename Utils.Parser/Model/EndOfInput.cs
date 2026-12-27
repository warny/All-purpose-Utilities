namespace Utils.Parser.Model;

/// <summary>
/// The built-in <c>EOF</c> of ANTLR4, which any rule can reference without declaring it.
/// </summary>
/// <remarks>It matches the end of the input and consumes nothing. A grammar that declares its own <c>EOF</c> rule uses that rule.</remarks>
internal static class EndOfInput
{
    /// <summary>Name of the built-in rule, and text of its token in error messages.</summary>
    internal const string Name = "EOF";

    /// <summary>Rule carried by the parse-tree node of the end of the input.</summary>
    internal static Rule Rule { get; } = new(Name, -1, false, new Alternation([new Alternative(0, Associativity.Left, new LiteralMatch(string.Empty))])) { Kind = RuleKind.Lexer };
}
