using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

namespace AdvProbe;

/// <summary>The shared log of the user calls of one scenario.</summary>
public static class Log
{
    /// <summary>The entries.</summary>
    public static readonly List<string> Entries = [];

    /// <summary>The number of calls made so far.</summary>
    public static int Calls;

    /// <summary>A mutable ambient state read by some equalities.</summary>
    public static bool Flag;

    /// <summary>Adds an entry.</summary>
    public static void Add(string entry) => Entries.Add(entry);
}

/// <summary>Base of the instrumented values: an identifier and a behavior.</summary>
public class Probe(string id, string behavior)
{
    /// <summary>The identifier.</summary>
    public string Id { get; } = id;

    /// <summary>The behavior.</summary>
    public string Behavior { get; } = behavior;

    /// <summary>A readonly numeric field (value of the measurement).</summary>
    public readonly double Value = id.Length > 1 && char.IsDigit(id[^1]) ? id[^1] - '0' + 1 : 1;

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        int call = ++Log.Calls;
        string other = (obj as Probe)?.Id ?? "?";
        bool answer;
        try
        {
            answer = EqualityHandlers.TryGetValue(Behavior, out Func<Probe, object?, int, string, bool>? handler)
                ? handler(this, obj, call, other)
                : ReferenceEquals(this, obj);
        }
        catch (Exception exception)
        {
            Log.Add("E " + Id + "~" + other + "!" + exception.GetType().Name);
            throw;
        }

        Log.Add("E " + Id + "~" + other + "=" + (answer ? "T" : "F"));
        return answer;
    }

    /// <summary>
    /// The handlers of the equality behaviors (AGENTS.md: a selector of more than ten cases is a dictionary of handlers). A handler
    /// receives the receiver, the argument, the 1-based number of the call in the scenario and the argument's identifier; a behavior
    /// without a handler is reference identity.
    /// </summary>
    private static readonly Dictionary<string, Func<Probe, object?, int, string, bool>> EqualityHandlers = new(StringComparer.Ordinal)
    {
        ["reference"] = ReferenceEquality,
        ["value"] = ValueEquality,
        ["asymmetric"] = AsymmetricEquality,
        ["nonreflexive"] = NonReflexiveEquality,
        ["nontransitive"] = NonTransitiveEquality,
        ["countdependent"] = CountDependentEquality,
        ["receiver"] = ReceiverEquality,
        ["mutable"] = MutableEquality,
        ["throws"] = ThrowingEquality,
        ["reentrantCompare"] = ReentrantCompareEquality,
        ["reentrantSimplify"] = ReentrantSimplifyEquality,
        ["business"] = BusinessEquality,
        ["hashUnstable"] = PlainValueEquality,
        ["hashInconsistent"] = PlainValueEquality,
        ["hashThrows"] = PlainValueEquality,
    };

    /// <summary>Reference identity.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool ReferenceEquality(Probe self, object? obj, int call, string other) => ReferenceEquals(self, obj);

    /// <summary>Value equality of the same runtime type.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool ValueEquality(Probe self, object? obj, int call, string other) => obj is Probe p && p.Value == self.Value && p.GetType() == self.GetType();

    /// <summary>Asymmetric: equal to every value whose identifier sorts after the receiver's.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool AsymmetricEquality(Probe self, object? obj, int call, string other) => obj is Probe p && string.CompareOrdinal(self.Id, p.Id) < 0;

    /// <summary>Not reflexive: never equal to itself, equal by value otherwise.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool NonReflexiveEquality(Probe self, object? obj, int call, string other) => !ReferenceEquals(self, obj) && obj is Probe p && p.Value == self.Value;

    /// <summary>Not transitive: equal when the values differ by at most one.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool NonTransitiveEquality(Probe self, object? obj, int call, string other) => obj is Probe p && Math.Abs(self.Value - p.Value) <= 1;

    /// <summary>Depends on the number of calls: every second call answers <see langword="true"/>.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool CountDependentEquality(Probe self, object? obj, int call, string other) => call % 2 == 0;

    /// <summary>Depends on the receiver only: a receiver whose identifier ends with <c>0</c> is equal to everything.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool ReceiverEquality(Probe self, object? obj, int call, string other) => self.Id.EndsWith('0');

    /// <summary>Depends on a mutable state: the first call answers <see langword="true"/> and flips the state, the next ones are reference identity.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool MutableEquality(Probe self, object? obj, int call, string other) => Log.Flag ? ReferenceEquals(self, obj) : (Log.Flag = true);

    /// <summary>Throws.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>Never returns.</returns>
    /// <exception cref="InvalidOperationException">Always.</exception>
    private static bool ThrowingEquality(Probe self, object? obj, int call, string other) => throw new InvalidOperationException("Equals " + self.Id + "~" + other);

    /// <summary>Re-enters the public comparer, then answers <see langword="false"/>.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns><see langword="false"/>.</returns>
    private static bool ReentrantCompareEquality(Probe self, object? obj, int call, string other) => self.Reenter(compare: true);

    /// <summary>Re-enters the public simplifier, then answers <see langword="false"/>.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns><see langword="false"/>.</returns>
    private static bool ReentrantSimplifyEquality(Probe self, object? obj, int call, string other) => self.Reenter(compare: false);

    /// <summary>A business equality: equal when the identifiers share their first character, whatever the values.</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool BusinessEquality(Probe self, object? obj, int call, string other) => obj is Probe p && p.Id[0] == self.Id[0];

    /// <summary>Value equality of any runtime type (the hash behaviors pair it with an unstable, inconsistent or throwing hash).</summary>
    /// <param name="self">The receiver.</param>
    /// <param name="obj">The argument.</param>
    /// <param name="call">The number of the call.</param>
    /// <param name="other">The argument's identifier.</param>
    /// <returns>The answer.</returns>
    private static bool PlainValueEquality(Probe self, object? obj, int call, string other) => obj is Probe p && p.Value == self.Value;

    /// <summary>Re-enters the engine from a user call.</summary>
    /// <param name="compare">Whether to call the public comparer (otherwise the public simplifier).</param>
    /// <returns><see langword="false"/>.</returns>
    private bool Reenter(bool compare)
    {
        ParameterExpression y = Expression.Parameter(typeof(double), "y");
        Expression inner = Expression.Subtract(Expression.Multiply(Expression.Constant(2.0), y), Expression.Multiply(Expression.Constant(2.0), y));
        Log.Add(compare ? "R cmp=" + ExpressionComparer.Default.Equals(inner, Expression.Constant(0.0)) : "R simp=" + new ExpressionSimplifier().Simplify(inner));
        return false;
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        Log.Add("H " + Id);
        return Behavior switch
        {
            "hashUnstable" => ++Log.Calls,
            "hashInconsistent" => RuntimeHelpers.GetHashCode(this),
            "hashThrows" => throw new InvalidOperationException("hash " + Id),
            _ => (int)Value,
        };
    }

    /// <inheritdoc/>
    public override string ToString() => Id;
}

