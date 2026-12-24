# Simplification policies — design note (S5 P18 Architecture B)

Status: public configuration (Architecture B), **consumed by the zero and one identities since Architecture C, stages C1 and
C2** (§8), **and by the `NaN` fold since stage C2b** (§9), **which has its own axis, `NaNFoldingMode`, since mission NAN** (§18).
The default policy keeps the historical rule admission; since mission NAN its `NaN` fold drops every operand whose evaluation may
be discarded (§18.2), which the historical whitelist did not. The canonicalization, the other rules, the comparer and the
inlining do not consult the policy otherwise.
Base of B: `master` `f4bb85ec` (after PR #682, A-10). Architecture C: audit and plan in
[ArchitectureC-Audit.md](ArchitectureC-Audit.md).

Related notes: [BehaviorAnalysis.md](BehaviorAnalysis.md) (Architecture A: the classification and the permissions it
prepared), [A10-ReflectionProvenance.md](A10-ReflectionProvenance.md) (trust in reflection metadata).

## 1. API

```csharp
namespace Utils.Expressions;

public enum ExpressionTrustPolicy { Verified = 0, TrustDeclarations = 1 }      // was internal (P18-A)

[Flags]
public enum ExpressionExceptionPreservation
{
    None = 0, Arithmetic = 1, Runtime = 2, UserCode = 4,
    All = Arithmetic | Runtime | UserCode,
}

public sealed record ExpressionSimplifierOptions
{
    public static ExpressionSimplifierOptions Default { get; }
    public ExpressionTrustPolicy TrustPolicy { get; init; }                        // Verified
    public bool AggressiveSimplification { get; init; }                            // false
    public ExpressionExceptionPreservation ExceptionPreservation { get; init; }    // All
    public ExpressionNaNFoldingMode NaNFoldingMode { get; init; }                  // Conservative (mission NAN, §18)
    public bool PolynomialFactoring { get; init; }                                 // false (SimplifierFlatten.md §47)
    public bool CommonDivisorFactoring { get; init; }                              // false (SimplifierFlatten.md §46)
    public bool SimplifyQuotedExpressions { get; init; }                           // false
    public ExpressionResourceLimits? ResourceLimits { get; init; }                 // null: those of the constructor
}

// One method per property, with its name; each returns a copy. The bool ones default to true.
public static class ExpressionSimplifierOptionsExtensions
{
    public static ExpressionSimplifierOptions PolynomialFactoring(this ExpressionSimplifierOptions options, bool value = true);
    // … TrustPolicy, AggressiveSimplification, ExceptionPreservation, NaNFoldingMode, CommonDivisorFactoring,
    //   SimplifyQuotedExpressions, ResourceLimits
}

public enum ExpressionNaNFoldingMode { Conservative = 0, Mathematical = 1, Aggressive = 2 }   // mission NAN

// Utils.Mathematics.Expressions
public partial class ExpressionSimplifier
{
    public ExpressionSimplifier(ExpressionSimplifierOptions options);
    public ExpressionSimplifierOptions Options { get; init; }                      // ExpressionSimplifierOptions.Default
}
```

The writings below are equivalent:

```csharp
new ExpressionSimplifier(new() { PolynomialFactoring = true, CommonDivisorFactoring = true });
new ExpressionSimplifier(new ExpressionSimplifierOptions().PolynomialFactoring().CommonDivisorFactoring(true));
new ExpressionSimplifier { Options = new() { PolynomialFactoring = true, CommonDivisorFactoring = true } };
new ExpressionSimplifier(ExpressionSimplifierOptions.Default with { PolynomialFactoring = true, CommonDivisorFactoring = true });
```

Example with a policy:

```csharp
var simplifier = new ExpressionSimplifier(ExpressionResourceLimits.Default)
{
    Options = new ExpressionSimplifierOptions
    {
        TrustPolicy = ExpressionTrustPolicy.TrustDeclarations,
        ExceptionPreservation = ExpressionExceptionPreservation.Runtime | ExpressionExceptionPreservation.UserCode,
    },
};

Expression simplified = simplifier.Simplify(e);
```

Choices:

- **A constructor and an `init` property.** The constructor taking the options has a higher overload priority
  (`OverloadResolutionPriority`) than the one taking the limits, so `new(…)` without a type name means the options, and a literal
  `null` stays unambiguous. A caller that wrote `new ExpressionSimplifier(new() { MaxDepth = … })` must now name
  `ExpressionResourceLimits`. The property works with the limits constructor and on derived simplifiers. `null` is refused.
- **One object for every option** (owner's decision; it held the policy axes only before). `SimplifyQuotedExpressions` of the
  simplifier and its limits constructor remain; a value set on the simplifier's own quote property wins over the options, and limits
  in the options win over the constructor's. The factorings, the quotes and the limits are not rewrite permissions: they never move
  a rule outside the effect gate.
- **Chained methods are extension methods**, because a type cannot declare a property and a method of the same name; the compiler
  chooses the method when the name is called, as with `Count` and `Count()`. The options are immutable: keep the returned value.
- **Immutable, validated record.** The `init` accessors validate (`ArgumentOutOfRangeException` for an undefined trust policy
  or a flag outside `All`), so a `with` copy is validated too. Value equality makes policies comparable (a future memo key).
- **Frozen at construction.** The simplifier keeps the reference it was given in a read-only field; there is no static,
  ambient policy (the factorings are published to the static rules for the duration of a call, restored when it ends, and never
  reach a nested simplifier nor the public comparer). Nested, re-entrant and concurrent calls on an instance apply the same policy; two instances
  never share one implicitly.
- **`ExpressionTrustPolicy` made public** instead of a new enum: its two values and their meaning are those of P18-A and will
  not change in C.
- **Preservation flags rather than relaxation flags**, as requested: `All` (preserve everything) is the default. Its zero value
  `None` is the least conservative one; the options default to `All`, so only an explicit choice reaches `None`.

## 2. The three axes

### 2.1 Declaration trust (`TrustPolicy`)

| | `Verified` (default) | `TrustDeclarations` |
|---|---|---|
| `[Deterministic]` declaration | treated as unknown code (`Effective` widens the flags to `UnknownCode`) | trusted for what it promises: deterministic, no ambient state, no side effect |
| Exceptions of declared code | – | still `MayThrowUserCode` |
| Allocation, argument state | – | still `Allocates` / `ReadsMutableState` when the signature allows it |
| Undeclared, unverified code | unknown | unknown |
| Aggressive simplification | not implied | not implied |

The audit of `Effective` found one non-conservative corner: it tested `policy == Verified`, so an undefined enum value reaching
the internal permissions behaved as `TrustDeclarations`. It now tests `policy != TrustDeclarations` (any other value is
verified). No current caller passes an undefined value; the public options refuse one.

### 2.2 Aggressive simplification (`AggressiveSimplification`)

Distinguish three things:

1. **No proof** about an expression (`Unknown`, side effects, declarations not trusted): no policy makes it rewritable.
2. **A deliberately non-conservative transformation** (this axis): the rewrite is correct for the value, but changes an
   identity or timing guarantee the conservative mode keeps.
3. **An incorrect transformation** (introducing an exception, evaluating at simplification time, dropping a side effect,
   breaking the IEEE/domain contract): forbidden whatever the policy.

Relaxed by the axis (on analyzed code only):

- **Allocation identity and count**: an evaluation that allocates may be dropped, merged, repeated or moved (two boxes may
  become one, an unused array may disappear).
- **Nondeterministic values without side effects**: a clock read may be merged, repeated or moved (`Now - Now` may become `0`),
  provided it raises no preserved exception category.

Kept, whatever its value: side effects; unknown code (it never becomes "verified", and nothing runs user code to find out);
the preserved exception categories (only §2.3 decides them); declarations (only §2.1 decides them); the order of a
mutable-state read relative to the side effects around it; the absence of introduced exceptions; no exception raised during
simplification; the S3 symbolic contract (IEEE and domain-sensitive identities as today). Unknown expressions are unaffected.

### 2.3 Exception preservation (`ExceptionPreservation`)

A preserved category may not disappear nor be observed in another order. A category left out lifts one obstacle only: a
future rule may, under its explicit conditions, drop the evaluation or move it among other movable evaluations. The other
guarantees remain (side effects, allocation, determinism, mutable-state ordering, unknown code).

The five operations of the brief:

| Operation | Governed by | Notes |
|---|---|---|
| 1. Drop an exception (`t * 0 -> 0` with a throwing `t`) | the category (`CanDiscard`) | |
| 2. Change the order of two exceptions | the category (`CanReorder`) | each moved evaluation must be movable, and so must every evaluation it crosses (contextual) |
| 3. Repeat an expression that may throw | nothing for a deterministic one, locally | it throws on its first evaluation either way; a nondeterministic one (aggressive only) must raise no preserved category; the position of the first evaluation must not move (else 2 applies, §3.6) |
| 4. Merge several evaluations | as 3, locally | a merge that also moves the surviving occurrence, or that keeps a later occurrence instead of the first, is a reorder (2); §3.6 |
| 5. Move an exception from run time to simplification time | never | constant folding must not evaluate a throwing operation; not a policy dimension |
| (Introduce an exception) | never | |

**Known deviation (S5A-04, open on 2026-11-18, fixed the same day).** Operation 5 was not enforced: a throwing constant fold
(an integral or decimal zero divisor in `DivideWithZeroOrOne`, `MinValue / -1` and decimal overflows in `FoldConstants`) raised
its exception while simplifying, under every policy, including in conditional branches, short-circuit operands, `??`, switch
bodies, try and catch bodies, filters and uninvoked lambdas, where the source does not evaluate the node.

**Disposition (2026-11-18, mission "deferred arithmetic exceptions").** Operation 5 is enforced for every policy: arithmetic
constant folding never raises an arithmetic exception itself. A fold that would throw `DivideByZeroException` or
`OverflowException` declines (`FoldConstants` catches exactly these two around the evaluation of its primitive folder), the zero
divisor identity declines, and the rules that a declined constant pair would reach next (`AdditionOfEqualsElements`, the
commutation `x * c -> c * x`) decline on a pair of constants, so the failing operation stays as built, in its place, and raises
its exception when, and only if, it is evaluated. This needs no contextual evaluation metadata and no policy dimension: it is
independent of `ExceptionPreservation`, which keeps governing operations 1 to 4 (a category left out may still let an
independently authorized rule drop an unfolded throwing node, as for any other throwing evaluation). Exceptions that are not
arithmetic exceptions of a fold are unaffected and stay visible: invalid engine usage, resource limits and the stack guard, user
code, derived simplifiers' own rules. Record: `Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md`, S5A-04 disposition.

The three categories suffice: operations 1 and 2 are the only ones that change whether or when a category is observed, 3 and 4
reduce to them, and 5 is never allowed. A finer "operation kind" dimension (for example, allowing reordering but not dropping)
has no demonstrated need; if C ever needs one, it would be a new, restrictive option whose default keeps today's meaning of a
cleared category, so this API would not change meaning.

`Unknown` never becomes admissible by clearing categories: it always carries `SideEffects` and `Unknown`, which no policy lifts.

## 3. Permissions

`ExpressionBehaviorPermissions` (internal) answers, for one evaluation's `ExpressionBehavior`, under a policy:
`CanDiscard`, `CanRepeat`, `CanReorder`. The P18-A overloads taking an `ExpressionTrustPolicy` remain and mean "the default
policy with this trust"; the new overloads take an `ExpressionSimplifierOptions`. One private core per permission.

### 3.1 Table — which flag forbids which permission

| Flag (after `Effective`) | Discard | Repeat / merge | Reorder |
|---|---|---|---|
| `SideEffects` | always | always | always |
| `Unknown` (with every flag) | always | always | always |
| `ReliesOnDeclaration` under `Verified` | always (widened to unknown) | always | always |
| `Allocates` | unless aggressive | unless aggressive | unless aggressive |
| `Nondeterministic` | never | unless aggressive | unless aggressive |
| `MayThrowArithmetic` | if `Arithmetic` preserved | only with `Nondeterministic` under aggressive, if preserved | if `Arithmetic` preserved |
| `MayThrowRuntime` | if `Runtime` preserved | idem, `Runtime` | if `Runtime` preserved |
| `MayThrowUserCode` | if `UserCode` preserved | idem, `UserCode` | if `UserCode` preserved |
| `ReadsMutableState` | never (local) | never (local; contextual condition below) | never (local; contextual condition below) |

Under `ExpressionSimplifierOptions.Default` the table gives exactly the P18-A permissions (tested on all 512 flag
combinations).

### 3.2 Priority rules

1. `Effective` first: an untrusted declaration becomes unknown code.
2. Imperative obstacles (`SideEffects`, `Unknown`) refuse every permission under every policy.
3. Then each remaining flag is an obstacle unless the policy lifts it (allocation and nondeterminism by the aggressive axis,
   each exception flag by its category).

Every rule has the form "a flag forbids", so the permissions are **monotone** (tested over 512 behaviors × 32 policies):
an extra flag never adds a permission; `Verified` is never more permissive than `TrustDeclarations`; preserving one more
category never adds one; disabling aggressive simplification never adds one.

### 3.3 Local, not contextual

Reading mutable state is allowed by every permission. A permission says the evaluation itself may be dropped, repeated or
moved; it does not say that its context allows it. Determinism is "same state, same outcome": `CanRepeat` on `a[0]` does not
make `a[0] + (a[0] = 1, 0) + a[0]` mergeable. Before merging, repeating or moving an evaluation that reads mutable state, a
rule must also prove that no evaluation with side effects, and no unknown code, runs between the occurrences or across the
move, as `SplitPinnedTerms` does today. A move is allowed only among evaluations that are themselves movable. No policy relaxes
this condition.

### 3.4 The `ToEffects` bridge

`ToEffects(behavior, ExpressionTrustPolicy)` is kept as it was: the gate's `ExpressionEffects` have no notion of nondeterminism
or exception categories, so the bridge cannot express the aggressive and exception axes and stays as strict as the default
there. A rule that honors those axes must ask the permissions with the options, not the bridged effects.

### 3.5 `CanRepeat` covers two different operations

`CanRepeat` is a local permission to **change the number of evaluations** (at least one remains). It covers two operations that
are not interchangeable, and it is not a sufficient proof for either of them:

- **Merging** several evaluations into one (`t + t -> 2 * t`): occurrences that could differ in the source now share one
  value. For a deterministic evaluation in an unchanged state they agree anyway; for a nondeterministic one (aggressive only), two
  clock reads become one snapshot.
- **Duplicating** one evaluation (inlining an argument used twice): one value of the source becomes several evaluations. For a
  nondeterministic one, a value the source used consistently (`c - c` with `c = Now`, always `0`) may now differ between its
  uses (`Now - Now`), a different and stronger change than a merge.

So C must check, for the exact transformation, the values (consistency of the uses of one evaluation, snapshot of several),
the position of the surviving or added evaluations (§3.6) and the context (§3.3), instead of reading `CanRepeat` as "this rewrite
is safe". A rule may impose a stricter condition than the permission (for example refuse to duplicate a nondeterministic
evaluation even under aggressive simplification); it may never impose a weaker one.

### 3.6 Combined transformations

A transformation that combines dropping, merging, duplicating or moving must satisfy **every permission corresponding to the
modifications it actually makes**, for each evaluation it affects, plus the contextual conditions of §3.3:

| The transformation… | Permissions required for the affected evaluation |
|---|---|
| drops it | `CanDiscard` |
| changes its number of evaluations, the first one staying in place | `CanRepeat` |
| changes its number of evaluations and moves the first (or keeps a later occurrence instead of the first) | `CanRepeat` and `CanReorder` |
| moves it | `CanReorder`, and every evaluation it crosses is movable |
| drops some occurrences and keeps others | `CanRepeat` (count) and `CanReorder` if the kept one is not the first |

Example: merging two deterministic evaluations that may throw is admissible locally (`CanRepeat`: the first one throws under
the same conditions); a merge that also places the surviving evaluation after another one changes the order of exceptions and
needs `CanReorder`, which a preserved category refuses. Likewise, an evaluation that reads mutable state may be merged only if
no side effect separates the occurrences, whatever its permissions. Choosing a single permission (`CanRepeat` alone) for a
combined rewrite is a defect of the rule, not a policy decision.

## 4. Guarantees of Architecture B (historical; see §8 for what C changed)

- The simplifier stored the options and never read them: no rule, gate (`AllowsRules`), `SplitPinnedTerms`,
  `CanonicalizesOperator`, `FinalizeExpression`, comparer, canonical key, memo or inlining decision changed.
- `ExpressionComparer.Default` and the comparer's internal simplifier are unchanged (default options). **Still true after C.**
- No new analysis ran during simplification and no user code ran because of the options.
- Resource consumption was identical (same transformation and structural visits; same refusals; same stack guard). **Still
  true after C for the default policy.**

Tests (category `S5-P18B`, also run by the ETC Debug job; the corpus tests were adapted by C, see §8):

- `UtilsTest/Mathematics/Expressions/Coverage/ExpressionSimplifierOptionsTests` (Unit): defaults on every constructor; setting
  at construction; invalid values (direct and `with`); independence of the axes; the permission matrix (equivalence with P18-A
  under the default, imperative obstacles, monotonicity, the exact relaxation contract, category mapping, undefined trust
  policy); permissions of analyzed expressions (trusted function, partial function, integer division, array length, clock,
  boxing, declared, unknown, assignment); for all 32 policies × exact, exact with quotes, derived: the hand corpus (lying
  declaration, declared and unknown calls, traced order, shared DAG, integer division, checked overflow, throw, custom operators
  and conversions, invoked lambda, closure, quote, clock, algebra) and 150 generated trees of every family but extensions give
  the default tree (debug view and node sharing), the same user calls during simplification, and the same values, exceptions,
  traced effects and call counts when run; 60 trees with extension nodes give the same engine reads and keep the same
  instances; custom constants see the same `Equals`/`GetHashCode` calls in the same order; parallel instances with different
  policies and a shared instance do not contaminate each other; a re-entrant simplification with another policy gives the
  default result.
- `UtilsTest.Security/Expressions/ExpressionSimplifierOptionsSecurityTests` (Security): immutability (init-only properties,
  read-only fields, no mutable static state, init-only simplifier property, `with` leaves the original intact); for six
  policies, exact and derived: identical transformation and structural visits and refusal exactly one visit below; input
  validation (depth, nodes) before recursion; controlled `Stack` refusal of a 100,000-call chain on a 256 KiB stack and a usable
  thread afterwards; joining a running operation without loosening it.

## 5. Limitations

- Only the zero and one identities (Architecture C, stages C1 and C2, §8) and the `NaN` fold (stage C2b, §9) consume the
  options; the canonicalization, the factoring and merging rules and the inlining do not yet.
- `ExpressionComparer` always simplifies with the default policy (its internal instance is not configurable).
- The permissions inherit the P18-A classification and its known gaps: the `Pow` omission (conservative; fixed since), and the A10-B, A10-C,
  L-1, L-2 findings (see the A-10 note).
- `TrustDeclarations` trusts the author: a lying declaration (`[Deterministic]` on a counter) would be merged under C. This is
  the documented purpose of the axis, and the reason it is off by default.

## 6. Preparation of Architecture C

Integration points (status after stages C1 and C2 in the last column; the detailed plan is in
[ArchitectureC-Audit.md](ArchitectureC-Audit.md) §6):

| Point | Before C | C would |
|---|---|---|
| `ExpressionSimplifier.AllowsRules` | operands inert by `ExpressionEffectAnalysis` | ask, per rule, the permissions of the operation the rule performs (drop, merge, move), with `Options` — **done for the zero and one identities (C1, C2)** |
| `SplitPinnedTerms` | non-inert terms pinned | pin terms that are not `CanReorder`, plus the contextual check of §3.3 |
| `CanonicalizesOperator` | no reassociation of `decimal` | allow it when `Arithmetic` is not preserved |
| `IsEliminableFloatingOperand` (NaN fold) | narrow whitelist | `CanDiscard` |
| Identities whose own operator may throw | keep the exception | consult the category of the operator's own exception |
| `InvocationInliningAnalysis` | evaluation count and order of arguments | `CanRepeat`/`CanReorder` of each argument |
| `FinalizeExpression` | none | none expected |
| `ExpressionComparer` | default simplifier | a comparer bound to a policy, or the default kept explicitly |

Problems to solve before activation (status after C2 in bold):

1. **Per-rule effect declarations.** The gate is coarse (operands inert or not). Each rule must declare which evaluations it
   drops, merges or moves, so the right permission is asked; otherwise a relaxed policy over-applies. **Solved by audited rules
   that check their own permissions (§8); only the zero and one identities are audited.**
2. **Cost.** `ExpressionBehaviorAnalysis` costs about 40 ns plus 12–25 ns per node per call; asking it at every rule on every
   node would be quadratic. C needs a per-operation, reference-keyed behavior memo inside the resource session (and the visit
   budget must count it).
3. **Policy-keyed caches.** The comparison memos (S5 P9, P15), the factor cache (P3) and the comparer's simplification must be
   keyed by policy, or kept on the default; a nested simplification with another policy joins the running session today. The
   value equality of `ExpressionSimplifierOptions` makes it usable in a key, but it is not a sufficient key: every cache must also
   include whatever else influences its result — the lexical scope context (bound parameters, binder frames), the resource
   session it lives in (entries must not outlive or cross sessions), and the simplifier instance or runtime type when a derived
   simplifier or `SimplifyQuotedExpressions` changes the rules.
4. **Contextual ordering.** The local permissions must be combined with a proof that no side effect or unknown code runs between
   merged occurrences or across a move (§3.3); `SplitPinnedTerms` is the model.
5. **Correctness items first.** P18b (S5A-03, S5A-13: decimal division exceptions) and the `Pow` omission change what is
   classified as throwing; A10-B must be fixed before any policy widens comparisons of nodes holding reflection objects.
   **P18b and `Pow` are separate pull requests (#684, #685), not prerequisites of C2 (the audit, §4, explains why); A10-B is
   avoided by invariant I-1 (permissions before any comparison) rather than fixed.**
6. **Contract decision.** Enabling any axis changes results and user-call counts; C needs its own compatibility entry (as C-05
   and C-06 had). **Decided on 2026-11-05: the default stays strictly historical; the conservative improvements of the default
   go to a separate pull request with the compatibility entry C-08 (§8).**

## 7. Measurements

Windows 11, .NET 9, Release; `master` `f4bb85ec` against the branch, plus a copy of the `master` binary as A/A control;
10 rounds of alternating processes (rotating order), each case a median of 9 batches after a 1.5 s global warm-up; table =
median over the 10 processes. Internal permissions are called through compiled delegates (same harness on both sides).

| Case | master | branch | Δ | A/A |
|---|---:|---:|---:|---:|
| `new ExpressionSimplifier()` | 39.9 ns | 39.6 ns | −0.8 % | −4.0 % |
| `new ExpressionSimplifier(limits)` | 38.7 ns | 40.2 ns | +3.9 % | +0.8 % |
| `new ExpressionSimplifier { Options = … }` | – | see below | | |
| `new ExpressionSimplifierOptions { … }` | – | 4.7 ns | | |
| read `simplifier.Options` | – | 4.7 ns (delegate overhead included) | | |
| `CanDiscard`/`CanRepeat`/`CanReorder` (trust overload) | 6.0 / 6.1 / 6.4 ns | 6.2 / 6.1 / 6.0 ns | +3 / 0 / −6 % | +3 / +3 / −3 % |
| same, options overload | – | 9.3 / 7.9 / 9.4 ns | +2–3 ns | |
| `Simplify` `x*2 + sin(y)` | 8.67 µs | 8.79 µs (options: 8.71) | +1.4 % (+0.5 %) | +1.6 % |
| `Simplify` 12-term sum | 3.66 ms | 3.69 ms (3.66) | +0.7 % (0.0 %) | +1.2 % |
| `Simplify` `(x+1)*(x+1) - x*x` | 38.1 µs | 39.1 µs (38.7) | +2.6 % (+1.6 %) | +2.7 % |
| `Simplify` `f(x)+f(x)-f(x)` (user calls) | 5.43 µs | 5.43 µs (5.36) | 0.0 % (−1.1 %) | +3.4 % |
| `Simplify` `2f(x) + 2f(y)*0` | 10.19 µs | 10.25 µs (10.11) | +0.6 % (−0.8 %) | +0.7 % |
| `Simplify` 200 nested negations | 1.28 ms | 1.27 ms (1.27) | −1.1 % (−1.2 %) | +0.5 % |
| `Simplify` 200 nested user calls | 196 µs | 194 µs (195) | −1.1 % (−0.5 %) | −1.1 % |
| `Simplify` shared DAG (10 levels) | 35.9 ms | 36.3 ms (36.1) | +1.2 % (+0.6 %) | −0.9 % |

Every `Simplify` difference, with or without explicit options, is inside the A/A spread of the same campaign: the options are
stored, never read on the simplification path.

**Open measurement: construction with explicit options.** Construction with an explicit `Options` measured 88.9 ns in this
harness (stable over the 10 processes, about +125 % against 39.6 ns without), while an isolated micro-benchmark gives 41–47 ns
against 39–40 ns (`{ SimplifyQuotedExpressions = true }`: 40 ns). The added code (one validated reference store over a
field initializer) does not explain the harness value; a benchmark, JIT or object-lifetime artifact is plausible but not
demonstrated. This note therefore does **not** conclude that the explicit-options construction has no extra cost: the harness
value stands as measured, unexplained. Construction is not on the simplification path, so it does not block B; it should be
re-measured (for example with BenchmarkDotNet and a disassembly of both paths) before C relies on per-call simplifier instances.

The options overloads of the permissions cost 2–3 ns more than the trust overloads (three property reads and the aggressive branch); they have no caller yet.

## 8. Architecture C, stages C1 and C2 — the zero and one identities consume the policy

Audit, decisions and plan: [ArchitectureC-Audit.md](ArchitectureC-Audit.md).

### 8.1 Admission

- **Historical admission (unchanged).** A node's rules run when its operands are inert (`AllowsRules`, ETC R1b, C-06).
- **Default policy: historical admission alone.** `ExpressionSimplifier.UsesHistoricalAdmission` is `true` when `Options` equals
  `ExpressionSimplifierOptions.Default` by value: results, user calls, exceptions and resource consumption are those of `master`
  before C (the S5 campaigns give byte-identical files), and so are the answers of `ExpressionComparer.Default`.
- **Any other policy: audited rules outside the gate.** When the gate refuses a node, the dispatch (`ExpressionTransformer.TryTransform`)
  asks `AllowsAuditedRulesOutsideGate` once; if it allows, only the rules `IsAuditedRule` lists run, each with the thread-static
  flag `RuleRunsOutsideGate` set for its call (and the rules it calls directly), cleared for every node transformed meanwhile
  (`TransformPrepared`), restored on failure. Every other candidate is traced as rejected by the effect gate.
- **Audited rules.** The ten overloads of `AdditionWithZero`, `SubstractionWithZero`, `MultiplicationWithZeroOrOne`,
  `DivideWithZeroOrOne`, `DivideWithZero`, `PowerOfZeroOrOne` and `PowerByZeroOrOne` declared by `ExpressionSimplifier`,
  identified by method handle: a derived simplifier's own rules, even one hiding an audited rule with `new`, keep the
  historical admission.

Leaving the historical mode is not a relaxation of an axis: any non-default policy, whatever its axes, also enables the rewrites
that change no evaluation (category A of the audit), because they are correct under every policy. Each axis still relaxes only
its own flags of the permission table (§3.1).

### 8.2 What each audited rule checks outside the gate

| Rewrite | Evaluations changed | Check | Operator |
|---|---|---|---|
| `t + 0`, `0 + t`, `t - 0`, `0 - t -> -t`, `t * ±1`, `±1 * t`, `t / 1`, `t / -1 -> -t` (not signed integral), `t ^ 1`, `t ^ -1 -> 1 / t`, `t ^ -n -> 1 / t^n` | none | none | none of these can throw (`decimal` included); `MinValue * -1` and `-MinValue` wrap alike |
| `t * 0`, `0 * t`, `0 / t` (IEEE), `t ^ 0`, `0 ^ t`, `1 ^ t` | `t` dropped | `CanDiscard(Analyze(t), Options)` before anything compares or keys `t` | `* 0`, IEEE division and `Math.Pow` never throw |
| integral or `decimal` `t / 0` | – | declines: no exception while simplifying, the dividend still runs first | – |

The dropped operand is analyzed out of its lexical context, which is conservative, by `ExpressionBehaviorAnalysis` under the
instance's own limits, joining the running operation through its internal entry (no nested operation, no second validation of
the operand; its visits are counted there, and the structural budget and the stack guard bound it, rebuilt operands included).

### 8.3 Examples

With `F` an unannotated user method, `S` a `[Deterministic]` method, `i`, `j` integers:

| Source | Default | `TrustDeclarations` | `AggressiveSimplification` | `ExceptionPreservation = Runtime \| UserCode` | `TrustDeclarations`, preserve `Arithmetic \| Runtime` |
|---|---|---|---|---|---|
| `F(x) * 1` | kept | `F(x)` | `F(x)` | `F(x)` | `F(x)` |
| `F(x) * 0` | kept | kept | kept | kept | kept |
| `S(x) * 0` | kept | kept (user-code exceptions preserved) | kept | kept (declaration not trusted) | `0` |
| `(i / j) * 0` | kept | kept | kept | `0` | kept |
| `Stopwatch.GetTimestamp() * 0` | kept | `0` | `0` | `0` | `0` |
| `F(i) / 0` | kept (no exception while simplifying) | kept | kept | kept | kept |

A clock read is nondeterministic but has no side effect: B's table forbids repeating or moving it without aggressive
simplification, never dropping it. Note that the default canonicalization already reduces `F(x) + 0` to `F(x)`.

### 8.4 Guarantees kept under every policy

No side effect or unknown code is dropped; no exception is added, and none is moved to simplification time; an exception
disappears only with a dropped evaluation of a category the policy does not preserve; no evaluation is duplicated, merged or
moved by C2; no user code runs because of the policy (the dropped operand is analyzed, never evaluated; a custom reflection
object is unknown code, read no more than by the historical path); the resource limits, the visit budgets and the stack guard
apply to the analysis.

Tests (category `S5-P18C`, also run by the ETC Debug job):

- `UtilsTest/Mathematics/Expressions/Coverage/ExpressionSimplifierPolicyRulesTests` (Unit): historical admission exactly for the
  default-equal policies, the exact audited set (inherited, never derived or hiding); the six dropping identities × 12 operand
  families (unknown, declared, lying declaration, integer division, checked conversion, unboxing, two throws, clock, allocation,
  assignment, local block) × 32 policies, exact and derived, against the permission matrix and a family-by-family expectation;
  evaluation counts; exceptions removed only when their category is not preserved; the evaluation-preserving identities on
  `double`, `int`, `decimal` × 32 policies with values and call counts (`MinValue` and overflow cases included); the zero divisor;
  derived and hiding rules; the scope of the admission flag (nested transformation, resource refusal); nested simplifications by
  another instance of another policy, started from a rule or from an extension node's user code (each gets its own admission;
  the analysis of an audited rule reads no member of the opaque node); the instance limits of the analysis; the README example.
