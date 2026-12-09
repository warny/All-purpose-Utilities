using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Utils.Mathematics.Expressions;

namespace ExpressionSimplifierAudit;

internal static partial class Campaigns
{
    /// <summary>
    /// The internal switch of the latest mission, read by reflection: the factoring of opposite coefficients (§33,
    /// <c>OppositeCoefficientFactoringDisabled</c>), then the dual sign convention (§29,
    /// <c>DualSignConventionDisabled</c>) when the checkout has it, the multiplicative DAG guards (§24,
    /// <c>MultiplicativeDagGuardDisabled</c>), the binary pair finishing (mission B,
    /// <c>RefusedBinaryFinishingDisabled</c>), otherwise the suffix finishing (mission M4, <c>RefusedSuffixFinishingDisabled</c>);
    /// <see langword="null"/> on a checkout that has none. <c>S5_REFERENCE_SWITCH</c> names another one.
    /// </summary>
    private static readonly PropertyInfo? SuffixFinishingSwitch =
        (Environment.GetEnvironmentVariable("S5_REFERENCE_SWITCH") is { Length: > 0 } name
            ? typeof(ExpressionSimplifier).GetProperty(name, BindingFlags.NonPublic | BindingFlags.Static) : null)
        ?? typeof(ExpressionSimplifier).GetProperty("FactoredCoefficientExtractionDisabled", BindingFlags.NonPublic | BindingFlags.Static)
        ?? typeof(ExpressionSimplifier).GetProperty("OppositeCoefficientFactoringDisabled", BindingFlags.NonPublic | BindingFlags.Static)
        ?? typeof(ExpressionSimplifier).GetProperty("DualSignConventionDisabled", BindingFlags.NonPublic | BindingFlags.Static)
        ?? typeof(ExpressionSimplifier).GetProperty("MultiplicativeDagGuardDisabled", BindingFlags.NonPublic | BindingFlags.Static)
        ?? typeof(ExpressionSimplifier).GetProperty("RefusedBinaryFinishingDisabled", BindingFlags.NonPublic | BindingFlags.Static)
        ?? typeof(ExpressionSimplifier).GetProperty("RefusedSuffixFinishingDisabled", BindingFlags.NonPublic | BindingFlags.Static);

    /// <summary>
    /// Reference campaign of mission M4 (<c>docs/expressions/SimplifierFlatten.md</c> §22): every case of the convergence,
    /// termination, differential and effect corpora is simplified with the suffix finishing switched off (reference H, the result
    /// of <c>master</c> <c>48ae9be3</c>) and on. Every case whose first result changes is classified: whether it is the second call
    /// of the reference (<c>F</c>), and whether it is a fixed point of the new engine.
    /// </summary>
    /// <param name="options">The options (the corpora of the four campaigns).</param>
    /// <param name="writer">The results.</param>
    /// <returns>The number of changed cases that are not the second call of the reference, or are not fixed points.</returns>
    public static int Reference(CampaignOptions options, ResultWriter writer)
    {
        if (SuffixFinishingSwitch is null)
        {
            writer.Summary("# Reference campaign\n\nThe checkout has no suffix finishing switch: nothing to compare.\n");
            return 0;
        }

        // The variant as the worker activated it, before the comparisons switch between it and ref.
        string variant = SignVariant.Describe() + "; " + NegatedProductVariantSwitch.Describe() + "; " + OppositeCoefficientVariantSwitch.Describe();
        var counts = new SortedDictionary<string, int>();
        foreach ((string corpus, string label, Expression tree) in ReferenceCases(options))
        {
            Worker.BeginCase("reference " + label);
            (Expression? h1, Exception? e1) = RunSuffix(tree, disabled: true);
            (Expression? b1, Exception? e2) = RunSuffix(tree, disabled: false);
            string key = corpus;
            if (e1 is not null || e2 is not null)
            {
                if ((e1 is null) != (e2 is null) || e1!.GetType() != e2!.GetType())
                {
                    Count(counts, key + "|EXCEPTION-CHANGED");
                    writer.Anomaly(new { corpus, label, kind = "EXCEPTION-CHANGED", h = e1?.GetType().Name, branch = e2?.GetType().Name });
                }
                else Count(counts, key + "|both-throw");
                Worker.EndCase();
                continue;
            }

            var form = new StrictForm();
            string h = form.Of(h1), b = form.Of(b1);
            if (h == b)
            {
                Count(counts, key + "|unchanged");
                Worker.EndCase();
                continue;
            }

            (Expression? h2, _) = RunSuffix(h1!, disabled: true);
            (Expression? b2, _) = RunSuffix(b1!, disabled: false);
            bool isF = h2 is not null && form.Of(h2) == b;
            bool fixedPoint = b2 is not null && form.Of(b2) == b;

            // A changed result that is F but not a fixed point is classified by the reference's own third call: when F is not a
            // fixed point of the reference either, the residue is the reference's, one call earlier.
            bool referenceFixed = !isF || fixedPoint || (RunSuffix(h2!, disabled: true) is ({ } h3, null) && form.Of(h3) == form.Of(h2));
            string kind = (isF ? "F" : "not-F") + (fixedPoint ? "|fixed" : referenceFixed ? "|NOT-FIXED" : "|not-fixed-as-F-on-reference");
            Count(counts, key + "|" + kind);
            var record = new { corpus, label, kind, h = AuditText.Format(h1!), f = h2 is null ? null : AuditText.Format(h2), branch = AuditText.Format(b1!), branch2 = b2 is null ? null : AuditText.Format(b2) };
            writer.Record(record);
            if (!isF || !fixedPoint && referenceFixed) writer.Anomaly(record);
            Worker.EndCase();
        }

        var summary = new StringBuilder("# Reference campaign\n\n")
            .Append("Sign variant: ").Append(variant).Append(".\n\nK/N/F variant: ").Append(KnfVariant.Describe()).Append(".\n\n")
            .Append(DescribeComparison())
            .Append(" H: the reference; F: H simplified again with the reference; branch: the active configuration.\n\n")
            .Append("| Corpus and class | Cases |\n|---|---:|\n");
        foreach (KeyValuePair<string, int> pair in counts) summary.Append("| ").Append(pair.Key.Replace("|", " · ")).Append(" | ").Append(pair.Value).Append(" |\n");
        writer.Summary(summary.ToString());
        return writer.AnomalyCount;
    }

