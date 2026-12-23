using System;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// Runs a check on the engine without the canonical sign convention of mission M3 (<see cref="ExpressionSimplifier.CanonicalSignConventionDisabled"/>):
/// the historical assertions of the sign pins (<c>-(-2 * x)</c>, <c>x / -2</c>) stay next to the new ones.
/// </summary>
internal static class CanonicalSignHistory
{
    /// <summary>Runs <paramref name="check"/> with the M3 convention off on this thread.</summary>
    /// <param name="check">The check.</param>
    public static void Run(Action check)
    {
        bool previous = ExpressionSimplifier.CanonicalSignConventionDisabled;
        ExpressionSimplifier.CanonicalSignConventionDisabled = true;
        try
        {
            check();
        }
        finally
        {
            ExpressionSimplifier.CanonicalSignConventionDisabled = previous;
        }
    }
}
