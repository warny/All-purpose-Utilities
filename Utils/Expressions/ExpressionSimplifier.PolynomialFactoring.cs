using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Numerics;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission M4 — polynomial factoring (<c>docs/expressions/SimplifierFlatten.md</c> §47), opt-in
/// (<see cref="PolynomialFactoringEnabled"/>, D7): an additive chain that is a polynomial with integral coefficients in one variable (a
/// parameter or, M4-A, an inert runtime call such as <c>Math.Cos(x)</c>; a separable sum over several variables completes its squares, M4-S)
/// is factored over the rationals by its content, its lowest power, the substitution <c>u = x ** g</c> (D6), its rational roots of
/// degree 2 (exact discriminant, D4) and 3 (bounded divisors, D5), its integer roots in <c>-10..10</c> for any degree (D9), and, at
/// degree 4, its factors of degree 1 and 2 found from its values at the integers of <c>-10..10</c> (Kronecker, M4-Q), with
/// exact <see cref="BigInteger"/> evaluation and synthetic division, multiplicities included; a chain it cannot split keeps the
/// historical result (D8: Horner, the global factoring).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why opt-in (D7).</b> <c>x ** 2 - 5 * x + 6</c> and <c>(-2 + x) * (-3 + x)</c> are the same polynomial, but not the same IEEE-754
/// computation: the rounding, the overflow thresholds and the results at infinities differ (<c>x = 1e200</c> gives <c>+∞</c> for both,
/// <c>x = 1e154</c> gives a finite square against a finite product of different rounding; <c>x = ∞</c> gives <c>NaN</c> for the expanded
/// form, <c>∞</c> for the product). That is beyond the reassociation latitude (S3) of the symbolic-equivalence contract, so the factoring
/// waits for the owner's arbitration (§47.6) and is off by default.
/// </para>
/// <para>
/// <b>Projection (D1).</b> The chain is read once, without preparing anything: its terms are <c>c</c>, <c>x</c>, <c>c * x</c>,
/// <c>x ** k</c>, <c>c * (x ** k)</c> (either operand order), their ordinary negations and subtractions, with one parameter <c>x</c> of
/// type <see cref="double"/>, integral exponents <c>1..256</c> and finite integral coefficients of magnitude at most 2^53, at most 32
/// terms. The projection is a sparse map <c>exponent → coefficient</c> (no dense array: <c>x ** 200 - 1</c> holds two entries); like
/// terms are summed exactly. Every term is inert (parameters and constants), so nothing is evaluated, moved or merged that the source
/// would not compute.
/// </para>
/// <para>
/// <b>Bounds.</b> Integer candidates in <c>-10..10</c> dividing the constant coefficient (the owner reduced D9 from <c>-100..100</c>:
/// the powers of the larger candidates grow the exact values needlessly); rational candidates <c>p / q</c> (integers beyond 10 included)
/// for degree 3 only when both extreme coefficients are at most 10^6 (their divisors are enumerated by trial division); at degree 4, the
/// values at <c>-10..10</c>, of which the <c>k + 1</c> smallest non-zero ones of magnitude at most 10^6 are factored, and at most
/// 65,536 interpolated candidates of degree <c>k</c> (1, then 2); a synthetic division
/// is kept only while the quotient holds at most 64 terms (a sparse high-degree polynomial is not densified); every evaluation and
/// division charges the iterative structural visits of the resource budget. No Cardano, no search over subsets.
/// </para>
/// </remarks>
public partial class ExpressionSimplifier
{
    /// <summary>The largest exponent of the projection.</summary>
    private const int PolynomialMaxDegree = 256;

    /// <summary>The largest number of terms of a projected chain.</summary>
    private const int PolynomialMaxTerms = 32;

    /// <summary>The largest number of terms of a quotient of synthetic division.</summary>
    private const int PolynomialMaxQuotientTerms = 64;

    /// <summary>The bound of the integer root search (D9) and of the evaluation points of degree 4 (M4-Q): the integers of <c>-10..10</c>.</summary>
    private const int PolynomialRootBound = 10;

    /// <summary>The largest number of interpolated candidates of one degree in the search of degree 4 (M4-Q).</summary>
    private const long PolynomialKroneckerCandidates = 1 << 16;

    /// <summary>The largest extreme coefficient whose divisors are enumerated for the rational roots of degree 3 (D5).</summary>
    private const long PolynomialDivisorBound = 1_000_000;

    /// <summary>
    /// The structural visits the searches of rational roots (D5) and of quartic factors (M4-Q) may spend in one operation: a tenth of the
    /// default budget (<see cref="ExpressionResourceLimits.DefaultMaxStructuralVisits"/>). One irreducible quartic may cost 200,000 visits,
    /// so without this bound some fifty of them would refuse an expression the engine simplifies without M4 (review of #746).
    /// </summary>
    internal const long PolynomialSearchAllowance = ExpressionResourceLimits.DefaultMaxStructuralVisits / 10;

    /// <summary>
    /// The visits reserved for the preparation of one search: the values of a quartic at 21 points and at most five enumerations of divisors
    /// of a value of at most <see cref="PolynomialDivisorBound"/> (1,000 trial divisions each).
    /// </summary>
    private const long PolynomialSearchPreparation = 5_200;

    /// <summary>
    /// Reserves the visits of a search before it starts. A search the allowance of the operation cannot pay is not started, and its polynomial
    /// is kept as one without a factor: the result depends on the expression only, never on the time or on the configured limits.
    /// </summary>
    /// <param name="visits">The largest number of visits of the search.</param>
    /// <returns><see langword="true"/> when the search may run.</returns>
    private static bool TryReservePolynomialSearch(long visits)
    {
        if (ExpressionResourceBudget.ActiveSession is not { } session) return false;
        if (visits > PolynomialSearchAllowance - session.PolynomialSearchVisits) return false;
        session.PolynomialSearchVisits += visits;
        return true;
    }

    /// <summary>The <see cref="ExpressionSimplifierOptions.PolynomialFactoring"/> of the operation running on this thread.</summary>
    [ThreadStatic]
    private static bool t_operationPolynomialFactoring;

    /// <summary>Gets whether the running operation applies it: by its options, or by the switch of the audits.</summary>
    private static bool FactorsPolynomials => t_operationPolynomialFactoring || t_polynomialFactoringEnabled;

    /// <summary>Backing field of <see cref="PolynomialFactoringEnabled"/>.</summary>
    [ThreadStatic]
    private static bool t_polynomialFactoringEnabled;

    /// <summary>The chain root the admission recognized as a factorable polynomial, consumed by the next flatten rule on it.</summary>
    [ThreadStatic]
    private static Expression? t_admittedPolynomialRoot;

    /// <summary>The factorization computed by the admission for <see cref="t_admittedPolynomialRoot"/>.</summary>
    [ThreadStatic]
    private static PolynomialFactorization? t_admittedPolynomialResult;

    /// <summary>A factorization found by the admission: <c>content * x ** lowest * Π factorᵏ</c>.</summary>
    /// <param name="Variable">The variable: a parameter, or an atomic call (M4-A).</param>
    /// <param name="Content">The signed content.</param>
    /// <param name="Lowest">The lowest exponent.</param>
    /// <param name="Factors">The primitive factors with their multiplicities.</param>
    private sealed record PolynomialFactorization(Expression Variable, BigInteger Content, int Lowest, List<PolynomialFactor> Factors);

    /// <summary>
    /// Gets or sets, for this thread, whether the additive chains that are polynomials in one parameter are factored (M4 on), whatever the
    /// options (<see cref="ExpressionSimplifierOptions.PolynomialFactoring"/> is the public choice, off by default: D7, §47). Audits and tests only.
    /// </summary>
    internal static bool PolynomialFactoringEnabled
    {
        get => t_polynomialFactoringEnabled;
        set => t_polynomialFactoringEnabled = value;
    }

    /// <summary>Backing field of <see cref="PolynomialAtomsDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_polynomialAtomsDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the polynomial variable is restricted to a parameter (M4-A off): an atomic call
    /// (<c>Math.Cos(x)</c>) is then never a variable. Audits and tests only.
    /// </summary>
    internal static bool PolynomialAtomsDisabled
    {
        get => t_polynomialAtomsDisabled;
        set => t_polynomialAtomsDisabled = value;
    }

