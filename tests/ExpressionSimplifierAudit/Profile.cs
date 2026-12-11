using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace ExpressionSimplifierAudit;

/// <summary>
/// Cost profile of one family at one size (mission "trigonometric rule and division chains", part B): the measurement of
/// <see cref="Measure"/> split by mechanism. Every counter is read in its own instrumented run, never in a timed one:
/// <list type="bullet">
/// <item>the minimal transformation and structural visit budgets (bisection of the public limits);</item>
/// <item>transformation visits, rule candidates, rejections, applications and canonicalizations, split between the main
/// transformation (comparison depth 0) and the simplifications the comparer runs (depth 1 and more);</item>
/// <item>the factor equality probes, the comparer simplifications, their memo hits, the additive canonicalizations and the
/// canonical keys (internal <c>SimplificationMetadataStatistics</c>);</item>
/// <item>the Flatten admission counters (internal <c>FlattenAdmissionStatistics</c>);</item>
/// <item>the time and allocations of untraced runs, and the size and depth of the result.</item>
/// </list>
/// </summary>
internal static class Profile
{
    /// <summary>The internal <c>ExpressionSimplifier.ComparisonMemoDepth</c>: the comparer-simplification depth of the thread.</summary>
    private static readonly Func<int>? ComparisonDepth = typeof(ExpressionSimplifier)
        .GetProperty("ComparisonMemoDepth", BindingFlags.NonPublic | BindingFlags.Static)?.GetMethod?.CreateDelegate<Func<int>>();

    /// <summary>The internal <c>ExpressionSimplifier.MetadataStatistics</c>.</summary>
    private static readonly PropertyInfo? MetadataProperty = typeof(ExpressionSimplifier).GetProperty("MetadataStatistics", BindingFlags.NonPublic | BindingFlags.Static);

    /// <summary>The internal <c>ExpressionSimplifier.AdmissionStatistics</c>.</summary>
    private static readonly PropertyInfo? AdmissionProperty = typeof(ExpressionSimplifier).GetProperty("AdmissionStatistics", BindingFlags.NonPublic | BindingFlags.Static);

    /// <summary>The internal <c>ExpressionTransformer.CacheStatistics</c> (mission FLATTEN-SUBCACHE: generic extractions and sub-flatten cache).</summary>
    private static readonly PropertyInfo? CacheProperty = typeof(Utils.Expressions.ExpressionTransformer).GetProperty("CacheStatistics", BindingFlags.NonPublic | BindingFlags.Static);

    /// <summary>Profiles family <paramref name="family"/> at size <paramref name="n"/>.</summary>
    /// <param name="family">The family.</param>
    /// <param name="n">The size.</param>
    /// <param name="maxSeconds">The time budget of the timed runs.</param>
    /// <returns>The profile record.</returns>
    public static object Run(string family, int n, double maxSeconds)
    {
        Expression tree = Families.Build(family, n);
        ExpressionResourceLimits limits = ExpressionResourceLimits.Unlimited;

        var first = Stopwatch.StartNew();
        (Expression? result, Exception? error) = Simplification.Run(tree, limits);
        first.Stop();
        if (error is not null) return new { family, n, outcome = AuditText.Describe(error), firstMs = first.Elapsed.TotalMilliseconds };

        // Untraced timing.
        var warm = Stopwatch.StartNew();
        for (int runs = 0; first.Elapsed.TotalSeconds < 1 && (runs < 3 || warm.Elapsed.TotalSeconds < 1); runs++) Simplification.Run(tree, limits);
        var samples = new List<double>();
        long bytes = 0;
        var budget = Stopwatch.StartNew();
        do
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            Simplification.Run(tree, limits);
            watch.Stop();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            samples.Add(watch.Elapsed.TotalMilliseconds);
        }
        while (samples.Count < 15 && budget.Elapsed.TotalSeconds + samples[^1] / 1000 < maxSeconds);
        samples.Sort();

        // Minimal budgets.
        long transformVisits = MinimalBudget(tree, value => limits with { MaxTransformVisits = value });
        long structuralVisits = MinimalBudget(tree, value => limits with { MaxStructuralVisits = value });

        // Mechanisms.
        var tracer = new MechanismTracer();
        Simplification.Run(tree, limits, tracer, ExpressionTraceDetail.Detailed);
        Dictionary<string, long> metadata = Collect(MetadataProperty, () => Simplification.Run(tree, limits));
        Dictionary<string, long> admission = Collect(AdmissionProperty, () => Simplification.Run(tree, limits));
        Dictionary<string, long> cache = Collect(CacheProperty, () => Simplification.Run(tree, limits));
        (int comparerEvents, int comparerMaxDepth, SortedDictionary<int, int> histogram) = EngineInternals.Capture(() => Simplification.Run(tree, limits));

