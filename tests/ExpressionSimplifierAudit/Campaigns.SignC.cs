using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using Utils.Expressions;

namespace ExpressionSimplifierAudit;

/// <summary>
/// The reproductions (mission SIGN-C, <c>docs/expressions/SimplifierFlatten.md</c> §32) of the negated products, free and bound, under the variant of the run
/// (<c>S5_SIGNC_VARIANT</c>). Each template is simplified up to six times; the first result, the fixed point, the number of calls,
/// the rules applied by the first call and the values (bit for bit on <see cref="double"/>, two <c>NaN</c> agreeing) are written to
/// <c>signc.tsv</c>.
/// </summary>
internal static class SignCProbe
{
    /// <summary>The reproductions of phase B, then the shapes of phases H and K.</summary>
    public static readonly (string Set, string Template)[] Templates =
    [
        ("B", "-(-2 * x)"),
        ("B", "-(2 * x)"),
        ("B", "-((-2 * x) - (2 * y))"),
        ("B", "(-2 * (x + y)) + (-2 * z)"),
        ("B", "-2 * (-x)"),
        ("B", "-(2 * (x - y))"),
        ("B", "-(-2 * (x - y))"),
        ("B", "-(x * (2 * y))"),
        ("B", "-(2 * (x * y))"),
        ("B", "0 - (2 * x)"),
        ("B", "0 - (-2 * x)"),
        ("B", "(1 - (2 * x)) - 1"),
        ("B", "-(x * -2)"),
        ("B", "-(x * 2)"),
        ("B", "-(-(-2 * x))"),
        ("B", "-(2 * -x)"),
        ("B", "x * -1 * (2 * y)"),
        ("B", "-(2.5 * x)"),
        ("B", "-(1 * x)"),
        ("B", "-(-1 * x)"),
        ("H", "-(2 * (x + y))"),
        ("H", "-(-2 * (x + y))"),
        ("H", "-(2 * (0 - x - y))"),
        ("H", "-(2 * (x - y)) + 2 * (y - x)"),
        ("H", "-(2 * (x - y)) - 2 * (y - x)"),
        ("H", "a - 2 * (x - y)"),
        ("H", "a + -(2 * (x - y))"),
        ("H", "a - -(2 * (x - y))"),
        ("H", "a + -2 * (x - y)"),
        ("H", "(4 * (y - x)) + (2 * (x - y))"),
        ("H", "2 * (x - y) - 4 * (x - y)"),
        ("H", "4 * (y - x) + 2 * (x - y)"),
        ("H", "((q - t) - t) + t"),
        ("H", "(q - (t + t)) + t"),
        ("H", "(q + t) - (t + t)"),
        ("H", "-(2 * (x - y)) + -(2 * (x - y))"),
        ("H", "-(2 * (x - y)) * 3"),
        ("H", "-(2 * (x - y)) / z"),
        ("H", "(-(2 * x)) ^ 2"),
        ("H", "z ^ (-(2 * x))"),
        ("H", "-(2 * x) / y"),
        ("H", "y / -(2 * x)"),
        ("H", "-(2 * x) * -(3 * y)"),
        ("H", "-(2 * x) + -(2 * y)"),
        ("H", "-(2 * x) - (2 * y)"),
        ("H", "-(2 * x) + (2 * y)"),
        ("H", "-(-2 * x) + (2 * x)"),
        ("H", "-(2 * x) + (2 * x)"),
        ("H", "q - 2 * (x + z) - 2 * (y + z)"),
        ("H", "-(2 * (x + z)) - 2 * (y + z)"),
        ("H", "-((x * 2) + (y * 2))"),
        ("H", "-((2 * x) + (2 * y))"),
        ("H", "-((2 * x) - (2 * y))"),
        ("H", "-(-(2 * x) - (2 * y))"),
        ("H", "sin(-(2 * x))"),
        ("H", "-(2 * sin(x))"),
        ("H", "-(2 * (x / y))"),
        ("H", "-(2 * x) + a - -(2 * x)"),
        ("H", "(a - (b / e) - (c * -6.5)) + d"),
        ("H", "((a - (b / e)) + (c * -6.5)) + d"),
        ("H", "-((-2 * x) * (-3 * y))"),
        ("H", "-(2 * x * x)"),
        ("H", "-(x * x * 2)"),
        ("H", "-(2 * x) * x"),
        ("H", "x * -(2 * x)"),
    ];

    /// <summary>The sample points, one value per placeholder in alphabetical order (cycled).</summary>
    private static readonly double[][] Samples =
    [
        [1.5, -2.25, 3.75, 0.5, -7.0, 11.0],
        [-0.0, 0.0, 1e308, -1e308, 4.9e-324, -2.5],
        [double.Epsilon, -3.0, 1e-300, 7.0, double.MaxValue, -0.125],
        [2.0, 2.0, -2.0, 3.0, 5.0, 0.1],
    ];