    /// <summary>
    /// The admission of a polynomial chain (M4): when <paramref name="root"/> projects on a polynomial in one variable that splits, or
    /// (M4-S) on a separable sum of polynomials in distinct variables whose squares complete exactly, records it with its factored form
    /// for <see cref="TryTakeAdmittedPolynomial"/>.
    /// </summary>
    /// <param name="root">The raw root of an additive chain.</param>
    /// <returns><see langword="true"/> when the chain is admitted as a polynomial chain.</returns>
    private bool TryAdmitPolynomialChain(BinaryExpression root)
    {
        t_admittedPolynomialRoot = null;
        t_admittedPolynomialResult = null;
        t_admittedSeparableResult = null;
        t_projectedPolynomialRoot = null;
        if (!FactorsPolynomials || root.Type != typeof(double)) return false;
        if (!TryProjectPolynomials(root, out List<Expression> variables, out List<SortedDictionary<int, BigInteger>> groups, out BigInteger constant)) return false;
        t_projectedPolynomialRoot = root;
        FoldTrigonometricSquares(variables, groups, ref constant);
        if (variables.Count == 0) return false;
        if (variables.Count == 1)
        {
            SortedDictionary<int, BigInteger> polynomial = groups[0];
            if (!constant.IsZero) polynomial[0] = constant;
            if (polynomial.Count < 2 || Degree(polynomial) < 2 || TryFactorPolynomial(variables[0], polynomial) is not { } factored) return false;
            t_admittedPolynomialResult = factored;
        }
        else
        {
            if (t_polynomialSeparationDisabled || TryCompleteSeparableSquares(variables, groups, constant) is not { } separable) return false;
            t_admittedSeparableResult = separable;
        }

        if (t_admissionStatistics is { } statistics) statistics.PolynomialFactorings++;
        t_admittedPolynomialRoot = root;
        return true;
    }

    /// <summary>
    /// The last root the admission read as polynomials on this thread, factored or not: <see cref="FinishPolynomialChain"/> does not search the
    /// result of the same chain again.
    /// </summary>
    [ThreadStatic]
    private static Expression? t_projectedPolynomialRoot;

    /// <summary>
    /// Offers the result of an additive chain to M4 when its source was no polynomial (a constant the levels had to fold,
    /// <c>x ** 2 + (-1) ** 1</c>; <c>x / x - z ** 2</c>), as the next call offers it.
    /// </summary>
    /// <param name="source">The source of the chain.</param>
    /// <param name="result">Its result.</param>
    /// <returns>The factored form, or <paramref name="result"/>.</returns>
    private Expression FinishPolynomialChain(Expression source, Expression result)
    {
        if (!FactorsPolynomials) return result;
        bool searched = ReferenceEquals(t_projectedPolynomialRoot, source);
        t_projectedPolynomialRoot = null;
        if (searched) return result;
        bool negated = result is UnaryExpression negation && IsOrdinaryUnaryNegate(negation);
        if (AsCrossedAdditiveNode(negated ? ((UnaryExpression)result).Operand : result) is not BinaryExpression chain) return result;
        if (!TryAdmitPolynomialChain(chain) || TryTakeAdmittedPolynomial(chain) is not { } factored) return result;
        return negated ? BuildOrientedNegation(factored) : factored;
    }

    /// <summary>
    /// Applies <c>sin²(u) + cos²(u) = 1</c> to the projection, before any square is completed: <c>c sin² + c cos²</c> becomes the constant
    /// <c>c</c>, for the calls and the arguments <see cref="AdditionOfCos2andSin2Number"/> accepts. Completing the square of the cosine first
    /// would hide the identity (<c>sin² + cos² - 2 cos</c> gave <c>-1 + (cos - 1)² + sin²</c> instead of <c>1 - 2 cos</c>, review of #746).
    /// </summary>
    /// <param name="variables">The variables of the projection; an emptied one is removed.</param>
    /// <param name="groups">Their polynomials.</param>
    /// <param name="constant">The pooled constants.</param>
    private void FoldTrigonometricSquares(List<Expression> variables, List<SortedDictionary<int, BigInteger>> groups, ref BigInteger constant)
    {
        for (int sine = 0; sine < variables.Count; sine++)
        {
            if (variables[sine] is not MethodCallExpression sineCall || !groups[sine].TryGetValue(2, out BigInteger coefficient)
                || !TryGetTrigonometricArgument(sineCall, static methods => methods.Sin, out Expression sineArgument)) continue;
            for (int cosine = 0; cosine < variables.Count; cosine++)
            {
                if (variables[cosine] is not MethodCallExpression cosineCall || !groups[cosine].TryGetValue(2, out BigInteger other) || other != coefficient
                    || !TryGetTrigonometricArgument(cosineCall, static methods => methods.Cos, out Expression cosineArgument)
                    || !ExpressionComparer.RuleCandidatesEqual(sineArgument, cosineArgument)) continue;
                groups[sine].Remove(2);
                groups[cosine].Remove(2);
                constant += coefficient;
                break;
            }
        }

        RemoveEmptyGroups(variables, groups);
    }

    /// <summary>Removes the variables whose terms cancelled.</summary>
    /// <param name="variables">The variables.</param>
    /// <param name="groups">Their polynomials.</param>
    private static void RemoveEmptyGroups(List<Expression> variables, List<SortedDictionary<int, BigInteger>> groups)
    {
        for (int index = groups.Count - 1; index >= 0; index--)
        {
            if (groups[index].Count > 0) continue;
            groups.RemoveAt(index);
            variables.RemoveAt(index);
        }
    }

    /// <summary>
    /// Builds the factored form the admission recorded for <paramref name="root"/>, if any: the linear factors in their canonical
    /// sums, each factor of degree at least 2 (irreducible over the rationals, or kept because splitting it would grow the tree)
    /// simplified as an ordinary sum (Horner, the global factoring), as the engine would leave it; for a separable sum (M4-S), the sum of
    /// its completed squares and of its other groups, simplified once as an ordinary sum.
    /// </summary>
    /// <param name="root">The root the flatten rule runs on.</param>
    /// <returns>The factored form, or <see langword="null"/>.</returns>
    private Expression? TryTakeAdmittedPolynomial(Expression root)
    {
        Expression? admitted = t_admittedPolynomialRoot;
        PolynomialFactorization? result = t_admittedPolynomialResult;
        SeparableSum? separable = t_admittedSeparableResult;
        t_admittedPolynomialRoot = null;
        t_admittedPolynomialResult = null;
        t_admittedSeparableResult = null;
        if (!ReferenceEquals(admitted, root)) return null;
        if (result is not null) return BuildFactoredPolynomial(result.Variable, result.Content, result.Lowest, result.Factors);
        if (separable is null) return null;
        if (TryBuildSquareDifference(separable) is { } product) return product;

        // The groups in the order of their first occurrence; the sum is simplified once (its terms are no polynomial monomials any more,
        // so the admission does not see it again).
        Expression? sum = null;
        foreach (SeparableGroup group in separable.Groups)
        {
            Expression term = group.Square is { } square
                ? BuildFactoredPolynomial(square.Variable, square.Content, square.Lowest, square.Factors)
                : BuildPolynomialSum(group.Variable is ParameterExpression ? group.Variable : TransformCore(group.Variable), group.Polynomial);
            sum = sum is null ? term : Expression.Add(sum, term);
        }

        // The constants the shares leave (owner's choice: x ** 2 + 2 x + cos(x) ** 2 - 2 cos(x) + 3 = (x + 1) ** 2 + (cos(x) - 1) ** 2 + 1).
        if (!separable.Remainder.IsZero) sum = Expression.Add(sum!, Expression.Constant((double)separable.Remainder));
        return TransformCore(sum!);
    }

    // ------------------------------------------------------------------------------------------------ M4-S: separable sums

    /// <summary>The largest number of distinct variables of a separable sum (M4-S).</summary>
    private const int PolynomialMaxVariables = 4;

    /// <summary>The separable sum computed by the admission for <see cref="t_admittedPolynomialRoot"/> (M4-S).</summary>
    [ThreadStatic]
    private static SeparableSum? t_admittedSeparableResult;

    /// <summary>Backing field of <see cref="PolynomialSeparationDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_polynomialSeparationDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether a chain over several variables is left alone (M4-S off): only a polynomial in one variable
    /// is factored. Audits and tests only.
    /// </summary>
    internal static bool PolynomialSeparationDisabled
    {
        get => t_polynomialSeparationDisabled;
        set => t_polynomialSeparationDisabled = value;
    }

    /// <summary>One group of a separable sum: its variable, its terms without constant, and its completed square, if any.</summary>
    /// <param name="Variable">The variable.</param>
    /// <param name="Polynomial">Its terms (no constant term: the constants are pooled).</param>
    /// <param name="Square">The factorization of the group completed by its share of the constants, or <see langword="null"/>.</param>
    private sealed record SeparableGroup(Expression Variable, SortedDictionary<int, BigInteger> Polynomial, PolynomialFactorization? Square);

