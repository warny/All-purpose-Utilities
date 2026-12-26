using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using Utils.Expressions;

namespace Utils.Mathematics.Expressions;

/// <summary>
/// The <c>NaN</c> fold of <see cref="ExpressionSimplifier"/> (S5 P11b, S5 P18 C2b, mission NAN): the recognition of an operation
/// whose result is necessarily <c>NaN</c>, the single decision of whether the evaluations it absorbs may disappear
/// (<see cref="ExpressionSimplifierOptions.NaNFoldingMode"/>), and the reconstruction of the result. See
/// <c>docs/expressions/SimplifierFlatten.md</c> §28 and <c>docs/expressions/SimplificationPolicies.md</c> §18.
/// </summary>
/// <remarks>
/// <para>
/// <b>Three separate decisions.</b> (1) Recognition: an ordinary (method-less, unchecked, non-lifted) <see cref="double"/> or
/// <see cref="float"/> addition, subtraction, multiplication or division with a <c>NaN</c> operand
/// (<see cref="TryGetNaNOperand"/>), or an ordinary sum or product of such terms holding a <c>NaN</c> constant, explicit or
/// produced by the aggregation of its constants. IEEE-754 makes these results <c>NaN</c> whatever the other operands are. A power
/// is never recognized (<c>Math.Pow(NaN, 0)</c> and <c>Math.Pow(1, NaN)</c> are <c>1</c>), nor a remainder, a comparison, a
/// conversion, a function, a checked, lifted or user-defined operator. (2) Authorization: <see cref="CanAbsorbIntoNaN"/>, the one
/// place that decides, under the instance's policy, whether the evaluation of an absorbed operand may disappear. (3)
/// Reconstruction: the <c>NaN</c> constant itself (its payload, which IEEE-754 leaves unspecified, may differ from the hardware's,
/// as the symbolic-equivalence contract allows), or, when some absorbed terms must be kept, the <c>NaN</c> constant followed by
/// those terms in source order.
/// </para>
/// <para>
/// <b>Where it applies.</b> On every prepared operand (<see cref="PrepareExpression"/>), the root (<c>TransformWithinBoundary</c>),
/// a lambda body (<see cref="RebuildLambdaExpression"/>), the flatten paths, and, since mission NAN, on every node the
/// finalization keeps (<see cref="FinalizeExpression"/>: a node a rule transformed with <c>TransformCore</c> and then wrapped, as
/// <c>DivisionOfDivision</c> does in gen#3391) and inside the additive and multiplicative canonicalizations
/// (<see cref="TryAbsorbAdditiveNaN"/>, <see cref="TryAbsorbMultiplicativeNaN"/>: the reassociations of gen#983, and the
/// <c>NaN</c> an aggregation of constants produces). It is not a rule: a rule is a dispatch candidate of every arithmetic node,
/// whose cost S5 P11 measured; here the path without <c>NaN</c> is a few type tests.
/// </para>
/// </remarks>
public partial class ExpressionSimplifier
{
    /// <summary>
    /// Replaces an ordinary <see cref="double"/>/<see cref="float"/> addition, subtraction, multiplication or division that has a
    /// <c>NaN</c> operand by that constant, when the policy lets the other operand disappear (<see cref="CanAbsorbIntoNaN"/>).
    /// </summary>
    /// <param name="expression">A transformed expression.</param>
    /// <returns>The <c>NaN</c> operand, or <paramref name="expression"/> unchanged.</returns>
    private Expression FoldNaNOperand(Expression expression)
        => expression is BinaryExpression binary && TryFoldNaNOperation(binary, binary.Left, binary.Right, out ConstantExpression? nan)
            ? nan
            : expression;

    /// <summary>
    /// The priority recognition of mission NAN (phase I): a prepared <c>NaN</c> operation whose other operand the policy lets
    /// disappear is folded before its rules are dispatched, for the built-in type only.
    /// </summary>
    /// <param name="node">The prepared node.</param>
    /// <param name="result">Receives the <c>NaN</c> constant.</param>
    /// <returns><see langword="true"/> when the node folds.</returns>
    /// <remarks>
    /// <para>
    /// The fold used to run after the rules only. A rule may then distribute the <c>NaN</c> into a node it builds without
    /// finishing it: on <c>(x / y) / NaN</c>, <c>DivisionOfDivision</c> builds <c>x / (y * NaN)</c>, the commutation rebuilds
    /// <c>NaN * y</c> as built (a non-finite constant is not finished), and the next call folded it (32 two-call cases of the S5
    /// corpus). Deciding first leaves no such node behind. It is not a rule: no candidate is added to the dispatch, and the path
    /// without <c>NaN</c> is one virtual call and the type tests of <see cref="TryGetNaNOperand"/>.
    /// </para>
    /// <para>
    /// The symbolic identities of a parameter that may be <c>NaN</c> at run time are untouched: only a <c>NaN</c> constant
    /// operand is recognized. A derived simplifier keeps the historical order (its own rules see the <c>NaN</c> node, then the
    /// fold runs after them), so the rules it declares observe the same nodes as before.
    /// </para>
    /// </remarks>
    internal override bool TryShortCircuitPrepared(Expression node, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expression? result)
    {
        // The recognition (two type switches) comes first and is not repeated by the decision (review P3).
        if (node is BinaryExpression binary
            && TryRecognizeNaNOperation(binary, binary.Left, binary.Right, out ConstantExpression? nan, out Expression? other)
            && StabilizesRebuiltForms
            && DecideNaNFold(binary, other, recordable: true))
        {
            result = nan;
            return true;
        }

        result = null;
        return false;
    }