    /// <summary>Runs the probe.</summary>
    /// <param name="options">The options (<c>--out</c>).</param>
    /// <param name="outDirectory">The output directory.</param>
    /// <param name="extraFile">A file of extra templates (one per line), or <see langword="null"/>.</param>
    /// <returns>0.</returns>
    public static int Run(string outDirectory, string? extraFile)
    {
        Directory.CreateDirectory(outDirectory);
        var rows = new StringBuilder("set\ttemplate\tbinding\tpass1\tfixed\tcalls\tstatus\tvalues\trules\n");
        IEnumerable<(string Set, string Template)> templates = Templates;
        if (extraFile is not null) templates = templates.Concat(File.ReadAllLines(extraFile).Where(l => l.Trim().Length > 0 && !l.StartsWith('#')).Select(l => ("X", l.Trim())));
        foreach ((string set, string text) in templates)
        {
            foreach (bool bound in new[] { false, true })
            {
                Worker.BeginCase("signc " + text);
                var template = new Template(text);
                var parameters = template.Placeholders.ToDictionary(c => c, c => c switch { 'x' => Corpus.X, 'y' => Corpus.Y, 'z' => Corpus.Z, _ => Expression.Parameter(typeof(double), c.ToString()) });
                Expression body = template.Build(parameters.ToDictionary(p => p.Key, p => (Expression)p.Value));
                ParameterExpression[] ordered = template.Placeholders.Select(c => parameters[c]).ToArray();
                Expression source = bound ? Expression.Lambda(body, ordered) : body;
                rows.Append(set).Append('\t').Append(text).Append('\t').Append(bound ? "bound" : "free").Append('\t').Append(Describe(source, ordered, bound)).Append('\n');
            }
        }

        File.WriteAllText(Path.Combine(outDirectory, "signc.tsv"), rows.ToString(), new UTF8Encoding(false));
        Console.WriteLine(NegatedProductVariantSwitch.Describe() + "; " + OppositeCoefficientVariantSwitch.Describe());
        Console.Write(rows.ToString());
        return 0;
    }

    /// <summary>Simplifies a source up to six times and describes the passes.</summary>
    /// <param name="source">The source.</param>
    /// <param name="parameters">The parameters of the values.</param>
    /// <param name="bound">Whether the source is a lambda.</param>
    /// <returns>The tab-separated description.</returns>
    private static string Describe(Expression source, ParameterExpression[] parameters, bool bound)
    {
        var collector = new ExpressionTraceCollector(200_000, ExpressionTraceRetention.KeepFirst);
        Expression current = source;
        Expression? first = null;
        string status = "fixed";
        int calls = 0;
        var seen = new List<string> { new StrictForm().Of(source) };
        for (int pass = 1; pass <= 6; pass++)
        {
            (Expression? result, Exception? error) = Simplification.Run(current, null, pass == 1 ? collector : null);
            if (error is not null) return "throws " + error.GetType().Name + "\t\t" + pass + "\terror\t\t";
            calls = pass;
            first ??= result;
            string form = new StrictForm().Of(result);
            if (form == new StrictForm().Of(current) && pass > 1)
            {
                calls = pass - 1;
                break;
            }

            if (pass > 1 && seen.Skip(1).Contains(form))
            {
                status = "cycle";
                current = result!;
                break;
            }

            seen.Add(form);
            current = result!;
            if (pass == 6) status = "unstable";
        }

        string rules = string.Join(",", collector.GetEvents().Where(e => e.Kind == ExpressionTransformEventKind.RuleApplied && e.Rule is not null).Select(e => e.Rule!.DisplayName).Distinct());
        return Text(first!, bound) + "\t" + Text(current, bound) + "\t" + calls + "\t" + status + "\t" + Values(source, current, parameters, bound) + "\t" + rules;
    }

    /// <summary>The text of a result (the body of a lambda).</summary>
    /// <param name="e">The result.</param>
    /// <param name="bound">Whether it is a lambda.</param>
    /// <returns>The text.</returns>
    private static string Text(Expression e, bool bound) => AuditText.Format(bound && e is LambdaExpression lambda ? lambda.Body : e);

    /// <summary>Compares the values of the source and the fixed point bit for bit on every sample.</summary>
    /// <param name="source">The source.</param>
    /// <param name="result">The fixed point.</param>
    /// <param name="parameters">The parameters.</param>
    /// <param name="bound">Whether both are lambdas.</param>
    /// <returns><c>ok</c>, or the first difference.</returns>
    private static string Values(Expression source, Expression result, ParameterExpression[] parameters, bool bound)
    {
        Delegate a = (bound ? (LambdaExpression)source : Expression.Lambda(source, parameters)).Compile();
        Delegate b = (bound ? (LambdaExpression)result : Expression.Lambda(result, parameters)).Compile();
        foreach (double[] sample in Samples)
        {
            object[] arguments = parameters.Select((_, i) => (object)sample[i % sample.Length]).ToArray();
            double x = (double)a.DynamicInvoke(arguments)!, y = (double)b.DynamicInvoke(arguments)!;
            if (double.IsNaN(x) && double.IsNaN(y)) continue;
            if (BitConverter.DoubleToInt64Bits(x) != BitConverter.DoubleToInt64Bits(y))
            {
                return "DIFF " + x.ToString("R", CultureInfo.InvariantCulture) + " vs " + y.ToString("R", CultureInfo.InvariantCulture);
            }
        }

        return "ok";
    }
}
