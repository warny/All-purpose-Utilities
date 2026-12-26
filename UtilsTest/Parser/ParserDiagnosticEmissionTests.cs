using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using Utils.Parser.Bootstrap;
using Utils.Parser.Diagnostics;
using Utils.Parser.Generators.Internal;
using Utils.Parser.Model;
using Utils.Parser.Resolution;
using Utils.Parser.Runtime;

namespace UtilsTest.Parser;

/// <summary>
/// Verifies that the diagnostics that announce a refused or partially supported construct are really reported.
/// </summary>
[TestClass]
public class ParserDiagnosticEmissionTests
{
    /// <summary>Grammar whose rule <c>e</c> is left-recursive with two operators.</summary>
    private const string LeftRecursiveGrammar = "grammar G; s : e ; e : e '*' e | e '+' e | 'a' ;";

    /// <summary>
    /// Verifies that a parse tree that is not a grammar is reported.
    /// </summary>
    [TestMethod]
    public void TreeThatIsNotAGrammar_ReportsInvalidRoot()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("grammar G; s : 'a' ;");
        ParseNode tree = Parse(definition, "a", new DiagnosticBag());
        var diagnostics = new DiagnosticBag();

        Assert.Throws<Exception>(() => new Antlr4GrammarConverter(string.Empty).Convert(tree, diagnostics));

        AssertReported(diagnostics, ParserDiagnostics.InvalidGrammarRoot, "s");
    }

    /// <summary>
    /// Verifies that two rules of the same name are reported.
    /// </summary>
    [TestMethod]
    public void DuplicateRule_ReportsInternalInconsistency()
    {
        var diagnostics = new DiagnosticBag();

        Assert.ThrowsExactly<GrammarValidationException>(() => Antlr4GrammarConverter.Parse("grammar G; s : 'a' ; s : 'b' ;", diagnostics));

        AssertReported(diagnostics, ParserDiagnostics.InternalInconsistency, "s");
    }

    /// <summary>
    /// Verifies that a parser rule in a lexer grammar is reported.
    /// </summary>
    [TestMethod]
    public void ParserRuleInLexerGrammar_IsReported()
    {
        var diagnostics = new DiagnosticBag();

        Assert.ThrowsExactly<GrammarValidationException>(() => Antlr4GrammarConverter.Parse("lexer grammar G; A : 'a' ; s : A ;", diagnostics));

        AssertReported(diagnostics, ParserDiagnostics.ParserRuleNotAllowedInLexerGrammar, "s");
    }

    /// <summary>
    /// Verifies that left recursion, whose precedence is partially supported, is reported when the grammar is read and
    /// when a text is parsed.
    /// </summary>
    [TestMethod]
    public void DirectLeftRecursion_IsReported()
    {
        var grammarDiagnostics = new DiagnosticBag();
        ParserDefinition definition = Antlr4GrammarConverter.Parse(LeftRecursiveGrammar, grammarDiagnostics);
        var parseDiagnostics = new DiagnosticBag();

        Assert.IsNotInstanceOfType<ErrorNode>(Parse(definition, "a+a*a", parseDiagnostics));

        AssertReported(grammarDiagnostics, ParserDiagnostics.DirectLeftRecursionDetected, "e");
        AssertReported(parseDiagnostics, ParserDiagnostics.LeftRecursivePrecedencePartiallySupported, "e");
    }

    /// <summary>
    /// Verifies that the extension that is not kept among several possible ones is reported.
    /// </summary>
    [TestMethod]
    public void CompetingRecursiveExtensions_ReportPrunedBranch()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("grammar G; s : e ; e : e '+' 'a' | e '+' 'a' '!' | 'a' ;");
        var diagnostics = new DiagnosticBag();

        Assert.IsNotInstanceOfType<ErrorNode>(Parse(definition, "a+a!", diagnostics));

        AssertReported(diagnostics, ParserDiagnostics.ParseBranchPruned, "e");
    }

    /// <summary>
    /// Verifies that the debug traces name the rule that ends and the token it reads.
    /// </summary>
    [TestMethod]
    public void Parsing_ReportsDebugTraces()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("grammar G; s : A ; A : 'a' ;");
        var diagnostics = new DiagnosticBag();

        Parse(definition, "a", diagnostics);

        AssertReported(diagnostics, ParserDiagnostics.TokenMatched, "A");
        AssertReported(diagnostics, ParserDiagnostics.LeavingRule, "s");
    }

    /// <summary>
    /// Verifies that the reason why a repetition that reads nothing is stopped is reported.
    /// </summary>
    [TestMethod]
    public void StoppedRepetition_ReportsRejectedState()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("grammar G; s : (A?)+ ; A : 'a' ;");
        var diagnostics = new DiagnosticBag();

        Parse(definition, string.Empty, diagnostics);

        AssertReported(diagnostics, ParserDiagnostics.ParserStateRejected, "s");
    }

    /// <summary>
    /// Verifies that the generator reports the recovery from a missing token.
    /// </summary>
    [TestMethod]
    public void Generator_MissingToken_IsReported() =>
        AssertReported(ParseWithGenerator("grammar G s : 'a' ;"), ParserDiagnostics.ExpectedTokenMissing, "Semi");

    /// <summary>
    /// Verifies that the generator reports a lexer command whose argument is not an identifier.
    /// </summary>
    [TestMethod]
    public void Generator_LexerCommandWithoutArgument_IsReported() =>
        AssertReported(ParseWithGenerator("lexer grammar G; A : 'a' -> channel() ;"), ParserDiagnostics.FallbackStrategyUsed, "channel");

    /// <summary>
    /// Reads a grammar with the parser of the source generator.
    /// </summary>
    /// <param name="grammar">Text of the grammar.</param>
    /// <returns>The diagnostics reported.</returns>
    private static DiagnosticBag ParseWithGenerator(string grammar)
    {
        var diagnostics = new DiagnosticBag();
        new G4Parser(new G4Tokenizer(grammar).Tokenize(), diagnostics).Parse();
        return diagnostics;
    }

    /// <summary>
    /// Parses a text with a grammar.
    /// </summary>
    /// <param name="definition">The grammar.</param>
    /// <param name="text">Text to parse.</param>
    /// <param name="diagnostics">Receives the diagnostics of the parser.</param>
    /// <returns>The parse tree.</returns>
    private static ParseNode Parse(ParserDefinition definition, string text, DiagnosticBag diagnostics) =>
        new ParserEngine(definition).Parse(new LexerEngine(definition).Tokenize(new StringReader(text)), diagnostics: diagnostics);

    /// <summary>
    /// Asserts that a diagnostic is reported with a message that names an element.
    /// </summary>
    /// <param name="diagnostics">The diagnostics reported.</param>
    /// <param name="expected">The expected descriptor.</param>
    /// <param name="name">Name that the message must contain.</param>
    private static void AssertReported(DiagnosticBag diagnostics, ParserDiagnosticDescriptor expected, string name)
    {
        ParserDiagnostic? diagnostic = diagnostics.FirstOrDefault(candidate => candidate.Code == expected.Code);
        Assert.IsNotNull(diagnostic, $"{expected.Code} was not reported.");
        StringAssert.Contains(diagnostic.Message, name);
    }
}
