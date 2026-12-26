using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using Utils.Parser.Diagnostics;
using Utils.Parser.ProjectCompilation;
using Utils.Parser.Resolution;

namespace UtilsTest.Security.Parser;

/// <summary>
/// Verifies that a grammar name, which can come from the text of a grammar, never makes the resolver read a file
/// outside its root directory.
/// </summary>
[TestClass]
public class FileSystemGrammarSourceResolverTests
{
    /// <summary>Text of a minimal grammar; <c>{0}</c> is its name.</summary>
    private const string LexerGrammar = "lexer grammar {0};\nID : [a-z]+ ;\n";

    /// <summary>Temporary directory that contains the root directory and the files outside it.</summary>
    private string _workspace = null!;

    /// <summary>Root directory of the resolver.</summary>
    private string _root = null!;

    /// <summary>
    /// Creates a root directory with one grammar in a subdirectory, and grammars outside the root directory.
    /// </summary>
    [TestInitialize]
    public void Initialize()
    {
        _workspace = Path.Combine(Path.GetTempPath(), $"utils-grammar-{Guid.NewGuid():N}");
        _root = Path.Combine(_workspace, "root");
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        Directory.CreateDirectory(Path.Combine(_workspace, "root-sibling"));
        File.WriteAllText(Path.Combine(_root, "sub", "Inside.g4"), string.Format(LexerGrammar, "Inside"));
        File.WriteAllText(Path.Combine(_workspace, "Outside.g4"), string.Format(LexerGrammar, "Outside"));
        File.WriteAllText(Path.Combine(_workspace, "root-sibling", "Outside.g4"), string.Format(LexerGrammar, "Outside"));
    }

    /// <summary>
    /// Deletes the temporary directory.
    /// </summary>
    [TestCleanup]
    public void Cleanup() => Directory.Delete(_workspace, true);

    /// <summary>
    /// Verifies that a relative name cannot leave the root directory, even through a directory that exists or a
    /// directory whose name starts like the root directory.
    /// </summary>
    /// <param name="grammarName">The name to resolve.</param>
    [TestMethod]
    [DataRow("../Outside")]
    [DataRow("../Outside.g4")]
    [DataRow("sub/../../Outside")]
    [DataRow("./../Outside")]
    [DataRow("../root-sibling/Outside")]
    public void RelativeNameOutsideRootIsRefused(string grammarName) => AssertRefused(grammarName);

    /// <summary>
    /// Verifies that an absolute path outside the root directory is refused.
    /// </summary>
    [TestMethod]
    public void AbsolutePathOutsideRootIsRefused() => AssertRefused(Path.Combine(_workspace, "Outside.g4"));

    /// <summary>
    /// Verifies that a refused name does not fall back to a file of the same name inside the root directory.
    /// </summary>
    [TestMethod]
    public void RefusedNameDoesNotFallBackToTheShortName() => AssertRefused("../missing/Inside");

    /// <summary>
    /// Verifies that a name is never used as a search pattern, and that a name no file can have is refused.
    /// </summary>
    /// <param name="grammarName">The name to resolve.</param>
    [TestMethod]
    [DataRow("*")]
    [DataRow("Insid?")]
    [DataRow("sub/*.g4")]
    [DataRow("Inside\0")]
    public void PatternOrInvalidNameIsRefused(string grammarName) => AssertRefused(grammarName);

    /// <summary>
    /// Verifies that the files of the root directory are still found by name, by relative path and by absolute path.
    /// </summary>
    [TestMethod]
    public void NamesInsideRootAreResolved()
    {
        AssertResolved("Inside");
        AssertResolved("Inside.g4");
        AssertResolved("sub/Inside");
        AssertResolved("sub/../sub/Inside");
        AssertResolved(Path.Combine(_root, "sub", "Inside.g4"));
    }

    /// <summary>
    /// Verifies that the <c>tokenVocab</c> option of a grammar cannot read a file outside the directory of the project.
    /// </summary>
    [TestMethod]
    public void TokenVocabOutsideRootIsRefused()
    {
        string entry = Path.Combine(_root, "Entry.g4");
        File.WriteAllText(entry, "parser grammar Entry;\noptions { tokenVocab='../Outside'; }\nstart : ID EOF ;\n");
        var diagnostics = new DiagnosticBag();

        Assert.ThrowsExactly<GrammarValidationException>(() => Antlr4GrammarProjectCompiler.ParseFromFile(entry, diagnostics));
        CollectionAssert.Contains(diagnostics.Select(diagnostic => diagnostic.Code).ToArray(), ParserDiagnostics.ImportedGrammarNotFound.Code);
    }

