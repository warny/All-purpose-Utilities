using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Parser.Bootstrap;

namespace UtilsTest.Security.Parser;

/// <summary>
/// Verifies that a malformed character class of a grammar is refused.
/// </summary>
[TestClass]
public class CharacterClassValidationTests
{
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
}
