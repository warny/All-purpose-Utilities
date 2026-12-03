using System;
using Utils.Mathematics.Expressions;

namespace UtilsTest.Mathematics.Expressions;

/// <summary>
/// The historical reference of the additive canonicalization (review P1.1 of mission DUAL, <c>docs/expressions/SimplifierFlatten.md</c>
/// §29): runs a check with the dual sign convention switched off on the current thread, which gives the engine of <c>master</c>
/// <c>faad13a2</c>, and restores the previous value of the switch afterwards, whatever the check throws. No other mechanism is
/// switched off.
/// </summary>
/// <remarks>
/// The tests of the classes that pinned <c>faad13a2</c> keep their historical expectations through this helper, next to the
/// expectations of the convention, which every other check exercises (the production engine, convention on).
/// </remarks>
internal static class HistoricalSignConvention
{
    /// <summary>Runs <paramref name="check"/> on the historical engine and returns its result.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="check">The check.</param>
    /// <returns>The result of <paramref name="check"/>.</returns>
    public static T Run<T>(Func<T> check)
    {
        bool previous = ExpressionSimplifier.DualSignConventionDisabled;
        ExpressionSimplifier.DualSignConventionDisabled = true;
        try
        {
            return check();
        }
        finally
        {
            ExpressionSimplifier.DualSignConventionDisabled = previous;
        }
    }

    /// <summary>Runs <paramref name="check"/> on the historical engine.</summary>
    /// <param name="check">The check.</param>
    public static void Run(Action check)
    {
        bool previous = ExpressionSimplifier.DualSignConventionDisabled;
        ExpressionSimplifier.DualSignConventionDisabled = true;
        try
        {
            check();
        }
        finally
        {
            ExpressionSimplifier.DualSignConventionDisabled = previous;
        }
    }
}
