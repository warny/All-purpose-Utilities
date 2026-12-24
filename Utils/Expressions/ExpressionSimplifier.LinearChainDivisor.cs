using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Flatten contract change C1 (<c>docs/expressions/SimplifierFlatten.md</c> §46): the greatest common divisor of the coefficients of a
/// linear chain is factored out, with the divisor of mission M2 (phase D, <see cref="TryGetExactMagnitude"/>,
/// <see cref="GreatestCommonDivisor"/>): <c>6*x + 9*y</c> gives <c>3 * ((2 * x) + (3 * y))</c>, <c>6*x + 9</c> gives
/// <c>3 * (3 + (2 * x))</c>, <c>6*x + 6</c> gives <c>6 * (1 + x)</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Historical contract.</b> Until this change a linear chain was canonicalized without merging or factoring anything
/// (<see cref="AdditiveFactoring.None"/>, §3): the global factoring of M2 never saw it, so <c>6*x + 9*y</c> stayed as it was while
/// <c>6*a*x + 9*a*y</c> gave <c>a * (3 * ((2 * x) + (3 * y)))</c>. It stays the default: <see cref="ExpressionSimplifierOptions.CommonDivisorFactoring"/> turns C1 on (D7: a contract change delivered isolated, §46.2).
/// </para>
/// <para>
/// <b>Domain (the numeric contract of M2, D4, unchanged).</b> <see cref="double"/> chains only; every term holds a finite integral
/// coefficient of magnitude at most 2^53 (a constant term is its own coefficient, a term without a numeric coefficient has the
/// coefficient <c>1</c> and stops the search at once); the divisor is greater than <c>1</c>; the magnitudes differ, or a constant
/// term holds one (<c>6*x + 6*y</c> is the equal-coefficient factoring of the historical rules, left to them). Each quotient
/// <c>|c| / g</c> is an exact integer, so <c>g * (c / g)</c> is <c>c</c> bit for bit; the factoring is the distributive identity on
/// exact values, within the reassociation latitude of the symbolic-equivalence contract (S3) for the rounding of the sum.
/// </para>
/// <para>
/// <b>Cost.</b> One pass over the collected terms, one structural visit each, stopped at the first term whose coefficient brings the
/// divisor to <c>1</c>: a long chain without a useful divisor is not analysed further (<c>x + 6*y + …</c> stops at its first term).
/// No search over subsets: the whole chain or nothing.
/// </para>
/// </remarks>
public partial class ExpressionSimplifier
{
    /// <summary>The <see cref="ExpressionSimplifierOptions.CommonDivisorFactoring"/> of the operation running on this thread.</summary>
    [ThreadStatic]
    private static bool t_operationCommonDivisorFactoring;

    /// <summary>Gets whether the running operation applies it: by its options, or by the switch of the audits.</summary>
    private static bool FactorsCommonDivisors => t_operationCommonDivisorFactoring || t_linearChainDivisorEnabled;

    /// <summary>Backing field of <see cref="LinearChainDivisorEnabled"/>.</summary>
    [ThreadStatic]
    private static bool t_linearChainDivisorEnabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the linear chains factor the common divisor of their coefficients (C1 on), whatever the
    /// options (<see cref="ExpressionSimplifierOptions.CommonDivisorFactoring"/> is the public choice, off by default, §46.2): the divisor of a chain is not the composition of the divisors of its levels,
    /// so with C1 on the Flatten result of a chain holding a linear sub-chain is no longer the level by level result (the invariant
    /// of <c>EveryGrouping_GivesTheLevelByLevelResult</c>). Audits and tests only.
    /// </summary>
    internal static bool LinearChainDivisorEnabled
    {
        get => t_linearChainDivisorEnabled;
        set => t_linearChainDivisorEnabled = value;
    }

