namespace Utils.Expressions;

/// <summary>
/// The relations the structural engine of <see cref="Utils.Mathematics.Expressions.ExpressionComparer"/> implements (mission OCE-I,
/// <c>docs/expressions/OpaqueConstantEqualityArchitecture.md</c> §13). One structural walk serves the three; the policy only decides
/// how constant values and the metadata of the nodes are compared.
/// </summary>
/// <remarks>
/// <para>
/// The strict identity of the memo keys (S5 P9, P15) is a fourth relation, deliberately not represented here: it is oriented, has no
/// commutative fallback and compares primitive constants by their exact bits, so it is implemented by the memo keys themselves and
/// never by this walk.
/// </para>
/// <para>
/// A running expression operation carries one of <see cref="PublicLegacy"/> and <see cref="Algebraic"/>
/// (<c>ExpressionResourceBudget.Session.ComparisonPolicy</c>): the policy the rules use when they compare candidate operands. It is
/// selected when a public operation opens, from the instance that owns it, and restored when it ends.
/// </para>
/// </remarks>
internal enum ExpressionComparisonPolicy
{
    /// <summary>
    /// The historical relation of the public comparer: an opaque constant (not a native number, not <see langword="null"/>, not a
    /// known-safe value) is compared with its own <see cref="object.Equals(object?)"/>, and the metadata of the nodes with their own
    /// equality. A comparison relation, not a proof of substitutability: a user equality says nothing of the state a tree reads.
    /// The rules of an operation of the public comparer keep it (D1: the comparer's preliminary simplification is historical).
    /// </summary>
    PublicLegacy,

    /// <summary>
    /// The relation of the additive grouping and of the factor tables (<c>StructuralEqualsRaw</c>): opaque values by reference,
    /// metadata with their own equality, operands never simplified. Unchanged by mission OCE-I.
    /// </summary>
    RawGrouping,

    /// <summary>
    /// The relation of the algebraic decisions of a simplification (mission OCE-I, D1g): opaque values by reference, never through
    /// their own methods; native numbers by the exact numeric model; known-safe values by value; and any node whose metadata (a
    /// method, member, constructor, indexer, <see cref="System.Type"/> object) is not a runtime reflection object is refused
    /// (compared unequal) without running any of its code. A proof of the identity of two values, never a permission to drop,
    /// repeat, merge or move an evaluation (the effect analysis decides that).
    /// </summary>
    Algebraic,
}