    /// <summary>
    /// The fold of one binary node whose operands are <paramref name="left"/> and <paramref name="right"/>: recognition, the
    /// operation's own refusal record, then the authorization of the other operand; a refusal is recorded for the node.
    /// </summary>
    /// <param name="binary">The node (its operator, type and method are read).</param>
    /// <param name="left">The left operand the decision is about: the node's own, or the prepared operand that replaces it.</param>
    /// <param name="right">The right operand the decision is about.</param>
    /// <param name="nan">Receives the <c>NaN</c> constant of the result.</param>
    /// <returns><see langword="true"/> when the node folds to <paramref name="nan"/>.</returns>
    /// <remarks>
    /// The operand shapes are tested first, so a node without a <c>NaN</c> operand costs two type switches. The operator is
    /// checked only then (<see cref="IsNaNCandidateOperation"/>): a power, a remainder, a checked, lifted or user-defined operator
    /// is never folded. A refusal is recorded by node reference, so it is read and written only when <paramref name="left"/> and
    /// <paramref name="right"/> are the very operands of <paramref name="binary"/> (review P2.3): a record then always describes
    /// the node's effective operands. With other operands (a finalization handed prepared operands that are not the node's), the
    /// decision is made without any record.
    /// </remarks>
    private bool TryFoldNaNOperation(BinaryExpression binary, Expression left, Expression right, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ConstantExpression? nan)
    {
        if (!TryRecognizeNaNOperation(binary, left, right, out nan, out Expression? other)) return false;
        if (DecideNaNFold(binary, other, recordable: ReferenceEquals(left, binary.Left) && ReferenceEquals(right, binary.Right))) return true;
        nan = null;
        return false;
    }

    /// <summary>
    /// The recognition of a <c>NaN</c> operation: one operand is a <c>NaN</c> (<see cref="TryGetNaNOperand"/>) and the node is an
    /// ordinary floating-point addition, subtraction, multiplication or division (<see cref="IsNaNCandidateOperation"/>).
    /// </summary>
    /// <param name="binary">The node.</param>
    /// <param name="left">Its left operand.</param>
    /// <param name="right">Its right operand.</param>
    /// <param name="nan">Receives the <c>NaN</c> constant.</param>
    /// <param name="other">Receives the operand the fold would drop.</param>
    /// <returns><see langword="true"/> for a recognized <c>NaN</c> operation.</returns>
    private static bool TryRecognizeNaNOperation(BinaryExpression binary, Expression left, Expression right,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ConstantExpression? nan, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expression? other)
    {
        if (TryGetNaNOperand(left, out nan)) other = right;
        else if (TryGetNaNOperand(right, out nan)) other = left;
        else
        {
            other = null;
            return false;
        }

        if (IsNaNCandidateOperation(binary)) return true;
        nan = null;
        other = null;
        return false;
    }

    /// <summary>The decision on a recognized <c>NaN</c> operation, with its refusal record when <paramref name="recordable"/>.</summary>
    /// <param name="binary">The recognized node.</param>
    /// <param name="other">The operand the fold would drop.</param>
    /// <param name="recordable">Whether the decision is about the node's own operands, so that a record describes it.</param>
    /// <returns><see langword="true"/> when the node folds.</returns>
    private bool DecideNaNFold(BinaryExpression binary, Expression other, bool recordable)
    {
        if (recordable && IsRecordedNaNRefusal(binary)) return false;
        if (CanAbsorbIntoNaN(other)) return true;
        if (recordable) RecordNaNRefusal(binary);
        return false;
    }

