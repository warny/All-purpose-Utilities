namespace Utils.Parser.Runtime;

/// <summary>
/// Identifies a complete rule invocation for memoization lookup.
/// Two invocations with the same rule name, origin position, minimum precedence, and semantic execution-state key
/// share a memoized result in <see cref="ParserStateRegistry"/>.
/// </summary>
/// <param name="RuleName">The name of the grammar rule being invoked.</param>
/// <param name="OriginPosition">The input position at which the invocation begins.</param>
/// <param name="MinimumPrecedence">The minimum precedence level required for this invocation.</param>
/// <param name="ExecutionStateKey">The semantic execution-state key active when the invocation begins.</param>
internal readonly record struct RuleInvocationKey(
    string RuleName,
    int OriginPosition,
    int MinimumPrecedence,
    ParserExecutionStateKey ExecutionStateKey)
{
    /// <summary>
    /// Creates a stateless invocation key for tests and no-op execution-state managers.
    /// </summary>
    /// <param name="ruleName">The name of the grammar rule being invoked.</param>
    /// <param name="originPosition">The input position at which the invocation begins.</param>
    /// <param name="minimumPrecedence">The minimum precedence level required for this invocation.</param>
    public RuleInvocationKey(string ruleName, int originPosition, int minimumPrecedence)
        : this(ruleName, originPosition, minimumPrecedence, ParserExecutionStateKey.Stateless)
    {
    }
}

/// <summary>
/// Identifies a continuation point within a caller rule for metadata purposes.
/// Continuations are descriptive metadata only — they carry no execution authority
/// and are never replayed or resumed by the runtime.
/// </summary>
/// <param name="CallerRuleName">The name of the rule that issued the sub-rule call.</param>
/// <param name="CallerAlternativeIndex">The index of the alternative within the caller rule.</param>
/// <param name="CallerElementIndex">The index of the element within the caller alternative at the call site.</param>
/// <param name="ResumePosition">The input position at which the caller would resume after the sub-rule completes.</param>
/// <param name="MinimumPrecedence">The minimum precedence level active at the continuation point.</param>
internal readonly record struct ContinuationKey(
    string CallerRuleName,
    int CallerAlternativeIndex,
    int CallerElementIndex,
    int ResumePosition,
    int MinimumPrecedence);

/// <summary>
/// Identifies a specific parser execution state for visited-state tracking.
/// Used by <see cref="ParserStateRegistry"/> to detect cycles and avoid redundant exploration.
/// </summary>
/// <param name="RuleName">The name of the grammar rule at this state.</param>
/// <param name="InputPosition">The current input position.</param>
/// <param name="AlternativeIndex">The index of the alternative being explored.</param>
/// <param name="ElementIndex">The index of the element within the alternative currently being processed.</param>
/// <param name="MinimumPrecedence">The minimum precedence level active at this state.</param>
internal readonly record struct ParserStateKey(
    string RuleName,
    int InputPosition,
    int AlternativeIndex,
    int ElementIndex,
    int MinimumPrecedence);
