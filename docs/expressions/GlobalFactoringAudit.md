# Global factoring, canonical forms and SIGN-QC — consolidated audit (mission AUDIT-FACTORING)

Mission of 2026-12-17. Reference: `master` `2cdb1a7078c2a82e70eef016c995cfc0d4bd5dca` (PR #742 merged; #740, #741, #742 all
merged), checked against `origin/master` before starting. Branch `audit/expression-global-factoring`, documentary pull request: **no
production code is changed**. The prototypes of §N live in a separate local branch (`exp/af-prototypes`, never pushed with this pull
request) and are described here only by their hypothesis, their temporary change and their measures.

The record of the earlier missions stays in `SimplifierFlatten.md` (§1 to §41) and `FlattenArchitecture.md`; this document does not
repeat them. It answers five questions on the engine as it is: what is really broken, what is functionally improvable, what is only an
optimization, what the last missions already fixed indirectly, and what can share one architecture. It ends with a short plan
(§I) and the decisions that are really the owner's (§J).

Every result quoted below was **reproduced on the reference head** in this mission (campaigns, traces or measures), unless it is
explicitly marked as quoted from an earlier record.

## Contents

- A — State of the engine (inventory of the analysis structures, responsibilities, duplications)
- B — Remaining anomalies (the 47 cases not stable after one call, their root causes, the open references)
- C — Admissions and refusals
- D — Global factoring (the factor table, what it does and what it cannot see)
- E — Canonicalization and selection of the factors
- F — SIGN-QC re-evaluated
- G — Polynomial factoring (study)
- H — Target architecture
- I — Migration plan
- J — Decisions of the owner
- K — Reproduction
- N — Prototypes

---

## A. State of the engine

### A.1 How a sum is treated today

```text
raw additive root
  │  FlattenAdmission (ExpressionSimplifier.Flatten.cs)
  ├─ linear chain      → linear canonicalization (terms proven distinct, no merge)
  ├─ anchored chain    → levels under the effect gate
  ├─ factorable chain  → FlattenFactorableChain: each term prepared once, then
  │                       CanonicalizeAdditiveTerms(…, AdditiveFactoring.CommonFactors)
  │                          MergeIdenticalMonomials (phase A, AdditiveTermAnalysis)
  │                          FactorCommonFactors     (phase B, FactoringMonomial / FactoringAnalysis / FactoringCandidate)
  └─ refused           → levels: binary rules on (prepared left, prepared right)
                            AdditionOfEqualsElements / SubstractionOfEqualsElements (+ P1, F3, S5A-05 doubled product)
                              BuildFactoredProduct → TryFoldFactoredCoefficient | TryExtractCoefficientFactor (P3)
                                                     | CanonicalizeFactoredCoefficient (C3d, K) | AggregateFactoredCoefficient
                            then the finishings of the boundary: FinishRefusedChain
                              → global factoring of the result if it is factorable (C3c §21)
                              → FinishRefusedSuffix (M4), FinishRefusedBinaryPair (mission B)
```

A product is treated by `FlattenMultiplicativeChain` (`ExpressionSimplifier.MultiplicativeFlatten.cs`): admission on the raw tree, a
`MultiplicativeNormalForm` (parameters with exact integer exponents, folded coefficients, sign, atomic factors), the pair rules of
`ExpressionSimplifier.MultiplicativeRuleGroups.cs`, the power merges of FLATTEN-POWER, the canonical product of `BuildCanonicalProduct`
(`ExpressionSimplifier.ProductPowers.cs`, tail merges of Q-R1). Its finishing for a refused chain is `FinishRefusedMultiplicativeChain`.

The two paths that **factor** a sum are therefore:

1. the **global path** (C3c), which sees all the terms at once but only for an admitted factorable chain;
2. the **binary path**, which sees two prepared operands, extracts one common factor, then finishes the coefficient it builds through a
   stack of finishings (P3 extraction, K canonicalization, aggregation), each added by a mission to compensate one limit.

Most of what follows comes back to this duality.

### A.2 Inventory of the analysis structures (brief C1, C2)

All are internal or private; none is part of the public API.

