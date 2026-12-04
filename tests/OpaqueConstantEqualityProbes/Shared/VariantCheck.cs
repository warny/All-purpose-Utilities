using System.Reflection;
using Utils.Mathematics.Expressions;

namespace OceProbes;

/// <summary>
/// Identifies the comparison variant of the engine a probe actually loaded (missions OCE and OCE-I), shared by the three probes. The variants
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

    /// <summary>The name a run may request to check that it measures the integrated engine of mission OCE-I.</summary>
    internal const string IntegratedName = "integrated-D1g";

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
        bool accepted = ResolveVariant(out label);
        label += " [engine " + EngineIdentity() + "]";
        return accepted;
    }

    /// <summary>The commit of the engine the probe was built against, recorded at build time (<c>Shared/EngineIdentity.targets</c>).</summary>
    /// <returns>The commit, with <c>-dirty</c> for uncommitted changes, or <c>unknown</c>.</returns>
    private static string EngineIdentity()
        => Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "OceEngineIdentity")?.Value is { Length: > 0 } identity ? identity : "unknown";

    /// <summary>The decision of <see cref="Resolve"/>, without the engine identity.</summary>
    /// <param name="label">Receives the label.</param>
    /// <returns><see langword="true"/> when the probe may run.</returns>
    /// <remarks>
    /// The integrated engine of mission OCE-I is recognized by its internal comparison policy (<c>ExpressionComparisonPolicy</c> with an
    /// <c>Algebraic</c> member) and the absence of the experimental switch: it has a single contract, D1g, selected by no variable. A
    /// variant requested from it is refused, except <see cref="IntegratedName"/>, so a run can never present the integrated engine as
    /// <c>master</c> or as an experimental variant, nor the converse.
    /// </remarks>
    private static bool ResolveVariant(out string label)
    {
        string? requested = Environment.GetEnvironmentVariable(VariableName);
        Assembly engine = typeof(ExpressionComparer).Assembly;
        Type? switchType = engine.GetType("Utils.Expressions.OceAuditVariant");
        Type? policyType = engine.GetType("Utils.Expressions.ExpressionComparisonPolicy");
        if (switchType is null && policyType is not null && Enum.IsDefined(policyType, "Algebraic"))
        {
            if (requested is null or IntegratedName)
            {
                label = "variant " + IntegratedName + " (integrated engine of mission OCE-I, no switch)";
                return true;
            }

            label = "refused: variant " + requested + " requested, but the loaded engine is the integrated D1g engine (no switch)";
            return false;
        }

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
