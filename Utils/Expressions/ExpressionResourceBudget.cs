using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Utils.Expressions;

/// <summary>
/// Per-thread resource session shared by the expression-tree engine (ETC R1a-Security): validates the input of every
/// public operation, counts transformation and structural visits against the operation's budgets, guards the
/// execution stack of every recursive walk, and turns an exhausted stack into an
/// <see cref="ExpressionResourceLimitException"/> at the outermost operation boundary.
/// </summary>
/// <remarks>
/// <para>
/// <b>Operations.</b> <see cref="Run{TState, TResult}"/> brackets one public operation. The outermost operation on a
/// thread starts the counters at zero with its own limits. A nested operation (a public call made by a rule or by user
/// code while an operation runs on the same thread) joins it: the counters keep running, its input is validated
/// against the tighter of the active and its own depth/node limits, and each visit budget becomes the tighter of the
/// active deadline and "visits already made + its own budget". When it returns, the previous limits are restored and
/// the visits it made stay counted. A nested call can therefore tighten, never loosen, and never reset the budget.
/// </para>
/// <para>
/// <b>Visits.</b> <see cref="ConsumeTransformVisit"/> is called once per execution of the transformation engine on a
/// node (whatever the entry: <c>TransformCore</c> or a prepared-operand path); the stack of the transformation descent is
/// checked by <c>TransformCore</c> itself, the only method every descent goes through. <see cref="ConsumeStructuralVisit"/>
/// is called once per node reached by a structural walk (equality, hashing, canonical keys and their comparisons,
/// substitution, inlining analysis) and also checks the stack, so a structural walk is stack-guarded by its accounting.
/// <see cref="EnsureStack"/> guards recursive helpers that are bounded by the size of their input and do not count work.
/// </para>
/// <para>
/// <b>Isolation.</b> The state lives in one per-thread object (<see cref="ThreadStaticAttribute"/>): the engine is
/// synchronous, so a thread runs at most one operation chain at a time and two threads never share counters or limits.
/// An operation is never resumed on another thread (no <c>await</c> inside the engine), which is why an
/// <c>AsyncLocal</c> would only add cost. Outside any operation the counters are not enforced (a walk entered without a
/// boundary is still stack-guarded); every entry point that can be reached without an enclosing operation opens one.
/// </para>
/// <para>
/// <b>Tracing.</b> A tracing scope (<see cref="ExpressionTransformTracing"/>) is ambient per execution context, because a
/// caller may open it before an <c>await</c>; it is read once, when the outermost operation opens, into
/// <see cref="Session.Trace"/>, so the engine itself never reads the <c>AsyncLocal</c>. Without any open scope that read is a
/// single static counter. A traced outermost operation runs through <c>RunTraced</c>, which lets the stack unwind before the
/// pending trace events are delivered, and installs a refusing session during every tracer callback.
/// </para>
/// <para>
/// <b>Exceptions.</b> Limits are checked only at visit and validation points, never in <c>finally</c> or <c>catch</c>
/// blocks, so an exception already in flight is never replaced; <see cref="Run{TState, TResult}"/> restores the
/// previous state in a <c>finally</c> block that does not throw. At the outermost boundary only, an
/// <see cref="InsufficientExecutionStackException"/> becomes an <see cref="ExpressionResourceLimitException"/> of kind
/// <see cref="ExpressionResourceLimitKind.Stack"/>, and a resource exception wrapped by reflective rule invocation
/// (<see cref="TargetInvocationException"/> only) is unwrapped. Any other exception, including a user exception that
/// wraps a resource exception, propagates unchanged.
/// </para>
/// </remarks>
internal static class ExpressionResourceBudget
{
    /// <summary>The session of this thread, created on its first operation and reused afterwards.</summary>
    [ThreadStatic]
    private static Session? _session;

    /// <summary>Gets whether an operation is running on this thread.</summary>
    internal static bool IsActive => _session is { OperationDepth: > 0 };

    /// <summary>
    /// Gets the session of this thread when an operation runs on it, otherwise <see langword="null"/>: one thread-local
    /// read for the hot checks of <c>TransformCore</c>.
    /// </summary>
    internal static Session? ActiveSession => _session is { OperationDepth: > 0 } session ? session : null;

    /// <summary>
    /// Gets the instance that owns the innermost running operation. <see cref="ExpressionTransformer.TransformCore(Expression)"/>
    /// recognizes its own recursion by it: a call on another (non engine-internal) instance is a nested public call.
    /// </summary>
    internal static object? Owner => ActiveSession?.Owner;

    /// <summary>Gets the operation nesting level on this thread (diagnostics and tests).</summary>
    internal static int OperationDepth => _session?.OperationDepth ?? 0;

    /// <summary>Gets the transformation visits made by the running operation chain (diagnostics and tests).</summary>
    internal static long TransformVisits => _session?.TransformVisits ?? 0;

    /// <summary>Gets the structural visits made by the running operation chain (diagnostics and tests).</summary>
    internal static long StructuralVisits => _session?.StructuralVisits ?? 0;

    /// <summary>
    /// Runs one public operation: opens (or joins) the operation, validates up to two inputs against the active depth
    /// and node limits, runs <paramref name="body"/>, and restores the previous state.
    /// </summary>
    /// <typeparam name="TState">The state passed to <paramref name="body"/> (a value tuple avoids any closure allocation).</typeparam>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="limits">The limits of the instance that owns the operation.</param>
    /// <param name="owner">The instance that owns the operation, or <see langword="null"/> for an internal walk.</param>
    /// <param name="root">The input to validate, or <see langword="null"/> for none.</param>
    /// <param name="secondRoot">A second input to validate (the other operand of an equality), or <see langword="null"/>.</param>
    /// <param name="state">The state passed to <paramref name="body"/>.</param>
    /// <param name="body">The operation; use a <see langword="static"/> lambda so the delegate is cached.</param>
    /// <returns>The result of <paramref name="body"/>.</returns>
    /// <exception cref="ExpressionResourceLimitException">An input or a budget exceeded a limit, or the stack ran out.</exception>
    internal static TResult Run<TState, TResult>(ExpressionResourceLimits limits, object? owner, Expression? root, Expression? secondRoot, TState state, Func<TState, TResult> body)
    {
        ArgumentNullException.ThrowIfNull(limits);
        Session session = _session ??= new Session();
        Scope scope = session.Enter(limits, owner, root, secondRoot);
        if (session.Trace is not null && scope.IsOutermost) return RunTraced(session, scope, root, secondRoot, state, body);
        try
        {
            ExpressionShapeValidator.Validate(root, session.MaxDepth, session.MaxNodes);
            ExpressionShapeValidator.Validate(secondRoot, session.MaxDepth, session.MaxNodes);
            return body(state);
        }
        catch (Exception exception) when (scope.IsOutermost && TryTranslate(exception, out Exception? translated, out bool created))
        {
            // A new Stack refusal is thrown as is; an unwrapped resource exception keeps its original stack trace.
            if (created) throw translated!;
            ExceptionDispatchInfo.Capture(translated!).Throw();
            throw;
        }
        finally
        {
            session.Exit(scope);
        }
    }