    /// <summary>
    /// The single authorization of the <c>NaN</c> fold: whether the evaluation of <paramref name="operand"/>, absorbed by an
    /// operation whose result is necessarily <c>NaN</c>, may disappear under <see cref="ExpressionSimplifierOptions.NaNFoldingMode"/>.
    /// </summary>
    /// <param name="operand">The prepared operand (or term, or factor) the fold would drop.</param>
    /// <returns><see langword="true"/> when it may be dropped.</returns>
    /// <remarks>
    /// <para>
    /// The checks run from the cheapest, following §3.1 of the mission. <see cref="ExpressionNaNFoldingMode.Aggressive"/> drops
    /// any operand without analyzing it: the numeric property was established by the caller, and the user chose to lose the
    /// evaluations. Otherwise a <c>NaN</c> node whose fold this instance already refused in the running operation is refused
    /// again in constant time (<see cref="HoldsRecordedNaNRefusal"/>), which keeps nested refusals linear (C2b); then the historical
    /// whitelist (<see cref="IsEliminableFloatingOperand"/>) accepts IEEE arithmetic over constants and parameters without
    /// analysis; then the operand, and it alone, is classified by <see cref="ExpressionBehaviorAnalysis"/> and asked the ordinary
    /// permission (<c>ExpressionBehaviorPermissions.CanDiscard</c>: no side effect, no unknown code, no untrusted declaration, an
    /// allocation only under aggressive simplification, an exception only of a category the policy does not preserve). Under
    /// <see cref="ExpressionNaNFoldingMode.Mathematical"/>, an operand that permission refuses and that has neither a side effect
    /// nor unknown code is walked once more by <see cref="CanDiscardMathematically"/>, which lifts the exceptions of admissible
    /// deterministic functions only.
    /// </para>
    /// <para>
    /// The analysis runs no user code, reads no member of an opaque node, and joins the running operation through
    /// <c>AnalyzeWithinOperation</c>, whose structural budget counts its visits. The operand is analyzed out of its lexical
    /// context, which is conservative and makes the answer a function of the node and of the policy only.
    /// </para>
    /// </remarks>
    private bool CanAbsorbIntoNaN(Expression operand)
    {
        SimplificationMetadataStatistics? statistics = t_metadataStatistics;
        if (statistics is not null) statistics.NaNFoldDecisions++;
        ExpressionNaNFoldingMode mode = _options.NaNFoldingMode;
        if (mode == ExpressionNaNFoldingMode.Aggressive) return true;
        if (HoldsRecordedNaNRefusal(operand))
        {
            if (statistics is not null) statistics.NaNRefusalRecordHits++;
            return false;
        }

        int whitelistVisits = EliminableWhitelistVisits;
        if (IsEliminableFloatingOperand(operand, ref whitelistVisits)) return true;

        if (statistics is not null) statistics.NaNFoldAnalyses++;
        ExpressionBehavior behavior = ExpressionBehaviorAnalysis.AnalyzeWithinOperation(operand, ResourceLimits);
        if (ExpressionBehaviorPermissions.CanDiscard(behavior, _options)) return true;
        if (mode != ExpressionNaNFoldingMode.Mathematical
            || (ExpressionBehaviorPermissions.Effective(behavior, _options.TrustPolicy) & (ExpressionBehaviors.SideEffects | ExpressionBehaviors.Unknown)) != 0)
        {
            return false;
        }

        if (statistics is not null) statistics.NaNMathematicalWalks++;
        return CanDiscardMathematically(operand);
    }

    #region Refusal records

    /// <summary>
    /// Determines whether <paramref name="operand"/> is, or directly evaluates, a <c>NaN</c> node whose fold this instance refused
    /// in the running operation, so that it cannot be dropped either.
    /// </summary>
    /// <param name="operand">The operand the fold would drop.</param>
    /// <returns><see langword="true"/> when the drop is known to be refused without analyzing <paramref name="operand"/>.</returns>
    /// <remarks>
    /// <para>
    /// A refused <c>NaN</c> node keeps an operand whose evaluation may not disappear under this policy. Every permission the fold
    /// asks is monotone: an operand that is that node, or an ordinary method-less arithmetic node evaluating it, evaluates that
    /// operand too, so the analysis (and the mathematical walk, which descends ordinary arithmetic) would refuse it as well.
    /// </para>
    /// <para>
    /// Before mission NAN the presence of a <c>NaN</c> node was itself taken as the proof of a refusal (C2b,
    /// <c>HoldsRefusedNaNFold</c>), which a node rebuilt after its own preparation contradicts: it has not been through the fold.
    /// The refusal is now a record (<see cref="RecordNaNRefusal"/>) of the operation's metadata table (a dictionary of its own,
    /// created by the first refusal), owned by this instance; a
    /// node without a record is analyzed. Only the operand itself and its direct operands are looked up: constant work.
    /// </para>
    /// </remarks>
    private bool HoldsRecordedNaNRefusal(Expression operand)
    {
        if (operand is not BinaryExpression binary || !IsNaNCandidateOperation(binary)) return false;
        if (IsRecordedNaNRefusal(binary)) return true;
        return (binary.Left is BinaryExpression left && IsRecordedNaNRefusal(left))
            || (binary.Right is BinaryExpression right && IsRecordedNaNRefusal(right));
    }

    /// <summary>Whether this instance recorded a refusal of the <c>NaN</c> fold for <paramref name="node"/> in the running operation.</summary>
    /// <param name="node">The node.</param>
    /// <returns><see langword="true"/> for a recorded refusal.</returns>
    private bool IsRecordedNaNRefusal(Expression node)
        => ExpressionResourceBudget.ActiveSession?.SimplificationMetadata is { } table && table.HasNaNRefusal(node, this);