- `ExpressionSimplifierOptionsTests` (Unit, adapted): default-equal policies give the historical tree, calls and outcomes on the
  hand corpus and 150 generated trees; every other policy keeps the guarantees above on them (no exception added, traced effects
  in order, values except where the default's value is not finite, lying calls only fewer and only under trust without
  user-code preservation); extension nodes keep their instances and reads; concurrency compares each policy with itself.
- `UtilsTest.Security/Expressions/ExpressionSimplifierPolicyRulesSecurityTests` (Security): impersonating reflection objects are
  never dropped and read no member the historical path does not read; the analysis is counted in the budget (refusal exactly one
  visit below); the pathological nesting `((F() * 0) * 0) … * 0` stays bounded (quadratic structural work, linear
  transformation work); a 100,000-level nesting ends with a `Stack` refusal on a 256 KiB stack; user code of an impersonating
  method running another simplification of another policy, including while an audited rule runs with the admission flag set
  (the flag is per thread: the nested operation clears it for its own nodes and finds it unchanged afterwards).

### 8.5 Measurements

BenchmarkDotNet 0.14.0 (in-process emit toolchain, 8 warm-up and 20 measured iterations, `MemoryDiagnoser`), Windows 11,
.NET 9, Release, unlimited resource limits, Intel i7-12700KF. Four variants built from separate worktrees: `master` `d16ae332`,
PR #685 (`132a866c`), this branch (`dfe7efac`), and a copy of the `master` binary as A/A control; one process per variant and
round, the order rotated each round; table = median of the round means (3 rounds; 6 rounds for the shared DAG, the zero chain
and the negations, re-measured alone). `F` is an unannotated user method; the relaxed policy is `AggressiveSimplification`.

