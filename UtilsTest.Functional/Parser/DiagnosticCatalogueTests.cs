using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Parser.Diagnostics;

namespace UtilsTest.Parser;

/// <summary>
/// Verifies that the catalogue of the diagnostics package lists every diagnostic, once.
/// </summary>
[TestClass]
public class DiagnosticCatalogueTests
{
    /// <summary>Compatibility aliases: other names of a descriptor that the catalogue already lists.</summary>
    private static readonly string[] Aliases = [nameof(ParserDiagnostics.ReturnsPartiallyApplied), nameof(ParserDiagnostics.LocalsIgnored)];

    /// <summary>
    /// Compares the codes and names of the catalogue with the descriptors.
    /// </summary>
    [TestMethod]
    public void Catalogue_ListsEveryDescriptorOnce()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Utils.Parser.Diagnostics/README.md"));
        string[] documented = Regex.Matches(File.ReadAllText(path), @"^\| (?<code>[A-Z]+\d+) \| `(?<name>\w+)` \|", RegexOptions.Multiline)
            .Select(static match => $"{match.Groups["code"].Value} {match.Groups["name"].Value}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] defined = typeof(ParserDiagnostics).GetFields()
            .Where(static field => field.FieldType == typeof(ParserDiagnosticDescriptor))
            .Select(static field => (Name: field.Name, Descriptor: (ParserDiagnosticDescriptor)field.GetValue(null)!))
            .Where(static field => !Aliases.Contains(field.Name))
            .Select(static field => $"{field.Descriptor.Code} {field.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        CollectionAssert.AreEqual(defined, documented,
            $"Missing: {string.Join(", ", defined.Except(documented))}. Unknown: {string.Join(", ", documented.Except(defined))}.");
    }
}