    /// <summary>
    /// Describes what the campaign compares: the active configuration (branch), the reference (H, F), the state of the dual
    /// convention in each, and the other selectors in effect (mission SIGN-C review R2: the switch of the latest mission is named
    /// only when it is the one the campaign toggles).
    /// </summary>
    /// <returns>The description, one Markdown paragraph.</returns>
    private static string DescribeComparison()
    {
        PropertyInfo? dual = typeof(ExpressionSimplifier).GetProperty("DualSignConventionDisabled", BindingFlags.NonPublic | BindingFlags.Static);
        string reference = Environment.GetEnvironmentVariable("S5_REFERENCE_SWITCH") is { Length: > 0 } name ? name : "(none)";
        string others = "S5_KNF_VARIANT=" + (KnfVariant.Name ?? "(none)") + ", S5_REFERENCE_SWITCH=" + reference;
        if (MultiplicativeSignVariantSwitch.Name is { } qcName) return "Comparison: active variant S5_QC_VARIANT=" + qcName + " against the reference variant ref; other selectors: " + others + ".";
        if (FactoredCoefficientVariantSwitch.Name is { } p3Name) return "Comparison: active variant S5_P3_VARIANT=" + p3Name + " against the reference variant ref; other selectors: " + others + ".";
        if (OppositeCoefficientVariantSwitch.Name is { } p1Name) return "Comparison: active variant S5_P1_VARIANT=" + p1Name + " against the reference variant ref; other selectors: " + others + ".";

        if (NegatedProductVariantSwitch.Name is { } signc)
        {
            string dualState = signc.EndsWith("+nodual", StringComparison.Ordinal) ? "off" : "on";
            return "Comparison: active variant S5_SIGNC_VARIANT=" + signc + " (dual convention " + dualState + ") against the reference variant "
                + NegatedProductVariantSwitch.ReferenceName + " (dual convention " + dualState + "); other selectors: " + others + ".";
        }

        if (SignVariant.Name is { } sign)
        {
            return "Comparison: active sign variant S5_SIGN_VARIANT=" + sign + " against the reference variant ref (dual convention off); other selectors: " + others + ".";
        }

        string checkoutDual = dual is null ? "absent" : (bool)dual.GetValue(null)! ? "off" : "on";
        return "Comparison: the checkout (branch, " + SuffixFinishingSwitch!.Name + " = false) against its reference (" + SuffixFinishingSwitch.Name + " = true); dual convention of the checkout: "
            + checkoutDual + "; other selectors: " + others + ".";
    }

