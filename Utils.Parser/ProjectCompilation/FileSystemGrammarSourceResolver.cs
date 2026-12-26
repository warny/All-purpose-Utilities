using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace Utils.Parser.ProjectCompilation;

/// <summary>
/// Resolves grammar sources from files rooted at a directory.
/// </summary>
/// <remarks>
/// <para>
/// A grammar name can come from the text of a grammar (<c>import</c>, <c>tokenVocab</c>). By default, the resolver only
/// reads files of the root directory, of the directory of the program (<see cref="AppContext.BaseDirectory"/>), and of
/// their subdirectories. Another list of directories can replace the directory of the program, and
/// <see cref="CreateUnrestricted(string)"/> removes the restriction.
/// </para>
/// <para>
/// A name is first used as a path, absolute or relative to the root directory. When no file is there, its file name is
/// searched in the root directory, then in each allowed directory, subdirectories included; the first directory that
/// contains it is used. The restriction applies to the path as it is written: a symbolic link inside an allowed
/// directory is followed.
/// </para>
/// </remarks>
public sealed class FileSystemGrammarSourceResolver : IGrammarSourceResolver, IGrammarSourceCandidateResolver
{
    /// <summary>Characters that are a search pattern, or that no file name can contain.</summary>
    private static readonly char[] ForbiddenCharacters = ['*', '?', '\0'];

    /// <summary>Absolute path of the root directory used to locate grammar files.</summary>
    private readonly string _rootDirectory;

    /// <summary>Absolute paths of the directories allowed in addition to the root directory.</summary>
    private readonly string[] _allowedDirectories;

    /// <summary>Whether a path can designate a file outside the root and allowed directories.</summary>
    private readonly bool _unrestricted;

    /// <summary>
    /// Initialises a resolver that reads the files of a root directory and of the directory of the program.
    /// </summary>
    /// <param name="rootDirectory">Base directory used to locate <c>.g4</c> files.</param>
    public FileSystemGrammarSourceResolver(string rootDirectory)
        : this(rootDirectory, [AppContext.BaseDirectory], false)
    {
    }

    /// <summary>
    /// Initialises a resolver that reads the files of a root directory and of a list of allowed directories.
    /// </summary>
    /// <param name="rootDirectory">Base directory used to locate <c>.g4</c> files.</param>
    /// <param name="allowedDirectories">
    /// Directories allowed in addition to the root directory, with their subdirectories, absolute or relative to the root
    /// directory. They replace the directory of the program; an empty list only allows the root directory.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="allowedDirectories"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An allowed directory is missing or blank.</exception>
    public FileSystemGrammarSourceResolver(string rootDirectory, IEnumerable<string> allowedDirectories)
        : this(rootDirectory, allowedDirectories, false)
    {
    }

    /// <summary>
    /// Initialises a resolver.
    /// </summary>
    /// <param name="rootDirectory">Base directory used to locate <c>.g4</c> files.</param>
    /// <param name="allowedDirectories">Directories allowed in addition to the root directory.</param>
    /// <param name="unrestricted">Whether a path can designate a file outside these directories.</param>
    private FileSystemGrammarSourceResolver(string rootDirectory, IEnumerable<string> allowedDirectories, bool unrestricted)
    {
        ArgumentNullException.ThrowIfNull(allowedDirectories);

        _rootDirectory = Path.GetFullPath(rootDirectory);
        _allowedDirectories = allowedDirectories.Select(GetAllowedDirectoryPath).ToArray();
        _unrestricted = unrestricted;
    }

    /// <summary>
    /// Creates a resolver whose paths can designate any file that the process can read.
    /// </summary>
    /// <param name="rootDirectory">Base directory used to locate <c>.g4</c> files.</param>
    /// <returns>The resolver.</returns>
    /// <remarks>Only use it with trusted grammars: their text can then name any file.</remarks>
    public static FileSystemGrammarSourceResolver CreateUnrestricted(string rootDirectory) =>
        new(rootDirectory, [AppContext.BaseDirectory], true);

