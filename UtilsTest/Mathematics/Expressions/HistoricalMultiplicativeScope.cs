using System;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Switches off, for the current thread and the lifetime of the scope, the global multiplicative normalization of mission
/// FLATTEN-MULT-GLOBAL (<see cref="ExpressionSimplifier.MultiplicativeFlattenDisabled"/>, <c>docs/expressions/SimplifierFlatten.md</c>
/// §37): the tests of a mechanism that only the level by level treatment of products and quotients reaches (the comparer probes and
/// their memo, the traces of the binary rules, the finishings of refused chains, the costs of the historical families) keep testing
/// it on the engine of #739. Restores the previous value when disposed.
/// </summary>
internal sealed class HistoricalMultiplicativeScope : IDisposable
{
    /// <summary>The value of the switch before the scope.</summary>
    private readonly bool _previous = ExpressionSimplifier.MultiplicativeFlattenDisabled;

    /// <summary>Opens the scope: the normalization is switched off.</summary>
    public HistoricalMultiplicativeScope() => ExpressionSimplifier.MultiplicativeFlattenDisabled = true;

    /// <summary>Restores the previous value of the switch.</summary>
    public void Dispose() => ExpressionSimplifier.MultiplicativeFlattenDisabled = _previous;
}