    /// <summary>
    /// Records that the <c>NaN</c> fold of this instance refused to drop the other operand of <paramref name="node"/>, for the
    /// rest of the running operation (its metadata table, released with its resource session). Outside an operation nothing is
    /// recorded.
    /// </summary>
    /// <param name="node">The kept <c>NaN</c> node.</param>
    /// <remarks>
    /// The record is bound to the node (immutable), to this instance (its policy is immutable) and to the operation: a nested
    /// simplification by another instance, the comparer's included, neither reads nor writes it, and no record survives the
    /// public call. It is not a cache of a result that could change: the same node under the same policy is refused again.
    /// </remarks>
    private void RecordNaNRefusal(Expression node)
    {
        if (ExpressionResourceBudget.ActiveSession is { } session) (session.SimplificationMetadata ??= new ExpressionMetadataTable()).SetNaNRefusal(node, this);
    }

    #endregion

    #region Mathematical derogation

    /// <summary>
    /// The derogation of <see cref="ExpressionNaNFoldingMode.Mathematical"/>: whether the evaluation of <paramref name="expression"/>
    /// may disappear when the exceptions an admissible deterministic function raises itself are no obstacle.
    /// </summary>
    /// <param name="expression">A node of the absorbed operand.</param>
    /// <returns><see langword="true"/> when every evaluation of the node may disappear under the derogation.</returns>
    /// <remarks>
    /// <para>
    /// An aggregated classification of the whole operand cannot tell where an exception comes from: in <c>S((double)(10 / i))</c>
    /// it may come from <c>S</c> or from its argument. This walk therefore classifies each node of the call structure on its own
    /// (<see cref="ExpressionMethodBehaviors"/>, <see cref="ExpressionBehaviorRules"/>, the classifications the analysis uses, no
    /// second infrastructure) and lifts the exception flags of the called member only, never those of its receiver, of its
    /// arguments or of an intrinsic operator (an integral division keeps its exception). A method node is admitted when its own
    /// classification is discardable, or when it is an admissible deterministic function (<see cref="IsDeterministicFunction"/>);
    /// a receiver must not be a possible null reference unless runtime exceptions are not preserved. Any other node family (a
    /// member read, a block, a lambda, a conditional…) is classified with its whole subtree by the ordinary analysis and needs the
    /// ordinary permission.
    /// </para>
    /// <para>
    /// Each node is visited once and charged to the structural budget; the walk reads no member of an opaque node (it is refused
    /// by the ordinary analysis without being read) and runs no user code: a function is never executed to check it.
    /// </para>
    /// </remarks>
    private bool CanDiscardMathematically(Expression expression)
    {
        // Recursive helper: guard the execution stack (ETC R1a-Security).
        ExpressionResourceBudget.EnsureStack();
        return expression switch
        {
            ConstantExpression or DefaultExpression or ParameterExpression => CanDiscardLeafMathematically(),
            MethodCallExpression call => CanDiscardMethodCallMathematically(call),
            BinaryExpression binary when IsWalkedBinary(binary) => CanDiscardBinaryMathematically(binary),
            UnaryExpression unary when IsWalkedUnary(unary) => CanDiscardUnaryMathematically(unary),
            _ => ExpressionBehaviorPermissions.CanDiscard(ExpressionBehaviorAnalysis.AnalyzeWithinOperation(expression, ResourceLimits), _options),
        };
    }

    /// <summary>A constant, a default value or a parameter read: nothing to preserve (a read of mutable state may be dropped).</summary>
    /// <returns><see langword="true"/>, after charging the visit.</returns>
    private static bool CanDiscardLeafMathematically()
    {
        ExpressionResourceBudget.ConsumeStructuralVisit();
        return true;
    }

    /// <summary>
    /// A method call under the derogation. Obligations: the called member is discardable or an admissible deterministic function
    /// (<see cref="IsAdmissibleMember"/>, the derogation itself); the receiver keeps its own obligations, including the null
    /// reference it may be (<see cref="CanDiscardReceiverMathematically"/>); every argument is walked with the same rule, so an
    /// argument's exception, side effect or unknown code keeps the call.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <returns><see langword="true"/> when the call may disappear.</returns>
    private bool CanDiscardMethodCallMathematically(MethodCallExpression call)
    {
        ExpressionResourceBudget.ConsumeStructuralVisit();
        if (!IsAdmissibleMember(call.Method) || !CanDiscardReceiverMathematically(call.Object)) return false;
        for (int index = 0; index < call.Arguments.Count; index++)
        {
            if (!CanDiscardMathematically(call.Arguments[index])) return false;
        }

        return true;
    }

    /// <summary>Whether the walk descends a binary node: not an assignment, a coalescing or a node with a conversion lambda.</summary>
    /// <param name="binary">The node.</param>
    /// <returns><see langword="true"/> for a walked node; the others need the ordinary permission for their subtree.</returns>
    private static bool IsWalkedBinary(BinaryExpression binary)
        => binary.Conversion is null
            && binary.NodeType != ExpressionType.Coalesce
            && ExpressionBehaviorRules.CompoundOperator(binary.NodeType) is null;

