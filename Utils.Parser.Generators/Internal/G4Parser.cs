using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Utils.Parser.Diagnostics;

namespace Utils.Parser.Generators.Internal;

/// <summary>
/// Recursive-descent parser for ANTLR4 .g4 grammar files.
/// Produces a <see cref="G4Grammar"/> AST without depending on Utils.Parser.
/// </summary>
internal sealed class G4Parser
{
    private readonly List<G4Token> _tokens;
    private readonly DiagnosticBag? _diagnostics;
    private int _pos;

    public G4Parser(List<G4Token> tokens, DiagnosticBag? diagnostics = null)
    {
        _tokens = tokens;
        _diagnostics = diagnostics;
    }

    // ── Public entry point ───────────────────────────────────────────

    /// <summary>Parses the full token stream into a <see cref="G4Grammar"/>.</summary>
    public G4Grammar Parse()
    {
        var grammar = new G4Grammar();

        // ── grammarDecl ──────────────────────────────────────────────
        if (PeekValue("lexer"))
        {
            Consume(); Expect("grammar");
            grammar.Kind = G4GrammarKind.Lexer;
        }
        else if (PeekValue("parser"))
        {
            Consume(); Expect("grammar");
            grammar.Kind = G4GrammarKind.Parser;
        }
        else
        {
            Expect("grammar");
            grammar.Kind = G4GrammarKind.Combined;
        }

        grammar.Name = ExpectIdentifier();
        Expect(G4TokenKind.Semi);

        // ── prequelConstructs & rules ────────────────────────────────
        G4LexerMode? currentMode = null;

        while (!AtEof())
        {
            // options { ... }
            if (PeekValue("options")) { ParseOptionsBlock(grammar.Options); continue; }

            // tokens { ... }
            if (PeekValue("tokens"))
            {
                _diagnostics?.Add(ParserDiagnostics.TokensBlockIgnored);
                grammar.HasTokensBlock = true;
                ParseNameListBlock(grammar.DeclaredTokens);
                continue;
            }

            // @ action
            if (Peek().Kind == G4TokenKind.At)
            {
                _diagnostics?.Add(ParserDiagnostics.ActionIgnored, "@action");
                ParseGrammarAction(grammar.Actions);
                continue;
            }

            // import
            if (PeekValue("import"))
            {
                _diagnostics?.Add(ParserDiagnostics.ImportParsedButNotResolved, "import");
                ParseImportStatement(grammar.Imports);
                continue;
            }

            // channels { ... }
            if (PeekValue("channels"))
            {
                _diagnostics?.Add(ParserDiagnostics.ChannelsBlockIgnored);
                grammar.HasChannelsBlock = true;
                ParseNameListBlock(grammar.DeclaredChannels);
                continue;
            }

            // mode Name; — starts a new lexer mode
            if (PeekValue("mode"))
            {
                Consume();
                var modeName = ExpectIdentifier();
                TryConsume(G4TokenKind.Semi);
                currentMode = new G4LexerMode { Name = modeName };
                grammar.ExtraModes.Add(currentMode);
                continue;
            }

            // Rule declaration
            if (Peek().Kind == G4TokenKind.Identifier)
            {
                var rule = ParseRule();
                bool isLexer = char.IsUpper(rule.Name[0]) || rule.IsFragment;

                if (isLexer)
                {
                    if (currentMode == null) grammar.LexerRules.Add(rule);
                    else                     currentMode.Rules.Add(rule);
                }
                else
                {
                    grammar.ParserRules.Add(rule);
                }
                continue;
            }

            Consume(); // skip unexpected token
        }

        grammar.RootRule = grammar.ParserRules.FirstOrDefault();
        return grammar;
    }

    // ── Rule ─────────────────────────────────────────────────────────

