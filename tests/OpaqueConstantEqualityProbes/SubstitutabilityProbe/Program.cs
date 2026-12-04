using System.Linq.Expressions;
using System.Reflection;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

/// <summary>A measurement whose equality compares its identifier only (the example of mission OCE, phase E).</summary>
public sealed class MeasurementF
{
    /// <summary>The identifier, the only state the equality reads.</summary>
    public readonly int Id;

    /// <summary>A read-only value the equality ignores.</summary>
    public readonly double Value;

    /// <summary>A mutable value the equality ignores.</summary>
    public double Mutable;

    /// <summary>Initializes a measurement.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="value">The value.</param>
    public MeasurementF(int id, double value)
    {
        Id = id;
        Value = value;
        Mutable = value;
    }

    /// <summary>Gets the value through a getter.</summary>
    public double Prop => Value;

    /// <summary>Gets the value through a declared deterministic getter.</summary>
    public double DetProp
    {
        [Deterministic]
        get => Value;
    }

    /// <summary>Returns the value through a declared deterministic method.</summary>
    /// <returns>The value.</returns>
    [Deterministic]
    public double Get() => Value;

    /// <summary>Returns the value of <paramref name="m"/> through a declared deterministic static method.</summary>
    /// <param name="m">The measurement.</param>
    /// <returns>The value.</returns>
    [Deterministic]
    public static double S(MeasurementF m) => m.Value;

    /// <summary>Adds 10 to <see cref="Mutable"/> (a side effect) and returns 0.</summary>
    /// <param name="m">The measurement.</param>
    /// <returns>Zero.</returns>
    public static double Bump(MeasurementF m)
    {
        m.Mutable += 10;
        return 0;
    }

    /// <summary>Converts to the value (a custom conversion).</summary>
    /// <param name="m">The measurement.</param>
    public static explicit operator double(MeasurementF m) => m.Value;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is MeasurementF other && Id == other.Id;

    /// <inheritdoc/>
    public override int GetHashCode() => Id.GetHashCode();
}

