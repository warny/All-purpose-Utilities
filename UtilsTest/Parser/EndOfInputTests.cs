using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using Utils.Parser.Bootstrap;
using Utils.Parser.Diagnostics;
using Utils.Parser.Model;
using Utils.Parser.Resolution;
using Utils.Parser.Runtime;

namespace UtilsTest.Parser;

/// <summary>
/// Tests for the built-in <c>EOF</c> of ANTLR4 grammars.
/// </summary>
[TestClass]
public class EndOfInputTests
{
    /// <summary>
    /// Verifies the first example of the README of the package, and the position of the node of the end of the input.
    /// </summary>
    [TestMethod]
    public void ReadmeExample_IsParsed()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("""
            grammar Exp;
            eval        : additionExp EOF ;
            additionExp : multiplyExp (('+' | '-') multiplyExp)* ;
            multiplyExp : atomExp (('*' | '/') atomExp)* ;
            atomExp     : Number | '(' additionExp ')' ;
            Number      : [0-9]+ ('.' [0-9]+)? ;
            WS          : [ \t\r\n]+ -> skip ;
            """);

        ParseNode last = Parse(definition, "1 + 2 * (3 - 4.5) ");
        while (last is ParserNode parent) last = parent.Children[^1];
        var end = (LexerNode)last;

