using System;

namespace Utils.Expressions;

/// <summary>
/// The exception categories of <see cref="ExpressionBehaviors"/> whose observation a simplification must preserve
/// (S5 P18 Architecture B). A set flag means "preserve": a rewrite never drops such an exception, nor changes its order relative
/// to the other observable events of the evaluation. Used by <see cref="ExpressionSimplifierOptions.ExceptionPreservation"/>.
/// </summary>
/// <remarks>
/// <para>
/// Clearing a flag does not make an evaluation that may raise that category eliminable: it only lifts that one obstacle.
/// Side effects, unknown code, allocations, nondeterminism and the categories still preserved keep forbidding the rewrite, and
/// whatever the flags, no rewrite introduces an exception the source cannot raise, nor raises during simplification an exception
/// the source would raise when it runs. See <c>docs/expressions/SimplificationPolicies.md</c>.
/// </para>
/// <para>
/// The zero value, <see cref="None"/>, is the least conservative one; the default of
/// <see cref="ExpressionSimplifierOptions"/> is <see cref="All"/>.
/// </para>
/// </remarks>
[Flags]
public enum ExpressionExceptionPreservation
{
    /// <summary>No category is preserved.</summary>
    None = 0,

    /// <summary>Preserve the exceptions of <see cref="ExpressionBehaviors.MayThrowArithmetic"/> (overflow, division by zero, invalid numeric arguments).</summary>
    Arithmetic = 1 << 0,

    /// <summary>Preserve the exceptions of <see cref="ExpressionBehaviors.MayThrowRuntime"/> (null dereference, invalid cast, absent nullable value, index out of range).</summary>
    Runtime = 1 << 1,

    /// <summary>Preserve the exceptions of <see cref="ExpressionBehaviors.MayThrowUserCode"/> (throw nodes, declared methods, known framework members, unknown code).</summary>
    UserCode = 1 << 2,

    /// <summary>Preserve every category (the default).</summary>
    All = Arithmetic | Runtime | UserCode,
}

/// <summary>
/// How far the <c>NaN</c> fold of an <c>ExpressionSimplifier</c> may drop the evaluation of the operand a <c>NaN</c> absorbs
/// (mission NAN, <see cref="ExpressionSimplifierOptions.NaNFoldingMode"/>). The fold only applies where the result is
/// necessarily <c>NaN</c>: an ordinary, unchecked, non-lifted <see cref="double"/> or <see cref="float"/> addition, subtraction,
/// multiplication or division (or an ordinary sum or product of such terms) with a <c>NaN</c> operand. The mode decides
/// which evaluations of the other operand may disappear with it; it never widens the operators.
/// </summary>
/// <remarks>
/// <para>
/// The mode is specific to the <c>NaN</c> fold: no other rule reads it, and it neither implies nor is implied by
/// <see cref="ExpressionSimplifierOptions.AggressiveSimplification"/>. Whatever the mode, the engine itself stays safe while it
/// simplifies: it runs no user code to decide, reads no member of an opaque extension node, reduces none, and stays within its
/// resource limits. See <c>docs/expressions/SimplificationPolicies.md</c> §18.
/// </para>
/// </remarks>
public enum ExpressionNaNFoldingMode
{
    /// <summary>
    /// The default: the absorbed operand is dropped only when its evaluation may be discarded under the other axes of the
    /// policy (<see cref="ExpressionSimplifierOptions.TrustPolicy"/>, <see cref="ExpressionSimplifierOptions.AggressiveSimplification"/>,
    /// <see cref="ExpressionSimplifierOptions.ExceptionPreservation"/>): constants, parameters, inert arithmetic, total trusted
    /// functions such as <c>Math.Sin</c>, and whatever those axes let be discarded. Side effects, unknown code and preserved
    /// exceptions are kept.
    /// </summary>
    Conservative = 0,