/// <summary>A derived value: inherits the equality of <see cref="Probe"/>.</summary>
public sealed class DerivedProbe(string id, string behavior) : Probe(id, behavior);

/// <summary>Typed equality only: <c>Equals(object)</c> is the one of <see cref="object"/>.</summary>
public sealed class TypedOnly(string id) : IEquatable<TypedOnly>
{
    /// <summary>The identifier.</summary>
    public string Id { get; } = id;

    /// <inheritdoc/>
    public bool Equals(TypedOnly? other)
    {
        Log.Add("T " + Id + "~" + other?.Id);
        return other is not null;
    }
}

/// <summary>Hides <c>Equals</c> with <see langword="new"/>: the virtual one is the one of <see cref="object"/>.</summary>
public sealed class Hiding(string id)
{
    /// <summary>The identifier.</summary>
    public string Id { get; } = id;

    /// <summary>A hiding method.</summary>
    public new bool Equals(object? obj)
    {
        Log.Add("N " + Id);
        return true;
    }
}

/// <summary>A structure holding a user reference: the inherited <see cref="ValueType.Equals(object?)"/> calls the field's Equals.</summary>
public readonly struct Holder(Probe inner)
{
    /// <summary>The user reference.</summary>
    public readonly Probe Inner = inner;
}