| Structure | Location | Holds | Built by / origin | Lifetime | Mutability | Equality | Resource protections | Consumers | Recomputed elsewhere |
|---|---|---|---|---|---|---|---|---|---|
| `AdditiveTermFamily` | `ExpressionSimplifier.TermAnalysis.cs:13` | shape of the factor part (Constant, Parameter, Product, Power, Function, Opaque) | C3b | value | immutable enum | — | — | analysis, merge, factoring | `FactoringAnalysis.Build` re-derives it after `ExpandQuotientFactors` |
| `AnalyzedAdditiveTerm` | `TermAnalysis.cs:68` | prepared term, sign, source index, numeric coefficient (single constant factor of the type), factor slice, family, function-like class, category, raw structural hash, order-independent factor hash, canonicalization state | `AdditiveTermAnalysis.Analyze` (C3b) | one canonicalization | immutable record struct | hash of factors, confirmed by `GroupEquals` (multiset) | one structural hash per term and factor through the C3a metadata | `MergeIdenticalMonomials`, additive grouping order, `FactoringMonomial.FromAnalysis` | factors re-expanded by `ExpandQuotientFactors` (R7) |
| `AdditiveTermAnalysis` | `TermAnalysis.cs:112` | arrays of terms, factors, factor hashes; lazy canonical keys | `CanonicalizeAdditiveTerms` (phase A) | one canonicalization | immutable after build (keys lazily cached) | — | hashes through the operation's metadata table | phase A, handed to phase B (C3d) | phase B rebuilds a `FactoringAnalysis` per term |
| `FactoringMonomial` | `ExpressionSimplifier.GlobalFactoring.cs:626` | term, sign, coefficient, factors, mergeable / constant flags, its `FactoringAnalysis` | `FactorCommonFactors` (`Create`, `FromAnalysis`) | one factoring (unchanged monomials reused from round to round) | mutable working value (init-only members) | `Holds` by key (structural) or by coefficient magnitude | `ConsumeStructuralVisit` per indexed factor | `FindBestCandidate`, `Residue` | `HasFactoringCandidate` (M4) builds monomials again |
| `FactoringAnalysis` | `GlobalFactoring.cs:803` | family, coefficient, mergeable, factors, **keys** (integer power of a **parameter** indexed under the parameter), base slots, exponents, bases with their exact multiplicity (R5, R13 capping at 2^53) | FLATTEN-SUBCACHE R9 | one monomial | immutable | `FactorEqualityComparer` (raw structural hash + `GroupEquals`) | one pass, table beyond 8 factors | candidate index, residues | the multiplicities of `MultiplicativeNormalForm` (parameters only, see C.4) |
| `FactoringCandidate` | `GlobalFactoring.cs:937` | factor or coefficient magnitude, number of holders, min exponent, mixed signs, lazy canonical key | `FindBestCandidate` | one round | mutable | factor structural / magnitude by value | — | `Better`, `Residue`, `TryBuildFactoredTerm` | — |
| `MultiplicativeNormalForm` | `ExpressionSimplifier.MultiplicativeFlatten.cs:1167` | parameters with direct and inverse exponents (exact `long`, ≤ 2^53), index by reference, direct / inverse `double` coefficients, sign, **atomic factors** (calls, raw powers, composite atoms) with up / down exponents, raised powers, special-constant flag | `FlattenMultiplicativeChain`, `FinishRefusedMultiplicativeChain`, R7 quotient reading | one multiplicative analysis | **mutable** (accumulation, absorption, merges) | parameters by reference; atomics by `GroupEquals` in `MergeAtomicFactors` | leaf bound 1,024, inner bound 64, exponent walk bounded (R1 of #742) | rebuild, pair rules, power merges | — |
| `PowerGroupMember` | `MultiplicativeFlatten.cs:1667` | atomic index, slot, base, exponent, multiplicity | `MergeEqualBasePowersOnSide` | one merge | immutable record struct | base comparison charged (B7) | — | `GroupEqualBases`, `MergePowerGroup` | — |
| `PairCandidate`, `PairIndex` | `ExpressionSimplifier.MultiplicativeRuleGroups.cs:76`, `:392` | atomic index + four bit masks of the rule slots it fits; per rule-slot lists | `ApplyPairRules` (#741) | one form | transient | declarative preselection (`FlattenPairRules`) | 256 dispatches, 65,536 examinations, all-or-nothing | pair rules of the multiplicative group only | — |
| `ExpressionCanonicalOrder` | `Utils/Expressions/ExpressionCanonicalOrder.cs:86` | canonical keys (`KeyNode`), scope-aware | S4 | keys cached per operation (C3a) | immutable keys | ties free parameters of one type (L-3) | — | ordering, `Better` tie-break | — |
| Sub-flatten cache | `ExpressionTranformer.SubFlattenCache.cs` | extractions of a declared group by node identity | FLATTEN-SUBCACHE | one outermost activation | retained arrays copied before use | node identity | entry and term bounds, one visit per reused term | multiplicative group inside additive chains | — |

### A.3 Duplicated responsibilities (brief C3)

| Responsibility | Where | Verdict |
|---|---|---|
| Extraction of the factors of a term | `CollectMultiplicativeFactors` (additive analysis: products only, quotients expanded afterwards by R7) and `WalkMultiplicativeTree` / `AccumulateMultiplicativeFactor` (normal form: products, quotients, integer powers, negations) | **Partly justified.** The additive analysis reads *prepared* terms whose product part was already normalized by the multiplicative chain, so a shallow walk suffices; the normal form reads raw chains under an admission. The duplication that matters is semantic: the additive side only knows **parameter** bases (below). |
| Multiplicity of a base | `FactoringAnalysis.Bases` (parameters only, `IsMultiplicityBase` / `TryGetIndexedPower`) and `MultiplicativeNormalForm` (parameters and atomic factors, `Up` / `Down`) | **Real duplication with a gap**: `Sin(x) ** 2` and `Sin(x)` share no candidate in the global factoring (§D.3), although the normal form knows both as the atom `Sin(x)`. |
| Coefficient | `AnalyzedAdditiveTerm.Coefficient` (one constant of the type), `MultiplicativeNormalForm` direct / inverse coefficients (folded doubles), the K walks (`CountAdditiveConstants`) | Different contracts (a constant node kept as it is vs a folded value); justified. |
| Sign | term sign (`IsNegative`), `MultiplicativeNormalForm.Negated`, coefficient magnitude (`CoefficientMagnitude`), `BuildOrientedNegation`, `NormalizeSubtractedCoefficients`, `OrientNegativeFactoredProducts`, `MergeOppositeFactorProducts`, the dual convention, `TryFoldNegation` | **Real duplication** (§F.4): five places decide where a sign goes, each for one family of shapes. |
| Hashes and keys | `GetStructuralHash`, `GetCanonicalKey` (C3a metadata) | Centralized, not duplicated. |
| Factoring itself | global (`FactorCommonFactors`) and binary (`AdditionOfEqualsElements`, `SubstractionOfEqualsElements`, `TryExtractCoefficientFactor`, K's `CommonFactors` mode, F3, P1) | **The main duplication.** The binary path re-implements, piece by piece, what the global factoring does on the whole chain, because the global path refuses the chains it would need (§C). |
| Residues | `FactoringMonomial.Residue` (global) and the coefficient of `BuildFactoredProduct` (binary) | Follows from the previous line. |
| Reconstruction | `BuildCanonicalProduct`, `BuildFactorProduct`, `RebuildMultiplicativeNormalForm`, `BuildAdditiveExpression`, `CanonicalizeAdditiveTerms` | Layered and shared; no duplication worth removing. |

### A.4 Treatments added to compensate a limit (brief phase A, not removed)

| Treatment | Mission | Limit it compensates | Still needed on the current engine |
|---|---|---|---|
| `FinishRefusedChain` (global factoring of a refused result) | C3c §21 | the raw admission refuses chains the levels make factorable | yes |
| `FinishRefusedSuffix` | M4 | a refused result whose suffix is factorable | yes (stability campaign uses it) |
| `FinishRefusedBinaryPair` | mission B | a pair the last canonicalization built | yes |
| `CanonicalizeFactoredCoefficient` (K) | C3d, K/N/F | the coefficient of a binary factoring is built raw | yes; it is the limit of §B.2 (cause R1) |
| `TryExtractCoefficientFactor` | SIGN-P3 | a further common factor of the two coefficients | yes for refused chains; would become redundant if the coefficient were finished by the global factoring (§H) |
| `AggregateFactoredCoefficient` | P14 follow-up | constants of a growing coefficient | yes |
| F3 opposite sum factors, P1 opposite coefficients | F3, SIGN-P1 | sign forms of one factor | yes; candidates for an analytical sign (§F.5) |
| `MergeParameterPowers` | FLATTEN-POWER | historical path of `MultiplicativeRawPowersDisabled` | switch path only |
| `PowerConvertionNumber1` / `PowerConversionMath` | — | both match `double.Pow` (D3 of #742) | one is redundant; removal is an API decision (protected members) |

None of them is removed by this mission (brief §4).

---

## B. Remaining anomalies

### B.1 Reference campaign (brief B1)

`gm/launch.ps1` on a detached worktree of `2cdb1a70`, steps `stability`, `stabilitybind`, `s5` (terminate, inventory, converge,
canon, comparer, diff, effects, s3), `signs`, then the four other policies (`nanmath`, `nantrust`, `nanaggr`, `permissive`). Parameters
of the earlier missions: 4,000 seeds, 4,000 nested, seven types, case timeout 60 s, production budgets.

| Campaign | `2cdb1a70` (this mission) | Review head of #742 (`run-rv1`, quoted) |
|---|---:|---:|
| Stability, cases not stable after one call (free) | **47** (37 `fixed@2`, 9 `fixed@3`, 1 `fixed@4`), 0 cycle | 47, 0 cycle |
| Stability, bound parameters | **47**, 0 cycle | 47 |
| Labels new / removed against `run-rv1` | 0 / 0 (free and bound) | — |
| Convergence, 71,180 cases | identical summary | — |
| Differential, `double` VALUE | 1 (`0 ** y` → `0`, decision D1 of #742) | identical |
| Effects | 3,999 same, 1 VALUE (`0 ** y`, D1) | identical |
| Termination | all normal | identical |
| Signs | identical; bound parameters: one form per placement on every set (the two forms of `int {a, MinValue c, d}` are `-MinValue = MinValue`) | identical |
| `NaN` policies | see §K | — |

The count announced by the brief (47) is therefore confirmed on the reference head, label for label.

### B.2 The 47 cases and their root causes (brief B2 to B4)

Every case was taken from `stability-anomalies.jsonl` (first result, second result, first rule of the second call, reduction), and the
reduced cases were traced again (`trace`, `case --second-pass`). They fall into **three root causes**.

#### R1 — the coefficient of a binary factoring is not finished (25 cases, category B)

| Family (cases) | Reduced example | First call | What the second call does |
|---|---|---|---|
| `p3nomatch` n = 3, 4, 6, 8 (4) | `((2 * (y1 * (1 + x1))) + (2 * zy1)) + 2` | `2 * ((A + B) + (C + D))` | flattens the coefficient sum (order only) |
| `p3call` n = 2, 3, 4, 6, 8 (5) | `((2 * y) + (2 * y1)) + (2 * Sin(y1 + y2))` | `2 * (y * ((Sin(x1) + Sin(y1)) + (Sin(x1) + …)))` | merges `Sin(x1) + Sin(x1)`, flattens |
| `p3calldag` n = 2, 3, 4, 6, 8 (5) | `(2 + (2 * Sin(x0 + x0))) + (2 * y)` | nested coefficient sums | flattens, merges |
| `p3callsame` n = 8 (1) | (L-12) | `2 * ((y * (3 + …)) + …)` | extracts `y`, then `2` (three calls) |
| `p3sum`, `p3shared`, `p3multi`, `p3wide` (4) | `(2 + (2 * (y * (1 + x5)))) + (2 * y)` | `2 * ((y * P) + (y * Q))` | extracts `y` from the coefficient |
| `p3grow` n = 6, 8 (2) | `(2 * y) + (2 + (2 * (y * (1 + y7))))` | `2 * ((y * …) + (y * …))` | extracts `y`, merges |
| `p3nested` n = 6, 8 (2) | `(2 * (f1 * … * (1 + x0))) + (2 * (f1 * … * f5))` | `2 * (f1 * … * ((f5 * …) + (f5 * …)))` | extracts the next common factor |
| `gen#2566` (1) | `((x - 1) * 1E+300) + ((x ** 2) * 1E+300)` | `1E+300 * ((-1 + Sqrt(2)) + (z / (y * x ** 5)))` | orders the coefficient sum |
| `gen#3666` (1, L-17) | `(x * z) + ((x * z) + (2 * (-1 - z)))` | `2 * ((1 + (z + (x * z))) / z)` | factors `z` in the numerator built by the rule |

Mechanism (traced): the root chain is **refused** by the factorable admission (a term holds a sum factor `y * (1 + x)`, a call of a sum
`Sin(y1 + y2)`, or a linear quotient `x0 / q`), the levels apply `AdditionOfEqualsElements`, which builds `factor * (u + v)`; the
coefficient `u + v` is handed to K (`CanonicalizeFactoredCoefficient`), whose walk (`HasFewCoefficientTerms`) **refuses any term that
is not atomic** (a call, a nested sum, a negation: `IsAtomicCoefficientTerm`), so the historical node is kept and the next call
finishes it. K was restricted on purpose (diff#3627: canonicalizing a coefficient holding sums let the next factoring take it as a
factor of the whole chain, §26.13) and bounded (16 atomic terms, p3grow). The result of the second call is always **better** (a merge or
a factoring), never only another representation, except for 6 cases in three families, `p3nomatch` n = 3, 4, 6, 8, `p3calldag`
n = 2 and `gen#2566`, where the second call only orders the coefficient (a canonical form, not an algebraic gain; the other sizes of
`p3calldag` also merge). *Correction (mission M1): this paragraph and the summary below first counted the order-only cases as families.*

`gen#3666` belongs here although it is a quotient: the sum `1 + (z + x * z)` is built by a rule as the numerator of the quotient, and no
finishing is offered to a sum that is a numerator.

The main example of the brief is the minimal case of this cause (§D.1).

#### R2 — a special-constant division leaves `/ 1` (19 cases, category B)

| Family (cases) | Reduced | First call | Second call |
|---|---|---|---|
| `(a / b) / (c / d)` with `b = 0` (18) and `nested#3140` (1) | `(1 / 0) / (-1 / x)` | `-((Infinity * x) / 1)` | `-(Infinity * x)` (`DivideWithZeroOrOne`) |

Mechanism (traced): `1 / 0` folds to `Infinity`; the multiplicative normalization declines (a special constant is never netted,
`HoldsSpecialConstant`, decision of #741: "never net a special constant"), so the binary rules run; `DivisionOfDivision` builds
`(Infinity * x) / 1` and nothing finishes the `/ 1` of a rule result (historical L-2, here reached through an infinite constant). The value
is identical; the second form is shorter. One cause, one rule, one finishing.

#### R3 — admission of the raw form, treatment of the prepared form (3 cases, category B)

| Family (cases) | Reduced | First call | Second call |
|---|---|---|---|
| `a^b + c^d` with `b = d = -1` (3) | `(x ** -1) + (x ** -1)` | `(1 / x) + (1 / x)` | `2 / x` |

Mechanism (traced): the raw chain is admitted as a **factorable** chain (`x ** -1` is a power of a parameter by a finite constant); each
term is then prepared by `PowerByZeroOrOne` into `1 / x`, a linear quotient that `MergeIdenticalMonomials` treats as an opaque term (only
parameters, products, powers and calls merge), so nothing merges; the next call admits `1/x + 1/x` in the quotient family and merges it.
The brief's question D4 (raw against prepared) has here its only observed instance: the admission accepts a term whose prepared form leaves
the domain of the factoring that was chosen for it.

#### Summary

| Root cause | Cases | Category | Better result after the second call |
|---|---:|---|---|
| R1 coefficient of a binary factoring not finished | 25 | B (C for the 6 order-only cases) | yes (19 cases), order only (6 cases in 3 families) |
| R2 `/ 1` left by a special-constant division | 19 | B | shorter, same value |
| R3 raw admission / prepared treatment | 3 | B | yes |
| **Total** | **47** | | |

No case is a cycle, a value difference, an effect difference or a contract violation: **none of the 47 is category A**.

### B.3 The open references (brief B5)

Each line was reproduced on `2cdb1a70` (trace, case, measure or campaign).

| Reference | Reproduced | Concerns | Nature | Category | Status / where it goes |
|---|---|---|---|---|---|
| L-11 lone negated products, two forms per value class | yes: `2 * (0 - x) + -(2 * x)` gives `-(4 * x)`, `-(2*x) + (-2)*x` gives `-4 * x` | master | canonical form | C | CANONICAL-FORMS (§F) |
| L-12 K keeps non-atomic coefficients | yes (`2 * sin(x) + 2 * (1 + sin(x))` two calls; `p3callsame` n = 8 three calls) | master | convergence | B | root cause R1, FACTORING-COMPLETENESS |
| L-14 residual: powers of one quotient | yes: `(a / b) ** 2 + a / b` gives `(a / b) + ((a ** 2) / (b ** 2))`, nothing factored | master | algebraic improvement | C | FACTORING-COMPLETENESS (composite bases) |
| L-16c composite base apart from its power | yes: `(a * b) ** x * Sin(z) * (a * b)` gives `a * (b * (((a * b) ** x) * Sin(z)))`; adjacent `(a * b) * (a * b) ** x` merges | master | algebraic improvement | C | FACTORING-COMPLETENESS (same cause as H.1, §D.5) |
| L-17 (`gen#3666`) | yes, two calls | master | convergence | B | R1 |
| L-18 `p3calldag` 32 unlimited | not run (by design, documented: a DAG followed occurrence by occurrence) | master | resources by design | E | stays documented |
| L-19 uncharged `HasAdditiveNegation` walk | yes (code read: recursive, unbounded, uncharged, `CountAdditiveConstants` too) | master | cost, not a budget bypass (the walk is linear in a prepared coefficient already visited) | D | absorbed by the K rewrite of FACTORING-COMPLETENESS (one bounded walk) |
| L-22 pair groups beyond 256 / 65,536 | not reproduced again (bound semantics unchanged since #741) | master | limitation by contract | E | stays documented |
| L-23 quadratic second call of `powshared` | not re-measured (unchanged code) | master | cost | D | OPTIMIZATION-BACKLOG |
| L-24 (proposed in the brief) | no reference L-24 exists in the record; nothing to reproduce | — | — | — | not created (brief: do not multiply references) |
| `scfactneg` | measured: factoring kept on master, cost quadratic (§F.6) | QC only for the loss; master for the cost | cost | D | OPTIMIZATION-BACKLOG; obsolete as a QC blocker |
| effects#3102 | replayed: master `… + (2 * z)`, values and calls identical | QC only | structural | E | obsolete |
| SIGN-QC | §F | — | — | — | abandoned as a mission, two goals kept in CANONICAL-FORMS |
| Review observations of #741 (L-22, free ties of `Sin(z)` keys) and #742 (L-16c, L-23, redundant power conversion rule) | as above | | | | as above |

The two `VALUE` lines of the differential and effect campaigns (`0 ** y` → `0` for `y ≤ 0`) are the decision D1 of #742, accepted by the
owner; they are not reopened.

---

## C. Admissions and refusals

### C.1 The conditions and what they protect (brief D2, D3)

Refusal classes: **Sec** security / provenance (A-10, ETC R4), **Eff** effects, **Num** numeric contract, **Res** resources, **Rule**
preserves a specialized rule, **Hist** historical, possibly obsolete, **?** justification not found.

| Condition | Where | Protects | Class | Needed on the current engine |
|---|---|---|---|---|
| Type tests before any member read; extension nodes never read | every admission | ETC R4 | Sec | yes |
| Method provenance before name / declaring type / return type | `IsFactorableCall`, `IsMergeableFactor`, `HasFewExtractionNodes` | A-10 | Sec | yes |
| Ordinary operators only (`IsOrdinaryBinaryArithmetic`, `IsOrdinaryUnaryNegate`) | all | custom / lifted / impersonated operators are user code | Sec, Eff | yes |
| Inert calls only (`ExpressionEffectAnalysis.IsInert`) | `IsFactorableCall`, `IsInertAtomicFactor` | moving or merging a call | Eff | yes |
| Two constant operands refused | `IsFactorableChain`, suffix nodes | `-0.0 + -0.0` folds to `-0.0` on the levels | Num | yes |
| Finite constants only (`IsFactorableConstant`) | factor, exponent, argument | `NaN` policies, infinities | Num | yes |
| `double` only for quotients, multiplicative chain | `IsFactorableQuotient`, multiplicative admission | field division, integral truncation | Num | yes |
| Divisor not a zero constant; linear quotients left to their family | `IsFactorableQuotient` | division by zero; the quotient families of §15, §16 | Num, Rule | yes |
| Shared revisits ≤ `max(16, distinct)` | chain and product walks | DAG terms extracted once per path | Res | yes |
| 64 plain product occurrences, then distinct-node walk | `IsFactorableProduct` | DAG products | Res | yes |
| Leaf bound 1,024, inner bound 64, exponents ≤ 2^53 | multiplicative admission | size and exactness | Res, Num | yes |
| `FactorableFunctionNames` excludes `Log`, `Log10`, `Pow` | `IsFactorableCall` | `LogarithmSimplificationAddNumber` combines two logarithms; `Pow` is turned into a power node | Rule | **partly**: `Pow` is handled since L-21 (`ConvertPowerCall` prepares once); the logarithm reason stands |
| At most one call per product | `IsFactorableProduct` | `AdditionOfCos2andSin2Number` reads powers of calls; a product `Sin * Sin` never becomes `Sin ** 2` on the levels | Rule | **to re-evaluate**: since #741 the multiplicative group normalizes `Sin(x) * Sin(x)` and the pair rules are declarative (§C.3) |
| Call arguments: parameters and finite constants only | `IsFactorableCall` | the argument would be prepared inside the term; probes compare it | Rule, Res | **to re-evaluate**: it is the reason `Sin(y1 + y2)` keeps the p3call chains refused (R1) |
| **A sum is never a factor** (`IsFactorableFactor` returns `false` for `Add` / `Subtract`) | `IsFactorableFactor` | the proof of §13.5: a sub-sum only matches another sub-sum in the binary rules, so the global factoring applies every identity the levels apply | Rule | **yes, demonstrated by prototype S** (§N.2): admitting sums naively loses factorings master does today |
| `IsMergeableMonomial`: Parameter, Product, Power, Function families only | `MergeIdenticalMonomials`, `FactoringAnalysis` | opaque terms (division, conversion, extension) keep the historical grouping | Sec, Rule | yes for opaque nodes; **the linear quotient `1 / x` is a gap** (R3) |
| K: at most 16 atomic terms, atomic = parameter, constant, product / quotient of them (depth 3) | `HasFewCoefficientTerms`, `IsAtomicCoefficientTerm` | constant work per factoring on growing coefficients (p3grow) **and** diff#3627 (common factors searched in a coefficient holding sums) | Res, Rule | the size bound yes; **the refusal of calls and nested sums is wider than diff#3627 requires** (§N.1, §N.3) |
| K constant calls (gen#402, R16) | same walk | constant calls ordered and merged without a factor search | Rule | yes |
| P3 extraction ≤ 32 nodes, depth 4, F3 pairs refused | `TryExtractCoefficientFactor` | p3grow comparer growth; F3 merge order | Res, Rule | yes while the binary path factors coefficients |
| User code reachable → historical results | P1, P3, DUAL, OCE-I, K | the public comparer's contract (#732) | Eff | yes |

No refusal was found without a recorded justification (class **?** is empty). Two refusals are **historical and candidates for
re-evaluation** (class **Hist**): the single call per product and the parameter-only call arguments, both older than the declarative
pair rules of #741; neither is proposed for removal without the proof of §H.

### C.2 Raw against prepared (brief D4)

The admission decides on the raw tree; the treatment reads the prepared terms. #741 and #742 showed the safe pattern: admit a raw leaf
only when its preparation is proved to stay in the domain (inert call, inert raw power), prepare it **once**
(`TransformCoreWithPreparedOperands`, `ConvertPowerCall`), never prepare a prepared factor again. R3 is the only observed divergence:
`x ** k` with `k` a negative integer is admitted as a power factor and prepared into a linear quotient. Two equivalent fixes: refuse a
negative integer exponent in `IsFactorableFactor` (the next family then treats `1/x + 1/x` in the same call), or let
`MergeIdenticalMonomials` merge identical linear quotients (`1 / x` is a monomial of factor `x ** -1`). The first is a one-line admission
change with no new form; the second changes forms the quotient families already give. Recommended: the first.

A raw chain refused only because one term holds a sum factor could be analyzed globally **after** preparation without losing the
historical rules only if the global factoring recognizes sub-sums as composite factors (§D.5): otherwise the binary rules that match
`(x + y)` against `a * (x + y)` are lost (prototype S).

### C.3 Specialized additive rules (brief D5)

The dispatch plan of the additive group holds two rules that explain the call restrictions: `LogarithmSimplificationAddNumber` (two
logarithms) and `AdditionOfCos2andSin2Number` (two powers of calls). They are the additive counterpart of the multiplicative pair rules of
#741, which are now preselected declaratively (`FlattenPairRules`: selective, generic, unselectable; `IsComplete` lets a group admit raw
calls). The same classification can be applied to the additive group: if its pair rules are all selective, a factorable chain may admit
any inert call (logarithms and powers of calls included) and run the preselected additive pair rules on the atoms of the term table, as
`ApplyPairRules` does for products. This needs **no new engine infrastructure**: `FlattenPairRules` is generic over the group; only the
additive simplifier's consumer is missing. It is part of the FACTORING-COMPLETENESS mission, not a mission of its own.

---

## D. Global factoring

### D.1 The main example `2 * Sin(x) + 2 * (1 + Sin(x))` (brief E1, E2)

Trace on `2cdb1a70` (`trace "2 * sin(x) + 2 * (1 + sin(x))"`):

| Step | Observation |
|---|---|
| Admission of the root | refused: `2 * (1 + Sin(x))` holds a sum factor, `IsFactorableFactor` returns `false` for `Add` |
| Operands | each prepared alone (`FlattenMultiplicativeChain` on `2 * Sin(x)` and `2 * (1 + Sin(x))`, `FlattenAdditiveChain` on `1 + Sin(x)`) |
| Rule of the level | `AdditionOfEqualsElements` recognizes the coefficient `2` and builds `2 * (Sin(x) + (1 + Sin(x)))` |
| `BuildFactoredProduct` | no constant fold, no P3 extraction (no product coefficient), then K |
| K (`CanonicalizeFactoredCoefficient`) | `added` is true (a sum, no negation, fewer than two constants); `HasFewCoefficientTerms` meets `Sin(x)`, which is neither atomic nor a constant call: **refused**, the historical node is kept |
| `FactorCommonFactors` | never reached for the root (refused chain); `FinishRefusedChain` sees a product, not a sum, and returns it |
| First call | `2 * (Sin(x) + (1 + Sin(x)))` |
| Second call | the coefficient is now an admitted factorable chain: merged into `1 + 2 * Sin(x)`: `2 * (1 + (2 * Sin(x)))` |

The variants (brief E3), first call / number of calls:

| Source | `2cdb1a70` | Calls |
|---|---|---:|
| `2 * x + 2 * (1 + x)` | `2 * (1 + (2 * x))` | 1 |
| `2 * Sin(x) + 2 * (1 + Sin(x))` | `2 * (Sin(x) + (1 + Sin(x)))` → `2 * (1 + (2 * Sin(x)))` | 2 |
| `2 * Cos(x) + 2 * (1 + Cos(x))` | same shape as `Sin` | 2 |
| `a * x + a * (1 + x)` | `a * (1 + (2 * x))` | 1 |
| `a * Sin(x) + a * (1 + Sin(x))` | `a * (Sin(x) + (1 + Sin(x)))` | 2 |
| `2 * (x + y) + 2 * (x + z)` | `2 * (y + (z + (2 * x)))` | 1 |
| `2 * Sin(x) - 2 * (1 + Sin(x))` | `-2` | 1 |
| `2 * (1 + Sin(x)) - 2 * Sin(x)` | `2` | 1 |
| `2 * (1 + Sin(x)) + 2 * Sin(x)`, `(2 * (1 + Sin(x))) + (Sin(x) * 2)`, `2 * (Sin(x) + 1) + 2 * Sin(x)`, `Sin(x) * 2 + (1 + Sin(x)) * 2` | not finished | 2 each |
| `2 * Sin(x) + (2 + 2 * Sin(x))` | `2 + (4 * Sin(x))` | 1 |
| `3 * Sin(x) + 3 * (y + Sin(x))` | not finished | 2 |
| `2 * Sin(x) + (2 * (1 + Sin(x)) + 5)` | not finished | 2 |

The hypotheses of E2, separately:

| Hypothesis | Verdict |
|---|---|
| a sum used as a factor is refused | true, but it only sends the chain to the levels; the levels **do** factor `2` |
| the binary rule runs before the global grouping | true and harmless: it finds the right factor |
| the treatment of the coefficients is limited | **the cause**: K refuses the call `Sin(x)` as a coefficient term |
| a residue is badly represented | no |
| no reintegration | no: the coefficient is the whole residue; it is only left unfinished |
| restriction on calls | yes, but in K (`IsAtomicCoefficientTerm`), not in `IsFactorableCall` |

The subtraction variants converge in one call because K is not asked for a coefficient holding a subtraction (`added` is false): the
coefficient is canonicalized whatever its terms. The asymmetry between `+` and `-` is itself a sign that the call refusal of K is not a
requirement of the factoring.

**Conclusion.** The smallest common cause is the domain of K, not the admission and not the factoring algorithm. Prototype K (§N.1)
admits in K the inert calls `IsFactorableCall` already admits, with the coefficient only ordered and merged (no common-factor search, the
search diff#3627 forbids): every call variant converges in one call, and the reference campaign shows no new multi-pass case and identical
differential, effect, convergence and termination summaries.

### D.2 The factor table today (brief F1, F2)

For a sum `T1 + … + Tn` the engine already holds, per term, in `FactoringAnalysis` and `AnalyzedAdditiveTerm`:

| Conceptual column (brief F1) | Held today | Where |
|---|---|---|
| identity of the term | the prepared node, source index, structural hash | `AnalyzedAdditiveTerm` |
| numeric type | the chain's type | analysis |
| coefficient | one constant of the type, or implicit 1 | `Coefficient` |
| sign / additive orientation | `IsNegative`; coefficient magnitude in the candidate index | monomial, candidate |
| direct factors | `Factors` (products crossed, quotients expanded by R7) | `FactoringAnalysis` |
| inverse factors | only through R7 quotient expansion (orientation), never as negative multiplicities | `ExpandQuotientFactors` |
| multiplicities | **parameters only** (`Bases`, exact, capped at 2^53) | `FactoringAnalysis` |
| composite factors kept | yes, as opaque factors compared structurally (a sum, a call of a sum, a composite power) | `Factors` |
| useful provenance | none beyond the node (no source position of a factor) | — |
| effects | implied by the admission (every term inert) | admission |

It is a sparse inverted index rebuilt per round: `FindBestCandidate` maps each key (a factor, or the base of an indexed power) and each
coefficient magnitude to the terms that hold it. No dense matrix is needed.

Reference example `6*a**2*b + 9*a*b**2 + 3*a*c` (`2cdb1a70`): `a * ((3 * c) + (b * ((6 * a) + (9 * b))))` in one call. The table of
the brief is exactly what the analysis builds (`a` with multiplicities 2, 1, 1, `b` with 1, 2, 0, `c` with 0, 0, 1); the factor `a`
(three holders) wins, then `b` among the residues. The numeric common factor **3** is never extracted: the result is correct and stable
but less factored than `3 * a * (c + b * (2 * a + 3 * b))`.

### D.3 Numeric coefficients (brief F3)

| Source | `2cdb1a70` |
|---|---|
| `6 * x + 9 * y` | unchanged |
| `12 * x + 18 * y + 30 * z` | unchanged |
| `0.5 * x + 1.5 * y` | unchanged |
| `-6 * x + 9 * y` | unchanged |
| `2 * x - 2 * y` | `2 * ((0 - y) + x)` (magnitude index) |
| `6 * x + 6 * y + 4 * z` | `(4 * z) + (6 * (x + y))` |
| `3 * a * c + 3 * b * c + 3 * a * d` | `3 * ((b * c) + (a * (c + d)))` |

`FindBestCandidate` indexes coefficients by **equal magnitude**; it never computes a greatest common divisor. Exact domain in which a GCD
may be extracted:

| Coefficients | GCD extraction | Reason |
|---|---|---|
| `int`, `long`, `uint`, `ulong` | **no**, as for any reordering of integral sums with overflow: `3 * (2x + 3y)` and `6x + 9y` agree modulo 2^n, so the value is the same in unchecked arithmetic; but division is truncated, so the residues `6/3` must be exact (they are, by definition of the GCD). Allowed in principle, but the integral chains are not factorable chains today (only `double` quotients; integral sums are linear or levels) | owner decision |
| `double` / `float` holding integers of magnitude ≤ 2^53 (2^24) | **yes, exactly**: the GCD of the integer values is computed on `long` (or `BigInteger`), the residues `c / g` are exact integers, `g * (c / g)` is exactly `c`; the only change is the reassociation of the sum, the latitude S3 already grants to the global factoring | owner decision (canonical form) |
| `double` exactly representable rationals (dyadic: `0.5`, `1.5`) | possible on the dyadic scale (`0.5 * (x + 3 * y)`) but it introduces a non-integer factor; not recommended initially | |
| arbitrary floating values | **no**: divisibility cannot be proved | |
| non-finite | never (already refused) | |
| `decimal` | never (decimal chains are not canonicalized) | |
| symbolic coefficients | handled as factors (already) | |

The choice between `6 * (x + y) + 4 * z` and `2 * (3 * x + 3 * y + 2 * z)` is a canonical-form decision (§J, D-3); a GCD over **all** the
terms changes the result of many existing cases and must be measured by the reference campaign before any decision.

### D.4 Symbolic factors (brief F4)

| Source | `2cdb1a70` | Supported |
|---|---|---|
| `a * b + a * c` | `a * (b + c)` | yes |
| `a ** 2 * b + a * b ** 2` | `b * (a * (a + b))` | yes (multiplicities) |
| `Sin(x) * a + Sin(x) * b` | `(a + b) * Sin(x)` | yes |
| `(a + b) * c + (a + b) * d` | `(c + d) * (a + b)` | yes, **by the binary rule** (the chain is refused: sum factors) |
| `(a / b) * c + (a / b) * d` | `(a * (c + d)) / b` | yes (R7, #740) |
| `(a / b) ** 2 + (a / b)` | `(a / b) + ((a ** 2) / (b ** 2))` | **no** (L-14 residual: the power of a quotient is distributed, then the two terms share no key) |
| `a * b * x + a * b * y + a * b * z` | `a * (b * (x + (y + z)))` | yes |
| `Sin(x) ** 2 - 3 * Sin(x) + 2` | unchanged | **no**: the chain is refused (a power of a call is not a factorable factor) and the levels find no common factor (`Sin(x) ** 2` and `Sin(x)` share no factor structurally) |
| `(a + b) ** 2 - 3 * (a + b) + 2` | unchanged | **no**: same, with a composite base |

Limitations found: (1) multiplicities exist for parameters only, (2) a power of an atom (call, sum) is one opaque factor, (3) the chains
holding them are refused and the binary rules cannot relate `u ** 2` and `u`.

### D.5 Composite factors and sums that are factors (brief H)

| Source | `2cdb1a70` |
|---|---|
| `(x + y) + a * (x + y)` (sub-sum grouped in the source) | `(1 + a) * (x + y)` (binary rule) |
| `x + (y + a * (x + y))` | **unchanged** |
| `y + a * (x + y) + x` | **unchanged** |
| `a * (x + y) + x + y` | **unchanged** |
| `x + y - a * (x + y)` | `(1 + (0 - a)) * (x + y)` |
| `(x + y) * a - (x + y)` | `(0 - x) + ((0 - y) + (a * (x + y)))` (**not factored**: `SubstractionWithAddition` distributes the subtracted sum before `SubstractionOfEqualsElements` is tried; the `+` form is factored) |
| `2 * x + 2 * y + a * (x + y)` | `(2 + a) * (x + y)` |
| `a * x + a * y + x + y` | `x + (y + (a * (x + y)))` (the reintegration of §G.6 finds no factor) |
| `x * y + x + y + 1` | `1 + (y + (x * (1 + y)))` |
| `a * x + b * x + a * y + b * y + a + b` | `(1 + (x + y)) * (a + b)` |
| `(a * b) ** x * Sin(z) * (a * b)` (L-16c) | `a * (b * (((a * b) ** x) * Sin(z)))` |
| `(a * b) * (a * b) ** x` | `(a * b) ** (1 + x)` |

**Common cause (brief H3).** In both the additive and the multiplicative case, a composite group (a sum `x + y`, a product `a * b`) is
recognized **only when it is a node of the source**: the binary rules compare two prepared operands, so `(x + y)` as an operand meets
`a * (x + y)`, while the flattened terms `x`, `y` never form the group again. Flatten extracts the terms and forgets the grouping; the
sub-flatten cache keeps extractions by node identity, not the identity of a group inside a normalized form. So the result **depends on the
association of the source** (H1 is a canonical-form defect as well as a factoring limit), and it is the same responsibility as L-16c:
*recognizing, inside a normalized chain, a group equal to a composite factor present elsewhere*.

**Directed search (brief H4).** No exhaustive search of sub-sums is needed: the candidates are the composite factors **already present**
in the terms (the sum factors of the factor table). For each such sum `S = s1 + … + sk` held by some term, look up its terms in the index of
the other terms of the chain (by structural hash, confirmed), with one common coefficient ratio; when all `k` are present, replace them by
`c * S` and let the ordinary factoring merge it with the holder. Cost: `O(k)` lookups per composite factor, at most the number of composite
factors of the chain, bounded like the other indexes. The multiplicative counterpart (L-16c) is the same lookup over the atoms of a
`MultiplicativeNormalForm`. Effects: the terms are inert (admission), and the recognition only regroups terms that are evaluated anyway; a
term pinned by `SplitPinnedTerms` never takes part (H5).

### D.6 Multiplicities (brief F5)

The exact integer multiplicities and the 2^53 caps of R13 (`FactoringAnalysis`) and of #742 (`MergeEqualBasePowers`, B14, the BigInteger
oracles) apply to parameters. Extending them to inert atomic bases (calls, composite atoms of the normal form) needs only the base equality
the normal form already uses (`GroupEquals`, charged as B7 charges it) and the same capping; powers are never expanded into occurrences.
Fractional and symbolic powers stay outside (no identity `x**a * x**b` across the fraction bar, as decided in #742).

---

## E. Canonicalization and selection of the factors

### E.1 The current strategy (brief G1)

`Better` orders the candidates by (1) number of holders, (2) symbolic before numeric, (3) canonical key. Observed (`2cdb1a70`):

| Source | Result | Assessment |
|---|---|---|
| `a * x + a * y + b * x` | `(b * x) + (a * (x + y))` | tie `a` / `x` broken by the key; optimal size either way |
| `x * y + x * z + y * z` | `(y * z) + (x * (y + z))` | fine |
| `2 * a + 2 * b + a * c` | `(2 * b) + (a * (2 + c))` | symbolic preferred; `2 * (a + b) + a * c` has the same size |
| `a * b * c + a * b * d + a * e` | `a * (e + (b * (c + d)))` | optimal |
| `x ** 2 * y + x ** 2 * z + x * w` | `x * (w + (x * (y + z)))` | optimal |
| `6 * a ** 2 * b + 9 * a * b ** 2 + 3 * a * c` | `a * ((3 * c) + (b * ((6 * a) + (9 * b))))` | **less complete**: the GCD 3 of all the holders is missed (§D.3) |
| polynomials in one variable | Horner nesting (`x * (12 + (x * (-18 + (6 * x))))`) | correct, but it **destroys the polynomial shape** that a recognizer would need (§G) |

### E.2 Overlapping groups (brief G2)

`a * b + a * c + d * b + d * c` gives `(b + c) * (a + d)` in one call, and so do its permutations (`d * c + a * b + d * b + a * c` gives
`(c + b) * (d + a)`: the same factoring, the order of free parameters inside the sums following the source, L-3). The mechanism already
works: after `a` is factored, the holder `a * (b + c)` is reanalyzed and shares `(b + c)` with `d * (b + c)` once `d` is factored. **No
limitation found** for groups whose overlap appears as a composite factor; the limitation is §D.5 (a group spread over flattened terms).

### E.3 Classification before canonical order (brief G3)

The selection is already independent of adjacency: the index covers every term of the chain. The only order dependence observed is the L-3
tie of free parameters (canonical keys do not tell them apart), which decides between equal candidates and the order of the residues; with
bound parameters every tested permutation gives one form. The canonical order must keep serving the output; the classification of
candidates should keep using the index (counts, multiplicities), never the order of the terms. No change is proposed to the comparer or to
the S4 order.

### E.4 Choosing the best group (brief G4, G5)

Measured, not scored:

- *number of holders* — already the first criterion; it gives the complete factorings of E.1;
- *common multiplicity* — already used (`MinExponent`), it gives `x ** 2 * (…)`;
- *GCD of the coefficients of the holders* — missing (D-3);
- *intersection of factors* (`a * b` at once for `a*b*x + a*b*y + a*b*z`) — the current result `a * (b * (x + (y + z)))` is the same
  expression as the intersection would give (the canonical product is right-associated), at the cost of one more round and one more
  reanalysis of a monomial. **Negligible, no functional interest**: not proposed (brief G5);
- *operations removed, residue potential* — no case of this audit is improved by them beyond what the holder count gives; not proposed.

### E.5 Reintegration (brief G6)

`FactorCommonFactors` replaces the holders by one monomial built with `FactoringMonomial.Create` and keeps every other monomial: a targeted
reintegration with an explicit progression (each round removes at least one term). It suffices for factors present in the terms
(overlapping groups work, §E.2); it cannot see a group of flattened terms equal to a composite factor (`a * x + a * y + x + y`). The fix is
the directed search of §D.5, invoked on the new monomial's composite factors, not a fixed-point loop.

---

## F. SIGN-QC re-evaluated

### F.1 History (brief J1)

| Mission | Goal | Outcome |
|---|---|---|
| DUAL (#732) | one sign convention for subtracted terms and coefficients | merged; user-code guard kept |
| SIGN-C (#735, audit) | lone negated products (C1, C2) | not integrated; prerequisites P1–P4 |
| SIGN-P1 (#736) | opposite coefficients in a binary sum | merged |
| SIGN-P3 (#737) | factored coefficients finished in one call | merged (P3 extraction) |
| SIGN-QC (#738, audit) | unified multiplicative sign convention: P2 quotient signs + C2-F negated products | audit only; variants on `exp/qc-variants` (candidate `635aea52`); blocked by L-3q, Q-R1, `scfactneg`, effects#3102 |
| FLATTEN-MULT (#739) | L-3 tie order, Q-R1 tail merge | merged; QC replayed: converges, blocked by `scfactneg` |
| FLATTEN-MULT-GLOBAL, -SUBCACHE (#740) | global multiplicative normal form | merged; `scfactneg` identical with or without QC |
| FLATTEN-MULT-GROUPS (#741), FLATTEN-POWER (#742) | pair rules, powers | merged; no sign goal |

`exp/qc-variants` was inspected (README, scripts, candidate patch); it was **not** rebased nor merged, and it is not needed for the
conclusions below (every goal is measured on master).

### F.2 The goals and their state on master (brief J2, J3)

Replayed with the reproducibility scripts of `exp/qc-variants` (`named-labels.txt`, `residue-labels.txt`) against the `2cdb1a70` harness:

| Case | Master, first result | Calls |
|---|---|---:|
| `nested#80`, `nested#1485`, `nested#1670`, `nested#1888`, `nested#3002`, `nested#3713`, `p1extra` n = 2, `gen#187`, `gen#442`, `gen#821`, `gen#1499`, `gen#2814`, `gen#3759`, `gen#3891`, `nested#21`, `nested#1511`, `nested#2073`, `nested#2506`, `nested#2689`, `gen#3171` | converged | 1 each |
| `gen#3458` | `-((2 * (y * z)) / -0.5)` | 1 (sign residue, QC target) |
| `p3callsame` n = 8 | three calls | 3 (R1) |
| `gen#3666` | two calls | 2 (R1) |
| `(0 - x) + ((0 - y) + (z / w))` (L-3q) | unchanged, fixed point | 1 |

### F.3 Decision table (brief J8)

| Historical goal | Master | Still needed | Proposed solution |
|---|---|---|---|
| no cycle on free ties (L-3, L-3q) | 0 cycle, free and bound | no | **Already fixed** (FLATTEN-MULT) |
| Q-R1 tail merge | fixed in one call (bound residue documented) | no | **Already fixed** |
| sign equivariance of additive placements | `signs` campaign: one form per placement for every bound set | no | **Fixed indirectly** (DUAL, K/N/F, F3, P1, P3) |
| no new multi-pass case from the sign work | 47 multi-pass, none from signs | no | **Fixed indirectly** |
| lone negated product vs coefficient sign (L-11, C2-F): `-(4 * x)` vs `-4 * x` | two forms per value class remain | yes, canonical only | **Desirable improvement** (CANONICAL-FORMS) |
| quotient signs (P2): `x / -2`, `(z ** 2) / -4`, `-((2 * (y * z)) / -0.5)` | residues present, stable | yes, canonical only | **Desirable improvement** (CANONICAL-FORMS) |
| `scfactneg` factoring | kept on master; lost only under the QC variant | no | **Obsolete** as a blocker |
| `scfactneg` cost | quadratic on master (below) | as optimization | OPTIMIZATION-BACKLOG |
| effects#3102 | master gives `… + (2 * z)`; QC gave `… + (0 - (-2 * z))`; values, calls, order, exceptions identical | no | **Obsolete** (structural, no contract violated) |
| `nested#1888`, `gen#3759` | one call | no | **Already fixed** |

### F.4 Sign representations today (brief J4)

| Path | Additive sign | Negative coefficient | Outer negation | Sign in numerator | Sign in denominator |
|---|---|---|---|---|---|
| `CanonicalizeAdditiveTerms` | `IsNegative` per term, `0 - t` form | magnitude grouping (DUAL) | `IsNegatedSum` → `BuildNegation` of the sum | opaque | opaque |
| `NormalizeSubtractedCoefficients` | moves a subtraction into the coefficient | yes | — | — | — |
| `OrientNegativeFactoredProducts`, `MergeOppositeFactorProducts` (N, F3) | orientation of factored products | yes | — | — | — |
| `BuildOrientedNegation`, `BuildNegation`, `TryFoldNegation` | — | folds a negation into a constant coefficient | yes | — | — |
| `NormalizeProductFactors`, `MultiplicativeNormalForm` | — | folded into `DirectCoefficient` | `Negated` flag | folded | folded (`InverseCoefficient` sign) |
| `RebuildMultiplicativeNormalForm` | — | rebuilds `c * …` or `-(…)` by convention §37.7 | yes | — | — |

The multiplicative normal form already treats `-(2 * x)`, `(-2) * x` and `2 * (-x)` as one analytical sign (`Negated` xor coefficient
sign); the additive analysis treats `-2 * x` and `0 - 2 * x` as one (magnitude index). What differs is the **reconstruction**: a lone
negated product rebuilt by `BuildNegation` keeps `-(…)`, a coefficient keeps its sign. The duplication is in the five places that decide the
reconstruction, not in the analysis.

### F.5 Analytical sign (brief J5)

Recognizing `-(2 * x)`, `(-2) * x` and `2 * (-x)` as the same monomial needs no tree rewrite: the term analysis can carry a sign bit
computed from the term's negations and the coefficient's sign (the multiplicative form already computes it), and the factoring can compare
magnitudes (it already does for coefficients). Prototype not needed: J3 shows that every sign form already **factors** alike on master
(`2 * (0 - x) + -(2 * x)` gives `-(4 * x)`; `(-2) * x - 2 * (0 - x)` gives `0`); only the **printed** form differs. The open question is
therefore only the reconstruction contract (where the sign of a lone product goes), which is D-4.

### F.6 `scfactneg` (brief J6)

`measure scfactneg n --unlimited` on `2cdb1a70`:

| n | visits | rule applications | `FlattenAdditiveChain` re-entries | median ms |
|---:|---:|---:|---:|---:|
| 4 | 111 | 50 | 54 | 2.2 |
| 8 | 391 | 130 | 246 | 6.4 |
| 16 | 1,335 | 290 | 1,014 | 17.4 |
| 32 | 4,759 | 610 | 4,086 | 39.1 |
| 64 | 17,751 | 1,250 | 16,374 | 55.4 |

The factoring is **kept** on master (`n = 4`: `(x0 / q) + (-2 * (x3 + (y3 + (x1 + (y1 + (x2 + y2))))))`, one call); the visits grow
quadratically (re-entries of the additive chain ≈ 4n², the refused root offering each crossed node as a chain of its own). The QC variant
lost the factoring at n = 64 and multiplied the visits by about 5.5 (97,906, quoted from §36.7). Functional loss: **QC only**. Cost:
**master**, same nature as L-23 (additive comb whose root is refused), optimization backlog.

### F.7 effects#3102 (brief J7)

`replay effects 3102`: source `2 + ((x - Next()) - ((1E+300 - 1E+300) - ((z * 1) - (z / -1))))`, master
`2 + (x + ((0 - Next()) + (2 * z)))`: values identical on every assignment, `Next()` called once, in the same order, no exception. The QC
form `… + (0 - (-2 * z))` differed only structurally. No contract (S3, effects, exceptions, #732) is violated in either.

### F.8 Conclusion (brief J9)

**SIGN-QC is abandoned as an independent mission.** Its convergence goals are met by FLATTEN-MULT and the later missions; its blockers are
fixed or obsolete; its two remaining goals (L-11 lone negated products, P2 quotient signs) are canonical-form goals of category C, which
belong to the CANONICAL-FORMS axis and should be built on the factor table of §H (an analytical sign at analysis time, one reconstruction
rule), not on the QC candidate, whose cost (`scfactneg`) and review points (§35.10) are tied to rewriting trees. `exp/qc-variants` stays
archived as a record; it should not be rebased.

---

## G. Polynomial factoring (study; no contract is widened)

### G.1 What the engine does today (brief K3 to K9)

| Source | `2cdb1a70` |
|---|---|
| `6 * x ** 3 - 18 * x ** 2 + 12 * x` | `x * (12 + (x * (-18 + (6 * x))))` (Horner; neither `6` nor `(x - 1)(x - 2)`) |
| `x ** 2 - y ** 2` | `(0 - (y ** 2)) + (x ** 2)` |
| `x ** 2 + 2 * x * y + y ** 2` | `(x * (x + (2 * y))) + (y ** 2)` |
| `x ** 2 - 2 * x * y + y ** 2` | `(x * (x + (-2 * y))) + (y ** 2)` |
| `x ** 3 - y ** 3`, `x ** 3 + y ** 3` | unchanged |
| `x ** 3 + 3 * x ** 2 * y + 3 * x * y ** 2 + y ** 3` | `(x * ((3 * (y ** 2)) + (x * (x + (3 * y))))) + (y ** 3)` |
| `(x - y) * (x + y)`, `(x + y) ** 2`, `(x - 1) * (x - 2)` | kept factored (no expansion rule) |
| `2 * x ** 2 - 6 * x + 4` | `4 + (x * (-6 + (2 * x)))` |
| `x ** 2 - 5 * x + 6`, `x ** 2 - 2 * x + 1` | Horner |
| `4 * x ** 2 - 1`, `x ** 2 - 2`, `x ** 2 + 1` | ordered only |
| `a * x ** 2 + b * x + c` | `c + (x * (b + (a * x)))` |
| `x ** 3 - 6 * x ** 2 + 11 * x - 6`, `x ** 3 - 3 * x + 2` | Horner |
| `x ** 3 - 1`, `x ** 3 + 8` | ordered only |
| `x ** 4 - 5 * x ** 2 + 4` | `4 + ((-5 + (x ** 2)) * (x ** 2))` (Horner in `x ** 2`) |
| `x ** 6 - 9 * x ** 3 + 8`, `x ** 6 - 6 * x ** 4 + 11 * x ** 2 - 6` | Horner in `x ** 3`, `x ** 2` |
| `Sin(x) ** 2 - 3 * Sin(x) + 2`, `(a + b) ** 2 - 3 * (a + b) + 2` | ordered only (refused chain, §D.4) |
| `a * x ** 2 + (a + b) * x + b` | `b + ((x * (a + b)) + (a * (x ** 2)))` |
| `a ** 2 * x ** 2 - b ** 2` | `((a ** 2) * (x ** 2)) + (0 - (b ** 2))` |

No identity of K4 is covered. The engine has **no rule that expands** a product of sums or a power of a sum (`(x - 1) * (x - 2)` and
`(x + y) ** 2` are kept), so a factored polynomial is stable (brief K12); the risks of cycles come from the other direction: the global
factoring itself rewrites an expanded polynomial into a Horner form before any recognizer could read it.

### G.2 Detection and representation (brief K1, K2, K8)

The factor table already gives, per term, the coefficient and the multiplicity of each parameter base. A univariate polynomial in `u` is a
chain whose every term is `c_k * u ** k` with `c_k` free of `u`; its sparse representation `k → c_k` is a projection of the table (no new
analysis), built only when one base appears in every non-constant term with distinct multiplicities. With atomic bases (§D.6) `u` may be a
call or a composite atom (`Sin(x)`, `(a + b)`). Independence of a symbolic coefficient from `u` is proved structurally (the base does not
occur in the coefficient's factors, compared by `GroupEquals`), never by a parameter name.

Substitution (K8): the GCD `g` of the non-zero exponents gives `v = u ** g`; the polynomial in `v` is factored and `u ** g` restored. Exact
integer exponents only (the multiplicities are exact `long` values ≤ 2^53).

Ordering (K3): the polynomial recognizer must run **before** `FactorCommonFactors` picks a base (or on the table, not on the Horner
result); the common factors (numeric GCD, minimal power `u ** m`) are extracted first and the remaining polynomial is tested.

### G.3 Exactness (brief K5, K6, L3, L4)

- **Rational roots (degree 2 and 3).** With integer coefficients (doubles holding integers of magnitude ≤ 2^53, converted to `long` or
  `BigInteger`), the rational root theorem gives a finite candidate set `p / q` (divisors of `c_0` and `c_n`); each candidate is tested by
  exact evaluation in `BigInteger` rationals, and the quotient by `(q u - p)` is computed by exact synthetic division. Never a `double`
  root, never a tolerance.
- **Discriminant (degree 2).** `b² - 4ac` in `BigInteger`; a perfect square gives rational roots, a non-square positive gives irrational
  real roots (`Sqrt`), negative gives complex ones. Only the rational case is factored initially; `Sqrt` introduces a new expression and
  rounding, complex roots a new domain: both are owner decisions (K13 levels 6, 7).
- **Symbolic coefficients.** `a * x ** 2 + b * x + c` may change degree when `a = 0`; dividing by `a` or taking `Sqrt(b² - 4ac)` silently
  assumes `a ≠ 0` and a non-negative discriminant: never done without a conditional contract.
- **Floating evaluation.** `(x - 1) * (x - 2)` and `x ** 2 - 3 * x + 2` differ in rounding near the roots (the factored form is more
  accurate), at `x = 1` the factored form gives `-0.0` where the expanded one gives `+0.0` (a `signedZero` difference), and overflow happens
  at different magnitudes (`x ** 2` overflows at `1.3e154`, `x - 1` does not). These are new differences of the S3 classes `rounding`,
  `signedZero` and `extreme`; S3 grants the reassociation latitude to factoring, but a polynomial factorization is a stronger rewrite than a
  reassociation and must be accepted explicitly (D-5).
- **Types.** Initially `double` only (the factorable family is `double`-centric for quotients; integral division truncates; `decimal`
  throws on overflow; checked, lifted, custom operators are never admitted).

### G.4 Degree 3 (brief K7)

Strategy: common factors, then the identities `u ** 3 ± v ** 3`, then the rational root test, exact division, and the degree-2 factoring of
the quotient. Cardano's formulas are **not** proposed: they introduce cube roots of possibly complex values and nested radicals, they do not
improve a symbolic simplifier's results on the cases that matter (rational roots), and they would add a numeric contract of their own.

### G.5 Factoring is not solving (brief K11)

Solving `P(x) = 0` needs domains, multiplicities, complex roots and conditions on symbolic coefficients; it is a separate feature, outside
`ExpressionSimplifier`. Nothing in this study adds an API.

### G.6 Levels for the owner (brief K13)

| Level | Scope | Types | Hypotheses | Risks | Depends on | Tests |
|---|---|---|---|---|---|---|
| 1 Common factors (numeric GCD + minimal powers) | all factorable chains | `double` (integral values ≤ 2^53), possibly integral types | exact integer GCD | many changed outputs | §H step 2 | campaign diff, BigInteger oracles |
| 2 Remarkable identities (`u² - v²`, `(u ± v)²`, `u³ ± v³`, cube of a sum) | atoms and parameters | `double` | exact integer coefficients | rounding, signed zero at roots | level 1, atomic bases | S3 matrix per identity |
| 3 Degree 2 exact (rational roots) | univariate, integer coefficients | `double` | BigInteger discriminant | as level 2 | level 1 | rational-root oracle |
| 4 Degree 3 exact | univariate, integer coefficients | `double` | rational root + exact division | as level 2 | level 3 | idem |
| 5 Substitution `u ** g` | as 3 and 4 | `double` | exact exponents | restoring `u ** g` | levels 3/4 | idem |
| 6 Symbolic conditional factoring | symbolic coefficients | — | conditions (`a ≠ 0`) | silent domain change | a conditional contract | — |
| 7 Equation solving | separate feature | — | — | — | out of scope | — |

Recommended: levels 1 and 2 with the FACTORING-COMPLETENESS mission's table; 3 to 5 as one optional POLYNOMIAL-FACTORING mission after an
explicit acceptance of the numeric differences; 6 and 7 not now.

---

## H. Target architecture

### H.1 Solutions compared (brief M1, M2)

| | A — evolve the existing | B — partial sharing | C — new central structure |
|---|---|---|---|
| Kept | `AdditiveTermAnalysis`, `FactoringAnalysis`, `FactorCommonFactors`, `MultiplicativeNormalForm`, pair rules, caches | the same | the normal form; the rest rewritten |
| Modified | `FactoringAnalysis` bases (parameters → inert atomic bases), K walk and domain, admission of sum factors with sub-sum recognition | plus an immutable *term factor summary* produced by the multiplicative normalization of a prepared term and read by the additive analysis | everything that reads factors |
| Removable after proof | P3 extraction, K's `CommonFactors` mode, parts of F3/P1 orientation, possibly M4 / mission B finishings | same | all binary factoring compensations |
| Analyses avoided | the second call's work (R1) | one re-walk of the products of prepared terms | all duplicated walks |
| Contracts affected | S3 latitude (same as C3c), #732 guard reused | same | every one, re-proved |
| Migration risk | low to medium, step by step, each step campaign-checked | medium (lifetime and mutability of a shared summary vs rollback and budgets: the normal form is mutable and charged per analysis) | high |
| Declarative rules | kept; additive pair rules use `FlattenPairRules` | kept | to rebuild |

**Recommended: A, with one element of B deferred.** The structures needed exist; the gaps are domains (K, atomic bases, sum factors) and
one missing recognition (composite groups). A shared mutable normal form is not justified: prepared terms are already in canonical product
shape, so the shallow re-walk of `CollectMultiplicativeFactors` is cheap, and sharing would tie the additive rollback to the multiplicative
budgets. The immutable summary of B becomes worthwhile only if measurements of step 2 show the re-walk matters.

### H.2 Order of the phases (brief M3)

```text
Extraction (Flatten additive, admission of sum factors and atomic bases)
  ↓
Analysis of each prepared term (FactoringAnalysis: coefficient, sign bit, factors, multiplicities of parameters and atomic bases)
  ↓
Additive pair rules on the atoms (declarative preselection, Log, Sin² + Cos²)        ← must run before merging, as on the levels
  ↓
Merge of identical monomials (phase A, linear quotients included)
  ↓
Recognition of composite groups (directed, from the composite factors present)     ← new, bounded
  ↓
Polynomial recognition (optional mission; on the table, before any base is extracted)
  ↓
Extraction of common factors (phase B, numeric GCD if accepted)
  ↓
Targeted reintegration of the new monomial (existing; plus the directed search on its composite factors)
  ↓
Canonical reconstruction (existing; one sign reconstruction rule, CANONICAL-FORMS)
```

The order of the brief is kept, with two changes: the specialized pair rules come **before** the merge (they need the atoms, as the levels
apply them to two operands before any factoring), and the composite-group recognition comes before the common-factor extraction (it creates
the holders the extraction then merges).

### H.3 What it reduces (brief M4, M5)

- one admission family for coefficients and chains (the coefficient of a binary factoring is finished by the same canonicalization as a
  chain, within the same bounds), so K's special domain, its `CommonFactors` mode and the P3 extraction become redundant for the shapes the
  chain admission covers;
- one sign reconstruction rule instead of five orientation places (CANONICAL-FORMS);
- the second call of 25 of the 47 cases.

No new compensating layer is proposed: every step replaces a compensation by a domain of the existing global path.

---

## I. Migration plan

Three development missions and one optional mission; each is one pull request (or a short series), each is validated by the reference
campaign (`stability`, `stabilitybind`, `s5`, `signs`, four policies) against the previous head, the families of §K and mutations of its
own decisions.

| # | Mission | Axis | Content | References closed | Depends on |
|---|---|---|---|---|---|
| 1 | **CONVERGENCE** | CORRECTNESS / FACTORING-COMPLETENESS | R2 (`/ 1` of special-constant divisions, one finishing), R3 (planned here as a refusal of negative integer exponents in the factorable admission; done by M1 as the recognition of the prepared reciprocal, the first option of its brief, `SimplifierFlatten.md` §42.2), K rewritten as one bounded walk (absorbs L-19) admitting inert calls and small non-atomic inert terms with an order-and-merge finishing (prototypes K and KM, §N), common-factor search kept to atomic terms (diff#3627), quotient numerators offered to the same finishing (gen#3666; deferred to M2 by M1, §42.5) | measured: 47 → 39 with the prototype KM alone (§N.3); projected for the mission: 47 − 19 − 3 − 8 = 17 (a target, measured 17 by M1); L-12 partly, L-19, E family | none |
| 2 | **FACTORING-COMPLETENESS** | FACTORING-COMPLETENESS | atomic bases with multiplicities in `FactoringAnalysis`; sum factors admitted **with** the directed composite-group recognition (§D.5) and its multiplicative counterpart (L-16c); additive pair rules preselected by `FlattenPairRules` (relaxes the one-call and parameter-argument refusals); `(x + y) * a - (x + y)` parity; optional numeric GCD (D-3); then the proof-based removal of the compensations of §H.3 | L-12, L-14 residual, L-16c, H1, the p3 families needing common factors | 1 |
| 3 | **CANONICAL-FORMS** | CANONICAL-FORMS | analytical sign in the term analysis, one reconstruction rule for lone negated products and quotient signs | L-11, P2 (SIGN-QC goals) | 2 (table), D-4 |
| (4) | **POLYNOMIAL-FACTORING** (optional) | POLYNOMIAL-FACTORING | levels 1–2 can ride on mission 2; levels 3–5 here | — | 2, D-5 |

**Status of mission 2 (M2, `SimplifierFlatten.md` §43).** Done: the common factors of the factored coefficient (H), the numeric GCD over
whole factorable chains and the holders of a symbolic factor (D, D-3), the multiplicities of inert call bases (B), the dispersed sum factors of
§D.5 with the reintegration of §E.5 (E, G6), the `(x + y) * a - (x + y)` parity, L-17 (gen#3666), H1 (every grouping of
`x`, `y`, `a*(x + y)`); the KM sub-sum guard reduced, P3, F3, P1 kept, N and F left to mission 3. Not done: sums as first-class factors (D-2:
the directed recognition alone, no prototype S), the multiplicative counterpart (L-16c open), the L-14 residual, the additive pair rules of
`FlattenPairRules`, powers of composite bases. The stability corpus goes from 18 to 11 multi-pass cases, all behind the 32-node bound of
the P3 extraction and the H completion (§43.5, R1). Second review (§43.8): the residue constants join the divisor, H no longer makes an
intermediate coefficient a numeric multiple of a sum (`m2coef` smaller than `master`, `p3grow` n = 8 in two calls as on `master`), and the
constant-call guard of H holds on every path (the unshaped coefficients, R10, and the constant calls inside the composite terms of K, (`p3grow` n = 3, 4, 8), L-14 and L-16c go to M2b.

**OPTIMIZATION-BACKLOG** (no mission planned): `scfactneg` quadratic re-entries, L-23, L-18 (by design), L-22 (needs an argument index per
rule), the p3calldag unlimited case; L-19 if mission 1 does not absorb it.

---

## J. Decisions of the owner

Only the arbitrations the engine cannot make by itself:

- **D-1 (mission 1).** Accept that the coefficient of a binary factoring holding calls or small nested sums is ordered and merged in the
  same call (the second call's result now in one call, §N), the common-factor search staying restricted to atomic terms. With small
  nested sums admitted (KM), one differential seed (diff#3627, `float`) moves from `same` to `extreme`: the result is the exact algebraic
  value and no longer overflows where the source does. Options: accept KM (39 multi-pass cases), keep calls only (K: 47 cases, E family
  fixed, no differential change), or keep today's K. *Decided: KM (mission M1).*
- **D-2 (mission 2).** Make sums first-class factors of the global factoring, **together with** the directed composite-group recognition
  (prototype S shows that one without the other regresses). This changes the proof of §13.5 of `SimplifierFlatten.md`. *Mission M2: the
  recognition only (E, G6, `SimplifierFlatten.md` §43.4), sums stay outside the monomials; §13.5 gains the M2 paragraph, its proof unchanged.*
- **D-3.** Numeric GCD of coefficients: none (today), over the holders of a symbolic candidate, or over the whole chain; domain: integer-valued
  `double` ≤ 2^53 only, or the integral types too. *Mission M2: over the whole factorable chain (which covers the holders of a
  symbolic candidate through their residues), integer-valued `double` ≤ 2^53 only; linear chains keep the level-by-level contract (§3).*
- **D-4.** Canonical place of the sign of a lone negated product and of a quotient (`-4 * x` or `-(4 * x)`; `-(x / 2)`, `-0.5 * x` or
  `x / -2`), on which CANONICAL-FORMS depends. SIGN-QC is not resumed.
- **D-5.** Polynomial levels to open (G.6) and acceptance of their new `rounding` / `signedZero` / `extreme` differences.
- **D-6.** Whether the global factoring of a univariate polynomial should keep producing Horner nests when no polynomial factoring applies
  (today's behaviour) or keep the expanded sum.

---

## K. Reproduction

**Environment:** Windows PowerShell 5.1 (the campaign scripts are those of the earlier missions, outside the repository, under
`E:\projets\gm` on the machine of the mission).

| Item | Command / location |
|---|---|
| Reference campaigns | `gm\launch.ps1 -Root <worktree of 2cdb1a70> -Tag af-master -Steps 'stability,stabilitybind,s5,signs' -Nan -NoBuild` (build the harness first: the watchdog of `drive.ps1` reports an empty exit code under this shell) |
| Comparison with #742 | `python gm\compare.py gm\run-rv1 gm\run-af-master` |
| One case | `ExpressionSimplifierAudit.exe trace "2 * sin(x) + 2 * (1 + sin(x))"`, `… case "family:p3call \| n=2"` |
| SIGN-QC named cases | the label files of `exp/qc-variants:tests/ExpressionSimplifierAudit/sign-qc/` with the `case` command (`--seeds 4000 --nested 4000`) |
| `scfactneg` | `ExpressionSimplifierAudit.exe measure scfactneg <n> --unlimited` |
| Probe corpora of this audit | `E:\projets\af\cases*.txt`, results `probe-*.md` |

`NaN` policies (`nanmath`, `nantrust`, `nanaggr`, `permissive`): see §N.4.

---

## N. Prototypes

All prototypes are local changes on branch `exp/af-prototypes` (worktree `E:\wt\af-proto`), switched on by the environment variable
`AF_PROTO`, never part of this pull request.

### N.1 Prototype K — inert calls admitted by K

- **Hypothesis.** The main example needs two calls only because K refuses calls as coefficient terms.
- **Change.** In `HasFewCoefficientTerms`, a term that is a call accepted by `IsFactorableCall` is admitted with the order-and-merge
  finishing (the gen#402 path: no common-factor search).
- **Results.** Every call variant of §D.1 converges in one call (10 templates); the reference campaign: 47 not stable (the same 47), 0 new,
  0 cycle, free and bound; differential, effects, convergence and termination summaries identical to master.
- **Limits.** None of the 47 corpus cases is reached: their coefficients hold calls of sums (`Sin(y1 + y2)`) or products of sums.
- **Conclusion.** The E family is a pure K-domain limit; the fix is safe for that domain.

### N.2 Prototype S — sums admitted as factors

- **Hypothesis.** Admitting a sum factor in `IsFactorableFactor` lets the global factoring solve E and H at once.
- **Change.** `IsFactorableFactor` accepts an ordinary `Add` / `Subtract` of factorable terms (no constant pair).
- **Results.** Regressions on the probe corpus: `2 * x + 2 * (1 + x)` is no longer factored, `2 * Sin(x) - 2 * (1 + Sin(x))` no longer
  gives `-2`, `(x + y) + a * (x + y)` and `2 * x + 2 * y + a * (x + y)` lose their factoring (the binary rules that matched the sub-sum
  are no longer reached), while only one form improves.
- **Conclusion.** The refusal of sums protects the binary rules (§13.5 holds); admitting sums requires the composite-group recognition of
  §D.5 in the same step (D-2).

### N.3 Prototype KM — small non-atomic inert terms ordered and merged

- **Hypothesis.** Most of the 25 R1 cases only need the coefficient to be ordered and merged, not searched for common factors.
- **Change.** In `HasFewCoefficientTerms`, a term of at most 32 nodes of framework arithmetic and runtime calls
  (`HasFewExtractionNodes`) is admitted with the order-and-merge finishing (with K).
- **Results.** Reference campaign with `AF_PROTO=KM` against `2cdb1a70`:

  | Campaign | Master | KM |
  |---|---:|---:|
  | Not stable after one call, free / bound | 47 / 47 | **39 / 39**, 0 new, 0 cycle |
  | Removed | — | `p3nomatch` n = 3, 4, 6, 8; `p3call` (2); `p3calldag` (1); `gen#2566` |
  | Differential | `float` 301 `same`, 220 `extreme` | `float` 300 `same`, 221 `extreme`: one seed changes, **diff#3627** |
  | Effects, termination, S3, canon | — | identical |

  diff#3627 (`float`): master `-1f + (y + ((y / -0f) + (z * ((z * (1f + (0f - x))) + (1f + (z * (-1f + x)))))))`, KM
  `-1f + (z + (y + (y / -0f)))`. The KM form is the exact algebraic value (`(z - x z) z + (1 - (z - x z)) z = z`), so the new difference
  is of the `extreme` class (the source overflows for large `z`, the simplified form does not), inside the latitude S3 grants to the
  global factoring, not a `VALUE` difference. It is exactly the case that made K refuse non-atomic terms: the merged coefficient is
  factored by the next canonicalization of the chain in the same call. Whether this `extreme` difference is acceptable is D-1.
- **Limits.** The remaining R1 cases (`p3call` n ≥ 3, `p3calldag`, `p3sum`, `p3shared`, `p3multi`, `p3wide`, `p3grow`, `p3nested`,
  `p3callsame`, `gen#3666`) need a **common factor** of the coefficient (`y`, the next `f_k`), which KM deliberately does not search;
  they belong to mission 2 (sum factors with composite-group recognition, so that the coefficient is factored by the chain's own global
  factoring rather than by K).
- **Conclusion.** Ordering and merging a small inert coefficient in the same call is safe for values and effects and removes 8 of the 25 R1 cases;
it is the content of mission 1, subject to D-1 for the single extreme difference. *(Measured on the prototype; mission M1 took KM back with
a sub-sum guard and reproduced these 8 cases and the single `extreme` seed, `SimplifierFlatten.md` §42.3.)*

### N.4 `NaN` policies

The four other policies (`nanmath`, `nantrust`, `nanaggr`, `permissive`) were replayed on `2cdb1a70`: their stability summaries, free and
bound, are identical to master's default policy (47 not stable, same distribution) and to the review run of #742. None of the three root
causes depends on the `NaN` policy.

## O. Follow-up: consolidation (M2b, M3, Flatten C1, M4)

The open items of §D–§J after M2 were taken by the consolidation branch (`SimplifierFlatten.md` §44–§48):

- **L-16c** (§H, the multiplicative counterpart of the composite-group recognition): fixed by `RecognizeCompositePowerBases`, a directed
  lookup over the atoms of a `MultiplicativeNormalForm` bounded like the other indexes (8 parts, 16 powers), the grouping of equal bases
  doing the merge (no second engine). `(a * b) ** x * Sin(z) * (a * b)` gives `((a * b) ** (1 + x)) * Sin(z)` in every association.
- **L-14 residual** (§C table): fixed by the inverse bases (`IsInverseMultiplicity`): the `1 / b` of the quotient expansion is a
  multiplicity of the base `1 / b`, inside residue sums; `(a / b) ** 2 + a / b` gives `(a * (1 + (a / b))) / b`.
- **D-2** (no sum as a first-class factor): relaxed in a directed way only, for integer powers of small sums with their sum factors
  (A4); chains of sum factors alone keep the refusal.
- **D-3 on linear chains**: delivered opt-in; turning it on breaks the Flatten ≡ level by level invariant (§46.2), an arbitration.
- **Canonical signs** (§I, L-11): a negative coefficient absorbs a negation; the full "sign in the coefficient" convention is measured
  (65 pinned tests, DUAL forms of sums) and left to the owner (§45).
- **Polynomial factoring**: built as an opt-in projection of the chain (D1), not as a second factoring of the general chains (§47).

Correction: the `m2coef` sizes of §43.6 before review R9 (27 → 33, 35 → 57, 43 → 81 nodes) are superseded by the R9 results (15, 19,
23 nodes, smaller than `master`).