    /// <summary>
    /// <see cref="Conservative"/>, and the exceptions a deterministic, side-effect-free function may raise itself are no obstacle:
    /// a call of a trusted partial numeric function, or of a <see cref="DeterministicAttribute"/> method under
    /// <see cref="ExpressionTrustPolicy.TrustDeclarations"/>, is dropped even when it may throw. The evaluation of its receiver
    /// and arguments still needs the ordinary permissions (or, for a nested call, this one): an argument that has a side effect,
    /// runs unknown code or may raise a preserved exception keeps the whole call.
    /// </summary>
    Mathematical = 1,

    /// <summary>
    /// The result is <c>NaN</c>, so the absorbed operand is dropped whatever it does: side effects, assignments, user and unknown
    /// calls, allocations, nondeterministic reads and every exception category disappear with it. The simplified expression is
    /// then no longer behaviorally equivalent to its source when it runs; the engine stays safe while it simplifies.
    /// </summary>
    Aggressive = 2,
}

/// <summary>
/// All the options of an <c>ExpressionSimplifier</c>: its rewrite policy (S5 P18 Architecture B), made of three independent behavior
/// axes that the audited rules consult through the behavior permissions (Architecture C) and of the <c>NaN</c> fold mode (mission NAN),
/// a fourth axis read by the <c>NaN</c> fold only; the opt-in factorings (<see cref="PolynomialFactoring"/>,
/// <see cref="CommonDivisorFactoring"/>); the treatment of quotes (<see cref="SimplifyQuotedExpressions"/>) and the
/// <see cref="ResourceLimits"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Writing options.</b> With an object initializer, <c>new ExpressionSimplifierOptions { PolynomialFactoring = true }</c>, or with the
/// chained methods of <see cref="ExpressionSimplifierOptionsExtensions"/>, which bear the names of the properties:
/// <c>new ExpressionSimplifierOptions().PolynomialFactoring().CommonDivisorFactoring()</c>. Both give equal values.
/// </para>
/// <para>
/// <b>Axes.</b> <see cref="TrustPolicy"/> decides whether <see cref="DeterministicAttribute"/> declarations count as facts;
/// <see cref="AggressiveSimplification"/> lifts a closed list of evaluation guarantees on analyzed code;
/// <see cref="ExceptionPreservation"/> lists the exception categories that must stay observable. None of them implies another,
/// and none makes unknown code (<see cref="ExpressionBehaviors.Unknown"/>) or side effects rewritable. <see cref="NaNFoldingMode"/>
/// only widens what the <c>NaN</c> fold may drop: <see cref="ExpressionNaNFoldingMode.Mathematical"/> the exceptions of
/// deterministic functions, <see cref="ExpressionNaNFoldingMode.Aggressive"/> every evaluation of the absorbed operand.
/// </para>
/// <para>
/// <b>Immutability.</b> The type is an immutable record, validated by its <c>init</c> accessors (so a <c>with</c> expression is
/// validated too). A simplifier receives it at construction (<c>new ExpressionSimplifier(options)</c> or
/// <c>new ExpressionSimplifier { Options = … }</c>) and cannot change it
/// afterwards, so nested, re-entrant and concurrent calls on an instance apply the same policy; use two instances for two
/// policies. There is no ambient or static policy.
/// </para>
/// </remarks>
public sealed record ExpressionSimplifierOptions
{
    /// <summary>Backing field of <see cref="TrustPolicy"/>.</summary>
    private readonly ExpressionTrustPolicy _trustPolicy = ExpressionTrustPolicy.Verified;

    /// <summary>Backing field of <see cref="ExceptionPreservation"/>.</summary>
    private readonly ExpressionExceptionPreservation _exceptionPreservation = ExpressionExceptionPreservation.All;

    /// <summary>Backing field of <see cref="NaNFoldingMode"/>.</summary>
    private readonly ExpressionNaNFoldingMode _nanFoldingMode = ExpressionNaNFoldingMode.Conservative;

    /// <summary>
    /// Gets the conservative defaults: <see cref="ExpressionTrustPolicy.Verified"/>, no aggressive simplification, every exception
    /// category preserved, <see cref="ExpressionNaNFoldingMode.Conservative"/> <c>NaN</c> fold, no opt-in factoring, quotes kept, the
    /// resource limits of the simplifier's constructor.
    /// </summary>
    public static ExpressionSimplifierOptions Default { get; } = new();

