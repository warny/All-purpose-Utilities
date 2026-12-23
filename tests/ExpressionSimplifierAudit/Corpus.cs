using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace ExpressionSimplifierAudit;

/// <summary>
/// Parses the small arithmetic template language of the audit (<c>a*x + (1-a)*x</c>, <c>(x^a)^b</c>, <c>sin(x)^2 + cos(x)^2</c>):
/// <c>+ - * / ^</c>, unary minus, parentheses, numbers, the functions <c>sin</c>, <c>cos</c>, <c>tan</c>, <c>log</c>, <c>log10</c>,
/// <c>sqrt</c> (the <see cref="double"/> methods the simplifier recognizes) and one-letter placeholders. Every occurrence of
/// a placeholder is bound to the same <see cref="Expression"/> instance, so a template repeating a letter builds a shared node.
/// </summary>
internal sealed class Template
{
    /// <summary>The template text.</summary>
    private readonly string _text;

    /// <summary>The current position of the parser.</summary>
    private int _position;

    /// <summary>The placeholder bindings of the current instantiation.</summary>
    private IReadOnlyDictionary<char, Expression> _bindings = new Dictionary<char, Expression>();

    /// <summary>Creates a template.</summary>
    /// <param name="text">The template text.</param>
    public Template(string text)
    {
        _text = text;
        Placeholders = ScanPlaceholders(text);
    }

    /// <summary>Gets the template text.</summary>
    public string Text => _text;

    /// <summary>Gets the distinct placeholders, in alphabetical order.</summary>
    public char[] Placeholders { get; }

    /// <summary>Builds the tree of the template with the given bindings.</summary>
    /// <param name="bindings">The expression bound to each placeholder.</param>
    /// <returns>The tree.</returns>
    public Expression Build(IReadOnlyDictionary<char, Expression> bindings)
    {
        _bindings = bindings;
        _position = 0;
        Expression result = ParseSum();
        SkipSpaces();
        if (_position != _text.Length) throw new FormatException("Unexpected character at " + _position + " in " + _text);
        return result;
    }

    /// <summary>The <see cref="double"/> functions of the template language.</summary>
    private static readonly Dictionary<string, MethodInfo> Functions = new()
    {
        ["sin"] = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!,
        ["cos"] = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!,
        ["tan"] = typeof(double).GetMethod(nameof(double.Tan), [typeof(double)])!,
        ["log"] = typeof(double).GetMethod(nameof(double.Log), [typeof(double)])!,
        ["log10"] = typeof(double).GetMethod(nameof(double.Log10), [typeof(double)])!,
        ["sqrt"] = typeof(double).GetMethod(nameof(double.Sqrt), [typeof(double)])!,
        // Mission FLATTEN-POWER (L-21): the two call forms of the ordinary power, pow(a, b) and dpow(a, b).
        ["pow"] = typeof(Math).GetMethod(nameof(Math.Pow), [typeof(double), typeof(double)])!,
        ["dpow"] = typeof(double).GetMethod(nameof(double.Pow), [typeof(double), typeof(double)])!,
    };

    /// <summary>Finds the placeholders of a template (letters that are not part of a function name).</summary>
    /// <param name="text">The template text.</param>
    /// <returns>The distinct placeholders.</returns>
    private static char[] ScanPlaceholders(string text)
    {
        var result = new SortedSet<char>();
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsLetter(text[i])) continue;
            int start = i;
            while (i < text.Length && char.IsLetterOrDigit(text[i])) i++;
            string word = text[start..i];
            if (!Functions.ContainsKey(word))
            {
                foreach (char c in word) if (char.IsLetter(c)) result.Add(c);
            }

            i--;
        }

        return result.ToArray();
    }

    /// <summary>Parses a sum or difference (left associative).</summary>
    /// <returns>The tree.</returns>
    private Expression ParseSum()
    {
        Expression left = ParseProduct();
        while (true)
        {
            SkipSpaces();
            if (Accept('+')) left = Expression.Add(left, ParseProduct());
            else if (Accept('-')) left = Expression.Subtract(left, ParseProduct());
            else return left;
        }
    }

    /// <summary>Parses a product or quotient (left associative).</summary>
    /// <returns>The tree.</returns>
    private Expression ParseProduct()
    {
        Expression left = ParseUnary();
        while (true)
        {
            SkipSpaces();
            if (Accept('*')) left = Expression.Multiply(left, ParseUnary());
            else if (Accept('/')) left = Expression.Divide(left, ParseUnary());
            else return left;
        }
    }

    /// <summary>Parses a unary minus (applied to a power, as in mathematics: <c>-x^2</c> is <c>-(x^2)</c>).</summary>
    /// <returns>The tree.</returns>
    private Expression ParseUnary()
    {
        SkipSpaces();
        if (Accept('-'))
        {
            SkipSpaces();
            if (_position < _text.Length && char.IsDigit(_text[_position])) return ParsePower(negativeNumber: true);
            return Expression.Negate(ParseUnary());
        }

        return ParsePower(negativeNumber: false);
    }

    /// <summary>Parses a power (right associative).</summary>
    /// <param name="negativeNumber">Whether a minus sign directly precedes a number literal (folded into it).</param>
    /// <returns>The tree.</returns>
    private Expression ParsePower(bool negativeNumber)
    {
        Expression basis = ParseAtom(negativeNumber);
        SkipSpaces();
        if (Accept('^')) return Expression.Power(basis, ParseUnary());
        return basis;
    }

    /// <summary>Parses a number, a placeholder, a function call or a parenthesized sum.</summary>
    /// <param name="negativeNumber">Whether the number literal is negative.</param>
    /// <returns>The tree.</returns>
    private Expression ParseAtom(bool negativeNumber)
    {
        SkipSpaces();
        if (Accept('('))
        {
            Expression inner = ParseSum();
            SkipSpaces();
            if (!Accept(')')) throw new FormatException("Missing ) in " + _text);
            return inner;
        }

        char c = _text[_position];
        if (char.IsDigit(c))
        {
            int start = _position;
            while (_position < _text.Length && (char.IsDigit(_text[_position]) || _text[_position] is '.' or 'e' or 'E')) _position++;
            double value = double.Parse(_text[start.._position], CultureInfo.InvariantCulture);
            return Expression.Constant(negativeNumber ? -value : value);
        }

        int wordStart = _position;
        while (_position < _text.Length && char.IsLetterOrDigit(_text[_position])) _position++;
        string word = _text[wordStart.._position];
        if (Functions.TryGetValue(word, out MethodInfo? function))
        {
            SkipSpaces();
            if (!Accept('(')) throw new FormatException("Missing ( after " + word);
            var arguments = new List<Expression> { ParseSum() };
            SkipSpaces();
            while (Accept(','))
            {
                arguments.Add(ParseSum());
                SkipSpaces();
            }

            if (!Accept(')')) throw new FormatException("Missing ) in " + _text);
            if (arguments.Count != function.GetParameters().Length) throw new FormatException("Wrong number of arguments of " + word + " in " + _text);
            return Expression.Call(function, arguments);
        }

        if (word.Length != 1) throw new FormatException("Unknown word " + word + " in " + _text);
        return _bindings[word[0]];
    }

    /// <summary>Consumes <paramref name="c"/> when it is the next character.</summary>
    /// <param name="c">The expected character.</param>
    /// <returns><see langword="true"/> when consumed.</returns>
    private bool Accept(char c)
    {
        if (_position < _text.Length && _text[_position] == c)
        {
            _position++;
            return true;
        }

        return false;
    }

    /// <summary>Skips spaces.</summary>
    private void SkipSpaces()
    {
        while (_position < _text.Length && _text[_position] == ' ') _position++;
    }
}

/// <summary>The structural corpus of the termination and convergence campaigns (brief §4 and §5).</summary>
internal static class Corpus
{
    /// <summary>The <see cref="double"/> parameters of the corpus.</summary>
    public static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>The second parameter.</summary>
    public static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>The third parameter.</summary>
    public static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");

    /// <summary>The structures of the brief (§4 corpus, §5 priority families, §10 divisions and powers, §8 identities).</summary>
    public static readonly string[] Templates =
    [
        "a + b", "a - b", "a * b", "a / b",
        "a - (b - c)", "(a - b) - c", "a + (b - c)", "(a + b) - c",
        "a * (b + c)", "a * (b - c)", "(a * b) * c", "a * (b * c)",
        "a / (b / c)", "(a / b) / c", "a * (b / c)", "(a / b) * c",
        "a*x + b*x", "a*x - b*x", "a*x + (1-a)*x",
        "x - y - z", "x - (y + z)", "x - (y - z)",
        "x^2 * x^3", "(x^a)^b", "x / x", "x - x",
        "(a / b) / (c / d)", "a / (1 / b)", "(a / 1) / b", "a / (b / 1)", "(a * b) / c",
        "a ^ -1", "a ^ -2", "(a ^ b) ^ c",
        "y - 1", "y - 2", "10*y - 10", "x / (1/x)", "(1-y) / (1/y)",
        "c*(a - b)", "((a - b) - c) - d", "a - (b - (c - d))",
        "x * 0", "0 / x", "x / -1", "x ^ 0", "0 ^ x",
        "log(x) + log(y)", "log(x) - log(y)", "sin(x)^2 + cos(x)^2", "sin(x) / cos(x)",
        "a^b + c^d", "x^y + x^2",
    ];

    /// <summary>The leaf pool of the corpus: the three parameters and the constants of the brief.</summary>
    public static Expression[] Leaves() =>
    [
        X, Y, Z,
        Expression.Constant(0.0), Expression.Constant(1.0), Expression.Constant(-1.0), Expression.Constant(2.0),
        Expression.Constant(-2.0), Expression.Constant(0.5), Expression.Constant(1e300),
    ];

    /// <summary>
    /// Enumerates every instantiation of every template over the leaf pool (each placeholder bound to every leaf), then a
    /// seeded sample of second-level compositions (a placeholder bound to an instantiated template).
    /// </summary>
    /// <param name="nestedSamples">The number of second-level compositions.</param>
    /// <param name="seed">The seed of the sample.</param>
    /// <returns>The labelled cases.</returns>
    public static IEnumerable<(string Label, Expression Tree)> Instantiate(int nestedSamples, int seed)
    {
        Expression[] leaves = Leaves();
        var level1 = new List<(string, Expression)>();
        foreach (string text in Templates)
        {
            var template = new Template(text);
            foreach (int[] assignment in Assignments(template.Placeholders.Length, leaves.Length))
            {
                var bindings = new Dictionary<char, Expression>();
                for (int i = 0; i < assignment.Length; i++) bindings[template.Placeholders[i]] = leaves[assignment[i]];
                Expression tree = template.Build(bindings);
                string label = text + " | " + string.Join(",", template.Placeholders.Select((p, i) => p + "=" + LeafName(leaves[assignment[i]])));
                level1.Add((label, tree));
                yield return (label, tree);
            }
        }

        var random = new Random(seed);
        for (int s = 0; s < nestedSamples; s++)
        {
            var template = new Template(Templates[random.Next(Templates.Length)]);
            var bindings = new Dictionary<char, Expression>();
            var names = new List<string>();
            foreach (char p in template.Placeholders)
            {
                if (random.Next(3) == 0)
                {
                    Expression leaf = leaves[random.Next(leaves.Length)];
                    bindings[p] = leaf;
                    names.Add(p + "=" + LeafName(leaf));
                }
                else
                {
                    (string label, Expression tree) = level1[random.Next(level1.Count)];
                    bindings[p] = tree;
                    names.Add(p + "=[" + label + "]");
                }
            }

            yield return ("nested#" + s + " " + template.Text + " | " + string.Join(",", names), template.Build(bindings));
        }
    }