    /// <summary>
    /// Body of <see cref="Run{TState, TResult}"/> for an outermost operation started inside a tracing scope: the exception, if
    /// any, is caught without being rethrown from the handler, so the stack unwinds to this frame before the trace delivers its
    /// pending events (<see cref="ExpressionTraceSession.Complete"/>); the outcome is then the same as an untraced operation,
    /// except that a propagated exception carries the rethrow marker of <see cref="ExceptionDispatchInfo"/> in its stack trace.
    /// </summary>
    /// <typeparam name="TState">The state passed to <paramref name="body"/>.</typeparam>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="session">The thread's session, whose operation was just opened.</param>
    /// <param name="scope">The saved state, outermost.</param>
    /// <param name="root">The input to validate, or <see langword="null"/>.</param>
    /// <param name="secondRoot">A second input to validate, or <see langword="null"/>.</param>
    /// <param name="state">The state passed to <paramref name="body"/>.</param>
    /// <param name="body">The operation.</param>
    /// <returns>The result of <paramref name="body"/>.</returns>
    /// <exception cref="ExpressionResourceLimitException">An input or a budget exceeded a limit, or the stack ran out.</exception>
    private static TResult RunTraced<TState, TResult>(Session session, Scope scope, Expression? root, Expression? secondRoot, TState state, Func<TState, TResult> body)
    {
        ExpressionTraceSession trace = session.Trace!;
        ExceptionDispatchInfo? failure = null;
        TResult result = default!;
        try
        {
            ExpressionShapeValidator.Validate(root, session.MaxDepth, session.MaxNodes);
            ExpressionShapeValidator.Validate(secondRoot, session.MaxDepth, session.MaxNodes);
            result = body(state);
        }
        catch (Exception exception)
        {
            failure = ExceptionDispatchInfo.Capture(exception);
        }
        finally
        {
            session.Exit(scope);
        }

        trace.Complete(failure?.SourceException);
        if (failure is null) return result;

        if (TryTranslate(failure.SourceException, out Exception? translated, out bool created))
        {
            if (created) throw translated!;
            ExceptionDispatchInfo.Capture(translated!).Throw();
        }

        failure.Throw();
        return result;
    }

    /// <summary>
    /// Gets whether the running public operation can run user code that its comparison policy reaches (review of mission DUAL,
    /// mission OCE-I, <see cref="ExpressionUserCodeReach"/>): its input, or the input of an operation it is linked to, holds a value,
    /// a reflection object or a node whose code the engine may run under that policy. Decided on first use, once per decision and
    /// policy, and shared with the operations that inherit it; <see langword="false"/> outside any operation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Categories (mission OCE-I).</b> An operation of the public comparer (<see cref="ExpressionComparisonPolicy.PublicLegacy"/>)
    /// counts every category of <see cref="ExpressionUserCodeRisk"/>, as before: its rules call the <c>Equals</c> of opaque values. An
    /// algebraic operation (<see cref="ExpressionComparisonPolicy.Algebraic"/>, a simplification) calls no value equality, so it counts
    /// only the categories that remain (<see cref="ExpressionUserCodeRisk.Algebraic"/>: conversions, foreign reflection objects,
    /// extension or unknown nodes); an opaque constant whose only user code is its equality no longer suspends the dual convention.
    /// </para>
    /// <para>
    /// <b>Which input decides.</b> An outermost operation decides on its own inputs. Every nested public operation with inputs of its
    /// own (a public comparison started from a hook of a simplifier, a public simplification started from a user <c>Equals</c> or from a
    /// conversion, a derived simplifier's nested call) has a decision of its own, linked to the enclosing one: it may run user code of
    /// the categories asked when its own inputs hold some, or when the enclosing operation's do. Its own inputs are always classified:
    /// a positive answer of the enclosing decision for some categories (a conversion) never stands for the absence of another one
    /// (foreign metadata) in the new inputs (OCE-I review, P2). A question the enclosing decision already answered positively is
    /// answered at once, without walking. Only a nested operation without inputs, of the same policy, shares the enclosing decision.
    /// Before the review, an operation nested in one owned by an exact built-in instance shared that decision (mission DUAL): the
    /// engine's own continuations join the running operation instead (<c>JoinsRunningOperation</c>, <c>RunInternal</c>), so a nested
    /// public operation there was always started by user code, on inputs the enclosing decision had not classified.
    /// </para>
    /// <para>
    /// <b>Cost.</b> Nothing is walked when an operation opens: a decision walks its inputs only when a mechanism asks for it, at most
    /// once per category set asked (in practice the guard of the policy and, for the identity fast path of the algebraic relation, the
    /// foreign metadata); a nested public operation walks its own inputs at most once per category set, and never the enclosing ones
    /// again (their answers are kept by the enclosing decision).
    /// </para>
    /// </remarks>
    internal static bool UserCodeReachable => _session is { OperationDepth: > 0, UserCode: { } decision } session
        && decision.Resolve(GuardRisks(session.ComparisonPolicy));

    /// <summary>The categories of user code the guard of an operation of <paramref name="policy"/> counts.</summary>
    /// <param name="policy">The comparison policy of the operation.</param>
    /// <returns><see cref="ExpressionUserCodeRisk.Algebraic"/> for an algebraic operation, otherwise every category.</returns>
    internal static ExpressionUserCodeRisk GuardRisks(ExpressionComparisonPolicy policy)
        => policy == ExpressionComparisonPolicy.Algebraic ? ExpressionUserCodeRisk.Algebraic : ExpressionUserCodeRisk.All;

    /// <summary>
    /// Gets the comparison policy of the running operation (mission OCE-I): the relation the rules use to compare candidate operands.
    /// </summary>
    /// <exception cref="InvalidOperationException">No operation runs on this thread: a rule comparison never runs outside one, and an
    /// algebraic decision must never fall back silently to the public comparer.</exception>
    internal static ExpressionComparisonPolicy RunningComparisonPolicy
        => ActiveSession?.ComparisonPolicy
            ?? throw new InvalidOperationException("A rule comparison must run inside an expression operation, which selects its comparison policy.");