    /// <summary>
    /// A binary node under the derogation. Obligations: an intrinsic operator keeps its own behavior under the ordinary
    /// permission (an integral division keeps its exception); a method-bearing node keeps what its site does besides the method
    /// (<see cref="ExpressionBehaviorRules.BinaryMethodSite"/>: a user short-circuit is unknown code) under the ordinary permission,
    /// and only the method itself may be derogated; both operands are walked.
    /// </summary>
    /// <param name="binary">The node.</param>
    /// <returns><see langword="true"/> when the node may disappear.</returns>
    private bool CanDiscardBinaryMathematically(BinaryExpression binary)
    {
        ExpressionResourceBudget.ConsumeStructuralVisit();
        bool own = binary.Method is { } method
            ? CanDiscardOwnBehavior(ExpressionBehaviorRules.BinaryMethodSite(binary)) && IsAdmissibleMember(method)
            : CanDiscardOwnBehavior(ExpressionBehaviorRules.IntrinsicBinary(binary.NodeType, binary.Type, binary.Right));
        return own && CanDiscardMathematically(binary.Left) && CanDiscardMathematically(binary.Right);
    }

    /// <summary>
    /// Whether the walk descends a unary node: not a quote, a throw or an increment, and its operand is not opaque (an opaque
    /// operand's type is never read; the ordinary analysis classifies it as unknown code).
    /// </summary>
    /// <param name="unary">The node.</param>
    /// <returns><see langword="true"/> for a walked node.</returns>
    private static bool IsWalkedUnary(UnaryExpression unary)
        => unary.NodeType is not (ExpressionType.Quote or ExpressionType.Throw
                or ExpressionType.PreIncrementAssign or ExpressionType.PreDecrementAssign
                or ExpressionType.PostIncrementAssign or ExpressionType.PostDecrementAssign)
            && !ExpressionOpacity.IsOpaque(unary.Operand);

    /// <summary>
    /// A unary node under the derogation. Obligations: an intrinsic operator or conversion keeps its own behavior under the
    /// ordinary permission; a method-bearing node keeps what its site does before the method (review P1.1:
    /// <see cref="ExpressionBehaviorRules.UnaryMethodSite"/>, the unwrapping of a nullable operand by a lifted conversion, a
    /// runtime exception of the site) under the ordinary permission, and only the method itself may be derogated; the operand is
    /// walked.
    /// </summary>
    /// <param name="unary">The node.</param>
    /// <returns><see langword="true"/> when the node may disappear.</returns>
    private bool CanDiscardUnaryMathematically(UnaryExpression unary)
    {
        ExpressionResourceBudget.ConsumeStructuralVisit();
        bool own = unary.Method is { } method
            ? CanDiscardOwnBehavior(ExpressionBehaviorRules.UnaryMethodSite(unary)) && IsAdmissibleMember(method)
            : CanDiscardOwnBehavior(ExpressionBehaviorRules.IntrinsicUnary(unary.NodeType, unary.Operand.Type, unary.Type));
        return own && CanDiscardMathematically(unary.Operand);
    }

    /// <summary>
    /// Whether the execution of <paramref name="method"/>, its receiver and arguments excluded, may disappear under the
    /// mathematical derogation: its own classification is discardable under the ordinary permissions, or it is an admissible
    /// deterministic function (<see cref="IsDeterministicFunction"/>).
    /// </summary>
    /// <param name="method">The called method, operator method or conversion method.</param>
    /// <returns><see langword="true"/> when its execution may disappear.</returns>
    private bool IsAdmissibleMember(MethodInfo method)
    {
        ExpressionBehaviors own = ExpressionMethodBehaviors.Classify(method);
        return CanDiscardOwnBehavior(own) || IsDeterministicFunction(own);
    }

    /// <summary>
    /// Whether a member classified <paramref name="own"/> is an admissible deterministic function: under the trust policy it has
    /// no side effect, no unknown code and no nondeterminism, and it allocates only when aggressive simplification allows it to
    /// disappear. Its exceptions, whatever their category, are no obstacle: that is the derogation.
    /// </summary>
    /// <param name="own">The classification of the member alone (<see cref="ExpressionMethodBehaviors.Classify"/>).</param>
    /// <returns><see langword="true"/> for an admissible deterministic function.</returns>
    /// <remarks>
    /// A trusted numeric function (<see cref="Math"/>, the numeric types) is verified; a <see cref="DeterministicAttribute"/>
    /// declaration counts only under <see cref="ExpressionTrustPolicy.TrustDeclarations"/>, since under
    /// <see cref="ExpressionTrustPolicy.Verified"/> it is widened to unknown code (<c>ExpressionBehaviorPermissions.Effective</c>).
    /// Reading the state of its arguments is no obstacle: dropping a read is unobservable.
    /// </remarks>
    private bool IsDeterministicFunction(ExpressionBehaviors own)
    {
        ExpressionBehaviors flags = ExpressionBehaviorPermissions.Effective(new ExpressionBehavior(own), _options.TrustPolicy);
        ExpressionBehaviors obstacles = ExpressionBehaviors.SideEffects | ExpressionBehaviors.Unknown | ExpressionBehaviors.Nondeterministic;
        if (!_options.AggressiveSimplification) obstacles |= ExpressionBehaviors.Allocates;
        return (flags & obstacles) == 0;
    }