    /// <summary>Increments a counter.</summary>
    /// <param name="counts">The counters.</param>
    /// <param name="key">The key.</param>
    private static void Count(SortedDictionary<string, int> counts, string key) => counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;

    /// <summary>Simplifies <paramref name="tree"/> with the suffix finishing switched off or on, on this thread.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="disabled">Whether the suffix finishing is switched off.</param>
    /// <returns>The result or the exception.</returns>
    private static (Expression? Result, Exception? Error) RunSuffix(Expression tree, bool disabled)
    {
        // Mission SIGN-QC (§35): a multiplicative sign variant is compared with ref.
        if (MultiplicativeSignVariantSwitch.Name is { } qc)
        {
            MultiplicativeSignVariantSwitch.Apply(disabled ? "ref" : qc);
            return Simplification.Run(tree);
        }

        // Mission SIGN-P3 (§34): a factored-coefficient variant is compared with ref.
        if (FactoredCoefficientVariantSwitch.Name is { } p3)
        {
            FactoredCoefficientVariantSwitch.Apply(disabled ? "ref" : p3);
            return Simplification.Run(tree);
        }

        // Mission SIGN-P1 (§33): an opposite-coefficient variant is compared with ref.
        if (OppositeCoefficientVariantSwitch.Name is { } p1)
        {
            OppositeCoefficientVariantSwitch.Apply(disabled ? "ref" : p1);
            return Simplification.Run(tree);
        }

        // Mission SIGN-C (§32): a negated-product variant is compared with ref, the dual convention as the variant sets it.
        if (NegatedProductVariantSwitch.Name is not null)
        {
            string requested = NegatedProductVariantSwitch.Name;
            NegatedProductVariantSwitch.Apply(disabled ? NegatedProductVariantSwitch.ReferenceName! : requested);
            return Simplification.Run(tree);
        }

        // A sign variant (§25) is compared with the reference of every normalization off, whatever the switch.
        if (SignVariant.Name is not null)
        {
            SignVariant.Apply(disabled ? "ref" : SignVariant.Name);
            return Simplification.Run(tree);
        }

        SuffixFinishingSwitch!.SetValue(null, disabled);
        try
        {
            return Simplification.Run(tree);
        }
        finally
        {
            SuffixFinishingSwitch.SetValue(null, false);
        }
    }

    /// <summary>The cases of the convergence, termination, differential and effect corpora, with the options of their campaigns.</summary>
    /// <param name="options">The options.</param>
    /// <returns>The corpus name, the label and the tree of each case.</returns>
    private static IEnumerable<(string Corpus, string Label, Expression Tree)> ReferenceCases(CampaignOptions options)
    {
        foreach ((string label, Expression tree) in ConvergenceCases(options)) yield return ("converge", label, tree);
        foreach ((string label, Expression tree) in Corpus.Instantiate(options.Nested, 2026)) yield return ("terminate", label, tree);
        for (int seed = 0; seed < options.Seeds; seed++)
        {
            string typeName = options.Types[seed % options.Types.Length];
            var generatorOptions = new GeneratorOptions { MaxDepth = 2 + seed % (options.MaxDepth - 1) };
            yield return ("diff", "diff#" + seed + " " + typeName, new TreeGenerator(seed, NumericDomain.All[typeName], generatorOptions).Build());
        }

        for (int seed = 0; seed < options.Seeds; seed++)
        {
            var generatorOptions = new GeneratorOptions { MaxDepth = 2 + seed % (options.MaxDepth - 1), Effects = true };
            yield return ("effects", "effects#" + seed, new TreeGenerator(seed, NumericDomain.All["double"], generatorOptions).Build());
        }

        // The multiplicative DAG families (§24), shared and copied, at the sizes the default limits accept.
        foreach (string family in DagFamilies)
        {
            int largest = family is "mdaglong" or "mdaglongtree" ? 6 : family is "mdagmix" ? 8 : family is "mdagtree" ? 10 : 12;
            for (int n = 0; n <= largest; n++) yield return ("dag", family + " " + n, Families.Build(family, n));
        }
    }

    /// <summary>The multiplicative DAG families of the reference campaign (§24).</summary>
    private static readonly string[] DagFamilies =
        ["mdag", "mdagtree", "mdagq", "mdagm4", "mdag2", "mdagmix", "mdagnone", "mdagopaque", "mdagieee", "mdagnan", "mdaglong", "mdaglongtree", "mdagcustom"];
}
