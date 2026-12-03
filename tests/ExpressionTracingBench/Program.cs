using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace ExpressionTracingBench;

/// <summary>
/// Measures one engine operation on one scenario and prints one CSV line:
/// <c>label,scenario,mode,medianNs,p25Ns,p75Ns,bytesPerOp,events</c>.
/// </summary>
/// <remarks>
/// Usage: <c>ExpressionTracingBench &lt;scenario&gt; [label] [off|minimal|collector]</c>, or <c>ExpressionTracingBench list</c>.
/// Each run measures a single scenario in a fresh process, so the variants compared by <c>run-campaign.ps1</c> never share a
/// JIT state. Only the public API is used, so the harness builds against any checkout that has the tracing API.
/// </remarks>
public static class Program
{
    /// <summary>The parameters of the scenarios.</summary>
    /// <summary>A fresh <c>t = 2 * (x2 - x3)</c> of the F3 scenarios.</summary>
    /// <returns>The product.</returns>
    private static Expression F3T() => Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(Xs[2], Xs[3]));

    private static readonly ParameterExpression[] Xs = Enumerable.Range(0, 64).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();

    /// <summary>The shared product <c>2 * (x1 * x2)</c> of the <c>dualshared16</c> scenario (mission DUAL).</summary>
    private static readonly Expression SharedProduct = Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(Xs[1], Xs[2]));

    /// <summary>
    /// The scenarios: <c>ext-root</c> isolates the fixed cost of a public operation (an opaque root, a single visit); the others
    /// grow the number of visited nodes, so a per-node cost shows as a drift proportional to their size.
    /// </summary>
    private static readonly Dictionary<string, Func<Scenario>> Scenarios = new()
    {
        ["ext-root"] = () => Simplify(new BenchExtension()),
        ["scalar"] = () => Simplify(Zero(One(Xs[0]))),
        ["binary"] = () => Simplify(Expression.Subtract(Expression.Add(Expression.Multiply(Xs[0], Expression.Constant(2.0)), Expression.Multiply(Xs[1], Expression.Constant(3.0))), Expression.Multiply(Xs[0], Expression.Constant(2.0)))),
        ["lambda"] = () => Simplify(Expression.Lambda<Func<double, double, double>>(Zero(One(Expression.Add(Xs[0], Xs[1]))), Xs[0], Xs[1])),
        ["leftsum20"] = () => Simplify(Xs.Take(20).Aggregate<Expression>(Expression.Add)),
        ["p9family16"] = () => Simplify(Enumerable.Range(0, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(i + 2.0), Xs[i % 4])).Aggregate(Expression.Add)),
        ["dag10"] = () => Simplify(Dag(10)),
        ["block16"] = () => Simplify(BlockOf(16)),
        ["li1024"] = () => Simplify(Expression.ListInit(Expression.New(typeof(List<double>)), Enumerable.Range(0, 1024).Select(i => One(Xs[i % 64])))),
        ["calls8"] = () => Simplify(new[] { "Atan", "Tan", "Cos", "Sin", "Ceiling", "Floor", "Abs", "Sqrt" }.Aggregate((Expression)Xs[0], static (e, name) => Expression.Call(typeof(double).GetMethod(name, [typeof(double)])!, e))),
        ["callsum16"] = () => Simplify(Enumerable.Range(0, 16).Select(i => (Expression)Expression.Call(typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!, Xs[i])).Aggregate(Expression.Add)),
        ["neg1"] = () => Simplify(Expression.Negate(Xs[0])),
        ["negsum16"] = () => Simplify(Enumerable.Range(0, 16).Select(i => (Expression)Expression.Negate(Xs[i])).Aggregate(Expression.Add)),
        ["neg2sum16"] = () => Simplify(Enumerable.Range(0, 16).Select(i => (Expression)Expression.Negate(Expression.Negate(Xs[i]))).Aggregate(Expression.Add)),
        ["negconst8"] = () => Simplify(Enumerable.Range(0, 8).Select(i => (Expression)Expression.Multiply(Expression.Negate(Expression.Constant(i + 2.0)), Xs[i])).Aggregate(Expression.Add)),
        ["subcall"] = () => Simplify(Expression.Subtract(Xs[2], Expression.Subtract(Xs[0], Expression.Add(Expression.Call(typeof(double).GetMethod(nameof(double.Tan), [typeof(double)])!, Xs[0]), Expression.Multiply(Xs[1], Xs[1]))))),
        ["prod2x"] = () => Simplify(Expression.Add(Expression.Multiply(Xs[0], Expression.Subtract(Xs[1], Expression.Constant(1.0))), Expression.Multiply(Xs[0], Expression.Subtract(Xs[1], Expression.Constant(1.0))))),
        ["negmul8"] = () => Simplify(Enumerable.Range(0, 8).Select(i => (Expression)Expression.Negate(Xs[i])).Aggregate(Expression.Multiply)),
        // C3c consistency (SimplifierFlatten.md §21): a refused chain factored at its boundary, one left as it is, coefficients
        // of both signs, a binary factoring of two single terms, and a refused chain below a call.
        ["refused16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Xs[0], Xs[i])).Aggregate((Expression)Expression.Subtract(Expression.Constant(2.0), Expression.Constant(1.0)), Expression.Add)),
        ["refusednone16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Xs[i], Xs[i + 20])).Aggregate((Expression)Expression.Subtract(Expression.Constant(2.0), Expression.Constant(1.0)), Expression.Add)),
        ["mixsign16"] = () => Simplify(Enumerable.Range(0, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(i % 4 < 2 ? 2.0 : -2.0), Xs[i])).Aggregate(Expression.Add)),
        // Mission DUAL (§29): subtracted products with positive, negative and mixed coefficients, without a coefficient, a shared
        // product, factored products, quotient products, and groups simplified then inverted.
        ["dualsubpos16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(i + 1.0), Xs[i])).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Subtract)),
        ["dualsubpos16x2"] = () => SimplifyTwice(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(i + 1.0), Xs[i])).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Subtract)),
        ["dualsubneg16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(-(i + 1.0)), Xs[i])).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Subtract)),
        ["dualmix16"] = () => Simplify(Enumerable.Range(1, 16).Aggregate((Expression)Expression.Divide(Xs[0], Xs[63]), static (acc, i) => (i % 4) switch
        {
            0 => Expression.Subtract(acc, Expression.Multiply(Expression.Constant(i + 1.0), Xs[i])),
            1 => Expression.Add(acc, Expression.Multiply(Expression.Constant(-(i + 1.0)), Xs[i])),
            2 => Expression.Subtract(acc, Expression.Multiply(Expression.Constant(-(i + 1.0)), Xs[i])),
            _ => Expression.Add(acc, Expression.Multiply(Expression.Constant(i + 1.0), Xs[i])),
        })),
        ["dualnocoef16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Xs[i], Xs[i + 20])).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Subtract)),
        ["dualshared16"] = () => Simplify(Enumerable.Range(1, 16).Aggregate((Expression)Expression.Divide(Xs[0], Xs[63]), static (acc, i) => i % 2 == 1 ? Expression.Subtract(acc, SharedProduct) : Expression.Add(acc, SharedProduct))),
        ["dualfactored16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(2.0), Expression.Add(Xs[i], Xs[62]))).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Subtract)),
        ["dualquot16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(i + 1.0), Expression.Divide(Xs[i], Xs[61]))).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Subtract)),
        ["dualinv8"] = () => Simplify(Enumerable.Range(1, 8).Aggregate((Expression)Expression.Divide(Xs[0], Xs[63]), static (acc, i) => Expression.Negate(Expression.Subtract(acc, Expression.Multiply(Expression.Constant(i + 1.0), Xs[i]))))),
        ["coef2"] = () => Simplify(Expression.Add(Expression.Multiply(Xs[0], Expression.Add(Xs[1], Expression.Constant(0.0))), Xs[0])),
        ["refusedcall"] = () => Simplify(Expression.Add(Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, Expression.Subtract(Expression.Subtract(Expression.Subtract(Expression.Constant(2.0), Expression.Constant(10.0)), Xs[2]), Expression.Multiply(Xs[0], Xs[2]))), Xs[1])),
        // Mission M4 (SimplifierFlatten.md §22): refused chains whose canonical result ends with a factorable suffix, with and
        // without a common factor, behind observable calls, and nested#1179. The "x2" variants run Simplify on the result of
        // Simplify: the cost of reaching the fixed point, to compare with one call of the candidate.
        ["m4suffix16"] = () => Simplify(SuffixChain(16)),
        ["m4suffix16x2"] = () => SimplifyTwice(SuffixChain(16)),
        ["m4none16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Call(typeof(Math).GetMethod(nameof(Math.Sin), [typeof(double)])!, Xs[i]), Xs[i + 20])).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Add)),
        ["m4calls8"] = () => Simplify(Enumerable.Range(1, 8).SelectMany(i => new Expression[] { Expression.Multiply(Expression.Constant(2.0), Xs[i]), Expression.Call(typeof(Program).GetMethod(nameof(Observable))!) }).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Add)),
        ["nested1179"] = () => Simplify(Nested1179()),
        ["nested1179x2"] = () => SimplifyTwice(Nested1179()),
        // Mission B (SimplifierFlatten.md §23): binary factorings of refused chains with a sum or a quotient as a factor, groups of
        // identical quotients, a refused chain without any common factor, and observable calls; "x2" as for M4.
        ["nested3633"] = () => Simplify(Nested3633()),
        ["nested3633x2"] = () => SimplifyTwice(Nested3633()),
        ["bfgroup8"] = () => Simplify(QuotientGroup(8)),
        ["bfgroup8x2"] = () => SimplifyTwice(QuotientGroup(8)),
        ["bfsum16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Xs[i], Expression.Add(Expression.Constant(1.0), Xs[62]))).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Add)),
        ["bfsum16x2"] = () => SimplifyTwice(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Xs[i], Expression.Add(Expression.Constant(1.0), Xs[62]))).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Add)),
        ["bfnone16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Xs[i], Expression.Divide(Xs[i + 20], Xs[i + 40]))).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Add)),
        ["bfcalls8"] = () => Simplify(Enumerable.Range(1, 8).SelectMany(i => new Expression[] { Expression.Multiply(Xs[i], Expression.Divide(Xs[61], Xs[62])), Expression.Call(typeof(Program).GetMethod(nameof(Observable))!) }).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Add)),
        // Multiplicative DAG resource bounds (SimplifierFlatten.md §24): ordinary product terms (the plain walk only), a legitimate
        // shared product (within the allowance), a shared product beyond it (refused by the factorable family), its tree copy, and
        // a long integral product (the counted factor collection).
        // Mission K/N/F (SimplifierFlatten.md §26): a coefficient growing by one term per binary factoring (one and two calls), a
        // negated leaf minus a mixed group (N), a signed pair and a subtracted factored product of a mixed sum (F), and a chain of
        // nested negated differences.
        ["knfcoef16"] = () => Simplify(GrowingCoefficient(16)),
        ["knfcoef16x2"] = () => SimplifyTwice(GrowingCoefficient(16)),
        ["knfnegsum8"] = () => Simplify(Expression.Subtract(Expression.Negate(Expression.Divide(Xs[0], Xs[1])), Enumerable.Range(2, 8).Select(i => (Expression)Expression.Multiply(Expression.Constant(i % 2 == 0 ? 2.0 : -2.0), Xs[i])).Aggregate(Expression.Subtract))),
        ["knfpair"] = () => Simplify(Expression.Subtract(Expression.Multiply(Expression.Constant(-2.0), Xs[0]), Expression.Multiply(Expression.Constant(-2.0), Xs[1]))),
        ["knfprod"] = () => Simplify(Expression.Subtract(Expression.Divide(Xs[0], Xs[1]), Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(Xs[2], Xs[3])))),
        ["knfnest8"] = () => Simplify(Enumerable.Range(1, 8).Aggregate((Expression)Xs[0], static (e, i) => Expression.Negate(Expression.Subtract(e, Xs[i])))),
        // Mission F3 (SimplifierFlatten.md §27): the three regressions of F2 (an oriented group met again), a pair of opposite
        // factors, sixteen distinct opposite pairs, sixteen products of distinct sums without a partner, an opposite pair of
        // sixteen-term sums, and products without a sum factor (the fast path).
        ["f3regress"] = () => Simplify(Expression.Add(Expression.Subtract(Expression.Subtract(Expression.Divide(Xs[0], Xs[1]), F3T()), F3T()), F3T())),
        ["f3regressx2"] = () => SimplifyTwice(Expression.Add(Expression.Subtract(Expression.Subtract(Expression.Divide(Xs[0], Xs[1]), F3T()), F3T()), F3T())),
        ["f3pair"] = () => Simplify(Expression.Add(Expression.Multiply(Expression.Constant(4.0), Expression.Subtract(Xs[3], Xs[2])), Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(Xs[2], Xs[3])))),
        ["f3pairs16"] = () => Simplify(Enumerable.Range(0, 16).SelectMany(i => new Expression[] { Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(Xs[2 + 2 * i], Xs[3 + 2 * i])), Expression.Multiply(Expression.Constant(4.0), Expression.Subtract(Xs[3 + 2 * i], Xs[2 + 2 * i])) }).Prepend(Expression.Divide(Xs[0], Xs[1])).Aggregate(Expression.Add)),
        ["f3nomatch16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(Xs[i], Xs[i + 20]))).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Add)),
        ["f3big16"] = () => Simplify(Expression.Add(Expression.Divide(Xs[0], Xs[63]), Expression.Add(Expression.Multiply(Expression.Constant(2.0), Enumerable.Range(2, 15).Select(i => (Expression)Xs[i]).Aggregate((Expression)Xs[1], Expression.Subtract)), Expression.Multiply(Expression.Constant(4.0), Enumerable.Range(2, 15).Select(i => (Expression)Xs[i]).Aggregate((Expression)Expression.Negate(Xs[1]), Expression.Add))))),
        ["f3ctrl16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(Xs[i], Xs[i + 20]))).Prepend(Expression.Divide(Xs[0], Xs[63])).Aggregate(Expression.Add)),
        ["prodsum16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Expression.Multiply(Xs[0], Xs[i]), Xs[i + 20])).Aggregate(Expression.Add)),
        // Mission NAN: the NaN fold under the three modes (the mode is set by reflection, so a checkout without the axis runs the default).
        ["nanpow16"] = () => Simplify(NaNNest(16, static e => Expression.Power(e, Xs[1]))),
        ["nanabs16"] = () => Simplify(NaNNest(16, static e => Expression.Call(typeof(Math).GetMethod(nameof(Math.Abs), [typeof(double)])!, e))),
        ["nanrefused64"] = () => Simplify(NaNRefusedChain(64)),
        ["nanrefused64-math"] = () => SimplifyWithMode(NaNRefusedChain(64), "Mathematical"),
        ["nanrefused64-aggr"] = () => SimplifyWithMode(NaNRefusedChain(64), "Aggressive"),
        ["nanround-math"] = () => SimplifyWithMode(Expression.Add(Expression.Constant(double.NaN), Expression.Call(typeof(Math).GetMethod(nameof(Math.Round), [typeof(double), typeof(int)])!, Xs[0], Expression.Constant(2))), "Mathematical"),
        ["nancall-aggr"] = () => SimplifyWithMode(Expression.Add(Expression.Constant(double.NaN), Expression.Call(typeof(Program).GetMethod(nameof(Observable))!)), "Aggressive"),
        ["nansum16"] = () => Simplify(Enumerable.Range(1, 16).Select(i => (Expression)Expression.Multiply(Xs[i], Xs[i + 20])).Prepend(Expression.Constant(double.NaN)).Aggregate(Expression.Add)),
        ["nansumcalls8"] = () => Simplify(Enumerable.Range(1, 8).SelectMany(i => new Expression[] { Expression.Multiply(Xs[i], Xs[i + 20]), Expression.Call(typeof(Program).GetMethod(nameof(Observable))!) }).Prepend(Expression.Constant(double.NaN)).Aggregate(Expression.Add)),
        ["nanprod8"] = () => Simplify(Enumerable.Range(1, 8).Select(i => (Expression)Expression.Add(Xs[i], Xs[i + 20])).Prepend(Expression.Constant(double.NaN)).Aggregate(Expression.Multiply)),
        ["nandag10"] = () => Simplify(Expression.Add(Expression.Constant(double.NaN), Dag(10))),
        ["nanreassoc"] = () => Simplify(Expression.Subtract(Expression.Divide(Expression.Constant(0.0), Expression.Constant(0.0)), Enumerable.Range(1, 8).Select(i => (Expression)Expression.Power(Xs[i], Xs[i + 20])).Aggregate(Expression.Add))),
        ["nanreassocx2"] = () => SimplifyTwice(Expression.Subtract(Expression.Divide(Expression.Constant(0.0), Expression.Constant(0.0)), Enumerable.Range(1, 8).Select(i => (Expression)Expression.Power(Xs[i], Xs[i + 20])).Aggregate(Expression.Add))),
        ["nandivdiv"] = () => Simplify(Expression.Divide(Expression.Divide(Xs[0], Xs[1]), Expression.Divide(Expression.Constant(0.0), Expression.Constant(0.0)))),
        ["nandivdivx2"] = () => SimplifyTwice(Expression.Divide(Expression.Divide(Xs[0], Xs[1]), Expression.Divide(Expression.Constant(0.0), Expression.Constant(0.0)))),
        ["mdag2x3"] = () => Simplify(MulDagSum(3, shared: true)),
        ["mdag2x7"] = () => Simplify(MulDagSum(7, shared: true)),
        ["mdag2x7tree"] = () => Simplify(MulDagSum(7, shared: false)),
        ["lmullong32"] = () => Simplify(Enumerable.Range(0, 32).Select(i => (Expression)Ls[i % 4]).Aggregate(Expression.Multiply)),
        ["opt-ext-root"] = () => Optimize(new BenchExtension()),
        ["opt-scalar"] = () => Optimize(Expression.Add(Expression.Multiply(Xs[0], Expression.Constant(1.0)), Expression.Constant(-0.0))),
        ["opt-lambda"] = () => Optimize(Expression.Lambda<Func<double, double, double>>(Expression.Add(Expression.Multiply(Xs[0], Expression.Constant(1.0)), Xs[1]), Xs[0], Xs[1])),
        ["opt-leftsum20"] = () => Optimize(Xs.Take(20).Aggregate<Expression>(Expression.Add)),
        ["opt-block16"] = () => Optimize(BlockOf(16)),
        ["opt-li1024"] = () => Optimize(Expression.ListInit(Expression.New(typeof(List<double>)), Enumerable.Range(0, 1024).Select(i => One(Xs[i % 64])))),
        ["cmp-pos"] = () => Compare(Chain(8), Chain(8)),
        ["hash"] = () => Hash(Chain(8)),
    };

    /// <summary>Runs one measurement.</summary>
    /// <param name="args">The scenario, the label and the tracing mode.</param>
    /// <returns>0 on success, 2 on an unknown argument.</returns>
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] == "list")
        {
            Console.WriteLine(string.Join(Environment.NewLine, Scenarios.Keys));
            return args.Length == 0 ? 2 : 0;
        }

        if (!Scenarios.TryGetValue(args[0], out Func<Scenario>? factory))
        {
            Console.Error.WriteLine("Unknown scenario: " + args[0]);
            return 2;
        }

        string label = args.Length > 1 ? args[1] : "run";
        string mode = args.Length > 2 ? args[2] : "off";
        var counter = new CountingTracer();
        IDisposable? scope = mode switch
        {
            "off" => null,
            "minimal" => ExpressionTransformTracing.Begin(counter),
            "collector" => ExpressionTransformTracing.Begin(new CountingCollector(counter, 65_536)),
            _ => null,
        };
        if (scope is null && mode != "off")
        {
            Console.Error.WriteLine("Unknown mode: " + mode);
            return 2;
        }

        Func<object?> operation = factory().Operation;
        Measurement measurement = Measure(operation);
        scope?.Dispose();

        long eventsPerOp = measurement.Operations == 0 ? 0 : counter.Count / (measurement.Operations + measurement.WarmupOperations);
        Console.WriteLine(string.Join(
            ",",
            label,
            args[0],
            mode,
            measurement.Median.ToString("F1", CultureInfo.InvariantCulture),
            measurement.P25.ToString("F1", CultureInfo.InvariantCulture),
            measurement.P75.ToString("F1", CultureInfo.InvariantCulture),
            measurement.BytesPerOperation.ToString(CultureInfo.InvariantCulture),
            eventsPerOp.ToString(CultureInfo.InvariantCulture)));
        return 0;
    }

    /// <summary>Warms the operation up (at least 10 calls and 1.5 s), then times 25 batches of about 20 ms each.</summary>
    /// <param name="operation">The operation.</param>
    /// <returns>The per-operation quartiles and allocations.</returns>
    private static Measurement Measure(Func<object?> operation)
    {
        var warm = Stopwatch.StartNew();
        long warmup = 0;
        while (warmup < 10 || warm.ElapsedMilliseconds < 1500)
        {
            operation();
            warmup++;
        }

        var calibration = Stopwatch.StartNew();
        int batch = 0;
        while (calibration.ElapsedMilliseconds < 20)
        {
            operation();
            batch++;
        }

        warmup += batch;
        batch = Math.Max(1, batch);
        var samples = new List<double>();
        long bytes = 0, operations = 0;
        for (int b = 0; b < 25; b++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < batch; i++)
            {
                operation();
            }

            watch.Stop();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            operations += batch;
            samples.Add(watch.Elapsed.TotalNanoseconds / batch);
        }

        samples.Sort();
        return new Measurement(samples[samples.Count / 4], samples[samples.Count / 2], samples[samples.Count * 3 / 4], bytes / operations, operations, warmup);
    }

    /// <summary>A simplification scenario.</summary>
    /// <param name="tree">The tree to simplify.</param>
    /// <returns>The scenario.</returns>
    private static Scenario Simplify(Expression tree)
    {
        var simplifier = new ExpressionSimplifier();
        return new Scenario(() => simplifier.Simplify(tree));
    }

    /// <summary>A simplification scenario under a NaN fold mode, set by reflection (mission NAN); the default where the axis is absent.</summary>
    /// <param name="tree">The tree to simplify.</param>
    /// <param name="mode">The name of the <c>ExpressionNaNFoldingMode</c> value.</param>
    /// <returns>The scenario.</returns>
    private static Scenario SimplifyWithMode(Expression tree, string mode)
    {
        var options = new ExpressionSimplifierOptions();
        System.Reflection.PropertyInfo? property = typeof(ExpressionSimplifierOptions).GetProperty("NaNFoldingMode");
        if (property is not null) property.SetValue(options, Enum.Parse(property.PropertyType, mode));
        var simplifier = new ExpressionSimplifier { Options = options };
        return new Scenario(() => simplifier.Simplify(tree));
    }

    /// <summary><c>NaN + w(NaN + w(… x0))</c>: a NaN nesting whose levels wrap an operand with <paramref name="wrap"/>.</summary>
    /// <param name="depth">The number of levels.</param>
    /// <param name="wrap">The wrapper of each level.</param>
    /// <returns>The nesting.</returns>
    private static Expression NaNNest(int depth, Func<Expression, Expression> wrap)
    {
        Expression tree = Xs[0];
        for (int level = 0; level < depth; level++) tree = Expression.Add(Expression.Constant(double.NaN), wrap(tree));
        return tree;
    }

    /// <summary><c>NaN + (NaN * (NaN + … Observable()))</c>: nested refused folds (C2b family C).</summary>
    /// <param name="depth">The number of levels.</param>
    /// <returns>The nesting.</returns>
    private static Expression NaNRefusedChain(int depth)
    {
        Expression tree = Expression.Call(typeof(Program).GetMethod(nameof(Observable))!);
        for (int level = 0; level < depth; level++) tree = level % 2 == 0 ? Expression.Add(Expression.Constant(double.NaN), tree) : Expression.Multiply(Expression.Constant(double.NaN), tree);
        return tree;
    }

    /// <summary>A simplification scenario run twice: <c>Simplify(Simplify(tree))</c>, the cost of reaching the fixed point.</summary>
    /// <param name="tree">The tree to simplify.</param>
    /// <returns>The scenario.</returns>
    private static Scenario SimplifyTwice(Expression tree)
    {
        var simplifier = new ExpressionSimplifier();
        return new Scenario(() => simplifier.Simplify(simplifier.Simplify(tree)));
    }

    /// <summary>
    /// <c>x1*s + x2*s + ... + xn*s</c> with one shared sum <c>s = x62 + x63</c>, left-associated: a binary factoring per level, whose
    /// coefficient of added terms grows by one term (mission K/N/F, K).
    /// </summary>
    /// <param name="terms">The number of products.</param>
    /// <returns>The chain.</returns>
    private static Expression GrowingCoefficient(int terms)
    {
        Expression shared = Expression.Add(Xs[62], Xs[63]);
        return Enumerable.Range(1, terms).Select(i => (Expression)Expression.Multiply(Xs[i], shared)).Aggregate(Expression.Add);
    }

    /// <summary>
    /// <c>((2*x1 + x0/x63) + 2*x2) + ... + 2*xn</c>: refused by the quotient at every level, whose canonical result ends with the
    /// factorable suffix of the products (mission M4).
    /// </summary>
    /// <param name="terms">The number of products.</param>
    /// <returns>The chain.</returns>
    private static Expression SuffixChain(int terms)
        => Enumerable.Range(2, terms - 1).Aggregate(
            (Expression)Expression.Add(Expression.Multiply(Expression.Constant(2.0), Xs[1]), Expression.Divide(Xs[0], Xs[63])),
            (chain, i) => Expression.Add(chain, Expression.Multiply(Expression.Constant(2.0), Xs[i])));

    /// <summary>The <see cref="long"/> parameters of the integral product scenario.</summary>
    private static readonly ParameterExpression[] Ls = Enumerable.Range(0, 4).Select(i => Expression.Parameter(typeof(long), "l" + i)).ToArray();

    /// <summary>
    /// <c>s * x2 + s * x3</c> with <c>s = x0 * x1</c> squared <paramref name="levels"/> times, shared by both terms and by its own
    /// operands, or rebuilt as a tree (SimplifierFlatten.md §24).
    /// </summary>
    /// <param name="levels">The number of squarings.</param>
    /// <param name="shared">Whether the product is one shared instance.</param>
    /// <returns>The tree.</returns>
    private static Expression MulDagSum(int levels, bool shared)
    {
        Expression Tree(int level) => level == 0 ? Expression.Multiply(Xs[0], Xs[1]) : Expression.Multiply(Tree(level - 1), Tree(level - 1));
        Expression product = Expression.Multiply(Xs[0], Xs[1]);
        for (int level = 0; level < levels; level++) product = Expression.Multiply(product, product);
        return shared
            ? Expression.Add(Expression.Multiply(product, Xs[2]), Expression.Multiply(product, Xs[3]))
            : Expression.Add(Expression.Multiply(Tree(levels), Xs[2]), Expression.Multiply(Tree(levels), Xs[3]));
    }

    /// <summary>nested#1179 of the S5 campaign: <c>(-2 * (y / 1)) - ((x / (y / 0)) + (-1 * (2 * z)))</c>.</summary>
    /// <returns>The tree.</returns>
    private static Expression Nested1179()
        => Expression.Subtract(
            Expression.Multiply(Expression.Constant(-2.0), Expression.Divide(Xs[1], Expression.Constant(1.0))),
            Expression.Add(Expression.Divide(Xs[0], Expression.Divide(Xs[1], Expression.Constant(0.0))), Expression.Multiply(Expression.Constant(-1.0), Expression.Multiply(Expression.Constant(2.0), Xs[2]))));

    /// <summary>nested#3633 of the S5 campaign: <c>((((1E+300 / z) / (z / -2)) - (((-1 - x) - y) - x)) - ((z * x) - (-2 * x))) - -2</c>.</summary>
    /// <returns>The tree.</returns>
    private static Expression Nested3633()
    {
        Expression x = Xs[0], y = Xs[1], z = Xs[2];
        Expression C(double value) => Expression.Constant(value);
        return Expression.Subtract(
            Expression.Subtract(
                Expression.Subtract(Expression.Divide(Expression.Divide(C(1E+300), z), Expression.Divide(z, C(-2))), Expression.Subtract(Expression.Subtract(Expression.Subtract(C(-1), x), y), x)),
                Expression.Subtract(Expression.Multiply(z, x), Expression.Multiply(C(-2), x))),
            C(-2));
    }

    /// <summary><c>((y + x/z) + x/z) + ... + x/z</c>: a group of identical quotients the canonicalization keeps unmerged (mission B).</summary>
    /// <param name="terms">The number of quotients.</param>
    /// <returns>The chain.</returns>
    private static Expression QuotientGroup(int terms)
        => Enumerable.Range(0, terms).Aggregate((Expression)Xs[1], (chain, _) => Expression.Add(chain, Expression.Divide(Xs[0], Xs[2])));

    /// <summary>An observable call of the M4 scenarios (never evaluated: the trees are only simplified).</summary>
    /// <returns>1.</returns>
    public static double Observable() => 1;

    /// <summary>An optimisation scenario (<see cref="ExpressionOptimiser"/>).</summary>
    /// <param name="tree">The tree to optimise.</param>
    /// <returns>The scenario.</returns>
    private static Scenario Optimize(Expression tree)
    {
        var optimiser = new ExpressionOptimiser();
        return new Scenario(() => optimiser.Optimize(tree));
    }

    /// <summary>A structural comparison scenario.</summary>
    /// <param name="left">The left tree.</param>
    /// <param name="right">The right tree (a distinct instance, so the reference fast path does not apply).</param>
    /// <returns>The scenario.</returns>
    private static Scenario Compare(Expression left, Expression right) => new(() => ExpressionComparer.Default.Equals(left, right));

    /// <summary>A structural hash scenario.</summary>
    /// <param name="tree">The tree.</param>
    /// <returns>The scenario.</returns>
    private static Scenario Hash(Expression tree) => new(() => ExpressionComparer.Default.GetHashCode(tree));

    /// <summary>Wraps <paramref name="e"/> as <c>e * 1</c>.</summary>
    /// <param name="e">The operand.</param>
    /// <returns>The product.</returns>
    private static Expression One(Expression e) => Expression.Multiply(e, Expression.Constant(1.0));

    /// <summary>Wraps <paramref name="e"/> as <c>e + 0</c>.</summary>
    /// <param name="e">The operand.</param>
    /// <returns>The sum.</returns>
    private static Expression Zero(Expression e) => Expression.Add(e, Expression.Constant(0.0));

    /// <summary>Builds a DAG where every level reuses the previous one twice.</summary>
    /// <param name="levels">The number of levels.</param>
    /// <returns>The DAG.</returns>
    private static Expression Dag(int levels)
    {
        Expression e = One(Xs[0]);
        for (int i = 0; i < levels; i++)
        {
            e = Expression.Add(e, e);
        }

        return e;
    }

    /// <summary>Builds a block of <paramref name="n"/> chained assignments.</summary>
    /// <param name="n">The number of variables.</param>
    /// <returns>The block.</returns>
    private static Expression BlockOf(int n)
    {
        ParameterExpression[] variables = Enumerable.Range(0, n).Select(i => Expression.Variable(typeof(double), "a" + i)).ToArray();
        var body = new List<Expression>();
        for (int i = 0; i < n; i++)
        {
            body.Add(Expression.Assign(variables[i], One(i == 0 ? Xs[0] : variables[i - 1])));
        }

        body.Add(Zero(variables[n - 1]));
        return Expression.Block(variables, body);
    }

    /// <summary>Builds a fresh subtraction chain of products of <paramref name="n"/> terms.</summary>
    /// <param name="n">The number of terms.</param>
    /// <returns>The chain.</returns>
    private static Expression Chain(int n)
        => Enumerable.Range(0, n)
            .Select(i => (Expression)Expression.Multiply(Expression.Constant(i + 2.0), Xs[i]))
            .Aggregate(Expression.Subtract);

    /// <summary>An operation to measure.</summary>
    /// <param name="Operation">The operation.</param>
    private sealed record Scenario(Func<object?> Operation);

    /// <summary>The result of a measurement, in nanoseconds per operation.</summary>
    /// <param name="P25">The first quartile.</param>
    /// <param name="Median">The median.</param>
    /// <param name="P75">The third quartile.</param>
    /// <param name="BytesPerOperation">The bytes allocated per operation.</param>
    /// <param name="Operations">The number of timed operations.</param>
    /// <param name="WarmupOperations">The number of operations run before timing.</param>
    private sealed record Measurement(double P25, double Median, double P75, long BytesPerOperation, long Operations, long WarmupOperations);
}