    /// <summary>
    /// Gets whether <see cref="DeterministicAttribute"/> declarations count as facts. Defaults to
    /// <see cref="ExpressionTrustPolicy.Verified"/>: a classification that relies on a declaration is treated as unknown code.
    /// </summary>
    /// <remarks>
    /// <see cref="ExpressionTrustPolicy.TrustDeclarations"/> trusts the declared promise only (deterministic, no ambient state, no
    /// side effect): a declared method may still throw (<see cref="ExpressionBehaviors.MayThrowUserCode"/>), allocate and read the
    /// state of its arguments, and code that is neither declared nor verified stays unknown. It does not enable
    /// <see cref="AggressiveSimplification"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="ExpressionTrustPolicy"/>.</exception>
    public ExpressionTrustPolicy TrustPolicy
    {
        get => _trustPolicy;
        init => _trustPolicy = value is ExpressionTrustPolicy.Verified or ExpressionTrustPolicy.TrustDeclarations
            ? value
            : throw new ArgumentOutOfRangeException(nameof(TrustPolicy), value, "Undefined trust policy.");
    }

    /// <summary>
    /// Gets whether the rules may relax the guarantees that only matter to identity and timing on analyzed code. Defaults to
    /// <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When set, a future rule may drop, merge, repeat or move an evaluation that allocates (the identity and number of the
    /// objects it creates are not preserved), and merge, repeat or move a nondeterministic evaluation that has no side effect (a
    /// clock read: two reads may become one), provided it raises no exception category that is still preserved.
    /// </para>
    /// <para>
    /// It never relaxes: side effects; unknown code (it does not turn <see cref="ExpressionBehaviors.Unknown"/> into a verified
    /// classification, nor executes user code during simplification); the preserved exception categories
    /// (<see cref="ExceptionPreservation"/> alone decides them); declarations (<see cref="TrustPolicy"/> alone decides them); the
    /// order of a mutable-state read relative to the side effects around it; the absence of new exceptions; the IEEE and domain
    /// contract of the simplifier.
    /// </para>
    /// </remarks>
    public bool AggressiveSimplification { get; init; }