    private G4Rule ParseRule()
    {
        var rule = new G4Rule();

        if (PeekValue("fragment"))
        {
            rule.IsFragment = true;
            Consume();
        }

        rule.Name = ExpectIdentifier();

        // Skip optional rule options/returns/throws/locals before ':'
        // while preserving rule lifecycle metadata (@init / @after), raw parameter, locals, and returns metadata.
        while (!AtEof() && Peek().Kind != G4TokenKind.Colon)
        {
            if (TryParseRuleLifecycleAction(rule) || TryParseRuleParameters(rule) || TryParseRuleLocals(rule) || TryParseRuleReturns(rule))
            {
                continue;
            }

            Consume();
        }

        Expect(G4TokenKind.Colon);

        rule.Content = ParseAlternation();

        Expect(G4TokenKind.Semi);

        return rule;
    }

    /// <summary>
    /// Attempts to parse a rule-parameter metadata clause (<c>[...]</c> directly after the rule name, before
    /// <c>returns</c>, <c>locals</c>, or lifecycle actions) at the current token position.
    /// Rule parameters are captured as raw text only; no argument evaluation or typed binding is performed.
    /// </summary>
    /// <param name="rule">The rule receiving raw parameter metadata.</param>
    /// <returns><c>true</c> when a parameter clause is recognized and consumed; otherwise, <c>false</c>.</returns>
    private bool TryParseRuleParameters(G4Rule rule)
    {
        if (Peek().Kind != G4TokenKind.CharClass || rule.Parameters != null)
        {
            return false;
        }

        string rawParameters = Consume().Value;
        if (rawParameters.Length > 0)
        {
            rule.Parameters = rawParameters;
        }

        return true;
    }

    /// <summary>
    /// Attempts to parse a rule-return metadata clause (<c>returns [...]</c>) at the current token position.
    /// </summary>
    /// <param name="rule">The rule receiving raw return metadata.</param>
    /// <returns><c>true</c> when a returns clause is recognized and consumed; otherwise, <c>false</c>.</returns>
    private bool TryParseRuleReturns(G4Rule rule)
    {
        if (!PeekValue("returns")
            || _pos + 1 >= _tokens.Count
            || _tokens[_pos + 1].Kind != G4TokenKind.CharClass)
        {
            return false;
        }

        Consume(); // returns
        string rawReturns = Consume().Value;
        if (rawReturns.Length > 0)
        {
            rule.Returns = rawReturns;
        }

        return true;
    }

    /// <summary>
    /// Attempts to parse a rule-local metadata clause (<c>locals [...]</c>) at the current token position.
    /// </summary>
    /// <param name="rule">The rule receiving raw local metadata.</param>
    /// <returns><c>true</c> when a locals clause is recognized and consumed; otherwise, <c>false</c>.</returns>
    private bool TryParseRuleLocals(G4Rule rule)
    {
        if (!PeekValue("locals")
            || _pos + 1 >= _tokens.Count
            || _tokens[_pos + 1].Kind != G4TokenKind.CharClass)
        {
            return false;
        }

        Consume(); // locals
        string rawLocals = Consume().Value;
        if (rawLocals.Length > 0)
        {
            rule.Locals.Add(rawLocals);
        }

        return true;
    }

    /// <summary>
    /// Attempts to parse a rule lifecycle prequel action (<c>@init { ... }</c> or <c>@after { ... }</c>)
    /// at the current token position and stores it on the provided <see cref="G4Rule"/>.
    /// </summary>
    /// <param name="rule">The rule receiving parsed lifecycle metadata.</param>
    /// <returns>
    /// <c>true</c> when a supported lifecycle action is recognized and consumed; otherwise, <c>false</c>.
    /// </returns>
    private bool TryParseRuleLifecycleAction(G4Rule rule)
    {
        if (Peek().Kind != G4TokenKind.At)
        {
            return false;
        }

        if (_pos + 2 >= _tokens.Count
            || _tokens[_pos + 1].Kind != G4TokenKind.Identifier
            || _tokens[_pos + 2].Kind != G4TokenKind.BraceBlock)
        {
            return false;
        }

        int actionLine = Peek().Line;
        string actionName = _tokens[_pos + 1].Value;
        string actionCode = _tokens[_pos + 2].Value;

        if (!string.Equals(actionName, "init", StringComparison.Ordinal)
            && !string.Equals(actionName, "after", StringComparison.Ordinal))
        {
            return false;
        }

        Consume(); // @
        Consume(); // init | after
        Consume(); // { ... }

        var action = new G4EmbeddedAction
        {
            Code = actionCode,
            IsPredicate = false,
            Line = actionLine,
        };

        if (string.Equals(actionName, "init", StringComparison.Ordinal))
        {
            rule.InitAction = action;
        }
        else
        {
            rule.AfterAction = action;
        }

        return true;
    }