    /// <summary>Whether the behavior of one node, its children excluded, may be discarded under the ordinary permissions.</summary>
    /// <param name="own">The classification of the node alone.</param>
    /// <returns><see langword="true"/> when it may be discarded.</returns>
    private bool CanDiscardOwnBehavior(ExpressionBehaviors own)
        => ExpressionBehaviorPermissions.CanDiscard(new ExpressionBehavior(own), _options);

    /// <summary>
    /// Whether the receiver of an instance call may disappear under the mathematical derogation: its evaluation, and the null
    /// reference it may be (a runtime exception of the call site, not of the function), which only a policy that does not
    /// preserve runtime exceptions lets disappear.
    /// </summary>
    /// <param name="receiver">The receiver, or <see langword="null"/> for a static call.</param>
    /// <returns><see langword="true"/> when the receiver may disappear.</returns>
    private bool CanDiscardReceiverMathematically(Expression? receiver)
    {
        if (receiver is null) return true;
        if (ExpressionOpacity.IsOpaque(receiver)) return false;
        bool mayBeNull = receiver is not ConstantExpression { Value: not null } && !receiver.Type.IsValueType;
        if (mayBeNull && (ExpressionBehaviorPermissions.PreservedExceptions(_options.ExceptionPreservation) & ExpressionBehaviors.MayThrowRuntime) != 0) return false;
        return CanDiscardMathematically(receiver);
    }

    #endregion

    #region Canonicalizations

    /// <summary>
    /// Absorbs the terms of an ordinary <see cref="double"/>/<see cref="float"/> sum that holds a <c>NaN</c> constant term
    /// (mission NAN, phases G and H): the sum is <c>NaN</c>, every term the policy lets disappear (<see cref="CanAbsorbIntoNaN"/>)
    /// is dropped, and the others are kept with their signs, in source order, after the <c>NaN</c> constant.
    /// </summary>
    /// <param name="terms">The inert signed terms of the sum, constants aggregated (a constant is never pinned).</param>
    /// <param name="pinned">The pinned terms split from <paramref name="terms"/>, in source order, or <see langword="null"/>.</param>
    /// <param name="type">The type of the sum.</param>
    /// <param name="result">Receives the <c>NaN</c> constant, or the <c>NaN</c> constant followed by the kept terms.</param>
    /// <returns><see langword="true"/> when a <c>NaN</c> term was found.</returns>
    /// <remarks>
    /// <para>
    /// Called by <see cref="CanonicalizeAdditiveTerms"/> once the pinned terms are split and the constants aggregated: an explicit
    /// <c>NaN</c> is an inert constant, so it is among the inert terms, and so is a <c>NaN</c> produced by the aggregation
    /// (<c>Infinity - Infinity</c>); the pinned terms are asked after the inert ones, in source order. So a reassociation that rebuilds a
    /// sum (<c>NaN - (10 + R)</c>, gen#983) is finalized at once, and no symbolic identity of the canonicalization (monomial
    /// merges, cancellations, factorings, F3) ever sees a <c>NaN</c> term.
    /// </para>
    /// <para>
    /// A collection of terms is not a permission to drop the sum: each term is asked on its own. The kept terms evaluate in their
    /// source order, with their exceptions; dropping a term the policy lets disappear moves no other evaluation. A kept result
    /// is recorded as a refusal (<see cref="RecordNaNRefusal"/>), so its parent does not analyze the kept terms again.
    /// </para>
    /// </remarks>
    private bool TryAbsorbAdditiveNaN(List<(Expression Term, bool IsNegative)> terms, List<(Expression Term, bool IsNegative)>? pinned, Type type, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expression? result)
    {
        result = null;
        if (type != typeof(double) && type != typeof(float)) return false;

        ConstantExpression? nan = null;
        for (int index = 0; index < terms.Count && nan is null; index++)
        {
            TryGetNaNOperand(terms[index].Term, out nan);
        }

        if (nan is null || nan.Type != type) return false;

        var kept = new List<(Expression Term, bool IsNegative)>();
        KeepUnabsorbedTerms(terms, kept);
        if (pinned is not null) KeepUnabsorbedTerms(pinned, kept);
        if (kept.Count == 0)
        {
            result = nan;
            return true;
        }

        result = BuildPinnedAdditiveChain([nan], kept, type);
        RecordNaNRefusal(result);
        return true;
    }

    /// <summary>Appends to <paramref name="kept"/>, in order, the terms of <paramref name="terms"/> that are not <c>NaN</c> and may not be absorbed.</summary>
    /// <param name="terms">The signed terms.</param>
    /// <param name="kept">The kept terms.</param>
    private void KeepUnabsorbedTerms(List<(Expression Term, bool IsNegative)> terms, List<(Expression Term, bool IsNegative)> kept)
    {
        foreach ((Expression Term, bool IsNegative) term in terms)
        {
            if (TryGetNaNOperand(term.Term, out _) || CanAbsorbIntoNaN(term.Term)) continue;
            kept.Add(term);
        }
    }

