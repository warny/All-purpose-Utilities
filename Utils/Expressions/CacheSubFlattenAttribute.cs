using System;
using System.Linq.Expressions;

namespace Utils.Expressions;

/// <summary>
/// Declares, on a <see cref="FlattenAttribute"/> rule, a flatten group whose extractions the rule wants kept while it runs: the
/// sub-chains of that group met during the rule (the factors of its terms, for an additive rule asking for the multiplicative
/// group) are extracted once and reused by every consumer of the same node within the rule's treatment (mission FLATTEN-SUBCACHE,
/// see <c>docs/expressions/FlattenArchitecture.md</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Group.</b> <see cref="Operation"/> names the group by its <em>direct</em> operation, as declared by the
/// <see cref="FlattenAttribute"/> of that group: <c>[CacheSubFlatten(ExpressionType.Multiply)]</c> designates the group of
/// <c>[Flatten(ExpressionType.Multiply, ExpressionType.Divide)]</c>. The association of the direct and inverse operations belongs
/// to that declaration alone and is never repeated here; an inverse or unary operation, an operation no group declares, the rule's
/// own group and a repeated group are rejected when the plan is built.
/// </para>
/// <para>
/// <b>Laziness.</b> The declaration only allows and scopes the retention: nothing is extracted because of it. An extraction is
/// retained when a consumer (the engine at a chain root, or a transformer of this assembly through its internal access) actually
/// extracts a chain of the group while the scope is active; without any active declaration no cache is created.
/// </para>
/// <para>
/// <b>Inheritance.</b> As for <see cref="FlattenUnaryAttribute"/>, the declarations of the override level that carries the effective
/// <see cref="FlattenAttribute"/> are the only ones read; a level that declares sub-flatten groups without a
/// <see cref="FlattenAttribute"/> is rejected.
/// </para>
/// <para>
/// A retained extraction is an analysis, never a transformation result nor an admission decision: every occurrence of a shared
/// node is still treated, and every effect, user-code and budget check still runs.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class CacheSubFlattenAttribute : Attribute
{
    /// <summary>Initializes the declaration.</summary>
    /// <param name="operation">The direct operation of the group whose extractions are kept.</param>
    public CacheSubFlattenAttribute(ExpressionType operation)
    {
        Operation = operation;
    }

    /// <summary>Gets the direct operation of the group whose extractions are kept.</summary>
    public ExpressionType Operation { get; }
}
