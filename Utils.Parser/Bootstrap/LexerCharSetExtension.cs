using System.Text;
using Utils.Parser.Runtime;
using Utils.Parser.Source;

namespace Utils.Parser.Bootstrap;

/// <summary>
/// Reads the character classes (<c>[a-z]</c>) of an ANTLR4 grammar.
/// </summary>
/// <remarks>
/// <c>[</c> starts a character class in a lexer rule and an argument block everywhere else, which the tokens of the
/// meta-grammar cannot tell. Like the <c>LexerAdaptor</c> of ANTLR4, this extension follows the kind of the current rule. An
/// instance keeps the state of one tokenization and must not be reused.
/// </remarks>
internal sealed class LexerCharSetExtension : ILexerExtension
{
    /// <summary>Name of the first identifier of the current statement, or <see langword="null"/> before it.</summary>
    private string? _statementStart;

    /// <summary>
    /// Token that ends the construct being skipped (<c>options</c>, <c>tokens</c>, <c>channels</c>, or a named action), or
    /// <see langword="null"/>. Its identifiers and semicolons do not belong to the current rule.
    /// </summary>
    private string? _skippedUntil;

    /// <inheritdoc />
    public IReadOnlyList<Token> TryReadTokens(LexerExtensionContext context)
    {
        if (_statementStart != "TOKEN_REF" || _skippedUntil is not null || context.CurrentMode != "DEFAULT_MODE" || context.Input.Peek(0) != '[')
        {
            return [];
        }

        // Extensions are not asked again before the next rule is matched: read the adjacent classes ([a][b]) together.
        var tokens = new List<Token>();
        int offset = 0;
        while (ReadCharSet(context.Input, offset) is string text)
        {
            tokens.Add(new Token(new SourceSpan(context.Position + offset, text.Length, context.Line, context.Column + offset), "LEXER_CHAR_SET", context.CurrentMode, "DEFAULT_CHANNEL", text));
            offset += text.Length;
        }
        return tokens;
    }

    /// <inheritdoc />
    public IReadOnlyList<Token> OnAfterToken(Token token, LexerExtensionContext context)
    {
        if (_skippedUntil is not null)
        {
            if (token.RuleName == _skippedUntil) _skippedUntil = null;
            return [];
        }

        switch (token.RuleName)
        {
            case "OPTIONS" or "TOKENS" or "CHANNELS":
                _skippedUntil = "RBRACE";
                break;
            case "AT":
                _skippedUntil = "ACTION";
                break;
            case "SEMI":
                _statementStart = null;
                break;
            case "TOKEN_REF" or "RULE_REF":
                _statementStart ??= token.RuleName;
                break;
        }
        return [];
    }

    /// <inheritdoc />
    public IReadOnlyList<Token> OnEndOfInput(LexerExtensionContext context) => [];

    /// <summary>
    /// Reads a character class without consuming it.
    /// </summary>
    /// <param name="input">Input of the lexer.</param>
    /// <param name="start">Offset of the class from the current position.</param>
    /// <returns>
    /// The text with its brackets, or <see langword="null"/> when there is no opening bracket or when the class does not end on
    /// its line.
    /// </returns>
    private static string? ReadCharSet(TextReaderLookahead input, int start)
    {
        if (input.Peek(start) != '[') return null;

        var text = new StringBuilder();
        for (int offset = start; ; offset++)
        {
            int current = input.Peek(offset);
            if (current is < 0 or '\r' or '\n') return null;

            text.Append((char)current);
            if (current == ']') return text.ToString();
            if (current == '\\')
            {
                int escaped = input.Peek(++offset);
                if (escaped is < 0 or '\r' or '\n') return null;
                text.Append((char)escaped);
            }
        }
    }
}