    /// <summary>
    /// Absorbs the factors of an ordinary <see cref="double"/>/<see cref="float"/> product that holds a <c>NaN</c> factor (mission
    /// NAN): the product is <c>NaN</c> (<c>NaN * 0</c> and <c>NaN * Infinity</c> included), every factor the policy lets disappear
    /// is dropped, and the others are kept in source order after the <c>NaN</c> constant. The sign of the product, which only
    /// changes the sign bit of a <c>NaN</c>, is not kept.
    /// </summary>
    /// <param name="factors">The inert factors, constants folded (a constant is never pinned).</param>
    /// <param name="pinned">The pinned factors split from <paramref name="factors"/>, in source order, or <see langword="null"/>.</param>
    /// <param name="result">Receives the <c>NaN</c> constant, or the <c>NaN</c> constant times the kept factors.</param>
    /// <returns><see langword="true"/> when a <c>NaN</c> factor was found.</returns>
    /// <remarks>
    /// Called by <see cref="BuildCanonicalProduct"/> once the pinned factors are split and the constants folded (an explicit
    /// <c>NaN</c>, or one produced by <c>0 * Infinity</c>). The type of the product is that of the <c>NaN</c> constant: the factors of an ordinary product all
    /// have the product's type, and no other factor's type is read (an opaque node's never is).
    /// </remarks>
    private bool TryAbsorbMultiplicativeNaN(List<Expression> factors, List<Expression>? pinned, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Expression? result)
    {
        result = null;
        ConstantExpression? nan = null;
        for (int index = 0; index < factors.Count && nan is null; index++)
        {
            TryGetNaNOperand(factors[index], out nan);
        }

        if (nan is null) return false;

        var kept = new List<Expression> { nan };
        KeepUnabsorbedFactors(factors, kept);
        if (pinned is not null) KeepUnabsorbedFactors(pinned, kept);
        if (kept.Count == 1)
        {
            result = nan;
            return true;
        }

        result = BuildRightAssociative(kept, Expression.Multiply);
        RecordNaNRefusal(result);
        return true;
    }

    /// <summary>Appends to <paramref name="kept"/>, in order, the factors of <paramref name="factors"/> that are not <c>NaN</c> and may not be absorbed.</summary>
    /// <param name="factors">The factors.</param>
    /// <param name="kept">The kept factors.</param>
    private void KeepUnabsorbedFactors(List<Expression> factors, List<Expression> kept)
    {
        foreach (Expression factor in factors)
        {
            if (TryGetNaNOperand(factor, out _) || CanAbsorbIntoNaN(factor)) continue;
            kept.Add(factor);
        }
    }

    #endregion

    #region Recognition

    /// <summary>
    /// Determines whether <paramref name="node"/> is an ordinary, method-less <see cref="double"/> or <see cref="float"/>
    /// addition, subtraction, multiplication or division with a <c>NaN</c> operand (<see cref="TryGetNaNOperand"/>).
    /// </summary>
    /// <param name="node">A node.</param>
    /// <returns><see langword="true"/> for such a node.</returns>
    private static bool IsNaNOperation(Expression node)
        => node is BinaryExpression binary
            && IsNaNCandidateOperation(binary)
            && (TryGetNaNOperand(binary.Left, out _) || TryGetNaNOperand(binary.Right, out _));

    /// <summary>
    /// Determines whether <paramref name="binary"/> is an ordinary, method-less <see cref="double"/> or <see cref="float"/>
    /// addition, subtraction, multiplication or division, which evaluates both operands, adds no behavior of its own and returns
    /// <c>NaN</c> whenever an operand is <c>NaN</c>.
    /// </summary>
    /// <param name="binary">A binary node.</param>
    /// <returns><see langword="true"/> for such a node.</returns>
    private static bool IsNaNCandidateOperation(BinaryExpression binary)
        => binary.Method is null
            && binary.NodeType is ExpressionType.Add or ExpressionType.Subtract or ExpressionType.Multiply or ExpressionType.Divide
            && (binary.Type == typeof(double) || binary.Type == typeof(float))
            && IsOrdinaryBinaryArithmetic(binary);