    /// <inheritdoc />
    public bool TryResolve(string grammarName, out GrammarSource source)
    {
        string? path = FindCandidatePaths(grammarName).FirstOrDefault();
        source = path is null ? null! : LoadSource(path);
        return path is not null;
    }

    /// <inheritdoc />
    IReadOnlyList<GrammarSource> IGrammarSourceCandidateResolver.ResolveCandidates(string grammarName) =>
        FindCandidatePaths(grammarName).Select(LoadSource).ToArray();

    /// <summary>
    /// Finds the files that a grammar name can designate, without reading them.
    /// </summary>
    /// <param name="grammarName">Grammar name to resolve.</param>
    /// <returns>The file designated by the path or, failing that, the files of that name in the first directory that has any.</returns>
    private IReadOnlyList<string> FindCandidatePaths(string grammarName)
    {
        if (grammarName.IndexOfAny(ForbiddenCharacters) >= 0) return [];

        string candidateFileName = EnsureGrammarExtension(grammarName);
        string directPath = Path.GetFullPath(Path.Combine(_rootDirectory, candidateFileName));
        if (!IsAllowed(directPath)) return [];
        if (File.Exists(directPath)) return [directPath];

        string shortName = Path.GetFileName(candidateFileName);
        string[] found = FindFiles(_rootDirectory, shortName);
        foreach (string directory in _allowedDirectories)
        {
            if (found.Length > 0) break;
            if (Directory.Exists(directory)) found = FindFiles(directory, shortName);
        }
        return found;
    }

    /// <summary>
    /// Finds the files of a given name in a directory and its subdirectories.
    /// </summary>
    /// <param name="directory">Directory to search.</param>
    /// <param name="fileName">File name, without any wildcard.</param>
    /// <returns>The paths, in a deterministic order.</returns>
    private static string[] FindFiles(string directory, string fileName) =>
        Directory.EnumerateFiles(directory, fileName, SearchOption.AllDirectories)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Tells whether a file can be read by this resolver.
    /// </summary>
    /// <param name="path">Absolute and normalized path of the file.</param>
    /// <returns><see langword="true"/> when the path is inside the root directory or an allowed directory.</returns>
    private bool IsAllowed(string path) =>
        _unrestricted || IsInside(_rootDirectory, path) || _allowedDirectories.Any(directory => IsInside(directory, path));

    /// <summary>
    /// Tells whether a path is inside a directory or its subdirectories.
    /// </summary>
    /// <param name="directory">Absolute path of the directory.</param>
    /// <param name="path">Absolute and normalized path.</param>
    /// <returns><see langword="true"/> when the path is inside the directory.</returns>
    private static bool IsInside(string directory, string path)
    {
        string relativePath = Path.GetRelativePath(directory, path);
        return !Path.IsPathRooted(relativePath)
            && relativePath != ".."
            && !relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    /// <summary>
    /// Computes the absolute path of an allowed directory.
    /// </summary>
    /// <param name="directory">Directory, absolute or relative to the root directory.</param>
    /// <returns>The absolute path.</returns>
    private string GetAllowedDirectoryPath(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return Path.GetFullPath(Path.Combine(_rootDirectory, directory));
    }

    /// <summary>
    /// Ensures that the candidate grammar file name has the <c>.g4</c> extension.
    /// </summary>
    /// <param name="grammarName">Input grammar name.</param>
    /// <returns>File name with extension.</returns>
    private static string EnsureGrammarExtension(string grammarName)
    {
        return Path.HasExtension(grammarName)
            ? grammarName
            : $"{grammarName}.g4";
    }

    /// <summary>
    /// Loads a grammar source from disk.
    /// </summary>
    /// <param name="path">Absolute file path.</param>
    /// <returns>The loaded source.</returns>
    private static GrammarSource LoadSource(string path) =>
        new(Path.GetFileNameWithoutExtension(path), path, ReadAllText(path));

    /// <summary>
    /// Reads all text from a grammar file.
    /// </summary>
    /// <param name="path">File path to read.</param>
    /// <returns>File content.</returns>
    private static string ReadAllText(string path) => File.ReadAllText(path);
}
