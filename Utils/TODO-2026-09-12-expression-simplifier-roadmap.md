# Expression simplifier roadmap

## Status reconciliation — 2026-11-17, checked on 2026-12-26

- [x] S1–S4, ETC R0–R4, S-06, S5 P1–P17, P18 A/B/C, P19d, Flatten and C3a–C3d, missions M1, M2, M2b, M3 and M4: merged in `master`.
- [x] O0, correctness audit of `ExpressionOptimiser` (#718).
- [ ] O1–O5, benchmark-driven optimizer: not started.
- [ ] C2, declarative additive pair rules: design only (`docs/expressions/SimplifierFlatten.md` §46.3).

This section is the **current planning summary**; dated implementation notes below remain historical records and must not be read as a fresh backlog.

| Scope | Status on the inspected default branch | Evidence / remaining decision |
| --- | --- | --- |
| S1–S4 | **Completed** | Structural equality and hashing, reconstruction fidelity, symbolic safety contract and canonical keys; ETC later extended the supported families. |
| ETC R0, R1a, R1a-Security, R1b, R1c, R2, R3, R4, closure | **Completed for the ETC engine** | See the ETC roadmap and PRs #669–#678, #675–#677. Parser hardening S-06 is **not** part of that closure. |
| Parser hardening S-06 (ETC-16, ETC-18) | **ETC-16 resolved, ETC-18 bounded (PR #710, merged)** | `Utils.Parser` per-operation `ParserResourceLimits`, stack guards, controlled `ParserResourceLimitException`; allocation constant reduced about 38 % but still about 21 KB per parsed character. `docs/parser/ParserResourceSafety.md`, `Utils.Parser/ROADMAP.md` Phase 9. |
| S5 P1–P17 | **Completed / experiments explicitly rejected where documented** | Includes P16 and P17; do not re-open rejected performance experiments without new evidence. |
| P18 Architecture A, A-10, B, C1/C2/C2b | **Implemented** | PRs #681–#687; default-policy compatibility constraints remain binding. |
| P19d comparer memo | **Implemented; follow-up experiment rejected** | PRs #688–#690 and the regression tests; do not count as an unstarted PR. |
| Flatten infrastructure, batch additive processing, C3a–C3d | **Completed (merged)** | PRs #691–#703 (#695 is not a pull request), all in the history of `master`. |
| Two subsequent trigonometric/division-chain fixes | **Merged** | PR #705 (`ed3ea136`): S5A-01 trigonometric NRE and linear quotient chains, with S5, differential corpora and BDN validation (`docs/expressions/SimplifierFlatten.md` §15). |
| Grouped quotient chains (`subdivR`, `subdivB`, mixed signs, distinct denominators, `float`) | **Fixed for the restricted family** (2026-11-18, branch `fix/expression-grouped-quotient-chains`) | `IsGroupedLinearQuotientChain` + one canonicalization, first-pass structure identical to the historical result; see `docs/expressions/SimplifierFlatten.md` §16 for the admitted family and the chains that keep the level by level cost. |
| Remaining simplifier issues | **Superseded** by the consolidated status of the deep audit (§11b and "Status after the consolidation") | Historical list: grouped quotient chains outside the restricted family of §16 (repeated or shared terms, two constants, other quotient shapes, integral/decimal); S5A-05/06/09/10 convergence (S5A-04 exception timing fixed on 2026-11-18, see "S5A-04 — deferred arithmetic exceptions" below), residual domain/determinism entries. Avoid assuming a finding is unresolved solely because the original audit used future tense. |
| Execution optimizer O0–O5 | **O0 completed (PR #718, merged)**; O1–O5 open | The effect/operator/exception correctness review (A10-C) is recorded in `docs/expressions/ExpressionOptimiser.md`; compiled-runtime benchmarks (O1) and benchmark-driven lowering (O2–O5) remain a separate stream. |

**Closure accounting.** Do not count ETC R1–R4, P18 A/B, C1–C3, P19d or Flatten infrastructure as new PRs without revalidating an actual missing requirement. Audit remaining work by concrete reproducible gaps; count the optimizer separately. The previously suggested 6–9 PR total was a provisional estimate, **not** a verified remaining-PR count.

**Verification gate before closing a row:** verify merge status on the target branch, tests (Unit/Security/Functional and ETC where applicable), effect/provenance invariants, differential S5 outputs, and measured complexity. The unmerged local trig/division branch is not in the inspected default branch.


Audit date: 2026-09-15  
Current audit baseline: `master` at `8d9521549696095b9880db26c68def7b3a86900a` after PR #594.  
Original roadmap baseline: `0897872cfb9cd0906fabaf28a260e7f28f1e995c` after PR #589.

This roadmap deliberately uses stable stage identifiers (`S1`, `S2`, ...) instead of pull-request numbers. Other work may be interleaved between these stages, so the GitHub PR number that implements a stage is not part of the roadmap contract.

## Architectural boundary

There are two distinct concerns and they should remain separate.

### Simplifier — current focus

The simplifier should produce a mathematically meaningful, deterministic, compact and robust symbolic expression tree. Its primary concerns are:

- correctness of symbolic rewrites;
- deterministic/canonical representation;
- strong structural comparison foundations;
- robust behavior across supported expression shapes and numeric types;
- predictable failure/unsupported-case behavior;
- reasonable construction cost, but only after correctness and robustness.

The simplifier is **not** responsible for choosing the fastest possible machine-level form for the compiled delegate. For example, a compact symbolic power such as `x^2` may be a perfectly reasonable simplifier output even if an execution optimizer later lowers it back to `x*x`.

### Optimizer — separate workstream

The repository already contains the public `Utils.Expressions.ExpressionOptimiser`. The future `O*` stages below therefore describe correctness hardening and benchmark-driven evolution of that existing execution-oriented pass, not an invitation to mix runtime optimization logic into `ExpressionSimplifier`.

An execution optimizer should transform an already-simplified expression into a form chosen primarily for `Expression.Compile()` runtime performance. Its first-order metric is repeated execution time of the compiled delegate; construction and compile time come after that unless they enable the runtime improvement.

Possible optimizer responsibilities include:

- strength reduction such as `Pow(x, 2)` to `x * x` when measured faster;
- Horner-form polynomial evaluation;
- common-subexpression elimination where semantics permit it;
- reducing repeated function calls;
- reassociation or factorization chosen from runtime benchmark evidence;
- other lowering decisions driven by generated/executed code rather than symbolic compactness.

The intended pipeline is therefore:

```text
source expression
    -> simplifier
    -> stable symbolic/canonical form
    -> execution optimizer
    -> Expression.Compile()
    -> hot repeated execution
```

Do not automatically run the simplifier again after the execution optimizer unless that interaction has been explicitly designed: the simplifier could otherwise reconstruct a symbolic form that the optimizer intentionally lowered for execution speed.

## Simplifier stages

### S1 — Harden `ExpressionComparer`

Priority: highest.

`ExpressionComparer` is used by simplification rules to decide whether operands, factors, function arguments or sub-expressions are equivalent before applying algebraic rewrites. It must therefore be a trustworthy foundation rather than merely a convenient test comparer.

Known audit concerns to characterize and address:

- unary comparison currently compares only operands and ignores important metadata such as result `Type`, `Method`, `IsLifted` and `IsLiftedToNull`;
- binary comparison checks `NodeType` and operands but ignores metadata including result `Type`, operator `Method`, lifting state and lambda `Conversion` for coalescing nodes;
- `MemberExpression` comparison passes `yParams` for the left expression context instead of `xParams`;
- parameter matching uses parameter names, which is ambiguous when distinct `ParameterExpression` instances share a name;
- lambda alpha-equivalence and nested parameter scopes need an explicit, reference/scope-aware mapping rather than name lookup;
- `GetHashCode` is based on `Simplify(obj).ToString()` and may not satisfy the `Equals => same hash code` contract for expressions considered alpha-equivalent by `Equals`;
- nullable expression inputs and unsupported expression node kinds need explicit characterization;
- comparer recursion must remain safe when it is invoked from inside simplifier rules that themselves simplify expressions.

The work should begin with baseline characterization tests before changing behavior. Correctness takes precedence over allocation or construction speed in this stage.

#### S1 progress (2026-09-13)

Implemented by this PR (`Utils/Expressions/ExpressionComparer.cs`, `UtilsTest/Mathematics/Expressions/ExpressionComparerTests.cs`, `UtilsTest/Mathematics/Expressions/ExpressionSimplifierComparerRegressionTests.cs`):

- null/reflexivity contract: `Equals(null, null)` is `true`, exactly one `null` is `false`, and a top-level `ReferenceEquals` check (before simplification) makes every expression reflexive, including node kinds the comparer does not structurally understand;
- scope-aware, binding-position-based parameter equality for lambda alpha-equivalence, replacing `ParameterExpression.Name` lookup; nested captures remain visible while comparing an inner lambda's body; same-named-but-distinct parameters and swapped-position reuse of the same `ParameterExpression` instance are both handled correctly;
- lambda `TailCall` participates in equality at the root level (captured before simplification, since `ExpressionTransformer.PrepareLambda` did not preserve it through a rebuild at that point in the work);
- unary/binary node metadata (`Method`, `IsLifted`, `IsLiftedToNull`, and `Type` via a blanket check) now participates in equality, closing a false-positive path where two `BinaryExpression` nodes built from different custom operator `Method`s but the same operands were reported equal;
- `MethodCallExpression.Object` (the receiver) and `MemberExpression.Expression` are now compared structurally/scope-aware instead of by reference or with the previous parameter-array swap bug;
- nonnumeric constant equality is null-safe and requires matching `Type`; native numeric constant equality (`Types.Number` domain only) is now based on an exact rational/NaN/infinity key derived from each type's bit representation, so it is reflexive/symmetric/transitive and never throws (the previous `Convert.ChangeType` pairwise algorithm could throw `OverflowException`, e.g. comparing `-1L` against `ulong.MaxValue`);
- `GetHashCode` is now structural (mirrors `Equals`, using the same scope-relative parameter hashing and exact numeric key) instead of `Simplify(obj).ToString().GetHashCode()`, so alpha-equivalent lambdas and exact cross-type numeric constants now satisfy the `Equals` &#8658; equal-hash contract (verified with `HashSet<Expression>` lookups too);
- a mandatory end-to-end regression proves the old `Method`-blind binary comparison could let `sin(x) / cos(x) -> tan(x)` fire across two operands built from different custom operator methods; the hardened comparer blocks it while leaving the ordinary built-in trigonometric/power identity matrix unchanged.

Remaining S1 work as of 2026-09-13 (addressed below on 2026-09-14, except the last item):

- ~~`ExpressionTransformer.CopyUnaryExpression` does not preserve an original custom unary operator `Method` through simplification~~ - fixed, see the 2026-09-14 entry below;
- ~~a `TailCall` (or other lossy metadata) difference on a lambda *nested inside* a compared body is not recoverable~~ - fixed for `Type`/`TailCall`/`Name` at every nesting depth, see below;
- broader `Expression` node-family coverage (`Conditional`, `New`, `Block`, etc.) remains conservatively "unequal for distinct instances", as intended - see "Do not broaden node-family support" guidance for this stage. This is an optional/conservative follow-up, not a correctness bug: the comparer never claims false equality for these kinds, it is simply silent (returns `false`) on them. Since 2026-10-27 this follow-up, and the traversal/reconstruction defects found while auditing it, are tracked by the ETC roadmap: `Utils/TODO-2026-10-27-etc-expression-tree-coverage-roadmap.md`.

#### S1 progress (2026-09-14) — reconstruction fidelity

`ExpressionComparer` (2026-09-13) still received already-damaged trees from `ExpressionSimplifier.Simplify`, because the exact built-in simplifier inherited two lossy reconstruction behaviors from the generic public `ExpressionTransformer`:

- `PrepareUnary`'s historical reconstruction (`CopyUnaryExpression`) rebuilds each unary family through its narrow factory (`Expression.Negate(operand)`, `Expression.Throw(operand)`, ...), silently dropping an explicit `UnaryExpression.Method` and a typed `Throw`'s declared result `Type` - not just a comparer problem: `new ExpressionSimplifier().Simplify(Expression.Negate(x, customMethod))` changed the expression's actual execution semantics whenever `customMethod` was not ordinary arithmetic negation;
- `PrepareLambda`'s historical reconstruction rebuilds via the type-inferring `Expression.Lambda(body, parameters)` overload, which cannot preserve a custom delegate `Type`, `TailCall`, or `Name` - and does this at *every* nesting depth, not just the root PR #590 could patch around from the comparer side.

Fixed by introducing two narrowly-scoped `internal virtual` reconstruction hooks on `ExpressionTransformer` (`RebuildUnaryExpression`, `RebuildLambdaExpression`), wired into `PrepareUnary`/`PrepareLambda` in place of the old direct calls. `internal`, not `protected`, so this is not a new extensibility contract for third-party subclasses in other assemblies. The base implementation of each hook reproduces the exact historical behavior unchanged (`CopyUnaryExpression` / `Expression.Lambda(body, parameters)`), so every existing `ExpressionTransformer` characterization test (`ExpressionTransformerUnaryLazyParametersTests` et al.) keeps passing unmodified, and any *derived* `ExpressionSimplifier` subclass keeps the historical, metadata-dropping behavior too.

Only the exact built-in `new ExpressionSimplifier()` runtime type overrides both hooks, guarded by `GetType() == typeof(ExpressionSimplifier)` (the same pattern `FinalizeExpression` already used):

- unary reconstruction uses `Expression.MakeUnary(expression.NodeType, operand, expression.Type, expression.Method)`, which - verified empirically across all 22 historical `CopyUnaryExpression` node families, including a typed `Throw` and a null-operand `Rethrow` - preserves `Method`, `Type`, and lifting flags in one uniform call, no per-family switch needed;
- lambda reconstruction uses `Expression.Lambda(expression.Type, body, expression.Name, expression.TailCall, parameters)`, preserving all three at every recursion depth since the same simplifier instance drives every nested `PrepareLambda` call;
- `ExpressionSimplifier.PrepareExpression` also gained a `null`-input short-circuit (again gated to the exact type) fixing a `NullReferenceException` that `Simplify(Expression.Rethrow())` threw before reconstruction ever ran, for the same historical reason (`Transform(null)` dereferences a null `context.Expression`).

`ExpressionComparer` was not changed in this PR; it now simply receives metadata-faithful trees when comparing output from the exact built-in simplifier, closing the remaining custom-unary-method and nested-lambda-metadata false positives characterized in `UtilsTest/Mathematics/Expressions/ExpressionSimplifierReconstructionFidelityTests.cs`.

**This PR does not claim custom/user-defined arithmetic operators are now fully safe for symbolic algebra** - reconstruction fidelity means a custom operator's metadata *survives* simplification, not that every algebraic rule already checks for it before rewriting. See the S3 findings below.

### S2 — Audit unreachable / dead simplification rules

Audit every transformation rule against the dispatch plan and identify rules that cannot be reached because of missing or incompatible method-level `ExpressionSignatureAttribute` metadata.

Known candidate from the 2026-09-12 audit:

- `ExpressionSimplifier.INumber.Logarithm10SimplificationAddNumber` appears to lack a method-level `[ExpressionSignature(ExpressionType.Add)]`, unlike neighboring logarithm rules, and therefore appears excluded from `ExpressionTransformer.BuildPlan`.

For every candidate, add a behavior test that fails before the fix and passes afterward. Keep each fix narrow and avoid mixing unrelated rule semantics.

#### S2 progress (2026-09-15) — production rule reachability audit complete

Audited all 66 production transformation rules declared by `ExpressionSimplifier` across
`ExpressionSimplifier.cs`, `ExpressionSimplifier.Math.cs`, and `ExpressionSimplifier.INumber.cs` against
`ExpressionTransformer.BuildPlan`, including each method-level signature and node bucket, positional
parameter shape, parameter-level constraint, same-name overload exposure, neighboring-rule metadata,
and end-to-end test coverage. No dispatcher defect was found and `BuildPlan` was not changed.

The audit confirmed two reachability defects and one rule-shape/executability hazard in the four intended
unary logarithm-combination rules:

- `Logarithm10SimplificationAddNumber` had parameter constraints but no method-level `Add` signature, so
  it was absent from the dispatch plan. It now has `[ExpressionSignature(ExpressionType.Add)]`.
- `Logarithm10SimplificationSubstractNumber` was registered in the `Subtract` bucket but constrained both
  operands to `Math.Log10`, while the active call conversion and the other three combination rules use
  concrete methods declared by `double`. Both constraints now consistently target `double.Log10`.
- `ExpressionCallSignatureAttribute` intentionally matches only declaring type and method name, so the
  natural-log rules also accepted `double.Log(value, base)` and silently ignored each base. All four rules
  now require two calls to the exact same concrete unary method and conservatively return `null` for any
  other shape. Combined results preserve that concrete method rather than emitting a static-abstract
  interface `MethodInfo`, making the simplified lambdas directly compilable and executable.

Dedicated end-to-end tests now simplify, structurally inspect, compile, and execute natural-log and
base-10 addition/subtraction over positive finite values. Negative controls prove that different-base and
same-base two-argument `Log` calls keep both base arguments and their source semantics. A reflection-based
test also prevents any future method with parameter-level signature constraints from silently lacking the
method-level signature required for plan registration. Direct-input characterization confirmed that the
active simplifier representation is the `double.*` method family; direct `Math.Log` and `Math.Log10` calls
remain preserved and are not broadened into new combination behavior.

No other unreachable or parameter-incompatible production transformation rule was found. S2 is complete.
S3 remains open: logarithm domains, IEEE-754 details, evaluation assumptions and custom-operator algebra
policy are deliberately unchanged and continue to be tracked below.

### S3 — Formalize and enforce the symbolic-equivalence contract

Priority: highest remaining simplifier correctness stage.

The simplifier is intended to implement **symbolic algebra**, not strict bit-for-bit CLR execution
preservation. That distinction must now become an explicit contract and, importantly, rules that are not
valid even under the chosen symbolic model must be blocked rather than justified by that contract.

The contract must distinguish at least:

- exact CLR/operator semantics versus symbolic mathematical identities;
- floating-point/decimal rounding and reassociation differences;
- `NaN`, infinities, signed zero, overflow and exception-timing differences;
- the mathematical domain/preconditions of identities such as logarithm combination and powers;
- pure/referentially-transparent symbolic sub-expressions versus expressions with observable side effects;
- predefined numeric operators versus explicit custom/user-defined operator `Method`s;
- ordinary non-lifted arithmetic versus lifted nullable operators;
- ring-like arithmetic versus identities that require field-style division.

Comments such as "preserving semantics" must be tightened where they currently overstate the guarantee.
The contract should say explicitly whether equivalence is claimed only on the common mathematical domain
where an identity's preconditions hold. The existing logarithm rules are intentional functionality and
must remain available for the supported positive-domain use cases; S3 must not silently delete them merely
because the simplifier has no general domain solver.

#### S3 audit (2026-09-15) — operator safety is broader than the known `Negate` gap

Reconstruction fidelity from S1 preserves custom operator metadata, but many algebraic rules still consume
nodes solely from their `NodeType` and therefore treat an explicit custom method as ordinary arithmetic.
The previously known unary cases remain affected:

- `AdditionWithNegate`
- `SubstractionWithNegate`
- `MultiplicationWithNegate`
- `DivisionWithNegate`
- `NegateWithSubstraction`
- `CollectAdditiveTerms`

The same class of defect also exists for binary rules. Representative affected families include:

- zero/one identities (`AdditionWithZero`, `SubstractionWithZero`, `MultiplicationWithZeroOrOne`,
  `DivideWithZeroOrOne`, `DivideWithZero`, `PowerOfZeroOrOne`, `PowerByZeroOrOne`);
- constant folding (`AdditionOfConstants`, `SubstractionOfConstants`, `MultiplicationOfConstants`,
  `DivisionOfConstants`, `PowerOfConstants`);
- factoring/reassociation (`AdditionOfEqualsElements`, `SubstractionOfEqualsElements`, the
  `Multiplication`/`MultiplicationOfEqualsElements` overloads and `DivisionOfDivision`);
- logarithmic and trigonometric identities in `ExpressionSimplifier.INumber.cs`, whose outer `Add`,
  `Subtract`, `Multiply` or `Divide` node can itself carry an explicit custom operator method.

For ordinary predefined numeric `Add`/`Subtract`/`Multiply`/`Divide`, expression-tree `Method` is normally
`null`; an explicitly supplied/user-defined implementation is observable through `BinaryExpression.Method`.
`ExpressionType.Power` needs separate treatment because the ordinary `double` power node itself has a
concrete implementing method. S3 should centralize the decision instead of scattering ad-hoc checks and
must preserve the normal `double` power path while rejecting an explicitly different custom power method.

`ExpressionComparer` amplifies this problem because both `Equals` and `GetHashCode` simplify before their
structural comparison/hash pass. If an unsafe algebraic rule first erases or consumes a custom operator,
the comparer can again report a false symbolic equivalence even though its structural core correctly
compares `Method` metadata. Regression coverage therefore needs both direct `Simplify -> Compile -> Execute`
tests and comparer-level tests.

#### S3 audit (2026-09-15) — nested custom operators can be erased by canonicalization

`CanCanonicalizeCommutativeBinary` protects only the root node. Once canonicalization starts,
`CollectAdditiveTerms` recursively flattens every `Add`/`Subtract` node and every `Negate` based only on
`NodeType`, and `CollectMultiplicativeFactors` does the same for every nested `Multiply`. The rebuild then
uses ordinary `Expression.Add`, `Expression.Subtract` and `Expression.Multiply` factories.

Therefore an ordinary outer arithmetic node can contain an inner custom `Add`, `Subtract`, `Multiply` or
`Negate` whose `Method` is preserved by S1 but then lost during flattening. Nested nodes must only be
flattened when they satisfy the same built-in/symbolic-safety predicate as the root; otherwise they must
remain atomic terms/factors.

Required regression direction:

- ordinary `Add(customAdd(x, y), z)` must retain the custom inner addition as one term;
- ordinary `Add(customSubtract(x, y), z)` must retain the custom inner subtraction as one term;
- ordinary `Multiply(customMultiply(x, y), z)` must retain the custom inner multiplication as one factor;
- additive canonicalization containing a custom `Negate` must retain that unary node rather than flipping
  its sign as if it were ordinary negation.

Each test must compare compiled source and simplified delegates using custom methods whose behavior is
observably different from the corresponding built-in operator.

#### S3 audit (2026-09-15) — integer nested-division identities are not generally valid

At least the denominator-division rewrites are invalid for integer arithmetic because integer division
truncates toward zero:

```text
x / (y / z)       -> (x * z) / y
(x / y) / (z / w) -> (x * w) / (y * z)
```

For example, with integers `8 / (3 / 2)` evaluates to `8`, while `(8 * 2) / 3` evaluates to `5`.
These rules must not be applied merely because the node type is `Divide`. A conservative S3 fix may reject
all `DivisionOfDivision` reassociation for integer result types rather than trying to preserve the subset
that happens to be valid under truncating arithmetic. Floating/decimal reassociation remains subject to
the documented symbolic (not bit-for-bit CLR) contract.

#### S3 audit (2026-09-15) — lifted nullable arithmetic requires an explicit policy

`ConstantNumericAttribute` matches numeric constant values, while several zero/one rules do not first
require the binary result type to be one of the non-nullable `Types.Number` entries. Lifted arithmetic can
therefore reach algebraic identities that collapse a nullable result to a non-null symbolic constant. In
particular, `x * 0 -> 0` is not valid for `int? x` when `x` is `null`: lifted arithmetic produces `null`.

S3 should conservatively reject lifted (`IsLifted`/`IsLiftedToNull`) arithmetic from identities unless a
rule is explicitly proven nullable-safe. Add end-to-end nullable tests rather than relying only on metadata
checks.

#### S3 audit (2026-09-15) — symbolic rewriting assumes purity and can change evaluation count/order

Several existing transformations are mathematically valid for pure expressions but not execution-equivalent
for arbitrary expression trees with side effects:

- `x * 0 -> 0` can remove evaluation of `x`;
- `x + (-x) -> 0`, factoring and cancellation can remove repeated evaluations;
- additive/multiplicative canonical ordering can reorder method calls/member accesses;
- `InvokeExpression` performs beta-reduction by substituting invocation arguments directly into the lambda
  body, so an argument used zero or multiple times can be dropped or evaluated multiple times.

A general side-effect/purity analyser is **not** required as part of S3 unless separately justified. The
symbolic contract should instead state clearly that algebraic simplification assumes referentially
transparent symbolic operands. Do not claim execution-order/side-effect preservation for impure trees.
If a production rule already has a cheap, local way to preserve evaluation count without complicating the
symbolic tree, it may be considered separately, but do not turn S3 into an execution optimizer.

#### S3 audit (2026-09-15) — IEEE-754 and mathematical-domain behavior must be explicit

Existing identities deliberately differ from exact CLR evaluation in edge cases. Examples include
reassociation/reordering, `x * 0 -> 0`, cancellation with `NaN`/infinities, signed-zero differences,
logarithm combination and power identities. These are not all production bugs if the documented contract
is symbolic algebra rather than exact execution preservation.

Domain-sensitive rules must state their assumptions. In particular:

- `Log(x) + Log(y) -> Log(x * y)` and the subtraction/Log10 variants assume the logarithm arguments lie
  in the supported positive real domain;
- power rules such as `0^x -> 0`, `x^a * x^b -> x^(a+b)` and reciprocal-power rewrites have exponent/base
  preconditions that are not represented by the current expression tree;
- trigonometric quotient/product identities are symbolic identities on their common mathematical domain,
  not promises of identical libm rounding or identical behavior at poles/undefined points.

S3 should characterize these boundaries with tests and documentation without disabling the intended
positive finite logarithm behavior restored in S2.

#### S3 implementation direction

Prefer small centralized safety predicates over one-off guards in every rule. The implementation should
make it difficult for a future rule to forget operator metadata again. Candidate responsibilities include:

- a helper deciding whether a `UnaryExpression` is ordinary built-in numeric negation and non-lifted;
- a helper deciding whether a `BinaryExpression` is an ordinary supported built-in arithmetic operation,
  with explicit handling for `Power` because its normal `double` implementation has a non-null method;
- a narrower helper for identities requiring field-style division rather than ring/integer arithmetic;
- collectors that flatten only nodes accepted by those helpers and otherwise treat the node as atomic.

Do **not** change `ExpressionTransformer.BuildPlan`, `ExpressionCallSignatureAttribute`, S4 canonical-key
identity, or `ExpressionOptimiser` in the S3 simplifier PR. Preserve the historical behavior of external
`ExpressionSimplifier` subclasses unless a production correctness fix necessarily applies through their
existing protected rule surface and is covered explicitly by compatibility tests.

Minimum S3 test matrix:

1. custom root `Add`, `Subtract`, `Multiply`, `Divide`, `Power` and `Negate` nodes are not consumed by
   built-in algebraic identities;
2. nested custom `Add`/`Subtract`/`Multiply`/`Negate` survive additive/multiplicative canonicalization with
   their exact `Method` and runtime behavior;
3. custom outer operators around logarithmic/trigonometric operands do not trigger the built-in identities;
4. `ExpressionComparer` does not regain false equivalence through pre-comparison simplification of a
   custom operator expression;
5. integer nested-division counterexamples remain execution-equivalent after simplification and are not
   rewritten through field identities;
6. lifted nullable cases such as `int? x * 0` preserve `null` behavior;
7. ordinary built-in numeric positive controls continue to simplify (`x + 0`, `x * 1`, canonical ordering,
   factoring, natural-log/Log10 combination, trigonometric identities);
8. logarithm tests stay on positive finite values so S3 operator safety does not accidentally become a
   domain-policy rewrite;
9. every changed `Utils` behavior is exercised through public `new ExpressionSimplifier().Simplify(...)`,
   and semantic regressions compile and execute both source and simplified lambdas.

S3 is complete only when the contract is documented, unsafe custom/lifted/integer-field rewrites are
blocked, the canonical collectors preserve unsafe nested nodes atomically, and the ordinary symbolic
simplification matrix remains green.

Adjacent documentation cleanup discovered during this audit: `ExpressionComparer` still contains comments
written before the S1 reconstruction-fidelity fix that describe nested lambda `Type`/`TailCall` metadata as
being erased by simplification. The exact built-in `ExpressionSimplifier` now preserves that metadata at
every nesting depth. Update those comments when touching the comparer for S3 regression coverage; no
comparer behavior change is required for that cleanup.

#### S3 progress (2026-09-15) — contract documented, unsafe rewrites blocked

S3 is implemented. The chosen contract is documented in XML doc on `ExpressionSimplifier`'s class remarks
and on `Simplify`: symbolic algebra, not bit-for-bit CLR/IEEE-754 execution preservation; algebraic rewrites
assume pure/referentially-transparent operands (no general side-effect analyzer added); domain-sensitive
identities (logarithm combination, power rules) are valid on their documented common domain only, with no
general domain/constraint solver added.

**Centralized operator-safety predicates** (`Utils/Expressions/ExpressionSimplifier.cs`, "Operator safety
(S3 symbolic-equivalence contract)" region): `IsOrdinaryUnaryNegate`, `IsOrdinaryBinaryArithmetic`, and the
narrower `IsOrdinaryFieldDivision` (for identities requiring field, not ring, division). Rather than
hard-coding "`Method is null`" or a fixed `Math.Pow` assumption, each predicate consults a table built once
by structurally probing every `Types.Number` entry against the real `Expression.Add`/`Subtract`/`Multiply`/
`Divide`/`Power`/`Negate` factories and recording the resulting `.Method` (`null` for CLR-intrinsic
primitives such as `double`/`int`, a genuine operator method such as `Decimal.op_Addition` for `decimal`,
absent entirely for an unsupported combination such as `Power` on any non-`double` type or any arithmetic
operator on `byte`/`sbyte`). A node is "ordinary" only when it is non-lifted
(`!IsLifted && !IsLiftedToNull`) and its actual `Method` matches the probed default for its `(NodeType, Type)`
pair. This uniformly resolves the custom-operator, lifted-nullable, and `decimal`-is-not-`null`-but-still-
ordinary cases with one mechanism instead of three ad hoc checks.

**Guarded rule families**, all in `Utils/Expressions/ExpressionSimplifier.cs` unless noted:

| Rule family | Previous status | Guard applied | Regression test |
| --- | --- | --- | --- |
| `AdditionWithZero`, `SubstractionWithZero`, `MultiplicationWithZeroOrOne`, `DivideWithZeroOrOne`, `DivideWithZero`, `PowerOfZeroOrOne`, `PowerByZeroOrOne` | No outer-operator check; also silently collapsed lifted nullable results (e.g. `int? x * 0` with `x == null`) | `IsOrdinaryBinaryArithmetic(e)` on the outer node (rejects custom `Method` and lifted/`IsLiftedToNull`) | `CustomAdd_WithZero_...`, `CustomSubtract_WithZero_...`, `CustomMultiply_ByOne_...`, `CustomDivide_ByOne_...`, `LiftedNullableMultiplicationByZero_...`, `LiftedNullableDivisionOfZero_...`, `NonLiftedIntMultiplicationByZero_StillSimplifies` (positive control) |
| `AdditionOfConstants`, `SubstractionOfConstants`, `MultiplicationOfConstants`, `DivisionOfConstants`, `PowerOfConstants` | Folded two constants via ordinary CLR `dynamic` arithmetic regardless of the outer node's custom `Method` | `IsOrdinaryBinaryArithmetic(e)` | Covered indirectly by the root-identity tests above (constant folding is one of the candidate rules for those shapes) |
| `AdditionWithNegate` (×2), `SubstractionWithNegate` (×2), `NegateWithSubstraction` | Treated any `Negate`/outer op as ordinary regardless of `Method`/lifting (the originally-known S3 hazard) | `IsOrdinaryBinaryArithmetic` on the outer node **and** `IsOrdinaryUnaryNegate` on the `Negate` operand | `CustomNegate_InsideAdditionWithNegateShape_KeepsCustomMethod`, `CustomNegate_OuterNegateOfSubtraction_KeepsCustomMethod` |
| `SubstractionWithAddition`, `SubstractionWithSubstraction` | No check on the outer `Subtract` or the nested `Add`/`Subtract` | `IsOrdinaryBinaryArithmetic` on both | Covered by `AdditiveCanonicalization_WithNestedCustomNegate_DoesNotFlipSign` exercising the same reassociation path; no dedicated test needed since these rules only reshape already-guarded nodes |
| `AdditionOfEqualsElements`, `SubstractionOfEqualsElements` (factoring) | Decomposed any nested `Multiply` by `NodeType` alone, ignoring outer op or inner `Method` | `IsOrdinaryBinaryArithmetic(e)`; nested `Multiply` only decomposed via `IsOrdinaryBinaryArithmetic` on that inner node, otherwise treated as an atomic `1 * term` | Exercised indirectly through canonicalization tests; no separate factoring-specific reachability test added (out of scope beyond the audited hazard) |
| `Multiplication` (commute-with-constant, constant×constant-times-rest, constant×constant product-combine) | Commuted/combined regardless of outer or nested `Method` | `IsOrdinaryBinaryArithmetic` on outer and any nested `Multiply` operand | `OrdinaryMultiplication_WithNestedCustomMultiply_KeepsInnerNodeAtomic` |
| `MultiplicationOfEqualsElements` (constant-distribute ×2, power-combine) | Distributed/combined regardless of outer/nested `Method`; power-combine only checked `leftleft.Type != typeof(double)`, not `Method` | `IsOrdinaryBinaryArithmetic` on outer and any nested `Multiply`/`Power` operand before decomposing it | `OrdinaryMultiplication_WithNestedCustomMultiply_KeepsInnerNodeAtomic`, `OrdinaryDouble_StandardPower_StillSimplifies` (positive control) |
| `MultiplicationWithNegate` (×2), `DivisionWithNegate` (×2) | Same `Negate`-consuming hazard as the additive family | `IsOrdinaryBinaryArithmetic` on outer **and** `IsOrdinaryUnaryNegate` on the operand | Covered by the negate-preservation tests above via the shared helper; no separate test needed (identical guard shape) |
| `DivisionOfDivision` (×3 overloads: `(x/y)/(z/w)`, `x/(y/z)`, `(x/y)/z`) | Field-style reassociation applied to **any** numeric `Divide`, including truncating integer division (`8 / (3 / 2)` source `8` vs. rewritten `5`) | `IsOrdinaryFieldDivision` (adds `Types.FloatingPointNumber.Contains(Type)`) on the outer node and every nested `Divide` operand involved | `IntegerDivisionOfDivision_XOverYOverZ_...`, `IntegerDivisionOfDivision_XOverYAllOverZOverW_...`, `FloatingPointDivisionOfDivision_StillReassociates` (positive control) |
| Logarithm combination (`LogarithmSimplificationAddNumber`/`SubstractNumber`, `Logarithm10Simplification...`), trig quotient/product identities (`DivisionOfCosAndSinNumber`, `DivisionOfSinAndCosNumber`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfTanAndCosNumber`, `DivisionOfSinAndTanNumber`) in `ExpressionSimplifier.INumber.cs` | Checked the inner `Log`/`Sin`/`Cos`/`Tan` calls but never the OUTER `Add`/`Subtract`/`Multiply`/`Divide` node's `Method` | `IsOrdinaryBinaryArithmetic` on the outer node (cast from the `Expression e` parameter) | `CustomAdd_OfTwoLogCalls_DoesNotCombineIntoLogOfProduct`, `CustomDivide_OfSinAndCos_DoesNotBecomeTan`, `OrdinaryDouble_LogarithmCombination_...`/`OrdinaryDouble_SinOverCos_...` (positive controls) |
| `AdditionOfCos2andSin2Number` (`sin²(x)+cos²(x) -> 1`) in `ExpressionSimplifier.INumber.cs` | Initially guarded only the outer `Add`'s `Method`, same as the row above; a post-review pass (commit `abee7676`) found the two `Power` operands (`sin(x)^2`, `cos(x)^2`) were still unguarded, so a custom-`Method` `Power` could still be consumed by the identity | `IsOrdinaryBinaryArithmetic` on the outer `Add` **and** on both `Power` operands | `CustomPower_InsideSinSquaredPlusCosSquared_DoesNotCollapseToOne` |
| `CanCanonicalizeCommutativeBinary` | Checked `Method is null` only (missed lifted nullable rejection) | Delegates to `IsOrdinaryBinaryArithmetic` | Covered by every canonicalization test above |
| `CollectAdditiveTerms`, `CollectMultiplicativeFactors` | Flattened any nested `Add`/`Subtract`/`Negate`/`Multiply` by `NodeType` alone, silently erasing a nested custom operator even though S1 preserved its `Method` up to that point | Flatten only when `IsOrdinaryBinaryArithmetic`/`IsOrdinaryUnaryNegate` accepts the nested node; otherwise keep it as one atomic term/factor | `OrdinaryAddition_WithNestedCustomAdd_...`, `OrdinaryAddition_WithNestedCustomSubtract_...`, `OrdinaryMultiplication_WithNestedCustomMultiply_...`, `AdditiveCanonicalization_WithNestedCustomNegate_...` |

**`ExpressionComparer` regression:** `Comparer_CustomAdditionWithZero_IsNotEqualToPlainOperand` proves a
custom-method `Add(x, 0)` no longer pre-comparison-simplifies to plain `x`, closing the false-equivalence
path described in the audit (this test failed on the pre-S3 baseline: `Equals` returned `true`).

**Baseline verification:** `UtilsTest/Mathematics/Expressions/ExpressionSimplifierSymbolicContractTests.cs`
was written and run against the pre-fix baseline first; 17 of its (then 27) tests failed there (the
custom-operator, nested-canonicalization, log/trig-outer-operator, integer-division, and lifted-nullable
cases above), 10 positive controls already passed. All 27 passed after the fix. A post-review pass (commit
`abee7676`) added one more regression test, `CustomPower_InsideSinSquaredPlusCosSquared_DoesNotCollapseToOne`
(see the `AdditionOfCos2andSin2Number` row above), reproduced its failure against the momentarily-reverted
guard before restoring the fix. The file now has 28 tests, all passing; the full `Mathematics.Expressions`
namespace (380 tests) and the existing S1/S2/logarithm/comparer/finalization suites remain green, unchanged.

**Deliberately deferred / out of scope for S3:**

- No general side-effect/purity analyzer (documented assumption instead).
- No general mathematical-domain/constraint solver; logarithm and power identities keep their existing
  positive-finite/precondition assumptions, now stated explicitly in the XML doc contract.
- `decimal` is classified as an *ordinary* operand type by the structural probe (its real `op_Addition`
  etc. match the probed default), so decimal identities keep firing; this was a deliberate design choice
  over a blanket "any non-null `Method` is unsafe" rule, verified with a positive-control test
  (`OrdinaryDecimal_AdditionWithZero_PositiveControl`).
- `ExpressionTransformer.BuildPlan`, `ExpressionCallSignatureAttribute`, S4 structural canonical keys, and
  `ExpressionOptimiser` (tracked separately as O0) were not touched.
- No S5 allocation/performance cleanup beyond the guard checks themselves, which are simple dictionary
  lookups against a table built once per process.

### S4 — Replace textual canonical identity with structural canonical keys

Current additive/multiplicative canonical ordering uses `Expression.ToString()` as a canonical key. This is useful but not a true structural identity and is affected by parameter names and custom `ToString()` overrides.

After S1 establishes reliable structural comparison semantics, design a structural canonical key/order that is:

- deterministic;
- scope-aware for parameters;
- independent of `Expression.ToString()` formatting;
- capable of ordering supported node kinds without accidentally claiming unsupported nodes are equal;
- compatible with the simplifier's documented symbolic-equivalence contract from S3.

Do not introduce a grouping-key cache until the observable `ToString()`/key-evaluation behavior and compatibility impact have been explicitly characterized.

#### S4 progress (2026-09-18) — structural canonical keys implemented

S4 is implemented. `Expression.ToString()` and arbitrary sub-expression/object `ToString()` overrides no
longer participate in any canonical ordering or grouping decision made by `ExpressionSimplifier`.

**Files changed:**

- `Utils/Expressions/ExpressionTranformer.cs` — two narrowly-scoped `internal virtual` hooks,
  `OnEnterLambdaScope`/`OnExitLambdaScope`, bracket `PrepareLambda`'s body traversal (`try`/`finally`).
  Base implementation is a no-op, so every existing `ExpressionTransformer` subclass's behavior is
  unchanged; only the exact built-in `ExpressionSimplifier` overrides them (same gating pattern as the S1
  `RebuildUnaryExpression`/`RebuildLambdaExpression` hooks).
- `Utils/Expressions/ExpressionComparer.cs` — `ExactNumericValue` (the exact rational/NaN/infinity numeric
  model) is now `internal` (was `private`) and gained `IComparable<ExactNumericValue>`, so the new
  structural-key code reuses the *same* exact numeric model instead of a second implementation. Two new
  `internal static` entry points, `StructuralEqualsRaw`/`StructuralHashRaw`, expose the existing
  `EqualsCore`/`Hash` recursion directly (fresh `ParameterBindingContext`/`ParameterScopeStack`, no
  `Simplify()` call) for reuse by the S4 additive-grouping equality. Public `Equals`/`GetHashCode` behavior
  was unchanged as of this initial commit — a later review-fix round (see "S4 review fixes" below) added one
  narrowly-scoped, mathematically-justified WIDENING to public `Equals`/`GetHashCode` (a commutative operand
  fallback for ordinary `Add`/`Multiply`), needed to fix a genuine free-parameter regression this stage
  introduced; that is the one intentional, documented exception to "unchanged" and is characterized by its
  own tests.
- `Utils/Expressions/ExpressionCanonicalOrder.cs` (new) — the structural canonical-order key itself: an
  internal `KeyNode` hierarchy (`ConstantKey`, `ParameterKey`, `UnaryKey`, `BinaryKey`, `MethodCallKey`,
  `MemberKey`, `LambdaKey`, plus `NullKey`/`UnsupportedKey`) with a fixed per-kind rank and
  deterministic, reflection-metadata-based `Type`/`MethodInfo`/`MemberInfo` comparison (namespace/name text,
  declaring type, generic arity/arguments, static/instance, parameter/return types; a final tie-break for
  the case where every other dimension ties, unchanged as of this initial commit — later review-fix rounds
  changed both its dimensions and their order more than once (see "S4 review fixes" below, rounds 1, 7 and
  8) after finding it could throw, then that it was not actually transitive, then that it under-distinguished
  two same-name/same-token modules; the CURRENT dimension order is Assembly, then Module name, then
  `Module.ModuleVersionId`, then `MetadataToken`). No `GetHashCode()`, `RuntimeHelpers.GetHashCode()`,
  `HashCode`, object reference order, or `ToString()` participates in ordering.
- `Utils/Expressions/ExpressionSimplifier.cs` — `GetCanonicalExpressionKey` (the `expression.ToString()`
  method) is removed outright. `GetAdditiveGroupingKey` (the `"func:...:catOrder"`/`"expr:..."` string
  builder) is replaced by `ClassifyForAdditiveGrouping` (same classification rule: `Power(MethodCall, exp)`
  and bare `MethodCall` cluster by function family/category, ignoring the exponent; everything else is
  "opaque") plus a dedicated `[ThreadStatic]` lexical-scope stack and the new comparers described below.
  `CanonicalizeAdditiveExpression`/`CanonicalizeMultiplicativeExpression` now order/group via those, never
  via string keys.

**Structural-key architecture.** Two deliberately separate mechanisms, matching the roadmap's explicit
"do not replace `GetAdditiveGroupingKey` with a full structural expression key" instruction:

1. **Complete canonical order** (`ExpressionCanonicalOrder.BuildKey`/`Compare`) — the full identity used for
   the final tie-break (`.ThenBy(term => term.Key)`) and for the entire multiplicative-factor ordering.
   Distinguishes exact `Method`/`Type`/exponent/every structural detail for the seven node families
   `ExpressionComparer` already understands (`LambdaExpression`, `ParameterExpression`,
   `ConstantExpression`, `UnaryExpression`, `BinaryExpression`, `MethodCallExpression`,
   `MemberExpression`).
2. **Additive grouping** (`ClassifyForAdditiveGrouping` + `AdditiveGroupingEqualityComparer`, both in
   `ExpressionSimplifier.cs`) — deliberately coarser: a `Power(MethodCall, exponent)` groups by the call's
   function category and structural argument identity, ignoring the exponent, so `Sin`/`Cos`/`Tan` (same
   category) with the same arguments still cluster together as before. Grouping *equality* uses
   `ExpressionComparer.StructuralEqualsRaw`/`StructuralHashRaw` (wrapped with a same-instance shortcut), a
   *separate* mechanism from `KeyNode`'s order ties — see "Unsupported node kinds" below for why conflating
   them would be unsafe. Grouping *order* (which bucket of the coarse classification sorts before which,
   the first-level `OrderBy`) reuses the complete key for the "opaque" bucket and a lexicographic
   per-argument complete-key comparison for the "function-like" bucket, so the roadmap's example — a
   `Power(MethodCall, exponent)` term groups by its call's arguments/category but the *complete* key still
   distinguishes the exponent — holds by construction (proven by
   `PowerWrappedFunctionGrouping_DistinguishesExponentsInCompleteKey`).

**Parameter-scope / binding policy.** A `ParameterExpression` bound by a `LambdaExpression` is encoded as
`(relative depth, declaration position, declared type)` — a De-Bruijn-style index — never by `Name`. Two
alpha-equivalent lambdas (any parameter names, any `ParameterExpression` instances) produce identical keys;
two distinct same-named parameters in one lambda remain distinguishable by position. The lexical scope
enclosing the node currently being canonicalized (needed because `FinalizeExpression` sees only the
Add/Multiply node's own subtree, not its enclosing lambdas) is captured once per canonicalization call from
a `[ThreadStatic]` stack maintained by `ExpressionSimplifier`'s `OnEnterLambdaScope`/`OnExitLambdaScope`
override, *not* stored as shared mutable instance state (`ExpressionExtensions`/`ExpressionComparer` each
hold their own static `ExpressionSimplifier` instance, and simplification is both concurrent-callable and
re-entrant through `ExpressionComparer.Default`). `[ThreadStatic]` — rather than fully explicit per-call
context propagation — was chosen because propagating an explicit scope parameter through the entire
recursive engine would require changing the signature of `ExpressionTransformer.PrepareExpression`/
`FinalizeExpression`, both `protected virtual` extensibility points a third-party subclass in another
assembly can already override; the roadmap explicitly rules out a new public extensibility contract for
this. `[ThreadStatic]` gives each OS thread an independent stack (no cross-thread leakage), and every push
is paired with a `finally`-guarded pop, so re-entrant calls (e.g. a rule invoking
`ExpressionComparer.Default`, which itself calls `Simplify`) always leave the stack exactly as the outer
call left it once they return — proven by `Concurrency_ManyThreadsSharedSimplifier_NoScopeStateLeakage` and
`Reentrancy_ThroughExpressionComparerDefault_OuterCanonicalizationStillCorrect`. A nested `LambdaExpression`
encountered *within* the term being keyed (not via the ambient stack) is handled by `BuildKey`'s own local,
non-shared scope list — ordinary recursive-call-stack state, not ambient/ThreadStatic.

**Free-parameter policy.** A `ParameterExpression` not found in any active scope (ambient or local-to-the-
term) is "free". Two distinct free parameters have no name-independent structural total order (unlike a
bound parameter's declaration position, nothing else about a free parameter is a canonical tree property),
so `ParameterKey` compares two free parameters only by declared `Type` and otherwise reports a tie (`0`),
relying on `Enumerable.OrderBy`'s documented stability to preserve original source order rather than
inventing one — mirroring `ExpressionComparer`'s own free-parameter (reference-equality-only) policy.

**Supported node families:** `LambdaExpression`, `ParameterExpression`, `ConstantExpression`,
`UnaryExpression`, `BinaryExpression`, `MethodCallExpression`, `MemberExpression` — the same seven
`ExpressionComparer` already understands structurally.

**Deliberately unsupported node families:** every other node kind (`ConditionalExpression`, `Extension`,
`New`, `Block`, ...). `Build` routes any such node to a single shared `UnsupportedKey` via a plain `is`
pattern-match dispatch — it is never inspected further, and in particular `ToString()` is never called on
it. `UnsupportedKey.CompareSameRank` always returns `0` (a stable-sort-preserving tie, exactly like the
free-parameter tie above) but this is *only* used for the complete ORDER key; the separate additive-grouping
EQUALITY (`AdditiveGroupingEqualityComparer`, via `ExpressionComparer.StructuralEqualsRaw`) never claims two
distinct unsupported-kind instances are the same group — `ExpressionComparer`'s own `EqualsCore` already
returns `false` unconditionally for a nested unsupported node kind, by design (see its S1 remarks). Proven
by `TwoDistinctConditionalTerms_NeverConflated` (two different `ConditionalExpression` terms both survive as
separate nodes) and the `ThrowingExtensionTerm_*`/`ThrowingExtensionArgument_*` tests (a `ToString()`-
throwing `Extension` node survives conservatively and its `ToString()` is never called, including as a
method-call argument reached through the additive-grouping classification — the exact code path that used
to call `string.Join<Expression>`, invoking every argument's `ToString()`).

**Regression tests added:** `UtilsTest/Mathematics/Expressions/ExpressionSimplifierStructuralCanonicalizationTests.cs`
(25 tests, covering the full matrix: bound-parameter-name independence, duplicate-name convergence by
position, nested-scope/capture/shadowing, `ToString()`-must-not-execute for both a bare atomic term and a
method-call argument, same-text-different-`Method` custom operators, exact method-call identity across two
same-name/signature methods on different declaring types, power-wrapped-function-grouping exponent
distinction plus the sin²+cos² positive control, nine ordinary positive controls (bound addition/
multiplication/three-term/subtraction-sign/Sin-Cos/Max-Min/decimal/custom-operator-atomicity/lifted-
nullable), two unsupported-node-conservatism cases, and concurrency/re-entrancy). Every test in the
"must fail on the pre-S4 baseline" category (parameter-name independence, duplicate-name convergence,
`ToString()`-must-not-execute ×3, same-text-different-method distinguishability) was confirmed to fail
against the pre-fix `GetCanonicalExpressionKey`/`GetAdditiveGroupingKey` implementation before the
production change, and to pass after it.

**Existing tests superseded:** `UtilsTest/Mathematics/Expressions/ExpressionSimplifierAdditiveGroupingKeyTests.cs`
had nine characterization tests reflecting into the private `GetAdditiveGroupingKey(Expression)` method and
asserting its exact `"func:...:catOrder"`/`"expr:..."` text, per-argument `ToString()` call count/order,
unescaped `"|"` handling, `null`-`ToString()` joining, and `ToString()`-exception propagation. That method no
longer exists, so those tests were removed (with an explanation left in the file's remarks, per `AGENTS.md`)
rather than kept as dead reflection-based assertions; their useful end-to-end coverage (Sin/Cos/Max/Min/
power-wrapped-function grouping, subtraction sign handling) was already duplicated by this file's own
end-to-end tests, which are kept unchanged. `ExpressionSimplifierFinalizationTests.Simplify_AddReachingFallback_StillCanonicalizes`/
`Simplify_MultiplyReachingFallback_StillCanonicalizes` used two bare/free `ParameterExpression` instances and
compared `Expression.ToString()` directly; both are incompatible with S4 (free parameters have no
name-independent order, and canonicalization no longer depends on `ToString()` at all), so they were
rewritten around bound lambda parameters, asserting via `ExpressionComparer.Default` plus compiled behavior
instead — preserving their actual protected invariant (fallback Add/Multiply canonicalization still
happens) rather than weakening it.

**Validation performed (2026-09-18, in order):**

1. Focused new S4 tests: `ExpressionSimplifierStructuralCanonicalizationTests` — 25/25 passed.
2. Complete `UtilsTest/Mathematics/Expressions` namespace (includes all S1/S2/S3 regression suites, the
   Gherkin feature scenarios, and the comparer/finalization/reconstruction-fidelity suites): 566/566 passed.
3. Full `UtilsTest.Unit`: 7642/7642 passed, 0 skipped.
4. Full `UtilsTest.Functional`: 383/383 passed.
5. Full `UtilsTest.Security`: 225/228 passed, 3 skipped — all three
   (`TryCreate_ReturnsNull_OnNonWindowsPlatform`, `VerifyAuthenticodeSignature_OnNonWindows_ThrowsPlatformNotSupportedException`,
   `HasValidAuthenticodeSignature_OnNonWindows_ThrowsPlatformNotSupportedException`) are pre-existing,
   unrelated, platform-gated tests that only run on a non-Windows OS — expected to skip on this Windows
   environment regardless of this change.
6. Release build of `Utils.sln`: succeeded, no errors (one pre-existing, unrelated `CS8618` warning in
   `Utils/Objects/ReturnValue.cs`).

**Deferred to S5 (explicitly out of scope here):** a cross-call key cache; recomputing `KeyNode`s fewer
times per comparison; `ExpressionComparer` temporary-array/search allocation cleanup; any other
allocation/CPU-cost tuning. `AnnotatedAdditiveTerm` computes each term's key exactly once per
canonicalization call (mirroring the pre-S4 `OrderBy(keySelector)` idiom, not a new cache), and the
additive-grouping order comparison still rebuilds argument-list keys per pairwise comparison — both
deliberately left as-is for S5 to profile and address.

#### S4 review fixes (2026-09-18) — PR #600 human review

A human review of PR #600 at commit `dac47b9b` found six issues (four independently confirmed by earlier
automated review threads, plus two new ones from a closer reading) before it should merge. All six are
fixed on the same branch; none required reverting the S4 design itself.

1. **`DynamicMethod.MetadataToken` could throw and fail `Simplify()`.** `CompareFinalMemberTiebreak`
   (`ExpressionCanonicalOrder.cs`) assumed every `MemberInfo`/`Type` exposes a readable `MetadataToken`;
   an unbaked `System.Reflection.Emit.DynamicMethod` throws `InvalidOperationException` there on some
   runtimes. The tie-break (used for both `Type` and `MethodInfo`/`MemberInfo` comparison — `Type` derives
   from `MemberInfo`, so the two duplicate tie-breaks were unified into one) now reads
   `MetadataToken`/`Module.Name`/`Module.Assembly.FullName` through guarded `TryGet*` helpers and falls
   back to a conservative tie (`0`) instead of throwing, consistent with the roadmap's "prefer preserving
   source order over inventing one" policy. Regression:
   `CompareMethod_TwoDynamicMethodsWithIdenticalSignature_DoesNotThrow` (calls
   `ExpressionCanonicalOrder.CompareMethod` directly via reflection with two owner-less `DynamicMethod`s
   sharing a name/signature).
2. **Public `ExpressionComparer.Default` regression on free parameters.** Before S4, two distinct FREE
   `ParameterExpression`s (not lambda-bound) reordered deterministically by `Name` text, so
   `Equals(Add(a, b), Add(b, a))` was `true`; S4 correctly stops inventing that name-based order (per the
   "Free parameters" policy), so each side can independently keep its own source operand order, and the
   comparer's purely positional `BinaryEqual` then reported `false` — a real regression in the PUBLIC
   comparer contract the roadmap explicitly says to fix narrowly rather than accept. Fixed by making
   `BinaryEqual` (and `HashBinary`, to keep the `IEqualityComparer<T>` contract) try operands SWAPPED as a
   fallback for an ordinary (`IsOrdinaryBinaryArithmetic`), non-lifted `Add`/`Multiply` node — mathematically
   justified by commutativity, not a parameter-name-based fix, and inert for every case that already worked
   (bound parameters, non-commutative operators, custom/lifted operators). Regression tests (deliberately
   NOT wrapped in a lambda, so the parameters are free from the comparer's point of view):
   `ExpressionComparerTests.FreeParameters_CommutativeAddition_NotWrappedInLambda_StillEqual`,
   `..._CommutativeMultiplication_...`, plus negative controls for non-commutative `Subtract` and a
   custom-operator `Add` (S3 safety unaffected).
3. **Additive grouping still executed arbitrary user code via a constant's `Equals`/`GetHashCode`.**
   `ExpressionComparer.StructuralEqualsRaw`/`StructuralHashRaw` (added earlier in S4 for grouping reuse)
   delegated non-numeric constant comparison to `ConstantsEqual`/`HashConstant`, which call the boxed
   value's own possibly user-defined `object.Equals`/`GetHashCode` — meaning an expression tree merely
   containing a hostile constant (one whose `Equals`/`GetHashCode` throws or has side effects) could make an
   ordinary `Simplify()` call fail or misbehave, without the tree ever being executed. `ParameterBindingContext`/
   `ParameterScopeStack` gained a `SafeConstantsOnly` flag (`false` for the public, simplifying `Equals`/
   `GetHashCode` — unchanged, documented behavior); `StructuralEqualsRaw`/`StructuralHashRaw` (S4's only
   callers) now pass `true`, making `ConstantsEqual` use `ReferenceEquals` and `HashConstant` use
   `RuntimeHelpers.GetHashCode` for a non-numeric constant instead of the value's own overrides. The
   `RuntimeHelpers.GetHashCode` use is only ever a `GroupBy` bucketing accelerator, never the final order,
   consistent with the roadmap's hash policy. Regression:
   `ExpressionSimplifierStructuralCanonicalizationTests.HostileConstantArgument_InAdditiveGrouping_NeverCallsUserEqualsOrGetHashCode`
   (a `HostileConstant` whose overrides record a call and throw; two additive terms embed the SAME instance,
   forcing a hash collision and therefore an equality check, resolved via `ReferenceEquals` without
   invoking either override). Constructed as `Add(Add(term1, x), term2)`, not `Add(term1, term2)` directly:
   the latter also reaches the pre-existing, S4-unrelated `AdditionOfEqualsElements` factoring rule, which
   calls the PUBLIC (non-safe) `ExpressionComparer.Default.Equals` before canonicalization ever runs — a
   separate, out-of-scope hazard (every `*OfEqualsElements` factoring rule has the same characteristic, not
   introduced by S4) noted here for a future audit but not fixed in this stage.
4. **`ConstantKey`'s order-side tie-break called `IComparable.CompareTo()` on an arbitrary boxed value.**
   Same class of hazard as item 3 but on the ORDERING side (`ExpressionCanonicalOrder.ConstantKey`, used by
   the final tie-break and multiplicative ordering): calling a user `IComparable.CompareTo()` can execute
   user code, and even a "safe" framework type's default comparer (e.g. `string`'s culture-aware
   `CompareTo`) can depend on `Thread.CurrentCulture`, which is incompatible with a key that must be
   deterministic. The generic `IComparable` path was removed; only `string` is special-cased (via
   `string.CompareOrdinal`, culture-invariant), and every other non-numeric constant type ties (`0`),
   relying on the caller's stable sort — consistent with the free-parameter and unsupported-node policies
   already documented above.
5. **`int[]` (SZ/vector array) and `int[*]` (general rank-1 array with explicit bounds) compared equal.**
   `CompareType`'s array branch checked only `IsArray` and `GetArrayRank()`, which both report `true`/`1`
   for either shape even though they are distinct, non-interchangeable CLR types. Fixed by comparing
   `Type.IsSZArray` before rank, which also transitively fixes the same confusion when the array type is
   nested inside a constructed generic argument (e.g. `List<int[]>` vs `List<int[*]>`), since that reaches
   the same branch through the existing generic-argument recursion. Regression:
   `CompareType_DistinguishesSzArrayFromBoundedRank1Array` and its
   `..._NestedInGenericArgument` counterpart (both call `ExpressionCanonicalOrder.CompareType` directly via
   reflection).
6. **Incomplete XML documentation on the new production and test code**, per `AGENTS.md`'s "all
   classes/methods/private members" requirement. Added throughout `ExpressionCanonicalOrder.cs` (every
   `Build*` helper, every `KeyNode` subclass and its constructor, the new `TryGet*` tie-break helpers, the
   rank constants) and to the test helpers/types added by this stage's own test file (`Contains`,
   `CustomOpA`/`CustomOpB` and their reflected `MethodInfo` fields, `MathVariantA`/`MathVariantB.Compute`,
   `HostileConstant`, `IdentityFromObject`). One helper that became unused after the item-7 test rewrite
   below (`EnumerateConstantDoubles`) was deleted rather than documented.

Two of the original 25 S4 tests were also hardened per the review's item-7 finding (`ExactMethodCallIdentity_...`
and `PowerWrappedFunctionGrouping_DistinguishesExponentsInCompleteKey` concluded mainly via
`ExpressionComparer.Default`, which re-simplifies both sides and could mask a first-pass canonicalization
defect — the exact pitfall the original S4 audit itself flagged for the dedicated test file). Both now
inspect the raw `Left`/`Right` shape of each FIRST `Simplify()` call's result directly, matching every other
test in the file. The suite is now 29 tests (25 original, unchanged in count by the items-7 rewrites since
those edited existing tests in place, plus 4 new regressions: the hostile-constant grouping test, the two
`CompareType` SZ-array tests, and the `CompareMethod` `DynamicMethod` test).

**Validation performed after the review fixes (2026-09-18):** `ExpressionSimplifierStructuralCanonicalizationTests`
and `ExpressionComparerTests` together: 79/79 passed. Full `UtilsTest.Unit`: 7650/7650 passed, 0 skipped.
Full `UtilsTest.Functional`: 383/383 passed. Full `UtilsTest.Security`: 225/228 passed, 3 skipped (the same
three pre-existing, unrelated, platform-gated tests noted above). Release build of `Utils.sln`: succeeded,
no errors (same pre-existing, unrelated `CS8618` warning).

#### S4 review fixes, round 2 (2026-09-18) — PR #600 second human review pass

A second human review pass at commit `b688dba0` confirmed all five round-1 fixes (DynamicMethod, the
`IComparable`/culture hazard, `int[]`/`int[*]`, and both item-7 test rewrites) and found one real remaining
S4 defect plus two contract/conformity points. Fixed on the same branch.

1. **The complete order key still could not distinguish `bool`/`char`/`enum` constants.** Round 1 correctly
   removed the generic `IComparable.CompareTo()` fallback from `ConstantKey`, special-casing only `string`
   (ordinal). Every OTHER non-numeric constant type — including `bool`, `char` and any `enum` — fell through
   to a tie (`0`). Concretely, `F(false) + F(true)` and `F(true) + F(false)` (for any method `F` taking a
   single `bool`) no longer converged to the same canonical tree: their `ConstantKey`s tied, the stable sort
   preserved each side's own source order, and `Simplify()` was no longer deterministic across source order
   for this shape — a real regression against S4's own "deterministic" completion criterion, not merely a
   missed nice-to-have. Fixed by recognizing that `bool`, `char` and `Enum` (like `string`'s `Equals`/
   `GetHashCode`, though not its default `IComparable`) have fixed, non-user-overridable, non-culture-
   dependent comparison behavior built into the CLR: `ConstantKey` now also compares these three via
   `bool.CompareTo`/`char.CompareTo`/`Enum`'s own `IComparable` (the latter compares the underlying integral
   value — safe because an enum type cannot declare methods, so it can never be a *user* override).
   Regression: `ConstantOrdering_BoolConstants_CanonicalizeDeterministicallyRegardlessOfSourceOrder` and its
   `Char`/`Enum` counterparts in `ExpressionSimplifierStructuralCanonicalizationTests`.
2. **`SafeConstantsOnly` was more conservative than necessary for the additive-grouping side of the same
   issue.** Item 3 of the round-1 fixes made `StructuralEqualsRaw`/`StructuralHashRaw` treat every
   non-numeric constant as opaque (reference-identity-only), which is safe but also stopped grouping two
   structurally-equal-but-reference-distinct safe values (two `string`s with the same content built
   separately, two separately-boxed `bool`s, two equal `enum` values) — a behavior change from the pre-S4
   `GetAdditiveGroupingKey`, which grouped by value representation. Both this and finding 1 are the same
   underlying question — "which constant types are safe to compare directly?" — so they now share one
   answer: `ExpressionComparer.IsKnownSafeConstantValue(object)` (`string`, `bool`, `char`, `Enum`) is the
   single predicate both `ConstantsEqual`/`HashConstant` (grouping's `safeConstantsOnly` policy) and
   `ConstantKey` (the order key) consult, so the two sides can never independently drift on what counts as
   safe. `ConstantsEqual`/`HashConstant` now call the value's own `Equals`/`GetHashCode` for a known-safe
   value even under `safeConstantsOnly`, restoring the pre-S4 grouping-by-value behavior for exactly the
   types that are safe to do so for, while an opaque/arbitrary type still falls back to reference identity.
   No new regression test beyond finding 1's: the fix is the same code path, and finding 1's tests already
   force these terms through additive grouping (same category, different constant argument) as well as
   ordering.
3. **The free-parameter regression fix (round 1, item 2) also WIDENS public `Equals`/`GetHashCode`,
   beyond only restoring the pre-S4 case.** Two distinct free parameters that happen to share the SAME
   `Name` (e.g. both literally named `"v"`) previously compared unequal under `Add`/`Add`-swapped (the old
   textual key tied on identical name text, stable sort preserved each side's own operand order, and the
   then-positional-only `BinaryEqual` found the operands reference-unequal); the round-1 commutative
   fallback now matches them. This is intentional and mathematically sound (ordinary addition is
   commutative regardless of what its operands are named), not a bug, but it is a real, observable widening
   of the public equivalence relation beyond the literal free-parameter regression the fix targeted, so it
   is now called out explicitly (including in the "Files changed" note above) rather than left implicit.
   Regression/characterization: `ExpressionComparerTests.FreeParameters_SameNameDistinctInstances_CommutativeAddition_NowEqual`.
4. **Two production/test members were still undocumented**, per `AGENTS.md`. `ExpressionComparer.ExactNumericValue.KindRank(NumericKind)`
   and `ExpressionSimplifierStructuralCanonicalizationTests.ThrowingExpression.ToString()` (plus a few
   sibling members on the same test type and on `HostileConstant` found while auditing) now have XML docs.
5. The PR description itself (not this roadmap file) was updated to match the current test counts (29 S4
   tests, not 25; `UtilsTest.Unit` 7654/7654) — noted here only because the reviewer flagged it; no code or
   roadmap content was stale.

**Validation performed after round 2 (2026-09-18):** `ExpressionSimplifierStructuralCanonicalizationTests`
and `ExpressionComparerTests` together: 83/83 passed. Full `UtilsTest.Unit`: 7654/7654 passed, 0 skipped.
Full `UtilsTest.Functional`: 383/383 passed. Full `UtilsTest.Security`: 225/228 passed, 3 skipped (same three
pre-existing, unrelated, platform-gated tests). Release build of `Utils.sln`: succeeded, no errors (same
pre-existing, unrelated `CS8618` warning).

#### S4 review fixes, round 3 (2026-09-22) — PR #600 third human review pass

A third human review pass at commit `da49f7a0` confirmed all five round-2 fixes still hold and found one
real remaining S4 defect plus two contract/conformity points. Fixed on the same branch.

1. **`ConstantKey` still collided for constants whose DECLARED `Type` is wider than their boxed value's
   runtime type** — e.g. `Expression.Constant(false, typeof(object))` or `Expression.Constant(1,
   typeof(object))`, which occur for any argument typed `object` (or another wide interface/base class) at
   the call site. Round 2 fixed `bool`/`char`/`enum` ordering and numeric detection, but both fixes keyed
   off `ConstantExpression.Type` — the *declared* type — not the boxed value's own type. Two constants
   declared `object` but holding, say, `false` and `"x"` therefore both had `_type == typeof(object)`,
   `CompareType` tied, and neither the string/bool/char/enum special-casing nor `ExactNumericValue` (built
   only when the *declared* type is in `Types.Number`) ever engaged — so `F((object)false) + F((object)"x")`
   and its operand-swapped source form were not guaranteed to converge to the same canonical tree, a real
   S4 determinism regression for this shape. Fixed by falling back to the boxed value's own runtime type
   (`value.GetType()`, always safe to call — never user-overridable) whenever the *declared* type does not
   itself identify the value as numeric or known-safe: `BuildConstant`/`TryGetNumericValue` now try the
   declared type first and the runtime type second for `ExactNumericValue` construction, and
   `ConstantKey.CompareSameRank` compares runtime types up front (via the same non-throwing `CompareType`
   helper) before falling through to the string/bool/char/enum branches, so a declared-type tie can no
   longer mask a real runtime-type difference. Regression:
   `ConstantOrdering_DifferentSafeRuntimeTypesDeclaredAsObject_CanonicalizeDeterministically` and
   `ConstantOrdering_BoxedNumericConstantsDeclaredAsObject_CanonicalizeDeterministically` in
   `ExpressionSimplifierStructuralCanonicalizationTests`.
2. **Round 2's `SafeConstantsOnly` grouping-by-value fix (finding 2) had no dedicated regression test.**
   Round 2's own bool/char/enum tests use distinct values, which only exercises the order key's ability to
   *distinguish* unequal safe constants, not `StructuralEqualsRaw`/`StructuralHashRaw`'s ability to *group*
   equal-but-differently-referenced/boxed safe constants — the actual behavior the finding 2 fix restored.
   The implementation itself needed no change (`ConstantsEqual`/`HashConstant` were already correct), but the
   gap was real: a future regression here would have gone undetected. Added four targeted tests reflecting
   into the internal `StructuralEqualsRaw`/`StructuralHashRaw` helpers directly: two equal-content `string`s
   built from separate `char[]`s, two separately-boxed equal `bool`s, and two separately-boxed equal
   `SampleColor` enum values are all grouped by value; a negative control with two distinct opaque
   (non-known-safe) values confirms they are still *not* grouped and, critically, that neither side's
   `Equals`/`GetHashCode` was ever invoked (arbitrary user code still unreachable).
3. **The PR description's test counts were stale again**, same class of issue as round 2 finding 5: it still
   said "29 tests" (actual count at `da49f7a0` was already 32 before this round's 6 additions, now 38) and
   carried the original commit's `Mathematics/Expressions: 566/566` figure unchanged through both later
   rounds even though the namespace's actual measured count is unrelated to the incremental "+8/+4" arithmetic
   used to justify it — re-measured directly at `da49f7a0` it is 442/442, not 566 or 578. PR description
   updated to the directly re-measured current counts rather than incremented arithmetic, to avoid the same
   staleness recurring in a future round.

**Validation performed after round 3 (2026-09-22):** `ExpressionSimplifierStructuralCanonicalizationTests`:
38/38 passed. Full `UtilsTest/Mathematics/Expressions` namespace: 448/448 passed. Full `UtilsTest.Unit`:
7660/7660 passed, 0 skipped.

#### S4 review fixes, round 4 (2026-09-22) — PR #600 fourth human review pass

A fourth human review pass at commit `32aac339` found two real remaining S4 defects and asked for an
explicit decision on a public-compatibility question round 2 had already documented but not formally
decided. Fixed/decided on the same branch.

1. **The `[ThreadStatic]` ambient lexical-scope stack leaked between independent, reentrant `Simplify()`
   calls.** `ExpressionSimplifier._lexicalScopeStack` was populated/consumed only through
   `OnEnterLambdaScope`/`OnExitLambdaScope`, called from `TransformCore`'s traversal — but the PUBLIC entry
   point, `Transform` (and therefore `Simplify`), established no boundary of its own: it simply called
   `TransformCore` directly. Every call reaching `Transform` - the true top-level call from application code,
   but ALSO `ExpressionComparer`'s own internal re-simplification of its operands
   (`_expressionSimplifier.Simplify(x)`/`(y)` in `Equals`/`GetHashCode`) - therefore shared whatever ambient
   stack happened to be open on the current thread. Concretely: `AdditionOfEqualsElements` (a pre-existing,
   S4-unrelated factoring rule) calls the PUBLIC, non-safe `ExpressionComparer.Default.Equals` on two
   addends, which for an opaque (non-known-safe) constant argument calls that constant's own, possibly
   user-defined `object.Equals` override - a documented, accepted hazard of the PUBLIC comparer specifically
   (see `ConstantsEqual`'s `safeConstantsOnly` policy). If that user code then starts a brand-new, unrelated
   `new ExpressionSimplifier().Simplify(...)` call on the same thread while an OUTER simplification's lambda
   scope is still open, and that inner call happens to reuse the outer lambda's own bound
   `ParameterExpression` instances (same object references) in an expression with no lambda wrapper of its
   own, `ExpressionCanonicalOrder.BuildParameter`'s reference-based scope search would incorrectly resolve
   them as bound at the OUTER lambda's depth/position and reorder them accordingly, instead of correctly
   treating them as free (their only correct classification from that independent inner call's own,
   self-contained point of view) - a real, if narrow, S4 determinism hazard. Fixed by giving the exact
   built-in `ExpressionSimplifier`'s `Transform` override its own boundary: it now saves the caller's current
   `_lexicalScopeStack`, installs a fresh empty one, runs `TransformCore`, and restores the caller's stack in
   a `finally` block. Every call to the public `Transform`/`Simplify` API is therefore self-contained and
   never depends on, or leaks into, any concurrently-in-progress ambient state elsewhere on the same thread -
   including `ExpressionComparer`'s own internal re-simplification calls, which is an intentional,
   correctness-neutral side effect: `ExpressionComparer.Equals`'s subsequent structural comparison resolves
   parameter binding independently via its own `ParameterBindingContext`, never via this ambient stack, so it
   does not depend on the nested `Simplify` call seeing an outer scope. Regression:
   `Reentrancy_IndependentNestedSimplifyTriggeredDuringPublicComparerEquals_DoesNotLeakAmbientScope` (verified
   to fail without the fix, reproducing the reviewer's exact scenario, before being fixed).
2. **`ConstantKey`'s numeric branch still tied two mathematically-equal-but-runtime-type-different boxed
   numerics declared as `object`.** Round 3 taught `TryGetNumericValue` to fall back to a constant's boxed
   value's own RUNTIME type when its DECLARED type is not itself numeric (e.g.
   `Expression.Constant(1, typeof(object))`), but `ConstantKey.CompareSameRank`'s numeric branch returned the
   bare `ExactNumericValue.CompareTo()` result the instant both sides were numeric - with no further
   tie-break when that comparison was itself `0` (mathematically equal, e.g. runtime `int 1` vs runtime
   `double 1.0`). Since `ExpressionComparer.ConstantsEqual`'s own numeric fast path (`TryGetExactNumericValue`
   in `ExpressionComparer.cs`) only ever consults the DECLARED type - it was not updated in round 3 - these
   two constants are NOT structurally equal despite tying in the order key: `F((object)1) + F((object)1.0)`
   and its reversed source form both kept their own source order (a stable-sort tie in both directions),
   failing to converge - a real S4 determinism regression for this shape, for the same underlying reason as
   round 3's finding 1. Fixed by tie-breaking on the boxed value's own runtime type (`object.GetType()`,
   always safe, never user-overridable) whenever the numeric comparison ties AND at least one side's DECLARED
   type is not itself a native numeric type - i.e., only in the runtime-type-fallback scenario round 3
   introduced. The ordinary, long-established cross-type-numeric-equality case (both sides DECLARED as
   different native numeric types, e.g. `int 1` vs `long 1`, which `ConstantsEqual` already treats as equal
   via the declared type) is deliberately left tying exactly as before, since adding a runtime-type
   tie-break there would make the order key distinguish two constants `ConstantsEqual` still reports as
   equal. Regression:
   `ConstantOrdering_BoxedNumericConstantsDeclaredAsObjectWithDifferentRuntimeTypes_CanonicalizeDeterministically`
   (verified to fail without the fix). Noted but deliberately NOT fixed this round, as a separate, non-blocking
   follow-up the reviewer flagged as lower priority: `ExpressionComparer.ConstantsEqual`/`StructuralEqualsRaw`
   still do not themselves recognize a declared-`object` boxed numeric via its runtime type the way the order
   key now does, so two such constants with the SAME runtime-numeric value (e.g. two separately-boxed `object`
   constants both holding `int 1`) are not (yet) grouped as equal by the additive-grouping/public-equality
   side - a missed grouping opportunity, not a correctness bug (the conservative direction), left for a future
   round to decide whether unifying it is worth the additional grouping/merge-behavior surface it would touch.
3. **Public-compatibility decision: `ExpressionComparer.Default`'s free-parameter commutative widening
   (round 2, finding 3) is explicitly ACCEPTED, not reverted.** The reviewer asked for an explicit decision
   rather than letting this pass under the "S4" label alone, since `ExpressionComparer` is a public
   `IEqualityComparer<Expression>` an external caller could use as a `Dictionary`/`HashSet` key comparer.
   Decision: keep the widening as round 2 shipped it. Reasoning: (a) it is mathematically correct - ordinary
   addition truly is commutative regardless of what its free operands are named; (b) the OLD behavior it
   changes (two distinct free parameters that happen to share a `Name` comparing unequal under
   `Add`/swapped-`Add`) was itself an accidental side effect of the pre-S4 textual-key implementation, never a
   deliberately designed contract, so reverting to it would reintroduce a real non-commutativity inconsistency
   rather than remove one; (c) the project's batched-2.0.0 versioning plan already treats this kind of
   accumulating, individually-reasoned public-behavior change as expected between major releases rather than a
   per-change compatibility blocker. `ExpressionComparer.BinaryEqual`'s XML remarks now say so explicitly
   ("Public compatibility decision (S4 review, round 4)" paragraph), so this is a recorded decision rather
   than a silent carry-over. No code or test change beyond that documentation - round 2's own
   `FreeParameters_SameNameDistinctInstances_CommutativeAddition_NowEqual` already characterizes the accepted
   behavior.

**Validation performed after round 4 (2026-09-22):** `ExpressionSimplifierStructuralCanonicalizationTests`:
40/40 passed. Full `UtilsTest/Mathematics/Expressions` namespace: 450/450 passed. Full `UtilsTest.Unit`:
7662/7662 passed, 0 skipped. Full `UtilsTest.Functional`: 383/383 passed. Full `UtilsTest.Security`: 225/228
passed, 3 skipped (same three pre-existing, unrelated, platform-gated tests). Release build of `Utils.sln`:
succeeded, no errors.

#### S4 review fixes, round 5 (2026-09-22) — PR #600 fifth human review pass

A fifth human review pass at commit `7a690723` found one real remaining S4 defect and asked for an explicit
decision on a comparer scope question round 2's fix left open. Fixed/decided on the same branch.

1. **`ConstantKey`'s round-4 runtime-type tie-break was itself incomplete: it did not cover two constants
   with the SAME exact value AND the SAME runtime type but DIFFERENT DECLARED types.** Round 4 taught the
   numeric branch to tie-break on the boxed value's runtime type when the exact-numeric comparison itself
   tied, fixing e.g. `Constant(1, typeof(object))` [runtime `int`] vs `Constant(1.0, typeof(object))`
   [runtime `double`]. But `Constant(1.0, typeof(object))` vs `Constant(1.0, typeof(IConvertible))` - same
   exact value (`1`), same runtime type (`double`), only the DECLARED type differs - still tied all the way
   through: the runtime-type tie-break itself found no difference (`double == double`) and fell straight to
   `return 0`, without ever comparing the DECLARED types. `ExpressionComparer.ConstantsEqual`'s fallback path
   (reached here, since neither `object` nor `IConvertible` is itself native numeric) requires
   `x.Type == y.Type`, so these two constants are NOT structurally equal despite the order key's tie - the
   same category of source-order-independence regression as rounds 3 and 4, just one level deeper. Fixed by
   adding a further tie-break on the constants' own DECLARED `Type` (same non-throwing `CompareType` helper)
   when the runtime types also tied, still gated to the same "at least one side's declared type is not
   itself native numeric" condition rounds 3/4 established, so the ordinary declared-numeric cross-type case
   (`int 1` vs `long 1`) is entirely unaffected. Regression:
   `ConstantOrdering_EqualNumericValueSameRuntimeTypeDifferentDeclaredTypes_CanonicalizesDeterministically`
   (verified to fail without the fix).
2. **Comparer scope decision: the round-2 commutative-operand fallback in `ExpressionComparer.BinaryEqual`
   is explicitly scoped to the DIRECT two-operand case, not a general n-ary restoration - and is NOT being
   extended in this round.** Before S4, three or more free parameters chained through ordinary
   addition/multiplication converged to one canonical order via the old `ParameterExpression.Name`-based
   textual sort regardless of source association (e.g. `Simplify((a+b)+c)` and `Simplify((c+b)+a)` both
   produced the same tree), so the pre-S4 comparer trivially agreed on such chains too. Verified directly:
   post-S4, `Simplify((a+b)+c)` stays `a+(b+c)` and `Simplify((c+b)+a)` stays `c+(b+a)` (each side keeps its
   own source association, per the deliberate "Free parameters" policy), and
   `ExpressionComparer.Default.Equals((a+b)+c, (c+b)+a)` is `false` for three distinct free parameters -
   confirming the reviewer's diagnosis exactly. The round-2 fallback only swaps a single `BinaryExpression`
   node's two operands; recognizing this would require comparing/hashing ordinary `Add`/`Multiply` chains as
   associative-commutative MULTISETS of terms - ambiguous term-to-term matching (not simple positional or
   single-swap comparison), interaction with `ParameterBindingContext`'s bound-parameter tracking for
   sub-terms that are themselves lambdas, and `GetHashCode` consistency - a materially larger capability
   change than any of rounds 1-5's narrow, bounded fixes, and not one to take on as a "just also fix this"
   addendum to an already-five-round review cycle. Decision: DEFER, and make the scope boundary explicit
   rather than leave it an unspecified gap - matching the reviewer's second offered resolution path.
   `ExpressionComparer.BinaryEqual`'s XML remarks now say so explicitly ("Explicit scope boundary (S4 review,
   round 5): NOT a general n-ary restoration" paragraph). Characterization tests added (asserting the
   CURRENT, decided behavior, not a requirement):
   `ExpressionComparerTests.FreeParameters_ThreeTermAdditionPermutation_PreservesPreS4ComparerBehavior` and
   its multiplicative counterpart (renamed in round 8 to `..._CharacterizesPostS4ScopeBoundary`: the original
   name was itself backwards - it asserted `false`, i.e. that the comparer does NOT preserve pre-S4 behavior
   for this shape, the opposite of what the name said). A full associative-commutative comparer/hasher for
   such chains, if ever wanted, belongs in its own dedicated stage/PR, not folded into S4's closeout.

**Validation performed after round 5 (2026-09-22):** `ExpressionSimplifierStructuralCanonicalizationTests`:
41/41 passed. `ExpressionComparerTests`: 53/53 passed. Full `UtilsTest/Mathematics/Expressions` namespace:
453/453 passed. Full `UtilsTest.Unit`: 7665/7665 passed, 0 skipped. Full `UtilsTest.Functional`: 383/383
passed (one transient failure in `DllMapperTests.MapFromInterfaceInIsolatedWorkerTest` during a FIRST run
that raced four validation suites/builds in parallel - a known isolated-worker/named-pipe flakiness under
resource contention in this environment, unrelated to this change - did not reproduce on a clean sequential
re-run). Full `UtilsTest.Security`: 225/228 passed, 3 skipped (same three pre-existing, unrelated,
platform-gated tests). Release build of `Utils.sln`: succeeded, no errors.

#### S4 review fixes, round 6 (2026-09-22) — self-review (`/code-review high`) at commit `6194ed14`

A self-review pass (`/code-review high`, 8 finder angles, 9 deduplicated candidates, all verified) found one
real remaining S4 defect, confirmed one already-known/deliberately-deferred item is not actually observable,
strengthened two tests that had silently stopped proving what their names claim, and made two small,
low-risk documentation/reuse cleanups. Fixed on the same branch.

1. **`FinalizeExpression` called `CanonicalizeAdditiveExpression`/`CanonicalizeMultiplicativeExpression`
   unconditionally, unlike every other S4 integration point in this class** (`Transform`, `PrepareExpression`,
   `RebuildUnaryExpression`, `RebuildLambdaExpression`, `OnEnterLambdaScope`, `OnExitLambdaScope`, all gated
   to `GetType() == typeof(ExpressionSimplifier)`). Since `OnEnterLambdaScope`/`OnExitLambdaScope` no-op for
   any other runtime type, the ambient lexical-scope stack these two canonicalization methods read via
   `CaptureLexicalScopeSnapshot()` was NEVER populated for a subclass's own traversal - so every bound
   `ParameterExpression` a subclass's canonicalization encountered was silently misclassified as free (ties
   by declared `Type` only, stable-sort source order preserved instead of declaration-position reordering).
   Verified directly: `new MinimalDerivedSimplifier().Simplify((p0, p1) => p1 + p0)` (a zero-override
   subclass) kept `p1 + p0` unchanged instead of reordering to `p0 + p1` the way the exact built-in type does
   for the identical source lambda. This is a real canonicalization-quality regression introduced by S4 with
   no comparable pre-S4 counterpart (the removed `ToString()`-based ordering needed no ambient state, so it
   worked identically for every subclass) and had no test coverage for any subclass processing a bound
   lambda through these two rules. Fixed by gating the same way every other S4 integration point already is:
   a subclass now falls through to the historical `CopyExpression(e, parameters)` path for `Add`/`Subtract`/
   `Multiply` nodes reaching this fallback, exactly like every other node kind it does not specifically
   canonicalize - operands simply keep their original source order rather than being reordered from an
   incomplete (bound-as-free) view of the enclosing scope. A conservative "commutative reordering is
   skipped", not a correctness bug, consistent with this class's established exact-type-only S4 policy.
   Regression: `DerivedSimplifier_BoundAddition_DoesNotMisclassifyBoundParametersAsFree` in
   `ExpressionSimplifierStructuralCanonicalizationTests` (verified to fail without the fix). This also
   changed the observable result of an EXISTING test,
   `ExpressionTransformationRuleBranchTests.Simplify_NegateWithSubstraction_DirectRuleBody_RewritesOperands`
   (which uses `ExposedSimplifier`, a subclass, specifically to invoke a protected rule body directly): that
   rule body's own `TransformCore` recursion used to incidentally reach the now-gated canonicalization too,
   rebuilding its `Subtract(y, x)` result into `Add(y, Negate(x))`; post-fix it correctly stays
   `Subtract(y, x)` (same compiled value, different but now-correct shape). Updated that test's assertion and
   added a remark explaining why, rather than leaving a misleading expectation in place.
2. **Confirmed non-issue, already known and deliberately deferred (round 4's own "Noted but deliberately NOT
   fixed this round" item): `ConstantKey` still ties for two SEPARATELY-BOXED numeric constants sharing the
   exact SAME value and the exact SAME declared type** (e.g. two independently-boxed `object`-declared
   `1.0`s), since `ExpressionComparer.ConstantsEqual`'s safe (additive-grouping) path falls back to
   `ReferenceEquals` for these, while the order key's declared/runtime-type tie-breaks find no difference on
   either axis and tie. Verified directly this does NOT translate into an observable
   `ExpressionComparer.Default` regression, unlike the round 3-5 findings: the PUBLIC (non-safe) comparer
   path calls `1.0.Equals(1.0)`, which is `true` regardless of which boxed instance ends up on which side, so
   positional comparison already succeeds without ever needing the commutative-swap fallback - both reversed
   source orderings of such a pair are correctly reported equal by `ExpressionComparer.Default` even though
   their canonical trees are not necessarily identical. No code change; added
   `ConstantOrdering_SameDeclaredTypeDistinctlyBoxedEqualNumericConstants_PublicComparerStillAgrees` as
   permanent evidence for this conclusion, closing the loop on round 4's deferred item with a verified answer
   rather than an assumption.
3. **Two tests named for what canonicalization does were only checking `ExpressionComparer.Default` equality,
   which - because of round 2's own commutative-operand fallback for ordinary `Add`/`Multiply` - would keep
   passing even if canonicalization were silently disabled entirely.**
   `Simplify_AddReachingFallback_StillCanonicalizes`/`Simplify_MultiplyReachingFallback_StillCanonicalizes`
   in `ExpressionSimplifierFinalizationTests` asserted only `Assert.AreEqual(result1, result2,
   ExpressionComparer.Default)` plus a compiled-value check - both of which are satisfied by ordinary
   commutativity regardless of whether real operand reordering happened. Strengthened with a direct
   structural check (`FirstDeclaredParameterIsOnLeft`) proving the first-declared parameter actually ends up
   on the Left in BOTH results (including the one requiring a real swap), so a future regression that
   silently disables `CanonicalizeAdditiveExpression`/`CanonicalizeMultiplicativeExpression` would be caught
   here specifically, not only by the (less targeted) `ExpressionComparer.Default` equality these tests
   already had.
4. **Minor documentation/reuse cleanups, no behavior change:** `AdditiveGroupingEqualityComparer.Equals`/
   `GetHashCode` (both public members on an internal, IEqualityComparer-contract-bearing type) gained XML
   docs per `AGENTS.md`, including an explicit note that the two must stay classification-consistent with
   each other. `AnnotatedAdditiveTerm`'s doc comment overclaimed that everything it holds is "computed once
   per term rather than recomputed on every pairwise comparison" - true for `.Key`'s own use in the final
   `.ThenBy(term => term.Key)` tie-break, but NOT true for `CompareAdditiveGroupingOrder`'s primary-sort use
   of `Group.Opaque`, which for an opaque term IS the same expression `.Key` was already built from, yet gets
   rebuilt from scratch via `ExpressionCanonicalOrder.Compare` on every pairwise comparison anyway; corrected
   the doc to say so precisely and left the actual (construction-time-only, not correctness-affecting)
   inefficiency for S5, consistent with the roadmap's own S4/S5 boundary. `MethodCallKey.CompareSameRank`'s
   hand-rolled element-wise-plus-length-tie-break loop over its argument-key array was replaced with
   `Utils.Collections.EnumerableComparer<KeyNode>.Default` (an existing, already-tested, semantically
   identical generic helper `KeyNode`'s own `IComparable<KeyNode>` makes directly usable here) rather than
   keeping a duplicate of the same algorithm to maintain independently.

**Validation performed after round 6 (2026-09-22):** `ExpressionSimplifierStructuralCanonicalizationTests`:
43/43 passed. Full `UtilsTest/Mathematics/Expressions` namespace: 455/455 passed. Full `UtilsTest.Unit`:
7667/7667 passed, 0 skipped. Full `UtilsTest.Functional`: 383/383 passed. Full `UtilsTest.Security`: 225/228
passed, 3 skipped (same three pre-existing, unrelated, platform-gated tests). Release build of `Utils.sln`:
succeeded, no errors. All four suites run sequentially this round (not in parallel), after round 5's transient
parallel-contention flake, to keep the validation record clean.

#### S4 review fixes, round 7 (2026-09-22) — PR #600 sixth human review pass

A sixth human review pass at commit `6ab0ab55` found one real remaining S4 defect (a non-transitive
metadata tie-break, unrelated to round 6) and correctly identified that round 6's own subclass fix was both
under-tested (its test could not actually distinguish the bug from the fix) and the wrong shape of fix
entirely (it traded a correctness bug for a capability loss, and required editing a pre-existing, correct
test to match - something `AGENTS.md` asks not to do). Both addressed on the same branch.

1. **`CompareFinalMemberTiebreak` was not a consistent total preorder: which dimension (metadata token,
   module name, or assembly name) decided a comparison depended on the SPECIFIC PAIR being compared, not on
   a fixed priority.** For two members that both had a token and it differed, token decided; otherwise, for
   two members that both had a module name, module decided; otherwise assembly decided. Three members with
   different combinations of available dimensions can then form a genuine 3-cycle (A vs C decided by token,
   A vs B and B vs C each decided by module, with token order and module order disagreeing) - breaking the
   total order `OrderBy` requires, so `Simplify()`'s result could depend on incidental pairwise comparison
   order for expressions embedding such members. There was also a conceptual problem independent of the
   cycle: a `MetadataToken` is only meaningful WITHIN its own module, so comparing it before module identity
   is established to match compares values that can belong to entirely different metadata spaces. Fixed by
   making the tie-break a FIXED lexicographic tuple - assembly, then module, then token, each dimension
   checking "is it available" before "what is its value" and falling through to the next dimension only on
   an exact tie - evaluated in this same order for every pair, which is provably transitive (a lexicographic
   comparison over dimensions that are each individually transitive is always transitive) and also resolves
   the conceptual ordering problem (token, now the FINEST-grained dimension, is only ever compared once
   module identity already matches). Regression:
   `CompareMethod_MetadataTiebreak_AssemblyOrderTakesPriorityOverContradictingTokenOrder`, which bakes two
   real, owner-less "global" methods (via `ModuleBuilder.DefineGlobalMethod`/`CreateGlobalFunctions`, so they
   have genuine `MetadataToken`s while still having `DeclaringType == null` like a `DynamicMethod`) in two
   dynamic assemblies engineered so assembly-name order and metadata-token order deliberately DISAGREE
   (verified to fail without the fix - the old code compared by token first and got the opposite answer). A
   genuine 3-member cyclic-order reproduction was attempted first but abandoned: on this runtime, every
   dynamically-created module reports the identical literal name `"<In Memory Module>"` regardless of which
   assembly it belongs to, so two baked global methods (in different assemblies) can never be distinguished
   by module name alone, which turned out to remove enough degrees of freedom that a true 3-cycle could not
   be constructed with real `Reflection.Emit` objects on this runtime - the two-member,
   assembly-versus-token test above still directly and reliably exercises the actual dimension-priority
   change, and the fix's transitivity is additionally guaranteed structurally (not merely by this one
   example) by the fixed-tuple-comparison shape itself.
2. **Round 6's subclass fix is reworked: the actual root cause is fixed instead of worked around.** Round 6
   gated `FinalizeExpression`'s `CanonicalizeAdditiveExpression`/`CanonicalizeMultiplicativeExpression`
   dispatch to the exact built-in `ExpressionSimplifier` runtime type, since `OnEnterLambdaScope`/
   `OnExitLambdaScope` (which populate the ambient scope those two methods depend on) were themselves
   exact-type-only - so a subclass would otherwise misclassify its own bound parameters as free. Two problems
   with that fix, both raised by this review round: (a) its regression test,
   `DerivedSimplifier_BoundAddition_DoesNotMisclassifyBoundParametersAsFree`, asserted operands stayed in
   SOURCE order - but for two SAME-TYPE parameters, "misclassified as free" (ties, stable sort preserves
   source order) and "canonicalization skipped entirely" (round 6's own fix) produce the IDENTICAL observable
   result, so the test could not actually distinguish the bug from the fix (confirmed: reverting only the
   `FinalizeExpression` gate while leaving everything else in place still passed the test). (b) The fix
   itself traded one problem for another: pre-S4, a subclass got FULL, correct canonicalization (the removed
   `ToString()`-based ordering needed no ambient state, so it worked identically for every subclass); round
   6 made a subclass lose additive/multiplicative canonicalization ENTIRELY instead of just fixing the
   bound/free misclassification - a new, observable capability loss for any `ExpressionSimplifier` subclass,
   which also forced editing a pre-existing, correct test
   (`ExpressionTransformationRuleBranchTests.Simplify_NegateWithSubstraction_DirectRuleBody_RewritesOperands`)
   to match the new, degraded behavior, contrary to `AGENTS.md`'s "do not modify existing tests unless adding
   new functionality" (this was a behavior-driven edit, not a new-functionality one). Fixed for real this
   round: `OnEnterLambdaScope`/`OnExitLambdaScope` (and `Transform`'s ambient-scope reset boundary, round 4's
   fix) are now unconditional - unlike the reconstruction-fidelity guards on `RebuildLambdaExpression`/
   `RebuildUnaryExpression` (which preserve genuine pre-S4 historical behavior for a subclass), these two
   scope-tracking hooks are NEW to S4 with no historical behavior to preserve, and being `internal`, only a
   same-assembly (or `InternalsVisibleTo`) subclass could ever reach them regardless of gating - so removing
   the gate exposes no new public surface. `FinalizeExpression`'s canonicalization dispatch is therefore back
   to unconditional too (its pre-round-6 shape), and
   `Simplify_NegateWithSubstraction_DirectRuleBody_RewritesOperands` is reverted to its ORIGINAL, unmodified
   assertion (`ExpressionType.Add`) - it was correct all along. The round-6 test is renamed and rewritten to
   assert what actually needs proving: `DerivedSimplifier_BoundAddition_CanonicalizesIdenticallyToExactType`
   verifies a zero-override subclass reorders `(p0, p1) => p1 + p0` to `p0 + p1`, matching the exact type's
   own behavior for the identical source lambda (verified to fail - `p0` was not on the Left - when only the
   `OnEnterLambdaScope`/`OnExitLambdaScope`/`Transform` gates are reverted to round-6/earlier, confirming this
   version DOES distinguish the bug from the fix, unlike its round-6 predecessor).

**Validation performed after round 7 (2026-09-22):** `ExpressionSimplifierStructuralCanonicalizationTests`:
44/44 passed. Full `UtilsTest/Mathematics/Expressions` namespace: 456/456 passed. Full `UtilsTest.Unit`:
7668/7668 passed, 0 skipped. Full `UtilsTest.Functional`: 383/383 passed. Full `UtilsTest.Security`: 225/228
passed, 3 skipped (same three pre-existing, unrelated, platform-gated tests). Release build of `Utils.sln`:
succeeded, no errors. All four suites run sequentially.

#### S4 review fixes, round 8 (2026-09-22) — PR #600 seventh human review pass

A seventh human review pass at commit `3c7404fc` found one real remaining S4 defect (round 7's own fix was
incomplete) and several documentation inaccuracies left behind by earlier rounds. Fixed on the same branch.

1. **`CompareFinalMemberTiebreak` compared modules by `Module.Name` text, which does not reliably identify
   a module.** Round 7 fixed the tie-break's dimension ORDER (assembly, then module, then token) but the
   "module" dimension itself was still just `Module.Name` - a display string, not the module's actual
   identity. A `MemberInfo.MetadataToken` is meaningful only in combination with its actual `Module`, not
   with that module's name text specifically; since `Module.Name` is not guaranteed unique (every
   dynamically-created module on this runtime reports the identical literal `"<In Memory Module>"`,
   regardless of which assembly it belongs to - confirmed empirically while building this round's test), two
   different modules from two different builds could share an identical assembly-name string, an identical
   module-name string, AND an identical token value while genuinely representing different metadata - the
   tie-break would then conservatively tie (`0`) on a pair it could and should have distinguished. Fixed by
   adding `Module.ModuleVersionId` (a GUID the runtime generates to uniquely identify one physical module
   instance) as a dimension between module name and metadata token - `TryGetModuleVersionId`, guarded the
   same defensive way as the other `TryGet*` helpers. `Guid.CompareTo` does not order lexicographically by
   displayed hex text, but it is still a valid, deterministic total order over the GUID's raw bytes, which is
   all determinism/transitivity requires here. A residual, now explicitly documented limit:
   the SAME physical assembly file loaded twice (e.g. into two different `AssemblyLoadContext`s) produces two
   `MemberInfo` instances sharing an identical assembly name, module name, `ModuleVersionId` AND token, since
   the MVID is embedded in the file's own metadata and travels with every copy of the same build - this
   tie-break's contract is "distinguish two members by their AVAILABLE STRUCTURAL METADATA", not "always
   distinguish the exact runtime identity", and this is now stated explicitly in
   `CompareFinalMemberTiebreak`'s remarks rather than left implicit. Regression:
   `CompareMethod_MetadataTiebreak_ModuleVersionTakesPriorityOverSameNameSameToken` (two baked global methods
   in two dynamic assemblies sharing identical assembly-name text, module-name text, AND metadata token,
   distinguishable only by `ModuleVersionId`; verified to fail - tie to `0` - without the fix) plus an
   end-to-end counterpart, `CompareExpression_CallsOfMethodsDistinguishedOnlyByModuleVersion_OrderDeterministically`,
   exercising `ExpressionCanonicalOrder.Compare` directly on `Call(methodOne, x)`/`Call(methodTwo, x)` nodes
   (not through a full `Simplify()` call: an owner-less method routed through the full pipeline hits the
   same unrelated, pre-existing `ExpressionCallSignatureAttribute.Match` null-`DeclaringType` gap already
   noted on `CompareMethod_TwoDynamicMethodsWithIdenticalSignature_DoesNotThrow` - a different, out-of-scope
   bug the reviewer's suggested literal `Simplify()`-based end-to-end test would also have hit).
2. **Documentation cleanup**, all in files this branch already touches, no behavior change:
   `ExpressionSimplifier._lexicalScopeStack`'s doc comment still said "for the exact built-in
   `ExpressionSimplifier` runtime type only", stale since round 7 made the hooks unconditional - corrected.
   `ExpressionCanonicalOrder`'s class-level and `CompareType`'s own XML remarks still described the final
   tie-break as `MetadataToken`/`Module`/`Assembly` (the PRE-round-7 order) and called reaching it "practically
   unreachable... since the CLR does not allow two distinct types with an identical fully-qualified name to
   coexist" - true only within a single load context, not across two different assemblies/builds loaded side
   by side (e.g. via `Assembly.LoadFile`, which does not participate in the default identity-based binding
   cache) - corrected to describe the actual, current dimension order and to stop overclaiming
   unreachability. `CompareType`'s summary also implied object identity/reference order was used as a
   "last-resort deterministic tie-break", when the actual implementation never uses it as one (a tie
   conservatively returns `0`, never a reference-derived value) - reworded. The roadmap's own S4-progress
   "Files changed" summary for `ExpressionCanonicalOrder.cs` carried the same stale claim - given a
   forward-pointer to this round instead of being silently rewritten, preserving the historical record.
   Finally, `ExpressionComparerTests.FreeParameters_ThreeTermAdditionPermutation_PreservesPreS4ComparerBehavior`
   (and its multiplicative counterpart, round 5) asserted `Assert.IsFalse` while named "Preserves..." - backwards,
   since its own doc comment explains the pre-S4 comparer returned `true` for this shape; renamed to
   `..._CharacterizesPostS4ScopeBoundary`, with every cross-reference (`ExpressionComparer.BinaryEqual`'s XML
   remarks, this roadmap file) updated to match.

**Validation performed after round 8 (2026-09-22):** `ExpressionSimplifierStructuralCanonicalizationTests`:
46/46 passed. `ExpressionComparerTests`: 53/53 passed. Full `UtilsTest/Mathematics/Expressions` namespace:
458/458 passed. Full `UtilsTest.Unit`: 7670/7670 passed, 0 skipped. Full `UtilsTest.Functional`: 383/383
passed. Full `UtilsTest.Security`: 225/228 passed, 3 skipped (same three pre-existing, unrelated,
platform-gated tests). Release build of `Utils.sln`: succeeded, no errors. All four suites run sequentially.

### S5 — Construction-performance cleanup

Only after the correctness/structure stages above, re-profile construction-time allocations and CPU cost in the simplifier.

Potential remaining areas include:

- additive `OrderBy` / `ThenBy` / `ThenBy` / `ToList` / `GroupBy` pipeline;
- repeated key computation - concretely, `CompareAdditiveGroupingOrder`'s primary-sort comparator rebuilds a
  full `ExpressionCanonicalOrder` key from scratch (via `ExpressionCanonicalOrder.Compare`) for both operands
  on every pairwise comparison, even for an "opaque" term whose key `AnnotatedAdditiveTerm.Key` already holds
  precomputed (see S4 review round 6's finding 4) - turning an O(n) key-construction cost into an O(n log n)
  one across the sort;
- intermediate group/list materialization;
- `ExpressionComparer` temporary arrays and searches;
- other LINQ/reflection scaffolding still present on frequently used construction paths.

Construction optimizations should be accepted only when they do not weaken the symbolic contract or complicate the later execution optimizer. Prefer small, benchmarked and causally isolated changes like PRs #577-#589.

#### S5 progress (2026-09-23) — P1 implemented; P2 benchmarked and rejected

Baseline for this stage: `master` at `4550b3614b7ce05a23b1da99d379bfdf42d2c6ad` (S4 review round 8 / PR #600
merge), matching `origin/master` at the start of this work — no rebase was needed.

**Benchmark methodology.** No permanent BenchmarkDotNet project exists for this code, consistent with prior
performance PRs #577-#589. A standalone temporary console harness (not part of this repository; built and
run from outside the working tree, referencing `Utils.csproj` via `ProjectReference`) measured, for term
counts n=2/8/32/128:

1. a **micro** scenario reflecting directly into the private
   `ExpressionSimplifier.CanonicalizeAdditiveExpression`/`CanonicalizeMultiplicativeExpression` methods with a
   pre-built n-term chain, isolating the sort/group mechanism this stage targets from the rest of the
   `Transform` pipeline;
2. a **public end-to-end** scenario calling `new ExpressionSimplifier().Simplify(...)` on the same term
   families, capped at n=2/8 (see "End-to-end scaling was not usable beyond n=8" below).

Five term families were covered: (1) opaque parameters/compound terms, (2) `double.Sin`/`Cos`/`Tan`
`MethodCallExpression` terms, (3) `Power(MethodCall, exponent)` terms, (4) a mix of positive and
`Negate`-wrapped terms, (5) multiplicative factors (an explicit "should be unaffected" control, since this
stage's P1 change does not touch `CanonicalizeMultiplicativeExpression`), plus (6) a bound-lambda-parameter
end-to-end scenario exercising S4 scopes. Each scenario ran a warm-up phase then 15-21 measured rounds, each
round batched (to amortize `Stopwatch`/timer resolution noise) and measuring both `Stopwatch` elapsed time and
`GC.GetAllocatedBytesForCurrentThread()` deltas; the table below reports the median time and the (fully
deterministic, byte-identical run-to-run) median allocation. Machine: Windows 11, .NET 8.0.31 (`Utils.csproj`
target), 20 logical CPUs, workstation GC, single-threaded, sequential (never parallel/concurrent) baseline vs.
candidate runs from the same machine state.

**End-to-end scaling was not usable beyond n=8.** A raw, left-associated n-term source expression makes
`Transform`'s bottom-up traversal canonicalize EVERY nesting level, and pre-existing (not S5-introduced)
factoring rules such as `AdditionOfEqualsElements` call the PUBLIC `ExpressionComparer`, which itself
re-invokes `Simplify()` on its operands — a real, S4-review-documented (round 6, "S4-unrelated" `Comparer`
re-simplification hazard already noted for every `*OfEqualsElements` rule) construction-cost multiplier
entirely unrelated to this stage's P1/P2 hotspots. Measured directly on the pre-S5 baseline: end-to-end
`Simplify()` at n=8 already costs several to tens of milliseconds and multiple megabytes per call (see the
table below); n=32/128 end-to-end was therefore dropped from the benchmark matrix as unreasonably slow to run
repeatedly, consistent with this stage's own "prefer small, benchmarked and causally isolated changes"
guidance — a benchmark whose per-call cost is dominated by an unrelated hazard would not isolate this PR's
change. This is a separate, pre-existing hazard, out of scope for this PR; it is left as a documented S5
follow-up candidate (see "S5 follow-ups" below) rather than folded into this change.

**P1 — additive-sort key reconstruction (confirmed hotspot, fixed).** Exactly the hotspot described by the
roadmap: `CompareAdditiveGroupingOrder`'s primary-sort comparator rebuilt a complete
`ExpressionCanonicalOrder.KeyNode` tree from scratch, via `ExpressionCanonicalOrder.Compare`/`.BuildKey`, for
BOTH operands on EVERY pairwise comparison the O(n log n) sort performs — for an opaque term this reconstructs
the exact same key `AnnotatedAdditiveTerm.Key` already holds; for a function-like term, `CompareArgumentLists`
similarly rebuilt every argument's key from scratch per comparison.

*Fix* (`Utils/Expressions/ExpressionCanonicalOrder.cs`, `Utils/Expressions/ExpressionSimplifier.cs`):

- `ExpressionCanonicalOrder.BuildKeys(IReadOnlyList<Expression>, IReadOnlyList<ParameterExpression[]>)` (new,
  `internal static`) builds one `KeyNode` per element under one shared working scope list, instead of the N
  separate scope-list allocations `BuildKey` called N times would cost.
- `AnnotatedAdditiveTerm` (the per-term annotation already built once per `CanonicalizeAdditiveExpression`
  call) gained a precomputed `ArgumentKeys` field: for a function-like term, each argument's complete key,
  built once via `BuildKeys`; `null` for an opaque term (which already reuses its own precomputed `Key`).
- `CompareAdditiveGroupingOrder` now takes two `AnnotatedAdditiveTerm` values directly and consumes only
  their precomputed `Key`/`ArgumentKeys` — for an opaque term, `x.Key.CompareTo(y.Key)` (provably the same
  value `ExpressionCanonicalOrder.Compare(x.Group.Opaque, y.Group.Opaque, scopes)` would have produced, since
  `Group.Opaque` IS the term `Key` was built from); for a function-like term,
  `CompareArgumentKeyLists(x.ArgumentKeys!, y.ArgumentKeys!)` compares precomputed `KeyNode`s directly
  (`KeyNode.CompareTo`) instead of rebuilding them.
- `OrderBy`/`.ThenBy`/`.ThenBy`/`.ToList()`, `GroupBy`, `AdditiveGroupingEqualityComparer`, `GroupEquals`/
  `GroupHash`, `ClassifyForAdditiveGrouping`, and `CanonicalizeMultiplicativeExpression` are all **unchanged**
  — this PR's production diff is confined to the primary-sort comparator and its inputs.

*Complexity.* Before: O(n log n) `KeyNode`-tree reconstructions across the sort (each comparison rebuilding
both operands' keys from scratch). After: O(n) key construction (once per term at annotation time) plus O(n
log n) cheap `KeyNode.CompareTo` calls over already-built trees.

**P2 — GroupBy re-classification (benchmarked and REJECTED).** The roadmap's second candidate: reuse
`AnnotatedAdditiveTerm.Group` in the `GroupBy` step so `AdditiveGroupingEqualityComparer` would not call
`ClassifyForAdditiveGrouping` a second time per term. Implemented as an `IEqualityComparer<AnnotatedAdditiveTerm>`
variant (`GroupBy(static term => term, ...)` instead of `GroupBy(static term => term.Term, ...)`) and
benchmarked against the P1-only candidate. Result: measurably WORSE at n=32/128 across every family (e.g.
family 1, n=128: 84.36us/140386B P1-only vs. 95.27us/146530B with P2 added; family 3, n=32: 61.86us/51168B
vs. 81.14us/52704B), including a real allocation regression, not just noise. Likely explanation (consistent
with the measured allocation increase, not independently isolated/profiled beyond this benchmark):
`AnnotatedAdditiveTerm` is a five-field struct (including the nested `AdditiveGroupClass`), and copying it
repeatedly through `GroupBy`'s internal `Lookup<TKey,TElement>` storage plausibly costs more than the cheap
`ClassifyForAdditiveGrouping` re-run (a NodeType pattern match plus field reads, no allocation) it was meant
to avoid — `GroupBy`'s existing key/element storage already handles a plain `Expression` reference (8 bytes)
far more cheaply. **Rejected** regardless of the exact mechanism, on the measured numbers alone:
the shipped code keeps the original `Expression`-keyed `GroupBy`/`IEqualityComparer<Expression>` unchanged,
with an XML remark on `AdditiveGroupingEqualityComparer` recording this experiment and its numbers so it is
not silently retried.

**Other candidates from this stage's own "Potential remaining areas" list: not pursued.** After P1, the
remaining measured hotspot at scale is dominated by (a) the pre-existing end-to-end re-simplification hazard
already described above (out of scope), and (b) `ExpressionCanonicalOrder.BuildKey`'s per-call scope-list
allocation for the single-expression entry point — partially already addressed for the multi-argument case by
`BuildKeys` sharing one scope list (and, after review round 2 below, for the zero-argument case too); the
single-key `BuildKey` entry point itself was left unchanged since altering its signature would touch the many
other call sites (multiplicative ordering, the final `.ThenBy(term.Key)` tie-break) outside this PR's minimal
scope. `ExpressionComparer` temporary arrays/searches and reflection-metadata scaffolding (`CompareType`/
`CompareMethod`) were not touched: both would need the kind of static-cache/determinism/
`AssemblyLoadContext`-safety analysis this stage's own guidance calls for before introducing any new cache,
and neither showed up as a P1-comparable hotspot in this stage's own benchmark (the multiplicative control
family, which exercises the same `ExpressionCanonicalOrder` reflection-based comparisons as the additive
families, stayed flat/byte-identical between baseline and candidate at every size).

#### S5 review, round 2 (2026-09-23) — zero-argument fast path, wider-arity benchmark coverage

A review pass found one real construction-cost regression this stage's own benchmark had not covered (a
`MethodCallExpression` with zero arguments), asked for wider-arity benchmark coverage beyond the unary
`Sin`/`Cos`/`Tan` family already measured, corrected two inaccuracies in this file's own prose, and suggested
an additional test. All addressed on the same branch.

1. **`BuildKeys` allocated an unused working scope list for a zero-argument function-like term.** For a
   `MethodCallExpression` with no arguments (a niladic call), the pre-S5 baseline never built any argument
   key at all (`CompareArgumentLists`'s loop runs zero times over an empty list). Before this fix, S5's
   `BuildKeys(group.Arguments!, scopes)` still allocated its `List<ParameterExpression[]>` working scope copy
   unconditionally, before checking whether there was anything to iterate — genuinely new, entirely
   unamortized construction cost for this shape, the opposite of this stage's goal. Fixed: `BuildKeys` now
   fast-paths an empty `expressions` to `[]` (`Array.Empty<KeyNode>()`), before allocating anything. Measured
   directly (same standalone harness, n=128, a niladic static method call as the additive term): the
   unconditional-allocation version cost 98 706 B/call; the fast-pathed version costs 86 418 B/call — the
   ~96 B/term the wasted `List<ParameterExpression[]>` cost is gone. A small residual gap remained at this
   point against the true pre-S5 baseline (80 362 B/call) — attributable to the `AnnotatedAdditiveTerm`
   struct's per-element footprint growing to carry the new `ArgumentKeys` field THIS PR introduces (not an
   S4-established cost, and not yet the whole `AdditiveGroupClass` shrink round 3 below performs) — disclosed
   here rather than left implicit at the time. **Superseded by round 3 below**, which closes this gap
   entirely (and then some) by shrinking `AnnotatedAdditiveTerm` itself.
2. **Benchmark coverage was unary-only.** The original benchmark matrix only exercised `Sin`/`Cos`/`Tan`
   (one-argument calls). Re-run with three additional static test methods of arity 0/2/3 confirms the
   optimization's effect scales with argument count, in the direction expected from the architecture (more
   arguments per comparison means more redundant per-comparison key rebuilding eliminated):

   | Family (n=128), true pre-S5 baseline vs. post-round-2 candidate | Baseline time | Candidate time | Speedup | Baseline alloc | Candidate alloc | Alloc reduction |
   | --- | --- | --- | --- | --- | --- | --- |
   | Arity 0 (niladic) | 78.15 us | 90.94 us | ~0.9x (see finding 1) | 80 362 B | 86 418 B | ~0.93x (see finding 1) |
   | Arity 1 (`Sin`/`Cos`/`Tan`, already reported above) | 135.85 us | 86.37 us | 1.6x | 334 130 B | 157 794 B | 2.1x |
   | Arity 2 | 766.73 us | 312.56 us | 2.5x | 551 138 B | 232 738 B | 2.4x |
   | Arity 3 | 911.07 us | 531.74 us | 1.7x | 602 466 B | 307 682 B | 2.0x |

   Arity 0 is the one shape where this stage's change is not a clear win even after the round-2 fast path — a
   small, disclosed, structural overhead remains (finding 1) — but every other arity, including higher arities
   than originally benchmarked, shows the same large improvement pattern as the originally-measured unary
   family, confirming the optimization is not merely unary-specific.
3. **This file's own prose cited a "roadmap section 1"/"roadmap 4.1"/"section 10" and a French quote that do
   not exist in this roadmap document.** Those references were carried over from the external work-item
   prompt that requested this stage's work (which used that numbering/wording in its own instructions), not
   from this file's actual content — this file's own "S5 — Construction-performance cleanup" section has never
   used numbered subsections. Corrected throughout the S5-progress notes above to describe the actual
   "Potential remaining areas" bullets directly, in self-contained English, so this file no longer depends on
   an external, non-committed document to be understood.
4. **The P2-rejection note overstated confidence in the exact causal mechanism.** "Root cause: ..." was
   softened to "likely explanation (consistent with the measured allocation increase, not independently
   isolated/profiled beyond this benchmark)" — the benchmark numbers themselves are what justify the
   rejection; the struct-copy explanation is a plausible, unverified mechanism, not a proven one.
5. **Test suggestion, added:** `BuildKeys_MultipleArgumentsWithNestedLambdas_RestoresSharedScopeBetweenSiblings`
   in `ExpressionSimplifierAdditiveSortScaleTests` — reflects directly into `ExpressionCanonicalOrder.BuildKeys`
   itself (not `CanonicalizeAdditiveExpression`, and not multiple additive terms) with a three-element argument
   array `[lambda1, p, lambda2]`, where `lambda1`/`lambda2` are structurally alpha-equivalent nested
   `LambdaExpression`s each capturing the same OUTER bound parameter `p`, separated by a plain reference to
   `p` itself. This is the shape that specifically exercises `BuildKeys`' shared mutable working-scope list
   across successive sibling arguments (each nested lambda's `BuildLambda` call pushes/pops its own frame onto
   the SAME list `BuildKeys` passes to every argument in sequence): a bug that let one argument's nested-lambda
   scope leak into a later sibling argument's key would misclassify that sibling's captured outer parameter as
   bound at the wrong depth, making `lambda1`'s and `lambda2`'s otherwise-identical keys compare unequal.
   Verified this test fails (`CompareTo` returns `-1` instead of `0`) when `ExpressionCanonicalOrder.BuildLambda`'s
   scope-pop is deliberately, locally removed (reverted immediately after verification, never committed),
   confirming it exercises the property described.

**Validation performed after review round 2 (2026-09-23):** superseded by round 3 below; see the "Validation"
list further down, which reflects the final, post-round-3 code and test count.

#### S5 review, round 3 (2026-09-23) — shrink `AnnotatedAdditiveTerm`, cache the comparer, doc fixes

A third review pass confirmed round 2's fixes but flagged that round 2's own "residual gap" for arity 0
(finding 1 above) was real and avoidable, not an inherent cost, identified two more documentation
inaccuracies, and suggested one more (non-blocking) micro-optimization. Addressed on the same branch.

1. **`AnnotatedAdditiveTerm` carried a whole, now-mostly-unused `AdditiveGroupClass` per term.** After
   annotation, `CompareAdditiveGroupingOrder` only ever read two scalar fields off the stored classification
   (`IsFunctionLike`, `CategoryOrder`); `AdditiveGroupClass.Arguments`/`.Opaque` (two reference-type fields)
   were needed only transiently, while building `ArgumentKeys`/`Key` in the annotation loop, never afterward.
   Carrying the whole `AdditiveGroupClass` anyway meant every term paid for copying those two now-dead
   references through `List<AnnotatedAdditiveTerm>`/`OrderBy`/`GroupBy` for no benefit — the main/likely
   architectural cause behind round 2's arity-0 "residual gap", consistent with the measurements below (per
   the round-2 numbers, which showed the SAME roughly-constant per-term overhead at every arity, a small tax
   on every other family too). Fixed: `AnnotatedAdditiveTerm` now stores `IsFunctionLike`/`CategoryOrder`
   directly as two scalar fields instead of a nested `AdditiveGroupClass`; the annotation loop still calls
   `ClassifyForAdditiveGrouping` once per term as before (needed for `Arguments`/`Opaque` during annotation),
   but copies out only the two fields that survive it. Measured directly (same standalone harness): at n=128,
   EVERY additive family improved by the same ~15 400 B/call relative to the round-2 candidate - see the
   updated table below. This round also cached the comparer (finding 3 below) in the same commit, so the
   struct shrink was not isolated from that change in this measurement; the shrink is the far larger and more
   plausible contributor (a `Comparer<T>.Create` delegate/adapter allocation is on the order of tens of bytes
   once per `CanonicalizeAdditiveExpression` call, not per term, so it cannot explain a per-term, linearly
   n-scaling effect), but the two were not benchmarked separately. For arity 0 specifically, this closes
   round 2's residual gap entirely and then some: 86 418 B/call (round 2) → 67 962 B/call (round 3), now
   BELOW the true pre-S5 baseline's 80 362 B/call - the fast path plus this shrink together make even the one
   previously-regressed shape a net improvement.
2. **Round 2's "an S4-established per-term annotation design point" attribution was wrong.** `AnnotatedAdditiveTerm`
   itself (and its `Key` field) are S4-established; the `ArgumentKeys` field - and therefore the struct-growth
   cost round 2's finding 1 measured - was introduced by S5/this PR, not inherited from S4. Corrected in place
   above (see the "Superseded by round 3" note on that finding).
3. **`Comparer<AnnotatedAdditiveTerm>.Create(CompareAdditiveGroupingOrder)` was rebuilt on every
   `CanonicalizeAdditiveExpression` call**, even though `CompareAdditiveGroupingOrder` is `static` and captures
   nothing per-call (confirmed once `CompareAdditiveGroupingOrder` stopped taking a `scopes` parameter earlier
   in this stage). Cached as a `static readonly AdditiveGroupingOrderComparer` field instead, built once per
   process. A constant, easily-avoidable per-call allocation (the `Comparer<T>` wrapper plus its delegate) with
   no correctness implication either way; folded into this round since it was found alongside finding 1's
   investigation, not benchmarked in isolation as its own line item.
4. **Test name/description did not match what the round-2 test actually does.** The test suggested and added
   in round 2 was named `NestedLambdaArgument_AcrossMultipleFunctionLikeTerms_BuildsCorrectArgumentKeysUnderSharedScope`
   and described as covering "several function-like terms ... canonicalized in one
   `CanonicalizeAdditiveExpression` call" - it actually reflects directly into `ExpressionCanonicalOrder.BuildKeys`
   with a single three-element argument array, never calling `CanonicalizeAdditiveExpression` and never
   constructing more than one additive term. Renamed to
   `BuildKeys_MultipleArgumentsWithNestedLambdas_RestoresSharedScopeBetweenSiblings` and its description (both
   in the test file and in round 2's own write-up above) corrected to describe the actual shape exercised.
5. **Stale count/example fixes:** the class-level remark on `ExpressionSimplifierAdditiveSortScaleTests`
   still described only "Tests 1-3 .../Tests 4-5 ..." with no mention of the round-2-added sixth test - added
   a note describing test 6. The GitHub PR description was still entirely round-1 content (5 tests, stale
   counts, no arity/rebase information) - refreshed to match the current branch state. `BuildKeys`' own XML
   doc used `DateTime.Now` as its "niladic method call" example - `DateTime.Now` is a property, not a method
   call; replaced with `Guid.NewGuid()`.

**Updated benchmark results (micro scenarios, n=128; supersedes the round-1 table above for the `Utils`
production-code numbers — median of 15 rounds, byte-identical allocations across repeated runs).**

| Family (n=128) | True pre-S5 baseline | Round 3 candidate | Speedup | Baseline alloc | Candidate alloc | Alloc reduction |
| --- | --- | --- | --- | --- | --- | --- |
| 1 Additive-Opaque | 387.03 us | 82.97 us | 4.7x | 543 794 B | 124 978 B | 4.4x |
| 2 Additive-FunctionLike (arity 1) | 135.85 us | 87.37 us | 1.6x | 334 130 B | 142 386 B | 2.3x |
| 3 Additive-PowerWrapped | 215.12 us | 182.14 us | 1.2x | 382 866 B | 186 418 B | 2.1x |
| 4 Additive-MixedSign | 130.84 us | 89.76 us | 1.5x | 349 962 B | 154 186 B | 2.3x |
| 5 Multiplicative-Opaque (control, untouched code) | 25.28 us | 22.58 us | ~1.0x (noise) | 42 554 B | 42 554 B | 1.0x (byte-identical) |
| 6 FunctionLike arity 0 (niladic) | 78.15 us | 89.47 us | ~0.9x (time noise; see finding 1) | 80 362 B | 67 962 B | 1.18x (now BELOW baseline) |
| 7 FunctionLike arity 2 | 766.73 us | 360.93 us | 2.1x | 551 138 B | 217 330 B | 2.5x |
| 8 FunctionLike arity 3 | 911.07 us | 553.20 us | 1.6x | 602 466 B | 292 274 B | 2.1x |

Every family this PR's code touches now shows a consistent, unambiguous allocation reduction at n=128 (1.18x
to 4.4x) with no remaining regressed shape; the multiplicative control remains exactly byte-identical, and
arity-0 wall-clock time (the one figure still not a clear win) is noise-level (89.47 us candidate vs. 78.15 us
baseline, on a call that allocates a mere ~68 KB and takes well under 100 us either way - see "On timing
noise" above for why sub-100us medians in this environment are not fully trustworthy in isolation).

**Validation performed after review round 3 (2026-09-23):** superseded by round 4 below; see the
"Validation" list further down for the final numbers.

#### S5 review, round 4 (2026-09-23) — P2 re-tested against the shrunk `AnnotatedAdditiveTerm`; still rejected

A fourth review pass raised one substantive question - since round 3 shrank `AnnotatedAdditiveTerm`, the
exact struct round 1's P2 experiment measured as "too expensive to carry through `GroupBy`" no longer exists,
so round 1's rejection needed re-verifying against the current, smaller struct rather than being assumed
still valid - plus two documentation nits. Addressed on the same branch.

1. **P2 re-tested against the round-3 struct.** Reconstructed the same `IEqualityComparer<AnnotatedAdditiveTerm>`
   `GroupBy` variant round 1 tried (`GroupBy(static term => term, ...)` instead of
   `GroupBy(static term => term.Term, AdditiveGroupingEqualityComparer.Instance)`), adapted to read
   `IsFunctionLike`/`CategoryOrder` from the now-shrunk annotation directly and re-derive `Arguments`/`Opaque`
   from `Term` only where still needed for the actual structural equality/hash check (`GroupEquals`/`GroupHash`,
   unchanged). Benchmarked as a temporary, uncommitted local change (same standalone harness) against the
   round-3 shipped code, across families 1-3 and every size:

   | Family | n=2 | n=8 | n=32 | n=128 |
   | --- | --- | --- | --- | --- |
   | 1 Additive-Opaque (shipped → P2-retest) | 2 848 → 2 896 B | 8 560 → 8 752 B | 31 920 → 32 688 B | 124 978 → 128 050 B |
   | 2 Additive-FunctionLike (shipped → P2-retest) | 3 120 → 3 168 B | 9 648 → 9 840 B | 36 272 → 37 040 B | 142 386 → 145 458 B |
   | 3 Additive-PowerWrapped (shipped → P2-retest) | 3 808 → 3 856 B | 12 400 → 12 592 B | 47 280 → 48 048 B | 186 418 → 189 490 B |

   Every single cell regresses by EXACTLY 24 B per term (48 B at n=2, 192 B at n=8, 768 B at n=32, 3 072 B at
   n=128 - a perfectly linear, deterministic, family-independent per-term cost), confirming a real,
   reproducible allocation regression in the tested `AnnotatedAdditiveTerm`-keyed `GroupBy` variant,
   consistent with additional per-element storage cost rather than benchmark noise. Wall-clock time
   was statistically indistinguishable from the shipped code at every size (differences within the same
   run-to-run noise band documented above). **Conclusion: the rejection still holds.** The shrunk struct did
   roughly HALVE the absolute per-term regression (round 1 measured ~48 B/term against the pre-round-3 struct;
   round 4 measures ~24 B/term against the post-round-3 struct - consistent with a per-term key-storage cost
   that scales with struct size, exactly as the reviewer's hypothesis predicted), but it did not reverse the
   direction: `GroupBy`'s existing `Expression`-keyed (8-byte key) path remains strictly cheaper than the
   tested `AnnotatedAdditiveTerm`-keyed `GroupBy` variant, at every size and family measured, both before and
   after the round-3 shrink. The temporary comparer/call-site change used for this measurement was reverted immediately
   after; the shipped `GroupBy(static term => term.Term, AdditiveGroupingEqualityComparer.Instance)` is
   unchanged from round 3.
2. **Doc fix: stale test count.** The "Tests" summary near the end of this file's S5 section still said
   "new, 5 tests"; corrected to 6 and now names the round-2-added `BuildKeys_...` test explicitly.
3. **Doc fix: overstated causal claim, and one XML typo.** Round 3's "exactly the architectural root cause"
   claim for the struct-shrink's ~15 400 B/call improvement was softened to "the main/likely architectural
   cause ... consistent with the measurements", with an explicit note that round 3 ALSO cached the comparer
   in the same commit and the two changes were not benchmarked in isolation from each other (the comparer
   cache is a per-call, not per-term, allocation and so cannot itself explain a linearly n-scaling effect,
   making the struct shrink the far more plausible primary contributor - but this was reasoning, not a
   controlled isolation). A stray unescaped `"` in an XML doc comment (`<c>Opaque"</c>`) was also fixed to
   `<c>Opaque</c>`, and a following sentence reworded for clarity.

**Validation performed after review round 4 (2026-09-23):** see the "Validation" list below.

**Benchmark results (micro scenarios — the direct P1 target; median of 15-21 rounds, byte-identical
allocations across repeated runs). Historical: these are round 1's original numbers, kept for the audit
trail; see the round-3 table above for the current, final numbers.**

| Family (n=128) | Baseline time | Candidate time | Speedup | Baseline alloc | Candidate alloc | Alloc reduction |
| --- | --- | --- | --- | --- | --- | --- |
| 1 Additive-Opaque | 387.03 us | 85.16 us | 4.5x | 543 794 B | 140 386 B | 3.9x |
| 2 Additive-FunctionLike | 135.85 us | 86.37 us | 1.6x | 334 130 B | 157 794 B | 2.1x |
| 3 Additive-PowerWrapped | 215.12 us | 182.62 us | 1.2x | 382 866 B | 201 826 B | 1.9x |
| 4 Additive-MixedSign | 130.84 us | 92.13 us | 1.4x | 349 962 B | 169 594 B | 2.1x |
| 5 Multiplicative-Opaque (control, untouched code) | 25.28 us | 24.49 us | ~1.0x (noise) | 42 554 B | 42 554 B | 1.0x (byte-identical) |

| Family (n=32) | Baseline alloc | Candidate alloc | Alloc reduction |
| --- | --- | --- | --- |
| 1 Additive-Opaque | 102 496 B | 35 808 B | 2.9x |
| 2 Additive-FunctionLike | 72 880 B | 40 160 B | 1.8x |
| 3 Additive-PowerWrapped | 80 304 B | 51 168 B | 1.6x |
| 4 Additive-MixedSign | 71 368 B | 43 128 B | 1.7x |
| 5 Multiplicative-Opaque (control) | 11 064 B | 11 064 B | 1.0x (byte-identical) |

| Family (n=8) | Baseline time | Candidate time | Baseline alloc | Candidate alloc |
| --- | --- | --- | --- | --- |
| 1 Additive-Opaque | 32.97 us | 19.54 us | 15 360 B | 9 568 B |
| 2 Additive-FunctionLike | 23.43 us | 19.17 us | 13 296 B | 10 656 B |
| 3 Additive-PowerWrapped | 14.55 us | 34.20 us (noise; min 8.03/31.36 us) | 16 496 B | 13 408 B |
| 4 Additive-MixedSign | 6.19 us | 23.11 us (noise; both single-digit-to-low-20s us range across repeats) | 14 728 B | 11 416 B |
| 5 Multiplicative-Opaque (control) | 2.31 us | 5.12 us (noise, see below) | 3 192 B | 3 192 B (byte-identical) |

**On timing noise.** Wall-clock medians at n=8/32 show real run-to-run variance in this environment (observed
directly: a repeat run of the SAME P1-only build at n=32 measured 57.82us and, later, 73.06us for family 1 —
a ~25% spread from GC/scheduler noise alone), including for the untouched multiplicative control family
(2.31us baseline vs. 5.12-5.72us candidate at n=8, despite `CanonicalizeMultiplicativeExpression` not being
touched by this PR) — an artifact of shared-process GC state carried over from the immediately preceding
(differently-allocating) scenario runs, not a real regression. **Allocations are the trustworthy signal here**:
deterministic and byte-identical across repeated runs of the same build, they show a consistent, monotonic
reduction at every measured size for every family this PR's code touches, and an exact, byte-identical zero
change for the untouched multiplicative control at every size — the cleanest possible confirmation that this
change altered construction cost without altering behavior. The large, unambiguous n=128 time wins (1.2x-4.5x,
consistent across two independent full benchmark runs) corroborate the allocation trend once n is large enough
for the O(n log n) reconstruction this stage targets to dominate over environmental noise.

**Tests.** `UtilsTest/Mathematics/Expressions/ExpressionSimplifierAdditiveSortScaleTests.cs` (new, 6 tests):
large-N (16-term, and 8-pair/16-term power-wrapped) characterizations of the additive sort at a scale that
actually exercises the O(n log n) path this stage optimizes — bound function-like terms ordered by argument
declaration position, bound opaque terms ordered by declaration position (the `Key`-reuse path), power-wrapped
terms clustering by argument while the complete-key tie-break still distinguishes the exponent, free-parameter
stable-sort-order preservation when every canonical-order dimension ties (the invariant most at risk from a
naive `OrderBy`/comparator refactor), an adversarial (hostile-constant plus unsupported-node) large-term-set
regression proving no additive-grouping/ordering step executes user `Equals`/`GetHashCode`/`ToString`, and
(added in review round 2) `BuildKeys_MultipleArgumentsWithNestedLambdas_RestoresSharedScopeBetweenSiblings`,
reflecting directly into `ExpressionCanonicalOrder.BuildKeys` to prove its shared working-scope list is
correctly restored between successive sibling arguments. The three purely-structural sort tests reflect
directly into the private `CanonicalizeAdditiveExpression` (bypassing the unrelated end-to-end
re-simplification cost described above, matching this project's own precedent of reflecting into internal
canonicalization methods in `ExpressionSimplifierStructuralCanonicalizationTests`); the free-parameter and
adversarial tests use the public `Simplify(Expression)` path directly at a term count confirmed to run in
well under a second. Existing S3/S4 suites
(`ExpressionSimplifierStructuralCanonicalizationTests`, `ExpressionSimplifierAdditiveGroupingKeyTests`,
`ExpressionSimplifierFinalizationTests`, `ExpressionComparerTests`) were not modified and remain the primary
correctness oracle that this stage's change must keep green — see "Validation" below for exact counts.

**Validation performed (2026-09-23, after review round 4, in order; branch rebased onto `master` at
`1f874f9e0caa28e097060316a992cd5a4ce4fdbd` — PR #603, `Utils.NumberToString`-only, no file overlap with this
change — before review round 2's run; rounds 3 and 4 made no further rebase; round 4's own P2 re-test was a
temporary, uncommitted local change, reverted before this validation run):**

1. `ExpressionSimplifierAdditiveSortScaleTests` (6 tests: the original 5 plus
   `BuildKeys_MultipleArgumentsWithNestedLambdas_RestoresSharedScopeBetweenSiblings`, added in round 2 and
   renamed in round 3): 6/6 passed.
2. Full `UtilsTest/Mathematics/Expressions` namespace: 464/464 passed (458 pre-existing + 6 new).
3. Full `UtilsTest.Unit`: 7736/7736 passed, 0 skipped.
4. Full `UtilsTest.Functional`: 383/383 passed.
5. Full `UtilsTest.Security`: 225/228 passed, 3 skipped — the same three pre-existing, unrelated,
   platform-gated tests noted throughout S4 (`TryCreate_ReturnsNull_OnNonWindowsPlatform`,
   `VerifyAuthenticodeSignature_OnNonWindows_ThrowsPlatformNotSupportedException`,
   `HasValidAuthenticodeSignature_OnNonWindows_ThrowsPlatformNotSupportedException`).
6. Release build of `Utils.sln` (the full multi-project solution, not just `Utils.csproj`): succeeded, 0
   errors, 51 warnings — all pre-existing (`NU1603` package-version-resolution notices unrelated to `Utils`,
   and pre-existing nullable/cref warnings in `DrawTest`/`Fractals`, neither touched by this PR).
7. `Utils/Utils.csproj` remains on `<TargetFramework>net8.0</TargetFramework>`, unchanged.

**S5 follow-ups (deliberately left open — a small, benchmarked, causally-isolated change, not an attempt to
close every item in this stage's "Potential remaining areas" list in one PR):**

- The end-to-end nested-canonicalization/re-simplification construction-cost hazard described above
  (pre-existing, S4-review-documented, not introduced or fixed by this PR).
- `ExpressionCanonicalOrder.BuildKey`'s per-call scope-list allocation for the single-expression entry point
  — `BuildKeys` addresses the multi-argument case (and, after review round 2, the zero-argument case too); the
  single-key `BuildKey` entry point itself was left unchanged, since altering its signature would touch the
  many other call sites (multiplicative ordering, the final `.ThenBy(term.Key)` tie-break) outside this PR's
  minimal scope.
- The "intermediate group/list materialization" and "`ExpressionComparer` temporary arrays and searches" areas
  this stage's own list above already names — not shown to be a comparably significant hotspot by this PR's
  own benchmark (the multiplicative control family, which exercises the same `ExpressionCanonicalOrder`
  reflection-based comparisons, stayed flat/byte-identical between baseline and candidate at every size); any
  reflection-metadata or `ExpressionComparer`-context caching would additionally need the kind of
  `AssemblyLoadContext`/thread-safety/determinism analysis this stage's own guidance calls for before
  introducing any new cache, which is a separate, dedicated piece of work.

#### S5 progress (2026-09-23) — P3: batch the comparer re-simplification hazard in the high-fan-out factoring rules

**Baseline for this stage.** `origin/claude/s5-construction-performance-cleanup` at `e878c1a98502dadbac7d5fc67a92a34f13d05b35`
(the round-4 commit above; PR #604, base `master` at `1f874f9e0caa28e097060316a992cd5a4ce4fdbd`) — confirmed to be
an ancestor of the branch this work started from, and `master` had not advanced past `1f874f9e` by the time this
round's validation ran, so no further rebase was needed.

**Audit.** `ExpressionComparer.Equals(x, y)` (`Utils/Expressions/ExpressionComparer.cs`) performs, in order: (1) a
top-level `ReferenceEquals`/null check; (2) a root-`LambdaExpression` metadata check (`TailCall`/`Type`); (3)
`_expressionSimplifier.Simplify(x)`; (4) `_expressionSimplifier.Simplify(y)`; (5) structural `EqualsCore(...)`.
Both simplify calls run on every invocation that reaches step 3 — there is no early exit between them.
`ExpressionSimplifier` contained exactly 14 call sites for `ExpressionComparer.Default.Equals` before this round,
confirmed by direct enumeration: two single-comparison sites in `AdditionWithNegate` (one per overload), one
single-comparison site in `MultiplicationOfEqualsElements`, five in `AdditionOfEqualsElements`, and six in
`SubstractionOfEqualsElements` (matching the roadmap's original audit numbers exactly). `SubstractionWithNegate`,
`NegateWithSubstraction`, `SubstractionWithAddition`, `SubstractionWithSubstraction` use no comparer calls at all.
Per the roadmap's own instruction, only the two high-fan-out sites (`AdditionOfEqualsElements`,
`SubstractionOfEqualsElements`) were changed; the three single-comparison sites were left untouched, since a
per-call batching cache has no possible win when there is only one comparison to batch.

**Second-pass semantic dependency — characterized before any production change.** `PrepareBinary` transforms
each operand once, bottom-up, before a rule's own dispatch runs, but a rule that fires can return a newly-built
expression that `TransformCore` hands back immediately — it is not re-transformed to a `Simplify()` fixed point.
Two characterizations were built and run against the true pre-P3 baseline before any production code changed:

1. `(2*x + 3*x) + -(5*x)` (double `x`), through the already-existing, UNTOUCHED `AdditionWithNegate` site: the
   inner `2*x + 3*x` factors first, via `AdditionOfEqualsElements`, to the literal, not-yet-folded expression
   `(2 + 3) * x` (an `Add(Constant(2), Constant(3))` node as the coefficient, not a folded `Constant(5)`) — this
   is the exact value `TransformCore` hands back immediately, per the paragraph above. That unfolded `left`
   then reaches `AdditionWithNegate(BinaryExpression e, Expression left, UnaryExpression right)`, which calls
   `ExpressionComparer.Default.Equals(left, right.Operand)` — i.e. `Equals((2+3)*x, 5*x)` — and it is THIS call's
   own internal `Simplify()` of `(2+3)*x` (folding it to `5*x`) that lets the comparison recognize the two sides
   as equal. Confirmed empirically (standalone harness, not committed): the baseline's exact final result is the
   single numeric constant `0`.
2. An analogous shape reaching the ACTUAL rule this round modifies: `(2*x + 3*x) + 5*z` (distinct free
   parameters `x`, `z`). The inner `2*x + 3*x` again factors to the unfolded `(2+3)*x`, which becomes the OUTER
   `AdditionOfEqualsElements` call's own `left` operand — so `leftleft` is the literal `Add(Constant(2),
   Constant(3))`, not `Constant(5)`, when the outer call's OWN four-candidate comparisons run. Confirmed
   empirically that the baseline's exact final result is `(x + z) * (2 + 3)`: the coefficient is recognized as
   equal to the outer term's `Constant(5)` (via the comparer's own internal simplify-and-compare), the two
   variable terms are swapped out into a new `Add(x, z)`, and the still-literally-unfolded `(2 + 3)` survives,
   unmodified, as the factored-out second operand of the result.

**Critical warning verified experimentally (both directions).** A deliberately naive substitution of every
`ExpressionComparer.Default.Equals` call inside `AdditionOfEqualsElements` with
`ExpressionComparer.StructuralEqualsRaw` was applied directly to the production method (temporarily, as an
uncommitted local edit, reverted immediately after the observation below) and rebuilt: characterization #2 above
then produces `(5 * z) + ((2 + 3) * x)` instead — the rule no longer fires at all, because `StructuralEqualsRaw`
never simplifies its operands, so `Add(2, 3)` never gets the chance to be recognized as `5`. This proves the
second-pass dependency is real and that `StructuralEqualsRaw` is not a safe substitute, exactly as this stage's
"Critical warning" states. The same substitution was independently re-verified inside the FINAL implementation
(`FactorEqualityProbe.Equals` temporarily replaced with a bare `ExpressionComparer.StructuralEqualsRaw(x, y)`
call, no fast path, no simplification): 8 of the 11 new regression tests below failed under it (all of the
second-pass, unsupported-node-reflexivity, and hostile-constant tests — the three ordinary-shape tests were
unaffected, as expected), and all 11 pass again once reverted to the shipped implementation. Both experiments
were reverted before any commit; neither `StructuralEqualsRaw` call site inside `ExpressionSimplifier`'s
production code was changed by this round.

**Benchmark methodology.** A second standalone, out-of-repository console harness (same methodology as P1/P2:
`ProjectReference` to `Utils.csproj`, Release config, .NET 8.0.31, `Stopwatch` +
`GC.GetAllocatedBytesForCurrentThread()`, 15 measured rounds per size after warm-up, batched per round, median
reported). Families, all left-associated chains built to maximize the number of pairwise probes the two
high-fan-out rules perform per level:

- **A** — near-miss additive chain: `a_i * x` and `x * a_i` alternate by parity, so factor unification must try
  several swap branches per level (the "left-associated additive near-miss terms" family this stage's own plan
  calls for);
- **B** — the same shape through subtraction (`SubstractionOfEqualsElements`);
- **C** — an equal-term cancellation chain (`(k*x - k*x) + (k*x - k*x) + ...`), included as a family this
  change should NOT meaningfully affect (its dominant cost is the untouched `AdditionWithNegate`/cancellation
  path, not the two rules this round batches);
- **D** — the exact `(2*x + 3*x) + -(5*x)` second-pass characterization, as a single-call (not batch) timing;
- **E** — function-like/compound near-miss terms (`k * Sin(x)`), representative of the #604 end-to-end benchmark
  families;
- **F** — the same near-miss additive shape (family A) wrapped in a bound `Expression.Lambda`, exercising the S4
  lexical-scope boundary through the new probe's own `ExpressionComparer.SimplifyForComparison` calls.

Sizes n = 2, 8, 16, 32 for every family, plus a best-effort n = 64 for family A (the others were not attempted at
n = 64, consistent with this stage's "do not require n=128 if impractical" allowance — n = 32 already shows the
asymptotic trend clearly and n = 64 for every family would have cost more harness time than the result was worth).
Allocations were confirmed BYTE-IDENTICAL across repeated runs of the same build, for both the baseline and the
candidate (each measured twice); wall-clock medians show the same run-to-run GC/scheduler noise band documented
in the P1 round-4 entry above, most visible at n ≤ 8 — allocations, not time, are the trustworthy signal, exactly
as that entry argues.

**Diagnostic: nested `Simplify()` calls initiated by comparer equality checks.** A temporary counter (removed
before commit) was added once to `ExpressionComparer.Equals`'s two `Simplify()` calls (baseline) and once to the
new `SimplifyForComparison` (candidate), and run once against families A/B at every size:

| n | A (baseline → candidate) | B (baseline → candidate) |
| --- | --- | --- |
| 2 | 8 → 5 (−37.5%) | 10 → 5 (−50.0%) |
| 8 | 50 → 29 (−42.0%) | 64 → 29 (−54.7%) |
| 16 | 106 → 61 (−42.5%) | 136 → 61 (−55.1%) |
| 32 | 218 → 125 (−42.7%) | 280 → 125 (−55.4%) |

This directly attributes the allocation reduction below to fewer redundant `Simplify()` calls, not to an
unrelated side effect — the reduction is roughly constant (~40–55%) at every size, growing slightly with n
because near-miss chains at larger n contain proportionally more full-fan-out (five/six-comparison) rule
invocations.

**Benchmark results (median of 15 rounds; allocations byte-identical across repeated runs of the same build).
Historical — every table and figure from here through the end of the Family D paragraph below is round 5's
original measurement, taken against the round-5 (BEFORE round-6's fix) candidate. The "Cancellation" row's "1.0x
(noise)" label was itself a round-5 reporting mistake, corrected in round 6 (those bytes are byte-identical
across repeated runs, not noise). Round 6 re-measured n=8/n=32/n=64/`Cancellation` against its own fixed
candidate (see round 6's own table); round 6 ALSO re-measured n=2 and Family D specifically because round 6's
safety-scan overhead is a small, roughly-constant per-candidate cost that a tiny n=2 batch amortizes least well
of any size measured - see round 6's own "n=2 and Family D, re-measured" note for the corrected numbers. Kept
here unedited for the audit trail; do not re-cite the "noise" label or treat the n=2/Family D figures below as
the current numbers.**

| Family, n=8 | Baseline time | Candidate time | Baseline alloc | Candidate alloc | Alloc reduction |
| --- | --- | --- | --- | --- | --- |
| A NearMissAdditive | 121.28 us | 92.75 us | 79 753 B | 49 005 B | 1.63x |
| B NearMissSubtraction | 109.47 us | 70.56 us | 113 297 B | 50 797 B | 2.23x |
| C Cancellation (control) | 36.34 us | 37.14 us | 54 278 B | 54 710 B | see correction, round 6 |
| E FunctionLike | 92.34 us | 43.50 us | 98 361 B | 64 477 B | 1.53x |
| F BoundLambda | 30.73 us | 23.44 us | 80 353 B | 49 605 B | 1.62x |

| Family, n=32 | Baseline time | Candidate time | Baseline alloc | Candidate alloc | Alloc reduction |
| --- | --- | --- | --- | --- | --- |
| A NearMissAdditive | 407.02 us | 228.16 us | 1 460 834 B | 768 106 B | 1.90x |
| B NearMissSubtraction | 744.91 us | 285.43 us | 2 165 962 B | 776 042 B | 2.79x |
| C Cancellation (control) | 142.30 us | 134.97 us | 221 599 B | 223 183 B | see correction, round 6 |
| E FunctionLike | 983.73 us | 296.35 us | 1 538 482 B | 831 866 B | 1.85x |
| F BoundLambda | 783.17 us | 236.97 us | 1 462 010 B | 769 282 B | 1.90x |

| Family, n=2 | Baseline alloc | Candidate alloc | Note |
| --- | --- | --- | --- |
| A | 3 799 B | 3 895 B | +2.5% — see "Small-n regression" below |
| B | 4 103 B | 4 151 B | +1.2% |
| E | 7 637 B | 7 285 B | −4.6% |
| F | 4 245 B | 4 341 B | +2.3% |

| Family A, best-effort n=64 | Baseline time | Candidate time | Baseline alloc | Candidate alloc |
| --- | --- | --- | --- | --- |
| NearMissAdditive | 2893.64 us | 947.36 us (3.05x) | 5 983 400 B | 3 067 568 B (1.95x) |

Family D (single call, not a batch): 17.47 us / 14 274 B baseline → 8.67 us / 14 370 B candidate (time is
noise-level for a single sub-100us call; the small +0.7% allocation delta is the fixed cost of one unused
`FactorEqualityProbe`/backing `List` allocated by the INNER `AdditionOfEqualsElements(2x, 3x)` call, which never
grows past its initial capacity for this shape — negligible in absolute terms). The exact simplified shape is
byte-for-byte identical before and after this round's change: the single constant `0`.

**Small-n regression, disclosed rather than hidden.** At n=2, families A/B/F show a small (1–2.5%, tens of
bytes) allocation INCREASE, not a win: `FactorEqualityProbe`'s own `List<(Expression, Expression)>` (capacity 4)
is allocated once per rule invocation regardless of how many candidates end up cached, and at n=2 there are too
few rule invocations, each doing too little redundant work, for the avoided re-simplification to pay for that
allocation. This mirrors the exact shape of the P1 round-2 "arity-0" finding (a fixed per-call structural cost
that does not pay for itself on the smallest possible input) and is disclosed the same way rather than glossed
over. Every larger size (n ≥ 8) — where this stage's own "left-associated near-miss terms" target scenario
actually accumulates redundant work — is an unambiguous, growing win in both time and allocations.

**Implementation.**

- `Utils/Expressions/ExpressionComparer.cs` — `Equals(Expression?, Expression?)` is refactored, with NO
  observable behavior change, into three `internal static` entry points reused by the change below:
  `TryFastPathEquals` (the top-level `ReferenceEquals`/null/root-lambda-metadata checks — returns `true` with
  the decided `result` when one of those checks already answers the comparison, `false` when a full
  simplify-then-compare is still needed), `SimplifyForComparison` (simplifies through the exact same shared,
  exact-built-in `_expressionSimplifier` instance `Equals`/`GetHashCode` already use), and
  `StructuralEqualsAfterSimplification` (the same non-safe-constant `EqualsCore` call `Equals` already performs
  on the two simplified operands — deliberately NOT `StructuralEqualsRaw`, which uses the safe-constant policy
  and is documented as unsafe for this purpose by this stage's "Critical warning"). `Equals` itself is now a
  three-line composition of these three methods, calling them in the exact same order with the exact same
  inputs as before; every existing `ExpressionComparerTests`/`ExpressionSimplifierComparerRegressionTests`/
  `ExpressionSimplifierSymbolicContractTests` test passes unmodified, confirming the refactor changed nothing
  observable.
- `Utils/Expressions/ExpressionSimplifier.cs` — a new `private sealed class FactorEqualityProbe`, instantiated
  once at the top of `AdditionOfEqualsElements` and once at the top of `SubstractionOfEqualsElements` (a fresh
  instance per rule invocation, never stored anywhere longer-lived), replaces every
  `ExpressionComparer.Default.Equals(...)` call in those two rules with `equalityProbe.Equals(...)`.
  `FactorEqualityProbe.Equals(x, y)` calls `ExpressionComparer.TryFastPathEquals` first, then — only if that did
  not already decide the comparison — looks up each operand's simplified form in a small
  `List<(Expression Original, Expression Simplified)>` (initial capacity 4, linearly scanned by
  `ReferenceEquals`; a plain `List`, not a `Dictionary`, since at most four distinct operands
  (`leftleft`/`leftright`/`rightleft`/`rightright`) ever participate in one factoring decision — a linear scan
  of ≤4 entries was judged cheaper than a `Dictionary`'s hashing/bucket overhead by reasoning, consistent with
  the P1 round-1/round-4 finding that per-element storage overhead can dominate at this scale, but this specific
  micro-decision (`List` vs `Dictionary`) was NOT separately benchmarked in isolation — see "Rejected /
  not-separately-benchmarked variants" below), computing and caching via `SimplifyForComparison` on a cache
  miss, then calls `StructuralEqualsAfterSimplification` on the two (possibly newly cached) simplified forms.
- No other call site was changed: the two `AdditionWithNegate` overloads and `MultiplicationOfEqualsElements`
  still call `ExpressionComparer.Default.Equals` directly (one comparison each — no batching opportunity, per
  this stage's own scope guidance), and `AnnotatedAdditiveTerm`/`ExpressionCanonicalOrder`/the P1/P2
  additive-sort machinery are entirely untouched.

**Why behavior is preserved.**

1. Public `ExpressionComparer.Equals`/`GetHashCode` API and observable behavior are unchanged — a pure
   decomposition of existing logic, proven by the full pre-existing comparer test suites passing unmodified.
2. `FactorEqualityProbe.Equals` performs the IDENTICAL sequence of checks the direct
   `ExpressionComparer.Default.Equals(x, y)` call it replaces would have performed: same fast-path shortcuts,
   same shared exact-built-in simplifier instance (so the same independent, self-contained top-level
   lexical-scope boundary is established on every simplify — see `ExpressionSimplifier`'s own "Independent
   top-level calls" remarks, unaffected by this change), same non-safe post-simplification structural
   comparison policy.
3. Caching by `ReferenceEquals` is safe because (a) the four candidate operands are captured once, before any
   comparison runs, and `ObjectUtils.Swap` only reassigns which LOCAL VARIABLE points at which already-captured
   object — it never mutates an `Expression` (expression trees are immutable) or introduces a new object that
   would need its own cache entry; (b) `ExpressionSimplifier.Simplify` is a pure function of its input for any
   single top-level call, so returning a cached result for a reference already simplified earlier in the SAME
   rule invocation is indistinguishable from re-simplifying it.
4. `FactorEqualityProbe` never outlives the single rule invocation that creates it — no static, thread-local, or
   instance-level state is introduced, satisfying this stage's "no cache may survive the comparison/rule
   operation whose semantics justified it" constraint.
5. The second-pass dependency and the non-safe/hostile-constant policy were both verified experimentally (not
   merely reasoned about) to still hold, in both directions (present in the baseline AND in the shipped
   implementation; absent under the naive `StructuralEqualsRaw` substitution in both places it was tried) — see
   "Critical warning verified experimentally" above.

**Rejected / not-separately-benchmarked variants.**

- No alternative caching SHAPE (e.g. a `Dictionary<Expression, Expression>` keyed by reference, or a fixed
  4-slot inline struct instead of a `List`) was implemented and benchmarked side-by-side with the shipped `List`
  design in this round — unlike P1 round 1's P2 experiment, which WAS implemented and measured before being
  rejected. The `List`-based design was chosen by reasoning from the P1 rounds' own established lesson (a
  `Dictionary`'s per-entry storage/hashing overhead can exceed the cost of the work it avoids when the element
  count is very small — P1 round 1 measured exactly this for `GroupBy`'s `Lookup<TKey,TElement>` storage), not
  from an isolated experiment on this exact decision. This is disclosed rather than asserted as proven, per this
  stage's own "do not state an inferred root cause as proven unless it was isolated experimentally" instruction.
  If a future round wants a stronger basis for this specific micro-decision, it would need its own isolated
  benchmark; the measured end-to-end numbers above already meet this stage's acceptance bar regardless of which
  of the two container shapes turns out to be marginally cheaper.
- Broadening the same `FactorEqualityProbe` pattern to the three single-comparison sites (`AdditionWithNegate`
  ×2, `MultiplicationOfEqualsElements`) was considered and explicitly NOT attempted, per this stage's own
  instruction that "a batching mechanism has no inherent win when there is only one comparison" — no
  measurement was taken for these sites in this round, so this is a scope decision, not a rejected experiment.

**Required correctness tests.** `UtilsTest/Mathematics/Expressions/ExpressionSimplifierComparerBatchingTests.cs`
(new, 11 tests), reflecting directly into the protected `AdditionOfEqualsElements`/`SubstractionOfEqualsElements`
methods (matching this project's established precedent — see `ExpressionSimplifierAdditiveSortScaleTests`'s own
reflection into `CanonicalizeAdditiveExpression`) to isolate the exact rules this round changed from the
surrounding pipeline's unrelated sibling-rule interactions:

- the second-pass-needed cancellation/factoring cases through both `AdditionOfEqualsElements` and
  `SubstractionOfEqualsElements` (including the FINAL cancellation check inside `SubstractionOfEqualsElements`,
  reached after an earlier swap), asserting exact resulting AST shape, not merely compiled numeric equivalence;
- an end-to-end (public `Simplify(Expression)`) confirmation that the same second-pass shape is reachable
  through ordinary nested source expressions, not only via direct reflection;
- ordinary factor-match and near-miss (no-match, returns `null`) branches as positive/negative controls;
- same-reference-instance handling for an unsupported node kind (`ConditionalExpression`), proving the
  `TryFastPathEquals` reference shortcut still applies, and a companion test proving two DISTINCT
  structurally-identical unsupported-node instances are still conservatively NOT conflated;
- a hostile constant (throws from `Equals`/records a call count) embedded inside a method-call argument,
  proving the non-safe public comparer policy is still in effect (the hostile `Equals` IS invoked — not silently
  bypassed by an accidental safe-policy substitution), invoked exactly once (not more than the single, unbatched
  comparison would have invoked it), and that the resulting exception propagates out of the rule unmodified;
- a bound-lambda end-to-end scenario (S4 scope boundary) producing the identical shape to the free-parameter
  version, plus compiled-delegate execution parity between source and simplified lambdas;
- a minimal `ExpressionSimplifier` subclass with no overrides (neither modified method is `virtual`, so a
  subclass cannot override their behavior; this test pins that the INHERITED behavior is unchanged, matching
  this project's established "derived simplifier" test pattern).

Every one of the six tests exercising the second-pass mechanism, the unsupported-node fast path, or the hostile
constant's non-safe policy was confirmed to FAIL under the two naive-substitution experiments described above
(8 of 11 failed under the `FactorEqualityProbe`-internal substitution); the three ordinary-shape tests (factor
match, near-miss null, distinct-unsupported-instances) were unaffected by either substitution, as expected.

**Validation performed (2026-09-23, in order; branch was already at `master`-`1f874f9e0caa28e097060316a992cd5a4ce4fdbd`
from the round-4 rebase, and `master` had not advanced further by the time this validation ran, so no further
rebase was needed):**

1. `ExpressionSimplifierComparerBatchingTests` (new, 11 tests): 11/11 passed.
2. Full `UtilsTest/Mathematics/Expressions` namespace: 475/475 passed (464 pre-existing + 11 new).
3. Full `UtilsTest.Unit`: 7747/7747 passed, 0 skipped (7736 pre-existing + 11 new).
4. Full `UtilsTest.Functional`: 383/383 passed.
5. Full `UtilsTest.Security`: 225/228 passed, 3 skipped — the same three pre-existing, unrelated, platform-gated
   tests noted throughout S4/S5.
6. Release build of `Utils.sln` (the full multi-project solution): succeeded, 0 errors, 51 warnings — the same
   pre-existing count/shape as the round-4 baseline; the two production files this round touched introduce no
   new warning category (confirmed by a targeted diff of every warning on those two files' line ranges before
   and after).
7. `Utils/Utils.csproj` remains on `<TargetFramework>net8.0</TargetFramework>`, unchanged.

**S5 follow-ups (this round's own, in addition to the round-4 list above, which mostly still stands):**

- The round-4 "end-to-end nested-canonicalization/re-simplification construction-cost hazard" is now measurably
  smaller for the two rules that were its worst offenders (this round's own benchmark), but the underlying
  architecture — a factoring rule's equality decision can trigger the comparer's own internal `Simplify()`,
  which can itself invoke another factoring rule — is unchanged; it is reduced here, not eliminated.
- The `List`-vs-`Dictionary` micro-decision for `FactorEqualityProbe`'s own cache noted above was not isolated
  and benchmarked on its own; a future round could do so if the difference turns out to matter at a realistic
  n.
- Broadening batching to the three single-comparison call sites remains unexplored (deliberately out of this
  round's scope, not shown to be beneficial or harmful).
- The round-4 follow-ups (`ExpressionCanonicalOrder.BuildKey`'s single-key entry point, `ExpressionComparer`
  temporary array/search allocation cleanup) remain open and were not touched by this round either.

#### S5 P3 review, round 6 (2026-09-23) — caching must not reduce nested user-code invocation count

A human review of `c39470341e09732ea5c0c942a7b82249744252be` found one real semantic hazard the P3 round above
missed and one reporting inaccuracy. Both fixed on the same branch; P3's overall design (batch the comparer
re-simplification hazard) is unchanged.

**P1 (semantic hazard, confirmed and fixed).** The round-5 write-up's claim that `FactorEqualityProbe.Equals`
behaves "exactly like the public `ExpressionComparer` contract" was **false** for one case the round-5 test
suite did not cover: `ExpressionSimplifier.Simplify(Expression)` is a pure function of its **returned shape**
for a given input, but it is not necessarily side-effect-free **during construction** - simplifying a candidate
operand can dispatch a NESTED rule invocation (including a nested `AdditionOfEqualsElements`/
`SubstractionOfEqualsElements` call, with its own comparer probes) purely because that operand happens to
contain its own `Add`/`Subtract`/`Multiply` structure, and if that nested probe reaches a non-safe constant, it
invokes that constant's own user-defined `Equals`/`GetHashCode` - the same non-safe policy the public comparer
has always used, just reached one level deeper than the round-5 `HostileConstant` test exercised (which only
covered the FINAL structural comparison of the outer term, never a nested `Simplify()` call reached while
producing a cached candidate's own simplified form).

Reviewer-supplied repro, verified empirically (both directions) before any further code change:

```csharp
Expression inner = Expression.Add(
    Expression.Multiply(Expression.Constant(2.0), Expression.Call(identity, Expression.Constant(c1, typeof(object)))),
    Expression.Multiply(Expression.Constant(3.0), Expression.Call(identity, Expression.Constant(c2, typeof(object)))));
Expression left = Expression.Multiply(inner, x);
Expression right = Expression.Multiply(Expression.Constant(7.0), y);
// AdditionOfEqualsElements(Add(left, right), left, right)
```

`inner` becomes `leftleft` and participates in two of the outer rule's comparisons (`Equals(leftleft, rightleft)`
then `Equals(leftleft, rightright)`, since neither swap branch matches). Simplifying `inner` reaches its own
nested `AdditionOfEqualsElements`, whose own probe compares the two method-call arguments and invokes
`c1.Equals(c2)`. Measured directly (standalone harness, non-throwing `CountingConstant` recording a call count
instead of the round-5 `HostileConstant`'s throwing one):

| Build | `c1.EqualsCallCount` |
| --- | --- |
| True pre-P3 baseline (`e878c1a98502dadbac7d5fc67a92a34f13d05b35`) | 2 |
| Round-5 shipped candidate (`c39470341e09732ea5c0c942a7b82249744252be`) | **1** |
| Round-6 fixed candidate (below) | 2 |

The round-5 candidate's cache made `c1.Equals(c2)` run ONE time instead of TWO: the second comparison reused the
first comparison's cached simplified form of `inner` instead of re-simplifying it, silently halving how many
times this nested user code ran relative to the pre-existing, uncached per-comparison behavior - exactly the
class of difference this stage's own "Side effects and hostile constants" guidance forbids introducing silently
("If a proposed caching approach changes observable user-code invocation behavior, ... reject that approach ...
unless you can prove the existing contract explicitly permits the difference"). No such proof exists; the
approach was not rejected outright (per the reviewer's own recommendation) but narrowed instead - see the fix
below.

*Fix* (`Utils/Expressions/ExpressionSimplifier.cs`, `FactorEqualityProbe`): caching is now conditional on a new
conservative predicate, `MightInvokeUserCodeWhenSimplified(Expression?)`, evaluated once per distinct candidate
reference (and itself cached alongside the simplified form, so it is also computed at most once per candidate
per rule invocation). This predicate walks a candidate's ENTIRE subtree - not merely the seven node kinds
`ExpressionComparer` understands structurally, since a nested rule invocation is not limited to those either
(e.g. a `ConditionalExpression`'s branches are still simplified even though `ExpressionComparer` treats the
whole node as opaque) - and reports "might invoke user code" (conservatively `true`, meaning "do not cache") for:
any `ConstantExpression` whose value is neither a native numeric type in `Types.Number` (compared via the exact
rational/NaN/infinity model, which never calls user code) nor a known-safe type (see
`ExpressionComparer.IsKnownSafeConstantValue`); and any node kind this predicate does not explicitly recognize.
The second point is a deliberate design choice, not an oversight: an `ExpressionVisitor`-based walk was
considered and rejected, because `ExpressionVisitor`'s default `VisitExtension`/`Expression.VisitChildren`
**throws** `ArgumentException` on a non-reducible `ExpressionType.Extension` node (`CanReduce == false`) - exactly
the shape `ExpressionSimplifierAdditiveSortScaleTests`'s own existing adversarial coverage (`ThrowingExpression`)
uses, and exactly the kind of node this SAFETY check itself must never crash on. A hand-written recursive
pattern match, falling back to a conservative `true` for any node kind it does not explicitly enumerate,
achieves the same safety without ever touching such a node's internals.

`FactorEqualityProbe.Equals` now looks up each operand's cached `(CanCache, Simplified)` pair; if either operand
is not cacheable, the comparison falls back to calling `ExpressionComparer.Default.Equals(x, y)` directly for
THAT ONE comparison (never populating or consulting the cache for that operand at all) - exactly the call, and
therefore exactly the invocation count, every comparison made before `FactorEqualityProbe` existed. A cacheable
operand (no reachable non-safe constant anywhere in its subtree) is simplified and cached at most once, exactly
as round 5 already did - this is the case every one of P3's benchmark families actually exercises (none of them
use opaque/non-numeric constants), so the fix targets exactly the gap the reviewer found without touching the
mechanism the benchmark numbers below still credit.

**Re-benchmarked after the fix** (same standalone harness, same methodology; allocations re-confirmed
byte-identical across two repeated runs of the new build):

| Family, n=8 | True baseline | Round-5 (buggy) | Round-6 (fixed) |
| --- | --- | --- | --- |
| NearMissAdditive time | 121.28 us | 92.75 us | 99.90 us |
| NearMissAdditive alloc | 79 753 B | 49 005 B | 49 229 B |
| NearMissSubtraction time | 109.47 us | 70.56 us | 97.28 us |
| NearMissSubtraction alloc | 113 297 B | 50 797 B | 51 021 B |
| FunctionLike time | 92.34 us | 43.50 us | 43.72 us |
| FunctionLike alloc | 98 361 B | 64 477 B | 65 377 B |
| BoundLambda time | 30.73 us | 23.44 us | 24.36 us |
| BoundLambda alloc | 80 353 B | 49 605 B | 49 829 B |

| Family, n=32 | True baseline | Round-5 (buggy) | Round-6 (fixed) |
| --- | --- | --- | --- |
| NearMissAdditive time | 407.02 us | 228.16 us | 259.12 us |
| NearMissAdditive alloc | 1 460 834 B | 768 106 B | 769 098 B |
| NearMissSubtraction time | 744.91 us | 285.43 us | 319.17 us |
| NearMissSubtraction alloc | 2 165 962 B | 776 042 B | 777 034 B |
| FunctionLike time | 983.73 us | 296.35 us | 335.70 us |
| FunctionLike alloc | 1 538 482 B | 831 866 B | 835 834 B |
| BoundLambda time | 783.17 us | 236.97 us | 256.89 us |
| BoundLambda alloc | 1 462 010 B | 769 282 B | 770 274 B |

Best-effort n=64, NearMissAdditive: true baseline 2893.64 us / 5 983 400 B → round-6 fixed 1013.62 us / 3 069 584 B
(2.9x time, 1.95x alloc - essentially unchanged from round 5's 3.05x/1.95x, since the allocation profile is
dominated by the same avoided re-simplifications either way).

The fix costs a small, constant per-candidate safety-scan overhead (the `MightInvokeUserCodeWhenSimplified` walk
- itself allocation-free, since it only reads existing tree structure and returns a `bool`): every family's
ALLOCATION reduction versus the true baseline is preserved almost exactly (within ~0.2-1% of round 5's numbers -
the tiny residual difference is the `(bool, Expression?)` tuple's slightly larger footprint in the cache list,
not a new allocation source), while wall-clock TIME shows a modest, expected reduction in the improvement margin
(e.g. NearMissAdditive n=32: 43.9% faster than baseline at round 5, 36.3% faster at round 6) - the scan itself is
CPU-only work with no corresponding baseline cost to offset against. This is judged an acceptable, disclosed
trade for closing a real correctness gap, and every family remains an unambiguous, substantial win over the true
baseline at every n ≥ 8.

**n=2 and Family D, re-measured.** Round 5's n=2/Family D table (above, in the historical section) is superseded
by these round-6 numbers (true baseline → round-6 fixed candidate; allocations re-confirmed byte-identical
across two repeated runs):

| Family, n=2 | Baseline alloc | Round-6 fixed alloc | Delta |
| --- | --- | --- | --- |
| A NearMissAdditive | 3 799 B | 3 927 B | +128 B, +3.4% (was +2.5% at round 5) |
| B NearMissSubtraction | 4 103 B | 4 183 B | +80 B, +1.9% (was +1.2%) |
| E FunctionLike | 7 637 B | 7 413 B | −224 B, −2.9% (still an improvement; was −4.6%) |
| F BoundLambda | 4 245 B | 4 373 B | +128 B, +3.0% (was +2.3%) |
| D SecondPass (single call) | 14 274 B | 14 402 B | +128 B, +0.9% (was +0.7%) |

Every n=2/D delta grew slightly relative to round 5's numbers, consistent with the added per-candidate safety
scan being a small, roughly-constant fixed cost that a very small batch amortizes least well of any size
measured - the same "Small-n regression" shape round 5 already disclosed (not a new phenomenon), just slightly
larger in absolute terms. `E FunctionLike` remains a net improvement even at n=2. No exact-shape result changed:
Family D still simplifies to the single constant `0`, and every reflection-based shape check in this round's own
new test plus the eleven round-5 tests still passes unchanged (see "Validation" below).

**Confirmed the fix reverses the P1 finding.** Re-ran the exact repro above against the round-6 fixed build:
`c1.EqualsCallCount` is now 2, matching the true baseline exactly.

**Test added and verified to fail pre-fix.** `NestedSimplifyReachingUserCode_InvokedOncePerComparison_NotOncePerCandidate`
in `ExpressionSimplifierComparerBatchingTests.cs` reproduces the reviewer's exact repro with a non-throwing
`CountingConstant` (records a call count instead of throwing, unlike the round-5 `HostileConstant`, so the test
can inspect the count directly rather than only prove an exception propagates) and asserts `c1.EqualsCallCount == 2`.
Confirmed to FAIL against the round-5 shipped build (`c39470341e09732ea5c0c942a7b82249744252be`'s
`ExpressionSimplifier.cs`, temporarily swapped in with the round-6 test file kept as-is, then reverted) with
exactly the predicted `1 != 2` mismatch, and to pass against the round-6 fixed build. A second, "stateful/
alternating `Equals`" test (returning a different result on each call) was considered, as the reviewer suggested
as an even-stronger check, but not added: the round-6 fix's guarantee is unconditional per-candidate ("any
operand whose subtree contains a reachable non-safe constant is NEVER cached, full stop"), so a stateful-`Equals`
scenario would exercise the exact same code path (the uncached fallback) as the deterministic counting test
above, rather than a materially different one - judged not to add distinguishing coverage proportionate to its
own construction complexity and fragility (predicting an intentionally-nondeterministic `Equals`'s exact
resulting AST shape across two independent re-simplifications).

**P2 (reporting inaccuracy, fixed).** The round-5 write-up labeled the `Cancellation` control family's small
allocation increase "1.0x (noise)" at every size. This directly contradicted this stage's own established
methodology (allocations are byte-identical across repeated runs of the same build and are the trustworthy
signal, specifically BECAUSE they are not noise - see the P1 round-4 "On timing noise" entry). Re-measured and
confirmed deterministic (byte-identical across two repeated runs, both before and after the round-6 fix): the
`Cancellation` family's allocation numbers, true baseline → round-6 fixed candidate, are **12 576 B → 12 784 B
(+208 B, +1.65%)** at n=2, **54 278 B → 54 966 B (+688 B, +1.27%)** at n=8, **110 009 B → 111 337 B (+1 328 B,
+1.21%)** at n=16, and **221 599 B → 224 207 B (+2 608 B, +1.18%)** at n=32 - a real, small, reproducible
regression, not noise, on the same order of magnitude as the already-disclosed n=2 regression for the OTHER
families. Corrected
in place in this file and in the PR description: this family's allocation numbers are now reported as a
disclosed regression alongside the n=2 findings, not as "noise" or "byte-identical."

Root cause (not separately isolated/profiled beyond this observation, consistent with this stage's own
"do not state an inferred root cause as proven unless it was isolated experimentally" instruction): the
`Cancellation` family's dominant cost is the untouched `AdditionWithNegate`/cancellation path (a single
comparison per node, not routed through `FactorEqualityProbe` at all), but every node in this family's chain is
still built from `Multiply`/`Subtract` pairs that DO reach `SubstractionOfEqualsElements` at some point in the
chain, each invocation now allocating one `FactorEqualityProbe` (and, after this round's fix, its cache tuples
carry an extra `bool`) regardless of whether that invocation's own comparisons end up being useful - the same
fixed per-call cost the P1 round-2/round-3 entries already characterized for `AnnotatedAdditiveTerm`, applying
here to a family whose useful work this rule call performs is comparatively small.

**Validation performed (2026-09-23, after review round 6, in order; no rebase needed, `master` still at
`1f874f9e0caa28e097060316a992cd5a4ce4fdbd`):**

1. `ExpressionSimplifierComparerBatchingTests` (12 tests: the original 11 plus
   `NestedSimplifyReachingUserCode_InvokedOncePerComparison_NotOncePerCandidate`): 12/12 passed.
2. Full `UtilsTest/Mathematics/Expressions` namespace: 476/476 passed (464 pre-existing + 12 new).
3. Full `UtilsTest.Unit`: 7748/7748 passed, 0 skipped.
4. Full `UtilsTest.Functional`: 383/383 passed.
5. Full `UtilsTest.Security`: 225/228 passed, 3 skipped — the same three pre-existing, unrelated,
   platform-gated tests noted throughout S4/S5.
6. Release build of `Utils.sln`: succeeded, 0 errors, 51 warnings — same pre-existing count/shape; a targeted
   diff of every warning inside `FactorEqualityProbe`'s new line range confirmed zero new warnings there.
7. `Utils/Utils.csproj` remains on `<TargetFramework>net8.0</TargetFramework>`, unchanged.

#### S5 P3 review, round 7 (2026-09-24) — classify both operands before simplifying either one

A second human review of round 6's head (`c412f5cb`) confirmed round 6's own fix works (the P1 hazard it
targeted is gone, CI is fully green including `source-gates-ubuntu`/`required`) but found one further semantic
hazard in the same type, plus one allocation-hygiene nit. Both fixed on the same branch; the overall P3 design
(batch the comparer re-simplification hazard via a per-invocation cache) is unchanged.

**P1 (semantic hazard, confirmed and fixed) — interleaved classify-then-simplify reorders operand
simplification relative to the public contract.** Round 6's `FactorEqualityProbe.Equals` called
`GetSimplifiedIfCacheable(x, ...)` then `GetSimplifiedIfCacheable(y, ...)` in sequence, and each of those calls
BOTH classified its operand (via `MightInvokeUserCodeWhenSimplified`) AND, if cacheable, immediately simplified
it — before the pair's overall `!canCacheX || !canCacheY` fallback decision was made. This is fine when both
operands end up cacheable (both get simplified, in `x`-then-`y` order, matching the public contract) or when
`x` is non-cacheable and `y` also turns out non-cacheable (neither is simplified by the probe). It is NOT fine
when `x` is non-cacheable and `y` IS cacheable: `y` gets simplified during the SECOND call, before the pair is
known to require a fallback at all - so if simplifying `y` has an observable effect (throws, or runs user code
reachable during simplification), that effect is observed BEFORE `x` is ever touched, and before the fallback
that would otherwise simplify `x` first is even reached. The public
`ExpressionComparer.Equals(Expression?, Expression?)` contract this type must reproduce exactly always
simplifies `x` first, then `y` - never the reverse, and it never simplifies `y` at all if simplifying `x`
throws first.

Reviewer-supplied repro, verified empirically (built as a permanent regression test, not just an ad hoc probe -
see "Test" below): `x` a non-cacheable operand built from the same "inner" shape as round 6's own
`NestedSimplifyReachingUserCode...` test (an `Add` of two `Multiply`/`Call` terms, each embedding a distinct
`HostileConstant`, so simplifying `x` on its own reaches a nested `AdditionOfEqualsElements` call whose
structural argument comparison invokes `hostileLeft.Equals(hostileRight)` and throws
`HostileConstantException`); `y` a cacheable operand (`Divide(Constant(1.0), Constant(0.0))` - only native
numeric constants, so `MightInvokeUserCodeWhenSimplified` clears it) whose OWN simplification unconditionally
throws `DivideByZeroException` (`ExpressionSimplifier.DivideWithZeroOrOne`) regardless of numeric type -
deliberately a DIFFERENT exception type from `x`'s, so the type that propagates identifies which operand was
actually attempted first:

| Build | Exception observed for `Equals(x, y)` |
| --- | --- |
| True pre-P3 baseline (`ExpressionComparer.Default.Equals(x, y)` directly) | `HostileConstantException` (from simplifying `x`, always attempted first) |
| Round-6 shipped candidate (`c412f5cb`) | `DivideByZeroException` (from simplifying `y`, reached first via the interleaved classify-and-simplify call) |
| Round-7 fixed candidate (below) | `HostileConstantException` (matches the true baseline) |

**Fix** (`Utils/Expressions/ExpressionSimplifier.cs`, `FactorEqualityProbe`): `GetSimplifiedIfCacheable` is split
into two methods with a hard ordering contract in `Equals`: `IsCacheable(Expression)` classifies (and caches
the classification for) an operand WITHOUT ever simplifying it, and `GetOrSimplify(Expression)` simplifies (and
caches) an operand a caller has already proven cacheable via `IsCacheable`. `Equals` now calls `IsCacheable` for
BOTH `x` and `y` first; only if both return `true` does it call `GetOrSimplify` for `x` then `y`, in that order.
When either is not cacheable, `Equals` falls back to `ExpressionComparer.Default.Equals(x, y)` directly, having
simplified NEITHER operand itself - so the fallback's own `Simplify(x)`-then-`Simplify(y)` sequence is the only
place either operand gets simplified, exactly reproducing the public contract's order (and its "never reach `y`
if `x` throws first" behavior) for every combination of cacheability, not merely the both-cacheable case round 6
already got right.

**Test.** `NonCacheableThenCacheableOperand_FallsBackWithoutSimplifyingEitherFirst_PreservesXBeforeYOrder` in
`ExpressionSimplifierComparerBatchingTests.cs` reproduces the exact repro above, using a shared `Constant(5.0)`
instance as both `Multiply`'s left factor (`leftleft`/`rightleft`) so `TryFastPathEquals`'s
`ReferenceEquals` shortcut satisfies that first comparison without touching the probe's cache at all, making
`Equals(leftright=x, rightright=y)` - reached inside the same short-circuited `&&` chain - the very first
substantive comparison the probe performs. Asserts the propagated exception (unwrapped through however many
`TargetInvocationException` layers reflection introduces) is `HostileConstantException`, not
`DivideByZeroException`. Confirmed to FAIL against the round-6 shipped build (`c412f5cb`'s
`ExpressionSimplifier.cs`, temporarily swapped in via `git stash`/`git stash pop` with the round-7 test file kept
as-is) with exactly the predicted `DivideByZeroException` instead of `HostileConstantException`, and to pass
against the round-7 fixed build.

**P2 (allocation-hygiene nit, fixed).** `MightInvokeUserCodeWhenSimplified`'s `MethodCallExpression` arm used
`mce.Arguments.Any(MightInvokeUserCodeWhenSimplified)` - a LINQ `Enumerable.Any` call on a
`ReadOnlyCollection<Expression>` inside a classification path meant to be a cheap, allocation-light static-shape
scan run once per candidate per rule invocation, inconsistent with this project's existing avoidance of LINQ on
other frequently used construction paths (see this stage's own P1/P3 history). Replaced with a new
`private static bool AnyArgumentMightInvokeUserCodeWhenSimplified(IReadOnlyList<Expression> arguments)` indexed
loop, called from the same switch-expression arm. This is a hygiene/consistency fix, not a correctness one - no
regression test was added specifically for it (the existing `MightInvokeUserCodeWhenSimplified` coverage already
exercises the `MethodCallExpression` arm via every `HostileConstant`/`CountingConstant` test in this file); round
6's own small-`n` allocation deltas were already attributed to the `(bool, Expression?)` tuple's footprint, a
claim this fix does not retroactively re-verify (not re-benchmarked separately - the change is judged safe by
inspection, consistent with this stage's own "reasoned, not separately benchmarked" precedent for
sub-benchmark-noise micro-decisions).

**Validation performed (2026-09-24, after review round 7, in order; no rebase needed, `master` still at
`1f874f9e0caa28e097060316a992cd5a4ce4fdbd`):**

1. `ExpressionSimplifierComparerBatchingTests` (13 tests: the round-6 12 plus
   `NonCacheableThenCacheableOperand_FallsBackWithoutSimplifyingEitherFirst_PreservesXBeforeYOrder`): 13/13
   passed; confirmed to fail pre-fix as described above.
2. `ExpressionSimplifierComparerBatchingTests` + `ExpressionSimplifierAdditiveSortScaleTests` together: 19/19
   passed.
3. Full `UtilsTest.Unit`: 7749/7749 passed, 0 skipped.
4. Full `UtilsTest.Functional`: 383/383 passed.
5. Full `UtilsTest.Security`: 225/228 passed, 3 skipped — the same three pre-existing, unrelated,
   platform-gated tests noted throughout S4/S5.
6. Release build of `Utils.sln`: succeeded, 0 errors, 51 warnings — same pre-existing count/shape.
7. `Utils/Utils.csproj` remains on `<TargetFramework>net8.0</TargetFramework>`, unchanged.

#### S5 P3 round-7 CPU rebenchmark (2026-09-24) — confirms no measurable regression

Round 7's split of round 6's single combined cache lookup (`GetSimplifiedIfCacheable`) into two separate scans
of the same ≤4-entry `_cache` list (`IsCacheable` then `GetOrSimplify`) is, in the worst case, one extra linear
scan of at most 4 reference-equality checks per operand per `FactorEqualityProbe.Equals` call on the
both-cacheable hot path - bounded, `O(1)` work, but a review specifically asked for it to be measured rather
than assumed negligible, since it changed the hot path the P3 benchmarks themselves target.

**Methodology change from the original P1/P3 harnesses, disclosed.** An initial attempt to reproduce
"`NearMissAdditive`/`NearMissSubtraction`/`FunctionLike`/`BoundLambda` at n=8/32" as chains of n terms run
through the full public `Simplify()` pipeline (matching the earlier harnesses' own approach, which were never
committed to this repository and could not be recovered byte-for-byte) hit a real but UNRELATED cost: a
left-deep n-term chain forces repeated re-simplification of growing prefixes at every level of the chain,
dominating the measurement by 1-2 orders of magnitude and making even n=8 take low-single-digit milliseconds
per round (versus the ~100us this family name previously reported) - swamping the small, bounded signal this
rebenchmark was actually trying to isolate, and making n=32 impractically slow to complete even one round.
Since round 7's change is a bounded, per-call, `O(1)` cost independent of surrounding chain length, this
rebenchmark instead isolates it directly: each family is now ONE minimal `AdditionOfEqualsElements`/
`SubstractionOfEqualsElements` invocation (reflected into directly, exactly like
`ExpressionSimplifierComparerBatchingTests`' own `InvokeAdditionOfEqualsElements` helper), built so none of its
comparisons match structurally (maximizing `FactorEqualityProbe` probe-call count per invocation - matching the
original "near-miss" family intent) with every candidate cacheable (no reachable non-safe constant), landing
squarely in the hot path round 7 changed. "n=8"/"n=32" are reinterpreted as the repetition count used to compute
a per-call median (the established "15 rounds, median reported" idea, parameterized) rather than chain length;
since this is a bounded, `O(1)`-per-call operation, per-call cost should be statistically indistinguishable at
n=8 vs. n=32 if - and only if - there is no hidden n-dependent cost, so that convergence is itself part of the
answer, not just a formality. Standalone temporary harness (not part of this repository, built in a scratch
directory), Windows 11, .NET 8.0.31, workstation/non-concurrent GC, Release, `ProjectReference` to
`Utils.csproj`. Each reported number is the median of 15 batches (`n` calls per batch, fresh
`ExpressionSimplifier`/expression tree per call), run twice per build (two independent process invocations) to
check run-to-run stability; the round-6 comparison build was produced by temporarily overwriting the working
tree's `ExpressionSimplifier.cs` with `git show c412f5cb:...` and rebuilding, then restored via
`git checkout HEAD --` before committing anything (the same revert-before-commit discipline this stage already
uses for correctness verification) - the repository was confirmed clean (`git status --short`) both before and
after.

| Family, n=8 | Round-6 (avg of 2 runs) | Round-7 (avg of 2 runs) | Δ time |
| --- | --- | --- | --- |
| NearMissAdditive time | 3.763 us | 3.825 us | +1.7% |
| NearMissSubtraction time | 3.700 us | 3.725 us | +0.7% |
| FunctionLike time | 11.362 us | 11.763 us | +3.5% |
| BoundLambda time | 25.919 us | 26.806 us | +3.4% |

| Family, n=32 | Round-6 (avg of 2 runs) | Round-7 (avg of 2 runs) | Δ time |
| --- | --- | --- | --- |
| NearMissAdditive time | 3.964 us | 4.136 us | +4.3% |
| NearMissSubtraction time | 4.067 us | 4.183 us | +2.9% |
| FunctionLike time | 10.819 us | 10.921 us | +0.9% |
| BoundLambda time | 26.522 us | 24.919 us | **−6.0%** |

**Allocations (byte-identical across both runs of the same build, at both n - the trustworthy signal, per this
stage's own established methodology):**

| Family | Round-6 alloc/call | Round-7 alloc/call | Δ |
| --- | --- | --- | --- |
| NearMissAdditive | 1 413.0 B (n=8) / 1 409.2 B (n=32) | identical | 0 (byte-identical) |
| NearMissSubtraction | 1 413.0 B (n=8) / 1 409.2 B (n=32) | identical | 0 (byte-identical) |
| BoundLambda | 9 997.0 B (n=8) / 9 993.2 B (n=32) | identical | 0 (byte-identical) |
| FunctionLike | 1 925.0 B (n=8) / 1 921.2 B (n=32) | 1 829.0 B (n=8) / 1 825.2 B (n=32) | **−96 B (−5.0%)** |

**Reading these numbers.** Timing deltas range from −6.0% to +4.3% and do not point in a consistent direction
across families or between n=8 and n=32 for the same family (`BoundLambda` is 3.4% SLOWER at n=8 but 6.0%
FASTER at n=32) - the signature of measurement noise at this scale (3-27us per call, where OS scheduling, JIT
tiering and frequency scaling introduce several-percent jitter) rather than a systematic regression; a real,
reproducible `O(1)` cost from one extra ≤4-entry reference-equality scan would be expected to show up as a
small but CONSISTENTLY signed delta at every n, which these numbers do not show. Allocations - unaffected by
timing jitter and confirmed byte-identical across repeated runs, exactly as this stage's methodology already
treats them as the trustworthy signal - are unchanged for every family whose candidates are not
`MethodCallExpression`s, and are 96 bytes LOWER per call for `FunctionLike` (the one family that exercises the
`MethodCallExpression` classification arm), confirming empirically - not merely by inspection, as round 7's own
write-up initially had to leave it - that round 7's P2 fix (`Arguments.Any(...)` → an indexed loop) is a real,
reproducible allocation improvement, not a wash. **Verdict: no measurable CPU regression from round 7's
classify-then-simplify split; the fix is CPU-neutral within measurement noise and allocation-neutral-to-positive.**
S5 P3 is considered closed pending no further review findings.

#### S5 progress (2026-09-24) — P4: `ExpressionCanonicalOrder.BuildKey`'s scope-workspace allocation eliminated

**Baseline.** `master` at `77d571deb3065ab76267ad2de278814061dcc540` (PR #605, `Utils.NumberToString`-only,
no overlap with this change) - confirmed to be current `master` (re-fetched: `origin/master` unchanged at
the same commit) both before branching and again immediately before the final validation run below, so no
rebase was needed. This commit is itself a descendant of `019a4551...` (PR #604, the P1 commit the task
brief named as its baseline), so P4 is implemented directly on top of the already-merged P1/P2/P3 work.

**Audit finding (as described in the task brief, confirmed by reading the pre-existing code).**
`ExpressionCanonicalOrder.BuildKey` and `BuildKeys` each built a fresh, eagerly-copied
`List<ParameterExpression[]>` working scope list on every call:

```csharp
var scopes = new List<ParameterExpression[]>(enclosingScopes.Count + 2);
scopes.AddRange(enclosingScopes);
return Build(expression, scopes);
```

purely so `BuildLambda` could temporarily push/pop one frame for a nested `LambdaExpression` encountered
while walking the term - work paid on every call, including the common case (constants, parameters, unary/
binary nodes, method calls, member access, most additive terms, most multiplicative factors) where no nested
lambda is ever encountered and the list is only ever read from, never mutated.

**Change.** `Utils/Expressions/ExpressionCanonicalOrder.cs`: introduced a private `ref struct ScopeState`
holding the immutable, caller-supplied `EnclosingScopes` snapshot (never copied) plus a lazily-allocated
`List<ParameterExpression[]>? NestedScopes` (stays `null` until `BuildLambda` pushes its first frame).
`BuildKey`/`BuildKeys` now construct a `ScopeState` (a stack-only value, not a heap allocation) instead of the
`List`, and every private `Build*` helper (`Build`, `BuildParameter`, `BuildUnary`, `BuildBinary`,
`BuildMethodCall`, `BuildMember`, `BuildLambda`) now takes `ref ScopeState scopes` instead of
`List<ParameterExpression[]> scopes`, so the SAME `ScopeState` (and, once allocated, the SAME `NestedScopes`
list) is threaded through the whole recursive walk and, for `BuildKeys`, across every sibling argument - the
`ref` is what lets a nested-scope allocation that happens deep in the recursion (or in an earlier sibling
argument) remain visible to the rest of the walk, exactly as the task brief's suggested design required.
`BuildParameter` now searches `NestedScopes` innermost-to-outermost first (when non-`null`), then
`EnclosingScopes` innermost-to-outermost, instead of one combined list scanned once. The empty-argument-list
fast path in `BuildKeys` (`expressions.Count == 0` returning `[]` before touching `ScopeState` at all) was
already allocation-free after P1's review round 2 and is unchanged.

**Why bound-parameter depth is identical.** With `nestedCount` frames pushed and `enclosing.Count` supplied
enclosing frames, a nested frame at index `i` (found before any enclosing search runs) gets
`depth = nestedCount - 1 - i`, and an enclosing frame at index `i` (found only after every nested frame
misses) gets `depth = nestedCount + (enclosing.Count - 1 - i)` - i.e. every enclosing depth is uniformly
shifted up by however many nested frames are currently open, and nested depths are always strictly lower
(0..nestedCount-1) than every enclosing depth (nestedCount..nestedCount+enclosing.Count-1). This is
arithmetically identical to the old single concatenated list's `depth = scopes.Count - 1 - i` for every `i`,
since that list was always exactly `enclosingScopes` followed by whatever nested frames were currently pushed
(in the same push order) - the two-part search only avoids materializing that concatenation, it does not
change which index anything resolves to. Verified both by direct reasoning (worked through with the task
brief's own `outer0, outer1, inner0, inner1` example - depths 3,2,1,0 as specified) and by the new tests below,
including a doubly-nested-lambda-inside-one-enclosing-scope case that isolates exactly this depth arithmetic
by holding every other structural dimension (type, position, lambda/parameter shape) constant across three
otherwise-identical terms.

**Design confirmed, no rejected experiment.** The task brief's own suggested shape (an enclosing snapshot
plus a lazily-allocated nested stack, threaded by `ref`) was implemented as described and met every
performance-acceptance criterion on the first attempt (see benchmarks below); no alternative representation
was built or benchmarked.

**Benchmark methodology.** Standalone temporary harness (not part of this repository; built under this
session's scratch directory), Windows 11, .NET 8.0, Release, `ProjectReference` to `Utils.csproj` (no
`InternalsVisibleTo`; internal members reached via reflection, exactly like this project's own test suite).
Every `ExpressionCanonicalOrder`/`ExpressionSimplifier` internal member invoked through a `Delegate.CreateDelegate`-bound
open-instance/static delegate (not raw `MethodInfo.Invoke`), so the measured allocation is the callee's own
work, not a per-call reflection-argument-array tax. Each scenario: expression trees, scope lists and delegates
built OUTSIDE the measured region; a warmup phase (JIT tiering) before measurement; `GC.Collect()` x2 before
starting the clock; `Stopwatch` for elapsed time and `GC.GetAllocatedBytesForCurrentThread()` (thread-local,
collection-count-independent) for allocation, both around the same iteration loop. The harness was run once
against the unmodified baseline commit, then again after the production change, from the same machine/session
without other load.

**Historical-attribution note (added after review round 2, 2026-09-25):** every table below was measured
against the single `BuildKey`/`BuildKeys` entry point that existed at this stage of the branch (round 0
through round 1) - there was no split yet between a defensive-copying and a zero-copy path. Review round 2
(see that section further below) later split this into two entry points: `BuildKey`/`BuildKeys` (the names
these tables use) went BACK to unconditionally defensive-copying `enclosingScopes`, matching the pre-P4
baseline, while the zero-copy behavior these tables actually measure now belongs to the new
`BuildKeyFromSnapshot`/`BuildKeysFromSnapshot` entry points, which is what `ExpressionSimplifier`'s production
call sites call today. Read every "`BuildKey`" row below as characterizing what is now `BuildKeyFromSnapshot`'s
allocation profile, not current `BuildKey`'s - the numbers themselves are unchanged and still accurate for that
zero-copy path; only the name attribution shifted.

**Direct `BuildKey` results (300 000 iterations unless noted; B/op = bytes allocated per call):**

| Scenario | Baseline B/op | Candidate B/op | Δ | Baseline ns/op | Candidate ns/op |
| --- | --- | --- | --- | --- | --- |
| Constant, no enclosing scope | 248.00 | 176.00 | **−72** | 638.7 | 632.2 |
| Free parameter, no enclosing scope | 112.00 | 40.00 | **−72** | 51.3 | 43.1 |
| Binary (a+b), no enclosing scope | 216.00 | 144.00 | **−72** | 139.0 | 135.8 |
| Method call Sin(a), no enclosing scope | 184.00 | 112.00 | **−72** | 113.5 | 102.7 |
| Expr under ONE enclosing scope | 360.00 | 280.00 | **−80** | 385.0 | 349.1 |
| Expr under 8 enclosing scopes (outermost ref) | 176.00 | 40.00 | **−136** | 140.3 | 185.7 |
| ONE nested lambda capturing enclosing param | 336.00 | 344.00 | +8 (noise) | 333.1 | 344.4 |
| TWO nested lambda levels capturing enclosing param | 552.00 | 560.00 | +8 (noise) | 613.3 | 590.4 |

Every no-nested-lambda scenario's allocation dropped, including the 8-enclosing-scope case (proving the
elimination is independent of how many enclosing scopes are supplied, since the old code copied
`enclosingScopes` into a new `List` regardless of its size). The two nested-lambda control scenarios are flat
within noise (+8B out of 336-552B, ~1.4-2.4%), exactly the "must not materially regress" acceptance bar - the
tiny increase is consistent with `ScopeState` itself carrying one extra reference-sized field versus a bare
`List<T>` reference, not with any new per-call work.

**`BuildKeys` results (300 000 iterations, or 500 000 for the zero-argument case):**

| Scenario | Baseline B/op | Candidate B/op | Δ |
| --- | --- | --- | --- |
| 0 arguments | 0.00 | 0.00 | unchanged (already allocation-free since P1 review round 2) |
| 1 argument | 248.00 | 176.00 | **−72** |
| 4 arguments (bound params, no lambdas) | 296.00 | 216.00 | **−80** |
| 4 arguments incl. 2 nested lambdas | 728.00 | 736.00 | +8 (noise) |

**Additive/multiplicative canonicalization integration (direct calls to the private
`CanonicalizeAdditiveExpression`/`CanonicalizeMultiplicativeExpression`, matching P1's own established
methodology for isolating this code from the unrelated end-to-end re-simplification hazard described below):**

| Scenario | Baseline B/op | Candidate B/op | Δ | Baseline ns/op | Candidate ns/op |
| --- | --- | --- | --- | --- | --- |
| Additive, n=8, opaque bound terms | 6 480.08 | 5 840.07 | **−640 (−9.9%)** | 7 806.6 | 7 233.8 |
| Additive, n=8, function-like Sin(p) terms | 8 656.11 | 7 376.10 | **−1 280 (−14.8%)** | 10 634.4 | 10 005.2 |
| Multiplicative, n=8, bound-parameter factors | 2 120.03 | 1 480.03 | **−640 (−30.2%)** | 1 485.8 | 1 631.2 |
| Additive, n=32, opaque bound terms | 23 504.30 | 20 944.30 | **−2 560 (−10.9%)** | 10 831.0 | 11 065.7 |
| Additive, n=32, function-like Sin(p) terms | 32 208.42 | 27 088.36 | **−5 120 (−15.9%)** | 17 291.9 | 16 322.6 |
| Multiplicative, n=32, bound-parameter factors | 7 256.10 | 4 696.07 | **−2 560 (−35.3%)** | 5 736.7 | 5 254.4 |
| Additive, n=128, opaque bound terms | 91 217.16 | 80 977.16 | **−10 240 (−11.2%)** | 53 319.8 | 46 425.6 |
| Additive, n=128, function-like Sin(p) terms | 126 033.64 | 105 553.48 | **−20 480 (−16.3%)** | 90 629.4 | 80 469.7 |
| Multiplicative, n=128, bound-parameter factors | 27 656.52 | 17 416.36 | **−10 240 (−37.0%)** | 28 715.4 | 28 153.0 |

Every allocation delta is consistent with removing exactly one workspace allocation per `BuildKey` call in the
per-term annotation loop (roughly `n x ~72-80` bytes; e.g. `8 x 80 = 640`, `32 x 80 = 2560`, `128 x 80 = 10240`
match the additive-opaque row's deltas almost exactly) - stated as "consistent with", per this stage's own
methodology, since the exact per-object byte accounting was not independently isolated beyond the direct
`BuildKey` table above. The multiplicative family shows the largest proportional win (30-37%), matching the
roadmap's own prediction that `.OrderBy(factor => BuildKey(factor, scopes))` pays this cost once per factor
with nothing else to amortize it against. CPU is neutral-to-better at every size (no regression at any row;
several rows 5-13% faster, plausibly less GC pressure from less allocation, though this was not isolated
further since the allocation reduction alone already clears the acceptance bar).

**Public `Simplify()` control - dominated by unrelated work, disclosed rather than treated as a signal.**
A 16-term reversed-bound-parameter additive lambda (P1's own established "empirically well under a second at
this term count" control shape) took ~104 ms/call on the pre-P4 baseline and ~86 ms/call on the candidate
(20 iterations; reduced from an initial 3 000-iteration baseline run that took over 5 minutes once this cost
per call became apparent). Both figures are 3-4 orders of magnitude larger than the direct-canonicalization
figures above for the same shape, confirming - exactly as P3's own round-7 write-up already had to disclose
for a similar shape - that the full `Simplify()` pipeline's end-to-end repeated-re-simplification hazard
(tracked as a still-open S5 follow-up, not part of this PR) dominates this measurement completely; the ~17%
apparent improvement is not attributed to this PR's change and is reported only for completeness, per this
stage's "disclose rather than claim an inferred cause" rule.

**Performance acceptance: met.** No-nested-lambda `BuildKey`/`BuildKeys` allocations clearly decreased
(including when enclosing scopes are supplied); nested-lambda cases did not materially regress (+8B noise);
additive/multiplicative canonicalization showed the expected reduction at every tested size; CPU was neutral
or better everywhere measured; no symbolic/canonical output changed (see tests below).

**Compatibility.** `BuildKey`'s and `BuildKeys`' own `internal` signatures are unchanged - only the private
`Build*` helper signatures (never called outside this file) changed shape (`List<ParameterExpression[]>` to
`ref ScopeState`). No new `internal`/public API surface was introduced (`ScopeState` is `private`). No call
site outside `ExpressionCanonicalOrder.cs` was touched.

**Tests added** (`UtilsTest/Mathematics/Expressions/ExpressionCanonicalOrderScopeStateTests.cs`, reflecting
directly into `ExpressionCanonicalOrder.Compare`, exactly like `ExpressionSimplifierStructuralCanonicalizationTests`'s
own `Compare`/`CompareType`/`CompareMethod` reflection precedent):

1. `Compare_MultipleEnclosingScopesWithoutNestedLambda_OrdersByDepthThenPosition` - three enclosing scopes,
   two same-type parameters each (six pairwise-distinct `(depth, position)` bound parameters, no nested
   lambda at all), sorted from a shuffled order via `Compare`, must recover exactly the depth-then-position
   ascending order - the "enclosing scopes without a nested lambda" minimum from the task brief.
2. `Compare_NestedLambdaCapturingEnclosingParameter_AlphaEquivalentInstancesTie` - a lambda nested inside one
   enclosing scope, body referencing both its own (nested, depth 0) and the enclosing (depth 1) parameter,
   ties for two alpha-equivalent instances using entirely different nested-parameter instances/names; a
   negative control (a lambda that does NOT capture the enclosing parameter) proves the equality is not
   vacuous - the "nested lambda plus enclosing capture" minimum.
3. `Compare_TwoNestedLambdaLevelsPlusEnclosingScope_DistinguishesAllThreeDepths` - `enclosing -> nested A ->
   nested B`, with three otherwise-structurally-identical terms differing only in which of `outer`/`a`/`b` the
   inner body references (same position, same type), proving depths 0/1/2 sort strictly `b < a < outer` (and
   antisymmetrically the other way), plus an alpha-equivalence check at this same two-level depth (fresh `a`/`b`
   instances each build) - the "multiple nested lambda depths" minimum.
4. `BuildKeys_MultipleArgumentsWithNestedLambdas_RestoresSharedScopeBetweenSiblings` (P1's own test,
   `UtilsTest/Mathematics/Expressions/ExpressionSimplifierAdditiveSortScaleTests.cs`) - kept completely
   unchanged and still passes, since `ScopeState`'s lazy `NestedScopes` list is pushed/popped through the same
   `try`/`finally` discipline `BuildLambda` already used - the "sibling scope restoration" requirement.

**Validation performed (2026-09-24, in order, on `Utils.csproj` still targeting `net8.0`):**

1. New scope-state tests plus P1's existing scale-test file (`ExpressionCanonicalOrderScopeStateTests` +
   `ExpressionSimplifierAdditiveSortScaleTests`): 9/9 passed (3 new + 6 pre-existing, unmodified).
2. `ExpressionSimplifierStructuralCanonicalizationTests` (the full S4 regression suite): 46/46 passed.
3. Full `UtilsTest/Mathematics/Expressions` namespace: 480/480 passed (477 pre-existing, including every test
   P1/P2/P3 already added to this namespace, + 3 new from this PR's `ExpressionCanonicalOrderScopeStateTests`).
4. Full `UtilsTest.Unit`: 7 841/7 841 passed, 0 skipped.
5. Full `UtilsTest.Functional`: 383/383 passed.
6. Full `UtilsTest.Security`: 225/228 passed, 3 skipped - the same three pre-existing, unrelated,
   platform-gated tests noted throughout this roadmap (`TryCreate_ReturnsNull_OnNonWindowsPlatform`,
   `VerifyAuthenticodeSignature_OnNonWindows_ThrowsPlatformNotSupportedException`,
   `HasValidAuthenticodeSignature_OnNonWindows_ThrowsPlatformNotSupportedException`).
7. Release build of `Utils.sln` (the full multi-project solution): succeeded, 0 errors, 51 warnings - all
   pre-existing and unrelated (the same `NU1603` package-resolution notices and `DrawTest`/`Fractals`
   nullable/cref warnings noted throughout this roadmap).
8. `master` re-checked immediately before this validation run (`git fetch origin` + `git rev-parse`):
   unchanged at `77d571de...`, so no rebase was needed before opening the PR.

**S5 follow-ups still open (unchanged by this PR, listed here again for continuity):**

- The end-to-end nested-canonicalization/re-simplification construction-cost hazard the public `Simplify()`
  control above ran into again (pre-existing, first documented at P1, re-disclosed at P3 round 7 and again
  here) - not introduced or fixed by this PR.
- "Intermediate group/list materialization" and "`ExpressionComparer` temporary arrays and searches" - as
  P1 already found, not shown to be a comparably significant hotspot by any benchmark run so far; would need
  its own dedicated `AssemblyLoadContext`/thread-safety/determinism analysis before introducing any cache.
- Reflection-metadata caching for `CompareType`/`CompareMethod`/`CompareMember` remains unexplored, as noted
  throughout S4/S5.

This PR is opened for review only and is **not** merged, per the task brief.

#### S5 P4 review round 1 (2026-09-24, PR #606 human review at commit `65cf559b`) — snapshot semantics restored, CPU-regression concern resolved

A human review of PR #606 found two substantive issues and one reporting concern before it should merge.
All three are addressed on the same branch.

**Finding 1 - `BuildKey`/`BuildKeys` no longer defensively snapshotted `enclosingScopes`.** Pre-P4,
`BuildKey` unconditionally copied `enclosingScopes` into a fresh `List<ParameterExpression[]>`
(`scopes.AddRange(enclosingScopes)`) before ever using it, so the caller's own list container could not be
observed or corrupted during construction. The initial P4 commit stored the caller-supplied
`IReadOnlyList<ParameterExpression[]>` reference directly in `ScopeState.EnclosingScopes`, dropping that
guarantee for any caller other than `ExpressionSimplifier.CaptureLexicalScopeSnapshot()` (which always
supplies a fresh, already-immutable array). Every production call site is that one method, and nothing inside
`Build*` invokes arbitrary user code that could mutate the caller's list mid-construction - so this was not a
reachable production correctness bug - but the `internal` signature is unchanged and is exercised directly by
this PR's own tests (and any future caller) with arbitrary `IReadOnlyList<ParameterExpression[]>` values,
including a plain mutable `List<T>`, so silently narrowing the contract was still a real regression worth
fixing rather than justifying away.

Fixed by changing `ScopeState.EnclosingScopes`'s type from `IReadOnlyList<ParameterExpression[]>` to the
concrete `ParameterExpression[][]` - the EXACT runtime type `CaptureLexicalScopeSnapshot()` already returns
(`Array.Empty<ParameterExpression[]>()` or `List<ParameterExpression[]>.ToArray()`) - and detecting it via a
type check in `ScopeState`'s constructor: `enclosingScopes as ParameterExpression[][] ?? CopySnapshot(enclosingScopes)`.
The production path (already the exact array type) stores the reference directly, zero extra allocation,
exactly as before this fix; any OTHER `IReadOnlyList<ParameterExpression[]>` (a `List<T>`, for instance) is
copied once into a fresh array, restoring the pre-P4 snapshot guarantee for that caller. Two new regression
tests in `ExpressionCanonicalOrderScopeStateTests.cs` prove this concretely: `BuildKey_ArrayAndListEnclosingScopes_ProduceEqualKeys_ForTheSameBoundParameter`
(the array fast path and the list defensive-copy path must resolve the identical bound-parameter key) and
`BuildKey_MutatingCallerListAfterConstruction_DoesNotAffectAlreadyBuiltKey` (a key built from a caller-owned
mutable list must remain structurally correct after the caller later clears that same list instance).

**Finding 2 - the CPU-neutrality claim was not yet earned; the "+8B lambda" delta needed re-checking.** The
review correctly flagged several single-run timing deltas in the original write-up that did not fit "neutral
or better" (notably +32.4% for the 8-enclosing-scopes `BuildKey` scenario and +9.8% for the n=8 multiplicative
integration scenario), plausibly caused by `BuildParameter`'s hot loop indexing `scopes.EnclosingScopes`
through the `IReadOnlyList<ParameterExpression[]>` interface (Finding 1's type) instead of a concrete array -
an extra virtual-dispatch layer in a very short, very hot loop. It also asked whether the steady +8 byte/call
increase for the two nested-lambda `BuildKey` scenarios was genuinely a small regression (not noise, since
allocation figures are exactly reproducible run to run) rather than something to wave away.

Both were investigated with a round-2 harness, and both are now resolved:

- Switching `ScopeState.EnclosingScopes` to the concrete `ParameterExpression[][]` array type (Finding 1's fix)
  changes `BuildParameter`'s hot loop from an interface-typed indexer call to a plain array element access.
  Re-benchmarking the flagged scenarios, each repeated 5 independent times within the same process (warmup
  extended to 20,000-30,000 iterations plus a 100ms sleep before each measurement, to let the background
  tier-1 JIT compiler finish promoting the hot delegates - see the methodology note below) now shows every
  previously-flagged scenario as a clear IMPROVEMENT, not a regression or even a wash:

  | Scenario | Baseline (steady-state) | Candidate (steady-state) | Δ |
  | --- | --- | --- | --- |
  | `BuildKey`, 1 enclosing scope | 294.8 ns | 253.8 ns | **-13.9%** |
  | `BuildKey`, 8 enclosing scopes | 84.6 ns | 59.1 ns | **-30.1%** (was reported +32.4% from a single, likely under-warmed run) |
  | `CanonicalizeAdditiveExpression`, n=8 opaque | 2188.1 ns | 1980.2 ns | **-9.5%** |
  | `CanonicalizeMultiplicativeExpression`, n=8 | 926.95 ns | 771.1 ns | **-16.8%** (was reported +9.8%) |
  | `CanonicalizeAdditiveExpression`, n=32 opaque | 8293.9 ns | 7661.2 ns | **-7.6%** |
  | `CanonicalizeMultiplicativeExpression`, n=32 | 3745.7 ns | 3200.0 ns | **-14.6%** |

  ("Steady-state" = average of runs 2-5 of 5 within-process repeats, discarding run 1 as a warm-up outlier -
  see the methodology note.) Allocation figures were re-confirmed byte-identical to the original round-0
  report at every one of these rows (e.g. 176.00 B/op for the 8-scope case, 1480.03 B/op for n=8
  multiplicative), confirming the round-2 harness is measuring the same code paths, not a different scenario.

- The nested-lambda "+8 byte" delta was real, not noise, exactly as flagged, and had an identified, fixable
  cause: `scopes.NestedScopes ??= new List<ParameterExpression[]>()` used `List<T>`'s default first-growth
  capacity (4), while the pre-P4 combined list was sized for `enclosingScopes.Count + 2`. Changed to
  `new List<ParameterExpression[]>(2)` - 2 being a reasonable default for how deep this class's own nested
  cases realistically go (its own benchmarked scenarios never exceed two levels), not a magic number tied to
  the old sizing formula. Re-measured: `ONE nested lambda` dropped from 336 B/op (pre-P4 baseline) to 328 B/op
  (candidate with the capacity fix) - a **-8 byte** IMPROVEMENT over baseline, not the +8 byte regression
  round-0's default-capacity `List<T>()` produced; `TWO nested lambda levels` dropped from 552 B/op (baseline)
  to 544 B/op (candidate) - likewise a small improvement. Neither nested-lambda scenario is a regression
  anymore at all.

**Methodology correction discovered while investigating Finding 2 (disclosed, since it revises the original
report's CPU numbers).** Re-running the flagged scenarios revealed that a single Bench call's warmup loop
(2,000-2,005 iterations in the original round-0 harness) was NOT always sufficient for .NET 8's tiered/dynamic-PGO
JIT to finish promoting the measured delegate to fully-optimized code before the timed region started: the
FIRST of 5 repeated within-process runs of the identical scenario consistently timed 2-4x slower than runs
2-5, which then stabilized tightly - a classic under-warmed-JIT signature, not measurement noise from GC or OS
scheduling (which would not produce a monotonic one-time step-down). This means the original round-0 report's
absolute ns/op figures for EVERY scenario (not just the ones under review) likely included some amount of
this warm-up cost, though the RELATIVE baseline-vs-candidate comparison for allocation (unaffected by JIT
tiering) remains fully valid and unchanged. The round-2 harness fixes this with a longer warmup floor
(20,000-30,000 iterations, or 2x the measured iteration count for the canonicalization scenarios, whichever is
larger) plus a 100ms sleep before each measurement window to give the background tiering compiler time to
complete; both the pre-P4 baseline and the P4 candidate were re-measured under this corrected methodology for
every scenario in Finding 2's table above, so that comparison is apples-to-apples. This report does not claim
the original round-0 absolute numbers were fabricated or the candidate-vs-baseline DIRECTION was wrong
anywhere except the two scenarios Finding 2 specifically flagged (which is exactly why the review caught
real, fixable issues) - it discloses the methodology gap rather than silently replacing every number in the
original report.

**Finding 3 (reviewer's reporting concern) - "bound parameters" in the integration benchmark needed
confirming, not just asserting.** The review asked whether the harness's direct reflected calls to
`CanonicalizeAdditiveExpression`/`CanonicalizeMultiplicativeExpression` actually saw their parameters as
BOUND (going through `CaptureLexicalScopeSnapshot()`'s ambient stack) or FREE (if the harness's `onEnter`
call did not reach the same stack). Traced directly: `ExpressionSimplifier.OnEnterLambdaScope` (the method
the harness invokes via reflection before each canonicalization call) does exactly one thing -
`LexicalScopeStack.Add(parameters)` - where `LexicalScopeStack` is the very `[ThreadStatic]` backing field
`CaptureLexicalScopeSnapshot()` reads inside `CanonicalizeAdditiveExpression`/`CanonicalizeMultiplicativeExpression`
themselves; there is no exact-type gating on this hook (unconditional since S4 review round 7 - see that
section), so a plain `new ExpressionSimplifier()` (what the harness uses) reaches it directly. This is the
identical mechanism `ExpressionSimplifierAdditiveSortScaleTests`' own `EnterScope`/`ExitScope` helpers already
rely on (P1's own precedent), not a new or different assumption. The harness's parameters are therefore
genuinely bound, not free, for the entire integration benchmark table - confirmed by tracing the exact call
chain, not merely asserted.

**Compatibility unchanged from the round-0 report:** `BuildKey`'s/`BuildKeys`' own `internal` signatures are
still unchanged; only `ScopeState`'s internal field type and the private `Build*` helper signatures changed.

**Validation after round-1 fixes (2026-09-24, in order):**

1. `ExpressionCanonicalOrderScopeStateTests` (now 5 tests: the original 3 plus the two new Finding-1
   regression tests) + `ExpressionSimplifierAdditiveSortScaleTests` (6) + `ExpressionSimplifierStructuralCanonicalizationTests`
   (46): 57/57 passed.
2. Full `UtilsTest/Mathematics/Expressions` namespace: 482/482 passed (477 pre-round-1-fix tests, unchanged,
   plus the 5 tests now in `ExpressionCanonicalOrderScopeStateTests` - the original 3 plus the 2 new
   Finding-1 regression tests).
3. Full `UtilsTest.Unit`: 7843/7843 passed, 0 skipped.
4. Full `UtilsTest.Functional`: 383/383 passed (built and run separately from `UtilsTest.Security` after an
   unrelated transient VSIX-packaging race between the two parallel builds' shared `Utils.Parser.VisualStudio`
   dependency; re-running `UtilsTest.Functional` alone succeeded cleanly, confirming the first failure was a
   build-concurrency artifact, not a code issue).
5. Full `UtilsTest.Security`: 225/228 passed, 3 skipped - the same three pre-existing, unrelated,
   platform-gated tests noted throughout this roadmap.
6. Release build of `Utils.sln`: succeeded, 0 errors.
7. `master` re-checked (`git fetch origin` + `git rev-parse`): still unchanged at `77d571de...`.

This PR remains opened for review only and is **not** merged.

#### S5 P4 review round 2 (2026-09-25, PR #606 human review at commit `a79fffd4`) — CS1734 fix confirmed; snapshot contract gap on the generic entry point closed

A second human review pass confirmed the round-1 CS1734 fix (a `<paramref name="enclosingScopes"/>` inside
`ScopeState`'s TYPE-level `<remarks>`, referencing a parameter that does not exist at the type level - only
the constructor legitimately has one by that name; corrected to a plain `<c>` reference) was correct and
behavior-preserving. It also confirmed CI's `security-tests` failure at that commit
(`SmtpClient_SendMailAsync_CancelDuringRcptResponse_PoisonsWithoutRset` expecting an exact `OperationCanceledException`
type but observing `TaskCanceledException`) was unrelated to this PR - #606 touches only
`ExpressionCanonicalOrder`, its tests, and this roadmap file - and did not block the finding below.

**Finding - the round-1 fix only restored the snapshot guarantee for NON-array inputs; a caller-owned array
reaching the generic entry point was still aliased, not copied.** Round 1's `ScopeState` constructor was
`EnclosingScopes = enclosingScopes as ParameterExpression[][] ?? CopySnapshot(enclosingScopes)` - a RUNTIME
type check. This correctly restores the pre-P4 snapshot guarantee for a `List<T>` or any other non-array
shape (round 1's own regression test covers exactly that), but a caller that happens to pass an actual
`ParameterExpression[][]` array to the GENERIC `BuildKey`/`BuildKeys` entry points (not
`ExpressionSimplifier`'s own trusted, exclusively-owned snapshot - any other array, including one the caller
still holds and mutates) also matches `as ParameterExpression[][]` and skips the defensive copy, exactly
reproducing the aliasing hazard Finding 1 (round 1) had fixed for every OTHER input shape. Before P4, even an
array input was copied into the working `List<T>`; a runtime-type check alone cannot distinguish "this is the
exact array type" from "this is the exact array type AND I am the only thing that will ever touch it" - only
the call site (which method the caller chose) can express that distinction.

Fixed by replacing the single runtime-checked constructor with two separate `ScopeState` constructor
overloads, selected by the STATIC type of the argument at the call site rather than by inspecting the
argument's runtime type:

- `ScopeState(IReadOnlyList<ParameterExpression[]> enclosingScopes)` - reached by the generic `BuildKey`/
  `BuildKeys` entry points - now ALWAYS defensively copies via `CopySnapshot`, unconditionally, regardless of
  the argument's runtime type.
- `ScopeState(ParameterExpression[][] enclosingScopes)` - a new zero-copy constructor, reachable only through
  two new internal entry points, `BuildKeyFromSnapshot(Expression?, ParameterExpression[][])` and
  `BuildKeysFromSnapshot(IReadOnlyList<Expression>, ParameterExpression[][])`, which store the array directly
  with no copy.

`ExpressionSimplifier`'s three production call sites (`CanonicalizeAdditiveExpression`'s per-term key,
`CanonicalizeAdditiveExpression`'s per-argument `BuildKeys` call, and `CanonicalizeMultiplicativeExpression`'s
per-factor key) now call `BuildKeyFromSnapshot`/`BuildKeysFromSnapshot` instead of the generic entry points,
with `CaptureLexicalScopeSnapshot()`'s return type narrowed from `IReadOnlyList<ParameterExpression[]>` to the
concrete `ParameterExpression[][]`. This is a call-site convention, not a compiler-enforced restriction:
`BuildKeyFromSnapshot`/`BuildKeysFromSnapshot` are `internal`, so any other code inside `Utils` could still
call them with an arbitrary, non-snapshot array and silently violate the trust contract - nothing in the type
system prevents that. What the narrowed return type DOES achieve is local, at these three call sites only:
`scopes` being statically typed as `ParameterExpression[][]` there means these particular calls necessarily
resolve to the zero-copy overload, so production's own call sites cannot regress to the defensive-copying path
by accident. This keeps every production benchmark from round 0/round 1 fully intact (production still takes
the zero-copy path unconditionally at these three sites) while making the generic entry points behave
identically to the pre-P4 baseline for ANY caller, array or not - both are trusted-input-agnostic once again,
exactly as they were before P4 started.

Two new regression tests in `ExpressionCanonicalOrderScopeStateTests.cs` close the gap concretely:
`BuildKey_MutatingCallerArrayAfterConstruction_DoesNotAffectAlreadyBuiltKey` (mirrors round 1's
List-mutation test, but with a caller-owned `ParameterExpression[][]` array instead of a `List<T>` - a key
already built via the generic `BuildKey` entry point must remain structurally correct after the caller
mutates that same array's only frame) and `BuildKeyFromSnapshot_ProducesSameKeyAsGenericBuildKey_ForTheSameBoundParameter`
(the two entry points must remain behaviorally interchangeable for a correctly-behaving caller, differing only
in whether they copy).

**Compatibility:** `BuildKey`'s/`BuildKeys`' own `internal` signatures are unchanged. `BuildKeyFromSnapshot`/
`BuildKeysFromSnapshot` are new `internal` surface; `CaptureLexicalScopeSnapshot`'s return type change
(`IReadOnlyList<ParameterExpression[]>` → `ParameterExpression[][]`) is private to `ExpressionSimplifier`.

**Validation after round-2 fixes (2026-09-25, in order):**

1. `ExpressionCanonicalOrderScopeStateTests` (now 7 tests: round 1's 5 plus this round's 2 new tests) +
   `ExpressionSimplifierAdditiveSortScaleTests` (6) + `ExpressionSimplifierStructuralCanonicalizationTests`
   (46): 59/59 passed.
2. Full `UtilsTest/Mathematics/Expressions` namespace: 620/620 passed.
3. Full `UtilsTest.Unit`: 7845/7845 passed, 0 skipped.
4. Release build of `Utils.sln`: succeeded, 0 errors (confirms the round-1 CS1734 fix independently).

This PR remains opened for review only and is **not** merged.

aude/s5-p5-comparer-resimplification-cache
#### S5 progress (2026-09-26) — P5: comparer-driven re-simplification reuse, benchmarked and REJECTED

**Baseline.** `master` at `103fdbbf5244a1e6c1449169b207d6577dadc943` (PR #606, the P4 commit) - confirmed to
be current `master` (`git fetch origin` + `git rev-parse origin/master`) before branching; `origin/master` did
not advance during this work, so no rebase was needed before the validation below.

**Audited finding, as given (not re-derived here).** `TransformCore` is deliberately one-pass at a matched
root, so `ExpressionComparer` legitimately performs a second public simplification pass; P3 (S5, already
merged) deduplicates a candidate's re-simplification only WITHIN one `AdditionOfEqualsElements`/
`SubstractionOfEqualsElements` rule invocation, via a per-invocation `FactorEqualityProbe`. A deeply nested,
left-associated additive/subtractive chain creates a NEW `FactorEqualityProbe` at every level, discarded once
that level's rule invocation returns, so nothing is carried over between levels. The task brief characterized
this as the reason public `Simplify()` end-to-end cost so far exceeds directly benchmarked canonicalization
cost, and prescribed a second, narrower, `[ThreadStatic]`, top-level-`Transform`-scoped cache - keyed by
operand object reference, restricted to a lambda-free ordinary-arithmetic eligibility subset - as a secondary
source behind `FactorEqualityProbe`'s own local cache.

**Implementation (exactly as prescribed).** `Utils/Expressions/ExpressionSimplifier.cs`:

- `[ThreadStatic] Dictionary<Expression, Expression>? _factorComparisonSimplificationCache` and
  `[ThreadStatic] bool _factorComparisonSimplificationCacheActive`, keyed with
  `ReferenceEqualityComparer.Instance`, dictionary allocated lazily only when an eligible result is first
  ready to store.
- `Transform(Expression)` (the existing top-level boundary that already saves/restores `_lexicalScopeStack`)
  extended to also save `_factorComparisonSimplificationCache`/`_factorComparisonSimplificationCacheActive`,
  reset the cache to `null` and the active flag to `true` before calling `TransformCore`, and restore both in
  `finally` - giving every top-level `Transform`/`Simplify` call, including `ExpressionComparer.SimplifyForComparison`'s
  own re-entrant call through the exact same method, its own independent, empty P5 boundary, exactly like the
  pre-existing lexical-scope boundary.
- `CanReuseFactorComparisonAcrossRuleInvocations(Expression?)` (private `static`): `true` only for `null`
  (an absent `Conversion`), a numeric `ParameterExpression`, a native-numeric non-null `ConstantExpression`,
  an `IsOrdinaryUnaryNegate` unary over an eligible operand, or an `IsOrdinaryBinaryArithmetic` binary whose
  `Left`/`Right`/`Conversion` are all recursively eligible - `false` for every other node kind (method calls,
  member access, lambdas, custom/lifted operators, opaque constants, conditionals, extension nodes), strictly
  narrower than `FactorEqualityProbe.MightInvokeUserCodeWhenSimplified`'s own per-rule-invocation predicate.
- `TryGetFactorComparisonSimplification`/`CacheFactorComparisonSimplification` (private `static`): read/write
  the shared cache, both no-ops (the former a miss, the latter nothing stored) when
  `_factorComparisonSimplificationCacheActive` is `false`.
- `FactorEqualityProbe.GetOrSimplify` modified exactly as prescribed: on a local-cache miss, classify the
  operand via `CanReuseFactorComparisonAcrossRuleInvocations`; if eligible, consult the shared cache before
  calling `ExpressionComparer.SimplifyForComparison`; after a successful simplification, store it in both the
  local (P3) cache and, if eligible, the shared (P5) cache. `IsCacheable`'s classification, its ordering
  relative to `GetOrSimplify` (round-7 fix), `Equals`'s three-step contract
  (`TryFastPathEquals`/`SimplifyForComparison`/`StructuralEqualsAfterSimplification`), and every other P3
  behavior were left unmodified.

No change was made to `ExpressionComparer.cs`, `ExpressionTransformer`, rule ordering, `TransformCore`'s
one-pass contract, or bottom-up canonicalization, per the task brief's explicit boundaries. A temporary public
`static long ExpressionComparer.DiagnosticSimplifyForComparisonCallCount` counter, incremented at the single
`SimplifyForComparison` entry point, was added for the diagnostic benchmark below and fully reverted before
this commit (confirmed by `git diff`/`git status` showing no changes to `ExpressionComparer.cs` in the final
state of this branch).

**Why nested/re-entrant `Simplify()` calls stay correctly isolated (and why that is exactly what defeats this
cache - see the rejection below).** Every call to `ExpressionComparer.SimplifyForComparison` - including one
triggered from deep inside `FactorEqualityProbe.GetOrSimplify` itself, synchronously nested within an
already-in-progress outer `Transform` call on the same thread - re-enters through the same `Transform` method,
which unconditionally resets `_factorComparisonSimplificationCache` to `null` and restores the caller's cache
only in its `finally` block once that nested call returns. This is required for correctness (per the task
brief's own section 6.2/6.3: a nested call must never consume or leak into the outer traversal's cache), and
was implemented exactly as specified. The consequence, discovered only once end-to-end call-count/allocation
data was in hand (see below), is that the shared cache can only ever be *populated* by, and *read back from*,
comparisons made directly within `FactorEqualityProbe.GetOrSimplify` at the SAME tree level as each other -
never by the (expensive, exponential) recursive re-walk that happens *inside* a nested `SimplifyForComparison`
call, since that recursion reaches numeric-constant folding (`AdditionOfConstants`, etc.) directly through
ordinary bottom-up `TransformCore` descent, never through `FactorEqualityProbe`/the P5 cache at all.

**Benchmark methodology.** Standalone temporary console harness (not part of this repository; built and run
from this session's scratch directory), Windows 11, .NET 8.0.31, Release, `ProjectReference` to `Utils.csproj`.
Primary metric: PUBLIC end-to-end `new ExpressionSimplifier().Simplify(source)`, per the task brief's own
requirement (not a direct reflected-rule micro-benchmark). Each scenario built its source expression once
outside the measured region, ran a budget-based warmup (up to 500 ms or a size-dependent iteration cap,
whichever came first - not a fixed 2 000-iteration token warmup), then measured with `GC.Collect()` x2 before
starting the clock, `Stopwatch` for elapsed time, and `GC.GetAllocatedBytesForCurrentThread()` for allocation,
both around a budget-based measurement loop (up to 2-5 seconds or a size-dependent iteration cap). Baseline and
candidate were run as two separate process invocations of the same harness, rebuilt against the corresponding
commit. A single untimed `SimplifyForComparison`-call counter (the temporary diagnostic field above) was read
before/after the measurement loop and divided by the iteration count to report calls/op.

**Combinatorial cost growth forced n=32 (and, for one control family, n=16) out of scope as infeasible.** The
task brief's own families A/B/C use a left-associated chain of `n` terms with NO shared factor (family A/B) or
one shared bound lambda (family C). Measured directly: family A's allocation per call grew from 52 204 B (n=4)
to 972 158 B (n=8, ×18.6) to 252 295 040 B (n=16, ×259.5) - consistent with roughly doubling cost per
*additional term*, i.e. `O(2^n)`, not the polynomial growth the already-merged P1-P4 canonicalization fixes
exhibit. Extrapolating this ratio, n=32 was estimated at multiple hours per call and was never attempted for
any family (the harness aborts a size sweep once the previous size's measured cost exceeds 10 ms/op, rather
than probing the next size directly and risking an unbounded single call - the very first, naive attempt at
this benchmark had to be killed mid-run at n=16 for exactly this reason before this safeguard was added).
Family G (multiplicative-only control) unexpectedly showed the SAME combinatorial growth pattern (7 406 B at
n=4 to 38 067 111 B at n=16, ×5 143) despite performing no `Add`/`Subtract` factoring at all - confirming, as
disclosed rather than investigated further (out of scope for this PR), that at least one OTHER, unrelated
resimplification hazard exists in the multiplicative rule family (`Multiplication`'s constant-folding rules
call `ExpressionComparer`-adjacent machinery independently of `AdditionOfEqualsElements`/
`SubstractionOfEqualsElements` - see `ExpressionSimplifier.cs`'s multiplication region); G was therefore also
capped at n=16 for the same infeasibility reason, unrelated to this PR's own change.

**Results (n=4/8/16; B/op deterministic and reproduced byte-for-byte across repeated runs of the SAME commit;
ns/op noisier run-to-run and reported for completeness only, per this stage's own "disclose, do not
overinterpret timing noise" rule):**

| Scenario | Baseline B/op | Candidate B/op | Δ B/op | Baseline SimplifyForComparisonCalls/op | Candidate SimplifyForComparisonCalls/op |
| --- | --- | --- | --- | --- | --- |
| A (additive near-miss) n=4 | 52 204.0 | 55 116.7 | **+2 912.7 (+5.6%)** | 50.00 | 50.00 |
| A n=8 | 972 158.4 | 1 023 113.7 | **+50 955.3 (+5.2%)** | 890.00 | 890.00 |
| A n=16 | 252 295 040.0 | 265 421 088.0 | **+13 126 048 (+5.2%)** | 229 370.00 | 229 370.00 |
| B (subtractive near-miss) n=4 | 101 170.8 | 103 556.7 | **+2 385.9 (+2.4%)** | 90.00 | 88.00 |
| B n=8 | 2 691 172.0 | 2 803 726.3 | **+112 554.3 (+4.2%)** | 2 418.00 | 2 338.00 |
| B n=16 | 755 953 896.0 | 795 117 036.0 | **+39 163 140 (+5.2%)** | 687 090.00 | 686 102.00 |
| C (bound-lambda additive) n=4 | 53 020.5 | 55 933.1 | **+2 912.6 (+5.5%)** | 50.00 | 50.00 |
| C n=8 | 973 686.0 | 1 024 641.5 | **+50 955.5 (+5.2%)** | 890.00 | 890.00 |
| C n=16 | 252 297 063.2 | 265 423 222.1 | **+13 126 158.9 (+5.2%)** | 229 370.00 | 229 370.00 |
| F (function-like control) n=4 | 58 333.7 | 59 693.7 | **+1 360.0 (+2.3%)** | 50.00 | 50.00 |
| F n=8 | 1 085 351.6 | 1 111 341.6 | **+25 990.0 (+2.4%)** | 890.00 | 890.00 |
| F n=16 | 281 659 261.7 | 288 382 498.3 | **+6 723 236.6 (+2.4%)** | 229 370.00 | 229 370.00 |
| G (multiplicative, no-factoring) n=4 | 7 320.1 | 7 320.1 | 0 (unchanged) | 14.00 | 14.00 |
| G n=8 | 139 377.7 | 139 377.7 | 0 (unchanged) | 254.00 | 254.00 |
| G n=16 | 36 223 093.0 | 36 223 094.3 | +1.3 (noise-level) | 65 534.00 | 65 534.00 |
| D (second-pass shape) | AST check | PASS both | - | - | - |
| E (hostile-constant invocation count) | `Equals` called 1x/call, both | unchanged | - | - | - |

CPU (`ns/op`) moved in the same direction as allocation for A/B/C/F (roughly +2-7% candidate-slower, noisier
run-to-run than the allocation figures) and was flat for G, consistent with the allocation story rather than
contradicting it.

**Causal analysis: WHY the cache never gets a hit for these families, and why it still costs allocation.**
Traced by hand against the actual `AdditionOfEqualsElements`/`SubstractionOfEqualsElements` control flow for
family A's near-miss shape: at each nesting level, the accumulated left subtree is augmented (`leftleft =
Constant(1)`, `leftright = <the whole accumulated subtree>`), so `GetOrSimplify` is called on that whole
subtree - which IS eligible (built only from `Add`/`Multiply`/numeric parameters/constants) - but that
subtree object is used at MOST twice within that ONE level's `FactorEqualityProbe` (already deduplicated by
P3 alone) and is NEVER passed to a DIFFERENT `FactorEqualityProbe` instance again: the next level up receives
a NEW, larger accumulated object (the previous one plus one more term), never the SAME reference. The
expensive part - `ExpressionComparer.SimplifyForComparison` re-walking that whole accumulated subtree from
scratch - happens through the SimplifyForComparison call's OWN, freshly-isolated `Transform` boundary (as it
must, by design - see above), which cannot see, populate, or benefit from the OUTER cache at all; the
recursive explosion this causes is entirely internal to that nested, independent traversal, which itself hits
the identical pattern one level down, giving the observed `O(2^n)` growth. The SAME reasoning applies to a
"successful factoring" shape (e.g. `2*x + 3*x + 4*x + ...`, all sharing one variable, traced by hand but not
separately benchmarked): each successful factor wraps the previous coefficient sub-expression into a BRAND
NEW, never-before-seen composite node before the next level's comparison, so the previously-cached inner
coefficient is never looked up again as a direct candidate either - it becomes an inert child of a new object,
and the new object's OWN later resimplification reaches it (if at all) by ordinary constant-folding through
`TransformCore`, never through `FactorEqualityProbe`. In short: successfully caching an operand at level K
does not help level K+1, because level K+1 never re-presents that SAME object to `FactorEqualityProbe` - it
always presents a newly constructed super-tree instead. Meanwhile, the added `CanReuseFactorComparisonAcrossRuleInvocations`
recursive tree walk runs on every `GetOrSimplify` miss (i.e. on every distinct accumulated subtree, at every
level, for these families) and, when eligible, records an entry in the shared dictionary that is never
subsequently read back - consistent with, and sufficient to fully explain, the measured allocation increase
(dictionary growth/resizing for entries that are written once and never hit), without needing to invoke any
other mechanism.

**Family G's neutrality is the one prediction this experiment confirmed exactly.** Since G never calls
`AdditionOfEqualsElements`/`SubstractionOfEqualsElements` at all, `FactorEqualityProbe`/the P5 cache is never
constructed or consulted, and the measured allocation is either byte-identical (n=4/n=8) or different by 1.3
bytes at n=16 (measurement-level noise, not a real per-call cost) - confirming the new top-level cache
boundary genuinely costs nothing when unused, exactly as the task brief's own acceptance bar for this control
requires.

**Performance acceptance: NOT met - REJECTED.** Per the task brief's own required bar ("For at least A and B
at n>=8: nested `SimplifyForComparison` calls clearly decrease; allocations clearly decrease... Treat >5%
repeatable CPU regression or a repeatable allocation regression at n>=8 as a failure"): nested call counts were
UNCHANGED (A, C, F: byte-for-byte identical; B: a statistically insignificant ~0.14% decrease, most likely
sampling noise at only 4 measured iterations) rather than decreased, and allocation at n=8/n=16 INCREASED by a
reproducible ~2-6% across every family that exercises the modified rules (A, B, C, F), clearing the stated >5%
regression threshold for A, C, and B (n=16). G alone met its own neutrality bar. Per the task brief's own
explicit instruction for this outcome, **the production change is reverted in full** (`Utils/Expressions/ExpressionSimplifier.cs`
is unchanged from the `103fdbbf...` baseline on this branch) rather than substituted with a different,
un-reviewed optimization. No new tests were added, since there is no shipped behavior change to cover; the
full pre-existing `ExpressionSimplifierComparerBatchingTests` suite (P3's own regression coverage, listed in
the task brief as mandatory-unchanged) was re-run against the reverted tree to confirm it is exactly the
already-merged P3/P4 baseline.

**Validation (2026-09-26, on the reverted tree, in order):**

1. `ExpressionSimplifierComparerBatchingTests` (13 tests, P3's own regression suite): 13/13 passed, unchanged.
2. `ExpressionSimplifierStructuralCanonicalizationTests`: 46/46 passed, unchanged.
3. `UtilsTest.Mathematics.Expressions` namespace (`--filter "FullyQualifiedName~UtilsTest.Mathematics.Expressions"`):
   484/484 passed.
4. Release build of `Utils.sln`: succeeded, 0 errors, warnings unchanged from the `103fdbbf...` baseline.
5. `git diff`/`git status` against `103fdbbf...` for `Utils/Expressions/ExpressionSimplifier.cs` and
   `Utils/Expressions/ExpressionComparer.cs`: empty - confirms both the rejected P5 change and the temporary
   diagnostic counter were fully reverted.
6. `master` re-checked immediately before this validation (`git fetch origin` + `git rev-parse`): unchanged at
   `103fdbbf...`, so no rebase was needed before opening the PR.

**S5 follow-ups still open (unchanged by this PR, listed here again for continuity, plus one new item this
investigation surfaced):**

- The end-to-end nested-canonicalization/re-simplification construction-cost hazard remains open. This PR's
  own investigation narrows *why* P3-style per-invocation caching cannot close it further: the redundant work
  lives inside independently-isolated nested `Simplify()` traversals (required for correctness), not in
  cross-rule reuse opportunities within a single traversal - so any future attempt at this hazard needs a
  fundamentally different mechanism (for example, proving when a nested `SimplifyForComparison` call's input
  is ALREADY a fixed point and can be skipped entirely, which is a correctness-sensitive change well beyond
  this stage's "reuse only" boundary) rather than a wider cache.
- **New:** family G's own combinatorial cost growth (unrelated to `AdditionOfEqualsElements`/
  `SubstractionOfEqualsElements`, confirmed by this PR's benchmark) indicates a SEPARATE resimplification
  hazard somewhere in the multiplicative rule family, not yet characterized or audited.
- Reflection-metadata caching for `CompareType`/`CompareMethod`/`CompareMember` remains unexplored, as noted
  throughout S4/S5.

This PR is opened for review only and is **not** merged, per the task brief. It ships a documentation-only
change (this roadmap entry); no production or test code differs from the `103fdbbf...` baseline.

#### S5 P5 — cross-rule comparer re-simplification cache (rejected experiment, 2026-10-01)

### Audited finding

- `TransformCore` is deliberately one-pass at a matched root.
- `ExpressionComparer` therefore legitimately performs a second public simplification pass.
- P3 deduplicates candidates only within one Add/Sub factoring-rule invocation.
- Deeply nested left-associated expressions create many independent probes.
- The same growing arithmetic subtree can consequently be comparer-simplified again at parent levels.
- Sharing arbitrary `TransformCore` results is unsafe because of lexical scopes, public-comparer top-level
  isolation, and observable user code.
- P5 therefore evaluated sharing only successfully comparer-simplified, ordinary lambda-free numeric
  arithmetic subtrees, and only inside one public `Transform` call.

The exact benchmarked implementation is preserved in audit commit `01e48db`; the experiment used base `11ab6df13848b8b494790a44c588b13ed713a282` (the locally available current
`master` descendant of audited SHA `103fdbbf5244a1e6c1449169b207d6577dadc943`; this checkout has no configured
Git remote, so an origin fetch could not be performed). It added a lazy, reference-identity dictionary plus
an active flag as `[ThreadStatic]` state, saved/reset/restored both in `Transform` alongside the lexical scope,
and consulted that cache only after P3 had classified both operands. Nested public/comparer `Simplify()` calls
therefore established fresh sessions and restored their caller's session. Eligibility was restricted exactly
to non-null native numeric constants, numeric parameters, ordinary numeric negation, and ordinary non-lifted
Add/Subtract/Multiply/Divide/Power trees (including every non-null conversion child). Custom/lifted operators,
lambdas, calls, members, opaque constants, and every other node kind were rejected.

A standalone Release harness outside the repository preconstructed every expression, warmed each scenario for
at least 700 ms, calibrated measurement work for at least 250 ms, measured elapsed time and
`GC.GetAllocatedBytesForCurrentThread()`, and used a temporary counter at the single
`ExpressionComparer.SimplifyForComparison` entry point. The counter was removed after measurement. Results are
per public `new ExpressionSimplifier().Simplify(source)` call:

| Family | n | Baseline ms | Candidate ms | Baseline bytes | Candidate bytes | Baseline calls | Candidate calls |
|---|---:|---:|---:|---:|---:|---:|---:|
| A additive near miss | 4 | 0.6564 | 0.7752 | 53,616 | 56,534 | 50 | 50 |
| A additive near miss | 8 | 1.8179 | 1.7815 | 997,482 | 1,048,442 | 890 | 890 |
| B subtraction near miss | 4 | 0.2261 | 0.8730 | 103,105 | 105,497 | 90 | 88 |
| B subtraction near miss | 8 | 5.4776 | 5.5713 | 2,755,211 | 2,867,711 | 2,418 | 2,338 |

A second candidate timing run showed the same qualitative result (A/B n=8: 2.1777/6.0951 ms; allocations
1,048,433/2,867,682 bytes; counts 890/2,338). Bound-additive candidate controls measured 0.1087 ms,
57,344 bytes and 50 calls at n=4, and 1.9621 ms, 1,049,970 bytes and 890 calls at n=8. The function-like
n=16 control measured 978.78 ms and 318,474,981 bytes; the multiplication-only n=16 control measured
0.0188 ms and 12,929 bytes. Larger baseline cases were stopped after n=16 became excessively expensive
(A: 676.60 ms/258,821,589 bytes/229,370 calls; B: 1,715.58 ms/775,477,165 bytes/687,090 calls), so n=32
was not used and no unsupported large-size conclusion is claimed.

The diagnostic establishes that the prescribed reference-keyed cache produced no reduction for additive
A and only a small reduction for subtraction B at n=8, while allocations increased by about 5.1% and 4.1%
respectively. It therefore failed the required causal-call and allocation acceptance criteria. The production
implementation and its proposed focused tests were reverted; no runtime or public API change is shipped.
Bottom-up repeated canonicalization remains intentionally untouched and is still a separate follow-up.

Validation of the final state is documentation-only: `git diff --check` passed, and the temporary diagnostic
changes were confirmed absent. No test suite was required or run against the reverted production experiment's
final state. The prescribed implementation is the only rejected experiment recorded here; no alternative
optimization was substituted.


#### S5 P6 — strict structural memoization inside recursive factoring comparisons

**Rejected experiment (2026-10-01).** The experiment used audited/current base
`34f21f1f81246bb1b5edfa3d8c9b9e0ba4a2e061`; the two target expression files were unchanged from that
base. P5's reference identity missed rebuilt equivalent expressions. Although bottom-up canonicalization is
also present, it cannot safely be skipped generically because parent rules observe prepared child shapes.
The dominant audited symptom was recursive comparer simplification, so P6 left transformation,
canonicalization, rule ordering, and the public comparer contract untouched and deduplicated only completed,
safe comparer simplifications.

The candidate added a thread-static session owned by each disposable `FactorEqualityProbe`. Nested probes
incremented the depth and shared the same cache; the outermost exit cleared the first source/result slot and
lazy dictionary. The existing P3 reference cache and its classify-both-before-simplifying-either ordering were
preserved. Only numeric parameters, non-null native numeric constants, ordinary predefined numeric negation,
and ordinary non-lifted Add/Subtract/Multiply/Divide/Power trees were eligible. Results were inserted only
after successful simplification, so exceptions remained uncached and x-before-y behavior remained intact.

The first-slot insertion logic was not re-entrancy-safe, however. An outer cache miss could call the
simplifier while both the first slot and dictionary were empty; a recursively reached factoring probe in the
same session could then populate only the shared first slot. When the outer simplification returned, it saw a
non-empty first slot and attempted to insert its result through the still-null dictionary, causing a
`NullReferenceException`. This is a separate correctness failure in exactly the nested-probe scenario P6 was
intended to support. A future attempt must re-check both cache tiers after re-entrant simplification and must
not assume that their state is unchanged across the call.

The intended memo identity was a strict oriented structural comparer: parameter leaves required reference
identity, and unary/binary operator metadata, lifting flags, ordered children, and conversion were included.
`StructuralEqualsRaw` was deliberately not used because its direct Add/Multiply commutative fallback can
equate `a+b` with `b+a`, while those sources can retain different simplified operand order. The constant
implementation was nevertheless not strict enough: it reused `ExactNumericValue`, whose zero normalization
collapses IEEE `+0.0` and `-0.0`. Consequently, `Divide(1.0, +0.0)` and `Divide(1.0, -0.0)` could share a memo
key even though their simplifications are respectively positive and negative infinity. Any future structural
memo must preserve at least the IEEE bit representations of `float` and `double` constants.

Focused tests covered orientation, association, rebuilt identical trees, distinct same-named parameters,
eligibility/exclusions, reuse, nested lifetime, teardown, exceptions, and nominal thread isolation. Review
found that the concurrency test's `Parallel.Invoke` did not force two sessions to overlap on distinct threads;
a future attempt should use explicit `Thread` instances and a `Barrier` or `ManualResetEventSlim`. The
unchanged P3 and structural-canonicalization suites passed in the candidate.

A standalone Release harness outside the repository preconstructed sources, warmed the simplifier, invoked
public `ExpressionSimplifier.Simplify`, and measured elapsed time and
`GC.GetAllocatedBytesForCurrentThread`. Temporary counters distinguished helper requests, actual underlying
simplifier executions, and memo hits; they were removed before the candidate commit. Median timings from
three measured runs after three warmups were:

| Family | n | Baseline ms | P6 ms | Baseline bytes | P6 bytes | Baseline requests/executions/hits | P6 requests/executions/hits |
|---|---:|---:|---:|---:|---:|---:|---:|
| A additive near miss | 4 | 0.825 | 0.783 | 56,624 | 63,128 | 50 / 50 / 0 | 50 / 45 / 5 |
| A additive near miss | 8 | 7.177 | 4.391 | 1,000,368 | 572,464 | 890 / 890 / 0 | 422 / 267 / 155 |
| A additive near miss | 16 | 453.233 | 124.375 | 258,823,600 | 6,355,312 | 229,370 / 229,370 / 0 | 3,662 / 1,751 / 1,911 |
| B subtraction near miss | 4 | 0.272 | 1.583 | 112,744 | 120,216 | 90 / 90 / 0 | 90 / 82 / 8 |
| B subtraction near miss | 8 | 4.726 | 30.147 | 2,763,728 | 1,575,760 | 2,418 / 2,418 / 0 | 1,154 / 704 / 450 |
| B subtraction near miss | 16 | 1,302.092 | 89.191 | 775,477,192 | 21,380,968 | 687,090 / 687,090 / 0 | 12,306 / 5,676 / 6,630 |
| C bound additive | 4 | 0.152 | 0.216 | 57,440 | 63,944 | 50 / 50 / 0 | 50 / 45 / 5 |
| C bound additive | 8 | 1.657 | 1.353 | 1,001,896 | 573,992 | 890 / 890 / 0 | 422 / 267 / 155 |
| C bound additive | 16 | 432.839 | 15.664 | 258,825,768 | 6,357,480 | 229,370 / 229,370 / 0 | 3,662 / 1,751 / 1,911 |

An isolated B/n=8 confirmation with 30 warmups and ten measurements still regressed from a 10.515 ms
baseline median to 13.106 ms for P6 (about 24.6%), despite allocations falling from 2,763,728 to 1,575,760
bytes and actual executions falling from 2,418 to 704. The execution counter therefore demonstrates that
strict memoization removes repeated simplification work. The P6 hypothesis was therefore correct: structural
identity reached reconstructed repeated work that P5's reference identity missed, and at n=16 reduced actual
executions from 229,370 to 1,751 for addition and from 687,090 to 5,676 for subtraction. This implementation
is nevertheless rejected for **three independent reasons**: the repeatable B/n=8 CPU regression exceeds the
mandatory 5% ceiling; its numeric identity is semantically incorrect for IEEE signed zero; and re-entrant
population of the first slot can leave the insertion path with a null dictionary and cause a
`NullReferenceException`. No alternative optimization was substituted. The decisive performance failure was
established before the remaining control and memo-infrastructure microbenchmarks, so those diagnostics were
not used to override the acceptance gate.

The candidate also failed the Release source-quality gate because adding the overload made the pre-existing
`ExpressionComparer.SimplifyForComparison` XML `cref` ambiguous (`CS0419`). The reverted final state removes
the overload and therefore removes that ambiguity. Unit, Functional, Security, the build, and package jobs
were otherwise green on the reviewed candidate.

The complete benchmarked candidate commit
`64e17c2c6cf2e0de9a312e540ecccb7b72e6fd21` remains reachable in the branch history. An attempted additional push to the
preferred `audit/s5-p6-structural-comparer-memo` name was blocked by the execution environment's missing
GitHub credentials, but the existing remote history already preserves the complete candidate. The PR
branch now reverts `ExpressionComparer.cs`, `ExpressionSimplifier.cs`, and the P6-specific tests completely;
only this rejected-experiment record remains.


#### S5 P7 — adaptive structural memoization threshold

**Rejected experiment (2026-10-01, validation correction).** The audited baseline was
`465ff6fc11dcc8ab8d0a84c88553e60c3c164d04`. The complete counter-free threshold-256 candidate is durably
available on GitHub as `7613239980eab0b1f6ca4d98ea26a8f704058a8c` in the history of
`codex/implementer-la-memoisation-structurelle-adaptative`. P6 proved that structural reuse reaches recursively
rebuilt work, but its aggregate totals could not select a threshold because memo lifetime is one outer
recursive factoring session. P7 therefore counted P3-approved requests before any eligibility, hashing,
equality, lookup, or allocation work; opened sessions lazily; allocated a dictionary only after a successful
second distinct result; used representation-strict constants; and re-read shared state after recursive
simplification.

Review found that the original P7 acceptance record did not contain the isolated confirmation it cited. A
fresh counter-free confirmation used preconstructed sources and ten measured Release runs after 30 warmups
for the critical n=8 cases. B/n=8 was the decisive gate:

| Scenario | Baseline median | P7/256 median | Delta | Baseline bytes | P7/256 bytes |
|---|---:|---:|---:|---:|---:|
| A/n=8 | 11.972 ms | 10.873 ms | -9.2% | 997,792 | 998,808 |
| B/n=8 | 10.457 ms | 17.243 ms | **+64.9%** | 2,754,480 | 2,107,808 |
| C/n=8 | 11.972 ms | 10.476 ms | -12.5% | 999,320 | 1,000,336 |

For ten values, the median is the mean of the fifth and sixth sorted measurements: `(16.9227 + 17.5626) / 2 = 17.24265` ms. The B/n=8 measurements were individually 18.9584, 16.2872, 42.1987, 16.3367, 16.9227, 19.2897,
16.4408, 17.5626, 18.2048 and 16.4605 ms. The outlier does not cause the failure: excluding it still leaves
the candidate far above the 10.457 ms baseline and the mandatory +5% ceiling. The previously published
mixed-family 11.3 ms value was therefore not merely harmless noise, and the statement that an unreported
isolated confirmation justified acceptance was incorrect.

Temporary diagnostics on the exact threshold-256 candidate supplied the previously missing causal evidence:

| Scenario | Requests | Actual comparer-triggered executions | Memo hits | Eligibility checks | Dictionary allocations |
|---|---:|---:|---:|---:|---:|
| A/n=8 | 508 | 508 | 0 | 1 | 0 |
| A/n=12 | 2,092 | 1,642 | 450 | 565 | 4 |
| A/n=16 | 4,380 | 2,824 | 1,556 | 1,833 | 8 |
| B/n=8 | 884 | 759 | 125 | 158 | 2 |
| B/n=12 | 3,452 | 1,881 | 1,571 | 1,706 | 6 |
| B/n=16 | 8,516 | 3,051 | 5,465 | 5,750 | 10 |
| C/n=8 | 508 | 508 | 0 | 1 | 0 |
| C/n=12 | 2,092 | 1,642 | 450 | 565 | 4 |
| C/n=16 | 4,380 | 2,824 | 1,556 | 1,833 | 8 |

Against the baseline actual-execution counts (A/n=16 229,370; B/n=16 687,090), threshold 256 reduces
executions by 98.8% and 99.6%, respectively. Counter-free large-case confirmation also reproduced the causal
benefit: A/n=16 fell from 434.979 ms / 258,821,024 bytes to 17.682 ms / 9,449,416 bytes; B/n=16 fell from
1,623.617 ms / 775,477,592 bytes to 41.843 ms / 21,381,848 bytes. Thus P7 passes the large-case gates but
fails the small/intermediate CPU gate.

A higher threshold does not rescue this design. At 288, B/n=8 remained inactive and measured 8.947 ms with
baseline allocations, but A/n=16 also remained inactive (463.443 ms and 258,821,024 bytes). At 512, B/n=8
was likewise neutral (10.416 ms and baseline allocations), while A/n=16 was also effectively baseline
(437.995 ms and 258,824,000 bytes). The relevant per-session ranges overlap at the activation cliff: 256
activates the expensive B/n=8 sessions, while the next tested protective threshold already loses the required
A/n=16 gain. Consequently no measured threshold satisfies both mandatory gates, and no fine-sweep table can
legitimately support the former 256 acceptance claim.

The production and P7-specific tests are reverted after verifying the durable remote candidate. This also
removes the proposed concurrency test's unbounded `Barrier.SignalAndWait`/`Thread.Join` failure mode, its
under-specified exception assertion, and its incomplete signed-zero semantic coverage from the shipping
branch rather than preserving tests for rejected production. The public comparer, P3 behavior, bottom-up
canonicalization, rule ordering, and runtime API remain unchanged. P7 is rejected; only this corrected,
auditable experiment record remains.

#### S5 P8 — diagnostic trigger-metric characterization

**Diagnostic experiment only (2026-10-02; not an accepted optimization).**

- Audited baseline: `7d76d07d7eccc52362f9fa26a506db44bac09335`.
- Earlier remotely reviewed diagnostic candidate: `f2b010338f7418f8d49ac441aef9a3b29f3e6a9c`.
- Final corrected implementation candidate: `68e9bdf5fd9281a9ab3df483f1fc507fda7e3f5a`.

The final candidate includes the capture-OFF corrections and restoration of the baseline P3 local cache tuple
layout. This final evidence/provenance correction is a separate documentation commit on top of that candidate;
the implementation commit is neither amended nor squashed. The architecture and metric choices came from the
external audit. No structural memo, activation threshold, or production optimization is present.

`NodeCount` counts the root and every child reached by P3's conservative traversal.
`ArithmeticNodeCount` counts ordinary predefined, non-lifted Add/Subtract/Multiply/Divide/Power/Negate
nodes. `ArithmeticDepth` is the continuous ordinary-arithmetic chain at the measured root; every method,
lambda, member, custom/lifted operator, or unsupported node breaks it to zero. The same traversal preserves
P3's user-code safety classification. Metrics use a reference-equality, thread-static cache shared by nested
operations and released at the outermost scope. `ComparisonDepth` is counted centrally with `try/finally`;
cumulative node budget resets at depth one.

`NodeCount`, `ArithmeticNodeCount`, and cumulative node budget are stored as `float` complexity magnitudes.
This prevents integer wraparound when a strongly shared expression DAG is reached through both branches and
therefore doubles its logical-work estimate at each level. Shared sub-expressions are intentionally counted
once per path rather than once per CLR object. Small values remain exact; low-order precision loss at large
magnitudes, and eventual positive infinity, are intentional and harmless for their threshold-comparison use.
`ArithmeticDepth` remains an exact `int`. Existing A/B/C/G/H measurements are unchanged because their values
are small enough to be represented exactly.

After review correction, capture is explicitly opt-in. With capture inactive, comparer simplification takes
the historical direct path, P3 uses its safety-only traversal, no origin/depth/budget state is manipulated,
and no metrics dictionary is allocated. During capture, the reference cache is allocated lazily on its first
metric request and released by the outermost scope.

**Capture-OFF overhead validation (2026-10-04).** A standalone Release harness compared the audited base
`7d76d07d7eccc52362f9fa26a506db44bac09335` against the final opt-in implementation with capture never
enabled. Sources were preconstructed; each process used 20 warmups followed by 21 GC-isolated rounds, with
40 operations per round at n=4 and 2 at n=8. Five fresh baseline/head process pairs were alternated. The
table reports the median of the five per-process medians. Allocation medians were identical byte-for-byte in
every scenario. Every n=8 case stayed within +5%. The original B4 pair-level output was not retained in the
available workspace, PR discussion, or listed CI artifacts, so its direction-change claim cannot be audited
from the original aggregate alone. The B4-only rerun below supplies new pair-level evidence.

| Family/size | Base ms/op | Capture-OFF head ms/op | Delta | Base bytes/op | Head bytes/op |
|---|---:|---:|---:|---:|---:|
| A4 | 0.373110 | 0.368418 | -1.26% | 53,683 | 53,683 |
| A8 | 4.055250 | 4.223150 | +4.14% | 998,860 | 998,860 |
| B4 | 0.364040 | 0.412013 | +13.18% noisy, not repeatable | 103,298 | 103,298 |
| B8 | 5.457900 | 5.505150 | +0.87% | 2,758,884 | 2,758,884 |
| C4 | 0.092230 | 0.095738 | +3.80% | 54,499 | 54,499 |
| C8 | 1.621000 | 1.637400 | +1.01% | 1,000,388 | 1,000,388 |
| G4 | 0.013345 | 0.013275 | -0.52% | 7,549 | 7,549 |
| G8 | 0.245350 | 0.250850 | +2.24% | 143,540 | 143,540 |
| H4 | 0.023482 | 0.023140 | -1.46% | 15,683 | 15,683 |
| H8 | 0.086300 | 0.085850 | -0.52% | 55,884 | 55,884 |

**B4-only capture-OFF evidence rerun (2026-10-06).** The original five pairs were unavailable; the following
are fresh measurements, not reconstructed values for the 2026-10-04 aggregate. Compared the exact audited
baseline against the final corrected implementation candidate above. Both Release builds succeeded using
SDK 10.0.401; the standalone harness ran on .NET 9 (net9.0), referencing the net8.0 library. Dependency restore
used the local package cache; vulnerability-feed access was unavailable. No implementation edits were made.

The source was preconstructed once: four terms with coefficients 2, 3, 4, 5 and distinct free double
parameters x0, x1, x2, x3; coefficient/parameter multiplication order alternates by parity, and the terms
form a left-associated subtraction chain. Each operation used `new ExpressionSimplifier().Simplify(source)`.
Capture was never enabled. Each fresh process performed 20 warmups and 21 GC-isolated rounds of 40 operations;
full collection, finalizer wait, and full collection preceded each round. Elapsed time and current-thread
allocated bytes were divided by 40; the per-process median is the 11th sorted round. The stopwatch contributes
one byte per operation to the reported allocation median. Baseline/head order alternated by pair.

| Pair | Order | Baseline ms/op | Head ms/op | Delta | Baseline bytes/op | Head bytes/op |
|---:|---|---:|---:|---:|---:|---:|
| 1 | Baseline then head | 0.480718 | 0.427348 | -11.10% | 100,898 | 100,898 |
| 2 | Head then baseline | 0.476725 | 0.485588 | +1.86% | 100,898 | 100,898 |
| 3 | Baseline then head | 0.544177 | 0.452558 | -16.84% | 100,898 | 100,898 |
| 4 | Head then baseline | 0.456802 | 0.425310 | -6.89% | 100,898 | 100,898 |
| 5 | Baseline then head | 0.460655 | 0.643047 | +39.59% | 100,898 | 100,898 |

Delta is `100 * (head / baseline - 1)`. The median of the five process medians is 0.476725 ms/op baseline
and 0.452558 ms/op head (-5.07%). Three pairs are faster and two slower; only one pair is slower by more
than 5%. The direction changes across independent pairs, supporting treatment as CPU microbenchmark noise
rather than a demonstrated repeatable regression. B4's original aggregate median is above 5%, but the fresh
pair-level evidence does not demonstrate a repeatable regression. Allocation medians remain identical within
the rerun; its absolute 100,898-byte values are separate from the historical 103,298-byte measurements.
Only B4 was rerun; the existing A/C/G/H and n=8 results were preserved.

The local four-entry P3 cache retains its baseline tuple layout when capture is off; diagnostic metrics remain
in the separately scoped reference cache. Thus the instrumentation checks add no allocation to these measured
paths, and this experiment found no repeatable capture-OFF CPU regression above the 5% criterion. These are
instrumentation-retention measurements only: they validate no demonstrated production regression while
capture is disabled. They do not validate a P9 memo, select D6/A2 or D7/A2, equate event coverage with runtime
savings, or prove memo-hit coverage. No production trigger is selected.

The Release diagnostic harness constructed each source once and ran one public simplification. A is the
left-associated additive near miss, B the subtractive near miss, C A under one lambda, G left-associated
multiplication, and H `2*x + 3*x + ...`. Percentiles use nearest rank. Instrumentation-contaminated timings
and allocations are intentionally omitted.

| family | n | calls | max depth | median | p90 | p95 | median nodes | max nodes | median arith depth | max arith depth |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| A | 4 | 50 | 3 | 2 | 3 | 3 | 1 | 11 | 0 | 3 |
| A | 6 | 218 | 5 | 3 | 4 | 4 | 1 | 19 | 0 | 5 |
| A | 8 | 890 | 7 | 4 | 5 | 6 | 1 | 27 | 0 | 7 |
| A | 10 | 3,578 | 9 | 5 | 6 | 7 | 1 | 35 | 0 | 9 |
| A | 12 | 14,330 | 11 | 6 | 8 | 8 | 1 | 43 | 0 | 11 |
| A | 14 | 57,338 | 13 | 7 | 9 | 9 | 1 | 51 | 0 | 13 |
| A | 16 | 229,370 | 15 | 8 | 10 | 11 | 1 | 59 | 0 | 15 |
| B | 4 | 90 | 3 | 2 | 3 | 3 | 1 | 17 | 0 | 5 |
| B | 6 | 514 | 5 | 2 | 4 | 4 | 1 | 39 | 0 | 7 |
| B | 8 | 2,418 | 7 | 3 | 5 | 5 | 1 | 69 | 0 | 15 |
| B | 10 | 10,338 | 9 | 4 | 6 | 6 | 1 | 107 | 0 | 28 |
| B | 12 | 42,418 | 11 | 5 | 7 | 8 | 1 | 153 | 0 | 45 |
| B | 14 | 171,234 | 13 | 6 | 8 | 9 | 1 | 207 | 0 | 66 |
| B | 16 | 687,090 | 15 | 7 | 9 | 10 | 1 | 269 | 0 | 91 |
| C | 4 | 50 | 3 | 2 | 3 | 3 | 1 | 11 | 0 | 3 |
| C | 6 | 218 | 5 | 3 | 4 | 4 | 1 | 19 | 0 | 5 |
| C | 8 | 890 | 7 | 4 | 5 | 6 | 1 | 27 | 0 | 7 |
| C | 10 | 3,578 | 9 | 5 | 6 | 7 | 1 | 35 | 0 | 9 |
| C | 12 | 14,330 | 11 | 6 | 8 | 8 | 1 | 43 | 0 | 11 |
| C | 14 | 57,338 | 13 | 7 | 9 | 9 | 1 | 51 | 0 | 13 |
| C | 16 | 229,370 | 15 | 8 | 10 | 11 | 1 | 59 | 0 | 15 |
| G | 4 | 14 | 3 | 2 | 3 | 3 | 1 | 5 | 0 | 2 |
| G | 6 | 62 | 5 | 3 | 4 | 4 | 1 | 9 | 0 | 4 |
| G | 8 | 254 | 7 | 4 | 5 | 6 | 1 | 13 | 0 | 6 |
| G | 10 | 1,022 | 9 | 5 | 6 | 7 | 1 | 17 | 0 | 8 |
| G | 12 | 4,094 | 11 | 6 | 8 | 8 | 1 | 21 | 0 | 10 |
| G | 14 | 16,382 | 13 | 7 | 9 | 9 | 1 | 25 | 0 | 12 |
| G | 16 | 65,534 | 15 | 8 | 10 | 11 | 1 | 29 | 0 | 14 |
| H | 4 | 17 | 1 | 1 | 1 | 1 | 1 | 5 | 0 | 2 |
| H | 6 | 27 | 1 | 1 | 1 | 1 | 1 | 9 | 0 | 4 |
| H | 8 | 37 | 1 | 1 | 1 | 1 | 1 | 13 | 0 | 6 |
| H | 10 | 47 | 1 | 1 | 1 | 1 | 1 | 17 | 0 | 8 |
| H | 12 | 57 | 1 | 1 | 1 | 1 | 1 | 21 | 0 | 10 |
| H | 14 | 67 | 1 | 1 | 1 | 1 | 1 | 25 | 0 | 12 |
| H | 16 | 77 | 1 | 1 | 1 | 1 | 1 | 29 | 0 | 14 |

These percentages are projections of the recorded joint distributions. They are candidate boundaries, not
a selected policy.

| scenario | AD>=2 | nodes>=9 | D>=4 & AD>=2 | D>=6 & AD>=2 | D>=8 & AD>=4 | budget>=1,000 |
|---|---:|---:|---:|---:|---:|---:|
| A8 | 7.08% | 3.48% | 2.47% | 0.11% | 0.00% | 0.00% |
| B8 | 6.70% | 2.65% | 1.49% | 0.04% | 0.00% | 27.75% |
| A12 | 7.14% | 3.57% | 5.92% | 2.69% | 0.01% | 77.73% |
| B12 | 7.08% | 3.40% | 5.01% | 1.74% | 0.00% | 90.35% |
| A16 | 7.14% | 3.57% | 6.94% | 5.63% | 0.35% | 97.61% |
| B16 | 7.14% | 3.55% | 6.66% | 4.76% | 0.20% | 99.10% |
| G8 | 12.20% | 2.76% | 2.36% | 0.00% | 0.00% | 0.00% |
| G16 | 12.50% | 3.12% | 11.92% | 8.87% | 0.35% | 93.92% |
| H8 | 13.51% | 8.11% | 0.00% | 0.00% | 0.00% | 0.00% |
| H16 | 16.88% | 14.29% | 0.00% | 0.00% | 0.00% | 0.00% |

Origin counts corroborate the paths: A8/A16 split 508/131,068 factor-probe and 382/98,302 multiplication
events; B8/B16 split 1,262/392,038 and 1,156/295,052; G8/G16 were entirely multiplication (254/65,534);
H8/H16 split 21/45 and 16/32. No event in these families used the `Other` tag.

The correction-round sweeps below report percentages of `SimplifyForComparison` events satisfying each
condition. Columns follow the threshold/header line exactly. These event percentages do **not** measure
runtime saved or memo hits captured; a later stage would still have to test an actual optimization. No
boundary is selected here.

```text
[ArithmeticDepth] thresholds=1,2,3,4,5,6,8,10,12
A8,7.079,7.079,3.483,1.685,0.787,0.337,0.000,0.000,0.000
B8,7.196,6.700,2.647,1.075,0.455,0.207,0.083,0.083,0.041
A12,7.139,7.139,3.566,1.779,0.886,0.440,0.105,0.021,0.000
B12,7.129,7.082,3.404,1.636,0.771,0.351,0.064,0.017,0.012
A16,7.143,7.143,3.571,1.785,0.892,0.446,0.111,0.027,0.007
B16,7.140,7.136,3.550,1.765,0.875,0.431,0.101,0.022,0.004
G8,24.803,12.205,5.906,2.756,1.181,0.394,0.000,0.000,0.000
G16,24.999,12.499,6.249,3.124,1.561,0.780,0.194,0.047,0.011
H8,16.216,13.514,10.811,8.108,5.405,2.703,0.000,0.000,0.000
H16,18.182,16.883,15.584,14.286,12.987,11.688,9.091,6.494,3.896

[NodeCount] thresholds=5,9,13,17,21,25,33,41,49,65
A8,7.079,3.483,1.685,0.787,0.337,0.112,0.000,0.000,0.000,0.000
B8,6.079,2.647,1.075,0.455,0.207,0.165,0.124,0.083,0.083,0.041
A12,7.139,3.566,1.779,0.886,0.440,0.216,0.049,0.007,0.000,0.000
B12,6.976,3.404,1.636,0.771,0.351,0.156,0.031,0.014,0.014,0.012
A16,7.143,3.571,1.785,0.892,0.446,0.223,0.055,0.014,0.003,0.000
B16,7.123,3.550,1.765,0.875,0.431,0.210,0.048,0.010,0.002,0.001
G8,12.205,2.756,0.394,0.000,0.000,0.000,0.000,0.000,0.000,0.000
G16,12.499,3.124,0.780,0.194,0.047,0.011,0.000,0.000,0.000,0.000
H8,13.514,8.108,2.703,0.000,0.000,0.000,0.000,0.000,0.000,0.000
H16,16.883,14.286,11.688,9.091,6.494,3.896,0.000,0.000,0.000,0.000

[CumulativeNodeBudget] thresholds=128,256,512,1000,2048,4096,8192,16384
A8,63.708,42.809,16.966,0.000,0.000,0.000,0.000,0.000
B8,84.781,71.588,52.357,27.750,1.365,0.000,0.000,0.000
A12,95.862,92.456,86.720,77.732,62.701,41.766,16.734,0.000
B12,98.951,97.308,94.634,90.346,82.842,71.217,53.718,30.004
A16,99.635,99.295,98.669,97.610,95.605,92.216,86.484,77.103
B16,99.932,99.811,99.541,99.098,98.259,96.830,94.338,90.070
G8,25.197,0.000,0.000,0.000,0.000,0.000,0.000,0.000
G16,99.001,98.106,96.532,93.924,89.088,81.266,68.760,50.005
H8,0.000,0.000,0.000,0.000,0.000,0.000,0.000,0.000
H16,0.000,0.000,0.000,0.000,0.000,0.000,0.000,0.000
```

The complete C grid is compacted into four values per depth (`A=1,2,3,4`):

```text
scenario,D3,D4,D5,D6,D7,D8
A8,4.719/4.719/1.798/0.562,2.472/2.472/0.674/0.112,0.787/0.787/0.112/0,0.112/0.112/0/0,0/0/0/0,0/0/0/0
B8,3.557/3.557/1.158/0.289,1.489/1.489/0.331/0.041,0.372/0.372/0.041/0,0.041/0.041/0/0,0/0/0/0,0/0/0/0
A12,6.755/6.755/3.252/1.528,5.918/5.918/2.666/1.137,4.452/4.452/1.786/0.649,2.694/2.694/0.907/0.258,1.228/1.228/0.321/0.063,0.391/0.391/0.070/0.007
B12,6.280/6.280/2.900/1.285,5.007/5.007/2.108/0.823,3.324/3.324/1.216/0.394,1.740/1.740/0.523/0.130,0.679/0.679/0.156/0.026,0.184/0.184/0.028/0.002
A16,7.097/7.097/3.531/1.751,6.938/6.938/3.407/1.655,6.502/6.502/3.095/1.440,5.629/5.629/2.534/1.094,4.320/4.320/1.786/0.691,2.823/2.823/1.038/0.346
B16,7.001/7.001/3.453/1.690,6.657/6.657/3.204/1.514,5.929/5.929/2.725/1.211,4.763/4.763/2.038/0.827,3.327/3.327/1.289/0.462,1.953/1.953/0.665/0.203
G8,16.535/6.299/1.969/0.394,8.661/2.362/0.394/0,2.756/0.394/0/0,0.394/0/0/0,0/0/0/0,0/0/0/0
G16,24.839/12.360/6.130/3.023,24.284/11.924/5.794/2.771,22.756/10.833/5.039/2.268,19.701/8.869/3.830/1.563,15.119/6.250/2.420/0.858,9.882/3.632/1.212/0.354
H8,0/0/0/0,0/0/0/0,0/0/0/0,0/0/0/0,0/0/0/0,0/0/0/0
H16,0/0/0/0,0/0/0/0,0/0/0/0,0/0/0/0,0/0/0/0,0/0/0/0
```

For C plus NodeCount, each group is `N=5/9/13/17/25/33`:

```text
scenario,D5A2,D6A2,D7A2
A8,.787/.112/0/0/0/0,.112/0/0/0/0/0,0/0/0/0/0/0
B8,.372/.041/0/0/0/0,.041/0/0/0/0/0,0/0/0/0/0/0
A12,4.452/1.786/.649/.202/.007/0,2.694/.907/.258/.056/0/0,1.228/.321/.063/.007/0/0
B12,3.324/1.216/.394/.106/.002/0,1.740/.523/.130/.024/0/0,.679/.156/.026/.002/0/0
A16,6.502/3.095/1.440/.648/.112/.013,5.629/2.534/1.094/.446/.057/.003,4.320/1.786/.691/.245/.020/0
B16,5.929/2.725/1.211/.514/.075/.007,4.763/2.038/.827/.313/.032/.001,3.327/1.289/.462/.149/.010/0
G8,.394/0/0/0/0/0,0/0/0/0/0/0,0/0/0/0/0/0
G16,10.833/2.268/.391/.044/0/0,8.869/1.563/.198/.012/0/0,6.250/.858/.070/.002/0/0
H8,0/0/0/0/0/0,0/0/0/0/0/0,0/0/0/0/0/0
H16,0/0/0/0/0/0,0/0/0/0/0/0,0/0/0/0/0/0
```

**Revised answers.** (1) Among tested ArithmeticDepth-only boundaries, none cleanly separates B8 from all
three large pathologies: high thresholds retain H16 strongly while large-pathology coverage becomes tiny;
AD>=6, for example, is 0.207% B8 versus 0.446%/0.431%/0.780% A16/B16/G16. (2) Among tested NodeCount-only
boundaries, the same overlap remains; N>=17 is 0.455% B8 versus 0.892%/0.875%/0.194%, and larger N removes G16
before B8. (3) Among tested C boundaries, depth plus arithmetic depth is materially cleaner: D6/A2 is 0.041%
B8 versus 5.629%/4.763%/8.869% A16/B16/G16, while H controls are zero. This is a promising region, not a
selection. (4) Measured NodeCount additions lower both leakage and desired coverage: adding N>=9 to D6/A2
moves B8 from 0.041% to 0%, but A16/B16/G16 from 5.629/4.763/8.869% to 2.534/2.038/1.563%; it does not
preserve coverage well enough to demonstrate useful extra discrimination. (5) Among tested budgets, 2048
reduces B8 to 1.365% while retaining 95.605%/98.259%/89.088% A16/B16/G16, but it remains less selective by
event percentage than D6/A2's 0.041% leakage. No statement is made outside these tested boundaries.

Focused tests validate the required metric examples, custom/lifted chain breaks, same-reference reuse,
distinct rebuilt objects, nested reuse, teardown, bounded two-thread isolation, nested comparison depth, and
normal/exception cleanup. The unchanged comparer-batching, structural-canonicalization, comparer, symbolic
contract, custom-operator safety, and reconstruction-fidelity suites remain semantic gates.

#### S5 P9 — selective strict structural memoization (D6/A2 ACCEPTED, D7/A2 not selected)

**Provenance.** Baseline: `master` at `133861c5` (the four simplifier files are unchanged since P8, PR #616,
`626f354e`). Knobbed experimental candidate (thresholds read from environment variables, counters compiled only
under `P9_MEMO_COUNTERS`): `56b53d7b`. Final production candidate (constants, no knobs, no counters): `bb77b430`.
Environment: Windows 11 Pro 10.0.26300, Intel i7-12700KF (12 cores / 20 threads), SDK 10.0.402, harness
`net8.0` on .NET 8.0.32, workstation non-concurrent GC, Release, `ProjectReference` to each commit's
`Utils.csproj` from separate git worktrees. The harness lives outside the repository.

**Audit (line numbers at `133861c5`).**

- Call graph. Public `Simplify` → `ExpressionSimplifier.Transform` (`ExpressionSimplifier.cs:96-111`, lexical
  boundary) → `ExpressionTransformer.TransformCore` (`ExpressionTranformer.cs:825-840`, bottom-up; `PrepareBinary`
  rebuilds every binary node, so children are new objects). At each additive node `AdditionOfEqualsElements`
  (`ExpressionSimplifier.cs:1057-1136`) or `SubstractionOfEqualsElements` (`1143-1219`) augments a non-product
  operand as `1 * operand` (`1073-1078`, `1159-1164`), so the whole accumulated left chain becomes a probe
  candidate. `FactorEqualityProbe.EqualsCore` (`904-928`) classifies both operands (`IsCacheable`, `938-961`)
  then calls `GetOrSimplify` (`970-987`) → `ExpressionComparer.SimplifyForComparison` (`ExpressionComparer.cs:211-240`)
  → `_expressionSimplifier.Simplify` → a nested `Transform` of the whole accumulated chain, which repeats the
  same pattern one level down: `T(n) ≈ 2·T(n-1)`. G follows the same shape through the power-combination
  overload of `MultiplicationOfEqualsElements` (`1431-1495`), which calls `ExpressionComparer.Default.Equals`
  directly (`1468`/`1477`), never through a probe; `AdditionWithNegate` (`653`, `670`) and the probe fallback
  (`921`) are further direct comparer paths.
- Repeated equivalent work is reconstructed, not shared: rebuilt children (`PrepareBinary`) and canonical
  right-association (`CanonicalizeAdditiveExpression`, `1641-1701`; `CanonicalizeMultiplicativeExpression`,
  `1709-1722`) produce fresh objects. This is why P5's reference identity missed and P6's structural identity hit.
- Safely reusable result: only `SimplifyForComparison`'s output. It is always computed by the comparer's shared
  exact built-in instance under a fresh lexical boundary, so for a user-code-free operand it is a pure function of
  the operand's strict structure. Its only consumer is `StructuralEqualsAfterSimplification` (`257`), which has no
  reference-identity shortcut, so returning a shared result object is unobservable. `GetHashCode` (`614-620`)
  simplifies directly and is not affected.
- Decision point: `SimplifyForComparison` is the single funnel of every comparer-triggered simplification (probe,
  multiplication, negation cancellation, fallback). A probe-only hook (P6/P7) cannot help G.
- Instrumentation: P8's `ComparisonDepth` (`ExpressionComparer.cs:34`, `219`) and `GetExpressionMetrics`
  (`ExpressionSimplifier.cs:186-204`, a dictionary-backed traversal) exist only under opt-in capture and are
  unsuitable for the production path. `ArithmeticDepth >= 2` (`243-255`) is equivalent to "root and at least one
  operand are ordinary arithmetic", an O(1) local test.
- Re-entrancy: comparisons nest synchronously on one thread through `SimplifyForComparison` → `Transform`;
  arbitrary user code (an opaque constant's `Equals`, `ExpressionComparer.cs:534`) can additionally start an
  unrelated public call. P8's metrics cache deliberately spans nested public `Transform` calls; a memo must not.
- Identity: the public comparer's commutative fallback (`387-404`) and `ExactNumericValue` (`519-551`, signed-zero
  normalization) are symbolic identities and must not be memo keys.

**Trigger evidence per outer factoring session (baseline, instrumented).** A session is one depth-1 comparison
event and every nested event before the next depth-1 event. "After trigger" counts the events from the first
qualifying event to the end of its session, i.e. the work an activation at that point can still reach.

| Scenario | Events | Sessions | D6/A2 sessions | Events after D6/A2 trigger | D7/A2 sessions | Events after D7/A2 trigger |
|---|---:|---:|---:|---:|---:|---:|
| A8 | 882 | 36 | 1 | 19 | 0 | 0 |
| B8 | 2,410 | 36 | 1 | 237 | 0 | 0 |
| A12 | 14,318 | 56 | 5 | 11,723 | 4 | 9,928 |
| B12 | 42,406 | 56 | 5 | 36,009 | 4 | 31,348 |
| A16 | 229,354 | 76 | 9 | 224,995 (98.1%) | 8 | 221,424 |
| B16 | 687,074 | 76 | 9 | 676,389 (98.4%) | 8 | 667,304 |
| G12 | 4,094 | 22 | 4 | 2,844 | 3 | 2,069 |
| G16 | 65,534 | 30 | 8 | 63,288 (96.6%) | 7 | 61,489 |
| H4-H16 | 17-77 | all depth 1 | 0 | 0 | 0 | 0 |

The trigger is rare per session but fires early inside the expensive sessions (median first trigger about 430
events into an A16 session of ~25,000), so late activation loses almost nothing: ancestors still in flight
record their completed results on return. C equals A. This harness's A/B shapes give 4 (n=4) and 8 (n=8) fewer
events than the historical P5/P8 shapes (A8 882 vs 890, B8 2,410 vs 2,418); G and H match exactly; growth is
identical.

**Design.** `Utils/Expressions/ExpressionSimplifier.ComparisonMemo.cs`.

- Session: one outermost `SimplifyForComparison` (depth 0→1) plus everything synchronously nested in it,
  including nested probes and the comparer's own nested pass (`SimplifyForComparisonInSession` calls the new
  `TransformWithinBoundary`, which keeps the lexical/metrics boundary but joins the session). Thread-static
  depth, activation flag and lazily allocated dictionary; released in `finally` when depth returns to 0, on
  success or exception. The public `Transform` saves, resets and restores all three, so a public `Simplify`, the
  comparer's `GetHashCode`, or any call made from user code starts detached and cannot see, populate, activate
  or release the caller's session.
- Activation (D6/A2): only evaluated while inactive, as `depth >= 6 && HasArithmeticDepthOfAtLeastTwo(operand)`
  (O(1)). The inactive path costs one thread-static increment/decrement, one flag read before and one after the
  nested simplification, and a constant comparison; no key, traversal or allocation.
- Active path: one traversal both decides eligibility and computes the strict hash, bounded by a 1,024-node
  per-path budget (shared DAGs cannot explode); hit → return the stored result, no simplification; miss →
  simplify, then re-read the shared state (P6's failure) and `TryAdd`. Completed in-flight ancestors are recorded
  when they return into an active session. Only successful results are stored.
- Keys: node type, static type, `Method`, `IsLifted`/`IsLiftedToNull`, null conversion, ordered operands,
  parameters by reference, constants by exact bits (`double`/`float` IEEE bits, `decimal` four words including
  scale, integers by same-type value). Eligible: numeric parameters, non-null constants whose runtime type equals
  one of the eleven primitive numeric types, ordinary negation, ordinary non-lifted Add/Subtract/Multiply/
  Divide/Power. Everything else (custom/lifted/checked operators, conversions, calls, members, lambdas,
  conditionals, opaque or `object`-typed constants) is ineligible.
- P3 untouched: the four-entry tuple list, classify-both-before-simplifying-either, `x`-before-`y` order and the
  public comparer path are unchanged; P3's cache now simply wraps calls that may be served by the session memo.
- D7/A2 is the same mechanism with `depth >= 7`.

**Causal evidence (instrumented knobbed candidate, one public simplification).** Requests are comparer-triggered
simplification calls; executions are underlying simplifications actually run; hits are memo returns; every key
computation is also the eligibility check (all were eligible here); equality checks are strict-key comparisons
(one per hit, no collisions).

| Scenario | Baseline executions | D6/A2 requests / executions / hits | Key computations | Activations = dictionaries | Peak entries | D7/A2 executions / hits |
|---|---:|---:|---:|---:|---:|---:|
| A4, B4, C4, G4, G8, H* | 46 / 86 / 46 / 14 / 254 / 17-77 | inactive | 0 | 0 | 0 | inactive |
| A8 | 882 | 882 / 874 / 8 | 24 | 1 | 16 | inactive |
| B8 | 2,410 | 2,224 / 2,189 / 35 | 56 | 1 | 21 | inactive |
| A12 | 14,318 | 3,170 / 2,700 / 470 | 600 | 5 | 33 | 4,474 / 312 |
| B12 | 42,406 | 8,032 / 6,517 / 1,515 | 1,660 | 5 | 37 | 11,154 / 1,040 |
| A16 | 229,354 | 6,546 / 4,606 / 1,940 | 2,232 | 9 | 45 | 8,152 / 1,626 |
| B16 | 687,074 | 16,976 / 10,973 / 6,003 | 6,336 | 9 | 53 | 20,026 / 5,088 |
| G12 | 4,094 | 1,382 / 1,297 / 85 | 152 | 4 | 21 | 2,058 / 44 |
| G16 | 65,534 | 2,862 / 2,377 / 485 | 656 | 8 | 29 | 4,158 / 384 |

Theoretical event coverage (P8) and actual reuse differ by orders of magnitude: 9 activations, 1,940 hits and
2,232 key computations remove 98.0% of A16's executions; B16 and G16 lose 98.4% and 96.4%.

**Performance (counter-free; median of per-process medians; paired delta = median of same-pair ratios, order
alternated/rotated).** Each process: >=10 warmup operations and 1.5 s, then 21 GC-isolated rounds (7 for n=16)
of enough operations for >=50 ms (>=100 ms for n=16). The final table is base `133861c5` vs final `bb77b430`,
14 pairs (4 for n=16):

| Scenario | Base ms/op | Final ms/op | Paired delta | Pairs > +5% | Base bytes/op | Final bytes/op |
|---|---:|---:|---:|---:|---:|---:|
| A4 | 0.0689 | 0.0696 | +0.8% | 1/14 | 49,468 | 49,468 |
| B4 | 0.1573 | 0.1580 | +0.4% | 1/14 | 98,444 | 98,445 |
| C4 | 0.0732 | 0.0729 | +0.6% | 0/14 | 50,220 | 50,220 |
| G4 | 0.0103 | 0.0103 | +0.4% | 1/14 | 7,320 | 7,320 |
| H4 | 0.0185 | 0.0186 | +0.3% | 0/14 | 15,484 | 15,484 |
| A8 | 0.6868 | 0.6993 | +2.0% | 1/14 | 966,697 | 967,768 (+0.1%) |
| **B8** | **2.0972** | **1.9788** | **-5.7%** | **0/14** | 2,685,809 | 2,492,515 (-7.2%) |
| C8 | 1.3353 | 1.3347 | +1.9% | 3/14 | 968,102 | 969,195 (+0.1%) |
| G8 | 0.1894 | 0.1936 | +2.4% | 2/14 | 139,378 | 139,378 |
| H8 | 0.0510 | 0.0518 | +1.5% | 2/14 | 54,134 | 54,134 |
| H16 | 0.1552 | 0.1558 | -0.8% | 1/14 | 203,257 | 203,257 |
| A12 | 21.665 | 5.229 | -75.9% | 0/14 | 15,744,896 | 3,688,285 |
| B12 | 65.865 | 15.141 | -77.0% | 0/14 | 46,741,104 | 9,555,964 |
| C12 | 21.620 | 5.227 | -75.8% | 0/14 | 15,746,552 | 3,689,941 |
| G12 | 3.058 | 1.093 | -64.4% | 0/14 | 2,261,542 | 791,283 |
| A16 | 267.62 | 6.64 | -96.5% | 0/4 | 252,285,984 | 8,304,688 |
| B16 | 1,051.09 | 19.82 | -97.3% | 0/4 | 755,942,936 | 22,151,280 |
| C16 | 267.36 | 6.66 | -96.5% | 0/4 | 252,287,896 | 8,306,631 |
| G16 | 23.88 | 1.21 | -95.0% | 0/4 | 36,223,096 | 1,743,015 |

Inactive-path overhead was isolated on the knobbed candidate with an unreachable depth threshold ("off", same
code, never activates; 12 alternated pairs): +0.5% to +1.8% paired on A4/A8/B4/C4/C8/G4/G8/H4/H8 and -1.7% on
B8, allocations identical — within noise, consistent with the handful of thread-static operations per request.
The same 12-pair run measured D7/A2 at +2.4% on B8 (5/12 pairs above +5%, so not demonstrably neutral either)
and +0.3% to +1.9% elsewhere, versus D6/A2 at -5.8% on B8. An earlier 8-pair run showed +11% on A4 for every
variant including "off"; it was the first scenario of each process and disappeared once warmup was lengthened
and scenarios reordered, so it was a harness ordering artifact, not a regression. Absolute n=16 baseline timings
vary by up to ±45% between runs (250-750 MB allocated per operation); the unmemoized "off" variant shows the
same spread, which does not affect a 20-60x difference.

**Correctness and re-entrancy report.** `ExpressionSimplifierComparisonMemoTests` (22 tests at `3974c639`; see review round 1): rebuilt identical
trees share a key and reuse the result object without adding entries; distinct same-named parameters,
orientation, association, node/static/constant types, `+0.0`/`-0.0` (also `float`), NaN payloads (identical
payload equal, distinct payload not, `double` and `float`) and decimal scale are distinct keys, and each signed
zero keeps its own bit-exact simplification inside a session; custom, lifted, checked, converted, call, member,
conditional, lambda and opaque/`object` constant operands are ineligible; a 2^40 shared DAG is rejected by
budget; lambda alpha-equivalence and bound-parameter bodies keep their results; the P6 re-entrant population
scenario inserts safely and is reusable; exceptions are never cached, propagate each time and restore depth;
the comparer keeps its `x`-before-`y` exception order; a naturally activated deep B12 chain with counting
constants keeps the baseline user-code invocation count (measured on `133861c5`: 3 and 0; also unchanged in an
always-active stress mode); a hostile-constant exception inside a naturally activated session propagates and
releases all state; A12/G12 keep the exact baseline strings and evaluate like their sources; the inactive path
never allocates or reuses; a public `Simplify` started from user code inside an active session observes a
detached, inactive, empty state while the caller's session is restored intact; two sessions on explicit threads
overlap through a two-phase `Barrier` with 30 s bounded waits and `Join` timeouts and never share entries.
Simplified outputs of every A/B/C/G/H scenario for n=4/8/12/16 are byte-identical to the baseline for D6/A2,
D7/A2, an always-active D1/A1 stress mode, and the final build. The whole `UtilsTest.Mathematics.Expressions`
namespace (514 tests) also passed with the knobbed candidate forced into D1/A1. Final validation on `bb77b430`:
Release `Utils.sln` build (no new warning in the changed files), Unit 13,851/13,851, Functional 383/383,
Security 238 passed + 3 skipped (unchanged).

**Decisions.**

- **D6/A2: ACCEPTED.** No semantic change, no invalid hit, no user-code evaluation change, re-entrancy/lifetime
  covered; no small/intermediate scenario regresses beyond +2.4% median paired (B8, the mandatory gate, improves
  by 5.7% with 0/14 pairs above +5%); allocations within +0.1% where activation is rare and down where it is
  frequent; large A/B/C improve by 96-97% in CPU and allocation with 98-99% fewer executions, G16 by 95%, H is
  never activated. This keeps the order-of-magnitude large-case gains P7 reported (A16 17.7 ms there; 6.6 ms here, on a different run) without
  P7's B8 regression.
- **D7/A2: not selected (REJECTED as the production policy).** It passes the large-case gates but is dominated
  by D6/A2: 1.8-2.5x more executions at n=16, 30-50% slower at n=12/16, and B8 measured +2.4% with 5/12 pairs
  above +5% rather than demonstrably neutral.
- No cheaper alternative signal was tested: the O(1) arithmetic predicate already removes the metric traversal,
  so the signal costs only the always-on depth counter.

**Remaining risks and next steps.**

- A public `ExpressionComparer.Equals` call made by user code during an active session joins it (the public
  comparer cannot distinguish its internal callers). Only user-code-free eligible operands are ever memoized and
  their results are pure, so this is unobservable, but it is a documented exception to "detached" boundaries.
- The thresholds are tuned to these families; deeper but cheap comparison nests could activate without benefit.
  The worst observed cost of an activation is B8's single session, which is net positive.
- Pre-existing, unchanged: subtractive chains keep unfolded `0 + 0 + ...` terms (e.g. B4 →
  `((0 + (0 + 0)) + ((2 * x0) + ((0 - (3 * x1)) + ...)))`); values are correct but the form is not canonical. This
  is a simplification-quality follow-up, not part of P9.
- Still open from earlier stages: reflection-metadata caching for `CompareType`/`CompareMethod`/`CompareMember`.

#### S5 P9 review, round 1 (2026-10-25, PR #662 review at `3974c639`)

- **Test classification (fixed).** `StronglySharedDag_ExceedingBudget_IsIneligible` protects a resource-exhaustion
  limit, so per `AGENTS.md` it moved, with unchanged scope and assertions, from `UtilsTest.Unit` to
  `UtilsTest.Security/Expressions/ExpressionComparisonMemoResourceLimitTests.cs`. `Utils.csproj` now also declares
  `InternalsVisibleTo UtilsTest.Security`, following the existing `Utils.IO`/`Utils.Fonts`/`Utils.Reflection`
  precedent. The unit class keeps 21 tests.
- **Recursion depth (verified, no production change).** Every node visited by the key traversal consumes one
  budget unit before recursing, so the 1,024-node budget bounds its recursion depth as well as its work; strict
  key equality only runs on two keys that passed that traversal, so its recursion is bounded by the same budget
  (the `TryCreate` remarks now say so). Two new Security tests run on a dedicated 1 MB-stack thread with bounded
  joins: left- and right-nested 100,000-level chains are rejected without exhausting the stack, and the deepest
  in-budget chain (1,023 nodes, 511 levels) is eligible, compares equal to a rebuilt copy, still detects a
  difference at its deepest leaf, while 512 levels (1,025 nodes) are rejected.
- **Dictionary growth (measured, instrumented knobbed candidate `56b53d7b`, D6/A2).** The budget bounds key size,
  not entry count; the per-session lifetime bounds the count. Peak entries per session grow linearly with n:

| Family | n=16 | n=20 | n=24 | Executions n=16/20/24 | Inserts per public call n=16/20/24 |
|---|---:|---:|---:|---:|---:|
| A | 45 | 57 | 69 | 4,606 / 6,592 / 8,658 | 292 / 502 / 760 |
| B | 53 | 69 | 85 | 10,973 / 15,557 / 20,269 | 333 / 585 / 901 |
| G | 29 | 37 | 45 | 2,377 / 3,489 / 4,633 | 171 / 307 / 475 |

  That is +3, +4 and +2 entries per additional term; activations (one dictionary each) are `n - 7` for A/B and
  `n - 8` for G.
- **Unchanged by design:** thresholds and mechanism (no new experimental result); the activation-during-recursion
  insertion path (reviewed, kept); the commit-message BOM in `3974c639` (cosmetic, history not rewritten).
- **Validation:** Release `Utils.sln` build with 0 errors; Unit 13,850/13,850 (one test moved out), Functional
  383/383, Security 241 passed + 3 skipped.

#### S5 P10 — subtractive-chain canonicalization (zero accumulation FIXED, full idempotence not achievable here)

**Provenance.** Baseline: `master` at `a004f4b5` (post-P9, PR #662). Environment as P9 (Windows 11, i7-12700KF,
SDK 10.0.402, harness `net8.0` on .NET 8.0.32, workstation non-concurrent GC, Release, `ProjectReference` to each
commit's `Utils.csproj` from separate worktrees; the harness lives outside the repository and builds the P9 A/B/C/G/H
shapes exactly). Line numbers below are at `a004f4b5`, `Utils/Expressions/ExpressionSimplifier.cs`.

**Minimal reproduction.** `new ExpressionSimplifier().Simplify(((2*x0 - x1*3) - 4*x2) - x3*5)` returns
`((0 + (0 + 0)) + ((2 * x0) + ((0 - (3 * x1)) + ((0 - (4 * x2)) + (0 - (5 * x3))))))`: 27 nodes, 6 zero constants.
Structurally: `Add(Add(c0, Add(c0, c0)), Add(Multiply(c2, x0), Add(Subtract(c0, Multiply(c3, x1)), ...)))`, every
zero `+0.0` (bits `0`), every node ordinary `double` arithmetic with `Method == null`.

| n | Baseline nodes | Baseline zeros | Zeros in the `0 + (0 + ...)` group |
|---:|---:|---:|---:|
| 4 | 27 | 6 | 3 |
| 8 | 87 | 28 | 21 |
| 12 | 179 | 66 | 55 |
| 16 | 303 | 120 | 105 |
| 24 | 647 | 276 | 253 |

The group holds exactly (n - 1)(n - 2)/2 zeros, plus one `0 - t` minuend per negative term: quadratic output size.

**Root cause (combination of mechanisms 1-5 of the brief).**

1. `BuildAdditiveExpression` (`2155-2157`) rebuilds a negative group as `0 - term` (deliberately, "without relying
   on unary negation": the unsigned types have none).
2. The bottom-up transform canonicalizes each level of the left-associated chain. At the next level,
   `CollectAdditiveTerms` (`1771-1797`) flattens that `0 - term` into a positive `0` term and a negative `term`, so
   every earlier negative term contributes one zero term.
3. `CanonicalizeAdditiveExpression` (`1672-1732`) never filters neutral terms; all zero constants are structurally
   equal, so `GroupBy` (`1725-1729`) puts them in one group, which `BuildAdditiveExpression` rebuilds as
   `0 + (0 + ...)` and `BuildRightAssociative` (`1828-1845`) keeps as an ordinary operand.
4. `FinalizeExpression` (`1634-1640`) returns that freshly built tree without running the rules, so
   `AdditionWithZero` (`546-562`) never sees a zero as a direct operand.

Level k therefore holds the zeros of level k - 1 plus k - 1 new ones. The same mechanism leaves opposite occurrences
of one term uncancelled inside their group: `(x - y) + y` gave `(0 + ((y - y) + x))`, and `((x - y) - x) + y` gave
`((0 + 0) + ((y - y) + (x - x)))`.

Two adjacent pre-existing defects were found while reproducing. The first is fixed here because the subtractive
canonical form depends on it: `SubstractionWithZero(0 - right)` (`579-583`) built `Expression.Negate` for
`uint`/`ulong`, which throws `InvalidOperationException`. So any unsigned subtraction chain of two or more levels, and
any re-simplification of `a - b`, threw. The second is left open: `AdditionOfEqualsElements` (`1129`) calls
`NumberUtils.CompareNumeric` on a `NaN`/infinite operand, which converts to `decimal` and throws `OverflowException`
(`x + NaN`).

**Invariant.** An ordinary additive canonicalization result:

- contains no ordinary numeric zero constant as a term;
- contains no group whose occurrences cancel;
- is the zero constant of its type when everything cancels;
- keeps a zero only as the minuend of the `0 - term` representation of a negative group;
- keeps the deterministic right-associated S4 order;
- adds no user-code invocation and no comparer simplification.

**Full idempotence across public calls is not part of the invariant.** It is incompatible with the performance
requirements under the current rule set (see alternative B below). It was already absent before P10: repeated public
passes over a family B result cycle through n - 1 shapes, because `SubstractionWithZero`, `AdditionWithNegate`,
`SubstractionWithAddition` and `SubstractionWithSubstraction` return non-canonical shapes that only a later pass
recanonicalizes (B4: period 3, B8: period 7, identical on baseline and candidate). The cycle is bounded. With P10 no
pass re-accumulates zeros and none exceeds the first pass's size (B8: at most 45 nodes, against 87 on the baseline,
whose cycle also revisits a 57-node, 13-zero shape).

**Alternatives considered.**

- **A. Remove neutral zero terms and cancel opposite opaque occurrences (SELECTED as A').** A local filter in
  `CanonicalizeAdditiveExpression`, before grouping and per group; no new traversal, no new comparison.
- **B. Rebuild negative groups by subtraction, `((p1 + p2) - n1) - n2` (REJECTED).** It is a fixed point of every
  rule and removes all zeros, so the basic cases and family B were idempotent. But the left-associated shape makes
  every enclosing comparer probe re-simplify the whole left sub-chain. When that sub-chain can reach user code it is
  neither P3-cached nor P9-memoized, so the work grows as 3^n. The P9 natural-activation spy (B12 with counting
  constants) went from 3 to 59,049 user `Equals` calls (3^(n - 2)), and from 60 ms to 1,143 ms. Three existing
  shape tests also failed: `NegateWithSubstraction`, power-wrapped grouping, and the `cos²+sin²` feature row.
  For user-code-free chains it halved the comparer events (B16 6,546 instead of 16,976) but was rejected on the
  user-code regression. Variants of B where all-negative sums become `-(n1 + n2)` do not change this.
- **C. Targeted re-normalization of generated nodes (REJECTED, not implemented).** Re-entering `TransformCore` on
  the rebuilt chain would re-run the factoring rules, and with them the comparer recursion P9 just bounded. It would
  also add a second traversal for a defect that A removes locally.

**Selected correction (A').**

- `IsOrdinaryZeroConstant` drops collected zero terms. It applies the same zero test as `AdditionWithZero` and
  compares `double`/`float` directly, because `CompareNumeric` would throw on `NaN`, infinities and values beyond the
  `decimal` range.
- `CollectUncancelledTerms` cancels min(positive, negative) occurrences inside an opaque group, enumerating the group
  once. Function-like groups (which cluster `sin(x)` with `cos(x)`) and non-finite `double`/`float` constants are
  never cancelled.
- An empty result becomes the zero constant.
- `SubstractionWithZero(0 - right)` declines a type without an ordinary negation.
- `BuildAdditiveExpression`, the ordering, the grouping, the P3 cache and every P9 threshold, key and session are
  unchanged.

Semantically every rewrite is one the existing rules already apply (`x + 0 -> x`, `x - x -> 0`) under the S3 symbolic
contract: symbolic signed zero and decimal scale, purity assumed. A non-finite literal is excluded because
`NaN - NaN`/`inf - inf` is not zero even symbolically.

The change applies to subclasses too, since canonicalization is unconditional since S4 round 7. A derived simplifier
gets the same output as the exact type. The one public rule change (`SubstractionWithZero` returning `null` instead of
throwing for unsigned types) is an unavoidable correctness fix.

**Structural outputs.**

- Family B is now exactly `(2 * x0) + ((0 - (3 * x1)) + (... + (0 - (c * xn))))`. That is 6n - 3 nodes and n - 1
  zeros: B4 21/3, B8 45/7, B12 69/11, B16 93/15, B20 117/19, B24 141/23.
- A, C, G and H at n = 4/8/12/16 (and A20) are byte-identical to the baseline.
- `(x - y) + y -> x`, `((x - y) - x) + y -> 0`, `(x + y) + z - x - y -> z`.
- `uint`/`ulong` chains no longer throw and are stable across passes.

**Correctness tests.** `UtilsTest/Mathematics/Expressions/ExpressionSimplifierAdditiveCanonicalizationTests.cs` has 37
cases. All use the public entry point and structural dumps (node type, static type, `Method`, lifting, exact constant
bits, parameter identity). They cover:

- basic forms;
- cancellations;
- the exact family B shape at n = 4/8/12/16, its evaluation, determinism on rebuilt sources, and bounded repeated
  passes;
- `float`/`decimal` zeros;
- signed zero;
- non-finite constants;
- a beyond-`decimal` constant;
- `int` wrapping;
- `uint`/`ulong` stability and the `SubstractionWithZero` rule surface;
- lifted nullable left untouched;
- nested and root custom operators;
- function-like groups;
- lambda alpha-equivalence;
- same-named free parameters;
- name-independent order;
- member terms;
- a derived simplifier.

Run against `a004f4b5`, 20 of them fail and the 17 controls pass. The non-finite guard test fails when the guard is
removed (mutation check).

**Performance (counter-free, paired, alternated order).** Each process: >= 10 warmup operations and 1.5 s, then 21
GC-isolated rounds of >= 50 ms (7 rounds of >= 100 ms for n >= 16). Paired delta = median of same-pair ratios. 14 pairs
for n = 4/8, 8 for n = 12, 4 for n >= 16.

| Scenario | Base ms/op | P10 ms/op | Paired delta | Pairs > +5% | Base bytes/op | P10 bytes/op |
|---|---:|---:|---:|---:|---:|---:|
| A4 | 0.0364 | 0.0361 | -0.6% | 0/14 | 49,469 | 49,013 (-0.9%) |
| B4 | 0.0799 | 0.0616 | -22.7% | 0/14 | 98,434 | 92,391 (-6.1%) |
| C4 | 0.0715 | 0.0707 | -1.0% | 0/14 | 50,221 | 49,765 (-0.9%) |
| G4 | 0.0104 | 0.0103 | -1.2% | 0/14 | 7,320 | 7,320 |
| H4 | 0.0233 | 0.0215 | -2.2% | 2/14 | 15,484 | 15,484 |
| A8 | 1.3280 | 1.3229 | -1.1% | 0/14 | 967,787 | 956,090 (-1.2%) |
| B8 | 3.7768 | 3.1787 | -15.8% | 0/14 | 2,492,487 | 2,356,510 (-5.5%) |
| C8 | 1.3420 | 1.3199 | -0.9% | 0/14 | 969,187 | 957,517 (-1.2%) |
| G8 | 0.1929 | 0.1899 | -1.8% | 2/14 | 139,378 | 139,378 |
| H8 | 0.0495 | 0.0497 | +0.6% | 1/14 | 54,134 | 54,134 |
| H16 | 0.1518 | 0.1521 | -0.1% | 1/14 | 203,257 | 203,259 |
| A12 | 2.7911 | 2.7664 | -1.0% | 0/8 | 3,688,384 | 3,629,149 (-1.6%) |
| B12 | 7.9873 | 6.6811 | -16.5% | 0/8 | 9,556,998 | 8,940,452 (-6.5%) |
| C12 | 2.7748 | 2.7883 | +0.1% | 0/8 | 3,689,988 | 3,630,748 (-1.6%) |
| G12 | 0.5709 | 0.5689 | -0.8% | 0/8 | 791,282 | 791,283 |
| A16 | 6.5271 | 6.3522 | -2.7% | 0/4 | 8,304,750 | 8,127,804 (-2.1%) |
| B16 | 19.430 | 15.829 | -18.6% | 0/4 | 22,151,280 | 20,441,273 (-7.7%) |
| C16 | 6.4261 | 6.3947 | -1.1% | 0/4 | 8,306,662 | 8,129,749 (-2.1%) |
| G16 | 1.2918 | 1.2707 | -1.5% | 0/4 | 1,743,015 | 1,743,014 |
| B20 | 39.382 | 31.840 | -19.2% | 0/4 | 43,617,117 | 39,867,408 (-8.6%) |
| B24 | 71.785 | 58.549 | -18.7% | 0/4 | 78,080,104 | 70,984,592 (-9.1%) |

The H4 row is a 14-pair rerun with H4 no longer the first scenario of each process. In the main run H4 was first
and measured +5.3% (7/14 pairs above +5%); the previous candidate run measured it at -9.7%. That is the P9 harness
ordering artifact, not a regression: its output and allocations are identical and it performs the same 17
comparisons.

Instrumented separately (P8 diagnostic capture, never in the timed runs), the comparer-triggered simplification
events are identical to the baseline for every scenario: A/C 46/882/3,170/6,546, B 86/2,224/8,032/16,976/30,208/48,880
(n = 4..24), G 14/254/1,382/2,862, H 17/37/77. P9 activations and memo work are therefore unchanged, and B's gain comes
only from smaller intermediate trees, not from fewer comparisons. User-code invocations are unchanged: the P9 B12
spy keeps 3/0; with the user-code term sorted last, A8/A10 keep 1/2 and B6-B10 keep 3/0.

The intermediate allocation of the first A' build (+1.0-1.4% on A/C) came from enumerating each group twice and was
removed before these measurements.

**Validation.** Release `Utils.sln` build with 0 errors and no new warning in the changed files; Unit 13,887/13,887
(+37), Functional 383/383, Security 241 passed + 3 skipped.

**Remaining limitations.**

- Not idempotent across repeated public calls for chains with negative terms. This is pre-existing, the cycle is
  bounded and now smaller. A confluent fix needs the four subtraction/negation rules to return canonical shapes,
  i.e. a rule-set change, not a canonicalization change.
- One zero per negative group remains, as the minuend of `0 - term`: an intentionally supported representation, not
  a redundant term.
- Function-like groups are not cancelled (`x - sin(y) + sin(y)` keeps both calls).
- Repeated free parameters tie in the S4 order by design, so their relative order can change between public passes
  (`x - y - z`).
- Still open, pre-existing and unchanged:
  - `x + NaN` throws `OverflowException` in `AdditionOfEqualsElements` (fixed in S5 P11);
  - H-family factoring returns unfolded coefficient sums (`(((2 + 3) + 4) + 5) * x`), folded only by a second pass;
  - CPU stays exponential when an opaque user-code term sorts at the tail of a long chain (B10 ~6-7 s on both).
    *Addressed by S5 P15 for the opaque-constant part (z8 -90 %); the same shape stays exponential for purely numeric
    terms, see P15 "Remaining limits".*

#### S5 P11 — numeric robustness (P11a ACCEPTED) and NaN propagation (P11b ACCEPTED, narrowed)

**Provenance.** Baseline: `master` at `2ada0e88` (post-P10, PR #663). Same environment and harness method as P9/P10
(separate worktrees, Release, `ProjectReference` to each commit's `Utils.csproj`). Line numbers below are at
`2ada0e88`, `Utils/Expressions/ExpressionSimplifier.cs` unless stated.

**Reproduction matrix.** 469 shapes through the public `Simplify`: `x op c` and `c op x` for `+ - * / ^`, `double`
and `float`, with `c` in {`NaN`, a second `NaN` payload, `+inf`, `-inf`, `MaxValue`, `1e30`, `Epsilon`, `-0.0`, `0`,
`1`, `-1`, `2`, `-2`, `0.5`}; negations; constant-only pairs over {`NaN`, `±inf`, `0`, `-0.0`, `2`, `MaxValue`};
compound sums reaching the factoring rules; `int`/`ulong`/`decimal` controls; `BigInteger` and `Utils.Numerics.Number`
constants. Each result is compiled and compared with the compiled source on {1.5, -2, ±0, `NaN`, ±inf, `MaxValue`}
(`NaN`-aware, signed zero distinguished), so exceptions raised while simplifying are told apart from exceptions the
source raises when evaluated.

| | Baseline | P11a + P11b |
|---|---:|---:|
| Exceptions while simplifying | 100 | 19 |
| Results that evaluate differently from the source | 41 | 31 |

The 19 remaining exceptions are all zero divisors (see below; `float x / (float)double.Epsilon` is `x / 0f`). The 31 remaining differences are signed-zero/`NaN`
cases of the symbolic identities `x + 0`, `x * 0`, `0 / x`, `0 - x`, `0 ^ x` on a *parameter* (accepted by the S3
contract, unchanged) and the decimal overflow `m * Max + m` (out of scope). No previously correct result changed.

**Failure matrix (root causes).**

| Rule (line) | Matching | Trigger | Failure | Correct semantics | S3 allows a rewrite? | P11 |
|---|---|---|---|---|---|---|
| `AdditionOfEqualsElements` (1132, 1134) | any ordinary `Add` | `x + NaN`, `x + inf`, `x + 1e30`, `x + Max` | `CompareNumeric(c, 1)` converts to `decimal`: `OverflowException` | the constant is simply not `1` | yes (factoring) | fixed |
| `DivideWithZeroOrOne` (624-626) | any constant divisor | `x / NaN`, `x / inf`, `x / Max`, `c / NaN` | same `OverflowException` | not 0, 1 or -1: decline | yes | fixed |
| `DivideWithZeroOrOne` (624) | same | `x / Epsilon` | `Epsilon` rounds to `0m`: false `DivideByZeroException` | `x / Epsilon` | yes | fixed |
| `PowerByZeroOrOne` (660-663) | any constant exponent | `x ^ NaN`, `x ^ inf`, `x ^ Max` | `OverflowException` | decline | no blanket rewrite | fixed |
| `PowerByZeroOrOne` (660) | same | `x ^ Epsilon` | rewritten to `1` (false zero) | `Math.Pow(x, Epsilon)` (`NaN` for `x < 0`) | no | fixed |
| `MultiplicationWithZeroOrOne` (598, 611) | `[ConstantNumeric(0, 1, -1)]` | `inf * 0`, `NaN * 0` (constants) | folded to `0` | `NaN` | not for two constants | fixed |
| `DivideWithZero` (637) | `[ConstantNumeric(0)]` | `0 / NaN` (constants) | `0` | `NaN` | not for two constants | fixed |
| `PowerOfZeroOrOne` (648) | `[ConstantNumeric(0, 1)]` | `0 ^ NaN`, `0 ^ -inf` (constants) | `0` | `NaN`, `+inf` | not for two constants | fixed |
| `ConstantNumericAttribute.Match` (`ExpressionTranformer.cs` 1982) | listed values | `big + 0` (`BigInteger`, `Number`) | `Convert.ToDouble` on a non-`IConvertible`: `InvalidCastException` | no match | — | fixed |
| `DivideWithZeroOrOne` (624) | any constant divisor | `x / 0.0`, `x / -0.0`, `c / 0.0` | `DivideByZeroException` | IEEE: `±inf` or `NaN` | — | **not changed**, separate defect |
| `AdditionWithZero`, `SubstractionWithZero` (549-587) | `[ConstantNumeric(0)]` | — | no failure: the `double` pre-filter of `Match` never lets a non-finite value through | — | — | predicate unified only |
| `IsOrdinaryZeroConstant` (P10, 1787) | — | — | no failure (direct `double`/`float` branch) | — | — | predicate unified only |

Large integral values were already safe (`ulong.MaxValue` falls back to the decimal comparison, which holds it); the
classification is now exact per type throughout, so `ulong.MaxValue`, `decimal.MaxValue` and decimal scale behave as
before.

**P11a changes.**

- `NumericValueEquals(object?, int)`: the single numeric-identity test of the class. Each native primitive is
  compared in its own type (no conversion, no boxing beyond the existing constant, no allocation, no exception path);
  `NaN` equals nothing, infinities equal no finite value, `-0.0` equals zero, decimals compare at any scale; any other
  runtime type returns `false`, so no third-party numeric code runs. The per-type comparisons are dispatched through a
  read-only `Dictionary<Type, Func<object, int, bool>>` (`NumericValueComparers`; AGENTS.md forbids a switch of more
  than ten cases, review of `9dffbbfd`). The 22 `CompareNumeric` calls of the rules and the
  P10 `IsOrdinaryZeroConstant` use it; `NumberUtils.CompareNumeric` (public) is unchanged and now unused by
  the simplifier.
- `PowerByZeroOrOne` reads the exponent as a `double` (ordinary `Power` is only defined on `double`) and declines a
  non-finite one.
- `IsNonFiniteFloatingConstant`: the zero/one identities `x * 0|1|-1`, `0 / x` and `0|1 ^ x` decline when the other
  operand is a `NaN`/infinite constant, so the existing exact constant folding computes the result. On a non-constant
  operand the symbolic identities are unchanged.
- `ConstantNumericAttribute.Match` fails, instead of throwing, for a numeric value that is not `IConvertible`.
- Rule order, `ExpressionTransformer.BuildPlan`, `ExpressionOptimiser`, `FactorEqualityProbe`, the P3 cache and every
  P9 session, key and threshold are unchanged.

**Division semantics.** For `float`/`double`, `DivideWithZeroOrOne` still throws `DivideByZeroException` on a `±0.0`
divisor, although IEEE-754 division yields `±inf` or `NaN`. This is pre-existing, not newly exposed by P11, and four
existing P3/P9 tests use `x / 0.0` as their deterministic throwing simplification, so it is recorded as a separate
defect rather than changed here; it applies to a `NaN` dividend too (`NaN / 0.0`), since P11b folds after the rules.
Integral and decimal division by zero keep throwing, matching their runtime behavior.

**P11b contract.** For ordinary (non-lifted, predefined, unchecked) `double`/`float` `Add`, `Subtract`, `Multiply` and
`Divide`, IEEE-754 guarantees a `NaN` result when an operand is `NaN`. The rewrite to that `NaN` constant is applied
only when the *other* operand is eliminable, proved recursively by `IsEliminableFloatingOperand` over a whitelist:
`double`/`float` constants, `double`/`float` parameter or variable reads, and ordinary `+ - * /` and negation of such
operands (IEEE arithmetic on these types never throws). Everything else is rejected: calls, member accesses, custom
and lifted operators, invocations, assignments, checked arithmetic, conversions, integral/decimal sub-expressions,
other node kinds, extension nodes. The predicate inspects node and static types only, runs no user code, allocates
nothing, and is distinct from `MightInvokeUserCodeWhenSimplified` (which concerns simplification, not evaluation).
The folded constant is the `NaN` operand itself, so the node's type is kept (`float` stays `float`) and so is its
payload; payload preservation is not otherwise promised.

*Where it runs.* `FoldNaNOperand` is applied to the result of every node after its rules: `PrepareExpression` (each
operand), `RebuildLambdaExpression` (a lambda body, which the engine transforms without `PrepareExpression`) and
`TransformWithinBoundary` (the root of a public or comparer-triggered call). It is not a transformation rule, so the
rule inventory, the dispatch plan and the rule order are untouched. Folding after the node's rules is equivalent for
these four operators: no rule drops a `NaN` operand, and the folded constant reaches the parent's rules as an operand.
It recognizes a `NaN` constant operand and, one level deep, the negative-term shapes canonicalization builds without
re-entering `PrepareExpression` (`-NaN`, `c - NaN`: `x - NaN` is canonicalized to `(0 - NaN) + x`). Because the fold
follows the rules, `NaN / 0.0` still reaches the historical zero-divisor exception (see "Division semantics").

*Rejected designs (performance gate).* (1) One `[ExpressionSignature]` rule per operator taking `(Expression,
Expression)`, declared first: invoked by reflection on every arithmetic node, +9-11% CPU on G and H (9/10 pairs above
+5%). (2) Two overloads per operator with the `NaN` operand typed `ConstantExpression`, so non-constant operands are
rejected by the parameter type test: still two extra dispatch candidates per node, +5-7% on G and +13-16% on H (8/8
pairs above +5% on H8-H16). Both were replaced by the post-rule fold, whose common path is a few type tests.

**Accepted and rejected rules.**

| Category | Decision |
|---|---|
| Exact numeric classification (`NumericValueEquals`) | ACCEPT |
| Non-finite exponent declines in `PowerByZeroOrOne` | ACCEPT |
| Zero/one identities decline on a non-finite constant operand | ACCEPT |
| `ConstantNumericAttribute.Match` on non-`IConvertible` values | ACCEPT |
| `NaN` propagation for `+ - * /` with an eliminable operand, as a post-rule fold | ACCEPT |
| The same propagation as transformation rules (one or two per operator) | REJECT (performance gate) |
| `NaN` propagation past calls, members, custom/lifted/checked operators, conversions | REJECT (could drop an exception or user code) |
| `NaN` propagation for `Power` | REJECT (`Pow(NaN, 0) = Pow(1, NaN) = 1`) |
| Infinity propagation | REJECT (`x + inf` is `NaN` for `x = -inf`) |
| IEEE division by a floating zero | DEFERRED (separate defect) |

**Correctness tests.** `UtilsTest/Mathematics/Expressions/ExpressionSimplifierNumericRobustnessTests.cs`, 41 cases,
all through the public entry point and checked by evaluation: non-finite and beyond-decimal `double`/`float` constants
on both sides of every operator; sums reaching the factoring rule; `Epsilon`; unchanged finite identities (signed zero
included); exact folding of constant pairs with a non-finite operand, `Pow` special cases included; zero-divisor
characterization; exact large integral/decimal comparison; non-`IConvertible` constants; `NaN` folding for each
operator and type, payload, pure trees, lambdas and a derived simplifier; kept operands (counting call, throwing call,
counting property getter, custom operator, integral division behind a conversion, checked operation, checked
conversion); no user code run while deciding; `Power` and infinity not propagated. Run against `2ada0e88`, 36 fail
and the 5 controls pass. The rule inventory (`ExpressionTransformationRuleInventoryTests`) is unchanged.

**Rule-dispatch counts (instrumented scratch builds, never timed).** Signature checks are counted in a scratch copy of
`ExpressionTransformer.TryTransform`; comparer events with the P8 diagnostic capture.

| Scenario | Signature checks base / P11 | Comparer events base / P11 | Result |
|---|---:|---:|---|
| A4 / A8 / A12 / A16 | 188 / 3,590 / 12,758 / 26,006, identical | 46 / 882 / 3,170 / 6,546, identical | identical |
| B4 / B8 / B12 / B16 | 446 / 9,741 / 34,033 / 70,565, identical | 86 / 2,224 / 8,032 / 16,976, identical | identical |
| C4 / C8 / C16 | 188 / 3,590 / 26,006, identical | 46 / 882 / 6,546, identical | identical |
| G4 / G8 / G16 | 91 / 1,651 / 18,603, identical | 14 / 254 / 2,862, identical | identical |
| H4 / H8 / H16 | 79 / 209 / 613, identical | 17 / 37 / 77, identical | identical |
| K4 / K16 (sum + 2.5, finite control) | 403 / 30,112, identical | 100 / 7,604, identical | identical |
| N4 / N16 (sum + `NaN`) | baseline throws; P11 403 / 30,112 (= K) | P11 100 / 7,604 (= K) | `NaN` (1 node) |
| I16 (sum + `inf`) | baseline throws; P11 30,112 (= K16) | P11 7,604 | not folded |
| R8 (call-bearing sum + `NaN`) / S8 (same sum + 2.5) | baseline throws; R8 10,029 = S8 10,029 | 1,648 = 1,648 | R8 not folded |
| D16 / D64 (`NaN` at the deepest leaf) | baseline throws; 172 / 688 | 40 / 160 | `NaN` (1 node) |

With no new rule, ordinary expressions dispatch exactly as on the baseline. A `NaN` operand costs what a finite constant
costs (N = K, R = S): its rules run before the fold. Propagation through a pure tree is linear (D). The eliminability
predicate is never a full-tree scan per operation: it runs only beside a `NaN` and stops at the first non-whitelisted
node. The exponential growth of a call-bearing chain (R16/S16: 203,152 comparer events, identical on the baseline for
S16) is the pre-existing user-code tail issue listed under P10, not P11.

**Performance (counter-free, paired, alternated order).** Same method as P10: every process starts with a sacrificial
G5 scenario, then >= 10 warmup operations and 1.5 s per scenario, 21 GC-isolated rounds of >= 50 ms (7 of >= 100 ms for
n = 16); paired delta = median of same-pair ratios. **Caveat:** the final campaign ran while another CPU-heavy
application was active (about 37% machine load), so absolute times drift between campaigns (B12 base 6.6 ms in an
earlier run, 15.1 ms here) and the n = 4 rows are noisy in both directions.

| Scenario | Base ms/op | P11 ms/op | Paired delta | Pairs > +5% | Base bytes/op | P11 bytes/op |
|---|---:|---:|---:|---:|---:|---:|
| A4 | 0.0524 | 0.0464 | -12.2% | 2/12 | 49,016 | 49,015 |
| B4 | 0.0605 | 0.0605 | -0.2% | 1/12 | 92,397 | 89,366 (-3.3%) |
| C4 | 0.0391 | 0.0491 | +9.1% | 6/12 | 49,764 | 49,765 |
| G4 | 0.0089 | 0.0093 | +3.7% | 3/12 | 7,320 | 7,320 |
| H4 | 0.0179 | 0.0187 | +3.0% | 4/12 | 15,484 | 15,484 |
| K4 | 0.1494 | 0.1548 | +0.8% | 3/12 | 108,429 | 107,370 |
| A8 | 1.3108 | 1.3499 | +1.1% | 2/12 | 956,081 | 956,078 |
| B8 | 3.2556 | 3.2117 | +0.0% | 0/12 | 2,356,776 | 2,334,438 (-0.9%) |
| C8 | 1.3696 | 1.3343 | -0.2% | 1/12 | 957,509 | 957,481 |
| G8 | 0.1768 | 0.1713 | +0.8% | 0/12 | 139,378 | 139,378 |
| H8 | 0.0512 | 0.0528 | +3.9% | 5/12 | 54,134 | 54,135 |
| K8 | 2.1092 | 2.1341 | +0.6% | 1/12 | 1,504,790 | 1,502,852 |
| A12 | 3.7018 | 3.7927 | +1.3% | 2/6 | 3,629,222 | 3,629,248 |
| B12 | 15.125 | 15.140 | +1.3% | 2/6 | 8,940,452 | 8,880,888 (-0.7%) |
| C12 | 6.0119 | 6.3730 | +2.5% | 2/6 | 3,630,904 | 3,631,011 |
| G12 | 1.1453 | 1.2018 | +4.1% | 2/6 | 791,284 | 791,284 |
| H12 | 0.1178 | 0.1215 | +4.2% | 2/6 | 116,725 | 116,726 |
| K12 | 7.5906 | 7.8468 | +4.1% | 1/6 | 4,546,436 | 4,542,801 |
| A16 | 8.3134 | 8.3713 | +0.0% | 1/4 | 8,127,928 | 8,127,893 |
| B16 | 34.117 | 34.511 | +1.2% | 0/4 | 20,442,192 | 20,326,912 (-0.6%) |
| C16 | 13.745 | 13.674 | +1.4% | 1/4 | 8,129,982 | 8,129,849 |
| G16 | 2.5952 | 2.6030 | +1.4% | 1/4 | 1,743,015 | 1,743,016 |
| H16 | 0.1894 | 0.1903 | +1.8% | 1/4 | 203,258 | 203,258 |
| K16 | 16.622 | 16.372 | -1.4% | 0/4 | 9,662,712 | 9,656,231 |

An earlier 8-pair run of the same binaries on the small scenarios measured C4 at +1.3% (1/8 pairs above +5%), A4 +4.0%,
G4 +2.0%, H4 +1.9%, H8 +1.4%, G12 +0.1%, H12 +2.2%, H16 +1.9%, G16 +2.1%: the C4 row above is not repeatable, consistent
with the unchanged dispatch counts. The residual cost is the post-rule fold's type tests. Allocations are unchanged or
lower (the B family allocates less because `NumericValueEquals` replaces the boxing `CompareNumeric` path). P11-only
scenarios (baseline throws): N4 0.151 ms, N16 16.1 ms (= K), I16 16.7 ms, R8 2.71 ms, D16 0.049 ms, D64 0.194 ms.
The table above measures the `switch` form of `NumericValueEquals`.

*Idle-machine confirmation of the final dictionary dispatch (requested by the review of `9dffbbfd`).* Same method, no
concurrent load (< 1% CPU outside the benchmark), final binaries:

| Scenario | Base ms/op | P11 ms/op | Paired delta (12 pairs) | Pairs > +5% | `switch` -> dictionary (8 pairs) | Base bytes/op | P11 bytes/op |
|---|---:|---:|---:|---:|---:|---:|---:|
| A4 | 0.0449 | 0.0429 | -4.8% | 2/12 | see below | 49,016 | 49,016 |
| B4 | 0.0625 | 0.0618 | -0.7% | 0/12 | -0.6% | 92,391 | 89,365 (-3.3%) |
| C4 | 0.0372 | 0.0376 | -0.2% | 0/12 | -0.1% | 49,765 | 49,765 |
| G4 | 0.0049 | 0.0050 | +2.6% | 3/12 | +0.4% | 7,320 | 7,320 |
| H4 | 0.0098 | 0.0098 | +1.5% | 1/12 | -0.3% | 15,484 | 15,484 |
| H8 | 0.0274 | 0.0277 | +3.0% | 1/12 | +1.8% | 54,133 | 54,133 |

A4 is bimodal from process to process (isolated 0.087-0.090 ms samples on either side, ±15% spread otherwise): the
8-pair `switch` -> dictionary run read +11.1% while the 12-pair base -> dictionary run read -4.8%. A dedicated
three-way rotation (base, `switch`, dictionary; 16 rounds, order rotated and reversed) settled it: A4 base -> `switch`
+1.7%, base -> dictionary +3.1%, `switch` -> dictionary +1.3%; C4 +2.8%, +1.0% (0/16 pairs above +5%), -0.4%. The C4
+9.1% of the loaded campaign does not reproduce. Every gate holds for the final code; allocations are unchanged by the
dictionary (boxed `GetType` and cached static delegates allocate nothing).

**Validation.** Release `Utils.sln` build with 0 errors and the same warning count as before the change (2,144); Unit
13,928/13,928 (+41), Functional 383/383, Security 241 passed + 3 skipped (re-run on the dictionary dispatch). The
`NaN`/infinity reproduction matrix is identical between the `switch` and dictionary forms.

**Classification after P11.** Every zero/one/minus-one test of the simplifier rules is now exact per native type, so
`NaN`, infinities, values beyond the decimal range, subnormal values and large integral values (`ulong.MaxValue`,
`decimal.MaxValue`) are classified without exception or false identity throughout those rules. `NumberUtils.CompareNumeric`
keeps its documented decimal-based behavior for other callers (none remain in the repository).
**Remaining risks and follow-up defects (out of scope, not changed).**

- `float`/`double` division by a zero constant throws `DivideByZeroException` while simplifying (IEEE gives
  `±inf`/`NaN`) (fixed in S5 P12).
- `0 ^ 0` simplifies to `0` (`PowerOfZeroOrOne` runs before `PowerByZeroOrOne`; `Pow(0, 0) = 1`), and `0 ^ c` for a
  negative constant `c` to `0` (`+inf`): a finite domain-sensitive identity of S3 (fixed in S5 P13 for a constant
  exponent; the symbolic `0 ^ x -> 0` is kept).
- Decimal factoring can introduce an overflow: `m * decimal.MaxValue + m -> (Max + 1) * m` throws at evaluation for
  every `m`, including `m = 0` where the source returns `0`.
- `NumberUtils.TryCompareNumeric`: the integral branches return the *equality* as the success flag and leave
  `result = 0` (unequal integers report "could not compare"); the `BigInteger` branch's `Convert.ChangeType(int,
  BigInteger)` throws `InvalidCastException` despite the `Try` contract. No caller in the repository; public API left
  unchanged.
- `ExpressionUtils.CheckConstant<T>` unboxes with `(decimal)value`, which throws for any non-`decimal` numeric value;
  no caller in the repository.
- Factoring leaves unfolded constant sums (`(NaN + 1) * x` before P11b, H family `(2 + 3 + 4) * x`).

#### S5 P12–P13 — IEEE-754 division (P12 ACCEPTED) and power edge cases (P13 ACCEPTED)

Baseline: `master` at `dba06406` (S5 P11 merged), runtime .NET 8.0.32 for the harness and .NET 9 for the test projects.
Both stages are confined to four rule guards in `ExpressionSimplifier.cs`; no rule is added, removed or reordered, and
`ExpressionTransformer.BuildPlan`, `ExpressionOptimiser`, the P3 cache, the P9 memo (thresholds, keys, session
lifetime), P10 canonicalization and the P11 post-rule `NaN` fold are unchanged. The public API is unchanged.

**Reference semantics.** Every expected value is the result of compiling the same `System.Linq.Expressions` tree. For
`Power`, the compiled node (`Math.Pow`), `double.Pow` and `Math.Pow` were compared on the whole matrix below and agree
bit for bit on .NET 8.0.32. Signed zeros are compared by bits; every `NaN` counts as equal (payloads are not
promised).

**Failure matrix at `dba06406`** (scratch harness, `double` and `float`; "throws" = `DivideByZeroException` while
simplifying):

| Expression | Runtime | Baseline result | Root cause (line at `dba06406`) |
|---|---|---|---|
| `±1 / ±0`, `±inf / ±0`, `Epsilon / 0`, `MaxValue / 0` | `±inf` | throws | `DivideWithZeroOrOne` (`ExpressionSimplifier.cs:829`) |
| `±0 / ±0`, `NaN / ±0` | `NaN` | throws | same |
| `x / ±0`, `(x + 1) / 0`, `Sin(x) / 0`, `-x / 0`, `(x / 0) / 2`, lambda bodies | IEEE | throws | same |
| `0 / -3` | `-0` | `+0` | `DivideWithZero` (`:840-845`) returns the dividend before `DivisionOfConstants` (`:1545`) |
| `0 ^ 0`, `-0 ^ 0`, `0 ^ -0`, `-0 ^ -0` | `1` | `0` / `-0` | `PowerOfZeroOrOne` (`:855`) returns the base before `PowerOfConstants` (`:1802`) |
| `0 ^ -1`, `0 ^ -2`, `0 ^ -0.5` | `+inf` | `0` | same |
| `-0 ^ 2`, `-0 ^ -1`, `-0 ^ -2`, `-0 ^ -3` | `+0`, `-inf`, `+inf`, `-inf` | `-0` | same |
| `2 ^ -2`, `-2 ^ -3`, `-inf ^ -2`, `-inf ^ -3`, `10 ^ -400`, `1e-300 ^ -2` | `Pow` | right value, unevaluated `1 / c` | `PowerByZeroOrOne` (`:875-876`) rewrites before `PowerOfConstants` |
| integral/decimal `p / 0`, `1 / 0` | throws | throws | correct, kept |

Every other row of the brief's division and power matrices (`inf / inf`, `±0 / inf`, `0 / NaN`, `1 ^ NaN`,
`NaN ^ 0|1|-1`, `0 ^ ±inf`, `±1 ^ ±inf`, `inf ^ 0|-1`, `-inf ^ 2|3`, subnormal and large finite operands) was already
correct, partly thanks to P11.

**P12 correction (division).**

- `DivideWithZeroOrOne` declines a `float`/`double` zero divisor instead of throwing; an integral or `decimal` zero
  divisor still throws `DivideByZeroException`, as evaluation does. A constant dividend is then folded exactly by
  `DivisionOfConstants`; a non-constant dividend keeps its division node.
- `DivideWithZero` (`0 / x -> 0`) declines on any constant divisor (P11 declined only on a non-finite one), so
  `DivisionOfConstants` folds `0 / -3` to `-0` and `0 / 0.0` to `NaN`; without this guard P12 would have turned
  `0 / 0.0` into `0`.
- P11 integration: `NaN / 0.0` now folds to `NaN` (it threw before, the zero-divisor rule running before the
  post-rule fold), directly through `DivisionOfConstants` or once a `NaN` dividend has been folded by
  `FoldNaNOperand`. No `NaN`-specific rule was added.
- Kept on purpose (S3): `0 / x -> 0` on a non-constant divisor (sign of the zero and `NaN` for `x = 0`, `NaN` not
  preserved), and the field reassociations: `x / (x / 0.0)` becomes `(x * 0) / x -> 0 / x` (evaluates `0` where the
  source gives `NaN` at `x = ±inf`, signed zeros differ for negative `x`).

**P13 correction (power).**

- `PowerOfZeroOrOne` (`0 ^ x -> 0`, `1 ^ x -> 1`) declines on a constant exponent; `PowerOfConstants` folds with
  `double.Pow`.
- `PowerByZeroOrOne` declines on a constant base, so a power of two constants is never rewritten into `1 / c` or
  `1 / c ^ n`: those round independently of `Pow(c, -n)` (see below) and were left unevaluated.
- Kept on purpose (S3, symbolic operand): `x ^ 0 -> 1`, `x ^ 1 -> x`, `x ^ -1 -> 1 / x`, `x ^ -n -> 1 / x ^ n`,
  `0 ^ x -> 0` and `1 ^ x -> 1`.

*Negative-exponent rewrite.* `Math.Pow(x, -n)` versus `1 / Math.Pow(x, n)`, bit for bit, on 2,028 bases (special
values, subnormals, `MinValue`/`MaxValue`, 2,000 random magnitudes over 1e-20..1e20 of both signs):

| `n` | 1 | 2 | 3 | 0.5 | 1.5 | 2.5 | 7 | 0.1 | 400 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| bases that differ | 4 | 526 | 552 | 291 | 292 | 303 | 542 | 277 | 18 |
| of which overflow/underflow | 0 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 1 |

All other differences are one unit in the last place. The exceptional values agree: `±0`, `±inf` and `NaN` bases give
the same result in both forms, parity of the exponent included (`(-0) ^ -3 = 1 / (-0) ^ 3 = -inf`). The two special
cases are `x ^ n` overflowing to `inf` while `x ^ -n` is still subnormal (`1e160 ^ -2 = 1e-320`, `1 / inf = 0`). For a
symbolic base that is the rounding and overflow latitude of S3, so the rewrite is kept; for a constant base the exact
value is known, so it is now folded instead.

**Exception-test replacements.** Four P3/P9 tests used `x / 0.0` (or `1.0 / 0.0`) as a deterministic exception
source; it now simplifies without throwing. Each keeps its purpose with an integral division by zero, which throws at
runtime as well (no production exception was added):

| Test | Purpose kept | Replacement |
|---|---|---|
| `ExpressionTransformationRuleBranchTests` (direct `DivideWithZeroOrOne` call) | the rule's zero-divisor branch | split: integral and decimal zero throw; `float`/`double` `±0` decline (`null`) |
| `ExpressionSimplifierComparisonMemoTests.Exceptions_AreNeverCached` | a throwing *memo-eligible* operand is never cached, depth restored | `i / 0` (`int`, memo-eligible) |
| `ExpressionSimplifierComparisonMemoTests.ComparerExceptionOrder_IsPreservedInSession` | x-before-y exception order in a session | `(double)(i / 0)`, so both operands stay `double` |
| `ExpressionSimplifierComparerBatchingTests.NonCacheableThenCacheableOperand_…` | a *cacheable* second operand whose own simplification throws a different exception type | `(double)(1 / 0)`, plus a precondition asserting that it throws, so the test cannot pass vacuously (on P12 with the old operand it still passed, without testing anything) |

`ExpressionSimplifierNumericRobustnessTests.Simplify_ZeroDivisor_KeepsHistoricalBehavior` characterized the P12 defect;
it keeps only its integral/decimal assertions (`Simplify_IntegralOrDecimalZeroDivisor_Throws`).

**Correctness tests.** `UtilsTest/Mathematics/Expressions/ExpressionSimplifierIeeeDivisionPowerTests.cs`, P12 and P13
sections, 90 cases: constant division matrices (`double` 24 rows, `float` 14 rows, type kept), symbolic dividends over
`±0` (runtime-equivalent on special samples, stable when simplified again), `NaN / ±0`, the symbolic `0 / x` control,
integral/decimal zero divisors, no user code while simplifying and calls/exceptions kept at evaluation, custom and
lifted division untouched, lambda bodies and a derived simplifier; constant power matrix (37 rows, each checked against
`double.Pow` and the compiled node), constant negative exponents without reciprocal rounding (4 bases where the two
forms differ), symbolic power identities unchanged, custom power untouched, combined power/division constants. Against
`dba06406`: 52 cases fail (51 in the new class, plus the new `DivideWithZeroOrOne` decline test); the controls (symbolic
identities, custom and lifted operators, integral/decimal zero divisors, finite rows of the matrices) and the four
replaced exception tests pass on both.

**Rule-dispatch counts (instrumented scratch builds, never timed).** Signature checks / rule invocations / comparer
events, `dba06406` vs P12+P13:

| Scenario | Baseline | P12+P13 |
|---|---|---|
| A, B, C, G, H, K, N, I, D64 (n = 4..16) | — | identical on every row |
| P4/P8/P16 (`sum of x_i ^ -2`) | 335/4,953/28,001 checks | identical |
| Q4/Q8/Q16 (`sum of x_i ^ 2 / x_i+1`) | 371/5,025/28,145 checks | identical |
| M8 (sum + custom `x0 / 0`) | 5,590 checks | identical |
| E4 / E16 (sum + `0 ^ 0`) | 396 / 52,086 checks, wrong result (`+ 0`) | 200 / 26,018 checks, `1 + ...` |
| W4 / W16 (sum + `2 ^ -3`) | 411 / 30,120, `1 / 8` term | 406 / 30,115, `0.125` term |
| Z4 / Z16 (sum + `1.0 / 0.0`) | throws | 406 / 30,115, `inf` term |
| U4 / U16 (call-bearing sum + `Sin(x0) / 0.0`) | throws | 705 / 1,664,523 checks, 203,152 events |

U16 matches the finite control S16 on the baseline (1,664,445 checks, 203,152 events): it is the pre-existing
user-code tail of call-bearing sums listed under P10, not new work.

**Performance (counter-free, paired, alternated order, idle machine).** Same method as P11: a sacrificial G5 first,
>= 10 warmup operations and 1.5 s per scenario, 21 GC-isolated rounds of >= 50 ms (7 of >= 100 ms for n = 16); paired
delta = median of same-pair ratios; 12 pairs (n <= 8), 6 (n = 12), 4 (n = 16); background CPU below 3%.

| Scenario | Base ms/op | P12+P13 ms/op | Paired | Pairs > +5% | Base bytes/op | P12+P13 bytes/op |
|---|---:|---:|---:|---:|---:|---:|
| A4 / A8 / A12 / A16 | 0.0442 / 1.306 / 2.659 / 6.115 | 0.0448 / 1.305 / 2.656 / 6.217 | -1.3% / +0.0% / -0.3% / +2.8% | 4/12, 1/12, 0/6, 1/4 | unchanged | unchanged |
| B4 / B8 / B12 / B16 | 0.0607 / 3.110 / 12.19 / 28.79 | 0.0605 / 3.116 / 12.30 / 29.03 | -0.7% / +0.3% / +1.0% / +2.0% | 0/12, 0/12, 0/6, 0/4 | 89,365 / 2,334,474 / 8,880,888 / 20,327,160 | unchanged |
| C4 / C8 / C12 / C16 | 0.0382 / 1.312 / 5.047 / 11.57 | 0.0377 / 1.310 / 5.062 / 11.68 | -2.2% / +0.2% / -0.3% / +2.9% | 4/12, 1/12, 0/6, 1/4 | unchanged | unchanged |
| G4 / G8 / G12 / G16 | 0.0091 / 0.1702 / 0.9755 / 2.237 | 0.0091 / 0.1691 / 0.9598 / 2.201 | +1.9% / -0.1% / -1.7% / -0.8% | 0/12, 0/12, 0/6, 0/4 | unchanged | unchanged |
| H4 / H8 / H12 / H16 | 0.0180 / 0.0509 / 0.0962 / 0.1553 | 0.0183 / 0.0511 / 0.0973 / 0.1572 | +1.5% / +0.2% / +2.1% / +2.2% | 1/12, 0/12, 1/6, 0/4 | unchanged | unchanged |
| K4 / K16, N16, I16, D64 | 0.1482 / 13.93, 13.91, 13.80, 0.1941 | 0.1475 / 13.92, 13.90, 13.94, 0.1937 | +0.2% / +0.6%, +1.0%, -0.5%, -0.9% | 0/12, 0/4, 0/4, 0/4, 2/12 | unchanged | unchanged |
| P4 / P8 / P12 / P16 | 0.1022 / 1.613 / 5.876 / 14.95 | 0.1029 / 1.618 / 5.902 / 15.09 | +1.5% / +0.2% / -0.5% / +0.6% | 1/12, 0/12, 0/6, 0/4 | unchanged | unchanged |
| Q4 / Q8 / Q12 / Q16 | 0.0732 / 1.163 / 4.217 / 10.69 | 0.0741 / 1.170 / 4.266 / 10.89 | +1.5% / -0.3% / -0.1% / +1.8% | 0/12, 0/12, 0/6, 1/4 | unchanged | unchanged |
| M8 | 2.075 | 2.069 | -0.9% | 2/12 | 1,502,741 | 1,502,740 |
| E4 / E8 / E12 / E16 | 0.1374 / 2.617 / 10.11 / 23.36 | 0.0788 / 1.328 / 5.015 / 11.65 | -42% / -49% / -50% / -50% | 0 | 101,573 / ... / 16,267,806 | 56,149 / ... / 8,146,424 |
| W4 / W8 / W16 | 0.1506 / 2.066 / 13.86 | 0.1507 / 2.053 / 13.82 | +0.0% / -0.5% / -0.2% | 0/12, 1/12, 0/4 | 110,352 / 1,505,836 / 9,659,207 | 108,531 / 1,504,005 / 9,657,072 |

Every existing family stays within +2.9% (no row repeatably above +5%), allocations are unchanged or lower, the P9 and
P10 gains are untouched (identical dispatch counts and timings), and the P11 `NaN`/infinity scenarios (N, I, D) are
unchanged and still fold. P12/P13-only scenarios (baseline throws): Z4 0.097 ms, Z16 13.6 ms (= K16), U4 0.152 ms,
U8 2.55 ms. The guards are type tests on the existing rules' operands; the E family is faster because the correct
`1` term is folded into the sum instead of the wrong `0` term being carried through factoring.

The timings were taken on the P13 commit; the follow-up commit only rewrites one branch of `DivideWithZeroOrOne` as
`if`/`else if` (same tests, same order) to avoid one extra nullable warning.

**Validation.** Release `Utils.sln` build with 0 errors and, with a `--no-incremental` build of both trees compared per
file and warning code, the same warnings as `dba06406` (2,940 unique); Unit 14,019/14,019 (+91 against P11:
90 new cases plus the split `DivideWithZeroOrOne` test), Functional 383/383, Security 241 passed + 3 skipped. The
rule inventory test is unchanged and passes; the P3/P9 exception-path, P10 canonicalization and P11 robustness tests
pass.

| Stage | Decision | Reason |
|---|---|---|
| P12 — floating division by `±0` declined; `0 / c` folded exactly | ACCEPT | exact IEEE results, no throw, integral/decimal unchanged, no dispatch or CPU change |
| P13 — constant powers folded by `double.Pow` before the zero/one/reciprocal identities | ACCEPT | exact `Pow` results incl. signed zero and parity, no dispatch or CPU change |
| Throw on floating `±0` divisor (historical) | REJECT | not runtime behavior |
| Return a constant from `DivideWithZeroOrOne` for constant/constant | REJECT | duplicates `DivisionOfConstants`, which already folds once the rule declines |
| A new rule or a rule reorder (constant folding first) | REJECT | adds dispatch candidates (P11 measured +9-16% for such rules) or changes unrelated results |
| Restrict the symbolic `x ^ -n -> 1 / x ^ n` rewrite | REJECT | differences are rounding/overflow allowed by S3; exceptional values agree |
| Make symbolic `0 / x`, `0 ^ x` IEEE-exact | REJECT | S3 symbolic identities on their domain; would need a domain solver |

**Remaining symbolic-contract limitations (unchanged).** `0 / x -> 0` and `0 ^ x -> 0` for a non-constant `x`;
`x * 0 -> 0` (hence `x / (x / 0.0) -> 0 / x`); `x ^ -n -> 1 / x ^ n` rounding and overflow; `x ^ 0 -> 1` drops an
observable base (`Sin(x) ^ 0 -> 1`, S3 purity assumption).

**Newly observed defects (out of scope, not changed).**

- `c / -1` for a constant `c` leaves `Negate(Constant c)` instead of the folded constant (value correct). Fixed by the
  follow-up below (825523ba).
- A rule's rewritten division is not simplified again: `1 / x ^ -2` gives `(x ^ 2) / 1`, and
  `x / (x / 0.0)` gives `0 / x` rather than `0`. The follow-up below shows that the `0 / x` result came from an invalid
  field rewrite on a zero divisor, now declined (108f7b60); `(x ^ 2) / 1` remains.

#### S5 P12–P13 follow-up — typed constant folding, constant pairs and nested zero divisors (ACCEPTED)

Review of PR #665 before merge: fix the defects found around P12–P13 and replace the `dynamic` constant folding by a
typed dispatch. Baseline `036978d1` (P12–P13 head); five commits on the same branch.

**1. Typed constant folding (21e5b8bd, 637be46d).** `AdditionOfConstants`, `SubstractionOfConstants`,
`MultiplicationOfConstants`, `DivisionOfConstants` and the two constant-combining `Multiplication` rules computed
`(dynamic)left.Value op (dynamic)right.Value`. `dynamic` applies the C# binary numeric promotions, so `short` and
`ushort` operands were widened to `int`. The Codex review of #665 reported `(short)0 / (short)3`, which P12 sent to
`DivisionOfConstants` (the `0 / x` identity used to return the typed dividend). Reproduction: `Expression.Divide` does
accept `Int16`/`UInt16` operands (only `Byte`/`SByte` throw `InvalidOperationException`), so the scenario is real, and
the defect is older and wider than P12:

| Source (`short`/`ushort` constants) | Compiled node | Simplified on `036978d1` |
|---|---|---|
| `(short)0 / (short)3`, `(ushort)0 / (ushort)3` | `0` (`Int16`/`UInt16`) | `0 : Int32` |
| `(short)7 / (short)2` | `3 : Int16` | `3 : Int32` (before P12 too) |
| `(short)32767 + (short)1` | `-32768 : Int16` | `32768 : Int32` |
| `(ushort)3 - (ushort)4` | `65535 : UInt16` | `-1 : Int32` |
| `Lambda<Func<short>>((short)0 / (short)3)` | — | `ArgumentException` (body type) |
| `s + (short)0 / (short)3`, `3 * (4 * s)`, `(3 * s) * (4 * t)` | — | `InvalidOperationException` (`Int16` with `Int32`) |

`FoldConstants(nodeType, type, left, right)` looks up a `(ExpressionType, Type)` table of evaluators built once by
`AddConstantFolders<T>() where T : INumber<T>` for the nine types with ordinary `+ - * /` (`Types.Number` minus
`byte`/`sbyte`, exactly the pairs of `_ordinaryBinaryOperatorMethods`). Each evaluator is an unchecked generic-math
operator, specialized by the JIT per value type: no `dynamic` binder, no reflection, no conversion. The operand type is
kept (`short`/`ushort` wrap and truncate like the `conv` the expression compiler emits), the compiled node's exceptions
are raised while simplifying (`DivideByZeroException`, `OverflowException` for `int.MinValue / -1`, `long.MinValue / -1`
and decimal overflow), and `float`/`double` follow IEEE-754. `PowerOfConstants` already used `double.Pow` on the only
type with ordinary `Power` and is unchanged.

A micro-benchmark of the fold path (2.0 + 3.0, 5 M iterations, steady state): cached `dynamic` 7–9 ns, table +
`Expression.Constant(value, type)` 19 ns, table + `Expression.Constant(object)` 11 ns. The typed overload only adds an
assignability check, and the folder already returns a boxed value of the node type, so 637be46d uses the untyped one.

**2. Constant divided by ±1 (825523ba).** `DivideWithZeroOrOne` runs before `DivisionOfConstants` and applied its ±1
identities to a constant dividend: `5 / -1` stayed `Negate(Constant 5)` (value right, not folded), and
`int.MinValue / -1` (`long.MinValue / -1`) became `-(MinValue)`, which wraps to `MinValue` where the compiled division
throws `OverflowException`. Local guard: the ±1 identities decline on a constant dividend; the typed fold then returns
the constant, or throws `OverflowException` while simplifying, as an integral zero divisor already throws
`DivideByZeroException`. Checked: `5 / 1 = 5`, `5 / -1 = -5`, `0 / 3 = 0`, `0 / -3 = 0` (`int`, integral zero has no
sign), `int.MinValue / -1` and `long.MinValue / -1` throw, `(short)short.MinValue / -1 = -32768` (computed in `int`
then truncated, no throw, as at runtime), `long`/`uint`/`ulong`/`decimal`/`float`/`double` all folded to the node
type, `-0.0 / -1 = +0`, `0.0 / -1 = -0`, `NaN / -1 = NaN`. Rule order unchanged.

**3. Zero/one identities on constant pairs (a5513b10).** Found by the all-types matrix of item 1, same cause as item 2:
`AdditionWithZero`, `SubstractionWithZero` and `MultiplicationWithZeroOrOne` returned one constant operand unevaluated
before the fold: `-0.0 + 0.0` gave `-0` (runtime `+0`), `0.0 - 0.0` gave `-(0)` (`-0`), `-0.0 * 0.0` gave `+0`
(runtime `-0`), `0m * 2.5m` dropped the decimal scale of `0.0m`, `5 * -1` gave `-(5)`. Same local guard as the P12
division identities: they decline when both operands are constants (`IsConstantPair`). It subsumes the P11 non-finite
guard (`IsNonFiniteFloatingConstant`, removed). This commit is independent of the others and can be dropped alone.

**4. Nested divisions with a zero constant divisor (108f7b60).** `x / (x / 0.0)` simplified to `0 / x`. Trace:
`DivisionOfDivision(e, x, x / 0)` (the `x / (y / z) -> (x*z) / y` overload) built `Divide(TransformCore(x * 0), x)`;
`MultiplicationWithZeroOrOne` turned `x * 0` into `0` (the documented S3 identity `x * 0 -> 0`), and the returned
`Divide(0, x)` is not simplified again (so `0 / x -> 0` did not follow). Discriminating comparison of the source, the
raw field reconstruction (before the inner simplification) and the simplifier output on `x, y` in
{±2, 0.5, ±0, ±inf, NaN, MaxValue, Epsilon} (100 pairs, bit-exact, every `NaN` equal):

| Shape | Raw reconstruction vs source | Output on `036978d1` vs source |
|---|---|---|
| `x / (x / 0.0)` → `0 / x` | 0 differences | 30 (20 beyond ±0: `+0` for `x = ±inf` where the source is `NaN`) |
| `x / (y / ±0.0)` → `±0 / y` | 0 | 35 (21 beyond ±0) |
| `(x / 0.0) / y`, `(x / 0.0) / x` → `x / 0` | 0 | 35 / 30, all beyond ±0 (`+inf` instead of `-inf` at `x = 2, y = -2`; `-inf` instead of `+inf` for `(x / 0.0) / x` at `x < 0`) |
| `(x / y) / 0.0` → `x / 0` | 3 | 37, all beyond ±0 (sign of `y` lost) |
| `(x / 0.0) / (y / 2)`, `(x / 2) / (y / 0.0)` | 0 | 35 each |
| controls `x / (y / 2)`, `(x / 2) / y`, `(x / y) / (z / w)`, `x / (x / y)` | 8–16 | same 8–16: rounding and intermediate overflow/underflow at `MaxValue`/`Epsilon` only |
| infinite constant divisor (`x / (y / inf)`, `(x / inf) / y`, …) | 0–12 | same 0–12, extreme magnitudes only |

The field identities `x / (y / z) = (x*z) / y`, `(x / y) / z = x / (y*z)` and `(x / y) / (z / w) = (x*w) / (y*z)` hold
for non-zero divisors. With a constant zero divisor the precondition is statically false, and the rewrite moves the
zero from a divisor (an IEEE-defined `±inf`/`NaN`) into a product, where `x * 0 -> 0` or `0 / x -> 0` then discards the
other operand. The fault is the condition of application, not the missing re-simplification: simplifying the result
further (`0 / x -> 0`) would lose even more. Fix: the three overloads decline when a source divisor is an ordinary
zero constant (`IsZeroDivisorOutsideFieldDomain`, a `params ReadOnlySpan<Expression>` so the hot path allocates
nothing). Every zero-divisor shape above now keeps its node and evaluates bit-exactly like the source; results are
stable when simplified again (no rewrite loop); a call operand keeps its single evaluation and its exception, and a
custom inner division is untouched. Non-zero constant, infinite and symbolic divisors keep the rewrites (S3 field
reassociation latitude), and the `NaN` constant case is folded by `FoldNaNOperand`.

**Tests.** `ExpressionSimplifierIeeeDivisionPowerTests`, three new sections, 15 methods: typed folding (Codex
scenario as a constant, a `Func<short>` body and an operand of a `short` sum; `short`/`ushort` wrap-around; constant
factors combined in the operand type; custom `short` division untouched), division and additive/multiplicative
matrices over every ordinary type (669 constant pairs per operator, limits, ±0, ±1, `NaN`, ±inf, decimal scale; each
either throws the compiled node's exception or yields a constant of the node type with the same value, compared on
`ConstantExpression.Value` because the expression compiler re-emits a decimal `-0` without its sign), constant ±1
divisors, `MinValue / -1` overflow (with a precondition that the compiled node throws), constant pairs with zero/one,
symbolic zero/one/±1 identities unchanged (controls), nested divisions by a zero constant (double on 81 sample pairs,
float, stability), nested divisions by non-zero divisors keep their rewrites (control), calls/exceptions/custom
operator kept. Against `036978d1`: 11 of the 15 fail; the 4 controls pass. The P3, P9, P10, P11 and P12–P13 tests are
unchanged and pass.

**Rule inventory and dispatch.** No rule added, removed or reordered; `ExpressionTransformationRuleInventoryTests` is
unchanged and passes. Instrumented scratch builds (signature checks / rule invocations / comparer events / result),
`036978d1` vs `108f7b60`: identical on A4–A16, B4–B16, C4–C16, G4–G16, H4–H16, K4/K16, N16, I16, D64, P4–P16,
Q4–Q16, M8, E4/E16, W4/W16, Z4/Z16 and the new F4–F16 (sum of `x_i / (x_i+1 / x_i+2)`). Only the new V family
(sum + `x0 / (x1 / 0.0)`) differs, by design: V4 424 → 447 checks, 19 → 21 nodes, `x0 / (x1 / 0)` kept instead of
`0 / x1`.

**Performance (counter-free, paired, alternated order, idle machine, background CPU ≈ 2%).** Same method as P11–P13:
sacrificial G5, warmup, 21 GC-isolated rounds ≥ 50 ms (7 ≥ 100 ms for n = 16); paired delta = median of same-pair
ratios; 12 pairs (n ≤ 8), 6 (n = 12), 4 (n = 16). Baseline `036978d1`, candidate `637be46d`:

| Scenario | Base ms/op | Cand ms/op | Paired | Pairs > +5% |
|---|---:|---:|---:|---:|
| A4 / A8 / A12 / A16 | 0.0480 / 1.297 / 2.810 / 6.524 | 0.0455 / 1.295 / 2.825 / 6.445 | -6.6% / -0.3% / +0.4% / -1.1% | 3/12, 0/12, 0/6, 0/4 |
| B4 / B8 / B12 / B16 | 0.0614 / 3.105 / 12.24 / 29.51 | 0.0616 / 3.101 / 12.36 / 29.46 | -0.2% / -0.1% / +1.0% / +0.2% | 0/12, 0/12, 0/6, 1/4 |
| C4 / C8 / C12 / C16 | 0.0384 / 1.299 / 5.069 / 11.83 | 0.0608 / 1.301 / 5.112 / 11.72 | +6.2% (recheck +0.2%) / +0.0% / +1.2% / -0.9% | 6/12 (recheck 1/16), 0/12, 0/6, 0/4 |
| G4 / G8 / G12 / G16 | 0.0090 / 0.1681 / 0.9740 / 2.192 | 0.0090 / 0.1667 / 0.9785 / 2.193 | +0.4% / -0.7% / +0.4% / +0.3% | 0/12, 0/12, 0/6, 0/4 |
| H4 / H8 / H12 / H16 | 0.0179 / 0.0506 / 0.0977 / 0.1582 | 0.0183 / 0.0520 / 0.1003 / 0.1663 | +1.3% / +2.3% / +3.1% / +4.1% (recheck +0.3%) | 1/12, 0/12, 0/6, 1/4 (recheck 0/16) |
| Q4 / Q8 / Q16 | 0.0734 / 1.157 / 10.69 | 0.0741 / 1.157 / 10.82 | +0.6% / -0.8% / +1.1% | 0/12, 0/12, 0/4 |
| F4 / F8 / F12 / F16 | 0.0722 / 1.030 / 3.348 / 7.772 | 0.0725 / 1.029 / 3.375 / 7.853 | +0.4% / +0.2% / +1.0% / +0.8% | 1/12, 0/12, 0/6, 0/4 |
| K4 / K16, M8 | 0.1477 / 14.01, 2.061 | 0.1473 / 14.14, 2.051 | -0.4% / +1.1%, -0.6% | 0/12, 0/4, 0/12 |

Allocations are unchanged on every row (within ±100 bytes/op of GC sampling). The C4 and H16 outliers were rechecked
with 16 pairs next to an A/A control (the baseline binary against a copy of itself): C4 +0.2% (A/A +0.0%), H16 +0.3%
(A/A +1.9%). These small scenarios are bimodal across processes (C4 medians of 0.038 and 0.095 ms, H4/H8 swings of
±45% between campaigns, A/A up to 5/16 pairs above +5%), and their dispatch counts are identical. An earlier
campaign on `108f7b60` (before 637be46d) gave the same picture: every family within +3.8% except H12 +5.4% on 6 pairs,
not reproduced with 12 and 16 pairs. V (zero-divisor nested division) is unchanged: V4 0.0858 → 0.0860 ms,
V16 14.07 → 13.86 ms. No row is repeatably above +5%; the P3 cache and the P9 sessions, keys and thresholds are untouched.

**Validation.** Release `Utils.sln` build with 0 errors; `--no-incremental` builds of both trees compared per file and
warning code: no new warning, one `CS8600` fewer in `ExpressionSimplifier.cs`. Unit 14,034/14,034 (+15), Functional
383/383, Security 241 passed + 3 skipped, on `108f7b60` and again on `637be46d`. In the second run
`MapFromInterfaceInIsolatedWorkerTest` (isolated worker process, unrelated to the simplifier) failed once while another
test build ran in parallel; it passed on three isolated reruns and on a full Functional rerun.

| Stage | Decision | Reason |
|---|---|---|
| Typed `FoldConstants` table replacing `dynamic` in the six folding sites | ACCEPT | keeps the node type, exceptions and IEEE results; no reflection or binder per fold |
| ±1 identities decline on a constant dividend | ACCEPT | exact folded constant; `MinValue / -1` throws as at runtime |
| Additive/multiplicative zero/one identities decline on constant pairs | ACCEPT | exact signed zeros and decimal scale; independent commit |
| `DivisionOfDivision` declines a zero constant divisor | ACCEPT | field-identity precondition statically false; bit-exact on every zero-divisor shape |
| Re-simplify the division returned by `DivisionOfDivision` | REJECT | does not fix the invalid rewrite (`0 / x -> 0` loses more); extra outer pass on every nested division |
| Exclude infinite or non-zero constant divisors too | REJECT | differences limited to extreme magnitudes, as for symbolic divisors (S3 latitude) |
| Rule reorder (folding first) | REJECT | local guards suffice; reorder changes unrelated results and dispatch |

**Not reproduced / not defects.** `Expression.Divide` on `byte`/`sbyte` is rejected by the factory, so no small-type
case exists below `short`. The decimal `-0` sign loss seen through compilation comes from the expression compiler
re-emitting an integral decimal constant, not from the simplifier (the folded `ConstantExpression.Value` keeps it).
`(short)short.MinValue / -1` does not throw at runtime (computed in `int`), and the fold agrees.

**Remaining limitations that depend on the S3 symbolic contract (unchanged).**

- `x / -1 -> -x` on a non-constant integral `x`: for `x = int.MinValue` (`long.MinValue`) the negation wraps where the
  division throws `OverflowException` (S3: overflow and exceptions are not preserved). Exact for IEEE-754 and decimal.
- `0 / y -> 0` on a symbolic `y` loses the sign of the zero; it propagates into a later division:
  `(x / 2) / (0 / y)` becomes `(x / 2) / 0` (`+inf` where the source is `-inf` for `y < 0`), and `x / (0 / x)` becomes
  `x / 0`. That is the documented `0 / x` identity, not `DivisionOfDivision` (which now declines on the zero divisor).
- Field reassociation on non-zero divisors (`x / (y / z) -> (x*z) / y`, …) rounds differently and can overflow or
  underflow at extreme magnitudes; a symbolic divisor that is zero at runtime is outside the identity's domain.
- A rule's rewritten division is still not simplified again: `x / (1 / x)` gives `(x ^ 2) / 1` (value exact).

#### S5 P14 — First-pass factoring coefficient normalization (ACCEPTED)

Baseline: `master` at `32cc46478691845bf28a3b40a807fb4a0c6794c7` (PR #665 merged). Goal: the numeric coefficients
built by repeated factoring (benchmark H family) must be folded by the first public `Simplify` call.

**Audit of coefficient constructions.** Every place where a rule builds a new arithmetic node from existing
operands was listed and classified by whether the new node is simplified within the same public call:

| Construction | Simplified in the same call? |
|---|---|
| `AdditionOfEqualsElements`: `Multiply(Add(leftleft, rightleft), leftright)` | **no** — returned as is (target) |
| `SubstractionOfEqualsElements`: `Multiply(Subtract(leftleft, rightleft), leftright)` | **no** — returned as is (target) |
| `MultiplicationOfEqualsElements` (`x^a * x^b`): `TransformCore(Add(a, b))` exponent | yes |
| `Multiplication(c, c2 * rest)`, `Multiplication(c1 * x, c2 * y)`: constant product | yes, `FoldConstants` (S5 P12) |
| `MultiplicationOfEqualsElements` distributions, `DivisionOfDivision` products | yes, `TransformCore` |
| `AdditionWithNegate`, `SubstractionWithNegate`, … rewrites | yes, `TransformCore` (no new coefficient) |
| `CanonicalizeAdditiveExpression` / `CanonicalizeMultiplicativeExpression` | rebuild terms/factors only; no coefficient arithmetic |

**Exact cause.** Rule tracing (a scratch hook on successful rule invocations) on `2*x + 3*x + 4*x + 5*x` (right
associated, as the factoring proceeds):

```text
AdditionOfEqualsElements: ((4 * x) + (5 * x)) -> ((4 + 5) * x)
AdditionOfConstants: (4 + 5) -> 9                       <- on a discarded copy (factor probe)
AdditionOfEqualsElements: ((3 * x) + ((4 + 5) * x)) -> ((3 + (4 + 5)) * x)
AdditionOfConstants: (4 + 5) -> 9                       <- discarded copy
AdditionOfConstants: (3 + 9) -> 12                      <- discarded copy
AdditionOfEqualsElements: ((2 * x) + ((3 + (4 + 5)) * x)) -> ((2 + (3 + (4 + 5))) * x)
```

`TransformCore` returns a rule's result without simplifying it again, so the coefficient `Add(4, 5)` reached the
enclosing factoring unevaluated, and each level nested it once more. The `AdditionOfConstants` invocations come from
`FactorEqualityProbe` → `ExpressionComparer.SimplifyForComparison`, which simplifies the operands to compare them
and discards the result: the folding work was done at every level and thrown away. A second public call folded
the chain. Tracing every small case: a factor-first term (`x*2`) is first commuted to `2*x` by the `Multiplication`
rule, then each term pair goes through `AdditionOfEqualsElements` or `SubstractionOfEqualsElements` (mixed sums
alternate the two, e.g. `2x + (3x - 4x)`: `SubstractionOfEqualsElements` then `AdditionOfEqualsElements`), whatever
the operand order (`x*2 + 3*x`, `3*x + x*2`, `x*2 + x*3`), the association, or an implicit coefficient (`2*x + x`
gave `(2 + 1) * x`, the `1` being supplied by the rule). No other rule builds the unevaluated coefficient.

| Source (one `Simplify` call) | `32cc4647` | P14 |
|---|---|---|
| H4 / H8 / H12 / H16 (left or right associated) | `((((2 + 3) + 4) + 5) * x)`…: 9 / 17 / 25 / 33 nodes | `(14 * x)` / `(44 * x)` / `(90 * x)` / `(152 * x)`: 3 nodes |
| `2x + 3x`, `x*2 + 3x`, `3x + x*2`, `x*2 + x*3` | `((2 + 3) * x)` (5 nodes) | `(5 * x)` (3) |
| `2x + x`, `x + 2x` | `((2 + 1) * x)` | `(3 * x)` |
| `2x + 3x + 4x` (both associations), `x*2 + x*3 + x*4` | `(((2 + 3) + 4) * x)` / `((2 + (3 + 4)) * x)` | `(9 * x)` |
| `2x - 3x` | `((2 - 3) * x)` | `-x` |
| `2x + 3x - 4x`, `2x + (3x - 4x)` | `(((2 + 3) - 4) * x)`, `((2 + (3 - 4)) * x)` | `x` |
| `2x - 3x + 4x` | `(((2 - 3) + 4) * x)` | `(3 * x)` |
| `2x + (-2)x` | `((2 + -2) * x)` | `0` |

The P14 results equal what a second call produced on the baseline, are stable under a further call, and evaluate
bit for bit like the baseline's first-pass results on {1.5, -2, ±0, NaN, ±inf, 1e308} (the subtraction cases differ
from the *source* for `x = ±0`, `±inf` or `1e308` on both builds: that is the symbolic factoring itself, e.g.
`2*0 - 3*0 = +0` against `(2 - 3) * 0 = -0`).

**Change (dec77da9).** Both factoring rules end with `BuildFactoredProduct(nodeType, leftCoefficient,
rightCoefficient, factor)`:

- `TryFoldFactoredCoefficient` folds a pair of constant coefficients of the same type with the typed `FoldConstants`
  of S5 P12 (no new numeric dispatch). The value is that of the node `a op b` as built, with the ordinary unchecked
  .NET semantics of its type; a decimal overflow (`OverflowException`, the only exception unchecked `+`/`-` can raise)
  leaves the coefficient unfolded, because the source terms may still evaluate
  (`decimal.MaxValue * x + decimal.MaxValue * x` is `0` for `x = 0`) and simplifying must not throw.
- A folded `0`, `1` or `-1` coefficient is passed to the existing `MultiplicationWithZeroOrOne` identity, called
  directly on the product (no rule dispatch, no traversal of the factor): `2x - x -> x`, `2x - 3x -> -x`,
  `2x + (-2)x -> 0` (the symbolic `x * 0 -> 0`, as the baseline's second call gave).
- Any other coefficient (parameter, call, custom-operator node, unevaluated opaque sum) is combined with the ordinary
  factory exactly as before; nothing is simplified again, so building the coefficient runs no user code and no
  comparer call is added (the factor comparisons before it are unchanged and may, see follow-up C).

**Floating-point association.** Folding `(2 + 3) + 4` to `5 + 4` and then `9` evaluates each constant node exactly as
built, in the order the factoring produced it, which is also the order of the baseline's second pass: that is constant
folding, not a regrouping. The factoring itself (`a*x + b*x -> (a + b)*x`) remains the S3 symbolic identity: it is
not bit-exact in general (`0.1x + 0.2x -> 0.30000000000000004 * x` rounds differently from the source for some `x`,
as the baseline's `(0.1 + 0.2) * x` already did), and no IEEE-754 equivalence is claimed for reassociated symbolic
expressions.

**Rejected approaches.**

| Approach | Decision | Reason |
|---|---|---|
| `TransformCore(Expression.Add(a, b))` (or the whole product) after each factoring | REJECT | re-enters rule dispatch and traverses the factor again on every factoring; the P5–P9 repeated-work risk |
| `ExpressionComparer.SimplifyForComparison` of the coefficient | REJECT | a comparer simplification per factorization; the gate forbids it |
| General coefficient normalization (reassociate `(5 + a) + 5 -> a + 10`) | REJECT for P14 | needed only for mixed opaque coefficients (J family), not for the H target; changes floating-point association |
| Throw when a decimal coefficient overflows | REJECT | the source can evaluate (`x = 0`); simplification must not fail where evaluation does not |
| Local constant fold + direct zero/one identity | ACCEPT | bounded, no dispatch, no traversal, no comparer work |

**Numeric correctness.** Characterized on both builds (one call, evaluation against the compiled source):
`short 32767 + 1 -> -32768` (`Int16`, not `Int32`), `ushort 3 - 4 -> 65535`, `int MaxValue + 1 -> MinValue`,
`int MinValue - 1 -> MaxValue`, `long MaxValue + 2`, `uint 3 - 4 -> 4294967295`, `ulong MaxValue + 2 -> 1` (hence `x`),
`decimal 1.5 + 2.25 -> 3.75`, decimal `MaxValue + MaxValue` and `MinValue - MaxValue` kept unfolded without throwing,
`float 0.1f + 0.2f -> 0.3f` (single precision), `double 0.1 + 0.2 -> 0.30000000000000004`,
`MaxValue + MaxValue -> +inf`, `inf + (-inf) -> NaN` (then the whole sum is `NaN`), `NaN + 2 -> NaN`,
`Epsilon + Epsilon -> 1E-323` (subnormal, exact). Every folded coefficient has the node type; every evaluation equals
the baseline's.

**Tests.** New `ExpressionSimplifierFactoringCoefficientTests` (13 methods, 20 cases), all checked after one call:
small equal-factor sums in both operand orders and associations (coefficient, type, 3 nodes, values on special
samples, idempotence), the H family n = 4/8/12/16 left and right associated, mixed signs and the 0/±1 identity,
typed/overflowing/subnormal/infinite coefficients, `ulong` wrap to `1`, decimal overflow kept unfolded, `NaN` and
infinite coefficients, opaque coefficients unchanged, an unevaluated opaque coefficient still recognized by the
enclosing factoring, a call factor (no user code while simplifying, one call per evaluation), custom operators
untouched, lambda bodies and parameter identity, a derived simplifier. Against `32cc4647`: 16 of the 20 cases fail;
the 4 controls (custom operators, decimal overflow, both opaque-coefficient tests) pass on both.
Three P3 tests in `ExpressionSimplifierComparerBatchingTests` asserted the unevaluated `(2 + 3)` coefficient on the
public pipeline (`EndToEnd_NestedAdditionOfEqualsElements_…`, `OrdinaryFactorMatch_SameReferenceVariable_StillFactors`,
`BoundLambdaEndToEnd_…`); their purpose (nested factoring through the public pipeline, bound-lambda scope) is kept and
they now assert the folded constant `5` (two renamed to `…_FactorsWithFoldedCoefficient` and
`…_NestedFactoring_…`). The reflection tests that feed the rules a hand-built unfolded coefficient, the hostile and
counting constant tests, and the P9, P10, P11 and P12–P13 tests are unchanged and pass.

**Rule dispatch and comparer counts (instrumented scratch builds, never timed).** Signature checks / rule invocations
/ comparer events / factoring attempts / coefficient folds / P9 memo activations, `32cc4647` → P14:

| Scenario | Output nodes | Checks | Invocations | Comparer events | Attempts | Folds | Memo activations |
|---|---|---|---|---|---|---|---|
| A, B, C, G (n = 4..16), K16, P16, Q16, F16, M8 | identical | identical | identical | identical | identical | 0 | identical (e.g. A16 9, B16 9, K16 10) |
| H4 / H8 / H12 / H16 | 9→3 / 17→3 / 25→3 / 33→3 | 79→70 / 209→146 / 387→222 / 613→298 | 10→7 / 36→15 / 78→23 / 136→31 | 17 / 37 / 57 / 77 (same) | 3 / 7 / 11 / 15 (same) | 3 / 7 / 11 / 15 | 0 |
| L4 / L8 / L16 (H right associated) | as H | as H | as H | same | same | 3 / 7 / 15 | 0 |
| Y4 / Y8 / Y16 (H over `Sin(x)`) | 9→3 / 17→3 / 33→3 | 471→462 / 1,049→986 / 2,349→2,034 | 10→7 / 36→15 / 136→31 | same | same | 3 / 7 / 15 | 0 |
| J4 / J8 / J16 (every third coefficient `a`) | 9→7 / 17→15 / 33→31 | 85→79 / 486→462 / 14,290→11,561 | 10→8 / 62→54 / 1,759→1,238 | 21 / 166 / 4,635→4,063 | 4 / 39 / 1,024→903 | 1 / 2 / 73 | 0 / 0 / 5 (same) |
| X4 / X16 (custom multiply), O4 / O16 (`-0`, `NaN` coefficients) | identical | identical | identical | identical | identical | 0 | identical |

No family gains a rule invocation, a comparer event, a factoring attempt or a memo activation; the folds replace the
discarded `AdditionOfConstants` work of the probes (H16: 105 fewer invocations).

**Performance (counter-free, paired, alternated order, idle machine).** Same method as P11–P13; 12 pairs (n ≤ 8),
6 (n = 12), 4 (n = 16); baseline `32cc4647`, candidate `0263e47b` (the documentation commit changes no code):

| Scenario | Base ms/op | P14 ms/op | Paired | Pairs > +5% | Base bytes/op | P14 bytes/op |
|---|---:|---:|---:|---:|---:|---:|
| A4 / A8 / A12 / A16 | 0.0430 / 1.305 / 2.650 / 6.092 | 0.0457 / 1.304 / 2.621 / 6.069 | +7.2% (recheck -2.8%) / +0.4% / -1.0% / +0.0% | 7/12 (recheck 4/16), 2/12, 0/6, 0/4 | unchanged | unchanged |
| B4 / B8 / B12 / B16 | 0.0596 / 3.176 / 12.23 / 28.93 | 0.0591 / 3.152 / 12.19 / 28.71 | -0.7% / -0.8% / -1.3% / -1.3% | 0/12, 1/12, 0/6, 0/4 | unchanged | unchanged |
| C4 / C8 / C12 / C16 | 0.0383 / 1.330 / 5.042 / 11.58 | 0.0377 / 1.320 / 5.076 / 11.83 | +0.1% / -0.4% / +0.5% / -1.5% | 4/12, 1/12, 1/6, 1/4 | unchanged | unchanged |
| G4 / G8 / G12 / G16 | 0.0090 / 0.1701 / 0.9664 / 2.186 | 0.0091 / 0.1696 / 0.9619 / 2.201 | +0.9% / -1.4% / -0.5% / +0.4% | 1/12, 1/12, 0/6, 0/4 | unchanged | unchanged |
| H4 / H8 / H12 / H16 | 0.0186 / 0.0531 / 0.1016 / 0.1821 | 0.0162 / 0.0341 / 0.0506 / 0.0701 | -12.5% / -36.7% / -50.3% / -60.9% | 1/12, 0/12, 0/6, 0/4 | 15,484 / 54,134 / 116,724 / 203,257 | 10,995 / 22,710 / 34,425 / 46,140 |
| L4 / L8 / L16 | 0.0179 / 0.0514 / 0.1541 | 0.0154 / 0.0319 / 0.0644 | -13.3% / -38.0% / -57.6% | 1/12, 0/12, 0/4 | as H | as H |
| Y4 / Y8 / Y12 / Y16 | 0.0424 / 0.1034 / 0.1813 / 0.2657 | 0.0406 / 0.0842 / 0.1251 / 0.1723 | -5.5% / -18.1% / -30.0% / -36.9% | 1/12, 0/12, 0/6, 0/4 | 17,424 / … / 211,916 | 12,932 / … / 54,800 |
| J4 / J8 / J12 / J16 | 0.0203 / 0.2546 / 2.073 / 9.191 | 0.0188 / 0.2395 / 1.914 / 7.596 | -7.6% / -6.1% / -7.6% / -17.8% | 0 | 16,316 / … / 6,308,199 | 13,323 / … / 4,949,827 |
| X4, O4 / O16 | 0.0847, 0.0203 / 0.1128 | 0.0827, 0.0200 / 0.1132 | -2.6%, +0.5% / -1.0% | 1/12, 2/12 / 0/4 | unchanged | unchanged |
| K4 / K16, Q16 | 0.1484 / 13.78, 10.65 | 0.1495 / 13.70, 10.70 | +0.9% / +0.4%, +0.6% | 3/12 / 0/4, 0/4 | unchanged | unchanged |

The A4 outlier was rechecked with 16 pairs next to an A/A control (the baseline binary against a copy of itself):
A/A +12.1% with 9/16 pairs above +5%, A/B -2.8%; A4's dispatch counts are identical, so this is the known bimodal
behavior of the smallest scenarios. No existing family regresses repeatably beyond +5%; allocations are unchanged
outside the families that fold coefficients, where they drop by up to 77% (H16). The P10 B family and the P9 large
scenarios (A16, B16, K16, Q16) are unchanged; no new traversal or comparer path was added.

**S3 contract documentation (0263e47b, documentation only).** The `ExpressionSimplifier` class remarks now state that
the simplifier is algebraic and not required to preserve runtime side effects: `0 * (4 + Function()) -> 0` and
`0 * (4 * Function()) -> 0` are intentional; the call, its side effects and its exceptions can disappear (verified:
both shapes, `0 * (4 + Throw())` and `(4 * Function()) * 0` give `0`, without invoking `Function()` or `Throw()`
while simplifying);
symbolic equivalence is not runtime observational equivalence; floating-point identities are not bit-exact for `NaN`,
infinities or signed zeros. The P11 `NaN` propagation's stricter eliminability predicate is described as a deliberate
restriction of that transformation only. `MultiplicationWithZeroOrOne` and the contract itself are unchanged.

**Validation.** Release `Utils.sln` build with 0 errors; `--no-incremental` builds of both trees compared per
file and warning message: identical (896 unique). Unit 14,054/14,054 (+20 cases), Functional 383/383, Security 241
passed + 3 skipped. The rule inventory test, the P3 factor-cache and comparer-batching tests, the P9 comparison-memo,
P10 additive-canonicalization, P11 numeric-robustness and P12–P13 typed-folding tests pass (three P3 public-pipeline
shape tests updated as described above).

**Remaining limitations.**

- Opaque coefficients are not normalized: once a non-constant coefficient enters a factored sum, later constants are
  combined with it unevaluated (J family: `((5 + a) + 5) + 6 ...`, and `(a + 2)*x + 3*x -> ((2 + a) + 3) * x`).
  Folding them would need reassociation of the coefficient sum (a separate, benchmarked design). *Addressed for the
  constants by follow-up B below (`(16 + a) * x`); repeated opaque terms are still not merged.*
- A decimal coefficient whose sum overflows stays unevaluated; the simplified tree then throws for `x = 0` where the
  source does not (unchanged from the baseline).
- The symbolic factoring and the zero/one identity keep their S3 latitude: `2x + (-2)x -> 0` drops a call factor and
  gives `0` for an infinite `x` (as the baseline's second pass did); subtractions lose the sign of a zero.
- The P10 subtractive-chain idempotence cycle is untouched.

##### S5 P14 follow-up A — P3 second-pass coverage restored (review P1, be9f1e3d)

The review of #666 (P1) noted that dec77da9 had rewritten three P3 tests of `ExpressionSimplifierComparerBatchingTests`
to expect the folded `5`, dropping their purpose: an *unfolded* coefficient reaching the factor probe through the
public pipeline, with free and bound lambda parameters. The tests keep their original names and structural
assertions with an opaque coefficient that no constant folding or aggregation can remove:

- `((a + b)*x - b*x) + a*z`: the inner factoring yields the unfolded `(a + b) - b`; the outer probe must simplify it
  to `a` to recognize the right term's coefficient; the result is `(x + z) * ((a + b) - b)` with the raw coefficient
  (asserted by reference). A precondition asserts that `StructuralEqualsRaw((a + b) - b, a)` is false; an operand
  swap such as `a + 2` against `2 + a` was tried first and rejected, because the raw comparison already treats
  addition as commutative, so it would not need the simplification. A diagnostic capture asserts that the
  `FactorEqualityProbe` simplified a `Subtract` root for comparison.
- The bound-lambda variant binds `x, z, a, b`, checks the parameter list and evaluations, and simplifies a second
  lambda with same-named distinct parameters through the same simplifier instance.
- `OrdinaryFactorMatch_SameReferenceVariable_StillFactors` factors `a*x + b*x` and asserts `Add(a, b)` by reference.

Verification: the three tests pass on `32cc4647` (pre-P14) and on the branch; with the probe mutated to compare
without simplifying (`StructuralEqualsRaw` after the fast path), both end-to-end tests fail and the ordinary control
(same-reference factor) passes, as expected. The constant-coefficient expectations moved to
`ExpressionSimplifierFactoringCoefficientTests.Simplify_NestedFactoringWithConstantCoefficients_FoldsInFirstPass`
(free and bound parameters). The P3 cache, the classification-before-simplification order and the P9 memo are
untouched; these small scenarios never reach the P9 activation thresholds.

##### S5 P14 follow-up B — local aggregation of additive constants (ACCEPTED, d6fd9035)

**Audit.** Characterized on the P14 head (one call, then a second):

| Source | P14, call 1 (= call 2) | Follow-up |
|---|---|---|
| `(a+5)+6`, `(5+a)+6`, `6+(a+5)`, `6+(5+a)` | `(5 + (6 + a))` | `(11 + a)` |
| `((a+5)+6)+7` | `(5 + (6 + (7 + a)))` | `(18 + a)` |
| `(a+5)-3` / `(a-5)+3` / `(a-5)-3` | `((0 - 3) + (5 + a))` / `(3 + ((0 - 5) + a))` / `((0 - 3) + ((0 - 5) + a))` | `(2 + a)` / `(-2 + a)` / `(-8 + a)` |
| `((a+5)+b)+6`, `(a+5)+(b+6)` | `(5 + (6 + (a + b)))` | `(11 + (a + b))` |
| `((5+a)+5)+6` | `((5 + 5) + (6 + a))`, call 2 `(6 + (10 + a))` | `(16 + a)` |
| J `(5+a)x + 5x + 6x` | `((((5 + a) + 5) + 6) * x)` (9 nodes, 3 constants), call 3 `(x * (6 + (10 + a)))` | `((16 + a) * x)` (5 nodes, 1 constant) |
| `(a+2)x + 3x`, `(2+a)x + 3x`, `2x + ax + 3x` (both associations) | `(((2 + a) + 3) * x)` | `((5 + a) * x)` |
| `(a+2)x - 3x` | `(((2 + a) - 3) * x)` | `((-1 + a) * x)` |
| `(2+a)x + (b+3)x` | `(((2 + a) + (3 + b)) * x)` | `((5 + (a + b)) * x)` |

Findings: (1) the additive canonicalization (`FinalizeExpression` → `CanonicalizeAdditiveExpression`, run when no rule
applies) already collects every term and sorts constants first, in a stable place, but treats each constant as an
opaque term grouped only with structurally equal ones, so `5` and `6` were never added, at any call; (2) no rule
reassociates `(e + c) + d`; (3) the J coefficient is built by the factoring rules and returned without simplification,
so it never reaches the canonicalization in the first pass; (4) hence an aggregation inside the canonicalization
alone fixes the plain sums (all associations, dispersed constants) but not J, and a local rule on `(e + c) + d` fixes
neither dispersed constants nor J without a new dispatch candidate.

**Strategy.** One mechanism at two existing construction points (no competing implementations):
`AggregateAdditiveConstants(terms, type)` sums the numeric constants of a list of signed additive terms with
`FoldConstants`, in collection order, puts the sum in place of the first constant (a zero sum is dropped, as
`IsOrdinaryZeroConstant` drops zero terms), and leaves the other terms in order. It runs (1) in
`CanonicalizeAdditiveExpression`, on the terms already collected, before sorting; (2) in `BuildFactoredProduct`, for
a coefficient pair with at least two constants reachable through ordinary additive nodes (an allocation-free
pre-count, `CountAdditiveConstants`, rejects every other pair), rebuilding the coefficient with the existing
`BuildAdditiveExpression`. Rejected: a new `(e + c) + d` rule (dispatch candidate on every `Add`, misses dispersed
constants and J), canonicalizing whole coefficients (re-simplifies opaque coefficients), merging repeated opaque
terms (`a + a -> 2a`, a general normalization outside the request).

**Numerics.** Integral types: exact (unchecked modular arithmetic is associative): `short` `(a + 32000) + 1000 ->
-32536 + a` (Int16), `int` `(a + MaxValue) + 1 -> MinValue + a`, `long` `MaxValue + MaxValue -> -2`; an unsigned type
sums positives and negatives apart and keeps the sign (`(a - 5u) + 3u -> (0 - 2) + a`, `ulong (a - MaxValue) + 1 ->
(0 - 18446744073709551614) + a`); evaluations equal the source on every sample. Decimal: exact (`1.5 + 2.25 ->
3.75`); an overflowing sum declines and keeps the terms (`(decimal.MaxValue + a) + 1m` evaluates for `a < 0`, so
simplifying must not throw); `MaxValue + (-1)` folds. Floating point: summing constants that the source adds at
different places is a reassociation, accepted under the S3 contract and characterized: `(a + 0.1f) + 0.2f -> 0.3f + a`
gives `1.3f` instead of `1.3000001f` at `a = 1`; `(a + 1e16) + 1 -> 1e16 + a` gives `0` instead of `1` at
`a = -1e16`; `(a + 5) + -5 -> a` keeps `-0` where the source gives `+0`; `inf - inf -> NaN` (as the source for every
`a`), `inf + 5 -> inf`, `NaN` folds as before (P11), subnormals add exactly (`Epsilon + Epsilon`). The
catastrophic-cancellation case `((a + 1e16) + 1) - 1e16` and `(a + 1e308) + 1e308` already differed from the source on
the P14 head (P10 cancellation and grouping); they still do. No user code runs (a call term is kept and evaluated once
per call); custom and lifted additions are never aggregated.

**Tests.** `ExpressionSimplifierAdditiveConstantAggregationTests`, 11 methods, all after one call: nested additions
(9 associations/orders, values on special samples, idempotence), opaque terms between constants, J-style factored
coefficients (8 shapes, one constant left), coefficients without two constants (control), integral typing and wrap
with unsigned sign handling, decimal sum and overflow decline, IEEE combinations, the floating reassociation
characterization, call term without user code, custom/lifted control, lambda and derived simplifier. Against the
P14 head: 9 of the 11 fail; the 2 controls pass. The P14 control `Simplify_OpaqueCoefficients_KeepExistingFactoring`
no longer pins `((2 + a) + 3) * x` (now covered here) and keeps its two pair-free cases.

**Dispatch and comparer counts (instrumented, never timed).** Identical on A, B, C, G, H, L, Y, X, O, K, P, Q, F, M, E,
W (n = 4..16), including P9 memo activations and factoring attempts. New families: `d` (sum of `x_i` and dispersed
constants), `j` (J with coefficients `a + i` every third term), `l` (`j` inside a lambda).

| Scenario | Nodes | Checks | Invocations | Comparer events | Attempts | Memo | Aggregations |
|---|---|---|---|---|---|---|---|
| J4 / J8 / J16 | 7→5 / 15→7 / 31→13 | 79 / 462→215 / 11,561→634 | 8 / 54→23 / 1,238→73 | 21 / 166→68 / 4,063→221 | 4 / 39→15 / 903→54 | 0 / 0 / 5→0 | 1 / 4 / 9 |
| d4 / d8 / d16 | 15→9 / 31→17 / 63→33 | 630→378 / 11,169→5,778 / 62,073→31,806 | 70→42 / 1,241→642 / 6,897→3,534 | 252→156 / 4,904→2,556 / 27,464→14,124 | — | 0 / 7→3 / 23→19 | 3 / 7 / 15 |
| j4 / j8 / j16 (l: same) | 9→5 / 19→7 / 41→13 | 124→106 / 905→257 / 19,591→682 | 13→11 / 103→28 / 2,118→81 | 41→33 / 354→87 / 7,017→255 | 9→7 / 85→20 / 1,573→65 | 0 / 0 / 7→0 | 2 / 6 / 14 |

Fewer memo activations on d/j/J16 follow from fewer, smaller comparisons; thresholds, keys and sessions are unchanged.

**Performance (counter-free, paired, alternated, idle machine; baseline: the P14 head).**

| Scenario | P14 ms/op | Follow-up ms/op | Paired | Pairs > +5% | P14 bytes/op | Follow-up bytes/op |
|---|---:|---:|---:|---:|---:|---:|
| A4 / A8 / A12 / A16 | 0.0458 / 1.503 / 2.823 / 6.407 | 0.0494 / 1.466 / 2.818 / 6.413 | +11.4% (recheck -1.6%) / -1.9% / -0.3% / +0.8% | 7/12 (recheck 7/16, A/A 5/16) | unchanged | unchanged |
| B4 / B8 / B12 / B16 | 0.0644 / 3.656 / 12.63 / 30.10 | 0.0643 / 3.599 / 12.76 / 30.63 | +0.4% / -0.7% / +1.3% / +1.7% | 0/12, 2/12, 1/6, 0/4 | unchanged | unchanged |
| C4 / C8 / C12 / C16 | 0.0619 / 1.507 / 5.198 / 12.16 | 0.0417 / 1.496 / 5.232 / 12.13 | -7.6% / +0.5% / +0.5% / -0.5% | 3/12, 2/12, 1/6, 1/4 | unchanged | unchanged |
| G4 / G8 / G12 / G16 | 0.0106 / 0.1963 / 1.003 / 2.219 | 0.0102 / 0.1955 / 0.9956 / 2.241 | -1.9% / -1.4% / +0.0% / -0.2% | 1/12, 2/12, 1/6, 0/4 | unchanged | unchanged |
| H4 / H8 / H12 / H16, L16 | 0.0187 / 0.0382 / 0.0525 / 0.0736, 0.0674 | 0.0180 / 0.0380 / 0.0534 / 0.0732, 0.0671 | -2.2% / +1.3% / +1.9% / -2.6%, +0.0% | ≤ 4/12 | unchanged (P14 gains kept) | unchanged |
| Y4 / Y8 / Y12 / Y16 | 0.0500 / 0.0970 / 0.1358 / 0.1835 | 0.0465 / 0.0957 / 0.1346 / 0.1909 | -3.3% / +0.1% / +0.1% / +4.1% (recheck -1.4%) | 2/12, 1/12, 1/6, 2/4 | unchanged | unchanged |
| X4 / X16, O4 / O16 | 0.0969 / 418.5, 0.0232 / 0.1169 | 0.0943 / 418.2, 0.0231 / 0.1195 | -1.3% / -0.1%, +2.1% / +2.2% | ≤ 4/12 | unchanged | unchanged |
| K4 / K16, Q16 | 0.1696 / 14.30, 11.06 | 0.1750 / 14.41, 11.04 | +4.1% (recheck -1.1%) / +0.5%, +0.0% | 5/12 (recheck 1/16) | unchanged | unchanged |
| J4 (16-pair recheck) / J8 / J12 / J16 | 0.0134 / 0.2788 / 1.978 / 7.731 | 0.0128 / 0.0821 / 0.1409 / 0.2370 | +1.3% / -70.1% / -92.9% / -96.9% | 8/16, 0/12, 0/6, 0/4 | 13,324 / 167,321 / 1,319,017 / 4,949,762 | 13,516 / 48,380 / 88,735 / 144,150 |
| j4 / j8 / j12 / j16, l4 / l16 | 0.0545 / 0.6305 / 3.789 / 14.15, 0.0583 / 14.26 | 0.0436 / 0.1142 / 0.1969 / 0.2823, 0.0472 / 0.2888 | -18.6% / -81.6% / -94.8% / -98.0%, -18.9% / -98.0% | 0 | 33,688 / … / 8,968,384 | 25,438 / … / 170,416 |
| d4 / d8 / d12 / d16 | 0.314 / 5.648 / 16.75 / 42.98 | 0.181 / 2.369 / 6.362 / 13.05 | -42.0% / -57.4% / -61.9% / -69.5% | 0 | 255,512 / … / 40,181,024 | 143,733 / … / 13,654,340 |

Rechecks (16 pairs, A/A control = the P14 binary against a copy of itself): A4 A/B -1.6% (A/A -0.7%), K4 -1.1%
(-0.1%), Y16 -1.4% (-3.0%): noise. J4 was a real +5.2% (10/16 pairs, A/A -0.5%, 0/16) with +289 bytes/op: the
aggregation path itself (term list, collection, rebuild) on a 4-term expression whose output shrinks from 7 to 5
nodes. Starting the running totals from the first constant (no boxed zero, no `0 + c` fold) and pre-sizing the term
list brought it to +1.3% (16 pairs) and +192 bytes/op, J8 -71.6%, j4 -22.4%; the table's J4 row is that remeasured
pair, and d6fd9035 contains that version. The other rows come from the campaign on the version before this tweak,
which only removes work on the aggregating path (identical dispatch counts). No existing family regresses repeatably beyond +5%; allocations are unchanged outside the aggregating
families; the P14 H gains are kept; X16 (the exponential custom-operator control) is unchanged.

**Remaining limitations.**

- Repeated opaque terms are not merged: J8 gives `(33 + (a + a)) * x`, J16 `(102 + (a + (a + (a + (a + a))))) * x`
  (a general normalization, out of scope).
- Constant pairs built unevaluated by the subtraction-distribution rules are not aggregated in the first pass:
  `3 - (a + 5) -> ((3 - 5) - a)`, `(0 - (a + 5)) + 5 -> ((5 - 5) - a)` (a rule result, not a canonical sum or a
  factored coefficient).
- A factored product is reordered by a second call (`(16 + a) * x -> x * (16 + a)`), as on the P14 head.
- Floating-point aggregation is a reassociation (S3), not bit-exact; signed zero may differ (`(a + 5) + -5 -> a`).

**Validation (be9f1e3d + d6fd9035).** Release `Utils.sln` build with 0 errors; `--no-incremental` builds of the P14
head and the follow-up compared per file and warning message: identical (896 unique). Unit 14,066/14,066 (+12: the
11 aggregation tests and the moved nested constant-coefficient test), Functional 383/383, Security 241 passed + 3
skipped; the rule inventory, P3/P9, S4/P10, P11, P12–P13 and P14 tests pass.

##### S5 P14 follow-up C — review corrections (0e1d90a2, 2b836ad3)

**Documentation (0e1d90a2, documentation only).** The S3 remarks said that "the simplifier itself never runs user code
while simplifying", which the P3 factor comparisons contradict. They now tell apart: (1) the source tree is never
evaluated (a `MethodCallExpression` is not invoked to compute its result; folding only touches boxed primitives);
(2) user code can run indirectly while simplifying, through structural comparisons such as those of
`FactorEqualityProbe`, which may call `Equals`/`GetHashCode` of custom constants (and let their exceptions propagate);
the P3 cache keeps the number and order of those calls as an uncached comparison would; (3) the simplified tree may run
less user code. The "no user code" statements of `BuildFactoredProduct`, `AggregateAdditiveConstants` and this roadmap
are scoped to their own construction.

**Edge-case tests (2b836ad3).** Five tests added to `ExpressionSimplifierAdditiveConstantAggregationTests`:
unsigned chains near `MaxValue` with several positive and negative constants (`uint` `((a + (Max - 1)) - 5 + 7 - Max)
+ 2 -> (0 - 4294967293) + a`, `ulong` `(a - Max) - Max -> (0 - 18446744073709551614) + a`), decimal chains through the
limits, `+inf`/`-inf`/`NaN`/`±0` combinations evaluated against the source on special samples, coefficients with
several subtractions and bound parameters (`((a - 2)x - (3 - b)x) - 4x -> (-9 + (a + b)) * x`), and tree calls never
invoked during aggregation (a call whose argument is a custom constant; comparer `Equals` calls are deliberately not
constrained). Against the P14 head, four fail and the decimal test is a control. Every evaluation equals the source
except the two documented S3 differences, now pinned as characterizations: `(a + -0) + 0 -> a` keeps `-0`, and
`((a + max) + max) - max -> inf + a` gives `NaN` instead of `-inf` for `a = -inf` (the P14 head gave `max + a`, which
differed for every finite `a`). No counterexample to the aggregation was found.

**Pre-existing defects found while testing (present on `32cc4647`, unchanged by #666; not fixed here).**

- **Stack overflow.** `a*x + (1 - a)*x` (also `(a - b)*x + (1 - a)*x`, `b*x + (1 - a)*x`, `-b*x + (1 - a)*x`)
  recurses without end between the factoring rules (`SubstractionOfEqualsElements` probe) and
  `MultiplicationOfEqualsElements` until the process dies. Same on master, on the P14 head and with this follow-up.
  It needs its own stage: the recursion goes through comparison simplification, outside the code changed here.
- **Decimal overflow while simplifying.** `((a + MaxValue) + MaxValue) - MaxValue` throws `OverflowException` from
  `Simplify` although the source evaluates for `a = -MaxValue`: the inner `(a + MaxValue) + MaxValue` (whose own total
  overflows, so the aggregation rightly declines) is canonicalized with its equal constants grouped into
  `(MaxValue + MaxValue)`, which a later fold of the enclosing node evaluates. A balanced-order decimal summation was
  tried in the aggregation and reverted: each prefix of the chain is canonicalized bottom-up with its own total, so it
  cannot reach this case.
- **`(e - c) * 1`.** `((a + MaxValue) + MaxValue) - 1u` and `(a + decimal.MinValue) - 1` end as `(... - 1) * 1`: the
  factoring rules augment both sides with a coefficient `1` and factor `e - c` as `(e - c) * 1`. Values are correct;
  the shape is not minimal.

#### S5 P15 — Opaque-constant comparer recursion and pathological additive chains (C1 + C2 ACCEPTED)

**Provenance.** Baseline: `master` at `ac702499b9a807d70004f331b9f8b71a309c3bbd` (post-P14, PR #666), verified as the
current HEAD before starting. Environment as P9–P14 (Windows 11 Pro 10.0.26300, SDK 10.0.403, harness `net8.0`,
workstation non-concurrent GC, Release, `ProjectReference` to each variant's `Utils.csproj` from separate worktrees).
Counters (`TransformCore` visits, rule invocations, factor attempts, probe equalities/fallbacks/cache hits,
classification traversals and nodes, public comparer calls, comparer simplifications, structural equality and hash
nodes, P9 hits/stores/activations, observed hits/stores, canonicalizations, depth histogram) exist only in
instrumented scratch worktrees, never in timed runs. The harness lives outside the repository.

**Exact reproduction.** The P10 remark ("CPU stays exponential when an opaque user-code term sorts at the tail of a
long chain") needs the opaque term to be first in the *source* and last in the *canonical order*, so that every right
sub-chain of the canonical form contains it. Family `z`:

```csharp
// 100 * Identity(opaque) - x1*3 - 4*x2 - x3*5 - ...   (left-associated; Identity(object) returns 1.0)
Expression acc = Expression.Multiply(Expression.Constant(100.0),
    Expression.Call(identity, Expression.Constant(new Opaque(), typeof(object))));
for (int i = 1; i < n; i++) acc = Expression.Subtract(acc, i % 2 == 0 ? c(i + 2) * x[i] : x[i] * c(i + 2));
new ExpressionSimplifier().Simplify(acc);
```

The opaque value's `Equals` is never called (one opaque constant, never compared with another), yet one public call
ran 379,750 `TransformCore` visits at n = 8 and allocated 181 MB (871 MB at n = 9): x4.8 per term. Variants: `e` (a
second opaque term `3*Id(c1)`: exactly 3 user calls), `a` (addition), `c` (bound lambda), `k` (known-safe string
constant), `n` (`100*Sin(x0)`), `o`/`r` (every term opaque, subtraction/addition), `u`/`v`/`w`/`y`/`s`/`m`/`f`/`b`
(opaque term at the source tail or sorted first, member access `spy.Value`, safe and call controls; not pathological),
`p` (the `z` shape with the purely numeric `100*x0`).

**Call-graph analysis.**

1. Public `Simplify` -> `Transform` (detaches the P9 session) -> `TransformCore` bottom-up. At each level of the source
   chain `SubstractionOfEqualsElements(left, t)` augments the canonical left chain `R` as `1 * R`: of its comparisons
   `Equals(1, rr)`, `Equals(R, rl)`, `Equals(R, rr)`, the last two involve `R`.
2. `FactorEqualityProbe.EqualsCore` classifies both operands (`IsCacheable` -> `MightInvokeUserCodeWhenSimplified`, a
   full static walk). `R` holds the opaque constant, so it is not cacheable: each comparison fell back to the public
   `ExpressionComparer.Equals`, which simplifies `R` (and the small term) again. Same reference, simplified twice per
   probe.
3. Each such simplification (`SimplifyForComparison` -> `SimplifyForComparisonInSession` -> `TransformWithinBoundary`
   -> `TransformCore`) rebuilds `R = t1 + (t2 + (... + O))` bottom-up: every right sub-chain contains `O`, so every
   nested `AdditionOfEqualsElements` probe repeats steps 1-2 one level down. The P9 memo never applies: its strict keys
   reject calls and opaque constants.
4. The results are only ever compared and discarded: 379,718 of the 379,750 `TransformCore` visits of z8 (99.99 %) run
   inside comparer simplifications.

Classification of the repeated work (z8, baseline): (1) genuinely new factoring decisions: 9,769 factor attempts;
(2) repeated simplification of unchanged subtrees: 199,243 comparer simplifications, of which 19,538 probe fallbacks
simplify an already simplified reference again; (3) classification traversals: 39,076 classifications, 82,134 nodes
(about 22 % of the `TransformCore` visits, each far cheaper); (4) structural hashing (additive grouping):
107,494 nodes; structural equality: 103,528 calls, 119,152 nodes; (5) rebuilt equivalent subtrees: every comparer
simplification rebuilds its operand (results discarded); (6) user `Equals`/`GetHashCode`: 0; (7) comparisons decided by
reference identity: the fast path already applies before any classification. Recursion depth = n (z8: 8; histogram
0/51/3,990/21,366/50,858/64,590/43,802/13,610/976 for depths 1-9).

**Baseline growth (one public call, instrumented counts; bytes from the non-instrumented build).**

| Family | n | TransformCore | Comparer simplifications | Probe fallbacks | User Equals | Bytes |
|---|---:|---:|---:|---:|---:|---:|
| z | 4 / 5 / 6 / 7 / 8 | 756 / 3,864 / 19,420 / 97,228 / 379,750 | 331 / 1,681 / 8,429 / 42,179 / 199,243 | 34 / 160 / 786 / 3,912 / 19,538 | 0 | 0.31 / 1.55 / 7.8 / 39 / 181 MB (z9: 871 MB) |
| e | 6 / 8 | 19,509 / 379,883 | 8,434 / 199,248 | 795 / 19,551 | 3 / 3 | 7.8 / 181 MB |
| k (safe), n (Sin) | 6 / 8 / 10 | 5,139 / 67,620 / — | 2,104 / 31,874 / — | 0 | 0 | 2.2 / 33 / 504 MB |
| a (addition) | 6 / 8 / 10 | 2,176 / 17,018 / — | 1,205 / 10,923 / — | 242 / 2,186 / — | 0 | 0.98 / 8.8 / 79 MB |
| o (all opaque) | 4 / 5 / 6 / 7 / 8 / 9 | 529 / 1,527 / 4,391 / 12,793 / 35,943 / 97,767 | 200 / 616 / 1,892 / 5,756 / 17,392 / 52,352 | — | 9 / 33 / 111 / 351 / 1,077 / 3,261 | — |
| r (all opaque, +) | 5 / 6 / 7 / 8 / 9 | 911 / 2,747 / 8,255 / 22,971 / 63,451 | — | — | 27 / 81 / 243 / 729 / 2,187 | — |

`z` and `e` grow by about x5 per term, `k`/`n` by x3.9, `a` by x3: exponential. In `o`/`r` the user calls themselves grow
by about x3 per term (3^(n-2) for `r`): those calls are required by the contract (see "Remaining limits").

**Tested strategies.**

- **A — redundant non-observable work.** Not pursued as a change: classification is about a fifth of the node visits
  and each visit is a type test; caching it by reference (it is a pure static function of the tree) would cut a
  constant factor of a cost that is not the exponential one. The exponential factor is the repeated simplification.
- **B — cheaper decisions before the fallback.** Rejected: the only checks the public comparer applies before
  simplifying are reference/null/root-lambda metadata, which the probe already applies; any other early decision would
  skip a simplification (and its possible user code) the contract performs.
- **C2 (ACCEPTED) — probe fallback reuses an observed user-code-free simplification.** The fallback now runs the public
  comparer's own sequence inline (fast path already done, `Simplify(x)`, `Simplify(y)`,
  `StructuralEqualsAfterSimplification`) through `GetOrSimplifyObserved`: an operand already simplified by this probe
  is reused only when that simplification called no user code (`ExpressionComparer.UserCodeInvocationCount`, a
  thread-static counter incremented before every comparer call into a non-known-safe constant's `Equals` or
  `GetHashCode`, unchanged across it). Invocation-local, same reference, classification order unchanged.
- **C1 (ACCEPTED) — observed tier of the P9 session.** In an active P9 session, an operand the P9 keys reject is keyed by
  a second strict key (`ObservedComparisonMemoKey`: parameters, constants, unary except Quote/Throw, binary without
  conversion lambda, calls, members — unary/binary nodes with a user-defined operator method excluded, as in P9; primitive constants by bits, every other constant by declared type and value
  reference identity; numeric-like non-primitive values rejected because `ConstantNumericAttribute` may call their
  conversions; same 1,024-node budget) and its result is stored only when the counter did not change during its
  simplification. Same activation (D6/A2), lifetime, detachment and consumer as P9; separate dictionary, so P9's
  eligibility, keys and entries are unchanged.
- **D — avoid reconstruction.** Not pursued: comparer results are already only compared and discarded; rebuild
  operations of `Prepare*`/`FinalizeExpression` are observable by derived simplifiers, and the P10 left-associated
  reconstruction stays rejected.
- **E — architectural limits.** See the user-code families and the `p` finding below.

**Why skipping is not observable (C1, C2).** A simplification that made no counted call depended only on the operand's
strict structure: the simplifier reads an opaque value only through reference identity, `GetType`,
`RuntimeHelpers.GetHashCode` (safe raw grouping policy) and the two counted comparer calls; the canonical order never
calls value code; folding only touches primitives; extension nodes and lambdas are not eligible. Re-running it would
make no call, throw nothing and build a structurally identical tree, which the only consumer
(`StructuralEqualsAfterSimplification`, no reference shortcut) compares with the same value objects. A run that made a
counted call — even one that returned normally, or one made by re-entrant user code — is never reused, so a stateful,
throwing or re-entrant `Equals` runs exactly as on the baseline. The probe still classifies both operands before
simplifying either, and simplifies `x` before `y`.

**User-code invariants (adversarial harness, baseline vs C1, C2, C1+C2).** 462 scenarios: the opaque families above for
n = 3..7; all-opaque chains (ascending or first-sorted-last, subtraction and addition, n = 3..8) with identity, stateful
(true every 2nd/3rd/7th call), always-true, throwing at the 1st/2nd/5th/17th/40th call (message `self~other#call`),
re-entrant public comparer and re-entrant public simplification (itself reaching user code) behaviors; lambdas;
custom operators; conditionals; shared references; structurally equal twins; the public comparer on rebuilt chains;
public hashing with a throwing `GetHashCode`; mixed n = 8/10 chains that activate the session. 367 scenarios call user
code (134,208 logged calls, 104 exceptions). Every log (order and arguments of each call), exception type and message,
and simplified tree dump is identical for C1, C2, C1+C2 and the final commit (0 differences). 47 of these scenarios reach observed hits
while user code runs (including re-entrant comparisons joining the session). Mutation checks: removing either counter
guard changes 273 (probe) and 43 (session) scenarios. Simplified trees of 73 benchmark scenarios (every family of
P9–P15) are byte-identical, with identical user-call counts.

**Work after C1 + C2 (instrumented, one public call).**

| Scenario | TransformCore base -> C1+C2 | Comparer simplifications | User Equals |
|---|---|---|---|
| z8 / z10 / z12 (z10, z12 not run on the baseline) | 379,750 -> 42,336 / 95,049 / 189,214 | 199,243 -> 17,718 / 43,458 / 101,414 | 0 |
| e8 / e12 | 379,883 -> 42,454 / 189,360 | 199,248 -> 17,741 / 101,437 | 3 |
| a8 / a12 / a20 | 17,018 -> 1,702 / 5,538 / 15,962 | 10,923 -> 882 / 3,170 / 11,394 | 0 |
| k8, n8 | 67,620 -> 42,336 | 31,874 -> 17,718 | 0 |
| o7 / o8 / o9 | 12,793 -> 10,389 / 35,943 -> 26,565 / 97,767 -> 59,559 | 5,756 -> 4,203 / 17,392 -> 12,586 / 52,352 -> 37,735 | 351 / 1,077 / 3,261 (same) |
| X16 (custom operator) | identical (329,895) | identical (131,068) | 0 |
| A, B, C, G, H, J, K, Q, Y, d, j (n = 4..16) | identical | identical | — |

C2 alone makes the opaque chain cost exactly the safe control (z8 = k8 = 67,620; z6 = k6 = 5,139); C1 alone halves z8
(197k) and also reaches `k` and `n`; together `z`, `e`, `k`, `n`, `p` have identical counts. A first version of C1 also
accepted custom-operator nodes and cut X16 by 95 % (205 -> 9.4 ms), but the historical P9 test
`CustomOperator_IsIneligible` pins that a custom-operator operand is never memoized in an active session; rather than
change that test, user-defined operator nodes are excluded and the X family is unchanged (a possible separate stage).

**Performance (counter-free, paired, alternated order; final commit).** Existing families, base vs final, 12 pairs
(n <= 8), 6 (n = 12), 4 (n = 16), 21 rounds (7 for n = 16):

| Scenario | Paired delta | Pairs > +5% | Bytes |
|---|---|---|---|
| A4 / B4 / C4 / G4 / H4 / J4 / Y4 / X4 / O4 / d4 / j4 / K4 | -3.9 / -0.5 / -1.3 / +0.0 / -0.6 / -0.1 / +0.4 / -0.3 / -0.1 / +0.7 / -0.1 / +0.4 % | A4 3/12, G4 1/12, j4 1/12 | identical (±1 B) |
| A8 / B8 / C8 / G8 / H8 / J8 / Y8 / d8 / j8 / T8 | +0.0 / -0.3 / -0.6 / +1.0 / +0.4 / +0.3 / -0.5 / -0.9 / +0.1 / +0.0 % | 0/12 | identical (±10 B) |
| A12 / B12 / C12 / G12 / H12 / J12 / Y12 / d12 / j12 / T12 / X12 | -1.2 / -2.2 / -1.1 / -1.0 / -0.1 / +0.0 / -0.4 / -0.4 / -0.3 / -0.4 / -1.0 % | 0/6 | identical (±104 B) |
| A16 / B16 / C16 / G16 / H16 / L16 / J16 / Y16 / O16 / X16 / d16 / j16 / l16 / K16 / Q16 | +0.2 / -0.4 / -1.2 / +2.0 / +0.8 / +0.3 / +0.4 / +4.2 / +1.1 / +0.4 / +0.9 / +2.3 / +1.0 / +1.2 / +0.2 % | l16 1/4, K16 1/4, others 0/4 | identical (±33 B) |

Recheck of Y16 / G16 / j16 (8 pairs, 7 rounds) next to an A/A control (the baseline binary against a copy of itself):
-0.1 / -1.6 / -0.8 % (A/A -0.7 / -0.5 / +1.0 %), 0/8 pairs above +5 %: noise. P14 H/J gains, P10 B gains and P9
large-scenario gains are kept (identical dispatch and memo counts). Pathological and control families, 6 pairs,
11 rounds:

| Scenario | Base ms/op | Final ms/op | Paired | Base bytes | Final bytes |
|---|---:|---:|---:|---:|---:|
| z4 / z5 / z6 / z7 / z8 | 0.763 / 1.393 / 6.98 / 34.8 / 169.9 | 0.337 / 0.490 / 1.92 / 7.71 / 16.2 | -55.6 / -64.5 / -72.3 / -77.8 / -90.4 % | 0.31 / 1.55 / 7.8 / 39.0 / 180.8 MB | 0.14 / 0.56 / 2.2 / 8.9 / 18.7 MB |
| e6 / e8 | 7.00 / 169.5 | 1.99 / 16.2 | -71.4 / -90.4 % | 7.8 / 180.8 MB | 2.3 / 18.7 MB |
| a6 / a8 / a10 | 0.922 / 8.58 / 77.6 | 0.207 / 0.870 / 1.93 | -77.5 / -89.8 / -97.5 % | 0.98 / 8.8 / 79.0 MB | 0.24 / 1.0 / 2.2 MB |
| c6 / c8 (bound lambda) | 7.04 / 170.2 | 1.95 / 16.2 | -72.5 / -90.5 % | 7.8 / 180.8 MB | 2.2 / 18.7 MB |
| k6 / k8 (safe), n8 (Sin) | 1.91 / 29.6, 28.9 | 1.92 / 16.1, 15.7 | +1.0 / -45.5, -45.3 % | 2.2 / 33.4, 32.9 MB | 2.2 / 18.7, 18.4 MB |
| p8 (numeric, sorted last) | 11.65 | 11.70 | +1.1 % | 17.7 MB | 17.7 MB |
| o5 / o7 / r7 (user calls) | 0.684 / 6.08 / 4.09 | 0.624 / 5.42 / 3.59 | -8.1 / -10.8 / -11.3 % | 0.56 / 4.9 / 3.3 MB | 0.55 / 4.8 / 3.2 MB |
| w8 / y8 / u8 / f8 / b8 | 3.29 / 4.02 / 2.50 / 2.47 / 2.48 | 1.69 / 1.79 / 1.64 / 1.65 / 1.65 | -49.0 / -55.6 / -34.2 / -33.5 / -32.8 % | 3.5-5.4 MB | 2.3-2.4 MB |
| s8 / m8 / X8 (controls) | 1.65 / 1.65 / 0.773 | 1.64 / 1.64 / 0.775 | -0.1 / -0.1 / -0.3 % | unchanged | unchanged |

Separately, on the experimental commits (4 pairs): C1 alone z8 -58 %, k8 -46 %, a8 -33 % (and X12 -66 % before custom
operators were excluded), z6/o7 unchanged; C2 alone z6 -72 %, z8 -82 %, a8 -90 %, o7 -12 %, k8 unchanged; B8/A8/H8
within +1.3 % for both.

**Growth after C1 + C2 and remaining limits.**

- The opaque-constant penalty is gone: `z`, `e`, `k`, `n` and the purely numeric `p` (`100*x0` sorted last, P9-eligible,
  no call, no constant) have *identical* counts (z16 = k16 = p16: 1,372,812 / 1,284,089 `TransformCore`, 991,350
  comparer simplifications; `p` is the same on the baseline). But that shape is itself still exponential, at about x1.9
  per term for n = 16..20 (z20: 19.1 M visits, 15 GB): the comparer requests concentrate at depth 2-3 (k16: 458,556 and
  469,422), mostly memo hits, i.e. the remaining cost is `TransformCore` work of the shape, not opaque-constant
  recursion. Growth z8 -> z16 in comparer simplifications: 17,718 / 43,458 / 101,414 / 288,354 / 991,350 (n = 8, 10,
  12, 14, 16): not polynomial. This is a pre-existing P9/canonical-shape limit of a purely numeric family, independent
  of user code; it needs its own stage (candidate directions: why the depth-1 sessions of a first-sorted-last chain
  issue a number of depth-2 requests exponential in n even with every request served by a memo; rule paths that
  re-enter `TransformCore` on prepared children, `AdditionWithZero`/`SubstractionWithZero`).
- Chains whose opaque constants are genuinely compared (`o`, `r`) still grow exponentially, because the user calls
  themselves grow as about 3^n (`r`: 3^(n-2)) on the baseline, and every simplification that makes one of them must be
  re-run by the contract (P3 round 6: caching must not reduce nested user-code invocations). C1/C2 only remove their
  user-code-free sub-simplifications (-8 to -32 % work). Reducing them further requires a contract change, not an
  optimization: e.g. (1) documenting that the comparer may call a constant's `Equals` at most once per distinct
  (value, value) pair within one public call (memoize the answers: changes call counts, keeps answers for pure
  `Equals`); or (2) declaring that values are compared by `Equals` only when they implement a marker interface
  (otherwise reference identity); or (3) an opt-in `ExpressionSimplifierOptions.AssumePureConstantEquality`. None is
  implemented here; each changes observable behavior and must be proposed separately.
- C1 is gated by the P9 activation (depth >= 6, arithmetic depth >= 2): small chains benefit from C2 only.
- The counter treats every non-known-safe value's `Equals`/`GetHashCode` as user code (string/bool/char/enum excluded);
  user code reached through other members (custom `MethodInfo`/`Type` subclasses) is out of the contract, as for
  P3/P9.

**Tests.** `ExpressionSimplifierOpaqueConstantInvariantTests` (12 methods, 19 cases, public API and diagnostic capture
only) pins the baseline user-call sequences, counts, stateful/throwing/re-entrant behaviors, public comparer calls and
trees; it passes unchanged on `ac702499` and on the candidate. `ExpressionSimplifierObservedComparisonMemoTests`
(10 methods, 12 cases): counter semantics, strict observed keys by reference without user code, eligibility boundaries
(P9 eligibility unchanged), activated-session reuse, no reuse after user code, exceptions never cached, detachment of
an independent public call from user code, thread-local memo, the opaque chain costing exactly the safe control
(n = 4/6/8) and the z9 work bound. `UtilsTest.Security` `ObservedComparisonMemoResourceLimitTests` (3): shared call DAG
over budget, 100,000-level call and sum chains rejected without stack exhaustion, deepest in-budget call chain.
Mutation checks (each on the full new test set): probe reuse disabled -> 4 failures; probe guard removed -> 14; session
tier disabled -> 4; session guard removed -> 7; counter increment removed -> 16.

**Validation.** Release `Utils.sln` build with 0 errors; `--no-incremental` builds of the baseline and the final commit compared per file and warning message: identical (920 unique). Unit 14,102/14,102 (includes the 31 new cases), Functional 383/383, Security 244 passed + 3 skipped (+3 new; the 3 skips are the pre-existing platform-gated tests). The rule inventory, P3 comparer-batching, P9 comparison-memo (including `CustomOperator_IsIneligible`), P10 additive-canonicalization, P11, P12-P13 and P14 tests pass unmodified (765/765 in `UtilsTest.Mathematics.Expressions`).

**Decision: ACCEPT** C2 (probe fallback observed reuse) and C1 (observed tier of the P9 session). No public API change,
no rule change, no threshold change; user-code calls, their order and exceptions are identical on every tested
scenario; no existing family regresses.

##### S5 P15 review, round 1 (PR #667 review at `1ae4b5b0`)

**P2 — the probe could skip user code the counter does not see (FIXED, `b5171b9f`).** `UserCodeInvocationCount` only
sees the comparer's calls into constant values. The virtual members of an `ExpressionType.Extension` node are user code
too: rule dispatch reads `NodeType` (`TryTransform`), the factories and copies read `Type`. C1 was safe (its key rejects
extension nodes), but C2 kept the form of any non-cacheable operand whose counter was unchanged, so an operand holding an
extension node was simplified once instead of once per comparison. Reproduced with an extension whose `NodeType` and
`Type` getters log every read: 48 of 72 new adversarial cases differed from the baseline (e.g. 99 -> 57 reads for a
3-term chain); the reviewer's repro gave 1 getter read instead of 3. Fix: `GetOrSimplifyObserved` keeps a form only when
the counter is unchanged AND the operand is statically cacheable or has a strict observed key
(`IsObservedComparisonMemoEligible`, the C1 policy: parameters, constants, built-in unary/binary nodes without
user-defined operator, calls, members, inspected by type tests only, never through a virtual member). The check runs
once per kept operand per probe. Other user-code entry points of eligible shapes were re-audited: no string conversion
of a value (no `ToString`/interpolation of a constant anywhere in the simplifier, transformer, canonical order or
comparer), numeric-like values excluded, the canonical order never calls value code.

Tests (`ExpressionSimplifierOpaqueConstantInvariantTests`, pinned on `ac702499`, 27 cases now): extension getters read
exactly as on the baseline (n = 4/6/8, both orders; counts 158 / 494 / 12,346 / 308,598 plus the digest of the read
sequence), a `NodeType` getter throwing on its k-th read (same read, same message), a re-entrant getter calling the
public comparer (12,346 reads, 9,143 inner comparisons), one extension instance shared by two terms and two distinct
twins (12,364 reads each). On `1ae4b5b0` the four getter-count cases and the re-entrant/shared/twin test fail (5
failures); the throwing cases pass there too, because the exception is raised before any reuse happens. Adversarial
harness: 534 scenarios (462 + 72 extension cases: counting, throwing at the 2nd/5th/12th/30th read, re-entrant,
shared, twins, with and without an opaque constant), 0 differences from the baseline in call/read order, exceptions and
trees; 73 benchmark trees identical.

**P1 — oversized switches (FIXED, `0c7afa3e`).** `ObservedComparisonMemoKey.TryHash` (47 lines) and
`ObservedComparisonMemoKeyComparer.StrictEquals` (41 lines) violated AGENTS.md. Both now dispatch through a static
`Dictionary<ObservedNodeKind, handler>` (delegates created once, no per-call allocation); `ClassifyObservedNode` maps a
node to its kind by type tests only (6 kinds). Keys, eligibility, orientation, parameter/opaque reference identity,
bit-exact floating constants, decimal scale and the 1,024-node budget are unchanged; the key tests, the Security
budget/recursion tests and the identical trace/dump comparisons cover them.

**Measurements (paired, alternated).** Baseline vs fixed head: A/B/C/G/H/J/K/Y n = 4..16 within -3.5..+1.5 % except A4
+7.8 % (8/12), rechecked with 16 pairs: -11.3 % (A/A +1.3 %), the known bimodal scenario (its path does not change);
allocations identical. z8 -90.4 %, e8 -90.3 %, a10 -97.4 %, c8 -90.5 %, k8 -45.8 %, o7 -8.7 %. Cost of the fixes,
measured separately (6 pairs): P2 eligibility +0.8 % z8, +2.5 % a10, +0.1 % k8; P1 dispatch +1.4 % z8, +1.3 % a10, -0.6 %
k8 (bytes unchanged within 120 B).

**Validation.** Solution build: 0 errors. Unit 14,110/14,110, Functional 383/383, Security 244/244 (3 non-Windows
platform tests not executed on Windows), at `0c7afa3e`.

#### S5 P16 — Exponential comparer request growth on pure numeric canonical chains (C ACCEPTED, narrowed)

**Provenance.** Baseline: `master` at `9b4bc462d06c27ddf4ea5a90c7c8c676efd4afc3` (post-P15, PR #667), verified as the
current HEAD before starting. Environment as P9–P15 (Windows 11 Pro 10.0.26300, SDK 10.0.403, harness `net8.0`,
workstation non-concurrent GC, Release, `ProjectReference` to each variant's `Utils.csproj` from separate worktrees).
Counters (`TransformCore` visits, entries by origin, `PrepareExpression`/`FinalizeExpression` calls, canonicalizations
and no-op canonicalizations, rule candidates and rule hits per rule, factor attempts and hits, probe comparisons and
those with an additive operand, probe reuses, public comparer calls, comparer simplifications and their depth
histogram, P9 hits/stores, P15 observed hits/stores, user `Equals`) and diagnostic knobs exist only in instrumented
scratch worktrees, never in timed runs. The harness lives outside the repository. Observed results and hypotheses are
labelled as such below.

**Exact reproduction (family `p`, the P15 residual).**

```csharp
// 100*x0 - x1*3 - 4*x2 - x3*5 - ...   (left-associated; x0 sorts last canonically)
Expression acc = Expression.Multiply(Expression.Constant(100.0), x[0]);
for (int i = 1; i < n; i++)
    acc = Expression.Subtract(acc, i % 2 == 0
        ? Expression.Multiply(Expression.Constant((double)(i + 2)), x[i])
        : Expression.Multiply(x[i], Expression.Constant((double)(i + 2))));
new ExpressionSimplifier().Simplify(acc);   // -> (0 - 3*x1) + ((0 - 4*x2) + (... + (100*x0)))
```

Variants measured: `q` (first term sorted first: negated head), `i` (same terms in reverse source order), `h`
(addition), `g` (equal coefficients), `t` (distinct permuted coefficients), `x` (repeated terms through shared
references), `D` (`x` with structurally equal copies), `R` (right-associated source), `z`/`k`/`n`/`e`/`o` (P15
opaque, known-safe, call and user-code controls), `F` (custom multiplication operator), `B`, `a`, typed chains
(`int`, `long`, `short`, `uint`, `ulong`, `float`, `decimal`) and lambda-bound variants.

**Confirmed causal diagram (rule traces and counters, observed).**

1. Public pass: at each source level `SubstractionOfEqualsElements(C_k, t)` augments the canonical accumulator `C_k` as
   `1 * C_k` and its probe requests `Simplify(C_k)` (the only rule hits of the public pass are the four
   `Multiplication` reorderings; the canonicalizations of the public pass are direct).
2. Re-simplifying the canonical form `(0 - a) + R` is not a no-op in work, although it is in result: `0 - a` is
   prepared by `SubstractionWithZero` into `-a` (`TransformCore(Negate(a))`), then `AdditionWithNegate(-a, R')`
   (i) compares `a` with `R'` through the public comparer, which simplifies `R'` one comparison level deeper, and
   (ii) returns `TransformCore(R' - a)`, which **prepares `R'` again** at the same level; inside it
   `SubstractionOfEqualsElements(R'', a)` requests `Simplify(R'')`; `FinalizeExpression` canonicalizes back to
   `(0 - a) + R''`. On p8 none of the 976 canonicalizations is a no-op (B8: 271 of 279), and the two rules fire
   969 times each (B8: 21).
3. So simplifying a chain of k negative groups costs one preparation of the rest at the same level plus a second
   preparation (rule re-entry) plus two comparer requests one level down: `T(k) ≈ 2 T(k-1)` from the re-entry alone,
   the comparer requests adding the fan-out across levels. P9 serves the comparer requests from depth 6 on, never the
   re-entry preparation.
4. Why `B` (`2*x0 - x1*3 - ...`, first term sorted first) is polynomial: there the last pair of negative groups
   `-(8*x6) + -(9*x7)` merges into one negation (`SubstractionWithNegate`), so the re-entries operate on short operands.

**Recursive-call inventory (rule re-entries into `TransformCore`, p8 baseline).** `AdditionWithNegate`: 969 entries,
8,877 node visits (re-preparation of `R'` and `a`); `SubstractionWithZero`: 969 entries, 3,876 visits (re-preparation
of the small term `a`); the 24,709 other visits run in comparer simplifications. Other re-entering rules
(`SubstractionWithNegate`, `NegateWithSubstraction`, `MultiplicationWithNegate`, `PowerByZeroOrOne`, ...) never fire on
`p`.

**Causal experiment (diagnostic knobs in a separate worktree, never merged), `TransformCore` visits for p6 / p8 / p10 /
p12, all with identical output sizes.**

| Knob | p6 | p8 | p10 | p12 |
|---|---:|---:|---:|---:|
| baseline | 4,541 | 37,493 | 84,788 | 171,231 |
| additive factoring off | 4,541 | 37,493 | 84,788 | 171,231 |
| subtractive factoring off | 29 | 39 | 49 | 59 |
| additive canonicalization off | 369 | 1,515 | 3,156 | 4,961 |
| `AdditionWithNegate` re-entry without re-preparation | 1,819 | 11,092 | 22,582 | 34,516 |
| `AdditionWithNegate` comparison skipped | 1,819 | 16,544 | 47,322 | 117,236 |
| both of the previous two | 603 | 2,593 | 5,530 | 8,899 |
| P9 off | 4,541 | 72,805 | 1,165,069 | 18,641,333 |
| P15 probe reuse off | identical to baseline | | | |

Answers. (1) The growing comparisons come from `SubstractionOfEqualsElements` probes of canonical chains (the root
request) and from `AdditionWithNegate`'s comparison and re-entry inside each comparer simplification. (2) P9 hits
(50,641 of 101,414 requests at p12) do not stop the growth because the re-entry preparation never goes through the
comparer, and the requests concentrate at depths 2–3 before activation (p20: 7.34 M and 7.35 M). (3) Neither alone:
the subtractive probe is the root, the canonical shape `(0 - a) + R` creates the round trip, the re-entry doubles it.
(4) All probes of `SubstractionOfEqualsElements(R'', c*x)` fail; impossibility cannot be proved without simplifying
(see A). (5) Yes: the re-entry re-prepares operands that the comparison has just simplified with the same function.
(6) Yes: canonicalization rebuilds new chain nodes at every round trip, so no reference-keyed reuse applies.
(7) Right association is what makes every right sub-chain a full operand (load-bearing per P10, not changed).
(8) Requests grow after canonical sorting (the public pass itself is linear). (9) Disabling the subtractive
factoring or the canonicalization removes the growth (output-changing, diagnostic only). (10) Yes, see C.

**Experiment A — reject impossible comparisons (REJECTED).** The expensive probe is `Equals(R'', c)`: a chain against
the constant coefficient. A free-parameter argument only proves inequality when a parameter of the simplified small
side is absent from the big side; a constant has none, and a second pass can fold a chain to a constant (P3
second-pass dependencies), so only the simplifier's mathematical soundness would prove it, which is not an admissible
premise. `NodeType` and hash differences of unsimplified operands are not proofs (refuted by `(a + b) - b`,
`a + 0`, `a * 1`, `(a - b) + b`, pinned in `NegatedAdditions_SimplifiedForm`).

**Experiment B — exploit canonicalization results (REJECTED).** A canonical chain is not a fixed point of the rule set
in general: re-simplifying the canonical `B` chain rewrites it into a left-associated difference (P10's non-
idempotence), so no "already canonical, skip" certificate exists without running the rules; a structural certificate
for the `p` shape alone would be fitted to the benchmark.

**Experiment C — avoid the re-entry preparation (ACCEPTED, narrowed).** `AdditionWithNegate` now runs the public
comparer's own sequence (fast path, `SimplifyForComparison(x)`, `SimplifyForComparison(y)`,
`StructuralEqualsAfterSimplification`) and, when the operands are not equal, transforms `x - y` with
`ExpressionTransformer.TransformCoreWithPreparedOperands` (the part of `TransformCore` after `PrepareTransform`, the
node rebuilt by `CopyBinaryExpression` exactly as `PrepareBinary` does) from the two compared forms instead of
preparing them again — only when all of: exact built-in type; no enclosing lambda scope; both operands and both forms
are *inert arithmetic* (`IsInertArithmetic`: numeric parameters and non-null constants of primitive numeric types
other than `decimal`, ordinary negation, ordinary `+ - * ^` and floating-point `/`). Otherwise the rule is unchanged.

*Proof of equivalence.* (a) The comparison makes the same calls in the same order as `ExpressionComparer.Equals`.
(b) With the exact type and an empty scope, `PrepareExpression(o)` and the comparer's `TransformWithinBoundary(o)` both
compute `FoldNaNOperand(TransformCore(o))` on the same instance type with the same (empty) scope snapshot; the P9 memo
only substitutes the result of an earlier successful run on a strictly identical operand. (c) On inert arithmetic that
function calls no user code (no opaque or known-safe constant, no extension node, no call, member, lambda or custom
operator) and cannot throw (the folders are unchecked for integral `+ - *`, IEEE-754 for floating types; only `decimal`
arithmetic and integral division can throw, both excluded), so skipping the second run is not observable. (d) The
reused forms may be memo objects shared with other comparisons, so the output can hold one object where a second
preparation built distinct copies; a later probe that compares two such places is decided by the
`ReferenceEquals` fast path instead of simplifying and comparing two copies. On inert arithmetic both decide `true`
(deterministic, user-code-free, exception-free re-simplification to identical trees, and `EqualsCore` is reflexive on
them: the exact numeric model compares `NaN` equal to `NaN`, and parameters compare by binding). This is why the guard
is not the P3/P15 user-code classification: an opaque value's own `Equals(self, self)` may answer `false`, and a
shared reference would skip that call. Known-safe constants are excluded with the opaque ones so that the P15 property
"an opaque term never compared costs exactly its known-safe control" still holds.

*Rejected variants.* Reusing the forms for every operand the P3 probe cache accepts, or for opaque operands under the
P15 counter guard: the guard-free mutation changes 23 pinned user-call/extension-read cases of the P15 and P16
invariant tests; the counter-guarded variant passed every corpus but is rejected by the sharing argument above (a
user `Equals(c, c) == false` reached through a shared reference). Re-entry without re-preparation and without the
comparison's forms (knob `NOREPREP`): output-equal on the families measured, but not provably so (non-idempotence).
Using the fresh re-preparation for the comparison instead of the comparer form keeps master's object sharing but
removes only memoizable work (two unmemoized preparations per level remain: still exponential).

**Experiment D — cheaper P9 hits (NOT PURSUED).** After C the P9 hits of p20 drop from 14.66 M to 8,315 (p12: 50,641 →
875); key construction, hashing and lookup are no longer a material share, and D cannot change the growth.

**Growth (instrumented, one public call; base → P16).**

| Scenario | `TransformCore` | Comparer simplifications | `PrepareExpression` | Rule hits | Probe comparisons | P9 hits | Canonicalizations |
|---|---:|---:|---:|---:|---:|---:|---:|
| p4 | 277 → 188 | 130 → 92 | 134 → 85 | 14 → 12 | 33 → 29 | 0 → 0 | 9 → 8 |
| p8 | 37,493 → 11,092 | 17,718 → 5,376 | 18,681 → 5,006 | 1,942 → 732 | 3,643 → 1,357 | 845 → 19 | 976 → 371 |
| p10 | 84,788 → 22,582 | 43,458 → 11,054 | 45,960 → 10,290 | 5,025 → 1,517 | 9,274 → 2,786 | 9,651 → 275 | 2,519 → 765 |
| p12 | 171,231 → 34,516 | 101,414 → 17,108 | 107,755 → 15,914 | 12,708 → 2,374 | 22,957 → 4,327 | 50,641 → 875 | 6,362 → 1,195 |
| p14 | 414,326 → 46,982 | 288,354 → 23,618 | 307,746 → 21,950 | 38,815 → 3,319 | 68,884 → 6,004 | 220,583 → 1,899 | 19,417 → 1,669 |
| p16 | 1,284,089 → 60,068 | 991,350 → 30,664 | 1,060,653 → 28,470 | 138,642 → 4,368 | 243,823 → 7,841 | 906,549 → 3,427 | 69,332 → 2,195 |
| p18 | 4,660,584 → 73,862 | 3,758,690 → 38,326 | 4,025,356 → 35,546 | 533,373 → 5,537 | 934,846 → 9,862 | 3,656,827 → 5,539 | 266,699 → 2,781 |
| p20 | 18,064,067 → 88,452 | 14,783,526 → 46,684 | 15,837,375 → 43,250 | 2,107,744 → 6,842 | 3,690,241 → 12,091 | 14,664,569 → 8,315 | 1,053,886 → 3,435 |
| g8 / g12 (equal coefficients) | 6,646 → 3,040 / 166,692 → 33,128 | 2,922 → 1,518 / 105,408 → 24,072 | | | | | |
| i16 (reverse order) | 47,812 → 39,729 | 31,542 → 25,946 | | | | | |
| B16 | 24,369 → 18,802 | 16,976 → 12,600 | | | | | |
| x16, D16 (shared / copied) | 4,459 → 3,422 (both) | 2,020 → 1,574 (both) | | | | | |
| q16, h16, R16, a8 | identical | identical | | | | | |
| z8, k8, n8 (P15 opaque / safe / call), e8, o7, F8, F10 | identical | identical | | | | | |

Growth of `p` (comparer simplifications per +2 terms, n = 12 → 20): baseline ×2.8 / ×3.4 / ×3.8 / ×3.9 (about ×1.95
per term, exponential); P16 ×1.38 / ×1.30 / ×1.25 / ×1.22 (log-log slope ≈ 1.8: polynomial, about n²). Requests and
executed work fall together: the depth-2/3 requests of p20 go from 7.34 M / 7.35 M to 1,746 / 11,998, the rule hits
from 2.1 M to 6,842, and P9 hits (requests served without work) from 14.66 M to 8,315 — the reduction is in the work
requested, not in memo hits. Output trees are identical everywhere. The remaining shapes `g` and `F` still grow
exponentially (see limits).

**Functional verification.** Differential corpora, baseline vs final, byte-for-byte on simplified trees (node-level
dump with constant bits, methods and lifting flags), user `Equals`/`GetHashCode` counts and call logs, exception types
and messages: 322 benchmark scenarios (every family of P9–P16, n = 3..12) identical; the 534 P15 adversarial
user-code scenarios identical (call order and arguments, exceptions, trees); random corpus (typed `p` chains over the
eight ordinary numeric types, 81 special-constant and 25 `decimal` extreme cases, then random trees rich in
negations, zeros, ones, `NaN`, `-0`, shared nodes, calls, custom operators, divisions, opaque constants and lambdas):
0 differences over the full corpus (20,266 lines, typed cases and 20,000 random seeds), with identical crash sets
(462 pre-existing stack overflows on the baseline, same seeds). Characterization tests (`ExpressionSimplifierNumericChainGrowthTests`, committed first and
passing on `9b4bc462`): simplified forms of `p` (n = 2..9), `q`, `i`, `R`, `h`, `g`, `t`, lambda-bound and
negated-in-lambda shapes, all 48 term orders/associations, cancellations and factorings of negated additions,
shared/copied repeated terms, `int`/`long`/`uint`/`float`/`decimal` chains, `NaN`/`∞`/`-0`/`decimal.MaxValue`
cases, custom-operator chain, a counting subclass (`PrepareExpression`/`FinalizeExpression` counts, including a
negated addition at the subclass's own level), opaque negated additions (user call log digests, throwing at the
1st/3rd/40th/400th call, re-entrant public simplifier and comparer), P9 keys, and the unchanged comparer work of
opaque, known-safe, call and `decimal` chains. Work bounds (fail on `9b4bc462`): p12 < 20,000 comparer
simplifications and p16 < 2 × p12; `long` p12 < 20,000. Mutation checks (P16 + P15 + P9 + P3 test classes): reuse
disabled → 2 failures; exact-type guard removed → 2; inert guard removed → 23; `decimal` treated as inert → 1;
lexical-scope guard removed → 0 (no constructed lambda case distinguishes it: 40 lambda scenarios with parameter
orders contradicting the names are identical with and without it; it is kept as a conservative guard, see limits).

**Performance (counter-free, paired, alternated order; median paired delta, pairs above +5 %, bytes per op).**

| Scenario | Base ms/op | P16 ms/op | Paired | Base bytes | P16 bytes |
|---|---:|---:|---:|---:|---:|
| p4 / p8 / p12 (12 / 12 / 6 pairs) | 0.091 / 11.90 / 137.4 | 0.067 / 3.87 / 24.06 | -28.5 / -67.5 / -82.5 % | 133 kB / 17.7 MB / 101 MB | 94 kB / 5.3 MB / 17.1 MB |
| g8 / g12 | 2.20 / 100.9 | 0.66 / 26.8 | -47.5 / -73.5 % | 1.9 / 71.6 MB | 1.0 / 18.1 MB |
| i4 / i8 / i12 / i16 | 0.061 / 2.39 / 16.3 / 54.2 | 0.045 / 1.05 / 12.4 / 43.3 | -26.2 / -31.1 / -24.2 / -21.3 % | | -24 to -27 % |
| B4 / B8 / B12 / B16 | 0.061 / 1.68 / 12.3 / 29.2 | 0.050 / 1.27 / 9.28 / 21.6 | -18.1 / -24.4 / -24.7 / -26.3 % | | -21 to -27 % |
| x8 / x12 | 0.74 / 1.67 | 0.33 / 1.32 | -25.5 / -21.5 % | | -29 / -26 % |
| unchanged paths, n = 4 (A C G H J Y X O d j K g) | | | -4.6 .. +1.5 % (≤ 3/12 pairs > +5 %) | identical (±1 B) | |
| unchanged paths, n = 8 (A C G H J Y d j T z k n a q h R) | | | -2.8 .. +2.6 % (A8, G8, H8, Y8: 4/12 pairs > +5 %) | identical (±300 B) | |
| unchanged paths, n = 12 (A C G H J Y d j T X) | | | -4.1 .. +1.5 % (≤ 2/6) | identical | |
| unchanged paths, n = 16 (A C G H L J Y O X d j l K Q h) | | | -0.6 .. +2.5 % (≤ 1/4) | identical | |
| F8 (custom operator, counts identical) | 36.8 | 20.2 | -14.3 % (2/12 pairs > +5 %: noise) | identical | |

The unchanged families run the same dispatch (identical counters); their small positive medians at n = 8 (+1.4 to
+2.6 %) are within the noise this machine shows on such scenarios (P14/P15 A/A controls: ±1–3 %, bimodal A4/H4).
A/A control (the baseline binary against a copy of itself, 8 pairs): A4 / B4 / p8 / A8 / B8 / G8 / Y8 / j8 -0.7 / -0.6
/ +0.6 / +1.0 / +0.4 / -0.5 / -0.5 / -0.7 %, at most 2/8 pairs above +5 %.

| Scenario (pathological series) | Base ms/op | P16 ms/op | Paired | Bytes base → P16 |
|---|---:|---:|---:|---:|
| p10 / p12 / p14 / p16 (4 pairs) | 29.6 / 135.8 / 402.0 / 1,080.3 | 7.91 / 23.8 / 33.4 / 46.1 | -73.1 / -82.3 / -91.5 / -95.4 % | 43.4 MB → 11.0 MB / 101 → 17.1 / 288 → 23.9 / 989 → 31.5 MB |
| p18 / p20 (P16 only, 7 rounds) | — | 30.9 / 75.5 | — | 40.1 / 49.8 MB |
| z8 / e8 / a10 / o7 / r7 / k8 (8 pairs) | | | -0.2 / -0.7 / -1.6 / -1.1 / +0.0 / +0.2 % (≤ 2/8 pairs > +5 %) | identical (±130 B) |
| A/A on the same five (6 pairs) | | | -0.1 / +3.0 / +1.2 / +0.5 / +0.8 % | identical |

A first 4-pair run of z8 / e8 / a10 / o7 / r7 gave +57 to +115 % with identical counters and bytes while the absolute
times of both sides drifted by a factor of about two (machine state, observed); rerun on an idle machine with 8 pairs and
an A/A control it is within noise, as the 12-pair n = 8 campaign (z8 +1.0 %) already showed. Absolute times differ
between campaigns for the same reason; only paired deltas are compared.

**Compatibility.** P3 (probe classification and order unchanged), P9 (keys, thresholds, sessions unchanged; the
historical tests including `CustomOperator_IsIneligible` pass unmodified), P10 (canonical form and the `0 - term`
representation unchanged; identical trees), P14 (H/J paths unchanged), P15 (observed tiers unchanged; z = k still
holds, the P15 tests pass unmodified). No public API change; `TransformCoreWithPreparedOperands` is internal.

**Remaining limits.**

- `g` (equal coefficients, the chain collapses into one factored product) and `F` (custom operator terms) remain
  exponential (g12 → g16: 33,128 → 1.09 M visits; F10: 848,334, unchanged). Their growth comes from factoring probes
  of non-canonical left-associated differences and, for `F`, from custom-operator terms that are deliberately outside
  the inert class; a separate stage would have to study them.
- The opaque/known-safe/call chains (`z`, `k`, `n`) keep the P15 cost (z8 = 42,336 visits, z16 = 1.37 M). Extending the
  reuse to them needs a proof that no shared reference reaches a self-comparison of an opaque value, or a comparer that
  never short-circuits on reference identity for non-inert trees; both are contract-level changes.
- Interaction with infinite rule recursion: the pre-existing stack overflow on some inputs (`a*x + (1 - a)*x`) is
  unchanged on every input of the corpora (identical crash sets), but in principle a shared inert reference could
  skip a second pass that recurses without bound; no such input is known.
- The lexical-scope guard is not discriminated by any test (mutation survives); it is kept because the comparer
  simplifies outside any lambda scope while a re-preparation orders bound parameters by the enclosing scopes.

**Decision: ACCEPT** experiment C in the narrowed form above. No rule change in result, no canonical-form change, no
threshold change; user-code calls, their order, exceptions and trees are identical on every tested input.

#### S5 P17 — AUD-03: factoring a difference by the constant 1 made the rules rewrite each other without end (FIXED)

**Provenance.** Open finding AUD-03 of the ETC closure audit (`Utils/TODO-2026-10-27-etc-expression-tree-coverage-roadmap.md`
§9): `Simplify(10 * (y - 1))`, `c * (1 - y)` and `(1 - y) / (1 / y)` never terminated (a stack overflow at `b5c05dc3`, a
controlled `Stack` refusal since ETC R1a-Security). Base: `master` `aa9d9e39`, plus the engine tracing of the preceding
branch (`etc/transform-tracing`), which produced every trace below; no rule was changed before the cause was established.

**Diagnosis (traces, observed).** Each case was traced with `ExpressionTraceCollector` and analysed with
`ExpressionTraceCycleAnalyzer`; neighbours were traced the same way.

| Case | Rules responsible | Nature of the loop | Cause |
|---|---|---|---|
| `10 * (y - 1)` | `SubstractionOfEqualsElements`, then `MultiplicationOfEqualsElements(e, left, Multiply right)` | Strict cycle, period 2, two forms: `10 * (y - 1)` and `1 * (10 * (y - 1))` (7 nodes), re-entered 347 times before the stack refusal | `y - 1` is factored by 1 (`(y - 1) * 1`); the multiplication rule moves the factor 1 out of `10 * ((y - 1) * 1)` and transforms `1 * (10 * (y - 1))`, whose preparation rebuilds the very first product |
| `2 * (y - 1)` | same | same (forms `2 * (y - 1)`, `1 * (2 * (y - 1))`) | same: any coefficient other than ±1 (`±1 * X` is taken first by `MultiplicationWithZeroOrOne`) |
| `10 * (1 - y)` | same | same (forms `10 * (1 - y)`, `1 * (10 * (1 - y))`) | `1 - y -> (1 - y) * 1`, the constant on the left this time |
| `(1 - y) / (1 / y)` | `DivisionOfDivision(e, left, Divide right)` as entry, then `SubstractionOfEqualsElements` and `MultiplicationOfEqualsElements(e, Multiply left, right)` | Strict cycle, period 2 (forms `(1 - y) * y`, `1 * ((1 - y) * y)`) | the same factoring by 1; the division only builds `((1 - y) * 1) * y`, the other overload of the multiplication rule closes the loop. Same defect, confirmed independently |

Neighbours that terminated: `10 * (y + 1)` (`AdditionOfEqualsElements` declines: it has always refused an operand equal
to 1), `10 * (y - 2)` (no factor matches: 2 is not the augmentation coefficient 1), `-1 * (y - 1)`
(`MultiplicationWithZeroOrOne` runs before the multiplication rule and returns `-((y - 1) * 1)`, keeping the spurious
factor). `Simplify(y - 1)` alone returned `(y - 1) * 1`. The rule balance of every trace shows the generating rule:
`SubstractionOfEqualsElements`, 347 applications, all growing (+2 nodes each), and no other completed rule.

Excerpt of the real trace of `10 * (y - 1)` (`ExpressionTraceExporter.ToText`, unchanged leaves hidden):

```text
Session 1
  #1 Enter Lambda op 1: (y) => 10 * (y - 1)
    #5 Enter Multiply op 3: 10 * (y - 1)
      #9 Enter Subtract op 5: y - 1
      #28 RuleApplied SubstractionOfEqualsElements op 5
         Before: y - 1
         After:  (y - 1) * 1
      #29 Exit op 5 RuleApplied by SubstractionOfEqualsElements: (y - 1) * 1
      #30 Enter Multiply op 12 via MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression): 1 * (10 * (y - 1))
        #34 Enter Multiply op 14: 10 * (y - 1)
          #38 Enter Subtract op 16: y - 1
          #57 RuleApplied SubstractionOfEqualsElements op 16
             Before: y - 1
             After:  (y - 1) * 1
          #58 Exit op 16 RuleApplied by SubstractionOfEqualsElements: (y - 1) * 1
          #59 Enter Multiply op 23 via MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression): 1 * (10 * (y - 1))
            #63 Enter Multiply op 25: 10 * (y - 1)
            ...
```

Cycle report: recurrences `10 * (y - 1)` (#5, depth 1, re-entered at #34, depth 3) and `1 * (10 * (y - 1))` (#30 → #59),
both confirmed by the raw structural comparison; period `StrictCycle [child Multiply | MultiplicationOfEqualsElements]`.

**Mechanism.** Both factoring rules see a non-product operand `t` as `1 * t` (the augmentation). For `y - 1`, the left
operand is `1 * y` and the right one `1 * 1`; the swap search compares the augmentation coefficient 1 of the left
operand with the right operand 1, finds them equal, and factors the difference by 1: coefficient `y - 1`, factor `1`.
The result `(y - 1) * 1` is a rule result, so it is not simplified again (S5 P14), and it grows the tree by two nodes.
`MultiplicationOfEqualsElements` rewrites `c * (part * k)` as `TransformCore(k * (c * part))` for any constant `k`;
with `k = 1` it transforms `1 * (c * (y - 1))`, whose operand `c * (y - 1)` is the original product: preparing it
prepares `y - 1` again, which is factored by 1 again. Neither rule is wrong alone on its usual inputs; the loop needs the
factoring by 1, which reduces nothing. `AdditionOfEqualsElements` has always declined when an augmented operand is the
constant 1 ("Check if the single factor is truly 1", present since the first version); `SubstractionOfEqualsElements`
never had that guard. The audit's attribution to "multiplicative/subtractive rules" was right; the traces narrowed it to
this missing guard.

**Correction (minimal).** `SubstractionOfEqualsElements` declines, like `AdditionOfEqualsElements`, when an augmented
operand is the constant 1 (exact comparison, `NumericValueEquals`). Nothing else changes: no rule order, no other rule, no
budget, no recursion limit, no cycle detection in the engine. Orientation: the factoring rules only factor real common
factors, and the multiplication rule only moves a constant factor that a real factoring produced, so the two cannot
bounce on a factor 1 any more.

**Verification.**

- New tests (`ExpressionSimplifierRuleTerminationTests`): the four reproducers and the two differences (forms, values),
  the second-pass fixed point of the reproducers, 154 neighbouring shapes (coefficients -3, -1, 0.5, 1, 2, 10; constants
  -1, 0.5, 1, 2; `c * (y - k)`, `c * (k - y)`, `c * (y + k)`, `(y - k) * c`, `(y - k) / c`, `(k - y) / (c / y)`; two
  parameters, expanded and nested factorizations, mixed factorization and division) terminating with their values and a
  fixed point within four passes, the trace of `10 * (y - 1)` (no factoring by 1, no recurrence, no period, depth < 8),
  observable operands (traced call and getter: same values, same effects in the same order), and a seeded generated
  campaign (1,500 seeds plus the first 20 counterexamples recorded on master). `AUD03_RuleLoop_IsAControlledRefusal`
  became `AUD03_RuleLoop_Terminates`. Mutation: without the guard, 7 of the 8 tests fail (the effect test passes either
  way: the effect gate already kept those shapes away from the rules). The audit campaigns of the closure audit now
  report 0 refused seeds.
- The stack overflow left open by P14 and P16 on `a * x + (1 - a) * x` had the same cause (`1 - a -> (1 - a) * 1`): it
  terminates now (`P14OpenStackOverflow_HadTheSameCause`).
- Generated campaign, 3,000 seeds (depth up to four over `x`, `y` and the constants 1, -1, 0, 0.5, 2, 3, 10, with explicit
  `c * (a - b)` nodes), master against the fix: refusals 69 (all `Stack`) → 0; value divergences 0 → 0; IEEE-class
  differences (NaN or infinity on one side, S3 contract) 8 → 8. Among the 2,931 seeds both simplify, 44 forms change:
  every one of them lost a `* 1` residue (42 forms of master held one, none of the fix); 41 are shorter or equal, 3 longer
  because a canonical sorted chain replaces an unsimplified `(...) * 1` block. At the second pass, 9 of the 44 coincide
  with master's and the 35 others differ only by master's `* 1` residue.
- Idempotence, examined rather than imposed: with the fix, `y - 1` is simplified like `y - 2` always was, to
  `(0 - 1) + y`, the P10 representation of a negative group, which the next pass folds to `-1 + y`. A single pass is
  therefore not idempotent on these forms (master: `y - 2 -> (0 - 2) + y -> -2 + y` too), and the 11 seeds that were
  "idempotent" on master were so on the defective fixed point `(y - 1) * 1`. The reproducers reach a fixed point at the
  second pass; every neighbour within four passes (`10 * y - 10` is factored on the second pass only, the factored product
  being a rule result).

**Measurements.** R4 harness (Release, one process per variant and scenario, 3 rotating rounds), the 23 simplifier and
comparer scenarios, tracing branch against this fix with an A/A copy of the tracing binary: -5.0 % to +2.0 % (A/A -2.5 %
to +2.1 %), identical transform and structural visits and allocations on every scenario (none of them has an operand
equal to 1 in a difference). The guard costs two type tests per `SubstractionOfEqualsElements` call.

**Changed outputs (documented).** `y - 1` → `(0 - 1) + y` (was `(y - 1) * 1`), `1 - y` → `1 + (0 - y)` (was
`(1 - y) * 1`), `-1 * (y - 1)` → `-((0 - 1) + y)` (was `-((y - 1) * 1)`), and every form that held such a factor by 1
(values unchanged).

**Remaining limits (not changed here).**

- `DivisionOfDivision(e, left, Divide right)` returns `(left * z) / y` without simplifying it, so `(1 - y) / (1 / y)`
  ends as `(y * (1 + (0 - y))) / 1`; the next pass removes the `/ 1`.
- The P10 representation `0 - c` of a negative constant group (and `0 - -1` for a negative constant) is folded by the next
  pass only; a factored coefficient (`a + (1 + (0 - a))`) is a rule result simplified by the next pass only (P14).
- `MultiplicationOfEqualsElements` still moves any constant factor of a product operand out and transforms the product
  again; no other generator of a factor 1 is known (the generated campaign found none), but the rule itself has no
  termination argument of its own.

#### S5 deep audit (2026-11-04) — findings and the P18+ plan

Full report: [`TODO-2026-11-04-s5-simplifier-deep-audit.md`](TODO-2026-11-04-s5-simplifier-deep-audit.md); campaigns:
`tests/ExpressionSimplifierAudit` (not in `Utils.sln`); characterization tests: `ExpressionSimplifierDeepAuditTests`
(category `S5-Audit`). Baseline `master` `af2dc928` (post-P17); no production code changed.

Audited: the 76 rules (inventory, dispatch order, static and dynamic interaction graphs), termination over 66,270 corpus cases,
convergence over 70,360 cases (up to 8 passes), 26 complexity families, 8,000 differential seeds over 7 numeric types, 8,000
observable-effect seeds, 28,000 comparer seeds (1.46 million invariant checks) and the S3 identity matrix.

Held: no rewrite loop (AUD-03 fixed by P17 holds), no observable-effect violation (C-06), no comparer symmetry, transitivity,
hash or alpha-equivalence violation. No longer reproduced: the exponential `F` family (linear since ETC R1b gates custom
operators).

Confirmed anomalies (details, reproducers and causes in the report): S5A-01 `x^y + z^2` throws `NullReferenceException`
(`AdditionOfCos2andSin2Number`); S5A-02 `double.Round(x, 2)` throws (`TransformCall`); S5A-03 decimal `DivisionOfDivision`
removes or adds `DivideByZeroException`/`OverflowException`, against C-06; S5A-04 folding throws for a branch that is never
evaluated; S5A-05 rule priorities leave `(x + y) - (x + y)` uncancelled by one pass; S5A-06 repeated passes oscillate with bound
parameters too, so `Equals(e, Simplify(e))` can be false; S5A-07 `t + 0` and `t ^ 1` re-transform a prepared operand (up to ×10
work, different outputs); S5A-08 nested negated differences grow super-polynomially (refused by the default budget at 70
nodes); S5A-09 equal terms grouped but not combined; S5A-10 no `-(-t)` rule; S5A-11 the plan order relies on `GetMethods` order;
S5A-12 `x0 - x1 - ... - x15` with free parameters is refused by the default budget (×131 against the bound tree); S5A-13
`ExpressionEffectAnalysis` treats `a / 0.5m` as unable to throw, so `(a / 0.5m) - (a / 0.5m)` loses its `OverflowException`.
Causal experiments: the `0 - t -> -t` re-entry of `SubstractionWithZero(0, t)` is necessary to every observed cycle and carries
most of the cost of `Lsub`, `g` and `p` (×33, ×16, ×4.8 without it).
Reproduced documented limits: `0 - c` and `/ 1` residues, free-parameter ties, `g`, `z`/`e`/`k`/`n`, `o`/`r`.

Proposed order: P18a (S5A-01, S5A-02), P18b (S5A-03, S5A-13), P19a (S5A-07), P20a (S5A-05, S5A-10, `0 - c`, `/ 1`), P19b
(S5A-08), P20b (S5A-06, S5A-09, S5A-12), P19c (`g`, first-sorted-last chains), P18c (S5A-04, after a contract decision), P22 (S5A-11, domain policies).

#### S5 P18 Architecture A (2026-11-04) — behavior analysis foundation

Design note: [`docs/expressions/BehaviorAnalysis.md`](../docs/expressions/BehaviorAnalysis.md). Base `master` `ad237762`.
Distinct from the correctness items P18a/P18b/P18c above, which stay open.

- New public, read-only `ExpressionBehaviorAnalysis` (`Analyze`, `AnalyzeInvocation`, `AnalyzeMethod`) returning
  `ExpressionBehavior`/`ExpressionBehaviors`: determinism, mutable-state reads, side effects, allocation, arithmetic, runtime and
  user-code exceptions, `Unknown` (analysis uncertainty) and `ReliesOnDeclaration` (provenance).
- New public `[Deterministic]` attribute: reproducible outcome, no ambient state, no side effect; exceptions outside the
  promise; honored only where bound to the code that runs; never treated as proof.
- Explicit trusted numeric functions (`Math`, `MathF`, `double`, `float`, `Half`, `decimal`, integer types, `BigInteger`) by
  declaring type, signature and family; user implementations of the static numeric interfaces are not trusted.
- Lambdas analyzed recursively without compilation (invoked in place, conversion lambdas), lexical scopes, captures by
  escaping closures and quotes, by-reference parameters, hostile nodes and reflection objects.
- Prepared but not enabled: `ExpressionTrustPolicy`, `ExpressionBehaviorPermissions` (discard/repeat/reorder) and the
  `ToEffects` bridge to the gate, for a future `ExpressionSimplifierOptions`/`AggressiveSimplification`.
- No change to `ExpressionSimplifier`, `ExpressionComparer` or the R1b gate; findings A-1 … A-12 on the existing gate are
  recorded in the design note, not fixed. A-10 is the significant one: the gate reads and trusts the metadata of a user
  `MethodInfo` subclass, so one impersonating `Math.Sin` makes `Simplify(FakeSin(x) * 0)` return `0` (a user call dropped).
- A-10 fixed in its own pull request (see below).
- Next (not started, needs instructions), originally: fix A-10 in its own pull request (method, operator, field, property and
  conversion metadata, decided without reading a non-runtime reflection object); then Architecture B (options with three
  independent axes: trusting declarations, `AggressiveSimplification`, exception preservation by kind); then Architecture C
  (consumption by the simplifier and the comparer; the permissions are local and must be combined with a check that no
  side effect runs between merged or moved evaluations).

#### S5 A-10 (2026-11-04) — trust in reflection metadata

Fix note: [`docs/expressions/A10-ReflectionProvenance.md`](../docs/expressions/A10-ReflectionProvenance.md). Base `master`
`623c7802`.

- Root cause: the effect gate, the ordinary-arithmetic checks, the call-rule signatures (`ExpressionCallSignatureAttribute.Match`),
  the field classification and the inlining analysis trusted (and ran) the members of user subclasses of `MethodInfo`/`FieldInfo`.
  Before: `FakeSin(x) * 0 -> 0`, `FakeDoubleSin(x) -> double.Sin(x)`, `FakePow(x, 2) -> x ** 2`, `d + 0m -> d` with a fake
  `decimal.op_Addition`, a fake read-only field inert.
- Fix: one provenance check, `ExpressionReflectionProvenance` (closed set of runtime reflection classes, tested by reference on
  `GetType()`), applied before any member read or cache; P18-A aligned on it.
- Non-regression: the S5 campaigns `terminate`, `converge`, `diff`, `effects`, `s3` and `canon` (1,000 seeds) produce
  byte-identical results on `master` and on the fix.
- Distinct findings, not fixed: A10-B (comparer, canonical keys and memos call the members of custom reflection objects;
  asymmetric equality), A10-C (`ExpressionOptimiser` drops evaluations: `F() * 0 -> 0`), P18-A `Pow` omission; residual L-1
  (framework getters such as `MethodCallExpression.Type` delegate to the object) and L-2 (`Type` provenance).
- Study, not implemented: [`docs/expressions/CompiledBehavior-Study.md`](../docs/expressions/CompiledBehavior-Study.md)
  (keeping the analyzed behavior of compiled lambdas).

#### S5 P18 Architecture B (2026-11-05) — configurable simplification policies

Design note: [`docs/expressions/SimplificationPolicies.md`](../docs/expressions/SimplificationPolicies.md). Base `master`
`f4bb85ec`.

- New public `ExpressionSimplifierOptions` (immutable, validated record) with three independent axes, conservative by
  default: `TrustPolicy` (`ExpressionTrustPolicy`, now public: `Verified` or `TrustDeclarations`), `AggressiveSimplification`
  (lifts allocation identity and side-effect-free nondeterminism on analyzed code only; never unknown code, side effects,
  exceptions or declarations) and `ExceptionPreservation` (`ExpressionExceptionPreservation` flags: arithmetic, runtime, user
  code; default all). Set through `ExpressionSimplifier.Options { get; init; }`, frozen at construction, no ambient state.
- `ExpressionBehaviorPermissions` takes the options (`CanDiscard`, `CanRepeat`, `CanReorder`); the P18-A overloads are kept
  and unchanged under the default. Permissions are monotone on every axis; side effects and `Unknown` forbid every permission
  under every policy. `Effective` now treats an undefined trust value as verified.
- Not consumed: `AllowsRules`, `SplitPinnedTerms`, `CanonicalizesOperator`, `FinalizeExpression`, the comparer, canonical keys,
  memos and inlining are unchanged. S5 campaigns (`terminate`, `converge`, `diff`, `effects`, `s3`, `canon`, 1,000 seeds):
  byte-identical results on `master` and on the branch.
- Next: Architecture C (consumption), after per-rule effect declarations, a per-operation behavior memo, policy-keyed caches
  and the correctness items P18b and `Pow` (§6 of the note). Not started; needs instructions.

#### S5 P18 Architecture C, stages C1 and C2 (2026-11-05) — the zero and one identities consume the policy

Audit and plan: [`docs/expressions/ArchitectureC-Audit.md`](../docs/expressions/ArchitectureC-Audit.md); contract:
[`docs/expressions/SimplificationPolicies.md`](../docs/expressions/SimplificationPolicies.md) §8. Base `master` `d16ae332`.

- Contract decision (user, 2026-11-05): the default policy stays strictly historical (`ExpressionComparer.Default` included);
  the conservative improvements of the default go to a separate pull request (compatibility entry C-08, C-07 being taken);
  intrinsic admissibility is separated from the historical compatibility by one switch (`UsesHistoricalAdmission`).
- C1: when the R1b gate refuses a node, a non-default policy lets the audited rules run (`AllowsAuditedRulesOutsideGate`,
  `IsAuditedRule`), with a thread-static admission flag scoped to the rule's call. Derived rules keep the historical admission.
- C2: the ten zero and one identities are audited: the evaluation-preserving ones need no permission, the dropping ones ask
  `CanDiscard` of the dropped operand under the policy (P18-A analysis, instance limits, counted visits), a zero divisor
  declines instead of throwing.
- Prerequisite candidates split out: P18b (S5A-03, S5A-13) PR #684 and `Pow` classification PR #685, both independent of C2.
- S5 campaigns (`terminate`, `converge`, `diff`, `effects`, `s3`, `canon`, 1,000 seeds): byte-identical results on `master`
  and on the branch (default policy).
- Next: C2b (NaN fold under the policy), C3 (negation and reassociation family, factoring, quotients, canonicalization with a
  per-operation behavior memo; needs #684 merged), C4 (inlining, comparer only if needed), then the C-08 pull request.

#### S5 residual correctness re-audit (2026-11-18) — closure of the S5A findings

Report: [`TODO-2026-11-04-s5-simplifier-deep-audit.md`](TODO-2026-11-04-s5-simplifier-deep-audit.md), section "Re-audit on the
integrated code". Base `master` `c509bdf6` (after PR #706); branch `fix/expression-s5-residual-correctness`.

- Every original finding measured again on the base (campaign baselines, bound-parameter stability, controlled experiments).
  Fixed before this branch: S5A-01, S5A-03, S5A-08 and S5A-12 (now polynomial and linear), S5A-13, S5A-14, S5A-15;
  original reproducers fixed with a documented residue: S5A-05, S5A-06 (75 cycles: 49 free-parameter ties, 26 bound cycles
  all holding non-finite constants or call terms), S5A-09 (additive half). Still exponential, documented: z//k (L-6,
  opaque carrier refused by the linear admission) and o/ (L-7, user calls).
- Fixed here: **S5A-02** (`double.Round` overloads with an `int` or `MidpointRounding` parameter no longer throw; exact method
  identity kept). Pinned here: **S5A-11** (the 76-rule plan order and the priorities that decide a result, run by the Ubuntu
  and Debug CI jobs); **S5A-04** characterized in every lazy context and policy.
- Deferred with evidence, each to its own pull request: S5A-04 (contract decision: a throwing fold should decline; changes
  `Simplify`'s public behavior), S5A-07 (removing the extra transformation changes one first-pass result in 70,470), S5A-10
  (a local `-(-t)` rule is bypassed by the flatten path, adds 151 two-pass cases and 3 comparer-invariant violations), S5A-09
  multiplicative half (incomplete canonicalization, evaluation counts and rounding would change).

### S5A-04 — deferred arithmetic exceptions (2026-11-18)

Branch `fix/expression-s5a04-deferred-arithmetic-exceptions`, base `master` `9be5fcff`. Contract decision taken: arithmetic
constant folding never raises an arithmetic exception itself, under every policy. `FoldConstants` declines (returns `null`) when
its primitive folder throws `DivideByZeroException` or `OverflowException` (and only then), `DivideWithZeroOrOne` declines every
zero divisor, and `AdditionOfEqualsElements` and the commutation `Multiplication(e, t, c)` decline on a constant pair (reached
only by a declined fold), so the failing operation stays as built and raises its exception at evaluation. No traversal,
policy, permission or option change. S5 (default policy): `diff` 210 `SIMPLIFY-THROWS-LIKE-SOURCE` seeds become `same`, every other
campaign line identical; permissive policy: the newly simplifiable seeds fall into the documented `t * 0` drop classes. Record:
`Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md` (S5A-04 disposition), `docs/releasing/MigrationTo2.0.md`.

### S5A-10 — double negations (2026-11-23)

Branch `fix/expression-s5a10-double-negation`, base `master` `2e6c6550`. Not a rule: the sign model the additive
canonicalization applies to its terms (`CollectAdditiveTerms`) now also applies to a lone term, in the finalization of an
ordinary `Negate` node and in `BuildNegation`, the builder of every negation a rule creates (`x * -1`, `x / -1`, `(-a) * b`,
`(-a) / b`, negated sums and products). The local-rule alternative was measured again and rejected (fixed@2 272 → 423, 3
comparer-invariant violations, both from rule results left with an unfinished `-(-t)`). Plan of rules unchanged; values,
exceptions, evaluation logs and types unchanged on every S5 campaign; fixed@2 272 → 273, cycles unchanged; `negsum` 36 times
cheaper at 120 terms. Admitted only for ordinary, non-lifted, unchecked negations, under every policy (no evaluation is
dropped, repeated, merged or moved). Record: `docs/expressions/SimplifierFlatten.md` §17,
`Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md` (S5A-10 disposition).

### S5A-05 — finalization of rebuilt forms (2026-11-24, PR A of the S5A-05 mission)

Branch `fix/expression-s5a05-finalization`, base `65495e50`. The convergence residues `gen#2430`, `gen#3191`, `gen#459`
(family R: a reassociation over a call or an infinite constant returned its rebuilt difference as built) and `gen#2330` (family
Q: a product added twice kept the coefficient `t + t`) are finalized in one call. Signs and coefficients were not the cause;
the canonicalization had simply not run on the rebuilt node. Multi-pass cases 303 → 217, cycles 75 → 51, bound cycles 26 → 0;
130/130 complexity points identical. Next, PR B (exact folding of constant negations, `-(c * t)`) and PR C (factorizations
through signed coefficients). Record: `docs/expressions/SimplifierFlatten.md` §18.

### S5A-05 — constant negations (PR B) and factorization audit (PR C), 2026-11-24

Branch `fix/expression-s5a05-constant-negation`, stacked on PR A. The ordinary negation of a numeric constant is folded
exactly (`TryNegateConstant`), through the single sign model `TryFoldNegation` shared by the finalization of `Negate` and
`BuildNegation`. Absorbing the sign into a negative coefficient was measured in two designs and rejected: fixed@2 rises from 273
to 282 or 286, because canonical sums carry the sign of a term outside its coefficient. The PR C audit found the signed
factorization families already recognized through negations, and quotient factorization deferred (quotient atoms). Next: a sign
carried only by the additive flag, measured alone; quotient atoms in the factorable family. Record:
`docs/expressions/SimplifierFlatten.md` §19.

### Additive sign normalization — audit (2026-11-24)

Branch `fix/expression-additive-sign-normalization`, base `1c7cec21`. There is no production change. The sign of an additive
term is consistent in the analysis (`AnalyzedAdditiveTerm`) but has two canonical placements in the reconstruction. Moving
negative coefficients into the sign flag (V1, V1b), with or without absorbing outer negations (C1, C2), is exact. Each variant,
however, equalizes coefficients that only the next call's factorable chain factors: fixed@2 rises from 213 to between 216 and
227, with no comparer or value regression. Prerequisite: make the level canonicalization agree with the whole-chain factoring
(a C3c change), then V1b+C1. Record: `docs/expressions/SimplifierFlatten.md` §20.

### C3c — level and whole-chain factoring agree (2026-11-24)

Branch `fix/expression-c3c-factoring-consistency`, base `523fc708`. The prerequisite above. A refused chain whose level by level
result is a factorable chain is factored once at its boundary (`FinishRefusedChain`, a thread-static marker of the extent of a
refused root, no parent pointer), the global factoring compares coefficients by magnitude, and a two-term factored coefficient is
canonical. fixed@2 213 → 189, no new cycle, identical complexity counters. Next: the sign normalization experiments replayed on
this base (`SimplifierFlatten.md` §21.9), then the suffixes of refused canonical sums (M4) if a non-historical treatment of the
refused families is accepted. Record: `docs/expressions/SimplifierFlatten.md` §21.

### M4 — suffixes of refused canonical sums (2026-11-24)

Branch `fix/expression-c3c-refused-chain-suffixes`, base `48ae9be3`. Done without changing the historical forms of the refused
families (strategy D' stays rejected): at the boundary only, the longest factorable suffix of the canonical result of a refused
chain is factored by the C3c global factoring when that removes terms, and the prefix levels are run again on top of it, exactly
as the next call ran them. Every changed result of four corpora is the second call of `master` and a fixed point; no new
multi-pass case or cycle. The sign normalizations replayed on this base keep their residues (V1b + C1: nested#3674 and
nested#3002, binary factorings with a quotient factor), so no sign PR. Next: quotient atoms or sum factors in the factorable
family, then V1b + C1 again. Record: `docs/expressions/SimplifierFlatten.md` §22.

### Mission B — binary factorings of refused chains (2026-11-26)

Branch `fix/expression-binary-factoring-finalization`, base `7664b9ca`. The remaining residues of M4 (nested#3633, gen#947,
gen#1727) were not C3c gaps but pairs and groups built by the last canonicalization of a refused chain, which only the next call
offered to the existing binary rules. At the boundary only, after M1 and M4, the deepest such node is transformed again as the
next call transformed it, then the prefix levels (shared with M4); quotient atoms and sum factors were not admitted to the
factorable family (strategy D not needed). Every changed result is the second call of `master`; fixed@2 219 → 188, no new
multi-pass case or cycle. V1b and V1b + C1, replayed on this branch, add no multi-pass case. Next: the sign normalization
V1b + C1 as a separate pull request, with the full S5 campaigns. Record: `docs/expressions/SimplifierFlatten.md` §23. *Done 2026-11-27 (§25): V1b + C1 measured and rejected for canonicity, see below.*

### Multiplicative DAG resource bounds (2026-11-26)

Branch `fix/expression-multiplicative-dag-resource-bounds`, base `01f7a453`. The factorable product test walked every occurrence
of a shared product (exponential in distinct nodes, before any refusal, and without bound on a boundary result); it now decides
over distinct product nodes past 64 occurrences (same decision within the shared-revisit allowance, refusal beyond), and the
multiplicative factor collection is counted. All S5 corpora, the 304 complexity points and the DAG reference cases are unchanged.
Left: the transformation itself follows the occurrences (no memo by reference, by design), and the comparer probes on balanced
integral products cost about L^3.3 structural visits, DAG or tree alike (a probe question). Record:
`docs/expressions/SimplifierFlatten.md` §24.

### Partial sign normalization V1b + C1 — audit (2026-11-27)

Branch `fix/expression-additive-sign-normalization-v1b-c1`, base `f6ecb2a5`. There is no production change. V1b + C1 was
implemented and measured: it preserves convergence on the measured corpus (209 first passes changed, no new multi-pass case or
cycle, free or bound; values, exceptions and effects unchanged), but it introduces a canonicity regression. The partial
normalization V1b is not equivariant under the inversion of the additive sign: a level normalizes `(c < 0, subtracted)` into
`(|c|, added)`, the parent that subtracts the level gets `(|c|, subtracted)`, while the flat collection keeps `(c, added)`, so
`(a - ((b/e) - (c * -6.5))) + d` and `((a - (b/e)) + (c * -6.5)) + d` get two structures. The production change is therefore
rejected, and the invariant "grouped quotient chains = level by level" (seeds 1346, 1973, 2385) is kept. Of the normalizations
measured, only complete ones (V1, or the dual convention with the sign carried by the coefficient) commute with the inversion.
Next: the dual convention as its own change, after its two pre-existing residues (gen#643: factored coefficient of a binary
factoring; gen#3391: `NaN` fold) and the two mechanisms that still make ten `signs` placements association dependent under it
(`IsNegatedSum` decided on physical signs; the sign of the coefficient `AdditionOfEqualsElements` extracts), pinned as acceptance
cases (§25.12); V1 as the fallback (gen#2611, gen#699, and the same two mechanisms). Record: `docs/expressions/SimplifierFlatten.md` §25.
### Factoring finalization and orientation K/N/F (2026-11-27)

Branch `fix/expression-factoring-sign-consistency`, base `b44a1c07`. The prerequisites 1 and 3 of §25.9, three mechanisms without
a common cause. K: the coefficient of a binary factoring whose terms are all added was left unsorted and unmerged (the guard of
§14.8); it is canonicalized with its common factors up to 16 atomic terms (a bound per factoring, so the `dag` family stays
linear). N: the rules build `-(q + s)` around a sum holding a subtracted term, which only an additive parent flattened; the
negation of such a sum is now its canonical opposite sum, in the finalization and at the construction sites (`BuildOrientedNegation`).
F: numeric factors are extracted as their magnitude by both factorings, and a factored product of a mixed sum is an added term
(the residues carry the signs). Eight variants measured (`S5_KNF_VARIANT`): N and F are both needed for the association
independence, K is independent. KNF: 0 bound association-dependent placement of `signs` (23 on `master`), fixed@2 188 → 175 free /
173 bound, no new bound cycle, four free L-3 ties; the dual convention replayed on it resolves the ten placements of §25.12 and
gen#643. No local level history: the 51 cycles are between public calls. Next: the `NaN` fold (gen#3391), then the dual convention.
Record: `docs/expressions/SimplifierFlatten.md` §26.

### Recognition of opposite sum factors F3 (2026-11-30)

Branch `fix/expression-opposite-factor-recognition`, base `7ac4a329`. F2 left three shapes unmerged between levels
(`((q - t) - t) + t`, `(q - (t + t)) + t`, `(q + t) - (t + t)`): a level oriented a subtracted group and its parent met two products
of opposite sum factors, which no factoring related. F3 relates them inside the canonicalization, after F: a three-valued relation
(`Same`, `Opposite`, `Different`) of the prepared sums, relative to the first member of a group, bucketed by the other factors and
capped at eight groups, the coefficients summed with their orientation and rebuilt on the orientation present in the group in which
the merged coefficient is positive. Only groups holding both orientations; `int`, `long`, `float`, `double`; inert terms; nothing in
the comparer's own simplifications. Campaigns: the anomaly sets of every campaign identical to `master`, one first result changed
(gen#2758, an improvement), complexity counters identical; the dual convention replayed keeps 0 bound placement and fixes the three
shapes under it too. Review (§27.16): groups sub-bucketed by an orientation-independent signature (the result depended on the order
past eight logical factors), the retained members written identically and sums with tied free parameters kept (L-3), cleared spans,
the resource test moved to Security, numeric obligations checked bit for bit against the historical merges. Record:
`docs/expressions/SimplifierFlatten.md` §27.


### `NaN` fold policy and finalization, mission NAN (2026-12-01)

Branch `fix/expression-nan-fold-finalization`, base `4b9a5c4e`. The last prerequisite identified before the dual convention. Two
distinct causes: gen#983, a reassociation (`SubstractionWithAddition`) rebuilt `(NaN - 10) - R` without folding (the canonicalization
kept `NaN` terms for the next call), then the whitelist refused the inert power left at the end (five calls); gen#3391, under the
dual convention, `DivisionOfDivision` transformed `NaN * x` inside its rule (finalized, never folded) and wrapped it in `/ 1`. The
fold is now one authorization (`CanAbsorbIntoNaN`) applied at the preparation, the root, lambda bodies, the finalization of kept
nodes and inside the additive and multiplicative canonicalizations (explicit and produced `NaN`); refusals are records of the
operation owned by the instance. New public axis `ExpressionSimplifierOptions.NaNFoldingMode` (`Conservative` default,
`Mathematical`, `Aggressive`), validated by the owner, read by the fold alone. Multi-pass cases 179 → 95 free / 177 → 93 bound,
no new anomaly; dual convention: gen#3391 fixed at the first call, the ten placements and gen#643 unchanged. Next: the dual
convention. Record: `docs/expressions/SimplifierFlatten.md` §28, `docs/expressions/SimplificationPolicies.md` §18. Review of #730 (2026-12-02): call-site behaviors of method-bearing nodes (lifted unwrapping, user short-circuits), exact-operand refusal records keyed by instance, bounded whitelist, structural oracle for the `effects` campaign (§28.15).

### Dual sign convention, mission DUAL (2026-12-02)

Branch `fix/expression-dual-sign-convention`, base `faad13a2`. The dual convention of §25.9 is part of the engine: in a sum of
the built-in simplifier the sign of a subtracted product with an admitted direct coefficient (`short`, `int`, `long` with
`|c| > 1` and not the minimal value, finite `float`/`double` other than `±0` and `±1`, ordinary unchecked products) is carried by
the coefficient, after F3 and before `IsNegatedSum` and the keys. Two corrections beyond the experimental variant: the terms are
ordered as the magnitude of their coefficient (the variant sorted new subtracted terms to the head of a level, and a refused chain
of user-code terms cost 3^n `Equals` calls: 59,048 instead of 3 for 12 terms), and the orientation of a negated sum reads the
convention (`CarriesDualSign`). `signs`: same records, distinct forms 52 → 28, 0 bound association-dependent placement; multi-pass
cases 94 → 92 free / 92 → 90 bound, none added under the four `NaN` configurations and the permissive policy. C2 is not part of
the engine; lone products keep their competing forms (§29.12; audited by mission SIGN-C, §32). Record: `docs/expressions/SimplifierFlatten.md` §29.

**Review round 1 (2026-12-03, §29.14).** The historical expectations of the nine re-pinned classes are restored on the historical
engine next to the dual ones. The user calls the engine makes while simplifying had changed silently (96 of 171 probe scenarios:
other receivers, other exceptions; the normalization alone is the cause): an operation whose input can run user code now keeps the
historical canonicalization, nested operations included, and the 171 scenarios are those of `master` again; its price (the
opaque families keep the costs of `master`, the form depends on the presence of such a constant) is an open arbitration, with
three alternatives in §29.14.2. A lost final cancellation (`5w - 2(x/y) + 2(x/y)`) is fixed by grouping the products of one factor by
the magnitude of their coefficient; the construction site no longer prepares a kept form twice.
**Final review (2026-12-03).** The owner kept the user-code guard (option 1 of §29.14.2): the historical number, order and identity
of the user calls are the contract; the loss of the gains on the opaque families `e`, `o`, `z` and the dependence of the canonical
form on such a constant are accepted for now. The classification was completed (numeric-like and convertible values, foreign
reflection objects), the walk made linear on shared member bindings, and the decision made lazy and shared (§29.14.10).

### Opaque constants — comparison architecture (audit done, D1g integrated by mission OCE-I)

**Audit, mission OCE (2026-12-03).** Branch `audit/expression-opaque-constant-equality`, base `8f028180`; record
`docs/expressions/OpaqueConstantEqualityArchitecture.md`, summary `docs/expressions/SimplifierFlatten.md` §30; experimental variants
on the branch `exp/oce-variants` (not for merge). No production change. Findings: the four algebraic decision sites use the public
relation (user `Equals`), every other comparison already uses reference identity; a pre-existing substitutability defect (field
reads of two constants equal by a business `Equals` are merged, cancelled or factored: 42 wrong of 207 cases, under every policy),
pinned as a known defect. **Arbitrated (owner, 2026-12-03): D1g** (contract option 2): simplifications compare opaque
constants by reference and make no user call, the public comparer keeps its historical policy and guard, the dual guard of algebraic
operations is restricted to conversions, foreign reflection and extension or unknown nodes; the refinement `p` is conditional
(`decimal` scale observable), A rejected, no approved-equality API. `e`, `o`, `r`, `z` become polynomial (`z` costs its safe control).
Next: the integration pull request (plan: §12.3 of the record). L-6 and L-7 stay open until it is merged.

**Integration, mission OCE-I (2026-12-04).** Branch `fix/expression-algebraic-constant-equality`, base `46490af6`; summary
`docs/expressions/SimplifierFlatten.md` §31, record §13 of `OpaqueConstantEqualityArchitecture.md`. Internal
`ExpressionComparisonPolicy` (public legacy, raw grouping, algebraic) on the one structural engine, selected per public operation from
its owner and restored on exit; the four algebraic sites use the algebraic relation (opaque values by reference, foreign metadata
refused, identity fast path trusted only for the exact simplifier and an input without foreign metadata); the guard is categorized
(value equality, conversion, foreign metadata, opaque node) and inherited across policies by category only; `p` not integrated.
Measured: 0 wrong of 207 (42 on `master`), 0 user call in simplifications over the 171 scenarios (43,343), public comparer
unchanged (16,321 calls, as D1g; `Equals(m1.Value - m2.Value, 0)` still `true`), every family counter equal to D1g (`z16` 3,110 =
`k16`, `o10` 1,395, `r32` 43,419), S5 anomaly sets equal to D1g. Once merged: **L-6 resolved** for the opaque heads `z` and `e` (`k`
and `n` were already polynomial), **L-7 resolved** for simplifications (`o`, `r`: no user call, polynomial); the public comparer keeps
its historical relation and its exponential user calls on such chains (a documented limit, not resolved).

The initial scope of the mission:

- the structural equality the engine uses for its decisions, and the public equality of `ExpressionComparer`, which simplifies first
  and calls the `Equals`/`GetHashCode` of opaque constant values;
- which properties of an equality the algebraic decisions need (reflexivity, symmetry, stability within one public call), and what a
  user `Equals` or `GetHashCode` that breaks them may cause;
- the reduction of the user calls (at most one call per pair within a public call, a marker interface, an opt-in policy such as
  `AssumePureConstantEquality`, the P15 proposals) and its exact contract;
- the exponential families `e`, `o`, `z` (3^(n − 2) user calls on `o`, `z16` 1,112,689 visits), which the current contract keeps;
- whether the user-code guard of the dual sign convention (§29.14.2) can then be removed, so that the canonical form no longer
  depends on the presence of such a constant;
- explicit policies of constant equality, if any, and their compatibility entries.

L-3 (ties of free parameters) and C1/C2 (lone negated products) stay separate missions.

### Lone negated products C1/C2, mission SIGN-C (audit, 2026-12-08)

Branch `fix/expression-negated-product-normalization`, base `5556049a`; record `docs/expressions/SimplifierFlatten.md` §32;
experimental variants on the local branch `exp/signc-variants` (not for merge). **No production change.** The absorption of a lone
negation into an admitted coefficient (`-(2 * x)` giving `-2 * x`, C2; C1 for the negative coefficients only) was measured in five
placements. C2 after the orientations N and F2 (C2-F) is the only placement that keeps F2's representation of mixed sums; it removes
360 of the 364 negation nodes of the changed first results and keeps `signs` identical, but it adds one multi-pass case (nested#3713,
an acquisition of mission DUAL) and one free cycle (gen#3759, L-3), loses the factoring of opposite coefficients reached through a
negation (nested#80, gen#187, gen#442, gen#3891, gen#821) and creates double signs on quotients (gen#1499, gen#2814, gen#3458);
10 existing Unit tests fail, three of them on invariants (one call, factoring, fixed point). C1 is partial (`-(-(-2 * x))` keeps
`-(2 * x)`); C2 with the dual convention off adds 109 multi-pass cases. Each residue belongs to a class that already exists on
`master` for the dual source of the same value. **Prerequisites before C2** (§32.9): P1 factoring of opposite coefficients in a
binary sum, P2 a sign convention for quotients, P3 finishing of a factored coefficient sum by `AdditionOfEqualsElements`
(nested#3713), P4 L-3 next to a quotient by zero (gen#3759). Characterizations: `ExpressionSimplifierNegatedProductTests`.

### Opposite coefficients in a binary sum, mission SIGN-P1 (2026-12-08)

Branch `fix/expression-opposite-coefficient-factoring`, base `98f6ec48`; record `docs/expressions/SimplifierFlatten.md` §33; variants
on `exp/p1-variants`, C2-F replayed on `exp/p1-c2f` (neither to be merged). **P1 of §32.9 lifted**: the residual case of
`AdditionOfEqualsElements` factors two products with opposite admitted direct coefficients as the historical difference is factored
(`BuildOrientedFactoredProduct`), declines the pairs F3 relates, and the pre-test of the binary finishing knows the pair. Variants A
(priority), B (residual), C (through the difference) and B+W (widened `TryAddOppositeProduct`) give identical anomaly sets and results;
B retained. 31 first results changed (all fixed points), one new multi-pass point in a family of the mission (`p1extra` n = 2, P3 already
present on `master` for both historical placements), `signs`, the `NaN` configurations, the OCE probes and the 315 complexity points
unchanged; mutations 15/16 detected, 1 equivalent. C2-F on P1 loses none of the six P1 cases any more; P2 (gen#1499, gen#2814,
gen#3458, gen#3666), P3 (nested#3713, `scfactneg`) and P4 (gen#3759) remain its prerequisites. **Arbitration (review, 2026-12-08):** `p1extra` n = 2 accepted temporarily as the only new multi-pass case (both historical placements already need two calls); **P3 is the next mission, before P2**; review R1-R3 restricted the binary finishing pre-test to added pairs the rule admits and placed the user-code guard before the F3 test (§33.16).

## Execution-optimizer stages

These remain separate from the simplifier stages above.

### O0 — Audit the existing `ExpressionOptimiser` correctness boundary

**Done 2026-11-20** (branch `fix/expression-optimiser-safety`, base `76bf0b55`): 14 proven defects fixed, every kept rule guarded (no operator method, exact constant in its own type, signed zeros, exact result type, `CanDiscard` for `x * 0`), shared resource session and R4 opacity integrated. Rule matrix, reproducers and limits: `docs/expressions/ExpressionOptimiser.md`.

Before adding benchmark-driven lowering, audit the already-public `ExpressionOptimiser` for the same
execution-semantic hazards that an optimizer must preserve rather than merely document away. At minimum
characterize custom unary/binary operator `Method`s, lifted nullable arithmetic, double-negation rewrites,
zero identities, side-effect/evaluation-count preservation and exception behavior. This is a separate PR
from S3: do not fix `ExpressionOptimiser` while formalizing the simplifier's symbolic contract.

### O1 — Establish compiled-runtime benchmark suite

Build a benchmark suite whose primary metric is repeated invocation cost of delegates produced by `Expression.Compile()`.

Separate and report:

- simplification time;
- optimizer construction time;
- `Expression.Compile()` time;
- warm compiled delegate execution time;
- execution allocations, if any.

The acceptance criterion for optimizer rewrites must primarily be compiled-runtime improvement, not a prettier or smaller expression tree.

### O2 — Strength reduction and power lowering

Benchmark and, where beneficial, lower small integer powers such as `x^2`, `x^3`, etc. to multiplication chains. Compare alternative association shapes rather than assuming one is faster.

Preserve overflow/domain/operator semantics appropriate to each supported numeric type.

### O3 — Polynomial execution forms

Detect suitable polynomial expressions and benchmark Horner evaluation versus canonical symbolic power/sum forms. Adopt Horner or another scheme only where the compiled delegate is measurably faster.

### O4 — Common-subexpression and repeated-call reduction

Investigate repeated expensive function calls or repeated subtrees. Introduce temporary variables/blocks only where evaluation-count semantics permit it and compiled runtime improves enough to justify the more complex tree.

### O5 — Broader runtime-oriented lowering

Consider additional benchmark-driven rewrites such as factorization, reassociation, branch simplification and call specialization. Every rewrite must be justified by compiled execution measurements and preserve the optimizer's explicit semantic contract.

## Working rules

- Stage identifiers in this file are stable and are not PR numbers.
- A stage may require more than one PR.
- Unrelated PRs may be interleaved freely.
- Simplifier correctness and symbolic robustness come before its construction performance.
- Future optimizer decisions are benchmarked against **compiled delegate execution first**.
- Keep simplifier and optimizer responsibilities distinct.
- Every production change receives focused tests.
- If `Utils` changes, run Unit, Functional and Security test projects plus a Release build.
- Keep `Utils/Utils.csproj` on `net8.0` until its dependent projects are upgraded together.

### Finishing of factored coefficients, mission SIGN-P3 (2026-12-08)

Branch `fix/expression-factored-coefficient-finalization`, base `03234a6b`; record `docs/expressions/SimplifierFlatten.md` §34; variants on
`exp/p3-variants`, C2-F replayed on `exp/p3-c2f` (neither to be merged). **P3 of §32.9 lifted for bounded coefficients**: `BuildFactoredProduct`
hands two coefficients of which one at least is a product to the factoring rule of their operator (`TryExtractCoefficientFactor`), which
extracts a further common factor in the same call (P3-A differences, P3-B sums, quotient factors, negated coefficients of F, augmented
operands, nested factors up to four levels); pairs of more than 32 nodes keep the historical coefficient (the bound keeps `p3grow` below REF),
F3 pairs stay with F3, the user-code guard of DUAL/OCE-I/SIGN-P1 is reused. Variant A (widened `CommonFactors` of K) solves nothing (K's
atomic-term refusal is the limit); B and C solve the same pairs, C retained (the rule itself, no second implementation). 0 new multi-pass
case, 39 gone (`p1extra` n = 2 closed), every anomaly set, the 315 complexity points, the DAG probes, `signs`, `signc` and the OCE probes
unchanged. C2-F on P3 fixes nested#3713/1485/1670; P2, P4 and the `scfactneg` growth (a sign-convention cost) remain its prerequisites.
Next: P2 (quotient signs).

**Review of #737 (2026-12-09):** R1 traced treatment of the extraction, R2 the 32-node bound counts call arguments and refuses other composites (solution B; solution A would lose gen#235, gen#1091, gen#1186, gen#3367), R3 depth reset per independent simplification (alternation bounded by size, budgets shared), R4 structural and transformation accounting, R5 proof completed for the orientation F. Arbitration: `p3callsame` n = 8 accepted as the only new multi-pass case (K non-atomic limit, L-12 of the S5 TODO; K not reopened). Mutations 24 detected, 2 equivalent. §34.16.

### Unified multiplicative sign convention, mission SIGN-QC (2026-12-09)

Branch `fix/expression-multiplicative-sign-convention`, base `7b2137ab`; record `docs/expressions/SimplifierFlatten.md` §35; variants on
`exp/qc-variants` (not to be merged). **Audit, no production change.** The sign of a negated product or floating-point quotient carried
by an admitted coefficient (product, then numerator, then denominator; otherwise an outer negation), placed after N and F2 in
`FinalizeExpression` and `BuildOrientedNegation`, `BuildNegation` historical, integer quotients untouched (C-06/C-09), user code
declining: all expected forms in one call. Q alone adds 132 multi-pass cases (the dual convention covers products only); its local
extension to subtracted quotients (normalization, real derived ordering keys, magnitude grouping, factored coefficients, unfinished
divisions) leaves 5: four free cycles of the pre-existing L-3q (refused chains rewritten by `AdditionWithNegate`) and Q-R1. C alone
adds gen#3759 (L-3q). `scfactneg` grows quadratically under C/QC (binary factoring of the absorbed groups); `p3call`/`p3calldag`
n = 32 end with clean refusals under production budgets. Prerequisites before an integration: L-3q, Q-R1, `scfactneg`, effects#3102.
L-11 and L-12 stay open.

**Review of #738 (2026-12-09):** decision not to integrate validated; production code identical to `master`. Review points of the
candidate recorded for a future integration (§35.10: grouping of quotient carriers, reconstruction before the user-code guard, common
recognition); Q-R1 characterized free and bound, effects#3102 pinned with its observable calls; scope of the conclusions and the mandatory
validation list in §35.11; reproducibility folder `tests/ExpressionSimplifierAudit/sign-qc` on `exp/qc-variants` (kept, not merged).
**Next mission: L-3 as a whole**, L-3q as the first reproduction: the 52 historical free cycles, the key equalities of free parameters
and the collection order of refused chains, not only the four cycles of QC. Kept separate: Q-R1, `scfactneg`, effects#3102, the
definitive validation of QC, L-11, L-12. nested#1888 is unchanged by the measured variants.

### Multiplicative normalization and convergence, mission FLATTEN-MULT (2026-12-09)

Branch `fix/expression-multiplicative-flatten-normalization`, base `49202e0a`; record `docs/expressions/SimplifierFlatten.md` §36. The
hypothesis that Flatten could resolve the multiplicative anomalies is **partially confirmed**: the simplifier flattens no
multiplicative chain, the inversions are already normalized level by level by `DivisionOfDivision`/`FinishDivision` (field division
only), and the two blocking anomalies have causes of their own. **L-3** (`AdditionWithNegate` collected `s` before `a` when it rewrote
`(-a) + s`, reversing the tie of free parameters at every call): the difference keeps the source position of `a`
(`ExpressionSimplifier.TieOrder.cs`, switch `LeadingSubtrahendOrderDisabled`); the 52 free cycles of the corpus are fixed points in one
call. **Q-R1** (the canonical product left the merge `x * (x ** 2)` to the next call): `BuildCanonicalProduct` makes the merges of the
next calls at the tail of the product, exactly (`ExpressionSimplifier.ProductPowers.cs`, switch `EqualBaseFactorMergeDisabled`); a first
variant merging any two factors of one base was rejected (gen#345: a semantic difference, gen#1094: a lost factoring). Not stable after
one call: free 158 → 94, bound 104 → 94, no new case; `effects`, `diff`, `signs` identical, user calls identical. SIGN-QC replayed on the
fixed engine: 0 new multi-pass case and 0 cycle (5 before); still deferred: `scfactneg` (14,843 visits at n = 32, 97,906 at n = 64 against
5,224 and 18,696, and the factoring lost at n = 64), effects#3102 (structural) and the validations of §35.11. L-11 open (needs QC), L-12
open (K, additive). Open owner decision: a product of a quotient keeps its association (`(a / b) * c` against `(a * c) / b`).

**Review of #739 (2026-12-09):** R1 the L-3 mark is the prepared node of its own transformation (`TransformCoreWithPreparedNode`,
prepared-binary probe of the transformer); R2 the user-code guard on both paths, differential test of enclosing user calls; R3 the binary
rule and the tail merge share decomposition, comparison and merged power; R4 NaN absorption after the merge, non-finite merged powers kept
as the next call kept them; R5 comparisons attributed to `Multiplication`, bounds 31/32/33, controlled refusals. Campaigns identical to
the previous head, work counters identical to `master`. §36.12. Open: a declarative representation of direct and inverted factors
(not demonstrated either way), then QC starting from `scfactneg`.

### Global multiplicative normalization, mission FLATTEN-MULT-GLOBAL (2026-12-10)

Branch `feature/expression-global-multiplicative-flatten`, base `4c16f2ba`; record `docs/expressions/SimplifierFlatten.md` §37. Second
flatten group of the built-in simplifier, `[Flatten(Multiply, Divide)]`: ordinary `double` chains of parameters, finite non-zero
constants, negations and integer powers are analyzed into one exponent pair per parameter (inversions read from the engine's
extraction, exponents propagated through powers, exact integers up to `2^53`) and rebuilt once as a product of powers or a quotient,
the coefficient outside a quotient. Integer powers of products, quotients, powers and negations are distributed (`PowerOfMultiplicativeChain`
for a power outside a chain); direct and inverted occurrences cancel (owner decision, switch `MultiplicativeCancellationDisabled`);
fractional and symbolic exponents are never distributed. Chains without global work keep the levels (`(a / b) * c` unchanged, §36.10
still open). Refused chains: known refusals, a boundary finishing on the prepared result with inert atomic factors, inner nodes up to
64 leaves. Engine: refused chain state per group, internal `TryExtractFlattenedChain`. `PowerByZeroOrOne` finishes its reciprocal. Global
factoring: integer powers are multiplicities (`x ** 2 + x` gives `x * (1 + x)`; switch `PowerFactoringDisabled`), the binary factored
coefficient too. Not stable after one call 94 → 86 free and bound (2 new: extreme coefficients), 0 cycle, `effects` identical, S5A-09
resolved. SIGN-QC re-evaluated: `scfactneg` unchanged (an additive mechanism), 3 new multi-pass cases under QC: not integrated. Open:
quotients as factors of the factoring, pure products without global work (cost of the levels), the owner decisions of §37.17.
### Sub-flatten cache and consolidation of #740, mission FLATTEN-SUBCACHE (2026-12-11)

Same branch and PR (#740); record `docs/expressions/SimplifierFlatten.md` §38, `FlattenArchitecture.md` "Sub-flatten cache". Engine:
`[CacheSubFlatten(op)]` declares the groups a flatten rule wants retained; one central extraction access, a lazy and bounded cache per
operation and plan, retained arrays never handed to rules, opaque consumer annotations. Simplifier: the additive rule retains the
products; one analysis per factored term (R9); atomic factors grouped by parameters then keys (R8); partial merges and late special
coefficients finished without a second preparation (R10, R11); constant regroupings guarded (R12); seven multi-pass cases fixed, L-15
fixed. Not stable after one call 60 → 53 (94 on `master`), 0 cycle, cache transparent on the 70,975 cases. Open: L-16 (a raw call at the
bottom of a right-associated product is exponential level by level, on `master` too), L-17 (four multi-pass cases), L-18 (`p3calldag`
under unlimited budgets).
### Finalization of #740, mission FLATTEN-SUBCACHE-FINAL (2026-12-14)

Same branch and PR (#740); record `docs/expressions/SimplifierFlatten.md` §39. Kept: the generic extraction cache, the one-pass analysis
held by the monomial, R8, L-15. Removed: the memo of analyses by node identity, the engine's annotations, `IsSubFlattenRetained` and the
explicit activation (no consumer). Fixed: R13 (a multiplicity beyond 2^53 was rounded, one factor lost), R14 (a special quotient of the
coefficients after cancellation declined after preparation), three of the four multi-pass cases. Not stable after one call 53 → 50 (94 on
`master`), 0 cycle, 33/33 mutants detected. Open: gen#3666 (K contract diff#3627), L-16 (historical exponential, constant factor 2.7).
### Multiplicative rule groups, mission FLATTEN-MULT-GROUPS (2026-12-15)

Branch `feature/expression-multiplicative-rule-groups`, base `53ca4948`; record `docs/expressions/SimplifierFlatten.md` §40,
`FlattenArchitecture.md` "Pair rules". L-16 demonstrated (`T(n) = 2 T(n - 1) + C(n)`: each level compares a factor with its prepared
suffix, the comparison simplifies the suffix again, and `(x ** 2) * Sin(z)` escapes both comparison memos, L-20) and fixed for inert
calls: an inert raw call is a leaf of the admitted multiplicative chain, prepared once; the engine classifies the rules of a flatten
group from their declarations (selective, generic, unselectable) and offers the selective ones (the trigonometric pairs) only the pairs
of atomic factors that fit both slots, with their orientation and multiplicity; the generic ones are covered by the normal form.
L-16 family C at 12 factors: 16,400 → 3 transformation visits, linear up to 1,024 leaves, first and second call. Open: L-16b (a
fractional or symbolic power next to the call keeps the levels), L-20 (P15 refuses the `Math.Pow` power: owner decision), L-21.
### Review of #741, mission FLATTEN-MULT-GROUPS-REVIEW (2026-12-15)

Same branch and PR; record `docs/expressions/SimplifierFlatten.md` §40.14. R1: the dispatch bound is checked before every dispatch (a pair
may dispatch four orientations). R2: the pair preselection no longer calls the dispatch's parameter checks: a user numeric constant
(whose conversion is user code) is undetermined and never paired, a dynamic method is rejected without the exception `Match` throws.
R3: an interrupted search made a two-call case (`Tan(z)` reached only at the second call); the pairs are now searched in canonical
order and a search reaching a bound is undone, whatever the order of the factors (L-22). R4: candidates indexed by the rule slots they fit. Decisions D1 (distant factors and
multiplicities kept), D2 (§37.7 coefficient convention kept; a coefficient mission to plan with **L-17** and **L-19**), D3 (P15, L-20, an
independent PR), D4 (L-16b, an independent mission). Campaigns identical to the PR before the review (0 changed first result, 50/50 as
`master`, 0 cycle); the roadmap's line endings restored (CRLF).

### Coherent treatment of powers, mission FLATTEN-POWER (2026-12-16)

Branch `feature/expression-flatten-power`, one PR, one commit per limit; record `docs/expressions/SimplifierFlatten.md` §41. **L-20**: the
observed comparison memo (P15) admits the predefined operator methods (`Math.Pow` of the `double` power, the `decimal` operators,
provenance first). **L-21**: premise disproved, `Pow` was already inert; the conversion rules now build the power node on the prepared
arguments (`ConvertPowerCall`). **L-16b**: a raw inert power of a non-integer or symbolic exponent is an atomic factor of the chain, and
`MergeEqualBasePowers` (generalizing `MergeParameterPowers`) merges the powers of one base anywhere on one side of the form; integer
powers, powers of powers, quotients and products raised to non-integer exponents keep their treatment. Families E to I constant (6–7
visits up to n = 512, `master` exponential), the #741 families unchanged; campaigns: 47 cases not stable instead of 50, 0 new, 0 cycle,
differential and effects identical. Open for the owner: R11 now reaches `0 ** z` factors, signed zero of `gen#2708`, the redundant
`PowerConversionMath`.

**Review of #742 (mission FLATTEN-POWER-REVIEW, 2026-12-17, §41.10).** R2: one merge per form (`RebuildMultiplicativeNormalForm`
never classifies again; the second pass rounded multiplicities beyond `2^53`). R4: residual occurrences join their group, the integer
part and the exponent constants are bounded by `2^53` (BigInteger oracles). R1: bounded, charged exponent walk with early stop of the
linear collection. C7: merge results reintegrated once (equal factors, pair rules). Decisions: D1 (`0 ** z` factor gives `0`) and D2
(`-0`) accepted, D3 both declarations kept (dispatch inventory pinned), D4 residue kept, D5 composite bases refused (residual domain
L-16c). R3 (class-level raised mark) kept and documented.

### Global factoring audit, mission AUDIT-FACTORING (2026-12-17)

Branch `audit/expression-global-factoring`, documentary PR (no production change); record `docs/expressions/GlobalFactoringAudit.md`,
consolidated statuses in `Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md` §11b. Reference `master` `2cdb1a70`: 47 cases not stable
after one call (same labels as the review of #742), three root causes: R1 the coefficient of a binary factoring left unfinished by K (25),
R2 `/ 1` of special-constant divisions (19), R3 raw admission of `x ** -1` against its prepared quotient (3); no value, effect, safety
or termination defect. The main example `2 * sin(x) + 2 * (1 + sin(x))` is a K-domain limit (prototype K: one call, campaigns unchanged);
prototype KM (small inert coefficients ordered and merged) gives 39 cases and one `extreme` differential seed (diff#3627); prototype S
(sums admitted as factors) regresses and shows that sums must become factors together with a directed composite-group recognition.
SIGN-QC is abandoned as a mission (convergence goals met, blockers fixed or obsolete); its L-11 and quotient-sign goals move to
CANONICAL-FORMS. Polynomial factoring studied (levels 1 to 7), none integrated.

Remaining axes and missions (each one PR, campaign-validated):

| Axis | Mission | Content |
|---|---|---|
| CORRECTNESS / FACTORING-COMPLETENESS | M1 CONVERGENCE | R2, R3, K rewritten as one bounded walk (L-19) admitting inert calls and small inert terms with an order-and-merge finishing, quotient numerators (L-17) |
| FACTORING-COMPLETENESS | M2 FACTORING-COMPLETENESS | atomic bases with multiplicities, sums as factors with directed composite-group recognition (H1, L-16c, L-14 residual), additive pair rules preselected, optional numeric GCD, then proof-based removal of the binary compensations |
| CANONICAL-FORMS | M3 CANONICAL-FORMS | analytical sign, one reconstruction rule (L-11, quotient signs) |
| POLYNOMIAL-FACTORING | M4 (optional) | exact degree 2 / 3 over integer coefficients, identities, substitution, after acceptance of the numeric differences |
| OPTIMIZATION-BACKLOG | — | `scfactneg`, L-23, L-22, L-18, L-5 to L-7 |

Owner decisions D-1 to D-6 (GlobalFactoringAudit.md §J): KM and its `extreme` seed, sums as factors (changes the proof of
SimplifierFlatten.md §13.5), numeric GCD, sign of lone products and quotients, polynomial levels, Horner nests.

### Convergence of the finishing, mission M1 — CONVERGENCE (2026-12-17)

Branch `fix/expression-simplifier-convergence`, base `master` `9c24820f`; record `docs/expressions/SimplifierFlatten.md` §42, statuses in
`Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md` §11b. R2: a declined finishing of a rebuilt division no longer keeps a divisor `1`
(`DivideWithZeroOrOne` on the built division; special constants still never netted). R3: the reciprocal `1 / d` prepared from
`d ** -1` is a monomial of phase A (`AdditiveTermFamily.Reciprocal`), merged into `c / d`, never factored. KM (D-1 decided): small inert
composite terms of a factored coefficient are ordered and merged by K (no common-factor search, sub-sum guard, never with reachable user
code); diff#3627 `float` moves from `same` to `extreme` (exact value), accepted narrowly. L-19: one iterative walk decides `added` and the K
admission, charged per visit, linear on shared spines; `HasAdditiveNegation` removed. Stability 47 → 17 not stable after one call, free and
bound (0 new, 0 cycle; the 19 R2, 3 R3 and 8 KM cases); the 17 left need a common factor of a coefficient (M2), L-17 (gen#3666) included.
Switches `UnitDivisorFinishingDisabled`, `ReciprocalMergeDisabled`, `CompositeCoefficientTermsDisabled` restore `master`.

### Completeness of the global factoring, mission M2 — FACTORING-COMPLETENESS (2026-12-22)

Branch `feature/expression-global-factoring-completeness`, base `master` `f3ec4f73`; record `docs/expressions/SimplifierFlatten.md` §43,
statuses in `Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md` §11b and `docs/expressions/GlobalFactoringAudit.md` §I. H: K searches the
common factors of the coefficients it builds (completion; pairs `c * (sum)` merged, in K and in the residue sums of its factoring). D: the
greatest common divisor of the integer-valued `double` coefficients of a whole factorable chain (never a part of a refused chain, never
a linear chain: owner decision). B: integer powers of inert runtime calls are multiplicities (`Sin(x)**2 + Sin(x)`). E/G: a sum factor
dispersed in a finished chain or a K coefficient is recognized (every grouping of `x`, `y`, `a*(x + y)`; `(x + y)*a - (x + y)`;
`a*x + a*y + x + y`), the KM sub-sum guard reduced to the sums E cannot gather. Stability 18 → 11 not stable after one call on the corpus with
the M2 families (0 new, 0 cycle, five policies), all behind the 32-node bound of the P3 extraction and the H completion, kept (R1: lifting
it makes `p3nested` superlinear). The guard of D runs only once an operation has offered a divisor (`scfactneg` back to `master`).
Second review (R7–R11, §43.8): constant terms of a residue sum in the divisor (R7), KM reduction checked through K (R8), completions
making a coefficient a numeric multiple of a sum kept for the root of the chain (R9: `m2coef` smaller than `master`, `p3grow` n = 8 back to
two calls), constant-call guard of H on the unshaped coefficients (R10), cost of E documented (R11). Open: L-14 residual and L-16c (mission
M2b, multiplicative completeness), powers of composite bases, the three larger results of `p3grow` n = 3, 4, 8 (a factored group not
redistributed, M3), the divisor on linear chains (a contract change). Switches `CoefficientCommonFactorsDisabled`, `CoefficientGcdDisabled`, `AtomicBaseMultiplicityDisabled`,
`CompositeGroupRecognitionDisabled`, `FactoringCompletenessDisabled` restore `master`.

Consolidation (branch `feature/expression-simplifier-consolidation`, base `79c946b9`, `docs/expressions/SimplifierFlatten.md` §44–§48):
M2b fixes L-14 (residual, inverse bases) and L-16c (composite power bases) and factors powers of small sums; M3 makes a negative leading
coefficient absorb a negation and cancels two signs across a constant denominator (L-11 partly, P2); Flatten C1 (divisor of linear chains) and
M4 (polynomial factoring D1–D9) are delivered opt-in, each with an arbitration for the owner (§46.2, §47); C2 (additive pair rules)
stays open with a design (§46.3). Switches `MultiplicativeCompletenessDisabled` and `CanonicalSignConventionDisabled` restore `master`.
