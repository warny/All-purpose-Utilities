using System;
using System.Linq.Expressions;
using System.Reflection;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The finishing of the coefficient a binary factoring builds (mission SIGN-P3, <c>docs/expressions/SimplifierFlatten.md</c> §34):
/// when the two coefficients of <c>(c * u) op (c * v)</c> share a factor (one of them at least a product), the factoring rule that the next
/// call applied to <c>u op v</c> is applied in the same call, on the prepared coefficients.
/// </summary>
public partial class ExpressionSimplifier
{
    /// <summary>Backing field of <see cref="FactoredCoefficientExtractionDisabled"/>.</summary>
    [ThreadStatic]
    private static bool t_factoredCoefficientExtractionDisabled;

    /// <summary>
    /// The number of extractions of the running factoring nested on this thread (<see cref="TryExtractCoefficientFactor"/>). Saved
    /// and reset by every independent simplification (<see cref="TransformWithinBoundary"/>, review R3 of mission SIGN-P3), so it
    /// counts the levels of one factoring only, never those of the factoring whose comparison started the simplification.
    /// </summary>
    [ThreadStatic]
    private static int t_coefficientExtractionDepth;

    /// <summary>
    /// The number of independent simplifications nested on this thread inside a running extraction, each started by a comparison of
    /// a rule the extraction runs (review R3): an extraction, a comparison, a simplification, an extraction again, and so on.
    /// </summary>
    [ThreadStatic]
    private static int t_extractionAlternation;

    /// <summary>
    /// Counts one more independent simplification started inside a running extraction, and records the deepest alternation in
    /// <see cref="SimplificationMetadataStatistics.CoefficientExtractionMaxAlternation"/> when the counters are captured. Called only
    /// when an extraction is running; the caller decrements in its <see langword="finally"/>.
    /// </summary>
    private static void EnterExtractionAlternation()
    {
        int alternation = ++t_extractionAlternation;
        if (t_metadataStatistics is { } statistics && alternation > statistics.CoefficientExtractionMaxAlternation) statistics.CoefficientExtractionMaxAlternation = alternation;
    }