    // ── Alternation ──────────────────────────────────────────────────

    private G4Alternation ParseAlternation()
    {
        var alternation = new G4Alternation();
        int priority = 0;

        alternation.Alternatives.Add(ParseAlternative(priority++));

        while (Peek().Kind == G4TokenKind.Pipe)
        {
            Consume(); // |
            alternation.Alternatives.Add(ParseAlternative(priority++));
        }

        return alternation;
    }

    private G4Alternative ParseAlternative(int priority)
    {
        var alt = new G4Alternative { Priority = priority };

        while (!AtAltEnd())
        {
            var item = TryParseElement();
            if (item == null) break;
            alt.Items.Add(item);
        }

        // Optional alternative label #Name
        if (Peek().Kind == G4TokenKind.Hash)
        {
            Consume();
            if (Peek().Kind == G4TokenKind.Identifier)
                alt.Label = Consume().Value;
        }

        return alt;
    }

    // ── Element ───────────────────────────────────────────────────────

    private G4Content? TryParseElement()
    {
        // Embedded action or predicate: { ... } or { ... }?
        if (Peek().Kind == G4TokenKind.BraceBlock)
        {
            var codeToken = Consume();
            var code = codeToken.Value;
            bool isPred = Peek().Kind == G4TokenKind.QMark;
            if (isPred) Consume();
            if (isPred) _diagnostics?.Add(ParserDiagnostics.SemanticPredicateNotEnforced);
            else _diagnostics?.Add(ParserDiagnostics.InlineActionStoredNotExecuted);
            return new G4EmbeddedAction { Code = code, IsPredicate = isPred, Line = codeToken.Line };
        }

        // Lexer command: ->
        if (Peek().Kind == G4TokenKind.Arrow)
        {
            return ParseLexerCommand();
        }

        var (labelName, labelIsAdditive) = TryConsumeRuleLabelPrefix();

        // Negation: ~
        G4Content atom;
        if (Peek().Kind == G4TokenKind.Tilde)
        {
            Consume();
            var inner = ParseAtom();
            if (inner == null) return null;
            atom = new G4Negation { Inner = inner };
        }
        else
        {
            atom = ParseAtom()!;
            if (atom == null) return null;
        }

        // Apply label metadata when the labeled element is a direct rule reference.
        if (labelName != null && atom is G4RuleRef labeledRef)
        {
            labeledRef.LabelName = labelName;
            labeledRef.LabelIsAdditive = labelIsAdditive;
        }

        // Optional quantifier: * + ? *? +? ??
        return WrapWithQuantifier(atom);
    }