    /// <summary>
    /// Verifies that the directory of the program and its subdirectories are allowed by default, and searched after
    /// the root directory.
    /// </summary>
    [TestMethod]
    public void ProgramDirectoryIsAllowedByDefault()
    {
        string name = $"Program{Guid.NewGuid():N}";
        string directory = Path.Combine(AppContext.BaseDirectory, name);
        string file = Path.Combine(directory, $"{name}.g4");
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(file, string.Format(LexerGrammar, name));

            Assert.IsTrue(new FileSystemGrammarSourceResolver(_root).TryResolve(file, out _));
            Assert.IsTrue(new FileSystemGrammarSourceResolver(_root).TryResolve(name, out GrammarSource source));
            Assert.AreEqual(file, source.Path);
            Assert.IsFalse(new FileSystemGrammarSourceResolver(_root, []).TryResolve(file, out _));
            Assert.IsFalse(new FileSystemGrammarSourceResolver(_root, []).TryResolve(name, out _));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    /// <summary>
    /// Verifies that a list of directories, absolute or relative to the root directory, allows these directories only.
    /// </summary>
    [TestMethod]
    public void OnlyListedDirectoriesAreAllowed()
    {
        string sibling = Path.Combine(_workspace, "root-sibling");
        foreach (string allowed in new[] { sibling, "../root-sibling", sibling + Path.DirectorySeparatorChar })
        {
            var resolver = new FileSystemGrammarSourceResolver(_root, [allowed]);

            Assert.IsTrue(resolver.TryResolve("../root-sibling/Outside", out _), allowed);
            Assert.IsTrue(resolver.TryResolve("Outside", out GrammarSource source), allowed);
            Assert.AreEqual(Path.Combine(sibling, "Outside.g4"), source.Path);
            Assert.IsTrue(resolver.TryResolve("Inside", out _), allowed);
            Assert.IsFalse(resolver.TryResolve("../Outside", out _), allowed);
        }
    }

    /// <summary>
    /// Verifies that the root directory has priority over the allowed directories, and that a missing one is ignored.
    /// </summary>
    [TestMethod]
    public void RootDirectoryHasPriority()
    {
        File.WriteAllText(Path.Combine(_root, "sub", "Outside.g4"), string.Format(LexerGrammar, "Outside"));
        var resolver = new FileSystemGrammarSourceResolver(_root, ["../missing", "../root-sibling"]);

        IReadOnlyList<GrammarSource> candidates = ((IGrammarSourceCandidateResolver)resolver).ResolveCandidates("Outside");

        Assert.AreEqual(1, candidates.Count);
        Assert.AreEqual(Path.Combine(_root, "sub", "Outside.g4"), candidates[0].Path);
        Assert.IsFalse(resolver.TryResolve("Unknown", out _));
    }

    /// <summary>
    /// Verifies that the restriction can be removed explicitly, without turning names into search patterns.
    /// </summary>
    [TestMethod]
    public void UnrestrictedResolverReadsAnyPath()
    {
        FileSystemGrammarSourceResolver resolver = FileSystemGrammarSourceResolver.CreateUnrestricted(_root);

        Assert.IsTrue(resolver.TryResolve("../Outside", out _));
        Assert.IsTrue(resolver.TryResolve(Path.Combine(_workspace, "Outside.g4"), out _));
        Assert.IsFalse(resolver.TryResolve("Insid?", out _));
    }

    /// <summary>
    /// Verifies that a missing list or a blank directory is refused instead of allowing an unexpected directory.
    /// </summary>
    [TestMethod]
    public void InvalidAllowedDirectoriesAreRefused()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => new FileSystemGrammarSourceResolver(_root, null!));
        Assert.ThrowsExactly<ArgumentException>(() => new FileSystemGrammarSourceResolver(_root, [" "]));
    }

    /// <summary>
    /// Asserts that both resolution methods refuse a name.
    /// </summary>
    /// <param name="grammarName">The name to resolve.</param>
    private void AssertRefused(string grammarName)
    {
        var resolver = new FileSystemGrammarSourceResolver(_root);

        Assert.IsFalse(resolver.TryResolve(grammarName, out _), $"TryResolve({grammarName})");
        Assert.AreEqual(0, ((IGrammarSourceCandidateResolver)resolver).ResolveCandidates(grammarName).Count, $"ResolveCandidates({grammarName})");
    }

    /// <summary>
    /// Asserts that both resolution methods find the grammar <c>Inside</c>.
    /// </summary>
    /// <param name="grammarName">The name to resolve.</param>
    private void AssertResolved(string grammarName)
    {
        var resolver = new FileSystemGrammarSourceResolver(_root);

        Assert.IsTrue(resolver.TryResolve(grammarName, out GrammarSource source), $"TryResolve({grammarName})");
        Assert.AreEqual("Inside", source.Name);
        Assert.AreEqual(1, ((IGrammarSourceCandidateResolver)resolver).ResolveCandidates(grammarName).Count, $"ResolveCandidates({grammarName})");
    }
}