    /// <summary>The rule <see cref="AdditionOfEqualsElements"/>, for the trace of an extraction.</summary>
    private static readonly MethodInfo s_additionOfEqualsElementsRule = typeof(ExpressionSimplifier).GetMethod(nameof(AdditionOfEqualsElements), BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>The rule <see cref="SubstractionOfEqualsElements"/>, for the trace of an extraction.</summary>
    private static readonly MethodInfo s_substractionOfEqualsElementsRule = typeof(ExpressionSimplifier).GetMethod(nameof(SubstractionOfEqualsElements), BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>
    /// Gets or sets, for this thread, whether the coefficient of a binary factoring is built as on <c>master</c> <c>03234a6b</c>,
    /// without extracting a further common factor (the engine before mission SIGN-P3). Audits and tests only, so that the reference
    /// stays measurable; it is not an option of the engine. <see langword="false"/> by default.
    /// </summary>
    internal static bool FactoredCoefficientExtractionDisabled
    {
        get => t_factoredCoefficientExtractionDisabled;
        set => t_factoredCoefficientExtractionDisabled = value;
    }

    /// <summary>
    /// The number of nested extractions one factoring may run (<see cref="TryExtractCoefficientFactor"/>): a product of more nested
    /// common factors keeps its deeper factorings for the next call.
    /// </summary>
    internal const int CoefficientExtractionDepth = 4;

    /// <summary>
    /// Tests only: runs <paramref name="action"/> as if <paramref name="depth"/> extractions of a factoring were running on this
    /// thread (the context a comparison of the rule sees), then restores the depth, even on failure.
    /// </summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="depth">The depth to set.</param>
    /// <param name="action">The action.</param>
    /// <returns>Its result.</returns>
    internal static T RunAtCoefficientExtractionDepthForTesting<T>(int depth, Func<T> action)
    {
        int previous = t_coefficientExtractionDepth;
        t_coefficientExtractionDepth = depth;
        try
        {
            return action();
        }
        finally
        {
            t_coefficientExtractionDepth = previous;
        }
    }

    /// <summary>
    /// Factors the coefficient <c>left op right</c> of a binary factoring by the rule the next call applied to it, when one of the
    /// coefficients is an ordinary product and the pair is small, or returns <see langword="null"/>.
    /// </summary>
    /// <param name="nodeType"><see cref="ExpressionType.Add"/> or <see cref="ExpressionType.Subtract"/>.</param>
    /// <param name="left">The left coefficient, a part of a prepared operand of the rule.</param>
    /// <param name="right">The right coefficient.</param>
    /// <returns>The factored coefficient, or <see langword="null"/> when the rule finds no common factor.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> <see cref="AdditionOfEqualsElements"/> and <see cref="SubstractionOfEqualsElements"/> extract one common factor and
    /// leave the coefficient <c>u op v</c> to <see cref="BuildFactoredProduct"/>, which folds, canonicalizes (K: the common factors of an
    /// added coefficient of at most <see cref="FinishedCoefficientTerms"/> atomic terms only) or aggregates it. Two products whose
    /// further common factor holds a sum or a quotient, or a difference of products, kept the factor for the next call:
    /// <c>2 * (z * (1 + x)) - 2 * (z * x)</c> gave <c>2 * ((0 - (z * x)) + (z * (1 + x)))</c>, then <c>2 * z</c> (P3-A, the limit
    /// <c>p1extra</c> n = 2 of mission SIGN-P1); <c>(2 * (y * A)) + (2 * (y * B))</c> gave <c>2 * ((y * A) + (y * B))</c>, then
    /// <c>2 * (y * (A + B))</c> (P3-B, nested#3713 under C2-F).
    /// </para>
    /// <para>
    /// <b>What.</b> The node <c>left op right</c> is built and handed to the factoring rule of its operator, called directly on the
    /// prepared coefficients: the comparisons, their priority, the opposite coefficients of SIGN-P1, the doubled product of S5A-05, the
    /// cancellation and the construction are those the next call ran on that node, with the same <see cref="FactorEqualityProbe"/>
    /// relation (the policy of the running operation, OCE-I). Nothing is prepared again, no other rule is dispatched, and the
    /// operands keep their instances. The rule's result replaces the coefficient; <see cref="BuildFactoredProduct"/> then rebuilds
    /// the canonical product with the outer factor, as the next call rebuilt <c>factor * (u op v)</c>.
    /// </para>
    /// <para>
    /// <b>Order.</b> The switches and the depth; the negated coefficient of F (<c>-(u) - v</c> is <c>-(u + v)</c>: <c>u + v</c> is
    /// extracted and negated with <see cref="BuildNegation"/>, as the canonicalization negates a coefficient whose terms are all
    /// subtracted); the domain (one ordinary product at least, by type tests and provenance); the bounded walk of the pair
    /// (<see cref="HasFewExtractionNodes(Expression, Expression, out int)"/>, which also refuses any node it cannot count); the type of the pair (read only once the
    /// walk proved every node a framework node of runtime provenance); then the user-code guard, the F3 refusal and the rule.
    /// </para>
    /// <para>
    /// <b>Progression.</b> At least one coefficient is an ordinary product, so the inner pair the rule's construction hands back to
    /// <see cref="BuildFactoredProduct"/> is made of a direct operand of that product and either a direct operand of the other
    /// product, the constant <c>1</c> of an augmented term (whose own extraction the rule refuses, AUD-03), or the opposite coefficient
    /// <c>-l</c> of F, which <see cref="BuildNegation"/> writes <c>-(l)</c>, <c>t</c> for <c>l = -(t)</c> or a folded constant, and which
    /// the negated-coefficient path strips again. Measured without that outer negation, the node count of the pair strictly decreases
    /// at every level: a nested extraction never meets its own pair again, with no history and no loop. The depth bound is a
    /// resource bound, not the argument of termination.
    /// </para>
    /// <para>
    /// <b>Work and trace.</b> The walk consumes one structural visit per node (it is a walker of its own, AGENTS.md rule 1); the rule's
    /// run on the coefficient is one execution of the engine on a node and consumes one transformation visit, as a prepared-operand
    /// transformation does, while no preparation or finalization is counted because none runs. In a traced operation the run opens a
    /// treatment of the coefficient node, attributes it to the rule (applied or declined), and closes it, or records its failure
    /// from an exception filter (AGENTS.md rule 13), so the comparisons of the rule nest under it.
    /// </para>
    /// <para>
    /// <b>Effects and policies.</b> The rules run only inside the effect gate (they are not audited rules), so the coefficients, parts
    /// of inert operands, are inert. Built-in type only (<see cref="StabilizesRebuiltForms"/> and <see cref="MergesMonomials"/>), and
    /// declined in an operation that can run user code (<see cref="ExpressionResourceBudget.UserCodeReachable"/>, the guard of DUAL,
    /// OCE-I and SIGN-P1), so an operation of the public comparer that can reach user code keeps the historical result and calls.
    /// </para>
    /// </remarks>
    private Expression? TryExtractCoefficientFactor(ExpressionType nodeType, Expression left, Expression right)
    {
        if (t_factoredCoefficientExtractionDisabled || !StabilizesRebuiltForms || !MergesMonomials) return null;
        if (t_coefficientExtractionDepth >= CoefficientExtractionDepth) return null;

        // The orientation F gives a negative factor's sum the coefficient -(u) - v (BuildOrientedFactoredProduct), which is -(u + v): the
        // next call met u + v, negated as a whole by the canonicalization (IsSubtractedCoefficient), and factored it there.
        if (nodeType == ExpressionType.Subtract && left is UnaryExpression negation && IsOrdinaryUnaryNegate(negation))
        {
            return TryExtractCoefficientFactor(ExpressionType.Add, negation.Operand, right) is { } sum ? BuildNegation(sum) : null;
        }

        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        BinaryExpression? product = IsOrdinaryProduct(left) ? (BinaryExpression)left : IsOrdinaryProduct(right) ? (BinaryExpression)right : null;
        if (product is null)
        {
            if (statistics is not null) statistics.CoefficientExtractionDomainRefusals++;
            return null;
        }

        bool small = HasFewExtractionNodes(left, right, out int visited);
        if (statistics is not null) statistics.CoefficientExtractionAdmissionVisits += visited;
        if (!small)
        {
            if (statistics is not null) statistics.CoefficientExtractionSizeRefusals++;
            return null;
        }

        // Every node of the pair is now known to be a framework node of runtime provenance, so its type is a stored field or a
        // runtime method's return type; the reference comparison calls no Type member. The product's type comes from the operator
        // table of IsOrdinaryBinaryArithmetic.
        if (!ReferenceEquals(left.Type, right.Type) || !IsInertArithmeticType(product.Type))
        {
            if (statistics is not null) statistics.CoefficientExtractionDomainRefusals++;
            return null;
        }

        if (statistics is not null) statistics.CoefficientExtractionAttempts++;
        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.CoefficientExtractionSuspensions++;
            return null;
        }

        // Two products of one sum factor in both orientations are related by F3, which the next call merged in its canonicalization
        // ((y * (1 + x)) - (y * (-1 - x)) gave 4 * (y * (1 + x)) there, not the factoring of y): the pair keeps the historical path
        // (the refusal of SIGN-P1, conservative: a pair F3 does not merge keeps the result of master).
        if (IsRelatedSumFactorPair(left, right))
        {
            if (statistics is not null) statistics.CoefficientExtractionF3Refusals++;
            return null;
        }

        BinaryExpression node = nodeType == ExpressionType.Add ? Expression.Add(left, right) : Expression.Subtract(left, right);

        Expression? result;
        t_coefficientExtractionDepth++;
        try
        {
            result = ExpressionResourceBudget.ActiveTrace is { } trace
                ? RunExtractionRuleTraced(trace, node)
                : RunExtractionRule(node);
        }
        finally
        {
            t_coefficientExtractionDepth--;
        }

        if (statistics is not null)
        {
            if (result is null) statistics.CoefficientExtractionRefusals++;
            else statistics.CoefficientExtractions++;
        }

        return result;
    }

    /// <summary>Runs the factoring rule of <paramref name="node"/>'s operator on its prepared operands, counting one transformation visit.</summary>
    /// <param name="node">The coefficient node, an ordinary <c>Add</c> or <c>Subtract</c> built from the prepared coefficients.</param>
    /// <returns>The rule's result, or <see langword="null"/> when it declines.</returns>
    private Expression? RunExtractionRule(BinaryExpression node)
    {
        // One execution of the engine on the coefficient node (the rule), counted as a prepared-operand transformation is, inside its
        // treatment when traced (TransformPrepared counts there too), so a refusal at this visit is the failure of the extraction.
        ExpressionResourceBudget.ConsumeTransformVisit();
        return node.NodeType == ExpressionType.Add
            ? AdditionOfEqualsElements(node, node.Left, node.Right)
            : SubstractionOfEqualsElements(node, node.Left, node.Right);
    }

    /// <summary>
    /// <see cref="RunExtractionRule"/> inside a treatment of the active trace (AGENTS.md rule 13, the model of
    /// <see cref="ExpressionTransformer.TransformCoreWithPreparedOperands"/>): enter, the rule marked as running (so the treatments of
    /// its comparisons nest under it), applied or declined, exit; a failure is recorded by an exception filter that always declines.
    /// </summary>
    /// <param name="trace">The tracing state of the operation.</param>
    /// <param name="node">The coefficient node.</param>
    /// <returns>The rule's result, or <see langword="null"/>.</returns>
    private Expression? RunExtractionRuleTraced(ExpressionTraceSession trace, BinaryExpression node)
    {
        int frame = trace.EnterTreatment(GetType(), node);
        try
        {
            ExpressionTransformRuleInfo? rule = FindRuleInfo(node.NodeType, node.NodeType == ExpressionType.Add ? s_additionOfEqualsElementsRule : s_substractionOfEqualsElementsRule);
            if (rule is not null) trace.BeginRule(rule);
            Expression? result = RunExtractionRule(node);
            if (rule is not null)
            {
                if (result is null) trace.RuleDeclined(rule, node, ExpressionRuleRejection.Declined);
                else trace.RuleApplied(rule, node, result);
            }

            trace.ExitTreatment(frame, node, node, result ?? node, boundary: false);
            return result;
        }
        catch (Exception exception) when (trace.TreatmentFailed(frame, exception))
        {
            // Never reached: the filter only records the failure.
            throw;
        }
    }

    /// <summary>
    /// The largest number of nodes the two coefficients of an extraction may hold together (<see cref="HasFewExtractionNodes(Expression, Expression, out int)"/>).
    /// </summary>
    internal const int ExtractionNodes = CoefficientWalkNodes;

    /// <summary>
    /// Whether the coefficients <paramref name="left"/> and <paramref name="right"/> hold together at most <see cref="ExtractionNodes"/>
    /// nodes, every one of them counted, and are made only of nodes the walk can count.
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="visited">Receives the number of nodes visited, never more than <see cref="ExtractionNodes"/> + 1.</param>
    /// <returns><see langword="true"/> for a pair small enough to be extracted.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The extraction compares the operands of the coefficients (at most five comparisons of the rule, each simplifying
    /// its candidates through the factor probe). On a chain whose factorings build a coefficient that grows level by level (the
    /// <c>p3grow</c> family), every level compared the whole residual sum again, and the comparer simplifications of n = 32 went from
    /// 45,596 to 863,410 (measured). Bounded, the operands of those comparisons hold at most <see cref="ExtractionNodes"/> nodes
    /// together, so the work an extraction adds is constant per factoring, as K bounds the canonicalization of a growing coefficient
    /// (§26.13); a larger pair keeps the historical coefficient, and the next call factors it as before.
    /// </para>
    /// <para>
    /// <b>Domain (review R2).</b> Every node of the pair is counted, descendants included: an ordinary arithmetic binary node
    /// (provenance first, <see cref="IsOrdinaryBinaryArithmetic(BinaryExpression)"/>) and an ordinary negation are counted and crossed;
    /// a static call of a runtime method (<see cref="ExpressionReflectionProvenance.IsRuntime"/>, never an instance call: its receiver
    /// is not walked) is counted and its arguments walked; a parameter and a constant are leaves. Any other node (a conversion, a
    /// conditional, a member, an invocation, a lambda, an extension, a custom or impersonated operator, a call of a foreign method)
    /// refuses the pair without being read further: counted as a leaf, it let a call of an argument of any size through (the
    /// <c>p3call</c> family: <c>y * Sin(x1 + … + xk)</c> counted three nodes), and the comparisons then simplified arguments the bound
    /// did not cover. Every occurrence of a shared subtree is counted, as the comparisons see it.
    /// </para>
    /// <para>
    /// <b>Walk.</b> Iterative, over the fixed inline stack of K (<see cref="CoefficientWalkStack"/>): no allocation, no recursion, and
    /// it stops at the first node past the bound, so a deep or shared input (a 2^40-occurrence DAG) costs at most
    /// <see cref="ExtractionNodes"/> + 1 visits. Each visit consumes one structural visit of the operation (AGENTS.md rule 1), which
    /// also checks the stack.
    /// </para>
    /// </remarks>
    internal static bool HasFewExtractionNodes(Expression left, Expression right, out int visited) => HasFewExtractionNodes(left, right, out visited, out _);

    /// <summary>
    /// <see cref="HasFewExtractionNodes(Expression, Expression, out int)"/>, telling also whether the pair holds a call whose arguments are
    /// all constants (review R10 of #745: the completion H keeps the historical monomials of a coefficient holding one, gen#402, on the
    /// coefficients K does not shape too). The flag is set by the same walk, at no extra visit; it is meaningful when the pair is small.
    /// </summary>
    /// <param name="left">The left coefficient.</param>
    /// <param name="right">The right coefficient.</param>
    /// <param name="visited">The nodes visited.</param>
    /// <param name="constantCalls">Whether a call of constant arguments was met.</param>
    /// <returns>Whether the pair holds at most <see cref="ExtractionNodes"/> nodes of the counted domain.</returns>
    internal static bool HasFewExtractionNodes(Expression left, Expression right, out int visited, out bool constantCalls)
    {
        visited = 0;
        constantCalls = false;
        var stack = new CoefficientWalkStack();
        int count = 0;
        stack[count++] = right;
        stack[count++] = left;
        while (count > 0)
        {
            Expression node = stack[--count]!;
            stack[count] = null;
            visited++;
            ExpressionResourceBudget.ConsumeStructuralVisit();
            if (visited > ExtractionNodes) return false;
            switch (node)
            {
                case ParameterExpression or ConstantExpression:
                    continue;
                case BinaryExpression binary when IsOrdinaryBinaryArithmetic(binary):
                    // Both operands wait on the stack; a pair past the bound is refused before the stack can overflow.
                    if (count + 2 > CoefficientWalkNodes + 2) return false;
                    stack[count++] = binary.Right;
                    stack[count++] = binary.Left;
                    continue;
                case UnaryExpression unary when IsOrdinaryUnaryNegate(unary):
                    if (count + 1 > CoefficientWalkNodes + 2) return false;
                    stack[count++] = unary.Operand;
                    continue;
                case MethodCallExpression { Object: null } call when ExpressionReflectionProvenance.IsRuntime(call.Method):
                    int arguments = call.Arguments.Count;
                    if (count + arguments > CoefficientWalkNodes + 2 || visited + arguments > ExtractionNodes) return false;
                    bool constantArguments = true;
                    for (int index = arguments - 1; index >= 0; index--)
                    {
                        stack[count++] = call.Arguments[index];
                        constantArguments &= call.Arguments[index] is ConstantExpression;
                    }

                    constantCalls |= constantArguments;
                    continue;
                default:
                    return false;
            }
        }

        return true;
    }

    /// <summary>Whether <paramref name="expression"/> is an ordinary <c>Multiply</c> node, by type tests first.</summary>
    /// <param name="expression">A coefficient.</param>
    /// <returns><see langword="true"/> for an ordinary product.</returns>
    private static bool IsOrdinaryProduct(Expression expression)
        => expression is BinaryExpression { NodeType: ExpressionType.Multiply } product && IsOrdinaryBinaryArithmetic(product);
}