    private G4Content? ParseAtom()
    {
        var tok = Peek();

        // String literal — may be followed by '..' for a range
        if (tok.Kind == G4TokenKind.StringLiteral)
        {
            Consume();
            string value = tok.Value;

            if (Peek().Kind == G4TokenKind.DotDot)
            {
                Consume(); // ..
                var toTok = ExpectToken(G4TokenKind.StringLiteral);
                char from = value.Length > 0 ? value[0] : '\0';
                char to   = toTok.Length > 0 ? toTok[0] : '\0';
                return new G4RangeMatch { From = from, To = to };
            }

            return new G4LiteralMatch { Value = value };
        }

        // Character class [...]
        if (tok.Kind == G4TokenKind.CharClass)
        {
            Consume();
            return ParseCharClass(tok.Value);
        }

        // Dot → AnyChar
        if (tok.Kind == G4TokenKind.Dot)
        {
            Consume();
            return new G4AnyCharMatch();
        }

        // Group (...)
        if (tok.Kind == G4TokenKind.LParen)
        {
            Consume();
            var inner = ParseAlternation();
            TryConsume(G4TokenKind.RParen);

            // If a single alternative with a single item, unwrap to avoid redundant wrapping
            if (inner.Alternatives.Count == 1 && inner.Alternatives[0].Items.Count == 1)
                return inner.Alternatives[0].Items[0];

            return inner;
        }

        // Rule reference or keyword-as-reference
        if (tok.Kind == G4TokenKind.Identifier && !IsKeyword(tok.Value))
        {
            Consume();
            string? rawArguments = null;
            // Only a parser rule takes arguments: after a token name, the brackets are a separate character class.
            if (Peek().Kind == G4TokenKind.CharClass && !char.IsUpper(tok.Value[0]))
                rawArguments = Consume().Value;
            return new G4RuleRef { RuleName = tok.Value, RawArguments = rawArguments, Line = tok.Line, Column = tok.Column };
        }

        return null;
    }

    private G4Content WrapWithQuantifier(G4Content atom)
    {
        var next = Peek().Kind;

        if (next == G4TokenKind.Star || next == G4TokenKind.Plus || next == G4TokenKind.QMark)
        {
            Consume();
            bool greedy = true;
            if (Peek().Kind == G4TokenKind.QMark) { Consume(); greedy = false; }

            int min = next == G4TokenKind.Plus ? 1 : 0;
            int? max = next == G4TokenKind.QMark ? 1 : (int?)null;
            return new G4Quantifier { Inner = atom, Min = min, Max = max, Greedy = greedy };
        }

        return atom;
    }

    /// <summary>
    /// Consumes an optional rule label prefix (<c>id=</c> or <c>ids+=</c>) and returns the label name
    /// and whether it is additive, or <c>(null, false)</c> when no label prefix is present.
    /// </summary>
    private (string? LabelName, bool IsAdditive) TryConsumeRuleLabelPrefix()
    {
        if (Peek().Kind != G4TokenKind.Identifier)
            return (null, false);

        if (_pos + 1 < _tokens.Count && _tokens[_pos + 1].Kind == G4TokenKind.Equal)
        {
            string name = Consume().Value;
            Consume(); // =
            return (name, false);
        }

        if (_pos + 2 < _tokens.Count
            && _tokens[_pos + 1].Kind == G4TokenKind.Plus
            && _tokens[_pos + 2].Kind == G4TokenKind.Equal)
        {
            string name = Consume().Value;
            Consume(); // +
            Consume(); // =
            return (name, true);
        }

        return (null, false);
    }

    // ── Char class ────────────────────────────────────────────────────

    private G4CharClassMatch ParseCharClass(string raw)
    {
        var result = new G4CharClassMatch();
        int i = 0;

        if (i < raw.Length && raw[i] == '^')
        {
            result.Negated = true;
            i++;
        }

        while (i < raw.Length)
        {
            char lo = ReadCharClassChar(raw, ref i);
            if (i < raw.Length - 1 && raw[i] == '-' && raw[i + 1] != ']')
            {
                i++; // skip '-'
                char hi = ReadCharClassChar(raw, ref i);
                result.Entries.Add((lo, hi));
            }
            else
            {
                result.Entries.Add((lo, null));
            }
        }

        return result;
    }