    /// <summary>
    /// Gets whether the identity fast path of the algebraic relation may trust two references to the same candidate (mission OCE-I,
    /// phase I): the running operation is owned by the exact built-in simplifier (whose rules build nodes only from parts of its input
    /// and runtime reflection objects) and its input holds no reflection or type object foreign to the runtime. Otherwise the two
    /// references go through the structural walk, which refuses foreign metadata node by node. Decided at most once per decision.
    /// </summary>
    internal static bool AlgebraicIdentityTrusted
        => _session is { OperationDepth: > 0, UserCode: { } decision } session
            && session.Owner is { } owner
            && owner.GetType() == typeof(Utils.Mathematics.Expressions.ExpressionSimplifier)
            && !decision.Resolve(ExpressionUserCodeRisk.ForeignMetadata);

    /// <summary>
    /// The user-code decision of an operation (see <see cref="UserCodeReachable"/>): pending on its inputs and on the decision it is
    /// linked to, then made once per category set asked and kept. Only its owner's thread reads or writes it.
    /// </summary>
    /// <remarks>
    /// The inputs are walked lazily (<see cref="ExpressionUserCodeReach.Scan"/>): a walk stops at the first risk of the categories
    /// asked, and records every risk met on the way; a complete walk decides every category at once. The inputs are released once
    /// every category is decided. A decision belongs to one public operation bringing inputs (OCE-I review P2); it is linked to the
    /// decision of the operation it is nested in, whose answers are asked with the same categories, so a link never transmits an
    /// answer about other categories, and a positive answer for one category never stands for the absence of another. A chain of
    /// linked decisions is resolved iteratively (OCE-I review P10): the answers already known along it first, then the own inputs of
    /// each decision, nearest first, each walked at most once per category set; the answer is recorded on every decision it was made
    /// for, so a chain of depth d costs O(d) steps per new category set (<c>DecisionChainSteps</c>) and a repeated question O(1) at
    /// the decision asked.
    /// </remarks>
    internal sealed class UserCodeDecision
    {
        /// <summary>The decision of an operation without input: it cannot run user code.</summary>
        internal static readonly UserCodeDecision None = new(null, null, null) { _absent = ExpressionUserCodeRisk.All };

        /// <summary>The categories found in the own inputs.</summary>
        private ExpressionUserCodeRisk _found;

        /// <summary>The categories proven absent from the own inputs.</summary>
        private ExpressionUserCodeRisk _absent;

        /// <summary>
        /// The category sets whose answer, linked decision included, is known positive (at most the few sets the engine asks). A
        /// positive answer for a set proves one for every superset; a set is never generalized to the categories it does not hold.
        /// </summary>
        private System.Collections.Generic.List<ExpressionUserCodeRisk>? _positiveSets;

        /// <summary>The category sets whose answer, linked decision included, is known negative (proves one for every subset).</summary>
        private System.Collections.Generic.List<ExpressionUserCodeRisk>? _negativeSets;

        /// <summary>The first input, released once every category is decided.</summary>
        private System.Linq.Expressions.Expression? _root;

        /// <summary>The second input, released once every category is decided.</summary>
        private System.Linq.Expressions.Expression? _secondRoot;

        /// <summary>The decision of the enclosing operation this one is linked to, or <see langword="null"/>.</summary>
        private readonly UserCodeDecision? _parent;

        /// <summary>Initializes a pending decision.</summary>
        /// <param name="root">The first input, or <see langword="null"/>.</param>
        /// <param name="secondRoot">The second input, or <see langword="null"/>.</param>
        /// <param name="parent">The decision of the enclosing operation, or <see langword="null"/>.</param>
        internal UserCodeDecision(System.Linq.Expressions.Expression? root, System.Linq.Expressions.Expression? secondRoot, UserCodeDecision? parent)
        {
            _root = root;
            _secondRoot = secondRoot;
            _parent = parent;
            if (root is null && secondRoot is null) _absent = ExpressionUserCodeRisk.All;
        }

        /// <summary>Gets whether the decision is already known positive for <paramref name="risks"/> (without making it).</summary>
        /// <param name="risks">The categories that count.</param>
        /// <returns><see langword="true"/> when a risk of <paramref name="risks"/> is already known to be reachable, by this decision or a
        /// decision it is linked to.</returns>
        /// <remarks>Iterative over the chain of linked decisions (OCE-I review P10): no recursion, whatever its depth.</remarks>
        internal bool IsKnownPossible(ExpressionUserCodeRisk risks)
        {
            for (UserCodeDecision? decision = this; decision is not null; decision = decision._parent)
            {
                if (decision.IsKnownPossibleHere(risks)) return true;
            }

            return false;
        }

        /// <summary>Gets whether this decision itself already knows a positive answer for <paramref name="risks"/>.</summary>
        /// <param name="risks">The categories that count.</param>
        /// <returns><see langword="true"/> when its own inputs hold one, or a positive answer it recorded proves one.</returns>
        private bool IsKnownPossibleHere(ExpressionUserCodeRisk risks)
        {
            if ((_found & risks) != ExpressionUserCodeRisk.None) return true;
            if (_positiveSets is { } positives)
            {
                foreach (ExpressionUserCodeRisk known in positives)
                {
                    if ((known & ~risks) == ExpressionUserCodeRisk.None) return true;
                }
            }

            return false;
        }

        /// <summary>Gets whether the decision is already known negative for <paramref name="risks"/>, linked decisions included.</summary>
        /// <param name="risks">The categories that count.</param>
        /// <returns><see langword="true"/> when no risk of <paramref name="risks"/> is reachable.</returns>
        private bool IsKnownImpossible(ExpressionUserCodeRisk risks)
        {
            if (_parent is null && (_absent & risks) == risks) return true;
            if (_negativeSets is { } negatives)
            {
                foreach (ExpressionUserCodeRisk known in negatives)
                {
                    if ((risks & ~known) == ExpressionUserCodeRisk.None) return true;
                }
            }

            return false;
        }

