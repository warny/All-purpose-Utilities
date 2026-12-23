using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// Mission M2b — multiplicative completeness (<c>docs/expressions/SimplifierFlatten.md</c> §44): the recognition, inside a multiplicative
/// normal form, of the occurrences of a composite base that a power of the chain already holds (L-16c:
/// <c>(a * b) ** x * Sin(z) * a * b</c> gives <c>(a * b) ** (1 + x) * Sin(z)</c>, whatever the association of the source).
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="CompositeBaseRecognitionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_compositeBaseRecognitionDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether a multiplicative normal form ignores the factors of a composite power base dispersed in
    /// the chain (M2b, A2 off: <c>(a * b) ** x * Sin(z) * a * b</c> keeps <c>a</c> and <c>b</c> apart, as on <c>master</c>
    /// <c>79c946b9</c>). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool CompositeBaseRecognitionDisabled
    {
        get => t_compositeBaseRecognitionDisabled;
        set => t_compositeBaseRecognitionDisabled = value;
    }

    /// <summary>Backing field of <see cref="InverseBaseMultiplicityDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_inverseBaseMultiplicityDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether the inverse factors of the quotient expansion stay atomic in the global factoring (M2b, A3
    /// off: <c>(a / b) ** 2 + a / b</c> shares only <c>a</c>, <c>1 / b ** 2</c> and <c>1 / b</c> being unrelated, as on <c>master</c>
    /// <c>79c946b9</c>). Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool InverseBaseMultiplicityDisabled
    {
        get => t_inverseBaseMultiplicityDisabled;
        set => t_inverseBaseMultiplicityDisabled = value;
    }

    /// <summary>Backing field of <see cref="SumPowerFactoringDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_sumPowerFactoringDisabled;

    /// <summary>
    /// Gets or sets, for this thread, whether a chain holding an integer power of a sum stays refused by the factorable family (M2b, A4
    /// off: <c>(a + b) ** 3 + (a + b) ** 2</c> and <c>(a + b) ** 2 + c * (a + b)</c> keep the levels, as on <c>master</c> <c>79c946b9</c>).
    /// Audits and tests only; <see langword="false"/> by default.
    /// </summary>
    internal static bool SumPowerFactoringDisabled
    {
        get => t_sumPowerFactoringDisabled;
        set => t_sumPowerFactoringDisabled = value;
    }

    /// <summary>
    /// Gets or sets, for this thread, every switch of mission M2b at once (<see cref="CompositeBaseRecognitionDisabled"/>,
    /// <see cref="InverseBaseMultiplicityDisabled"/>, <see cref="SumPowerFactoringDisabled"/>): <see langword="true"/> gives the engine of
    /// <c>master</c> <c>79c946b9</c> for the multiplicative completeness. Reads <see langword="true"/> only when every switch is set.
    /// </summary>
    internal static bool MultiplicativeCompletenessDisabled
    {
        get => t_compositeBaseRecognitionDisabled && t_inverseBaseMultiplicityDisabled && t_sumPowerFactoringDisabled;
        set
        {
            t_compositeBaseRecognitionDisabled = value;
            t_inverseBaseMultiplicityDisabled = value;
            t_sumPowerFactoringDisabled = value;
        }
    }

    /// <summary>
    /// Whether the factorable chain being canonicalized on this thread holds an integer power of a sum (M2b, A4, set by
    /// <see cref="FlattenFactorableChain"/>, saved and reset by the comparison-memo scope of a detached operation): its terms <c>c * S</c>
    /// are then monomials of the base <c>S</c> (<see cref="IsSumPowerMonomial"/>); elsewhere they stay opaque (H, E and the coefficient
    /// paths of M2 rely on it: no redistribution of a factored group).
    /// </summary>
    [ThreadStatic]
    private static bool t_sumPowerChain;

    /// <summary>
    /// Whether <paramref name="factor"/>, the single factor of an opaque term <c>c * S</c>, is a monomial of the base <c>S</c> in a chain
    /// holding a power of a sum (<see cref="t_sumPowerChain"/>): an atomic sum base (<see cref="IsAtomicBase"/>).
    /// </summary>
    /// <param name="factor">The factor of the term, its coefficient set aside.</param>
    /// <returns><see langword="true"/> for such a factor.</returns>
    private static bool IsSumPowerMonomial(Expression factor)
        => t_sumPowerChain && !t_sumPowerFactoringDisabled
            && factor is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract }
            && !ExpressionResourceBudget.UserCodeReachable && IsAtomicBase(factor);

    /// <summary>
    /// Whether one of <paramref name="terms"/> (prepared) holds an integer power of a sum, <c>S ** k</c> with <c>k</c> from 2 to 2^53, as a
    /// term or a factor of its ordinary product (the right spine walked up to <see cref="EqualBaseMergeMaxFactors"/> factors).
    /// </summary>
    /// <param name="terms">The signed prepared terms of a factorable chain.</param>
    /// <returns><see langword="true"/> when one does, and the switch is off.</returns>
    private static bool HoldsSumPower(List<(Expression Term, bool IsNegative)> terms)
    {
        if (t_sumPowerFactoringDisabled || ExpressionResourceBudget.UserCodeReachable) return false;
        foreach ((Expression term, _) in terms)
        {
            Expression current = term;
            for (int factors = 0; factors < EqualBaseMergeMaxFactors; factors++)
            {
                if (current is BinaryExpression { NodeType: ExpressionType.Multiply } product && IsOrdinaryBinaryArithmetic(product))
                {
                    if (IsSumPower(product.Left)) return true;
                    current = product.Right;
                    continue;
                }

                if (IsSumPower(current)) return true;
                break;
            }
        }

        return false;

        static bool IsSumPower(Expression factor)
            => factor is BinaryExpression { NodeType: ExpressionType.Power, Left: BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract }, Right: ConstantExpression exponent } power
                && ReferenceEquals(power.Type, typeof(double)) && IsOrdinaryBinaryArithmetic(power) && TryGetIntegerExponent(exponent, out long value) && value >= 2;
    }

    /// <summary>
    /// Regroups, before the global factoring of a chain holding a power of a sum, the terms of a sum factor dispersed in the chain
    /// (<see cref="FinishDispersedSumFactor"/>, M2's E, unchanged): <c>x + y + a*(x + y) + (x + y)**2</c> gives
    /// <c>(1 + a)*(x + y) + (x + y)**2</c>, whose monomials then share the base <c>x + y</c>, the factoring the levels found on
    /// <c>master</c> plus the power.
    /// </summary>
    /// <param name="terms">The signed prepared terms of the chain.</param>
    /// <param name="type">The type of the chain.</param>
    /// <param name="statistics">The opt-in counters of the thread, or <see langword="null"/>.</param>
    /// <returns>The regrouped chain, or <see langword="null"/> when nothing is regrouped.</returns>
    private Expression? RegroupDispersedSumFactors(List<(Expression Term, bool IsNegative)> terms, Type type, FlattenAdmissionStatistics? statistics)
    {
        if (terms.Count < 3 || terms.Count > DispersedChainTerms) return null;
        // The first added term leads (no 0 - t is introduced unless every term is subtracted); the order of the others is kept.
        int lead = terms.FindIndex(static term => !term.IsNegative);
        Expression chain = lead >= 0 ? terms[lead].Term : Expression.Subtract(Expression.Constant(Convert.ChangeType(0, type), type), terms[0].Term);
        if (lead < 0) lead = 0;
        for (int index = 0; index < terms.Count; index++)
        {
            if (index == lead) continue;
            chain = terms[index].IsNegative ? Expression.Subtract(chain, terms[index].Term) : Expression.Add(chain, terms[index].Term);
        }

        return chain is BinaryExpression binary ? FinishDispersedSumFactor(binary, statistics) : null;
    }

    /// <summary>
    /// Factors again the form of a chain holding a power of a sum (A4) when one of its terms is the negation of a product: a group whose
    /// coefficient loses its constant (<c>a - a * (1 + y)</c>) leaves <c>-(a * y)</c>, which the canonical sums write <c>0 - (a * y)</c> and which
    /// may share a factor with the other terms (review of #746: the next call did both). A negated sum <c>-(a + b)</c> is a canonical term.
    /// </summary>
    /// <param name="result">The factored form.</param>
    /// <param name="type">Its type.</param>
    /// <returns>The canonical form of the same terms, or <paramref name="result"/>.</returns>
    private Expression CollectNegatedTerms(Expression result, Type type)
    {
        if (!IsTransparentAdditiveNode(result)) return result;
        bool found = false;
        var terms = new List<(Expression Term, bool IsNegative)>();
        Expression node = result;
        while (true)
        {
            ExpressionResourceBudget.ConsumeStructuralVisit();
            bool isSum = node is BinaryExpression { NodeType: ExpressionType.Add } && IsTransparentAdditiveNode(node);
            Expression term = isSum ? ((BinaryExpression)node).Left : node;
            if (term is UnaryExpression { NodeType: ExpressionType.Negate, Operand: BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide or ExpressionType.Power } operand } negation && IsOrdinaryUnaryNegate(negation))
            {
                found = true;
                terms.Add((operand, true));
            }
            else if (term is BinaryExpression { NodeType: ExpressionType.Subtract } difference && IsTransparentAdditiveNode(difference))
            {
                if (!IsOrdinaryZeroConstant(difference.Left)) terms.Add((difference.Left, false));
                terms.Add((difference.Right, true));
            }
            else
            {
                terms.Add((term, false));
            }

            if (!isSum) break;
            node = ((BinaryExpression)node).Right;
        }

        return found ? CanonicalizeAdditiveTerms(terms, type, recordMetadata: false, AdditiveFactoring.CommonFactors) : result;
    }

    /// <summary>Whether one of the prepared <paramref name="terms"/> is a linear quotient <c>n / d</c>, alone, negated or with a coefficient.</summary>
    /// <param name="terms">The terms of a factorable chain.</param>
    /// <returns><see langword="true"/> when one is; <see langword="false"/> when A3 is off.</returns>
    private static bool HoldsLinearQuotient(List<(Expression Term, bool IsNegative)> terms)
    {
        if (t_inverseBaseMultiplicityDisabled) return false;
        foreach ((Expression term, _) in terms)
        {
            Expression quotient = term is UnaryExpression { NodeType: ExpressionType.Negate } negation && IsOrdinaryUnaryNegate(negation) ? negation.Operand : term;
            if (quotient is BinaryExpression { NodeType: ExpressionType.Multiply, Left: ConstantExpression, Right: var scaled }) quotient = scaled;
            if (quotient is BinaryExpression { NodeType: ExpressionType.Divide, Left: ParameterExpression or MethodCallExpression, Right: not BinaryExpression }) return true;
        }

        return false;
    }

    /// <summary>The largest tree whose nodes <see cref="KeepSmallerQuotientForm"/> counts.</summary>
    private const int QuotientFormMaxNodes = 512;

    /// <summary>
    /// The smaller of two forms of a chain holding a linear quotient (A3, review of #746): the factoring of <c>a / b ** 2 + c / b</c> removes a
    /// division, but the one of <c>d + d / x</c> beside <c>c / (x * b)</c> only splits a quotient into <c>d * (1 + (1 / x))</c>; the terms
    /// are then kept as they are, the form of <c>master</c>.
    /// </summary>
    /// <param name="separate">The canonical sum of the terms.</param>
    /// <param name="factored">The factored form.</param>
    /// <returns><paramref name="separate"/> when <paramref name="factored"/> has more nodes; <paramref name="factored"/> otherwise, and when one
    /// of them holds more than <see cref="QuotientFormMaxNodes"/> nodes.</returns>
    private static Expression KeepSmallerQuotientForm(Expression separate, Expression factored)
    {
        int separateNodes = CountNodes(separate), factoredNodes = CountNodes(factored);
        return separateNodes <= QuotientFormMaxNodes && factoredNodes > separateNodes && factoredNodes <= QuotientFormMaxNodes ? separate : factored;

        // The occurrences of the nodes of a tree of factorable terms, up to one more than the bound.
        static int CountNodes(Expression tree)
        {
            var pending = new Stack<Expression>();
            pending.Push(tree);
            int nodes = 0;
            while (pending.Count > 0 && nodes <= QuotientFormMaxNodes)
            {
                ExpressionResourceBudget.ConsumeStructuralVisit();
                nodes++;
                switch (pending.Pop())
                {
                    case BinaryExpression binary:
                        pending.Push(binary.Right);
                        pending.Push(binary.Left);
                        break;
                    case UnaryExpression { Operand: { } operand }:
                        pending.Push(operand);
                        break;
                    case MethodCallExpression call:
                        foreach (Expression argument in call.Arguments) pending.Push(argument);
                        break;
                }
            }

            return nodes;
        }
    }

    /// <summary>
    /// A product of the multiplicative group, read by <see cref="RecognizeCompositePowerBases"/> to know whether the refused chain being
    /// transformed is a multiplicative one.
    /// </summary>
    private static readonly Expression MultiplicativeGroupProbe = Expression.Multiply(Expression.Constant(1.0), Expression.Constant(1.0));

    /// <summary>
    /// The provisionally admitted terms of the chain <see cref="IsFactorableChain"/> walks on this thread, or <see langword="null"/> until the
    /// first one: saved, cleared and restored by that method.
    /// </summary>
    [ThreadStatic]
    private static MixedChainTerms? t_mixedChainTerms;

    /// <summary>The spine depth of the node the walk of <see cref="IsFactorableChain"/> is reading on this thread.</summary>
    [ThreadStatic]
    private static int t_chainWalkDepth;

    /// <summary>
    /// The terms a factorable chain admits provisionally (M2b, A3 and A4), matched once the walk is complete (review of #746): a sum factor
    /// needs a power of the same sum, a linear quotient a composite quotient that holds its divisor. A term without a match gains nothing from
    /// the global factoring and would lose what its own family gives it, so the chain is then refused.
    /// </summary>
    private sealed class MixedChainTerms
    {
        /// <summary>The largest number of distinct power bases, and of distinct divisors that are no parameter, kept for the matches.</summary>
        private const int MaxDistinct = 8;

        /// <summary>The largest number of factors read in the divisor of one composite quotient.</summary>
        private const int MaxDivisorFactors = 64;

        /// <summary>The distinct sums raised to an integer power.</summary>
        private readonly List<BinaryExpression> _powerBases = [];

        /// <summary>The parameters dividing a composite quotient.</summary>
        private readonly HashSet<ParameterExpression> _divisorParameters = new(ReferenceEqualityComparer.Instance);

        /// <summary>The other bases (inert calls) dividing a composite quotient.</summary>
        private readonly List<Expression> _otherDivisors = [];

        /// <summary>Whether a bound was reached: an unmatched term then proves nothing about the sub-chains.</summary>
        private bool _truncated;

        /// <summary>The sum factors, each with the spine depth of its node.</summary>
        public List<(BinaryExpression Sum, int Depth)> SumFactors { get; } = [];

        /// <summary>The divisors of the linear quotients, each with the spine depth of its node.</summary>
        public List<(Expression Divisor, int Depth)> LinearDivisors { get; } = [];

        /// <summary>Records the base of a power of a sum.</summary>
        /// <param name="sum">The sum.</param>
        public void AddPowerBase(BinaryExpression sum)
        {
            if (MatchesPowerBase(sum)) return;
            if (_powerBases.Count == MaxDistinct) _truncated = true;
            else _powerBases.Add(sum);
        }

        /// <summary>Records the bases of the divisor of a composite quotient: the factors of its products, powers read by their base.</summary>
        /// <param name="divisor">The divisor, a factorable product.</param>
        public void AddCompositeDivisor(Expression divisor)
        {
            var pending = new Stack<Expression>();
            pending.Push(divisor);
            for (int read = 0; pending.Count > 0; read++)
            {
                if (read == MaxDivisorFactors)
                {
                    _truncated = true;
                    return;
                }

                ExpressionResourceBudget.ConsumeStructuralVisit();
                switch (pending.Pop())
                {
                    case BinaryExpression { NodeType: ExpressionType.Multiply } product:
                        pending.Push(product.Right);
                        pending.Push(product.Left);
                        break;
                    case BinaryExpression { NodeType: ExpressionType.Power } power:
                        pending.Push(power.Left);
                        break;
                    case ParameterExpression parameter:
                        _divisorParameters.Add(parameter);
                        break;
                    case MethodCallExpression call when !MatchesDivisor(call):
                        if (_otherDivisors.Count == MaxDistinct) _truncated = true;
                        else _otherDivisors.Add(call);
                        break;
                }
            }
        }

        /// <summary>Whether every provisional term has its match; otherwise receives the depth down to which the refusal is proven.</summary>
        /// <param name="refusalDepth">
        /// The depth of the deepest unmatched term: every sub-chain of the spine down to it holds that term and no more matches than this
        /// chain, so it is refused the same way (<c>0</c>, nothing proven, when a bound was reached).
        /// </param>
        /// <returns><see langword="true"/> when every term is matched.</returns>
        public bool AllMatched(out int refusalDepth)
        {
            refusalDepth = -1;
            foreach ((BinaryExpression sum, int depth) in SumFactors)
            {
                if (depth > refusalDepth && !MatchesPowerBase(sum)) refusalDepth = depth;
            }

            foreach ((Expression divisor, int depth) in LinearDivisors)
            {
                if (depth > refusalDepth && !MatchesDivisor(divisor)) refusalDepth = depth;
            }

            if (refusalDepth < 0) return true;
            if (_truncated) refusalDepth = 0;
            return false;
        }

        /// <summary>Whether <paramref name="sum"/> has the terms of a recorded power base.</summary>
        /// <param name="sum">A small factorable sum.</param>
        /// <returns><see langword="true"/> for the same terms, in any order.</returns>
        private bool MatchesPowerBase(BinaryExpression sum)
        {
            foreach (BinaryExpression known in _powerBases)
            {
                if (HaveSameTerms(known, sum)) return true;
            }

            return false;
        }

        /// <summary>Whether <paramref name="divisor"/> divides a recorded composite quotient.</summary>
        /// <param name="divisor">The divisor of a linear quotient: a parameter or an inert call.</param>
        /// <returns><see langword="true"/> when a composite quotient holds it.</returns>
        private bool MatchesDivisor(Expression divisor)
        {
            if (divisor is ParameterExpression parameter) return _divisorParameters.Contains(parameter);
            foreach (Expression known in _otherDivisors)
            {
                ExpressionResourceBudget.ConsumeStructuralVisit();
                if (ExpressionComparer.StructuralEqualsRaw(known, divisor)) return true;
            }

            return false;
        }

        /// <summary>Whether two small sums hold the same signed terms, in any order (<c>a + b</c> and <c>b + a</c>).</summary>
        /// <param name="left">A sum of at most <see cref="FactorableSumMaxTerms"/> factorable terms.</param>
        /// <param name="right">Another one.</param>
        /// <returns><see langword="true"/> when their terms match one to one.</returns>
        private static bool HaveSameTerms(BinaryExpression left, BinaryExpression right)
        {
            if (ReferenceEquals(left, right)) return true;
            List<(Expression Term, bool IsNegative)> remaining = SignedTerms(right);
            List<(Expression Term, bool IsNegative)> terms = SignedTerms(left);
            if (terms.Count != remaining.Count) return false;
            foreach ((Expression term, bool isNegative) in terms)
            {
                int index = remaining.FindIndex(candidate =>
                {
                    ExpressionResourceBudget.ConsumeStructuralVisit();
                    return candidate.IsNegative == isNegative && ExpressionComparer.StructuralEqualsRaw(candidate.Term, term);
                });
                if (index < 0) return false;
                remaining.RemoveAt(index);
            }

            return true;
        }

        /// <summary>The signed terms of a small sum, crossed through its sums and differences.</summary>
        /// <param name="sum">The sum.</param>
        /// <returns>Its terms, at most <see cref="FactorableSumMaxTerms"/>.</returns>
        private static List<(Expression Term, bool IsNegative)> SignedTerms(BinaryExpression sum)
        {
            var terms = new List<(Expression Term, bool IsNegative)>(FactorableSumMaxTerms);
            var pending = new Stack<(Expression Node, bool IsNegative)>();
            pending.Push((sum, false));
            while (pending.Count > 0)
            {
                (Expression node, bool isNegative) = pending.Pop();
                if (node is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } inner)
                {
                    pending.Push((inner.Right, isNegative ^ inner.NodeType == ExpressionType.Subtract));
                    pending.Push((inner.Left, isNegative));
                }
                else
                {
                    terms.Add((node, isNegative));
                }
            }

            return terms;
        }
    }

    /// <summary>The largest number of terms of a sum <see cref="IsFactorableSumPower"/> and <see cref="IsFactorableSumFactor"/> admit.</summary>
    internal const int FactorableSumMaxTerms = 8;

    /// <summary>
    /// The state of the sum factors of the chain <see cref="IsFactorableChain"/> walks on this thread (M2b, A4): a set of
    /// <see cref="SumAdmissionActive"/>, <see cref="SumAdmissionFactor"/> and <see cref="SumAdmissionPower"/>; <c>0</c> outside the walk and
    /// inside an admitted sum (no nesting), so every other reader of <see cref="IsFactorableTerm"/> keeps refusing the sum factors.
    /// </summary>
    [ThreadStatic]
    private static int t_sumChainAdmission;

    /// <summary>The walk of a chain admits the sum factors provisionally (<see cref="t_sumChainAdmission"/>).</summary>
    private const int SumAdmissionActive = 1;

    /// <summary>The walked chain holds a sum factor of a product (<see cref="t_sumChainAdmission"/>).</summary>
    private const int SumAdmissionFactor = 2;

    /// <summary>The walked chain holds an integer power of a sum (<see cref="t_sumChainAdmission"/>).</summary>
    private const int SumAdmissionPower = 4;

    /// <summary>
    /// Mission M2b (A4): whether <paramref name="power"/> is a factorable power of a sum, <c>S ** k</c> with <c>k</c> an integer from 2 to
    /// 2^53 and <c>S</c> a small sum of factorable terms (<see cref="IsSmallFactorableSum"/>). The global factoring reads it as the
    /// multiplicity <c>k</c> of the atomic base <c>S</c> (phase B of M2, <see cref="IsFactoringBase"/>), so <c>(a + b) ** 3 + (a + b) ** 2</c>
    /// gives <c>(1 + (a + b)) * (a + b) ** 2</c>; no power is expanded.
    /// </summary>
    /// <param name="power">The power node.</param>
    /// <param name="sum">Its base.</param>
    /// <param name="exponent">Its exponent.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><see langword="true"/> for such a power, inside the walk of a chain.</returns>
    private static bool IsFactorableSumPower(BinaryExpression power, BinaryExpression sum, ConstantExpression exponent, Type type)
    {
        if ((t_sumChainAdmission & SumAdmissionActive) == 0) return false;
        if (!ReferenceEquals(power.Type, type) || !IsOrdinaryBinaryArithmetic(power) || !TryGetIntegerExponent(exponent, out long value) || value < 2) return false;
        if (!IsSmallFactorableSum(sum, type)) return false;
        t_sumChainAdmission |= SumAdmissionPower;
        (t_mixedChainTerms ??= new MixedChainTerms()).AddPowerBase(sum);
        return true;
    }

    /// <summary>
    /// Mission M2b (A4): whether <paramref name="sum"/>, a factor of a product of the chain, is a factorable sum factor: a small sum of
    /// factorable terms (<see cref="IsSmallFactorableSum"/>). Admitted provisionally: <see cref="IsFactorableChain"/> keeps a chain holding a
    /// sum factor only when it also holds a power of that same sum, the directed case (<c>(a + b) ** 2 + c * (a + b)</c>); any other chain with
    /// a sum factor stays refused, the decision D-2 of the audit (a sum is never a first-class factor: prototype S), and keeps the factoring
    /// of its levels (<c>(a + b) + (a + b) * (x + y) ** 2</c>, review of #746).
    /// </summary>
    /// <param name="sum">The sum factor.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><see langword="true"/> for such a factor, inside the walk of a chain.</returns>
    private static bool IsFactorableSumFactor(BinaryExpression sum, Type type)
    {
        if ((t_sumChainAdmission & SumAdmissionActive) == 0 || !IsSmallFactorableSum(sum, type)) return false;
        t_sumChainAdmission |= SumAdmissionFactor;
        (t_mixedChainTerms ??= new MixedChainTerms()).SumFactors.Add((sum, t_chainWalkDepth));
        return true;
    }

    /// <summary>
    /// Whether <paramref name="sum"/> is an ordinary <see cref="double"/> sum of at most <see cref="FactorableSumMaxTerms"/> factorable terms
    /// (parameters, finite constants, factorable products: <see cref="IsFactorableTerm"/>), crossed through ordinary sums and differences,
    /// with no nested sum factor, quotient power nor linear quotient (the provisional admissions are suspended inside it), inert: an atomic
    /// base of phase B (<see cref="IsAtomicBase"/>).
    /// </summary>
    /// <param name="sum">The sum.</param>
    /// <param name="type">The type of the chain.</param>
    /// <returns><see langword="true"/> for such a sum.</returns>
    private static bool IsSmallFactorableSum(BinaryExpression sum, Type type)
    {
        if (t_sumPowerFactoringDisabled || t_atomicBaseMultiplicityDisabled || t_powerFactoringDisabled || !ReferenceEquals(type, typeof(double)) || !ReferenceEquals(sum.Type, type)) return false;
        int sumState = t_sumChainAdmission;
        int quotientState = t_quotientChainAdmission;
        t_sumChainAdmission = 0;
        t_quotientChainAdmission = 0;
        try
        {
            int terms = 0;
            var pending = new Stack<Expression>();
            pending.Push(sum);
            while (pending.Count > 0)
            {
                Expression node = pending.Pop();
                ExpressionResourceBudget.ConsumeStructuralVisit();
                if (node is BinaryExpression { NodeType: ExpressionType.Add or ExpressionType.Subtract } inner)
                {
                    if (!ReferenceEquals(inner.Type, type) || !IsOrdinaryBinaryArithmetic(inner)) return false;
                    pending.Push(inner.Right);
                    pending.Push(inner.Left);
                    continue;
                }

                if (++terms > FactorableSumMaxTerms || !IsFactorableTerm(node, type)) return false;
            }

            return terms >= 2 && IsAtomicBase(sum);
        }
        finally
        {
            t_sumChainAdmission = sumState;
            t_quotientChainAdmission = quotientState;
        }
    }

    /// <summary>
    /// Whether <paramref name="factor"/> is an inverse factor of the quotient expansion (<see cref="ExpandQuotientFactors(ReadOnlySpan{Expression}, ref AdditiveTermFamily)"/>,
    /// R7 of #740) that is a multiplicity of an inverse base (M2b, A3, L-14): <c>1 / d</c> is the multiplicity <c>1</c> of the base
    /// <c>1 / d</c>, <c>1 / d ** k</c> (<c>k</c> an integer from 2 to 2^53) its multiplicity <c>k</c>, for <c>d</c> a parameter or an atomic
    /// base of phase B. So <c>(a / b) ** 2</c>, distributed into <c>a ** 2 / b ** 2</c>, and <c>a / b</c> share the candidates <c>a</c> and
    /// <c>1 / b</c> of multiplicity 1.
    /// </summary>
    /// <param name="factor">A factor of a monomial.</param>
    /// <param name="base">Receives the inverse base <c>1 / d</c>: <paramref name="factor"/> itself for <c>k = 1</c>, a new node otherwise.</param>
    /// <param name="exponent">Receives <c>k</c>.</param>
    /// <returns><see langword="true"/> for such a factor.</returns>
    /// <remarks>
    /// <para>
    /// <b>Not a cancellation.</b> The inverse base is a factor of the denominators only: a numerator <c>b</c> and an inverse <c>1 / b</c> are
    /// two distinct bases, so no factoring ever cancels <c>b / b</c> (the zero, infinite and <c>NaN</c> values of <c>b</c> keep the
    /// treatment of the multiplicative chain, §37.9). The identity used is <c>1 / d ** k = (1 / d) ** m * 1 / d ** (k - m)</c> for exact
    /// integers, the reassociation latitude of the quotient factoring R7 already uses (S3).
    /// </para>
    /// <para>
    /// <b>Gates.</b> Those of the bases: an ordinary <see cref="double"/> division of the constant <c>1</c>, the powers of the parameters
    /// (<see cref="PowerFactoringDisabled"/>), the atomic bases (<see cref="AtomicBaseMultiplicityDisabled"/>), no user code reachable;
    /// switch <see cref="InverseBaseMultiplicityDisabled"/>.
    /// </para>
    /// </remarks>
    private static bool IsInverseMultiplicity(Expression factor, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expression? @base, out long exponent)
    {
        @base = null;
        exponent = 0;
        if (t_inverseBaseMultiplicityDisabled || t_powerFactoringDisabled || t_multiplicativeFlattenDisabled || t_quotientFactoringDisabled) return false;
        if (factor is not BinaryExpression { NodeType: ExpressionType.Divide, Left: ConstantExpression { Value: 1.0 } } inverse
            || !ReferenceEquals(inverse.Type, typeof(double)) || !IsOrdinaryBinaryArithmetic(inverse) || ExpressionResourceBudget.UserCodeReachable) return false;

        if (IsInverseDivisor(inverse.Right))
        {
            @base = factor;
            exponent = 1;
            return true;
        }

        if (inverse.Right is BinaryExpression { NodeType: ExpressionType.Power, Right: ConstantExpression constant } power
            && ReferenceEquals(power.Type, typeof(double)) && IsOrdinaryBinaryArithmetic(power)
            && TryGetIntegerExponent(constant, out long value) && value >= 2 && IsInverseDivisor(power.Left))
        {
            @base = Expression.Divide(inverse.Left, power.Left);
            exponent = value;
            return true;
        }

        return false;
    }

    /// <summary>Whether <paramref name="divisor"/> may be the divisor of an inverse base: a <see cref="double"/> parameter or an atomic base of phase B.</summary>
    /// <param name="divisor">The divisor of an inverse factor, or the base of its power.</param>
    /// <returns><see langword="true"/> for such a divisor.</returns>
    private static bool IsInverseDivisor(Expression divisor)
        => divisor is ParameterExpression parameter && ReferenceEquals(parameter.Type, typeof(double))
            || !t_atomicBaseMultiplicityDisabled && IsAtomicBase(divisor);

    /// <summary>Whether <paramref name="base"/> is an inverse base of <see cref="IsInverseMultiplicity"/>, <c>1 / d</c>.</summary>
    /// <param name="base">A base of the factoring.</param>
    /// <param name="inverse">Receives the division.</param>
    /// <returns><see langword="true"/> for an inverse base.</returns>
    private static bool IsInverseBaseNode(Expression @base, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out BinaryExpression? inverse)
    {
        inverse = @base as BinaryExpression;
        if (inverse is { NodeType: ExpressionType.Divide, Left: ConstantExpression { Value: 1.0 } } && IsInverseDivisor(inverse.Right)) return true;
        inverse = null;
        return false;
    }

    /// <summary>The largest number of parts (parameters and atomic factors) of a composite base <see cref="RecognizeCompositePowerBases"/> analyzes.</summary>
    internal const int CompositeBaseMaxParts = 8;

    /// <summary>The largest number of composite powers of one normal form <see cref="RecognizeCompositePowerBases"/> examines.</summary>
    internal const int CompositeBaseMaxPowers = 16;

    /// <summary>
    /// One occurrence of a composite base rebuilt from the factors of a normal form (<see cref="RecognizeCompositePowerBases"/>): the index of
    /// the occurrence added to the atomic factors, and the factors it consumed, so that an occurrence no power group took can be given back.
    /// </summary>
    /// <param name="Atomic">The index of the added occurrence in <see cref="MultiplicativeNormalForm.Atomics"/>.</param>
    /// <param name="Direct">Whether the occurrence is in the numerator.</param>
    /// <param name="Consumed">The consumed factors: a parameter slot (<c>Slot &gt;= 0</c>) or an atomic index, with the consumed direct and inverted exponents.</param>
    private readonly record struct CompositeBaseOccurrence(int Atomic, bool Direct, List<(int Slot, int Atomic, long Up, long Down)> Consumed);

    /// <summary>
    /// Recognizes, among the factors of <paramref name="form"/>, the occurrences of the composite base of an atomic power of the chain
    /// (M2b, A2): for each power <c>B ** e</c> whose base <c>B</c> is a product or a quotient, <c>B</c> is analyzed with the analysis of the
    /// chain (<see cref="AccumulateMultiplicativeFactor"/>), the multiplicity <c>m</c> available for every one of its parts on the side of
    /// the power is computed (the parameters by identity, the atomic factors by the comparison of the rule), the <c>m</c> occurrences are
    /// consumed and <c>B</c> is added <c>m</c> times as an atomic factor, which the equal-base grouping of
    /// <see cref="MergeEqualBasePowersOnSide"/> then merges with its power, as it merges <c>(a * b) * (a * b) ** x</c> today.
    /// </summary>
    /// <param name="form">The analyzed chain.</param>
    /// <param name="cancels">Whether the direct and inverted occurrences cancel (§37.9).</param>
    /// <returns>The occurrences added, or <see langword="null"/> when none.</returns>
    /// <remarks>
    /// <para>
    /// <b>Directed, never exhaustive.</b> Only the bases of the powers present in the chain are candidates (at most
    /// <see cref="CompositeBaseMaxPowers"/> powers, bases of at most <see cref="CompositeBaseMaxParts"/> parts); no subset of the factors is
    /// enumerated. Two bases sharing a factor are served greedily in the order of the form (<c>(a * b) ** x * (a * c) ** y * a * b * c</c>
    /// gives the first one only), deterministic and independent of the association of the source.
    /// </para>
    /// <para>
    /// <b>The contract.</b> No new identity: <c>B ** e * B</c> is <c>B ** (1 + e)</c>, the merge the binary rule
    /// (<see cref="MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)"/>) already applies to two adjacent factors.
    /// A base with a coefficient, a sign, a special constant or a raised power is not analyzed. An occurrence no power group takes (an
    /// exponent beyond the bound, a merge declined) is given back by <see cref="RestoreCompositeBaseOccurrences"/>, so the form is unchanged.
    /// The comparisons of atomic parts are charged and never run while user code is reachable (PR #732).
    /// </para>
    /// </remarks>
    private List<CompositeBaseOccurrence>? RecognizeCompositePowerBases(MultiplicativeNormalForm form, bool cancels)
    {
        if (t_compositeBaseRecognitionDisabled) return null;
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        List<CompositeBaseOccurrence>? occurrences = null;
        int count = atomics.Count;
        int examined = 0;
        for (int i = 0; i < count && examined < CompositeBaseMaxPowers; i++)
        {
            if (!IsMergeableAtomicPower(form, atomics[i].Factor, out BinaryExpression? power)) continue;
            if (power.Left is not BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.Divide } basis || !IsCrossedMultiplicativeNode(basis)) continue;
            (long powerUp, long powerDown) = Net(atomics[i].Up, atomics[i].Down, cancels);
            if (powerUp == 0 && powerDown == 0) continue;

            // A product inside a refused multiplicative chain is a part of it: the enclosing levels may still cancel its factors
            // (((a / b) ** 2 * (a / b) ** x) / (a / b) ** 2 is (a / b) ** x), so the recognition waits for the boundary (review of #746).
            if (examined == 0 && RefusedChainState is { } refused && ReferenceEquals(refused, RefusedChainStateOf(MultiplicativeGroupProbe))) return null;
            examined++;
            bool direct = powerUp > 0;

            var parts = new MultiplicativeNormalForm();
            if (!AccumulateMultiplicativeFactor(basis, 1, parts, prepared: true)) continue;
            if (parts.Negated || parts.HoldsSpecialConstant || parts.DirectCoefficient != 1 || parts.InverseCoefficient != 1 || parts.RaisedPowers is not null) continue;
            if (parts.Bases.Count + parts.Atomics.Count is 0 or > CompositeBaseMaxParts) continue;
            if (t_admissionStatistics is { } statistics) statistics.CompositeBaseCandidates++;

            if (!TryFindCompositeBaseMultiplicity(form, parts, i, direct, cancels, out long multiplicity, out List<(int Slot, int Atomic, long Up, long Down)>? needs)) continue;

            // Consumed on the side of the power: the direct parts of the base on its side, the inverted ones on the other.
            var consumed = new List<(int Slot, int Atomic, long Up, long Down)>(needs.Count);
            foreach ((int slot, int atomic, long up, long down) in needs)
            {
                long sameSide = up * multiplicity;
                long otherSide = down * multiplicity;
                (long takenUp, long takenDown) = direct ? (sameSide, otherSide) : (otherSide, sameSide);
                if (slot >= 0)
                {
                    form.DirectExponents[slot] -= takenUp;
                    form.InverseExponents[slot] -= takenDown;
                }
                else
                {
                    (Expression factor, long factorUp, long factorDown) = atomics[atomic];
                    atomics[atomic] = (factor, factorUp - takenUp, factorDown - takenDown);
                }

                consumed.Add((slot, atomic, takenUp, takenDown));
            }

            atomics.Add(direct ? (basis, multiplicity, 0) : (basis, 0, multiplicity));
            (occurrences ??= []).Add(new CompositeBaseOccurrence(atomics.Count - 1, direct, consumed));
            if (t_admissionStatistics is { } counters) counters.CompositeBaseRecognitions++;
        }

        return occurrences;
    }

    /// <summary>
    /// The multiplicity of the composite base analyzed into <paramref name="parts"/> available in <paramref name="form"/> on the side of the
    /// power <paramref name="power"/>: the smallest quotient, over the parts, of the net exponent of the part in the form by its exponent in
    /// the base.
    /// </summary>
    /// <param name="form">The analyzed chain.</param>
    /// <param name="parts">The analysis of the base.</param>
    /// <param name="power">The index of the power (never one of its parts).</param>
    /// <param name="direct">Whether the power is in the numerator.</param>
    /// <param name="cancels">Whether the direct and inverted occurrences cancel.</param>
    /// <param name="multiplicity">Receives the multiplicity, at least <c>1</c>.</param>
    /// <param name="needs">Receives, per part, the slot or atomic index of the form holding it and its exponents in the base (direct, inverted).</param>
    /// <returns><see langword="true"/> when every part is present at least once.</returns>
    private bool TryFindCompositeBaseMultiplicity(MultiplicativeNormalForm form, MultiplicativeNormalForm parts, int power, bool direct, bool cancels,
        out long multiplicity, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<(int Slot, int Atomic, long Up, long Down)>? needs)
    {
        multiplicity = long.MaxValue;
        needs = new List<(int Slot, int Atomic, long Up, long Down)>(parts.Bases.Count + parts.Atomics.Count);
        for (int j = 0; j < parts.Bases.Count; j++)
        {
            (long up, long down) = Net(parts.DirectExponents[j], parts.InverseExponents[j], cancels);
            if (up == 0 && down == 0) continue;
            if (!form.Index.TryGetValue(parts.Bases[j], out int slot)) return Unavailable(out needs, out multiplicity);
            (long formUp, long formDown) = Net(form.DirectExponents[slot], form.InverseExponents[slot], cancels);
            if (!direct) (formUp, formDown) = (formDown, formUp);
            if (!Restrict(ref multiplicity, up, down, formUp, formDown)) return Unavailable(out needs, out multiplicity);
            needs.Add((slot, -1, up, down));
        }

        if (parts.Atomics.Count > 0 && ExpressionResourceBudget.UserCodeReachable) return Unavailable(out needs, out multiplicity);
        foreach ((Expression part, long partUp, long partDown) in parts.Atomics)
        {
            (long up, long down) = Net(partUp, partDown, cancels);
            if (up == 0 && down == 0) continue;
            int found = -1;
            for (int k = 0; k < form.Atomics.Count && found < 0; k++)
            {
                if (k == power || form.Atomics[k].Factor is ConstantExpression) continue;
                ExpressionResourceBudget.ConsumeStructuralVisit();
                if (t_admissionStatistics is { } statistics) statistics.CompositeBaseComparisons++;
                if (MultiplicationBasesEqual(form.Atomics[k].Factor, part)) found = k;
            }

            if (found < 0) return Unavailable(out needs, out multiplicity);
            (long formUp, long formDown) = Net(form.Atomics[found].Up, form.Atomics[found].Down, cancels);
            if (!direct) (formUp, formDown) = (formDown, formUp);
            if (!Restrict(ref multiplicity, up, down, formUp, formDown)) return Unavailable(out needs, out multiplicity);
            needs.Add((-1, found, up, down));
        }

        if (needs.Count == 0 || multiplicity is 0 or long.MaxValue) return Unavailable(out needs, out multiplicity);
        return true;

        static bool Restrict(ref long multiplicity, long up, long down, long formUp, long formDown)
        {
            if (up > 0) multiplicity = Math.Min(multiplicity, formUp / up);
            if (down > 0) multiplicity = Math.Min(multiplicity, formDown / down);
            return multiplicity > 0;
        }

        static bool Unavailable(out List<(int Slot, int Atomic, long Up, long Down)>? needs, out long multiplicity)
        {
            needs = null;
            multiplicity = 0;
            return false;
        }
    }

    /// <summary>
    /// Gives back the occurrences of <see cref="RecognizeCompositePowerBases"/> that no power group consumed (their exponent beyond the
    /// bound, a merge declined): the consumed factors regain their exponents and the occurrence is emptied, so the form is the one the
    /// recognition received for them.
    /// </summary>
    /// <param name="form">The normal form.</param>
    /// <param name="occurrences">The occurrences added, or <see langword="null"/>.</param>
    private static void RestoreCompositeBaseOccurrences(MultiplicativeNormalForm form, List<CompositeBaseOccurrence>? occurrences)
    {
        if (occurrences is null) return;
        List<(Expression Factor, long Up, long Down)> atomics = form.Atomics;
        foreach (CompositeBaseOccurrence occurrence in occurrences)
        {
            (Expression basis, long up, long down) = atomics[occurrence.Atomic];
            if (up == 0 && down == 0) continue;

            // A partial consumption cannot happen (a group takes every occurrence of its members): the occurrence is whole or gone.
            foreach ((int slot, int atomic, long takenUp, long takenDown) in occurrence.Consumed)
            {
                if (slot >= 0)
                {
                    form.DirectExponents[slot] += takenUp;
                    form.InverseExponents[slot] += takenDown;
                }
                else
                {
                    (Expression factor, long factorUp, long factorDown) = atomics[atomic];
                    atomics[atomic] = (factor, factorUp + takenUp, factorDown + takenDown);
                }
            }

            atomics[occurrence.Atomic] = (basis, 0, 0);
            if (t_admissionStatistics is { } statistics) statistics.CompositeBaseRestorations++;
        }

        atomics.RemoveAll(atomic => atomic.Up == 0 && atomic.Down == 0 && atomic.Factor is not ConstantExpression);
    }
}