    private char ReadCharClassChar(string raw, ref int i)
    {
        if (i >= raw.Length) return '\0';

        if (raw[i] == '\\' && i + 1 < raw.Length)
        {
            i++;
            char escaped = raw[i++];
            if (escaped == 'u' && i + 4 <= raw.Length
                && ushort.TryParse(raw.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort code))
            {
                i += 4;
                return (char)code;
            }
            return escaped switch
            {
                'n'  => '\n',
                'r'  => '\r',
                't'  => '\t',
                'b'  => '\b',
                'f'  => '\f',
                '\'' => '\'',
                '"'  => '"',
                '\\' => '\\',
                '-'  => '-',
                ']'  => ']',
                _    => escaped
            };
        }

        return raw[i++];
    }

    // ── Lexer command ────────────────────────────────────────────────

    private G4LexerCommand ParseLexerCommand()
    {
        Consume(); // ->
        var name = ExpectIdentifier();
        string? arg = null;

        if (TryConsume(G4TokenKind.LParen))
        {
            if (Peek().Kind == G4TokenKind.Identifier)
                arg = Consume().Value;
            TryConsume(G4TokenKind.RParen);
            if (arg is null)
                _diagnostics?.Add(ParserDiagnostics.FallbackStrategyUsed, $"Lexer command '{name}' without identifier argument.");
        }

        return new G4LexerCommand { Name = name, Arg = arg };
    }

    // ── Skip helpers ─────────────────────────────────────────────────

    /// <summary>Parses <c>options { key=value; }</c> into the provided dictionary.</summary>
    private void ParseOptionsBlock(IDictionary<string, string> options)
    {
        Consume(); // options

        if (Peek().Kind != G4TokenKind.BraceBlock)
        {
            while (!AtEof() && Peek().Kind != G4TokenKind.Semi)
                Consume();
            TryConsume(G4TokenKind.Semi);
            return;
        }

        var rawBlock = Consume().Value;
        foreach (var optionDeclaration in rawBlock.Split(';'))
        {
            var trimmedDeclaration = optionDeclaration.Trim();
            if (trimmedDeclaration.Length == 0)
                continue;

            int separatorIndex = trimmedDeclaration.IndexOf('=');
            if (separatorIndex < 0)
                continue;

            var key = trimmedDeclaration.Substring(0, separatorIndex).Trim();
            var value = trimmedDeclaration.Substring(separatorIndex + 1).Trim();

            if (key.Length == 0)
                continue;

            if (value.Length >= 2 && value.First() == '\'' && value.Last() == '\'')
                value = value.Substring(1, value.Length - 2);

            options[key] = value;
        }
    }

    /// <summary>Parses <c>import A, B=C;</c> and preserves grammar names and aliases.</summary>
    private void ParseImportStatement(ICollection<G4GrammarImport> imports)
    {
        Consume(); // import
        while (!AtEof() && Peek().Kind != G4TokenKind.Semi)
        {
            if (Peek().Kind != G4TokenKind.Identifier)
            {
                Consume();
                continue;
            }

            var first = Consume().Value;
            string grammarName = first;
            string? alias = null;
            if (TryConsume(G4TokenKind.Equal))
            {
                grammarName = ExpectIdentifier();
                alias = first;
            }

            imports.Add(new G4GrammarImport { GrammarName = grammarName, Alias = alias });

            if (Peek().Kind == G4TokenKind.Comma)
            {
                Consume();
            }
        }

        TryConsume(G4TokenKind.Semi);
    }

    /// <summary>Parses <c>tokens { ... }</c> and <c>channels { ... }</c> name lists.</summary>
    private void ParseNameListBlock(ICollection<string> names)
    {
        Consume(); // keyword
        if (Peek().Kind != G4TokenKind.BraceBlock)
            return;

        var rawBlock = Consume().Value;
        var blockTokens = new G4Tokenizer(rawBlock).Tokenize();
        foreach (var token in blockTokens)
        {
            if (token.Kind == G4TokenKind.Identifier)
                names.Add(token.Value);
        }
    }

