using Utils.Parser.Model;

namespace Utils.Parser.Runtime;

/// <summary>
/// Carries immutable information required to evaluate a semantic predicate.
/// </summary>
/// <param name="Rule">Parser rule currently being evaluated.</param>
/// <param name="Predicate">Predicate element from grammar content.</param>
/// <param name="PredicateCode">Raw predicate source code.</param>
/// <param name="InputPosition">Current token index in the parse context.</param>
/// <param name="AlternativeIndex">Alternative index where the predicate appears, or <c>-1</c> when unknown.</param>
/// <param name="ElementIndex">Element index inside the alternative, or <c>-1</c> when unknown.</param>
public sealed record SemanticPredicateEvaluationContext(
    Rule Rule,
    RuleContent Predicate,
    string PredicateCode,
    int InputPosition,
    int AlternativeIndex,
    int ElementIndex);