    /// <summary>A separable sum with its squares completed: its groups and the constants their shares leave.</summary>
    /// <param name="Groups">The groups, in the order of first occurrence.</param>
    /// <param name="Remainder">The pooled constants minus the shares, added as a constant term when not zero.</param>
    private sealed record SeparableSum(List<SeparableGroup> Groups, BigInteger Remainder);

    /// <summary>
    /// M4-S: completes the squares of a separable sum <c>Σ Pᵢ(uᵢ) + C</c> (no term mixes two variables). A group <c>a u² + b u</c> with
    /// <c>b ≠ 0</c> takes the share <c>b² / (4a)</c> of the constants when it is an integer, and becomes <c>a (u + b / 2a)²</c> through the
    /// factoring of degree 2 (D4, a double root); the other groups (degree 1, or <c>a u²</c>) keep their terms. Every group of degree 2 must
    /// complete, and either the shares absorb the constants exactly or two groups at least complete: the constants the shares leave are then a
    /// constant term (<c>x ** 2 + 2 * x + cos(x) ** 2 - 2 * cos(x) + 2 = (x + 1) ** 2 + (cos(x) - 1) ** 2</c>, and <c>+ 3</c> adds
    /// <c>+ 1</c>). One square with a constant beside it is no simplification (<c>x ** 2 + 2 * x + y</c> keeps <c>y + x * (2 + x)</c>, as
    /// <c>x ** 2 + 2 * x</c> alone does). A group of higher degree refuses.
    /// </summary>
    /// <remarks>
    /// <b>Magnitude (review of #746).</b> A share is a constant the source does not compute: <c>x² + 2e9 x + y</c> would evaluate
    /// <c>-1e18 + (x + 1e9)² + y</c>, which loses <c>y</c>. The shares are therefore at most <see cref="PolynomialShareBound"/> in total, or at most
    /// the magnitude of the constant the source already adds. A difference of two squares computes no share (M4-D) and is not bounded.
    /// </remarks>
    /// <param name="variables">The distinct variables, at least two.</param>
    /// <param name="groups">Their polynomials, without constant terms.</param>
    /// <param name="constant">The pooled constants.</param>
    /// <returns>The completed sum, or <see langword="null"/>.</returns>
    private static SeparableSum? TryCompleteSeparableSquares(List<Expression> variables, List<SortedDictionary<int, BigInteger>> groups, BigInteger constant)
    {
        BigInteger remainder = constant, shares = BigInteger.Zero;
        int completed = 0;
        var result = new List<SeparableGroup>(variables.Count);
        for (int index = 0; index < variables.Count; index++)
        {
            SortedDictionary<int, BigInteger> polynomial = groups[index];
            int degree = Degree(polynomial);
            if (degree > 2) return null;
            if (degree < 2 || !polynomial.TryGetValue(1, out BigInteger linear))
            {
                result.Add(new SeparableGroup(variables[index], polynomial, null));
                continue;
            }

            BigInteger quadratic = polynomial[2];
            BigInteger share = BigInteger.DivRem(linear * linear, 4 * quadratic, out BigInteger rest);
            if (!rest.IsZero) return null;
            var square = new SortedDictionary<int, BigInteger>(polynomial) { [0] = share };
            if (TryFactorPolynomial(variables[index], square) is not { } factored) return null;
            remainder -= share;
            shares += BigInteger.Abs(share);
            completed++;
            result.Add(new SeparableGroup(variables[index], polynomial, factored));
        }

        if (completed == 0 || completed == 1 && !remainder.IsZero || !IsExactCoefficient(remainder)) return null;
        var separable = new SeparableSum(result, remainder);
        if (shares <= BigInteger.Max(PolynomialShareBound, BigInteger.Abs(constant))) return separable;
        return !t_polynomialSquareDifferenceDisabled && TryReadSquareDifference(separable, out _) ? separable : null;
    }

    /// <summary>
    /// The largest total of the constants the completed squares may introduce (M4-S): the cancellation against them then costs at most about
    /// <c>2e-10</c> in absolute value.
    /// </summary>
    private const long PolynomialShareBound = 1_000_000;

    /// <summary>Whether <paramref name="value"/> is written exactly by a <see cref="double"/> constant: a magnitude of at most 2^53.</summary>
    /// <param name="value">The integer.</param>
    /// <returns><see langword="true"/> within the bound.</returns>
    private static bool IsExactCoefficient(BigInteger value) => BigInteger.Abs(value) <= MultiplicativeMaxExponent;

    /// <summary>Backing field of <see cref="PolynomialSquareDifferenceDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_polynomialSquareDifferenceDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether a separable difference of two squares stays a sum of squares (M4-D off). Audits and tests
    /// only.
    /// </summary>
    internal static bool PolynomialSquareDifferenceDisabled
    {
        get => t_polynomialSquareDifferenceDisabled;
        set => t_polynomialSquareDifferenceDisabled = value;
    }

    /// <summary>
    /// M4-D (owner's request): a separable sum of exactly two squares of opposite signs and no remainder,
    /// <c>g m² L₁² - g n² L₂²</c> with <c>Lᵢ</c> the linear forms of the groups, is the product <c>g (m L₁ - n L₂) (m L₁ + n L₂)</c>:
    /// <c>(x + 1) ** 2 - (cos(x) - 1) ** 2 = (x - cos(x) + 2) * (x + cos(x))</c>. A pure square <c>a u²</c> is the square of <c>u</c>.
    /// The contents must share their sign-free part <c>g</c> with square cofactors (<c>4 (x + 1)² - y²</c> gives <c>(2 x + 2 - y) (2 x + 2 + y)</c>);
    /// anything else keeps the sum of squares.
    /// </summary>
    /// <param name="separable">The completed separable sum.</param>
    /// <returns>The product, simplified once, or <see langword="null"/>.</returns>
    private Expression? TryBuildSquareDifference(SeparableSum separable)
    {
        if (t_polynomialSquareDifferenceDisabled || !TryReadSquareDifference(separable, out SquareDifference parts)) return null;
        Expression first = separable.Groups[0].Variable is ParameterExpression ? separable.Groups[0].Variable : TransformCore(separable.Groups[0].Variable);
        Expression second = separable.Groups[1].Variable is ParameterExpression ? separable.Groups[1].Variable : TransformCore(separable.Groups[1].Variable);
        Expression difference = BuildTwoVariableLinear(first, parts.FirstLinear, second, -parts.SecondLinear, parts.FirstConstant - parts.SecondConstant);
        Expression sum = BuildTwoVariableLinear(first, parts.FirstLinear, second, parts.SecondLinear, parts.FirstConstant + parts.SecondConstant);
        Expression product = Expression.Multiply(difference, sum);
        if (parts.Common == BigInteger.MinusOne) product = Expression.Negate(product);
        else if (!parts.Common.IsOne) product = Expression.Multiply(Expression.Constant((double)parts.Common), product);
        return TransformCore(product);
    }

    /// <summary>The integers of <c>g ((a u + k)² - (b v + l)²)</c> (M4-D).</summary>
    /// <param name="Common">The signed content <c>g</c>.</param>
    /// <param name="FirstLinear">The coefficient <c>a</c>.</param>
    /// <param name="FirstConstant">The constant <c>k</c>.</param>
    /// <param name="SecondLinear">The coefficient <c>b</c>.</param>
    /// <param name="SecondConstant">The constant <c>l</c>.</param>
    private readonly record struct SquareDifference(BigInteger Common, BigInteger FirstLinear, BigInteger FirstConstant, BigInteger SecondLinear, BigInteger SecondConstant);

    /// <summary>Reads a separable sum as a difference of two squares without remainder, every constant of its product exact.</summary>
    /// <param name="separable">The completed separable sum.</param>
    /// <param name="parts">Receives the integers of the difference.</param>
    /// <returns><see langword="true"/> for such a difference.</returns>
    private static bool TryReadSquareDifference(SeparableSum separable, out SquareDifference parts)
    {
        parts = default;
        if (separable.Groups.Count != 2 || !separable.Remainder.IsZero) return false;
        if (!TryReadSquare(separable.Groups[0], out BigInteger firstContent, out BigInteger firstLinear, out BigInteger firstConstant)
            || !TryReadSquare(separable.Groups[1], out BigInteger secondContent, out BigInteger secondLinear, out BigInteger secondConstant)
            || firstContent.Sign == secondContent.Sign)
        {
            return false;
        }

        // g m² and -g n²: g the signed gcd (sign of the first content), m and n exact square roots.
        BigInteger common = BigInteger.GreatestCommonDivisor(firstContent, secondContent) * firstContent.Sign;
        if (!TryExactSquareRoot(firstContent / common, out BigInteger m) || !TryExactSquareRoot(-secondContent / common, out BigInteger n)) return false;
        parts = new SquareDifference(common, m * firstLinear, m * firstConstant, n * secondLinear, n * secondConstant);
        return IsExactCoefficient(parts.Common) && IsExactCoefficient(parts.FirstLinear) && IsExactCoefficient(parts.SecondLinear)
            && IsExactCoefficient(BigInteger.Abs(parts.FirstConstant) + BigInteger.Abs(parts.SecondConstant));
    }

