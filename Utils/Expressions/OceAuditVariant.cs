using System;

namespace Utils.Expressions;

/// <summary>
/// Experimental switch of mission OCE (opaque-constant equality architectures), never part of production: selects, once per
/// process from the <c>OCE_EQ_VARIANT</c> environment variable, the comparison policy the experiments measure. An unknown value
/// throws when the type is first used, so a requested mode that does not exist can never silently run <c>master</c>.
/// </summary>
/// <remarks>
/// Variants: <c>master</c> (unset: the historical engine); <c>A</c> (the answer of a user <c>Equals</c> is memorized per ordered pair
/// of value references within one public operation); <c>D2</c> (architecture B: every comparison made by a rule compares opaque
/// constants by reference, in every operation, the public comparer's final comparison keeps the user <c>Equals</c>); <c>D1</c> (the
/// same, but only in operations owned by a simplifier: an operation of the public comparer keeps the historical rules); <c>D3</c>
/// (D2, and the public comparer compares and hashes opaque constants by reference too). Suffixes: <c>g</c> narrows the user-code
/// guard of the dual convention, in an algebraic operation, to the categories of user code that remain (conversions, reflection
/// objects, extension nodes); <c>g0</c> removes the guard in an algebraic operation; <c>w</c> widens the static cacheability of
/// the factor probe to opaque constants in an algebraic operation.
/// </remarks>
internal static class OceAuditVariant
{
    /// <summary>The name of the selected variant.</summary>
    internal static readonly string Name;

    /// <summary>Whether the answers of user <c>Equals</c> are memorized per ordered pair (A).</summary>
    internal static readonly bool MemoAnswers;

    /// <summary>Whether rules compare opaque constants by reference (B, D*).</summary>
    internal static readonly bool Algebraic;

    /// <summary>Whether an operation of the public comparer also uses the algebraic policy for its rules (D2, D3).</summary>
    internal static readonly bool AlgebraicInComparer;

    /// <summary>Whether the public comparer compares and hashes opaque constants by reference (D3).</summary>
    internal static readonly bool PublicReference;

    /// <summary>Whether the dual guard keeps only the remaining categories of user code in an algebraic operation (g).</summary>
    internal static readonly bool NarrowGuard;

    /// <summary>Whether the dual guard is removed in an algebraic operation (g0).</summary>
    internal static readonly bool NoGuard;

    /// <summary>Whether the factor probe's static cacheability admits opaque constants in an algebraic operation (w).</summary>
    internal static readonly bool WideCaches;

    /// <summary>Whether boxed integral primitives and decimals are known-safe values, compared by value everywhere (p).</summary>
    internal static readonly bool PrimitiveSafe;

    /// <summary>The bound of the answer memo of one operation (A).</summary>
    internal const int MaxMemoEntries = 65536;

    /// <summary>Counts the answers served by the memo on this thread (A).</summary>
    [ThreadStatic]
    internal static long MemoHits;

    /// <summary>Counts the answers stored in the memo on this thread (A).</summary>
    [ThreadStatic]
    internal static long MemoStores;

    /// <summary>Reads the variant.</summary>
    static OceAuditVariant()
    {
        string name = Environment.GetEnvironmentVariable("OCE_EQ_VARIANT") ?? "master";
        Name = name;
        switch (name)
        {
            case "master":
                break;
            case "A":
                MemoAnswers = true;
                break;
            case "D1": case "D1g": case "D1g0": case "D1gw": case "D1gp":
            case "D2": case "D2g": case "D2g0": case "D2gw": case "D2gp": case "D2gpw":
            case "D3": case "D3g": case "D3gw": case "D3gp":
                Algebraic = true;
                AlgebraicInComparer = name[1] != '1';
                PublicReference = name[1] == '3';
                NoGuard = name.Contains("g0", StringComparison.Ordinal);
                NarrowGuard = !NoGuard && name.Contains('g', StringComparison.Ordinal);
                WideCaches = name.Contains('w', StringComparison.Ordinal);
                PrimitiveSafe = name.Contains('p', StringComparison.Ordinal);
                break;
            default:
                throw new InvalidOperationException("Unknown OCE_EQ_VARIANT '" + name + "'.");
        }
    }
}
