using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using Utils.Parser.Bootstrap;
using Utils.Parser.Generators.Internal;
using Utils.Parser.Model;
using Utils.Parser.Runtime;

namespace UtilsTest.Parser;

/// <summary>
/// Tests for the character classes (<c>[a-z]</c>) of lexer rules, at runtime and in the source generator.
/// </summary>
[TestClass]
public class CharacterClassTests
{
    /// <summary>
    /// Verifies that a text is split into the tokens of a grammar that uses character classes.
    /// </summary>
    [TestMethod]
    public void Runtime_TokenizesWithCharacterClasses()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("""
            grammar G;
            options { language=CSharp; }
            @members { int[] values; }
            s : ID '=' (NUMBER | TEXT) ;
            ID : LETTER [a-zA-Z_0-9]* ;
            NUMBER : [0-9]+ ('.' [0-9]+)? ;
            TEXT : '"' ~["\\]* '"' ;
            WS : [ \t\r\n]+ -> skip ;
            fragment LETTER : [a-zA-Z_] ;
            """);

        CollectionAssert.AreEqual(new[] { "ID:_a1", "=", "NUMBER:3.14" }, Tokenize(definition, "_a1 =\t3.14"));
        CollectionAssert.AreEqual(new[] { "ID:x", "=", "TEXT:\"a b\"" }, Tokenize(definition, "x=\"a b\""));
    }

    /// <summary>
    /// Verifies which characters a class matches, and that the generator reads the same class.
    /// </summary>
    /// <param name="characterClass">The class, as written in a grammar.</param>
    /// <param name="accepted">Characters that the class matches.</param>
    /// <param name="refused">Characters that it does not match.</param>
    [TestMethod]
    [DataRow("[abc]", "abc", "d-")]
    [DataRow("[a-c]", "abc", "d-")]
    [DataRow("[a-c0-2_]", "ac02_", "d3-")]
    [DataRow("[^a-c]", "d-", "abc")]
    [DataRow("[a-]", "a-", "b")]
    [DataRow(@"[\]\\\-]", @"]\-", "[a")]
    [DataRow("[[]", "[", "]")]
    [DataRow("['\"{};]", "'\"{};", "a")]
    [DataRow(@"[\u0041-\u0043]", "ABC", "Du0")]
    [DataRow(@"[\u0000-\uFFFF]", "a\uFFFF\u2028", "")]
    public void ClassMatchesTheSameCharactersInBothPipelines(string characterClass, string accepted, string refused)
    {
        string grammar = $"lexer grammar G; A : {characterClass} ;";
        ParserDefinition definition = Antlr4GrammarConverter.Parse(grammar);
        G4CharClassMatch generated = (G4CharClassMatch)((G4Alternation)ParseWithGenerator(grammar).LexerRules[0].Content).Alternatives[0].Items[0];

        foreach (char character in accepted + refused)
        {
            bool expected = accepted.Contains(character);
            Token[] tokens = new LexerEngine(definition).Tokenize(new StringReader(character.ToString())).ToArray();
            Assert.AreEqual(expected, tokens is [{ RuleName: "A" }], $"Runtime, {(int)character:X4}");
            Assert.AreEqual(expected, generated.Entries.Any(entry => character >= entry.Lo && character <= (entry.Hi ?? entry.Lo)) != generated.Negated,
                $"Generator, {(int)character:X4}");
        }
    }

    /// <summary>
    /// Verifies that brackets remain arguments outside lexer rules, whatever comes before them.
    /// </summary>
    [TestMethod]
    public void Runtime_BracketsRemainArgumentsInParserRules()
    {
        ParserDefinition definition = Antlr4GrammarConverter.Parse("""
            grammar G;
            tokens { OTHER }
            A : [a] ;
            s[int x] returns [int y] locals [int z] : A t[1] ;
            catch [System.Exception e] { }
            t[int v] : B ;
            B options { caseInsensitive=true; } : [b] ;
            """);

        Assert.IsTrue(definition.AllRules["s"].Kind == RuleKind.Parser);
        Assert.IsInstanceOfType<CharSetMatch>(GetSingleItem(definition.AllRules["A"].Content));
        Assert.IsInstanceOfType<CharSetMatch>(GetSingleItem(definition.AllRules["B"].Content));
    }

    /// <summary>
    /// Verifies that an invalid or unsupported class is refused instead of matching other characters.
    /// </summary>
    /// <param name="characterClass">The class, as written in a grammar.</param>
    [TestMethod]
    [DataRow("[z-a]")]
    [DataRow(@"[\u00G0]")]
    [DataRow(@"[\u00]")]
    [DataRow(@"[\u{1F600}]")]
    [DataRow(@"[\p{L}]")]
    [DataRow("[a")]
    public void Runtime_RefusesInvalidClass(string characterClass) =>
        Assert.ThrowsExactly<GrammarParseException>(() => Antlr4GrammarConverter.Parse($"lexer grammar G; A : {characterClass} ;"));

    /// <summary>
    /// Verifies that the generator keeps a class that follows a token name, and the arguments of a parser rule.
    /// </summary>
    [TestMethod]
    public void Generator_KeepsClassAfterTokenName()
    {
        G4Grammar grammar = ParseWithGenerator("grammar G; s : t[1] ; t[int v] : ID ; ID : LETTER [0-9]* ; fragment LETTER : [a-z] ;");

        var items = ((G4Alternation)grammar.LexerRules[0].Content).Alternatives[0].Items;
        Assert.AreEqual(2, items.Count);
        Assert.IsNull(((G4RuleRef)items[0]).RawArguments);
        Assert.IsInstanceOfType<G4CharClassMatch>(((G4Quantifier)items[1]).Inner);
        Assert.AreEqual("1", ((G4RuleRef)((G4Alternation)grammar.ParserRules[0].Content).Alternatives[0].Items[0]).RawArguments);
    }

    /// <summary>
    /// Reads a grammar with the parser of the source generator.
    /// </summary>
    /// <param name="grammar">Text of the grammar.</param>
    /// <returns>The grammar.</returns>
    private static G4Grammar ParseWithGenerator(string grammar) => new G4Parser(new G4Tokenizer(grammar).Tokenize()).Parse();

    /// <summary>
    /// Tokenizes a text.
    /// </summary>
    /// <param name="definition">The grammar.</param>
    /// <param name="text">The text.</param>
    /// <returns>The name and text of each token, or its text alone for a literal of a parser rule.</returns>
    private static string[] Tokenize(ParserDefinition definition, string text) =>
        new LexerEngine(definition).Tokenize(new StringReader(text))
            .Select(static token => token.Text == "=" ? token.Text : $"{token.RuleName}:{token.Text}")
            .ToArray();

    /// <summary>
    /// Gets the only element of a content, inside its alternation and sequence.
    /// </summary>
    /// <param name="content">The content.</param>
    /// <returns>The element.</returns>
    private static RuleContent GetSingleItem(RuleContent content) => content switch
    {
        Alternation { Alternatives: [Alternative single] } => GetSingleItem(single.Content),
        Sequence { Items: [RuleContent single] } => GetSingleItem(single),
        _ => content,
    };
}
