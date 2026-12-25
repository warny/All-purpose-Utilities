using System;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Runs a check on the engine whose constants do not carry a lone sign, the convention before the decision of §45.1 (<see cref="ExpressionSimplifier.ConstantSignCarryDisabled"/>):
/// the historical assertions of the sign pins (<c>-(2 * x)</c>, <c>-(x / 2)</c>) stay next to the new ones.
/// </summary>
internal static class LoneSignHistory
{
    /// <summary>Runs <paramref name="check"/> with <see cref="ExpressionSimplifier.ConstantSignCarryDisabled"/> set on this thread.</summary>
    /// <param name="check">The check.</param>
    public static void Run(Action check)
        => Run(() =>
        {
            check();
            return true;
        });

    /// <summary>Reads a value with <see cref="ExpressionSimplifier.ConstantSignCarryDisabled"/> set on this thread.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="read">The reading.</param>
    /// <returns>Its result.</returns>
    public static T Run<T>(Func<T> read)
    {
        bool previous = ExpressionSimplifier.ConstantSignCarryDisabled;
        ExpressionSimplifier.ConstantSignCarryDisabled = true;
        try
        {
            return read();
        }
        finally
        {
            ExpressionSimplifier.ConstantSignCarryDisabled = previous;
        }
    }
}