    /// <summary>Returns the short name of a leaf.</summary>
    /// <param name="leaf">The leaf.</param>
    /// <returns>The name.</returns>
    public static string LeafName(Expression leaf) => leaf switch
    {
        ParameterExpression p => p.Name!,
        ConstantExpression c => Convert.ToString(c.Value, CultureInfo.InvariantCulture)!,
        _ => AuditText.Format(leaf),
    };

    /// <summary>Enumerates every assignment of <paramref name="slots"/> slots to <paramref name="choices"/> values.</summary>
    /// <param name="slots">The number of slots.</param>
    /// <param name="choices">The number of values.</param>
    /// <returns>The assignments.</returns>
    private static IEnumerable<int[]> Assignments(int slots, int choices)
    {
        var current = new int[slots];
        while (true)
        {
            yield return (int[])current.Clone();
            int i = slots - 1;
            while (i >= 0 && ++current[i] == choices)
            {
                current[i] = 0;
                i--;
            }

            if (i < 0) yield break;
        }
    }
}

/// <summary>An opaque constant value whose equality is reference equality and whose calls are counted.</summary>
public sealed class CountingOpaque
{
    /// <summary>The number of <see cref="Equals(object?)"/> and <see cref="GetHashCode"/> calls on every instance.</summary>
    public static long Calls;

    /// <summary>The identifier of the instance.</summary>
    public int Id { get; }

    /// <summary>Creates an instance.</summary>
    /// <param name="id">The identifier.</param>
    public CountingOpaque(int id) => Id = id;

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        Calls++;
        return ReferenceEquals(this, obj);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        Calls++;
        return 17;
    }
}

/// <summary>The complexity families of the S5 history (P10, P14, P15, P16), rebuilt from the characterization tests.</summary>
internal static class Families
{
    /// <summary>The inert carrier of an opaque value: <c>Math.Truncate((value as double?) ?? 1.0)</c> (same as <c>SafeOpaqueTerm</c>).</summary>
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary>The custom multiplication operator of family <c>F</c>.</summary>
    private static readonly MethodInfo CustomMultiplyMethod = typeof(Families).GetMethod(nameof(CustomMultiply))!;

    /// <summary>The <see cref="double.Sin(double)"/> method of family <c>n</c>.</summary>
    private static readonly MethodInfo Sin = typeof(double).GetMethod(nameof(double.Sin), [typeof(double)])!;

    /// <summary><see cref="double.Cos(double)"/>.</summary>
    private static readonly MethodInfo Cos = typeof(double).GetMethod(nameof(double.Cos), [typeof(double)])!;

    /// <summary><see cref="double.Tan(double)"/>.</summary>
    private static readonly MethodInfo Tan = typeof(double).GetMethod(nameof(double.Tan), [typeof(double)])!;

    /// <summary><see cref="Math.Pow(double, double)"/> (mission FLATTEN-POWER).</summary>
    private static readonly MethodInfo MathPow = typeof(Math).GetMethod(nameof(Math.Pow), [typeof(double), typeof(double)])!;

    /// <summary><see cref="double.Pow(double, double)"/> (mission FLATTEN-POWER).</summary>
    private static readonly MethodInfo DoublePow = typeof(double).GetMethod(nameof(double.Pow), [typeof(double), typeof(double)])!;
    /// <summary>A custom multiplication (ordinary product, but a user-defined operator method).</summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The product.</returns>
    public static double CustomMultiply(double left, double right) => left * right;