**The processes are pinned to two performance cores** (affinity on logical processors 2 and 4, high priority). The i7-12700KF is
a hybrid processor: a process, or a phase of it, scheduled on an efficiency core runs about twice slower. Without the pinning
the same `master` binary measured 1.15 µs or 2.0 µs, 5.9 ms or 13.2 ms, from one process to the next, which made every
campaign bimodal. The earlier hand-written campaigns of this stage (which reported a default within +1.6 % to +4.8 %, recorded
then as an open measurement) were not pinned; they are superseded by this one.

| Case | Policy | master | #686 | Δ | A/A | #685 Δ | Allocated master → #686 |
|---|---|---:|---:|---:|---:|---:|---|
| `x*2 + sin(y)` | default | 4.23 µs | 4.26 µs | +0.8 % | +1.2 % | +0.6 % | 4,297 B → 4,297 B |
| 12-term sum | default | 1.336 ms | 1.305 ms | −2.4 % | +1.8 % | +0.7 % | identical |
| `(x+1)*(x+1) - x*x` | default | 18.6 µs | 17.6 µs | −5.5 % | −0.1 % | +0.1 % | identical |
| `f(x)+f(x)-f(x)` | default | 3.23 µs | 3.25 µs | +0.5 % | +1.6 % | −3.9 % | identical |
| `2f(x) + 2f(y)*0` | default | 4.68 µs | 4.68 µs | 0.0 % | +0.8 % | −1.6 % | identical |
| `(x+y)^2` | default | 1.89 µs | 1.84 µs | −3.0 % | −0.7 % | −0.2 % | identical |
| 200 nested negations (6 rounds) | default | 787 µs | 757 µs | −3.8 % | −4.8 % | −1.0 % | identical |
| 200 nested user calls | default | 119.9 µs | 119.7 µs | −0.2 % | +2.8 % | +0.3 % | identical |
| shared DAG, 10 levels (6 rounds) | default | 5.23 ms | 5.28 ms | +0.8 % | +0.3 % | −1.3 % | identical |
| `((F(x)*0)*0)…` 100 levels (6 rounds) | default | 5.19 ms | 5.17 ms | −0.5 % | −0.5 % | −0.1 % | identical |
| `F(x) + 0` / `F(x) * 1` / `F(x) * 0` | default | 1.10 / 1.15 / 1.15 µs | 1.12 / 1.15 / 1.13 µs | +1.8 / 0.0 / −1.5 % | +2.7 / +4.0 / +3.5 % | −2 to −3 % | identical |
| `(i/j) * 0` | default | 710 ns | 696 ns | −2.0 % | +2.2 % | +0.7 % | identical |
| `F(x) + 0` | relaxed | 1.10 µs | 1.64 µs | +50 % | +3.0 % | −2.4 % | 592 B → 600 B |
| `F(x) * 1` | relaxed | 1.15 µs | 1.00 µs | −13 % | +3.2 % | −1.8 % | 800 B → 536 B |
| `F(x) * 0` (drop refused) | relaxed | 1.15 µs | 1.40 µs | +22 % | +3.1 % | −1.7 % | 800 B → 1,200 B |
| `(i/j) * 0` (drop refused: runtime exceptions kept) | relaxed | 703 ns | 913 ns | +30 % | +2.8 % | +1.6 % | 768 B → 1,104 B |
| `((F(x)*0)*0)…` 100 levels | relaxed | 5.06 ms | 5.07 ms | +0.2 % | −1.7 % | −1.2 % | 1.87 MB → 1.91 MB (+2.2 %) |