/// <summary>A structure whose equality compares its identifier only.</summary>
public readonly struct MeasureS
{
    /// <summary>The identifier.</summary>
    public readonly int Id;

    /// <summary>The value the equality ignores.</summary>
    public readonly double Value;

    /// <summary>Initializes the structure.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="value">The value.</param>
    public MeasureS(int id, double value)
    {
        Id = id;
        Value = value;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is MeasureS other && Id == other.Id;

    /// <inheritdoc/>
    public override int GetHashCode() => Id;
}

/// <summary>
/// The substitutability matrix of mission OCE (phase E, <c>docs/expressions/OpaqueConstantEqualityArchitecture.md</c> §4): two
/// constants equal by a business equality but holding different values, read through seven kinds of access, in nine shapes, under
/// three policies, plus two occurrences of one mutable object and a structure (207 cases). Each line is <c>ok</c> when the simplified
/// tree evaluates as the source, <c>WRONG</c> otherwise. Also prints the public comparisons of the pair and four identities of the raw
/// structural equality (read by reflection: the probe is not a friend assembly).
/// </summary>
public static class Program
{
    /// <summary>The parameter of the shapes.</summary>
    private static readonly ParameterExpression X = Expression.Parameter(typeof(double), "x");

    /// <summary>Restores the state of the shared mutable object before each evaluation, or <see langword="null"/>.</summary>
    private static Action? Reset;

    /// <summary>Evaluates <paramref name="e"/> with <c>x = 3</c>.</summary>
    /// <param name="e">The expression.</param>
    /// <returns>The value, or the exception thrown.</returns>
    private static object? Eval(Expression e)
    {
        var lambda = Expression.Lambda(e.Type == typeof(void) ? e : Expression.Convert(e, typeof(object)), X);
        try
        {
            return lambda.Compile().DynamicInvoke(3.0);
        }
        catch (TargetInvocationException ex)
        {
            return "throws " + ex.InnerException!.GetType().Name;
        }
    }

    /// <summary>Simplifies one case and compares the values of the source and of the result.</summary>
    /// <param name="name">The case.</param>
    /// <param name="source">The source tree.</param>
    /// <param name="simplifier">The simplifier (its policy).</param>
    private static void Run(string name, Expression source, ExpressionSimplifier simplifier)
    {
        Expression result;
        try
        {
            result = simplifier.Simplify(source);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{name}: SIMPLIFY THROWS {ex.GetType().Name}");
            return;
        }

        Reset?.Invoke();
        object? a = Eval(source);
        Reset?.Invoke();
        object? b = Eval(result);
        bool same = Equals(a, b);
        Console.WriteLine($"{(same ? "ok   " : "WRONG")} {name}: {source} => {result} | {a} vs {b}");
    }

    /// <summary>Calls the internal raw structural equality of the comparer by reflection.</summary>
    /// <param name="x">The first tree.</param>
    /// <param name="y">The second tree.</param>
    /// <returns>Its answer, or <c>n/a</c> when the method is absent.</returns>
    private static string Raw(Expression x, Expression y)
    {
        MethodInfo? raw = typeof(ExpressionComparer).GetMethod("StructuralEqualsRaw", BindingFlags.Static | BindingFlags.NonPublic);
        return raw is null ? "n/a" : raw.Invoke(null, [x, y])!.ToString()!;
    }

    /// <summary>Runs the matrix, once the loaded engine is checked against the requested variant.</summary>
    /// <returns>0, or 2 when the requested variant is not the one the loaded engine runs (nothing is measured then).</returns>
    public static int Main()
    {
        if (!OceProbes.VariantCheck.Resolve(out string variantLabel))
        {
            Console.Error.WriteLine(variantLabel);
            return OceProbes.VariantCheck.Refused;
        }

        var m1 = new MeasurementF(1, 1.0);
        var m2 = new MeasurementF(1, 2.0);
        Expression c1 = Expression.Constant(m1), c2 = Expression.Constant(m2);
        Expression F(Expression c, string n) => Expression.Field(c, n);
        Expression P(Expression c, string n) => Expression.Property(c, n);
        Expression Call(Expression c) => Expression.Call(c, typeof(MeasurementF).GetMethod("Get")!);
        Expression SCall(Expression c) => Expression.Call(typeof(MeasurementF).GetMethod("S")!, c);
        Expression Conv(Expression c) => Expression.Convert(c, typeof(double));

        var s1 = new MeasureS(1, 1.0);
        var s2 = new MeasureS(1, 2.0);
        Expression k1 = Expression.Constant(s1), k2 = Expression.Constant(s2);

        var policies = new (string, ExpressionSimplifier)[]
        {
            ("default", new ExpressionSimplifier()),
            ("trust", new ExpressionSimplifier { Options = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations } }),
            ("permissive", new ExpressionSimplifier { Options = new ExpressionSimplifierOptions { TrustPolicy = ExpressionTrustPolicy.TrustDeclarations, AggressiveSimplification = true, ExceptionPreservation = ExpressionExceptionPreservation.None } }),
        };
        Console.WriteLine(variantLabel);
        Console.WriteLine("public comparer c1 == c2: " + ExpressionComparer.Default.Equals(c1, c2) + ", hash equal: " + (ExpressionComparer.Default.GetHashCode(c1) == ExpressionComparer.Default.GetHashCode(c2)));
        ParameterExpression p = Expression.Parameter(typeof(double), "p"), q = Expression.Parameter(typeof(double), "q");
        Console.WriteLine("raw x+y == y+x: " + Raw(Expression.Add(p, q), Expression.Add(q, p))
            + ", raw -0.0 == 0.0: " + Raw(Expression.Constant(-0.0), Expression.Constant(0.0))
            + ", raw 1 (int) == 1.0 (double): " + Raw(Expression.Constant(1), Expression.Constant(1.0))
            + ", raw NaN == NaN: " + Raw(Expression.Constant(double.NaN), Expression.Constant(double.NaN))
            + ", raw alpha lambdas: " + Raw(Expression.Lambda(p, p), Expression.Lambda(q, q)));
        Console.WriteLine("public comparer (c1.Value - c2.Value) == 0: " + ExpressionComparer.Default.Equals(Expression.Subtract(F(c1, "Value"), F(c2, "Value")), Expression.Constant(0.0)));
        Console.WriteLine("public comparer c1.Value == c2.Value: " + ExpressionComparer.Default.Equals(F(c1, "Value"), F(c2, "Value")));
        foreach (var (pname, s) in policies)
        {
            Console.WriteLine("== " + pname);
            foreach (var (label, acc) in new (string, Func<Expression, Expression>)[]
            {
                ("readonly field", c => F(c, "Value")),
                ("mutable field", c => F(c, "Mutable")),
                ("property", c => P(c, "Prop")),
                ("det property", c => P(c, "DetProp")),
                ("det call", Call),
                ("det static call", SCall),
                ("custom conversion", Conv),
            })
            {
                Expression a1 = acc(c1), a2 = acc(c2);
                Run($"{label} diff", Expression.Subtract(a1, a2), s);
                Run($"{label} quot", Expression.Divide(a1, a2), s);
                Run($"{label} sum", Expression.Add(a1, a2), s);
                Run($"{label} cancel", Expression.Subtract(Expression.Add(X, a1), a2), s);
                Run($"{label} factor", Expression.Add(Expression.Multiply(X, a1), Expression.Multiply(X, a2)), s);
                Run($"{label} factor2", Expression.Subtract(Expression.Multiply(a1, X), Expression.Multiply(a2, X)), s);
                Run($"{label} pow", Expression.Divide(Expression.Power(a1, X), Expression.Power(a2, X)), s);
                Run($"{label} prod", Expression.Multiply(a1, a2), s);
                Run($"{label} sin", Expression.Subtract(Expression.Call(typeof(Math).GetMethod("Sin")!, a1), Expression.Call(typeof(Math).GetMethod("Sin")!, a2)), s);
            }

            // Two occurrences of the same mutable object, a side effect between them.
            var shared = new MeasurementF(5, 1.0);
            Expression cs = Expression.Constant(shared);
            Expression bump = Expression.Call(typeof(MeasurementF).GetMethod("Bump")!, cs);
            Reset = () => shared.Mutable = 1.0;
            Run("same object, side effect between (diff)", Expression.Subtract(Expression.Add(F(cs, "Mutable"), bump), F(cs, "Mutable")), s);
            Run("same object, no side effect (diff)", Expression.Subtract(F(cs, "Mutable"), F(cs, "Mutable")), s);
            Run("same object, assignment between", Expression.Subtract(F(cs, "Mutable"), Expression.Block(Expression.Assign(F(cs, "Mutable"), Expression.Constant(7.0)), F(cs, "Mutable"))), s);
            Reset = null;
            Run("struct field diff", Expression.Subtract(F(k1, "Value"), F(k2, "Value")), s);
            Run("struct field cancel", Expression.Subtract(Expression.Add(X, F(k1, "Value")), F(k2, "Value")), s);
            Run("struct field factor", Expression.Add(Expression.Multiply(X, F(k1, "Value")), Expression.Multiply(X, F(k2, "Value"))), s);
        }

        return 0;
    }
}