    /// <summary>
    /// Recognizes an operand that is, or immediately wraps, a <c>NaN</c> constant: the constant itself, its
    /// ordinary negation, or a candidate operation (<see cref="IsNaNCandidateOperation"/>) of two constants one of which is
    /// <c>NaN</c>, such as <c>c - NaN</c> or <c>NaN - c</c>.
    /// </summary>
    /// <param name="operand">An operand of the node being folded.</param>
    /// <param name="nan">Receives the <c>NaN</c> constant.</param>
    /// <returns><see langword="true"/> when the operand evaluates to that <c>NaN</c> without any effect.</returns>
    /// <remarks>
    /// The wrapped shapes are the negative-term forms <see cref="CanonicalizeAdditiveExpression"/> and
    /// <see cref="SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)"/> build without passing
    /// them back through <see cref="PrepareExpression"/> (<c>x - NaN</c> becomes <c>(0 - NaN) + x</c>), and the constant pairs a
    /// reassociation of a derived simplifier rebuilds without finalizing them (<c>NaN - (x*y + 1)</c> gives
    /// <c>(NaN - 1) - x*y</c>; mission NAN, the pair is generalized from <c>c - NaN</c> to every candidate operator and side).
    /// The look-ahead is one level deep, so the common path stays a few type tests.
    /// </remarks>
    private static bool TryGetNaNOperand(Expression operand, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ConstantExpression? nan)
    {
        // Shape and value tests first; the ordinary-operator table is only consulted once a NaN is found.
        nan = operand switch
        {
            ConstantExpression constant when IsNaNConstant(constant) => constant,
            UnaryExpression { Operand: ConstantExpression constant } unary when IsNaNConstant(constant) && IsOrdinaryUnaryNegate(unary) => constant,
            BinaryExpression { Left: ConstantExpression left, Right: ConstantExpression right } binary
                when (IsNaNConstant(right) || IsNaNConstant(left)) && IsNaNCandidateOperation(binary) => IsNaNConstant(right) ? right : left,
            _ => null,
        };
        return nan is not null;
    }

    /// <summary>Determines whether <paramref name="expression"/> is a <see cref="double"/> or <see cref="float"/> <c>NaN</c> constant.</summary>
    /// <param name="expression">The operand to test.</param>
    /// <returns><see langword="true"/> for a <c>NaN</c> constant, whatever its payload.</returns>
    private static bool IsNaNConstant(Expression expression)
        => expression is ConstantExpression constant
            && constant.Value switch
            {
                double doubleValue => double.IsNaN(doubleValue),
                float floatValue => float.IsNaN(floatValue),
                _ => false,
            };

    /// <summary>
    /// Determines whether evaluating <paramref name="expression"/> is free of observable effects and cannot throw, by type tests
    /// only (S5 P11b): the fast path of <see cref="CanAbsorbIntoNaN"/>, which no policy refuses.
    /// </summary>
    /// <param name="expression">An operand of an ordinary <see cref="double"/>/<see cref="float"/> operation.</param>
    /// <param name="visits">The visits left to the fast path; at zero it answers <see langword="false"/> (undecided).</param>
    /// <returns><see langword="true"/> when the operand may be dropped under every policy; <see langword="false"/> when it may not, or is undecided.</returns>
    /// <remarks>
    /// <para>
    /// A whitelist, checked recursively: a <see cref="double"/>/<see cref="float"/> constant, a
    /// <see cref="double"/>/<see cref="float"/> parameter or variable read, and an ordinary (non-lifted,
    /// predefined, unchecked) addition, subtraction, multiplication, division or negation of such operands.
    /// IEEE-754 arithmetic on these types never throws: division by zero and overflow produce infinities.
    /// Until mission NAN it was the whole decision of the default policy; it is now a shortcut, and an operand it rejects (a
    /// power, <c>Math.Sin(x)</c>, a conversion) is decided by <see cref="CanAbsorbIntoNaN"/>.
    /// </para>
    /// <para>
    /// This is about running the simplified expression, not about simplifying it: it is distinct from
    /// the former <c>MightInvokeUserCodeWhenSimplified</c> predicate, which only predicts whether simplification reaches user
    /// code. It only inspects node types and static types, so it runs no user code itself and allocates nothing.
    /// </para>
    /// </remarks>
    private static bool IsEliminableFloatingOperand(Expression expression, ref int visits)
    {
        // Recursive helper: guard the execution stack (ETC R1a-Security).
        ExpressionResourceBudget.EnsureStack();

        // Review P2.2: the fast path walks occurrences, not distinct nodes, and is not charged to the budget; past a constant
        // number of visits it gives up, and the charged behavior analysis decides (a shared DAG is then walked under the budget).
        if (--visits < 0) return false;

        // ETC R4: the class is tested first, so an extension node is rejected before its virtual Type is read.
        if (expression is not (ConstantExpression or ParameterExpression or BinaryExpression or UnaryExpression)) return false;
        if (expression.Type != typeof(double) && expression.Type != typeof(float)) return false;
        return expression switch
        {
            ConstantExpression or ParameterExpression => true,
            BinaryExpression binary => binary.NodeType is ExpressionType.Add or ExpressionType.Subtract or ExpressionType.Multiply or ExpressionType.Divide
                && IsOrdinaryBinaryArithmetic(binary)
                && IsEliminableFloatingOperand(binary.Left, ref visits)
                && IsEliminableFloatingOperand(binary.Right, ref visits),
            UnaryExpression unary => IsOrdinaryUnaryNegate(unary) && IsEliminableFloatingOperand(unary.Operand, ref visits),
            _ => false,
        };
    }

    /// <summary>
    /// The number of nodes the whitelist fast path (<see cref="IsEliminableFloatingOperand"/>) may visit for one operand before it
    /// leaves the decision to the charged behavior analysis (review P2.2). A constant, so the uncharged work per decision is
    /// constant whatever the sharing of the operand.
    /// </summary>
    internal const int EliminableWhitelistVisits = 64;

    #endregion
}