        Assert.AreEqual("EOF", end.Rule.Name);
        Assert.AreEqual(string.Empty, end.Token.Text);
        Assert.AreEqual((17, 0), (end.Span.Position, end.Span.Length));
        Assert.IsInstanceOfType<ErrorNode>(Parse(definition, "1 + 2 3"));
        Assert.IsInstanceOfType<ErrorNode>(Parse(definition, "1 +"));
    }

    /// <summary>
    /// Verifies that <c>EOF</c> can be one of several endings, be optional, and be the whole input.
    /// </summary>
    /// <param name="rule">Content of the root rule.</param>
    /// <param name="text">Text to parse.</param>
    /// <param name="accepted">Whether the text is accepted.</param>
    [TestMethod]
    [DataRow("A (';' | EOF)", "a", true)]
    [DataRow("A (';' | EOF)", "a;", true)]
    [DataRow("(A (';' | EOF))*", "a;a", true)]
    [DataRow("(A (';' | EOF))*", "aa", false)]
    [DataRow("A EOF?", "a", true)]
    [DataRow("A EOF* EOF", "a", true)]
    [DataRow("end=EOF", "", true)]
    [DataRow("EOF", "a", false)]
    [DataRow("EOF A", "a", false)]
    [DataRow("A EOF | A A EOF", "aa", true)]
    public void EndOfInput_MatchesOnlyWhenEverythingIsRead(string rule, string text, bool accepted)
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse($"grammar G; s : {rule} ; A : 'a' ;");

        Assert.AreEqual(accepted, Parse(definition, text) is not ErrorNode);
    }

    /// <summary>
    /// Verifies that a quantified <c>EOF</c> gives one node, as a plain one, and is not reported as a repetition without progress.
    /// </summary>
    /// <param name="rule">Content of the root rule.</param>
    [TestMethod]
    [DataRow("A EOF")]
    [DataRow("A EOF?")]
    [DataRow("A EOF*")]
    [DataRow("A EOF+")]
    [DataRow("A (EOF)?")]
    [DataRow("(A | EOF)*")]
    [DataRow("(A (';' | EOF))+")]
    public void QuantifiedEndOfInput_GivesOneNode(string rule)
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse($"grammar G; s : {rule} ; A : 'a' ;");
        var diagnostics = new DiagnosticBag();

        ParseNode tree = new ParserEngine(definition).Parse(new LexerEngine(definition).Tokenize(new StringReader("a")), diagnostics: diagnostics);

        Assert.AreEqual(1, CountEndNodes(tree));
        Assert.IsFalse(diagnostics.Any(static diagnostic => diagnostic.Code == ParserDiagnostics.NonProgressiveQuantifierStopped.Code));
    }

    /// <summary>
    /// Counts the nodes of the end of the input.
    /// </summary>
    /// <param name="node">Root of the tree.</param>
    /// <returns>The number of nodes.</returns>
    private static int CountEndNodes(ParseNode node) => node switch
    {
        LexerNode leaf => leaf.Rule.Name == "EOF" ? 1 : 0,
        ParserNode parent => parent.Children.Sum(CountEndNodes),
        _ => 0,
    };

    /// <summary>
    /// Verifies that a lexer rule can end with the end of the input.
    /// </summary>
    [TestMethod]
    public void EndOfInput_EndsALexerRule()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("lexer grammar G; COMMENT : '//' ~[\\r\\n]* ([\\n] | EOF) ;");

        CollectionAssert.AreEqual(new[] { "//a\n", "//b" },
            new LexerEngine(definition).Tokenize(new StringReader("//a\n//b")).Select(static token => token.Text).ToArray());
    }

    /// <summary>
    /// Verifies that a quantified <c>EOF</c> ends a lexer rule as a plain one, only at the end of the input.
    /// </summary>
    /// <param name="ending">Ending of the lexer rule.</param>
    /// <param name="accepted">Whether the ending also matches before the end of the input.</param>
    [TestMethod]
    [DataRow("EOF", false)]
    [DataRow("EOF+", false)]
    [DataRow("EOF?", true)]
    [DataRow("EOF*", true)]
    [DataRow("(';' | EOF)+", false)]
    [DataRow("(EOF)+?", false)]
    public void QuantifiedEndOfInput_EndsALexerRule(string ending, bool accepted)
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse($"lexer grammar G; A : 'a' {ending} ; B : 'b' ;");

        Assert.AreEqual("A:a", Tokens("a"));
        Assert.AreEqual(accepted ? "A:a B:b" : "ERROR:a B:b", Tokens("ab"));

        string Tokens(string text) => string.Join(' ', new LexerEngine(definition).Tokenize(new StringReader(text)).Select(static token => $"{token.RuleName}:{token.Text}"));
    }

    /// <summary>
    /// Verifies the line and the column of the end of the input after a token that spans several lines.
    /// </summary>
    /// <param name="text">Text read as one token.</param>
    /// <param name="line">Expected line.</param>
    /// <param name="column">Expected column.</param>
    [TestMethod]
    [DataRow("ab", 1, 3)]
    [DataRow("a\nb", 2, 2)]
    [DataRow("a\r\nbc", 2, 3)]
    [DataRow("a\rb\n", 3, 1)]
    [DataRow("\n\r\n\r", 4, 1)]
    public void EndOfInput_IsPlacedAfterTheLastLine(string text, int line, int column)
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("grammar G; s : A EOF ; A : [abc\\r\\n]+ ;");

        ParseNode last = Parse(definition, text);
        while (last is ParserNode parent) last = parent.Children[^1];

        Assert.AreEqual("EOF", last.Rule.Name);
        Assert.AreEqual((text.Length, line, column), (last.Span.Position, last.Span.Line, last.Span.Column));
    }

    /// <summary>
    /// Verifies that a rule named <c>EOF</c> replaces the built-in one, and that other unknown names are still refused.
    /// </summary>
    [TestMethod]
    public void DeclaredRule_ReplacesTheBuiltInOne()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("grammar G; s : A EOF ; A : 'a' ; EOF : '$' ;");
        var diagnostics = new DiagnosticBag();

        Assert.IsNotInstanceOfType<ErrorNode>(Parse(definition, "a$"));
        Assert.IsInstanceOfType<ErrorNode>(Parse(definition, "a"));
        Assert.ThrowsExactly<GrammarValidationException>(() => Antlr4GrammarConverter.Parse("grammar G; s : A Eof ; A : 'a' ;", diagnostics));
        Assert.IsTrue(diagnostics.Any(static diagnostic => diagnostic.Code == ParserDiagnostics.UnknownRuleReference.Code));
    }

    /// <summary>
    /// Parses a text with a grammar.
    /// </summary>
    /// <param name="definition">The grammar.</param>
    /// <param name="text">Text to parse.</param>
    /// <returns>The parse tree.</returns>
    private static ParseNode Parse(ParserDefinition definition, string text) =>
        new ParserEngine(definition).Parse(new LexerEngine(definition).Tokenize(new StringReader(text)));
}