    /// <summary>
    /// Gets the exception categories whose observation must be preserved. Defaults to
    /// <see cref="ExpressionExceptionPreservation.All"/>.
    /// </summary>
    /// <remarks>
    /// A category left out may, under the explicit conditions of a future rule, be dropped or observed in another order relative
    /// to other movable evaluations. It never makes unknown code, side effects, allocations or nondeterminism eliminable, and never
    /// allows a rewrite to introduce an exception or to raise one during simplification.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value has a flag outside <see cref="ExpressionExceptionPreservation.All"/>.</exception>
    public ExpressionExceptionPreservation ExceptionPreservation
    {
        get => _exceptionPreservation;
        init => _exceptionPreservation = (value & ~ExpressionExceptionPreservation.All) == 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(ExceptionPreservation), value, "Undefined exception category.");
    }

    /// <summary>
    /// Gets how far the <c>NaN</c> fold may drop the evaluation of the operand a <c>NaN</c> absorbs. Defaults to
    /// <see cref="ExpressionNaNFoldingMode.Conservative"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The fold recognizes an ordinary <see cref="double"/> or <see cref="float"/> addition, subtraction, multiplication or
    /// division with a <c>NaN</c> operand, whose result is <c>NaN</c> whatever the other operand is, and the ordinary sums and
    /// products holding a <c>NaN</c> term. A power is never folded (<c>Math.Pow(NaN, 0)</c> is
    /// <c>1</c>), nor are checked, lifted or user-defined operators, comparisons, conversions or functions.
    /// </para>
    /// <para>
    /// This axis is read by the <c>NaN</c> fold alone: it lifts no obstacle for any other rule, and the other rules keep their
    /// admission (an instance whose options differ from <see cref="Default"/> by this property only keeps the historical rule
    /// admission). <see cref="ExpressionNaNFoldingMode.Mathematical"/> overrides <see cref="ExceptionPreservation"/> for the
    /// exceptions of an admissible deterministic function, and <see cref="ExpressionNaNFoldingMode.Aggressive"/> overrides every
    /// other axis for the absorbed operand: the simplified expression then no longer runs the evaluations, nor raises the
    /// exceptions, of the operands a <c>NaN</c> absorbed. Neither mode makes the engine run user code, read an opaque node or
    /// exceed its resource limits while it simplifies.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="ExpressionNaNFoldingMode"/>.</exception>
    public ExpressionNaNFoldingMode NaNFoldingMode
    {
        get => _nanFoldingMode;
        init => _nanFoldingMode = value is ExpressionNaNFoldingMode.Conservative or ExpressionNaNFoldingMode.Mathematical or ExpressionNaNFoldingMode.Aggressive
            ? value
            : throw new ArgumentOutOfRangeException(nameof(NaNFoldingMode), value, "Undefined NaN folding mode.");
    }

    /// <summary>
    /// Gets whether the sums that are polynomials are factored (mission M4): <c>x ** 2 - 5 * x + 6</c> gives <c>(x - 3) * (x - 2)</c>,
    /// <c>cos(x) ** 2 - 2 * cos(x) + 1</c> gives <c>(cos(x) - 1) ** 2</c>. Defaults to <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The factored form is mathematically equal to the sum, but it rounds and overflows differently, and a factor may then cancel
    /// against a divisor (<c>(x ** 2 - 5 * x + 6) / (x - 2)</c> gives <c>x - 3</c>, defined for <c>x = 2</c>). Only <see cref="double"/>
    /// sums with integral coefficients are read; the searches are bounded per operation, and a polynomial they cannot split keeps its form.
    /// See <c>docs/expressions/SimplifierFlatten.md</c> §47.
    /// </para>
    /// <para>
    /// Applied by the built-in simplifier only: a derived simplifier keeps its sums. It is independent of the policy axes and changes no
    /// evaluation guarantee.
    /// </para>
    /// </remarks>
    public bool PolynomialFactoring { get; init; }

    /// <summary>
    /// Gets whether the common divisor of the coefficients of a linear sum is factored (Flatten C1): <c>6 * x + 9 * y</c> gives
    /// <c>3 * (2 * x + 3 * y)</c>. Defaults to <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// Only <see cref="double"/> sums whose coefficients are all integral, up to 2^53, are factored, and only as a whole. The result may
    /// then differ from the one a level by level simplification gives (<c>docs/expressions/SimplifierFlatten.md</c> §46). Applied by the
    /// built-in simplifier only, as <see cref="PolynomialFactoring"/>.
    /// </remarks>
    public bool CommonDivisorFactoring { get; init; }

    /// <summary>
    /// Gets whether quoted expressions (the expression-tree arguments of query providers) are simplified. Defaults to
    /// <see langword="false"/>: a quote is kept as it is.
    /// </summary>
    /// <remarks>
    /// The property of the same name of the simplifier, when it is set, takes precedence over this one.
    /// </remarks>
    public bool SimplifyQuotedExpressions { get; init; }

    /// <summary>
    /// Gets the resource limits of the simplifier, or <see langword="null"/> (the default) for those of its constructor
    /// (<see cref="ExpressionResourceLimits.Default"/> unless given).
    /// </summary>
    /// <remarks>
    /// Limits given here take precedence over those of the constructor. As always, a call made inside a running operation can only
    /// tighten the active limits.
    /// </remarks>
    public ExpressionResourceLimits? ResourceLimits { get; init; }

    /// <summary>
    /// Whether the policy axes read by the admission of the rules are the default ones: every option but these axes
    /// (<see cref="NaNFoldingMode"/>, the factorings, the quotes, the limits) leaves the historical admission of the rules unchanged.
    /// </summary>
    internal bool KeepsHistoricalAdmission
        => _trustPolicy == ExpressionTrustPolicy.Verified && !AggressiveSimplification && _exceptionPreservation == ExpressionExceptionPreservation.All;
}