/// <summary>A convertible value whose conversion is logged.</summary>
public sealed class Convertible(string id, double value) : IConvertible
{
    /// <summary>Logs a conversion and returns the value.</summary>
    /// <param name="what">The target of the conversion.</param>
    /// <returns>The value.</returns>
    private double Logged(string what) { Log.Add("C " + id + "." + what); return value; }
    /// <inheritdoc/>
    public TypeCode GetTypeCode() => TypeCode.Object;
    /// <inheritdoc/>
    public bool ToBoolean(IFormatProvider? provider) => Logged("bool") != 0;
    /// <inheritdoc/>
    public byte ToByte(IFormatProvider? provider) => (byte)Logged("byte");
    /// <inheritdoc/>
    public char ToChar(IFormatProvider? provider) => (char)Logged("char");
    /// <inheritdoc/>
    public DateTime ToDateTime(IFormatProvider? provider) => throw new InvalidCastException();
    /// <inheritdoc/>
    public decimal ToDecimal(IFormatProvider? provider) => (decimal)Logged("decimal");
    /// <inheritdoc/>
    public double ToDouble(IFormatProvider? provider) => Logged("double");
    /// <inheritdoc/>
    public short ToInt16(IFormatProvider? provider) => (short)Logged("short");
    /// <inheritdoc/>
    public int ToInt32(IFormatProvider? provider) => (int)Logged("int");
    /// <inheritdoc/>
    public long ToInt64(IFormatProvider? provider) => (long)Logged("long");
    /// <inheritdoc/>
    public sbyte ToSByte(IFormatProvider? provider) => (sbyte)Logged("sbyte");
    /// <inheritdoc/>
    public float ToSingle(IFormatProvider? provider) => (float)Logged("float");
    /// <inheritdoc/>
    public string ToString(IFormatProvider? provider) => id;
    /// <inheritdoc/>
    public object ToType(Type conversionType, IFormatProvider? provider) => Convert.ChangeType(Logged("type"), conversionType, provider);
    /// <inheritdoc/>
    public ushort ToUInt16(IFormatProvider? provider) => (ushort)Logged("ushort");
    /// <inheritdoc/>
    public uint ToUInt32(IFormatProvider? provider) => (uint)Logged("uint");
    /// <inheritdoc/>
    public ulong ToUInt64(IFormatProvider? provider) => (ulong)Logged("ulong");
    /// <inheritdoc/>
    public override bool Equals(object? obj) { Log.Add("E " + id); return ReferenceEquals(this, obj); }
    /// <inheritdoc/>
    public override int GetHashCode() { Log.Add("H " + id); return 1; }
    /// <inheritdoc/>
    public override string ToString() => id;
}

/// <summary>
/// The adversarial values of mission OCE (phase D, <c>docs/expressions/OpaqueConstantEqualityArchitecture.md</c> §5): for each
/// behavior of a constant's <c>Equals</c>/<c>GetHashCode</c> and each kind of value, the simplification, its user calls, the values
/// of the source and the result, the public equality and hash of two trees, a hash set and the reflexivity on a structural copy.
/// </summary>
public static class Program
{
    /// <summary>The allow-listed <see cref="Math.Truncate(double)"/>, the inert carrier of an opaque value.</summary>
    private static readonly MethodInfo Truncate = typeof(Math).GetMethod(nameof(Math.Truncate), [typeof(double)])!;

    /// <summary>The inert carrier of the P15 tests: <c>Truncate((value as double?) ?? 1)</c>.</summary>
    private static Expression Carrier(object value, Type? declared = null)
        => Expression.Call(Truncate, Expression.Coalesce(Expression.TypeAs(Expression.Constant(value, declared ?? typeof(object)), typeof(double?)), Expression.Constant(1.0)));

    /// <summary>A chain <c>c0*T(v0) - c1*T(v1) - ...</c> whose first term sorts last.</summary>
    private static Expression Chain(IReadOnlyList<object> values, Type? declared = null)
    {
        Expression result = Expression.Multiply(Expression.Constant(100.0), Carrier(values[0], declared));
        for (int i = 1; i < values.Count; i++) result = Expression.Subtract(result, Expression.Multiply(Expression.Constant(i + 2.0), Carrier(values[i], declared)));
        return result;
    }

    /// <summary>Compiles and evaluates a parameterless expression.</summary>
    /// <param name="e">The expression.</param>
    /// <returns>The value as text, or the exception thrown.</returns>
    private static string Evaluate(Expression e)
    {
        try
        {
            object? value = Expression.Lambda<Func<object>>(Expression.Convert(e, typeof(object))).Compile()();
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null";
        }
        catch (Exception exception)
        {
            return "throws " + exception.GetType().Name;
        }
    }