        /// <summary>Makes the decision for <paramref name="risks"/>, once, and returns it.</summary>
        /// <param name="risks">The categories that count.</param>
        /// <returns><see langword="true"/> when the operation may run user code of one of these categories.</returns>
        /// <remarks>
        /// Iterative over the chain of linked decisions (OCE-I review P10): first the answers already known along the chain, without any
        /// walk (a positive one ends the search, a negative one bounds it: that decision and the ones above it hold none); then the own
        /// inputs of each decision below that bound, nearest first, each walked at most once per category set. The answer is recorded
        /// on every decision of the chain it was made for, so a later question stops at the nearest decision that knows it: a chain of
        /// depth d costs O(d) steps per new category set, never O(d²).
        /// </remarks>
        internal bool Resolve(ExpressionUserCodeRisk risks)
        {
            Utils.Mathematics.Expressions.SimplificationMetadataStatistics? statistics = Utils.Mathematics.Expressions.ExpressionSimplifier.MetadataStatistics;
            UserCodeDecision? bound = null;
            for (UserCodeDecision? decision = this; decision is not null; decision = decision._parent)
            {
                if (statistics is not null) statistics.DecisionChainSteps++;
                if (decision.IsKnownPossibleHere(risks))
                {
                    Record(this, decision, risks, possible: true);
                    return true;
                }

                if (decision.IsKnownImpossible(risks))
                {
                    bound = decision;
                    break;
                }
            }

            for (UserCodeDecision? decision = this; decision is not null && !ReferenceEquals(decision, bound); decision = decision._parent)
            {
                if (statistics is not null) statistics.DecisionChainSteps++;
                if (decision.OwnInputsHold(risks))
                {
                    Record(this, decision, risks, possible: true);
                    return true;
                }
            }

            Record(this, bound, risks, possible: false);
            return false;
        }

        /// <summary>
        /// Records an answer on the decisions of the chain from <paramref name="from"/> up to <paramref name="to"/> (exclusive), those
        /// linked to another decision only: the answers of an unlinked decision are its own categories, kept by <c>_found</c> and
        /// <c>_absent</c>, so the shared <see cref="None"/> decision is never written.
        /// </summary>
        /// <param name="from">The decision the question was asked of.</param>
        /// <param name="to">The decision where the answer was established (positive) or the bound of the negative one, or <see langword="null"/>.</param>
        /// <param name="risks">The categories asked.</param>
        /// <param name="possible">The answer.</param>
        private static void Record(UserCodeDecision from, UserCodeDecision? to, ExpressionUserCodeRisk risks, bool possible)
        {
            for (UserCodeDecision? decision = from; decision is not null && !ReferenceEquals(decision, to); decision = decision._parent)
            {
                if (decision._parent is null) continue;
                (possible ? decision._positiveSets ??= [] : decision._negativeSets ??= []).Add(risks);
            }
        }

        /// <summary>Decides whether the own inputs hold a risk of <paramref name="risks"/>, walking them only when still unknown.</summary>
        /// <param name="risks">The categories that count.</param>
        /// <returns><see langword="true"/> when one is found.</returns>
        private bool OwnInputsHold(ExpressionUserCodeRisk risks)
        {
            if ((_found & risks) != ExpressionUserCodeRisk.None) return true;
            if ((_absent & risks) == risks) return false;

            ExpressionUserCodeRisk found = ExpressionUserCodeReach.Scan(_root, risks, out bool firstComplete);
            bool complete = firstComplete;
            if ((found & risks) == ExpressionUserCodeRisk.None)
            {
                found |= ExpressionUserCodeReach.Scan(_secondRoot, risks, out bool secondComplete);
                complete &= secondComplete;
            }
            else
            {
                complete = false;
            }

            _found |= found;
            if (complete) _absent |= ExpressionUserCodeRisk.All & ~_found;
            if ((_found | _absent) == ExpressionUserCodeRisk.All)
            {
                _root = null;
                _secondRoot = null;
            }

            return (_found & risks) != ExpressionUserCodeRisk.None;
        }
    }

    /// <summary>Gets the tracing state of the running operation, or <see langword="null"/> when none runs or it is not traced.</summary>
    internal static ExpressionTraceSession? ActiveTrace => _session is { OperationDepth: > 0 } session ? session.Trace : null;

    /// <summary>Gets the tracing state of the running operation when it asked for the detailed events, otherwise <see langword="null"/>.</summary>
    internal static ExpressionTraceSession? ActiveDetailedTrace
        => _session is { OperationDepth: > 0, Trace: { Detailed: true } trace } ? trace : null;

    /// <summary>Creates the session installed during a tracer callback: it refuses to open any operation.</summary>
    /// <returns>A refusing session.</returns>
    internal static Session CreateRefusingSession() => new() { RefusesOperations = true };

    /// <summary>Installs <paramref name="refusingSession"/> for the duration of a tracer callback.</summary>
    /// <param name="refusingSession">A session created by <see cref="CreateRefusingSession"/>.</param>
    /// <returns>The thread's session, to restore with <see cref="ExitTracerCallback"/>.</returns>
    internal static Session? EnterTracerCallback(Session refusingSession)
    {
        Session? engineSession = _session;
        _session = refusingSession;
        return engineSession;
    }

    /// <summary>Restores the thread's session after a tracer callback.</summary>
    /// <param name="engineSession">The session returned by <see cref="EnterTracerCallback"/>.</param>
    internal static void ExitTracerCallback(Session? engineSession) => _session = engineSession;

    /// <summary>Stops tracing the running operation after its tracer failed: the engine takes its untraced path again.</summary>
    /// <param name="trace">The failed tracing state.</param>
    internal static void DetachTrace(ExpressionTraceSession trace)
    {
        if (_session is { } session && ReferenceEquals(session.Trace, trace)) session.Trace = null;
    }

    /// <summary>
    /// Runs <paramref name="body"/> inside an operation with <see cref="ExpressionResourceLimits.Default"/> limits and no
    /// input validation when none is running, or directly inside the running one: the entry used by internal walks
    /// (canonical keys, raw structural equality) that can be reached without a public boundary.
    /// </summary>
    /// <typeparam name="TState">The state passed to <paramref name="body"/>.</typeparam>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="state">The state.</param>
    /// <param name="body">The walk; use a <see langword="static"/> lambda.</param>
    /// <returns>The result of <paramref name="body"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static TResult RunInternal<TState, TResult>(TState state, Func<TState, TResult> body)
        => IsActive ? body(state) : Run(ExpressionResourceLimits.Default, null, null, null, state, body);

    /// <summary>Counts one transformation visit (the stack of the transformation descent is checked by <c>TransformCore</c>).</summary>
    /// <exception cref="ExpressionResourceLimitException">The transformation budget is exhausted.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ConsumeTransformVisit()
    {
        Session? session = _session;
        if (session is null || ++session.TransformVisits > session.TransformDeadline) OnTransformBudgetExceeded();
    }

