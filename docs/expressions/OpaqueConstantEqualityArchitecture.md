# Opaque constants: the architecture of comparisons (mission OCE)

Audit of the comparisons the expression engine makes between constants whose values it cannot compare by itself (opaque
constants), and of the architectures that would separate the public equality of `ExpressionComparer` from the equality the
simplifier needs for its algebraic decisions. This document is the record of the mission; `SimplifierFlatten.md` §30 summarizes
it. **No production code changes with this record**: the architectures were measured on an experimental branch, and every
change of contract below is a proposal awaiting the owner's decision.

## 1. Baseline and method

- `master` `8f028180d175f26c8681113b3f62ea2906de7795` (PR #732 merged), verified against `origin/master`; reference worktree
  `E:\wt\oce-base` (detached on that commit).
- Experimental branch `exp/oce-variants` (`7845ff8a`, worktree `E:\wt\oce-exp`): every architecture lives behind one switch,
  the `OCE_EQ_VARIANT` environment variable read once by `Utils.Expressions.OceAuditVariant`. Unset or `master`, the engine is
  `master` (171 of 171 user-call scenarios and every probe identical, allocations aside); an unknown value throws a `TypeInitializationException`,
  and the audit harness and the probes refuse a requested variant the engine does not have (exit code 2).
- Reproductions rebuilt for this mission (the DUAL probes lived in a deleted job directory), kept in
  `tests/OpaqueConstantEqualityProbes` with the comparison scripts and the campaign and mutation scripts:
  - `callprobe`, the 171 user-call scenarios of §29.14.2 (15 `Equals` behaviors × 8 chain shapes, the mixed chain, the P16
    negated addition and the public comparer), rebuilt from the recorded output format; on `master` its output is identical, line
    for line, to the record of PR #732 (`E:\projets\dual-audit\calls-final\master.txt`);
  - `advprobe`, the adversarial values of phase D (15 `Equals`/`GetHashCode` behaviors on distinct and shared values, inherited,
    typed-only and hidden equalities, a structure holding a user reference, boxed `int`, `decimal`, `DateTime`, `BigInteger`,
    strings, convertible values, a collectible type): simplification, user-call log, values, public equality and hash, a hash set,
    reflexivity on a structural copy;
  - `subprobe`, the substitutability matrix of phase E (207 cases: 7 access kinds × 9 shapes × 3 policies, two occurrences of one
    mutable object, a structure);
  - the S5 harness (`tests/ExpressionSimplifierAudit`), unchanged on `master`, with a variant check on the experimental branch.
- Outputs: `E:\projets\oce-audit` (campaigns `base`, `D1g`, `D2`, `D2g`, …; `calls`, `adv`, `mut`, `suites`).

## 2. The contracts as they are

### 2.1 Public guarantees

| Subject | Guarantee (documentation of `master`) |
|---|---|
| `ExpressionComparer.Equals` | Simplifies both operands (`ExpressionSimplifier` with the default options, outside any lambda scope), then compares them structurally; a non-numeric constant that is not known safe (`string`, `bool`, `char`, `Enum`) is compared with its own `Equals(object)`. Same instance or `null` decided by the fast path, without simplification. |
| `ExpressionComparer.GetHashCode` | Simplifies, then hashes structurally, mirroring `Equals`; calls the value's own `GetHashCode` under the same condition. Always validates its input. |
| Equality/hash coherence | "Equal objects have equal hash codes" for the comparer's own operations, *provided the user values' `Equals` and `GetHashCode` are coherent*. |
| `ExpressionSimplifier` symbolic contract (S3) | The result is symbolically equivalent over the identities' domain; since ETC R1b (C-06) no evaluation that is not proven inert is dropped, repeated, merged or moved. |
| User code during simplification | User code can run while simplifying (the `Equals`/`GetHashCode` of custom constants, through the comparer); its exceptions propagate; the P3, P9 and P15 caches keep the number and order of those calls exactly as an uncached comparison would. |

### 2.2 Invariants kept by the project (not public guarantees)

- **The historical user calls** (§29.14.2): the number, order, receiver and argument of the user `Equals` calls a simplification
  makes are kept by every rewrite mission unless a decision changes them; the P15/P16 tests and the 171 scenarios characterize
  them. Mission DUAL kept them with the user-code guard (option 1, §29.14.10).
- The canonical order never calls user code (opaque constants tie, `ExpressionCanonicalOrder.ConstantKey`).
- The additive grouping, the metadata keys (C3a), the factor tables (C3c, F3, the dual grouping) never call user code
  (`StructuralEqualsRaw`, `StructuralHashRaw`: reference identity of opaque values).
- A cache never changes the user calls (P3 round 6, P9, P15, P19d).

### 2.3 Historical decisions

- The rules decide algebraic identities with the public comparison (`SubstractionOfEqualsElements` and the other factor probes
  were written against `ExpressionComparer.Default`; P3 and P15 made that use cheaper without changing its policy).
- `IsKnownSafeConstantValue` is deliberately narrow (S4): a boxed primitive is not "known safe", so it is compared by its
  `Equals` in the public path (BCL code, not user code: `ExpressionUserCodeReach` already classifies it so) and by reference in
  the raw path.

### 2.4 The properties of each relation

| Property | Public equality | Rules (= public) | Raw grouping | Canonical order |
|---|---|---|---|---|
| Reflexive | on one instance (fast path); on copies only if the user `Equals` is | as public | yes (reference) | ties, total preorder |
| Symmetric | iff the user `Equals` is | as public | yes | — |
| Transitive | iff the user `Equals` is | as public | yes | yes |
| Stable | iff the user `Equals` is (stateful, count-dependent equalities change answers) | as public | yes | yes |
| Pure | no (user code, exceptions, re-entrance) | no | yes | yes |
| Total | no (exceptions propagate) | no | yes | yes |
| Equality/hash coherent | iff the user pair is | — (no hash) | yes | — |
| **Substitutable** | **no**: a user equality says nothing of the state the tree reads | **no** (§4) | yes (one object) | — |

A user equality that satisfies the .NET contract (reflexive, symmetric, transitive, stable, coherent hash) is still not a proof
that two values can replace each other in an evaluation: a business equality compares an identifier and ignores the rest of the
state. A deterministic comparison is not that proof either.

## 3. Map of the comparisons (phase B)

Domains: **P** public, **A** algebraic decision, **G** grouping, **M** strict memo identity, **O** canonical order, **D**
diagnostic. Policy: **user** (the value's `Equals`/`GetHashCode`), **ref** (reference identity, `RuntimeHelpers.GetHashCode`),
**none** (opaque values tie or are never compared).

| Caller | Domain | Constant policy | Operands | Lexical context | Effects gate | User code possible | Caches | A wrong `true` | A conservative `false` |
|---|---|---|---|---|---|---|---|---|---|
| `ExpressionComparer.Equals` / `ExpressionUtils.Equals` | P | user | simplified by the comparer's own instance (default options, no scope) | fresh, outside any lambda | — | `Equals`, conversions, reflection, re-entrance | P9 memo (session, not retained) | wrong public answer, wrong dictionary key | a missed equality |
| `ExpressionComparer.GetHashCode` | P | user | simplified | fresh | — | `GetHashCode`, re-entrance | — | — | — |
| `FactorEqualityProbe` (`AdditionOfEqualsElements`, `SubstractionOfEqualsElements`, the final cancellation) | **A** | user (via `StructuralEqualsAfterSimplification`) | simplified by the comparer (`SimplifyForComparison`), possibly reused | the comparer's: no scope | `AllowsRules` on the node | `Equals`, conversions | P3 per-probe list (statically cacheable only), P15 observed reuse, P9/P19d memo | **wrong algebra** (§4): merge, cancellation, factoring of non-substitutable reads | a missed merge |
| `EqualsKeepingSimplifiedForms` (`AdditionWithNegate`) | **A** | user | simplified; forms reused when inert arithmetic | the comparer's | idem | idem | P9/P19d; reuse of forms (P16) | `t + (-t) -> 0` wrongly | none |
| `MultiplicationOfEqualsElements` (power bases) | **A** | user (`EqualsWithinOperation`) | simplified | the comparer's | idem | idem | P9/P19d | `a * b -> a ** 2` wrongly | a missed power |
| `AdditionOfCos2andSin2Number`, `TryMatchTrigonometricPair` (INumber) | **A** | user (`EqualsWithinOperation`) | simplified | the comparer's | idem | idem | P9/P19d | `sin²a + cos²b -> 1` wrongly | a missed identity |
| `GroupEquals` / `AdditiveGroupingEqualityComparer` | G | ref | raw (already final) | sibling sub-trees, free parameters by reference | pinned terms split first | none (`StructuralHashRaw`) | C3a metadata hashes | merged groups (cancellation) of two objects: impossible with ref | none |
| `DualGroupingEqualityComparer`, `FactorEqualityComparer` (C3c), F3 tables, `HaveSameFactors`, `TryFindCommonFactor`, `GroupByFactors` (term analysis) | G | ref | raw | idem | idem | none | C3a | idem | idem |
| `BinaryFinishing` small-tree test | G | ref | raw | idem | — | none | — | — | — |
| Observed memo keys (P15), comparison memo keys (P9) | **M** | ref (P15), numeric-only (P9) | raw keys, strict structural equality | parameters by reference, no lambda | — | none | themselves | reuse of a foreign form | a miss |
| `ExpressionCanonicalOrder` | O | none (opaque ties) | raw | scope keys | — | none | C3a keys | — | — |
| `ExpressionTraceCycleAnalyzer` | D | ref | raw | — | — | none | — | a cycle reported wrongly | a cycle missed |
| `ExpressionOptimiser` | — | does not use the comparer (reference and type tests only) | | | | | | | |

**Ambiguous callers.** The four algebraic sites use the *public* relation, documented as a correctness primitive, for a decision
that needs *substitutability*; the public relation never promised it. The factor probe's documentation even calls its contract
"the public `ExpressionComparer` contract" — the responsibility is ambiguous by construction. Every other site already uses
reference identity.

**The other paths to user code** (unchanged by any architecture of constant equality): the conversions of a numeric-like value
(`ConstantNumeric` matching: `NumberUtils.IsNumeric`, `Convert.ToDouble`), the equality of reflection objects that are not runtime
objects (`object.Equals(x.Method, y.Method)`, the members of bindings, `x.Type != y.Type`), the members of an extension node or of
an unknown node class (never read since ETC R4), the hooks of a derived simplifier, a tracer (`ToString` of values when formatting;
a tracer cannot open an operation).

## 4. The substitutability defect (phases E, R)

**Confirmed on `master`, under every policy.** Two `Measurement` objects equal by `Id`, with different `Value`:

```csharp
var m1 = Expression.Constant(new Measurement(1, 1.0));
var m2 = Expression.Constant(new Measurement(1, 2.0));
var source = Expression.Subtract(Expression.Field(m1, "Value"), Expression.Field(m2, "Value"));
new ExpressionSimplifier().Simplify(source);   // "0", the source evaluates to -1
```

A field read of a non-null constant receiver is inert for the effect analysis (a read-only field has no effect, a mutable one
only reads state), so the rules run and decide `m1.Value == m2.Value` with the public equality, which compares the receivers with
the business `Equals`. Over the 207 cases of `subprobe`, 42 are wrong on `master` (14 shapes × 3 policies: default, trusted
declarations, permissive):

| Access | Wrong shapes |
|---|---|
| read-only field, mutable field | difference (`0`), sum (`2 * a`), product (`a ** 2`), factoring (`2 * (x * a)`), subtracted factoring (`0`), `sin a - sin b` (`0`) |
| field of a structure equal by `Id` (inherited `ValueType` boxing, the override decides) | difference, factoring |

Not reached, under every policy: property getters (declared deterministic or not), deterministic methods (instance or static),
custom conversions (all user code for the effect analysis, so the node's rules do not run), quotients and power quotients (no
rule merges `a / b` of distinct reads), and the cancellation inside a sum (`(x + a) - b`): the additive grouping compares by
reference. Two reads of **one** object with a side effect between them keep their evaluations (`SplitPinnedTerms`); two reads of
one object with nothing between them merge, which is correct.

`ExpressionOpaqueConstantEqualityAuditTests.BusinessEquality_FieldReads_AreConflated_KnownDefect` pins the 14 shapes as they are
(text and wrong value); `BusinessEquality_OtherShapes_KeepTheirValues` pins the 162 shapes that must keep their values under any
architecture. The defect is pre-existing (it predates DUAL, NAN and F3): it is the consequence of using the public relation as an
algebraic one, not of a recent rewrite.

## 5. Adversarial values (phase D)

On `master` (`advprobe`), every scenario keeps the value of the source when the simplification ends; what changes with the
behavior is the call log, the exceptions and the trees. Notable observations:

- A simplification never calls `GetHashCode` of a constant (0 hash calls over all scenarios); the public hash does, and its
  exception propagates (`ExpressionOpaqueConstantEqualitySecurityTests`).
- A non-reflexive equality makes the public comparer non-reflexive on a structural copy, and a `HashSet<Expression>` keeps both
  (`PublicComparer_NonReflexiveUserEquality_IsNotReflexiveOnCopies`); a receiver-dependent equality merges whole chains into the
  term of the "universal" receiver (`receiver`: `-(10 * T(d0))`), an asymmetric one into the smallest identifier.
- Typed equality only (`IEquatable<T>`), an equality hidden by `new`: the comparer calls `object.Equals`, i.e. reference identity;
  no user code runs.
- Inherited equality and a structure holding a user reference: the override (and `ValueType.Equals`, which calls the field's
  `Equals`) run, as user code, and are classified so by `ExpressionUserCodeReach`.
- Boxed `int`, `decimal`, `DateTime`, `BigInteger` in fresh boxes: compared with their BCL `Equals`, merged by value.
- A collectible type overriding `Equals` is classified without being kept alive by the engine (the probe itself holds its
  instances, so its own collection test is inconclusive; the `ConditionalWeakTable` of `ExpressionUserCodeReach` is covered by the
  Security tests of mission DUAL).

## 6. The architectures (phases F to J)

All are built on the existing structural engine: no second implementation of the comparer.

### 6.1 The existing mechanism: `safeConstantsOnly`

`ConstantsEqual(x, y, safeConstantsOnly)` and `HashConstant` already implement the policy an algebraic decision needs: native
numeric constants by the exact numeric model, `null`, the known-safe values by value, every other value by reference
(`RuntimeHelpers.GetHashCode`). `ParameterBindingContext`/`ParameterScopeStack` carry the flag through the whole structural walk
(lambdas, blocks, catch variables, labels, scopes). The algebraic sites therefore need **the same walk with the flag set, on the
simplified operands** — not `StructuralEqualsRaw` on raw operands, which would lose the symbolic equivalences the simplification
of the operands provides. A boolean suffices for the experiments; an internal enumeration (public-legacy, algebraic,
strict-memo) is the better shape for an integration, because the strict memo identity is a different relation (oriented, no
commutative fallback, primitive constants by exact bits; §8) and must not be folded into the boolean.

### 6.2 A — memorization of the user answers

One answer per ordered pair of value references (`(receiver, argument)`, keys by reference, never by the user's methods, `(a, b)`
and `(b, a)` distinct), stored for the lifetime of one public operation (a re-entrant public call has its own memo), bounded to
65,536 entries, an exception never stored. 171 scenarios: 32 identical, 139 call logs changed (123 fewer calls, none more), 50
exceptions changed (a throwing call that is never repeated no longer throws), 1 tree changed; 69,045 user calls → 760 (5,398
answers served by the memo). Substitutability: unchanged (42 wrong of 207): the memo makes the defect cheaper, not correct.
Campaigns: every anomaly set identical to `master` (the throwing `Equals` still propagates on its first call), 0 first result
changed. Complexity: the work of `z` is exactly that of `master` (1,112,689 visits at 16 terms, 17,823,609 at 20), since `z`
makes no user call and the guard is kept; the memo removes repeated calls, not the repeated simplifications: on `o` the user
calls fall from 195,313 to 8 at 10 terms, but the work stays exponential (49,017 visits at 10 terms, 3,240,141 at 16). It changes the
user-call contract like B does, without its benefits. **Rejected as an architecture**; kept
as a point of comparison.

### 6.3 B — algebraic reference equality (variant `D2`)

The four algebraic sites compare with `safeConstantsOnly` set on the simplified operands; the comparer's own simplification uses
the same rules, hence the same policy; the public final comparison keeps the user `Equals`. In a simplification, no rule calls
user `Equals` any more: 0 user calls in the 156 simplification scenarios (43,343 on `master`). Every value is kept. Substitutability:
0 wrong of 207.

**Refinement `p`.** Reference identity loses legitimate merges of BCL values in distinct boxes (`(object)5` twice: `master` merges
to `93 * T(5)`, B keeps three terms). Treating boxed integral primitives and `decimal` as known-safe values restores them (their
`Equals` is BCL code, value-substitutable for integers; `decimal` scale is not observable through arithmetic value). Floating
values are left out on purpose (`0.0.Equals(-0.0)` is `true`, and the two are not substitutable under division). `DateTime`,
`BigInteger` and any other BCL value type stay by reference: a missed merge, never a wrong one (§6.4 would admit them).

### 6.4 C — explicitly approved equality (design study)

Admitting a value equality into algebraic decisions requires a declaration that the equality is a **substitutability**: two
values it equates give the same result for every member the tree may read, at any time of the operation. That is stronger than
`[Deterministic]` (which speaks of a method's outcome on equal inputs, and leaves "equal" to the user) and stronger than the .NET
equality contract. The declaration must also promise reflexivity, symmetry, transitivity, stability within an operation, purity
(no side effect, no state read), absence of exceptions, a coherent hash. Options:

| Shape | For | Against |
|---|---|---|
| Marker interface on the value type | discoverable, per type | not for third-party or BCL types; a public API |
| Attribute on the type | no interface pollution | idem; read by reflection (`IsDefined`, never instantiated) |
| Policy per type in `ExpressionSimplifierOptions` (a set of approved types) | works for third-party types; explicit per instance | a public option; the comparer (fixed default options) does not see it |
| External equality provider (`IEqualityComparer<object>`) | most expressive | arbitrary user code in every decision: reintroduces exceptions, re-entrance and the guard |
| Registry configured once | global state | forbidden (no global mutable state) |

Interaction with `ExpressionTrustPolicy`: an approved equality is a declaration, so it should count only under
`TrustDeclarations`, exactly as `[Deterministic]`; under `Verified` the engine keeps reference identity. An approved equality is
still user code (it runs), so the dual guard must keep treating such values as user code, unless the declaration also promises
purity and the engine accepts not to preserve its calls. The name `AssumePureConstantEquality` is not retained: it describes a
purity assumption, not substitutability. **Recommendation:** no public API now; define the contract above first, and introduce it
only if a user needs value merges of non-BCL objects. A per-instance option listing approved types is the least invasive shape.

### 6.5 D — separated domains

| Variant | Rules in a simplification | Rules in a public comparison | Public final comparison and hash |
|---|---|---|---|
| D1 | algebraic (ref) | historical (user) | historical (user) |
| D2 (= B) | algebraic | algebraic | historical |
| D3 | algebraic | algebraic | ref (public contract changed) |
| D4 | an explicit public policy, the historical behavior by default (a new public option or comparer instance); D1 or D2 inside | | |

The policy is a property of the **public operation** (set when `ExpressionResourceBudget.Run` opens it, restored when it ends):
the owner's type decides (a simplifier instance → algebraic; the comparer → per variant). A public call made from user code
opens its own operation and gets its own policy; an internal comparison joins the running operation and keeps its policy. No
global mutable state, no thread-static switch, no second comparer: the policy travels in the session scope next to the budgets
and the user-code decision, already restored in `finally` after an exception or a refusal.

Measured consequences on the public comparer (`subprobe`, `advprobe`, 171 scenarios):

- **D1** keeps the public comparer exactly: the 15 public-comparer scenarios are identical to `master` but one (a re-entrant
  simplification started from a user `Equals` is a simplification, so it runs the algebraic policy: 12,508 → 3,127 calls), and
  `Equals(m1.Value - m2.Value, 0)` is still `true`. The public comparer keeps its exponential user calls (`o`, `r` in a comparison).
- **D2** keeps the final public relation but not its congruence with simplification: `Equals(m1.Value, m2.Value)` is `true` (the
  business equality, as on `master`), but `Equals(m1.Value - m2.Value, 0)` becomes `false` (`master`: `true`). For a well-behaved
  user equality (reference, value, inherited, structure, hash inconsistent or unstable) every public answer is unchanged; the calls
  drop (public comparer, 7 terms: 3,127 → 1). For an ill-behaved one, answers change: `receiver` (`true` → `false`), `mutable
  shared` (`false` → `true`), and reflexivity on copies is lost for `receiver` (a hash set keeps two entries), because `master`'s
  simplification had merged the chain into the "universal" receiver.
- **D3** changes the public relation itself: two `Measurement` objects equal by `Id` are no longer equal expressions
  (`Equals(Constant(m1), Constant(m2))`: `true` → `false`), hashing by identity. A breaking change for any caller that relies on
  value constants in dictionaries of expressions.

Equality/hash coherence holds in every variant for one comparer instance (same simplification policy in `Equals` and
`GetHashCode`, same constant policy in the final comparison and the hash; `OceVariantContractTests.PublicEqualityAndHash_AreConsistent`).

## 7. Results

### 7.1 User calls (the 171 scenarios of #732)

| Engine | Identical | Call log changed (fewer / more) | Exception changed | Re-entrant results changed | Tree changed | Value changed | User `Equals` calls (simplify / public) |
|---|---:|---:|---:|---:|---:|---:|---|
| `master` | 171 | 0 | 0 | 0 | 0 | 0 | 43,343 / 25,702 |
| A | 32 | 139 (123 / 0) | 50 | 27 | 1 | 0 | 606 / 154 |
| D1g, D1gp | 14 | 157 (157 / 0) | 60 | 24 | 88 | 0 | 0 / 16,321 |
| D2 (guard kept) | 0 | 171 (170 / 0) | 67 | 27 | 36 | 1 (public) | 0 / 21 |
| D2g, D2gp, D2g0, D2gw | 0 | 171 (170 / 0) | 67 | 27 | 89 | 1 (public) | 0 / 21 |
| D3g, D3gp | 0 | 171 (171 / 0) | 67 | 27 | 90 | 2 (public) | 0 / 0 |

"Value changed" counts only produced values; every simplified tree keeps the value of its source in every variant. The changed
public values are the ill-behaved equalities of §6.5. No variant makes more user calls than `master` in any scenario.
Exceptions change because the calls that threw are no longer made (a simplification no longer runs the user `Equals`).

### 7.2 S5 campaigns

`terminate`, `inventory`, `converge`, `canon`, `comparer`, `diff`, `effects`, `s3`, `stability` (free and bound, 4,000 seeds and
4,000 nested cases), `signs`, on `master` (`E:\projets\oce-audit\base`) and on D1g, D2, D2g; the four `NaN` configurations
(`Mathematical`, `Mathematical` + trusted declarations, `Aggressive`, permissive policy) on `master` and D2g:

| Campaign | D1g, D2, D2g against `master` |
|---|---|
| `terminate`, `inventory`, `comparer`, `signs` | 0 anomaly, as `master` |
| `converge` (54), `canon` (7), `diff` (1), `s3` (1), `stability` free (145) and bound (91) | identical anomaly sets |
| `effects` | `master` 1, variants 2: the harness's expectation "throwing `Equals` propagates" (a simplification no longer calls it): the contract change of option 2, not a regression |
| First results (`converge`, 70,785 cases) | D2: 0 changed; D1g, D2g: 15 changed, all in `e`, `o`, `z` at sizes 2–8, each the dual form (`(-3 * x1)` for `(0 - (3 * x1))`), i.e. the result the convention gives without the guard |
| Categories, multi-pass cases, cycles | 0 changed |
| `NaN` configurations and permissive policy (D2g) | the same pattern under each: identical anomaly sets but the `effects` expectation, 15 first results in `e`, `o`, `z`, no category changed (the permissive policy keeps its 20 `comparer` and 46 `diff` anomalies of `master`) |
| Complexity (§7.3) | 305 common points: 279 identical, 26 lower (`e`, `o`, `r`, `z`), 0 higher |
| DAG probes | 41 common points identical; the others are points the watchdog stopped on one side only (`mdag16`, `mdagtree16` finished by D1g only; `mdaglong8`, `mdagq16` by `master` only), as in §29.10 |

The recommended variant D1gp (D1g with boxed integral primitives and `decimal` by value) was replayed on the same campaigns: the
same anomaly sets as D1g, 0 first result different from D1g over the 70,785 cases, identical family counters (`z`, `o`, `r`,
`dualfactored` at 8, 16, 32 terms); the corpora hold no boxed primitive in an `object` constant, so `p` only shows in `advprobe`.

gen#402, nested#3713, gen#643, gen#983, gen#3391 and the ten placements of §25.12 keep their results (no first result outside
`e`, `o`, `z` changed); the K/N/F, F2/F3 and `NaN` corrections and the #732 cancellations are untouched (their families and
campaigns are identical).

### 7.3 Complexity of the families

Complexity campaign (`run-audit.ps1 -Campaigns complexity -Unlimited`, 35 families × 9 sizes, one process per point, the
historical watchdog), `master` against D1g: 305 common points, **279 identical, 26 lower, 0 higher, no outcome changed**; `master`
could not finish 10 points within the watchdog (`z20`, `e20`, `o12`–`o20`, `r16`–`r20`), D1g finishes all 315. The lower points
are exactly the families `e`, `o`, `r`, `z`. (The mission brief also names families `a` and `c`: the harness has no family of
those names; the campaign covers every complexity family it defines.)

| Family | n | `master`: visits / comparer simplifications / user calls | D1g |
|---|---:|---|---|
| `z` (one opaque head, never compared) | 16 | 1,112,689 / 785,104 / 0 | 3,110 / 3,646 / 0 |
| | 18 | 4,454,665 / 3,144,056 / 0 | 4,365 / 5,254 / 0 |
| | 20 | not finished | 5,920 / 7,278 / 0 |
| `e` (two opaque terms) | 16 | 1,112,975 / 785,151 / 3 | 3,184 / 3,648 / 0 |
| | 18 | 4,454,983 / 3,144,107 / 3 | 4,447 / 5,256 / 0 |
| `o` (every term opaque) | 8 | 363,377 / 150,406 / 7,813 | 748 / 422 / 0 |
| | 10 | 9,082,143 / 3,759,786 / 195,313 | 1,395 / 848 / 0 |
| | 20 | not finished | 10,650 / 7,298 / 0 |
| `r` (opaque, compared) | 12 | 1,122,036 / 679,060 / 59,049 | 2,349 / 1,498 / 0 |
| | 14 | 10,097,496 / 6,111,568 / 531,441 | 3,690 / 2,420 / 0 |
| | 20 | not finished | 10,633 / 7,298 / 0 |
| `k` (the safe control of `z`) | 16 | 3,110 / 3,646 / 0 | 3,110 / 3,646 / 0 |

**The classes change.** On `master`, `z`, `e` (×4 per two terms, ≈ 4^(n/2)), `o` (×25 per two terms; user calls 13, 313, 7,813,
195,313) and `r` (×9 per two terms; user calls 3^(n−2)) are exponential. Under D1g the four families grow like the
safe chains (visits roughly n²: `z` 3,110 → 23,342 from 16 to 32 terms, `o` 5,488 → 43,448), and **`z` costs exactly its safe
control `k` at every size**: the P15 parity "an uncompared opaque term costs its known-safe control", lost by the guard (§29.14.2),
holds again. This is a change of complexity class, not of constant factor. The user calls of `o` and `r` disappear because the
comparisons no longer call the user `Equals` (contract option 2); the work disappears because the dual convention applies again
(the subtracted chains no longer take the 3^(n−2) structure of `SubstractionOfEqualsElements`, §29.14.2). The guard alone explains
`z`: D2, which changes the comparisons but keeps the historical guard, measures exactly the counters of `master` on `z` (1,112,689
visits at 16 terms, 17,823,609 at 20) with 0 user call, and keeps `o` exponential without any user call (32,435 visits at 10 terms,
2,159,267 at 16, ×4 per two terms): removing the calls is not enough, the guard must stop depending on opaque values.

Families (`measure`, sizes 4, 6, 8, 10, 12, 16, 20, 24, 32, `--unlimited`, per-point watchdog 60 s; 16 families). D1g and D2g
measure **identical work counters on all 126 points** (visits, comparer simplifications, user calls, rule applications, output
size; median allocation ratio 1.00): the two differ only inside a public comparison. At 32 terms (D1g):

| Family | visits | comparer simplifications | user calls | KB per operation |
|---|---:|---:|---:|---:|
| `z` | 23,342 | 30,846 | 0 | 65,696 |
| `e` | 23,480 | 30,848 | 0 | 65,642 |
| `o` | 43,448 | 30,878 | 0 | 73,021 |
| `r` | 43,419 | 30,878 | 0 | 61,424 |
| `k` (control) | 23,342 | 30,846 | 0 | 66,214 |
| `dualfactored` | 27,057 | 8,680 | 0 | 30,255 |
| `dualquot` | 32,391 | 30,816 | 0 | 67,437 |
| `p`, `B`, `n`, `dualsubpos`, `nanabs`, `nanpow`, `dagfactor` | linear (129–540) | | 0 | |

The families without opaque value (`k`, `p`, `B`, `n`, `dual*`, `nan*`, `dagfactor`) have the counters of `master` (complexity
campaign above; `dualfactored` 837 / 4,585 / 27,057 visits at 8 / 16 / 32 terms, as in §29.14.3). On `master` and on D2 the
`profile` of `z20` did not end within an hour despite its 60 s watchdog and was stopped (`E:\projets\oce-audit\profile-killed.txt`):
the exponential sizes were not pushed further, as the mission requires.

Allocations follow the visits (`z16`: 994,532 KB per operation on `master`, 6,013 KB under D1g). Times were not used: the
workstation ran up to five campaigns at once, so every time is inconclusive; the work counters and allocations are deterministic.

### 7.4 Existing tests under the variants

The full suites, run with the experimental engine (the historical assertions unchanged):

| Suite | D1gp | D2gp |
|---|---|---|
| Unit (15,379) | 55 failed | 57 failed: the 55, and two pins of the public comparer's own calls (`PublicComparer_OnRebuiltOpaqueChains_KeepsBaselineCalls`, `ComparerExceptionOrder_IsPreservedInSession`) |
| Security (529) | 5 failed | the same 5 |

Every failure is a characterization of the user calls a simplification makes, or a scenario that uses such a call as its trigger:
the call sequences pinned by P15/P16 and DUAL (`UserCalls_AreThoseOfTheHistoricalEngine`, `AllOpaqueChains_KeepUserCallCountAndOrder`,
`OpaqueNegatedAddition_*`, `StatefulEquals_*`, `ThrowingEquals_*`), the memo tests whose user code runs inside a simplification
(`ActivatedSession_*`, `RetainedMemo_*`, `IndependentPublicCall_FromUserCode_*`), the guard tests (`UserCodeGuard_*`: the canonical
form no longer depends on an opaque value), and five Security tests whose nested public call or refused operation is started from a
user `Equals` during a simplification (`NestedPublicEquals_*`, `UserCodeDecision_IsRestoredAfterRefusal`, `*_IsIsolatedPerThread*`):
their invariants (budgets, isolation, restoration) are unchanged, but their trigger no longer fires; an integration must start
them from the public comparer or from a derived simplifier's hook. No test of values, forms of plain trees, effects, `NaN`,
factoring or resources fails.

**This branch** (documentation and the tests of this mission, no production change), Release and Debug: Unit 15,390 passed
(1 pre-existing ignore), Security 528 passed (3 pre-existing platform ignores), Functional 383 passed; both harnesses build.

### 7.5 Mutations

Run on the experimental branch (`mutations.ps1`, a separate worktree, every mutation restored by `git checkout`), each against the
contract tests of the variant (`OceVariantContractTests`, six tests) and the comparer, memo, dual, opaque, effect and equivariance
classes (Unit, 277 cases) and the expression Security tests (260 cases), counting only the failures beyond the variant's own
baseline (the historical call pins of §7.4):

| Mutation | Variant | Unit | Security |
|---|---|---:|---:|
| M01 a rule's comparison calls the user `Equals` again | D2gp | 3 | 0 |
| M02 the public hash calls the user `GetHashCode` (D3) | D3gp | 0 | 0 |
| M03 a business equality is a proof (every value "known safe") | D2gp | 9 | 2 |
| M04 two free parameters of the same name are one | D2gp | 2 | 0 |
| M05 a public comparison does not detach the caller's memo | D1gp | 0 | 0 |
| M07 the observed memo ignores the user calls | D1gp | 1 | 0 |
| M08 the guard removed in algebraic operations | D2gp | 3 | 0 |
| M09 the narrowed walk ignores extension nodes | D2gp | 1 | 0 |
| M10 getters assumed inert (effect protection removed) | D2gp | 2 | 6 |
| M12 a re-entrant public call inherits the algebraic policy | D1gp | 1 | 0 |
| M13 the public hash by reference while the equality is by value | D2gp | 2 | 1 |
| M14 the conversion category ignored by the narrowed guard | D2gp | 2 | 0 |

Ten of twelve are detected. M02 is equivalent for coherence (an equality by reference implies the same object, hence the same
user hash): only a count of the hash calls would see it, a test to add with D3 if D3 were chosen. M05 is masked: the scenario of
`ReentrantPublicComparison_DoesNotInheritTheAlgebraicPolicy` never places in the memo an algebraic form of the operand the public
comparison then simplifies; the integration must add a test that simplifies one operand in a simplification and compares it from a
hook (the memo of the enclosing operation must not serve the public comparison). The mutation of a memo reused after an exception
(A only) and of a result reused after a change of scope (unchanged code, covered by the P9/P15/P19d mutations of their missions)
were not repeated.

## 8. Caches (phase M)

| Cache | Key | Lifetime | Policy it depends on | Admission today | Under an algebraic policy |
|---|---|---|---|---|---|
| P3 factor cache (`FactorEqualityProbe`, a list of at most four operands) | operand reference | one rule invocation | the operation's (every comparison of one probe runs in one operation) | statically cacheable operands only (`MightInvokeUserCodeWhenSimplified`: an opaque constant excludes the operand) | the exclusion is stale for comparisons; conversions still need it. Variant `w` admits opaque constants that cannot convert. |
| P15 observed reuse (inside the probe) | operand reference + strict observed key | one rule invocation | idem | kept when `UserCodeInvocationCount` did not move and the key is eligible (numeric-like values excluded: conversions) | the counter never moves for constants, so every eligible operand is kept: the observed reuse already widens itself without any change |
| P9 comparison memo / P19d retention | strict key, numeric constants only (`IsMemoizableNumericType`) | the comparison session; retained per `Transform` frame (one public simplification) | the operation's: a public comparison detaches the caller's memo (`DetachComparisonMemo`), a public simplification opens a new one | trees without opaque constants | unchanged; since every public operation has its own memo and one policy, results of two policies are never mixed (the D1 re-entrant case: the comparer's memo is detached, the nested simplification gets a new one) |
| Observed comparison memo (P15, session level) | strict structural key: oriented, no commutative fallback, parameters and opaque values by reference, primitive constants by exact bits | as P9 | idem | stored only when the counter did not move | idem; more entries stored, all keyed strictly |
| C3a metadata table | node reference → raw hash, canonical key, simplified flag | one public operation (reset at `Enter`, every nested operation included) | none (raw relations) | always | unchanged |
| `ExpressionUserCodeReach` type decisions | runtime type (weak) | process | the meaning of "user code" | one answer: comparison, hash or conversion | an integration with a narrowed guard needs two answers per type (comparison, conversion): a small flags value instead of a `bool` |
| `UserCodeInvocationCount` | — | thread | counts the comparer's calls into values | — | stays the proof the observed memo relies on; no longer moves during a simplification |

**The raw relation is not a strict memo identity.** `StructuralEqualsRaw` (checked on `master`) equates `p + q` and `q + p`
(commutative fallback), `-0.0` and `0.0`, `1` (`int`) and `1.0` (`double`) through the exact numeric model, `NaN` and `NaN`, and
alpha-equivalent lambdas. A cache keyed by it could return the form of another tree (another order of evaluation, another signed
zero, another type). The memos must keep their strict keys; an algebraic policy changes nothing there. No variant introduces a
global cache, and no cache stores results of two policies: the policy is fixed for a public operation, and every cache that
outlives a comparison lives in one operation.

## 9. The guard of the dual convention (phase P)

The guard (`ExpressionResourceBudget.UserCodeReachable`, `UserCodeDecision`, `ExpressionUserCodeReach`) suspends every mechanism
of the dual convention in an operation that may run user code, so that the historical canonicalization, hence the historical
comparisons and user calls, are kept. It covers four paths: the `Equals`/`GetHashCode` of constants, the conversions of
numeric-like values, foreign reflection objects, extension and unknown nodes.

Under an algebraic policy the first path disappears from **simplifications** (no rule calls a user `Equals`; the public hash is
not used by a simplification), but not from a **public comparison** whose final comparison keeps the user equality (D1, D2), nor
the three other paths. Four options were measured:

| Option | Variant | Guard | 171 scenarios | Families `e`, `o`, `z` |
|---|---|---|---|---|
| 1. Historical | `D2` | as `master` | calls as D2g (no user call in a simplification), trees of the historical canonicalization (36 changed: merges a user equality decided) | `master` costs (`z16` 1,112,689 visits) |
| 2. Limited to the remaining categories | `D2g`, `D1g` | conversions, foreign reflection, extension nodes; opaque values with object-like equality no longer count | 0 user call in a simplification; the dual form | polynomial: `z16` 3,110 visits (its control `k`), `o32` 43,448, `r32` 43,419 |
| 3. Off only in algebraic decisions proven safe | — | equivalent to 2 here: every remaining category is a category the convention itself must not touch | | |
| 4. Removed in algebraic operations | `D2g0` | none | identical to D2g on the 171 scenarios (none holds a conversion or an extension) | identical to option 2 (`z`, `o`, `r` at 8, 16, 32 terms): removing the rest of the guard gains nothing |

Option 4 is not admissible: an extension node or a convertible value would reach the user code of its own path while the
convention rewrites around it; `OceVariantContractTests.Guard_StillCoversTheRemainingUserCode` fails under it (mutation M08,
§7.5). Option 2 removes the dependence of the canonical form on the presence of an opaque constant never compared (`z`), and on
the presence of any opaque value with an object-like or overridden equality. In D1 a public comparison keeps the full guard, since its
own simplification is historical and calls the user `Equals` (D1 keeps the historical engine in the comparer on purpose); in D2 its
simplification is algebraic, so the narrowed guard applies there too (as measured).

## 10. Security (phase Q)

- **Reflection.** `safeConstantsOnly` protects the equality of values only. The structural walk still compares `Method`,
  `Member`, `Constructor`, `Indexer`, `AddMethod`, switch comparison methods and `Type` objects with their own equality; for a
  runtime reflection object that is the runtime's, for a foreign one (a subclass of `MethodInfo`, a `TypeDelegator`, a builder)
  it is user code. Today the effect analysis (A-10) and `ExpressionUserCodeReach` classify foreign objects before reading members
  that depend on them, and the effect gate keeps the nodes that carry them from being rewritten. An algebraic policy must not
  treat the reference identity of a hostile reflection object as a proof that two operations are the same: the recommendation is
  to **refuse** (compare unequal) a pair of nodes whose metadata is not a runtime reflection object in the algebraic relation,
  rather than to compare it by reference, and to keep the public relation unchanged. This is not measured by the variants (no
  rule reaches such nodes: they are not inert), it is a rule for the integration.
- **Conversions.** `NumberUtils.IsNumeric` reads interfaces only; `Convert.ToDouble` of an `IConvertible` value is user code
  (`ConstantNumeric` matching). Unchanged by every architecture; covered by the narrowed guard.
- **Extensions and unknown nodes** are never read (ETC R4); unchanged.
- **Hash.** A simplification never calls a value's `GetHashCode` on `master` (Security test of this mission); the public hash
  propagates a hostile hash's exception; D3 removes the user hash from the public hash too.
- **Exceptions.** On `master` a throwing user `Equals` reached by a rule propagates out of `Simplify` and leaves no operation open
  (Security test of this mission). Under an algebraic policy a simplification no longer calls it, so no exception propagates
  from it: a change of observable behavior (§11, contract option 2), not a weakening of a guarantee (no exception is swallowed: the
  call is not made).
- **Re-entrance and threads.** The policy is part of the per-thread session and of the scope restored at `Exit`; a public call
  from user code opens its own operation (its own policy, memo, user-code decision); `ReentrantPublicComparison_DoesNotInheritTheAlgebraicPolicy`
  checks it through a derived simplifier's hook (mutation M12). Budgets are unchanged: the algebraic relation does strictly less
  work per comparison (no user call, the same structural walk).
- **Tracing.** A tracer formats values with their `ToString`, user code outside the engine's operation; unchanged.
- **A-10 and ETC** guarantees are untouched by every variant (no change to the effect analysis, the provenance checks, the
  opacity rules or the budgets).

## 11. Decision matrix and contract options (phase Y)

### 11.1 Matrix

Ratings relative to `master`: ++ much better, + better, = same, − worse, −− much worse.

| Criterion | `master` (guard) | A memo | B = D2 | C approved | D1 | D3 |
|---|---|---|---|---|---|---|
| Algebraic correctness (substitutability) | −− (42/207 wrong) | −− (42/207) | ++ (0/207) | depends on the declaration (a business equality declared "approved" is wrong again) | ++ in simplifications; the public comparer keeps `Equals(m1.V - m2.V, 0) = true` | ++ |
| Public compatibility (answers of `ExpressionComparer`) | = | = for well-behaved equalities; calls fewer | = for well-behaved equalities; congruence with simplification lost; ill-behaved equalities change | = | = (but a public simplification started from user code is algebraic) | −− (value equality of constants gone) |
| User calls compatibility | = | −− (contract changed, defect kept) | −− (none in a simplification) | − | −− in simplifications, = in public comparisons | −− (none anywhere) |
| Convergence, canonicity | = | = | = (0 category changed; dual form on e/o/z) | = | = | = |
| Complexity (e, o, r, z) | exponential | exponential (`o16` 3,240,141 visits for 14 user calls) | polynomial with `g` (exponential on `z`, `e` with the historical guard) | as B for unapproved values | polynomial in simplifications; public comparer as `master` | polynomial |
| Allocations | = | + a memo per operation (bounded) | far less on `e`, `o`, `r`, `z` (§7.3), = elsewhere | as B | as B | as B |
| Security | = | − (a memo of user answers keeps references; bounded) | + (no user code in decisions) | − (user code in decisions again) | + | ++ |
| Re-entrance | = | per-operation memo | per-operation policy | per-operation policy | per-operation policy | per-operation policy |
| Maintainability | = | + one dictionary | + one flag in the existing walk | − a public declaration to specify | + one flag, policy by owner type | + |
| Context propagation | — | the session | the session (one bool) | the session + the options | the session (one bool, by owner) | the session |
| Removes the dual guard's dependence on opaque values | no | no | yes (with `g`) | partly | yes in simplifications | yes |
| New public API | no | no | no | yes (eventually) | no | no (contract change) |
| Migration | — | compatibility entry (calls) | compatibility entry (calls, ill-behaved equalities, congruence) | new API | compatibility entry (calls in simplifications) | breaking change |

### 11.2 Contract options

1. **Keep the public equality and the historical user calls entirely** (`master`). Unavoidable consequences: the
   substitutability defect stays (§4) and cannot be fixed without changing the calls (a fix stops calling the business `Equals` for
   the decision); the families stay exponential; the guard stays.
2. **Keep the public equality by value, change the internal algebraic decisions** (D1, recommended; D2 is a stronger form). A
   simplification no longer calls the `Equals` of constant values; the public comparer answers as before (D1) or answers as before
   for well-behaved equalities (D2). Compatibility entry: "`ExpressionSimplifier` no longer calls the `Equals` of constant values
   while simplifying; two constants are the same value for an algebraic rule only when they are the same object, the same native
   number or the same known-safe value."
3. **An explicit public policy** (D4): an option of the comparer (`Create(limits, policy)`) or a second instance selecting
   the historical or the algebraic relation; the default stays historical. A public API to design; useful only if a caller asks
   for an algebraic public comparer.
4. **Reference identity by default for opaque constants everywhere** (D3): one relation for everything, no user code at all in the
   engine; a breaking change of `ExpressionComparer` (value constants in dictionaries of expressions).
5. **Value equality only by explicit declaration** (C over B or D1): reference identity by default in algebraic decisions, an
   approved equality admitted under `TrustDeclarations`; requires the substitutability contract of §6.4 and a public API.

Unavoidable changes: fixing §4 requires that an algebraic decision stops trusting a user equality (options 2 to 5). Avoidable
changes: the public relation (D1 keeps it), the public hash (D1, D2 keep it), any public API (D1, D2 need none).

## 12. Recommendation, arbitrations, integration plan

### 12.1 Recommendation

**Architecture D1 with the `p` refinement and the narrowed guard (`D1gp`)**, i.e. contract option 2:

- algebraic decisions of a simplification compare opaque constants by reference (boxed integral primitives and `decimal` by value),
  on simplified operands, through the existing structural walk with an explicit internal policy;
- the public comparer is unchanged, its own simplification included, so its answers, its hash and its calls are those of
  `master`; the one exception is a public simplification started from user code inside a comparison (a re-entrant
  `Simplify` called by a constant's `Equals`), which is a simplification and runs the algebraic policy;
- the dual guard keeps the remaining categories of user code (conversions, foreign reflection objects, extension nodes) and stops
  depending on opaque values with an object-like or overridden equality;
- foreign reflection objects are refused (compared unequal) by the algebraic relation;
- no public API, no option.

It fixes the substitutability defect in every simplification, removes the user calls of simplifications (and the exceptions and
re-entrances they caused), makes the opaque families polynomial in simplifications (§7.3: `z16` 1,112,689 → 3,110 visits, `o10` 195,313 user calls → 0), keeps every S5 anomaly set but the
harness's own expectation that a simplification propagates a throwing `Equals` (§7.2), and changes no public answer of the
comparer. D2 is the natural next step if the owner wants the public comparer to be congruent with simplification and free of
exponential user calls; it changes public answers only for ill-behaved equalities, and needs its own compatibility entry.

### 12.2 Arbitrations needed

1. Accept that a simplification no longer calls the `Equals` of constant values (the invariant of §29.14.2 and P15 changes: the
   171 scenarios change their calls, 0 call remains), and the corresponding compatibility entry.
2. D1 (public comparer untouched) or D2 (public comparer congruent with the simplification).
3. The `p` refinement: which BCL values are compared by value in algebraic decisions (integral primitives and `decimal` measured;
   floating values excluded because of signed zeros; `DateTime`, `Guid`, `BigInteger` possible).
4. Removal of the guard's dependence on opaque values (option 2 of §9), which changes the canonical form of the opaque families to
   the dual form (15 first results of `converge`, as the convention without the guard).
5. Whether an approved equality (§6.4) is wanted at all.

### 12.3 Plan of the integration pull request

1. `ExpressionComparer`: replace the `SafeConstantsOnly` boolean of `ParameterBindingContext`/`ParameterScopeStack` by an
   internal `ConstantComparison` enumeration (`UserEquality`, `Reference`); add an internal entry
   `AlgebraicEqualsAfterSimplification` (the walk with `Reference`) and keep `StructuralEqualsAfterSimplification` for the public
   final comparison; `EqualsWithinOperation` chooses by the operation's policy. Refuse foreign reflection objects in the
   `Reference` mode. A separate predicate for the `p` values (do not widen `IsKnownSafeConstantValue`, which the canonical order
   and the counters also read).
2. `ExpressionResourceBudget`: an `AlgebraicComparisons` flag of the session, set by `Enter` from the owner's type (any
   `ExpressionSimplifier`, derived included → algebraic; `ExpressionComparer` → public), saved in `Scope`, restored by `Exit`.
3. The four algebraic sites (`FactorEqualityProbe`, `EqualsKeepingSimplifiedForms`, `MultiplicationOfEqualsElements`, the two
   INumber trigonometric rules) call the algebraic entry.
4. `ExpressionUserCodeReach`: two answers per type (comparison, conversion); the decision of an algebraic operation counts the
   conversion answer only.
5. Caches: no change of keys; optionally widen the P3 static cacheability to opaque values that cannot convert (variant `w`,
   measured separately in §7.3).
6. Tests: flip `ExpressionOpaqueConstantEqualityAuditTests.BusinessEquality_FieldReads_AreConflated_KnownDefect` to the
   corrected values (an explicit decision of this PR), keep `BusinessEquality_OtherShapes_KeepTheirValues`; move the historical
   call expectations of the P15/P16/DUAL tests to the public comparer (which keeps them under D1) and assert 0 call in the
   simplifications; port `OceVariantContractTests` (6 contracts) and the mutations of §7.5, with the test M05 lacks; start the
   five Security tests of §7.4 (nested public calls, refused operations, thread isolation) from the public comparer or a derived
   simplifier's hook, since a simplification no longer calls a user `Equals`.
7. Documentation: the "User code during simplification" remarks of `ExpressionSimplifier`, the remarks of `ExpressionComparer`
   (the public relation is not an algebraic one), a compatibility entry in `MigrationTo2.0.md`, `SimplifierFlatten.md` §29.12
   (the user-code limit lifted), the roadmap (L-6, L-7 resolved).
8. Campaigns: the ones of §7 on the integrated code, the 171 scenarios (0 call in simplifications, public comparer as `master`),
   `subprobe` (0 wrong), `advprobe`.