    /// <summary>Runs an action and formats its result or its innermost exception.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The outcome as text.</returns>
    private static string Outcome(Func<object> action)
    {
        try
        {
            object result = action();
            return result is Expression e ? e.ToString() : Convert.ToString(result, CultureInfo.InvariantCulture)!;
        }
        catch (Exception exception)
        {
            while (exception.InnerException is not null) exception = exception.InnerException;
            return "!" + exception.GetType().Name + ": " + exception.Message;
        }
    }

    /// <summary>Builds a collectible type overriding Equals (returns true) and GetHashCode (returns 3).</summary>
    private static (object A, object B, WeakReference Type) Collectible()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("OceCollectible"), AssemblyBuilderAccess.RunAndCollect);
        TypeBuilder type = assembly.DefineDynamicModule("m").DefineType("Collected", TypeAttributes.Public | TypeAttributes.Sealed);
        MethodBuilder equals = type.DefineMethod("Equals", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, typeof(bool), [typeof(object)]);
        ILGenerator il = equals.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        MethodBuilder hash = type.DefineMethod("GetHashCode", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, typeof(int), Type.EmptyTypes);
        il = hash.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_3);
        il.Emit(OpCodes.Ret);
        Type created = type.CreateType();
        return (Activator.CreateInstance(created)!, Activator.CreateInstance(created)!, new WeakReference(created));
    }

    /// <summary>Runs the adversarial scenarios. Usage: <c>OceAdversarialProbe &lt;output file&gt;</c>.</summary>
    /// <param name="args">The output file.</param>
    /// <returns>0, or 2 when a requested variant is not available.</returns>
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (!OceProbes.VariantCheck.Resolve(out string variantLabel))
        {
            Console.Error.WriteLine(variantLabel);
            return OceProbes.VariantCheck.Refused;
        }

        Console.WriteLine(variantLabel);

        var output = new StringBuilder();
        string[] behaviors = ["reference", "value", "asymmetric", "nonreflexive", "nontransitive", "countdependent", "receiver", "mutable", "throws", "hashUnstable", "hashInconsistent", "hashThrows", "reentrantCompare", "reentrantSimplify", "business"];
        foreach (string behavior in behaviors)
        {
            object[] Values(string prefix, bool derived = false) =>
                Enumerable.Range(0, 4).Select(i => derived ? (object)new DerivedProbe(prefix + i, behavior) : new Probe(prefix + i, behavior)).ToArray();
            Scenario(output, behavior + " distinct", () => Chain(Values("a")), () => Chain(Values("b")));
            object shared = new Probe("s0", behavior);
            Scenario(output, behavior + " shared", () => Chain([shared, shared, new Probe("s1", behavior), shared]), () => Chain([shared, shared, new Probe("s1", behavior), shared]));
        }

        Scenario(output, "inherited distinct", () => Chain(Enumerable.Range(0, 4).Select(i => (object)new DerivedProbe("a" + i, "value")).ToArray()), () => Chain(Enumerable.Range(0, 4).Select(i => (object)new DerivedProbe("b" + i, "value")).ToArray()));
        Scenario(output, "typedOnly", () => Chain(Enumerable.Range(0, 4).Select(i => (object)new TypedOnly("a" + i)).ToArray()), () => Chain(Enumerable.Range(0, 4).Select(i => (object)new TypedOnly("b" + i)).ToArray()));
        Scenario(output, "hiding", () => Chain(Enumerable.Range(0, 4).Select(i => (object)new Hiding("a" + i)).ToArray()), () => Chain(Enumerable.Range(0, 4).Select(i => (object)new Hiding("b" + i)).ToArray()));
        Scenario(output, "struct holding user reference", () => Chain(Enumerable.Range(0, 4).Select(i => (object)new Holder(new Probe("a" + i, "value"))).ToArray()), () => Chain(Enumerable.Range(0, 4).Select(i => (object)new Holder(new Probe("b" + i, "value"))).ToArray()));
        Scenario(output, "boxed int (fresh boxes)", () => Chain([(object)5, (object)5, (object)5, (object)7]), () => Chain([(object)5, (object)5, (object)5, (object)7]));
        Scenario(output, "boxed decimal (fresh boxes)", () => Chain([(object)5m, (object)5m, (object)5m, (object)7m]), () => Chain([(object)5m, (object)5m, (object)5m, (object)7m]));
        Scenario(output, "boxed DateTime (fresh boxes)", () => Chain([(object)DateTime.UnixEpoch, (object)DateTime.UnixEpoch, (object)DateTime.UnixEpoch, (object)DateTime.MinValue]), () => Chain([(object)DateTime.UnixEpoch, (object)DateTime.UnixEpoch, (object)DateTime.UnixEpoch, (object)DateTime.MinValue]));
        Scenario(output, "string", () => Chain(["a", "a", "b", "a"]), () => Chain(["a", "a", "b", "a"]));
        Scenario(output, "BigInteger (INumber)", () => Chain([(object)new System.Numerics.BigInteger(5), (object)new System.Numerics.BigInteger(5), (object)new System.Numerics.BigInteger(5), (object)new System.Numerics.BigInteger(7)]), () => Chain([(object)new System.Numerics.BigInteger(5), (object)new System.Numerics.BigInteger(5), (object)new System.Numerics.BigInteger(5), (object)new System.Numerics.BigInteger(7)]));
        Scenario(output, "convertible in numeric rule", () => Expression.Multiply(Expression.Parameter(typeof(double), "x"), Expression.Convert(Expression.Constant(new Convertible("k1", 1), typeof(object)), typeof(double), typeof(Convert).GetMethod(nameof(Convert.ToDouble), [typeof(object)]))), () => Expression.Constant(0.0));
        Scenario(output, "convertible constant", () => Chain([new Convertible("k0", 1), new Convertible("k1", 1), new Convertible("k2", 0), new Convertible("k0b", 1)]), () => Chain([new Convertible("k0", 1), new Convertible("k1", 1)]));
        {
            (object a, object b, WeakReference type) = Collectible();
            Scenario(output, "collectible equal-to-all", () => Chain([a, b, a, b]), () => Chain([b, a, b, a]));
            a = b = null!;
            for (int i = 0; i < 5 && type.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            output.Append("collectible type alive after collection: ").Append(type.IsAlive).Append('\n');
        }

        File.WriteAllText(args[0], output.ToString(), new UTF8Encoding(false));
        return 0;
    }

    /// <summary>Runs one scenario: simplification of the first tree, public comparison and hashing of both trees, sets.</summary>
    private static void Scenario(StringBuilder output, string name, Func<Expression> first, Func<Expression> second)
    {
        Log.Entries.Clear();
        Log.Calls = 0;
        Log.Flag = false;
        Expression source = first();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Expression? simplified = null;
        string result = Outcome(() => simplified = new ExpressionSimplifier().Simplify(source));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        string simplifyLog = string.Join(" ", Log.Entries);
        int simplifyCalls = Log.Entries.Count;
        Log.Entries.Clear();
        Log.Calls = 0;
        Log.Flag = false;
        Expression other = second();
        string equals = Outcome(() => ExpressionComparer.Default.Equals(source, other));
        string equalsLog = string.Join(" ", Log.Entries);
        Log.Entries.Clear();
        string hashes = Outcome(() => ExpressionComparer.Default.GetHashCode(source) == ExpressionComparer.Default.GetHashCode(other) ? "same" : "different");
        string hashLog = string.Join(" ", Log.Entries);
        Log.Entries.Clear();
        string set = Outcome(() => new HashSet<Expression>([source, other, source], ExpressionComparer.Default).Count);
        string reflexive = Outcome(() => ExpressionComparer.Default.Equals(source, first()));
        output.Append("## ").Append(name).Append('\n');
        output.Append("simplify=").Append(result).Append('\n');
        output.Append("values=").Append(Evaluate(source)).Append(" -> ").Append(simplified is null ? "-" : Evaluate(simplified)).Append('\n');
        output.Append("simplifyCalls=").Append(simplifyCalls).Append(" alloc=").Append(allocated).Append('\n');
        output.Append("simplifyLog=").Append(simplifyLog.Length > 400 ? simplifyLog[..400] + "..." : simplifyLog).Append('\n');
        output.Append("publicEquals=").Append(equals).Append(" | ").Append(equalsLog.Length > 300 ? equalsLog[..300] + "..." : equalsLog).Append('\n');
        output.Append("publicHash=").Append(hashes).Append(" | ").Append(hashLog.Length > 200 ? hashLog[..200] + "..." : hashLog).Append('\n');
        output.Append("hashSetCount=").Append(set).Append(" reflexiveOnCopy=").Append(reflexive).Append('\n');
    }
}
