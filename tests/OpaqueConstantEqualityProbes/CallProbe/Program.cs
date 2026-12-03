using System.Diagnostics;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Utils.Mathematics.Expressions;

/// <summary>Marker exception thrown by a <see cref="Logged"/> constant.</summary>
public sealed class ProbeException(string message) : Exception(message);

/// <summary>
/// An opaque constant whose <see cref="Equals(object?)"/> logs <c>self~other=T|F</c> (or <c>self~other!message</c> when it
/// throws) and delegates to a behavior; its hash is constant (17) and counted.
/// </summary>
public sealed class Logged(string id, Probe probe, Func<Logged, object?, bool>? behavior)
{
    /// <summary>The identifier.</summary>
    public string Id { get; } = id;

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        string entry = Id + "~" + ((obj as Logged)?.Id ?? "?");
        probe.Stacks.Add(Probe.Frames());
        bool answer;
        try
        {
            answer = behavior is null ? ReferenceEquals(this, obj) : behavior(this, obj);
        }
        catch (Exception exception)
        {
            probe.Log.Add(entry + "!" + exception.Message);
            throw;
        }

        probe.Log.Add(entry + "=" + (answer ? "T" : "F"));
        return answer;
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        probe.HashCalls++;
        return 17;
    }
}

/// <summary>The state of one scenario.</summary>
public sealed class Probe
{
    /// <summary>The user-call log.</summary>
    public List<string> Log { get; } = [];

    /// <summary>The engine frames of each call.</summary>
    public List<string> Stacks { get; } = [];

    /// <summary>The results of the re-entrant operations.</summary>
    public List<string> Inner { get; } = [];

    /// <summary>The shared call counter of the behaviors.</summary>
    public int Calls;

    /// <summary>The number of GetHashCode calls.</summary>
    public int HashCalls;

    /// <summary>The engine frames of the current call, innermost first, up to the first rule.</summary>
    /// <returns>The frames joined by <c>&lt;</c>.</returns>
    public static string Frames()
    {
        var frames = new List<string>();
        foreach (StackFrame frame in new StackTrace(2, false).GetFrames())
        {
            MethodBase? method = frame.GetMethod();
            if (method?.DeclaringType?.Namespace?.StartsWith("Utils", StringComparison.Ordinal) != true) continue;
            frames.Add(method.Name);
            if (frames.Count >= 24 || method.Name.EndsWith("Elements", StringComparison.Ordinal) || method.Name.StartsWith("Addition", StringComparison.Ordinal) || method.Name.StartsWith("Substraction", StringComparison.Ordinal)) break;
        }

        return string.Join("<", frames);
    }
}