    /// <summary>Reads a group as <c>content * (q u + k) ** 2</c>: a completed square of degree 2, or a pure square <c>a u²</c>.</summary>
    /// <param name="group">The group.</param>
    /// <param name="content">Receives the signed content.</param>
    /// <param name="linear">Receives <c>q</c>.</param>
    /// <param name="constant">Receives <c>k</c>.</param>
    /// <returns><see langword="true"/> for such a square.</returns>
    private static bool TryReadSquare(SeparableGroup group, out BigInteger content, out BigInteger linear, out BigInteger constant)
    {
        content = linear = constant = BigInteger.Zero;
        if (group.Square is { } square)
        {
            if (square.Lowest != 0 || square.Factors.Count != 1 || square.Factors[0].Multiplicity != 2 || Degree(square.Factors[0].Polynomial) != 1) return false;
            SortedDictionary<int, BigInteger> factor = square.Factors[0].Polynomial;
            content = square.Content;
            linear = factor[1];
            constant = factor.TryGetValue(0, out BigInteger value) ? value : BigInteger.Zero;
            return true;
        }

        if (group.Polynomial.Count != 1 || !group.Polynomial.TryGetValue(2, out BigInteger quadratic)) return false;
        content = quadratic;
        linear = BigInteger.One;
        return true;
    }

    /// <summary>The sum <c>a u + b v + k</c>, its zero terms omitted (a unit coefficient writes the variable alone).</summary>
    /// <param name="u">The first variable.</param>
    /// <param name="a">Its coefficient.</param>
    /// <param name="v">The second variable.</param>
    /// <param name="b">Its coefficient.</param>
    /// <param name="k">The constant.</param>
    /// <returns>The sum.</returns>
    private static Expression BuildTwoVariableLinear(Expression u, BigInteger a, Expression v, BigInteger b, BigInteger k)
    {
        var terms = new List<Expression>(3);
        if (!k.IsZero) terms.Add(Expression.Constant((double)k));
        foreach ((Expression variable, BigInteger coefficient) in new[] { (u, a), (v, b) })
        {
            if (coefficient.IsZero) continue;
            terms.Add(coefficient.IsOne ? variable : coefficient == BigInteger.MinusOne ? Expression.Negate(variable) : Expression.Multiply(Expression.Constant((double)coefficient), variable));
        }

        Expression sum = terms[^1];
        for (int index = terms.Count - 2; index >= 0; index--) sum = Expression.Add(terms[index], sum);
        return sum;
    }
    // ------------------------------------------------------------------------------------------------ D1: projection

    /// <summary>
    /// Projects an additive chain on sparse polynomials in at most four distinct variables (see the remarks of the class), each term
    /// holding one variable or none: one map <c>exponent → coefficient</c> per variable, in the order of first occurrence, and the pooled
    /// constants. A single variable is the polynomial of M4; several are the separable sums of M4-S.
    /// </summary>
    /// <param name="root">The raw root.</param>
    /// <param name="variables">Receives the variables: parameters, or atomic calls (M4-A).</param>
    /// <param name="groups">Receives their maps, without constant terms, zero entries and emptied variables removed.</param>
    /// <param name="constant">Receives the pooled constants.</param>
    /// <returns><see langword="true"/> when every term is such a monomial and one variable at least remains.</returns>
    private static bool TryProjectPolynomials(Expression root, out List<Expression> variables, out List<SortedDictionary<int, BigInteger>> groups, out BigInteger constant)
    {
        variables = [];
        groups = [];
        constant = BigInteger.Zero;
        var pending = new Stack<(Expression Node, bool Negative)>();
        pending.Push((root, false));
        int terms = 0;
        while (pending.Count > 0)
        {
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            (Expression node, bool negative) = pending.Pop();
            switch (node)
            {
                case BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } sum when IsOrdinaryBinaryArithmetic(sum) && sum.Type == typeof(double):
                    pending.Push((sum.Right, sum.NodeType == ExpressionType.Subtract ? !negative : negative));
                    pending.Push((sum.Left, negative));
                    continue;
                case UnaryExpression { NodeType: ExpressionType.Negate } negation when IsOrdinaryUnaryNegate(negation):
                    pending.Push((negation.Operand, !negative));
                    continue;
            }

            if (++terms > PolynomialMaxTerms || !TryReadPolynomialTerm(node, variables, out int index, out int exponent, out BigInteger coefficient)) return false;
            if (negative) coefficient = -coefficient;
            if (index < 0)
            {
                constant += coefficient;
                continue;
            }

            while (groups.Count < variables.Count) groups.Add([]);
            SortedDictionary<int, BigInteger> polynomial = groups[index];
            polynomial[exponent] = polynomial.TryGetValue(exponent, out BigInteger existing) ? existing + coefficient : coefficient;
        }

        foreach (SortedDictionary<int, BigInteger> group in groups)
        {
            var zeros = new List<int>();
            foreach (KeyValuePair<int, BigInteger> entry in group) if (entry.Value.IsZero) zeros.Add(entry.Key);
            foreach (int zero in zeros) group.Remove(zero);
        }

