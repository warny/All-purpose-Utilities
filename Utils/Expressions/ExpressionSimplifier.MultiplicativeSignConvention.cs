using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The multiplicative sign convention (mission SIGN-QC, <c>docs/expressions/SimplifierFlatten.md</c> §35): the sign of a product or
/// of a floating-point quotient is carried, whenever possible, by an existing admitted numeric coefficient (the coefficient of the
/// product, of the numerator, then of the denominator), and an outer negation is kept only when no admitted coefficient can carry it.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="MultiplicativeSignVariant"/>.</summary>
    [ThreadStatic]
    private static int t_multiplicativeSignVariant;

    /// <summary>
    /// Gets or sets, for this thread, the experimental variant of the convention (audits only): <c>0</c> REF (off), <c>1</c> C (the
    /// historical C2-F: products, <see cref="BuildNegation"/> included), <c>2</c> Q (quotients only), <c>3</c> QC (products and
    /// quotients after F2, <see cref="BuildNegation"/> kept logical), <c>4</c> QC-M (the coefficient before F2), <c>5</c> QC-B (QC with
    /// the absorption in <see cref="BuildNegation"/>), <c>6</c> C-L (products only, <see cref="BuildNegation"/> kept logical).
    /// </summary>
    internal static int MultiplicativeSignVariant
    {
        get => t_multiplicativeSignVariant;
        set => t_multiplicativeSignVariant = value;
    }

    /// <summary>Whether the negations of products with an admitted coefficient are absorbed.</summary>
    private static bool AbsorbsNegatedProducts => t_multiplicativeSignVariant is 1 or 3 or 4 or 5 or 6;

    /// <summary>Whether <see cref="BuildNegation"/> absorbs too (the historical C2-F).</summary>
    private static bool AbsorbsInLogicalNegation => t_multiplicativeSignVariant is 1 or 5;

    /// <summary>Whether quotients are normalized.</summary>
    private static bool NormalizesQuotients => t_multiplicativeSignVariant is 2 or 3 or 4 or 5;

    /// <summary>Whether the coefficient is tried before F2.</summary>
    private static bool CoefficientBeforeF2 => t_multiplicativeSignVariant == 4;

    /// <summary>
    /// Applies the convention to the negation of <paramref name="operand"/> (a finalized <c>Negate</c> node or a negation a rule
    /// builds): a product with an admitted coefficient takes the sign in its coefficient, a quotient in its numerator or
    /// denominator coefficient.
    /// </summary>
    /// <param name="operand">The operand of the negation, prepared.</param>
    /// <param name="result">Receives the negation without its node, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the negation is replaced.</returns>
    private bool TryCarryNegationInCoefficient(Expression operand, [NotNullWhen(true)] out Expression? result)
    {
        result = null;
        if (t_multiplicativeSignVariant == 0 || !StabilizesRebuiltForms || t_dualSignConventionDisabled) return false;
        if (AbsorbsNegatedProducts && TryAbsorbNegatedProduct(operand, out result)) return true;
        return NormalizesQuotients && operand is BinaryExpression { NodeType: ExpressionType.Divide } division
            && TryNormalizeQuotientSign(division, division.Left, division.Right, outerNegated: true, out result);
    }

    /// <summary>
    /// Absorbs the ordinary negation of a product with an admitted direct coefficient into the coefficient (C2):
    /// <c>-(2 * x)</c> gives <c>-2 * x</c>, <c>-(-2 * x)</c> gives <c>2 * x</c>.
    /// </summary>
    /// <param name="operand">The operand of an ordinary <c>Negate</c> node.</param>
    /// <param name="absorbed">Receives the product, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the negation is absorbed.</returns>
    private bool TryAbsorbNegatedProduct(Expression operand, [NotNullWhen(true)] out Expression? absorbed)
    {
        absorbed = null;
        if (!TryNegateDirectCoefficient(operand, out BinaryExpression? negated)) return false;
        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.NegatedProductSuspensions++;
            return false;
        }

        if (statistics is not null) statistics.NegatedProductsAbsorbed++;
        absorbed = negated;
        return true;
    }

    /// <summary>
    /// Applies the convention to a floating-point quotient <c>±(left / right)</c>: the parity of the movable signs (the outer
    /// negation, an ordinary negation of either operand, the sign of an admitted coefficient of either operand) is carried by the
    /// numerator's admitted coefficient, else by the denominator's, else by an outer negation.
    /// </summary>
    /// <param name="division">The ordinary division (its type and operator are checked).</param>
    /// <param name="left">The prepared numerator.</param>
    /// <param name="right">The prepared denominator.</param>
    /// <param name="outerNegated">Whether the quotient is negated.</param>
    /// <param name="result">Receives the normalized quotient, or <see langword="null"/> when it is already normalized.</param>
    /// <returns><see langword="true"/> when <paramref name="result"/> replaces the quotient.</returns>
    private bool TryNormalizeQuotientSign(BinaryExpression division, Expression left, Expression right, bool outerNegated, [NotNullWhen(true)] out Expression? result)
    {
        result = null;
        if (!NormalizesQuotients || !StabilizesRebuiltForms || t_dualSignConventionDisabled) return false;
        if (ExpressionOpacity.IsOpaque(left) || ExpressionOpacity.IsOpaque(right)) return false;
        if (!IsOrdinaryBinaryArithmetic(division) || (division.Type != typeof(double) && division.Type != typeof(float))) return false;

        bool negatedLeft = StripNegation(ref left);
        bool negatedRight = StripNegation(ref right);
        CoefficientCarrier numerator = FindCarrier(left, division.Type);
        CoefficientCarrier denominator = FindCarrier(right, division.Type);
        bool parity = outerNegated ^ negatedLeft ^ negatedRight ^ numerator.IsNegative ^ denominator.IsNegative;

        Expression newLeft = left, newRight = right;
        bool outer = false;
        if (numerator.Exists)
        {
            if (!numerator.TryWithSign(parity, out newLeft) || (denominator.Exists && !denominator.TryWithSign(false, out newRight))) return false;
        }
        else if (denominator.Exists)
        {
            if (!denominator.TryWithSign(parity, out newRight)) return false;
        }
        else
        {
            outer = parity;
        }

        bool changed = negatedLeft || negatedRight || !ReferenceEquals(newLeft, left) || !ReferenceEquals(newRight, right) || outer != outerNegated;
        if (!changed) return false;

        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.QuotientSignSuspensions++;
            return false;
        }

        if (statistics is not null) statistics.QuotientSignNormalizations++;
        Expression quotient = ReferenceEquals(newLeft, division.Left) && ReferenceEquals(newRight, division.Right) ? division : Expression.Divide(newLeft, newRight);
        result = outer ? Expression.Negate(quotient) : quotient;
        return true;
    }

    /// <summary>
    /// The dual convention of quotients in an additive canonicalization (Q): a quotient term with an admitted coefficient carries its
    /// additive sign in that coefficient, <c>a - ((2 * x) / y)</c> giving <c>a + ((-2 * x) / y)</c>, the form the finalization gives the
    /// negated quotient; a quotient without an admitted coefficient keeps its additive sign.
    /// </summary>
    /// <param name="terms">The inert signed terms of the canonicalization; updated in place.</param>
    private void NormalizeSubtractedQuotients(List<(Expression Term, bool IsNegative)> terms)
    {
        if (!NormalizesQuotients || !StabilizesRebuiltForms) return;
        for (int index = 0; index < terms.Count; index++)
        {
            (Expression term, bool isNegative) = terms[index];
            if (term is not BinaryExpression { NodeType: ExpressionType.Divide } division) continue;
            if (TryNormalizeQuotientSign(division, division.Left, division.Right, isNegative, out Expression? normalized) && normalized is not UnaryExpression)
            {
                terms[index] = (normalized, false);
            }
        }
    }

    /// <summary>
    /// Finds the admitted coefficient that carries the sign of a floating-point quotient term (Q): the numerator's, else the
    /// denominator's.
    /// </summary>
    /// <param name="term">A term.</param>
    /// <param name="inNumerator">Receives whether the coefficient belongs to the numerator.</param>
    /// <param name="coefficient">Receives the coefficient.</param>
    /// <param name="rest">Receives the other factor of the carrying operand, or <see langword="null"/> for a constant operand.</param>
    /// <param name="other">Receives the other operand of the quotient.</param>
    /// <returns><see langword="true"/> for such a quotient.</returns>
    private static bool TryFindQuotientCarrier(Expression term, out bool inNumerator, [NotNullWhen(true)] out ConstantExpression? coefficient, out Expression? rest, [NotNullWhen(true)] out Expression? other)
    {
        inNumerator = false;
        coefficient = null;
        rest = null;
        other = null;
        if (!NormalizesQuotients || t_dualSignConventionDisabled) return false;
        if (term is not BinaryExpression { NodeType: ExpressionType.Divide } division) return false;
        if (ExpressionOpacity.IsOpaque(division.Left) || ExpressionOpacity.IsOpaque(division.Right)) return false;
        if (!IsOrdinaryBinaryArithmetic(division) || (division.Type != typeof(double) && division.Type != typeof(float))) return false;

        CoefficientCarrier carrier = FindCarrier(division.Left, division.Type);
        inNumerator = carrier.Exists;
        if (!inNumerator) carrier = FindCarrier(division.Right, division.Type);
        if (!carrier.Exists) return false;

        coefficient = carrier.Coefficient;
        rest = carrier.Product is null ? null : carrier.OnLeft ? carrier.Product.Right : carrier.Product.Left;
        other = inNumerator ? division.Right : division.Left;
        return true;
    }

    /// <summary>
    /// The position of an added quotient whose carrying coefficient is negative in the order of an additive canonicalization (Q): the
    /// key of the same quotient with the magnitude of the coefficient, ordered among the subtracted terms, as
    /// <see cref="GetDualOrderingKey"/> orders a product, so the order is that of the value class.
    /// </summary>
    /// <param name="term">The term, added.</param>
    /// <param name="key">Its canonical key.</param>
    /// <param name="scopes">The scope snapshot of the key.</param>
    /// <param name="orderingKey">Receives the key the sort compares.</param>
    /// <returns><see langword="true"/> when the term is ordered as subtracted.</returns>
    private static bool GetQuotientOrderingKey(Expression term, ExpressionCanonicalOrder.KeyNode key, ParameterExpression[][] scopes, out ExpressionCanonicalOrder.KeyNode orderingKey)
    {
        orderingKey = key;
        if (term is not BinaryExpression { NodeType: ExpressionType.Divide } division) return false;
        if (!TryFindQuotientCarrier(term, out bool inNumerator, out ConstantExpression? coefficient, out Expression? rest, out _) || !IsNegativeDualCoefficient(coefficient)) return false;
        if (!TryNegateConstant(coefficient, out ConstantExpression? magnitude) || ExpressionResourceBudget.UserCodeReachable) return false;

        bool derivedKey;
        ExpressionCanonicalOrder.KeyNode? derived;
        if (rest is null)
        {
            derivedKey = ExpressionCanonicalOrder.TryDeriveWithBinaryOperand(key, inNumerator, magnitude, scopes, out derived);
        }
        else
        {
            BinaryExpression product = (BinaryExpression)(inNumerator ? division.Left : division.Right);
            derivedKey = ExpressionCanonicalOrder.TryDeriveWithNestedBinaryOperand(key, inNumerator, ReferenceEquals(product.Left, coefficient), magnitude, scopes, out derived);
        }

        if (!derivedKey) return false;
        orderingKey = derived!;
        return true;
    }

    /// <summary>Whether a term is a floating-point quotient whose carrying coefficient is negative (Q).</summary>
    /// <param name="term">A term.</param>
    /// <returns><see langword="true"/> for such a quotient.</returns>
    private static bool IsQuotientWithNegativeCarrier(Expression term)
        => TryFindQuotientCarrier(term, out _, out ConstantExpression? coefficient, out _, out _) && IsNegativeDualCoefficient(coefficient);

    /// <summary>Removes an ordinary negation from <paramref name="operand"/>, telling whether one was removed.</summary>
    /// <param name="operand">The operand, updated.</param>
    /// <returns><see langword="true"/> when a negation was removed.</returns>
    private static bool StripNegation(ref Expression operand)
    {
        if (operand is UnaryExpression unary && !ExpressionOpacity.IsOpaque(unary.Operand) && IsOrdinaryUnaryNegate(unary))
        {
            operand = unary.Operand;
            return true;
        }

        return false;
    }

    /// <summary>Finds the admitted coefficient of an operand of a quotient: an admitted constant, or a product's direct coefficient.</summary>
    /// <param name="operand">The operand, without its ordinary negation.</param>
    /// <param name="type">The quotient's type.</param>
    /// <returns>The carrier, possibly absent.</returns>
    private static CoefficientCarrier FindCarrier(Expression operand, Type type)
    {
        if (operand is ConstantExpression constant && constant.Type == type && IsDualCoefficient(constant)) return new CoefficientCarrier(operand, null, false, constant);
        if (TryFindDualCoefficient(operand, out BinaryExpression? product, out bool onLeft, out ConstantExpression? coefficient)) return new CoefficientCarrier(operand, product, onLeft, coefficient);
        return default;
    }

    /// <summary>An admitted coefficient of a quotient operand (a constant, or the direct coefficient of a product).</summary>
    /// <param name="Operand">The operand.</param>
    /// <param name="Product">The product, or <see langword="null"/> for a constant operand.</param>
    /// <param name="OnLeft">Whether the coefficient is the left operand of the product.</param>
    /// <param name="Coefficient">The coefficient, or <see langword="null"/> when there is none.</param>
    private readonly record struct CoefficientCarrier(Expression? Operand, BinaryExpression? Product, bool OnLeft, ConstantExpression? Coefficient)
    {
        /// <summary>Gets whether an admitted coefficient exists.</summary>
        public bool Exists => Coefficient is not null;

        /// <summary>Gets whether the coefficient is negative.</summary>
        public bool IsNegative => Coefficient is not null && IsNegativeDualCoefficient(Coefficient);

        /// <summary>Gives the operand with the coefficient of the requested sign (the same instance when it already has it).</summary>
        /// <param name="negative">The requested sign.</param>
        /// <param name="operand">Receives the operand.</param>
        /// <returns><see langword="false"/> when there is no coefficient or its negation is not representable.</returns>
        public bool TryWithSign(bool negative, [NotNullWhen(true)] out Expression? operand)
        {
            operand = Operand;
            if (Coefficient is null || operand is null) return false;
            if (IsNegative == negative) return true;
            if (!TryNegateConstant(Coefficient, out ConstantExpression? opposite)) return false;
            operand = Product is null ? opposite : OnLeft ? Expression.Multiply(opposite, Product.Right) : Expression.Multiply(Product.Left, opposite);
            return true;
        }
    }
}