**Default policy.** No measurable cost: every difference is within −5.5 % to +1.8 %, the A/A control within −4.8 % to +4.0 %,
the allocations are identical to the byte (a few bytes of rounding on the largest cases), and the shared DAG, which looked like
the largest regression in the unpinned campaigns, is +0.8 % against an A/A of +0.3 % over 6 rounds. The default path gained one
thread-static read per transformed node (`TransformPrepared`) and one integer test per candidate rule; they are below the
resolution of this campaign. PR #685 is within −3.9 % to +1.9 % of `master` on every case.

**Relaxed policy.** A node refused by the gate where an audited rule applies costs about 0.25–0.55 µs more and up to 400 bytes:
the audited rules run (with their reflection invocation), a refused drop runs the behavior analysis (at the time of this
measurement a validation and a walk of the operand; the walk alone since the internal entry of §8.2), and `F(x) + 0` re-transforms its operand (`AdditionWithZero` returns `TransformCore(left)`, finding S5A-07) where the
default reduces it by the canonicalization alone. When the rewrite shortens the tree (`F(x) * 1`), the simplification is faster
and allocates less. The pathological nesting of products by zero stays at +0.2 % in time and +2.2 % in allocations at 100
levels: its quadratic structural work (see the security test) is small next to the transformation work.

