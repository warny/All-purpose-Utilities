# Architecture C — audit before integrating the simplification policies (S5 P18)

Status: **phase 1 report** (audit, dependencies, plan). Base: `master` `d16ae332` (PR #683, Architecture B, merged).
Scope: what the rules of `ExpressionSimplifier` would have to declare and check to consume `ExpressionSimplifierOptions`, which
anomalies block that, and in which order to integrate it. Related notes: [BehaviorAnalysis.md](BehaviorAnalysis.md) (A),
[SimplificationPolicies.md](SimplificationPolicies.md) (B), [A10-ReflectionProvenance.md](A10-ReflectionProvenance.md), the S5
deep audit (`Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md`).

## 1. Contract decision (2026-11-05)

Taken before the design, at the user's request:

1. **The default policy is strictly preserved.** Under `ExpressionSimplifierOptions.Default` the simplifier, and therefore
   `ExpressionComparer.Default` (whose internal simplifier uses the default), give exactly the results, user calls, exceptions and
   resource consumption of `master` before C. Verified by the S5 campaigns (§8).
2. **Category A improvements of the default go to a separate pull request** with its own compatibility entry: the
   rewrites that are correct under every policy (`F() + 0 -> F()`), and the evaluations the P18-A analysis proves safe where the
   gate refuses them (invoked lambdas, blocks with local effects).
3. **Intrinsic admissibility is separated from the historical compatibility of the default.** A rule is not admitted "only when the
   explicit policy grants a permission the default lacks": that would make the rules that are correct under every policy
   unreachable under every policy. Instead:

   - *intrinsic admissibility* of a rewrite = the permissions of the evaluations it actually drops, merges, duplicates or moves,
     under the instance's `Options`, plus the contextual conditions (B §3.3, §3.5, §3.6); a rewrite that changes no evaluation
     needs no permission;
   - *historical admission* = the ETC R1b gate (`AllowsRules`: operands inert by `ExpressionEffectAnalysis`), unchanged;
   - a node's rules run when the historical gate allows them (exactly as today); when it refuses, an **audited** rule may still run
     under its intrinsic admissibility, **except under the default policy**, which keeps the historical admission alone. That
     exception is a single switch (`ExpressionSimplifier.UsesHistoricalAdmission`): the category A pull request will remove it,
     without touching the rules. Its compatibility entry will be **C-08**: C-07 is already taken (ETC R2, replacing a runtime
     variable by anything but a parameter throws `NotSupportedException`).

   Consequence, documented as such: any explicit non-default policy leaves the historical-compatibility mode, so it also enables
   the category A rewrites of the audited rules, which require no permission and are correct under every policy. The three axes
   stay independent in what they *relax* (each lifts only its own flags of the permission table); leaving the compatibility
   mode is not a relaxation.

## 2. Where the policy can plug in

| Point | File | Today | Observation |
|---|---|---|---|
| `AllowsRules` | `ExpressionSimplifier.cs` (≈ l. 525) | `node is InvocationExpression \|\| HasInertOperands(node)` | asked once per node, before the first matching rule; a refusal skips **every** rule of the node (`ExpressionTranformer.TryTransform`, ≈ l. 1999) |
| rule plan | `ExpressionTranformer.BuildPlan` | rules = annotated methods of the runtime type, in reflection order | a derived simplifier adds its own rules to the same plan; they run behind the same gate |
| `SplitPinnedTerms` | `ExpressionSimplifier.cs` (≈ l. 558) | non-inert terms pinned in source order; reads of mutable state pinned when an observable term exists | the contextual model of B §3.3 |
| `CanonicalizesOperator` | idem (≈ l. 535) | reassociation only for an operator with no effect (excludes `decimal`) | |
| `FoldNaNOperand` / `IsEliminableFloatingOperand` | idem (≈ l. 949, 1027) | static, narrow whitelist, applied to every prepared node | static: no access to `Options` |
| `InvokeExpression` + `InvocationInliningAnalysis` | idem, `InvocationInliningAnalysis.cs` | its own analysis; not behind the gate | |
| comparer | `ExpressionComparer` + `SimplifyForComparisonInSession` | always the comparer's shared exact simplifier (default options, `JoinsRunningOperation`) | the P9/P15 memos store only that simplifier's results |

## 3. Rule matrix

76 rules (deep audit §3; locations of `master` `d16ae332`). Columns: what the rewrite does to the **evaluations of its non-constant
operands** (a constant, a default and a parameter read are not evaluations that can be observed); "Op." = whether the node's own
operator(s) can throw and whether the rewrite changes that; "Needs" = the permissions of B §3.6 the rewrite needs when an operand is
not inert; "Cat." = A (correct under every policy, no permission), B (needs permissions every policy may grant), C (needs a
relaxation only an explicit policy grants, e.g. an operator exception), — (no non-constant operand, or out of scope).

### 3.1 Zero and one identities (`ExpressionSimplifier.cs` l. 1055–1236) — integrated by C2

| Rule (overload) | Rewrite | Dropped | Merged / duplicated | Moved | Op. | Needs | Cat. |
|---|---|---|---|---|---|---|---|
| `AdditionWithZero(e, t, 0)` | `t + 0 -> T(t)` | – | – | – | `+ 0` never throws (ordinary, non-lifted; `decimal + 0m` cannot overflow) | none | A |
| `AdditionWithZero(e, 0, t)` | `0 + t -> t` | – | – | – | idem | none | A |
| `SubstractionWithZero(e, t, 0)` | `t - 0 -> t` | – | – | – | idem | none | A |
| `SubstractionWithZero(e, 0, t)` | `0 - t -> T(-t)` | – | – | – | `0 - t` and `-t` wrap alike (integers), are exact (`decimal`, IEEE) | none | A |
| `MultiplicationWithZeroOrOne` (both) | `t * 1 -> t`, `t * -1 -> -t` | – | – | – | `* ±1` never throws (`MinValue * -1` and `-MinValue` wrap alike) | none | A |
| idem | `t * 0 -> 0` | `t` | – | – | `* 0` never throws | `CanDiscard(t)` | B/C |
| `DivideWithZeroOrOne` | `t / 1 -> t`, `t / -1 -> -t` (not signed integral) | – | – | – | `/ ±1` never throws there | none | A |
| idem | integral/decimal `t / 0` **threw while simplifying** (declined since the S5A-04 fix, 2026-11-18) | (all) | – | – | moved an exception to simplification time | **never**, under any policy (B §2.3, op. 5; S5A-04) | – |
| `DivideWithZero` | `0 / t -> 0` (`float`/`double`) | `t` | – | – | IEEE division never throws | `CanDiscard(t)` | B/C |
| `PowerOfZeroOrOne` | `0 ^ t -> 0`, `1 ^ t -> 1` | `t` | – | – | `Math.Pow` never throws | `CanDiscard(t)` | B/C |
| `PowerByZeroOrOne` | `t ^ 0 -> 1` | `t` | – | – | idem | `CanDiscard(t)` | B/C |
| idem | `t ^ 1 -> T(t)`, `t ^ -1 -> T(1 / t)`, `t ^ -n -> 1 / T(t ^ n)` | – | – | – | IEEE, never throws | none | A |

`T(x)` is `TransformCore(x)`: a re-transformation of an already prepared operand (S5A-07), which evaluates nothing. "B/C": the
drop is allowed by the default permissions for an evaluation without effect, allocation or exception (B), and by an explicit policy
for an allocation, a nondeterministic read or a non-preserved exception category (C); `Unknown` and `SideEffects` are never dropped.

### 3.2 Negation and reassociation rewrites (l. 1245–1466) — C3

| Rule | Rewrite | Effect on evaluations | Op. | Needs | Cat. |
|---|---|---|---|---|---|
| `AdditionWithNegate` (both) | `t + -u -> t - u` | none | same exceptions (`decimal`: same overflow condition) | none | A |
| idem | `t + -t -> 0` (comparer says equal) | drops both | – | `CanDiscard` ×2, **and the comparison runs only after the permissions** (§5.1) | B/C |
| `SubstractionWithNegate`, `NegateWithSubstraction` | `t - -u -> t + u`, `-t - u -> -(t + u)`, `-(t - u) -> -t + u` | none (order kept) | identical exceptions and IEEE results | none | A |
| `SubstractionWithAddition` | `t - (u + v) -> (t - u) - v` | none (order kept) | `decimal`: different overflow conditions; IEEE: rounding (S3) | integral/IEEE: none; `decimal`: an operator exception may change → `Arithmetic` not preserved | A / C |
| `SubstractionWithSubstraction` | `t - (u - v) -> (t + v) - u` | `v` moved before `u` | idem | `CanReorder(u, v)` + context | B/C |
| `MultiplicationWithNegate` | `t * -u -> -(t * u)`, `-t * u -> -(t * u)` | none | identical (modular for the integers, exact for IEEE and `decimal`) | none | A |
| `DivisionWithNegate` | `t / -u -> -(t / u)`, `-t / u -> -(t / u)`, both declined for a signed integral type | none | identical where allowed (`float`, `double`, `decimal`); for a signed integral type both directions are wrong at `MinValue`, so both are guarded: `t / -u` since C-06, `-t / u` only since C3A-01 (§8.5; the audit had wrongly reported the guard present on both overloads) | none | A |
| `Multiplication(e, t, c)` | `t * c -> c * t` | none (a constant crosses `t`) | – | none | A |
| `Multiplication(e, c, c2 * t)`, `(e, a*b, c*d)` | coefficient folding, reassociation | none; but folds `c * c2` (may throw while simplifying for integers/decimal) | reassociation changes operator exceptions (`decimal`) | `Arithmetic` not preserved for `decimal`; never a simplification-time fold of a throwing pair | C |

### 3.3 Factoring, merging and quotients — C3

| Rule | Rewrite | Effect | Needs | Cat. |
|---|---|---|---|---|
| `AdditionOfEqualsElements`, `SubstractionOfEqualsElements` | `a*x ± b*x -> (a ± b)*x`, `x - x -> 0`, … | merges occurrences of `x` (and may keep a later one), may drop | `CanRepeat` (+ `CanReorder` when the kept occurrence is not the first) and `CanDiscard` per affected evaluation, context of B §3.3; comparisons after the permissions | B/C |
| `MultiplicationOfEqualsElements` (3) | `t * t -> t ^ 2`, `t^a * t^b -> t^(a+b)`, distribution | merges | `CanRepeat`, first in place; distribution duplicates (`CanRepeat` on every new occurrence) | B/C |
| `DivisionOfDivision` (3) | `(x/y)/(z/w) -> (x*w)/(y*z)`, … | moves `w` before `y`, `z` | `CanReorder` + context; field division only (`float`/`double`) after P18b | B/C |
| `AdditionOfCos2andSin2Number` | `sin²t + cos²t -> 1` | drops both evaluations of `t` | `CanDiscard` ×2, comparison after the permissions | B/C |
| `DivisionOfCosAndSinNumber` and the four other quotient/product rules (`.INumber.cs`) | `sin t / cos t -> tan t`, … | merge two evaluations of `t` into the first | `CanRepeat(t)`, first in place, no evaluation between the two occurrences | B/C |
| `Logarithm*Simplification*Number` (4) | `log t + log u -> log(t * u)` | none (order kept) | domain (S3) | A |

### 3.4 Calls and conversions

| Rule | Rewrite | Effect | Cat. |
|---|---|---|---|
| `PowerConvertionNumber1/2`, `PowerConversionMath` | `Pow(t, u) -> t ^ u` | none | A |
| 25 `*ConversionMath` rules (`.Math.cs`) | `double.F(t) -> INumber<double>.F(t)` | none (both trusted) | A (S5A-02 first for `Round`) |
| `InvokeExpression` | inlining | own analysis (`InvocationInliningAnalysis`), outside the gate | C4 (see §6) |
| constant folds (`*OfConstants`, `PowerOfConstants`) | fold | no non-constant operand: the gate always allows them | – |

### 3.5 Outside the rules

| Mechanism | Effect | C stage |
|---|---|---|
| `FinalizeExpression` / `CanonicalizeAdditiveExpression` / `CanonicalizeMultiplicativeExpression` | regroup, reorder, aggregate constants; pins non-inert terms (`SplitPinnedTerms`) | C3: pin the terms that are not `CanReorder` under the policy, keep the §3.3 context |
| `CanonicalizesOperator` | `decimal` chains are not reassociated | C3: only when `Arithmetic` is not preserved, and never by a fold that throws while simplifying |
| `FoldNaNOperand` | `t + NaN -> NaN` drops `t` (whitelist) | C2b (done, §8.2): `CanDiscard(t)` under the policy, whitelist kept as the default path and the fast path. Mission NAN (§8.6): one authorization `CanAbsorbIntoNaN` for every policy, the default included, under the new axis `NaNFoldingMode` |
| derived-simplifier rules | run behind the gate | **never admitted outside the gate**: only the methods declared by `ExpressionSimplifier` itself and listed as audited are (identified by method handle, so a `new` method of a subclass is not) |

## 4. Pre-existing anomalies (verified on `d16ae332`)

| Id | Still present | Reproducer | Blocks C? | Action |
|---|---|---|---|---|
| **S5A-13** `IsSafeDivisor` accepts any non-zero `decimal` | yes (`ExpressionEffectAnalysis.cs` ≈ l. 451) | `(a / 0.5m) - (a / 0.5m)` → `0`; source throws `OverflowException` at `a = decimal.MaxValue` | **no** for the policy path: `ExpressionBehaviorRules.DivisionBehaviors` shares `IsSafeDivisor`, but only for intrinsic (method-less) divisions; a `decimal` division node carries `decimal.op_Division`, which the behavior analysis classifies as partial whatever the divisor (verified by test). It is a defect of the historical gate, which C keeps | **PR P18b (#684)**, independent |
| **S5A-03** `IsOrdinaryFieldDivision` accepts `decimal` | yes (≈ l. 3602) | `1m / (b / 3m) -> 3m / b` removes a `DivideByZeroException` at `b = 1e-28` | not for C2 (no division reassociation outside the gate); yes for C3 (`DivisionOfDivision` uses it as its own guard) | same PR P18b (#684); must be merged before C3 |
| **`Pow` omission** | yes: `Pow` is absent from the floating total names of `ExpressionMethodBehaviors` | `ExpressionBehaviorAnalysis.Analyze(x ^ 2.0)` is `UnknownCode`: an intrinsic `Power` node carries the method `Math.Pow`, classified as an unknown method | not a soundness issue (conservative), but every power makes its whole subtree `Unknown`, so C2 never drops an operand holding a power (`(x ^ 2) * 0`) until it is fixed | **PR #685**, independent; C2 is correct without it, only less effective |
| A10-B (comparer, canonical keys, memos read custom reflection objects) | yes | `ExpressionComparer.Equals(fake, real)` asymmetric | **no**, provided the invariant of §5.1 holds: outside the gate a rule checks the permissions (which classify any non-runtime reflection object as unknown code) **before** any comparison, key or memo of the operands. C2 compares nothing; C3 must keep the order and test it with armed fakes | separate PR, not a prerequisite |
| A10-C (`ExpressionOptimiser` drops `F() * 0`) | yes | `ExpressionOptimiser` | no (another class) | fixed on branch `fix/expression-optimiser-safety` ([ExpressionOptimiser.md](ExpressionOptimiser.md)) |
| L-1 (framework getters: `Type` of a call reads `ReturnType`) | yes | — | no: reads grant no trust | none |
| L-2 (`Type` provenance) | yes | `TypeDelegator` node types | no new exposure: C reads behaviors, not conversion types | none |
| S5A-04 (fold throws while simplifying an unevaluated branch) | yes | `i > 0 ? 1 / 0 : 2` | constrains C2: outside the gate `DivideWithZeroOrOne` must **decline** a zero divisor instead of throwing (otherwise `F() / 0` would lose `F()`'s effect and move the exception to simplification time) | rule-local guard in C2 |
| S5A-01, S5A-02 | yes | `x^y + z^2`, `double.Round(x, 2)` | no for C2 | P18a (independent) |

Opaque nodes, custom operators and conversions: `IsOrdinaryBinaryArithmetic`/`IsOrdinaryUnaryNegate` keep refusing them inside the
audited rules (the rules stay atomic on them), and the behavior analysis classifies them as unknown or declared code.

## 5. Design of the integration

### 5.1 Invariants

- **I-1 Permissions before structure.** Outside the gate, a rule decides from the permissions before it compares, hashes, keys or
  memoizes an operand. So a node holding a custom reflection object (unknown code) never reaches the A10-B consumers through C.
- **I-2 Every affected evaluation, every operation.** A rule asks the permission of each evaluation it actually drops, merges,
  duplicates or moves (B §3.6); a rewrite that changes none asks nothing.
- **I-3 No new exception, none at simplification time.** Outside the gate a rule never throws for a zero divisor or an overflowing
  fold; it declines.
- **I-4 Derived rules stay behind the gate.** Only the audited methods of `ExpressionSimplifier` run outside it.
- **I-5 Default unchanged.** Under `ExpressionSimplifierOptions.Default` no rule runs outside the gate.

### 5.2 Mechanism (C1)

- `ExpressionTransformer.TryTransform`: when `AllowsRules(node)` refuses, it asks once `AllowsAuditedRulesOutsideGate(node)` (base:
  `false`); if that also refuses, the loop stops exactly as today (same trace). Otherwise only the rules for which
  `IsAuditedRule(method)` holds are invoked, each with an ambient, thread-static "outside the gate" flag set for the duration of
  the call (saved and restored, so nested rules and comparer simplifications see their own admission); the other candidates are
  traced as rejected by the effect gate, without their signature being matched (a custom `Match` is user code, and a detailed
  trace must not run more of it than the untraced run).
- `ExpressionSimplifier`: `AllowsAuditedRulesOutsideGate` is `!UsesHistoricalAdmission` (`Options` equal to the default); the
  audited set is a static set of method handles of its own rules.
- Rule helpers: `CanDropOperand(t)` is `true` inside the gate (the gate proved `t` inert) and, outside it, `CanDiscard` of
  the behavior of `t` under `Options`, computed by the internal entry `ExpressionBehaviorAnalysis.AnalyzeWithinOperation`: it
  joins the running operation without opening a nested one nor validating `t` again; every analyzed node, rebuilt ones
  included, still consumes a structural visit and checks the stack.

### 5.3 Behavior analysis cost and caches

A drop analyzes the dropped operand once (`Analyze`: ≈ 40 ns + 12–25 ns per node, joining the running operation, counted in its
visit budget). Analyzing a subtree out of its lexical context is conservative (a parameter bound outside it is read as mutable
state, a write to it as a side effect), so no context-keyed cache is needed for correctness, and none is added in C2: a cache is
justified only by a measurement (pathological family `((F() * 0) * 0) … * 0` with an unknown `F`, quadratic in depth, bounded by
the visit budget, measured in §8). C3 (merges and moves, several analyses per chain) is where a per-operation, reference-keyed
memo inside the resource session becomes necessary; its key must then include the lexical scope (the canonicalization already
knows it) and must not outlive the session.

The comparer keeps the default simplifier (`ExpressionComparer.Default` unchanged): the P9/P15 memos only store its results, so
they need no policy key. A rule that compares under a relaxed policy uses the default comparer's equality, which is a sound
(conservative) notion of equality for every policy.

## 6. Plan

| Step | Content | Default behavior | Depends on |
|---|---|---|---|
| PR P18b (#684) | S5A-13 (`IsSafeDivisor`: a decimal divisor is safe only when its magnitude is at least 1), S5A-03 (field reassociation for `float`/`double` only) | changes (bug fix; migration note) | – |
| PR Pow (#685) | `Pow` total in the floating family of `ExpressionMethodBehaviors`, with its precondition row and the edge-value evidence | unchanged (the analysis is not consumed by the default) | – |
| PR C1+C2 | §5.2 mechanism; audited zero/one identities (§3.1) with their permissions; tests over the 32 policies; S5 campaigns identical on the default; measurements | unchanged | none (P18b and Pow independent) |
| C2b | `FoldNaNOperand` under the policy | unchanged | C1 |
| P19d | comparer probes on prepared operands (S5 tracking S5A-14, S5A-15: exponential `AdditionOfEqualsElements`/`FactorEqualityProbe`, about n^3.8 power probe) | changes (performance only) | – (before C3) |
| C3 | negation/reassociation family (§3.2), factoring and quotients (§3.3), canonicalization (`SplitPinnedTerms`, `CanonicalizesOperator`), per-operation behavior memo | unchanged | C1, A10-B tests |
| C4 | invocations (only if a rule needs it), comparer bound to a policy (only if needed), global validation | unchanged | C3 |
| PR C-08 | category A under the default (`UsesHistoricalAdmission` removed or narrowed), compatibility entry C-08 | changes | C2, C3 |
| PR C3A-01 | `DivisionWithNegate(-t, u)` declined for a signed integral type, like its mirror (§8.5), compatibility entry C-09 | changes (bug fix) | – (independent of the C3a policies) |

## 7. Validation criteria

- Default policy: the S5 campaigns (`terminate`, `converge`, `diff`, `effects`, `s3`, `canon`, 1,000 seeds, 1,000 nested) give
  byte-identical result files on `master` and on the branch (only `environment.txt` differs); the existing suites are unchanged.
- Explicit policies: for every audited rule, positive and negative cases over the 32 policies; generated trees run compiled give
  the values, exceptions, traced effects and call counts the policy still guarantees (an evaluation dropped only when its
  permission holds; none added, repeated or moved in C2); no user call during simplification beyond the default's.
- Security: custom reflection objects armed to throw are never read outside the gate; resource limits, stack guard and visit
  budget unchanged (256 KiB stack, deep trees, DAGs); derived simplifiers' own rules never run outside the gate.
- Performance: A/A-controlled campaigns (default unchanged within the A/A spread; relaxed policies measured, with the pathological
  drop family).

## 8. Results

### 8.1 Stages C1 and C2 (this pull request)

Implemented as planned in §5.2, with the audited set of §3.1; contract in [SimplificationPolicies.md](SimplificationPolicies.md) §8.

Findings made while implementing, recorded here because they correct the audit:

- **The default already reduces `F() + 0` to `F()`.** The additive canonicalization of `FinalizeExpression` pins the non-inert
  term and drops the zero constant, even though the gate refuses the rules. So `ExpressionComparer.Default` already answers
  `Equals(F() + 0, F())` = `true`; category A matters for the other identities (`F() * 1`, `F() / 1`, `0 - F()`, `F() ^ 1`, …).
- **A clock read may be dropped under every non-default policy**: B's table forbids repeating or moving a nondeterministic
  evaluation without aggressive simplification, never dropping it.
- **A throw is dropped only when its operand is analyzed**: `throw new E()` holds a constructor (unknown code) and is never
  dropped; `throw <constant>` is `MayThrowUserCode` only.
- **The impersonating reflection objects are read by the framework when a call node is rebuilt** (`ContainsGenericParameters`,
  `Attributes`, `ReturnType`, and `GetHashCode`/`Equals` of the framework's parameter cache), on the historical path too: L-1.
  The security test therefore checks that a relaxed policy reads no member the historical path does not read.

Validation:

| Suite | Result |
|---|---|
| `UtilsTest.Unit` (Release, with #684 and #685 merged) | 14,540 run, 14,539 passed, 0 failed, 1 ignored (pre-existing) |
| `UtilsTest.Security` (Release) | 342 run, 339 passed, 0 failed, 3 ignored (pre-existing, platform-gated) |
| `UtilsTest.Functional` (Release) | 383 passed |
| ETC Debug job (`UtilsTest.Mathematics.Expressions.Coverage`, Debug) | 328 run, 327 passed, 1 ignored (pre-existing) |
| S5 campaigns, default policy (`terminate`, `converge`, `diff`, `effects`, `s3`, `canon`, 1,000 seeds, 1,000 nested) | 19 result files byte-identical with `master` `d16ae332`; only `environment.txt` differs |

Performance ([SimplificationPolicies.md](SimplificationPolicies.md) §8.5, BenchmarkDotNet, `master`, #685, #686 and an A/A
copy, processes pinned to performance cores): default within −5.5 % to +1.8 % against an A/A of −4.8 % to +4.0 %, allocations
identical; #685 within −3.9 % to +1.9 %. The +1.6 % to +4.8 % of the first, unpinned campaigns came from the hybrid processor
(a process on an efficiency core runs about twice slower), not from the code. Relaxed policy: +0.25–0.55 µs and up to
400 bytes per node where an audited rule applies without shortening the tree; faster and smaller when it shortens it.

Review follow-up: the admission flag is per thread, not per instance. Tests run nested simplifications of another policy from
a rule, from an extension node's user code and from an impersonating method's members, the last ones also while an audited
rule runs with the flag set: each nested operation gets its own admission, and the flag is unchanged after it.

Second review follow-up (2026-11-09):

- **Detailed tracing matched skipped signatures.** Once a node is outside the gate, an unaudited rule was skipped before its
  `Match` untraced, but matched under detailed tracing to report its rejection: tracing ran user code the untraced run does not
  (a custom `ExpressionSignatureAttribute.Match` can count, mutate or throw). The rule is now refused before `Match` at every
  level of tracing, the rejection still reported (`DetailedTracing_MatchesNoSkippedSignature`, which fails on the previous code).
- **The dropping identities called the public analysis entry.** `Analyze(t, ResourceLimits)` opened a nested operation and
  validated `t` again for every attempted drop. The internal entry `AnalyzeWithinOperation` joins the running operation: the
  budgets are the same (the simplifier's limits are already those of the operation), the analysis visits stay counted (exact
  refusal one visit below), and a rebuilt or shared operand is still bounded by the structural budget and the stack guard
  (`InternalAnalysis_JoinsTheRunningOperation`). A rebuilt operand larger than the node limit is now refused by the structural
  budget rather than by the node limit.
- **Resource-limit tests moved to `UtilsTest.Security`**: `AuditedRuleAnalysis_UsesTheInstanceLimits` and the budget-refusal
  part of `OutsideGateFlag_IsScopedToTheAuditedRule` (now `ResourceRefusal_ClearsTheOutsideGateFlag`).

Both code changes run only outside the gate, so the default path is unchanged. Validation after this follow-up: `UtilsTest.Unit`
(Release) 14,539 run, 14,538 passed, 1 ignored; `UtilsTest.Security` (Release) 346 run, 343 passed, 3 ignored;
`UtilsTest.Functional` 383 passed; ETC Debug job 327 run, 326 passed, 1 ignored.

### 8.2 Stage C2b (`NaN` fold under the policy)

> Superseded by mission NAN (§8.6): the historical path of the default, the inertness step and the presence shortcut are gone.

Implemented as planned; contract, admitted operands and measurements in [SimplificationPolicies.md](SimplificationPolicies.md)
§9. The default keeps the historical fold unchanged (`FoldNaNOperandHistorical`, no analysis call); every other policy, selected
by `UsesHistoricalAdmission`, keeps the whitelist as its fast path and otherwise drops the operand when
`CanDiscard(AnalyzeWithinOperation(t, ResourceLimits), Options)` allows it, at the three places the fold runs (the internal
analysis entry of §8.1's second review follow-up; the public `Analyze` was used before it).

Findings made while implementing:

- **Nested refused folds were quadratic.** Analyzing the dropped operand at every level re-analyzes the levels already refused.
  Monotonicity of `CanDiscard` over the flag union lets the fold refuse, without analysis, an operand that is or directly
  evaluates a `NaN` operation still present; a first version tested inertness first, and that uncounted walk cost +26 % at
  100 levels: the `NaN` operation is now recognized first. The overhead left is a constant number of visits per tree, so no
  per-operation memo is introduced.
- **Two pre-existing superlinear families**, met while measuring and identical on #686 and C2b under the same policy: S5A-14
  (`AdditionOfEqualsElements`/`FactorEqualityProbe`, exponential on `c + Abs(c + Abs(…))` with `c ≠ 1`) and S5A-15 (the power
  probe of `MultiplicationOfEqualsElements`, about n^3.8 on a Horner chain). They are left to P19d (§6), before C3. A
  non-default policy makes the `NaN` variant of S5A-14 linear, since every level folds.
- **The inertness walk is quadratic on inert nestings, but not worth a memo.** On `NaN + (NaN + (… x0) ^ 2) ^ 2` (harness
  family `nanpow`) the uncounted `IsInertArithmetic` walk examines `2n² + n` nodes. A per-operation memo keyed by reference
  identity in the budget session made it linear (8,256 → 255 nodes at n = 64) with identical results, but gave no measurable
  gain (the comparer probes of S5A-14/15 cost 12.7 million structural visits on the same tree under every policy) and cost
  +5 % and +215 B on a two-node operand and +9 % on uncacheable operands; it was withdrawn (contract §9.7).
- **Repository invariant revised (review, 2026-11-09).** Point 9 of `Utils/AGENTS.md` still required every dropped evaluation
  to be proven inert by `ExpressionEffectAnalysis`, which contradicts the explicit policies (`NaN + (double)(10 / i)` folds to
  `NaN` when arithmetic exceptions are not preserved). Adding an `IsInert` check before `CanDiscard` would void the policies, so
  the invariant now distinguishes the historical admission, the explicit-policy admission (audited rules,
  `ExpressionBehaviorPermissions` and the transformation's own conditions) and the guarantees common to every policy. Pinned
  by `IntegralDivision_KeepsItsExceptionExactlyWhenPreserved` (four forms, 32 policies, compiled at `i = 0` and `i = 5`).
- **Reflection reads.** C2b reads no member that #686 does not read under the same policy (180 sequences compared); the
  non-default policy's two extra node type reads on `t / NaN` are pre-existing, from the C1/C2 audited division rules.

Validation:

| Suite | Result |
|---|---|
| `UtilsTest.Unit` (Release) | 14,556 run, 14,555 passed, 0 failed, 1 ignored (pre-existing) |
| `UtilsTest.Security` (Release) | 348 run, 345 passed, 0 failed, 3 ignored (pre-existing, platform-gated) |
| `UtilsTest.Functional` (Release) | 383 passed |
| ETC Debug job (`UtilsTest.Mathematics.Expressions.Coverage`, Debug) | 344 run, 343 passed, 1 ignored (pre-existing) |
| S5 campaigns, default policy (`terminate`, `converge`, `diff`, `effects`, `s3`, `canon`, 1,000 seeds, 1,000 nested) | identical to #686 `30046b86`: 19 result files byte-identical except the 15 `converge` cases of the three corpus families this pull request adds (`horner`, `constabs`, `nanabs`), absent from #686's harness; without them, byte-identical |
| S5 campaigns, permissive policy (`S5_AUDIT_POLICY=permissive`), against #686 under the same policy | 2 of 64,400 `converge` cases differ, both newly allowed folds over total functions (`gen#782`: `NaN * (Cos(y ** 2) / (1 + Log(10 * z)))` → `NaN`; `gen#967`: the exponent `3 * (z * (NaN + Log(10)))` → `NaN`, the `Power` itself kept); every other file identical |
| S5 campaigns, permissive policy, with and without the nested-refusal shortcut (§9.5 of the contract) | identical |
| After the review follow-up (merge of #686 `c5ad265f`, internal analysis entry, `AGENTS.md` point 9), Release | Unit 14,556 run, 14,555 passed, 1 ignored; Security 352 run, 349 passed, 3 ignored; Functional 383 passed; ETC Debug 344 run, 343 passed, 1 ignored |

### 8.3 Stage P19d (comparer probes, S5A-14 and S5A-15)

User decision: the exact route. The two structural short-cuts proposed by the S5 tracking (compare a constant or a power base
with the prepared operand without simplifying it) were rejected, because a second pass can reveal an equality the prepared
operand hides: they would change results under the default. The P9/P15 comparison memo is extended instead, with unchanged
entries (strict keys; observed tier stores only results computed without user code), in two ways:

- **Operation scope.** Inside a `Transform` frame (`TransformDetached`), the memo is no longer released when an outermost
  comparer simplification returns: it serves every later comparison session of the same operation and is released with the
  frame. The replay argument that justifies an entry does not depend on the session it was computed in. A public
  `ExpressionComparer.Equals` keeps the P9 lifetime and, made from user code inside a frame, detaches the frame's memo (review
  follow-up below).
- **Activation signal.** P9's D6/A2 (comparison depth 6, arithmetic root of depth 2) is replaced by: arithmetic of depth 2 at
  any depth, or a method call from depth 2. `constabs` never activated the memo (its compared operand `Abs(…)` is a call);
  `horner` activated it only from depth 6. The call signal is restricted to nested comparisons because a first version that
  accepted calls at depth 1 cost +3.5 % to +10.5 % (and +0.47 KB) on small call trees and on a shared chain of calls, for keys
  never reused.

Measurements (harness `measure`, default policy, counters exact):

| Family | `master` `af8ce3f8` | P19d |
|---|---|---|
| `constabs` n = 16 | 589,817 visits, 262,140 comparer simplifications, 733 ms | 468 visits, 544, 7 ms |
| `constabs` n = 64 | out of reach (doubles per level) | 6,444 visits, 72 ms |
| `horner` n = 16 / 64 | 6,004 / 194,012 visits; 17,960,428 structural at 64, refused by the default limits | 564 / 8,388 visits; 1,146,846 structural, accepted |
| `p` n = 12 / 16 / 64 | 17,108 / 30,664 / 568,568 comparer simplifications | 2,388 / 5,916 / about 421,000 |
| `B` n = 8 | 3,034 visits | 733 |
| `negsum` n = 16 | 150,970 visits | 22,830 |
| `pow` n = 16 | 153 visits, no comparer simplification | unchanged |

BenchmarkDotNet 0.14.0 (in-process, 8 warmups, 20 iterations, memory diagnoser, affinity `0x14`, high priority), base, an A/A copy
of its binaries and the branch in rotated order, median of the round means. Full campaign (two rounds, 22 cases) on the first
version; targeted campaign (two rounds, 11 cases) on the final signal:

| Case (default policy) | A/A | P19d | Allocated, base → P19d |
|---|---|---|---|
| `sub8` / `sub12` (`p` family) | +0.3 % / +0.1 % | −85.4 % / −81.0 % | 5,231 → 662 KB / 16,844 → 2,592 KB |
| `abs4` / `abs8` (`constabs`) | +0.7 % / +1.0 % | −30.7 % / −82.2 % | 76.5 → 52.5 KB / 1,344 → 221 KB |
| `A4` / `A8` / `A16` (`horner`) | −0.5 % / −1.4 % / +0.7 % | −25.4 % / −73.3 % / −80.7 % | 6,980 → 1,099 KB at 16 |
| `sum12` | +0.0 % | −59.6 % | 2,299 → 892 KB |
| `2+sin(x)`, `NaN+sin(x)`, `x*2+sin(y)`, `a*x+b*x`, `x*x*y` | −1.5 % to +1.6 % | −1.4 % to +2.3 % | identical |
| `C100`, `D32`, `neg200` | −2.4 % to +2.4 % | −1.2 % to +1.9 % | identical |
| permissive `A8`, `abs8`, `sub8` | +0.8 % to +2.0 % | −72.8 % to −85.0 % | as under the default |

Exactness (S5 campaigns `terminate`, `converge`, `canon`, `comparer`, `diff`, `effects`, `s3`, 4,000 seeds, 4,000 nested, default
policy, against `master`): `canon`, `comparer`, `diff`, `effects` and `s3` byte-identical; `terminate` identical except its visit
counts (8,143 of 66,270 cases fewer, none more; results, errors, sizes and the 975 pre-existing S5A-01 anomalies identical; largest case 700 -> 269 visits); `converge` identical except one case of the
opaque family `o` (n = 8), whose second pass was refused by the default work limit on `master` and now reaches its fixed point
(first pass identical).

Contract: when both versions complete normally, they return the same results; the reduced work can let an operation that the
resource limits refused on `master` complete now (the `o` case above). No rule and no admission changes.

Review follow-up (two isolation points of the extended memo lifetime and activation):

- **Public `Equals` from user code.** `ExpressionComparer.Equals` called from user code between two comparison sessions of a
  `Transform` frame (for example from a constant's `Equals`) joined the frame's retained memo, so an independent public
  operation, with its own limits, could reuse (and populate) the caller's entries. It now detaches the caller's memo state like
  `TransformDetached` does (`DetachComparisonMemo`, restored on return or exception), with the P9 lifetime;
  `EqualsWithinOperation`, used by the rules, still joins the running operation. Pinned by
  `PublicEquals_FromUserCode_IsDetachedFromTheRetainedMemo` (failed before the fix).
- **Reflection provenance in the observed tier.** Building an observed key hashed `MethodCallExpression.Method` and
  `MemberExpression.Member`, and comparing two keys compared them: for a user subclass of `MethodInfo`, `FieldInfo` or
  `PropertyInfo` this runs its code, which the user-code counter does not see (A10-B). The call signal from depth 2 makes the
  path reachable on ordinary probes. A call or member whose reflection object is not the runtime's
  (`ExpressionReflectionProvenance.IsRuntime`) is now ineligible, so no key is built and the operand is simplified as before;
  `Math.Abs`, `double.Sin` and every runtime member keep their keys (the `constabs`, `horner` and `p` counters are unchanged:
  468 / 8,388 / 2,388). Pinned by the Security tests `ObservedComparisonMemo_NeverKeysImpersonatingMembers` and
  `ConstantPlusCallNesting_WithImpersonatedMethod_IsNeverKeyedByTheMemo` (both failed before the fix; the second one is
  deterministic since the review finalization below). The framework itself
  still hashes the method when `Expression.Call` rebuilds a node (its parameter cache), which is limitation L-1 of the A-10
  note, not the memo.

Tests changed, all characterizations of cost: `NonInertChains_KeepTheirComparerWork` (17,718 → 3,158 comparer simplifications,
still equal for the three heads), `TailSortedChain_ComparerWorkIsPolynomial` (absolute bounds tightened, ratio bound 2 → 3: the
removed fixed work made the old ratio look flatter than the remaining n^3), `S5A07_ZeroAndOneIdentities_RetransformAPreparedOperand`
(the extra pass is still pinned, its ratio is lower), and the two `IndependentPublicCall_FromUserCode_*` tests (the independent
operation may now hold a memo of its own; they check that it never serves the caller's entry). New: `S5A14_…`, `S5A15_…`,
`RetainedMemo_ServesLaterSessionsOfTheOperation_AndIsReleasedWithIt`, `RetainedMemo_IsReleasedWhenTheOperationThrows`, and the
three review follow-up tests above.

Review finalization (2026-11-11, tests only, no production change):

- **P19d-R1, budgets of a nested public `Equals`.** `NestedPublicComparisonLimitTests` (Security) fills the retained memo of an
  unlimited simplification with both operands of a comparison, then calls `ExpressionComparer.Create(limits).Equals` on fresh
  copies from a constant's `Equals`. The nested comparison costs exactly the structural visits it costs with an empty memo
  (75, measured inside a bare operation); a budget of exactly 75 is accepted, 74 is refused with `StructuralWork` (limit 74,
  75 visits consumed, the counters of the operation not reset), the exception reaches the user code unchanged, and the caller's
  memo (entries, depth, activation, retention), deadlines and later reuse are restored after success, refusal, and a user
  exception thrown during the comparison. Before the detachment of `4f7edc43` the same call cost 1 visit (memo hit), so every
  budget from 1 to 74 accepted it. The counterpart `EqualsWithinOperation_KeepsReusingTheRetainedMemo_WhilePublicEqualsDoesNot`
  (Unit) checks that the rules' internal comparison still reuses the retained entries.
- **P19d-R2, no stack-trace attribution.** `ConstantPlusCallNesting_WithImpersonatedMethod_IsNeverKeyedByTheMemo` no longer
  searches `Environment.StackTrace` for a method name (sensitive to inlining and to the configuration). The key walks are now
  tested directly with armed traps on trees built before arming (`ObservedComparisonMemoKeys_NeverRunImpersonatingMembers_InAnyPosition`:
  calls under one or several runtime calls, members inside arithmetic or under calls, key comparison of two copies: no call at all,
  not even a type read), and the end-to-end simplification attributes each call by count: the only calls into the impersonating
  method are the framework's `Expression.Call` validations (L-1), one `ContainsGenericParameters`, one `Attributes` and one
  parameter-cache `GetHashCode` each, identical with and without prior activation; a member access is never hashed or compared
  (`…WithImpersonatedMembers…`). Removing the provenance check from `HashCall` makes three of these tests fail, and so does removing
  it from `HashMember`, in Release.

### 8.4 Remaining for the next stages

- `nanpow` after P19d: 66 ms at n = 64 instead of 907 ms under every policy ([SimplificationPolicies.md](SimplificationPolicies.md)
  §9.7); whether the inert-classification memo studied for C2b becomes worth shipping is a separate decision.
- C3: PR #684 (P18b, `DivisionOfDivision` guards on `IsOrdinaryFieldDivision`) is merged (`50e595bd`); still needs invariant I-1 for every
  comparing rule, a per-operation behavior memo keyed with the lexical scope, and A10-B tests with armed fakes.
- S5A-07 (`t + 0` re-transforms its prepared operand) now also costs about 0.9 µs per `F() + 0` under a non-default policy.
- C-08: the category A improvements of the default (`UsesHistoricalAdmission`), with their own compatibility entry.

### 8.5 C3A-01 — `DivisionWithNegate(-t, u)` on signed integers (compatibility entry C-09)

Correction of §3.2: the matrix stated that both `DivisionWithNegate` overloads carried the signed-integral guard. Only
`t / (-u)` did (C-06); `(-t) / u -> -(t / u)` was applied to `short`, `int` and `long`. It is a behavior change of the default,
made independently of the C3a policies, because the historical result was wrong.

- **Divergence domain.** Truncating division is odd in each operand, so `(-t) / u = -(t / u)` holds whenever `-t` does not
  wrap, i.e. for every `t ≠ MinValue`. At `t = MinValue`, `-t = MinValue` and the two sides are `MinValue / u` and
  `-(MinValue / u)`: equal for `u = 1` (both `MinValue`), `u = -1` (both throw `OverflowException`) and `u = 0` (both throw
  `DivideByZeroException`), opposite for every other divisor (`int.MinValue`, `2`: `-1073741824` against `1073741824`;
  `u = MinValue`: `1` against `-1`). The same holds for any dividend that *evaluates* to `MinValue` (S5 seed 633:
  `-(3x + 3z)` with `long`). Compiled `short` code keeps the intermediate negation in 32 bits, so source and rewrite agree
  there; the interpreter (`Compile(preferInterpretation: true)`) wraps every operation and diverges like `int`. `sbyte` has
  no ordinary division or negation node.
- **Fix.** `|| IsSignedIntegral(e.Type)` added to the guard of the overload, as on its mirror. No other rule, Flatten, the
  admission, the policies, the budgets or the ETC R4/A-10 invariants are touched. `float`, `double` and `decimal` keep the
  rewrite (exact: negation never rounds or overflows there; the only difference is the sign of a `NaN`, outside the IEEE
  contract). A constant divisor `0` still threw while simplifying (`DivideWithZeroOrOne`, S5A-04), as before; since the S5A-04 fix (2026-11-18) it is declined and kept for evaluation.
- **Tests** (`ExpressionSimplifierDivisionWithNegateTests`, 8): the exact divergence domain of the historical rewrite per type
  and evaluation mode; the rewrite refused for `short`/`int`/`long` under five policies (default, each axis relaxed, all
  relaxed) and for a derived simplifier, the result evaluated like the source, compiled and interpreted, on a grid including
  `MinValue`, `MaxValue`, `0`, `±1`, `±2`; constant divisors `2`, `-2`, `3`, `MinValue`, `1`, `-1`, `0`; the two overloads
  agree on every type; the `float`/`double`/`decimal` rewrite kept and exact (signed zeros, infinities, decimal overflow and
  division by zero); `(-t) * u`, `t / 1`, `t / -1` unchanged; `ExpressionComparer.Default` no longer equates `(-t) / u` and
  `-(t / u)` for signed integers. Before the fix three of them fail (for example `short` interpreted, `(-MinValue) / 2`:
  `-16384` expected, `16384` returned).
- **S5 differential** (`terminate`, `converge`, `diff`, `effects`, `s3`, `canon`, 1,000 seeds, 1,000 nested, default policy,
  against `master` `b6a0f865`): every result file byte-identical except `diff.jsonl` and `diff-summary.md` (and
  `environment.txt`). Six seeds of `diff` differ, all `int` or `long`, all through this rule: three (`408`, `625`, `633`)
  were classified `extreme` on `master` (the simplified tree returned the opposite quotient at a `MinValue` input, e.g. seed
  408, `(-x) / (z + 10)` at `x = int.MinValue, z = 2`: `-178956970` against `178956970`) and are now `same`; three (`247`,
  `738`, `849`) were already `same` and only keep `(-t) / u` instead of `-(t / u)` in their simplified tree. The `extreme`
  column goes from 2 to 0 for `int` and from 1 to 0 for `long`; nothing else changes.

Validation (Release unless stated): `UtilsTest.Unit` 14,636 run, 14,635 passed, 1 ignored (pre-existing), before the
comparer test was added, which passes in the targeted run (8/8); `UtilsTest.Security` 386 run, 383 passed, 3 ignored
(pre-existing, platform-gated); `UtilsTest.Functional` 383 passed; ETC Debug job (`UtilsTest.Mathematics.Expressions.Coverage`,
Debug) 351 run, 350 passed, 1 ignored (pre-existing).

### 8.6 Flatten mission C3 (not stage C3 of this document)

The Flatten mission named C3 (global simplification of flattened chains, [SimplifierFlatten.md](SimplifierFlatten.md) §11) is
unrelated to stage C3 of this plan (the negation and reassociation rewrites of §3.2–3.3 under a policy). Its first step, C3a,
adds no rewrite and asks no permission: it shares the hashes and keys the canonicalizations already compute, for every
policy alike (they are functions of the node and the lexical scopes), and records states per instance. The policies of
this document are untouched; the later C3 steps must keep every regrouping they introduce behind the existing permissions.

### 8.6 Mission NAN (`NaN` fold policy and finalization)

The `NaN` fold got its own axis, `ExpressionSimplifierOptions.NaNFoldingMode` (`Conservative` default, `Mathematical`,
`Aggressive`), validated by the owner of the project. The default now asks the ordinary permission (`CanDiscard`) like every other
policy: the historical whitelist is only the fast path, and the inertness step of C2b, which kept `x ^ y` for the S5 P16 reuse of
the comparer's forms, is gone because every mode drops inert arithmetic, so the comparer's forms and a preparation still agree.
`UsesHistoricalAdmission` ignores `NaNFoldingMode`, so this axis never moves another rule outside the gate. The presence-based
refusal shortcut is replaced by records of the operation (a dictionary of `ExpressionMetadataTable`, created by the first refusal). The fold also runs on the
nodes the finalization keeps and inside the additive and multiplicative canonicalizations. See
[SimplificationPolicies.md](SimplificationPolicies.md) §18 and [SimplifierFlatten.md](SimplifierFlatten.md) §28.