    /// <summary>
    /// Factors the common divisor out of the collected terms of a linear chain (C1), or returns <see langword="null"/> when the chain
    /// has none (see the remarks of the class).
    /// </summary>
    /// <param name="terms">The collected signed terms of the chain, prepared.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><c>g * (reduced canonical sum)</c>, or <see langword="null"/>.</returns>
    private Expression? TryFactorLinearChainDivisor(List<(Expression Term, bool IsNegative)> terms, Type type)
    {
        if (!FactorsCommonDivisors || t_coefficientGcdDisabled || t_partialChainFactoring || type != typeof(double) || terms.Count < 2) return null;

        long divisor = 0, firstMagnitude = 0;
        bool distinct = false;
        for (int index = 0; index < terms.Count; index++)
        {
            ExpressionResourceBudget.ConsumeIterativeStructuralVisits(1);
            if (!TryReadLinearCoefficient(terms[index].Term, out double coefficient, out _, out _) || !TryGetExactMagnitude(coefficient, out long magnitude)) return null;
            if (index == 0) firstMagnitude = magnitude;
            distinct |= magnitude != firstMagnitude || terms[index].Term is ConstantExpression;
            divisor = GreatestCommonDivisor(divisor, magnitude);
            if (divisor == 1) return null;
        }

        if (!distinct) return null;

        var reduced = new List<(Expression Term, bool IsNegative)>(terms.Count);
        foreach ((Expression term, bool termIsNegative) in terms)
        {
            bool isNegative = termIsNegative;
            TryReadLinearCoefficient(term, out double coefficient, out Expression? rest, out bool coefficientLeft);
            double quotient = coefficient / divisor;
            Expression rebuilt;
            if (rest is null) rebuilt = Expression.Constant(quotient, typeof(double));
            else if (quotient is 1 or -1)
            {
                // -1 * x is the subtracted term x, as the canonical sums write it.
                rebuilt = rest;
                isNegative ^= quotient < 0;
            }
            else
            {
                var product = (BinaryExpression)term;
                rebuilt = coefficientLeft
                    ? product.Update(Expression.Constant(quotient, typeof(double)), product.Conversion, rest)
                    : product.Update(rest, product.Conversion, Expression.Constant(quotient, typeof(double)));
            }

            reduced.Add((rebuilt, isNegative));
        }

        if (t_admissionStatistics is { } statistics) statistics.LinearChainDivisors++;
        Expression sum = CanonicalizeAdditiveTerms(reduced, type, recordMetadata: false, AdditiveFactoring.None);
        return Expression.Multiply(Expression.Constant((double)divisor, typeof(double)), sum);
    }

    /// <summary>
    /// Applies C1 to the linear result of a refused chain (<see cref="FinishRefusedChain"/>), as the next call does when it admits that result:
    /// <c>((-2 - 2) - x) - x</c>, whose constants the levels fold, gives <c>-4 + (-2 * x)</c>, then <c>2 * (-2 + (0 - x))</c> in the same call.
    /// </summary>
    /// <param name="result">The result of the levels: <paramref name="chain"/> or its negation.</param>
    /// <param name="chain">The linear chain.</param>
    /// <param name="negated">Whether <paramref name="result"/> is the negation of <paramref name="chain"/>.</param>
    /// <returns>The factored form, or <paramref name="result"/> when C1 is off or the chain has no common divisor.</returns>
    private Expression FinishLinearChainDivisor(Expression result, BinaryExpression chain, bool negated)
    {
        if (!FactorsCommonDivisors) return result;
        var terms = new List<(Expression Term, bool IsNegative)>();
        CollectAdditiveTermsIteratively(terms, chain, new Stack<(Expression Node, bool IsNegative)>());
        terms.RemoveAll(static term => IsOrdinaryZeroConstant(term.Term));
        if (TryFactorLinearChainDivisor(terms, chain.Type) is not { } factored) return result;
        return negated ? BuildOrientedNegation(factored) : factored;
    }

    /// <summary>
    /// Reads the numeric coefficient of a prepared term of a linear chain: a <see cref="double"/> constant is its own coefficient (no
    /// rest); an ordinary product of a <see cref="double"/> constant and a parameter gives the constant and the parameter; anything
    /// else (a parameter, a product of parameters, a quotient) has no numeric coefficient.
    /// </summary>
    /// <param name="term">The term.</param>
    /// <param name="coefficient">Receives the coefficient.</param>
    /// <param name="rest">Receives the symbolic part, or <see langword="null"/> for a constant term.</param>
    /// <param name="coefficientLeft">Receives whether the coefficient is the left operand of the product.</param>
    /// <returns><see langword="true"/> when the term holds a numeric coefficient.</returns>
    private static bool TryReadLinearCoefficient(Expression term, out double coefficient, out Expression? rest, out bool coefficientLeft)
    {
        coefficient = 0;
        rest = null;
        coefficientLeft = false;
        switch (term)
        {
            case ConstantExpression { Value: double value } constant when constant.Type == typeof(double):
                coefficient = value;
                return true;
            case BinaryExpression { NodeType: ExpressionType.Multiply } product when IsOrdinaryBinaryArithmetic(product) && product.Type == typeof(double):
                if (product.Left is ConstantExpression { Value: double left } leftConstant && leftConstant.Type == typeof(double) && product.Right is ParameterExpression)
                {
                    coefficient = left;
                    rest = product.Right;
                    coefficientLeft = true;
                    return true;
                }

                if (product.Right is ConstantExpression { Value: double right } rightConstant && rightConstant.Type == typeof(double) && product.Left is ParameterExpression)
                {
                    coefficient = right;
                    rest = product.Left;
                    return true;
                }

                return false;
            default:
                return false;
        }
    }
}