    /// <summary>The names, provenance and shapes of the families.</summary>
    public static readonly (string Name, string Shape)[] Catalog =
    [
        ("p", "100*x0 - x1*3 - 4*x2 - x3*5 - ... (P16 TailSortedChain: first term sorts last)"),
        ("B", "2*x0 - x1*3 - 4*x2 - ... (P10 family B: first term sorts first)"),
        ("g", "3*x0 - 3*x1 - 3*x2 - ... (P16 'equalCoefficients')"),
        ("F", "100*x0 - 3*x1 - ... with a custom multiplication operator on every term (P16 CustomOperatorChain)"),
        ("z", "100*carrier(opaque) - x1*3 - 4*x2 - ... (P15 MixedChain, one opaque value never compared)"),
        ("e", "100*carrier(o1) - 3*carrier(o2) - 4*x2 - ... (P15 MixedChain, two opaque values)"),
        ("k", "100*carrier(\"s\") - x1*3 - ... (P15 MixedChain, known-safe string constant)"),
        ("n", "100*Sin(x0) - x1*3 - ... (P15 call term)"),
        ("o", "100*carrier(o0) - 3*carrier(o1) - 4*carrier(o2) - ... (P15 OpaqueChain, firstSortsLast, subtraction)"),
        ("r", "100*carrier(o0) + 3*carrier(o1) + ... (P15 OpaqueChain, firstSortsLast, addition)"),
        ("H", "2*x + 3*x + 4*x + ... (P10/P14 family H, one shared x)"),
        ("Lsub", "x0 - x1 - x2 - ... (left-associated, distinct parameters)"),
        ("Rsub", "x0 - (x1 - (x2 - ...)) (right-associated)"),
        ("Lmul", "x0 * x1 * x2 * ... (left-associated product)"),
        ("Gm", "(2*x0) * (3*x1) * (4*x2) * ... (products with constant factors)"),
        ("div", "x0 / (x1 / (x2 / ...)) (nested field division)"),
        ("pow", "x^2 * x^3 * x^4 * ... (power combination, one shared x)"),
        ("bal", "balanced sum of differences ((x0 - x1) + (x2 - x3)) + ..."),
        ("negmul", "(-x(n-1)) * (... * ((-x2) * ((-x1) * x0))) (MultiplicationWithNegate re-entries)"),
        ("negdiv", "(-(... (-((-x0) / x1)) ...)) / x(n-1) (DivisionWithNegate re-entries)"),
        ("subneg", "(-(... (-((-x0) - x1)) ...)) - x(n-1) (SubstractionWithNegate re-entries)"),
        ("negsum", "-(-(-(x0 - x1) - x2) ... - x(n-1)) (NegateWithSubstraction / canonical re-entries)"),
        ("neg", "-(-(...(-x0))) (n ordinary negations, S5A-10)"),
        ("negcall", "Sin(-(-Sin(-(-(... x0))))) (n double negations between calls, S5A-10)"),
        ("negdag", "s = -(-t); t' = s + s (shared double negations, 2^n logical nodes, S5A-10)"),
        ("negadd", "((x0 + -(-x1)) + -(-x2)) + ... (double negations inside a left-associated sum, S5A-10)"),
        ("negprod", "(-x(n-1)) * (... * ((-x1) * (-x0))) (each product of two negations is a double negation, S5A-10)"),
        ("altsign", "x0 - (-2*x1) + (-3*x2) - (-4*x3) + ... (alternating signs over negative coefficients, sign normalization)"),         ("negcoef", "(-2*x0) + (-3*x1) + (-4*x2) + ... (added terms with negative coefficients)"),         ("negprodsum", "-(2*x0) - (3*x1) + -(4*x2) - ... (negated products with positive coefficients)"),         ("sharedneg", "t - t + t - ... with t = -2 * x0 shared (one negative-coefficient product, n occurrences)"),
        ("zerominus", "0 - ((0 - (x0 * x1)) * x2) ... (SubstractionWithZero(0, t) re-entries)"),
        ("plus0", "((x0 * x1) + 0) * x2 + 0 ... (AdditionWithZero(t, 0) re-transforms its prepared operand)"),
        ("zeroplus", "0 + ((0 + (x0 * x1)) * x2) ... (AdditionWithZero(0, t) returns its operand: control of plus0)"),
        ("pow1", "((x0 * x1) ^ 1 * x2) ^ 1 ... (PowerByZeroOrOne exponent 1 re-transforms its prepared operand)"),
        ("horner", "((x0 * x1 + 1) * x1 + 1) * x1 + 1 ... (Horner chain: the power rule compares (1 + ...) with x1 at every level, comparer depth capped at 7)"),
        ("constabs", "2 + Abs(2 + Abs(... Sin(x0))) (AdditionOfEqualsElements probes a constant other than 1 against a call: 2^n comparer simplifications)"),
        ("nanabs", "NaN + Abs(NaN + Abs(... Sin(x0))) (constabs with NaN; a non-default policy folds every level, S5 P18 C2b)"),
        ("nanpow", "NaN + (NaN + (... x0) ^ 2) ^ 2 (inert operand at every level: a non-default policy classifies the whole operand at every level, S5 P18 C2b)"),
        ("subdiv", "1 - x1/x0 - x2/x0 - ... - xn/x0 (left-associated subtraction of quotients over one denominator, n quotients)"),
        ("subdivR", "1 - (x1/x0 - (x2/x0 - (... - xn/x0))) (right-associated)"),
        ("subdivB", "1 - ((x1/x0 + x2/x0) + (x3/x0 + x4/x0)) ... (balanced sum of the quotients, subtracted once)"),
        ("subdivM", "1 - x1/x0 + x2/x0 - x3/x0 + ... (left-associated, alternating signs)"),
        ("subdivD", "1 - x1/y1 - x2/y2 - ... - xn/yn (left-associated, distinct denominators)"),
        ("subdivL", "1 - x1/x0 - x2/x0 - ... - xn/x0 over long (integral division: not a field)"),
        ("subdivRD", "1 - (x1/y1 - (x2/y2 - (... - xn/yn))) (right-associated, distinct denominators)"),
        ("subdivRF", "1 - (x1/x0 - (x2/x0 - (... - xn/x0))) over float"),
        ("subdivBM", "1 - ((x1/x0 - x2/x0) + (x3/x0 - x4/x0)) ... (balanced, every right operand of an odd level subtracted)"),
        ("subdivBF", "1 - ((x1/x0 + x2/x0) + (x3/x0 + x4/x0)) ... over float"),
        ("refusedfac", "(2 - 1) + x0*x1 + x0*x2 + ... (refused by its constant pair, factorable once the levels fold it: C3c consistency)"),
        ("refusednone", "(2 - 1) + x1*y1 + x2*y2 + ... (refused by its constant pair, no common factor once folded)"),
        ("tailquot", "x0*x1 + x0*x2 + ... + x1/x0 (refused by its last quotient; its factorable sub-chain is factored on its own)"),
        ("dagfactor", "s*x1 + s*x2 + ... with s = (u + v) shared (a sum factor: binary factorings level by level, C3d dag)"),
        ("knfpos", "(x0/q + 2*x1) + 2*x2 + ... (mission K/N/F: coefficients all positive, refused chain)"),
        ("knfneg", "(x0/q + -2*x1) + -2*x2 + ... (mission K/N/F: coefficients all negative, refused chain)"),
        ("knfopp", "x0/q + ((-2*x1) - (-2*x2)) + ((-2*x3) - (-2*x4)) + ... (mission K/N/F: opposite numeric factors, pairs)"),
        ("knfsharedsum", "x0/q - t + t - ... with t = 2*(x1 - x2) shared (mission K/N/F: a shared factored product of a mixed sum)"),
        ("f3pair", "x0/q + 2*(x1 - x2) + 4*(x2 - x1) + 2*(x3 - x4) + 4*(x4 - x3) + ... (mission F3: distinct pairs of opposite factors)"),
        ("f3shared", "x0/q + 2*(x1 - x2) + 3*(x2 - x1) + 4*(x1 - x2) + ... (mission F3: one logical factor, both orientations, distinct coefficients)"),
        ("f3cancel", "x0/q + t + u + t + u + ... with t = 2*(x1 - x2), u = 2*(x2 - x1) shared (mission F3: full cancellations)"),
        ("f3partial", "x0/q - t - t + t - t - t + t ... with t = 2*(x1 - x2) shared (mission F3: partial cancellations, oriented groups met again)"),
        ("f3nomatch", "x0/q + 2*(x1 - y1) + 2*(x2 - y2) + ... (mission F3: distinct sum factors without partner)"),
        ("f3big", "x0/q + 2*(x1 - x2 - ... - xn) + 4*(-x1 + x2 + ... + xn) (mission F3: one opposite pair of n-term sums, refused above 16 terms)"),
        ("f3dag", "x0/q + 2*D + 4*D' with D = (x1 - x2) doubled n times, shared (mission F3: additive DAG sum factors)"),
        ("f3ctrl", "x0/q + 2*(x1*y1) + 2*(x2*y2) + ... (mission F3: products without a sum factor, the fast path)"),
        ("mixsign", "2*x1 - 2*x2 + (-2)*x3 - (-2)*x4 + ... (one coefficient magnitude with both signs)"),
        ("dualsubpos", "x0/q - 2*x1 - 3*x2 - ... (mission DUAL: subtracted products with positive coefficients, refused chain)"),
        ("dualsubneg", "x0/q - (-2*x1) - (-3*x2) - ... (mission DUAL: subtracted products with negative coefficients)"),
        ("dualmix", "x0/q - 2*x1 + (-3*x2) - (-4*x3) + 5*x4 - ... (mission DUAL: the four placements in turn)"),
        ("dualnocoef", "x0/q - x1*y1 - x2*y2 - ... (mission DUAL: subtracted products without an admitted coefficient, control)"),
        ("dualshared", "x0/q - t + t - t ... with t = 2*(x1*x2) shared (mission DUAL: one shared product with a coefficient)"),
        ("dualfactored", "x0/q - 2*(x1 + z) - 2*(x2 + z) - ... (mission DUAL: subtracted factored products)"),
        ("dualquot", "x0/q - 2*(x1/w) - 3*(x2/w) - ... (mission DUAL: subtracted products of quotients, refused at every level)"),
        ("dualinv", "-(... -(-(x0/q - 2*x1) - 3*x2) ... - n*x(n-1)) (mission DUAL: groups simplified, then inverted)"),
        ("scneg", "x0/q + -(2*x1) + -(3*x2) + -(4*x3) + ... (mission SIGN-C: a chain of negated products)"),
        ("scalt", "x0/q + -(2*x1) + -(-3*x2) + -(4*x3) + -(-5*x4) + ... (mission SIGN-C: negated products, alternating coefficient signs)"),
        ("scmixsum", "x0/q + -(2*(x1 - x2)) + -(3*(x2 - x3)) + ... (mission SIGN-C: negated products of mixed sums)"),
        ("scfactneg", "x0/q + -(2*x1 + 2*y1) + -(2*x2 + 2*y2) + ... (mission SIGN-C: products factored, then negated)"),
        ("scnocoef", "x0/q + -(x1*y1) + -(x2*y2) + ... (mission SIGN-C: negated products without an admitted coefficient, control)"),
        ("scshared", "x0/q + -t + t + -t + ... with t = 2*(x1*x2) shared (mission SIGN-C: one shared negated product)"),
        ("scnest", "-(2 * -(3 * -(4 * ... x0))) (mission SIGN-C: nested lone negated products)"),
        ("p1pair", "x0/q + ((-2*x1) + 2*(1 + y1)) + ((-2*x2) + 2*(1 + y2)) + ... (mission SIGN-P1: pairs of opposite coefficients)"),
        ("p1flat", "(-2*x1) + 2*(1 + y1) + (-2*x2) + 2*(1 + y2) + ... (mission SIGN-P1: the same pairs in an admitted flat chain)"),
        ("p1alt", "x0/q + (-2*(1 + x1)) + 2*(1 + x2) + (-2*(1 + x3)) + ... (mission SIGN-P1: alternating coefficient signs)"),
        ("p1extra", "x0/q + ((-2*(z*x1)) + 2*(z*(1 + x1))) + ... (mission SIGN-P1: products with a further common factor)"),
        ("p1mixsum", "x0/q + ((-2*(x1 - y1)) + 2*(z - y1)) + ... (mission SIGN-P1: products of mixed sums)"),
        ("p1shared", "x0/q + ((-2*t) + 2*(t + y1)) + ((-2*t) + 2*(t + y2)) + ... with t = 1 + z shared (mission SIGN-P1: shared factors)"),
        ("p1diffmag", "x0/q + ((-2*x1) + 3*(1 + y1)) + ... (mission SIGN-P1: magnitudes that differ, control)"),
        ("p3call", "x0/q + (2*(y*Sin(x1 + ... + xk)) + 2*(y*Sin(y1 + ... + yk))) + ... (SIGN-P3 review R2: growing call arguments behind a common factor)"),
        ("p3calldag", "x0/q + (2*(y*Sin(D_k + x_k)) + 2*(y*Sin(D_k + y_k))) + ... with D_k = D_(k-1) + D_(k-1) shared (SIGN-P3 review R2: DAG arguments)"),
        ("p3callnest", "2*(y*Sin(Sin(...Sin(x)))) + 2*(y*Sin(Sin(...Sin(z)))) (SIGN-P3 review R2: n nested calls, one pair)"),
        ("p3callsame", "x0/q + (2*(y*Sin(S_k))) + (2*(y*Sin(S_k)))... with S_k shared by reference (SIGN-P3 review R2: identical candidates)"),        ("p3sum", "x0/q + (2*(y*(1 + x1)) + 2*(y*(1 + y1))) + ... (mission SIGN-P3: sums of products with a further common factor, P3-B)"),
        ("p3diff", "x0/q + (2*(z*(1 + x1)) - 2*(z*x1)) + ... (mission SIGN-P3: differences of products with a further common factor, P3-A)"),
        ("p3multi", "x0/q + (2*(y*(z*(1 + x1))) + 2*(y*(z*(1 + y1)))) + ... (mission SIGN-P3: two further common factors)"),
        ("p3grow", "x0/q + (2*(y*(x1 + ... + xk)) + 2*(y*(1 + yk))) + ... (mission SIGN-P3: coefficients growing level by level)"),
        ("p3quot", "x0/q + (2*(y*(x1/w)) + 2*(y*(y1/w))) + ... (mission SIGN-P3: quotient factors)"),
        ("p3nested", "2*(f1*(f2*(...*(fn*(1 + x))))) + 2*(f1*(f2*(...*(fn*(1 + y))))) (mission SIGN-P3: n nested common factors, one pair)"),
        ("p3wide", "2*(y*(x1 + ... + xn)) + 2*(y*(y1 + ... + yn)) (mission SIGN-P3: one pair of n-term sum factors)"),
        ("p3shared", "x0/q + (2*(t*(1 + x1)) + 2*(t*(1 + y1))) + ... with t = 1 + z shared (mission SIGN-P3: shared factors)"),
        ("p3nomatch", "x0/q + (2*(y1*(1 + x1)) + 2*(z1*(1 + w1))) + ... (mission SIGN-P3: no further common factor, control)"),        ("p1nocoef", "x0/q + ((-z*x1) + z*(1 + y1)) + ... (mission SIGN-P1: no admitted direct coefficient, control)"),
        ("m4suffix", "((2*x1 + x0/q) + 2*x2) + 2*x3 + ... (M4-1: refused by the quotient at every level, the products form the canonical suffix)"),
        ("m4middle", "2*x1 + ... + 2*xk + x0/q + 2*x(k+1) + ... (M4-2: factorable terms before and after the quotient)"),
        ("m4segments", "2*x1 + x0/q1 + 2*x2 + x0/q2 + ... (M4-3: one quotient every second term)"),
        ("m4none", "((Sin(x1)*y1 + x0/q) + Sin(x2)*y2) + ... (M4-4: a factorable suffix without any common factor)"),
        ("m4calls", "((2*x1 + x0/q) + Next()) + 2*x2 + Next() + ... (M4-5: observable calls, pinned last)"),
        ("m4dag", "((2*x1 + s) + 2*x2) + s + ... with s = x0/q shared (M4-6: a shared quotient)"),
        ("bfquot", "((x0/q + y1*(z/w)) + y2*(z/w)) + ... (mission B: identical quotients as the factor of refused products)"),
        ("bfquotcoef", "((x0/q + 2*(x1/w)) + 2*(x2/w)) + ... (mission B: different quotients, one common coefficient)"),
        ("bfsum", "((x0/q + y1*(1 + z)) + y2*(1 + z)) + ... (mission B: identical sums as the factor)"),
        ("bfsumcoef", "((x0/q + 2*(x1 + z)) + 2*(x2 + z)) + ... (mission B: different sums, one common coefficient)"),
        ("bfalt", "x1/q + 2*x1 + x2/q + 2*x2 + ... (mission B: quotients and products alternating)"),
        ("bfnone", "((x0/q + y1*(x1/w1)) + y2*(x2/w2)) + ... (mission B: no common factor)"),
        ("bfdag", "((x0/q + y1*s) + y2*s) + ... with s = (1 + z) shared (mission B: a shared sum factor)"),
        ("bfcalls", "x0/q + y1*(z/w) + Next() + y2*(z/w) + Next() + ... (mission B: observable calls, pinned last)"),
        ("bfgroup", "((y + x/z) + x/z) + ... + x/z (mission B: a group of identical quotients)"),
        ("gfcommon", "(a*b*x1) + (a*b*x2) + ... (mission FLATTEN-SUBCACHE: n product terms sharing a*b)"),
        ("gfdistinct", "x1*y1 + x2*y2 + ... (mission FLATTEN-SUBCACHE: product terms without a common factor)"),
        ("gffactors", "a*x1*...*xn + a*y1*...*yn (mission FLATTEN-SUBCACHE: two terms of n factors sharing a)"),
        ("gfpow", "(a*x1)**3 + (a*x2)**2 + (a*x3)**3 + ... (mission FLATTEN-SUBCACHE: powers of products sharing a)"),
        ("gfquot", "(a*x1)/c + (a*x2)/c + ... (mission FLATTEN-SUBCACHE: quotients over one denominator sharing a)"),
        ("gfatomic", "Sin(z)*x1 + Sin(z)*x2 + ... (mission FLATTEN-SUBCACHE: an atomic common factor)"),
        ("gfdag", "s*x1 + s*x2 + ... with s = a*b shared (mission FLATTEN-SUBCACHE: a shared product factor)"),
        ("atomdistinct", "Sin(x1) * Sin(x2) * ... (mission FLATTEN-SUBCACHE R8: distinct atomic factors)"),
        ("atomequal", "Sin(z) * x1 * Sin(z) * x2 * ... (mission FLATTEN-SUBCACHE R8: equal atomic factors)"),
        ("atomfar", "Sin(z) * x1 * ... * xn * Sin(z) (mission FLATTEN-SUBCACHE R8: two distant equal atomic factors)"),
        ("topcall", "(x * x1 * ... * xn * x) * Sin(y) (mission FLATTEN-SUBCACHE L-15: a raw call at the top of a long product)"),
        ("l16a", "x1 * (x2 * (... * (x0 * Sin(z)))) (mission FLATTEN-MULT-GROUPS L-16 family A: a raw call at the bottom of a right comb)"),
        ("l16b", "x1 * (x2 * (... * (x0 ** 2))) (mission FLATTEN-MULT-GROUPS L-16 family B: a power at the bottom, no call)"),
        ("l16c", "x1 * (x2 * (... * ((x0 ** 2) * Sin(z)))) (mission FLATTEN-MULT-GROUPS L-16 family C: a power and a raw call at the bottom)"),
        ("l16d", "x1 * (x2 * (... * ((x0 ** 2) * z))) (mission FLATTEN-MULT-GROUPS L-16 family D: a power and a parameter at the bottom)"),
        ("l16aL", "((x0 * Sin(z)) * x1) * ... (L-16 family A, left-associated)"),
        ("l16cL", "(((x0 ** 2) * Sin(z)) * x1) * ... (L-16 family C, left-associated)"),
        ("l16aB", "balanced product of x1 ... x(n-1) and x0 * Sin(z) (L-16 family A, balanced)"),
        ("l16cB", "balanced product of x1 ... x(n-1) and (x0 ** 2) * Sin(z) (L-16 family C, balanced)"),
        ("l16trig", "x1 * (... * (Sin(z) / Cos(z))) (mission FLATTEN-MULT-GROUPS: a trigonometric pair at the bottom of a right comb)"),
        ("l16far", "Sin(z) * x1 * ... * x(n-1) / Cos(z) (mission FLATTEN-MULT-GROUPS: a distant trigonometric pair, left comb)"),
        ("l16mixed", "Sin(y1) * x1 * Cos(y2) * x2 * ... (mission FLATTEN-MULT-GROUPS: calls of one signature with distinct arguments)"),
        ("l16tan", "x1 * (... * (Cos(z) * Tan(z))) (mission FLATTEN-MULT-GROUPS: Cos * Tan at the bottom of a right comb)"),
        ("l16e", "x1 * (... * ((x0 ** 0.5) * Sin(z))) (mission FLATTEN-POWER L-16b family E: a fractional power and a raw call at the bottom)"),
        ("l16f", "x1 * (... * ((x0 ** y) * Sin(z))) (mission FLATTEN-POWER L-16b family F: a symbolic power and a raw call at the bottom)"),
        ("l16g", "x1 * (... * (Math.Pow(x0, 0.5) * Sin(z))) (mission FLATTEN-POWER family G: Math.Pow, fractional)"),
        ("l16h", "x1 * (... * (Math.Pow(x0, y) * Sin(z))) (mission FLATTEN-POWER family H: Math.Pow, symbolic)"),
        ("l16i", "x1 * (... * (double.Pow(x0, y) * Sin(z))) (mission FLATTEN-POWER family I: double.Pow, symbolic)"),
        ("l16j", "x1 * (... * (Math.Pow(x0, 2) * Sin(z))) (mission FLATTEN-POWER L-21: Math.Pow, integer)"),
        ("l16eL", "(((x0 ** 0.5) * Sin(z)) * x1) * ... (family E, left-associated)"),
        ("l16fL", "(((x0 ** y) * Sin(z)) * x1) * ... (family F, left-associated)"),
        ("l16eB", "balanced product of x1 ... x(n-1) and (x0 ** 0.5) * Sin(z) (family E, balanced)"),
        ("l16fB", "balanced product of x1 ... x(n-1) and (x0 ** y) * Sin(z) (family F, balanced)"),
        ("powdistinct", "x1 ** y1 * x2 ** y2 * ... (mission FLATTEN-POWER: n distinct symbolic powers, left comb)"),
        ("powsame", "x ** y1 * x1 * x ** y2 * x2 * ... (mission FLATTEN-POWER: n symbolic powers of one base among parameters)"),
        ("powfrac", "x1 ** 0.5 * x2 ** 1.5 * ... * x1 (mission FLATTEN-POWER: fractional powers, a repeated base)"),
        ("powcomposite", "(x1 + x2) ** y1 * z * (x1 + x2) ** y2 * ... (mission FLATTEN-POWER: powers of one composite base)"),
        ("powmixed", "x ** 2 * y1 * x ** y1 * Sin(z) * x ** 3 * ... (mission FLATTEN-POWER: integer and symbolic powers of one base)"),
        ("powcalls", "Math.Pow(x, y1) * x1 * double.Pow(x, y2) * x2 * ... (mission FLATTEN-POWER: Pow calls of one base)"),
        ("powexp", "x ** (y1 + y2) * x1 * x ** (y2 + y3) * ... (mission FLATTEN-POWER: composite exponents of one base)"),
        ("powint", "x1 ** 2 * x2 ** 3 * ... (mission FLATTEN-POWER I5 control: integer powers only)"),
        ("powearly", "x ** (y0 * z) * x1 * x ** y1 * x2 * ... (review of #742, R1: a non-linear exponent first, the collection stops at once)"),
        ("powlate", "x ** y1 * x1 * ... * x ** yn * x ** (y0 * z) (review of #742, R1: a non-linear exponent last, every term collected first)"),
        ("powshared", "x ** (s + y1) * x1 * x ** (s + y2) * ... with one shared sum s (review of #742, R1: a shared sub-sum, never developed)"),
        ("powbig", "x ** 2^53 * x1 * x * x2 * x ** y1 * ... (review of #742, R4: an integer part beyond 2^53, the merge refused)"),        ("pairsin", "Sin(y1) * ... * Sin(yn) (review of #741, R4: one signature, no common rule: no pair examined)"),
        ("pairsincos", "Sin(y1) * ... * Sin(yn) * Cos(w1) * ... * Cos(wn), all direct (R4: n² compatible pairs examined, no dispatch)"),
        ("pairdiv", "(Sin(y1) * ... * Sin(yk)) / (Cos(w1) * ... * Cos(wk)), k = sqrt(n) rounded (R1, R3: k² dispatches, all declined)"),
        ("pairmatch", "(Sin(y1) * ... * Sin(yn)) / (Cos(y1) * ... * Cos(yn)) (R4: n matching pairs, n Tan)"),
        ("pairmulti", "Sin(yi) * Cos(yi) * Tan(yi) for i = 1..n, interleaved (R4: several signatures, transformations in sequence)"),
        ("r16coef", "x * (x1 + ... + xn + Sin(0.5)) + x * Sin(0.5) (mission FLATTEN-SUBCACHE-FINAL-R16: a coefficient of n + 2 terms holding a constant call, refused past 16 terms)"),
        ("mdag", "s = x*y; s = s*s, n times (multiplicative DAG: n + 3 distinct nodes, 2^(n+2) - 1 occurrences; variant A)"),
        ("mdagtree", "the tree copy of mdag (no shared node; control of mdag, small n only)"),
        ("mdagq", "x0/q + mdag (a refused sum holding the DAG; variant B)"),
        ("mdagm4", "x0/q + (mdag + 2*x1) (the DAG inside an M4 suffix; variant C)"),
        ("mdag2", "mdag*x1 + mdag*y1 (two products sharing the DAG; variant D)"),
        ("mdagmix", "s = x*y; s = (s + s) * s, n times (additive and multiplicative sharing; variant E)"),
        ("mdagnone", "x0/q + mdag + z*w (no common factor; variant F)"),
        ("mdagopaque", "s = carrier(o)*x; s = s*s, n times (an opaque factor; variant G)"),
        ("mdagieee", "s = (x*1e300)*(y*-0.0); s = s*s, n times (extreme and signed-zero constants; variant H)"),
        ("mdagnan", "x0/q + s, s = (x*NaN)*y; s = s*s, n times (NaN constant; variant H)"),
        ("mdaglong", "mdag over long (integral wrapping product)"),
        ("mdaglongtree", "the tree copy of mdaglong (control, small n only)"),
        ("Lmullong", "x * y * x * y * ... over long, n factors, left-associated (control of mdaglong without sharing)"),
        ("mdagcustom", "s = x*y; s = s*s with a custom operator method, n times (variant G: custom operator)"),
        ("m2disp", "x1 + ... + xn + a*(x1 + ... + xk), k = min(n, 8) (mission M2, E: a sum factor dispersed in the chain; refused past 16 terms)"),
        ("m2gcd", "6*(a*x1) + 12*(a*x2) + 18*(a*x3) + 24*(a*x4) + ... (mission M2, D: a common divisor of the coefficients of a whole chain)"),
        ("m2atom", "Sin(z)*x1 + Sin(z)**2*x2 + Sin(z)**3*x3 + ... (mission M2, B: multiplicities of an atomic base)"),
        ("m2coef", "2*(b + y1) + 2*(c + y1) + 2*(b + y2) + 2*(c + y2) + ... (mission M2, H: common factors of the factored coefficient)"),
    ];