/// <summary>
/// The 171 user-call scenarios of mission DUAL (§29.14.2 of <c>docs/expressions/SimplifierFlatten.md</c>), rebuilt for mission OCE
/// from the recorded output format: 15 behaviors of a constant's <c>Equals</c> over 8 chain shapes (5 for the re-entrant
/// behaviors), a mixed chain, the P16 negated addition and the public comparer. Usage: <c>OceCallProbe &lt;output prefix&gt;</c>;
/// writes <c>.txt</c> (calls, re-entrant results, trees, values), <c>.stacks.txt</c> (engine frames per call) and
/// <c>.extra.tsv</c> (call, hash and counter totals). With <c>OCE_EQ_VARIANT</c> set, an engine without that variant is refused.
/// </summary>
public static class Program
{
    /// <summary>The allow-listed <see cref="Math.Truncate(double)"/>, the inert carrier of an opaque value.</summary>
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary>Builds the inert carrier <c>Truncate((value as double?) ?? 1)</c>, the value declared as <see cref="object"/>.</summary>
    /// <param name="value">The opaque value.</param>
    /// <returns>The carrier.</returns>
    private static Expression Carrier(object value)
        => Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, typeof(object)), typeof(double?)), Expression.Constant(1.0)));

    /// <summary>Builds the term <c>coefficient * carrier(value)</c>.</summary>
    /// <param name="coefficient">The coefficient.</param>
    /// <param name="value">The opaque value.</param>
    /// <returns>The term.</returns>
    private static Expression Term(double coefficient, object value) => Expression.Multiply(Expression.Constant(coefficient), Carrier(value));

    /// <summary>Folds <paramref name="items"/> into a left-associated chain.</summary>
    /// <param name="items">The items.</param>
    /// <param name="operation">The binary factory.</param>
    /// <returns>The chain.</returns>
    private static Expression LeftChain(IReadOnlyList<Expression> items, Func<Expression, Expression, BinaryExpression> operation)
    {
        Expression accumulator = items[0];
        for (int i = 1; i < items.Count; i++) accumulator = operation(accumulator, items[i]);
        return accumulator;
    }

    /// <summary>A chain of carrier terms with coefficients 2, 3, …; with <paramref name="firstSortsLast"/>, the first coefficient is 100.</summary>
    /// <param name="n">The number of terms.</param>
    /// <param name="firstSortsLast">Whether the first term sorts last.</param>
    /// <param name="make">Creates the value of term <c>i</c>.</param>
    /// <param name="operation">The chain operator.</param>
    /// <returns>The chain.</returns>
    private static Expression OpaqueChain(int n, bool firstSortsLast, Func<int, object> make, Func<Expression, Expression, BinaryExpression> operation)
        => LeftChain(Enumerable.Range(0, n).Select(i => Term(firstSortsLast && i == 0 ? 100 : i + 2, make(i))).ToArray(), operation);

    /// <summary>The subtraction chain <c>100*T(first) - 3*T(second) - 4*x2 - …</c> of the P15 tests.</summary>
    /// <param name="n">The number of terms.</param>
    /// <param name="first">The value of the first term.</param>
    /// <param name="second">The value of the second term, or <see langword="null"/> for <c>x1 * 3</c>.</param>
    /// <returns>The chain and its parameters.</returns>
    private static (Expression Chain, ParameterExpression[] Parameters) MixedChain(int n, object first, object? second)
    {
        ParameterExpression[] xs = Enumerable.Range(0, n).Select(i => Expression.Parameter(typeof(double), "x" + i)).ToArray();
        Expression[] terms = xs.Select((x, i) => i % 2 == 0
            ? (Expression)Expression.Multiply(Expression.Constant((double)(i + 2)), x)
            : Expression.Multiply(x, Expression.Constant((double)(i + 2)))).ToArray();
        terms[0] = Term(100, first);
        if (second is not null) terms[1] = Term(3, second);
        return (LeftChain(terms, Expression.Subtract), xs);
    }

    /// <summary>The P16 negated addition <c>-(3*T(negated)) + (100*T(v0) - 3*T(v1) - …)</c>.</summary>
    /// <param name="negated">The value of the negated term.</param>
    /// <param name="values">The values of the chain.</param>
    /// <returns>The expression.</returns>
    private static Expression NegatedAddition(object negated, object[] values)
        => Expression.Add(Expression.Negate(Term(3, negated)), LeftChain(values.Select((v, i) => Term(i == 0 ? 100 : i + 2, v)).ToArray(), Expression.Subtract));

    /// <summary>
    /// The handlers of the named behaviors (AGENTS.md: a selector of more than ten cases is a dictionary of handlers). A handler
    /// receives the scenario state, the receiver and the argument of the call, and returns the answer of <c>Equals</c>.
    /// </summary>
    private static readonly Dictionary<string, Func<Probe, Logged, object?, bool>> Behaviors = new(StringComparer.Ordinal)
    {
        ["reference"] = ReferenceBehavior,
        ["asymmetric"] = AsymmetricBehavior,
        ["nontransitive"] = NonTransitiveBehavior,
        ["countdependent"] = CountDependentBehavior,
        ["receiver"] = ReceiverBehavior,
        ["throwReceiver3"] = ThrowReceiver3Behavior,
        ["reentrantSimplify"] = ReentrantSimplifyBehavior,
        ["reentrantSimplifyPlain"] = ReentrantSimplifyPlainBehavior,
        ["reentrantCompare"] = ReentrantCompareBehavior,
    };

    /// <summary>The prefix of the behaviors that throw at the k-th call of the scenario (<c>throwAt1</c>, <c>throwAt40</c>, …).</summary>
    private const string ThrowAtPrefix = "throwAt";

    /// <summary>The behavior of the constants' <c>Equals</c> in one scenario.</summary>
    /// <param name="name">The behavior name.</param>
    /// <param name="probe">The scenario state (log, counter, re-entrant results).</param>
    /// <returns>The behavior.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The name is not a behavior.</exception>
    private static Func<Logged, object?, bool> Behavior(string name, Probe probe)
    {
        if (Behaviors.TryGetValue(name, out Func<Probe, Logged, object?, bool>? handler)) return (self, other) => handler(probe, self, other);
        if (name.StartsWith(ThrowAtPrefix, StringComparison.Ordinal))
        {
            int at = int.Parse(name[ThrowAtPrefix.Length..], CultureInfo.InvariantCulture);
            return (self, other) => ThrowAtBehavior(probe, self, other, at);
        }

        throw new ArgumentOutOfRangeException(nameof(name));
    }

    /// <summary>Reference identity.</summary>
    /// <param name="probe">The scenario state.</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>Whether both are the same object.</returns>
    private static bool ReferenceBehavior(Probe probe, Logged self, object? other) => ReferenceEquals(self, other);

    /// <summary>Asymmetric: the receiver is equal to every value whose identifier sorts after its own.</summary>
    /// <param name="probe">The scenario state.</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>The answer.</returns>
    private static bool AsymmetricBehavior(Probe probe, Logged self, object? other) => other is Logged o && string.CompareOrdinal(self.Id, o.Id) < 0;

    /// <summary>Not transitive: equal when the last characters of the identifiers differ by one.</summary>
    /// <param name="probe">The scenario state.</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>The answer.</returns>
    private static bool NonTransitiveBehavior(Probe probe, Logged self, object? other) => other is Logged o && Math.Abs(self.Id[^1] - o.Id[^1]) == 1;

    /// <summary>Depends on the number of calls of the scenario: every second call answers <see langword="true"/>.</summary>
    /// <param name="probe">The scenario state (its counter is incremented).</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>The answer.</returns>
    private static bool CountDependentBehavior(Probe probe, Logged self, object? other) => ++probe.Calls % 2 == 0;

    /// <summary>Depends on the receiver only: a receiver whose identifier ends with <c>0</c> is equal to everything.</summary>
    /// <param name="probe">The scenario state.</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>The answer.</returns>
    private static bool ReceiverBehavior(Probe probe, Logged self, object? other) => self.Id.EndsWith('0');

    /// <summary>Throws when the receiver's identifier ends with <c>3</c>; reference identity otherwise.</summary>
    /// <param name="probe">The scenario state.</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="ProbeException">The receiver ends with <c>3</c>.</exception>
    private static bool ThrowReceiver3Behavior(Probe probe, Logged self, object? other)
        => self.Id.EndsWith('3') ? throw new ProbeException(self.Id + "~" + (other as Logged)?.Id) : ReferenceEquals(self, other);

    /// <summary>Simplifies, from the user call, a three-term chain of logged constants (reference identity), records the length of the result.</summary>
    /// <param name="probe">The scenario state (its re-entrant results).</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>Reference identity.</returns>
    private static bool ReentrantSimplifyBehavior(Probe probe, Logged self, object? other)
    {
        probe.Inner.Add(new ExpressionSimplifier().Simplify(OpaqueChain(3, false, j => new Logged(self.Id + "n" + j, probe, null), Expression.Subtract)).ToString().Length.ToString(CultureInfo.InvariantCulture));
        return ReferenceEquals(self, other);
    }

    /// <summary>Simplifies, from the user call, a plain four-term chain, records the result.</summary>
    /// <param name="probe">The scenario state (its re-entrant results).</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>Reference identity.</returns>
    private static bool ReentrantSimplifyPlainBehavior(Probe probe, Logged self, object? other)
    {
        ParameterExpression[] ys = Enumerable.Range(0, 4).Select(i => Expression.Parameter(typeof(double), "y" + i)).ToArray();
        probe.Inner.Add(new ExpressionSimplifier().Simplify(LeftChain(ys.Select((y, i) => (Expression)Expression.Multiply(Expression.Constant(i + 2.0), y)).ToArray(), Expression.Subtract)).ToString());
        return ReferenceEquals(self, other);
    }

    /// <summary>Compares, from the user call, two mixed chains with the public comparer, records the answer.</summary>
    /// <param name="probe">The scenario state (its re-entrant results).</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <returns>Reference identity.</returns>
    private static bool ReentrantCompareBehavior(Probe probe, Logged self, object? other)
    {
        probe.Inner.Add(ExpressionComparer.Default.Equals(MixedChain(4, new object(), null).Chain, MixedChain(4, new object(), null).Chain).ToString());
        return ReferenceEquals(self, other);
    }

    /// <summary>Throws at the <paramref name="at"/>-th call of the scenario; reference identity otherwise.</summary>
    /// <param name="probe">The scenario state (its counter is incremented).</param>
    /// <param name="self">The receiver.</param>
    /// <param name="other">The argument.</param>
    /// <param name="at">The 1-based call that throws.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="ProbeException">The call is the <paramref name="at"/>-th.</exception>
    private static bool ThrowAtBehavior(Probe probe, Logged self, object? other, int at)
    {
        if (++probe.Calls == at) throw new ProbeException(self.Id + "~" + (other as Logged)?.Id + "#" + at);
        return ReferenceEquals(self, other);
    }

    /// <summary>Compiles and evaluates <paramref name="expression"/> with <c>x_i = i - 0.5</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="parameters">Its parameters.</param>
    /// <returns>The value as text.</returns>
    private static string Evaluate(Expression expression, ParameterExpression[] parameters)
    {
        Delegate compiled = Expression.Lambda(Expression.Convert(expression, typeof(object)), parameters).Compile();
        object?[] arguments = parameters.Select((_, i) => (object?)(i - 0.5)).ToArray();
        return Convert.ToString(compiled.DynamicInvoke(arguments), CultureInfo.InvariantCulture) ?? "null";
    }

    /// <summary>Unwraps the reflective invocation layers of an exception.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The innermost exception.</returns>
    private static Exception Innermost(Exception exception)
    {
        while (exception.InnerException is not null) exception = exception.InnerException;
        return exception;
    }

    /// <summary>Runs the scenarios.</summary>
    /// <param name="args">The output prefix.</param>
    /// <returns>0, or 2 when a requested variant is not available.</returns>
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string output = args[0];
        if (!OceProbes.VariantCheck.Resolve(out string variantLabel))
        {
            Console.Error.WriteLine(variantLabel);
            return OceProbes.VariantCheck.Refused;
        }

        Console.WriteLine(variantLabel);
        Type? variant = typeof(ExpressionComparer).Assembly.GetType("Utils.Expressions.OceAuditVariant");
        var text = new StringBuilder();
        var stacks = new StringBuilder();
        var extra = new StringBuilder();
        string[] behaviors = ["reference", "asymmetric", "nontransitive", "countdependent", "receiver", "throwAt1", "throwAt2", "throwAt5", "throwAt17", "throwAt40", "throwAt100", "throwReceiver3", "reentrantSimplify", "reentrantSimplifyPlain", "reentrantCompare"];
        (int N, bool Last, bool Add)[] chains = [(4, false, false), (6, false, false), (6, true, false), (7, true, false), (8, true, false), (8, false, false), (8, false, true), (6, true, true)];
        (int N, bool Last, bool Add)[] reentrantChains = [(4, false, false), (6, false, false), (6, true, false), (7, true, false), (6, true, true)];
        foreach (string behavior in behaviors)
        {
            var scenarios = new List<(string Header, Func<Probe, (Expression? Source, ParameterExpression[] Parameters, Func<object> Run)>)>();
            foreach ((int n, bool last, bool add) in behavior.StartsWith("reentrant", StringComparison.Ordinal) ? reentrantChains : chains)
            {
                scenarios.Add(($"chain n={n} last={(last ? "True" : "False")} {(add ? "add" : "sub")} {behavior}", probe =>
                {
                    Func<Logged, object?, bool> b = Behavior(behavior, probe);
                    Expression source = OpaqueChain(n, last, i => new Logged("d" + i, probe, b), add ? Expression.Add : Expression.Subtract);
                    return (source, [], () => new ExpressionSimplifier().Simplify(source));
                }));
            }

            scenarios.Add(($"mixed n=10 {behavior}", probe =>
            {
                Func<Logged, object?, bool> b = Behavior(behavior, probe);
                (Expression source, ParameterExpression[] xs) = MixedChain(10, new Logged("m0", probe, b), new Logged("m1", probe, b));
                return (source, xs, () => new ExpressionSimplifier().Simplify(source));
            }));
            foreach (int n in new[] { 3, 5 })
            {
                scenarios.Add(($"negatedAddition n={n} {behavior}", probe =>
                {
                    Func<Logged, object?, bool> b = Behavior(behavior, probe);
                    Expression source = NegatedAddition(new Logged("m", probe, b), Enumerable.Range(0, n).Select(i => (object)new Logged("c" + i, probe, b)).ToArray());
                    return (source, [], () => new ExpressionSimplifier().Simplify(source));
                }));
            }

            scenarios.Add(($"publicComparer n=7 {behavior}", probe =>
            {
                Func<Logged, object?, bool> b = Behavior(behavior, probe);
                Expression left = OpaqueChain(7, true, i => new Logged("a" + i, probe, b), Expression.Subtract);
                Expression right = OpaqueChain(7, true, i => new Logged("b" + i, probe, b), Expression.Subtract);
                return (left, [], () => ExpressionComparer.Default.Equals(left, right));
            }));

            foreach ((string header, var make) in scenarios)
            {
                var probe = new Probe();
                (Expression? source, ParameterExpression[] parameters, Func<object> run) = make(probe);
                string result;
                string value;
                long userCodeBefore = ProbeInternals.UserCodeInvocationCount();
                long memoBefore = ProbeInternals.MemoHits(variant);
                var watch = Stopwatch.StartNew();
                try
                {
                    object produced = run();
                    if (produced is Expression expression)
                    {
                        result = expression.ToString();
                        value = Evaluate(expression, parameters) + " (source " + Evaluate(source!, parameters) + ")";
                    }
                    else
                    {
                        result = produced.ToString()!;
                        value = result + " (source " + Evaluate(source!, parameters) + ")";
                    }
                }
                catch (Exception exception)
                {
                    Exception inner = Innermost(exception);
                    result = "!" + inner.GetType().Name + ": " + inner.Message;
                    value = "-";
                }

                watch.Stop();
                text.Append("## ").Append(header).Append('\n');
                text.Append("calls=").Append(probe.Log.Count).Append(" inner=").Append(probe.Inner.Count).Append('\n');
                text.Append("log=").Append(string.Join(" ", probe.Log)).Append('\n');
                text.Append("inner=").Append(string.Join(" | ", probe.Inner)).Append('\n');
                text.Append("result=").Append(result).Append('\n');
                text.Append("value=").Append(value).Append('\n');
                stacks.Append("## ").Append(header).Append('\n');
                foreach (string stack in probe.Stacks) stacks.Append(stack).Append('\n');
                extra.Append(header).Append('\t').Append(probe.Log.Count).Append('\t').Append(probe.HashCalls).Append('\t')
                    .Append(ProbeInternals.UserCodeInvocationCount() - userCodeBefore).Append('\t').Append(ProbeInternals.MemoHits(variant) - memoBefore).Append('\t').Append(watch.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        File.WriteAllText(output + ".txt", text.ToString(), new UTF8Encoding(false));
        File.WriteAllText(output + ".stacks.txt", stacks.ToString(), new UTF8Encoding(false));
        File.WriteAllText(output + ".extra.tsv", "scenario\tequalsCalls\thashCalls\tcounted\tmemoHits\tms\n" + extra, new UTF8Encoding(false));
        return 0;
    }
}

/// <summary>Reads the internal counters of the engine by reflection (the probe is not a friend assembly).</summary>
internal static class ProbeInternals
{
    /// <summary>The internal <c>ExpressionComparer.UserCodeInvocationCount</c> property, or <see langword="null"/> when absent.</summary>
    private static readonly PropertyInfo? UserCodeCounter = typeof(ExpressionComparer).GetProperty("UserCodeInvocationCount", BindingFlags.Static | BindingFlags.NonPublic);

    /// <summary>The comparer's count of calls into user Equals/GetHashCode on this thread, or -1 when unavailable.</summary>
    /// <returns>The count.</returns>
    public static long UserCodeInvocationCount() => UserCodeCounter is null ? -1 : (long)UserCodeCounter.GetValue(null)!;

    /// <summary>The answers served by the memo of variant A on this thread, or 0 without the switch.</summary>
    /// <param name="variant">The switch type of the experimental branch, or <see langword="null"/>.</param>
    /// <returns>The count.</returns>
    public static long MemoHits(Type? variant) => variant is null ? 0 : (long)variant.GetField("MemoHits", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
}