/// <summary>The minimal tracer: counts the events.</summary>
internal sealed class CountingTracer : IExpressionTransformTracer
{
    /// <summary>Gets the number of events received.</summary>
    public long Count { get; private set; }

    /// <inheritdoc/>
    public void OnEvent(in ExpressionTransformEvent traceEvent) => Count++;
}

/// <summary>A bounded collector that also counts the events (the realistic diagnostic configuration).</summary>
/// <param name="counter">The counter.</param>
/// <param name="capacity">The capacity of the collector.</param>
internal sealed class CountingCollector(CountingTracer counter, int capacity) : IExpressionTransformTracer
{
    /// <summary>The collector.</summary>
    private readonly ExpressionTraceCollector _collector = new(capacity);

    /// <inheritdoc/>
    public void OnEvent(in ExpressionTransformEvent traceEvent)
    {
        counter.OnEvent(traceEvent);
        _collector.OnEvent(traceEvent);
    }
}

/// <summary>A benign extension node: the simplifier treats it as an opaque root, which isolates the fixed cost of an operation.</summary>
internal sealed class BenchExtension : Expression
{
    /// <inheritdoc/>
    public override ExpressionType NodeType => ExpressionType.Extension;

    /// <inheritdoc/>
    public override Type Type => typeof(double);

    /// <inheritdoc/>
    public override bool CanReduce => true;

    /// <inheritdoc/>
    public override Expression Reduce() => Constant(1.0);
}