        // The second call (mission M4): its cost is what a caller pays to reach the fixed point after the first one.
        Expression second = Simplification.Run(result!, limits).Result ?? result!;
        bool fixedPoint = new StrictForm().Of(second) == new StrictForm().Of(result);
        (double secondMedianMs, long secondBytesPerOp) = Timed(result!, limits, maxSeconds);
        long secondTransformVisits = MinimalBudget(result!, value => limits with { MaxTransformVisits = value });
        long secondStructuralVisits = MinimalBudget(result!, value => limits with { MaxStructuralVisits = value });

        return new
        {
            family, n, outcome = "ok",
            fixedPoint, secondMedianMs, secondBytesPerOp, secondTransformVisits, secondStructuralVisits,
            medianMs = samples[samples.Count / 2], minMs = samples[0], runs = samples.Count,
            bytesPerOp = bytes / samples.Count,
            transformVisits, structuralVisits,
            main = tracer.Main, comparer = tracer.Nested,
            applied = tracer.Applied.OrderByDescending(p => p.Value).ToDictionary(p => p.Key, p => p.Value),
            candidates = tracer.Candidates.OrderByDescending(p => p.Value).ToDictionary(p => p.Key, p => p.Value),
            declined = tracer.Declined.OrderByDescending(p => p.Value).ToDictionary(p => p.Key, p => p.Value),
            metadata, admission, cache,
            comparerEvents, comparerMaxDepth, comparerDepthHistogram = histogram,
            inputNodes = AuditText.Count(tree), outputNodes = AuditText.Count(result), outputDepth = Depth(result),
            result = AuditText.Format(result),
        };
    }

    /// <summary>
    /// One bounded probe of family <paramref name="family"/> at size <paramref name="n"/> (mission "multiplicative DAG resource
    /// bounds"): one run under the default limits, one under the unlimited ones, each with its time and allocations, the
    /// distinct and logical node counts of the input and of the result (memoized by reference, never unfolded), and the minimal
    /// visit budgets when the unlimited run is short. Meant to run in a process of its own under the harness watchdog.
    /// </summary>
    /// <param name="family">The family.</param>
    /// <param name="n">The size.</param>
    /// <returns>The probe record.</returns>
    public static object Probe(string family, int n)
    {
        Expression tree = Families.Build(family, n);
        (long inputDistinct, long inputLogical) = DagCount(tree);

        (string defaultOutcome, double defaultMs, long defaultBytes, _) = TimedOnce(tree, ExpressionResourceLimits.Default);
        // The node limit lifted, the visit budgets kept: the walks before the first refusal are what the budgets bound.
        (string nodesOffOutcome, double nodesOffMs, long nodesOffBytes, _) = TimedOnce(tree, ExpressionResourceLimits.Default with { MaxNodes = long.MaxValue });
        (string unlimitedOutcome, double unlimitedMs, long unlimitedBytes, Expression? result) = TimedOnce(tree, ExpressionResourceLimits.Unlimited);
        (long outputDistinct, long outputLogical) = result is null ? (0, 0) : DagCount(result);

        long transformVisits = -1, structuralVisits = -1;
        Dictionary<string, long> admission = [];
        if (result is not null && unlimitedMs < 2000)
        {
            transformVisits = MinimalBudget(tree, value => ExpressionResourceLimits.Unlimited with { MaxTransformVisits = value });
            structuralVisits = MinimalBudget(tree, value => ExpressionResourceLimits.Unlimited with { MaxStructuralVisits = value });
            admission = Collect(AdmissionProperty, () => Simplification.Run(tree, ExpressionResourceLimits.Unlimited));
        }

        return new
        {
            family, n,
            inputDistinct, inputLogical,
            defaultOutcome, defaultMs, defaultBytes,
            nodesOffOutcome, nodesOffMs, nodesOffBytes,
            unlimitedOutcome, unlimitedMs, unlimitedBytes,
            outputDistinct, outputLogical,
            transformVisits, structuralVisits, admission,
        };
    }

    /// <summary>Runs one simplification of <paramref name="tree"/> and reports its outcome, time and allocations.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="limits">The limits.</param>
    /// <returns>The outcome (<c>ok</c> or the described error), the time, the allocated bytes and the result.</returns>
    private static (string Outcome, double Ms, long Bytes, Expression? Result) TimedOnce(Expression tree, ExpressionResourceLimits limits)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        (Expression? result, Exception? error) = Simplification.Run(tree, limits);
        watch.Stop();
        return (error is null ? "ok" : AuditText.Describe(error), watch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before, result);
    }

    /// <summary>The distinct (by reference) and logical (unfolded, saturated) node counts of a DAG, by memoized post-order.</summary>
    /// <param name="root">The root.</param>
    /// <returns>The two counts.</returns>
    private static (long Distinct, long Logical) DagCount(Expression root)
    {
        var logical = new Dictionary<Expression, long>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(Expression Node, bool Expanded)>();
        stack.Push((root, false));
        while (stack.Count > 0)
        {
            (Expression node, bool expanded) = stack.Pop();
            if (logical.ContainsKey(node)) continue;
            List<Expression> children = Children(node);
            if (!expanded)
            {
                stack.Push((node, true));
                foreach (Expression child in children) if (!logical.ContainsKey(child)) stack.Push((child, false));
                continue;
            }

            long count = 1;
            foreach (Expression child in children) count = count > long.MaxValue - logical[child] ? long.MaxValue : count + logical[child];
            logical[node] = count;
        }

        return (logical.Count, logical[root]);
    }

    /// <summary>The direct children of a node, for the node kinds of the DAG families (other kinds count as leaves).</summary>
    /// <param name="node">The node.</param>
    /// <returns>Its children.</returns>
    private static List<Expression> Children(Expression node) => node switch
    {
        BinaryExpression binary => [binary.Left, binary.Right],
        UnaryExpression unary => [unary.Operand],
        MethodCallExpression call => call.Object is null ? [.. call.Arguments] : [call.Object, .. call.Arguments],
        LambdaExpression lambda => [lambda.Body, .. lambda.Parameters],
        _ => [],
    };

    /// <summary>Times the untraced simplification of <paramref name="tree"/>: median of up to 15 runs after a warm-up.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="limits">The limits.</param>
    /// <param name="maxSeconds">The time budget of the timed runs.</param>
    /// <returns>The median time and the allocated bytes per run.</returns>
    private static (double MedianMs, long BytesPerOp) Timed(Expression tree, ExpressionResourceLimits limits, double maxSeconds)
    {
        var warm = Stopwatch.StartNew();
        for (int runs = 0; runs < 3 && warm.Elapsed.TotalSeconds < 1; runs++) Simplification.Run(tree, limits);
        var samples = new List<double>();
        long bytes = 0;
        var budget = Stopwatch.StartNew();
        do
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            Simplification.Run(tree, limits);
            watch.Stop();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            samples.Add(watch.Elapsed.TotalMilliseconds);
        }
        while (samples.Count < 15 && budget.Elapsed.TotalSeconds + samples[^1] / 1000 < maxSeconds);
        samples.Sort();
        return (samples[samples.Count / 2], bytes / samples.Count);
    }

    /// <summary>The smallest value of one visit budget under which the simplification of <paramref name="tree"/> succeeds.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="limitsOf">The limits with the budget set to a value.</param>
    /// <returns>The minimal budget, or -1 above 2^40.</returns>
    private static long MinimalBudget(Expression tree, Func<long, ExpressionResourceLimits> limitsOf)
    {
        bool Passes(long value) => Simplification.Run(tree, limitsOf(value)).Error is null;
        long high = 64;
        while (!Passes(high))
        {
            if (high > 1L << 40) return -1;
            high *= 2;
        }

        long low = high == 64 ? 0 : high / 2;
        while (low + 1 < high)
        {
            long middle = low + (high - low) / 2;
            if (Passes(middle)) high = middle; else low = middle;
        }

        return high;
    }

    /// <summary>Runs <paramref name="action"/> with a fresh instance of an internal statistics type installed and returns its counters.</summary>
    /// <param name="property">The internal static property that installs the statistics.</param>
    /// <param name="action">The action.</param>
    /// <returns>The non-zero counters by name (empty when the property is unavailable).</returns>
    private static Dictionary<string, long> Collect(PropertyInfo? property, Action action)
    {
        var counters = new Dictionary<string, long>();
        if (property is null)
        {
            action();
            return counters;
        }

        object statistics = Activator.CreateInstance(property.PropertyType, nonPublic: true)!;
        property.SetValue(null, statistics);
        try
        {
            action();
        }
        finally
        {
            property.SetValue(null, null);
        }

        foreach (FieldInfo field in property.PropertyType.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.FieldType == typeof(long) && (long)field.GetValue(statistics)! is long value and not 0) counters[field.Name] = value;

            // The per-cause arrays (FlattenAdmissionStatistics.Causes, SpineCauses), each entry named after its enum member.
            if (field.FieldType == typeof(long[]) && field.GetValue(statistics) is long[] values)
            {
                Type? causes = CauseEnum(property.PropertyType.Assembly, field.Name);
                for (int index = 0; index < values.Length; index++)
                {
                    if (values[index] == 0) continue;
                    string name = causes is not null && Enum.IsDefined(causes, index) ? Enum.GetName(causes, index)! : index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    counters[field.Name + "." + name] = values[index];
                }
            }
        }

        return counters;
    }

    /// <summary>The internal enum whose members index a per-cause counter array of the admission statistics.</summary>
    /// <param name="assembly">The engine assembly.</param>
    /// <param name="field">The name of the array field.</param>
    /// <returns>The enum type, or <see langword="null"/> when unknown or unavailable.</returns>
    private static Type? CauseEnum(Assembly assembly, string field) => field switch
    {
        "Causes" => assembly.GetType("Utils.Mathematics.Expressions.FlattenRefusalCause"),
        "SpineCauses" => assembly.GetType("Utils.Mathematics.Expressions.FlattenSpineRefusalCause"),
        "GroupedCauses" => assembly.GetType("Utils.Mathematics.Expressions.FlattenRefusalCause"),
        _ => null,
    };

    /// <summary>The depth of a tree.</summary>
    /// <param name="e">The tree.</param>
    /// <returns>Its depth (1 for a leaf).</returns>
    private static int Depth(Expression? e)
    {
        if (e is null) return 0;
        int max = 0;
        var stack = new Stack<(Expression Node, int Depth)>();
        stack.Push((e, 1));
        while (stack.Count > 0)
        {
            (Expression node, int depth) = stack.Pop();
            max = Math.Max(max, depth);
            switch (node)
            {
                case BinaryExpression b: stack.Push((b.Left, depth + 1)); stack.Push((b.Right, depth + 1)); break;
                case UnaryExpression u: stack.Push((u.Operand, depth + 1)); break;
                case MethodCallExpression c: foreach (Expression a in c.Arguments) stack.Push((a, depth + 1)); break;
            }
        }

        return max;
    }

    /// <summary>The counters of one side (main transformation or comparer simplifications).</summary>
    internal sealed class Side
    {
        /// <summary>Gets the transformation visits.</summary>
        public long Visits { get; set; }

        /// <summary>Gets the signature rules considered.</summary>
        public long RuleCandidates { get; set; }

        /// <summary>Gets the rules that ran and declined.</summary>
        public long RulesDeclined { get; set; }

        /// <summary>Gets the rule applications.</summary>
        public long RulesApplied { get; set; }

        /// <summary>Gets the finalizations that changed the node (canonicalizations).</summary>
        public long Canonicalizations { get; set; }

        /// <summary>Gets the chains extracted for the Flatten rules.</summary>
        public long ChainsFlattened { get; set; }
    }

    /// <summary>A detailed tracer that splits the counters by comparison depth.</summary>
    private sealed class MechanismTracer : IExpressionTransformTracer
    {
        /// <summary>Gets the counters of the main transformation.</summary>
        public Side Main { get; } = new();

        /// <summary>Gets the counters of the comparer simplifications.</summary>
        public Side Nested { get; } = new();

        /// <summary>Gets the applications per rule, prefixed by <c>main:</c> or <c>cmp:</c>.</summary>
        public Dictionary<string, long> Applied { get; } = new();

        /// <summary>Gets the candidacies per rule, prefixed by <c>main:</c> or <c>cmp:</c>.</summary>
        public Dictionary<string, long> Candidates { get; } = new();

        /// <summary>Gets the declinations per rule, prefixed by <c>main:</c> or <c>cmp:</c>.</summary>
        public Dictionary<string, long> Declined { get; } = new();

        /// <inheritdoc/>
        public void OnEvent(in ExpressionTransformEvent e)
        {
            bool nested = ComparisonDepth is not null && ComparisonDepth() > 0;
            Side side = nested ? Nested : Main;
            string prefix = nested ? "cmp:" : "main:";
            switch (e.Kind)
            {
                case ExpressionTransformEventKind.TransformEnter: side.Visits++; break;
                case ExpressionTransformEventKind.RuleCandidate:
                    side.RuleCandidates++;
                    if (e.Rule is not null) Increment(Candidates, prefix + e.Rule.DisplayName);
                    break;
                case ExpressionTransformEventKind.RuleRejected when e.Rejection == ExpressionRuleRejection.Declined:
                    side.RulesDeclined++;
                    if (e.Rule is not null) Increment(Declined, prefix + e.Rule.DisplayName);
                    break;
                case ExpressionTransformEventKind.ChainFlattened: side.ChainsFlattened++; break;
                case ExpressionTransformEventKind.Finalize when e.Outcome == ExpressionTransformOutcome.Finalized: side.Canonicalizations++; break;
                case ExpressionTransformEventKind.RuleApplied when e.Rule is not null:
                    side.RulesApplied++;
                    Increment(Applied, prefix + e.Rule.DisplayName);
                    break;
            }
        }

        /// <summary>Adds one to the counter <paramref name="key"/> of <paramref name="counters"/>.</summary>
        /// <param name="counters">The counters.</param>
        /// <param name="key">The counter name.</param>
        private static void Increment(Dictionary<string, long> counters, string key)
            => counters[key] = counters.TryGetValue(key, out long count) ? count + 1 : 1;
    }
}