## 9. Architecture C, stage C2b — the `NaN` fold consumes the policy

> **Superseded by mission NAN (§18).** The two paths below, the whitelist as the only decision of the default, the inert
> arithmetic step and the presence-based refusal shortcut no longer exist; the decision is `CanAbsorbIntoNaN` under the
> `NaNFoldingMode` axis, and nested refusals are records of the operation. The measurements of §9.6 describe C2b.

### 9.1 Two paths

IEEE-754 makes `+`, `-`, `*` and `/` return `NaN` when an operand is `NaN`, so `t + NaN -> NaN` is numerically exact whatever `t`
is; the only question is whether the evaluation of `t` may be dropped. The fold (S5 P11b) runs after the rules of every prepared
node, at the three places it always ran: the root of an operation (`TransformWithinBoundary`), every prepared node
(`PrepareExpression`) and every lambda body (`RebuildLambdaExpression`, so a body that is not prepared on its own is folded too).

- **Historical path, the default policy's only one** (`FoldNaNOperandHistorical`, the former `FoldNaNOperand` unchanged): `t` is
  dropped only when the static whitelist `IsEliminableFloatingOperand` proves it is made of constants, parameters, ordinary
  negations and ordinary IEEE `+ - * /` of `double`/`float`. No behavior analysis runs, so results, visits and allocations are
  those of PR #686 (the S5 campaigns are byte-identical).
- **Policy path, every other policy** (`FoldNaNOperandWithPolicy`), chosen by `UsesHistoricalAdmission` of the instance, never by
  the thread-static `RuleRunsOutsideGate` (the fold runs in whatever rule context prepared the node, and a nested simplification
  by another instance applies its own policy). Its checks, from the cheapest:
  1. the historical recognition, unchanged: a `NaN` operand (`TryGetNaNOperand`: the constant, its ordinary negation, `c - NaN`),
     one of the four operators, `IsOrdinaryBinaryArithmetic` (no custom, lifted, nullable or checked operator, no `Power`);
  2. the whitelist: accepted operands are dropped without analysis. This fast path is sound under every policy: what it accepts
     has no behavior flag at all (a parameter read, a constant, IEEE arithmetic that cannot throw), and `CanDiscard` only tests
     for flags;
  3. an operand that is itself a `NaN` operation (`IsNaNOperation`) is kept: inert, it keeps the historical decision of step 4;
     otherwise its own fold was refused (§9.5). Testing it first spares the inert walk of step 4, which would descend every
     level of `NaN + (NaN * (… F()))`;
  4. inert arithmetic (`IsInertArithmetic`, such as `x ^ y`) keeps the historical decision, so that the S5 P16 reuse of the
     comparer's simplified forms (`EqualsKeepingSimplifiedForms`), which assumes that preparing an inert operand again builds the
     default's tree, stays valid;
  5. an operand that directly evaluates a `NaN` node the policy left unfolded is refused without analysis
     (`HoldsRefusedNaNFold`, §9.5);
  6. otherwise `t`, and `t` alone, is analyzed: `ExpressionBehaviorPermissions.CanDiscard(ExpressionBehaviorAnalysis.AnalyzeWithinOperation(t,
     ResourceLimits), Options)`, the internal entry that joins the running operation without validating `t` again (§8.2).

The fold drops one evaluation and does nothing else: it merges, duplicates and moves nothing, so `CanDiscard` is the only
permission involved, and the `NaN` constant returned is the operand's own (its payload and type are kept).

### 9.2 Newly admitted operands

With `F` an unannotated user method, `S` a `[Deterministic]` method, `i` an `int`, `o` an `object`; "kept" means the
`NaN` node stays as it is.

| Operand `t` of `NaN + t` | Default | Other policies |
|---|---|---|
| `x`, `x * y + 1` | `NaN` | `NaN` (whitelist) |
| `x ^ y` (inert) | kept | kept (historical decision, §9.1 step 4) |
| `Math.Sin(x)`, `Math.Abs(x ^ y)`, `(float)x` | kept | `NaN` |
| `Stopwatch.GetTimestamp()` converted | kept | `NaN` (nondeterministic, but dropping it is allowed, §8.3) |
| block with a local assignment, invoked lambda over total functions | kept | `NaN` |
| `(double)new[] { x }.Length` | kept | `NaN` with `AggressiveSimplification` and runtime exceptions not preserved |
| `(double)(10 / i)`, checked conversion | kept | `NaN` when arithmetic exceptions are not preserved |
| `(double)o` (unboxing) | kept | `NaN` when runtime exceptions are not preserved |
| `throw <constant>` | kept | `NaN` when user-code exceptions are not preserved |
| `throw new E()` | kept | kept (constructor: unknown code) |
| `S(x)` | kept | `NaN` under `TrustDeclarations` without user-code exception preservation |
| `F(x)`, `w = x`, `h.Value`, a custom operator, an extension node | kept | kept |

### 9.3 Guarantees kept under every policy

Only `float` and `double` and the four operators fold; a custom, lifted, nullable or checked operator and `Power` never do. No
side effect, unknown code, opaque node or custom reflection object is dropped; an exception disappears only with a dropped
evaluation whose category the policy does not preserve; an allocation only under aggressive simplification; nothing is added,
repeated or moved. The analysis never runs the analyzed tree, reads no member of an opaque node (it is classified by its class)
and none of a custom reflection object (§9.4); it joins the running operation under the instance's limits, so its visits count
in `MaxStructuralVisits` and its recursion in the stack guard. A disabled quote stays a strict boundary.

### 9.4 Reflection reads

On the same trees and policies (default, aggressive, trust, no exception preserved, permissive; exact and derived simplifiers;
nine `NaN` shapes around an impersonation of `Math.Sin` and around a recording extension node, including nested refusals and a
lambda body), PR #686 and C2b read **exactly the same members, in the same order**, with the same outcomes (180 sequences
compared): C2b introduces no reflection read. The reads that a non-default policy adds over the default are pre-existing, from
C1/C2: on `t / NaN` only, two more node type reads (`ReturnType` of the impersonating method, `Type` of the extension node),
because the audited zero/one rules rebuild the division; the other members read are the same (L-1 of the A-10 note).

### 9.5 Nested refusals

Without steps 3 and 5, a nesting of refused folds analyzes at every level the whole operand below it, that is the levels already
refused: `NaN + (NaN * (NaN + … F()))` added `n² + n` structural visits (65,792 at n = 256, on top of the 96,649 of the default),
and `NaN + S * (NaN + S * (… F()))`, linear under the default, became quadratic (+657,920 at n = 256). Steps 3 and 5 rely on
monotonicity: the behavior of an ordinary method-less IEEE operation is the union of its operands' flags, and `CanDiscard` only
tests the absence of flags, so an operand that is, or directly evaluates, a refused `NaN` node cannot be discarded either. A `NaN`
node still present, fully simplified and not inert has been through the policy path of this instance and was refused (or a
node it directly evaluates was, by induction). A `NaN` node rebuilt after its own preparation has not been through the fold:
the shortcut may then keep a fold the analysis would allow, a missed simplification, never an unsound one (the S5 campaigns under
the permissive policy, 1,000 seeds, give byte-identical results with and without the shortcut; the unit test `NestedRefusal_DecidesAsTheAnalysis`
checks the decision against the analysis on every family and policy). With it, both nestings cost the default's visits plus one
analysis of the bottom level (+2 and +20 structural visits at every depth).

### 9.6 Measurements

PR #686 (`30046b86`, "base") and C2b were built side by side and measured under strictly identical configurations: same trees,
same policies (the default, and the permissive policy `TrustDeclarations` + `AggressiveSimplification` + no exception preserved;
the aggressive policy gives the same counts as the permissive one on these families), one process per variant pinned to two
performance cores (affinity `0x14`, high priority). Visits are the engine's counters (`TransformVisits`, `StructuralVisits`) and
are deterministic; times are medians of a growth probe, indicative only. The families:

- A: `((x*y + 1)*y + 1)…`, Horner, no `NaN`;
- B: `NaN + Abs(NaN + Abs(… Sin(x)))`;
- C: `NaN + (NaN * (NaN + (… F(x))))`, nested refused folds;
- D: `NaN + S * (NaN + S * (… F(x)))`, with `S` a shared chain of 16 `Sin`/`Cos`;
- E: `NaN + { v = x; v = Sin(v) * 2; … ; v }`, a block of `n` statements.

**Historical anomalies (pre-existing on #686, outside C2b).** Family A grows as about n^3.8 under every policy, identically on
both builds (the power-combination probe of `MultiplicationOfEqualsElements`, finding S5A-15). Family B is exponential under the
default (`AdditionOfEqualsElements` and `FactorEqualityProbe` compare a constant other than 1 with the call at every level,
2^(n+2) − 4 comparer simplifications, finding S5A-14), identically on both builds. Family C is already quadratic in structural
visits under the default (the comparer probes of each level walk the levels below). Their correction (P19d of the S5 tracking)
is not part of C2b. P19d (2026-11-10) fixed A and B by retaining the comparison memo across the comparison sessions of one
operation ([ArchitectureC-Audit.md](ArchitectureC-Audit.md) §8.3): Horner at n = 64 takes 8,388 visits and is accepted by the
default limits, `constabs` grows quadratically. When both versions complete, the results are the same; the reduced work can let
an operation that the resource limits refused before complete now.

| A (no `NaN`) | n = 8 | 16 | 32 |
|---|---|---|---|
| transform visits, every policy, base = C2b | 1,176 | 6,004 | 30,188 |
| structural visits, every policy, base = C2b | 7,388 | 81,004 | 1,138,284 |
| time (ms), permissive, base / C2b | 0.85 / 0.85 | 6.7 / 6.6 | 72.8 / 72.2 |

| B | n = 4 | 8 | 12 | 16 |
|---|---|---|---|---|
| structural visits, default, base = C2b | 435 | 8,519 | 139,003 | 2,227,887 |
| structural visits, permissive, base | 435 | 8,519 | 139,003 | 2,227,887 |
| structural visits, permissive, C2b (the tree folds to `NaN`) | 55 | 103 | 151 | 199 |
| time (µs), permissive, base / C2b | 344 / 75 | 1,204 / 31 | 19,371 / 43 | 318,351 / 55 |

| C | n = 8 | 16 | 32 | 64 | 128 | 256 |
|---|---|---|---|---|---|---|
| structural visits, default, base = C2b | 53 | 289 | 1,337 | 5,737 | 23,753 | 96,649 |
| structural visits, permissive, base | 53 | 289 | 1,337 | 5,737 | 23,753 | 96,649 |
| structural visits, permissive, C2b | 55 | 291 | 1,339 | 5,739 | 23,755 | 96,651 |
| transform visits, every policy, base = C2b | 18 | 34 | 66 | 130 | 258 | 514 |
| allocated bytes, permissive, base / C2b | 12,472 / 12,528 | 24,792 / 24,848 | 49,432 / 49,488 | 98,712 / 98,768 | 197,272 / 197,328 | 394,392 / 394,448 |

**Overhead introduced by C2b.** On C, +2 structural visits and +56 bytes at every depth (one analysis of the bottom level), with
the same transform visits; on D, +20 structural visits and +56 bytes at every depth, against 398,610 visits at n = 256; on E, the
fold is newly allowed and costs one linear analysis (n + 2 structural visits, +568 bytes) while the result shrinks from 1,544
nodes to 1. A first version of the policy path tested `IsInertArithmetic` before recognizing a nested `NaN` operation: that walk
is not counted in the visits but descended every level of C, so C at n = 100 cost +26 % under the permissive policy
(BenchmarkDotNet); testing the `NaN` operation first (§9.1 step 3) removed it. No memo is needed.

BenchmarkDotNet 0.14.0 (in-process, 8 warmups, 20 iterations, memory diagnoser), three rounds in rotated order, base, an A/A
copy of the base binaries and C2b; the median of the round means:

| Case | A/A vs base | C2b vs base | Allocated, base → C2b |
|---|---|---|---|
| default, 13 cases (A64, B8, C100, D32, E64, `NaN + t`, …) | −13.6 % to +0.2 % | −11.9 % to +0.9 % | identical |
| permissive `NaN + x` (whitelist) | −0.3 % | +0.2 % | identical |
| permissive C100, D32 | −1.7 %, −5.4 % | +0.6 %, −5.7 % | +51 B |
| permissive A64 | −1.2 % | +1.1 % | identical |
| permissive `NaN + F(x)` (refused after analysis) | −0.9 % | +5.4 % (+81 ns) | +51 B |
| permissive `NaN + clock`, `NaN + (double)(10 / i)` (folded after analysis) | −1.0 %, −1.6 % | +7.7 %, +8.6 % (+121, +130 ns) | +51 B |
| permissive E64 | −2.8 % | +6.4 % | +573 B |
| permissive B8 | −3.5 % | −97.7 % (1.25 ms → 29 µs) | 1.2 MB → 34 KB |

The base rounds of this campaign were the slowest (the A/A spread is skewed negative): under the default every C2b case is
within the A/A spread, with identical allocations. Under the permissive policy the only cost is the analysis itself, about
80–130 ns and 51 bytes per analyzed operand, paid only where the whitelist refuses the operand.

### 9.7 Per-operation memo of the inert classification (studied, not kept)

Step 3 of §9.1 tests `IsInertArithmetic` on the operand at every level, and that walk is not counted in the visits. On a nesting
whose operand is inert arithmetic at every level, the harness family `nanpow`, `NaN + (NaN + (… x0) ^ 2) ^ 2`, every level walks
the whole operand again: the walk examines `2n² + n` nodes (136, 528, 2,080, 8,256 at n = 8, 16, 32, 64), a quadratic
term. A memo of the classification was implemented and measured on `ecfacda4`, then withdrawn; the patch is not kept in the
repository.

**What was built.** A table `Dictionary<Expression, bool>` keyed by reference identity (`ReferenceEqualityComparer.Instance`, never
`ExpressionComparer` nor the nodes' or constants' `Equals`), held by the thread's `ExpressionResourceBudget` session, created on
the first classification and dropped when the outermost operation exits. Only `IsInertArithmetic` was memoized, through a new
cached entry point used by `FoldNaNOperandWithPolicy` and `HoldsRefusedNaNFold`; the historical walk kept its callers. It stored
every intermediate node and the negative results. Every examined node consumed one structural visit (none on a table hit). A
node was stored only when its classification read no metadata that user code can supply: a node type that is not a runtime type
(`TypeDelegator`, L-2), a user `MethodInfo` (A10-B), or an operand whose `Type` is not stored (`IsLifted` reads `Left.Type`,
L-1) left its result uncached, never turned into `false`.

**Classification work, permissive policy** (nodes examined by the walk, base → memo; results, transform visits and the default
policy identical on all 94 measured rows):

| Family | n | base | memo | table entries | structural visits, base → memo |
|---|---|---|---|---|---|
| `nanpow` | 8 / 16 / 32 / 64 | 136 / 528 / 2,080 / 8,256 | 31 / 63 / 127 / 255 | 15 / 31 / 63 / 127 | 12,679,500 → 12,679,755 (n = 64) |
| `nanpow` with `Add` levels (M3) | 8 / 64 | 152 / 8,384 | 33 / 257 | 16 / 128 | 13,039,106 → 13,039,363 (n = 64) |
| shared DAG `NaN * (x_k * S)` (G) | 2 / 20 | 141 / 8,205 | 71 / 719 | 35 / 359 | 211,579 → 212,298 (n = 20) |
| `nanpow` over an opaque leaf (U) | 256 | 98,432 | 98,432 (65,536 uncacheable) | 0 | 394,752 → 493,184 |
| D (method-call left operand) | 256 | 1,532 | 1,532 (766 uncacheable) | 0 | 398,630 → 400,162 |
| A, B, C, E, K | all | 0 or 1 per tree | unchanged | — | +0 to +16 |

**Why it was withdrawn.** The quadratic term is real but negligible: at n = 64 the walk's 8,256 nodes sit next to 12.7 million
structural visits that every policy, the default included, spends in the comparer probes of `AdditionOfEqualsElements` (the
mechanism of S5A-14/S5A-15), and `nanpow` takes 907 ms under the default and the permissive policy alike. BenchmarkDotNet 0.14.0
(in-process, 8 warmups, 20 iterations, memory diagnoser, affinity `0x14`, high priority), three rounds in rotated order of the
base, an A/A copy of its binaries and the memo; the median of the round means:

| Case | A/A vs base | memo vs base | Allocated, base → memo |
|---|---|---|---|
| permissive `nanpow` 8 / 16 / 32 | +2.7 % / −0.8 % / +0.3 % | +2.4 % / −0.6 % / −0.8 % | +993 B / +2,079 B / +4,628 B |
| permissive M3 32, G10 | −1.5 %, −0.5 % | −0.3 %, −2.3 % | +4,628 B, +10,189 B |
| permissive `NaN + x ** y` (two-node operand) | +2.9 % | +5.1 % (+135 ns, stable over the three rounds) | +215 B (the table) |
| aggressive `NaN + x ** y` | +1.3 % | +6.5 % | +215 B |
| permissive U64, U256 (uncacheable) | −1.0 %, −1.4 % | +8.8 %, +8.9 % | +0, +113 B |
| permissive C100 / default C100 | +4.1 % / +2.1 % | +11.0 % / +10.8 % | identical (bimodal: base rounds 794–892 µs, memo 828–920 µs; the default path does not reach the memo) |
| default, other 8 cases | −1.0 % to +1.8 % | −1.1 % to +2.2 % | identical |
| permissive and aggressive, other 12 cases | −2.0 % to +3.1 % | −1.8 % to +3.0 % | identical, except aggressive `nanpow` 16 (+2,079 B) |

No case gains beyond the A/A spread. Small trees pay the table's allocation and a lookup per examined node, and the trust checks
plus the counted visits cost about 9 % on uncacheable trees. Following the decision rule of the study (keep only a net benefit
with no regression on small trees or memory), the memo is not shipped: `IsInertArithmetic` stays an uncounted, unmemoized walk.
The study is worth redoing after P19d, when the comparer probes no longer dominate these families; the harness family `nanpow`
stays for that purpose. **After P19d (2026-11-10):** `nanpow` takes 602 / 2,218 / 8,522 visits and 2.6 / 15.7 / 66 ms at
n = 16 / 32 / 64 (907 ms at 64 before), identically under the default and the permissive policy, so the walk's 8,256 nodes at
n = 64 are now of the same order as the whole simplification. Redoing the study is a separate decision; P19d does not ship the memo.

## 10. A rewrite that needs no permission: double negations (S5A-10)

`-(-t) -> t` (ordinary, non-lifted, unchecked negations only, `IsOrdinaryUnaryNegate` on both nodes) is performed by the
finalization of the `Negate` node and by the builder of every negation a rule creates, under **every** policy and outside the
effect gate, like the additive canonicalization that already absorbed the signs of its terms (`a + -(-f())` gave `a + f()`).
It consults no permission because it uses none: the two operators evaluate nothing but `t`, so `t` is still evaluated once, at
the same place, with the same value and exceptions; nothing is dropped, repeated, merged or moved, whatever `t` is (pure, reading
or writing state, throwing, allocating, unknown, declared deterministic). `CanDiscard`, `CanRepeat`, `CanMerge` and `CanMove` are
therefore not asked, the trust policy and the exception categories cannot change the result, and no policy cache changed. Checked,
lifted and user negations, and a conversion between the two negations, keep every node under every policy. Tests:
`ExpressionSimplifierDoubleNegationTests` (six policies, six operand families, call logs), proof in `SimplifierFlatten.md` §17.6.

## 11. Finalization of rebuilt forms (S5A-05) needs no new permission

The two corrections of `SimplifierFlatten.md` §18 stay inside the existing admissions. The finalization of an unfinished
reassociation (`CanonicalizeReassociation`) is the additive canonicalization of the rebuilt difference: it runs where the rule
ran, inside the effect gate, pins every term that is not inert, dispatches no rule and folds nothing to `NaN`. A difference
holding a `NaN` term is kept as built, so the policy-dependent `NaN` fold (§9) sees its operand where it saw it before, under
every policy. A product added twice becomes `2 * product` only inside the gate, on inert operands: the merge of two evaluations of
an inert product, the permission `AdditionOfEqualsElements` already used for its common factor. An observable `F()` keeps both
evaluations (`ExpressionSimplifierS5A05FinalizationTests`). No policy cache, audited rule list or permission changed.

## 12. Constant negations (S5A-05 PR B)

The fold of an ordinary negation of a numeric constant (`SimplifierFlatten.md` §19) evaluates nothing but a boxed constant of a
primitive type and cannot throw, so it needs no permission. It applies under every policy, outside the effect gate, like the
removal of a double negation (§10).

## 13. Additive sign normalization (audit)

The sign normalizations measured in `SimplifierFlatten.md` §20 need no permission: they rewrite inert terms only, with exact
identities, and evaluate nothing new. None of them is shipped. They are rejected for convergence (§20.3), not for semantics or
policies.

The partial normalization V1b + C1 measured in `SimplifierFlatten.md` §25 needs no permission either: it rewrites inert terms
only (pinned terms untouched), and C1 removes a negation and changes a constant, which evaluate nothing, so it may run outside the
effect gate under every policy. It is rejected for canonicity (the structure depends on the association), not for semantics or
policies; the engine is unchanged.

The K/N/F corrections of `SimplifierFlatten.md` §26 need no permission either. They rewrite inert terms only: the orientation of a
negated sum refuses a sum holding a term that is not inert or a `NaN` constant, and the canonicalization they reuse pins every
term that is not inert; the orientation of a factor negates a factor and a residue sum (exact for the admitted types, the
signed-zero latitude of every canonical `0 - t` apart); the finishing of a factored coefficient only canonicalizes atomic terms.
They evaluate nothing new, so they run identically under every policy (`ExpressionSimplifierFactoringSignSecurityTests` checks
the values, evaluation logs and exceptions under four policies).

The recognition of opposite sum factors (F3, `SimplifierFlatten.md` §27) needs no permission either: it relates inert terms only
(the pinned ones were split off), by type tests, raw hashes and raw structural equalities, refuses checked, lifted, decimal,
unsigned and custom arithmetic, every `NaN` and non-finite coefficient, and merges coefficients with the folding identical
monomials use. It evaluates nothing, so it runs identically under every policy (`ExpressionSimplifierOppositeFactorSecurityTests`).

## 14. Level and whole-chain factoring (C3c consistency)

The boundary finishing of `SimplifierFlatten.md` §21 needs no permission and no new admission: the result of a refused chain is
factored only when the factorable family admits it, whose terms are all inert under every policy, exactly as the next call
admitted it. A result holding a pinned term, an observable call or a non-finite constant is returned as is. Comparing coefficients
by magnitude rewrites `(-c)*t` as `-(c*t)` (exact in every type) on inert terms only. The coefficient of a binary factoring made of
two single terms is canonicalized inside the effect gate, where the factoring rule ran. The policy tests of the mission
(`ExpressionSimplifierFactoringConsistencyTests.ObservableCalls_KeepTheirEvaluations_UnderEveryPolicy`) keep every evaluation.

## 15. Suffixes of refused chains (M4)

The suffix finishing of `SimplifierFlatten.md` §22 needs no permission and no new admission either. The factored suffix is
admitted by the factorable family, whose terms are inert under every policy (parameters, finite constants, ordinary products, at
most one inert runtime call of the allow-list per term); the quotients, the calls that are not inert and every pinned term stay
outside it, and a pinned term, placed last by the canonicalization, ends the spine, so no suffix ever crosses it. The prefix is
prepared and run through the rules of its levels under the effect gate, as on the next call. The policy tests
(`ExpressionSimplifierRefusedSuffixFactoringTests.ObservableCalls_KeepTheirEvaluations_UnderEveryPolicy`) keep every evaluation and
its order under the default, aggressive, exception-free and trusting policies; an integral division by a parameter, which may
throw, is pinned and keeps its exception.

## 16. Binary factorings of refused chains (mission B)

The binary pair finishing of `SimplifierFlatten.md` §23 needs no permission and no new admission: it transforms again, with the
historical rules of the policy's own dispatcher and under the effect gate, a node the next call would have transformed, then the
levels above it. A term that is not inert is pinned by the canonicalization, so it never belongs to a group or to a pair the
rules may merge; an integral division by a parameter, which may throw, is pinned too and keeps its exception (`int.MinValue / -1`
included). The candidate holds runtime reflection objects only (S5 A-10), so `TrustDeclarations` and `Verified` see exactly the
nodes the default policy sees, and no impersonating declaration is trusted or rebuilt by the finishing. The comparer's own
simplifications are not finished, so the factors the rules see as equal are those of `master`. The policy tests
(`ExpressionSimplifierBinaryFactoringFinalizationTests.ObservableCalls_KeepTheirEvaluations_UnderEveryPolicy`) keep every
evaluation, its order, the values and the exceptions of `F()*x + F()*y`, `F()*x - F()*y`, `x/F() + y/F()`, `F()*(x+y)` and of
throwing calls inside shared factors, under the default, `Verified`, `TrustDeclarations`, aggressive and exception-free policies.

## 17. Multiplicative DAG resource bounds

The bounds of `SimplifierFlatten.md` §24 need no permission: they only decide, in fewer visits, whether a term belongs to the
factorable family, and count the factor collection against the structural budget. A shared product is never treated as one
evaluation (a compiled tree evaluates it once per occurrence): the calls of a term are counted once per occurrence, as before, and
a product whose occurrences multiply is refused by the family and left to the levels, which transform it occurrence by
occurrence under the effect gate of the policy. The provenance of a call is checked before any of its members is read (S5 A-10)
and the type tests come first (ETC R4), so `Verified` and `TrustDeclarations` see the nodes the default policy sees.

## 18. Mission NAN — the `NaN` fold has its own policy

The owner of the project validated three levels of `NaN` fold. They form a fourth axis of `ExpressionSimplifierOptions`, read by
the `NaN` fold alone. Implementation and measurements: [SimplifierFlatten.md](SimplifierFlatten.md) §28.

### 18.1 API

```csharp
public enum ExpressionNaNFoldingMode { Conservative = 0, Mathematical = 1, Aggressive = 2 }

public sealed record ExpressionSimplifierOptions
{
    // …
    public ExpressionNaNFoldingMode NaNFoldingMode { get; init; }   // Conservative; ArgumentOutOfRangeException otherwise
}
```

Immutable, validated by its `init` accessor (a `with` copy too), part of the record's equality and hash, frozen in the instance at
construction like the other axes. `UsesHistoricalAdmission` is computed on the options with `NaNFoldingMode` reset to
`Conservative`: an instance that only changes this axis keeps the historical admission of every other rule
(`NaNFoldingMode_DoesNotChangeOtherRuleAdmissions`). `AggressiveSimplification` keeps its contract; `CanDiscard` is unchanged.

```csharp
// Conservative (default): drops what the other axes let be discarded.
new ExpressionSimplifier().Simplify(NaN + Math.Sin(x));                    // NaN
new ExpressionSimplifier().Simplify(NaN + F(x));                           // NaN + F(x)

// Mathematical: also drops admissible deterministic functions that may throw.
new ExpressionSimplifier { Options = new() { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical } }
    .Simplify(NaN + Math.Round(x, digits));                                // NaN
new ExpressionSimplifier { Options = new() { NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical,
                                              TrustPolicy = ExpressionTrustPolicy.TrustDeclarations } }
    .Simplify(NaN + S(x));                                                 // NaN ([Deterministic] S, even if it throws)

// Aggressive: drops anything the NaN absorbs; F(x) no longer runs.
new ExpressionSimplifier { Options = new() { NaNFoldingMode = ExpressionNaNFoldingMode.Aggressive } }
    .Simplify(NaN + F(x));                                                 // NaN
```

### 18.2 Order of the decision (`CanAbsorbIntoNaN`)

1. Recognition (no permission involved): an ordinary, method-less, unchecked, non-lifted `double`/`float` `+ - * /` with a `NaN`
   operand (the constant, its negation, or a candidate operation of two constants one of which is `NaN`), or an ordinary sum or
   product holding a `NaN` constant term or factor, explicit or produced by the aggregation of constants. Never `Power`,
   remainders, comparisons, conversions, `Min`/`Max` or other functions, custom, lifted, nullable or checked operators.
2. `Aggressive`: the operand may be dropped. Nothing is analyzed.
3. A refusal this instance recorded in the running operation for the operand (or for a `NaN` node it directly evaluates) is
   final (§18.5).
4. The historical whitelist (constants, parameters, IEEE `+ - * /`, negations) accepts without analysis.
5. The ordinary permission: `CanDiscard(AnalyzeWithinOperation(t), Options)`.
6. `Mathematical`, when step 5 refused and the effective flags hold no side effect and no unknown code: the derogation walk
   (§18.4).
7. Otherwise the operand is kept and the refusal recorded.

The decision is asked before the rules of a prepared node (built-in type: `TryShortCircuitPrepared`, so that no rule distributes
the `NaN` into a node it does not finish), after them (a node the finalization keeps, the root, a prepared operand, a lambda body,
the flatten paths), and for each term or factor of a floating-point sum or product holding a `NaN` (the canonicalizations).

### 18.3 Matrix (other axes at their defaults; checked by evaluation in `ExpressionSimplifierNaNPolicyTests`)

| Other operand | Conservative | Mathematical | Aggressive |
|---|---|---|---|
| numeric constant, parameter | fold | fold | fold |
| inert arithmetic (`x ^ y` included) | fold | fold | fold |
| widening conversion, checked floating-point addition | fold | fold | fold |
| total trusted function (`Sin`, `Abs`, `Exp`, `Sqrt`) | fold | fold | fold |
| nondeterministic read without effect (clock) | fold | fold | fold |
| trusted partial function (`Math.Round(x, i)`) | refuse | fold | fold |
| `[Deterministic]` function, `TrustDeclarations` | refuse | fold | fold |
| `[Deterministic]` function, `Verified` | refuse | refuse | fold |
| unknown function, unknown getter, delegate invocation | refuse | refuse | fold |
| assignment, call with an observable effect | refuse | refuse | fold |
| observable or unknown argument of a pure function | refuse | refuse | fold |
| argument raising a preserved exception (`S((double)(10 / i))`) | refuse | refuse | fold |
| possibly null receiver of a deterministic method (runtime preserved) | refuse | refuse | fold |
| allocation (array, boxed result) | refuse | refuse (fold with `AggressiveSimplification` and the exception lifted) | fold |
| throw, integral division, checked narrowing conversion | refuse | refuse | fold |
| opaque extension node | refuse | refuse | fold (never read nor reduced) |

The other axes keep their effect under `Conservative` and `Mathematical`: `ExceptionPreservation` without `Arithmetic` folds the
integral division, `AggressiveSimplification` lifts allocations, `TrustDeclarations` makes declarations facts. `Mathematical`
overrides `ExceptionPreservation` for the exceptions of the called member only; `Aggressive` overrides every axis for the absorbed
operand.

### 18.4 The mathematical derogation

An aggregated classification cannot tell whether the exception of `S((double)(10 / i))` comes from `S` or from its argument. The
walk (`CanDiscardMathematically`) classifies the call structure node by node with the classifications the analysis itself uses
(`ExpressionMethodBehaviors.Classify`, `ExpressionBehaviorRules.IntrinsicBinary`/`IntrinsicUnary`): a call, an operator method or a
conversion method is admitted when its own classification is discardable, or when it is an admissible deterministic function
(under the trust policy: no side effect, no unknown code, no nondeterminism, no allocation unless `AggressiveSimplification`;
exceptions of any category lifted). Its receiver and arguments are walked the same way; an intrinsic operator keeps its own
exceptions (an integral division is never derogated); a possibly null receiver keeps its runtime exception unless the category is
not preserved; any other node family (member read, block, lambda, conditional…) needs the ordinary permission for its whole
subtree. Each node is visited once and charged to the structural budget; no function is executed to check it; the provenance check
of A-10 applies (an impersonating method is unknown code). Review P1.1/P1.3: a method-bearing node keeps what its
site does besides calling the method, under the ordinary permission (`ExpressionBehaviorRules.UnaryMethodSite`/`BinaryMethodSite`,
shared with the analysis): the unwrapping of a nullable operand by a lifted conversion not lifted to null (`(double)m`, `m` of type
`S?`) is a runtime exception of the site, never derogated, and a user short-circuit (`AndAlso`/`OrElse` over a user `&`/`|`, which
also calls `op_False`/`op_True`) is unknown code. The walk is a short dispatch over named handlers
(`CanDiscardMethodCallMathematically`, `CanDiscardBinaryMathematically`, `CanDiscardUnaryMathematically`), each stating the
obligations of its node family.

Determinism alone is not enough: a `[Deterministic]` function next to an assignment of the same block is kept. In a flat sum each
term is asked on its own, so `NaN + (S(x) + (w = x))` gives `NaN + (w = x)` under `Mathematical`.

### 18.5 Records of refusals

C2b assumed that a `NaN` node still present had been refused (`HoldsRefusedNaNFold`). A node a rule rebuilds after its own
preparation contradicts it (gen#3391). A refusal is now recorded in the operation's metadata table (`ExpressionMetadataTable`, a dictionary of its own created by the first refusal, so that an operation without one allocates nothing more), owned by the deciding instance: the same node under the same policy is refused in constant time for the
rest of the public call, a node without a record is analyzed, and no other instance (the comparer's included) reads it. The
monotonicity argument of §9.5 still makes a recorded refusal final for any operand that evaluates the node. The records live as long
as the resource session of the public operation and are released with it. Review P2.3: a record is keyed by the pair
(node, instance), so another instance (the comparer's simplifier, the only other one in an operation; a nested public operation starts
with an empty table) neither reads nor overwrites it, and it is read and written only when the decision is about the node's own
operands (a finalization handed other prepared operands decides without records). Review P2.2: the whitelist fast path visits at most
64 nodes (`EliminableWhitelistVisits`), then the charged analysis decides, so the uncharged work per decision is constant whatever the
sharing of the operand.

### 18.6 Guarantees under every mode

The modes relax what runs when the simplified tree runs, never the safety of the engine while it simplifies: no user code is run
to decide, no member of an opaque node or of a custom reflection object is read beyond what the conservative mode reads, the
input is validated and the visit and stack budgets apply, a dropped operand's control flow cannot break compilation (a label
inside an operand cannot be the target of a jump from outside it). The comparer (`ExpressionComparer.Default`) always simplifies
with the default policy: `NaN + F(x)` never equals `NaN` for it, whatever instance ran before. The `effects` campaign under a
non-conservative mode accepts a difference only when the simplified evaluation returns `NaN` without exception and its evaluation
log is a subsequence of the source's (`nan-absorbed`).