    /// <summary>Counts one structural visit and checks the execution stack.</summary>
    /// <exception cref="ExpressionResourceLimitException">The structural budget is exhausted.</exception>
    /// <exception cref="InsufficientExecutionStackException">The remaining stack is insufficient (translated at the outermost boundary).</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ConsumeStructuralVisit()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        Session? session = _session;
        if (session is null || ++session.StructuralVisits > session.StructuralDeadline) OnStructuralBudgetExceeded();
    }

    /// <summary>
    /// Counts <paramref name="count"/> structural visits of an iterative walk, one that never grows the execution stack, so the stack
    /// is not checked (mission M1, L-19: the walk of a factored coefficient runs on an inline or a heap stack, and keeps working on a
    /// small thread stack).
    /// </summary>
    /// <param name="count">The number of visits, positive.</param>
    /// <exception cref="ExpressionResourceLimitException">The structural budget is exhausted.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ConsumeIterativeStructuralVisits(int count)
    {
        Session? session = _session;
        if (session is null || (session.StructuralVisits += count) > session.StructuralDeadline) OnStructuralBudgetExceeded();
    }

    /// <summary>
    /// Materializes an ordered sequence whose comparisons may consume the budget (canonical keys), restoring a resource
    /// failure that the framework's sort wrapped: <c>Array.Sort</c>/<c>OrderBy</c> report any comparer exception as an
    /// <see cref="InvalidOperationException"/> ("Failed to compare two elements") whose inner exception is the original.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="ordered">The ordered sequence (sorted lazily on enumeration).</param>
    /// <returns>The sorted elements.</returns>
    /// <exception cref="ExpressionResourceLimitException">A comparison exhausted a budget.</exception>
    /// <exception cref="InsufficientExecutionStackException">A comparison ran out of stack (translated at the outermost boundary).</exception>
    internal static System.Collections.Generic.List<T> ToSortedList<T>(System.Collections.Generic.IEnumerable<T> ordered)
    {
        try
        {
            return System.Linq.Enumerable.ToList(ordered);
        }
        catch (InvalidOperationException exception) when (exception.InnerException is ExpressionResourceLimitException or InsufficientExecutionStackException)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    /// <summary>Checks the execution stack before a recursive step that does not count work.</summary>
    /// <exception cref="InsufficientExecutionStackException">The remaining stack is insufficient (translated at the outermost boundary).</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void EnsureStack() => RuntimeHelpers.EnsureSufficientExecutionStack();

    /// <summary>Slow path of <see cref="ConsumeTransformVisit"/>: throws inside an operation, otherwise disables the check until the next one.</summary>
    /// <exception cref="ExpressionResourceLimitException">An operation is running and its transformation budget is exhausted.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OnTransformBudgetExceeded()
    {
        Session session = _session ??= new Session();
        if (session.OperationDepth == 0)
        {
            session.TransformDeadline = long.MaxValue;
            return;
        }

        throw new ExpressionResourceLimitException(ExpressionResourceLimitKind.Work, session.TransformLimit, session.TransformVisits - session.TransformBase);
    }

    /// <summary>Slow path of <see cref="ConsumeStructuralVisit"/>: throws inside an operation, otherwise disables the check until the next one.</summary>
    /// <exception cref="ExpressionResourceLimitException">An operation is running and its structural budget is exhausted.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OnStructuralBudgetExceeded()
    {
        Session session = _session ??= new Session();
        if (session.OperationDepth == 0)
        {
            session.StructuralDeadline = long.MaxValue;
            return;
        }

        throw new ExpressionResourceLimitException(ExpressionResourceLimitKind.StructuralWork, session.StructuralLimit, session.StructuralVisits - session.StructuralBase);
    }

    /// <summary>
    /// Decides whether the outermost boundary must translate <paramref name="exception"/>: an
    /// <see cref="InsufficientExecutionStackException"/> becomes a <see cref="ExpressionResourceLimitKind.Stack"/>
    /// refusal, and a resource exception reached only through <see cref="TargetInvocationException"/> layers is
    /// unwrapped. A bare resource exception and every other exception are left alone.
    /// </summary>
    /// <param name="exception">The exception leaving the operation.</param>
    /// <param name="translated">The exception to throw instead.</param>
    /// <param name="created">Whether <paramref name="translated"/> is a new exception (a Stack refusal) rather than an unwrapped one.</param>
    /// <returns><see langword="true"/> when <paramref name="exception"/> must be replaced.</returns>
    private static bool TryTranslate(Exception exception, out Exception? translated, out bool created)
    {
        Exception innermost = exception;
        while (innermost is TargetInvocationException { InnerException: { } inner })
        {
            innermost = inner;
        }

        created = innermost is InsufficientExecutionStackException;
        translated = innermost switch
        {
            InsufficientExecutionStackException stack => new ExpressionResourceLimitException(ExpressionResourceLimitKind.Stack, 0, 0, stack),
            ExpressionResourceLimitException resource when !ReferenceEquals(resource, exception) => resource,
            _ => null,
        };
        return translated is not null;
    }

    /// <summary>Adds two non-negative counts, saturating at <see cref="long.MaxValue"/>.</summary>
    /// <param name="a">The first count.</param>
    /// <param name="b">The second count.</param>
    /// <returns>The saturated sum.</returns>
    private static long SaturatingAdd(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;

    /// <summary>The mutable resource state of one thread; only its own thread ever reads or writes it.</summary>
    internal sealed class Session
    {
        /// <summary>Nesting level of the operations running on the thread (0: none).</summary>
        public int OperationDepth;

        /// <summary>Transformation visits made since the outermost operation started.</summary>
        public long TransformVisits;

        /// <summary>The value of <see cref="TransformVisits"/> above which the active transformation budget is exceeded.</summary>
        public long TransformDeadline = long.MaxValue;

        /// <summary>The configured transformation budget that defines <see cref="TransformDeadline"/>.</summary>
        public long TransformLimit;

        /// <summary>The value of <see cref="TransformVisits"/> when the budget of <see cref="TransformLimit"/> started.</summary>
        public long TransformBase;

        /// <summary>Structural visits made since the outermost operation started.</summary>
        public long StructuralVisits;

        /// <summary>The value of <see cref="StructuralVisits"/> above which the active structural budget is exceeded.</summary>
        public long StructuralDeadline = long.MaxValue;

        /// <summary>The configured structural budget that defines <see cref="StructuralDeadline"/>.</summary>
        public long StructuralLimit;

        /// <summary>The value of <see cref="StructuralVisits"/> when the budget of <see cref="StructuralLimit"/> started.</summary>
        public long StructuralBase;

        /// <summary>The active depth limit.</summary>
        public int MaxDepth;

        /// <summary>The active logical node limit.</summary>
        public long MaxNodes;

        /// <summary>The instance that owns the innermost running operation (a transformer or a comparer), or <see langword="null"/>.</summary>
        public object? Owner;

        /// <summary>
        /// Effect classifications computed by <see cref="ExpressionEffectAnalysis"/> during the running operation chain, by
        /// node reference (ETC R1b). Expression nodes are immutable, so an entry stays valid for the whole chain; the
        /// outermost exit drops the table.
        /// </summary>
        public ExpressionEffectTable? EffectCache;

        /// <summary>
        /// The crossed nodes whose additive chain the built-in simplifier's flatten admission proved refused during the running
        /// operation chain, by node reference (Flatten mission C1, <c>ExpressionSimplifier.FlattenAdmission</c>). The decision is
        /// a function of the immutable node alone, so an entry stays valid for the whole chain; the outermost exit drops the
        /// table.
        /// </summary>
        public ExpressionNodeSet? FlattenRefusals;

        /// <summary>
        /// The crossed nodes rooting an anchored chain (Flatten mission C2) that an instance of an explicit policy refused, with
        /// the spine nodes down to its anchor: refused by every instance of such a policy, consulted by those instances only.
        /// Same lifetime as <see cref="FlattenRefusals"/>.
        /// </summary>
        public ExpressionNodeSet? FlattenAnchoredRefusals;

        /// <summary>
        /// The crossed nodes whose chain the spine test of the built-in simplifier's admission proved refused (mission C3b): the
        /// spine nodes from a refused root down to its cause. Consulted only to skip the spine test, never the linear one (a node
        /// below a refused spine may still be a linear chain). Same lifetime as <see cref="FlattenRefusals"/>.
        /// </summary>
        public ExpressionNodeSet? FlattenSpineRefusals;

        /// <summary>
        /// The crossed nodes whose chain the factorable test of the built-in simplifier's admission proved refused (review of #746): the
        /// spine nodes from a refused root down to its cause. Consulted only to skip that test, never the linear one, whose own cause may
        /// lie at the root. Same lifetime as <see cref="FlattenRefusals"/>.
        /// </summary>
        public ExpressionNodeSet? FlattenFactorableRefusals;

        /// <summary>
        /// The structural visits the root and factor searches of the polynomial factoring (M4) reserved since the outermost operation started,
        /// bounded so that the opt-in searches never exhaust the budget of the operation (review of #746).
        /// </summary>
        public long PolynomialSearchVisits;

        /// <summary>
        /// The crossed nodes whose chain the grouped-quotient test of the built-in simplifier's admission proved refused
        /// (<c>ExpressionSimplifier.IsGroupedLinearQuotientChain</c>, docs/expressions/SimplifierFlatten.md §16): the spine nodes from
        /// a refused root down to its cause. Consulted only to skip that test, never the linear or factorable ones (a node below a
        /// refused grouped chain may still be a linear chain). Same lifetime as <see cref="FlattenRefusals"/>.
        /// </summary>
        public ExpressionNodeSet? FlattenGroupedRefusals;

        /// <summary>
        /// The multiplicative nodes (<c>Multiply</c>/<c>Divide</c>) whose chain the multiplicative admission of the built-in simplifier
        /// proved refused during the running operation chain (mission FLATTEN-MULT-GLOBAL,
        /// <c>ExpressionSimplifier.MultiplicativeFlattenAdmission</c>): the ancestors of a refusing node, whose own walk would meet
        /// it. The decision is a function of the immutable node alone. Same lifetime as <see cref="FlattenRefusals"/>.
        /// </summary>
        public ExpressionNodeSet? FlattenMultiplicativeRefusals;

        /// <summary>
        /// The raw multiplicative nodes a refused root's admission walk proved admissible (mission FLATTEN-SUBCACHE, L-15): their whole
        /// subtree was walked without a refusal before the walk met the cause of the root's refusal elsewhere. Inside the refused chain
        /// such a node is a raw operand, not a product a level rebuilt, so it is admitted with the full bound and normalized at once.
        /// The decision is a function of the immutable node alone. Same lifetime as <see cref="FlattenRefusals"/>.
        /// </summary>
        public ExpressionNodeSet? FlattenMultiplicativeAdmissible;

        /// <summary>
        /// The root of the spine chain the admission of the running operation admitted last, which the flatten rule invoked right
        /// after it on the same root consumes (mission C3b, <c>ExpressionSimplifier.IsSpineChain</c>). It belongs to one public
        /// operation: <see cref="Enter"/> detaches it, so a nested operation neither reads nor consumes its caller's root, and
        /// <see cref="Exit"/> restores it, which also releases it when an exception (a budget refusal between the admission and
        /// the rule) ends the operation.
        /// </summary>
        public System.Linq.Expressions.Expression? AdmittedSpineRoot;

        /// <summary>
        /// The root of the factorable chain the admission of the running operation admitted last (mission C3c,
        /// <c>ExpressionSimplifier.IsFactorableChain</c>), consumed by the flatten rule invoked right after it on the same root.
        /// Same lifetime as <see cref="AdmittedSpineRoot"/>: detached by <see cref="Enter"/>, restored by <see cref="Exit"/>.
        /// </summary>
        public System.Linq.Expressions.Expression? AdmittedFactorableRoot;

        /// <summary>
        /// The root of the grouped quotient chain the admission of the running operation admitted last (§16,
        /// <c>ExpressionSimplifier.IsGroupedLinearQuotientChain</c>), consumed by the flatten rule invoked right after it on the
        /// same root. Same lifetime as <see cref="AdmittedSpineRoot"/>: detached by <see cref="Enter"/>, restored by <see cref="Exit"/>.
        /// </summary>
        public System.Linq.Expressions.Expression? AdmittedGroupedQuotientRoot;

        /// <summary>
        /// The structural hashes, canonical-order keys and canonicalization states the simplifier's canonicalizations computed
        /// during the running public operation, by node reference (mission C3a, <c>ExpressionSimplifier.DescribeTerm</c>). Every
        /// public operation, nested ones included, starts with an empty table: <see cref="Enter"/> detaches the enclosing one and
        /// <see cref="Exit"/> restores it, as the comparison memo of S5 P9 is detached, so a nested call never reads its caller's
        /// entries and its budget stays exact. Internal walks joining the operation share it.
        /// </summary>
        public ExpressionMetadataTable? SimplificationMetadata;

        /// <summary>
        /// The sub-flatten cache of the running public operation (mission FLATTEN-SUBCACHE, <c>ExpressionTransformer.SubFlattenCache</c>),
        /// opaque here, or <see langword="null"/>. Same lifetime as <see cref="SimplificationMetadata"/>: every public operation, nested
        /// ones included, starts without it (<see cref="Enter"/> detaches it, <see cref="Exit"/> restores it), so an independent nested
        /// operation never reads its caller's extractions; internal walks joining the operation share it.
        /// </summary>
        public object? SubFlattenCache;

        /// <summary>The running effect-analysis strategy (<c>ExpressionEffectAnalysis.EffectMode*</c>); restored by the analysis itself.</summary>
        public int EffectMode;

        /// <summary>The nodes left to the running bounded effect-analysis pass.</summary>
        public int EffectBudget;

        /// <summary>
        /// The tracing state of the running operation chain, captured when the outermost operation opens inside a tracing
        /// scope (see <see cref="ExpressionTransformTracing"/>), otherwise <see langword="null"/>; the outermost exit drops it.
        /// </summary>
        public ExpressionTraceSession? Trace;

        /// <summary>
        /// Whether this is the session installed while a tracer callback runs: it refuses to open any operation, so a tracer
        /// can never run the engine inside the operation it observes.
        /// </summary>
        public bool RefusesOperations;

        /// <summary>The user-code decision of the innermost public operation (see <see cref="UserCodeReachable"/>), or <see langword="null"/>.</summary>
        public UserCodeDecision? UserCode;


        /// <summary>
        /// The comparison policy of the innermost operation (mission OCE-I, <see cref="ExpressionComparisonPolicy"/>): the relation its
        /// rules use to compare candidate operands. Selected by <see cref="Enter"/> from the owner (see <see cref="SelectPolicy"/>),
        /// saved in the <see cref="Scope"/> and restored by <see cref="Exit"/>, after a success, an exception or a refusal alike.
        /// </summary>
        public ExpressionComparisonPolicy ComparisonPolicy;

        /// <summary>
        /// Selects the comparison policy of an operation being opened (mission OCE-I): an operation of the public comparer is
        /// historical (<see cref="ExpressionComparisonPolicy.PublicLegacy"/>, its preliminary simplification included); an operation
        /// of a simplifier, derived ones included, is algebraic, except the comparer's engine-internal instance
        /// (<c>JoinsRunningOperation</c>), which never changes the policy; any other owner (an internal walk without owner, another
        /// transformer, the optimiser, the behavior analysis) keeps the policy of the operation it joins, and an outermost one is
        /// historical (it makes no algebraic decision: those only run in rules of a simplifier).
        /// </summary>
        /// <param name="owner">The entering instance, or <see langword="null"/>.</param>
        /// <returns>The policy of the new operation.</returns>
        private ExpressionComparisonPolicy SelectPolicy(object? owner) => owner switch
        {
            Utils.Mathematics.Expressions.ExpressionComparer => ExpressionComparisonPolicy.PublicLegacy,
            Utils.Mathematics.Expressions.ExpressionSimplifier { JoinsRunningOperation: false } => ExpressionComparisonPolicy.Algebraic,
            _ => OperationDepth > 0 ? ComparisonPolicy : ExpressionComparisonPolicy.PublicLegacy,
        };

        /// <summary>
        /// Sets the user-code decision of an operation being opened (see <see cref="UserCodeReachable"/>), without making any: an
        /// operation with inputs of its own gets a pending decision on them, linked to the enclosing one (OCE-I review, P2); a nested
        /// operation without inputs of the same policy shares the enclosing decision.
        /// </summary>
        /// <param name="root">The first input, or <see langword="null"/>.</param>
        /// <param name="secondRoot">The second input, or <see langword="null"/>.</param>
        /// <param name="enclosingPolicy">The comparison policy of the enclosing operation.</param>
        /// <param name="policy">The comparison policy of the operation being opened.</param>
        private void EnterUserCodeDecision(System.Linq.Expressions.Expression? root, System.Linq.Expressions.Expression? secondRoot, ExpressionComparisonPolicy enclosingPolicy, ExpressionComparisonPolicy policy)
        {
            UserCodeDecision? enclosing = OperationDepth > 0 ? UserCode : null;
            if (enclosing is not null && enclosingPolicy == policy && root is null && secondRoot is null)
            {
                // Shared: an operation without input of its own (an internal walk opened inside the chain) brings no new object.
            }
            else if (root is null && secondRoot is null && enclosing is null)
            {
                UserCode = UserCodeDecision.None;
            }
            else
            {
                // A decision of its own, linked to the enclosing one (OCE-I review, P2): its own inputs are classified, whatever the
                // enclosing decision already answered, so a category the enclosing inputs lack is never taken as absent from these;
                // the link only adds the enclosing inputs' risks of the categories asked, and answers at once a question the enclosing
                // decision already answered positively.
                UserCode = new UserCodeDecision(root, secondRoot, enclosing);
            }
        }

        /// <summary>Opens or joins an operation and returns the state to restore.</summary>
        /// <param name="limits">The limits of the entering instance.</param>
        /// <param name="owner">The entering instance.</param>
        /// <param name="root">The input of the operation, or <see langword="null"/>.</param>
        /// <param name="secondRoot">The second input of the operation, or <see langword="null"/>.</param>
        /// <returns>The saved state.</returns>
        /// <exception cref="InvalidOperationException">The session belongs to a tracer callback (<see cref="RefusesOperations"/>).</exception>
        public Scope Enter(ExpressionResourceLimits limits, object? owner, System.Linq.Expressions.Expression? root = null, System.Linq.Expressions.Expression? secondRoot = null)
        {
            if (RefusesOperations) throw new InvalidOperationException("An expression transform tracer must not call the expression engine from its callback.");


            var scope = new Scope(
                Owner,
                OperationDepth,
                TransformDeadline,
                TransformLimit,
                TransformBase,
                StructuralDeadline,
                StructuralLimit,
                StructuralBase,
                MaxDepth,
                MaxNodes,
                SimplificationMetadata,
                SubFlattenCache,
                AdmittedSpineRoot,
                AdmittedFactorableRoot,
                AdmittedGroupedQuotientRoot,
                UserCode,
                ComparisonPolicy);
            ExpressionComparisonPolicy enclosingPolicy = ComparisonPolicy;
            ExpressionComparisonPolicy policy = SelectPolicy(owner);
            EnterUserCodeDecision(root, secondRoot, enclosingPolicy, policy);
            ComparisonPolicy = policy;

            // Mission C3a: every public operation, nested ones included, starts with an empty metadata table and never reads
            // the entries of the operation it is nested in (as the comparison memo of S5 P9), so its own budget is exact.
            SimplificationMetadata = null;
            SubFlattenCache = null;
            AdmittedSpineRoot = null;
            AdmittedFactorableRoot = null;
            AdmittedGroupedQuotientRoot = null;

            if (OperationDepth == 0)
            {
                TransformVisits = 0;
                StructuralVisits = 0;
                TransformBase = 0;
                StructuralBase = 0;
                TransformLimit = limits.MaxTransformVisits;
                StructuralLimit = limits.MaxStructuralVisits;
                TransformDeadline = limits.MaxTransformVisits;
                StructuralDeadline = limits.MaxStructuralVisits;
                MaxDepth = limits.MaxDepth;
                MaxNodes = limits.MaxNodes;
                Trace = ExpressionTraceSession.TryStart();
            }
            else
            {
                long transformDeadline = SaturatingAdd(TransformVisits, limits.MaxTransformVisits);
                if (transformDeadline < TransformDeadline)
                {
                    TransformDeadline = transformDeadline;
                    TransformLimit = limits.MaxTransformVisits;
                    TransformBase = TransformVisits;
                }

                long structuralDeadline = SaturatingAdd(StructuralVisits, limits.MaxStructuralVisits);
                if (structuralDeadline < StructuralDeadline)
                {
                    StructuralDeadline = structuralDeadline;
                    StructuralLimit = limits.MaxStructuralVisits;
                    StructuralBase = StructuralVisits;
                }

                MaxDepth = Math.Min(MaxDepth, limits.MaxDepth);
                MaxNodes = Math.Min(MaxNodes, limits.MaxNodes);
            }

            OperationDepth++;
            Owner = owner;
            return scope;
        }

        /// <summary>Restores the state saved by <see cref="Enter"/>; the outermost exit also clears the counters.</summary>
        /// <param name="scope">The saved state.</param>
        public void Exit(in Scope scope)
        {
            Owner = scope.Owner;
            OperationDepth = scope.OperationDepth;
            TransformDeadline = scope.TransformDeadline;
            TransformLimit = scope.TransformLimit;
            TransformBase = scope.TransformBase;
            StructuralDeadline = scope.StructuralDeadline;
            StructuralLimit = scope.StructuralLimit;
            StructuralBase = scope.StructuralBase;
            MaxDepth = scope.MaxDepth;
            MaxNodes = scope.MaxNodes;
            SimplificationMetadata = scope.SimplificationMetadata;
            SubFlattenCache = scope.SubFlattenCache;
            AdmittedSpineRoot = scope.AdmittedSpineRoot;
            AdmittedFactorableRoot = scope.AdmittedFactorableRoot;
            AdmittedGroupedQuotientRoot = scope.AdmittedGroupedQuotientRoot;
            UserCode = scope.UserCode;
            ComparisonPolicy = scope.ComparisonPolicy;
            if (scope.IsOutermost)
            {
                Trace = null;
                EffectCache = null;
                FlattenRefusals = null;
                FlattenAnchoredRefusals = null;
                FlattenSpineRefusals = null;
                FlattenFactorableRefusals = null;
                PolynomialSearchVisits = 0;
                FlattenGroupedRefusals = null;
                FlattenMultiplicativeRefusals = null;
                FlattenMultiplicativeAdmissible = null;
                SimplificationMetadata = null;
                SubFlattenCache = null;
                AdmittedSpineRoot = null;
                AdmittedFactorableRoot = null;
                AdmittedGroupedQuotientRoot = null;
                EffectMode = 0;
                TransformVisits = 0;
                StructuralVisits = 0;
                TransformDeadline = long.MaxValue;
                StructuralDeadline = long.MaxValue;
            }
        }
    }

    /// <summary>The state saved when an operation is opened or joined, restored when it ends.</summary>
    /// <param name="Owner">The previous owner.</param>
    /// <param name="OperationDepth">The nesting level before the operation.</param>
    /// <param name="TransformDeadline">The previous transformation deadline.</param>
    /// <param name="TransformLimit">The previous transformation limit.</param>
    /// <param name="TransformBase">The previous transformation base.</param>
    /// <param name="StructuralDeadline">The previous structural deadline.</param>
    /// <param name="StructuralLimit">The previous structural limit.</param>
    /// <param name="StructuralBase">The previous structural base.</param>
    /// <param name="MaxDepth">The previous depth limit.</param>
    /// <param name="MaxNodes">The previous node limit.</param>
    /// <param name="SimplificationMetadata">The metadata table of the enclosing operation, detached while this one runs.</param>
    /// <param name="SubFlattenCache">The sub-flatten cache of the enclosing operation (mission FLATTEN-SUBCACHE), detached while this one runs.</param>
    /// <param name="AdmittedSpineRoot">The spine root admitted by the enclosing operation, detached while this one runs.</param>
    /// <param name="AdmittedFactorableRoot">The factorable root admitted by the enclosing operation, detached while this one runs.</param>
    /// <param name="AdmittedGroupedQuotientRoot">The grouped quotient root admitted by the enclosing operation, detached while this one runs.</param>
    /// <param name="UserCode">The user-code decision of the enclosing operation (review of mission DUAL), restored when this one ends.</param>
    /// <param name="ComparisonPolicy">The comparison policy of the enclosing operation (mission OCE-I), restored when this one ends.</param>
    internal readonly record struct Scope(
        object? Owner,
        int OperationDepth,
        long TransformDeadline,
        long TransformLimit,
        long TransformBase,
        long StructuralDeadline,
        long StructuralLimit,
        long StructuralBase,
        int MaxDepth,
        long MaxNodes,
        ExpressionMetadataTable? SimplificationMetadata,
        object? SubFlattenCache,
        System.Linq.Expressions.Expression? AdmittedSpineRoot,
        System.Linq.Expressions.Expression? AdmittedFactorableRoot,
        System.Linq.Expressions.Expression? AdmittedGroupedQuotientRoot,
        UserCodeDecision? UserCode,
        ExpressionComparisonPolicy ComparisonPolicy)
    {
        /// <summary>Gets whether this scope is the outermost operation of the thread.</summary>
        public bool IsOutermost => OperationDepth == 0;
    }
}