    /// <summary>Parses grammar-level actions including scoped actions like <c>@parser::members { ... }</c>.</summary>
    private void ParseGrammarAction(ICollection<G4GrammarAction> actions)
    {
        int actionLine = Peek().Line;
        Consume(); // @
        var firstIdentifier = ExpectIdentifier();
        string? target = null;
        string name = firstIdentifier;

        if (TryConsume(G4TokenKind.Colon) && TryConsume(G4TokenKind.Colon))
        {
            target = firstIdentifier;
            name = ExpectIdentifier();
        }

        if (Peek().Kind == G4TokenKind.BraceBlock)
        {
            var rawCode = Consume().Value;
            actions.Add(new G4GrammarAction { Name = name, RawCode = rawCode, Target = target, Line = actionLine });
            return;
        }

        while (!AtEof() && Peek().Kind != G4TokenKind.BraceBlock && Peek().Kind != G4TokenKind.Semi)
            Consume();

        if (Peek().Kind == G4TokenKind.BraceBlock)
        {
            actions.Add(new G4GrammarAction { Name = name, RawCode = Consume().Value, Target = target, Line = actionLine });
        }
        else
        {
            TryConsume(G4TokenKind.Semi);
        }
    }

    // ── Token helpers ────────────────────────────────────────────────

    private G4Token Peek() => _pos < _tokens.Count ? _tokens[_pos] : new G4Token(G4TokenKind.Eof, "", 0);

    private G4Token Consume()
    {
        var t = Peek();
        if (_pos < _tokens.Count) _pos++;
        return t;
    }

    private void Expect(G4TokenKind kind)
    {
        if (Peek().Kind == kind)
        {
            Consume();
            return;
        }

        _diagnostics?.Add(ParserDiagnostics.ExpectedTokenMissing, kind.ToString());
        _diagnostics?.Add(ParserDiagnostics.BestEffortRecoveryUsed, kind.ToString());
    }

    private void Expect(string keyword)
    {
        if (Peek().Kind == G4TokenKind.Identifier && Peek().Value == keyword)
            Consume();
        else
        {
            _diagnostics?.Add(ParserDiagnostics.ExpectedTokenMissing, keyword);
            _diagnostics?.Add(ParserDiagnostics.BestEffortRecoveryUsed, keyword);
        }
    }

    private string ExpectIdentifier()
    {
        if (Peek().Kind == G4TokenKind.Identifier)
            return Consume().Value;
        _diagnostics?.Add(ParserDiagnostics.ExpectedTokenMissing, "Identifier");
        _diagnostics?.Add(ParserDiagnostics.BestEffortRecoveryUsed, "Identifier");
        return "";
    }

    private string ExpectToken(G4TokenKind kind)
    {
        if (Peek().Kind == kind) return Consume().Value;
        _diagnostics?.Add(ParserDiagnostics.ExpectedTokenMissing, kind.ToString());
        _diagnostics?.Add(ParserDiagnostics.BestEffortRecoveryUsed, kind.ToString());
        return "";
    }

    private bool TryConsume(G4TokenKind kind)
    {
        if (Peek().Kind == kind) { Consume(); return true; }
        return false;
    }

    private bool PeekValue(string value) =>
        Peek().Kind == G4TokenKind.Identifier && Peek().Value == value;

    private bool AtEof() => Peek().Kind == G4TokenKind.Eof;

    /// <summary>
    /// Returns true when the current position is at the end of a grammar alternative:
    /// pipe, semicolon, right-paren, EOF.
    /// </summary>
    private bool AtAltEnd()
    {
        var k = Peek().Kind;
        return k == G4TokenKind.Pipe
            || k == G4TokenKind.Semi
            || k == G4TokenKind.RParen
            || k == G4TokenKind.Eof;
    }

    private static bool IsKeyword(string value) =>
        value == "grammar"  || value == "lexer"    || value == "parser"   ||
        value == "fragment" || value == "options"  || value == "tokens"   ||
        value == "channels" || value == "import"   || value == "mode"     ||
        value == "returns"  || value == "throws"   || value == "locals"   ||
        value == "catch"    || value == "finally";
}