    /// <summary>Builds family <paramref name="name"/> at size <paramref name="n"/>.</summary>
    /// <param name="name">The family name (see <see cref="Catalog"/>).</param>
    /// <param name="n">The number of terms.</param>
    /// <returns>The tree.</returns>
    public static Expression Build(string name, int n)
    {
        ParameterExpression[] xs = Enumerable.Range(0, Math.Max(n, 1)).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        ParameterExpression x = xs[0];
        return name switch
        {
            "p" => LeftChain(Terms(xs, 100), Expression.Subtract),
            "B" => LeftChain(Terms(xs, 2), Expression.Subtract),
            "g" => LeftChain(xs.Select(v => (Expression)Expression.Multiply(Expression.Constant(3.0), v)), Expression.Subtract),
            "F" => LeftChain(xs.Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(i == 0 ? 100.0 : i + 2.0), v, CustomMultiplyMethod)), Expression.Subtract),
            "z" => Mixed(xs, Expression.Multiply(Expression.Constant(100.0), Carrier(new CountingOpaque(0))), null),
            "e" => Mixed(xs, Expression.Multiply(Expression.Constant(100.0), Carrier(new CountingOpaque(0))), Expression.Multiply(Expression.Constant(3.0), Carrier(new CountingOpaque(1)))),
            "k" => Mixed(xs, Expression.Multiply(Expression.Constant(100.0), Carrier("s")), null),
            "n" => Mixed(xs, Expression.Multiply(Expression.Constant(100.0), Expression.Call(Sin, x)), null),
            "o" => LeftChain(Enumerable.Range(0, n).Select(i => (Expression)Expression.Multiply(Expression.Constant(i == 0 ? 100.0 : i + 2.0), Carrier(new CountingOpaque(i)))), Expression.Subtract),
            "r" => LeftChain(Enumerable.Range(0, n).Select(i => (Expression)Expression.Multiply(Expression.Constant(i == 0 ? 100.0 : i + 2.0), Carrier(new CountingOpaque(i)))), Expression.Add),
            "H" => LeftChain(Enumerable.Range(0, n).Select(i => (Expression)Expression.Multiply(Expression.Constant(i + 2.0), x)), Expression.Add),
            "Lsub" => LeftChain(xs, Expression.Subtract),
            "Rsub" => Enumerable.Reverse(xs).Aggregate((Expression?)null, (acc, v) => acc is null ? v : Expression.Subtract(v, acc))!,
            "Lmul" => LeftChain(xs, Expression.Multiply),
            "Gm" => LeftChain(xs.Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(i + 2.0), v)), Expression.Multiply),
            "div" => Enumerable.Reverse(xs).Aggregate((Expression?)null, (acc, v) => acc is null ? v : Expression.Divide(v, acc))!,
            "pow" => LeftChain(Enumerable.Range(0, n).Select(i => (Expression)Expression.Power(x, Expression.Constant(i + 2.0))), Expression.Multiply),
            "negmul" => Nest(xs, (acc, v) => Expression.Multiply(Expression.Negate(v), acc)),
            "negdiv" => Nest(xs, (acc, v) => Expression.Divide(Expression.Negate(acc), v)),
            "subneg" => Nest(xs, (acc, v) => Expression.Subtract(Expression.Negate(acc), v)),
            "negsum" => Nest(xs, (acc, v) => Expression.Negate(Expression.Subtract(acc, v))),
            "neg" => Enumerable.Range(0, n).Aggregate((Expression)x, (acc, _) => Expression.Negate(acc)),
            "negcall" => Enumerable.Range(0, n).Aggregate((Expression)x, (acc, _) => Expression.Call(Sin, Expression.Negate(Expression.Negate(acc)))),
            "negdag" => Enumerable.Range(0, n).Aggregate((Expression)x, (acc, _) => Expression.Negate(Expression.Negate(acc)) is var shared ? Expression.Add(shared, shared) : acc),
            "negadd" => LeftChain(xs.Select((v, i) => i == 0 ? (Expression)v : Expression.Negate(Expression.Negate(v))), Expression.Add),
            "negprod" => xs.Skip(1).Aggregate((Expression)Expression.Negate(x), (acc, v) => Expression.Multiply(Expression.Negate(v), acc)),
            "altsign" => xs.Skip(1).Select((v, i) => (v, i)).Aggregate((Expression)x, (acc, p) => p.i % 2 == 0 ? Expression.Subtract(acc, Expression.Multiply(Expression.Constant(-(p.i + 2.0)), p.v)) : Expression.Add(acc, Expression.Multiply(Expression.Constant(-(p.i + 2.0)), p.v))),             "negcoef" => LeftChain(xs.Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(-(i + 2.0)), v)), Expression.Add),             "negprodsum" => xs.Skip(1).Select((v, i) => (v, i)).Aggregate((Expression)Expression.Negate(Expression.Multiply(Expression.Constant(2.0), x)), (acc, p) => p.i % 2 == 0 ? Expression.Subtract(acc, Expression.Multiply(Expression.Constant(p.i + 3.0), p.v)) : Expression.Add(acc, Expression.Negate(Expression.Multiply(Expression.Constant(p.i + 3.0), p.v)))),             "sharedneg" => Expression.Multiply(Expression.Constant(-2.0), x) is var shared ? Enumerable.Range(1, Math.Max(1, n - 1)).Aggregate((Expression)shared, (acc, i) => i % 2 == 1 ? Expression.Subtract(acc, shared) : Expression.Add(acc, shared)) : x,
            "refusedfac" => LeftChain(xs.Skip(1).Select(v => (Expression)Expression.Multiply(x, v)).Prepend(Expression.Subtract(Expression.Constant(2.0), Expression.Constant(1.0))), Expression.Add),
            "refusednone" => LeftChain(xs.Skip(1).Select((v, i) => (Expression)Expression.Multiply(v, Expression.Parameter(typeof(double), "y" + (i + 1)))).Prepend(Expression.Subtract(Expression.Constant(2.0), Expression.Constant(1.0))), Expression.Add),
            "tailquot" => Expression.Add(LeftChain(xs.Skip(1).Select(v => (Expression)Expression.Multiply(x, v)).DefaultIfEmpty(x), Expression.Add), Expression.Divide(xs[Math.Min(1, n - 1)], x)),
            "knfpos" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Multiply(Expression.Constant(2.0), v)).Prepend(Quotient(x, "q")), Expression.Add),
            "knfneg" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Multiply(Expression.Constant(-2.0), v)).Prepend(Quotient(x, "q")), Expression.Add),
            "knfopp" => LeftChain(Enumerable.Range(0, Math.Max(1, (n - 1) / 2)).Select(i => (Expression)Expression.Subtract(Expression.Multiply(Expression.Constant(-2.0), xs[Math.Min(n - 1, 1 + 2 * i)]), Expression.Multiply(Expression.Constant(-2.0), xs[Math.Min(n - 1, 2 + 2 * i)]))).Prepend(Quotient(x, "q")), Expression.Add),
            "knfsharedsum" => Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(xs[Math.Min(1, n - 1)], xs[Math.Min(2, n - 1)])) is var factored
                ? Enumerable.Range(1, Math.Max(1, n - 1)).Aggregate(Quotient(x, "q"), (acc, i) => i % 2 == 1 ? Expression.Subtract(acc, factored) : Expression.Add(acc, factored)) : x,
            "f3pair" => LeftChain(Enumerable.Range(0, Math.Max(1, (n - 1) / 2)).SelectMany(i => OppositePair(xs[Math.Min(n - 1, 1 + 2 * i)], xs[Math.Min(n - 1, 2 + 2 * i)], 2.0, 4.0)).Prepend(Quotient(x, "q")), Expression.Add),
            "f3shared" => LeftChain(Enumerable.Range(0, Math.Max(1, n - 1)).Select(i => (Expression)Expression.Multiply(Expression.Constant(i + 2.0), i % 2 == 0 ? Expression.Subtract(xs[Math.Min(1, n - 1)], xs[Math.Min(2, n - 1)]) : Expression.Subtract(xs[Math.Min(2, n - 1)], xs[Math.Min(1, n - 1)]))).Prepend(Quotient(x, "q")), Expression.Add),
            "f3cancel" => OppositePair(xs[Math.Min(1, n - 1)], xs[Math.Min(2, n - 1)], 2.0, 2.0) is var tu
                ? Enumerable.Range(1, Math.Max(1, n - 1)).Aggregate(Quotient(x, "q"), (acc, i) => Expression.Add(acc, tu[i % 2])) : x,
            "f3partial" => Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(xs[Math.Min(1, n - 1)], xs[Math.Min(2, n - 1)])) is var factored3
                ? Enumerable.Range(1, Math.Max(1, n - 1)).Aggregate(Quotient(x, "q"), (acc, i) => i % 3 == 0 ? Expression.Add(acc, factored3) : Expression.Subtract(acc, factored3)) : x,
            "f3nomatch" => LeftChain(Ys(n).Select((y, i) => (Expression)Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(xs[Math.Min(i + 1, xs.Length - 1)], y))).Prepend(Quotient(x, "q")), Expression.Add),
            "f3big" => Expression.Add(Quotient(x, "q"), Expression.Add(
                Expression.Multiply(Expression.Constant(2.0), xs.Skip(2).Aggregate((Expression)xs[Math.Min(1, n - 1)], (acc, v) => Expression.Subtract(acc, v))),
                Expression.Multiply(Expression.Constant(4.0), xs.Skip(2).Aggregate((Expression)Expression.Negate(xs[Math.Min(1, n - 1)]), (acc, v) => Expression.Add(acc, v))))),
            "f3dag" => Enumerable.Range(0, n).Aggregate((Expression)Expression.Subtract(xs[Math.Min(1, n - 1)], xs[Math.Min(2, n - 1)]), (acc, _) => Expression.Add(acc, acc)) is var dagSum
                && Enumerable.Range(0, n).Aggregate((Expression)Expression.Subtract(xs[Math.Min(2, n - 1)], xs[Math.Min(1, n - 1)]), (acc, _) => Expression.Add(acc, acc)) is var dagOpposite
                ? Expression.Add(Quotient(x, "q"), Expression.Add(Expression.Multiply(Expression.Constant(2.0), dagSum), Expression.Multiply(Expression.Constant(4.0), dagOpposite))) : x,
            "f3ctrl" => LeftChain(Ys(n).Select((y, i) => (Expression)Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(xs[Math.Min(i + 1, xs.Length - 1)], y))).Prepend(Quotient(x, "q")), Expression.Add),
            "dagfactor" => Expression.Add(Expression.Parameter(typeof(double), "u"), Expression.Parameter(typeof(double), "v")) is var sum
                ? LeftChain(xs.Select(v => (Expression)Expression.Multiply(sum, v)), Expression.Add) : x,
            "mixsign" => xs.Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(i % 4 < 2 ? 2.0 : -2.0), v)).Select((term, i) => (term, i))
                .Aggregate((Expression?)null, (acc, p) => acc is null ? p.term : p.i % 2 == 1 ? Expression.Subtract(acc, p.term) : Expression.Add(acc, p.term))!,
            "dualsubpos" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(i + 2.0), v)).Prepend(Quotient(x, "q")), Expression.Subtract),
            "dualsubneg" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(-(i + 2.0)), v)).Prepend(Quotient(x, "q")), Expression.Subtract),
            "dualmix" => xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (v, i)).Aggregate(Quotient(x, "q"), (acc, p) => (p.i % 4) switch
            {
                0 => Expression.Subtract(acc, Expression.Multiply(Expression.Constant(p.i + 2.0), p.v)),
                1 => Expression.Add(acc, Expression.Multiply(Expression.Constant(-(p.i + 2.0)), p.v)),
                2 => Expression.Subtract(acc, Expression.Multiply(Expression.Constant(-(p.i + 2.0)), p.v)),
                _ => Expression.Add(acc, Expression.Multiply(Expression.Constant(p.i + 2.0), p.v)),
            }),
            "dualnocoef" => LeftChain(Ys(n).Select((y, i) => (Expression)Expression.Multiply(xs[Math.Min(i + 1, xs.Length - 1)], y)).Prepend(Quotient(x, "q")), Expression.Subtract),
            "dualshared" => Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(xs[Math.Min(1, n - 1)], xs[Math.Min(2, n - 1)])) is var sharedProduct
                ? Enumerable.Range(1, Math.Max(1, n - 1)).Aggregate(Quotient(x, "q"), (acc, i) => i % 2 == 1 ? Expression.Subtract(acc, sharedProduct) : Expression.Add(acc, sharedProduct)) : x,
            "dualfactored" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Multiply(Expression.Constant(2.0), Expression.Add(v, Z))).Prepend(Quotient(x, "q")), Expression.Subtract),
            "dualquot" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(i + 2.0), Expression.Divide(v, W))).Prepend(Quotient(x, "q")), Expression.Subtract),
            "dualinv" => xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (v, i)).Aggregate(Quotient(x, "q"), (acc, p) => Expression.Negate(Expression.Subtract(acc, Expression.Multiply(Expression.Constant(p.i + 2.0), p.v)))),
            "scneg" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Negate(Expression.Multiply(Expression.Constant(i + 2.0), v))).Prepend(Quotient(x, "q")), Expression.Add),
            "scalt" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Negate(Expression.Multiply(Expression.Constant(i % 2 == 0 ? i + 2.0 : -(i + 2.0)), v))).Prepend(Quotient(x, "q")), Expression.Add),
            "scmixsum" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Negate(Expression.Multiply(Expression.Constant(i + 2.0), Expression.Subtract(v, xs[Math.Min(i + 2, xs.Length - 1)])))).Prepend(Quotient(x, "q")), Expression.Add),
            "scfactneg" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Negate(Expression.Add(Expression.Multiply(Expression.Constant(2.0), v), Expression.Multiply(Expression.Constant(2.0), y)))).Prepend(Quotient(x, "q")), Expression.Add),
            "scnocoef" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Negate(Expression.Multiply(v, y))).Prepend(Quotient(x, "q")), Expression.Add),
            "scshared" => Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(xs[Math.Min(1, n - 1)], xs[Math.Min(2, n - 1)])) is var scShared ? Enumerable.Range(1, Math.Max(1, n - 1)).Aggregate(Quotient(x, "q"), (acc, i) => i % 2 == 1 ? Expression.Add(acc, Expression.Negate(scShared)) : Expression.Add(acc, scShared)) : x,
            "p1pair" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(-2.0), v), Expression.Multiply(Expression.Constant(2.0), Expression.Add(Expression.Constant(1.0), y)))).Prepend(Quotient(x, "q")), Expression.Add),
            "p1flat" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => new Expression[] { Expression.Multiply(Expression.Constant(-2.0), v), Expression.Multiply(Expression.Constant(2.0), Expression.Add(Expression.Constant(1.0), y)) }).SelectMany(p => p), Expression.Add),
            "p1alt" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(i % 2 == 0 ? -2.0 : 2.0), Expression.Add(Expression.Constant(1.0), v))).Prepend(Quotient(x, "q")), Expression.Add),
            "p1extra" => Expression.Parameter(typeof(double), "z") is var p1z ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(-2.0), Expression.Multiply(p1z, v)), Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p1z, Expression.Add(Expression.Constant(1.0), v))))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p1mixsum" => Expression.Parameter(typeof(double), "z") is var p1mz ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(-2.0), Expression.Subtract(v, y)), Expression.Multiply(Expression.Constant(2.0), Expression.Subtract(p1mz, y)))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p1shared" => Expression.Add(Expression.Constant(1.0), Expression.Parameter(typeof(double), "z")) is var p1t ? LeftChain(Ys(n).Select(y => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(-2.0), p1t), Expression.Multiply(Expression.Constant(2.0), Expression.Add(p1t, y)))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p1diffmag" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(-2.0), v), Expression.Multiply(Expression.Constant(3.0), Expression.Add(Expression.Constant(1.0), y)))).Prepend(Quotient(x, "q")), Expression.Add),
            "p3call" => Expression.Parameter(typeof(double), "y") is var p3cy ? LeftChain(Ys(n).Select((y, k) => (Expression)Expression.Add(
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3cy, Expression.Call(Sin, xs.Skip(1).DefaultIfEmpty(x).Take(k + 1).Cast<Expression>().Aggregate((a, b) => Expression.Add(a, b))))),
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3cy, Expression.Call(Sin, Ys(k + 1).Cast<Expression>().Aggregate((a, b) => Expression.Add(a, b))))))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p3calldag" => Expression.Parameter(typeof(double), "y") is var p3dy ? LeftChain(Ys(n).Select((y, k) => (Expression)Expression.Add(
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3dy, Expression.Call(Sin, Expression.Add(Enumerable.Range(0, k + 1).Aggregate((Expression)x, (d, _) => Expression.Add(d, d)), xs[Math.Min(k + 1, xs.Length - 1)])))),
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3dy, Expression.Call(Sin, Expression.Add(Enumerable.Range(0, k + 1).Aggregate((Expression)x, (d, _) => Expression.Add(d, d)), y)))))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p3callnest" => Expression.Parameter(typeof(double), "y") is var p3ny ? Expression.Add(
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3ny, Enumerable.Range(0, Math.Max(1, n)).Aggregate((Expression)x, (acc, _) => Expression.Call(Sin, acc)))),
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3ny, Enumerable.Range(0, Math.Max(1, n)).Aggregate((Expression)Expression.Parameter(typeof(double), "z"), (acc, _) => Expression.Call(Sin, acc))))) : x,
            "p3callsame" => Expression.Parameter(typeof(double), "y") is var p3sy ? LeftChain(Enumerable.Range(1, Math.Max(1, n)).Select(k => Expression.Call(Sin, xs.Take(Math.Min(k + 1, xs.Length)).Cast<Expression>().Aggregate((a, b) => Expression.Add(a, b)))).Select(call => (Expression)Expression.Add(
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3sy, Expression.Add(Expression.Constant(1.0), call))),
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3sy, Expression.Add(Expression.Constant(2.0), call))))).Prepend(Quotient(x, "q")), Expression.Add) : x,            "p3sum" => Expression.Parameter(typeof(double), "y") is var p3y ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3y, Expression.Add(Expression.Constant(1.0), v))), Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3y, Expression.Add(Expression.Constant(1.0), y))))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p3diff" => Expression.Parameter(typeof(double), "z") is var p3z ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Subtract(Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3z, Expression.Add(Expression.Constant(1.0), v))), Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3z, v)))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p3multi" => (Expression.Parameter(typeof(double), "y"), Expression.Parameter(typeof(double), "z")) is var (p3my, p3mz) ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3my, Expression.Multiply(p3mz, Expression.Add(Expression.Constant(1.0), v)))), Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3my, Expression.Multiply(p3mz, Expression.Add(Expression.Constant(1.0), y)))))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p3grow" => Expression.Parameter(typeof(double), "y") is var p3gy ? LeftChain(Ys(n).Select((y, k) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3gy, xs.Skip(1).DefaultIfEmpty(x).Take(k + 1).Cast<Expression>().Aggregate((a, b) => Expression.Add(a, b)))), Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3gy, Expression.Add(Expression.Constant(1.0), y))))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p3quot" => Expression.Parameter(typeof(double), "y") is var p3qy ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3qy, Expression.Divide(v, W))), Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3qy, Expression.Divide(y, W))))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p3nested" => Enumerable.Range(1, Math.Max(1, n)).Select(i => Expression.Parameter(typeof(double), "f" + i)).ToArray() is var p3f ? Expression.Add(
                Expression.Multiply(Expression.Constant(2.0), Enumerable.Reverse(p3f).Aggregate((Expression)Expression.Add(Expression.Constant(1.0), x), (acc, f) => Expression.Multiply(f, acc))),
                Expression.Multiply(Expression.Constant(2.0), Enumerable.Reverse(p3f).Aggregate((Expression)Expression.Add(Expression.Constant(1.0), Expression.Parameter(typeof(double), "y")), (acc, f) => Expression.Multiply(f, acc)))) : x,
            "p3wide" => Expression.Parameter(typeof(double), "y") is var p3wy ? Expression.Add(
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3wy, xs.Cast<Expression>().Aggregate((a, b) => Expression.Add(a, b)))),
                Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3wy, Ys(n).Cast<Expression>().Aggregate((a, b) => Expression.Add(a, b))))) : x,
            "p3shared" => Expression.Add(Expression.Constant(1.0), Expression.Parameter(typeof(double), "z")) is var p3t ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3t, Expression.Add(Expression.Constant(1.0), v))), Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(p3t, Expression.Add(Expression.Constant(1.0), y))))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "p3nomatch" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(y, Expression.Add(Expression.Constant(1.0), v))), Expression.Multiply(Expression.Constant(2.0), Expression.Multiply(Expression.Parameter(typeof(double), "z" + y.Name), Expression.Add(Expression.Constant(1.0), Expression.Parameter(typeof(double), "w" + y.Name)))))).Prepend(Quotient(x, "q")), Expression.Add),            "p1nocoef" => Expression.Parameter(typeof(double), "z") is var p1nz ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Add(Expression.Multiply(Expression.Negate(p1nz), v), Expression.Multiply(p1nz, Expression.Add(Expression.Constant(1.0), y)))).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "scnest" => Enumerable.Range(0, Math.Max(1, n)).Aggregate((Expression)x, (acc, i) => Expression.Negate(Expression.Multiply(Expression.Constant(i + 2.0), acc))),
            "m4suffix" => LeftChain(Products(xs, 2.0).Take(1).Append(Quotient(x, "q")).Concat(Products(xs, 2.0).Skip(1)), Expression.Add),
            "m4middle" => LeftChain(Products(xs, 2.0).Take(Math.Max(1, (n - 1) / 2)).Append(Quotient(x, "q")).Concat(Products(xs, 2.0).Skip(Math.Max(1, (n - 1) / 2))), Expression.Add),
            "m4segments" => LeftChain(Products(xs, 2.0).SelectMany((p, i) => new[] { p, Quotient(x, "q" + i) }).Take(Math.Max(2, n)), Expression.Add),
            "m4none" => LeftChain(xs.Skip(1).Select((v, i) => (Expression)Expression.Multiply(Expression.Call(Sin, v), Expression.Parameter(typeof(double), "y" + (i + 1))))
                .Take(1).Append(Quotient(x, "q")).Concat(xs.Skip(2).Select((v, i) => (Expression)Expression.Multiply(Expression.Call(Sin, v), Expression.Parameter(typeof(double), "y" + (i + 2))))), Expression.Add),
            "m4calls" => LeftChain(Products(xs, 2.0).Take(1).Append(Quotient(x, "q")).Concat(Products(xs, 2.0).Skip(1).SelectMany(p => new[] { Expression.Call(typeof(EffectLeaves).GetMethod(nameof(EffectLeaves.Next))!), p })), Expression.Add),
            "bfquot" => LeftChain(Ys(n).Select(y => (Expression)Expression.Multiply(y, Expression.Divide(Z, W))).Prepend(Quotient(x, "q")), Expression.Add),
            "bfquotcoef" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Multiply(Expression.Constant(2.0), Expression.Divide(v, W))).Prepend(Quotient(x, "q")), Expression.Add),
            "bfsum" => LeftChain(Ys(n).Select(y => (Expression)Expression.Multiply(y, Expression.Add(Expression.Constant(1.0), Z))).Prepend(Quotient(x, "q")), Expression.Add),
            "bfsumcoef" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Multiply(Expression.Constant(2.0), Expression.Add(v, Z))).Prepend(Quotient(x, "q")), Expression.Add),
            "bfalt" => LeftChain(xs.SelectMany(v => new Expression[] { Expression.Divide(v, Expression.Parameter(typeof(double), "q")), Expression.Multiply(Expression.Constant(2.0), v) }).Take(Math.Max(2, n)), Expression.Add),
            "bfnone" => LeftChain(Ys(n).Select((y, i) => (Expression)Expression.Multiply(y, Expression.Divide(xs[Math.Min(i + 1, xs.Length - 1)], Expression.Parameter(typeof(double), "w" + (i + 1))))).Prepend(Quotient(x, "q")), Expression.Add),
            "bfdag" => Expression.Add(Expression.Constant(1.0), Z) is var shared ? LeftChain(Ys(n).Select(y => (Expression)Expression.Multiply(y, shared)).Prepend(Quotient(x, "q")), Expression.Add) : x,
            "bfcalls" => LeftChain(Ys(n).SelectMany(y => new Expression[] { Expression.Multiply(y, Expression.Divide(Z, W)), Expression.Call(typeof(EffectLeaves).GetMethod(nameof(EffectLeaves.Next))!) }).Prepend(Quotient(x, "q")), Expression.Add),
            "bfgroup" => LeftChain(Enumerable.Range(0, Math.Max(2, n)).Select(_ => (Expression)Expression.Divide(x, Z)).Prepend(Expression.Parameter(typeof(double), "y")), Expression.Add),
            "gfcommon" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Multiply(Expression.Multiply(A, Expression.Parameter(typeof(double), "b")), v)), Expression.Add),
            "gfdistinct" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Zip(Ys(n), (v, y) => (Expression)Expression.Multiply(v, y)), Expression.Add),
            "gffactors" => Expression.Add(
                xs.Skip(1).DefaultIfEmpty(x).Aggregate((Expression)A, (acc, v) => Expression.Multiply(acc, v)),
                Ys(n).Aggregate((Expression)A, (acc, v) => Expression.Multiply(acc, v))),
            "gfpow" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Power(Expression.Multiply(A, v), Expression.Constant(i % 2 == 0 ? 3.0 : 2.0))), Expression.Add),
            "gfquot" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Divide(Expression.Multiply(A, v), Expression.Parameter(typeof(double), "c"))), Expression.Add),
            "gfatomic" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Multiply(Expression.Call(Sin, Z), v)), Expression.Add),
            "gfdag" => Expression.Multiply(A, Expression.Parameter(typeof(double), "b")) is var gfShared ? LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select(v => (Expression)Expression.Multiply(gfShared, v)), Expression.Add) : x,
            "atomdistinct" => LeftChain(xs.Select(v => (Expression)Expression.Call(Sin, v)), Expression.Multiply),
            "atomequal" => LeftChain(xs.SelectMany(v => new Expression[] { Expression.Call(Sin, Z), v }), Expression.Multiply),
            "atomfar" => LeftChain(xs.Cast<Expression>().Prepend(Expression.Call(Sin, Z)).Append(Expression.Call(Sin, Z)), Expression.Multiply),
            "topcall" => Expression.Multiply(LeftChain(xs.Cast<Expression>().Append(x), Expression.Multiply), Expression.Call(Sin, Z)),
            "l16a" => RightProduct(xs.Skip(1), Expression.Multiply(x, Expression.Call(Sin, Z))),
            "l16b" => RightProduct(xs.Skip(1), Expression.Power(x, Expression.Constant(2.0))),
            "l16c" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Power(x, Expression.Constant(2.0)), Expression.Call(Sin, Z))),
            "l16d" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Power(x, Expression.Constant(2.0)), Z)),
            "l16aL" => LeftChain(xs.Skip(1).Cast<Expression>().Prepend(Expression.Multiply(x, Expression.Call(Sin, Z))), Expression.Multiply),
            "l16cL" => LeftChain(xs.Skip(1).Cast<Expression>().Prepend(Expression.Multiply(Expression.Power(x, Expression.Constant(2.0)), Expression.Call(Sin, Z))), Expression.Multiply),
            "l16aB" => BalancedProduct(xs.Skip(1).Cast<Expression>().Append(Expression.Multiply(x, Expression.Call(Sin, Z))).ToList()),
            "l16cB" => BalancedProduct(xs.Skip(1).Cast<Expression>().Append(Expression.Multiply(Expression.Power(x, Expression.Constant(2.0)), Expression.Call(Sin, Z))).ToList()),
            "l16trig" => RightProduct(xs.Skip(1), Expression.Divide(Expression.Call(Sin, Z), Expression.Call(Cos, Z))),
            "l16far" => Expression.Divide(LeftChain(xs.Skip(1).Cast<Expression>().Prepend(Expression.Call(Sin, Z)), Expression.Multiply), Expression.Call(Cos, Z)),
            "l16mixed" => LeftChain(Ys(n).SelectMany((y, i) => new Expression[] { Expression.Call(i % 2 == 0 ? Sin : Cos, y), xs[Math.Min(i + 1, xs.Length - 1)] }), Expression.Multiply),
            "l16tan" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Call(Cos, Z), Expression.Call(Tan, Z))),
            "l16e" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Power(x, Expression.Constant(0.5)), Expression.Call(Sin, Z))),
            "l16f" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Power(x, Y), Expression.Call(Sin, Z))),
            "l16g" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Call(MathPow, x, Expression.Constant(0.5)), Expression.Call(Sin, Z))),
            "l16h" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Call(MathPow, x, Y), Expression.Call(Sin, Z))),
            "l16i" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Call(DoublePow, x, Y), Expression.Call(Sin, Z))),
            "l16j" => RightProduct(xs.Skip(1), Expression.Multiply(Expression.Call(MathPow, x, Expression.Constant(2.0)), Expression.Call(Sin, Z))),
            "l16eL" => LeftChain(xs.Skip(1).Cast<Expression>().Prepend(Expression.Multiply(Expression.Power(x, Expression.Constant(0.5)), Expression.Call(Sin, Z))), Expression.Multiply),
            "l16fL" => LeftChain(xs.Skip(1).Cast<Expression>().Prepend(Expression.Multiply(Expression.Power(x, Y), Expression.Call(Sin, Z))), Expression.Multiply),
            "l16eB" => BalancedProduct(xs.Skip(1).Cast<Expression>().Append(Expression.Multiply(Expression.Power(x, Expression.Constant(0.5)), Expression.Call(Sin, Z))).ToList()),
            "l16fB" => BalancedProduct(xs.Skip(1).Cast<Expression>().Append(Expression.Multiply(Expression.Power(x, Y), Expression.Call(Sin, Z))).ToList()),
            "powdistinct" => LeftChain(xs.Zip(Ys(n), (v, y) => (Expression)Expression.Power(v, y)), Expression.Multiply),
            "powsame" => LeftChain(Ys(n).Zip(xs, (y, v) => new Expression[] { Expression.Power(x, y), v }).SelectMany(p => p), Expression.Multiply),
            "powfrac" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Power(v, Expression.Constant(i % 2 == 0 ? 0.5 : 1.5))).Append(xs[Math.Min(1, xs.Length - 1)]), Expression.Multiply),
            "powcomposite" => Expression.Add(xs[Math.Min(1, xs.Length - 1)], xs[Math.Min(2, xs.Length - 1)]) is var powBase
                ? LeftChain(Ys(n).SelectMany(y => new Expression[] { Expression.Power(powBase, y), Z }), Expression.Multiply) : x,
            "powmixed" => LeftChain(Ys(n).Select((y, i) => (i % 3) switch
            {
                0 => (Expression)Expression.Power(x, Expression.Constant(2.0)),
                1 => Expression.Multiply(Expression.Power(x, y), y),
                _ => Expression.Multiply(Expression.Call(Sin, Z), Expression.Power(x, Expression.Constant(3.0))),
            }), Expression.Multiply),
            "powcalls" => LeftChain(Ys(n).Zip(xs, (y, v) => (y, v)).SelectMany((p, i) => new Expression[] { Expression.Call(i % 2 == 0 ? MathPow : DoublePow, x, p.y), p.v }), Expression.Multiply),
            "powexp" => Ys(n + 1).ToArray() is var powYs ? LeftChain(Enumerable.Range(0, n).SelectMany(i => new Expression[] { Expression.Power(x, Expression.Add(powYs[i], powYs[i + 1])), xs[Math.Min(i + 1, xs.Length - 1)] }), Expression.Multiply) : x,
            "powint" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Power(v, Expression.Constant(i % 2 == 0 ? 2.0 : 3.0))), Expression.Multiply),
            "powearly" => LeftChain(Ys(n).Zip(xs, (y, v) => new Expression[] { Expression.Power(x, y), v }).SelectMany(p => p).Prepend(Expression.Power(x, Expression.Multiply(Ys(n + 1).Last(), Z))), Expression.Multiply),
            "powlate" => LeftChain(Ys(n).Zip(xs, (y, v) => new Expression[] { Expression.Power(x, y), v }).SelectMany(p => p).Append(Expression.Power(x, Expression.Multiply(Ys(n + 1).Last(), Z))), Expression.Multiply),
            "powshared" => Expression.Add(Ys(n + 1).Last(), Z) is var powShared ? LeftChain(Ys(n).Zip(xs, (y, v) => new Expression[] { Expression.Power(x, Expression.Add(powShared, y)), v }).SelectMany(p => p), Expression.Multiply) : x,
            "powbig" => LeftChain(Ys(n).Zip(xs, (y, v) => new Expression[] { Expression.Power(x, y), v }).SelectMany(p => p).Prepend(x).Prepend(Expression.Power(x, Expression.Constant(9007199254740992.0))), Expression.Multiply),            "pairsin" => LeftChain(Ys(n).Select(y => (Expression)Expression.Call(Sin, y)), Expression.Multiply),
            "pairsincos" => Expression.Multiply(LeftChain(Ys(n).Select(y => (Expression)Expression.Call(Sin, y)), Expression.Multiply), LeftChain(xs.Select(w => (Expression)Expression.Call(Cos, w)), Expression.Multiply)),
            "pairdiv" => (int)Math.Max(1, Math.Round(Math.Sqrt(n))) is var k
                ? Expression.Divide(LeftChain(Ys(k).Select(y => (Expression)Expression.Call(Sin, y)), Expression.Multiply), LeftChain(xs.Take(k).Select(w => (Expression)Expression.Call(Cos, w)), Expression.Multiply)) : x,
            "pairmatch" => Ys(n).ToArray() is var matched
                ? Expression.Divide(LeftChain(matched.Select(y => (Expression)Expression.Call(Sin, y)), Expression.Multiply), LeftChain(matched.Select(y => (Expression)Expression.Call(Cos, y)), Expression.Multiply)) : x,
            "pairmulti" => LeftChain(Ys(n).SelectMany(y => new Expression[] { Expression.Call(Sin, y), Expression.Call(Cos, y), Expression.Call(Tan, y) }), Expression.Multiply),
            "r16coef" => Expression.Add(Expression.Multiply(x, Expression.Add(LeftChain(xs.Cast<Expression>(), Expression.Add), Expression.Call(Sin, Expression.Constant(0.5)))), Expression.Multiply(x, Expression.Call(Sin, Expression.Constant(0.5)))),
            "mdag" => MulDag(n, typeof(double), shared: true),
            "mdagtree" => MulDag(n, typeof(double), shared: false),
            "mdagq" => Expression.Add(Quotient(x, "q"), MulDag(n, typeof(double), shared: true)),
            "mdagm4" => Expression.Add(Quotient(x, "q"), Expression.Add(MulDag(n, typeof(double), shared: true), Expression.Multiply(Expression.Constant(2.0), xs[Math.Min(1, xs.Length - 1)]))),
            "mdag2" => MulDag(n, typeof(double), shared: true) is var dag
                ? Expression.Add(Expression.Multiply(dag, xs[Math.Min(1, xs.Length - 1)]), Expression.Multiply(dag, Ys(1).First())) : x,
            "mdagmix" => Enumerable.Range(0, n).Aggregate((Expression)Expression.Multiply(Dx, Dy), (acc, _) => Expression.Multiply(Expression.Add(acc, acc), acc)),
            "mdagnone" => Expression.Add(Expression.Add(Quotient(x, "q"), MulDag(n, typeof(double), shared: true)), Expression.Multiply(Z, W)),
            "mdagopaque" => Enumerable.Range(0, n).Aggregate(Expression.Multiply(Carrier(new CountingOpaque(0)), Dx), (acc, _) => Expression.Multiply(acc, acc)),
            "mdagieee" => Enumerable.Range(0, n).Aggregate(Expression.Multiply(Expression.Multiply(Dx, Expression.Constant(1e300)), Expression.Multiply(Dy, Expression.Constant(-0.0))), (acc, _) => Expression.Multiply(acc, acc)),
            "mdagnan" => Expression.Add(Quotient(x, "q"), Enumerable.Range(0, n).Aggregate(Expression.Multiply(Expression.Multiply(Dx, Expression.Constant(double.NaN)), Dy), (acc, _) => Expression.Multiply(acc, acc))),
            "mdaglong" => MulDag(n, typeof(long), shared: true),
            "mdaglongtree" => MulDag(n, typeof(long), shared: false),
            "Lmullong" => new[] { Expression.Parameter(typeof(long), "x"), Expression.Parameter(typeof(long), "y") } is var pair
                ? LeftChain(Enumerable.Range(0, Math.Max(n, 1)).Select(i => (Expression)pair[i % 2]), Expression.Multiply) : x,
            "mdagcustom" => Enumerable.Range(0, n).Aggregate(Expression.Multiply(Dx, Dy, CustomMultiplyMethod), (acc, _) => Expression.Multiply(acc, acc, CustomMultiplyMethod)),
            "m4dag" => Quotient(x, "q") is var s ?LeftChain(Products(xs, 2.0).Take(1).Append(s).Concat(Products(xs, 2.0).Skip(1).SelectMany(p => new[] { p, s })), Expression.Add) : x,
            "zerominus" => Nest(xs, (acc, v) => Expression.Subtract(Expression.Constant(0.0), Expression.Multiply(acc, v))),
            "plus0" => Nest(xs, (acc, v) => Expression.Add(Expression.Multiply(acc, v), Expression.Constant(0.0))),
            "zeroplus" => Nest(xs, (acc, v) => Expression.Add(Expression.Constant(0.0), Expression.Multiply(acc, v))),
            "pow1" => Nest(xs, (acc, v) => Expression.Power(Expression.Multiply(acc, v), Expression.Constant(1.0))),
            "nanabs" => Enumerable.Range(0, n).Aggregate((Expression)Expression.Call(Sin, x), (acc, _) => Expression.Add(Expression.Constant(double.NaN), Expression.Call(typeof(Math).GetMethod(nameof(Math.Abs), [typeof(double)])!, acc))),
            "nanpow" => Enumerable.Range(0, n).Aggregate((Expression)x, (acc, _) => Expression.Add(Expression.Constant(double.NaN), Expression.Power(acc, Expression.Constant(2.0)))),
            "constabs" =>Enumerable.Range(0, n).Aggregate((Expression)Expression.Call(Sin, x), (acc, _) => Expression.Add(Expression.Constant(2.0), Expression.Call(typeof(Math).GetMethod(nameof(Math.Abs), [typeof(double)])!, acc))),
            "horner" => Enumerable.Range(0, n).Aggregate((Expression)xs[0], (acc, _) => Expression.Add(Expression.Multiply(acc, xs[Math.Min(1, n - 1)]), Expression.Constant(1.0))),
            "subdiv" => LeftChain(Quotients(n, false).Prepend(Expression.Constant(1.0)), Expression.Subtract),
            "subdivR" => Quotients(n, false).Reverse().Aggregate((Expression?)null, (acc, q) => acc is null ? q : Expression.Subtract(q, acc)) is { } tail
                ? Expression.Subtract(Expression.Constant(1.0), tail) : Expression.Constant(1.0),
            "subdivB" => Expression.Subtract(Expression.Constant(1.0), Balanced(Quotients(n, false).ToList())),
            "subdivM" => Quotients(n, false).Select((q, i) => (q, i)).Aggregate((Expression)Expression.Constant(1.0),
                (acc, p) => p.i % 2 == 0 ? Expression.Subtract(acc, p.q) : Expression.Add(acc, p.q)),
            "subdivD" => LeftChain(Quotients(n, true).Prepend(Expression.Constant(1.0)), Expression.Subtract),
            "subdivL" => LeftChain(Quotients(n, false, typeof(long)).Prepend(Expression.Constant(1L)), Expression.Subtract),
            "subdivRD" => RightSubtraction(Quotients(n, true), Expression.Constant(1.0)),
            "subdivRF" => RightSubtraction(Quotients(n, false, typeof(float)), Expression.Constant(1f)),
            "subdivBM" => Expression.Subtract(Expression.Constant(1.0), Balanced(Quotients(n, false).ToList(), 0)),
            "subdivBF" => Expression.Subtract(Expression.Constant(1f), Balanced(Quotients(n, false, typeof(float)).ToList())),
            "bal" => Balanced(Enumerable.Range(0, Math.Max(1, n / 2)).Select(i => (Expression)Expression.Subtract(xs[2 * i % n], xs[(2 * i + 1) % n])).ToList()),
            "m2disp" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Cast<Expression>().Append(Expression.Multiply(A, LeftChain(xs.Skip(1).DefaultIfEmpty(x).Take(8).Cast<Expression>(), Expression.Add))), Expression.Add),
            "m2gcd" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Multiply(Expression.Constant(6.0 * (i % 4 + 1)), Expression.Multiply(A, v))), Expression.Add),
            "m2atom" => LeftChain(xs.Skip(1).DefaultIfEmpty(x).Select((v, i) => (Expression)Expression.Multiply(i % 3 == 0 ? Expression.Call(Sin, Z) : Expression.Power(Expression.Call(Sin, Z), Expression.Constant(i % 3 + 1.0)), v)), Expression.Add),
            "m2coef" => (Expression.Parameter(typeof(double), "b"), Expression.Parameter(typeof(double), "c")) is var (m2b, m2c) ? LeftChain(Ys(n).SelectMany(y => new Expression[] { Expression.Multiply(Expression.Constant(2.0), Expression.Add(m2b, y)), Expression.Multiply(Expression.Constant(2.0), Expression.Add(m2c, y)) }), Expression.Add) : x,
            _ => throw new ArgumentException("Unknown family " + name),
        };
    }

    /// <summary>The products <c>c*x1, c*x2, ...</c> of the parameters but the first (the M4 families).</summary>
    /// <param name="xs">The parameters.</param>
    /// <param name="coefficient">The common coefficient.</param>
    /// <returns>The products.</returns>
    private static IEnumerable<Expression> Products(ParameterExpression[] xs, double coefficient)
        => xs.Skip(1).DefaultIfEmpty(xs[0]).Select(v => (Expression)Expression.Multiply(Expression.Constant(coefficient), v));

    /// <summary>The parameter <c>x</c> of the multiplicative DAG families.</summary>
    private static readonly ParameterExpression Dx = Expression.Parameter(typeof(double), "x");

    /// <summary>The parameter <c>y</c> of the multiplicative DAG families.</summary>
    private static readonly ParameterExpression Dy = Expression.Parameter(typeof(double), "y");

    /// <summary>
    /// The multiplicative DAG of the mission "multiplicative DAG resource bounds": <c>s = x * y</c>, then <c>s = s * s</c>
    /// <paramref name="n"/> times, with <c>s</c> shared (<paramref name="shared"/>) or rebuilt as a tree.
    /// </summary>
    /// <param name="n">The number of squarings.</param>
    /// <param name="type">The type of the parameters.</param>
    /// <param name="shared">Whether both operands of each squaring are the same instance.</param>
    /// <returns>The DAG or its tree copy.</returns>
    private static Expression MulDag(int n, Type type, bool shared)
    {
        ParameterExpression px = type == typeof(double) ? Dx : Expression.Parameter(type, "x");
        ParameterExpression py = type == typeof(double) ? Dy : Expression.Parameter(type, "y");
        Expression Build(int level) => level == 0 ? Expression.Multiply(px, py) : Expression.Multiply(Build(level - 1), Build(level - 1));
        if (!shared) return Build(n);
        Expression result = Expression.Multiply(px, py);
        for (int level = 0; level < n; level++) result = Expression.Multiply(result, result);
        return result;
    }

    /// <summary>The parameter <c>z</c> of the mission B families.</summary>
    private static readonly ParameterExpression Z = Expression.Parameter(typeof(double), "z");

    /// <summary>The parameter <c>y</c> of the power families (mission FLATTEN-POWER).</summary>
    private static readonly ParameterExpression Y = Expression.Parameter(typeof(double), "y");

    /// <summary>The parameter <c>a</c> of the mission FLATTEN-SUBCACHE families.</summary>
    private static readonly ParameterExpression A = Expression.Parameter(typeof(double), "a");

    /// <summary>The parameter <c>w</c> of the mission B families.</summary>
    private static readonly ParameterExpression W = Expression.Parameter(typeof(double), "w");

    /// <summary>The parameters <c>y1</c> to <c>yn</c> of the mission B families (at least one).</summary>
    /// <param name="n">The number of parameters.</param>
    /// <returns>The parameters.</returns>
    private static IEnumerable<ParameterExpression> Ys(int n) => Enumerable.Range(1, Math.Max(1, n)).Select(i => Expression.Parameter(typeof(double), "y" + i));

    /// <summary>The quotient <c>x / name</c>, by a parameter of its own (the M4 families).</summary>
    /// <param name="x">The numerator.</param>
    /// <param name="name">The name of the denominator.</param>
    /// <returns>The quotient.</returns>
    private static Expression Quotient(ParameterExpression x, string name) => Expression.Divide(x, Expression.Parameter(typeof(double), name));

    /// <summary>The opposite products <c>c1 * (a - b)</c> and <c>c2 * (b - a)</c> of the F3 families.</summary>
    /// <param name="a">The first parameter.</param>
    /// <param name="b">The second parameter.</param>
    /// <param name="first">The coefficient of <c>a - b</c>.</param>
    /// <param name="second">The coefficient of <c>b - a</c>.</param>
    /// <returns>The two products.</returns>
    private static Expression[] OppositePair(ParameterExpression a, ParameterExpression b, double first, double second)
        => [Expression.Multiply(Expression.Constant(first), Expression.Subtract(a, b)), Expression.Multiply(Expression.Constant(second), Expression.Subtract(b, a))];

    /// <summary>The inert carrier of an opaque value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The carrier.</returns>
    public static Expression Carrier(object value)
        => Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), Expression.Constant(1.0)));

    /// <summary>The terms <c>c0*x0, x1*3, 4*x2, x3*5, ...</c> (factor order alternating).</summary>
    /// <param name="xs">The parameters.</param>
    /// <param name="first">The coefficient of the first term.</param>
    /// <returns>The terms.</returns>
    private static IEnumerable<Expression> Terms(ParameterExpression[] xs, double first)
        => xs.Select((v, i) => i == 0
            ? (Expression)Expression.Multiply(Expression.Constant(first), v)
            : i % 2 == 0 ? Expression.Multiply(Expression.Constant(i + 2.0), v) : Expression.Multiply(v, Expression.Constant(i + 2.0)));

    /// <summary>The P15 mixed chain: the given head term (and optional second term) followed by the P16 terms.</summary>
    /// <param name="xs">The parameters.</param>
    /// <param name="head">The first term.</param>
    /// <param name="second">The second term, or <see langword="null"/> for <c>x1*3</c>.</param>
    /// <returns>The chain.</returns>
    private static Expression Mixed(ParameterExpression[] xs, Expression head, Expression? second)
    {
        Expression[] terms = Terms(xs, 100).ToArray();
        terms[0] = head;
        if (second is not null && terms.Length > 1) terms[1] = second;
        return LeftChain(terms, Expression.Subtract);
    }

    /// <summary>Builds the right comb <c>i1 * (i2 * (... * bottom))</c> (mission FLATTEN-MULT-GROUPS, L-16).</summary>
    /// <param name="items">The factors above the bottom, outermost first.</param>
    /// <param name="bottom">The innermost operand.</param>
    /// <returns>The product.</returns>
    private static Expression RightProduct(IEnumerable<ParameterExpression> items, Expression bottom)
        => items.Reverse().Aggregate(bottom, (acc, item) => Expression.Multiply(item, acc));

    /// <summary>Folds items into a balanced product.</summary>
    /// <param name="items">The factors.</param>
    /// <returns>The product.</returns>
    private static Expression BalancedProduct(IReadOnlyList<Expression> items)
        => items.Count == 1 ? items[0] : Expression.Multiply(BalancedProduct(items.Take(items.Count / 2).ToList()), BalancedProduct(items.Skip(items.Count / 2).ToList()));

    /// <summary>Folds items into a left-associated chain.</summary>
    /// <param name="items">The items.</param>
    /// <param name="combine">The operator.</param>
    /// <returns>The chain.</returns>
    private static Expression LeftChain(IEnumerable<Expression> items, Func<Expression, Expression, BinaryExpression> combine)
        => items.Aggregate((acc, item) => combine(acc, item));

    /// <summary>Wraps the accumulator with each further parameter: <c>acc = wrap(acc, x_i)</c>, starting from <c>x0</c>.</summary>
    /// <param name="xs">The parameters.</param>
    /// <param name="wrap">The wrapping shape.</param>
    /// <returns>The nested tree.</returns>
    private static Expression Nest(ParameterExpression[] xs, Func<Expression, Expression, Expression> wrap)
    {
        Expression acc = xs[0];
        for (int i = 1; i < xs.Length; i++) acc = wrap(acc, xs[i]);
        return acc;
    }

    /// <summary>The quotients <c>x1/x0, ..., xn/x0</c>, or <c>x1/y1, ..., xn/yn</c> over distinct denominators.</summary>
    /// <param name="n">The number of quotients.</param>
    /// <param name="distinct">Whether every quotient has its own denominator.</param>
    /// <param name="type">The type of the parameters (<see cref="double"/> by default).</param>
    /// <returns>The quotients.</returns>
    private static IEnumerable<Expression> Quotients(int n, bool distinct, Type? type = null)
    {
        type ??= typeof(double);
        ParameterExpression x0 = Expression.Parameter(type, "x0");
        for (int i = 1; i <= n; i++)
        {
            Expression denominator = distinct ? Expression.Parameter(type, "y" + i) : x0;
            yield return Expression.Divide(Expression.Parameter(type, "x" + i), denominator);
        }
    }

    /// <summary>Folds items into a balanced sum.</summary>
    /// <param name="items">The items.</param>
    /// <returns>The sum.</returns>
    private static Expression Balanced(IReadOnlyList<Expression> items)
        => items.Count == 1 ? items[0] : Expression.Add(Balanced(items.Take(items.Count / 2).ToList()), Balanced(items.Skip(items.Count / 2).ToList()));

    /// <summary>Folds items into a balanced tree whose nodes at an odd level subtract their right operand.</summary>
    /// <param name="items">The items.</param>
    /// <param name="level">The level of the node built (the root is at level 0).</param>
    /// <returns>The tree.</returns>
    private static Expression Balanced(IReadOnlyList<Expression> items, int level)
    {
        if (items.Count == 1) return items[0];
        Expression left = Balanced(items.Take(items.Count / 2).ToList(), level + 1);
        Expression right = Balanced(items.Skip(items.Count / 2).ToList(), level + 1);
        return level % 2 == 1 ? Expression.Subtract(left, right) : Expression.Add(left, right);
    }

    /// <summary>Builds <c>head - (q1 - (q2 - (... - qn)))</c>.</summary>
    /// <param name="items">The terms <c>q1 ... qn</c>.</param>
    /// <param name="head">The first term.</param>
    /// <returns>The tree.</returns>
    private static Expression RightSubtraction(IEnumerable<Expression> items, Expression head)
        => items.Reverse().Aggregate((Expression?)null, (acc, q) => acc is null ? q : Expression.Subtract(q, acc)) is { } tail
            ? Expression.Subtract(head, tail) : head;
}
