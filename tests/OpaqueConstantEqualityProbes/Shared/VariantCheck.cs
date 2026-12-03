using System.Reflection;
using Utils.Mathematics.Expressions;

namespace OceProbes;

/// <summary>
/// Identifies the comparison variant of the engine a probe actually loaded (mission OCE), shared by the three probes. The variants
/// exist only on the experimental branch <c>exp/oce-variants</c>, whose internal <c>Utils.Expressions.OceAuditVariant</c> reads the
/// <c>OCE_EQ_VARIANT</c> environment variable once and throws on an unknown value. A probe must never present a run of one engine as
/// a run of another: <see cref="Resolve"/> refuses a variant the loaded engine does not have, and an unknown variant.
/// </summary>
internal static class VariantCheck
{
    /// <summary>The exit code of a refused variant.</summary>
    internal const int Refused = 2;

    /// <summary>The name of the environment variable that selects a variant.</summary>
    internal const string VariableName = "OCE_EQ_VARIANT";

    /// <summary>
    /// Determines the variant of the loaded engine and checks it against the requested one.
    /// </summary>
    /// <param name="label">Receives the label to print: the variant the engine runs, or the reason of the refusal.</param>
    /// <returns><see langword="true"/> when the probe may run; <see langword="false"/> when it must exit with <see cref="Refused"/>.</returns>
    /// <remarks>
    /// The outcomes: no variant requested and no switch in the engine (<c>master</c>); no variant requested on the experimental engine
    /// (its <c>master</c> mode, reported as such); a requested variant the engine reports by the same name (accepted); a requested
    /// variant on an engine without the switch (refused: the run would be <c>master</c>); a requested name the engine rejects as
    /// unknown (refused, with the engine's message); a requested name that differs from the one the engine reports (refused).
    /// </remarks>
    internal static bool Resolve(out string label)
    {
        string? requested = Environment.GetEnvironmentVariable(VariableName);
        Type? switchType = typeof(ExpressionComparer).Assembly.GetType("Utils.Expressions.OceAuditVariant");
        if (switchType is null)
        {
            if (requested is null)
            {
                label = "variant master (engine without the OCE switch)";
                return true;
            }

            label = "refused: variant " + requested + " requested, but the loaded engine has no OCE switch (it would run master)";
            return false;
        }

        string? actual;
        try
        {
            actual = (string?)switchType.GetField("Name", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
        }
        catch (Exception exception) when (Unwrap(exception) is TypeInitializationException { InnerException: { } cause })
        {
            label = "refused: variant " + requested + " is unknown to the loaded engine (" + cause.Message + ")";
            return false;
        }

        if (actual is null)
        {
            label = "refused: the OCE switch of the loaded engine does not report its variant";
            return false;
        }

        if (requested is not null && actual != requested)
        {
            label = "refused: variant " + requested + " requested, the loaded engine runs " + actual;
            return false;
        }

        label = "variant " + actual + (requested is null ? " (experimental engine, no variant requested)" : string.Empty);
        return true;
    }

    /// <summary>Removes the reflective invocation layer of an exception, if any.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The exception the reflected member raised.</returns>
    private static Exception Unwrap(Exception exception)
        => exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
}