        RemoveEmptyGroups(variables, groups);
        return variables.Count > 0;
    }

    /// <summary>The largest number of factors read in one term of the projection.</summary>
    private const int PolynomialMaxFactors = 8;

    /// <summary>
    /// Reads one term of the projection: an ordinary product of constants, of powers of one variable and of their negations, <c>c * (u ** k)</c>
    /// once collected. The raw term is read as the engine will write it (<c>x * x</c> is <c>x ** 2</c>, <c>(y * -1) * y</c> is
    /// <c>-(y ** 2)</c>), so a chain is recognized at the first call.
    /// </summary>
    /// <param name="term">The term.</param>
    /// <param name="variables">The variables of the chain so far; a new one is appended.</param>
    /// <param name="index">Receives the index of the term's variable, <c>-1</c> for a constant.</param>
    /// <param name="exponent">Receives the exponent.</param>
    /// <param name="coefficient">Receives the coefficient.</param>
    /// <returns><see langword="true"/> when the term is a monomial of the projection.</returns>
    private static bool TryReadPolynomialTerm(Expression term, List<Expression> variables, out int index, out int exponent, out BigInteger coefficient)
    {
        index = -1;
        exponent = 0;
        coefficient = BigInteger.One;
        var pending = new Stack<Expression>();
        pending.Push(term);
        int factors = 0;
        while (pending.Count > 0)
        {
            Expression factor = pending.Pop();
            switch (factor)
            {
                case BinaryExpression { NodeType: ExpressionType.Multiply } product when IsOrdinaryBinaryArithmetic(product) && product.Type == typeof(double):
                    ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
                    if (++factors >= PolynomialMaxFactors) return false;
                    pending.Push(product.Right);
                    pending.Push(product.Left);
                    continue;
                case UnaryExpression { NodeType: ExpressionType.Negate } negation when IsOrdinaryUnaryNegate(negation):
                    ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
                    coefficient = -coefficient;
                    pending.Push(negation.Operand);
                    continue;
                case ConstantExpression constant:
                    if (!TryReadPolynomialCoefficient(constant, out BigInteger value)) return false;
                    coefficient *= value;
                    if (!IsExactCoefficient(coefficient)) return false;
                    continue;
            }

            if (!TryReadPolynomialPower(factor, variables, out int found, out int power) || index >= 0 && found != index) return false;
            index = found;
            exponent += power;
            if (exponent > PolynomialMaxDegree) return false;
        }

        return true;
    }

    /// <summary>
    /// Reads <c>u</c> or <c>u ** k</c> (an ordinary power by an integral constant <c>1..256</c>) of a variable: a parameter, or, since
    /// M4-A, an atomic call (<c>Math.Cos(x)</c>: <see cref="IsAtomicBase"/>, a runtime method of inert arguments, never while user code
    /// is reachable). An occurrence structurally equal to a known atomic variable (<see cref="FactorEqualityComparer"/>) is that variable;
    /// a new one is appended, at most four.
    /// </summary>
    /// <param name="factor">The factor.</param>
    /// <param name="variables">The variables of the chain so far.</param>
    /// <param name="index">Receives the index of the variable.</param>
    /// <param name="exponent">Receives the exponent.</param>
    /// <returns><see langword="true"/> for such a factor.</returns>
    /// <remarks>
    /// An atomic variable is inert, so evaluating it once per factor of the product instead of once per term moves no observable effect
    /// (the argument of the multiplicities of <see cref="IsFactoringBase"/>).
    /// </remarks>
    private static bool TryReadPolynomialPower(Expression factor, List<Expression> variables, out int index, out int exponent)
    {
        index = -1;
        exponent = 0;
        Expression @base = factor;
        int power = 1;
        if (factor is BinaryExpression { NodeType: ExpressionType.Power, Right: ConstantExpression { Value: double value } } raised && IsOrdinaryBinaryArithmetic(raised))
        {
            if (!(value >= 1 && value <= PolynomialMaxDegree) || Math.Floor(value) != value) return false;
            @base = raised.Left;
            power = (int)value;
        }

        if (@base is ParameterExpression parameter)
        {
            if (parameter.Type != typeof(double) || parameter.IsByRef) return false;
            index = variables.FindIndex(variable => ReferenceEquals(variable, parameter));
        }
        else
        {
            // M4-A: an atomic call; an occurrence equal to a known one needs no second analysis.
            if (t_polynomialAtomsDisabled || @base is not MethodCallExpression) return false;
            for (int known = 0; known < variables.Count && index < 0; known++)
            {
                if (variables[known] is ParameterExpression) continue;
                ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
                if (ReferenceEquals(variables[known], @base) || FactorEqualityComparer.Instance.Equals(variables[known], @base)) index = known;
            }

            if (index < 0 && (ExpressionResourceBudget.UserCodeReachable || !IsAtomicBase(@base))) return false;
        }

        if (index < 0)
        {
            if (variables.Count >= PolynomialMaxVariables) return false;
            variables.Add(@base);
            index = variables.Count - 1;
        }

        exponent = power;
        return true;
    }
    /// <summary>Reads a coefficient of the projection: a finite integral <see cref="double"/> of magnitude at most 2^53.</summary>
    /// <param name="constant">The constant.</param>
    /// <param name="coefficient">Receives the exact value.</param>
    /// <returns><see langword="true"/> within the domain.</returns>
    private static bool TryReadPolynomialCoefficient(ConstantExpression constant, out BigInteger coefficient)
    {
        coefficient = BigInteger.Zero;
        if (constant.Type != typeof(double) || constant.Value is not double value) return false;
        if (!double.IsFinite(value) || Math.Abs(value) > MultiplicativeMaxExponent || Math.Floor(value) != value) return false;
        coefficient = new BigInteger(value);
        return true;
    }

    /// <summary>The degree of a non-empty sparse polynomial.</summary>
    /// <param name="polynomial">The polynomial.</param>
    /// <returns>Its largest exponent.</returns>
    private static int Degree(SortedDictionary<int, BigInteger> polynomial)
    {
        int degree = 0;
        foreach (int key in polynomial.Keys) degree = key;
        return degree;
    }

    // ------------------------------------------------------------------------------------------------ D2–D9: factoring

    /// <summary>One factor of the result: a primitive polynomial with a positive leading coefficient, and its multiplicity.</summary>
    /// <param name="Polynomial">The factor.</param>
    /// <param name="Multiplicity">Its multiplicity.</param>
    internal readonly record struct PolynomialFactor(SortedDictionary<int, BigInteger> Polynomial, int Multiplicity);

    /// <summary>
    /// Factors a projected polynomial and builds the product, or returns <see langword="null"/> when no root, substitution or identity
    /// splits it (the content and the lowest power alone are the global factoring's, D2, and keep the historical result).
    /// </summary>
    /// <param name="variable">The variable.</param>
    /// <param name="polynomial">The polynomial.</param>
    /// <returns>The factorization, or <see langword="null"/>.</returns>
    private static PolynomialFactorization? TryFactorPolynomial(Expression variable, SortedDictionary<int, BigInteger> polynomial)
    {
        // D2: the content (sign of the leading coefficient included) and the lowest power.
        BigInteger content = BigInteger.Zero;
        foreach (BigInteger value in polynomial.Values) content = BigInteger.GreatestCommonDivisor(content, value);
        if (polynomial[Degree(polynomial)].Sign < 0) content = -content;
        int lowest = int.MaxValue;
        foreach (int key in polynomial.Keys) lowest = Math.Min(lowest, key);
        var primitive = new SortedDictionary<int, BigInteger>();
        foreach (KeyValuePair<int, BigInteger> entry in polynomial) primitive[entry.Key - lowest] = entry.Value / content;

        var factors = new List<PolynomialFactor>();
        bool split = false;
        var work = new Stack<(SortedDictionary<int, BigInteger> Polynomial, int Multiplicity)>();
        work.Push((primitive, 1));
        while (work.Count > 0)
        {
            (SortedDictionary<int, BigInteger> current, int multiplicity) = work.Pop();
            if (Degree(current) <= 1)
            {
                if (Degree(current) == 1) factors.Add(new PolynomialFactor(current, multiplicity));
                continue;
            }

            // A split that grows the tree by more than three terms is not taken (x ** 50 - 1 keeps its two terms rather than the 50 of
            // its quotient by x - 1); u ** 3 - v ** 3 grows by exactly three. A quartic may grow to the six terms of two quadratics or of a
            // linear and a cubic factor (x ** 4 + 4 = (x ** 2 - 2 * x + 2) * (x ** 2 + 2 * x + 2), M4-Q).
            List<PolynomialFactor>? pieces = TrySplit(current);
            if (pieces is not null)
            {
                int grown = 0;
                foreach (PolynomialFactor piece in pieces) grown += piece.Polynomial.Count;
                int allowed = Degree(current) == 4 ? Math.Max(current.Count + 3, 6) : current.Count + 3;
                if (grown > allowed) pieces = null;
            }

            if (pieces is null)
            {
                factors.Add(new PolynomialFactor(current, multiplicity));
                continue;
            }

            split = true;
            foreach (PolynomialFactor piece in pieces) work.Push((piece.Polynomial, piece.Multiplicity * multiplicity));
        }

        if (!split || !IsExactCoefficient(content)) return null;
        foreach (PolynomialFactor factor in factors)
        {
            foreach (BigInteger value in factor.Polynomial.Values) if (!IsExactCoefficient(value)) return null;
        }

        return new PolynomialFactorization(variable, content, lowest, MergeEqualFactors(factors));
    }

    /// <summary>
    /// Splits a primitive polynomial of degree at least 2 with <c>P(0) ≠ 0</c>: by the substitution <c>u = x ** g</c> (D6), by its rational
    /// roots (D4 discriminant at degree 2, D5 bounded divisors at degree 3, D9 integer roots in <c>-10..10</c>), at degree 4 by a factor
    /// of degree 1 or 2 interpolated from its values (M4-Q), or not at all.
    /// </summary>
    /// <param name="polynomial">The polynomial.</param>
    /// <returns>The pieces (each with its multiplicity), or <see langword="null"/>.</returns>
    private static List<PolynomialFactor>? TrySplit(SortedDictionary<int, BigInteger> polynomial)
    {
        // D6: u = x ** g, g the divisor of every exponent; the factors in u are rebuilt in x and split again.
        int step = 0;
        foreach (int key in polynomial.Keys) step = (int)BigInteger.GreatestCommonDivisor(step, key);
        // Every divisor of g that leaves a reduced degree of at least 2, largest first (x ** 4 - 1: u = x ** 2, as u = x ** 4 gives u - 1).
        for (int divisor = step; divisor > 1; divisor--)
        {
            if (step % divisor != 0 || Degree(polynomial) / divisor < 2) continue;
            var reduced = new SortedDictionary<int, BigInteger>();
            foreach (KeyValuePair<int, BigInteger> entry in polynomial) reduced[entry.Key / divisor] = entry.Value;
            // A reduced polynomial that does not split (u - 1 for x ** 4 - 1) leaves the roots of x itself to the search below.
            List<PolynomialFactor>? inner = TrySplit(reduced);
            if (inner is not null)
            {
                var expanded = new List<PolynomialFactor>(inner.Count);
                foreach (PolynomialFactor piece in inner)
                {
                    var back = new SortedDictionary<int, BigInteger>();
                    foreach (KeyValuePair<int, BigInteger> entry in piece.Polynomial) back[entry.Key * divisor] = entry.Value;
                    expanded.Add(new PolynomialFactor(back, piece.Multiplicity));
                }

                return expanded;
            }
        }

        int degree = Degree(polynomial);
        if (degree == 2) return TrySplitQuadratic(polynomial);
        foreach ((BigInteger p, BigInteger q) in RootCandidates(polynomial, degree))
        {
            if (!IsRoot(polynomial, p, q)) continue;
            var root = new SortedDictionary<int, BigInteger> { [0] = -p, [1] = q };
            SortedDictionary<int, BigInteger> remainder = polynomial;
            int multiplicity = 0;
            while (Degree(remainder) >= 1 && IsRoot(remainder, p, q) && TryDivideByRoot(remainder, p, q) is { } quotient)
            {
                remainder = quotient;
                multiplicity++;
            }

            if (multiplicity == 0) continue;
            var pieces = new List<PolynomialFactor> { new(root, multiplicity) };
            if (Degree(remainder) >= 1) pieces.Add(new PolynomialFactor(remainder, 1));
            return pieces;
        }

        return degree == 4 ? TrySplitQuartic(polynomial) : null;
    }

    /// <summary>D4: <c>a x² + b x + c</c> splits over the rationals when its discriminant is an exact square.</summary>
    /// <param name="polynomial">The primitive quadratic.</param>
    /// <returns>The two linear pieces (one with multiplicity 2 for a double root), or <see langword="null"/>.</returns>
    private static List<PolynomialFactor>? TrySplitQuadratic(SortedDictionary<int, BigInteger> polynomial)
    {
        BigInteger a = polynomial[2];
        BigInteger b = polynomial.TryGetValue(1, out BigInteger linear) ? linear : BigInteger.Zero;
        BigInteger c = polynomial.TryGetValue(0, out BigInteger constant) ? constant : BigInteger.Zero;
        BigInteger discriminant = b * b - 4 * a * c;
        if (discriminant.Sign < 0 || !TryExactSquareRoot(discriminant, out BigInteger root)) return null;

        // Roots (-b ± root) / (2a), each reduced to a primitive linear factor q x - p.
        SortedDictionary<int, BigInteger> Linear(BigInteger numerator)
        {
            BigInteger denominator = 2 * a;
            BigInteger divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
            BigInteger p = numerator / divisor, q = denominator / divisor;
            if (q.Sign < 0)
            {
                p = -p;
                q = -q;
            }

            return new SortedDictionary<int, BigInteger> { [0] = -p, [1] = q };
        }

        if (root.IsZero) return [new PolynomialFactor(Linear(-b), 2)];
        SortedDictionary<int, BigInteger> first = Linear(-b + root), second = Linear(-b - root);

        // The product of the two primitive factors is a x² + b x + c up to a unit, as a is the product of their leading coefficients
        // (Gauss's lemma on a primitive polynomial).
        return [new PolynomialFactor(first, 1), new PolynomialFactor(second, 1)];
    }

    /// <summary>The exact square root of a non-negative integer, when it is a square.</summary>
    /// <param name="value">The integer.</param>
    /// <param name="root">Receives its root.</param>
    /// <returns><see langword="true"/> for a square.</returns>
    private static bool TryExactSquareRoot(BigInteger value, out BigInteger root)
    {
        ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
        if (value.IsZero)
        {
            root = BigInteger.Zero;
            return true;
        }

        // Newton's iteration on the integers, from an upper bound.
        BigInteger x = BigInteger.One << (int)((value.GetBitLength() + 1) / 2);
        while (true)
        {
            BigInteger y = (x + value / x) >> 1;
            if (y >= x) break;
            x = y;
        }

        root = x;
        return x * x == value;
    }

    /// <summary>
    /// The candidate roots <c>p / q</c> of a primitive polynomial: the integers of <c>-10..10</c> dividing the constant coefficient
    /// (D9), then, at degree 3, the other fractions of the bounded divisors of the extreme coefficients (D5), the integers beyond 10
    /// included (the rational root theorem keeps degree 3 complete within its bound).
    /// </summary>
    /// <param name="polynomial">The polynomial, <c>P(0) ≠ 0</c>.</param>
    /// <param name="degree">Its degree.</param>
    /// <returns>The candidates, smallest magnitude first.</returns>
    private static IEnumerable<(BigInteger P, BigInteger Q)> RootCandidates(SortedDictionary<int, BigInteger> polynomial, int degree)
    {
        BigInteger constant = BigInteger.Abs(polynomial[0]);
        for (int magnitude = 1; magnitude <= PolynomialRootBound; magnitude++)
        {
            if (!(constant % magnitude).IsZero) continue;
            yield return (magnitude, BigInteger.One);
            yield return (-magnitude, BigInteger.One);
        }

        if (degree != 3) yield break;
        BigInteger leading = polynomial[degree];
        if (constant > PolynomialDivisorBound || leading > PolynomialDivisorBound || !TryReservePolynomialSearch(PolynomialSearchPreparation)) yield break;
        List<long> numerators = Divisors((long)constant), denominators = Divisors((long)leading);
        if (!TryReservePolynomialSearch(2L * numerators.Count * denominators.Count * polynomial.Count)) yield break;
        foreach (long q in denominators)
        {
            foreach (long p in numerators)
            {
                if (q == 1 && p <= PolynomialRootBound) continue;
                if (!BigInteger.GreatestCommonDivisor(p, q).IsOne) continue;
                yield return (p, q);
                yield return (-p, q);
            }
        }
    }

    /// <summary>The positive divisors of a positive integer at most 10^6, by trial division.</summary>
    /// <param name="value">The integer.</param>
    /// <returns>The divisors, ascending.</returns>
    private static List<long> Divisors(long value)
    {
        var small = new List<long>();
        var large = new List<long>();
        for (long d = 1; d * d <= value; d++)
        {
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            if (value % d != 0) continue;
            small.Add(d);
            if (d * d != value) large.Add(value / d);
        }

        large.Reverse();
        small.AddRange(large);
        return small;
    }

    /// <summary>Whether <c>p / q</c> is a root: <c>Σ aᵢ pⁱ q^(n-i) = 0</c>, exactly.</summary>
    /// <param name="polynomial">The polynomial.</param>
    /// <param name="p">The numerator.</param>
    /// <param name="q">The positive denominator.</param>
    /// <returns><see langword="true"/> for a root.</returns>
    private static bool IsRoot(SortedDictionary<int, BigInteger> polynomial, BigInteger p, BigInteger q)
    {
        int degree = Degree(polynomial);
        BigInteger sum = BigInteger.Zero;
        foreach (KeyValuePair<int, BigInteger> entry in polynomial)
        {
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            sum += entry.Value * BigInteger.Pow(p, entry.Key) * BigInteger.Pow(q, degree - entry.Key);
        }

        return sum.IsZero;
    }

    /// <summary>
    /// Synthetic division by <c>q x - p</c> of a polynomial that has the root <c>p / q</c>: the exact integral quotient, or
    /// <see langword="null"/> when it would hold more than 64 terms (a sparse high-degree polynomial is not densified).
    /// </summary>
    /// <param name="polynomial">The dividend.</param>
    /// <param name="p">The numerator of the root.</param>
    /// <param name="q">Its positive denominator.</param>
    /// <returns>The quotient, or <see langword="null"/>.</returns>
    private static SortedDictionary<int, BigInteger>? TryDivideByRoot(SortedDictionary<int, BigInteger> polynomial, BigInteger p, BigInteger q)
    {
        int degree = Degree(polynomial);
        var quotient = new SortedDictionary<int, BigInteger>();
        BigInteger carry = BigInteger.Zero;
        for (int exponent = degree; exponent >= 1; exponent--)
        {
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            BigInteger coefficient = (polynomial.TryGetValue(exponent, out BigInteger value) ? value : BigInteger.Zero) + carry;
            BigInteger next = BigInteger.DivRem(coefficient, q, out BigInteger remainder);
            if (!remainder.IsZero) return null;
            if (!next.IsZero)
            {
                quotient[exponent - 1] = next;
                if (quotient.Count > PolynomialMaxQuotientTerms) return null;
            }

            carry = next * p;
        }

        BigInteger last = (polynomial.TryGetValue(0, out BigInteger constant) ? constant : BigInteger.Zero) + carry;
        return last.IsZero && quotient.Count > 0 ? quotient : null;
    }

    // ------------------------------------------------------------------------------------------------ M4-Q: degree 4

    /// <summary>
    /// Splits a primitive quartic without an integer root in <c>-10..10</c> (Kronecker's method on bounded values): a factor of degree
    /// <c>k</c> (1, then 2) takes at <c>k + 1</c> integers <c>t</c> of <c>-10..10</c> a divisor of <c>P(t)</c>; every choice of divisors
    /// is interpolated, and a candidate with integral coefficients that divides <c>P</c> exactly is a factor. A quartic is reducible
    /// over the rationals exactly when it has a factor of degree 1 or 2, so the search is complete within its bounds.
    /// </summary>
    /// <param name="polynomial">The primitive quartic, positive leading coefficient, <c>P(0) ≠ 0</c>.</param>
    /// <returns>The two pieces (one with multiplicity 2 for a square), or <see langword="null"/>.</returns>
    private static List<PolynomialFactor>? TrySplitQuartic(SortedDictionary<int, BigInteger> polynomial)
    {
        if (!TryReservePolynomialSearch(PolynomialSearchPreparation)) return null;

        // The values at -10..10, the smallest magnitudes first (the fewest divisors), of magnitude at most 10^6 (divisors enumerable).
        var points = new List<(long T, BigInteger Value)>();
        for (long t = -PolynomialRootBound; t <= PolynomialRootBound; t++)
        {
            BigInteger value = EvaluatePolynomial(polynomial, t);
            if (value.IsZero) return null;
            if (BigInteger.Abs(value) <= PolynomialDivisorBound) points.Add((t, value));
        }

        points.Sort((left, right) =>
        {
            int byValue = BigInteger.Abs(left.Value).CompareTo(BigInteger.Abs(right.Value));
            if (byValue != 0) return byValue;
            int byPoint = Math.Abs(left.T).CompareTo(Math.Abs(right.T));
            return byPoint != 0 ? byPoint : left.T.CompareTo(right.T);
        });

        for (int factorDegree = 1; factorDegree <= 2; factorDegree++)
        {
            if (TryFindKroneckerFactor(polynomial, points, factorDegree) is not { } factor) continue;
            SortedDictionary<int, BigInteger> quotient = TryDividePolynomial(polynomial, factor)!;
            if (SamePolynomial(factor, quotient)) return [new PolynomialFactor(factor, 2)];
            return [new PolynomialFactor(factor, 1), new PolynomialFactor(quotient, 1)];
        }

        return null;
    }

    /// <summary>
    /// The first primitive factor of degree <paramref name="factorDegree"/> of <paramref name="polynomial"/> interpolated through divisors
    /// of its values at the first <c>k + 1</c> points, or <see langword="null"/> (none, too few points, or more than 65,536 candidates).
    /// </summary>
    /// <param name="polynomial">The primitive polynomial.</param>
    /// <param name="points">The evaluation points with their non-zero values, the chosen ones first.</param>
    /// <param name="factorDegree">The degree <c>k</c> of the factor.</param>
    /// <returns>The factor, positive leading coefficient, or <see langword="null"/>.</returns>
    private static SortedDictionary<int, BigInteger>? TryFindKroneckerFactor(SortedDictionary<int, BigInteger> polynomial, List<(long T, BigInteger Value)> points, int factorDegree)
    {
        int count = factorDegree + 1;
        if (points.Count < count) return null;
        var divisors = new List<long>[count];
        long candidates = 1L << factorDegree;
        for (int i = 0; i < count; i++)
        {
            divisors[i] = Divisors((long)BigInteger.Abs(points[i].Value));
            candidates *= divisors[i].Count;
            if (candidates > PolynomialKroneckerCandidates) return null;
        }

        // Reserved as a whole, then completed with the cost of the checks of the candidates that survive the interpolation.
        if (!TryReservePolynomialSearch(candidates * count)) return null;
        ExpressionResourceBudget.Session session = ExpressionResourceBudget.ActiveSession!;

        // Lagrange: g = Σ vᵢ Nᵢ / Dᵢ with Nᵢ = Π (x - tⱼ), Dᵢ = Π (tᵢ - tⱼ); scaled by L = lcm |Dᵢ| to stay integral.
        var scaled = new BigInteger[count][];
        BigInteger lcm = BigInteger.One;
        var bases = new (BigInteger[] Numerator, BigInteger Denominator)[count];
        for (int i = 0; i < count; i++)
        {
            BigInteger[] numerator = [BigInteger.One];
            BigInteger denominator = BigInteger.One;
            for (int j = 0; j < count; j++)
            {
                if (j == i) continue;
                var next = new BigInteger[numerator.Length + 1];
                for (int m = 0; m < numerator.Length; m++)
                {
                    next[m + 1] += numerator[m];
                    next[m] -= points[j].T * numerator[m];
                }

                numerator = next;
                denominator *= points[i].T - points[j].T;
            }

            bases[i] = (numerator, denominator);
            BigInteger magnitude = BigInteger.Abs(denominator);
            lcm = lcm / BigInteger.GreatestCommonDivisor(lcm, magnitude) * magnitude;
        }

        for (int i = 0; i < count; i++)
        {
            BigInteger factor = lcm / bases[i].Denominator;
            scaled[i] = new BigInteger[count];
            for (int m = 0; m < count; m++) scaled[i][m] = bases[i].Numerator[m] * factor;
        }

        BigInteger leading = polynomial[Degree(polynomial)], constant = polynomial[0];
        var coefficients = new BigInteger[count];
        for (long candidate = 0; candidate < candidates; candidate++)
        {
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(count);

            // Mixed radix: the divisor of every point, the sign of every point but the first (g and -g divide alike).
            long rest = candidate;
            Array.Clear(coefficients);
            for (int i = 0; i < count; i++)
            {
                long divisor = divisors[i][(int)(rest % divisors[i].Count)];
                rest /= divisors[i].Count;
                if (i > 0)
                {
                    if ((rest & 1) == 1) divisor = -divisor;
                    rest >>= 1;
                }

                for (int m = 0; m < count; m++) coefficients[m] += divisor * scaled[i][m];
            }

            SortedDictionary<int, BigInteger>? factor = TryReadKroneckerCandidate(coefficients, lcm, factorDegree, leading, constant);
            if (factor is null) continue;
            long checks = session.StructuralVisits;
            bool divides = DividesAtEveryPoint(factor, polynomial, points, count) && TryDividePolynomial(polynomial, factor) is not null;
            session.PolynomialSearchVisits += session.StructuralVisits - checks;
            if (divides) return factor;
        }

        return null;
    }

    /// <summary>
    /// The candidate <c>(Σ vᵢ Sᵢ) / L</c> as a primitive integral polynomial of exact degree <paramref name="factorDegree"/>, positive
    /// leading coefficient, whose extreme coefficients divide those of the polynomial, or <see langword="null"/>.
    /// </summary>
    /// <param name="scaledCoefficients">The scaled coefficients, constant first.</param>
    /// <param name="lcm">The scale <c>L</c>.</param>
    /// <param name="factorDegree">The degree of the factor.</param>
    /// <param name="leading">The leading coefficient of the polynomial.</param>
    /// <param name="constant">Its constant coefficient.</param>
    /// <returns>The candidate, or <see langword="null"/>.</returns>
    private static SortedDictionary<int, BigInteger>? TryReadKroneckerCandidate(BigInteger[] scaledCoefficients, BigInteger lcm, int factorDegree, BigInteger leading, BigInteger constant)
    {
        var values = new BigInteger[scaledCoefficients.Length];
        BigInteger content = BigInteger.Zero;
        for (int m = 0; m < values.Length; m++)
        {
            values[m] = BigInteger.DivRem(scaledCoefficients[m], lcm, out BigInteger remainder);
            if (!remainder.IsZero) return null;
            content = BigInteger.GreatestCommonDivisor(content, values[m]);
        }

        if (values[factorDegree].IsZero || values[0].IsZero || !content.IsOne) return null;
        if (values[factorDegree].Sign < 0)
        {
            for (int m = 0; m < values.Length; m++) values[m] = -values[m];
        }

        if (!(leading % values[factorDegree]).IsZero || !(constant % values[0]).IsZero) return null;
        var factor = new SortedDictionary<int, BigInteger>();
        for (int m = 0; m < values.Length; m++)
        {
            if (!values[m].IsZero) factor[m] = values[m];
        }

        return factor;
    }

    /// <summary>Whether <c>g(t)</c> divides <c>P(t)</c> at every evaluated point beyond the interpolation points (a cheap filter).</summary>
    /// <param name="factor">The candidate <c>g</c>.</param>
    /// <param name="polynomial">The polynomial <c>P</c>.</param>
    /// <param name="points">The evaluated points.</param>
    /// <param name="first">The first point not used by the interpolation.</param>
    /// <returns><see langword="true"/> when every value divides.</returns>
    private static bool DividesAtEveryPoint(SortedDictionary<int, BigInteger> factor, SortedDictionary<int, BigInteger> polynomial, List<(long T, BigInteger Value)> points, int first)
    {
        for (int i = first; i < points.Count; i++)
        {
            BigInteger value = EvaluatePolynomial(factor, points[i].T);
            if (value.IsZero || !(points[i].Value % value).IsZero) return false;
        }

        return true;
    }

    /// <summary>The exact value of a sparse polynomial at an integer.</summary>
    /// <param name="polynomial">The polynomial.</param>
    /// <param name="t">The integer.</param>
    /// <returns>The value.</returns>
    private static BigInteger EvaluatePolynomial(SortedDictionary<int, BigInteger> polynomial, long t)
    {
        BigInteger sum = BigInteger.Zero;
        foreach (KeyValuePair<int, BigInteger> entry in polynomial)
        {
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            sum += entry.Value * BigInteger.Pow(t, entry.Key);
        }

        return sum;
    }

    /// <summary>The exact integral quotient of two polynomials, or <see langword="null"/> when the division leaves a remainder.</summary>
    /// <param name="dividend">The dividend (degree at most 4 here).</param>
    /// <param name="divisor">The divisor.</param>
    /// <returns>The quotient, or <see langword="null"/>.</returns>
    private static SortedDictionary<int, BigInteger>? TryDividePolynomial(SortedDictionary<int, BigInteger> dividend, SortedDictionary<int, BigInteger> divisor)
    {
        int n = Degree(dividend), k = Degree(divisor);
        if (k > n) return null;
        var remainder = new BigInteger[n + 1];
        foreach (KeyValuePair<int, BigInteger> entry in dividend) remainder[entry.Key] = entry.Value;
        BigInteger head = divisor[k];
        var quotient = new SortedDictionary<int, BigInteger>();
        for (int i = n - k; i >= 0; i--)
        {
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            BigInteger coefficient = BigInteger.DivRem(remainder[i + k], head, out BigInteger rest);
            if (!rest.IsZero) return null;
            if (coefficient.IsZero) continue;
            quotient[i] = coefficient;
            foreach (KeyValuePair<int, BigInteger> entry in divisor) remainder[i + entry.Key] -= coefficient * entry.Value;
        }

        foreach (BigInteger value in remainder)
        {
            if (!value.IsZero) return null;
        }

        return quotient.Count > 0 ? quotient : null;
    }

    /// <summary>Whether two sparse polynomials are equal.</summary>
    /// <param name="left">The first polynomial.</param>
    /// <param name="right">The second polynomial.</param>
    /// <returns><see langword="true"/> when every coefficient agrees.</returns>
    private static bool SamePolynomial(SortedDictionary<int, BigInteger> left, SortedDictionary<int, BigInteger> right)
    {
        if (left.Count != right.Count) return false;
        foreach (KeyValuePair<int, BigInteger> entry in left)
        {
            if (!right.TryGetValue(entry.Key, out BigInteger value) || value != entry.Value) return false;
        }

        return true;
    }

    /// <summary>Merges equal factors (<c>(x² + x + 1)</c> found twice) into one with the summed multiplicity.</summary>
    /// <param name="factors">The factors.</param>
    /// <returns>The merged factors.</returns>
    private static List<PolynomialFactor> MergeEqualFactors(List<PolynomialFactor> factors)
    {
        var merged = new List<PolynomialFactor>(factors.Count);
        foreach (PolynomialFactor factor in factors)
        {
            int index = merged.FindIndex(existing => SamePolynomial(existing.Polynomial, factor.Polynomial));
            if (index < 0) merged.Add(factor);
            else merged[index] = merged[index] with { Multiplicity = merged[index].Multiplicity + factor.Multiplicity };
        }

        return merged;
    }

    // ------------------------------------------------------------------------------------------------ reconstruction
    /// <summary>
    /// Builds <c>content * x ** lowest * Π factorᵏ</c> in the canonical forms of the engine: each factor as its canonical sum (constant
    /// first, then ascending powers, <c>-2 + x</c>, <c>-1 + (2 * x)</c>), a multiplicity as a power, the coefficient leading.
    /// </summary>
    /// <param name="variable">The parameter.</param>
    /// <param name="content">The signed content.</param>
    /// <param name="lowest">The lowest exponent.</param>
    /// <param name="factors">The primitive factors with their multiplicities.</param>
    /// <returns>The product.</returns>
    private Expression BuildFactoredPolynomial(Expression variable, BigInteger content, int lowest, List<PolynomialFactor> factors)
    {
        // An atomic variable (M4-A) is simplified once, as the engine would leave it, and shared by every factor (inert, so a DAG).
        if (variable is not ParameterExpression) variable = TransformCore(variable);

        // A deterministic order, which the canonical product keeps between factors of equal keys: simple factors first, by degree, then by constant coefficient.
        factors.Sort((left, right) =>
        {
            int byMultiplicity = (left.Multiplicity > 1).CompareTo(right.Multiplicity > 1);
            if (byMultiplicity != 0) return byMultiplicity;
            int byDegree = Degree(left.Polynomial).CompareTo(Degree(right.Polynomial));
            if (byDegree != 0) return byDegree;
            BigInteger l = left.Polynomial.TryGetValue(0, out BigInteger a) ? a : BigInteger.Zero, r = right.Polynomial.TryGetValue(0, out BigInteger b) ? b : BigInteger.Zero;
            int byConstant = l.CompareTo(r);
            if (byConstant != 0) return byConstant;
            // Same degree and constant (x ** 2 - 2 * x + 2 and x ** 2 + 2 * x + 2): the coefficients from the linear one upward.
            for (int exponent = 1; exponent <= Degree(left.Polynomial); exponent++)
            {
                BigInteger lc = left.Polynomial.TryGetValue(exponent, out BigInteger c1) ? c1 : BigInteger.Zero, rc = right.Polynomial.TryGetValue(exponent, out BigInteger c2) ? c2 : BigInteger.Zero;
                int byCoefficient = lc.CompareTo(rc);
                if (byCoefficient != 0) return byCoefficient;
            }

            return 0;
        });

        var parts = new List<Expression>(factors.Count + 1);
        if (lowest > 0) parts.Add(Power(variable, lowest));
        foreach (PolynomialFactor factor in factors)
        {
            Expression sum = BuildPolynomialSum(variable, factor.Polynomial);
            if (Degree(factor.Polynomial) >= 2) sum = TransformCore(sum);
            parts.Add(factor.Multiplicity == 1 ? sum : Expression.Power(sum, Expression.Constant((double)factor.Multiplicity)));
        }

        // The canonical product of the engine, so the next call keeps the order; the sign of a unit content is a negation (M3).
        Expression result = parts.Count == 1 ? parts[0] : BuildCanonicalProduct(parts, record: false);
        if (content.IsOne) return result;
        if (content == BigInteger.MinusOne) return Expression.Negate(result);
        return Expression.Multiply(Expression.Constant((double)content), result);
    }

    /// <summary>The canonical sum of a factor: constant first, then ascending powers, each <c>c * x ** k</c> or <c>x ** k</c>.</summary>
    /// <param name="variable">The parameter.</param>
    /// <param name="polynomial">The factor.</param>
    /// <returns>The sum.</returns>
    private static Expression BuildPolynomialSum(Expression variable, SortedDictionary<int, BigInteger> polynomial)
    {
        var terms = new List<Expression>(polynomial.Count);
        foreach (KeyValuePair<int, BigInteger> entry in polynomial)
        {
            if (entry.Key == 0)
            {
                terms.Add(Expression.Constant((double)entry.Value));
                continue;
            }

            Expression power = Power(variable, entry.Key);
            terms.Add(entry.Value.IsOne ? power : Expression.Multiply(Expression.Constant((double)entry.Value), power));
        }

        Expression sum = terms[^1];
        for (int index = terms.Count - 2; index >= 0; index--) sum = Expression.Add(terms[index], sum);
        return sum;
    }

    /// <summary><c>x</c> or <c>x ** k</c>.</summary>
    /// <param name="variable">The parameter.</param>
    /// <param name="exponent">The exponent, at least 1.</param>
    /// <returns>The power.</returns>
    private static Expression Power(Expression variable, int exponent)
        => exponent == 1 ? variable : Expression.Power(variable, Expression.Constant((double)exponent));
}
