# Flatten rule of `ExpressionSimplifier` (PR B)

Status: first n-ary treatment of the simplifier, restricted to the *linear additive chains*; §11 describes the shared metadata of mission C3a, §12 the term analysis and the spine chains of mission C3b, §13 the global factoring of mission C3c, §14 the stabilization of mission C3d, §15 the trigonometric rule and the linear quotient chains, §16 the grouped quotient chains, §24 the resource bounds of multiplicative DAGs, §25 the audit of the partial sign normalization, §26 the consistency of the finalization and orientation of factorings (K/N/F), §37 the global multiplicative normalization (mission
FLATTEN-MULT-GLOBAL: the second flatten group, `[Flatten(Multiply, Divide)]`). Built on the infrastructure of
[FlattenArchitecture.md](FlattenArchitecture.md) (PR A, `a9ec71ac`). No change to `ExpressionDerivation<T>` or
`ExpressionIntegration<T>`.

## 1. Purpose

Level by level, a sum of `n` terms costs `n - 1` node treatments, and each of them prepares its operands, dispatches the
additive rules, runs the factor comparisons of `AdditionOfEqualsElements` / `SubstractionOfEqualsElements` (each comparison
simplifies both operands again through the comparer) and canonicalizes the whole sub-chain. On a left-associated chain the
sub-chain grows by one term per level, and the comparer simplifies a canonical chain that is not a fixed point of the
subtraction rules (S5A-12): `x0 - x1 - ... - x15` with free parameters is refused by the default budget.

The flatten rule treats a whole chain at once: the terms are prepared once, and the canonicalization runs once.

## 2. B0 audit: the level by level pipeline

For a binary node `e`, `TransformCore(e)` does, in this order:

1. `PrepareExpression(left)`, then `PrepareExpression(right)`: for the simplifier, `FoldNaNOperand(TransformCore(child))`.
   The children are therefore complete results, canonicalized and `NaN`-folded, before the node sees them.
2. The node is rebuilt from the prepared children (`CopyBinaryExpression`).
3. The candidate rules of the node type run in plan order; the effect gate (`AllowsRules`) is asked once, when the first
   candidate matches. The first rule that returns a result ends the treatment: **no finalization, no canonicalization**.
4. Otherwise `FinalizeExpression`: for an ordinary `Add`/`Subtract` of a type whose operator cannot throw,
   `CanonicalizeAdditiveExpression(left, right)`, which collects the terms of both prepared operands (`CollectAdditiveTerms`,
   through ordinary `Add`, `Subtract` and `Negate`), pins the terms that are not inert, drops zero constants, aggregates the
   constants when the level holds at least two of them, sorts (stable), groups, cancels and rebuilds a right-associated chain.
5. The result goes back to the parent, whose `PrepareExpression` applies `FoldNaNOperand` to it.

Consequences that matter for an n-ary treatment:

- **The result of an inner node is what its parent's rules match.** A canonical sub-chain is an `Add` node (or `0 - t`, a
  `Subtract`); a single term, a constant or a product can also come up when terms cancel.
- **A rule result is not canonical.** `SubstractionWithAddition` returns `(a - b) - c` as built; the factoring rules return
  `(a + b) * k`; `AdditionWithZero(t, 0)` transforms `t` again.
- **The sort is stable and free parameters tie** (S4: two free parameters of one type have no order), so the order of tied
  terms is the order in which the level collected them, which depends on the grouping and on the rules that ran below.
- **Constants are aggregated per level**, only when a level holds two of them.

Hence the level by level result of a chain is *not* a function of its signed terms: `a + a` is `2 * a`, `a + (b + a)` is
`(a + a) + b`; `2*a + 2*b` is `(a + b) * 2`; `a - (b + c)` is `(a - b) - c`; `(c - b) - a` is `(0 - b) + ((0 - a) + c)` and
simplifying that again gives `(0 - a) + ((0 - b) + c)`; `((a + 5) - 5) - 3` is `(0 - 3) + a` while `(a + 5) - 8` is `-3 + a`.

### 2.1 Rule matrix

`L'`, `R'` are the prepared operands of the node. "Linear chain" is defined in §3.

| Rule (plan order within its node type) | Operands it needs | Compares? | May run user code? | What it does to evaluations | On a linear chain |
|---|---|---|---|---|---|
| `AdditionWithZero` (2 overloads) | one zero constant | no | no | drops the zero; `(t, 0)` re-transforms `t` | never matches: no zero constant term, no pair of constants, no sub-chain cancels to zero |
| `SubstractionWithZero(t, 0)` | zero constant on the right | no | no | drops the zero | never matches |
| `SubstractionWithZero(0, t)` | zero constant on the left | no | no | builds `-t` and transforms it (then `AdditionWithNegate` reorders the parent) | never matches: the `0 - t` of a canonical operand is not the left operand of a subtraction node of the source |
| `AdditionOfConstants`, `SubstractionOfConstants` | two constants | no | no | folds | never matches: no node has two constant operands, and a sub-chain with a parameter never collapses to a constant |
| `AdditionWithNegate` (2), `SubstractionWithNegate` (2) | a `Negate` operand | yes (`EqualsKeepingSimplifiedForms`), then `TransformCore` or the prepared-operand entry | yes, through the comparer | merges (`t + (-t)` → `0`), re-transforms | never matches: a negation is not crossed and is not a linear term; no rule builds one |
| `NegateWithSubstraction` | `Negate` root | no | no | re-transforms | not a chain root (`Negate` is not declared) |
| `SubstractionWithAddition`, `SubstractionWithSubstraction` | `R'` is `Add` / `Subtract` | no | no | regroups without canonicalizing; the second swaps two terms | never matches: no subtraction has a crossed right operand, and a prepared term is never additive |
| `LogarithmSimplification*`, `AdditionOfCos2andSin2Number` | calls, powers | yes | yes | merges calls | never matches: no call, no power |
| `AdditionOfEqualsElements`, `SubstractionOfEqualsElements` | any | up to 6 comparer equalities on `{1 or factor} × {1 or factor}` | yes, through the comparer | merges equal factors (`a*x + b*x`), cancels (`t - t`) | runs and **always declines** (§3.2); its comparisons are the cost the flatten rule removes |
| Finalization (`CanonicalizeAdditiveExpression`) | — | structural keys, group equality | group equality of custom constants | reorders inert terms, aggregates constants, cancels | the only transformation of every level; composes into one global canonicalization (§3.3) |

No historical rule is removed: the level by level path, the derived simplifiers and every chain that is not linear use them
unchanged.

## 3. Linear chains

A chain rooted at an ordinary `Add` or `Subtract` node is **linear** when (`ExpressionSimplifier.IsLinearChain`):

1. its type is `double`, `float`, `int`, `long`, `uint` or `ulong`, and every crossed node is an ordinary operator
   (`IsOrdinaryBinaryArithmetic`); the crossed nodes are the `Add` and `Subtract` nodes the default `CanFlattenThrough`
   accepts (no operator method, intrinsic non-nullable result type), so `decimal`, checked, lifted and user-defined
   operators are operands, and a `Negate` is an operand too (it is not declared);
2. no `Subtract` has a crossed right operand, and no crossed node has two constant operands;
3. every term is a **linear term**: a parameter; a finite non-zero constant (a boxed primitive of exactly the chain type); or
   an ordinary product of a parameter by another parameter, or by a finite constant other than `0`, `1` and `-1`;
4. no parameter occurs twice in the chain (as a term or as a factor), no constant coefficient value occurs twice, and no
   coefficient equals a constant term;
5. the chain holds at most two constant terms.

### 3.1 Preparing a linear term

A parameter and a constant are their own preparation. A product `c * x`, `x * c` or `x * y` is prepared by the
multiplicative rules into a product (`Multiplication(left, const)` commutes the constant first; the zero and one identities
do not match; `MultiplicationOfEqualsElements` compares two distinct operands and declines; the finalization orders the
factors). No user code runs, nothing throws, and the prepared term is never a sum, a difference, a negation or a constant.
The `NaN` fold cannot apply (no non-finite constant).

### 3.2 No rule applies at any level

By induction on the levels, with the matrix above. The only rule that runs is the factoring rule, and its comparisons fail:

- two operands of one node never hold the same parameter (condition 4), and the comparer's simplifier never introduces a
  parameter, so `L'` and `R'`, or a factor of one and the other operand, cannot simplify to equal trees;
- a constant coefficient is compared with another coefficient (distinct values), with a parameter, or with a constant term
  (distinct from every coefficient);
- the constant `1` the rule supplies for an operand that is not a product is compared with a factor, never `1`; an operand
  that is the constant `1` makes the rule decline before any comparison.

Nothing cancels (no repeated parameter), so a sub-chain with `k` non-constant terms keeps `k` groups, and every group holds
one term.

### 3.3 The per-level canonicalizations compose

Every level therefore ends with `CanonicalizeAdditiveExpression` on its two operands. Its result is rebuilt from one-term
groups in sorted order (`t` or `0 - t`), and the parent collects it back in that same order. A stable sort of the
concatenation of two stably sorted lists is the stable sort of the concatenation of their sources, so by induction the root
orders the terms as one stable sort of the source order does. The key comparer is the same at every level (one lexical
scope: a chain never crosses a binder).

Constants: with at most two constant terms, the level where the second one arrives is the only aggregation, with the two
constants in source order, exactly as one aggregation of the whole list does. With three or more it differs (found by the
differential campaign): a floating-point sum depends on the grouping, and when the first two cancel the third stays alone
and is not rewritten (`0 - 3` instead of `-3`).

So the level by level result is `CanonicalizeAdditiveTerms(prepared terms in source order)`, which is what the rule returns.
The helper is the body of `CanonicalizeAdditiveExpression`, extracted without change; both paths share it.

### 3.4 What is refused, and what is still accepted below it

Everything else is refused before anything is prepared: a repeated parameter (`a + a`, `a*b + a`, a shared sub-chain), equal
coefficients (`2*a + 2*b`), a coefficient equal to a constant term (`2 + 2*a`), a zero, `NaN` or infinite constant, the
coefficients `0`, `1`, `-1`, a subtracted group (`a - (b + c)`), a pair of constants (`a + (1 + 2)`), a third constant, a
negation, a call, a power, a division, a conversion, a nested product, any node with effects, `short`, `ushort` and
`decimal` chains.

A refused chain is transformed from its root exactly as before, and **the chains below it are offered in turn**: in
`(x0 - x1 - ... - x9) + Sin(y)` the root is refused and its left operand is a linear chain of its own. This also applies to
the additive nodes the rules rebuild and transform again (`a - (-b)` → `a + b`), and to the trees the comparer simplifies.

**Limit: the decision is all or nothing per chain root.** One term that is not linear, or one repetition, anywhere in the
chain sends the root to the level by level treatment, with its historical cost; only the linear sub-chains *below* the
refused node are treated at once. On a left-associated chain whose last term is the offending one, the whole prefix is a
linear sub-chain and most of the gain remains; when the offending term comes first, or when the repetition is far from
the start, the levels above the repetition pay the historical cost. Example: the S5 family `p`
(`100*x0 - x1*3 - 4*x2 - ...`, coefficient `i + 2`) repeats its first coefficient at term 98: up to 97 terms it is
accepted (linear cost), from 99 terms the levels above term 98 are treated as on `master`, whose cost on this family
grows too fast for 256 terms to finish in hours (measured: stopped after three hours on the branch; the same tree is not
expected to be faster on `master`). Splitting a refused chain into maximal linear runs is the natural next step and is not
part of this PR: it changes which terms are canonicalized together, so it needs its own proof of compatibility.

## 4. Mechanism

- `[Flatten(ExpressionType.Add, ExpressionType.Subtract)] private Expression? FlattenAdditiveChain(Expression source,
  FlattenedTerm[] terms, FlattenRuleDispatcher dispatcher)`: prepares each term once, in source order, with
  `PrepareExpression` (transformation, then `NaN` fold), collects it with `CollectAdditiveTerms`, and returns
  `CanonicalizeAdditiveTerms`. It never declines. Since the dispatcher mission it receives the dispatcher of its group, the
  additive signature rules of the plan, which the anchored fallback uses (§10.3, [FlattenArchitecture.md](FlattenArchitecture.md) §21.6).
- `FlattenAdmission(root)` (new engine-internal hook, see [FlattenArchitecture.md](FlattenArchitecture.md) §5): the built-in
  simplifier admits the linear chains only. The test is one iterative walk of the crossed nodes that stops at the first
  refusal, reads framework operators and leaves by type tests only (an extension node is never read, an operator method
  is only tested for provenance), counts one structural visit per node, and is linear in the distinct nodes of a shared DAG.
- The effect gate is not asked for the built-in type: a linear chain only holds parameters, primitive constants and ordinary
  products under operators that cannot throw, a subset of what `ExpressionEffectAnalysis.HasInertOperands` proves inert (a
  test asserts it on every accepted chain of the differential corpus). The gate analyzes the operands recursively, which
  would bound the depth of an accepted chain by the execution stack.
- A chain that is not admitted reports `RuleRejected` with the new reason `ExpressionRuleRejection.ChainNotAdmitted`
  (detailed trace) and is not extracted.

### 4.1 Derived simplifiers

The rule is `private`. `BuildPlan` scans `GetMethods(Public | NonPublic | Instance)` of the concrete type, which does not
return the private methods of a base type: the plan of a derived simplifier holds no flatten rule, and its
`PrepareExpression`, `FinalizeExpression`, own rules and hiding rules see every node as before. A derived simplifier that
declares its own `[Flatten]` rule opts in for itself, and keeps the effect gate as its admission. No public extension point
was added. The comparisons a derived simplifier triggers still simplify with the built-in type (as before), which now
flattens the linear chains it meets; results are unchanged.

### 4.2 Policies

The operands of a linear chain are inert: the gate admits every rule on every node of it under every
`ExpressionSimplifierOptions`, no audited rule runs outside the gate, and the `NaN` fold of a non-default policy keeps the
historical decision on inert arithmetic. The rule is therefore policy-independent; `AuditedRules`, `CanDiscard`,
`CanRepeat` and `CanReorder` are untouched.

### 4.3 The prepared-operand entry

`TransformCoreWithPreparedOperands` (two calls, both in `AdditionWithNegate`) still does not go through the flatten path:
it runs the rules and the finalization of one rebuilt `Subtract` node on operands that are already prepared. It is only
reached from a node with a `Negate` operand, which is never part of a linear chain, so no accepted chain depends on it, and
its results are those of `master`. It was left unchanged on purpose: routing it to the flatten path would hand prepared
operands to a rule that prepares its terms.

A rule that calls `TransformCore` on a rebuilt additive node (`SubstractionWithNegate`, `NegateWithSubstraction`,
`AdditionWithZero`, the difference of `AdditionWithNegate` when no form is reused) offers that node as a chain: its operands
are prepared results, so it is linear only if they are linear terms or linear sub-chains, and then §3 applies to it as to a
source chain (preparing a prepared linear term again is what the level by level path does too).

## 5. Budgets and depth

Not identical to `master`, by design: the rule removes work.

| | Level by level | Accepted linear chain of `n` terms |
|---|---|---|
| Transformation visits | `2n - 1` node treatments, plus every treatment of the comparer simplifications of the factoring probes | `1 + ` the preparation of each term (`n + 1` for parameters and constants) |
| Structural visits | keys, comparisons, hashes and effect analyses of every level, and of every comparer simplification | admission walk (`n - 1`), extraction (`2n - 1`), then the keys, sort and grouping of one canonicalization |
| Execution stack | one recursion per level, and the recursive effect analysis | constant |

- Every piece of work is still counted, in the session of the operation; a refusal is never absorbed; the instance is
  reusable after a refusal (security tests, just above each limit).
- `MaxDepth` and `MaxNodes` are validated before any rule, as before: a chain deeper than 512 nodes is refused by the
  default limits although the rule would treat it without recursion.
- **Refusals that became acceptances.** A chain whose level by level work exceeded a budget and is linear is now accepted
  (`x0 - ... - x15`, free parameters: 1,960,419 visits on `master`, 17 now). The reverse does not occur on an accepted
  chain. A chain that is not linear keeps its level by level counters, minus the work saved on the linear chains below it
  and in its comparer simplifications.
- The statement of `SimplificationPolicies.md` that the default policy keeps the historical *resource consumption* holds for
  the policy mechanism; it does not describe this rule, which lowers the consumption of the linear chains under every policy.

## 6. Compatibility

Under every policy, for the built-in type: same result trees (structure, types, constants, parameter instances) for the
first and the second pass, same user-code calls in the same order, same exceptions, as `master` `a9ec71ac`, except the
resource refusals that became acceptances (§5). Derived simplifiers: unchanged, counters included, except for the work of
the comparisons they trigger. Traces of the built-in type differ on the chains concerned (one treatment per chain, the
flatten rule as the applied rule, `ChainNotAdmitted` rejections at the detailed level).

## 7. Validation

Reference: `master` `a9ec71ac` in a separate worktree, same machine, runtime and configuration.

- **Differential corpus** (a dedicated harness, the same deterministic corpus simplified by both checkouts, compared line by
  line): every tree of two terms over a pool of twenty linear and non-linear terms for `double`, `float`, `int`, `long`,
  `uint` and `decimal`, every tree of three terms and every assignment of `+`/`-` for `double` and `int` (96,768 trees), and
  seeded random trees of two to twelve terms, left, right, random and mixed groupings, free, lambda-bound and wrapped under
  another node, with linear terms, repeated parameters, zero/one/`NaN`/infinite constants, negations, calls, powers,
  divisions, checked nodes, unknown calls and logged custom constants. Compared: the result of the first and of the second
  pass, the exception, the number and the ordered log of the user `Equals`/`GetHashCode` calls, the number of effectful
  calls. **460,008 cases under the default policy: 0 difference.** 109,008 cases under each of four other policies (trust,
  aggressive, no exception preserved, permissive) and with a derived simplifier: 0 difference.
  The first run of this corpus found the three-constant divergence of §3.3 (4 cases out of 154,008), which narrowed
  condition 5.
- **S5 campaigns** (`tests/ExpressionSimplifierAudit/run-audit.ps1`, 1,000 seeds, 1,000 nested compositions, default
  policy): `canon`, `comparer`, `diff`, `effects` and `s3` are byte-identical. `converge` (64,420 cases): the first pass,
  the last pass, the category and the sizes are identical; only the list of rule names applied by the second pass differs
  (`FlattenAdditiveChain` appears in 8,419 cases). `terminate` (63,270 cases): classes, exceptions, results and output sizes
  are identical; the counters differ: 739,669 treatments on `master`, 618,329 on the branch (−16.4 %), fewer in 12,719
  cases, more in 2 cases (at most +7; not investigated further), trace depth lower in 4,349 cases and never higher.
- **Suites**: `UtilsTest.Unit`, `UtilsTest.Security` and `UtilsTest.Functional` pass.
- **Mutations** (applied one at a time, then removed): a term prepared twice, the terms in reverse order, the signs ignored,
  the admission always granted, a call accepted as a term, repeated parameters, a third constant, a subtracted group, zero
  and non-finite constants, equal coefficients, a pair of constants, the gate of derived simplifiers removed: each makes
  at least one test of `ExpressionSimplifierFlattenTests` fail. One mutation survives because it is equivalent: preparing
  the terms with `TransformCore` instead of `PrepareExpression` (no linear term can hold a `NaN` operation). The mutations
  of the brief about `decimal` and about the prepared-operand entry have nothing to mutate: `decimal` chains are not
  crossed, and that entry is not on the flatten path.

Tests whose input was a linear chain used as a vehicle were given another vehicle, with the same assertions (see the PR
description): two tracing tests, one comparer diagnostic test, and the budget tests of `UtilsTest.Security` that relied on
the S5 families `g` and on a left sum of 100 parameters to exhaust a budget. `S5A12` and `S5A08` of the deep-audit tests now
pin the level by level growth on a derived simplifier, respectively a lower budget, and the new behavior of the built-in
type.

## 8. Measures

Release, .NET 9, x64, affinity `0x14`, high priority. A = `master` `a9ec71ac`, B = a copy of the A binaries (A/A
control), C = this branch; BenchmarkDotNet in-process, 8 warm-up and 20 measured iterations, one process per variant and
round, three rounds in rotated order (A B C, B C A, C A B). Figures: median of the three round means.

**Noise.** The A/A control is the limit of what can be read: B differs from A by −0.8 % to −37 % (median), and by up to
±45 % within one round (round 1, where A ran last, was about 30 % slower for every case). Time differences below that
band are not significant; allocations are deterministic and are.

| Case (`n` terms) | Linear? | A time | B vs A | C vs A | A alloc | C alloc |
|---|---|---|---|---|---|---|
| `sumL` 16 (left sum of parameters) | yes | 2.14 ms | −7.0 % | **−99.7 %** | 2,497 KB | 11 KB |
| `sumL` 64 | yes | 419 ms | +1.2 % | **−99.99 %** | 433,883 KB | 40 KB |
| `sumR` 64 (right sum) | yes | 26.0 ms | −4.7 % | **−99.9 %** | 26,431 KB | 38 KB |
| `sumB` 64 (balanced sum) | yes | 9.08 ms | −3.5 % | **−99.7 %** | 9,745 KB | 39 KB |
| `sumLbound` 16 (lambda-bound) | yes | 2.13 ms | 0.0 % | **−99.6 %** | 2,498 KB | 12 KB |
| `subL` 12 (left difference) | yes | 33.2 ms | +4.0 % | **−99.99 %** | 24,545 KB | 10 KB |
| `p` 12 (S5 family `p`) | yes | 3.97 ms | −6.7 % | **−99.4 %** | 2,592 KB | 33 KB |
| `lin` 32 (parameters × coefficients) | yes | 93.1 ms | −13.8 % | **−99.9 %** | 58,254 KB | 105 KB |
| `g` 12 (S5 family `g`) | yes | 13.3 ms | −37.3 % | **−99.3 %** | 9,485 KB | 94 KB |
| `repeatLast` 16 (repeated parameter in the last term) | below the root | 2.21 ms | −7.8 % | **−99.3 %** | 2,496 KB | 30 KB |
| `negsum` 12 (negated sums) | sub-chains | 4.36 ms | −8.5 % | −42.8 % | 4,036 KB | 2,914 KB |
| `poly` 6 (powers) | no | 0.367 ms | −0.8 % | −26.4 % (noise) | 254 KB | 257 KB (+1.2 %) |
| `mul` 16 (product chain) | not additive | 1.25 ms | −7.7 % | −28.0 % (noise) | 827 KB | 827 KB |
| `calls` 16 (unknown calls) | no | 4.49 ms | −6.0 % | +1.0 % | 3,155 KB | 3,155 KB |
| `small` 2 | no | 6.3 µs | −4.6 % | +5.4 % | 4.2 KB | 4.2 KB |
| `subR` 12 (right difference, subtracted groups) | no | 10.1 µs | −1.6 % | −7.6 % | 4.3 KB | 4.2 KB |
| `H` 12 (refused chain) | no | 44.5 µs | −8.9 % | +2.1 % | 33.6 KB | 37.9 KB (+12.8 %) |
| `badFirst` 32 (call in the deepest term) | no | 35.6 ms | −5.3 % | +11.6 % | 32,650 KB | 35,334 KB (+8.2 %) |

- **Accepted chains**: −99 % or better in time and allocations; the cost becomes linear in the number of terms (§5).
- **Refused chains**: same transformation visits, time within the A/A band, allocations +0 to +13 %. The extra allocations
  are the admission walk (its stack and operand sets) repeated for every sub-chain of a refused chain: when the term that
  causes the refusal is the deepest one (`badFirst`), each level walks down to it again, which is quadratic in the depth
  of the chain, like the per-level canonicalizations that the level by level path performs on the same chain anyway.

**Growth** (one process per measure, default limits; `visits` = transformation visits):

| Family | `n` | A | C |
|---|---|---|---|
| `subL` | 12 | 25.1 ms, 39,011 visits | 0.010 ms, 13 visits |
| `subL` | 14 | 189 ms, 263,313 visits | 0.012 ms |
| `p` | 20 | 20.7 ms, 13,240 visits | 0.16 ms, 81 visits |
| `p` | 64 | 3,090 ms, refused (`StructuralWork`) | 0.53 ms, 257 visits |
| `p` | 97 | 12,978 ms, refused (`StructuralWork`) | 1.16 ms, 390 visits |
| `p` | 99 | — | 295 ms, 53,466 visits (coefficient repeated at term 98: refused, level by level) |
| `g` | 16 | 491 ms, 648,607 visits | 0.32 ms, 225 visits |
| balanced sum | 16 | 0.73 ms, 783 visits | 0.013 ms, 17 visits |
| `negsum` | 16 | 22,830 visits, 29.6 MB | 19,612 visits, 18.7 MB |
| `H`, `n`, `z`, `F`, product chains, Horner | 8–16 | — | same visits as A |

**Depth.** On a 256 KiB thread with `MaxDepth`/`MaxNodes` disabled, C simplifies accepted chains of 100,000 terms of every
grouping in about 200 ms; A throws `InsufficientExecutionStackException` from 512 terms on a left sum and exceeds the time
limit on a left difference of 64 terms. A refused deep chain is still a controlled stack refusal (security test).

**Acceptance** (differential corpus, default policy, both passes and the comparer simplifications included): every chain
offered to the rule is accepted, since the admission runs before the offer. 257,220 chains were simplified at once;
55.2 % of the 118,008 cases contain at least one (`double` 48.3 %, `int` 67.3 %, `long` 86.1 %, `float` 80.9 %, `uint`
86.0 %, `decimal` 0 %, the type is not crossed).

**Residual risks.**
- Admission is all or nothing per root: a long chain with one non-linear term (the `p` family from term 98) keeps the level
  by level cost, even on its linear part. Its linear sub-chains below the offending term are still accepted.
- The admission walk is repeated for every sub-chain of a refused chain (allocations above). Addressed by mission C1 (§9).
- A future change of a rule or of the canonical order must keep the proof of §3 valid; the differential corpus and the
  exhaustive grouping test are the guard.

## 9. Refused chains: known refusals (mission C1)

Status: optimization of the admission only. **No admission decision changes**, so no result, user-code call or exception
changes; only the work spent on refused chains decreases.

### 9.1 C0 characterization

A refused root is transformed level by level (§3.4), and every crossed node below it is offered in turn to the admission as
the root of a chain of its own. Each offer walked its chain from its own root, so when the cause of the refusal lies deep
(a call at the bottom of a left chain, a repetition between the last term and a deep one), each level walked down to the
cause again: `n²/2` node visits, and the operand sets rebuilt as many times. The opt-in counters of the admission
(`ExpressionSimplifier.AdmissionStatistics`, a `FlattenAdmissionStatistics` installed by an audit) measured it on
`master` `e47fb957` (C0 commit: the same walk, counters only), one whole simplification per case, `n = 64`:

| Family | Admissions | Walks | Nodes examined | of which re-examined | Cause |
|---|---:|---:|---:|---:|---|
| `sumL`, `sumR`, `sumB`, `subL`, `lin` | 1 | 1 | 63–64 | 0 | (admitted) |
| `repeatLast`, `repeatLastR`, `coefRepeatL` | 3 | 3 | 187 | 62 | repeated parameter / coefficient next to the root |
| `H` | 63 | 63 | 125 | 62 | repeated parameter, two nodes deep |
| `badFirst` (`sin(x0) + x1 + ... `) | 41,727 | 41,727 | 679,056 | 637,329 | call term (the comparisons offer new chains) |
| `sinMidL` | 36,242 | 36,242 | 631,254 | 594,952 | call term |
| `sinLastR` (right, call deepest) | 2,016 | 2,016 | 43,680 | 41,664 | call term |
| `obsFirstL` (unknown call deepest, left) | 63 | 63 | 2,016 | 1,953 | call term |
| `obsMidL` | 33 | 33 | 559 | 496 | call term |
| `obsMidB` (balanced) | 11 | 11 | 109 | 46 | call term |
| `calls` | 41,727 | 41,727 | 41,727 | 0 | call term at each root (refused at the first node) |

Causes, as classified by the walk (`FlattenRefusalCause`):

| Cause | Kind | Inherited by |
|---|---|---|
| chain type, operator not ordinary, term not linear (call or other), pair of constants, subtracted group | local: one crossed node or one term | every chain that crosses that node |
| repeated parameter, repeated coefficient, coefficient equal to a constant, third constant | global: two or three terms | every chain that holds those terms |

Effect boundaries (observable calls) are calls refused as terms: the walk never analyzes effects.

### 9.2 Strategies studied

- **A. Propagating proven refusals** (retained). Every cause of a refusal is inherited by every chain that contains it: a
  local cause belongs to a crossed node that a larger chain crosses the same way (an intrinsic operator has the type of its
  operands); a global cause involves terms that a larger chain holds too, and the sets only grow. The converse is false:
  an admitted chain says nothing about a larger one (`a + b` and `c + a` are admitted, `(a + b) + (c + a)` is not), so
  nothing is inferred from an admission.
- **B. Bottom-up summaries.** Composing per-node summaries (types, parameters, coefficients, constants) would decide every
  sub-chain from one pass, but the offers come top-down (the root first), the summaries either copy their sets (quadratic
  memory) or share them (a mutable structure behind a recorded decision), and the admitted case would pay for summaries it
  never reads. Not retained.
- **C. An operation-local cache of decisions.** Caching every decision by node is not needed: an admitted root is extracted
  and its nodes are never offered again (except through a shared DAG), so only refusals are re-asked; A is that cache
  restricted to proven refusals, filled by the walk that proves them.

### 9.3 Mechanism

- The walk (`IsLinearChain`) is unchanged in its decisions and order. It now reports where the cause lies on the **spine**:
  the path it follows from the root while every node has a single crossed operand, up to the first node with two (whose
  subtree holds everything visited afterwards). A spine node at index `i` contains every operand met at an index at least
  `i`; the walk reports the index of the refusing node (local cause), of the first constant (third constant), or the
  refusing node and the repeated key (repetition).
- On a refusal, `RecordRefusedSpine` follows the spine again and records, in the table of the operation
  (`ExpressionResourceBudget.Session.FlattenRefusals`, an `ExpressionNodeSet`), the spine nodes from index 1 down to the
  smallest index involved: for a repetition, down to the first node that holds an earlier occurrence of the key (each node
  is recorded before its own terms are tested). The root itself is not recorded (it is being decided), nor anything below
  the first node with two crossed operands.
- An offered root found in the table is refused by one lookup, counted as one structural visit.
- The operand sets keep their first four entries inline (`SmallOperandSet`), so a chain refused within its first few terms
  allocates nothing (the `H` family).

**Invariants.**
- Only proven refusals are recorded: every recorded node contains the cause. Decisions are a function of the immutable
  node alone (framework operator nodes, runtime types by reference, boxed primitives, parameter references), so an entry is
  valid in any context of the operation: another instance, a nested operation (a comparison), a DAG occurrence.
- Lifetime: the outermost operation of the thread. The outermost `Exit` drops the table (in `finally`, so after an
  exception too); a nested operation shares it; another thread has its own session. No global state.
- The table is filled and read by the exact built-in type only (a derived simplifier keeps the effect gate).
- No user code: the recording pass reads crossed framework nodes and the linear terms the walk accepted, by type tests;
  keys are compared as the sets compare them (reference for a parameter, value for a boxed primitive). An entry is a node
  reference in an open-addressing table, so no `Equals`/`GetHashCode` of a node ever runs.
- Budgets: the walk counts one structural visit per node as before, the recording pass one per recorded node, each lookup
  one. A budget refusal in the middle of the recording pass leaves a correct table (every entry already proven).

### 9.4 Complexity

| | Before C1 | C1 |
|---|---|---|
| Refused left or right chain, cause at depth `d` | `Σ` walks of every level down to the cause: `O(d²)` visits and set insertions | one walk (`d`), one recording pass (`d`), one lookup per level |
| Repetition at depth `d` with earlier occurrence at `e` | `O(d · e)` | one walk, recording down to `e`, the levels below `e` walked once each as before |
| Refused balanced chain | `O(n log n)` | unchanged (nothing is recorded past the first branching node) |
| Admitted chain | one walk | one walk (no recording, no extra allocation) |

Measured (same counters, C1 `0c3988da`, `n = 64`): `badFirst` 679,056 → 41,727 nodes examined (walks 41,727 → 1,954,
39,773 lookups), no node examined twice; `sinMidL` 631,254 → 36,302; `sinLastR` 43,680 → 2,016; `obsFirstL` and
`obsLastR` 2,016 → 63 (one walk); `obsMidL` 559 → 63; `sinMidB` (balanced) 6,397 → 817; `H` unchanged (125: its cause
is two nodes deep), allocations 211,896 → 186,696 bytes (−11.9 %, the inline sets); admitted chains: same walks, same
allocations (`sumL 64`: 41,304 → 41,256 bytes). On the `p` family past its repeated coefficient (`n = 99`, 100), the
admission is a negligible part of the cost (14,454 → 14,357 nodes examined; the level by level treatment of the levels above
term 98 dominates, 0.3 s and 197 MB for `n = 99` either way): C1 does not change the residual limit of §8.

### 9.5 Accounting changes

- Structural visits: a refused root counts its walk as before, plus one visit per node its recording pass records; a
  recorded node, offered later, counts one visit instead of its walk. Totals therefore decrease on deep refusals and are
  unchanged on admitted chains and on causes next to the root. Transformation visits are unchanged (the admission does not
  transform anything).
- Traces: unchanged (a recorded refusal reports the same `ChainNotAdmitted` rejection).

### 9.6 Validation

Reference: `master` `e47fb957` in a separate worktree, same machine and runtime.

- **Differential corpus** (the PR B harness, extended with a targeted corpus of mission C: a foreign term — `Math.Sin`, an
  observable call, an opaque carrier of a logged constant, a negation, a zero, a square, a group product — at the start, the
  middle or the end; deep repetitions of a parameter, a coefficient, a coefficient equal to a constant; two and three
  constants; shared sub-trees; left, right, balanced and random groupings with both operators, free and lambda-bound):
  487,008 cases under the default policy, 108,008 targeted cases, 138,008 cases under each of the trust, aggressive,
  no-exception-preserved and permissive policies and with a derived simplifier: **0 difference** (results of both passes,
  exceptions, ordered log of the user `Equals`/`GetHashCode` calls, effectful calls).
- **S5 campaigns** (`terminate`, `converge`, `canon`, `comparer`, `diff`, `effects`, `s3`; 1,000 seeds, 1,000 nested
  compositions): byte-identical to `master` (only `environment.txt` differs).
- **Tests.** `ExpressionSimplifierFlattenAdmissionTests` checks every admission decision against a recursive
  transcription of the definition on more than 500 trees (the targeted families of the brief in the three groupings,
  repetitions, shared DAGs, 400 seeded random chains), with the nodes offered top-down in one operation (the table filled
  as the fallback fills it), bottom-up, and one by one; every recorded node is checked to be a refused chain of the tree.
  Other tests pin the walk counts (a deep cause is walked once), the recording of repetitions, the lifetime of the table,
  the opt-in counters, and that a derived simplifier ignores the table. Security tests: the visits are counted and a budget
  refusal in the middle of the recording pass leaves a correct table; a 100,000-term refused chain is recorded on a
  256 KiB stack; hostile nodes (armed extension node, impersonating operator method, constant with counting equality
  members) are never read; tables are isolated between threads.
- **Suites**: Unit, Security, Functional and the ETC Debug job pass.
- **Mutations** (one at a time, then removed): a refusal recorded one node too deep, the table kept beyond the operation, a
  repeated parameter or coefficient accepted, the earlier occurrence of a repetition ignored, the lookup not counted, the
  inline set ignoring its overflow, the third constant reported at the refusing node, the table consulted by a derived
  simplifier, the root recorded before the walk decides: each makes at least one test fail. Removing the freezing of the
  spine index past a branching node, or the stop of the recording pass at a branching node, is not detected alone: each
  protection is sufficient for the other's case; removing both is detected by four tests.

### 9.7 Benchmarks

BenchmarkDotNet 0.14 (in-process emit toolchain, 8 warmup and 20 measured iterations of about 500 ms each, memory
diagnoser), .NET 9, i7-12700KF pinned to two performance cores (affinity `0x14`, high priority). Variants, each frozen
in its own folder and run in its own process: **A** `master` `e47fb957`, **B** a copy of the A binaries (A/A control),
**C** C1 at `ba1adeb6`. Three rounds, the order of the variants rotated between rounds; the figure is the median of the
three round means, the bracket gives the delta of each round against A. Allocations are deterministic.

| Case | A | B (A/A) | C (C1) | Allocations A → C |
|---|---|---|---|---|
| `obsFirstL 128` | 1,280 µs | +2.8 % | **−20.1 %** (−20/−23/−18) | 2,073,190 → 1,588,961 B |
| `obsFirstL 32` | 90.3 µs | +1.3 % | **−16.8 %** (−16/−19/−15) | 134,502 → 105,687 B |
| `obsLastR 64` | 349 µs | +2.7 % | **−22.7 %** (−22/−24/−23) | 530,268 → 407,327 B |
| `obsMidL 64` | 227 µs | +1.1 % | **−7.0 %** (−7/−8/−5) | 352,809 → 322,345 B |
| `sinLastR 32` | 3.26 ms | +0.4 % | −4.6 % (0/−6/−7) | 4,367,288 → 4,050,156 B |
| `sinMidL 32` | 24.6 ms | +0.3 % | −2.0 % (−2/+3/−4) | 32,632,279 → 30,434,806 B |
| `badFirst 32` | 27.6 ms | +0.7 % | −0.8 % (0/−4/+1) | 36,181,944 → 33,899,090 B |
| `H 64` | 182 µs | −0.6 % | −2.2 % (−4/−2/−2) | 211,948 → 186,737 B |
| `p 97` | 189 µs | −1.4 % | +1.4 % | 263,680 → 263,629 B |
| `calls 16`, `mul 16`, `poly 6` | 3.29 ms, 891 µs, 273 µs | +0.7 %, −1.5 %, +0.2 % | −0.2 %, 0.0 %, +2.6 % | unchanged |
| `sumL 16` | 5.01 µs | −1.6 % | **+13.4 %** (+10/+14/+13) | 11,244 → 11,192 B |
| `sumL 64` | 21.0 µs | −2.6 % | **+10.1 %** (+5/+14/+9) | 41,308 → 41,257 B |
| `sumB 64` | 21.1 µs | −1.2 % | **+12.0 %** (+8/+29/+12) | 39,619 → 39,567 B |
| `sumR 64` | 21.5 µs | −3.6 % | +7.1 % (+7/+11/+7) | 39,291 → 39,240 B |
| `subL 12` | 4.47 µs | −0.7 % | **+13.4 %** (+9/+47/+15) | 10,465 → 10,414 B |
| `repeatLast 16` | 16.3 µs | −3.4 % | +9.0 % (+14/+6/+8) | 31,171 → 31,027 B |
| `small 2` | 4.56 µs | +1.5 % | +5.4 % (+5/+8/+4) | unchanged |

The A/A control stays within ±3.6 %. Reading:

- **Deep refusals** (`obs*`, `n` from 32): a gain of 7 to 23 % in every round, well outside the control band, with the
  allocations; on `sin*` and `badFirst` the time is dominated by the level by level treatment (§9.8) and the gain is in
  the control band, while allocations drop by 6 to 8 %.
- **Admitted short chains** (`sumL`, `sumB`, `sumR`, `subL`, `repeatLast`): **a slowdown of 7 to 13 %** in every round, that
  is 0.5 to 2 µs per simplification, outside the control band. The admission of such a chain is one walk of a few dozen
  nodes, so the slowdown is a fixed cost of the walk per term (about 40 ns), not a growth. The likely cause, the inline
  sets comparing every parameter through the virtual `object.Equals` and probing the overflow set twice, was removed after
  this campaign (parameters compared by reference, one probe, same comparisons); a short re-measure could not confirm it,
  the machine having been loaded during it (sustained 30 to 40 % shifts on cases C1 does not touch), and the campaign was
  not repeated. The figures above for admitted chains are therefore measures taken before that fix, not a bound
demonstrated for the current code.
- The control compares identical binaries, so it does not capture the effect of a different build (code layout); a few
  percent on microsecond cases (`small 2`, `poly 6`) are within what such an effect can produce.

### 9.8 Residual limits

- A cause next to the root records nothing (`H`, `repeatLast`): the levels below still walk their own chain, which stops at
  their own cause within two nodes, or admits them.
- Nothing is recorded past the first node with two crossed operands: a refused balanced chain keeps its `O(n log n)`
  walks (`obsMidB`).
- Chains built by the rules or by the comparisons are fresh nodes: their admissions are walked (`badFirst`: 1,954 walks
  for 41,727 admissions), each once.
- The level by level cost of a refused chain is unchanged: C1 removes the redundant admission work, not the historical
  treatment (`p` from 99 terms, `badFirst`).
- Admitted short chains measured 7 to 13 % slower in time (0.5 to 2 µs, same allocations) before the inline-set fix of
  §9.7, which was not re-measured under clean conditions.

## 10. Mixed chains: anchored chains (mission C2)

Status: first treatment of chains that are not linear. Restricted to one family whose level by level result is proven to be
one canonicalization; every other mixed chain keeps the level by level treatment (with the known refusals of §9).

### 10.1 C2 audit: which segments can be treated at once

A refused chain is processed level by level: each level prepares its two operands (the lower level's result and a term),
then runs its rules and its finalization on the prepared node. A treatment of several levels at once must reproduce what
those rules would have done with the operands they would have seen. The categories of segments:

1. **A sub-tree that is itself an admitted chain** (a linear sub-chain below a refused node): already treated at once by
   PR B when the fallback offers it (§3.4). Nothing new to gain.
2. **A path of nodes of the spine** (the levels from the root down to the node that holds a non-linear term): the
   candidates of this mission. Their result depends on the rules that run at each level.
3. **A run of terms that is not a sub-tree** (`x2 + x3` inside `((x1 + x2) + x3) + F()`): never a unit of the level by level
   treatment; regrouping it would reassociate the source. Not treated.
4. **A segment separated by an operation with effects**: the effect gate refuses every rule of a node whose prepared
   operands are not inert; this is what makes category 2 tractable (below).
5. **A segment where a factorization may apply** (`2*x + 2*y`, `x - x`, `a + (-a)`): the factoring and negation rules
   change the structure the parent sees; such a segment keeps the level by level treatment.
6. **A segment whose canonicalization depends on its neighbours** (pinned terms reading mutable state, constants summed
   per level, ties of the stable sort): composable only under the conditions of §10.2.

**Approach A, maximal admitted sub-trees**: already obtained by PR B (category 1); nothing new. **Approach C, incremental
summaries** of the canonical result along the path: it would have to reproduce the rules of every level, including the
comparisons of the factoring rules, whose user code (the simplifications of the comparer, custom `Equals`) runs once per
level and per comparison; a summary that skips them changes the user code, one that runs them is the level by level
treatment. Not retained. **Approach B, segments of a path** (retained) for the segments on which no rule can run at any
level: those where the effect gate refuses every rule.

### 10.2 Anchored chains

A chain rooted at an ordinary `Add` or `Subtract` node is **anchored** when it satisfies every condition of a linear chain
(§3) except that exactly one term, the **anchor**, is not linear, and:

1. the anchor is a static call of a runtime method (`ExpressionReflectionProvenance.IsRuntime`) whose execution is not
   inert for the effect analysis (`ExpressionEffectAnalysis.MethodEffects`: an unknown method, which is observable, or a
   function of the allow-list that may throw, such as `double.Clamp`); `Math.Sin` and the other total functions are inert
   and are not anchors (their rules may apply level by level);
2. the anchor is held by a node of the spine: every node above it has a single crossed operand (`F() + x1 + ... + xN` in
   a left grouping, `x0 + (... + (xN + F()))` in a right one, any comb of the two); the other operand of the anchor's node
   may be a crossed linear chain (`x0 + ... + x50 + F() + x51 + ... + xN`), prepared as a unit;
3. the instance uses the historical admission (`ExpressionSimplifierOptions.Default`): under an explicit policy the audited
   rules may run outside the gate, so the chain keeps the level by level treatment there.

The repetition conditions of §3 apply to the other terms (the anchor is left out of the sets). The test is the walk of §9,
which accepts the anchor when it meets it on the spine; its refusals keep the inheritance of §9.2 (a second anchor refuses
the chains that hold both, an anchor below a branching node every chain above it), so the known refusals stay correct.

### 10.3 Why one canonicalization is the level by level result

Let the **segment** be the nodes from the root down to the anchor's node, and its **operands** the terms of those nodes and
the other operand of the anchor's node, in source order.

1. **No rule runs at any level.** Every node of the segment contains the anchor. Its prepared operands hold the prepared
   anchor (the anchor's node directly, every node above it through the canonical result of the level below, which keeps
   every pinned term). When the prepared anchor is not inert, `AllowsRules` (`HasInertOperands`) refuses the node, and
   the historical admission admits no audited rule outside the gate (`AllowsAuditedRulesOutsideGate` is false): every level
   is its finalization, `CanonicalizeAdditiveExpression` of its two prepared operands (the nodes are ordinary, so
   `CanCanonicalizeCommutativeBinary` and `CanonicalizesOperator` hold).
2. **The canonicalizations compose.** In `CanonicalizeAdditiveTerms`, the anchor is pinned (not inert); when it is observable,
   every term reading mutable state is pinned too (parameters, products), the constants being the only kept terms; when it
   only may throw, the kept terms are the linear ones. Pinned terms keep their collection order and are appended after the
   kept groups, so each level collects the pinned terms of the level below in source order, followed by its own term: the
   pinned list of the root is the source order. The kept terms are distinct linear terms (no repetition, coefficient
   distinct from the constants), so, as on a linear chain (§3.3), every group holds one term, nothing cancels, the stable
   sorts compose, and at most two constants are aggregated once, in source order. A `0 - t` group is collected back as a
   zero (dropped) and `t` with its sign.
3. **The fold of `NaN` changes nothing**: no level has a `NaN` constant operand (the constants are finite).

Hence the result is `CanonicalizeAdditiveTerms` of the collected prepared operands of the segment, in source order, which
`FlattenAnchoredChain` returns.

**Preparation, order, user code.** The operands are prepared once each with `PrepareExpression`, in source order; the
anchor is prepared as a call, its arguments with it, exactly as its node prepares it. The levels only interleave their
canonicalizations, which run no user code here: the anchor is pinned, so it is never keyed, grouped or compared; the
effect analysis reads it by type tests and runtime reflection; the rebuilt nodes read its type, the return type of a
runtime method. Preparing a linear term runs no user code either (§3.1). So the observable order of user code and of
exceptions is the level by level one.

**Fallback.** The proof needs the prepared anchor to be a call of a runtime method that is not inert. The admission only
knows the raw call; if a rule rewrote it (none of the current rules does for an anchor: the probe of the audit found no
case), the rule runs the levels one by one on the prepared operands, from the anchor's node up, then the `NaN` fold of
each child result, as its parent's `PrepareExpression` does: the historical treatment, without preparing anything twice.
Each level is the node rebuilt from its prepared operands, the additive signature rules through the group's
`FlattenRuleDispatcher`, then `FinalizeExpression` when none applies (until the dispatcher mission:
`TransformCoreWithPreparedOperands`, which runs the same candidates, admission and finalization; results and budgets are
unchanged, a trace shows a dispatch treatment per level, without its `Finalize` event). The audit counters can force this path
(`FlattenAdmissionStatistics.ForceAnchoredFallback`); the tests compare it with the level by level treatment on every
anchored case.

### 10.4 What is not treated

- A chain whose non-linear term is inert (`sin(x0) + x1 + ...`, the `badFirst` family): its factoring rules run at every
  level; skipping them requires proving that all their comparisons fail and run no user code. It keeps the level by level
  treatment (and the known refusals of §9).
- Two anchors, an anchor below a node with two crossed operands, a subtracted group, a negated call, a member access or a
  property getter (`MutableGetter()` when it is a property), a call of an instance method, a custom reflection object,
  any repetition among the other terms, a third constant.
- Every chain under an explicit policy (the anchored chains are refused there, and their levels are recorded in a table of
  their own, `FlattenAnchoredRefusals`, consulted by the instances of such a policy only).
- Derived simplifiers (the rule is private).

### 10.5 Validation

Reference: `master` `e47fb957`, same harnesses as §9.6.

- **Differential corpus**: the corpora of §9.6 (487,008 default cases, 108,008 targeted cases holding observable calls,
  carriers and throwing allow-list functions at the start, the middle and the end, 138,008 cases under each policy and
  with a derived simplifier): **0 difference** (results, exceptions, ordered user-code log, effectful calls).
- **S5 campaigns** (`terminate`, `converge`, `canon`, `comparer`, `diff`, `effects`, `s3`, 1,000 seeds): byte-identical
  to `master`.
- **Tests.** `ExpressionSimplifierFlattenAnchoredTests` compares every anchored case with the level by level treatment
  (`LevelByLevelSimplifier`): the anchor at every position, the three groupings and seeded random combs, the forced
  fallback, every policy; other chains holding calls keep their treatment; every user call runs once, in source order;
  an anchored chain is walked once. The admission oracle of §9.6 now transcribes the anchored definition too, with an
  instance under a policy interleaved in each operation. Security tests: visits are counted and the rule is refused just
  above each limit (65 transformation visits for 64 terms); the walk by which the rule collects its segment is counted
  (`4n - 3` structural visits for `n` terms, refused just below and in the middle of that walk, state restored); a
  100,000-term anchored chain, left and right, is simplified
  on a small stack (the level by level treatment is refused by the stack guard there); hostile objects are never read by
  the anchor test.
- **Two PR B tests changed premise.** `a + opaque()` and `a + unknown()` were examples of refused chains; they are
  anchored chains now. They moved to `CallChains_AreAnchored_AndKeepTheLevelByLevelResult`, which checks that their result
  is still the level by level one, and `ObservableEvaluations_AreNeitherDroppedNorMoved` allows the treatment of one call
  under the default policy only, still checking that no evaluation is dropped or moved.
- **Suites**: Unit 14,606/14,607, ETC Debug 343/344, Security 378/381 (the non-executed ones are skipped by design),
  Functional 380/383: two architecture-scan tests fail the same way on a `master` worktree (environment), one named-pipe
  test is a known flake and passes when rerun.
- **Mutations** N1–N13, one at a time: ten are detected. Three survive and are equivalent: preparing the operands in
  another order (only the anchor runs user code, so the order is not observable), dropping the `NaN` fold of the fallback
  (no operand can be `NaN`), and dropping the check that the prepared anchor is still not inert (no rule of the simplifier
  turns an anchor into an inert node; the forced fallback covers that path).

### 10.6 Benchmarks

Same campaign as §9.7, with a fourth variant **D**, C2 at `df0e274b` (before the inline-set fix of §9.7, like C).

| Case | A | C (C1) | D (C2) | D vs C | Allocations A → D |
|---|---|---|---|---|---|
| `obsFirstL 128` | 1,280 µs | −20.1 % | **−98.0 %** (−98/−98/−98) | −97.5 % | 2,073,190 → 48,374 B |
| `obsLastR 64` | 349 µs | −22.7 % | **−95.9 %** (−96/−96/−96) | −94.7 % | 530,268 → 20,122 B |
| `obsFirstL 32` | 90.3 µs | −16.8 % | **−91.1 %** (−91/−91/−91) | −89.3 % | 134,502 → 12,257 B |
| `obsMidL 64` | 227 µs | −7.0 % | **−89.5 %** (−90/−89/−89) | −88.7 % | 352,809 → 44,155 B |
| `obsMidB 64` (balanced, not anchored) | 39.4 µs | +8.2 % | +11.7 % | +3.2 % | 68,116 → 67,482 B |
| other cases | | | | −2.7 to +4.7 % | as C |

The deterministic growth harness gives the same picture: `obsFirstL 128` 4,790 µs and 1.59 MB with C1, 31.9 µs and 48 KB
with C2; `obsMidL` 3,635 → 46 µs; `obsLastR` 8,654 → 31.5 µs. The other cases stay at the C1 level (D vs C within the
±3.6 % control band but for a few microsecond cases, up to +4.7 %, within what a different build can produce, §9.7).

### 10.7 Residual limits

- One anchor only, on the spine, under the default policy; inert non-linear terms (`Math.Sin`) keep the level by level
  treatment, so `badFirst` and `sinMidL` are unchanged by C2.
- A balanced chain with an anchor below its first branching node (`obsMidB`) is not treated.
- **Pre-existing, out of scope:** an armed extension node as an argument of a call throws when the call is prepared
  (`Expression.Call` validates its arguments, which reads them). This happens level by level on `master` too, so C2 neither
  causes nor fixes it; it is a gap of the ETC R4 protection, reported separately.

## 11. Enriched description of simplified terms (mission C3a)

Mission C3 (global simplification of flattened chains; not to be confused with stage C3 of the policy integration of
[ArchitectureC-Audit.md](ArchitectureC-Audit.md)) needs, for every term of a chain, what the simplifier already knows about it:
its structural hash, its canonical-order key and whether it may still change. Stage C3a builds that infrastructure **without
any new simplification**: every result is the one `master` gives.

### 11.1 C3a audit: what each stage knows and recomputes

| Stage | Available | Recomputed today | Can be shared | Cost before | Cost after C3a | Compatibility risk |
|---|---|---|---|---|---|---|
| `TransformCore` / `PrepareTransform` / `TransformPrepared` | the prepared node and its prepared children (`TransformContext`) | nothing | the result only (an `Expression`) | one visit per node | unchanged | none: hot path untouched |
| `PrepareExpression` (simplifier) | the transformed child, after the `NaN` fold | nothing | a state for the instance (`LocallySimplified`) | | unchanged | protected virtual: not modified |
| `TryTransform` / `TryInvokeTransformMethod` | candidates of the node type | effect gate per node (`HasInertOperands`, effect table for large subtrees) | effects: already shared by `Session.EffectCache` | | unchanged | none |
| `FinalizeExpression` → `CanonicalizeAdditiveExpression` | the two prepared operands | collects every term of both operands again (`CollectAdditiveTerms`) | the terms are the instances of the operands' own canonicalizations | O(terms) per level | unchanged | none |
| `CanonicalizeAdditiveTerms`: pinning | terms | `ExpressionEffectAnalysis.Analyze` per term (twice when something is pinned) | effect table (existing) | O(term size) per term per level | unchanged | none |
| `CanonicalizeAdditiveTerms`: keys | terms, scope snapshot | `BuildKeyFromSnapshot` per term, `BuildKeysFromSnapshot` per function argument, **at every level** | key per (node, scope frames) | O(Σ term size) per level, allocated | **one build per node and scopes** in the operation, for the levels that store (§11.2) | none: same key value |
| `CanonicalizeAdditiveTerms`: grouping | ordered terms | `StructuralHashRaw` per term (or per argument of a function-like term) by `GroupBy`, **at every level**; `StructuralEqualsRaw` on equal hashes | raw hash per node | O(Σ term size) per level | **one hash per node** in the operation, for the levels that store | none: same hash value |
| `CanonicalizeMultiplicativeExpression` | factors, scope snapshot | `BuildKeyFromSnapshot` per factor at every level | key per (node, scope frames) | as keys | one build per node and scopes | none |
| `FlattenAdditiveChain` | raw terms, prepared once each | nothing (one canonicalization per chain) | state of the prepared terms | O(n) | unchanged (+ state record) | none |
| `FactorEqualityProbe` (factoring rules) | prepared factors | simplification of both factors through the comparer, memoized per operation (P9, P19d) | already memoized | | unchanged | memo caches validated by S5: not touched |
| `ExpressionComparer.StructuralEqualsRaw` / `StructuralHashRaw` | | full walk each call | hash: root-level reuse only | O(size) | hash reused at the root of a term | none |

The quadratic part of a level by level chain is therefore the keys and hashes of the terms below each level: each level
collects, keys and hashes all of them again, although they are the very instances the level below already keyed and hashed
(a one-term group is rebuilt as the term itself, and `0 - t` is collected back to `t`). That is what C3a shares.

### 11.2 Representation

- `ExpressionMetadataTable` (internal, `Utils.Expressions`): an open-addressing table by node reference, modeled on the effect
  table, held by the resource session (`Session.SimplificationMetadata`) and dropped by the outermost exit. An entry holds
  the raw hash, the key with the scope snapshot it was built under, and a state with the instance that recorded it.
- `SimplifiedExpressionInfo` (internal record struct): `Expression`, `StructuralHash`, `Key`, `State`, assembled by
  `ExpressionSimplifier.DescribeTerm` for the next stages. Effects are not duplicated: the effect table of the session
  remains their only cache.
- Accessors used by the canonicalizations: `GetStructuralHash` (the hash of `GroupBy`), `GetCanonicalKey` and
  `GetCanonicalKeys` (keys of terms, function arguments and factors). Opt-in counters: `SimplificationMetadataStatistics`.
- **What is stored.** Every canonicalization *reads* the table. Only the canonicalizations whose values an enclosing one
  will read again *store* theirs: a level of the level by level treatment that already collected a canonicalized operand
  (more than two terms, or more than two factors). The single canonicalization of a flattened chain (linear or anchored), a
  two-term sum and a two-factor product store nothing: no enclosing canonicalization collects their terms again, and a
  first measure that stored everything cost `a + b` 856 bytes (+34 %) and `linear 32` +55 % allocations for no reuse. A
  state is recorded only in a table the operation already holds, for the same reason. Values that are not stored are
  computed exactly as before.

Strategies compared: changing the engine signatures (`PrepareExpression`, `TransformCore`) to return an enriched value would
break every derived transformer and add a parameter to the hot path (measured at about 10 ns per node in the dispatcher
mission); an enriched `TransformContext` only lives during one node and never reaches the parent's canonicalization; a
`ConditionalWeakTable` costs a dependent handle per node. A table of the operation, filled where the values are already
computed and read where they were recomputed, changes no signature and no hot path.

### 11.3 Hash and key: validity and scope

- **Hash.** `StructuralHashRaw` starts from an empty scope stack, identifies free parameters and unsupported nodes by
  identity and constants by value (safe constants only, no user code), so it is a function of the immutable node alone: a
  stored hash is valid for the whole operation, for every instance and policy. Equal structure implies equal hash; an equal
  hash is never taken as equality: the grouping still confirms it with `StructuralEqualsRaw` (pinned by a forged-collision
  test).
- **Key.** A key encodes a parameter bound by an enclosing lambda by its position, so it depends on the scope frames. A stored
  key is reused only under a snapshot made of the very same frame arrays, in the same order; otherwise it is rebuilt (and
  replaces the entry). The reused key is the instance built before; keys are immutable values, so the order is unchanged.
- **Budgets.** Computing a value consumes the structural visits of its walk; reusing it consumes none, because no walk
  happens. A value is stored only once fully computed, so a refusal in the middle of a walk leaves no entry. Transformation
  visits are unchanged.
- **Lifetime.** One public operation: a `Simplify` call and the internal work joining it (recursion, rules, comparer
  probes, the comparer's own simplification). Every public operation, **nested ones included**, starts with an empty table:
  the session detaches the enclosing table when an operation is entered and restores it on exit, as the comparison memo is
  detached (S5 P9). A nested public call (user code calling `Simplify` or `ExpressionComparer.Equals` while an operation
  runs) therefore never reads its caller's entries and its own budget stays exact, which
  `NestedPublicEquals_AppliesItsOwnStructuralBudget_WithoutTheRetainedMemo` pins (a first version shared the table with
  nested calls and failed that test). Nothing is global.

### 11.4 Canonicalization states

| State | Meaning | Proven for, in C3a |
|---|---|---|
| `Unknown` | nothing is known | every other node |
| `LocallySimplified` | the engine's treatment of the node by this instance ran to its end (rules and finalization); **not** a fixed point | the prepared terms of a flatten chain (`FlattenAdditiveChain`, anchored chains), recorded with the instance when the operation already holds a table (otherwise `Unknown`, a weaker and still correct answer) |
| `Canonical` | `S(e) = e` for this instance (structural equality) | parameters and constants, for the built-in type: it has no rule on them, its finalization keeps them and the `NaN` fold only rewrites binary nodes |

A state is the claim of the instance that recorded it: another instance, even of the same policy, and every derived
simplifier (which may declare rules on leaves) read `Unknown`. Nothing is ever declared `Canonical` because two successive
hashes are equal. Whether a canonical sum is a fixed point is not proven here: S5 P10 showed that the right-associated
canonical form is not a fixed point of the subtraction rules, so certifying sums is left to C3d, family by family.

### 11.5 Validation

Reference: `master` `adddc636`.

- **S5 campaigns** (`terminate`, `converge`, `diff`, `effects`, `s3`, `canon`, `comparer`, 1,000 seeds, 1,000
  nested): **byte-identical** to `master` (every result file; only `environment.txt` differs). The `terminate` and
  `converge` files hold every simplified form of the corpus, so no result, exception or rule interaction changed.
- **Tests** `ExpressionSimplifierMetadataTests` (14): reuse never changes a result (corpus of the C3 target families,
  sums, products, calls, shared sub-chains, lambdas binding the chain's parameters); a level by level chain keys and hashes
  each term about once instead of once per level; an admitted chain builds each key once and creates no table; the stored
  hash is the raw structural hash, deterministic, equal for equal structures; a forged hash collision never groups two terms;
  a key is reused only under the same scope frames and equals a fresh build; states are claims of the recording instance
  (another instance and a derived simplifier read `Unknown`); leaves are fixed points (`S(e) = e` checked on parameters,
  finite, `NaN`, infinite and signed-zero constants, decimals, strings, `null`); a node shared by several lexical contexts;
  instances and policies inside another instance's operation keep their results (a derived simplifier refused by the budget
  alone is refused there too); a nested public call starts with an empty table, costs exactly what it costs alone and leaves
  the caller's table untouched; a budget refusal leaves no table behind; the table grows only for a new node.
- **Suites** (final code): Unit 14,666/14,667 (1 skipped by design), Security 390/393 (3 skipped by design), Functional
  383/383, ETC Debug (`Coverage`, Debug) 350/351 (1 skipped).
- **Security pin found during C3a.** `NestedPublicEquals_AppliesItsOwnStructuralBudget_WithoutTheRetainedMemo` failed with a
  first version that shared the table with nested public calls (the nested comparison reused the caller's hashes and cost less
  than alone); the table is now detached per public operation (§11.3).

### 11.6 Measures

Targeted harness (Release, `Stopwatch` + `GC.GetAllocatedBytesForCurrentThread`, calibrated ~50 ms rounds, median of 9
rounds, four interleaved master/branch processes, mean of the two middle medians). Reference: `master` `adddc636`. The machine
was shared with a model server (CPU load 60–80 % for most rounds, 7 % at the end): **times are indicative** (the A/A spread of
this machine is up to ±45 %, §9.7); allocations are deterministic and exact. The BenchmarkDotNet campaign on an idle machine is
owed (C3d).

| Case | Time master | Time C3a | Δ | Alloc master | Alloc C3a | Δ |
|---|---|---|---|---|---|---|
| `tiny a+b` | 4.23 µs | 4.38 µs | +3.3 % | 2,528 B | 2,528 B | +0.0 % |
| `2x+3y` | 42.42 µs | 43.46 µs | +2.5 % | 7,602 B | 7,618 B | +0.2 % |
| `x+x+x` | 5.97 µs | 5.62 µs | -6.0 % | 1,176 B | 1,176 B | +0.0 % |
| `a*x+3*x+x` | 8.96 µs | 9.14 µs | +2.1 % | 7,234 B | 7,250 B | +0.2 % |
| `c3 target` | 592.75 µs | 548.39 µs | -7.5 % | 433,002 B | 412,928 B | -4.6 % |
| `linear 32` | 11.04 µs | 10.92 µs | -1.1 % | 21,160 B | 21,160 B | +0.0 % |
| `linear 200` | 69.28 µs | 68.69 µs | -0.9 % | 124,834 B | 124,834 B | +0.0 % |
| `repeated 16` | 34.29 µs | 37.69 µs | +9.9 % | 33,704 B | 36,040 B | +6.9 % |
| `repeated 48` | 102.73 µs | 107.14 µs | +4.3 % | 94,161 B | 104,273 B | +10.7 % |
| `sin 16x2` | 35,406.45 µs | 36,591.60 µs | +3.3 % | 15,068,664 B | 12,608,184 B | -16.3 % |
| `coef 24` | 293.35 µs | 320.25 µs | +9.2 % | 189,363 B | 194,784 B | +2.9 % |
| `product 24` | 6,783.89 µs | 6,865.73 µs | +1.2 % | 3,567,120 B | 2,990,728 B | -16.2 % |

Reuse counters (`SimplificationMetadataStatistics`, one simplification):

| Case | Keys built / reused | Hashes computed / reused |
|---|---|---|
| `a + b`, `2x + 3y`, `linear 32`, `linear 200` | n / 0 | n / 0 (no table created) |
| target `x² + 2x + ax + x + 15 + a + 3cos x + 5sin x` | 198 / 179 | 135 / 126 |
| `sin 16x2` (32 calls, two repeated runs) | 3,782 / 20,932 | 714 / 12,613 |
| `product 24` (level by level product) | 28 / 14,945 | 0 / 0 |
| derived simplifier, 24-term sum (all levels) | ≤ 28 / ≥ 275 (master: a build for every lookup) | ≤ 28 / ≥ 275 |

Reading:

- **Simple and admitted cases are unchanged**: same allocations to the byte, no table; the time differences are within
  the noise.
- **Level by level chains gain** where keys were rebuilt at every level: −16 % allocations on `product 24` and
  `sin 16x2`, −4.6 % on the target expression.
- **Residual cost**: a chain whose only level by level step is its root (`repeated 16/48`, `coef 24`: a repeated parameter
  refuses the root, the sub-chains are admitted) stores the root's values without any later reader: +2.9 to +10.7 %
  allocations (≈ 2–10 KB), time within the noise but up to +10 %. These are the repeated chains that C3b is meant to admit,
  which removes the cost; until then it is the price of the infrastructure.
- **Review fix.** The first version grew the table before looking the node up, so updating a stored node at the load
  threshold doubled it; it now grows only for a new node (`TableGrowsOnlyForNewNodes`). The `repeated 16` row was +14.7 %
  (38,648 B) before the fix; the other allocations did not change.
- Transformation visits are unchanged (the table never skips a rule or a node); structural visits decrease by the walks
  avoided.

### 11.7 Next stages

- **C3b** reads `SimplifiedExpressionInfo` of the prepared terms to decompose them (coefficient, factors) and widens the
  admission (`IsLinearChain`) to the families the new representation can treat.
- **C3c** groups terms by factor through the stored hashes, confirmed by `StructuralEqualsRaw`, and merges coefficients
  through `BuildFactoredProduct` / `AggregateFactoredCoefficient` in one pass.
- **C3d** certifies `Canonical` for the families whose idempotence is proven, and measures the remaining reuse (key of a
  product built from the keys of its factors; sorted runs of an operand's canonical form merged instead of sorted again).

## 12. Term analysis and spine chains (mission C3b)

Mission C3b prepares the global factoring of C3c: it gives each term of a chain a characterized representation (coefficient,
factors, family, metadata), and widens the admission to a family of repeated chains that the new treatment handles at a lower
cost **without losing any historical simplification**. It does not merge coefficients: `x + y + x` still gives
`(x + x) + y`, exactly as level by level, and `x + x + x` still goes through the factoring rules (`3 * x`).

### 12.1 Phase A: matrix of the refusals of `IsLinearChain`

| Cause (`FlattenRefusalCause`) | Minimal example | Historical treatment | Rules that may apply | Policy | Treatable at once? | Condition for validity | Cost of the refusal |
|---|---|---|---|---|---|---|---|
| `RepeatedParameter` | `x + y + x` | level by level; the levels above the repetition finalize, the factoring probes compare the sub-chain with the term and fail | `AdditionOfEqualsElements` / `SubstractionOfEqualsElements` (decline when the sub-chain holds two non-zero monomials) | none (inert terms) | **yes, as a spine chain** (§12.4) | comb, linear deepest pair, two certainly non-zero monomials below every level | rule dispatch and comparer probes per level, admission walk per sub-chain |
| `RepeatedParameter` (deepest pair) | `x + x + x`, `a*b + a` | the deepest pair factors (`2 * x`) and the next levels factor again | factoring rules **apply** | none | no: needs the merge of C3c | — | kept: historical |
| `RepeatedParameter` (cancellation) | `x + y - y + y` | `x + y - y` → `x`, then `x + y` | factoring may apply on a single-monomial sub-chain | none | no | — | kept |
| `RepeatedCoefficient` | `2*a + 3*b + 2*c` | as the first row | factoring rules decline (distinct parameters) | none | **yes, spine** | as the first row | as the first row |
| `RepeatedCoefficient` (deepest pair) | `2*a + 2*b` | `(a + b) * 2` (branch 1 of the factoring rule) | factoring rules **apply** | none | no | — | kept |
| `CoefficientEqualsConstant` | `x + 3*y + 3 + 3*z` | as the first row | decline | none | **yes, spine** | as the first row | as the first row |
| `TooManyConstants` | `a + 1 + 2 + 3` | constants summed per level (rounding, `0 - 3`) | constant folding per level | none | no (the grouping of the sums is observable) | — | kept |
| `SubtractedGroup` | `a - (b + c)` | `SubstractionWithAddition` regroups without canonicalizing | yes | none | no | — | kept |
| `ConstantPair` | `a + (1 + 2)` | folding, zero identities | yes | none | no | — | kept |
| `NonLinearTerm` (power, negation, division, conversion) | `x² + 2*x²`, `a + (-b)` | level by level | power, negation, factoring rules | gate-dependent for effects | no in C3b (the factoring of powers and calls is C3c) | — | kept |
| `CallTerm` inert | `sin(x) + y + 3*sin(x)` | level by level, factoring and trigonometric rules may apply | yes | gate | no in C3b | — | kept |
| `CallTerm` not inert | `F() + x1 + …` | anchored chain (C2) | none (gate refuses) | historical admission only | already treated (C2) | — | — |
| `Operator`, `ChainType` | checked, lifted, `decimal` | not crossed / level by level | yes | — | no | — | kept |

Refusals **needed for safety** are the ones where a rule applies or where the order of evaluation and grouping is observable
(deepest pair, cancellation down to one monomial, constants, subtracted groups, operators, effects). Refusals **due to the old
algorithm only** are the repetitions on which every rule provably declines: the spine family of §12.4. `IsLinearChain` is
unchanged; the spine test runs only after it refused for a repetition.

### 12.2 Phase B: representation of the terms

- `AnalyzedAdditiveTerm` (internal `readonly record struct`): the prepared term, `IsNegative`, `SourceIndex`, `Coefficient`
  (the single numeric constant factor of an ordinary product, the node itself, never converted; the term itself for a constant;
  `null` for an implicit one or when two constants remain unfolded), `FactorStart`/`FactorCount` (a slice of the shared factor
  arrays), `Family`, `IsDecomposable`, `IsFunctionLike`/`CategoryOrder` (the grouping classification), `StructuralHash`,
  `FactorHash` (an order-independent combination of the factor hashes) and `State`.
- `ExpressionSimplifier.AdditiveTermAnalysis` (internal sealed): the terms in one array, their factors and factor hashes in two
  shared arrays. A sort or a grouping permutes indices; nothing large is copied. Keys are built on demand only (`GetKey`),
  `Describe(i)` gives the `SimplifiedExpressionInfo` of a term.
- Factors are collected with `CollectMultiplicativeFactors` (the collection of the multiplicative canonicalization), through
  ordinary products only. A power and a call are kept whole as one factor (`x²` is the factor of `2 * x²`), so they can be
  matched as a unit by C3c; `a * x` has the factors `a` and `x` and **no** coefficient: no variable is chosen as the "main" one.
- An unknown term (negation, division, conversion, custom operator, extension node) is one opaque, indivisible factor,
  classified by type tests only (ETC R4: never read); a call whose method is not a runtime reflection object is function-like
  with the last category, its members never read (A-10).

| Term | Family | Coefficient | Factors |
|---|---|---|---|
| `x` | `Parameter` | — (one) | `x` |
| `3*x`, `x*3` | `Parameter` | `3` | `x` |
| `a*x` | `Product` | — | `a`, `x` |
| `(a+3)*x` | `Product` | — | `(a+3)`, `x` |
| `x²` | `Power` | — | `x²` |
| `2*x²` | `Power` | `2` | `x²` |
| `3*cos(x)` | `Function` | `3` | `cos(x)` |
| `sin(x)` | `Function` | — | `sin(x)` |
| `7` | `Constant` | `7` | — |
| `-x`, `x/2`, extension | `Opaque` | — | the term itself |

### 12.3 Phases C and D: metadata and classification

- **Present and valid**: the hash and the key stored by a canonicalization of the running operation are read back, with no walk
  (`GetStructuralHash`, `GetCanonicalKey`).
- **Absent**: computed once; stored only when the analysis is asked to record.
- **Key of another lexical context**: never reused; only the key is rebuilt, the hash (scope-independent) is still reused.
- **State**: reported as recorded by the analyzing instance; `LocallySimplified` is never used to skip anything; `Canonical`
  stays limited to the leaves of C3a.
- **Classification**: three separate notions are kept apart: the grouping class of the canonicalization (`IsFunctionLike`,
  `CategoryOrder`, an order only), the structural identity of a whole term (`StructuralHash` confirmed by `StructuralEqualsRaw`),
  and the factors a term may share (`FactorHash`, `HaveSameFactors`, `TryFindCommonFactor`). `GroupByFactors` buckets terms by
  factor hash and compares only within a bucket: `sin(x)` and `5*cos(x)` are both `Function` terms but share no factor.

### 12.4 Phase E: spine chains

A chain refused as linear for a repetition is a **spine chain** (`IsSpineChain`) when:

1. it is a **comb**: every crossed node has at most one crossed operand;
2. the local conditions of a linear chain hold, every term is a linear term other than the square `x * x`, and the chain holds
   at most two constant terms;
3. the two terms of the deepest node form a linear chain (§3.2: no rule applies to them);
4. above it, the sub-chain below every node holds **two monomials whose coefficient is certainly not zero**: all occurrences of
   the monomial (a parameter, an unordered pair of parameters, or the constant monomial when the sub-chain holds exactly one
   constant) have the same effective sign (sign of the term × sign of the coefficient), and, for an integral type, the sum of
   their magnitudes stays below `2^(bits - 1)` (wrapping arithmetic could reach zero).

**No rule applies above the deepest pair.** By induction, the prepared operand from below is the canonical sum of the sub-chain,
which has at least two groups (two certainly non-zero monomials cannot both cancel), hence an ordinary `Add` node; the other
operand is a prepared linear term (a parameter, a product, a non-zero constant). The zero, constant and negation rules need a
zero, two constants or a negation; the subtraction rules need a sum or a difference as their right operand (a subtracted group
is refused); the logarithm and trigonometric rules need calls; the factoring rules augment the sum to `1 * sum` and compare only
`1`, the sum, and the factors of the term (a parameter or a constant): a sum of two monomials with non-zero coefficients is
equal neither to a parameter nor to a constant, whatever the comparer simplifies it to.

**Treatment** (`FlattenSpineChain`). Each term is prepared once (`PrepareExpression`, source order); the deepest sub-chain that is
still linear is canonicalized once (it is a linear chain: §3); each level above it is its **finalization**, the canonicalization
of the terms collected from its two prepared operands, the child going through the `NaN` fold of its parent's preparation. No
composition of canonicalizations is assumed: every level is computed as level by level does it, so grouping, cancellation,
constant aggregation and the stable order of tied keys are those of `master` by construction. What is removed is the rule
dispatch of every level, the factor comparisons of the factoring rules (each of which simplified the sub-chain again through the
comparer) and the admission walks of the sub-chains. Keys and hashes of the intermediate levels are stored for the next level
(C3a), the root stores nothing.

**Handoff.** A spine chain only holds linear terms, so the rule cannot tell it from a linear chain by itself: the admission leaves
its root in the session of the running operation (`Session.AdmittedSpineRoot`), which the flatten rule invoked right after it
consumes (cleared on read, matched by reference). The root belongs to one public operation: `Enter` detaches it, so a nested
operation neither sees nor consumes its caller's root, and `Exit` (in a `finally`) restores it, which also releases it when a
budget refusal between the admission and the rule ends the operation (PR #701 review: a first version used a thread-static
slot, which kept the root alive after such a refusal). Outside an operation the admission does not admit spine chains.

**Known refusals.** A refused spine test reports the spine index of its cause; the chain is recorded only down to the shallower
of the linear and spine depths, so every recorded node is refused by every family.

**Policies, derived simplifiers.** The terms are inert, so the admission and the treatment are the same under every policy
(validated, §12.6). A derived simplifier keeps the effect gate (no spine walk).

| Family | Before C3b | After C3b |
|---|---|---|
| linear chains | admitted (one canonicalization) | unchanged |
| anchored chains | admitted (historical admission) | unchanged |
| comb with repeated parameters, coefficients or coefficient = constant, rules provably declining | refused, level by level | **admitted as spine chain** |
| `x + x + x`, `2*a + 2*b`, `a*b + a` (deepest pair) | refused | refused (rules apply; C3c) |
| `x + y - y + y` (one monomial left) | refused | refused |
| balanced trees with repetitions | refused | refused (`NotComb`) |
| squares `x*x`, powers, calls, negations, divisions | refused | refused |
| three constants, subtracted groups, constant pairs | refused | refused |

### 12.5 Phase F: contract with C3c

C3c obtains the analyzed terms of a chain (`AdditiveTermAnalysis.Analyze`), buckets them by factors (`GroupByFactors`, hash then
structural confirmation), finds common factors (`TryFindCommonFactor`: `a*x` and `3*x` share `x`), reads the coefficients
(`Coefficient`, the original constant nodes) and merges them through the existing `BuildFactoredProduct` /
`AggregateFactoredCoefficient`, without extracting anything again from the raw expressions. The tests show that `x, 2*x, a*x,
3*x`, `x², 2*x²` and `sin(x), 3*sin(x)` are brought together. The spine treatment is where such a merge will plug in: its levels
are the places where the historical treatment leaves `x + x` unmerged.

### 12.6 Validation

Reference: `master` `5ee1e0ea` in a separate worktree, same machine and runtime.

- **Differential corpus** (dedicated harness, the same seeded corpus simplified by both checkouts, both passes compared line
  by line; trees of 2 to 31 terms over 2 to 6 parameters, `double`, `float`, `int`, `long`, `uint`, `ulong`; left, right and
  random combs and random trees; parameters, coefficients on either side, products of parameters, squares, constants, `1 * x`,
  `sin`, negations, zeros; free, lambda-bound, under a product or a negation): **40,000 cases under the default policy, 0
  difference** (60,010 spine chains admitted); **15,000 cases under each of `TrustDeclarations`, aggressive, no exception
  preserved, the most permissive combination, and with a derived simplifier: 0 difference**.
- **S5 campaigns** (`terminate`, `converge`, `canon`, `comparer`, `diff`, `effects`, `s3`, 1,000 seeds, 1,000 nested):
  `canon`, `comparer`, `diff`, `effects` and `s3` are byte-identical; `converge` differs in `secondPassRules` only (69 cases),
  `terminate` in its counters only (`rules`, `visits`, `depth`, 985 cases): no result, class, exception or size changes.
  Transformation visits: 618,329 → 599,502 (−3.04 %), lower in 985 cases and higher in none; trace depth lower in 925 cases
  and higher in none.
- **Tests.** `ExpressionSimplifierTermAnalysisTests` (decomposition matrix, signs and positions, opaque and hostile terms,
  several constant factors, factor grouping and common factors, metadata present / absent / other scopes, keys on demand,
  states, order-independent factor hash). `ExpressionSimplifierFlattenSpineTests` (admitted families against the level by level
  reference under every policy, both passes, root admission checked through the admission itself; every flattened type;
  refused families; wrapping coefficients; 400 seeded random chains; visits below the level by level ones; budget refusal and
  reuse; one spine walk per refused root; derived simplifiers; lambdas, shared sub-chains, negated chains). The admission
  oracle of `ExpressionSimplifierFlattenAdmissionTests` transcribes the spine definition independently. Security:
  `SpineDeepChain_IsSimplified_OnASmallStack` (100,000 terms on 256 KiB, budgets refused just above each limit, reuse).
- **Tests whose premise changed** (their chain is now a spine chain; vehicle changed, assertion kept): `a + (b + a)` removed
  from the declined list of `ExpressionSimplifierFlattenTests`, `(x0 - ... - x9) + x0` replaced by `+ x0*x0` in
  `SubChains_OfARefusedChain_AreAdmittedOnTheirOwn`; `DeepRepetition_RecordsTheLevelsThatHoldBothOccurrences` checks the spine
  admission of its chains and keeps the C1 recording on a variant the spine refuses (a node with two crossed operands);
  `ComparisonDepth_IsNestedAndNeverLeaks` uses a derived simplifier as its level by level vehicle;
  `DeclinedDeepChain_IsAControlledStackRefusal` uses a square as its refused term; `SharedDag_IsRefusedByTheAdmission_WithoutExtraction`
  counts 51 structural visits instead of 50 (the spine test of the root, refused at once).
- **Suites** (final code): Unit 14,686/14,687 (1 skipped by design), Security 391/394 (3 skipped by design; one earlier full
  run failed `ImpersonatingObjects_AreNeverDroppedNorRead`, which holds no repeated chain, passes alone and in the next full
  run), Functional 383/383, ETC Debug (`Coverage`, Debug) 364/365 (1 skipped).

### 12.7 Measures

Visits are counted by bisection of the public limits (exact); keys and hashes by `SimplificationMetadataStatistics`.

| Case | Transformation visits | Structural visits | Keys built/reused | Hashes computed/reused |
|---|---|---|---|---|
| `a+b` | 3 → 3 | 10 → 10 | 2/0 → 2/0 | 2/0 → 2/0 |
| `x+x+x` (refused) | 11 → 11 | 7 → 11 | 0/0 → 0/0 | 0/0 → 0/0 |
| `repeated 16` | 39 → 19 | 345 → 209 | 48/1 → 16/17 | 48/1 → 16/17 |
| `repeated 48` | 103 → 51 | 1,525 → 911 | 144/1 → 48/49 | 144/1 → 48/49 |
| `repeated 512` | 1,031 → 515 | 25,445 → 15,777 | 1,536/1 → 512/513 | 1,536/1 → 512/513 |
| `coef 24` | 250 → 127 | 1,348 → 707 | 171/0 → 75/24 | 73/0 → 25/24 |
| `coef 128` | 1,290 → 647 | 9,080 → 5,127 | 899/0 → 387/128 | 385/0 → 129/128 |
| `tail 16` | 650 → 25 | 5,197 → 444 | 128/1,159 → 16/74 | 102/1,155 → 16/74 |
| `tail 48` | 167,574 → 73 | 5,111,805 → 4,542 | 10,700/1,029,691 → 48/654 | 7,090/1,029,471 → 48/654 |
| `twice 48` | 75,708 → 73 | 895,167 → 4,980 | 10,836/127,983 → 24/876 | 6,152/125,959 → 24/876 |
| `cancel 128` | 3,859 → 193 | 102,133 → 55,220 | 384/6,976 → 128/3,632 | 384/6,976 → 128/3,632 |
| `rightRep 128` | 263 → 131 | 4,711 → 2,807 | 384/1 → 128/129 | 384/1 → 128/129 |
| `xxx 16` (refused) | 76 → 76 | 59 → 102 | 0/0 | 0/0 |
| `linear 200` | 201 → 201 | 2,974 → 2,974 | 200/0 → 200/0 | 200/0 → 200/0 |
| `sinMid 16` (refused) | 1,435 → 1,435 | 10,259 → 10,259 | 210/3,974 → 210/3,974 | 33/3,546 → 33/3,546 |
| `tail 512`, `twice 128` | not measured on `master` (hours) | 769 / 193 | 981,738 / 49,280 | |

`repeated n` is a linear chain of `n` parameters plus the first one again; `coef n` the coefficients `i + 2` then the first
coefficient on a new parameter; `tail n` `n` parameters then the first `n / 4` again; `twice n` every parameter twice; `cancel n`
`n` parameters then the first `n / 4` subtracted; `rightRep n` a right comb with a repetition at the top; `xxx n` the same
parameter `n` times.

Allocations per simplification (deterministic, Release, `GC.GetAllocatedBytesForCurrentThread`):

| Case | `master` | C3b | Δ |
|---|---|---|---|
| `a+b` | 2,528 B | 2,528 B | 0 % |
| `x+x+x` (refused) | 1,176 B | 1,576 B | +34 % |
| `repeated 16` | 36,040 B | 28,200 B | −21.8 % |
| `repeated 48` | 104,273 B | 86,561 B | −17.0 % |
| `repeated 512` | 1,031,332 B | 888,556 B | −13.8 % |
| `coef 24` | 197,238 B | 110,479 B | −44.0 % |
| `coef 128` | 1,028,424 B | 561,763 B | −45.4 % |
| `tail 16` | 983,650 B | 53,720 B | −94.5 % |
| `tail 48` | 587,934,920 B | 321,516 B | −99.9 % |
| `twice 48` | 110,981,920 B | 368,845 B | −99.7 % |
| `cancel 128` | 3,780,848 B | 1,563,116 B | −58.7 % |
| `rightRep 128` | 246,819 B | 196,722 B | −20.3 % |
| `xxx 16` (refused) | 8,352 B | 8,992 B | +7.7 % |
| `linear 32`, `linear 200`, `sinMid 16` | | | 0 % |

The C3a baseline of the mission (`repeated 16` 36,040 B, `repeated 48` 104,273 B, `coef 24` 194,784 B on C3a) is below the
pre-C3a `master` now: 28,200 B, 86,561 B and 110,479 B.

Times (Release, `Stopwatch`, 300 ms warm-up per case, calibrated ~40 ms rounds, median of 9 rounds per process; four processes
interleaved `master`, C3b, `master`, C3b; mean of the two processes, each process in parentheses). A first campaign ran while a
language model server loaded the processors and was discarded (±40 % between processes of one binary); this one ran on an idle
machine (the server consumed under 0.2 s of CPU per process). BenchmarkDotNet results follow.

| Case | `master` µs | C3b µs | Δ |
|---|---|---|---|
| `repeated 16` | 18.48 (18.32/18.63) | 11.53 (11.05/12.01) | −37.6 % |
| `repeated 48` | 49.89 (48.45/51.33) | 33.77 (35.07/32.46) | −32.3 % |
| `repeated 512` | 567.97 (565.86/570.07) | 363.39 (361.26/365.52) | −36.0 % |
| `coef 8` | 62.05 (63.41/60.70) | 30.64 (31.36/29.93) | −50.6 % |
| `coef 24` | 163.05 (162.06/164.04) | 78.83 (78.38/79.28) | −51.7 % |
| `coef 128` | 862.57 (848.94/876.20) | 409.52 (409.51/409.53) | −52.5 % |
| `tail 16` | 757.52 | 23.98 | −96.8 % |
| `tail 48` | 604,515.75 | 157.02 | −99.97 % |
| `tail 512` | — | 19,323.45 | — |
| `twice 48` | 132,385.45 | 215.43 | −99.8 % |
| `cancel 128` | 2,701.59 | 986.39 | −63.5 % |
| `rightRep 128` | 129.07 | 77.16 | −40.2 % |
| `x+x+x` (refused) | 2.04 | 2.12 | +4.2 % |
| `xxx 8` (refused) | 6.62 (6.46/6.79) | 7.33 (7.25/7.41) | +10.6 % |
| `xxx 16` (refused) | 14.23 (14.02/14.44) | 15.46 (15.46/15.46) | +8.6 % |
| `linear 32` | 9.50 | 9.36 | −1.5 % |
| `linear 200` | 64.94 | 61.81 | −4.8 % |
| `sinMid 16` (refused) | 2,272.96 | 2,227.99 | −2.0 % |

`a + b` (first case of every process, 1.58 and 4.12 µs on the two `master` processes) is a warm-up artifact: its path and
allocations are those of `master`. The only measurable cost is the refused `xxx` family (+9 to +11 %, the one walk of the spine
test per operation); every admitted family is faster in time, allocations and visits.
**BenchmarkDotNet** (0.14.0, in-process, 8 warm-up and 20 measured iterations, `MemoryDiagnoser`; four processes `master`, C3b,
`master`, C3b, affinity `0x14`, high priority; the language model server consumed no CPU during any of them). Mean of the two
processes of each variant, each process in parentheses; allocations per operation as reported by the diagnoser.

| Case | `master` µs | C3b µs | Δ | Alloc `master` | Alloc C3b |
|---|---|---|---|---|---|
| `a+b` | 0.93 (0.93 / 0.93) | 0.93 (0.93 / 0.93) | +0.2 % | 2.47 KB | 2.47 KB |
| `repeated 16` | 18.00 (18.20 / 17.79) | 11.19 (11.38 / 11.01) | −37.8 % | 35.20 KB | 27.54 KB |
| `repeated 48` | 49.88 (50.29 / 49.46) | 31.74 (32.03 / 31.45) | −36.4 % | 101.83 KB | 84.53 KB |
| `repeated 512` | 554.20 (553.59 / 554.80) | 380.29 (388.28 / 372.29) | −31.4 % | 1,007.16 KB | 867.73 KB |
| `coef 8` | 57.48 (57.51 / 57.46) | 28.64 (28.92 / 28.35) | −50.2 % | 67.74 KB | 39.26 KB |
| `coef 24` | 161.85 (164.07 / 159.62) | 78.46 (78.44 / 78.49) | −51.5 % | 192.62 KB | 107.89 KB |
| `coef 128` | 831.00 (829.86 / 832.14) | 411.50 (408.95 / 414.06) | −50.5 % | 1,004.34 KB | 548.59 KB |
| `tail 16` | 719.81 (721.20 / 718.42) | 23.83 (23.80 / 23.86) | −96.7 % | 960.64 KB | 52.46 KB |
| `tail 48` | 551,911.89 (554,292.57 / 549,531.20) | 160.37 (161.54 / 159.19) | −99.97 % | 574,163.23 KB | 313.98 KB |
| `tail 512` | — | 18,650.70 (18,606.12 / 18,695.28) | — | — | 27,710.13 KB |
| `twice 16` | 762.26 (769.93 / 754.58) | 27.07 (27.11 / 27.03) | −96.4 % | 882.20 KB | 55.05 KB |
| `twice 48` | 126,800.68 (128,116.82 / 125,484.54) | 208.02 (210.04 / 206.00) | −99.8 % | 108,378.05 KB | 360.20 KB |
| `cancel 16` | 48.54 (48.77 / 48.30) | 20.72 (20.70 / 20.75) | −57.3 % | 84.64 KB | 47.68 KB |
| `cancel 128` | 2,632.46 (2,604.41 / 2,660.51) | 982.15 (998.01 / 966.29) | −62.7 % | 3,692.25 KB | 1,526.48 KB |
| `rightRep 16` | 17.27 (17.18 / 17.35) | 10.63 (10.84 / 10.42) | −38.4 % | 34.03 KB | 25.34 KB |
| `rightRep 128` | 124.49 (124.17 / 124.82) | 82.58 (81.09 / 84.08) | −33.7 % | 241.04 KB | 192.11 KB |
| `x+x+x` (refused) | 2.05 (2.06 / 2.04) | 2.22 (2.21 / 2.22) | +8.1 % | 1.15 KB | 1.54 KB |
| `xxx 8` (refused) | 7.01 (7.00 / 7.03) | 7.48 (7.45 / 7.50) | +6.6 % | 3.84 KB | 4.32 KB |
| `xxx 16` (refused) | 14.80 (14.65 / 14.96) | 15.74 (15.59 / 15.90) | +6.3 % | 8.16 KB | 8.78 KB |
| `linear 32` | 9.67 (9.64 / 9.70) | 9.70 (9.81 / 9.59) | +0.3 % | 20.66 KB | 20.66 KB |
| `linear 200` | 61.15 (60.13 / 62.17) | 62.36 (63.84 / 60.89) | +2.0 % | 121.91 KB | 121.91 KB |
| `sinMid 16` (refused) | 2,175.65 (2,219.41 / 2,131.90) | 2,244.01 (2,241.57 / 2,246.45) | +3.1 % | 2,630.71 KB | 2,630.71 KB |

Reading: every admitted family is faster (−31 to −99.97 %) and allocates less. `linear` and `sinMid` run the code of `master`
(same visits, same allocations): their differences (+0.3 to +3.1 %) are below the spread between the two `master` processes
(3.4 % and 4.1 %). The only measured cost is the refused `x + x + ... + x` family (+6 to +8 %, about 0.5–1 µs and +400–600 B):
the one walk of the spine test per operation.
### 12.8 Behaviors deliberately unchanged, residual limits

- No result changes: the spine treatment computes each level as level by level; repeated terms are still grouped as `x + x`
  and not merged (C3c). `x + x + x`, `2*a + 2*b`, cancellations down to one monomial, balanced trees, powers, calls, negations,
  three constants and subtracted groups keep the level by level treatment.
- The levels above the linear sub-chain are canonicalized one by one: a chain with many repeated levels stays quadratic in
  their number (`tail 512`: 981,738 structural visits). Merging them requires the global factoring of C3c, which will also
  change the results on purpose.
- A refused spine root costs one walk of its comb once per operation (`xxx 16`: +43 structural visits, +640 B), then a lookup
  per level (`FlattenSpineRefusals`).
- `AdditiveTermAnalysis` is not yet used by the production paths: it is the input of C3c. No `Canonical` state was added.

## 13. Global factoring of the additive chains (mission C3c)

Mission C3c uses the term analysis of C3b and the metadata of C3a to simplify a whole additive chain from its terms: the
terms holding the same factors are merged, and the terms of a chain are grouped by their common factors, instead of a
succession of binary factorings that only sees the pairs the grouping of the source happens to form. **Unlike C3a and C3b,
C3c produces new simplified forms** (`x^2 + 2*x + a*x + x + 15 + a + 3*cos(x) + 5*sin(x)` gives
`15 + (a + (3*cos(x) + (5*sin(x) + (x*(3 + a) + x^2))))` instead of keeping `x`, `2*x` and `a*x` apart), within the
symbolic-equivalence contract and the policies of the simplifier.

### 13.1 Audit: the additive and subtractive rules

| Rule | Operands | Attributes | Order | Applies | Declines | Effects, policy | Global treatment | Risk against the levels |
|---|---|---|---|---|---|---|---|---|
| `AdditionWithZero` (×2), `SubstractionWithZero` (×2) | a zero constant and a non-constant operand | `[ConstantNumeric(0)]` | first | drops the zero; `0 - t` gives `-t` (signed types) | constant pair | gate; zero always droppable | zeros dropped by the canonicalization; a sum of subtracted terms becomes a negation (§13.6) | `-0.0` of a constant pair: refused (§13.4) |
| `AdditionOfConstants`, `SubstractionOfConstants` | two numeric constants | `[ConstantNumeric]` | before the factoring | exact fold in the node type | — | inert | **refused**: a constant pair keeps the levels (exact `-0.0 + -0.0`) | none (refused) |
| `AdditionWithNegate` (×2), `SubstractionWithNegate` (×2), `NegateWithSubstraction` | a negation operand | `[ExpressionSignature(Negate)]` | before the factoring | rewrites to a difference / sum (cancels equal operands) | custom operators | gate | signs collected by `CollectAdditiveTerms`, cancellation by merging | none |
| `SubstractionWithAddition`, `SubstractionWithSubstraction` | a subtracted sum / difference | `[ExpressionSignature(Add/Subtract)]` | before the factoring | reassociates without canonicalizing | custom operators | gate | flattened with signs | none (the levels' shapes were not canonical) |
| `AdditionOfEqualsElements`, `SubstractionOfEqualsElements` | any two operands, products split at their top node | — | last additive rules | factors a common top-level operand, folds a constant coefficient | no common operand; `1` guard | gate | phase A (same factors) and phase B (common factor or coefficient, among all the terms) | a sub-sum equal to a factor of a term: such a term (a factor that is a sum) refuses the chain |
| `LogarithmSimplificationAdd/SubstractNumber`, `Logarithm10…` | two logarithm calls | call signatures | — | `log a + log b → log(a*b)` | other calls | gate | **refused**: logarithms are not factorable functions | none |
| `AdditionOfCos2andSin2Number` | two powers of calls | power signatures | — | `sin² + cos² → 1` | other shapes | gate | **refused**: a power of a call is not factorable, and a product holds one call at most (`sin*sin` would become `sin²`) | none |

The cases of the mission: `2*a + 2*b` (the binary rule factors the shared coefficient: phase B does, `2*(a + b)`), `a*b + a`
(`a*(1 + b)`), `a - (b + c)` (flattened: `(0 - b) + ((0 - c) + a)`), `x + x + x` (`3*x`), `x + y - y + y` (`x + y`),
`x^2 + 2*x^2` (`3*x^2`, the power is one factor), `sin(x) + cos(x)` (two distinct monomials: unchanged).

### 13.2 Phase A: identical monomials (`MergeIdenticalMonomials`)

In the additive canonicalization of the built-in type (`CanonicalizeAdditiveTerms`, so at every level and for every
flattened chain), after the pinned terms are split off, the zeros dropped and the constants aggregated:

1. the inert terms are analyzed once (`AdditiveTermAnalysis.Analyze`, hashes read from the metadata of C3a when a lower level
   stored them) and grouped by their factors (`GroupByFactors`: buckets by the order-independent factor hash, every member
   confirmed by a multiset comparison of the factors, `StructuralEqualsRaw`), so `2*a*b` and `3*b*a` meet and `x*x` never
   meets `x`;
2. only the terms whose factor part is a parameter, a product, an ordinary power or a call of a runtime method merge; an opaque
   term (a division, a conversion, a custom operator, an extension node) keeps the historical grouping;
3. the coefficients of a group (an implicit `1`) are summed in source order with `FoldConstants`, as successive binary
   factorings fold them (`SumCoefficients`): exact modular arithmetic for the integral types (`3*x - 4*x` is
   `4294967295*x` for `uint`, as before), IEEE-754 for the floating-point types (an overflow gives the infinity the binary
   factoring gives);
4. the group becomes one term: the factor part of its first member (the right operand of the canonical `c * rest`, never
   rebuilt) times the sum; `1` gives the factors alone, `-1` the factors subtracted, `0` drops the group (the terms are inert).

Coefficients are computed directly: `2*x + 3*x + 4*x` gives `9*x`, never `(2 + 3)*x + 4*x`. A derived simplifier keeps the
historical canonicalization (`MergesMonomials`, internal and virtual for the level by level references of the tests only).

### 13.3 Phase B: common factors (`FactorCommonFactors`)

Only on all the terms of a whole chain (a factorable chain, §13.4, and recursively the residues of one), so that the choice of
a factor never depends on how the source groups them:

- **Candidates**: every factor of a mergeable term (compared structurally, as a multiset member) and every numeric coefficient
  other than `0`, `1`, `-1` (compared by value; a constant term counts as its own coefficient, as the binary rule factors
  `2*a + 2`). Each round indexes the candidates of every term once in two dictionaries (structural hash confirmed by a
  structural comparison, one structural visit per indexed factor): never all terms against all terms.
- **Choice**: the candidate held by the most terms (it removes the most terms); a tie prefers a symbolic factor to a
  coefficient, then the first in the canonical order of the keys (`ExpressionCanonicalOrder`). The choice depends on the
  structure of the terms only, never on their source order nor on a "main" variable: `a*b + a*c + b*c` gives the same tree
  in the six orders.
- **Factoring**: the terms holding the candidate become one product, the candidate times the canonical sum of their residues
  (each term without one occurrence of the factor, or without its coefficient), the residues being factored in turn and
  their constants aggregated once: `2*x + a*x + 3*x` gives `x*(5 + a)` directly, `a*b*c + a*b*d` gives `a*(b*(c + d))`,
  `a*x + a*y + b*x + b*y` gives `(x + y)*(a + b)`. The product is canonical (`BuildCanonicalProduct`, the core of the
  multiplicative canonicalization), its numeric factors folded into one coefficient; terms that are all subtracted give a
  subtracted product of a positive sum. Every round removes at least one term, so the rounds end with no candidate shared by
  two terms.

### 13.4 Admission: the factorable family (`IsFactorableChain`)

After the linear test refused a chain, inside an operation, for the built-in type: every crossed node is an ordinary operator
of a flattened type and every term is factorable: a finite numeric constant, a parameter, an ordinary negation of a product,
or an ordinary product of parameters, finite constants, ordinary powers of a parameter by a finite constant and calls of an
inert runtime function of `Math` or `double` (`Sin`, `Cos`, `Tan`, their hyperbolic and inverse forms, `Exp`, `Sqrt`,
`Cbrt`, `Abs`) on parameters and constants, **one call per term at most**. Refused, and so kept level by level:

- a crossed node with two constant operands (the levels fold it exactly: `-0.0 + -0.0` is `-0.0`);
- a logarithm, `Pow`, a power of a call, two calls in one product (§13.1), a division, a conversion, a custom operator, a call
  that is not inert (an anchored chain, C2), any extension node or impersonating reflection object (type tests only, the
  provenance of a method checked before its name is read: ETC R4, S5 A-10);
- a factor that is a sum (`a + 3 + (a + 3)*x`: the levels factor the sub-sum `a + 3` itself, `(1 + x)*(3 + a)`);
- a shared sub-chain whose revisits exceed its distinct nodes (a DAG of `2^n` paths): refused after a number of visits linear in
  the distinct nodes. A few shared occurrences are accepted, so that a tree and its rebuilt copy are simplified alike (the
  comparer's reflexivity relies on it).

The family includes the linear terms, so it supersedes the spine chains of C3b, which are tested only when it is switched off
(`ExpressionSimplifier.FactorableChainsDisabled`, audits and tests; the C1/C2/C3b test classes run with it, against a level
by level reference that merges monomials too). A refused chain records its spine down to the shallower of the linear and
factorable depths (C1 known refusals). The admitted root travels to the rule in the session
(`ExpressionResourceBudget.Session.AdmittedFactorableRoot`), detached by a nested operation and released on exit, as the spine
root after the review of #701.

### 13.5 The signature rules of an admitted chain

Level by level, a crossed node sees two terms, a term and a canonical sub-sum, or two sub-sums. The zero, constant, negation and
reassociation rules are identities the canonicalization applies. The factoring rules split products at their top node and
compare the parts; a sub-sum is a single augmented factor, and since no factor of a factorable term is a sum, a sub-sum can
only match a whole sub-sum, and two terms match on a factor or a coefficient: phase A and phase B find these among all the
terms at once. The logarithm and trigonometric rules cannot apply (§13.4). So no applicable rule is lost: the global result
applies every identity the levels apply, among all the terms instead of the pairs the source's grouping forms. Nothing calls
the dispatcher level by level: the guarantee comes from the admission, not from a fallback.

**Mission M2 (§43).** Two premises of this argument change. Phase B now holds atomic bases (inert runtime calls and inert sums, with
their integer multiplicities, §43.3), so a factor of a factorable term may be a call power, and a sub-sum may match a base of a term; the
argument still holds because a base is only ever matched whole, as a sub-sum was, and the trigonometric squares whose identity the levels
apply stay refused (`t_trigonometricSquares`). And the levels see `(x + y) + a*(x + y)` as two terms sharing the factor `x + y`, which a
chain of other groupings hides from the pairs: the admission is not widened for it (the prototype S of #743 regresses); the directed
recognition `FinishDispersedSumFactor` (§43.4) recovers the identity after the canonicalization, at the boundary and at the end of a whole
chain. The common divisor (§43.2) is offered on whole factorable chains only, so a linear chain keeps the exact level-by-level result.
### 13.6 Canonical shapes

- **Factored products**: the binary factoring of the built-in type builds the canonical product when the coefficient is not a
  constant (`a*x + b*x` gives `x*(a + b)`, the tree a second call gave from `(a + b)*x`), the shape phase B builds.
- **Subtracted sums**: a factorable chain whose terms are all subtracted gives the negation of their sum, as
  `SubstractionWithZero` (`0 - t → -t`) and `SubstractionWithNegate` (`(-a) - b → -(a + b)`) give it; a lone subtracted
  constant is folded (`0 - 1 → -1`, in every type); an unsigned type keeps `0 - t`.
- `0 - t` stays the representation of a subtracted group inside a sum (S5 P10), except for a constant of a type with an
  ordinary negation, which is folded into its negation in every canonicalization of the built-in type (`y - 1` gives
  `-1 + y`, the form the next call folded from `(0 - 1) + y`; `NegateSubtractedConstant`); an unsigned type kept `0 - c` until
  mission C3d, which folds it to its modular value too (§14.3, F6).

### 13.7 Idempotence

`Simplify(Simplify(e))` is structurally `Simplify(e)` on every example of the mission and on 300 random factorable chains
(`ExpressionSimplifierGlobalFactoringTests`); no state is promoted to `Canonical`. The transformations are oriented: phase B
only factors (the simplifier has no distribution of a product over a sum), and every round removes terms, so no
`a*x + b*x → (a + b)*x → a*x + b*x` cycle exists. A result holding a factor that is a sum is not factorable on the second pass;
it is simplified level by level, where no rule applies to it, except the documented limits of §13.12.

### 13.8 Complexity and budgets

- Phase A: one analysis per canonicalization (hashes reused across levels through C3a), bucketed grouping, linear expected.
- Phase B: per round, the factors are indexed once (one structural visit each, so the rounds are bounded by the structural
  budget); a round removes at least one term; the residues are canonicalized recursively over fewer factors.
- A factorable chain is prepared once per term and canonicalized once: repeated chains no longer finalize each level
  (`tail 512`, §13.10). The admission walk is iterative, as the result's final test: a 100,000-term chain is simplified on a
  256 KiB thread. Budgets are never bypassed: every walk consumes its structural visits.
- The caches P3/P9 and the probes of `FactorEqualityProbe` are untouched.

### 13.9 Validation

- **Unit tests** (`ExpressionSimplifierGlobalFactoringTests`, 20 tests): every example of the mission with its values and its
  second pass (§2.1 to §2.4 of the brief), several common factors and multiplicities (an integral `x*x*y + x*y*y`), indivisible
  powers, the mixed chain in three orders and associations, a deterministic choice over the six orders of `a*b + a*c + b*c`,
  numeric semantics (floating-point sums in source order, overflow to an infinity, `NaN`, `-0f + -0f`, integral and unsigned
  wrapping, `-1 + y`, unsigned `0 - 5`), decimal and checked chains untouched, observable calls never merged (two calls of an
  unknown method stay two evaluations, in order), the refused shapes (logarithms, `sin*sin`, powers of calls, sums as
  factors, divisions, constant pairs, infinite constants) and the rules that still apply on them (`sin² + cos² = 1`, the binary
  factoring of a sub-sum), every policy, derived simplifiers, 300 random factorable chains (values and second pass), shared
  sub-chains against their copies, linear work on repeated chains, the session root after an exception, a budget refusal and a
  nested operation, and a deep refusal walked no more than by the linear test.
- **Security tests**: the factorable admission on extension nodes, impersonating call methods and impersonating operators
  (never read, inside an operation), the shared DAG of `2^50` paths (refused in 150 structural visits), a 100,000-term chain on
  a 256 KiB thread, the C1 known refusals with the two walks.
- **Existing tests** whose premise changed were updated with their reason (merged monomials, canonical products, chains
  canonicalized at once, S5A-05/06/07/09 fixed at the first pass, S5A-08/12 no longer super-polynomial, budget vehicles made
  larger); the C1/C2/C3b family tests run with the factorable family switched off against a level by level reference that
  merges monomials too, so the families it supersedes stay validated.
- Suites: Unit 14,707 passed (1 skipped), Security 392 (3 skipped), Functional 383, ETC Debug (`Coverage`) 350 (1 skipped).

**S5 campaigns** (master `2c3f96b9` against the branch, default policy):

| Campaign | master | C3c | Classification |
|---|---|---|---|
| `comparer` | `Equals(a,b) == Equals(S(a),S(b))`: 11 violations; 5 exceptions | 0 violations; 4 exceptions | new canonicalization (the 11 pairs are now identified); the exceptions are integral zero divisors the simplifier proves, thrown like the source |
| `canon` | `{x, x, y}`: 3 forms; `{x*y, y*z, 2}`: 4 forms | 1 form; 2 (free) / 1 (lambda) | new canonicalization |
| `converge` (70,420 cases) | `fixed@1` 52,416; cycles 1,685; no fixed point 1 | `fixed@1` 63,399; cycles 100; no fixed point 0 | new factoring and canonicalization; main residue `0 - c` (6,726 cases) gone |
| `diff` | VALUE 1 (pre-existing); no exception added, removed or changed | same; moves between `same`, `rounding`, `signedZero` and `extreme` (float `extreme` 205 → 215), one more `SIMPLIFY-THROWS-LIKE-SOURCE` for `int` and for `uint` | symbolic-equivalence latitude (reassociation, factoring at extreme values) |
| `effects` | 1 VALUE, user-code scenarios as expected | identical | unchanged |
| `s3` | `x*y + x*z` → `(y + z) * x` | `x * (y + z)` | canonical product, same value classes |
| `terminate` | 975 pre-existing `AdditionOfCos2andSin2Number` exceptions (S5A-01); largest visit count 241 | identical classes; 218 | unchanged |

**Differential corpus** (the 40,000 random chains of C3b under the default policy; 15,000 for each explicit policy and for the
derived simplifier). Each branch result is compared with master and evaluated against its source on twelve samples: no value
differs beyond the floating-point rounding of a reassociation, and no exception differs. Default policy: 6,965 results
identical to master, 22,367 new forms of identical values, 10,662 within rounding, 6 cases master refused for its budget now
simplified. Not a fixed point after one pass: 27,931 cases on master, 6,190 on the branch. The explicit policies give
identical classes (their operands are inert). The derived simplifier keeps its results but in 4 cases, where its rules compare
operands through the comparer, which simplifies with the built-in type.

### 13.10 Deterministic counters

Transformation and structural visits (bisection of the public limits), master against C3c:

| Case | tv master | tv C3c | sv master | sv C3c |
|---|---:|---:|---:|---:|
| `x+x+x` | 11 | 4 | 11 | 23 |
| `repeated 512` | 515 | 514 | 15,777 | 17,174 |
| `coef 128` | 647 | 646 | 5,127 | 4,634 |
| `tail 48` | 73 | 61 | 4,542 | 1,222 |
| `tail 512` | 769 | 641 | 981,738 | 18,838 |
| `twice 128` | 193 | 129 | 49,280 | 2,359 |
| `cancel 128` | 193 | 161 | 55,220 | 2,164 |
| `rightRep 128` | 131 | 130 | 2,807 | 3,184 |
| `xxx 16` | 76 | 17 | 102 | 88 |
| `linear 200` | 201 | 201 | 2,974 | 2,974 |
| `sinMid 16` | 1,435 | 19 | 10,259 | 261 |
| `mixed 8` (the mission chain) | 389 | 31 | 2,086 | 244 |
| `mixed 32` | > 1.5 s | 121 | > 1.5 s | 1,245 |
| `mixed 128` | did not end | 481 | — | 5,356 |
| `partial 128` | 4,997 | 641 | 48,052 | 3,723 |
| `cross 32` | 20,323 | 161 | 498,878 | 1,761 |
| `cross 128` | > 1.5 s | 641 | > 1.5 s | 7,501 |

The quadratic growth of the repeated chains is gone (`tail 512`: −98 % structural visits). The repeated chains whose spine
treatment was already linear cost a few more structural visits (`repeated 512` +9 %, `rightRep 128` +13 %): the factorable walk
after the linear one and the analysis of the terms; the very short ones too (`x+x+x`: +12 structural visits, 7 transformation
visits fewer).


### 13.11 BenchmarkDotNet

BenchmarkDotNet 0.14.0, in process, 8 warmup and 20 measured iterations, machine idle (no `llama-server`), four processes:
two of the branch, two of master (master run again after its first two processes stopped on `mixed 32`, 28.8 s per
operation, which the in-process toolchain refuses). The two master processes differ by up to 2x on some cases (process-level
noise already seen in C1 to C3b); the branch is compared with the **faster** master process, the conservative choice.

| Case | master (µs) | C3c (µs) | Time | Allocated master | Allocated C3c |
|---|---:|---:|---:|---:|---:|
| `a+b` | 0.95 | 0.93 | −2.8 % | 2.47 KB | 2.47 KB |
| `x+x+x` | 3.88 | 2.15 | −44.5 % | 1.54 KB | 3.65 KB |
| `repeated 16` | 11.47 | 10.02 | −12.7 % | 27.54 KB | 24.57 KB |
| `repeated 48` | 32.46 | 27.97 | −13.8 % | 84.53 KB | 69.87 KB |
| `repeated 512` | 387.99 | 310.37 | −20.0 % | 867.73 KB | 735.55 KB |
| `coef 24` | 78.00 | 86.95 | **+11.5 %** | 107.89 KB | 120.02 KB |
| `coef 128` | 407.04 | 437.81 | **+7.6 %** | 548.59 KB | 595.89 KB |
| `tail 48` | 281.72 | 41.45 | −85.3 % | 313.98 KB | 96.74 KB |
| `tail 512` | 35,805.92 | 467.08 | −98.7 % | 27,710.26 KB | 987.33 KB |
| `twice 48` | 330.80 | 36.09 | −89.1 % | 360.20 KB | 73.06 KB |
| `cancel 128` | 997.60 | 64.50 | −93.5 % | 1,526.49 KB | 163.89 KB |
| `rightRep 128` | 79.00 | 66.63 | −15.7 % | 192.11 KB | 166.28 KB |
| `xxx 16` | 25.83 | 5.01 | −80.6 % | 8.78 KB | 8.36 KB |
| `linear 200` | 62.28 | 61.34 | −1.5 % | 121.91 KB | 121.91 KB |
| `sinMid 16` | 2,283.35 | 10.63 | −99.5 % | 2,630.71 KB | 24.70 KB |
| `mixed 8` (the mission chain) | 414.42 | 25.87 | −93.8 % | 404.70 KB | 29.39 KB |
| `mixed 32` | 28.8 s | 106.99 | −99.9996 % | — | 117.31 KB |
| `partial 32` | 245.73 | 72.48 | −70.5 % | 296.11 KB | 108.27 KB |
| `cross 32` | 38,945.33 | 79.12 | −99.8 % | 32,932.08 KB | 130.56 KB |

The regressions are measured and explained: `coef n` (distinct coefficients and one repeated coefficient, a spine chain in
C3b) now goes through the analysis of the terms and one factoring round (the repeated coefficient `2` is factored out,
`2*(x0 + xn)`, which the spine treatment kept apart), +8 to +12 % time and allocations; `x+x+x` allocates the analysis arrays
(+2.1 KB) while running 45 % faster. The linear chains are unchanged (factoring mode `None`).
### 13.12 Behaviors deliberately unchanged, residual limits

- Phase B only factors the factors present in the terms: it never recognizes a sum as a factor of another term, which is why a
  term holding a sum refuses the chain (`x + y + a*(x + y)` keeps the levels, whose binary rule gives `(1 + a)*(x + y)`); powers
  are never split (`x^2 + x*y` stays).
- A coefficient produced by the binary factoring on a non-factorable chain was still left for the next pass
  (`x*y + (1 - x)*y` gave `y*(x + (1 + (0 - x)))`, S5 P14); since mission C3d it is canonical and the product is `y` (§14.3).
- A shared sub-chain beyond the revisit allowance, a chain holding a non-inert call, a division, a logarithm or a constant pair
  keeps the level by level treatment (with phase A at each level).
- Derived simplifiers keep their historical results; the factorable family and phase A are reserved to the built-in type.
- Free parameters of one type still tie in the canonical order (S4): a sum of free parameters may keep an order that depends on
  the source; bound parameters order by their scope.

## 14. Stabilization, idempotence and performance (mission C3d)

Mission C3d starts from master `b7ab5917` (C3c merged) and develops no new factoring family. Its goal is that one public call
returns the tree a second call returns, wherever the existing rules allow it without changing any permitted behavior, and that
the allocations C3c added go down. The baseline is a separate worktree of `b7ab5917`; every figure below compares the branch
with it, never the branch with itself.

### 14.1 Audit tool: the `stability` campaign (C3d.1)

`tests/ExpressionSimplifierAudit` gains the command `stability` (`Campaigns.Stability.cs`). For every case:

1. `E`, `S(E)`, `S(S(E))`, … are computed up to a fixed point, a cycle, an error or eight passes; forms are compared by the
   strict structural signature of the harness (`StrictForm`), never by a hash.
2. When one pass does not stabilize, the smallest subtree of `S(E)` that the second pass rewrites is located by a parallel walk
   of both trees (the *residue*), and the second pass is traced: the first rule whose output differs structurally from its
   input is the *responsible rule*.
3. The *family* of the case is the responsible rule and the shapes of the residue before and after, leaves abstracted
   (parameters renamed by first occurrence, constants other than `0`, `1`, `-1`, `2` printed `c`).
4. The first cases of each family are reduced: a node is replaced by a child, a parameter or the constant `0`, `1` or `2` of its
   own type, while the case keeps its kind (cycle or not stable) and its responsible rule. Every candidate is rebuilt by the
   framework factories, so the reduction never changes a type or an operator.

`Campaigns.RunStability` takes any case source and simplifier, so the external harness ran it on the differential corpus of
C3b/C3c (40,000 cases, default policy; 15,000 per explicit policy and for a derived simplifier). On `b7ab5917` it reproduces
the documented baseline exactly: 63,399 cases stable after one pass and 100 cycles on `converge`, 6,190 non-idempotent cases on
the corpus.

### 14.2 Families and root causes (baseline)

`converge` (3,507 cases not stable after one pass, 100 cycles) and the corpus (6,190 cases, 598 cycles), by responsible rule:

| Family (residue → second pass) | converge | corpus | Cause | Category of the brief | Decision |
|---|---:|---:|---|---|---|
| `(c - a) - t` ↔ `c + ((0 - a) + (0 - t))` (period 2) | 989 (64 cycles) | 3,580 (565 cycles) | `SubstractionWithAddition`/`SubstractionWithSubstraction` return the nodes they build untransformed; the next call canonicalizes them, and a canonical chain refused by the admission is rewritten back by the sign rules | rebuilt subtraction, binary rules × Flatten | corrected (F1) |
| `(c1 - c2) - a` | 889 | 2,545 (unsigned) | same unfinished reassociation (an unfolded constant pair); for an unsigned type the canonical `(0 - c) + t` | unfinished coefficient, numeric type | corrected (F1, F6) |
| `0 - t`, `(0 - a) + (0 - b)` | ≈ 210 | — | an all-subtracted canonical sum written `0 - t`, which `SubstractionWithZero` rewrites | rebuilt negation | corrected (F2) |
| `t / 1`, `(-a) / b`, `t / -1` | 1,075 | — | `DivisionOfDivision` returns its division untransformed | specialized rule (not C3) | corrected (F3), local |
| `c * (c * a)`, `c * -a`, `1 * a`, `-1 * a` | ≈ 230 | — | the canonical product only orders its factors; the commutation and the constant combination return their product untransformed | multiplicative canonicalization | corrected (F4) |
| `y * (x + (1 + (0 - x)))`, `y * (1 + (y - z))`, `1 * -2` | ≈ 140 | 23 | the coefficient of the binary factoring is built raw (`BuildFactoredProduct`) | unfinished coefficient | corrected (F5) |
| `(0 - a) + ((0 - b) + R)` ↔ `(0 - b) + ((0 - a) + R)` | 16 | 304 (256 cycles) | two free parameters of one type tie in the canonical order (S4) and keep their collection order, which the level path changes | additive reorganization | **kept, decision required** (§14.7) |
| `a + a*b → a*(1 + b)` at the second call | ≈ 100 | ≈ 470 | the factorable admission depends on the source shape (a constant pair such as `2 + 0`, a sum factor); the second call admits the chain and factors it | admission × Flatten | deferred (§14.7) |
| `x / (NaN * y) → NaN`, `-(NaN / x)` | ≈ 120 | — | the policy-dependent `NaN` fold of the next preparation (S5 P18 C2b) | particular numeric type, policy | kept |
| `x * (y * y) → x * y²`, `2 * 2^x → 2^(1 + x)`, `(1/x) + (1/x)` | ≈ 25 | — | `MultiplicationOfEqualsElements`, `PowerByZeroOrOne` after a canonicalization | specialized rule (not C3) | deferred |
| `x^x + x^y` throws `NullReferenceException` | 978 errors | — | `AdditionOfCos2andSin2Number` dereferences a non-constant exponent (pre-existing, S5A-01) | not C3 | deferred, separate fix |

### 14.3 Corrections (C3d.2)

All the corrections apply to the built-in type only (`StabilizesRebuiltForms`, which follows `MergesMonomials`, so that the
level by level references of the tests match the built-in type); derived simplifiers keep the historical rules.

- **F1, finished reassociations.** `SubstractionWithAddition` and `SubstractionWithSubstraction` transform the two nodes they
  rebuild from their prepared operands (`FinishReassociation`, through `TransformCoreWithPreparedOperands`: rules and
  finalization, one transformation visit each, no second preparation). One finishing step, not a loop.
- **F2, negated sums.** A canonical sum whose inert terms are all subtracted, in a type with an ordinary negation, is the
  negation of their sum (`IsNegatedSum`): the form `SubstractionWithZero` and `SubstractionWithNegate` give.
- **F3, finished nested divisions.** `DivisionOfDivision` transforms the division it builds (`FinishDivision`).
- **F4, normalized products.** The canonical product moves the ordinary negations of its inert factors out and multiplies its
  inert constant factors once (`NormalizeProductFactors`; a resulting `1` is dropped, `-1` becomes the sign, `0` is kept); the
  commutation `t * c → c * t` and the two constant combinations transform the product they build when it is one the next
  call rewrote (`FinishProduct`).
- **F5, canonical coefficients.** The coefficient of a binary factoring is the canonical sum of the terms of both coefficients
  (`CanonicalizeFactoredCoefficient`), negated as a whole when all its terms are subtracted (the sign the levels and the global
  factoring give such a group); a constant coefficient of a constant factor is folded. Only a coefficient that holds a
  subtraction, a negation or two constants is canonicalized (`HasAdditiveNegation`, `CountAdditiveConstants`, both without
  allocation): a sum of added terms keeps the historical node, since canonicalizing a coefficient that grows by one term per
  level made the `dag` family quadratic in allocations (§14.8).
- **F6, unsigned subtracted constants.** The subtracted constant of an unsigned canonical sum is folded to its modular value
  (`p - 9ul` gives `18446744073709551607 + p`), as `SubstractionOfConstants` folded `(0 - 9) + p` at the next call. This
  reverses a C3c choice (which kept `0 - c` for readability, a form no call ever left alone).

Guards found by the test suites and kept:

- The finishing re-entries run only on inert, finite arithmetic (`FinishesRebuilt`, `IsFinishableOperand`): on an opaque
  constant, a call, a member access or a decimal, the re-entered rules compared operands and added user `Equals` calls and
  comparer simplifications the S5 P15/P16 tests pin; on a `NaN` or an infinity they anticipated the policy-dependent `NaN` fold.
  Those cases keep the nodes as built.
- Decimal sums and products are never reassociated (their operators throw on overflow).
- `FinishProduct` finishes only the shapes the next call rewrote; finishing a plain `c * t` re-ran the comparing rules.

### 14.4 Representation invariants

1. **Factors**: inert factors in canonical key order, pinned factors after them in source order; numeric constant factors of
   one type folded into one, first; ordinary negations moved out of the product (`-(c * a)`, the fixed point of
   `MultiplicationWithNegate`).
2. **Terms**: inert terms in canonical order (ties of free parameters keep their collection order, S4), pinned terms after
   them; right-associated.
3. **Numeric coefficient**: on the left of the product (`c * a`).
4. **Implicit coefficients**: `1` never written; `-1` written as a negation or a subtracted term.
5. **Zero coefficients**: the term is dropped; a zero constant factor is kept until `CanDropOperand` allows the rules to drop the
   other factors.
6. **Negations**: a subtracted term inside a sum is `0 - t`; a sum whose terms are all subtracted is `-(sum)`; a product is
   `-(product)`.
7. **Subtractions**: a subtracted constant is folded into a negative (signed types) or modular (unsigned types) constant.
8. **Factored products**: the canonical product of the factor and of the canonical coefficient.

No result is promoted to `CanonicalizationState.Canonical`: the fixed point is measured, not proven, and the residual families of
§14.7 show it does not hold everywhere.

### 14.5 Optimizations (C3d.3)

- **O1.** `FactorCommonFactors` builds its monomials from the `AdditiveTermAnalysis` that `MergeIdenticalMonomials` computed for
  the same terms (`FactoringMonomial.FromAnalysis`); only the merged terms are decomposed again.
- **O3.** `GroupByFactors` chains the representatives of a hash bucket through an index array instead of one list per bucket.
- Not done: a dedicated path for very small sums (`x+x+x` keeps its 3.64 KB, the analysis arrays): the measured gain did not
  justify a second merging path. The repeated per-round dictionaries of `FindBestCandidate` stay (one round in every measured
  family but `wide`, §14.8).

### 14.6 Validation

**Suites**: Unit 14,717 passed (1 skipped), Security 392 (3 skipped), Functional 383, ETC Debug (`Coverage`) green. New:
`ExpressionSimplifierStabilityTests` (10 tests: each corrected family reaches a structural fixed point in one call under every
policy, with its values; derived simplifier unchanged; decimal product not reassociated; unsigned fold; budget refusal).
Updated with their reason: the unsigned forms (F6), S5A-05 (the multiplicative cases now finish in one pass, and the comparer
identifies them with their result), AUD-03 and P14 (stable in one pass), `negatedChainCancels` (distinct parameters of the same
names: one canonical chain), the comparer-batching scenarios (the built-in type builds the canonical coefficient itself; the
probe path is proven with a derived simplifier), and `NestedProductsByZero_StayBounded` (the structural work is now linear in
the depth: 398 then 798 visits, instead of quadratic).

**S5 campaigns** (`b7ab5917` against the branch, default policy):

| Campaign | b7ab5917 | C3d | Classification |
|---|---|---|---|
| `converge` (70,420) | `fixed@1` 63,399; cycles 100 | `fixed@1` 66,552; cycles 54 | stabilization; the remaining cycles hold a call (`Log`) or a non-finite constant, or are free-parameter ties |
| `comparer` | `Equals(a,b) == Equals(S(a),S(b))`: 0 violations; 4 exceptions | 0 violations; 1 exception | 3 integral zero divisors the first pass now proves (§14.6 below); the remaining one is the `AdditionOfCos2andSin2Number` defect |
| `canon` | identical | identical | — |
| `diff` | no exception added, removed or changed | same; only the `double` and `float` rows move, by at most six cases, between latitude classes (`same`, `rounding`, `signedZero`, `extreme`); every exception column is unchanged | symbolic-equivalence latitude |
| `effects` | identical | identical | — |
| `s3` | `x / (1/x)` gives `(x ** 2) / 1` | `x ** 2` | stabilization, same value classes |
| `terminate` | 975 exceptions (S5A-01); largest visit count 218 | 974; 382 | the finishing re-entries; well within the budgets |

**Exception difference explained.** On `b7ab5917` the first pass left an integral zero divisor unproved
(`1 / (x - (x - (0 - 2)))`, that is `1 / -2`, `0` for `int`), and the comparer's own simplification of that result threw. The
first pass now finishes the reassociation and proves the divisor, so `Simplify` throws `DivideByZeroException` one call
earlier, as `DivideWithZeroOrOne` already does on a proven integral zero divisor and as the source does at every evaluation.

**Differential corpus.** Every branch result is compared with `b7ab5917` and evaluated against its source on twelve samples:

| Policy | same | new form, same values | rounding | value or exception difference | non-idempotent b7ab5917 → C3d |
|---|---:|---:|---:|---:|---:|
| default (40,000) | 34,353 | 4,189 | 1,458 | **0** | 6,190 → 782 |
| each explicit policy (15,000) | 12,865 | 1,590 | 545 | **0** | 2,347 → 322 |
| derived simplifier (15,000) | 15,000 | 0 | 0 | **0** | unchanged |

The explicit policies give identical classes (the operands are inert; the four policies were identical before the last change of F5, and `TrustDeclarations` was measured again after it); the derived simplifier keeps its results exactly.

### 14.7 Residual cycles and non-idempotence, and why

- **Free-parameter ties (304 corpus cases, 256 cycles; 16 converge cycles).** Two distinct free parameters of one type have no
  canonical order (S4, documented in `ExpressionCanonicalOrder`); the stable sort keeps their collection order, and a second
  call that takes the level path collects them in another order. Ordering them by name would remove the cycles but would invent
  an order the S4 design deliberately refuses; this is left to a decision.
- **Admission-dependent factoring (≈ 470 corpus cases).** A constant pair in the source (`(p0*p1) + (p0 + (2 + 0))`) or a term
  with a sum factor refuses the factorable family, so phase B does not run; the second call sees `2 + (p0 + p0*p1)`, admits it
  and factors `p0`. Admitting constant pairs would revisit the exactness decisions of C3c (signed zeros).
- **Finishing left out on purpose.** Calls (`Log`, `Sin`), opaque constants, decimals and non-finite constants keep their
  nodes as built (§14.3); the `NaN` family stays with the policy.
- **Specialized rules** (`MultiplicationOfEqualsElements`, the reciprocal powers): outside C3, deferred.
- **`AdditionOfCos2andSin2Number`** throws `NullReferenceException` on `x^x + x^y` (978 `converge` errors, pre-existing): a
  one-line guard, deferred to a separate fix.
- **Pre-existing explosion outside C3**: a subtraction chain of division terms (`1 - x1/x0 - x2/x0 - …`, never admitted)
  costs 7.7 ms at 16 terms and 1.4 s at 64 on `b7ab5917` as on the branch (§14.9).

The simplifier is therefore **not** globally idempotent or canonical.

### 14.8 Growth of the partial factorings (phase E)

Harness mode `growth` (one process per binary, CPU affinity fixed, machine idle): families of 8 to 512 terms; time (median of
seven rounds), allocations, structural visits (bisection of the public limits), the factoring counters and the size of the
result. Families: `shared` (`a_i * x`), `none` (`a_i * b_i`), `crossed` (`x*a_i + y*a_i`), `ties` (`a_i * a_(i+1)`, every
factor in two terms), `repeated` (`(a_i * a_i) * x`), `wide` (six factors per term, one shared), `collide` (free parameters of
one type hash alike), `dag` (one shared instance of `(u + v)` as a factor of every term), `coefshared` (constant coefficients).

| Family, 512 terms | b7ab5917 µs | C3d µs | b7ab5917 KB | C3d KB | structural visits (both) | rounds | factor comparisons | result nodes (both) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `shared` | 1,102 | 988 | 1,888 | 1,667 | 26,055 | 2 | 2,560 | 1,025 |
| `none` | 744 | 792 | 905 | 905 | 32,038 | 0 | 0 | 2,047 |
| `crossed` | 1,192 | 1,107 | 1,886 | 1,669 | 31,973 | 6 | 3,086 | 515 |
| `ties` | 20,439 | 20,028 | 60,933 | 60,748 | 1,280,854 | 513 | 394,496 | 1,535 |
| `repeated` | 4,778 | 4,699 | 3,697 | 3,475 | 65,826 | 2 | 2,048 | 2,049 |
| `wide` | 17,962 | 17,769 | 15,760 | 15,539 | 177,168 | 4 | 6,800 | 4,003 |
| `collide` | 21,682 | 19,561 | 60,472 | 60,288 | 1,283,552 | 507 | 391,403 | 1,541 |
| `dag` | 28,352 | 34,390 | 19,511 | 19,511 ¹ | 682,747 | 0 | 0 | 1,027 |
| `coefshared` | 1,363 | 1,426 | 1,744 | 1,698 | 14,276 | 1 | 257 | 1,027 |

¹ Before the restriction of F5 (§14.3) the branch took 73,199 µs, 111,805 KB and 2,664,361 structural visits on `dag 512`
(a canonicalization of the growing coefficient at every level); after it the structural visits are those of `b7ab5917` at every
size, and the remaining time difference (+7 % at 64 terms, +21 % at 512) is the allocation-free scan of the coefficient.

- Every family keeps the structural visits and the result of `b7ab5917` at every size (the corrections of C3d do not apply to
  these sums of products), and the allocations go down by up to 12 % (O1, O3).
- **Linear**: `shared`, `none`, `crossed`, `repeated`, `wide`, `coefshared`: a constant number of rounds (one per shared
  candidate), comparisons linear in the factors.
- **Quadratic, unchanged from C3c**: `ties` and `collide`, where every factor is shared by exactly two terms: each round factors
  one pair and indexes every factor again, so the rounds grow with `n` and the comparisons as `1.5 n²` (394,496 at 512). Every
  indexed factor consumes one structural visit, so the work stays under the budget (the default limits refuse such a chain
  instead of running away). An incremental index (updating the candidate counts of the terms a round removes instead of
  re-indexing) would make it linear; it is a change of the phase B algorithm, left to a later mission.
- **Quadratic, level by level (not admitted)**: `dag` (its factor is a sum, which the factorable admission refuses): the binary
  factoring rebuilds the product at every level, as on `b7ab5917`.

### 14.9 Measures

**BenchmarkDotNet** 0.14.0, in process, 8 warmup and 20 measured iterations, four processes run one after the other with the same
CPU affinity (performance cores) on an idle machine: `b7ab5917`, branch, `b7ab5917`, branch. The two processes of one binary
differ by less than 4 %; the table compares the faster process of each side (before the last restriction of F5, which only
concerns the binary factoring of non-admitted chains and changes none of these cases' visits).

| Case | b7ab5917 µs | C3d µs | Time | b7ab5917 KB | C3d KB | Allocated |
|---|---:|---:|---:|---:|---:|---:|
| `a+b` | 0.91 | 0.92 | +0.8 % | 2.47 | 2.47 | 0.0 % |
| `x+x+x` | 2.12 | 2.12 | 0.0 % | 3.65 | 3.64 | −0.3 % |
| `repeated 16` | 10.00 | 9.57 | −4.3 % | 24.57 | 21.96 | −10.6 % |
| `repeated 48` | 27.59 | 26.12 | −5.3 % | 69.87 | 60.03 | −14.1 % |
| `repeated 512` | 306.27 | 292.27 | −4.6 % | 735.55 | 627.03 | −14.8 % |
| `coef 8` | 33.07 | 33.21 | +0.4 % | 46.85 | 44.66 | −4.7 % |
| `coef 24` | 87.21 | 86.31 | −1.0 % | 120.02 | 114.81 | −4.3 % |
| `coef 128` | 437.81 | 437.02 | −0.2 % | 595.89 | 569.71 | −4.4 % |
| `tail 48` | 40.15 | 39.76 | −1.0 % | 96.74 | 85.94 | −11.2 % |
| `tail 512` | 460.89 | 443.17 | −3.8 % | 987.33 | 869.66 | −11.9 % |
| `twice 48` | 36.05 | 34.52 | −4.2 % | 73.06 | 66.45 | −9.0 % |
| `cancel 128` | 64.99 | 60.97 | −6.2 % | 163.89 | 142.30 | −13.2 % |
| `linear 200` | 60.48 | 61.86 | +2.3 % | 121.91 | 121.91 | 0.0 % |
| `sinMid 16` | 10.50 | 10.11 | −3.7 % | 24.70 | 21.76 | −11.9 % |
| `mixed 8` | 25.62 | 25.50 | −0.5 % | 29.39 | 28.44 | −3.2 % |
| `mixed 32` | 106.49 | 105.28 | −1.1 % | 117.31 | 110.03 | −6.2 % |
| `partial 32` | 70.58 | 71.59 | +1.4 % | 108.27 | 103.07 | −4.8 % |
| `cross 32` | 76.14 | 74.68 | −1.9 % | 130.56 | 118.89 | −8.9 % |
| `cycReassoc` (`(1 - y) - x/z`) | 8.55 | 8.48 | −0.8 % | 12.13 | 11.96 | −1.4 % |
| `cycConstPair` (`2 - (x - 0.5)`) | 2.29 | 2.28 | −0.3 % | 3.82 | 3.82 | 0.0 % |
| `cycNestedDiv` (`x / (1/x)`) | 3.09 | 3.42 | **+10.6 %** | 2.81 | 2.86 | +1.8 % |
| `cycProduct` (`(x * -2) * -2`) | 1.00 | 1.66 | **+65.6 %** | 1.58 | 2.73 | +72.8 % |
| `cycCoefficient` (`x*y + (1 - x)*y`) | 10.88 | 10.61 | −2.5 % | 11.51 | 12.93 | +12.3 % |
| `subChain 16` (`1 - x1/x0 - … - x16/x0`) | 7,670 | 8,498 | **+10.8 %** | 7,214 | 7,423 | +2.9 % |
| `subChain 64` | 1,405,723 | 1,361,545 | −3.1 % | 1,148,802 | 1,024,074 | −10.9 % |

- The families C3c optimized keep their gains; their allocations go down by 4 to 15 % (O1, O3) and their time by up to 6 %.
- The three regressions are the price of the finishing step on tiny or level by level trees, and each is justified: `cycProduct`
  reaches `4 * x` in one call where `b7ab5917` needed two (`-2 * (-2 * x)` first, 2.00 µs for both calls), likewise
  `cycNestedDiv` (`x ** 2` instead of `(x ** 2) / 1`); `subChain 16` runs the finishing re-entries and their operand scans at
  every level of a chain that the admission refuses (+3 % transformation visits, +9 % structural visits).
- `x+x+x` keeps its allocations (§14.5). `subChain 64` shows a pre-existing super-linear cost of the non-admitted subtraction
  chains of divisions (7.7 ms at 16 terms, 1.4 s at 64, on both binaries): outside the C3 families, to be studied separately.

**Deterministic counters** (harness mode `counters`, transformation and structural visits by bisection of the public limits):
identical to `b7ab5917` on every scenario of the mission (`a+b` to `cross 32`, results identical as well); `cycNestedDiv` and
`cycProduct` take one more transformation visit (the finishing step) and reach their second-pass result; `cycCoefficient` takes
five structural visits fewer (57 → 52); `subChain 16` takes 6,934 transformation visits instead of 6,724 and 73,776 structural
visits instead of 67,715.

### 14.10 Possible next steps

- A decision on the free-parameter ties (§14.7): order them by name as a last resort, or keep the S4 policy.
- An incremental candidate index for phase B (§14.8, `ties`/`collide`).
- The admission of constant pairs and of sum factors by the factorable family, with their exactness proofs.
- The `AdditionOfCos2andSin2Number` guard and the cost of the non-admitted division chains (done in §15).

## 15. Trigonometric rule and quotient chains

Two pre-existing defects of `ExpressionSimplifier`, found by the S5 campaigns and deferred by C3d (§14.7, §14.10): the
`NullReferenceException` of `AdditionOfCos2andSin2Number` on powers with a symbolic exponent (S5A-01), and the cost of the
additive chains of quotients `1 - x1/x0 - x2/x0 - … - xn/x0` (`subChain`, §14.9). The baseline is a separate worktree of the
diagnostic commit `d9805c58` (master `ad0a65c4` plus opt-in counters and the reproduction tests); every figure compares the
branch with it.

### 15.1 Reproduction (diagnostic commit)

- `x^x + x^y`, `x^2 + x^y`, `x^y + x^2`, `x^(x+1) + y^2`, `x^sin(y) + x^2`, `sin(x)^y + cos(x)^2` threw
  `NullReferenceException` from `Simplify` and from the comparer (`ExpressionSimplifierTrigonometricRuleTests`,
  `ExpressionSimplifierDeepAuditTests.S5A01_…`).
- The quotient and product rules (`DivisionOfCosAndSinNumber`, `DivisionOfSinAndCosNumber`, `MultiplicationOfCosAndTanNumber`,
  `MultiplicationOfTanAndCosNumber`, `DivisionOfSinAndTanNumber`) called directly, as a derived simplifier may call them,
  rewrote foreign methods: `DegreeTrigonometry.Sin(x) / DegreeTrigonometry.Cos(x)` (a test type implementing
  `ITrigonometricFunctions<double>` explicitly, with public degree-based `Sin`/`Cos`) became `double.Tan(x)`, and the second
  argument of a two-argument `Sin(x, s) / Cos(x, t)` was dropped. Through the public entry points the effect gate refuses
  every rule on a call of a user method under every policy, so no public result was wrong: the defect was latent.
- `subChain`: opt-in counters in `SimplificationMetadataStatistics` (`ProbeComparisons`, `ProbeFastPathDecisions`,
  `ComparerSimplifications`, `ComparerMemoHits`, `AdditiveCanonicalizations`), and the S5 harness command
  `profile <family> <n>` with the families `subdiv` (left-associated), `subdivR` (right-associated), `subdivB` (a balanced
  group subtracted once), `subdivM` (alternating signs), `subdivD` (distinct denominators) and `subdivL` (`long`).

### 15.2 Root cause of the `NullReferenceException`

`AdditionOfCos2andSin2Number` read `left.Right as ConstantExpression` and then `.Value` without testing the cast: any exponent
that is not a constant (a parameter, a call, a computed expression) dereferenced `null`. The rule is a candidate for every sum
of two ordinary powers, so the defect hit every such sum, and the comparer, which simplifies first.

### 15.3 Correction of the trigonometric rules

- **Shape before value.** The identity checks every shape before reading any value: two ordinary powers of one type, both
  exponents the `double` constant `2` (`IsSquareExponent`), both bases calls of the sine and the cosine of that type with one
  argument each, then the structural identity of the arguments. Any other shape declines (`null`), never throws.
- **Exact function of the type.** `TryGetTrigonometricArgument` (and `TryMatchTrigonometricPair` for the quotients and
  products) accepts a call only when it is exactly the public static `T F(T)` function of the call's own result type, one
  argument, its provenance checked first (`ExpressionReflectionProvenance.IsRuntime`, `IsSameMember`, S5 A-10): an overload of
  another arity, a homonym with other values (a degree-based sine) or an impersonating reflection object never matches.
  `TrigonometricMethods` resolves `null` for a function the type does not declare with that signature and return type (an
  explicit interface implementation), and the rule then declines instead of building a call of `double`.
- Tests: `ExpressionSimplifierTrigonometricRuleTests` (non-constant exponents, other constant exponents, other arguments or
  functions, foreign methods called directly or through a derived simplifier, extension operands, effectful arguments, the
  identities that still apply) and `ExpressionTrigonometricRuleSecurityTests` (impersonating methods declined without being
  read; mixed calls keep the impersonated evaluation). The deep-audit test `S5A01_…_Declines` pins the fix.

### 15.4 Root cause of the cost of the quotient chains

A chain `1 - x1/x0 - … - xn/x0` was refused by the linear family (a division is not a linear term, §12) and simplified level
by level. At every level `SubstractionOfEqualsElements` compares the canonical prefix `P_k` with the new quotient and the
constant; the comparer simplifies `P_k` again, and that simplification rebuilds the prefix level by level through the `0 - t`
re-entries of the sign rules. The work is cubic in `n`, and 97 % of the transformation visits ran inside comparer
simplifications: for 64 quotients, 373,830 transformation visits, 25.8 million structural visits and 345,408 comparer
simplifications (2.4 s).

### 15.5 Correction: linear quotients

A linear chain (`IsLinearChain`, §12) of `double` or `float` may now hold **linear quotients** (`IsLinearQuotient`): an
ordinary division of a parameter by a parameter, of the chain's type. `LinearChainOperands` keeps its proof obligations:

- the numerators are parameters that the chain holds nowhere else (as a term, a factor or another numerator);
- a denominator may divide several quotients (`_denominators`) but is never a term, a factor or a numerator;
- every other condition of the linear family is unchanged (constants, coefficients, crossed nodes, subtracted groups).

Why the result is the level by level result. No rule prepares such a quotient into anything else (no constant, no negation,
no nested division, no call: a field division of two parameters never throws in IEEE-754). Two operands of a level always hold a
parameter the other does not hold (a term, a factor or a numerator), the simplifier never introduces a parameter and never
removes one from such a chain, so the factoring comparisons of `AdditionOfEqualsElements` and `SubstractionOfEqualsElements`
fail at every level and nothing cancels, exactly as for the parameters of a linear chain. The accepted chain is therefore
rebuilt canonically without any comparison: structurally the tree the levels give (pinned by
`ExpressionSimplifierFlattenTests.QuotientChains_AreAccepted_AndGiveTheLevelByLevelResult` against a derived simplifier).

Refused on purpose, and kept level by level (`OtherQuotientChains_AreDeclined_AndKeepTheLevelByLevelResult`): integral quotients
(truncating, throwing on a zero divisor), decimal chains, a quotient whose numerator or denominator is not a parameter, a
denominator that is also a term, a factor or a numerator, a repeated numerator. The spine family (§12.4) keeps its linear terms
only (`IsSpineTerm`): a quotient is never a spine term.

Tests: `ExpressionSimplifierDivisionChainTests` (values in every type and shape, one result under every policy, effectful
chains keep their evaluations, derived simplifiers keep their rules, budgets refuse cleanly at the limit, shared quotient
instances treated once, a 2,000-term chain on a small stack, concurrency and re-entrancy, linear work).

### 15.6 Validation

**Suites**: Unit 14,736 passed (1 skipped), Security 394 (3 skipped), Functional 383, ETC Debug (`Coverage`) 350 (1 skipped).

**S5 campaigns** (`d9805c58` against the branch, default policy, 1,000 seeds and 1,000 nested cases):

| Campaign | d9805c58 | Branch | Classification |
|---|---|---|---|
| `terminate` | 881 `NullReferenceException` (`AdditionOfCos2andSin2Number`); largest visit count 129 | 0 exceptions; 140 | S5A-01 fixed; the 881 cases now run their rules (well within the budgets) |
| `converge` (64,450) | `error@1` 879, `error@2` 92; `fixed@0` 1,640, `fixed@1` 61,672; cycles 15 | no error; `fixed@0` 2,129, `fixed@1` 62,154; cycles 15 | S5A-01 fixed; the cases not stable after one pass are the same 152 |
| `stability` | same categories as `converge` | same as `converge` | one case moves between the families `(finalization)` and `FlattenAdditiveChain` (a quotient chain now admitted) |
| `s3` | `x^y + z^2` throws | `(z ** 2) + (x ** y)` | S5A-01 fixed |
| `comparer`, `diff`, `effects`, `canon` | — | byte-identical | — |

**Differential corpus** (the corpus of C3b–C3d; every branch result compared with `d9805c58`, then evaluated against its source
on twelve samples when it differs). `C3E_QUOTIENTS=1` adds quotient terms (parameter by parameter, parameter by constant) and up
to sixteen parameters per case.

| Corpus | Cases | same | different | non-idempotent d9805c58 → branch |
|---|---:|---:|---:|---:|
| default | 40,000 | 40,000 | **0** | 782 → 782 |
| each explicit policy | 15,000 | 15,000 | **0** | 322 → 322 |
| derived simplifier | 15,000 | 15,000 | **0** | 10,501 → 10,501 |
| quotients, default | 40,000 | 40,000 | **0** | 4,873 → 4,864 |
| quotients, derived simplifier | 15,000 | 15,000 | **0** | 6,012 → 6,008 |

Every first-pass result is identical; the admitted quotient chains only make a few second passes reach the first-pass result.

### 15.7 Growth (`profile`)

S5 harness `profile <family> <n>`, one process per measure, median of the timed runs; a family stops after the first size whose
median exceeds 2 s. Transformation visits are deterministic.

| Family | n | d9805c58 ms | branch ms | d9805c58 transformation visits | branch transformation visits |
|---|---:|---:|---:|---:|---:|
| `subdiv` | 16 | 8.56 | 0.04 | 6,934 | 50 |
| `subdiv` | 64 | 2,388 | 0.16 | 373,830 | 194 |
| `subdiv` | 256 | — | 0.48 | — | 770 |
| `subdivD` | 64 | 2,368 | 0.35 | 373,830 | 194 |
| `subdivM` | 24 | 3,168 | 0.04 | 1,112,766 | 74 |
| `subdivM` | 256 | — | 0.51 | — | 770 |
| `subdivB` | 64 | 2,517 | 393 | 376,046 | 294,472 |
| `subdivB` | 128 | — | 4,182 | — | 2,227,336 |
| `subdivR` | 24 | 2,917 | 1,540 | 907,610 | 811,813 |
| `subdivL` | 128 | 2.61 | 2.39 | 513 | 513 |

- `subdiv`, `subdivD` (distinct denominators) and `subdivM` (alternating signs) are now linear: `3n + 2` transformation
  visits, no comparer simplification.
- `subdivL` (`long`) was already linear: the effect gate refuses the rules on integral divisions, which may throw.
- **Residual limit.** `subdivR` (right-associated, `1 - (x1/x0 - (x2/x0 - …))`) and `subdivB` (a balanced group subtracted
  once) stay super-linear: a subtracted group is not a term of the linear family, so their roots stay level by level and the
  comparer rebuilds the subtracted groups. Admitting them needs the factorable family of C3c with quotient atoms, a change of
  its proof obligations; it is out of the scope of this mission. Their cost goes down a little (−11 % and −22 % visits), as
  inner groups are now admitted as linear chains (one main chain flattened instead of none; at 16 terms 210 and 451 chains
  flattened inside the comparer, admission walks 1,404 → 452 and 4,811 → 2,644).
- Mixed-sign quotient chains keep the free-parameter ties of S4 (§14.7): their result is the level by level result, which is
  not always idempotent either.

### 15.8 Measures

**Reduced validation (user decision).** To save about one hour of machine time, the branch growth profile of `subdivR` stops at
24 terms and BenchmarkDotNet runs a targeted list only: `subChain 16/64` and the quotient variants `subChainM 24`,
`subChainD 64`, `subChainF 64`, plus the C3c/C3d references (`a+b`, `x+x+x`, `repeated 16/48/512`, `coef 24/128`,
`tail 48/512`, `twice 48`, `cancel 128`, `linear 200`, `sinMid 16`, `mixed 8/32`, `partial 32`, `cross 32`) and the harness
`growth` families (`dag`, `ties`, `collide` among them).

**BenchmarkDotNet** 0.14.0, in process, 8 warmup and 20 measured iterations, four processes run one after the other pinned to
the performance cores at high priority: `d9805c58`, branch, `d9805c58`, branch. The table compares the faster process of each
side; the two processes of one binary differ by less than 6 % (9 % for `tail 48` on `d9805c58`).

| Case | d9805c58 µs | branch µs | Time | d9805c58 KB | branch KB | Allocated |
|---|---:|---:|---:|---:|---:|---:|
| `a+b` | 0.90 | 0.89 | −2.1 % | 2.47 | 2.47 | 0.0 % |
| `x+x+x` | 2.07 | 2.07 | +0.2 % | 3.64 | 3.64 | 0.0 % |
| `repeated 16` | 9.51 | 9.27 | −2.6 % | 21.96 | 21.96 | 0.0 % |
| `repeated 48` | 26.72 | 25.53 | −4.4 % | 60.03 | 60.03 | 0.0 % |
| `repeated 512` | 287.21 | 285.94 | −0.4 % | 627.03 | 627.03 | 0.0 % |
| `coef 24` | 84.03 | 84.31 | +0.3 % | 114.81 | 114.81 | 0.0 % |
| `coef 128` | 426.86 | 430.87 | +0.9 % | 569.73 | 569.71 | 0.0 % |
| `tail 48` | 37.93 | 38.58 | +1.7 % | 85.94 | 85.94 | 0.0 % |
| `tail 512` | 438.66 | 448.09 | +2.1 % | 869.66 | 869.66 | 0.0 % |
| `twice 48` | 34.61 | 34.91 | +0.9 % | 66.45 | 66.45 | 0.0 % |
| `cancel 128` | 59.18 | 59.91 | +1.2 % | 142.30 | 142.30 | 0.0 % |
| `linear 200` | 60.24 | 59.29 | −1.6 % | 121.91 | 121.91 | 0.0 % |
| `sinMid 16` | 9.75 | 9.79 | +0.4 % | 21.76 | 21.76 | 0.0 % |
| `mixed 8` | 24.99 | 24.79 | −0.8 % | 28.44 | 28.44 | 0.0 % |
| `mixed 32` | 101.12 | 102.71 | +1.6 % | 110.03 | 110.03 | 0.0 % |
| `partial 32` | 69.83 | 70.01 | +0.3 % | 103.07 | 103.07 | 0.0 % |
| `cross 32` | 73.12 | 73.61 | +0.7 % | 118.89 | 118.89 | 0.0 % |
| `subChain 16` | 8,026.95 | 17.07 | **−99.8 %** | 7,422.96 | 17.83 | −99.8 % |
| `subChain 64` | 1,332,638.65 | 64.47 | **÷ 20,670** | 1,024,072.95 | 65.56 | ÷ 15,620 |
| `subChainM 24` (alternating signs) | 1,882,977.92 | 25.75 | **÷ 73,120** | 1,310,054.66 | 23.20 | ÷ 56,470 |
| `subChainD 64` (distinct denominators) | 1,318,146.36 | 67.02 | **÷ 19,670** | 1,024,072.84 | 68.87 | ÷ 14,870 |
| `subChainF 64` (`float`) | 1,380,861.47 | 73.98 | **÷ 18,670** | 1,024,072.01 | 65.38 | ÷ 15,660 |

- The reference families of C3c/C3d allocate exactly what they did and their times stay within the noise of the two processes
  (−4.4 % to +2.1 %): the new test (`IsLinearQuotient`) runs only on the operands that are not linear terms, by type tests.
- The quotient chains go from seconds to tens of microseconds, linearly in their length.

**Harness `growth` families** (`shared`, `none`, `crossed`, `ties`, `repeated`, `wide`, `collide`, `dag`, `coefshared`, 8 to 512
terms, §14.8): transformation visits, structural visits and result sizes identical to `d9805c58` at every size; allocations
equal up to a few hundred bytes of measurement noise; times within −3 % to +4 % (`dag 512`: 33.6 ms and 34.8 ms).

### 15.9 Residual limits

- Right-associated and balanced subtracted groups of quotients (`subdivR`, `subdivB`) stay super-linear (§15.7).
- Quotients of other shapes (a constant or a product numerator, a sum denominator) and integral or decimal quotient chains keep
  the level by level path, with its cost.
- The free-parameter ties (S4) and the other residual families of §14.7 are unchanged.

## 16. Grouped quotient chains

The residual limit of §15.9: the right-associated and balanced subtracted groups of quotients, `subdivR`
(`1 - (x1/x0 - (x2/x0 - (… - xn/x0)))`) and `subdivB` (`1 - ((x1/x0 + x2/x0) + (x3/x0 + x4/x0))`), stayed super-linear.
The baseline is `master` `ed3ea136` (PR #705), built from a separate worktree; every figure compares the branch with it.

### 16.1 Reproduction and root cause

Diagnostic commit: the S5 harness `profile` reports the admission refusals per cause and the rule candidacies and declinations
per rule, split between the main transformation and the comparer simplifications (opt-in, behavior-neutral), and gains the
families `subdivRD` (distinct denominators), `subdivRF` (`float`), `subdivBM` (balanced, mixed signs) and `subdivBF`.

Baseline growth (`ed3ea136` with the diagnostic commit, one process per point, median of the timed runs; a family stops after
the first size above 3 s, and the right-associated families at 24 quotients, whose next size would take minutes per run):

| Family | n | transformation visits | structural visits | comparer simplifications | median ms |
|---|---:|---:|---:|---:|---:|
| `subdivR` | 4 | 127 | 574 | 44 | 0.14 |
| `subdivR` | 8 | 869 | 5,340 | 316 | 0.94 |
| `subdivR` | 12 | 4,313 | 31,210 | 1,438 | 4.8 |
| `subdivR` | 16 | 22,085 | 189,431 | 7,046 | 27.8 |
| `subdivR` | 24 | 811,813 | 10,188,073 | 247,450 | 1,509 |
| `subdivB` | 8 | 976 | 4,273 | 168 | 1.3 |
| `subdivB` | 16 | 6,040 | 34,384 | 720 | 9.4 |
| `subdivB` | 32 | 40,744 | 344,777 | 2,976 | 34.9 |
| `subdivB` | 64 | 294,472 | 3,616,658 | 12,096 | 392 |
| `subdivBM` | 8 | 512 | 2,870 | 168 | 0.65 |
| `subdivBM` | 16 | 8,320 | 70,732 | 2,640 | 10.2 |
| `subdivBM` | 24 | 293,292 | 3,813,720 | 89,414 | 570 |

`subdivRD` (distinct denominators) and `subdivRF` (`float`) have exactly the counters of `subdivR` at every size (1.6 s at 24).

At 8 quotients 748 of the 869 transformation visits of `subdivR` run inside comparer simplifications, and at 12 quotients every
division rule is a candidate 990 times there (each quotient is transformed again about 80 times). The mechanism:

1. The linear family refuses the root at once (a subtraction with a crossed right operand, `SubtractedGroup`, spine index 0),
   and so does the factorable family (a quotient is not a factorable term, §13.4): the root is simplified level by level.
   Each inner sub-chain without a subtracted group is admitted as a linear chain (§15.5); the admission walks themselves are
   cheap (one or two nodes each).
2. Every level `A - B` whose prepared `B` is a canonical sum is reassociated (`SubstractionWithAddition`,
   `SubstractionWithSubstraction`, finished by `FinishReassociation`), which transforms the rebuilt nodes again; the canonical
   form `(0 - q) + R` then goes through `SubstractionWithZero(0, t)` and `AdditionWithNegate`, whose comparison
   (`EqualsKeepingSimplifiedForms`) simplifies both operands through the comparer.
3. The canonical sums the comparer simplifies hold the symbolic zeros of `0 - q`: a zero is not a linear term, so they are
   refused as linear chains (`NonLinearTerm`, 378 refusals at 12 quotients) and simplified level by level again, with the same
   re-entries one comparison deeper. The memo of S5 P9 answers most repeated comparisons (1,294 hits for 1,438
   simplifications at 12), but each level still simplifies a canonical prefix of growing length.

The admission refusals, the walks of `IsLinearChain` and `IsFactorableChain` and `SubstractionOfEqualsElements` are not the
cost: the cost is the repeated comparison-driven simplification of already prepared, already canonical groups.

### 16.2 Reference characterization

Before any production change, `ExpressionSimplifierGroupedQuotientReferenceTests` pins, with literal expectations that pass on
`ed3ea136`, the result of one and two calls of the built-in simplifier on `subdivR`, `subdivB`, `subdivBM`, `subdivRD`,
`subdivRF` and the `long` variant under the six policies of the brief (identical under all of them), the values on finite,
zero, negative zero, infinite, NaN, tiny and huge operands and zero divisors (within the S3 reassociation latitude), the
exceptions of the integral variant (a zero divisor throws as the source does) and the order of observable evaluations around a
grouped chain (the simplification itself runs none). Two observations:

- The first-pass result of every grouped chain of these families is **exactly the canonicalization of its signed terms**: the
  result of the linear chain of the same signed terms in source order, term instance for term instance (`subdivR n` gives the
  result of the alternating chain `subdivM n`, `subdivB n` the one of `subdiv n`; `subdivR 4` gives
  `1 + ((0 - x1/x0) + ((0 - x3/x0) + (x2/x0 + x4/x0)))`). No factoring, cancellation, merging or constant folding happens.
- With mixed signs the second pass reorders the subtracted terms (`0 - x3/x0` before `0 - x1/x0`): the free-parameter ties of
  S4 (§14.7, §15.9), unchanged here.

The built-in simplifier itself is the reference of every differential test: `ExpressionSimplifier.GroupedQuotientChainsDisabled`
(internal, per thread, audits and tests only) switches the new family off and leaves every other path as it is, so the
simplifier treats such a chain level by level, as before. A derived simplifier is not the reference (its plan differs since
C3c, and it keeps the level by level treatment anyway).

### 16.3 Admission: `IsGroupedLinearQuotientChain`

`FlattenAdmission` tests the family only when the linear walk refused the chain **for a subtracted group** (its first refusal
cause is `SubtractedGroup`), after the factorable family refused it too, for the exact built-in type, inside an operation.
Every other linear refusal is a refusal of this family as well (its conditions are those of a linear chain, with at most one
constant and no anchor), so no other chain is walked once more. The conditions:

1. the chain is `double` or `float`;
2. every crossed node is an ordinary `Add` or `Subtract` of that type (`AsCrossedAdditiveNode`, `IsOrdinaryBinaryArithmetic`):
   no custom, lifted or checked operator (a checked node is not crossed, so it is a term, and no term is one);
3. no crossed node has two constant operands;
4. every term is a linear term (a parameter, a finite non-zero constant, a product of a parameter by a parameter or by a
   finite constant other than `0`, `1`, `-1`) or a linear quotient (`IsLinearQuotient`: an ordinary division of a parameter by a
   parameter of the chain's type, §15.5): no call, invocation, member access, conversion, negation, nested division, extension
   or dynamic node;
5. the checks of `LinearChainOperands` over the **whole tree**, every branch included: a numerator occurs once and is never a
   term, a factor or another numerator; a denominator may divide several quotients but is never a term, a factor or a
   numerator; the coefficients differ from each other and from the constant term;
6. at most **one** constant term (`LinearChainOperands.ForGroupedChain`, explicit local state) and at least one quotient
   (`HasQuotients`; a chain of linear terms only belongs to the factorable family).

The walk is the walk of `IsLinearChain` without the subtracted-group and anchor cases: iterative, one structural visit per
crossed node, type tests first (an extension node is never read; the operator of a node is classified only once both operands
are known to be framework nodes of an accepted shape), the pending stack allocated only for a branched tree. A shared sub-chain
holds a numerator twice (refused at its second occurrence) or constants only (refused at its first constant pair), so the walk
is linear in the distinct nodes even on a DAG whose paths multiply.

**Refusal propagation.** A refusal of the family is inherited by every chain that contains its cause, as for the linear family
(§9): a local cause by every chain that crosses its node, a repetition by every chain that holds both occurrences, a second
constant by every chain that holds both constants. `RecordRefusedSpine` (now given its target table and returning the depth it
proved) records the spine nodes that contain the cause in the family's own table, `FlattenGroupedRefusals`, which only ever
skips this test (a node below a refused grouped chain may still be a linear chain). The shared table of known refusals is
lowered to the depth this family proved, so that a sub-chain the family may admit is never refused by one lookup; the linear
refusal depth is not reused unproven. The type of the chain and the absence of quotients (`NoQuotient`) are inherited by every
sub-chain and do not restrict that depth. The old paths are unchanged for the chains no family admits: the linear walk, then
the factorable walk (or the spine test when the factorable family is switched off), with their own causes and depths.

### 16.4 Treatment: `FlattenGroupedQuotientChain`

The admitted root is recorded in the session (`AdmittedGroupedQuotientRoot`, detached by every nested operation and restored on
exit, like the spine and factorable roots); the flatten rule invoked right after it on that root consumes it.
`FlattenedChain.Extract` already gives the signed terms of the whole tree, the inverted sign applied through every subtracted
group: the rule prepares each term once, in source order (`PrepareExpression`, `RecordLocallySimplified`), collects them and
canonicalizes them once with `AdditiveFactoring.None`. Each quotient is an **indivisible additive atom**: `IsFactorableTerm`,
`AdditiveTermFamily` and the algorithms of C3c/C3d are unchanged, and no transformation `a/b + c/b → (a + c)/b`,
`a/b - a/b → 0` or `c * (a/b) → (c * a)/b` is introduced. `ExpressionTranformer.Flatten.cs` is not modified.

**Fallback.** The proof below needs every prepared term to be its raw term, a constant node holding the same boxed value, or the
same quotient or product (`IsPreparedGroupedTerm`). No rule is known to rewrite such a term; should one do so, the levels run
one by one on the prepared terms, children before their parent, through `TransformLevel` and the `NaN` fold of the parent's
preparation (`TransformGroupedLevelByLevel`, an explicit stack of frames, one structural visit per node): the historical
treatment, without preparing anything twice. `FlattenAdmissionStatistics.ForceGroupedFallback` forces it for audits; the seeded
corpus gives the historical structure through it too.

### 16.5 Why the result is the level by level result

Level by level, a crossed node sees two prepared operands, each a prepared term or the canonical form of a sub-chain.

- **Terms.** Preparing a term gives the term itself (§15.5): a parameter, the constant, a product, a field division of two
  parameters, which never throws in IEEE-754; no rule rewrites it into a sum, a negation, a zero or a call.
- **The rules that apply** are the reassociation rules on a subtracted canonical sum (`SubstractionWithAddition`,
  `SubstractionWithSubstraction` and their finishing), the sign rules on the symbolic `0 - t` of a canonical subtracted term
  (`SubstractionWithZero(0, t)`, `AdditionWithNegate`, `SubstractionWithNegate`) and the finalization, which canonicalizes the
  signed terms it collects. They only move signs and regroup terms: identities the global canonicalization applies.
- **Nothing else can apply.** Two operands of a level always hold a parameter the other does not hold (a term, a factor or a
  numerator; a shared denominator is never an operand by itself), the simplifier never introduces a parameter and never removes
  one from such a chain, so every factoring comparison of `AdditionOfEqualsElements`, `SubstractionOfEqualsElements` and of the
  additive canonicalization fails and nothing cancels or merges; a sub-sum only matches another sub-sum (§13.4), never one with
  disjoint parameters. With one constant term no constant pair is folded; the only zeros are the symbolic ones of `0 - t`, which
  the sign rules consume. No logarithm, power or call is present, so no other additive rule matches.
- **Order.** Free parameters tie in the canonical order (S4); every rewrite above keeps the relative order of the terms of one
  sign, those of the left operand before those of the right one, so the per-level stable sorts compose into the stable sort of
  the signed terms in source order, which is what the single canonicalization sorts.
- **Effects and policies.** Every operand is inert ordinary floating-point arithmetic over parameters and primitive constants:
  nothing throws, nothing calls user code, the effect gate admits every rule on it under every policy, the result does not
  depend on the policy, and no evaluation is dropped, repeated or moved.

This is the proof sketch; the equality is **pinned** on every tested shape against the historical treatment of the built-in
simplifier, by strict structural identity after one pass (node types, static types, operator methods, constant bits and
parameter instances), never through a numerical tolerance alone (§16.6).

### 16.6 Validation

**Suites** (Release): Unit 14,751 passed (1 skipped), Security 399 (3 skipped), Functional 383 (a first run reported one
failure that the rerun did not reproduce; 383 of 383 on the rerun), ETC Debug (`Coverage`) 350 (1 skipped).

**New tests.** `ExpressionSimplifierGroupedQuotientReferenceTests` (§16.2, passes on `ed3ea136`),
`ExpressionSimplifierGroupedQuotientChainTests` (Unit) and `ExpressionSimplifierGroupedQuotientSecurityTests` (Security):

- a seeded corpus of 3,000 grouped chains (2 to 14 terms, `double` and `float`, shared and own denominators, parameters,
  linear products, at most one constant, random groupings and signs, distinct, shared or missing parameter names) gives after
  one and two passes exactly the structure of the historical treatment, under the six policies on one case in ten; 938 of them
  are admitted grouped chains. The forced fallback gives it too (600 cases);
- right, balanced and mixed-sign families of 2 to 12 quotients, shared and distinct denominators, `double` and `float`, are
  admitted and give the historical structure under every policy, after one and two passes; 8 to 128 quotients give the result
  of the linear chain of the same signed terms (the historical treatment is the reference up to 16);
- 24 refused shapes keep the root refused and the historical result: repeated numerator, numerator reused as a denominator,
  denominator reused as a numerator, a term or a factor, two constants, a `NaN` constant, no quotient, constant numerator or
  denominator, sum numerator, product denominator, nested division, negated quotient, custom division, custom or checked crossed
  operator, effectful call or numerator, shared group, `long`, `int`, `decimal` and lifted `double?` quotients;
- derived simplifiers keep their rules (a division rule of their own sees every quotient as often as before), their
  finalization and their result, and the admission never walks the family for them;
- values bit for bit those of the historical result on special operands; observable evaluations as often and in the order of
  the source, none run by the simplification; comparer equality and hash consistent with the linear chain;
- concurrency (32 parallel calls on one instance), a nested public call from user code, an instance reused after a budget
  refusal, the per-thread switch;
- security: extension nodes (as a term, a numerator, a denominator) and impersonating division and subtraction methods never
  read by the admission; the work counted and refused just above each limit; 20,000 quotients simplified on a 256 KiB stack, the
  same chain ending with a call keeps the controlled `Stack` refusal; a DAG of `2^50` paths refused by the admission in fewer
  than four visits per distinct node; a refused 200-level chain walked once by the family (199 lookups), the table isolated per
  operation and thread.

**S5 campaigns** (`ed3ea136` against the branch, default policy, 1,000 seeds and 1,000 nested cases): `terminate`, `converge`,
`stability`, `comparer`, `diff`, `effects`, `s3` and `canon` produce byte-identical result, anomaly and summary files (25 files):
no case of these corpora changes.

**Differential corpora** (every branch result compared with `ed3ea136`, then evaluated against its source on twelve samples when
it differs):

| Corpus | Cases | same | different | `master` budget refusal, branch result |
|---|---:|---:|---:|---:|
| historical (C3b–C3e), default | 40,000 | 40,000 | 0 | 0 |
| historical, each explicit policy (5) | 15,000 | 15,000 | 0 | 0 |
| historical, derived simplifier | 15,000 | 15,000 | 0 | 0 |
| historical with quotients, default | 40,000 | 40,000 | 0 | 0 |
| historical with quotients, derived | 15,000 | 15,000 | 0 | 0 |
| grouped (2 to 40 terms), default | 3,000 | 2,995 | 0 | 5 |
| grouped, each explicit policy (5) | 1,000 | 997 | 0 | 3 |
| grouped, derived simplifier | 1,000 | 1,000 | 0 | 0 |

- **Expected improvements.** The only differences are grouped chains on which `master` exceeds the default budget
  (`ExpressionResourceLimitException`, 1,000,000 transformation visits) and the branch returns a result. On the five cases of the
  default policy, the historical treatment run **without limits** (1.7 to 9.9 s each) gives exactly the structure of the branch,
  and the values agree with the source within rounding.
- **Structural changes, exception changes, value changes, evaluation-count changes: none.** The non-idempotent counts are those
  of the baseline (782, 322, 10,501, 4,864, 6,008 on the historical corpora; free-parameter ties on the grouped ones).

**Stress families** (S5 harness `profile`, `ed3ea136` against the branch): `p` 16 and 64, `B`, `g`, `F`, `H`, `Lsub`, `Rsub`,
`Lmul`, `bal` 64, `z`, `e`, `k`, `n` 16, `o`, `r` 8, `Gm`, `div`, `pow`, `negmul`, `negdiv`, `subneg`, `plus0`, `zeroplus`,
`pow1` 32, `negsum`, `zerominus` 16, `horner` 12, `constabs`, `nanabs`, `nanpow` 10 and `subdiv`, `subdivM`, `subdivD`, `subdivL`
64: identical minimal transformation and structural budgets, comparer simplifications and results at every point.

### 16.7 Growth (`profile`)

Branch, same protocol (`profile`, one process per point; the times are medians on a loaded machine, the counters are
deterministic):

| Family | n | transformation visits | structural visits | comparer simplifications | median ms |
|---|---:|---:|---:|---:|---:|
| `subdivR` | 8 | 26 | 171 | 0 | 0.018 |
| `subdivR` | 24 | 74 | 895 | 0 | 0.043 |
| `subdivR` | 64 | 194 | 3,623 | 0 | 0.13 |
| `subdivR` | 128 | 386 | 7,377 | 0 | 0.19 |
| `subdivR` | 256 | 770 | 18,561 | 0 | 0.49 |
| `subdivR` | 512 | 1,538 | 40,751 | 0 | 2.8 |
| `subdivB` | 64 | 194 | 2,224 | 0 | 0.36 |
| `subdivB` | 512 | 1,538 | 29,977 | 0 | 5.7 |
| `subdivBM` | 24 | 74 | 980 | 0 | 0.041 |
| `subdivBM` | 512 | 1,538 | 39,915 | 0 | 2.8 |

- Every grouped family (`subdivR`, `subdivB`, `subdivBM`, `subdivRD`, `subdivRF`, `subdivBF`) takes `3n + 2` transformation
  visits at every size from 4 to 512 (one for the root, one per term, one per operand of each quotient) and no comparer
  simplification: the growth is linear. `subdivR 24`: 811,813 → 74 visits, 1.5 s → 43 µs; `subdivB 64`: 294,472 → 194 visits,
  392 ms → 0.36 ms; `subdivBM 24`: 293,292 → 74 visits.
- The structural visits are those of the linear chain of the same signed terms (`subdivR` and `subdivM`, `subdivB` and
  `subdiv`) plus the admission walk (3 to 11 visits more): a ratio of 2.0 to 2.5 per doubling, the `n log n` comparisons of the
  sort of the canonicalization (§15.7).
- The reference families have exactly their baseline counters at every size from 4 to 512: `subdiv`, `subdivM`, `subdivD`
  (`3n + 2` transformation visits; 29,966, 40,748 and 29,966 structural visits at 512) and `subdivL` (`4n + 1`, refused for the
  integral division; its structural visits stay quadratic, 131,333 at 512, as on the baseline).

### 16.8 Measures

**BenchmarkDotNet** 0.14.0, in process, 8 warmup and 20 measured iterations, five processes run one after the other pinned to the
performance cores (affinity `0x14`) at high priority, as in §15.8: base (`ed3ea136`), branch, base, branch, base. The table
compares the faster process of each side; the A/A column is the spread of the three base processes. `subChainBM 32` could not run
on the base (BenchmarkDotNet refuses an in-process case of several seconds per operation): `subChainBM 16` replaces it.

| Case | base µs | branch µs | Time | base A/A | base KB | branch KB | Allocated |
|---|---:|---:|---:|---:|---:|---:|---:|
| `a+b` | 0.90 | 0.90 | +0.7 % | 3.2 % | 2.47 | 2.47 | 0.0 % |
| `x+x+x` | 2.08 | 2.08 | +0.2 % | 2.5 % | 3.64 | 3.64 | 0.0 % |
| `repeated 16` | 9.31 | 9.52 | +2.3 % | 3.3 % | 21.96 | 21.96 | 0.0 % |
| `repeated 48` | 25.33 | 25.32 | −0.1 % | 0.8 % | 60.03 | 60.03 | 0.0 % |
| `repeated 512` | 282.61 | 283.94 | +0.5 % | 1.0 % | 627.03 | 627.03 | 0.0 % |
| `coef 24` | 83.40 | 84.60 | +1.4 % | 0.9 % | 114.81 | 114.81 | 0.0 % |
| `coef 128` | 422.91 | 429.00 | +1.4 % | 0.6 % | 569.71 | 569.71 | 0.0 % |
| `tail 48` | 37.95 | 37.79 | −0.4 % | 0.9 % | 85.94 | 85.94 | 0.0 % |
| `tail 512` | 429.06 | 437.11 | +1.9 % | 0.9 % | 869.66 | 869.66 | 0.0 % |
| `twice 48` | 33.35 | 33.83 | +1.4 % | 1.2 % | 66.45 | 66.45 | 0.0 % |
| `cancel 128` | 58.07 | 58.49 | +0.7 % | 1.3 % | 142.30 | 142.30 | 0.0 % |
| `linear 200` | 58.63 | 58.85 | +0.4 % | 1.8 % | 121.91 | 121.91 | 0.0 % |
| `sinMid 16` | 9.81 | 9.71 | −1.0 % | 0.2 % | 21.76 | 21.76 | 0.0 % |
| `mixed 8` | 24.75 | 24.94 | +0.8 % | 0.3 % | 28.44 | 28.44 | 0.0 % |
| `mixed 32` | 100.91 | 102.84 | +1.9 % | 1.8 % | 110.03 | 110.03 | 0.0 % |
| `partial 32` | 69.39 | 70.05 | +0.9 % | 0.1 % | 103.07 | 103.07 | 0.0 % |
| `cross 32` | 72.07 | 72.77 | +1.0 % | 1.0 % | 118.89 | 118.89 | 0.0 % |
| `subChain 16` | 16.39 | 16.90 | +3.1 % | 6.6 % | 17.83 | 17.83 | 0.0 % |
| `subChain 64` | 60.67 | 63.05 | +3.9 % | 8.2 % | 65.56 | 65.56 | 0.0 % |
| `subChainM 24` | 24.36 | 25.28 | +3.8 % | 6.3 % | 23.20 | 23.20 | 0.0 % |
| `subChainD 64` | 62.65 | 65.48 | +4.5 % | 7.5 % | 68.87 | 68.87 | 0.0 % |
| `subChainF 64` | 70.76 | 71.37 | +0.9 % | 4.2 % | 65.38 | 65.38 | 0.0 % |
| `subChainR 16` | 18,319.53 | 16.79 | **÷ 1,091** | 0.7 % | 14,077.00 | 16.10 | ÷ 874 |
| `subChainR 24` | 924,035.99 | 24.86 | **÷ 37,170** | 0.5 % | 587,847.88 | 22.47 | ÷ 26,160 |
| `subChainB 32` | 30,652.35 | 31.24 | **÷ 981** | 0.6 % | 18,606.01 | 32.68 | ÷ 569 |
| `subChainB 64` | 250,266.74 | 62.14 | **÷ 4,027** | 2.5 % | 134,269.07 | 62.95 | ÷ 2,133 |
| `subChainBM 16` | 6,817.78 | 17.39 | **÷ 392** | 1.3 % | 5,362.02 | 16.59 | ÷ 323 |

- The grouped chains go from milliseconds or seconds to tens of microseconds, linearly in their length, and cost what the linear
  chain of the same length costs (`subChainR 24` 24.9 µs, `subChainM 24` 25.3 µs; `subChainB 64` 62.1 µs, `subChain 64` 63.1 µs).
- The reference families allocate exactly what they did. Their times differ by −1.0 % to +4.5 %: within the A/A spread of the
  base for the quotient chains (4 to 8 %) and the small cases; `coef 24`, `coef 128`, `tail 512`, `mixed 32` and `twice 48`
  (+1.4 % to +1.9 %) are slightly above the spread of the three base processes, a level §15.8 also measured between two
  processes of one binary (up to 9 %). The new test runs only after a linear refusal for a subtracted group and a factorable
  refusal, which none of these cases reaches; the only change on their path is one more field in the saved operation scope.
- **Harness `growth` families** (`shared`, `none`, `crossed`, `ties`, `repeated`, `wide`, `collide`, `dag`, `coefshared`, 8 to
  512 terms): transformation visits, structural visits, factoring counters and result sizes identical at every size;
  allocations equal up to 160 bytes of measurement noise. Single-process times vary by −10 % to +14 %; a second A/A pair at 512
  terms (two pinned processes per binary) gives `ties` 18.4 / 19.3 ms (base) and 19.4 / 18.6 ms (branch), `dag` 33.5 / 34.5 and
  34.5 / 34.3 ms, `wide` 17.3 / 17.2 and 17.7 / 18.6 ms, `coefshared` 1.39 / 1.34 and 1.39 / 1.34 ms: noise of the same order on
  both sides.

### 16.9 Residual limits

- The family is restricted: at most one constant term (with two, the level by level constant folding depends on the
  grouping), no repeated numerator, no denominator used elsewhere, no quotient of another shape (a constant or product
  numerator, a sum or product denominator, a nested division), no call, no negated term, `double` and `float` only. These
  chains keep the historical cost.
- A grouped chain whose terms repeat (`x - (x/y - …)`) or share factors is neither linear, factorable nor grouped: admitting it
  needs quotient atoms in the proof obligations of the factorable family (C3c), a separate decision.
- The structural visits grow as `n log n`, like those of every linear chain: the sort of the canonicalization (§15.7).
- Mixed signs keep the free-parameter ties of S4: the result is the level by level result, which is not always idempotent.
- A root refused by one lookup of the family's own table lowers the shared known-refusal depth to `0` for that root (a
  performance-only choice: its sub-chains are walked again by the old families).

## 17. Double negations (S5A-10)

Branch `fix/expression-s5a10-double-negation`, base `master` `2e6c6550` (PR #718), measured in a detached worktree of the base.
The S5 campaigns ran with 4,000 seeds and 4,000 nested compositions, both sides built by the same harness.

### 17.1 Reproduction on the base

`-(-x)`, `-(-(-x))`, `-(-(x + y))` and `-(-(x - y))` (`-(-((0 - y) + x))`) were kept by any number of calls, while inside a sum the
signs were already absorbed (`x + -(-y)` gave `x + y`, `x - -(-y)` gave `(0 - y) + x`, `x + (0 - (0 - y))` gave `x + y`): the
additive canonicalization collects the terms through `CollectAdditiveTerms`, which flips the sign of a term at every ordinary
negation it crosses. The rules that negate a prepared operand also left double negations in their results: `(-x) * (-y)` gave
`-(-(x * y))`, `(-x) / (-y)` gave `-(-(x / y))`, `(0 - x) * -1` gave `-(-x)`, `(-y) * ((y * -1) + ((1 - y) * -1))` gave `-(-y)`.

### 17.2 The negation rules

| Rule (signature) | Admission | Builds | Result transformed? |
|---|---|---|---|
| `SubstractionWithZero(Subtract; 0, t)` | ordinary, no constant pair, type with a negation | `-t` | yes (`TransformCore`) |
| `MultiplicationWithZeroOrOne(Multiply; t, ±1)` and mirror | ordinary, no constant pair | `-t` for `-1` | **no** |
| `DivideWithZeroOrOne(Divide; t, c)` | ordinary, `c ≠ 0`, not signed integral for `-1` | `-t` for `-1` | **no** |
| `AdditionWithNegate(Add; a, -b)` and mirror | ordinary outer, `IsOrdinaryUnaryNegate` | `a - b`, or `0` | yes |
| `SubstractionWithNegate(Subtract; a, -b)` | idem | `a + b` | yes |
| `SubstractionWithNegate(Subtract; -a, b)` | idem | `-(a + b)` | yes |
| `NegateWithSubstraction(Negate; a - b)` | idem | `-a + b` | yes |
| `MultiplicationWithNegate(Multiply; a, -b)` and mirror | idem | `-(a * b)` | inner only, **not the negation** |
| `DivisionWithNegate(Divide; a, -b)` and mirror | idem, not signed integral | `-(a / b)` | inner only, **not the negation** |
| additive canonicalization (`FinalizeExpression` of `Add`/`Subtract`) | `CanCanonicalizeCommutativeBinary`, `CanonicalizesOperator`; not gated, pins non-inert terms | signed terms; `-(sum)` for an all-negative sum (`IsNegatedSum`) | it is the finalization |
| multiplicative canonicalization (`BuildCanonicalProduct`) | idem | `-(product)` when the negated factors are odd (`NormalizeProductFactors`) | idem |
| `CanonicalizeFactoredCoefficient` (factoring), `NegateSubtractedSum` (C3c) | ordinary, factorable chain | `-(sum)` | idem |

Dependency graph of the rewrites that produce or consume a negation (an arrow reads "may produce a node that"):

```text
0 - t ──SubstractionWithZero──► -t ──(operand of)──► AdditionWithNegate ──► a - b ──canonicalization──► (0 - b) + a
t * -1, t / -1 ──────────────► -t ─┐
(-a) * b, (-a) / b ───────────► -(a op b) ─┼──(operand of)──► MultiplicationWithNegate / DivisionWithNegate ──► -(…)
(-a) - b ─────────────────────► -(a + b) ──┘                                                          │
-(a - b) ──NegateWithSubstraction──► -a + b                                                             ▼
all-negative sum or product ──canonicalization──► -(…)                          -(-t) when the operand was already -t
```

No rule had the signature `Negate(Negate)`: `NegateWithSubstraction` needs a `Subtract` operand, and the operand of a negation
is prepared before the rules see it (`-(-(x - y))`: the inner `x - y` becomes `(0 - y) + x`, an `Add`).

### 17.3 Why a local rule is not enough (strategy A, measured)

The experiment of the 2026-11-04 audit was reproduced in a separate worktree: a rule
`NegateOfNegate(Negate; Negate) -> operand.Operand`, admitted by `IsOrdinaryUnaryNegate` on both nodes. On the 70,470 cases of the
current `converge` corpus it changes 232 first-pass forms (229 historically), `terminate` 11, `diff` 34, `effects` 16, `s3` 5,
raises the cases fixed after two calls from 272 to **423** (exactly the historical count) and gives **3** violations of the
comparer invariant `Equals(a, b) == Equals(S(a), S(b))` (none on the base).

Root cause of both: an unstable canonical form, not the comparer. The rule only sees the negations of the source and the ones
a rule transforms itself (`SubstractionWithZero`, `SubstractionWithNegate`). The rules marked **no** above return the negation
they build without transforming it, so its `-(-t)` waits for the next call: 148 cases keep the same first pass but move from
fixed@1 to fixed@2. The three violations are such pairs: `(-y) * ((y * -1) + ((1 - y) * -1))` (`int` and `long`, seed 1519) is
`-(-y)` after one call (`MultiplicationWithNegate` over `(-y) * (-1)`) and `y` after two, so `Equals(a, y)` compares `-(-y)`
with `y` (false) while `Equals(S(a), S(y))` compares `y` with `y` (true); the `double` case `-1 * (-1)` against a product of
powers of `x ** 0` is the same with a constant. The comparison memo, the caches and the scopes play no part: the comparer
simplifies once with the public simplifier, which is simply not idempotent there. Changing the comparer would have hidden the
symptom; making the first call finish the negations removes it.

### 17.4 Where the double negation is removed

| Placement | Assessment |
|---|---|
| 1. Before the flatten rule | A flatten chain does not cross negations (`[Flatten(Add, Subtract)]`): a negated operand is an operand, never a linear term (§3), so there is nothing to remove before it. |
| 2. During the extraction of the terms | Already done, and unchanged: `CollectAdditiveTerms` flips the sign at each ordinary negation, for every caller (level canonicalization, linear, anchored, spine, factorable and grouped chains). |
| 3. In the flattened representation | Same mechanism: a term is `(Expression, IsNegative)`; a double negation is two flips. Nothing to add. |
| 4. During the reconstruction | The canonicalization builds `-(…)` only from flattened terms, never over a negation, and the rules that build a negation are not part of the reconstruction: this is where the residues came from. |
| 5. An independent final rule | Strategy A: sees only some of the negations (17.3). |

The choice is the common model of placements 2 and 3 applied to a lone term: the sign model of the additive canonicalization,
used wherever the simplifier builds or finalizes an ordinary negation (strategy C, restricted).

### 17.5 Strategies compared

| | A — local rule | B — flatten only | C — common sign model (chosen) |
|---|---|---|---|
| Change | one rule in the plan | none needed: already absorbed in sums | finalization of `Negate` + one builder `BuildNegation` at the 11 construction sites |
| Plan of rules | +1 rule (pinned plan, trace indices change) | unchanged | unchanged (76 rules, same order) |
| `-(-x)` alone | fixed | not covered (a negation is not a chain) | fixed |
| Rule results `-(-t)` | left to the next call | not covered | removed by the same call |
| fixed@2 (corpus) | 272 → 423 | — | 272 → 273 (17.7) |
| Comparer violations | 3 | — | 0 |
| Values, exceptions, effects | unchanged | — | unchanged |
| Cost | one more rule candidate per `Negate` | — | two type tests per finalized or built negation |

### 17.6 Mechanism and proof obligations

- **Finalization.** `FinalizeExpression` of an ordinary `Negate` whose prepared operand is an ordinary `Negate` returns the
  operand of the latter. It runs where the additive canonicalization runs: after the rules, for every runtime type (a derived
  simplifier included, like the additive canonicalization), behind no effect gate.
- **Builder.** `BuildNegation(t)` returns `t.Operand` when `t` is an ordinary negation, `Expression.Negate(t)` otherwise. Every
  negation the simplifier builds goes through it (`x * -1`, `-1 * x`, `x / -1`, `(-a) * b`, `a * (-b)`, `(-a) / b`,
  `a / (-b)`, the negated sums of the canonicalization and of the factoring, the negated products): the simplifier never
  builds `-(-t)`. The negations built through `TransformCore` are finalized by the first point.
- **Admission.** `IsOrdinaryUnaryNegate` on both nodes: the predefined, non-lifted, unchecked negation of a type of
  `Types.Number` that has one, whose method is absent or is the runtime operator itself (provenance checked first, A-10).
  Excluded: `NegateChecked` (outer or inner: `checked(-(-int.MinValue))` throws), lifted `int?` negations, user operators
  (`-(-s)` runs the operator twice), impersonated reflection objects, a conversion between the two negations, unsigned
  types (no negation), extension nodes (never negations).
- **Exactness.** Two ordinary negations are the identity on every value: `float`/`double` flip the sign bit twice (signed
  zeros, infinities, subnormals and NaN payloads bit for bit), signed integers wrap twice (`-(-int.MinValue)` is
  `int.MinValue`, same for `short` and `long`), `decimal` negation flips the sign without rounding, scale change or overflow.
  Neither can throw; the type of `t` is the type of the node.
- **Effects and policies.** The two operators evaluate nothing but `t`: `t` is evaluated exactly once at the same place, every
  exception it raises is unchanged, so no evaluation is dropped, repeated, merged or moved, whatever `t` is (pure, reading
  or writing state, throwing, allocating, unknown, declared deterministic). The removal therefore needs none of the
  permissions of `ExpressionBehaviorPermissions` and is the same under every policy (default, `Verified`,
  `TrustDeclarations`, `AggressiveSimplification`, every `ExceptionPreservation`): `-(-f())` gives `f()` for an observable
  `f()`, as `a + -(-f())` already gave `a + f()` through the pinned terms of the canonicalization. No policy cache changes.
- **Resources.** Two type tests and a provenance check per finalized or built negation, no walk: no new structural visit, no
  new transformation visit, no allocation (one node less per removed pair).

### 17.7 Differential (base against branch)

Every first-pass difference was classified; none changes a value class (`diff`, `effects`: 0 of 94 changed records change
their class), an exception, an evaluation log or a type.

| Campaign | Records changed | Classification |
|---|---:|---|
| `terminate` (66,270) | 128 | 116 results that held `-(-t)`; 7 identical results with fewer visits (79 → 62, 35 → 24, …); 5 results (`-(1 + (0 - z))` → `-1 + z`, `-Infinity + (0 - x)` → `(-1 - Infinity) - x`) |
| `converge` (70,495) | 251 | 238 first passes that held `-(-t)`; 12 other first passes; 1 same first pass with a different fixed point |
| `diff` (4,000 seeds) | 57 | 54 held `-(-t)`; 3 sums ordered differently or `-0` → `0` (`(-A) - (-A)`), all `same` |
| `effects` (4,004) | 37 | all held `-(-t)`; evaluation logs and exceptions identical |
| `s3` | 5 | the identity `-(-x)` → `x` for `double`, `float`, `int`, `long`, `decimal`: 0 difference over every assignment |
| `canon` | 0 | |
| `comparer` | 0 violation (28,000 invariant checks) | only the number of hash checks changes (its sample depends on the forms) |
| `inventory` | 76 rules, same plan order | only the line numbers and the calls listed for the rules that use `BuildNegation` |

**Delimitation of the changed forms.** Every other changed result was checked to be the base result of the same source with its
double negations already removed (`S_branch(E) = S_master(E′)`): for example `-1 - (((-1 * x) / -1) - c)` gives the base result
of `-1 - (x - c)`, `((-2 + 2) - (-z)) - …` the base result of `z - …`. The rules then see `t` instead of the unfinished `-(-t)`,
so a different rule may apply (`SubstractionWithSubstraction` instead of `SubstractionWithNegate`); none of these rules changed.

**Convergence** (`converge`, 8 passes):

| Category | Base | Branch |
|---|---:|---:|
| fixed@0 | 2,940 | 2,920 |
| fixed@1 | 67,179 | 67,197 |
| fixed@2 | 272 | 273 |
| fixed@3 | 21 | 21 |
| fixed@4 | 8 | 9 |
| cycle, period 2 | 62 | 62 |
| cycle, period 3 | 13 | 13 |

The 20 cases leaving fixed@0 are sources holding a double negation (the new families of the harness included), now simplified
by the first call. Four cases need more passes and one fewer (net +2 cases needing several passes, 0 new cycle); the four are pre-existing residues that the double negations
used to hide, because `SubstractionWithNegate` and `DivisionWithNegate` transformed their operands a second time:

| Case | Base | Branch | Residue (identical on the base for `E′`) |
|---|---|---|---|
| gen#2430 | fixed@1 | fixed@2 | `z - (x - R)` with a call in `R`: `t - (sum)` reassociation not finished (S5A-05) |
| gen#3191 | fixed@1 | fixed@2 | the same with `Log`/`Sin` terms |
| gen#2330 | fixed@1 | fixed@2 | `4 / ((x * (y + -1)) + (x * (y + -1)))`: `t + t` over a product is not finished (`(-1 + y) * (x + x)`) |
| gen#459 | fixed@2 | fixed@4 | the base takes 4 passes for the source with `y / y` instead of `(-y) / (-y)` |
| gen#743 | fixed@2 | fixed@1 | without the negation pair another rule path reaches the canonical form in one call |

These residues are S5A-05/S5A-06 material and are left to their own change, as the mission requires.

### 17.8 Complexity and performance

Deterministic counters (`measure`, limits lifted, one process per point), 26 families at n = 4, 8, 12, 16 and 20 (130 points):
90 points have identical visits and comparer simplifications (every control family: `n`, `constabs`, `nanabs`, `horner`, `Lsub`, `g`, `p`, `B`, `H`, `bal`, `div`,
`plus0`, `pow1`, `zeroplus`, `subdivR`, `subdivBM`, and `neg`, `negcall`, whose towers cost one visit per node on both sides; only their output is smaller).
The other 40 points are the families built from negations, all cheaper:

| Family (n = 20) | Visits base → branch | Comparer simplifications base → branch |
|---|---:|---:|
| `negsum` (S5A-08) | 3,038 → 384 | 782 → 36 |
| `subneg` | 3,059 → 377 | 792 → 36 |
| `negmul` | 6,745 → 1,056 | 4,948 → 888 |
| `negdiv` | 8,869 → 2,773 | 6,472 → 2,444 |
| `zerominus` | 9,224 → 3,535 | 7,262 → 3,202 |
| `negprod` (new) | 7,345 → 1,085 | 5,292 → 908 |
| `negadd` (new) | 570 → 310 | 38 → 76 |
| `negdag` (new, 2^20 logical nodes) | 20,971,750 → 9,437,176 | 8,388,710 → 3,145,725 |

`negsum` at 60 and 120 terms: 57,268 → 2,964 and 408,863 → 11,334 visits, 7,182 → 116 and 28,782 → 236 comparer
simplifications: the work goes from about n^2.8 to n^1.9, the comparer simplifications from quadratic to linear (`2n - 4`).
`negadd` is the only counter that grows: the canonicalization of `x + y` (the double negation removed first) probes the comparer
twice per level instead of once, still linear (`4(n - 1)`), for 46 % fewer visits. `negdag` shares one double negation per level,
so its logical tree has 2^n nodes and both sides grow by the same factor 16 per four levels (every occurrence of a shared node is
transformed, as for every DAG, §5): no new exponential family, 2.2 times fewer visits. No structural walk was added: the removal
is two type tests and a provenance check per finalized or built negation.

Performance (`tests/ExpressionTracingBench/run-campaign.ps1`, one process per scenario and variant, rotating order, A/A copy of
the base binaries, 4 rounds; four scenarios added for the touched path: `neg1` a lone negation, `negsum16` a sum of sixteen
negations, `neg2sum16` a sum of sixteen double negations, `negmul8` a product of eight negations):

| Scenario | Base | A/A | Branch | Allocated base → branch |
|---|---:|---:|---:|---:|
| `ext-root` | 92.8 ns | −0.3 % | −14.5 % (7 rounds: +0.9 % / −12.5 %) | 0 B |
| `scalar` | 1,345 ns | +2.3 % | +2.1 % (7 rounds: −0.9 % / +0.9 %) | 2,256 B |
| `binary` | 5,681 ns | −0.1 % | −0.2 % | 6,513 B |
| `lambda` | 3,235 ns | −1.0 % | +4.4 % (7 rounds: −1.1 % / +0.2 %) | 6,385 B |
| `leftsum20` | 7,070 ns | −9.8 % | −7.7 % | 14,368 B |
| `p9family16` | 41,117 ns | −2.7 % | −1.7 % | 52,132 → 52,131 B |
| `dag10` | 993,995 ns | −3.8 % | +0.1 % | 1,288,325 → 1,288,326 B |
| `calls8` | 4,508 ns | −1.3 % | +0.5 % | 2,632 B |
| `callsum16` | 20,187 ns | +4.2 % | +1.6 % | 31,344 B |
| `cmp-pos` | 60,785 ns | −0.5 % | −1.6 % | 61,742 → 61,741 B |
| `hash` | 30,634 ns | −2.4 % | −0.3 % | 29,694 B |
| `neg1` | 151 ns | +0.9 % | −0.9 % (7 rounds: +1.6 % / +1.3 %) | 80 B |
| `negsum16` | 10,043 ns | +0.2 % | +1.3 % | 20,432 B |
| `neg2sum16` | 128,255 ns | +1.1 % | **−14.7 %** | 198,634 → 193,058 B |
| `negmul8` | 263,121 ns | +1.3 % | **−58.1 %** | 231,019 → 110,265 B |

Reading: the scenarios that hold negations are faster and allocate less where a double negation disappeared (`negmul8` builds
no `-(-t)` any more), the others stay inside the A/A band; the lone negation pays two type tests, below the noise. `ext-root` (an extension root, a path this change does not touch) measured faster twice; with 11 ns on 92 ns it is a code-layout effect, not attributed to the change. Allocations are identical except where a double negation disappears (`calls8`: one base round measured 2,776 B, the eleven other runs of every variant 2,632 B); the single bytes of `p9family16`, `dag10` and `cmp-pos` are rounding of the per-operation average.

### 17.9 Residual limits

- The negation of a constant is not folded (`-(c)`, 3 residues of the base, unchanged): `-(-2)` with an inner constant `-2` is
  one negation of a constant, not a double negation.
- `-(-2 * x)` (a negation of a product with a negative coefficient) is not a double negation and is kept, as on the base.
- The pre-existing residues of 17.7 (`t - (sum)`, `t + t` over a product) now show where a double negation hid them.
- Rebuilding a unary node still goes through the framework factory, which reads the `Type` of its operand and the metadata of
  its method (limitation L-1 of `A10-ReflectionProvenance.md`): unchanged, the classification itself compares reflection
  objects by provenance only.

## 18. Finalization of rebuilt forms (S5A-05, PR A)

Branch `fix/expression-s5a05-finalization`, base `master` `65495e50` (PR #719), measured in a detached worktree of the base,
both sides built by the same harness (S5 campaigns, 4,000 seeds and 4,000 nested compositions).

### 18.1 The residues of §17.7

| Case | Base | First rule left unfinished | Next call | Family |
|---|---|---|---|---|
| gen#2430 | fixed@2 | `SubstractionWithSubstraction`: `(z + R) - (x - (0 - y))` with `Tan(x)` in `R` | `FlattenAdditiveChain` | R |
| gen#3191 | fixed@2 | `SubstractionWithAddition`: `(x - (0 - Log(-20))) - Sin(-1)` | `SubstractionWithZero`, `SubstractionWithNegate` | R |
| gen#459 | fixed@4 | nested reassociations over `-Infinity` and `Sin(y)`, one level finished per call | canonicalizations | R |
| gen#2330 | fixed@2 | `AdditionOfEqualsElements`: `(-1 + y) * (x + x)` | coefficient `x + x` merged | Q |
| gen#743 | fixed@1 | — (fixed by #719, kept as a control) | — | — |

**Family R — unfinished reassociations.** `SubstractionWithAddition` (`t - (a + b)`) and `SubstractionWithSubstraction`
(`t - (a - b)`) finish the nodes they rebuild with the rules (`FinishReassociation`, mission C3d) only when every operand is inert
finite arithmetic (`FinishesRebuilt`): re-entering the rules over a call, an opaque constant or a decimal would add comparer
simplifications and user `Equals` calls the historical rules never made, and a non-finite constant belongs to the
policy-dependent `NaN` fold. Any other operand returned the rebuilt difference as built. Inside an additive parent this is
harmless, since the parent's canonicalization collects its terms, but at a root, or below a product or a quotient, the next call
had to canonicalize it. The signs and coefficients played no part: the terms were already signed, and only the finalization was
missing.

**Family Q — a product added twice with a symbolic coefficient.** `AdditionOfEqualsElements` factors one factor of
`x*(y - 1) + x*(y - 1)` and keeps the coefficient `x + x`. `CanonicalizeFactoredCoefficient` deliberately leaves a coefficient of
added terms alone, because canonicalizing it at every level of the `dag` family made the factoring quadratic in allocations
(§14.8), so `x + x` waited for the next call. The structure hid that the two operands are one product.

### 18.2 Corrections

- **R:** when `FinishesRebuilt` refuses, the rebuilt difference is finalized by the additive canonicalization alone
  (`CanonicalizeReassociation`): the terms of `inner - last` are collected and canonicalized as the finalization of an ordinary
  `Subtract` node would do (zeros dropped, constants aggregated, monomials merged, pinned terms in place). No rule is dispatched,
  no operand is compared through the public comparer, no user code runs, and nothing is folded to `NaN`. A difference with a `NaN`
  term is kept as built, so the policy-dependent `NaN` fold still sees its operand (the `S5-P18C` matrix pins this). Decimal
  differences (`CanonicalizesOperator`) and derived simplifiers (`StabilizesRebuiltForms`) keep the node as built.
- **Q:** when both factor pairs of `AdditionOfEqualsElements` are equal and the common coefficient is not a constant, the result
  is the canonical product of `2` and the factors of the operand (`BuildCanonicalProduct`), the tree the next call built. The
  decision reuses the two comparisons the first test of the rule already made, so it makes no extra comparison. A constant
  coefficient keeps the historical path, which folds it (`0.5*x + 0.5*x` gives `x`, `2*x + 2*x` gives `4 * x`).

Both are inside the effect gate (neither rule is audited for admission outside it), so their operands are inert. Q merges the
two evaluations of an inert product, which is the permission the rule already used to merge the common factor. The plan of
rules is unchanged (76 rules, same order).

### 18.3 Differential (base against branch)

| Campaign | Changed records | Classification |
|---|---:|---|
| `terminate` (66,270) | 36 | 30 results finalized at the same visit count; 6 identical results whose visit count changes (2 lower, 4 higher, by a few visits) |
| `converge` (70,495) | 118 | first passes reaching the fixed point the base reached after more calls (below) |
| `diff` (4,000) | 19 | no value-class regression; one `rounding` becomes `same` |
| `effects` (4,004) | 4 | evaluation logs and exceptions identical |
| `s3` | 0 | |
| `canon` | 0 | |
| `comparer` | 0 violation (28,000 checks) | |
| `inventory` | 76 rules, same order | line numbers and called helpers only |

**Convergence** (8 passes, free parameters / parameters bound by a lambda, `S5_AUDIT_BIND=1`):

| Category | Base free | Branch free | Base bound | Branch bound |
|---|---:|---:|---:|---:|
| fixed@1 | 67,197 | 67,307 | 67,188 | 67,302 |
| fixed@2 | 273 | 212 | 271 | 209 |
| fixed@3 | 21 | 5 | 21 | 4 |
| fixed@4 | 9 | 0 | 9 | 0 |
| cycle, period 2 | 62 | 44 | 20 | **0** |
| cycle, period 3 | 13 | 7 | 6 | **0** |

The cases needing several passes go from 303 to 217, and the cycles from 75 to 51. Every bound cycle is gone, so the 51 cycles
left are free-parameter ties of the S4 canonical order (limitation L-3). One case moves from fixed@2 to a period-2 cycle
(gen#867: the two forms differ only by the order of the free parameters `x` and `y`; bound, it has no cycle). No case moves
from fixed@1 to more passes. With bound parameters, the first rule of the second pass of the remaining cases is
`DivideWithZeroOrOne` (48, `/ ±1`, L-2), the finalization (46), `DivisionOfConstants` (40), `FlattenAdditiveChain` (22),
`SubstractionWithZero` (17) and `AdditionOfEqualsElements` (14): left to later changes.

### 18.4 Complexity and performance

`measure`, limits lifted, 26 families at n = 4 to 20 (the 130 points of §17.8): all 130 points have identical visits, comparer
simplifications and output sizes. The corrected paths are not exercised by those families: R needs a call or a non-finite
constant below a reassociation, and Q a product added twice.

Performance (`tests/ExpressionTracingBench/run-campaign.ps1`, one process per scenario and variant, rotating order, A/A copy of
the base binaries, 4 rounds, then 7 rounds for the four scenarios outside the A/A band; two scenarios added: `subcall`, a
reassociation over a `Tan` call, and `prod2x`, a product added twice):

| Scenario | Base | A/A | Branch | Allocated base → branch |
|---|---:|---:|---:|---:|
| `ext-root` | 79.4 ns | −0.6 % | +0.3 % | 0 B |
| `scalar` | 1,408 ns | +0.2 % | −4.8 % | 2,256 B |
| `binary` | 5,931 ns | −0.6 % | −1.9 % | 6,513 B |
| `lambda` | 3,305 ns | +2.8 % | +4.4 % (7 rounds: +1.4 % / −1.6 %) | 6,385 B |
| `leftsum20` | 6,783 ns | −1.7 % | +2.3 % (7 rounds: +3.4 % / −0.3 %) | 14,368 B |
| `p9family16` | 40,722 ns | +3.6 % | −1.1 % | 52,131 B |
| `dag10` | 983,567 ns | −0.2 % | +0.6 % | 1,288,326 → 1,288,328 B |
| `calls8` | 4,602 ns | +1.8 % | −1.0 % | 2,632 B |
| `callsum16` | 21,156 ns | −1.1 % | −0.7 % | 31,344 B |
| `cmp-pos` | 59,743 ns | +6.6 % | +6.5 % | 61,742 B |
| `hash` | 29,768 ns | +1.7 % | +1.4 % | 29,694 B |
| `neg2sum16` | 112,606 ns | −2.6 % | +2.5 % | 193,058 B |
| `negmul8` | 106,865 ns | +3.5 % | +4.8 % (7 rounds: −1.0 % / +2.6 %) | 110,265 B |
| `subcall` | 7,784 ns | +1.1 % | −0.1 % | 10,064 B |
| `prod2x` | 15,366 ns | −0.6 % | −1.5 % (7 rounds: −2.7 % / −3.1 %) | 21,344 → 21,568 B |

Reading: no scenario is outside the noise of the A/A copy except `negmul8` in the 7-round re-measure (+2.6 % against −1.0 %), a
product of negations that neither correction touches (its counters and allocations are identical): not attributed to the
change. `prod2x` allocates 224 bytes more (the factor list of the canonical product) and is not slower. `subcall` keeps its
allocations: its source chain is already canonicalized by the flatten rule, so the reassociation of family R is reached only
from prepared operands, as in the corpus cases.

### 18.5 Residual limits

- Free-parameter ties (L-3) still order `x` and `y` by collection order; one case of the corpus now cycles through them.
- `/ ±1` (L-2), constant pairs left by `DivisionOfConstants` and `SubstractionOfConstants`, and the negation of a constant
  (`-(c)`, PR B) remain residues of the second pass.
- The reassociation rules still finish with the rules only on inert finite arithmetic; with other operands they stop at the
  canonicalization, so a rule that would apply to the canonical sum waits for the next call.

## 19. Constant negations and signed coefficients (S5A-05, PR B, and the PR C audit)

Branch `fix/expression-s5a05-constant-negation`, stacked on PR A (`fix/expression-s5a05-finalization`, #720): its baseline is
PR A, measured with the same harness (S5 campaigns, 4,000 seeds and 4,000 nested compositions).

### 19.1 Constant negation matrix

`TryNegateConstant` folds the ordinary negation of a constant into the constant the node computes when it runs:

| Type | Admitted | Value |
|---|---|---|
| `int`, `long` | yes | unchecked negation: `-int.MinValue` is `int.MinValue` |
| `short` | yes | negated in `int` and truncated, as the compiled node does: `-short.MinValue` is `short.MinValue` |
| `double`, `float` | yes | IEEE-754 `negate`: the sign bit flips; signed zeros, infinities, subnormals and NaN payloads bit for bit |
| `decimal` | yes | `decimal.Negate`, the operator the node calls: sign flipped, scale kept (`-(0.00m)` keeps scale 2) |
| `int?` and other lifted negations | no | `IsOrdinaryUnaryNegate` refuses lifted nodes |
| `NegateChecked` | no | not an ordinary negation (`checked(-int.MinValue)` still throws at run time) |
| user or impersonated operator | no | not ordinary (A-10 provenance) |
| unsigned, enumerations, boxed values | no | no ordinary negation, or declared type is not the runtime type |

No value is converted. In particular, `Convert.ToDouble` is never used, so no user code runs and nothing can throw.

### 19.2 One sign model

`TryFoldNegation` is the single place where a negation disappears: `-(-t)` gives `t` (S5A-10), and `-c` gives the folded
constant. Both the finalization of an ordinary `Negate` node and `BuildNegation` use it. Every negation the rules and the
canonicalizations build (`x * -1`, `x / -1`, `(-a) * b`, negated sums and products, the factored coefficients) goes through
`BuildNegation`, so none of them keeps `-(c)`. The additive canonicalization's `NegateSubtractedConstant` folds `0 - c`, a
different operation (`0 - 0.0` is `+0`, `-0.0` is `-0`), and keeps its own fold. Operands that are not admitted are boundaries:
they are never traversed, and only type tests and runtime reflection objects are read.

### 19.3 Differential (PR A against PR B)

| Campaign | Changed records | Classification |
|---|---:|---|
| `terminate` (66,270) | 5 | same results with one node less (`-1` built as a constant instead of `-(1)`) |
| `converge` (70,495) | 180 | negations of constants folded; 21 sources holding `-(c)` leave fixed@0 for fixed@1 |
| `diff` (4,000) | 110 | one value class improves (`extreme` → `same`); none regresses |
| `effects` (4,004) | 80 | evaluation logs and exceptions identical |
| `s3`, `canon` | 0 | |
| `comparer` | 0 violation | `-(2)` and `-2` are now one form |
| complexity | 130/130 points identical | |

Convergence: fixed@1 67,307 → 67,326, fixed@2 212 → 213, fixed@3 5 → 5, fixed@5 0 → 1, cycles unchanged (44 / 7); bound:
fixed@2 209 → 210, fixed@5 0 → 1, no cycle. Three cases need more passes, each a pre-existing residue that the negations hid:

| Case | PR A | PR B | Residue |
|---|---|---|---|
| gen#983 | fixed@1 | fixed@5 | a reassociation with a `NaN` term, deliberately left to the policy-dependent `NaN` fold (§18.2) |
| gen#1594 | fixed@1 | fixed@2 | `x / (--1)` went through `DivisionWithNegate`, which transformed its dividend again; once `--1` is `1`, the factored coefficient of added terms (§14.8) is not canonicalized |
| gen#2973 | fixed@1 | fixed@2 | the PR A finalization merges monomials but does not factor common factors (the next call's factorable chain factors `y`) |

### 19.4 Absorbing a negation into a coefficient (measured, deferred)

`-(-2 * x)` is still kept. Two designs were measured against the base of PR A, `65495e50`:

| Variant | `converge` changes | fixed@2 | fixed@3 | fixed@5 | cycles |
|---|---:|---:|---:|---:|---:|
| base | — | 273 | 21 | 0 | 75 |
| B1 — constants only (this PR) | 181 | 273 | 22 | 1 | 75 |
| B — B1 + `-(c * t)` → `(-c) * t` for `c < 0` | 327 | 282 | 26 | 1 | 73 |
| B2 — B + sign normalization of the additive terms | 1,846 | 286 | 23 | 1 | 78 |

The products are exact in every variant: integers form a ring, decimals round the magnitude, and floating-point products give the
same bits except a NaN result, whose sign and payload IEEE-754 leaves unspecified. Convergence, however, regresses. A canonical
sum carries a subtracted term as `0 - (c * t)`, so once the next call can remove a negation from `-(c * t)`, a term with a
negative coefficient has two physical forms in the same sum. The first is `0 - (-2 * z)`: a fixed point before, and after B
rewritten by `SubstractionWithZero` into `2 * z` at the next call. Normalizing the sign of every term (B2) restores those cases
but changes 1,846 canonical forms and makes other residues appear. Both B and B2 are rejected. A sound version needs the sign of
a term carried only by its additive flag at every construction site (rules included), designed and measured as its own change.

### 19.5 Factorization families (the PR C audit)

The families of the mission, simplified once with PR B, each result a structural fixed point:

| Family | Example | Result |
|---|---|---|
| A — opposite coefficients | `-(2*x) + 2*x`, `-(a*x) + a*x` | `0` |
| B — common factors with signs | `-(a*x) + a*y`, `-(a*x) - a*y` | `a * ((0 - x) + y)`, `-(a * (x + y))` |
| C — repeated products | `(a*b) + (a*b)`, `-(a*b) + (a*b)` | `2 * (a * b)`, `0` |
| D — factorization in a chain | `a*x - (a*y + a*z)`, `-(a*(x - y)) + a*x` | `a * ((0 - y) + ((0 - z) + x))`, `y * a` |
| E — quotients | `-(a/b) + a/b` / `(a*x)/b - (a*y)/b` | `0` / not factored |

The signed families A–D are already recognized through negations: `CollectAdditiveTerms` collects a negation as a subtracted
term, and the term analysis (`AnalyzedAdditiveTerm`: sign, coefficient, factors) is the existing logical representation of
signs and coefficients. No second representation is needed. With an observable call (`F() * x - F() * y`, `F()*x + F()*x`), the
effect gate refuses the factoring and both evaluations stay, under every policy (`ExpressionSimplifierConstantNegationTests`).
Family E needs quotient atoms in the proof obligations of the factorable chains (C3c), already listed as deferred.

**Disposition of PR C.** No change measured here meets the acceptance criteria. Coefficient absorption regresses convergence
(19.4), and family E needs a new proof obligation. PR C is therefore delivered as this audit, with no production change. The
proposed next steps are:

1. Carry the sign of an additive term only in its flag, at every construction site, and measure it alone.
2. Add quotient atoms to the factorable family.
3. Canonicalize the factored coefficient of added terms when it repeats a term (gen#1594), within the allocation bound of
   §14.8.

### 19.6 Complexity and performance

Deterministic counters: the 130 `measure` points of §17.8 are identical to PR A. Performance
(`tests/ExpressionTracingBench/run-campaign.ps1`, baseline PR A, A/A copy, 4 rounds, then 7 rounds for the scenarios outside
the band; a game was running on the machine during both campaigns, so only differences well beyond the A/A spread are read; one
scenario added, `negconst8`, a sum of eight products by negated constants):

| Scenario | PR A | A/A | PR B | Allocated PR A → PR B |
|---|---:|---:|---:|---:|
| `scalar` | 1,625 ns | −0.5 % | +0.8 % (7 rounds: +0.7 % / +1.4 %) | 2,256 B |
| `binary` | 6,813 ns | +0.4 % | −0.0 % | 6,513 B |
| `lambda` | 3,993 ns | −1.1 % | +0.1 % | 6,385 B |
| `leftsum20` | 7,903 ns | +0.4 % | +0.2 % | 14,368 B |
| `dag10` | 1,182,550 ns | +4.5 % | +1.0 % | 1,288,328 B |
| `calls8` | 5,402 ns | +0.5 % | +1.5 % (7 rounds: +1.4 % / +0.8 %) | 2,632 B |
| `neg1` | 175 ns | +2.8 % | +4.6 % (7 rounds: −1.5 % / +3.9 %) | 80 B |
| `neg2sum16` | 133,441 ns | +1.7 % | +0.1 % | 193,058 B |
| `negmul8` | 132,749 ns | −2.2 % | −2.6 % | 110,265 B |
| `negconst8` | 293,220 ns | −6.0 % | **−46.8 %** | 253,314 → 162,253 B |
| `subcall` | 9,684 ns | −4.5 % | +32.7 % (7 rounds: +2.1 % / +1.1 %) | 10,064 B |
| `prod2x` | 17,956 ns | −0.7 % | −0.1 % | 21,568 B |

Reading: folded constants make the products of negated constants cheaper, since the rules no longer rewrite `x * -(c)` through
`MultiplicationWithNegate`. A lone negation pays the type tests of `TryFoldNegation`: about 7 ns on 176 ns in the 7-round
re-measure, the only difference beyond the A/A spread. The first `subcall` round was an outlier, which the re-measure does not
reproduce. `calls8` alternates between 2,632 B and 2,776 B in the baseline, the A/A copy and PR B alike (tiered compilation), so its allocations are not attributed to either side.

### 19.7 Residual limits

- `-(-2 * x)` and `-(2 * x)` keep their negation (19.4).
- A `NaN` term in a reassociation is left to the policy fold, so gen#983 needs five calls.
- Quotient factorization (family E) is not done.

## 20. Additive sign normalization (audit, no production change)

Branch `fix/expression-additive-sign-normalization`, base `master` `1c7cec21` (PRs #720 and #721). Every variant was measured
against that base with the same harness: S5 campaigns with 4,000 seeds and 4,000 nested compositions (70,515 convergence cases
with the four new families), and bound stability (`S5_AUDIT_BIND=1`).

### 20.1 Construction sites

| Site | Sign from | Represented by | Negative coefficient possible | Outer negation kept | Finished at once |
|---|---|---|---|---|---|
| `CollectAdditiveTerms` | subtraction, ordinary negation | sign flag | yes (a constant in the term) | no, absorbed into the flag | — (collection) |
| `CanonicalizeAdditiveTerms` (levels, linear, anchored, spine, factorable and grouped chains, `CanonicalizeReassociation`, factored coefficients) | collected flags | flag; `0 - t` or `a - t` on rebuild | yes, kept as an added term (`x + (-2 * y)`) | no | yes |
| `MergeIdenticalMonomials` / `BuildMergedMonomial` | signed coefficient sum | flag for a sum of `-1`, otherwise in the coefficient (`-2 * x`) | yes | no | yes |
| `IsNegatedSum` | all terms subtracted | outer negation of the positive sum (`-(a + b)`) | no | yes (built) | yes |
| `NegateSubtractedConstant` | a subtracted constant | the constant's own sign (`-1 + y`) | n/a | no | yes |
| `BuildCanonicalProduct` / `NormalizeProductFactors` | negated factors | outer negation (`-(2 * x)`); a folded constant keeps its sign (`-2 * x`) | yes | yes | yes |
| `BuildNegation` / `TryFoldNegation` | rule results | outer negation; `-(-t)` and `-(c)` folded | yes (`-(-2 * x)`) | yes | yes |
| `FinishReassociation`, `CanonicalizeReassociation` | rebuilt difference | canonicalization above | yes | no | yes (PR A) |
| `AggregateFactoredCoefficient` / `BuildAdditiveExpression` | coefficient terms | flag; `0 - t` | yes | no | constants only |

No site moves an observable evaluation: the canonicalization pins every term that is not inert, and the rules run inside the
effect gate. The ambiguity is in the reconstruction only: an added term with a negative coefficient (`x + (-2 * y)`) and a
subtracted term with a positive one (`x + (0 - (2 * y))`) are both canonical, and so is the double negative
`x + (0 - (-2 * y))`.

### 20.2 Analysis is already sign-consistent (experiment A)

The term analysis (`AnalyzedAdditiveTerm`: sign flag, coefficient, factors) and the merge of identical monomials combine signed
coefficients whatever the physical form: `(x - (-2*y)) - 2*y`, `(x + -(2*y)) + 2*y` and `(x + (-2*y)) + 2*y` all give `x`, and
`-(2*x) + (-2*x)` gives `-4 * x` (`ExpressionSimplifierAdditiveSignTests.LogicalAnalysis_MergesAcrossPhysicalForms`). A
separate logical normalization would change no output. The existing structures are sufficient, and none was added.

### 20.3 Normalizing the reconstruction (experiments B and C)

| Variant | First-pass `converge` changes | More passes / fewer | fixed@2 free / bound | cycles free / bound | comparer | value classes |
|---|---:|---:|---:|---:|---:|---|
| `master` | — | — | 213 / 210 | 51 / 0 | 0 | — |
| V1: every negative coefficient into the flag | 1,582 | 14 / 1 | 225 / 223 | 52 / 0 | 0 | 1 `same` → `extreme` |
| C1: V1 + `-(c * t)` → `(-c) * t` for `c < 0` | 1,698 | 17 / 1 | 227 / 225 | 52 / 0 | 0 | 1 `same` → `extreme` |
| C2: V1 + every direct constant absorbs the negation | 1,889 | 18 / 2 | 227 / 225 | 52 / 0 | 0 | none |
| V1b: subtracted negative coefficients only (`0 - (-2 * y)`) | 92 | 3 / 0 | 216 / 213 | 51 / 0 | 0 | none |
| V1b + C1 | 217 | 4 / 0 | 216 / 213 | 51 / 0 | 0 | none |
| V1d: V1, also before the merges | not run: same mechanism, no improvement on the reproducers | | | | | |

Every rewrite is exact. `c * t = -((-c) * t)` holds on integers (a ring modulo 2^n) and on decimals, and bit for bit on every
non-NaN floating-point product, a NaN product keeping the sign and payload IEEE-754 leaves unspecified. `a + p = a - (-p)` holds
for every type. Only inert terms are rewritten.

V1 unifies the sums (`x + (-2 * y)` and `x + -(2 * y)` give one form, and so do `x - (-2 * y)` and `x - -(2 * y)`), and C2 also
unifies the lone products (`-(2 * x)` and `-2 * x`). Every variant, however, needs more passes on some cases, and the cause is the
same in all of them. Removing a sign from a coefficient makes coefficients equal: `x - (y - (x - y))` gives `(0 - (2 * y)) + (2 *
x)` instead of `(-2 * y) + (2 * x)`, and `-1 + ((0 - (-2 * z)) + (2 * x))` becomes `-1 + ((2 * x) + (2 * z))`. The next call then
factors those equal coefficients through the factorable chain (`2 * ((0 - y) + x)`, `-1 + (2 * (x + z))`). The canonicalization
of a level never extracts common factors (mission C3c: the factors must not depend on how the source groups them), so the first
call cannot reach that form. The normalization does not create the instability; it exposes the gap between level and
whole-chain factoring wherever the double negative used to keep coefficients apart.

**Disposition.** Under the acceptance rule of the mission (no new unstable first result), no variant is kept, and the production
code is unchanged. `gen#1594` and `gen#2973` (§19.3) are not sign problems: every variant gives them exactly the base results.
Their causes are the factored coefficient of added terms and the common factors of whole chains
(`ExpressionSimplifierS5A05FinalizationTests.KnownResidues_TakeTwoCalls`).

### 20.4 Proposed order

1. Make the level canonicalization reach the whole-chain factoring where its terms are the whole chain (a root, or a node whose
   parent is not additive), or record the factoring decision in the metadata so that the next call agrees with the first. This
   is a C3c change, and it removes the mechanism of every regression in 20.3.
2. Then apply V1b + C1 (the smallest variant: 217 changed first passes, no new cycle, no value change). *Superseded by §25: V1b + C1 is not association independent; a complete, equivariant normalization is recommended instead (§25.9).* It removes the double
   negatives `0 - (-c * t)` and `-(-c * t)`, then the remaining forms: V1 for the sums, C2 for the lone products.
3. Measure each step alone against the previous one, with the reproducers of `ExpressionSimplifierAdditiveSignTests`.

### 20.5 Measures

- Complexity (`measure`, 150 points: the 130 of §17.8 and the four new families `altsign`, `negcoef`, `negprodsum`,
  `sharedneg` at n = 4 to 20). On `master` the new families are linear: 97, 101, 111 and 101 visits at n = 20. V1b + C1 has
  identical visits and comparer simplifications on all 150 points; only the output of `altsign` shrinks (97 → 77 nodes at
  n = 20).
- Performance: not measured. No production change is delivered, and the machine was loaded (a game used about 1.4 cores), which
  the protocol excludes.

### 20.6 Reproducers

`ExpressionSimplifierAdditiveSignTests` (`S5-Audit`) pins the forms of `master`:

- the matrix of the mission;
- associations and repeated terms;
- quotients, powers, extreme, infinite and NaN coefficients;
- bound parameters and shared products;
- an observable call with a negative coefficient, evaluated once under three policies;
- the competing forms the comparer does not identify.

A future normalization must update these tests together with the change of 20.4.

## 21. Level and whole-chain factoring agree (mission C3c, consistency)

Branch `fix/expression-c3c-factoring-consistency`, base `master` `523fc708` (PR #722). The base was measured in a detached
worktree of `523fc708`; every figure below compares the branch with it, never the branch with itself. Same harness as §20: S5
campaigns with 4,000 seeds and 4,000 nested compositions (70,515 convergence cases), bound stability (`S5_AUDIT_BIND=1`).

### 21.1 Diagnosis: three mechanisms, not one admission condition

The stability campaign of the base leaves 213 cases at `fixed@2`, 5 at `fixed@3`, 1 at `fixed@5` and 51 cycles. Tracing every case
whose second pass factors (`FlattenAdditiveChain`, `AdditionOfEqualsElements`, `SubstractionWithZero` as responsible rule) gives
three distinct mechanisms, plus a fourth one outside the factorable family.

| | Mechanism | First divergence | Reproducers |
|---|---|---|---|
| M1 | The raw admission refuses the chain (a constant pair, the negation of a constant, a product by `1`, a negated sum, a factor that is a sum the levels fold), so it is simplified level by level, where every canonicalization merges monomials (`AdditiveFactoring.Monomials`) but never extracts common factors. Its result is a factorable chain, which the next call admits and factors. | `FlattenAdmission` decides on the raw root, before any preparation; nothing decides again on the result. | gen#2973, gen#2594, gen#2339, gen#2991, gen#3634, gen#3817, gen#3999, gen#611, nested#546 |
| M2 | A binary factoring (`AdditionOfEqualsElements`) builds the coefficient of two added single terms with the ordinary factory (`CanonicalizeFactoredCoefficient` keeps a sum of added terms, §14.8); the next call orders it. | `CanonicalizeFactoredCoefficient` | gen#1594, gen#777, gen#1535, gen#1778, gen#2167, gen#2171, gen#3018, nested#282, … (16 cases) |
| M3 | The global factoring compares numeric coefficients with their sign: `2*x - 2*y` (a subtracted `2`) gives `2 * ((0 - y) + x)`, `2*x + (-2)*y` (an added `-2`) gives `(-2 * y) + (2 * x)`. Phase A puts the sign of a merged group in its coefficient (`x - (y - (x - y))` merges into `-2 * y`), so the merged form is not factored, while any sign normalization of the reconstruction (§20.3: V1, V1b) makes the two coefficients equal and lets the next call factor them. | `FindBestCandidate` keyed coefficients by their signed value. | Case A of the mission, the regressions of every §20.3 variant |
| M4 | A refused chain that stays refused after the levels (a quotient, a call that is not inert) is canonicalized as a right-associated sum; the next call offers each suffix of that sum as a chain of its own, and a factorable suffix is factored. | The canonical reconstruction of a refused chain (pre-existing: `((2*y) - (x/w)) + (2*z)` takes two calls on the base) | nested#1179 (exposed by M3, below) |

Case A (`x - (y - (x - y))`) is a fixed point on the base (`(-2 * y) + (2 * x)`, one call): its instability appears only once a
sign normalization moves the sign of `-2` into the flag, which is exactly M3. Case B (`gen#1594`) is M2, a separate correction of
the binary factoring, not of the C3c admission. Case C (`gen#2973`) is M1: `(-1E+300) + (-y)` is the negation of a constant,
which `IsFactorableTerm` refuses; once prepared it is the constant `-1E+300`, and the result of the levels,
`-1E+300 + ((0 - y) + (z + ((0 - (x * y)) + (y ** 2))))`, is a factorable chain. Its trace also shows the inner chain
`-1E+300 + ((0 - y) + (z + (0 - (x * y))))` factored by a probe of `AdditionOfEqualsElements` and discarded: the factoring was
reached, on a node whose result an enclosing canonicalization collects again.

### 21.2 Questions of the admission (phase B of the mission)

1. **The admission is evaluated before the preparation** of the operands, on the raw root, once per chain root.
2. **A refused chain can become admissible without any change of its operators**: its refusing terms are folded by the levels
   (constant pairs, negated constants, products by `1`), and no part of the engine tests the result again.
3. **Recorded refusals stay valid**: the tables of known refusals (C1) hold raw nodes of the operation, which are never rebuilt;
   a result is a new tree and is never looked up.
4. **A sub-chain is not distinguished from a whole chain** by the admission: every crossed node is offered as a root of its own,
   and an admitted sub-chain of a refused chain is factored on its own (M4, and the probe of case C).
5. **A parent does not reuse the analysis of its children**: each canonicalization analyzes its terms again (with the hashes of
   C3a).
6. **The session cannot carry a new admission** without keeping a decision that a rebuild invalidates: the admitted roots are
   consumed by the rule invoked right after the admission (§13.4).
7. **Factoring once per chain** needs the boundary of the chain: the node no node of the same chain is transforming.

### 21.3 Strategies compared

| Strategy | Principle | Measured or analyzed | Decision |
|---|---|---|---|
| A — deferred admission after preparation | Test `IsFactorableChain` again on the prepared operands of every crossed node | One more walk per level (quadratic on a refused comb), and an inner level that factors makes the result depend on the grouping again (§13.3) | rejected |
| B — whole-chain canonicalization at the boundary | At the boundary of a refused chain only, test its *result* as the next call would (linear, then factorable) and canonicalize it with `AdditiveFactoring.CommonFactors` | Two walks and one canonicalization per refused chain, linear (21.6); the result is the next call's result (21.5) | **kept (M1)** |
| C — factorability metadata in the session | Record that a prepared sub-chain is factorable, so that the parent decides without walking | The decision belongs to the whole chain, not to a sub-chain (Q4): the metadata would need the boundary anyway, and would outlive the rebuilds that invalidate it (Q6) | rejected |
| D — specialized finishing of some rebuilds | Finish the coefficient of a binary factoring, or the factored forms of the reassociation rules | Reuses `CanonicalizeAdditiveTerms` (no second factoring algorithm), at a constant cost when the coefficient has two single terms | **kept, restricted (M2)** |
| D' — inner sub-chains without common factors | An admitted sub-chain of a refused chain merges monomials only, the boundary factors | Removes M4, but changes the historical result of every refused family whose sub-chains are factorable today (`(a*x + a*y) + x/b` keeps `a*(x + y)` on the base) | rejected (refused families keep the historical behavior) |

**The boundary.** The engine knows it without any parent pointer: `ExpressionTransformer.TransformWithFlatten` sets a thread-static
marker (`WithinRefusedChain`) while a refused root is transformed historically, so its crossed operands and the nodes its rules
build (a reassociation, a probe) are not boundaries; the marker is cleared while a node of no flatten group (a call, a product, a
lambda, a term of an admitted chain) is transformed, so a chain below it is the boundary of its own chain; and the simplifier
clears it at the entry of every operation (`TransformWithinBoundary`, the public calls and the comparer's simplifications), so a
nested operation never inherits it. It is restored in `finally` on every path, so a budget refusal never leaves it set. The hot
path of a node of no group pays one thread-static read.

**M3.** `FindBestCandidate` indexes a coefficient by its magnitude (`CoefficientMagnitude`: the exact negation, IEEE-754 for the
floating-point types, never for an unsigned type nor a signed minimum, which is its own negation). When every holder has the same
value the factored coefficient is that value (the historical result: `-2*x + -2*y` keeps `-2 * (x + y)`); when holders have
opposite values the magnitude is factored and the holders of the negative value keep their residue with the opposite sign
(`(-c)*t` is `-(c*t)` exactly). A tie between coefficients is broken on the key of the magnitude, so it never depends on which
holder came first. The linear family compares its coefficients and constants by magnitude too (`LinearChainOperands`): a chain
holding `2*x` and `-2*y` is no longer linear (no rule could apply at a level, but the global factoring now does), so it reaches the
factorable family. No sign normalization of the reconstruction is changed (§20.3 stays the decision of a later change).

**M2.** `CanonicalizeFactoredCoefficient` also canonicalizes a coefficient whose two operands are single terms (neither an
ordinary `Add` nor `Subtract`): its canonicalization costs two keys, whatever the length of the chain. A coefficient that is
already a sum keeps the historical node, so the `dag` growth family of §14.8 stays linear (21.6).

### 21.4 Proof obligations of the boundary finishing

- **Same identities as the next call.** The result is tested by `IsLinearChain` then `IsFactorableChain`, the tests the next
  call's admission applies to it, and canonicalized by `CanonicalizeAdditiveTerms(…, CommonFactors)` then `NegateSubtractedSum`,
  the treatment of `FlattenFactorableChain`; a negated sum (`-(sum)`, C3d) is finished through its operand and negated again
  (`BuildNegation`), as the next call finishes the operand of a `Negate` root. The terms are not prepared again: they are the
  finished terms of the levels (the next call prepares them, which rewrote none of the factorable terms of the campaign: every
  M1 case reaches in one call the exact tree its second call reached on the base).
- **No admission is widened.** Every proof of §13.4 and §13.5 holds on the tested result: every term inert and factorable, every
  crossed node an ordinary operator, no constant pair crossed. The constant pairs, the negated constants and the products by
  `1` the raw admission refused are folded by the levels, exactly, before the test; the decisions about signed zeros
  (`-0.0 + -0.0`), `NaN` and the infinities are those of the levels (a non-finite constant refuses the result).
- **Effects.** A result holding a call that is not inert, a pinned term or any node outside the family is returned as is: no
  user code runs, no evaluation moves (type tests and runtime reflection objects only, ETC R4 and S5 A-10).
- **Once per chain.** The boundary is finished once, after its whole historical treatment; its crossed operands and the nodes its
  rules build never are, so a sub-sum is never factored before the enclosing canonicalization collects its terms.
- **Budgets.** Both walks count their structural visits and stop at the first refusal; the canonicalization counts as every
  canonicalization. Every walk is iterative.

### 21.5 Validation

**Stability** (8 passes, free parameters / parameters bound by a lambda):

| Category | Base | M1 | M1 + M3 | M1 + M2 + M3 (branch) | Base bound | Branch bound |
|---|---:|---:|---:|---:|---:|---:|
| fixed@1 | 67,346 | 67,355 | 67,354 | 67,370 | 67,341 | 67,364 |
| fixed@2 | 213 | 204 | 205 | **189** | 210 | **187** |
| fixed@3 | 5 | 5 | 5 | 5 | 4 | 4 |
| fixed@5 | 1 | 1 | 1 | 1 | 1 | 1 |
| cycles, period 2 / 3 | 44 / 7 | 44 / 7 | 44 / 7 | 44 / 7 | 0 | **0** |

25 cases reach their fixed point in one call (every M1 and M2 reproducer, gen#1594 and gen#2973 included); one case needs two
calls instead of one: nested#1179, `(0 - (x / (y / 0))) + ((-2 * y) + (2 * z))`, an M4 case (a refused chain with a quotient,
whose suffix `(-2 * y) + (2 * z)` is factorable once coefficients compare by magnitude; on the base the same suffix with `2 * y`
needs two calls as well). No case moves to a cycle; the 51 remaining cycles are the free-parameter ties of S4 (L-3), with no bound
cycle on either side.

**Campaigns** (base against branch):

| Campaign | Changed records | Classification |
|---|---:|---|
| `converge` (70,515) | 40 first passes | 11 new forms that were already fixed points (M3: `a - (b - (c - d))` with `c = a`, `d = b` gives `2 * ((0 - y) + x)`, `-1 + ((0 - (-2 * z)) + (2 * x))` gives `-1 + (2 * (z + x))`); 25 first passes reaching the base's second pass (M1, M2); 3 coefficients ordered by M2 in cases that stay `fixed@2` for a sum factor (outside C3c); nested#1179 |
| `terminate` (66,270) | 17 | identical visit counts and classes; results only (M3 forms) |
| `diff` (4,000 seeds, 7 types) | 21 | one value class moves: `float` `(y - (y - (0.5f - y))) - ((y / (1f / y)) - (2f - x))`, two samples `same` → `extreme` at `y = 3E+38` (the factoring of `-y - y*y`, the S3 latitude the base's second call already took); no `VALUE`, no exception added, removed or changed |
| `effects` (4,004) | 0 | evaluation logs and exceptions identical |
| `canon`, `s3` | 0 | |
| `comparer` | — | 0 violation; 164,888 hash-consistent and 329,298 transitive checks instead of 164,702 and 328,740 (more pairs identified) |
| `inventory` | — | 76 rules, same order |

**Suites**: Unit, Security, Functional and the Debug expression jobs (21.8). Updated with their reason:
`ExpressionSimplifierS5A05FinalizationTests.KnownResidues_TakeTwoCalls` becomes `FormerResidues_TakeOneCall` (gen#1594 and
gen#2973 now reach the base's second result in one call); `ExpressionSimplifierNumericChainGrowthTests` `negatedInLambda` (M3:
`-7 * x3` and `-(7 * x5)` share `7`) and `negatedChainCancels` (M1: a negated sum, factored at the boundary as the next call
factored it), both now asserted to be fixed points. New: `ExpressionSimplifierFactoringConsistencyTests` (Unit) and
`ExpressionSimplifierFactoringConsistencyResourceTests` (Security). The evaluation-preserving tests are Unit tests: the
Functional suite holds the tests that need sockets, processes or environment paths, which these do not.

### 21.6 Complexity

**The 150 points** (`measure`, limits lifted, the 130 points of §17.8 and the four sign families of §20.5 at n = 4 to 20): all 150
points have identical transformation visits, comparer simplifications, user calls and output sizes on the base and the branch.

**Targeted families** (`profile`, limits lifted, one process per point; new audit families of `Corpus.cs`):

| Family (n = 512) | What it exercises | Transformation visits (both) | Structural visits base → branch | Allocated base → branch | Output nodes base → branch | Boundary tests / factorings |
|---|---|---:|---:|---:|---:|---|
| `refusedfac` `(2 - 1) + x0*x1 + …` | M1, factorable once folded | 394,501 | 11,807,484 → 11,824,804 (+0.15 %) | 464 → 469 MB | 2,045 → 1,025 | 1 / 1 |
| `refusednone` `(2 - 1) + x1*y1 + …` | M1 test, no common factor | 395,011 | 13,655,225 → 13,655,736 | 338.1 → 338.1 MB | 2,045 → 2,045 | 1 / 0 |
| `tailquot` `x0*x1 + … + x1/x0` | refused by a quotient | 3,077 | 40,275 → 40,277 | 1.92 → 1.94 MB | 1,027 → 1,027 | 1 / 0 |
| `dagfactor` `s*x1 + s*x2 + …`, `s` shared | M2 on the dag family of §14.8 | 8,700 | 682,747 → 682,757 | 19.51 → 19.51 MB | 1,027 → 1,027 | 0 |
| `mixsign` `2*x1 - 2*x2 + (-2)*x3 …` | M3 | 2,561 | 27,741 → 27,718 | 2.46 → 2.43 MB | 1,539 → 1,537 | 0 |

At every size from 8 to 512 the transformation visits and the comparer simplifications are identical on both sides; the
structural visits of the finishing grow linearly (`refusedfac`: +166 at 8 terms, +17,320 at 512, the walks and the analysis of
the result), and M2 adds a constant (`dagfactor`: +10 visits and +3 KB at every size, the canonicalization of the first two-term
coefficient only, never of the growing one). The cost of `refusedfac` and `refusednone` is the quadratic level by level
treatment of a refused comb, identical on the base (its probes of `AdditionOfEqualsElements`, 263,672 comparer simplifications
at 512): the finishing does not re-simplify anything, it canonicalizes the result once.

The finishing of a 100,000-term result is iterative except where the global factoring itself recurses: the canonical key and the
effect analysis of a factored product `x0 * (sum)` walk its sum recursively, so a factored sum of thousands of terms needs the
stack the levels of the same chain already needed. `BoundaryFinishing_NeverRefusesWhatTheLevelsAccept_OnASmallStack` (Security)
checks, on a 256 KiB thread and without limits, that at every size from 64 to 4,096 terms the finished simplification succeeds
wherever the levels alone succeed.

### 21.7 Performance

`tests/ExpressionTracingBench/run-campaign.ps1`, baseline `523fc708`, A/A copy of the base binaries, one process per scenario and
variant, rotating order, machine idle; 4 rounds, then 7 rounds for the scenarios outside the A/A band. Five scenarios added:
`refused16` (a refused chain factored at its boundary), `refusednone16` (refused, no common factor), `mixsign16` (one coefficient
with both signs), `coef2` (`x0*(x1 + 0) + x0`, a two-term factored coefficient), `refusedcall` (a refused chain below a call).

| Scenario | Base | A/A | Branch (4 rounds) | Branch (7 rounds) | Allocated base → branch |
|---|---:|---:|---:|---:|---:|
| `ext-root` | 79.4 ns | +4.0 % | +2.6 % | | 0 B |
| `scalar` | 1,340 ns | +4.7 % | +4.7 % | +0.8 % (A/A −1.8 %) | 2,256 B |
| `binary` | 5,775 ns | +1.0 % | −0.6 % | | 6,513 B |
| `lambda` | 3,352 ns | −5.4 % | +7.0 % | +6.0 % (A/A +0.2 %) | 6,385 B |
| `leftsum20` | 6,678 ns | −1.3 % | −2.7 % | | 14,368 B |
| `p9family16` | 40,182 ns | +0.7 % | +0.4 % | | 52,131 → 52,259 B |
| `dag10` | 969,585 ns | −1.0 % | +0.2 % | | 1,288,325 B |
| `calls8` | 4,547 ns | +0.6 % | −0.8 % | | 2,776 → 2,632 B ¹ |
| `callsum16` | 20,825 ns | −3.7 % | −0.2 % | | 31,344 → 31,600 B |
| `negsum16` | 10,229 ns | +1.5 % | +1.1 % | | 20,432 → 20,688 B |
| `negconst8` | 134,847 ns | −4.5 % | +9.7 % | +2.4 % (A/A +2.3 %) | 162,252 → 163,829 B |
| `subcall` | 7,717 ns | +0.8 % | +0.9 % | | 10,064 → 10,128 B |
| `prod2x` | 14,834 ns | +2.5 % | −0.3 % | | 21,568 → 21,664 B |
| `cmp-pos` | 60,470 ns | −0.1 % | +0.2 % | | 61,742 B |
| `hash` | 29,485 ns | +3.8 % | +0.8 % | | 29,694 B |
| `refused16` | 430,536 ns | +0.2 % | +4.2 % | +3.5 % (A/A −2.1 %) | 617,780 → 653,982 B |
| `refusednone16` | 322,092 ns | +0.2 % | +0.2 % | | 434,243 → 435,795 B |
| `mixsign16` | 56,650 ns | −5.1 % | +25.6 % | +31.3 % (A/A −1.4 %) | 81,674 → 82,003 B |
| `coef2` | 3,008 ns | +4.0 % | +41.3 % | +39.3 % (A/A −0.8 %) | 4,120 → 6,496 B |
| `refusedcall` | 36,262 ns | +3.3 % | +39.1 % | +36.1 % (A/A +2.6 %) | 37,400 → 55,516 B |

¹ `calls8` alternates between 2,632 B and 2,776 B on every variant (tiered compilation, §19.6).

Reading: every scenario the change does not target stays inside the A/A band, with at most a few hundred bytes more on the refused
chains (the walks of the boundary test, which allocate their branch sets past four entries). `lambda` pays about 200 ns: its
`(… * 1) + 0` root is a refused chain, so its result is tested at the boundary (two walks of a two-term chain and the marker's
`try/finally`), with identical allocations. `mixsign16`, `coef2` and `refusedcall` cost 31 to 39 % more, with the allocations of the
factoring: the work the next call did (M3, M2 and M1 respectively) is done once, in the first call, which is cheaper than the two
calls the base needed for the same tree. `refused16` costs 3.5 % more for a result half its size.

### 21.8 Suites

Unit 15,147 passed (1 skipped), Security 465 (3 skipped), Functional 383, Debug expression coverage 356 (1 skipped) and
`R4Security` 4, all on Windows; the CI of the pull request runs Windows and Ubuntu.

### 21.9 Sign normalizations replayed on this base

The variants of §20.3 were implemented again (they were not kept) in a separate worktree of this branch, behind an environment
switch that never reached the branch, and measured against the branch with the same harness (the convergence corpus holds the five
new audit families, 70,540 cases; on the branch they are 193 / 191 at `fixed@2`, the four extra cases being the `dagfactor`
coefficients of three terms and more, which keep the historical node by design, §21.3).

| Variant | First passes changed | New multi-pass cases (free / bound) | Fixed | New cycles (free / bound) | Comparer | Values, exceptions, effects |
|---|---:|---:|---:|---:|---:|---|
| on #722's base (§20.3) | | V1b +3, V1b+C1 +3, V1 +12, C2 +14 | | | | |
| V1b | 92 | 1 / 1 | 0 | 0 / 0 | 0 | identical |
| V1b + C1 | 211 | 2 / 2 | 0 | 0 / 0 | 0 | identical |
| V1 | 1,572 | 3 / 3 (one is a cycle) | 1 | 1 / 0 | 0 | 1 `float` sample `same` → `extreme` |
| C2 | 1,773 | 7 / 6 (two are cycles) | 2 | 2 / 0 | 0 | identical |

The mechanism of §20.3 is gone: no variant exposes a whole-chain factoring the first call misses any more (M1, M3). What remains
is outside the factorable family: nested#3674 in every variant, a refused chain holding a quotient whose suffix
`(0 - (2 * y)) + (0 - (2 * (z / -2)))` is factored on its own by the next call (M4); nested#3002 (V1b + C1, C2), a sum with a
quotient term factored by the binary rule; and, for V1 and C2, new free-parameter ties (L-3). **V1b + C1 is not stable** under the
acceptance rule (two new multi-pass first results), so no pull request is proposed for it; it needs M4 first.

### 21.10 Residual limits

- **M4, suffixes of refused canonical sums.** A chain refused for a quotient or a non-inert call keeps its historical result; the
  next call may factor a factorable suffix of its canonical form. Treating it means factoring the factorable terms of a refused
  chain, a change of the refused families' historical behavior (strategy D' of 21.3) that needs its own decision. *Fixed by
  §22 without D': the boundary finishes the suffix the next call factored.*
- **Sum factors.** A term with a factor that is a sum refuses the factorable family (§13.12); the binary rule still factors such
  terms pairwise, one level at a time (`AdditionOfEqualsElements` residues of the stability campaign).
- **Coefficients of three terms and more** of a binary factoring keep the historical node (§14.8, `dagfactor` at 3 to 8 terms).
- **Deep factored sums** are keyed and analyzed recursively (21.6): the stack the levels of the same chain already need.
- Free-parameter ties of the canonical order (L-3) are unchanged.

## 22. Suffixes of refused canonical sums (mission M4)

Branch `fix/expression-c3c-refused-chain-suffixes`, base `master` `48ae9be3` (PR #723). The base was measured in a detached worktree
of `48ae9be3`; every figure below compares the branch with it. Same harness as §21 (4,000 seeds, 4,000 nested compositions, bound
stability with `S5_AUDIT_BIND=1`); the M4 families of `Corpus.cs` (below) add 30 convergence cases (70,540 → 70,570), and each
comparison uses one corpus on both sides. Two references are used throughout: **H**, the result of `master` (the branch with
`RefusedSuffixFinishingDisabled`, identical by construction), and **F**, H simplified once more by `master`.

### 22.1 Diagnosis

**nested#1179**, `(-2 * (y / 1)) - ((x / (y / 0)) + (-1 * (2 * z)))`.

| Step | First call (`master`) | Second call (`master`) |
|---|---|---|
| Root admission | refused: `x / (y / 0)` is no factorable term (§13.12), the linear family refuses the repeated `y` | refused: the same quotient |
| Crossed nodes offered | every raw node holds the quotient: all refused | the root, then its right operand `(-2 * y) + (2 * z)`, a node of the result |
| Levels | `SubstractionWithAddition`, `SubstractionWithSubstraction`, `AdditionOfEqualsElements` (probe), `AdditionWithNegate`; each level canonicalizes with `AdditiveFactoring.Monomials` | the root level only (`AdditionWithNegate`) |
| Terms of the last canonicalization | `-(x / (y / 0))`, `-2 * y`, `2 * z` (sorted: the quotient first, the products after it) | `-(x / (y / 0))` and the factored product |
| Reconstruction | `(0 - (x / (y / 0))) + ((-2 * y) + (2 * z))`, right-associated | `(0 - (x / (y / 0))) + (2 * ((0 - y) + z))` |
| `FinishRefusedChain` (§21) | the whole result holds the quotient: returned as is | the same |
| Factorable suffix | `(-2 * y) + (2 * z)`, built by `BuildRightAssociative`, never offered to the admission | admitted as a factorable chain (`FlattenAdditiveChain`), factored with `CommonFactors` (M3 magnitude) |

The first factoring absent from the first call is the one of a **structural suffix of the reconstructed tree**: the canonical
order puts quotients and other opaque terms before the products, so the factorable terms of a refused chain end its right spine,
and the next call offers that suffix, a node the first call built, as a chain of its own.

**Classification by mechanism** (every case of the stability campaign of the base whose second pass factors, and the two residues
of §21.9):

| Mechanism | Second-pass factoring | Cases | Treated here |
|---|---|---|---|
| S — structural suffix | the factorable family admits a right suffix of the canonical result (all its terms inert and factorable) | nested#1179; the M4 families (30 corpus cases) | **yes** |
| G — sub-chain merged after the levels | not observed apart from S: a merge of monomials inside the suffix is part of its global factoring | — | with S |
| O — order of the canonical sort | the sort does not move a factorable term out of the suffix (quotients sort first, pinned terms last) | — | — |
| B — binary rule on a term outside C3c | `AdditionOfEqualsElements` on a pair of the result whose factor is a quotient or a sum: nested#3633 (`-2*x + x*(2 + z)`, a sum factor), gen#947 and gen#1727 (two quotient groups), nested#3674 (`2*y + 2*(z/-2)`, §21.9, a quotient factor), nested#3002 (`2*(-2 - z) + 2*(x/(z*x))`, §21.9) | 5 | no: a quotient never becomes a C3c factor (family E stays out of scope), and a sum factor refuses the family (§13.12) |

nested#3674 and nested#3002 are therefore not M4 cases in the sense of the mission: their second pass is a binary factoring with
a quotient factor, which the factorable family refuses by design. They are not grouped with nested#1179.

### 22.2 The boundary of a suffix

The result of the levels is `CanonicalizeAdditiveTerms → BuildAdditiveExpression → BuildRightAssociative`: a right spine
`g0 + (g1 + (… + gn))`, each `gi` a group (a term, `0 - t`, or a small sum of one grouping class). Its properties:

- **The suffix the next call factors is the longest suffix of factorable groups.** The next call offers the root, then each right
  operand top-down; a suffix that holds a refused group is refused, so the first admitted suffix is the longest one whose
  groups are all factorable. A suffix admitted above it by another family is linear or anchored, and then so is every sub-chain;
  the only other family, the grouped quotient chains (§16), starts at a subtraction of a crossed operand, which a canonical spine
  never holds, and which stops the search.
- **Identifiable in one pass.** Walking the spine bottom-up, the first group that is not factorable ends the suffix: every
  group and every spine node is tested once (no walk per suffix).
- **Syntactic boundary, semantic proof.** The boundary only selects the candidate; the proof is the factorable admission of the
  candidate itself (`IsFactorableChain`, §13.5), so no quotient, pinned term or non-inert call is ever a factor.
- **No reassociation of the refused part.** Only the suffix is canonicalized with common factors; the prefix is run through its
  own levels, as on the next call.
- **Convergence.** Every association of the same terms gives one canonical result, so one suffix (21.5 and the matrix of
  `ExpressionSimplifierRefusedSuffixFactoringTests`), up to the free-parameter ties of S4.
- **Once.** The suffix is factored at the boundary only (§21.3); its prefix levels run with the refused-chain marker set, so no
  node they build is finished again.

### 22.3 Strategies compared

| Strategy | Principle | Measured or analyzed | Decision |
|---|---|---|---|
| A — suffixes during the reconstruction | Factor the candidate suffixes inside `CanonicalizeAdditiveTerms` | Every level of a refused chain canonicalizes: either every level factors (D', which changes the historical forms and factors partial sums the parent collects again), or the suffixes of growing size are factored once per level (quadratic) | rejected |
| B — segments of the refused chain | Factor each maximal admissible segment of the terms | The segments before the last refused term are never offered by the next call (they are not suffixes), so B factors what no second call factors and changes H for them; the sort already makes the factorable terms contiguous at the end | rejected |
| C — suffix metadata | Record, during collection, which suffix is admissible and its factors | The decision needs the final canonical order, which only exists after the last canonicalization; recording it at every level costs every refused chain, for one case of the corpus | rejected |
| D — targeted finishing at the boundary | At the boundary only, find the longest factorable suffix of the result, factor it with C3c when that removes terms, then run the prefix levels as the next call runs them | One bottom-up pass, one linear and one factorable walk, one canonicalization and the prefix levels, only when a factoring happens; every changed result is F (22.5) | **kept** |
| D without the second preparation | D, with the prefix levels on the operands of the result as they are | 4 convergence cases neither F nor fixed points: the next call prepares `0 - t` into `-t` before its level rules, which then take another route | rejected |

D reuses the C3c factoring (`CanonicalizeAdditiveTerms(…, CommonFactors)`, `NegateSubtractedSum`), the boundary of M1 and the
level machinery of the anchored fallback (`TransformLevel` with the group's dispatcher); it adds no state but the marker of
§21.3, set while the prefix runs again.

### 22.4 Mechanism and proof obligations

`FinishRefusedChain` now loops: the whole-chain test of M1, then, when the result stays refused, `FinishRefusedSuffix`, at most
two rounds (the corpus needs one; the bound keeps the work linear whatever the prefix rebuilds).

1. **Search.** The right spine is collected iteratively (one structural visit per node); a subtraction of a crossed operand stops
   it. Bottom-up, `IsFactorableSuffixNode` tests each node: no constant pair, its left group (and the last right group)
   factorable (`IsFactorableTerm`, or `IsFactorableChain` for a crossed group), an ordinary operator, type tests first (ETC R4).
2. **Candidate.** The longest such proper suffix; `IsLinearChain` (the linear rule would change nothing) and `IsFactorableChain`
   (the admission the next call applies, DAG revisits included) decide on it.
3. **Change.** The terms of the suffix come out of a canonicalization of the levels (identical monomials merged, constants
   aggregated), so only a common factor can remove one: their factoring candidates are indexed once (`HasFactoringCandidate`,
   the index of `FindBestCandidate`, no key and no sort), and a suffix without a shared candidate stops here. Otherwise its terms
   are canonicalized with common factors as `FlattenFactorableChain` does. A suffix of fewer than two
   non-zero terms, or whose factoring keeps every term (no common factor, or only another sign representation such as
   `(0 - a) + (0 - b)` as `-(a + b)`), returns the historical result: the prefix levels would rebuild it.
4. **Prefix.** The left operands of the prefix are prepared again in source order, the marker set; then, bottom-up, each prefix
   node runs its additive signature rules through the group's dispatcher and its finalization (`TransformLevel`), on top of the
   `NaN`-folded result below. This is exactly the treatment the next call gives those nodes (the reference campaign checks it on
   every corpus).

**Safety.** Types: every rebuilt node is built by the factoring or by the rules of the levels. Evaluations: the factored suffix
holds inert factorable terms only (parameters, finite constants, ordinary products, at most one inert runtime call of the
allow-list per term), so no evaluation is moved, merged or dropped beyond what the factorable family already admits; quotients,
calls that are not inert and every pinned term (placed last by the canonicalization, ETC R1b) stay outside the suffix; the prefix
is treated by the rules under the effect gate. Exceptions: a quotient that may throw (an integral division by a parameter) is
pinned, so it ends the spine and nothing follows it (`IntegralTypes_KeepTheDivisionByZero_AndFactorExactly`). Custom, checked
and lifted operators are not ordinary, so they refuse the suffix; conversions are no factor. Signed zeros, `NaN` and infinities:
a non-finite constant refuses the family, and the identities are those of C3c (exact on integers and decimals — decimal chains
are not canonicalized at all —, the reassociation latitude of S3 on floating point, 22.5). Policies: the factorable family is
admitted under every policy with the same terms; `Verified` and `TrustDeclarations` see the same inert terms. ETC and R4: type
tests and runtime reflection only (`SuffixSearch_NeverReadsHostileNodes`); a prefix holding an impersonating call is prepared as
the next call prepares it, never invoked. Budgets: every walk counts its visits and every level its transformation visit; a
refusal leaves the marker restored (`finally`).

**Rules of the levels.** No historical rule is bypassed: the suffix is only replaced by its factored form when the factorable
family admits it, the family whose global factoring applies every identity the additive rules apply on such terms (§13.5:
`AdditionOfEqualsElements`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithSubstraction`, the
negation, zero and constant identities; the logarithm, trigonometric, power and quotient rules never match a factorable term
pair), and the prefix runs every rule of its levels.

### 22.5 Validation

**Stability** (free / bound, 8 passes):

| Corpus | Category | Base | Branch |
|---|---|---:|---:|
| §21 corpus (70,540) | fixed@1 | 67,391 / 67,385 | 67,392 / 67,386 |
| | fixed@2 | 193 / 191 | **192 / 190** |
| | cycles | 51 / 0 | 51 / 0 |
| with the M4 families (70,570) | fixed@1 | 67,405 / 67,399 | 67,419 / 67,413 |
| | fixed@2 | 208 / 204 | **195 / 191** |
| | fixed@3 | 6 / 7 | 5 / 6 |
| | cycles | 51 / 0 | 51 / 0 |

No case becomes multi-pass, no case becomes a cycle; the 14 cases that reach their fixed point in one call are nested#1179 and
13 M4 family cases, and one other case goes from `fixed@3` to `fixed@2`. Three M4 family cases keep two calls, both outside the
suffix: `m4middle` at n = 6 and 8 (the factorable products before the quotient were factored as a source sub-chain into
`2 * (x1 + x2)`, a sum factor that ends the suffix; the next call joins them by `AdditionOfEqualsElements`, mechanism B) and
`m4dag` at n = 3 (`2 * ((x0 / q) + (x1 + x2))`, the order of a coefficient sum holding the shared quotient).

**Reference campaign** (`ExpressionSimplifierAudit reference`: every case of the convergence, termination, differential and
effect corpora, simplified with the finishing off (H) and on; a changed result must be F and a fixed point):

| Corpus | Cases | Changed | Changed = F, fixed point | Exceptions changed |
|---|---:|---:|---:|---:|
| converge (with the M4 families) | 70,570 | 15 (nested#1179, 14 family cases) | 15 = F; 14 fixed points, `m4dag` n = 3 needs one more call (F is not a fixed point on `master` either: `fixed@3` → `fixed@2`) | 0 |
| terminate | 66,270 | 1 (nested#2101) | 1 | 0 |
| diff (7 types) | 4,000 | 2 | 2 | 0 |
| effects | 4,000 | 22 | 22 | 0 |

**Campaigns** (base against branch): `converge` 1 first pass changed on the §21 corpus (15 with the M4 families); `terminate` 1 result changed, every other case has identical
visits and rule applications; `diff` two `float` seeds move two samples each from `same` to `extreme` (`… + ((0f - (2f * x)) + (x *
x))` gives `x * (-2f + x)`, the factoring the base's second call applied, the S3 latitude at `x = 3E+38`), no `VALUE`, no exception
added or removed; `effects` 22 rewritten trees with identical values, exceptions and evaluation logs (a pinned call first, then
`(0 - x) + (0 - x)` merged into `-2 * x`, two reads of a parameter); `canon` and `s3` identical; `comparer` 0 violation (330,096
hash-consistent and 659,742 transitive checks instead of 330,078 and 659,688); `inventory` 76 rules, same order.

**Reproducers** (`ExpressionSimplifierRefusedSuffixFactoringTests`): nested#1179 and its reduced form, the historical scenarios
(quotient before, after and in the middle, every association), several quotients, signed and opposite coefficients, no common
factor, a fixed point, M1/M2/M3, observable calls under four policies, integral exactness and division by zero, `float` near
`3E+38`, `NaN`, infinite and signed-zero coefficients, decimals, bound parameters, a derived simplifier, the comparer.

### 22.6 Complexity

Targeted families (`profile`, limits lifted, one process per point, n = 4 to 128; counters are exact, times indicative: the machine
was not idle). Transformation visits / structural visits, base → branch, at n = 128 unless stated:

| Family | What it exercises | Transformation visits | Structural visits | Allocated | Fixed point in one call |
|---|---|---:|---:|---:|---|
| `m4suffix` | M4-1, suffix after a quotient | 33,406 → 33,538 | 718,222 → 724,819 | 44.3 → 44.6 MB | no → **yes** (all sizes) |
| `m4middle` | M4-2, quotient in the middle | 185,961 → 185,961 | 3,265,211 → 3,265,342 | identical | no → no (sum factor, mechanism B), yes at n = 4 |
| `m4segments` | M4-3, a quotient every second term | 545,094 → 557,635 | 39.57 M → 40.97 M | 1.19 → 1.23 GB | no → **yes** |
| `m4none` | M4-4, no common factor | identical | 2,154,015 → 2,202,778 (+2.3 %) | 68.4 → 74.8 MB | yes → yes |
| `m4calls` | M4-5, observable calls (pinned last) | identical | 33,173 → 33,426 | identical | yes → yes |
| `m4dag` | M4-6, shared quotient | 122,173 → 122,682 | 2.397 M → 2.403 M | 101.9 → 102.2 MB | no → **yes** (n ≥ 4) |
| `refusedfac`, `refusednone`, `tailquot`, `dagfactor`, `mixsign` (§21.6) | C3c families | identical | identical (`tailquot` +1) | identical | unchanged |

Against the cost of reaching the fixed point on the base (first call plus second call), the branch's single call needs fewer
transformation visits on every family where it factors (`m4suffix` 128: 34,179 → 33,538; `m4dag` 128: 124,458 → 122,682). The
search alone costs a linear number of visits (`SuffixFinishing_IsCounted_AndRefusedJustAboveEachLimit`: under 5× for 4× the
terms); every comparer probe operation is a boundary of its own, which is why `m4none` pays its search once per probe. A first
version without the candidate pre-test cost `m4none` +18 % structural visits; the pre-test removed most of it.

**The historical points** (`run-audit.ps1 -Campaigns complexity -Unlimited`, the 35 families of the script at n = 4 to 20, a family
stopped after 10 s): 304 points on both sides, all with identical transformation visits, rule applications, comparer
simplifications, user calls, re-entries and output sizes. None of those families holds a factorable suffix after an opaque term.

### 22.7 Performance

`tests/ExpressionTracingBench/run-campaign.ps1`, baseline `48ae9be3`, A/A copy of the base binaries, one process per scenario and
variant, rotating order, machine idle; 4 rounds on 26 scenarios, then 7 rounds on the 10 scenarios outside the A/A band or
targeted. New scenarios: `m4suffix16`, `m4none16`, `m4calls8`, `nested1179`; the `x2` variants run `Simplify(Simplify(source))`,
the cost of reaching the base's fixed point.

| Scenario | Base (one call) | A/A | Branch (7 rounds) | Allocated base → branch |
|---|---:|---:|---:|---:|
| `ext-root`, `scalar`, `binary`, `lambda`, `leftsum20`, `dag10`, `calls8`, `callsum16`, `negsum16`, `subcall`, `prod2x`, `cmp-pos`, `hash`, `refused16`, `refusednone16`, `mixsign16`, `coef2` (4 rounds) | | | inside the A/A band | identical (`calls8` alternates, §19.6) |
| `p9family16` | 49,198 ns | −2.0 % | −4.1 % | 52,260 B |
| `negconst8` | 190,022 ns | +5.9 % | −6.0 % | 163,829 B |
| `refusedcall` | 93,380 ns | −11.1 % | −28.9 % (noisy) | 55,516 → 55,780 B |
| `m4calls8` (4 rounds) | 67,156 ns | −2.7 % | −2.9 % | 52,604 → 53,020 B |
| `m4none16` | 1,433,700 ns | −0.4 % | **+4.9 %** | 1,195,681 → 1,312,114 B |
| `m4suffix16` | 1,084,606 ns | −8.6 % | −11.9 % | 922,938 → 976,636 B |
| `nested1179` | 65,524 ns | +5.2 % | **+72.1 %** | 38,064 → 66,479 B |

**Cost of the fixed point** (base: two calls, `x2`; branch: one call):

| Scenario | Base, two calls | Branch, one call | Allocated |
|---|---:|---:|---:|
| `m4suffix16` | 1,243,814 ns | 955,500 ns (−23 %) | 1,013,760 → 976,636 B |
| `nested1179` | 125,417 ns | 112,800 ns (−10 %) | 73,512 → 66,479 B |

Reading: the scenarios the change does not target stay inside the A/A band with identical allocations. A refused chain whose
suffix is factored pays, in its one call, the factoring and the prefix levels the next call paid (`nested1179` +72 % for one call),
and reaches the fixed point 10 to 23 % faster than the two calls of the base, with fewer allocations. A refused chain with a
factorable suffix but no common factor pays the search without any change: `m4none16` +4.9 % and +9.7 % allocations, one search
per boundary, the comparer probes included (22.6).

### 22.8 Suites

Unit 15,161 passed (1 skipped), Security 473 (3 skipped), Functional 383 in Release; Unit, Security and Functional in Debug (the
one Debug failure, `ExpressionSimplifierGlobalFactoringTests.DeepRefusal_IsWalkedOnce_AndTheSubChainIsAdmitted`, asserted the
historical M4 residue `(2 * p0)` … `(2 * p3)`; it now asserts the factored suffix, the base's second call and a fixed point);
Debug expression coverage 390 (1 skipped) and `R4Security` with the new Security tests 12, all on Windows. CI runs Windows and
Ubuntu.

### 22.9 Sign normalizations replayed on this base

The variants of §20.3 were implemented again in a separate worktree, behind environment switches that never reached the branch
(the normalization placed before the negated-sum test and the sort, as in §20.3), and each was run with the suffix finishing off
(the `master` base) and on, against the same corpus (70,570 cases). The replay reproduces §21.9 exactly (V1b 92 and V1b + C1 211
first passes changed).

| Variant | New multi-pass cases, finishing off (free / bound) | Finishing on (free / bound) | Which |
|---|---:|---:|---|
| V1b | 1 / 1 | 1 / 1 | nested#3674 |
| V1b + C1 | 2 / 2 | 2 / 2 | nested#3674, nested#3002 |
| V1 | 3 / 3 (one cycle) | 3 / 3 (one cycle) | nested#2979, nested#3674, gen#2611 (cycle) / gen#699 |
| C2 | 7 / 6 (two cycles) | 7 / 6 (two cycles) | gen#3391, gen#3681, gen#3759 and gen#2611 (cycles), nested#1860, nested#3002, nested#3674 |

The suffix finishing changes none of these residues: they are the binary-rule mechanism B of 22.1 (a quotient or sum factor
that the factorable family refuses by design), not structural suffixes. **V1b + C1 is still not stable** (two new multi-pass
first results), so no sign normalization pull request is proposed; it needs quotient factors (family E) or sum factors in the
global factoring first.

### 22.10 Residual limits

- **Binary factorings with a quotient or a sum factor** (mechanism B): nested#3633, nested#3674, nested#3002, gen#947, gen#1727
  still take two calls; treating them means admitting quotient atoms or sum factors to C3c.
- **Suffixes only.** A factorable segment that the sort places before an opaque term is not a suffix, and no call factors it.
- **Pinned terms** end the spine: inert products followed by a pinned term are never a suffix (as on the next call).
- **The prefix is prepared twice** when a suffix is factored (the work of the next call, done once); the cost is the size of the
  prefix terms (22.6).
- Free-parameter ties of the canonical order (L-3) are unchanged.

## 23. Binary factorings of refused chains (mission B)

Branch `fix/expression-binary-factoring-finalization`, base `master` `7664b9ca` (PR #724). The base was measured in a detached
worktree of `7664b9ca` with the harness of the branch; the references are those of §22: **H**, the result of `master` (the branch
with `RefusedBinaryFinishingDisabled`, identical by construction), and **F**, H simplified once more by `master`.

### 23.1 The five reproducers

The reproducers of §22.1 were rebuilt from the corpus itself (`ExpressionSimplifierAudit case "<label>" --events <n>`, full
traces of the first and second calls) and from their reduced forms.

| Case | Family | Source (corpus) | First call (`master`) | Second call (`master`) | Rule of the second call | Factor / residue |
|---|---|---|---|---|---|---|
| nested#3633 | A, sum factor | `((((1E+300 / z) / (z / -2)) - (((-1 - x) - y) - x)) - ((z * x) - (-2 * x))) - -2` | `3 + (y + ((-2E+300 / (z ** 2)) + ((0 - (-2 * x)) + (0 - (x * (2 + z))))))` | `3 + (y + ((-2E+300 / (z ** 2)) + (0 - (z * x))))` | last spine node: `AdditionWithNegate` → `SubstractionWithNegate` → `AdditionOfEqualsElements` on `(-2 * x) + (x * (2 + z))` | factor `x`; the sum `2 + z` stays in the coefficient, which folds to `z` |
| nested#3674 | B, quotient in a residue | `((0.5 / -1) / (y / 0.5)) - ((-2 - (0.5 - (0.5 - 1E+300))) - ((-2 * (z / -2)) - ((1E+300 * 2) + (y * 2))))` | `-1E+300 + ((-0.25 / y) + ((-2 * (z / -2)) + (0 - (2 * y))))` | identical: **a fixed point on `master`** | — (the residue of §21.9 exists only under V1b, which rewrites `0 - (-2 * …)`) | with V1b: factor `2`, the quotient `z / -2` in the residue |
| nested#3002 | C, sum and quotient | `(((x / z) / (x / -1)) * (((x - x) - 0) - 2)) - ((((z - z) - 2) - z) * (((x - x) - 0) - 2))` | `-(-2 * (-2 + ((0 - z) + (x / (z * x)))))` | identical: **a fixed point on `master`** | — (residue only under V1b + C1 and C2) | the level already factored `-2`; the quotient `x / (z * x)` is a term of the coefficient sum |
| gen#947 | D, group of quotients | (S5 generator, seed 947) | `-7.5 + ((0 - y) + (x + (((z / z) + (z / z)) + (y * (z / z)))))` | `-7.5 + ((0 - y) + (x + ((2 + y) * (z / z))))` | `AdditionOfEqualsElements` on the group `(z / z) + (z / z)` (→ `2 * (z / z)`), then on `(2 * (z / z)) + (y * (z / z))` | mechanism 1 (a complete quotient as the factor) after mechanism 4 (a factor exposed by the preparation of the group) |
| gen#1727 | D, subtracted group | (S5 generator, seed 1727) | `(1 + (((0 - (x / z)) - (x / z)) + Double.Cos(3))) ** (-1 / Double.Log(-12))` | `(1 + ((0 - (2 * (x / z))) + Double.Cos(3))) ** (-1 / Double.Log(-12))` | `SubstractionWithZero` then `SubstractionOfEqualsElements`/`AdditionOfEqualsElements` on the group | a complete quotient, merged with itself (no coefficient sum) |

The four mechanisms of the brief are therefore not one: gen#947 uses two binary factorings in sequence (a group merged into
`2 * t`, then `t` extracted from the pair `2*t`, `y*t`), gen#1727 only the merge, nested#3633 a factor shared by two products
whose other factors are a constant and a sum, and no reproducer needs a factor found only by the comparer's simplification (the
shared factors are raw equal). No reproducer extracts a *sum* as the common factor (`(a + b) * (x + y)` from two products by the
same sum is the family `bfsum`, 23.6).

**Matrix (questions of the brief).**

| Question | nested#3633 | gen#947 | gen#1727 |
|---|---|---|---|
| Admission of the first call | the root and every crossed node hold the quotient: refused (not factorable, not linear) | refused (quotients) | refused (quotients); the chain is the base of the power, its own boundary |
| 1. Handler called at the first call? | no, not on this pair: the level that joins `x * (2 + z)` is the root, whose operands are the whole left chain and the product (`SubstractionOfEqualsElements` compares `1 * chain` with `x * (2 + z)` and declines) | no: `z / z` is collected once per level, the identical terms only meet in the last canonicalization | no: same |
| 2. Why refused | the pair does not exist before the finalization (`CanonicalizeAdditiveExpression`) of the root | the group does not exist before the last finalization | same |
| 3. Different preparation at the second call | yes: `0 - (-2 * x)` and `0 - (x * (2 + z))` are prepared into `-(-2 * x)` and `-(x * (2 + z))`, which sends the node through `AdditionWithNegate` and `SubstractionWithNegate` to `AdditionOfEqualsElements` on the positive products | the group `(z / z) + (z / z)` is a node of its own, prepared (and factored) before its parent | same |
| 4. Reassociation masking the pair | yes: the source holds `(z * x) - (-2 * x)` (factored by the level into `x * (2 + z)`) and `-2 * x` deep in the left chain | yes: the two `z / z` are in different source sub-chains | yes |
| 5. Canonical sort and adjacency | the sort puts the quotient first and the two products last: they become the last spine node | identical terms are grouped by `GroupBy` into one group, built `t + t` (`BuildAdditiveExpression`), never merged because they are no monomials | the group is built `(0 - t) - t` |
| 6. Factor found only by `FactorEqualityProbe` | no (`x` is raw equal) | no | no |
| 7. Result rebuilt by an enclosing canonicalization | the root's finalization is the last step; at the boundary nothing changes it (M1: not factorable; M4: no factorable suffix, the last group holds a sum factor) | the same | the same |
| 8. Can the handler run on the prepared operands without a full pass | yes: the node is transformed again exactly as the next call reaches it (prepared, offered to the admission, levels), then the prefix levels as in M4 | yes | yes |

**First divergence.** In all three cases the two calls diverge at the last spine node (nested#3633) or at the group node
(gen#947, gen#1727) of the boundary result: a node built by the last canonicalization, which the first call never offers to a
rule, and which the second call prepares and offers to the binary rules before anything else changes.

### 23.2 Audit of the handlers

- `AdditionOfEqualsElements` decomposes each operand into the factors of an ordinary top-level product, or `1 * t` (the
  augmentation); it declines when an augmented operand is the constant `1` (AUD-03) and on a constant pair (S5A-04). It compares
  at most four pairs with one `FactorEqualityProbe` (the comparer's simplification of each candidate, computed at most once), in a
  fixed order (leading, then crossed, then trailing), swaps the factors accordingly and builds `BuildFactoredProduct`. Two equal
  products give `BuildCanonicalProduct(2, factors)` (S5A-05). The coefficient is folded when both are constants
  (`TryFoldFactoredCoefficient`), canonicalized when both are single terms (M2, `CanonicalizeFactoredCoefficient`), aggregated
  otherwise; a symbolic coefficient gives the canonical product of its factors and of the factor (C3c).
- `SubstractionOfEqualsElements`: the same decomposition and comparisons; the cancellation of two equal coefficients gives the
  zero of the type; no `IsConstantPair` guard (the constant pair is folded by `SubstractionOfConstants` first).
- **Exceptions and effects.** Both run under the effect gate of the dispatcher: a pinned term (an observable call, an integral
  division by a parameter, which may throw) is never grouped by the canonicalization, so it never forms a pair or a group that
  reaches them from the finishing; a quotient by a constant is inert (`x / 3` is merged with itself: `t + t = 2 * t` is exact in
  modular arithmetic, and the doubling of a floating-point value is exact).
- **The comparer.** `FactorEqualityProbe` simplifies each candidate through `ExpressionComparer.SimplifyForComparison` (the P3
  cache, the P9 memo, the P15 observed memo); a simplification made for a probe is not finished by mission B (23.4), so that the
  decisions of the rules stay those of `master`. Raw structural equality implies the comparer's equality, so the pre-test never
  claims a factor the rules would refuse to see, and the decision stays the rules'.

### 23.3 Strategies compared

| Strategy | Principle | Measured or analyzed | Decision |
|---|---|---|---|
| A — during the reconstruction | Run the rules on the pairs and groups every canonicalization builds | Every level of a refused chain canonicalizes: the rules would run on every partial sum, which the parent collects again (the D' problem of §22.3), at a cost of one rule dispatch and four probes per level | rejected |
| B — at the boundary of the refused chain | After M1 and M4, find the deepest node of the result a binary rule of the next call may factor (bounded structural pre-test), transform it again as the next call reaches it, then run the prefix levels as M4 does | One bottom-up pass over the spine, O(1) per node; the rules run only on a candidate; every changed result is F (23.5) | **kept** |
| C — finish the result of a handler, or of `BuildAdditiveExpression` | Merge the identical non-monomial terms of a group (`t + t` → `2 * t`) inside the canonicalization | Fixes gen#1727 only; gen#947 also needs the pair factoring, nested#3633 has no group. It changes every level (a parent then collects `2 * t` instead of two `t`, losing the identity grouping its cancellation relies on, `t + t - t`), and the handlers already build canonical results (23.1, question 7) | rejected |
| D — admit sum or quotient atoms to C3c | Make some sums or quotients factorable | Not needed: B corrects every reproducer; D needs a new C3c proof (quotients are not a field on integers, and a quotient that may throw is pinned) | not retained |
| B without the comparer gate | B, also inside the comparer's simplifications | diff#3627 (`float`): a probe simplified a coefficient sum to `1`, and `AdditionOfEqualsElements` then factored the whole chain by it (`(z + (-1 + (y + (y / -0)))) * (…)`), a form no call of `master` builds | rejected |

### 23.4 Mechanism and proof obligations

`FinishRefusedChain` (§21, §22) now runs, in each of its at most two rounds, the whole-chain test (M1), the suffix finishing (M4),
and, when neither changes the result, `FinishRefusedBinaryPair`:

1. **Gate.** Not inside a comparer simplification (`ComparisonMemoDepth > 0`), only for the flattened chain types (`double`,
   `float`, `int`, `long`, `uint`, `ulong`: `decimal`, `short` and lifted chains are never canonicalized), only for the
   built-in simplifier inside an operation.
2. **Spine.** The right spine, as in M4 (a subtraction of a crossed operand stops it); a last `0 - t` is a term of the node above.
   A spine of more than 512 nodes is not searched: its candidate and prefix could not both pass the bounds of step 4.
3. **Pre-test, bottom-up, first hit.** A node whose operands are opaque, or whose operator is not ordinary, stops the search
   (type tests first, ETC R4). A node is a candidate when its left operand, or, for the last node, its right operand, is a group
   (two or more non-zero terms) whose first two terms share a factor, or when the last node's two operands share a factor.
   Sharing is decided as the rules decompose (`0 - t` and `-t` removed, an ordinary product or `1 * t`), by raw structural
   equality (`ExpressionComparer.StructuralEqualsRaw`, no user code) of the same instance (not opaque) or of two trees of at most
   32 nodes. No pair holding a `NaN`, infinite or negative zero floating-point constant is a candidate (23.5).
4. **Candidate and prefix.** The candidate holds at most 256 nodes, and the left operands of the prefix, which are prepared
   again, at most 256 together (repetitions counted), all made only of parameters, constants, framework unary and binary nodes
   and static calls whose operators and methods are runtime reflection objects (S5 A-10): no impersonating method or extension
   node is ever rebuilt by the finishing, a shared DAG whose paths multiply is never prepared again (the first version re-ran a
   prefix of such DAGs and hung M4's `ExplosiveDag_IsRefusedAfterLinearWork`), and the depth of the re-run stays bounded (a
   prefix of 512 parameters exhausted a 256 KiB stack where the levels succeed).
5. **Treatment.** The candidate is transformed again with the refused-chain marker set (`PrepareExpression`: admission, rules,
   finalization, exactly the next call's treatment of that crossed node). An unchanged node keeps the historical result;
   otherwise the prefix nodes are run again on top of it (`RunPrefixLevels`, shared with M4: left operands prepared again, then
   `TransformLevel` with the group's dispatcher).

**Safety.** No identity is added: every node is rebuilt by the rules, the admission and the finalization of the engine, under
the effect gate and the resource budget, on the operands the next call prepares. `IsFactorableChain` is unchanged: a quotient or
a sum is a factor of the binary rules only, never of the global factoring. Types: every node comes out of the engine's own
factories. Evaluations and exceptions: a pinned term is never grouped and never in a candidate that the rules may merge; the
merge of identical inert terms only removes duplicate inert evaluations, as the next call did. Policies: the finishing runs the
rules of the policy's own dispatcher; the effect gate decides as on the next call. The comparer is never asked more than the
next call asked it, and its own simplifications are not finished.

### 23.5 Validation

The convergence corpus holds the nine mission B families of `Corpus.cs` (`bfquot`, `bfquotcoef`, `bfsum`, `bfsumcoef`, `bfalt`,
`bfnone`, `bfdag`, `bfcalls`, `bfgroup`, five sizes each: 70,570 → 70,615 cases); both sides ran the same harness.

**Reference campaign** (`ExpressionSimplifierAudit reference`, H against the branch, switch `RefusedBinaryFinishingDisabled`):

| Corpus | Cases | Changed | Changed = F, fixed point | Changed = F, F not a fixed point of `master` either | Exceptions changed |
|---|---:|---:|---:|---:|---:|
| converge | 70,615 | 40 | 36 | 4 (`bfsumcoef`, 23.10) | 0 |
| terminate | 66,270 | 4 | 3 | 1 (nested#3663, a free-parameter tie, L-3) | 0 |
| diff (7 types) | 4,000 | 7 | 6 | 1 (diff#1835 `float`, L-3) | 0 |
| effects | 4,000 | 3 | 3 | 0 | 0 |

Every changed result is the second call of `master`; those that are not fixed points take one more call on `master` too (their F
is not a fixed point there), so the branch reaches the same fixed point one call earlier.

**Stability** (free / bound, 8 passes, 70,615 cases):

| Category | Base (`7664b9ca`) | Branch |
|---|---:|---:|
| fixed@1 | 67,433 / 67,427 | **67,469 / 67,460** |
| fixed@2 | 219 / 215 | **188 / 188** |
| fixed@3 | 9 / 10 | 4 / 4 |
| cycles | 51 / 0 | 51 / 0 |

No case becomes multi-pass and no case becomes a cycle. Free, 36 cases reach their fixed point in one call: nested#1470,
nested#1560, nested#1580, nested#3163, nested#3633, gen#947, gen#1078, gen#1678, gen#1727, gen#3686, `m4middle` at n = 6 and 8
(the sum factor of §22.5) and 24 family cases (`bfquot`, `bfsum`, `bfdag`, `bfgroup` at every size, `bfquotcoef` from n = 3);
gen#1190 and `bfsumcoef` (n = 3 to 8) go from `fixed@3` to `fixed@2`. Bound, 33 reach it in one call and six go from `fixed@3`
to `fixed@2`. `bfalt`, `bfnone` and `bfcalls` are fixed points on both sides.

**Campaigns** (base against branch): `comparer` 0 violation, identical counts (330,096 hash-consistent and 659,742 transitive
checks); `canon`, `s3` and `inventory` identical (76 rules, same order); `terminate` 0 anomaly, a few more applications of the
binary rules (`AdditionOfEqualsElements` 147 → 151); `effects` identical summary (values, exceptions and evaluation logs);
`diff`: no `VALUE`, no exception added or removed, one `float` seed (1835) moves from `rounding` to `extreme`: its F
`z * (1 + …)` gives `-Infinity` where the source gives `NaN` for `z = -Infinity` (`3z - z * (2 + …)`), the reassociation latitude
of S3 the next call of `master` already took.

**Numeric types** (`ExpressionSimplifierBinaryFactoringFinalizationTests.NumericTypes_FinishExactly_AndKeepTheirExceptions`):
`int`, `long`, `uint`, `ulong` merge `x/3 + x/3` exactly (modular arithmetic) and keep `x/w + x/w` (pinned: it may throw);
`int.MinValue / -1` is pinned and keeps its `OverflowException`; `short`, `decimal` and `int?` chains keep their historical
result; `float` and `double` merge exactly (a doubling) and reassociate within S3. `NaN`, infinite and negative zero coefficients
are not finished: `Infinity * y + Infinity * (z / w)` keeps its historical form, whose factoring by the next call
(`Infinity * (y + (z / w))`, `Infinity` instead of `NaN` for `y = 1`, `z / w = 0`) stays the next call's IEEE latitude, as the
global factoring refuses such coefficients (§13.12).

### 23.6 Complexity

**The historical points** (`run-audit.ps1 -Campaigns complexity -Unlimited`, the 35 families of the script at n = 4 to 20, a family
stopped after 10 s): 304 points on both sides, all with identical transformation visits, rule applications, comparer
simplifications and depths, user calls, re-entries and output sizes (only the number of timing runs differs, on three points).
None of those families holds a refused chain whose last pair or group a binary rule factors.

**The mission B families** (`profile`, limits lifted, one process per point, five minutes at most; counters exact, times
indicative). Transformation / structural visits, base → branch, and the base's first plus second call:

| Family | n | Transformation visits | Structural visits | Base, two calls (transf. / struct.) | Allocated | Fixed point in one call |
|---|---:|---:|---:|---:|---:|---|
| `bfquot` (identical quotient factors) | 4 / 16 | 113 → 152 / 1,677 → 1,926 | 614 → 935 / 13,230 → 15,261 | 191 / 862; 2,025 / 15,254 | 65 → 91 KB / 1.10 → 1.25 MB | no → **yes** |
| | 64 / 128 | identical | +358 / +422 | | identical | no → no (over the bounds) |
| `bfquotcoef` (different quotients, one coefficient) | 4 / 16 | 86 → 124 / 2,564 → 3,028 | 429 → 780 / 20,295 → 24,044 | 154 / 715; 3,142 / 23,923 | 50 → 75 KB / 1.46 → 1.65 MB | no → **yes** |
| | 64 / 128 | identical | +334 / +398 | | identical | no → no |
| `bfsum` (identical sum factors) and `bfdag` (one shared sum) | 4 / 16 | 113 → 152 / 1,677 → 1,926 | 753 → 1,109 / 14,527 → 16,701 | 194 / 1,127; 2,028 / 16,893 | 110 → 148 KB / 1.53 → 1.73 MB | no → **yes** |
| | 64 (128 `bfsum`) | identical | +358 (+422) | | identical | no → no |
| `bfsumcoef` (different sums, one coefficient) | 4 / 16 | 84 → 117 / 2,018 → 2,363 | 539 → 909 / 22,525 → 26,563 | 147 / 904; 2,477 / 26,742 | 80 → 119 KB / 2.26 → 2.62 MB | no → no (one call fewer, 23.10) |
| `bfgroup` (a group of identical quotients) | 4 / 16 / 64 | 55 → 73 / 583 → 649 / 8,455 → 8,713 | 291 → 398 / 3,869 → 4,096 / 82,251 → 82,958 | 102 / 358; 774 / 4,044; 9,222 / 82,858 | +7 to +16 % | no → **yes** (every size) |
| `bfalt`, `bfnone`, `bfcalls` (untargeted) | 4 to 128 | identical | +16 to +138 (`bfnone` 64: 23,258,997 → 23,259,087) | | identical (`bfcalls` +1 KB) | yes → yes |
| `m4suffix`, `m4none`, `refusedfac`, `refusednone` (§21, §22) | 4 to 64 | identical | +0 to +85 | | identical | yes → yes |

Reading: an untargeted refused chain pays the pre-test only, a few structural visits per boundary (one per spine node and at most
32 per compared factor), with identical transformation visits, comparer simplifications and allocations. A targeted chain pays,
in its one call, about the work of the next call it replaces: its transformation visits stay below the base's two calls
(`bfquot` 16: 1,926 against 2,025) and its structural visits around them (`bfquot` 16: 15,261 against 15,254, `bfquotcoef` 4:
780 against 715). Beyond the bounds of 23.4 (n = 64 for the families whose prefix holds more than 256 nodes), nothing is finished
and the cost is the base's plus the pre-test. No search of pairs is made: the pre-test is linear in the spine.

### 23.7 Performance

`tests/ExpressionTracingBench/run-campaign.ps1`, baseline `7664b9ca`, A/A copy of the base binaries, one process per scenario and
variant, rotating order, machine idle; 4 rounds on 34 scenarios, then 7 rounds on the 12 scenarios outside the A/A band or
targeted. New scenarios: `nested3633`, `bfgroup8`, `bfsum16` (each with its `x2` variant, `Simplify(Simplify(source))`),
`bfnone16`, `bfcalls8`.

| Scenario | Base (one call) | A/A | Branch | Allocated base → branch |
|---|---:|---:|---:|---:|
| `ext-root`, `scalar`, `binary`, `lambda`, `leftsum20`, `p9family16`, `dag10`, `calls8`, `callsum16`, `negsum16`, `subcall`, `prod2x`, `refused16`, `refusednone16`, `mixsign16`, `coef2`, `cmp-pos`, `hash`, `m4suffix16`, `m4none16`, `bfnone16`, `bfcalls8` (4 rounds) | | | inside the A/A band (−1.6 % to +1.6 %) | identical, or +0.05 % (`m4none16`, `bfnone16`) and +1.1 % (`bfcalls8`): the pre-test |
| `refusedcall` (7 rounds) | 59,261 ns | +6.1 % | 0.0 % | 55,780 → 56,012 B |
| `m4calls8` (7 rounds) | 61,696 ns | +1.0 % | +3.1 % | 53,020 → 53,548 B |
| `negconst8` (7 rounds) | 167,099 ns | +0.6 % | −13.8 % | identical (163,829 B); also −10.3 % on 4 rounds, not explained (an untargeted scenario) |
| `nested1179` (7 rounds) | 102,309 ns | +0.5 % | +2.6 % | 66,479 → 66,767 B |
| `bfgroup8` (7 rounds) | 107,574 ns | +1.3 % | **+16.0 %** | 91,473 → 101,121 B |
| `bfsum16` (7 rounds) | 1,474,086 ns | −0.4 % | **+12.9 %** | 1,566,014 → 1,769,489 B |
| `nested3633` (7 rounds) | 419,144 ns | −37.1 % | +6.3 % | 169,718 → 218,322 B; too noisy to conclude (+13.2 % on 4 rounds) |

**Cost of the fixed point** (base: two calls, `x2`; branch: one call):

| Scenario | Base, two calls | Branch, one call | Allocated |
|---|---:|---:|---:|
| `nested1179` | 138,966 ns | 104,992 ns (−24 %) | 93,557 → 66,767 B |
| `bfgroup8` | 131,132 ns | 124,830 ns (−5 %) | 102,585 → 101,121 B |
| `bfsum16` | 1,696,617 ns | 1,664,023 ns (−2 %) | 1,840,153 → 1,769,489 B |
| `m4suffix16` (4 rounds) | 893,724 ns | 871,398 ns (−2.5 %) | 1,008,536 → 976,920 B |
| `nested3633` | 420,350 ns (A/A +8.7 %) | 445,691 ns | 250,490 → 218,322 B; within the noise of this scenario (−24 % on 4 rounds) |

Reading: untargeted scenarios stay inside the A/A band with identical or nearly identical allocations (the pre-test allocates its
walk stack only when a spine is searched). A refused chain whose pair or group is finished pays, in its one call, the work of the
next call (+13 to +16 % for one call) and reaches the fixed point 2 to 24 % faster than the base's two calls, with fewer
allocations. The `nested3633` scenario (a quotient of `1E+300` and a power) varies by tens of percent between runs on the same
binaries and gives no conclusion; its counters (23.6 method, `profile`) are the reliable measure.

### 23.8 Suites

Unit 15,174 passed (1 skipped), Security 481 (3 skipped), Functional 383, in Release and in Debug, on Windows; CI runs Windows
and Ubuntu. New classes: `ExpressionSimplifierBinaryFactoringFinalizationTests` (Unit, `S5-Audit`: the five reproducers and their
reduced forms, the four elementary families, associations and bound parameters, a shared factor, nine numeric types,
`int.MinValue / -1`, floating-point specials, observable calls under five policies, the derived simplifier and the switches, the
comparer and diff#3627) and `ExpressionSimplifierBinaryFinishingResourceTests` (Security: hostile extension nodes, impersonating
methods and operators never read by the pre-test nor rebuilt, counted work refused just above each limit, state restored through
refusals and nested operations, explosive DAGs, a 256 KiB stack, isolation between threads). The tests of C3c, M1, M2, M3 and M4
are unchanged and pass; the first version broke two of them (M4's `FloatingPointTypes_FactorAsTheNextCall`, an infinite
coefficient factored by the binary rule, and `SuffixSearch_NeverReadsHostileNodes`, an impersonating method rebuilt), which led to
the special-coefficient and runtime-provenance gates of 23.4, and a hang of `ExplosiveDag_IsRefusedAfterLinearWork`, which led to
the prefix bound.

### 23.9 Sign normalizations replayed

The variants of §20.3 were rebuilt from their description in a separate worktree (`S5_SIGN_VARIANT` = `V1b`, `V1bC1`, `V1`, `C2`;
the normalization in `CanonicalizeAdditiveTerms` before the negated-sum test, C1 and C2 in `BuildNegation`) behind environment
switches that never reached the branch, with the final code of the branch, the binary finishing off (`master`) and on (the branch), on the corpus of §22
(70,570 cases). With the finishing off the replay reproduces §22.9 (V1b 92 first passes changed and nested#3674; V1b + C1 207
instead of 211, the same two residues; V1 1,573, three cases with the gen#2611 cycle; C2 1,738).

| Variant | New multi-pass cases, finishing off (free / bound) | Finishing on, against the branch (free / bound) | Which (finishing on) |
|---|---:|---:|---|
| V1b | 1 / 1 | **0 / 0** | — |
| V1b + C1 | 2 / 2 | **0 / 0** | — |
| V1 | 3 / 3 (one cycle) | 1 / 1 (one cycle free) | gen#2611 (cycle, free-parameter tie) / gen#699 |
| C2 | 8 / 7 (two cycles) | 3 / 2 (two cycles free) | gen#2611 and gen#3759 (cycles), gen#3391 / gen#699, gen#3391 |

**V1b + C1 is stable on this branch** (no new multi-pass first result, free or bound): its residues nested#3674 and nested#3002
were the binary pairs this mission finishes. The normalization is not part of this pull request; it can be proposed on its own
once this one is merged, with the full campaigns (values, effects, comparer) the replay did not run. *Measured in §25: stable, but the structure then depends on the association of the source (V1b does not commute with the inversion of a group); rejected.*

### 23.10 Residual limits

- **Factors found by the comparer only.** A pair whose shared factor is equal only after the comparer's simplification (raw
  different) is left to the next call, as before.
- **Large or shared candidates and prefixes.** A candidate or a prefix of more than 256 nodes, or a factor of more than 32 nodes
  that is not the same instance, is not finished: long refused chains keep the historical result, and take a second call as on
  `master`.
- **One node per round, two rounds.** Each round finishes the deepest candidate. `bfsumcoef` (different sums with one common
  coefficient) goes from three calls to two: the finished first call gives `2 * ((x1 + z) + (… + (x7 + z)))`, whose coefficient,
  a nested sum built by the successive factorings, is canonicalized by the second call (the seven `z` merged into `7 * z`): a
  node inside a product, which is not the boundary of the refused chain.
- **Comparer simplifications** are not finished (23.3).
- **Special coefficients** (`NaN`, infinities, negative zero) and **opaque factors** are never finished.
- **Pre-existing, fixed by §24.** A term that is a multiplicative DAG whose paths multiply made the boundary tests of M1/M4 walk it
  (independently of mission B: `ExpressionSimplifierBinaryFinishingResourceTests.ExplosiveDags_AreTestedAfterBoundedWork` uses
  distinct large products instead).
- Free-parameter ties of the canonical order (L-3) are unchanged.

## 24. Multiplicative DAG resource bounds

Mission of 2026-11-26, base `01f7a453` (PR #725). The question: can a compact multiplicative DAG — a product node shared by its
own operands, `s = x * y`, then `s = s * s` repeated n times — make the simplifier walk or materialize an exponential number of
occurrences before it refuses a transformation or applies a resource limit?

### 24.1 Counts

| Quantity | `s = s * s`, n squarings | Meaning |
|---|---|---|
| Distinct nodes | n + 3 (n + 1 products, `x`, `y`) | the objects in memory, what `ExpressionShapeValidator` measures exactly |
| Paths from the root / occurrences | 2^(n+2) - 1 (2^(n+1) - 1 products, 2^(n+1) leaves) | the unfolded tree; `MaxNodes` limits this logical count |
| Factors materialized by a full collection | 2^(n+1) | what `CollectMultiplicativeFactors` appends for the root |
| Visits consumed | per occurrence for every walk that follows the occurrences | what the visit budgets count |

The transformation itself visits every occurrence: `PrepareExpression` has no memo by reference (a shared node is evaluated once
per occurrence by a compiled tree, and the engine never merges evaluations, §8 of the brief), and every binary node is rebuilt,
so **a prepared operand or a rule result is a tree** whose leaves only are shared. The default limits refuse the DAG at input
(`MaxNodes` = 50,000 logical nodes: `ResourceLimit:Nodes` from n = 14, in about 30 ms, without unfolding).

### 24.2 Map of the multiplicative walks (phase A)

Measured with `dagprobe` (one process per point, watchdog `--timeout`/`--memory` and an external kill, `run-dagprobe.ps1`), on
the families `mdag`, `mdagtree`, `mdagq`, `mdagm4`, `mdag2`, `mdagmix`, `mdagnone`, `mdagopaque`, `mdagieee`, `mdagnan`,
`mdaglong`, `mdagcustom` (variants A to H of the brief, `tests/ExpressionSimplifierAudit/Corpus.cs`).

| Walk | Traversal | Budget | Sharing on `master` | Input it receives | Risk on `master` |
|---|---|---|---|---|---|
| `IsFactorableProduct` (via `IsFactorableTerm`, `IsFactorableChain`, `IsFactorableSuffixNode`/`Operand`) | iterative, occurrences | one structural visit per product occurrence | none | raw terms (admission) and boundary results | **exponential in distinct nodes**: a term holding the DAG is walked once per occurrence before any refusal; bounded only by the structural budget, never ending without limits on a boundary result (`FinishRefusedChain`, §23.10 "pre-existing") |
| `IsFactorableChain` | iterative, crossed additive nodes | one per crossed node | revisits counted, refusal beyond `max(16, distinct)` | raw chains, results | linear for additive sharing, but its terms go to `IsFactorableProduct` |
| `CollectMultiplicativeFactors` (`CanonicalizeMultiplicativeExpression`, `BuildFactoredProduct`, `NormalizeProductFactors`, `TryBuildFactoredTerm`, `AdditiveTermAnalysis.Decompose` → `FactoringMonomial.Create`/`FromAnalysis`, `MergeIdenticalMonomials`, `FactorCommonFactors`, `HasFactoringCandidate`) | recursive, occurrences; appends one entry per leaf occurrence | stack only | none | prepared operands and rule results (trees); a boundary result once `IsFactorableChain` admits it | uncounted work, proportional to the tree the transformation already paid, except on a result admitted with a shared product (then 2^(n+1) entries) |
| `BuildCanonicalProduct`, keys, `MergeIdenticalMonomials`, `FactorCommonFactors` | over the collected factors | structural (sorted keys, comparisons) | key table by reference | the collected list | linear-logarithmic in the list |
| `FinishRefusedChain`, `FinishRefusedSuffix`, `FinishRefusedBinaryPair` | spine, then the walks above | structural | through `IsFactorableChain` | the level result | the product walk above |
| Transformation (`PrepareExpression`), effect gate | recursive, occurrences | one transformation visit per occurrence | none, by design | the input | linear in occurrences (6.5 transformation visits per occurrence on `mdag`, identical to its tree copy) |
| `ExpressionShapeValidator` | distinct items, exact | — | memo by reference | the input | linear in distinct nodes |

Measured on `master` (limits lifted): `mdag`, `mdagq`, `mdag2`, `mdagnone`, `mdagopaque` and `mdagcustom` cost a constant number of
transformation and structural visits per occurrence (5.5 to 6.5), identical for a DAG and its tree copy; `mdagm4` and `mdag2` pay
0.5 structural visit per occurrence more (the admission walk of the product term); `mdagmix` (additive and multiplicative sharing)
stays linear in its occurrences (19 million at n = 14: 57 s, the external kill stopped n = 16). No family is super-linear in its
occurrences **because of the sharing**. `mdaglong` (`long`: no power rule, the result keeps 2^(n+1) factors) costs
quadratically more transformation visits and about L^3.3 structural visits — **identical for its tree copy** `mdaglongtree`: the
comparer probes of the multiplication rules (4,294 comparer simplifications, depth ≤ 3, for 255 occurrences) on balanced
integral products, a pre-existing cost of the probes, bounded by the budgets (refused by `StructuralWork` at n = 8 under the default
limits) and outside this mission (24.8).

The exponential walk is therefore the factorable product test: on the raw admission of a sum holding a shared product (variants
B to E) it walks every occurrence before the transformation starts, and on a boundary result holding one it walks, then collects,
every occurrence with no bound but the budgets.

### 24.3 Strategies compared (phase B)

| Strategy | Effect | Cost | Verdict |
|---|---|---|---|
| **A** — anticipated refusal by revisits of `Multiply` nodes | the product test decides over distinct nodes; a product whose revisits exceed its distinct nodes is refused, as `IsFactorableChain` refuses a shared sub-chain | one table allocated only past 64 product occurrences | **kept**, with the exact decision below the threshold |
| **B** — local budget of materialized factors | bounds `CollectMultiplicativeFactors` | a new limit, a new refusal kind | kept in its simplest form: one structural visit per expanded product (the existing budget, no new limit) |
| **C** — compact analysis with multiplicities | factoring without unfolding | multiplicity overflow, factor order, pinned factors, floating-point latitude | rejected: no proof of the invariants of §13.5 for multiplicities, and no gain once the transformation unfolds the term anyway |
| **D** — controlled resource exception | refuses the operation | turns into failures inputs `master` simplifies | rejected as a mechanism; it is what the existing budgets already do |

**Refusal is not abandonment** (§7 of the brief). The refused product only leaves the factorable family: the chain is then
simplified level by level, where each product is transformed occurrence by occurrence under the transformation budget, and where
`CollectMultiplicativeFactors` only ever sees prepared trees. Every caller of `CollectMultiplicativeFactors` needs the complete
list of the occurrences of the factors (a shared factor is a factor once per occurrence), so its behavior is unchanged: it is
counted, not truncated, and no product is kept opaque.

### 24.4 Mechanism and proof obligations

- **`IsFactorableProduct`** walks the occurrences as before up to `PlainProductVisits` = 64 product occurrences (an ordinary term
  allocates nothing more), then hands the term to `IsFactorableSharedProduct`: one iterative post-order walk over the distinct
  product nodes, one structural visit each, memoizing per node its number of calls (saturated at 2) and of product occurrences
  (saturated at `long.MaxValue`).
- **Same decision as the walk of the occurrences** for every term of at most 64 product occurrences and for every tree: every
  condition is a property of one node (its shape — type tests first, ETC R4 —, its operator, its type, the factor test of a leaf,
  whose call check reads the provenance first, S5 A-10), except the number of calls, which is the sum over the occurrences: a
  node adds the calls of its subtree once per occurrence, so no occurrence is dropped from the count. The order of the refusals
  changes, not their set.
- **New refusal**: a term of more than 64 product occurrences whose revisits (occurrences − distinct product nodes) exceed
  `max(SharedRevisitAllowance = 16, distinct product nodes)` — the rule `IsFactorableChain` applies to shared sub-chains. A tree
  has no revisit and is never refused by it. Since occurrences = distinct + revisits, a term of more than 64 occurrences with at most 16 distinct product nodes has more than 48 revisits: past the plain walk the floor of 16 never binds, and the effective rule is *revisits ≤ distinct product nodes* (occurrences ≤ 2 × distinct). The threshold is a decision boundary, not only an optimization: `s = x * y` squared five times (6 distinct, 63 occurrences, 57 revisits) is admitted, so is its product by one parameter (7, 64), and its product by two parameters (8, 65) is refused; `master` admitted all three. The refusal never evaluates anything and never assumes a shared node is evaluated
  once: it only declines the global factoring, whose work would multiply.
- **`CollectMultiplicativeFactors`** consumes one structural visit per expanded ordinary product: the list it builds is bounded
  by the structural budget of the operation and visible in the minimal budgets.
- **Switch**: `ExpressionSimplifier.MultiplicativeDagGuardDisabled` (thread-static, audits and tests) restores both behaviors of
  `master` `01f7a453`; the `reference` campaign uses it.
- **Statistics** (`FlattenAdmissionStatistics`): `ProductOccurrences`, `SharedProductTests`, `SharedProductNodes`,
  `CollectedProducts`.

Guarantees: the factorable test of a term costs at most 64 + (distinct product nodes) structural visits, so `IsFactorableChain`,
the suffix search and the boundary finishing are linear in the distinct nodes of what they test, with or without budgets; the
global factoring never collects the factors of a product whose occurrences multiply; every other collection is counted.

### 24.5 Validation

**Probes** (`run-dagprobe.ps1`, base `01f7a453` worktree against the branch, the same harness, one process per point; times
indicative, counters exact). Outcomes and results are identical on every point; the visits are those of the unlimited run.

| Family | n | Default limits | Node limit lifted (budgets kept), base → branch | Transformation visits | Structural visits | Result |
|---|---:|---|---|---:|---:|---|
| `mdag` (A) | 4 / 8 / 12 | ok | ok | identical (395 / 6,635 / 106,475) | identical | identical (5 nodes) |
| | 16 / 20 | `Nodes` (≈ 30 ms) | `Work`, 978 → 896 ms / 999 → 1,105 ms | identical | identical | — |
| `mdagq` (B), `mdagnone` (F) | 4 to 20 | ok to 12, `Nodes` beyond | `Work` from 16, ≈ 0.9 s on both | identical | identical (± 1) | identical |
| `mdagm4` (C) | 4 / 8 / 12 / 16 | ok, `Nodes` from 14 | `Work` from 16: 995 → 904 ms; 20: 1,113 → 888 ms | +0 / +1 / +1 / +1 | 556 → 559 / 6,316 → 5,869 / 98,476 → 90,353 / 1,573,036 → 1,442,037 (−8 %) | identical |
| `mdag2` (D) | 4 / 8 / 12 / 16 | ok, `Nodes` from 14 | `Work` from 16: 975 → 914 ms; 20: 1,192 → 910 ms | +0 / +9 / +9 / +9 | 916 → 919 / 12,436 → 11,368 / 196,756 → 180,332 / 3,145,876 → 2,883,696 (−8 %) | identical |
| `mdagopaque` (G), `mdagnan`, `mdagieee` (H), `mdagcustom` (G) | 4 to 16 | ok, `Nodes` from 14 | identical outcomes (`Work` or ok) | identical | identical | identical |
| `mdaglong` (`long`) | 4 / 5 / 6 / 7 | ok | ok | identical | 1,497 → 2,155 / 13,744 → 18,962 / 144,027 → 186,333 / 1,471,945 → 1,814,859 (+23 to +44 %) | identical |
| `Lmullong` (`x * y * …`, `long`) | 4 / 7 | ok | ok | identical | 26 → 30 / 127 → 172 | identical |

Reading: the families whose sum holds the shared product (C, D) no longer walk its occurrences at the admission (−8 % structural
visits, a few transformation visits more for D: the levels instead of one global factoring, with the same result). The integral
products pay one structural visit per expanded product in the factor collection: their minimal structural budget grows, by a
constant factor of the collection work that was already done (no new refusal on any measured point, `mdaglong` 8 was already
refused by `StructuralWork` on `master`). The families where the power rule collapses the product (A, B, F, G, H) are unchanged.

**Reference campaign** (`reference`, switch `MultiplicativeDagGuardDisabled`, one process, the corpora of `converge`,
`terminate`, `diff` and `effects` plus 151 DAG cases of the families above, shared and copied, at the sizes the default limits
accept): 139,106 + 151 cases (*144,955 + 151: the sum of the four corpora, recounted in §25.1*), **all unchanged**, no exception changed (2 cases throw on both sides), no anomaly.

**S5 campaigns** (`run-audit.ps1`, `terminate`, `inventory`, `converge`, `canon`, `comparer`, `diff`, `effects`, `s3`, the same
corpus on both sides): every summary identical line by line, and every record identical but for times (`converge` 70,685,
`terminate` 66,270, `diff` 4,000, `effects` 4,004 records; anomalies 0 / 0 / 53 / 19 / 0 / 1 / 1 / 1 on both sides: the
documented residues of §17–§23).

**Tests.** Security `ExpressionSimplifierMultiplicativeDagResourceTests` (12 tests): a 40-level shared product decided in fewer
than 1,000 visits; DAG and tree decided alike up to 64 product occurrences for ordinary terms, shared calls (counted per
occurrence), `NaN`, conversions and custom operators, refused beyond; a moderately shared large product keeps its decision; the
boundary finishing of results holding the product in M1, M4 and mission B positions linear; public entry points refused by
`Nodes`, then by `Work` or `StructuralWork` with the node limit lifted, state restored; the factor collection refused just below its
structural count; hostile extension nodes, impersonating methods and operators never read; a 400-level product on a 256 KiB stack;
isolation through refusals, nested operations and threads; past the plain walk (each case checked to reach the test over distinct nodes through `SharedProductTests`), one call in 70 factors admitted, a shared sub-product holding a call (two occurrences) and two distinct calls refused, as by the walk of the occurrences; the 63 / 64 / 65 occurrence boundary; revisits equal to the distinct products, one below and one above (43 distinct, 86 / 85 / 87 occurrences) and a 70-factor tree. Two mutations (calls of a shared operand not propagated; `<=` turned into `<` in the allowance) each fail one of these tests. The walks are run under a 5,000,000-visit safety net on background
threads, so a regression fails in seconds instead of blocking the job: on `master`, 5 of them fail (structural budget exhausted).
Unit `ExpressionSimplifierMultiplicativeDagTests` (3 tests): six families (product, refused sum, M4 suffix, two products, binary
pair, no common factor) give their tree copy's result under three policies up to 4 levels, with the source values; from 5 to 8
levels (refused by the factorable family) the values, the second pass and the tree copy's result are kept; `int` and `long` shared
products give their tree copy's result and wrap like the source.

### 24.6 Complexity

The 304 historical points (`run-audit.ps1 -Campaigns complexity -Unlimited -StopAfterSeconds 10`, the 35 families of the script,
n = 4 to 20): 304 points on both sides, **identical** transformation visits, rule applications, depths, comparer simplifications
and their depths, user and opaque calls, re-entries, input and output sizes, results and outcomes under the default limits. The
structural visits of the collection are not part of those counters; they show in the probes above (24.5).

### 24.7 Performance and suites

`tests/ExpressionTracingBench/run-campaign.ps1`, baseline `01f7a453` (worktree), A/A copy of the base binaries, one process per
scenario and variant, rotating order, 5 rounds, machine idle. New scenarios: `prodsum16` (16 ordinary product terms: the plain walk
only), `mdag2x3` (a shared product within the allowance), `mdag2x7` (beyond it: refused by the factorable family), `mdag2x7tree`
(its tree copy: 255 product occurrences decided over distinct nodes, no revisit) and `lmullong32` (32 `long` factors: the counted
collection).

| Scenario | Base (one call) | A/A | Branch | Allocated base → branch |
|---|---:|---:|---:|---:|
| `ext-root`, `scalar`, `binary`, `leftsum20`, `p9family16`, `dag10`, `negmul8`, `prod2x`, `refused16`, `m4suffix16`, `bfsum16`, `nested1179`, `cmp-pos`, `hash` | | −3.6 % to +6.3 % | −2.6 % to +1.9 % | identical (± 1 B) |
| `prodsum16` | 88,682 ns | +0.9 % | +2.3 % | identical (121,609 B) |
| `mdag2x3` | 109,506 ns | 0.0 % | −1.5 % | identical (102,671 B) |
| `mdag2x7` | 1,652,939 ns | −1.2 % | −2.0 % | 1,531,782 → 1,527,337 B |
| `mdag2x7tree` | 1,614,715 ns | +1.5 % | +3.3 % | 1,531,783 → 1,590,025 B (+3.8 %: the memo table of 255 product nodes, twice) |
| `lmullong32` | 4,352,940 ns | −1.7 % | +0.2 % | identical |

Reading: ordinary products and legitimate small DAGs pay nothing measurable (the plain walk allocates nothing, the structural
visit of the collection is one counter increment); a large product tree pays one dictionary per product term tested past 64
occurrences.

**Suites**, Debug and Release on Windows: Unit 15,177 passed (1 skipped), Security 490 (3 skipped), Functional 383; CI runs
Windows and Ubuntu, the ETC coverage and R4 jobs. The tests of C3c, M1–M4 and mission B are unchanged and pass.

### 24.8 Residual limits

- **The transformation follows the occurrences.** With the node limit lifted, a shared input costs its unfolded size in
  transformation visits (linear in occurrences, exponential in distinct nodes) and a result that keeps its factors (an integral
  product, a custom operator) is materialized as its unfolded tree (`mdagcustom` 14: 32,769 distinct output nodes). The default
  `MaxNodes` refuses such inputs at once; a memo of transformations by reference would be a separate architecture change.
- **Comparer probes on balanced integral products** (`mdaglong`, identical for its tree copy): about L^3.3 structural visits,
  bounded by the budgets; a probe question of the S5 audit, not a sharing one.
- **DAG and tree copy may differ** above the allowance: the DAG is simplified level by level where the tree copy is factored
  globally. On the families of this mission both give the same tree (24.5).
- **Without any limit**, nothing bounds the transformation of a huge input; only the walks that decide a refusal are now
  linear in the distinct nodes.


## 25. Partial sign normalization V1b + C1 (audit, no production change)

Mission of 2026-11-27, base `master` `f6ecb2a5` (PR #726). The goal was to ship V1b + C1, the variant §23.9 found stable. It
was implemented and measured; it preserves convergence on the corpus, but it breaks the independence of the canonical form from
the association of the source. **The production change is rejected**; the engine of this branch is `master`. The implementation
and every variant below live in an audit checkout only (`audit/sign-variants`, not pushed), behind thread-static switches read
by the harness (`S5_SIGN_VARIANT`).

### 25.1 Baseline

Measured in a detached worktree of `f6ecb2a5`, with the harness of §24 (S5 campaigns 4,000 seeds and 4,000 nested compositions):
anomalies `terminate` 0, `inventory` 0, `converge` 53, `canon` 19, `comparer` 0, `diff` 1, `effects` 1, `s3` 1; stability 70,685
cases, `fixed@2` 188, `fixed@3` 4, `fixed@5` 1, 51 cycles free, 0 bound; the 304 complexity points of §24.6 with every counter
identical to #726 (only the number of timed runs of three slow points differs); the 37 DAG probes common with #726 identical
(outcomes, visits, sizes). The `reference` campaign covers 144,955 cases plus the 151 DAG cases (converge 70,685, terminate 66,270,
diff 4,000, effects 4,000), all unchanged under `MultiplicativeDagGuardDisabled`; §24.5 printed 139,106 for the same corpora,
a miscount of that section (the corpora are those of the campaigns, whose sizes it also prints).

### 25.2 The implementation measured

- **Recognition** (`TryNegateProductCoefficient`): a `BinaryExpression` of node type `Multiply` (never `MultiplyChecked`), no
  extension operand (type tests first, before `IsOrdinaryBinaryArithmetic` reads the left operand's type through `IsLifted`),
  ordinary arithmetic (no custom, impersonated or lifted operator, provenance first), a direct `ConstantExpression` operand (left
  first) of the product's type whose value is `short`, `int`, `long`, `float` or `double`, finite, strictly negative, not
  `-1` and not the minimal integer; the coefficient is negated by `TryNegateConstant` and only it is replaced
  (`Expression.Multiply`, the other operand kept, same side). Refused: unsigned, `decimal`, nullable, enumerations, boxed values,
  zeros of both signs, infinities, NaN, `-1` (a canonical product never keeps it; `1 * t` would not be canonical).
- **V1b** in `CanonicalizeAdditiveTerms`, after `SplitPinnedTerms`, the constant aggregation, `MergeIdenticalMonomials`,
  `FactorCommonFactors` and `NegateSubtractedConstant`, before `IsNegatedSum`, the keys and the sort; pinned terms are never
  touched, `BuildAdditiveExpression` is unchanged, the keys are computed for the rebuilt product.
- **C1** as a third case of `TryFoldNegation`, so `BuildNegation` and the finalization of an ordinary `Negate` share it.
- **Safety (argued, not tested further once the change was rejected)**: the negation and the product by a constant evaluate nothing but the other
  operand, once, after the constant as before; neither unchecked integer nor IEEE operators throw; `-(c * t)` and `(-c) * t` are the
  same ring element on signed integers and the same bits on every non-NaN floating-point product. C1 may therefore run outside the
  effect gate. None of these properties is in question below: every variant is exact.

### 25.3 Convergence (corpus of §24, against the baseline)

| Variant | First passes changed | New multi-pass free / bound | New cycles | Values, exceptions, effects |
|---|---:|---:|---:|---|
| V1b | 91 | 0 / 0 | 0 | identical classes (`diff`, `effects` anomalies unchanged) |
| C1 alone | 135 | 18 / 18 | 0 | identical |
| **V1b + C1** | **209** | **0 / 0** | **0** | identical |
| V1 (V1b and its converse) | 1,571 | 1 / 1 | 1 free (gen#2611) | identical |
| V1 + C1 | 1,679 | 1 / 1 | 1 free | identical |
| V1 + C2 | 1,770 | 5 / 4 (2 removed) | 2 free | identical |
| C2 alone | 472 | 103 / 104 | 1 | identical |
| dual (sign carried by the coefficient) | 339 | 2 / 2 | 0 | identical |
| dual + C2 | 736 | 3 / 2 (2 removed) | 1 free | identical |

Every changed case of the `reference` campaign (the variant against all normalizations off) is a fixed point of the variant, or
a case that is already not a fixed point on `master` (`h ≠ f`: gen#243, nested#3713, gen#3367, nested#1485, nested#1888,
diff#3367 for V1b + C1). `comparer` stays at 0 violations and `canon` at 19 anomalies for every variant but C2 (21).
V1b + C1 reproduces §23.9: it is stable.

### 25.4 The canonicity regression

`(a - ((b / e) - (c * -6.5))) + d` and `((a - (b / e)) + (c * -6.5)) + d` hold the same leaves with the same net signs. `master`
gives `a + (d + ((0 - (b / e)) + (-6.5 * c)))` for both. Under V1b + C1 the first gives `a + (d + ((0 - (b / e)) + (0 - (6.5 *
c))))`: same value, other structure, and both results are fixed points, so no convergence campaign sees it. The same mechanism
breaks the equivalence of the grouped quotient chains (§16) with the level by level treatment: on the 3,000 seeds of
`ExpressionSimplifierGroupedQuotientChainTests`, seeds 1346, 1973 and 2385 differ under V1b (0 on `master`, 0 under C1 alone).
The grouped family falls back to `TransformGroupedLevelByLevel`, which canonicalizes the subtracted group as a level, while the
traversal with the family switched off offers the child chain to the linear family, which collects it flat.

### 25.5 Formalization

A physical term is `τ = (σ, c, f)`: an additive sign `σ ∈ {+, -}`, a direct coefficient `c` (`1` for a plain term), a factor
`f`; its value is `σ · c · f`.

- **Collection** `Γ` turns a tree into the multiset of its terms: it crosses `Add`, `Subtract` and ordinary `Negate`, and the sign
  of a term is the product of the signs above it (`CollectAdditiveTerms`).
- **Inversion** `N(σ, c, f) = (-σ, c, f)`: what the collection does to every term of a subtracted group or under a negation.
- **Reconstruction** `R`: a canonical sum of terms, a subtracted term written `0 - t` or `a - t`. For the pure reconstruction
  of signed terms (`BuildAdditiveExpression` and the right-associated rebuild of `CanonicalizeAdditiveTerms`, once the terms are
  fixed), `Γ(R(T)) = T`: an added term is collected back as itself, `0 - t` and `a - t` give back `(-, t)`. The identity does
  **not** cover the steps of a canonicalization that change the terms before the rebuild: zero removal, constant aggregation,
  `MergeIdenticalMonomials`, `FactorCommonFactors`, `NegateSubtractedConstant`, cancellation and `IsNegatedSum`, nor the rules.
  Those steps are part of `K` below; the commutation argument only assumes that they act on the collected terms whatever the
  association, which is what the flatten proofs of §3–§16 establish for `master`.
- **Normalization** `ν`, applied to the terms inside a canonicalization: `K(T) = R(ν(T))`, `ν` idempotent.

A group `G` subtracted inside a parent is collected **flat** by a family that reads the raw chain, `ν(N(G))`, and **after a
level** by the parent of a canonicalized level, `ν(N(Γ(R(ν(G))))) = ν(N(ν(G)))`. The canonical form is independent of the
association exactly when, for every term, **`ν ∘ N ∘ ν = ν ∘ N`**.

| Normalization | `ν` | `ν ∘ N ∘ ν = ν ∘ N` |
|---|---|---|
| none (`master`) | identity | yes |
| V1b | `(-, c<0) → (+, \|c\|)` | **no**: `τ = (-, c<0)`: nested `ν(N(+, \|c\|)) = (-, \|c\|)`, flat `ν(+, c) = (+, c)` |
| C1 | the same on a negated product | **no**, same counterexample on `-(c * f)` |
| C2 | `-(c * f) → (-c) * f`, any `c` | **no**: nested `(-, -c)`, flat `(+, c)` |
| V1 | `(σ, c<0) → (-σ, \|c\|)`: the coefficient is always positive | **yes**: `ν` is a function of the value class |
| V1 + C1 | V1, the lone product `-(\|c\| f)` | yes |
| V1 + C2 | V1 in sums, `-2 * f` for a lone product | yes in sums; V1 and C2 choose opposite representatives for a lone product (cycles, 25.3) |
| dual | `(-, c) → (+, -c)` whenever a coefficient exists | **yes**: the sign is in the coefficient whatever the placement |
| dual + C2 | the same on lone products | yes |

A partial normalization chooses a representative for one value class only (`{(+, |c|), (-, -|c|)}` for V1b); an inversion moves a
term to the other class, where both physical forms stay canonical, so the representative depends on how many inversions came
before the normalization. Only a normalization that is a function of the value of the term (V1, or the dual) commutes with
every inversion.

**Scope of the argument.** `ν ∘ N ∘ ν = ν ∘ N` is a local condition on one term under one inversion. It is **necessary** for a
normalization applied inside the level canonicalizations, as studied here, to keep the association independence of `master`: a
variant that fails it gives two structures for the counterexample. It is **not sufficient**, and it is not a proof of canonicity
of the simplifier: the merges, the factorings, `IsNegatedSum`, the rules and the finishing of refused chains read the physical
signs too, and a complete normalization changes what they see. 25.12 shows ten placements where the dual, which satisfies the
condition, still gives two structures through `IsNegatedSum` and the sign of a factored coefficient.

The invariants are distinct:

| Invariant | Meaning | `master` | V1b + C1 | V1, dual |
|---|---|---|---|---|
| Numeric equivalence | `S(E)` computes `E` | yes | yes | yes |
| Idempotence (`ν ∘ ν = ν`) | the normalization is a projection | — | yes | yes |
| Engine idempotence (`S(S(E)) = S(E)`) | a call reaches a fixed point | 188 residues | unchanged | +2 residues each (25.7) |
| Canonicity | one form per value class | no (the competing forms of §20.1) | no | for products with a coefficient |
| Association independence | same leaves and net signs, one form | yes (except the residues below) | **no** | yes |
| Grouped / level by level equivalence | §16.5 | yes | **no** (3 seeds) | yes for the dual; V1: 2 seeds, free-parameter ties (25.7) |

### 25.6 Measured equivariance

**Campaign `signs`** (new, `Campaigns.Signs.cs`): ten signed term sets (linear, quotient, a call, a shared product, extreme
coefficients, `int` with `-3`, `MinValue + 1` and `MinValue`); for each, 24 placements of the signs (coefficient sign, additive
sign, negation, left or right coefficient) and, for each placement, 23 trees (left, right, balanced, random orders and shapes)
that keep the net sign of every leaf; 9,660 trees, free and bound. On `master`, 23 bound placements already give two forms or more:
12 through the negated-sum residue (a chain starting with `-x` minus a group gives `-((0 - a) + …)`) and 11 through the factoring
sign of `{a, -2c, 2d, b/e}` (`2 * ((0 - c) + d)` against `-2 * (c + (0 - d))`, §21). New bound association-dependent placements:

| Variant | New | Sets that are association independent on `master` | Grouped ≠ levels | Unstable (bound) |
|---|---:|---|---:|---:|
| V1b | 43 | shared product, `sin`, `int` | 2 | 0 |
| C1 | 6 | — | 0 | 114 |
| V1b + C1 | 18 | shared product, `int` | 2 | 0 |
| V1 | 7 | none (negated-sum and factoring-sign residues only) | 0 | 0 |
| V1 + C1 | 7 | none | 0 | 0 |
| dual | 10 | none | 0 | 0 |
| dual + C2 | 6 | none | 0 | 0 |
| C2 | 17 | shared product, `sin` | 0 | 835 |

**Values.** The values of every tree are compared on three samples, the non-finite values classified before any tolerance
(two `NaN` agree, an infinity only agrees with the same infinity, finite values within the relative tolerance `1e-9` and zeros of
opposite signs are counted apart as S3 latitude, never as equal). The campaign checks this classification on reference cases
before it runs. Replayed with it on `master` and every variant: 0 value mismatch and 0 S3 latitude case everywhere, and every
other count of this section unchanged (the comparison of the first run could have accepted an infinity against a finite value;
no tree produced one).

**Characterizations** (`ExpressionSimplifierSignEquivarianceTests`, all passing on `master`), run under each variant in the
audit checkout. The 16 cases of the equivariance matrix: V1b 8 failures, V1b + C1 8, C1 2, C2 3, V1 1, V1 + C1 1, V1 + C2 1
(the expected text of the minimal reproduction, which pins the form of `master`; the structures agree), dual 0, dual + C2 0.
The 10 acceptance cases of 25.12 (free and bound parameters): dual 10, dual + C2 10, V1b 7, V1b + C1 7, C1 4, V1 7, V1 + C1 7,
V1 + C2 8, C2 7. The two mechanisms of 25.12 are therefore not specific to the dual: V1 meets them as well.

### 25.7 The residues of the complete normalizations

- **gen#2611 under V1** (free cycle of period 2, bound stable), reproduced: `Tan((0 - z) + ((0 - x) + …))` and
  `Tan((0 - x) + ((0 - z) + …))` alternate. Two mechanisms meet. The new physical forms make `master`'s binary factoring of
  `-(z * P) - z` (into `-(z * (-1 + (0 - z)))`) unavailable to the first call, and the two subtracted plain parameters left
  behind tie in the canonical order (L-3) and swap at every call.
- **gen#699 under V1** (bound `fixed@2`, free stable), reproduced: V1 equalizes `2 * x` and `0 - (2 * z)` in a sum that is the
  operand of a product; the next call factors them (`2 * (x + (0 - z))`), the §20.3 mechanism (equalized coefficients factored by
  the whole-chain family at the next call). With free parameters the tie order places them so that no call factors them.
- **V1 on the grouped corpus**: seeds 233 and 398 differ, both free-parameter ties (233 has every parameter named `p`, the texts
  are equal and the instances swap; in 398 the level by level result is itself not stable).
- **dual**: gen#3391 (a `NaN` term left to the policy-dependent `NaN` fold, §18.2, the gen#983 mechanism) and gen#643 (the
  factored coefficient `(y / y) + B` of a binary factoring is not canonicalized when `B` is a canonical sum whose terms are all
  added, the gen#1594 mechanism of §19.3).
- **C2** on lone products conflicts with V1 (gen#3759, gen#3391, nested#1470, nested#1860) and alone (103 cases): a lone
  `-2 * x` and the sums that rebuild it as `-(2 * x)` through `IsNegatedSum` choose opposite representatives.

The four residues of V1 and the dual are pre-existing mechanisms (L-3, the level and whole-chain factoring gap, the `NaN` fold,
the factored coefficient), each with a known separate fix; none is a sign equivariance failure.

### 25.8 Architectures for the next step

**A. Normalize only at definitive reconstruction boundaries.** A boundary is a result no additive canonicalization collects
again. Required invariant: no V1b output is ever inverted. Sites: the root canonicalizations of `TransformWithFlatten` (admitted
families, `TransformRefusedChainBoundary`), but not the levels of declined chains (`TransformDeclinedChainNode`), the children of a
refused root (`_withinRefusedChain`), the nodes rules rebuild inside a chain (they replace the level and are collected with it),
`TransformGroupedLevelByLevel` and spine levels, `RunPrefixLevels` (M4, mission B), nor the simplifications the comparer runs on
factors (`EqualsWithinOperation`), which see an inner sum as a root. Without ambient state the only boundary is the public entry:
a final pass over the result that collects each maximal chain, normalizes and rebuilds it. That pass re-sorts the chain and
equalizes coefficients after M1, M4 and mission B have run, so the next call factors them (§20.3): it would have to run the
finishing again, a second general pass. With ambient state (a "collected by the parent" flag beside `_withinRefusedChain`), every
site above must set or inherit it correctly, a rule-built node inherits the level it replaces, and a mistake turns into a
multi-pass case or a canonicity loss. Metadata: a normalized root is a new instance, keyed afresh; the C3a tables are unaffected.
Effects: only inert terms, as today. Budgets: the final pass costs one collection and one canonicalization per chain. Rejected:
a stateless version needs a second pass, a stateful one is the contextual guard declined for this mission.

**B. Logical signs and coefficients until the final reconstruction.** The analysis already carries signed coefficients
(`AnalyzedAdditiveTerm`, §20.2). Keeping them through the levels means a level would hand its parent logical terms instead of a
rebuilt tree, while the traversal, the rules, the comparer probes and the metadata tables all exchange trees; the reconstruction
of the parent must still choose one physical form per logical term. A choice that depends only on the logical term is V1 or the
dual (C), so B adds no new form. A choice that remembers the source placement (a provenance table) is lost between two public
calls, so `S(S(E))` would see the normalized forms and the representation must be canonical from the physical form alone, which
again is C. B is the same observable result as C at a much larger cost (a second representation through every handler); it is
not recommended.

**C. Complete normalization, equivariant by construction.** No ambient state, one site (`CanonicalizeAdditiveTerms`, after the
merges and the factoring), the recognition of 25.2. Two equivariant conventions were measured:

| | V1 (+ C1): positive coefficients, the sign in the additive sign | dual: the sign in the coefficient |
|---|---|---|
| Forms changed (first passes) | 1,571 (1,679) | 339 |
| New multi-pass free / bound | 1 / 1 (gen#2611 cycle, gen#699) | 2 / 2 (gen#3391, gen#643) |
| New cycles | 1 (free) | 0 |
| Grouped / levels (3,000 seeds) | 2, free-parameter ties | 0 |
| Characterizations (16 equivariance cases / 10 acceptance cases of 25.12) | the minimal reproduction's text only / 7 fail | all pass / 10 fail |
| Agrees with the existing conventions | no: `BuildMergedMonomial` and the folded constants of `NormalizeProductFactors` put the sign in the coefficient (`-4 * x`), which V1 then moves out | yes: the merges and the folded constants already produce it |
| Lone products | `-(2 * x)` kept (C1 removes `-(-2 * x)`) | `-(2 * x)` kept; C2 adds one cycle (gen#3759) and is not needed |

The interactions with M1, M4 and mission B are those of any change of physical form: they run after the canonicalization, on its
result, and are unchanged by the convention; the measured residues above are where they meet it. No rule needs a change (they
receive prepared operands and their results are canonicalized), the C3a metadata are keyed per instance, the effects are those of
25.2 (inert terms only, pinned terms untouched), and the recognition costs a few type tests per term (not measured for the dual; §20.5 measured V1b + C1 on the `altsign`,
`negcoef`, `negprodsum` and `sharedneg` families: identical visits, linear).

### 25.9 Recommendation

Do not ship a partial normalization (V1b, C1, C2, or a pair of them): none commutes with the inversion of a group, so each makes
the structure depend on the association. Implement **C with the dual convention** (the sign of a product with a coefficient is
carried by the coefficient; lone negated products and terms without a coefficient keep their placement; C2 not included), as its
own change, after separate prerequisites that remove its residues:

1. canonicalize the factored coefficient of a binary factoring when it holds a canonical sum (gen#643, the gen#1594 family of
   §19.3);
2. decide the place of a `NaN` term in a sum before the dual moves its coefficient (gen#3391, the §18.2 `NaN` fold).

3. make `IsNegatedSum` and the sign of a factored coefficient independent of the placement the dual chooses (the two
   mechanisms of 25.12, which give two structures on ten placements where `master` gives one).

Then measure the dual alone against that base with the campaigns of this section; the acceptance criteria are those of this
mission plus the `signs` campaign (no association-dependent placement that `master` does not have) and
`ExpressionSimplifierSignEquivarianceTests`, the ten cases of 25.12 included. A new divergence is not acceptable because its
mechanism already exists on `master` for other placements. V1 is the fallback if the dual's convention is refused for its visible forms
(`x + (-2 * y)` instead of `x + (0 - (2 * y))`); it needs the gen#2611 binary factoring and the gen#699 factoring gap handled first.

### 25.10 Tests and harness

- `ExpressionSimplifierSignEquivarianceTests` (Unit, `S5-Audit`, 39 cases, pin `master`): the value comparison (finite against
  infinity, opposite infinities, an infinity against itself, `NaN` against `NaN` and against a finite value, NaN payloads, close
  and different finite values, signed zeros as S3 latitude); the ten acceptance cases of 25.12; the minimal reproduction; the three
  grouped seeds (grouped = level by level, first and second pass); the four combinations of the signs of the coefficient and of
  the term, in refused (quotient) and admitted chains, in left, right, balanced and nested-group associations; one, two and three
  nested inversions; a group simplified alone and collected again; a shared product; extreme coefficients (`-1e300`,
  `-double.MaxValue`, `-double.Epsilon`) and the minimal values of `int`, `long` and `short` (unchecked values compared), free and
  bound parameters. They fail under V1b, V1b + C1, C1 and C2 and pass under the dual.
- Harness: the `signs` campaign; `S5_SIGN_VARIANT` (`ref`, `V1b`, `C1`, `V1bC1`, `V1`, `V1C1`, `V1C2`, `C2`, `dual`, `dualC2`),
  applied to the campaign thread inside the worker's exception handler. Absent or `ref`, it runs on any checkout; any other
  variant needs the switches it turns on, writes and reads them back, and fails the run (harness failure, exit code 3) when one is
  missing, so `master` cannot report a variant it did not run. The summaries of `signs` and `reference` print the requested and
  the effective variant with the value of every switch. The `reference` campaign compares a variant with `ref`; without a variant
  it reads `SignNormalizationDisabled` when a checkout has it. The grouped/levels comparison restores the previous value of
  `GroupedQuotientChainsDisabled` in a `finally`.
- `ExpressionSimplifierAdditiveSignTests` is unchanged: it still pins the forms of `master`.

### 25.11 Residual limits

- The competing placements of §20.1 stay (`x + (-2 * y)` and `x + (0 - (2 * y))`; `-(-2 * x)`).
- `master` itself depends on the association in two places measured by `signs`: the negated-sum form `-((0 - a) + …)` of a
  chain starting with a negation, and the sign of a factored coefficient (`2 * ((0 - c) + d)` against `-2 * (c + (0 - d))`).
- Free-parameter ties (L-3) make 50 free trees of `signs` unstable on `master` (none bound).

### 25.12 The residual placements of the dual convention (acceptance cases)

The ten bound placements of `signs` that give one structure on `master` and two under the dual. Each pair below has the same
leaves with the same net signs; they are the cases of `ExpressionSimplifierSignEquivarianceTests.DualConventionResidues_GiveOneStructure`
(sources rebuilt exactly). "Dual" lists the two structures, the first for the first source.

| Placement | Sources | `master` (both) | Dual | Mechanism |
|---|---|---|---|---|
| `{a, -b/e, -6.5c, d}` p3 | `(((-(b/e)) - (-(-6.5*c))) - (-d)) - (-a)` ; `(-(b/e)) - ((-(-6.5*c)) + ((-d) + (-a)))` | `a + (d + ((0 - (b / e)) + (-6.5 * c)))` | the same ; `-((0 - a) + ((0 - d) + ((b / e) + (6.5 * c))))` | N |
| `{a, -b/e, -6.5c, d}` p12 | `(((-(b/e)) + (c*-6.5)) - (-d)) - (-a)` ; `(-(b/e)) - ((-d) - ((c*-6.5) - (-a)))` | `a + (d + ((0 - (b / e)) + (-6.5 * c)))` | the same ; `-((0 - a) + ((0 - d) + ((b / e) + (6.5 * c))))` | N |
| `{a, -b/e, +6.5c, d}` p3 | as p3 above with `6.5` | `a + (d + ((0 - (b / e)) + (6.5 * c)))` | the same ; `-((0 - a) + ((0 - d) + ((b / e) + (-6.5 * c))))` | N |
| `{a, -b/e, +6.5c, d}` p12 | as p12 above with `6.5` | `a + (d + ((0 - (b / e)) + (6.5 * c)))` | the same ; `-((0 - a) + ((0 - d) + ((b / e) + (-6.5 * c))))` | N |
| `{a, b/e, -2c, -3d}` p3 | `(((-(d*3)) - (-a)) - (-(b/e))) - (-(-2*c))` ; `(-(d*3)) - ((-(b/e)) + ((-a) + (-(-2*c))))` | `a + ((b / e) + ((-2 * c) + (0 - (3 * d))))` | `a + ((b / e) + ((-3 * d) + (-2 * c)))` ; `-((0 - a) + ((0 - (b / e)) + ((2 * c) + (3 * d))))` | N |
| `{a, b/e, -2c, -3d}` p21 | `(((b/e) + (-(2*c))) + (d*-3)) - (-a)` ; `(-(2*c)) - (((-a) - (d*-3)) - (b/e))` | `a + ((b / e) + ((-3 * d) + (0 - (2 * c))))` | `a + ((b / e) + ((-3 * d) + (-2 * c)))` ; `-((0 - a) + ((0 - (b / e)) + ((2 * c) + (3 * d))))` | N |
| `{a, -2c, 2d, b/e}` p0 | `a + ((-2*c) - ((-2*d) - (b/e)))` ; `((a + (-2*c)) - (-2*d)) + (b/e)` | `a + ((b / e) + (-2 * (c + (0 - d))))` | `a + ((b / e) + (2 * ((0 - c) + d)))` ; `a + ((b / e) + (-2 * (c + (0 - d))))` | F |
| `{a, -2c, 2d, b/e}` p4 | `a + ((-2*c) + ((-(d*-2)) + (b/e)))` ; `((a + (-2*c)) + (-(d*-2))) + (b/e)` | `a + ((b / e) + (-2 * (c + (0 - d))))` | `a + ((b / e) + (2 * ((0 - c) + d)))` ; `a + ((b / e) + (-2 * (c + (0 - d))))` | F |
| `{a, -2c, 2d, b/e}` p21 | `(((-(2*c)) - (-(2*d))) - (-(b/e))) - (-a)` ; `(-(2*c)) - ((-(b/e)) + ((-a) + (-(2*d))))` | `a + ((b / e) + (2 * ((0 - c) + d)))` | the same ; `-((0 - a) + ((0 - (b / e)) + (2 * (c + (0 - d)))))` | N and F |
| `{a, -2c, 2d, b/e}` p23 | `a - ((-(c*-2)) - ((-(d*-2)) + (b/e)))` ; `((a - (-(c*-2))) + (-(d*-2))) + (b/e)` | `a + ((b / e) + (-2 * (c + (0 - d))))` | `a + ((b / e) + (2 * ((0 - c) + d)))` ; `a + ((b / e) + (-2 * (c + (0 - d))))` | F |

The dual structures are those of the `signs` campaign (the forms its records print for these placements); the `master`
structures are the bound results the test pins.

- **N, the negated-sum rule.** Every second source starts with a negated leaf and subtracts a group holding every other term.
  On `master` the canonicalization of that group sees only subtracted terms, `IsNegatedSum` rebuilds it as `-(…)`, and the root
  `(-q) - (-(…))` is collected flat. Under the dual a subtracted product of the group moves its sign into its coefficient, so the
  group is no longer all subtracted, it is rebuilt as a sum, and the root becomes `(-q) - (sum)`, which
  `SubstractionWithNegate` turns into `-(q + sum)`: a chain rooted at a negation, kept as it is (§17, the `-(sum)` residue).
  Whether the group is "all subtracted" is a property of the physical placement, so the decision of `IsNegatedSum` must be
  made on the logical signs before any complete normalization can keep one structure.
- **F, the sign of a factored coefficient.** `-2 * c` and `-2 * d` subtracted share the factor `2`. Traced on p0 (first
  source): on `master`, `SubstractionWithAddition` hands the pair `(0 - (-2 * d)) + (-2 * c)` to the binary rule
  `AdditionOfEqualsElements`, which factors `-2` (`-2 * ((0 - d) + c)`); under the dual the same rule receives
  `(-2 * c) + (2 * d)`, the subtracted product having moved its sign into its coefficient, and factors `2`
  (`2 * ((0 - c) + d)`). The binary rule takes the sign of the extracted coefficient from the physical form of the pair, so the
  association that builds the pair decides the structure. Traced likewise for N on p3 (second source): on `master` the group
  gives `-(d + (a + (-6.5 * c)))` and `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` collects it; under
  the dual it gives `(0 - d) + ((0 - a) + (6.5 * c))` and `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`
  builds `-((0 - d) + …)`. `master` already shows this
  mechanism on 11 other placements of the same set (25.6); the fix is a sign convention for factored coefficients that
  depends on the logical coefficients only.
- **Link with gen#643 and gen#3391.** None: gen#643 is the canonicalization of a factored coefficient sum, gen#3391 the `NaN`
  fold. These placements hold no quotient coefficient and no `NaN`.
- Both mechanisms also make V1 fail 7 of these ten cases (25.6); they are prerequisites of either complete normalization.

## 26. Consistency of the finalization and of the orientation of factorings (mission K/N/F)

Mission of 2026-11-27, base `master` `b44a1c07` (PR #727, the audit of §25), branch `fix/expression-factoring-sign-consistency`.
§25.9 lists three prerequisites of the dual convention; this mission treats the first and the third, which are three mechanisms
(K, N, F), and leaves the `NaN` fold (gen#3391, gen#983) to its own mission. The dual convention itself is not shipped: it was
replayed on the branch in an audit checkout (`E:\wt\knf-dual`, not pushed), as §25 did.

### 26.1 Baseline

Measured on a detached worktree of `b44a1c07` with the harness of §25: `terminate` 0, `inventory` 0, `converge` 53, `canon` 19,
`comparer` 0, `diff` 1, `effects` 1, `s3` 1; stability 70,685 cases, `fixed@2` 188, `fixed@3` 4, `fixed@5` 1, 51 free cycles
(44 of period 2, 7 of period 3), 0 bound; `reference` 144,955 cases plus 151 DAG cases, all unchanged; the 304 complexity points of
§25.1 with every counter identical (two more points, `k 20` and `z 20`, ran because the time-based stop of a family depends on the
load of the machine); the 43 DAG probes common with §25 identical; `signs` (4,000 seeds, 23 trees per placement, 9,660 trees)
23 bound association-dependent placements and 50 unstable free trees, 0 value mismatch. All the numbers of §25.1 are reproduced.

The historical cases: gen#643 is a fixed point of `master` (it is a residue of the dual only); gen#1594 is now a fixed point (the
`x / (--1)` path of §19.3 no longer exists); gen#3391 is stable on `master`; gen#983 needs five calls (the `NaN` fold); gen#2973,
gen#2611 and gen#699 are stable on `master`. The `bfsumcoef` family needs two calls at every size (26.2).

### 26.2 K: the factored coefficient of added terms

`BuildFactoredProduct` builds the coefficient `l op r` of a binary factoring. `CanonicalizeFactoredCoefficient` canonicalizes it
unless every term is added, it holds fewer than two constants and one operand is already a sum (§14.8, §21.3): the guard that keeps
the `dag` family linear in allocations. On the corpus the guard leaves three shapes to the next call:

| Shape | Example | First call on `master` | Second call |
|---|---|---|---|
| growing coefficient (`dagfactor`) | `a*s + b*s + c*s + d*s`, `s = u + v` shared | `(u + v) * (((a + b) + c) + d)` | `(u + v) * (a + (b + (c + d)))` |
| repeated monomial (`bfsumcoef`) | `x0/q + 2*(b + z) + 2*(c + z) + 2*(d + z)` | `… + (2 * ((b + z) + ((c + z) + (d + z))))` | `… + (2 * (b + (c + (d + (3 * z)))))` |
| quotient and canonical sum (gen#643 under the dual) | `(y/y)*w + (y + ((b*z) + (11*x)))*w` | `w * ((y / y) + (y + ((11 * x) + (b * z))))` | `w * (y + ((y / y) + …))` |

The cause is the guard alone: no sort (the three shapes), a repeated monomial (the second), no common factor and no cancellation;
the product itself is rebuilt correctly (`BuildCanonicalProduct`). gen#1594 is the same mechanism (§19.3).

**Strategies.**

| | Idea | Measured | Verdict |
|---|---|---|---|
| K1 | canonicalize the small coefficients only, with an explicit bound on the terms | corrects the three shapes up to the bound; the work per factoring is a constant | **kept, restricted (K1′)** |
| K2 | detect a pattern that needs the canonicalization (unsorted, repeated) | needs the keys of the terms, i.e. the canonicalization itself | rejected (no cheaper than K1) |
| K3 | merge two coefficients already canonical | the left coefficient is canonical only if every level was finished, which is K1; the merge still needs the monomial merging and the factoring | rejected (K1 with more code) |
| K4 | finish the coefficient once, at a natural boundary of the factored product | the boundary is the parent that does not factor again, which only a "collected by the parent" state can tell | rejected (forbidden state) |

K1 canonicalizing every small coefficient broke diff#3627: its coefficient `(z * (1 - x)) + (1 + (z * (x - 1)))` is equal to `1`;
once canonicalized, the comparer probe of the next factoring recognized it as a factor of the whole chain, and the first call
built `(-1 + z + y + y/-0) * (1 + …)`, which is not a fixed point. Canonicalizing with the common factors (it is the whole chain of
the coefficient) gave `1 + (z * ((-1 + x) + (1 + (0 - x))))`, still not a fixed point. Gating K out of the comparer simplifications
(as mission B gates its finishing) made the comparer and the public calls see different coefficients: 14 hash-consistency
violations of the `comparer` campaign. The kept variant **K1′** canonicalizes, with the common factors, a coefficient of added
terms that holds at most `FinishedCoefficientTerms` = 16 **atomic** terms: parameters, constants, and products or quotients of
them at most three levels deep (`IsAtomicCoefficientTerm`). On such terms the rules of the next call do nothing but what the
canonicalization does (order, merge identical monomials, factor common factors), so the first call builds the second call's
coefficient and no probe can see more than the next call does. A coefficient that holds a sum, a call or a negation keeps the
historical node, in the comparer as in a public call.

**Cost.** `HasFewCoefficientTerms` walks both coefficients iteratively, over a fixed stack held on the call stack (no allocation, no
recursion), and stops after `CoefficientWalkNodes` = 32 visited nodes, more than 16 terms or a term that is not atomic, whatever the
shape (26.13); each term is checked at most 7 nodes deep. The canonicalization itself is that of a level of at most 16 terms, with
the common factors only when a term is a product or a quotient (a coefficient of parameters and constants has none to find).
On a coefficient that grows by one term per level, the levels past the bound keep the historical node, so the added work is
bounded by a constant times the number of factorings (`dagfactor` 32 and 64: §26.8). The `dag` family of §14.8 is untouched past
16 terms. DAGs: the walk follows additions only, never products, and counts occurrences, so a shared coefficient term counts once
per occurrence (as the canonicalization collects it). Budgets: the canonicalization consumes them as any level does.
Idempotence: the canonical coefficient is what the next call builds, so the first call is the fixed point (`dagfactor` up to 16
terms, `bfsumcoef` at every measured size, gen#643 under the dual); a coefficient past the bound still needs the second call
(`dagfactor 24`, pinned). Factors: a sum, quotient or power factor is unchanged (the coefficient alone is canonicalized).

### 26.3 N: the orientation of a negated sum

The engine decides "the negation of a sum" at four places with four criteria: `IsNegatedSum` (every inert term physically
subtracted), `IsSubtractedCoefficient` (the same, a negative constant counting as subtracted), `FactorCommonFactors` (every residue
subtracted after extraction) and `NegateSubtractedSum` (the rebuilt structure). They agree on what they build: `-(positive sum)`.
They do not cover the negations built **around** a sum by the rules: `SubstractionWithNegate(BinaryExpression, UnaryExpression,
Expression)` turns `(-q) - s` into `-(q + s)` whatever the signs of `s`, and `x * -1`, `-1 * x`, `x / -1`, `x * (-y)`, `(-x) / y`, a
negated canonical product and a negated refused chain all go through `BuildNegation`. When an additive parent collects such a
negation it inverts the terms and the result is flat; at the root, or as an operand of a product or a call, it stayed
`-((0 - a) + …)`, while the same leaves associated otherwise gave the flat sum. That is the negated-sum residue of `master` (12 of the
23 bound placements of 25.6) and mechanism N of 25.12.

**Model.** A negated sum is canonical exactly when the canonicalization of its opposite terms would build it, i.e. when the
opposite terms are all subtracted (`IsNegatedSum`). The decision is taken on the terms an additive parent collects, so it is the
same wherever the sum comes from. **Correction** (`TryOrientNegatedSum`): the negation of an ordinary sum that holds a subtracted
term is the canonical sum of its opposite terms; `-(x + y)` and `-(1 + x)` stay (every term added: the historical negated sums are
unchanged). It runs in the finalization of an ordinary `Negate` node and at the construction sites listed above
(`BuildOrientedNegation`), which return their negation without transforming it. The first version measured also distributed a
negated sum of added terms holding a constant, and only in the finalization: `-1 * (x + 1)` gave `-(1 + x)` (built by
`MultiplicationWithZeroOrOne`, not transformed), which the next call distributed into `-1 + (0 - x)` (176 new multi-pass cases
of the `a * (b + c)` family). Both are corrected: a sum of added terms keeps its negation, and the construction sites take the
finalization's decision (the construction-site lesson of §17.2).

**Proof obligations.**

- *Stable after reconstruction and recollection.* The result is the canonical sum of the opposite terms; a parent collecting it
  inverts its terms back, which is what it collected from the negation before.
- *No competing form.* A sum holding a subtracted term is never left negated, a sum of added terms is never distributed.
- *Termination, no cycle with the rules.* The result is not transformed again at this level; the next call finds a negation that
  the method keeps or a canonical sum. `NegateWithSubstraction` (`-(a - b)` → `b - a`) and `SubstractionWithNegate` produce, through
  the finalization, the same flat sum; no rule builds the negation of a flat sum from a canonical sum, so the two forms never
  alternate (no new bound cycle, 26.6).
- *Safety.* Built-in type only, ordinary additive nodes (A-10 provenance), an operator that does not throw (never `decimal`), every
  term inert (no call, no observable read: nothing moves across an evaluation), no `NaN` term (left to the policy-dependent fold).
  `-(a + b)` and `(-a) + (-b)` are the same ring element on the integers and the same value on IEEE-754 numbers; the canonical
  `0 - t` may change the sign of a zero (S3 latitude, already taken by every canonical sum).

`IsNegatedSum` itself keeps its physical criterion. Making it read the logical sign (`σ × sign(c)`, the property of the mission)
was not needed on the `master` placements (N alone removes all 11 bound negated-sum residues) and, under the dual, the dual itself
puts the sign of a coefficient product in the coefficient before the test, so the test sees the same logical class whatever the
source placement (26.7, 0 dual residue).

### 26.4 F: the orientation of an extracted factor

Two decisions took the sign of a factor from the physical form. **F1, the numeric factor.** The binary rules recognize the common
factor of the pair they receive and keep its sign: `(-2*x) - (-2*y)` gave `-2 * ((0 - y) + x)`; the global factoring indexes the
coefficients by their magnitude but `FactoredValue` kept the common physical value when every holder had it: `-2*x + -2*y` gave
`-2 * (x + y)` while `-2*x - 2*y` gave `-(2 * (x + y))`. **F2, the factored product of a mixed sum.** A group factored on its own
and subtracted by its parent gave `0 - (2 * (c + (0 - d)))`, where the whole-chain factoring of the same leaves gives
`2 * ((0 - c) + d)` (the residues carry the signs): the factoring-sign residue of `master` (11 bound placements) and mechanism F of
25.12.

The mission separates recognition, orientation and reconstruction. Recognition is unchanged (`FactorEqualityProbe`, the
candidates and their identity by magnitude, the comparer). **Orientation** (one convention for both factorings): a numeric factor
is always factored as its magnitude (`OrientFactor`, `FactoredValue`), the signs of the holders move to their residues, and the
canonicalization of the residues decides the sign of the result: all residues subtracted gives `-(m * (positive sum))`
(`IsSubtractedCoefficient`, the global `allNegative`), otherwise `m * (mixed sum)`. A factored product of a mixed sum is always an
added term: a subtracted one is rebuilt with the opposite sum (`OrientNegativeFactoredProducts`, in the canonicalization after
the merges and `NegateSubtractedConstant`), and so is its lone negation (`TryOrientNegatedProduct`), the root taking the same
representative as a term. A subtracted product whose identical term is added in the same sum cancels it first (the pairs are
removed, exactly the cancellation of the grouping) and only the occurrences left are oriented: the first version rebuilt every
occurrence of a shared `t = 2*(x1 - x2)` in `q - t + t - t …`, the rebuilt terms no longer cancelled their partners, and the family
`knfsharedsum` gave 507 nodes and 14,765 visits at 64 occurrences (13 nodes and 417 visits on `master`); with the cancellation
first (a dictionary of the added products, `FactorEqualityComparer`, every hit confirmed structurally) it gives the canonical
11 nodes in 425 visits, and `q + t - t - t`, `q + t + t - t`, `q + t - t + t - t` give the structures of `q - t`, `q + t` and
`q` (26.13).

The convention candidate of the mission ("all negative contributions: a negative factor") was compared and rejected: a sum whose
terms are all negative is the negation of a positive sum for N, and the negative factor would then be moved out again by N
(`-2 * (x + y)` against `-(2 * (x + y))`), a pair of conventions that disagree. With the magnitude, `-(2 * (x + y))` is the single
representative of all four placements of `±2*x ± 2*y` whose terms are both negative, and `2 * ((0 - x) + y)` of all four whose terms
have opposite signs; the factor never moves back to the coefficient, so the two conventions cannot form a loop.

**Domain.** The magnitude of `CoefficientMagnitude`: negative `int`, `long`, `float` and `double`, finite, factorable (not `0`,
`±1`), not a minimal integer (whose negation is itself). `short` is deliberately outside: `CoefficientMagnitude` does not index it,
so neither factoring equalizes `2` and `-2` in that type, and both keep their sign there (no silent extension of the types);
unsigned, `decimal`, nullable, checked and custom operators keep the historical result (pinned). The orientation only negates a
factor and a residue sum, which is exact (two's complement ring, IEEE-754 sign bit): on `-ε` (the smallest subnormal) the factored
result differs from the source by the rounding of the factoring itself, as on `master`, and has exactly the bits of `master`'s
result (pinned).

**Bounded walks and order.** The recognition reads only the right spine of a product, at most 8 factors, and never a left
operand (`TryCollectCanonicalFactors`): a shared multiplicative DAG is never unfolded (§24). For a lone negation the effects are
checked right after it, before anything is collected or canonicalized (26.13). The opposite sum is collected by a counted,
iterative walk (`CollectAdditiveTermsCounted`) and canonicalized once, as a level.

### 26.5 What is common, what is not

The three mechanisms have no common cause. K is a guard on the work of a canonicalization; N and F are orientation decisions that
read the physical placement. N and F share the model of the logical sign (the term an additive parent collects) and one
reconstruction policy: a negation or a subtracted product is rebuilt as the canonical sum of the opposite terms when that changes
its orientation, and kept otherwise. The helpers read only node types and runtime reflection objects, reuse `CollectAdditiveTerms`,
`CanonicalizeAdditiveTerms`, `BuildCanonicalProduct`, `TryFoldNegation` and `CoefficientMagnitude`, and allocate nothing on the
common path (a negation of a parameter, a product without a sum factor). No second representation of the tree, no ambient state,
no second pass, no change of the C3c admission, of the thresholds of M1/M4/B or of the protections of #726.

### 26.6 The eight variants

`S5_KNF_VARIANT` (internal thread-static switches `FactoredCoefficientFinishingDisabled`, `NegatedSumOrientationDisabled`,
`FactorOrientationDisabled`; `ref` sets the three). `ref` reproduces `master` on every campaign (identical records). Corpus of §26.1;
"first passes" against `master`; multi-pass = not a fixed point after one call.

| Variant | First passes changed | New multi-pass (free) | Removed | `fixed@2` free / bound | `fixed@3` | Cycles free / bound | `signs` bound-dependent placements | `signs` unstable free trees |
|---|---:|---:|---:|---|---:|---|---:|---:|
| ref | 0 | 0 | 0 | 188 / 188 | 4 | 51 / 0 | 23 | 50 |
| K | 12 | 0 | 12 | 176 / 174 | 4 | 51 / 0 | 23 | 50 |
| N | 179 | 2 | 5 | 187 / 187 | 3 | 50 / 0 | 13 | 0 |
| F | 139 | 3 | 1 | 186 / 186 | 5 | 54 / 0 | 12 | 50 |
| KN | 191 | 2 | 17 | 175 / 173 | 3 | 50 / 0 | 13 | 0 |
| KF | 150 | 3 | 12 | 176 / 174 | 4 | 54 / 0 | 12 | 50 |
| NF | 302 | 4 | 6 | 185 / 185 | 4 | 52 / 0 | **0** | 0 |
| **KNF** | 313 | 4 | 17 | **175 / 173** | 3 | 52 / 0 | **0** | **0** |

Every variant: `terminate` 0, `comparer` 0 violation, `canon` the same 19 anomalies as `master`, `diff`, `effects` and `s3` the same
anomaly as `master`, no new error, exception or type change, 0 value mismatch and 0 S3 latitude case in `signs`, 0 grouped / level
by level difference in `signs`; the 3,000 seeds of the grouped corpus give the level by level structure after one and two passes.

- **K alone** removes 12 multi-pass cases (`dagfactor` 3, 4, 6, 8, `bfsumcoef` 3, 4, 6, 8, `m4dag` 3, gen#501, nested#1135,
  nested#2123) and adds none: it is independent of N and F.
- **N alone** removes the 11 negated-sum placements of `master` and every unstable free tree of `signs` (the 50 trees whose
  free-parameter ties alternated through `-((0 - a) + …)`), and five multi-pass cases (the free cycles gen#867 and gen#2191, the
  period-3 cycle nested#1836, nested#1880, nested#3803); it adds two free cycles (26.9).
- **F alone** removes the 11 factoring-sign placements but 12 remain (23 − 11 = 12: the N placements); it adds three free cycles and
  moves nested#2180 from `fixed@2` to `fixed@3` (it still converges).
- **N and F are both necessary** for the association independence: each removes its own placements only, and only NF gives 0 bound
  placement. NF also gives one form per placement on the `{a, -2c, 2d, b/e}` set where `master` gives two (distinct forms 68 → 52).
- **K with N and F**: the effects add up (the K removals are kept, NF's orientation applies to the finished coefficients); KNF
  removes 17 multi-pass cases (`fixed@2` 188 → 175 free, 188 → 173 bound, `fixed@3` 4 → 3) and adds the four free cycles of N and F,
  no bound one. The `nested#2180` regression of F alone disappears with K.

### 26.7 The dual convention replayed

The dual variant of §25 (`S5_SIGN_VARIANT=dual`), applied after F's orientation in `CanonicalizeAdditiveTerms`, in the audit
checkout:

| | dual on `master` (§25) | dual + NF | dual + KNF |
|---|---|---|---|
| `signs` bound association-dependent placements | 33 (the 23 of `master` + the 10 of 25.12) | **0** | **0** |
| the ten placements of 25.12 (characterization tests, free and bound) | 10 fail (two structures, or no fixed point) | one structure each | one structure each (failures on texts pinned for the branch only, as the dual changes them, and 26.7's cancellation note) |
| first passes changed (against `master`) | 339 | 606 | 617 |
| new multi-pass (free) | 2: gen#643, gen#3391 | 6 | 5: gen#3391 and the 4 free cycles of KNF |
| `fixed@2` free / bound | 190 / 190 | 186 / 186 | 175 / 173 |
| cycles free / bound | 51 / 0 | 52 / 0 | 52 / 0 |

With the first version of F2 (orientation before the merges), `SharedFactoredProducts_CancelAndMerge` (`q - t + t - t …` with a
shared `t = 2*(x - y)`) failed under the dual too; with the orientation after the merges and the cancellation first (26.13) it
passes under the dual alone and under dual + KNF, the only failures left being texts pinned for the branch.

The ten placements of 25.12 are resolved, and gen#643 is resolved by K. gen#3391 stays (`fixed@2`, the `NaN` fold of §18.2, the
mission after this one) and is not aggravated. K/N/F is therefore a complete prerequisite of the dual on the measured corpus,
the `NaN` fold apart.

### 26.8 Complexity and performance

**The 304 complexity points of §26.1** (`measure`, limits lifted): 286 points keep every counter identical. The 18 points of
`negsum` and `subneg` change, all through N: the result is the flat sum instead of `-((0 - x1) + …)` (one node less or three
more), the transformation visits are equal or lower (`negsum 20` 384 → 375), the rule applications lower (28 → 19, no
`SubstractionWithNegate` any more), and the comparer simplifications double (36 → 72 at 20 terms: each distributed negation is
one more canonicalization of a level, a constant factor, still linear). Two more points ran (`e 20`, `o 12`), as the time-based
stop of a family depends on the load. **DAG probes:** the 43 points common with the baseline are identical (outcomes, visits,
sizes); `mdaglong 8` and `mdagopaque 16`, killed on the loaded baseline run, completed on the branch.

**Families of the mission** (`measure`, `ref` against `KNF`, 4 to 64 terms; visits, comparer simplifications, bytes, output
nodes at 64):

| Family | Shape | Visits | Comparer | Allocated | Output |
|---|---|---|---|---|---|
| `dagfactor` | growing coefficient (K) | 1,084 = | 319 = | 1.01 → 1.17 MB (+164 KB from 24 terms on: the 16 finished levels, then constant) | 131 = |
| `bfsumcoef` | repeated monomials (K) | 97,594 → 81,278 | 12,096 → 15,878 | 98.1 → 96.3 MB | 381 = (41 against 65 at 16) |
| `knfpos` | all coefficients positive | = | = | = | = |
| `knfneg` | all coefficients negative (F) | 8,578 → 10,842 | 4,528 → 4,776 | +11 % | 131 → 133 (`-(2 * (…))`) |
| `knfopp` | opposite numeric factors (F) | 20,750 → 20,751 | = | = | = |
| `knfsharedsum` | shared factored product of a mixed sum (F) | 417 → 425 | 390 → 392 | +4 % | 13 → 11 |
| `negsum` | nested negated sums (N) | 3,354 → 3,323 | 124 → 248 | 5.0 → 7.1 MB | 192 → 191 |
| `altsign`, `negcoef`, `negprodsum`, `sharedneg`, `mixsign`, `m4suffix`, `p` | historical sign and factoring families | = | = | +0 to +4 % | = |

Every family keeps the growth of `master` in the measured range (the ratios 32 → 64 of the branch equal those of `master`,
linear for the sign families, the historical super-linear growth of the refused chains for `knfpos`/`knfneg`/`bfsumcoef`); `knfneg` pays a
constant factor (+26 % visits) for the negated factored term the global factoring now builds; no new class of complexity.

**Benchmark** (`tests/ExpressionTracingBench/run-campaign.ps1`, baseline the worktree of `b44a1c07`, A/A copy, 3 rounds, idle
machine; median per operation, allocations of the candidate):

| Scenario | Baseline | A/A | K/N/F | Allocated |
|---|---:|---:|---:|---:|
| `ext-root`, `scalar`, `lambda`, `leftsum20`, `p9family16`, `dag10`, `neg2sum16`, `negconst8`, `mixsign16`, `m4suffix16`, `knfnegsum8`, `knfpair` | | −3.1 % to +2.7 % | −2.7 % to +1.6 % | identical (±88 B) |
| `binary` | 5,550 ns | −3.1 % | +1.4 % | 6,513 → 6,601 B |
| `negsum16` | 9,808 ns | −3.8 % | +2.3 % | identical |
| `subcall`, `prod2x` | 7,189 / 14,198 ns | +2.5 % / +0.4 % | +3.0 % / +2.2 % | identical |
| `nested1179` | 73,502 ns | +1.5 % | +6.4 % | 66,767 → 67,015 B |
| `knfprod` (F2 rebuild) | 14,682 ns | +1.4 % | +16.3 % | 16,275 → 20,708 B |
| `bfsum16` (K, 16 products of one sum) | 1,443,764 ns | +1.1 % | +21.8 % | 1.77 → 2.59 MB |
| `knfnest8` (N, eight nested negated differences) | 76,071 ns | −0.4 % | +34.0 % | 137,617 → 196,970 B |
| `knfcoef16` (K, the bound itself) | 112,251 ns | −1.1 % | +51.0 % | 211,330 → 375,516 B |
| `knfcoef16x2` (two calls) | 127,584 ns | +2.3 % | +47.1 % | 241,203 → 404,957 B |

Reading: every scenario outside the shapes of the mission stays in the A/A band. The cost is where the corrections work: K
canonicalizes a coefficient at each of the first 16 levels (the worst case is a chain of exactly 16 factorings; past it the cost
is a constant, `dagfactor` 64 +16 % allocations), N canonicalizes once more each negated difference it distributes, F2 rebuilds a
product. These figures are those of the first version; 26.13 gives the measures after the review (K without the common factors
on coefficients of parameters and constants: `knfcoef16` +40.6 %).

### 26.9 Residues

- **Four new free cycles** (gen#1807, gen#2243 from F; gen#3089, gen#3771 from N), all of period 2 and all stable with bound
  parameters: two subtracted free parameters of one type tie in the canonical order (L-3) and swap at every call, e.g.
  `(0 - y) + ((0 - x) + (z / x))`. `master` hid them in a negated sum (`-(y + (x + …))`) or a factored product whose sign was taken
  from the pair. They are **observable regressions** of the branch on these inputs (one call of `master` was a fixed point, the
  branch alternates), whose mechanism is the pre-existing L-3 tie: the corrections never alternate with themselves or with a rule.
  They are pinned (`FreeParameterCycles_AreStableWhenBound`) and attached to the L-3 work item (the canonical order of free
  parameters, `Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md`); this PR does not change that order. Two free cycles of
  `master` disappear (gen#867, gen#2191) and one period-3 cycle becomes a fixed point (nested#1836).
- **F2 between levels** (26.13): a subtracted group of identical mixed-sum products that a level orients and that a later level
  meets again added stays unmerged: `((q - t) - t) + t`, `(q - (t + t)) + t` and `(q + t) - (t + t)` give
  `(2 * ((0 - y) + x)) + (4 * ((0 - x) + y))` (with `q`), where `master` merged them into `-2 * ((0 - y) + x)`: a canonicity loss on
  these shapes (fixed points, same values), pinned (`OrientedGroupMetAgainLater_StaysUnmerged`). **Fixed by F3 (§27)**: the three
  shapes give the structure of `q - t` (`OrientedGroupMetAgainLater_IsMerged`).
- `master`'s 51 free cycles are not local: the trace of the first call of every one of them holds no repeated state (0
  recurrence; gen#1170 shows one expansion pattern of period 1, without a repeated state). See 26.10.
- gen#3391 and gen#983 (the `NaN` fold) are unchanged.
- `reference` (the three corrections off against on, `S5_REFERENCE_SWITCH=FactoringSignConsistencyDisabled`, 144,955 cases plus
  151 DAG cases): 624 results change (converge 324, terminate 157, diff 110, effects 33), the 151 DAG cases are unchanged, no
  exception changes. 21 changed results are not fixed points of the branch: 14 were already not fixed points on `master` (the
  second call of `master` differs from its first: nested#2180, nested#2545, nested#3713, gen#2486, gen#2522, gen#2689, gen#3367,
  nested#1485, nested#1670, nested#2254, diff#2270, diff#3367, effects#3666, effects#3958), and 7 are free-parameter ties (L-3:
  the four cycles above, nested#1323, diff#1387, diff#2522, whose two passes only swap tied parameters).
- `dagfactor` past 16 terms still needs two calls (the bound of K).
- `diff`: 1 more `same` case becomes `signedZero` in `double` and 3 in `float`, 1 `extreme` becomes `same`/`signedZero` in both
  types, 2 `rounding` become `signedZero` in `float`: the canonical `0 - t` of a distributed negation takes the signed-zero latitude.
  No `VALUE`, exception or type change.

### 26.10 Local history of the states of a level (extension of the mission)

The extension asked for a history of the successive states of one logical level, to detect fixed points and cycles of local
rewrites and return the most compact representative.

**Audit of the re-entries.** `TransformCore` prepares the operands, dispatches the rules once and finalizes; a rule that rewrites
the current node returns a new tree, often after re-entering `TransformCore` or `TransformCoreWithPreparedOperands` on the node it
built (`AdditionWithNegate`, `SubstractionWithNegate`, `FinishReassociation`, the flatten rules, `FinishRefusedChain` and its M4/B
rounds, `TransformLevel`). There is no loop of the engine that re-transforms a level until a fixed point: the "same logical level"
is only the chain of such re-entries, which the engine cannot tell from the transformation of a child or of a comparer probe
without the rule saying so. A cycle inside one call would be an unbounded re-entry, stopped by the visit budgets and classified by
the `terminate` campaign: 0 on 66,270 cases. The 51 free cycles of `master` and the 4 new ones are all **between public calls**
(26.9): each call ends in a fixed state that the next call rewrites. A history attached to one level dies with the level, so it can
never see them; seeing them needs either a cross-call cache (forbidden: the history must not outlive the level) or running the
level again until a repetition (a second pass, forbidden). Choosing "the most compact state" of a cross-call cycle would also mask
an L-3 tie behind a selection, which the mission forbids.

**Decision.** No history is added to `ExpressionTransformer`: it has nothing to detect within a call on the measured corpora, it
cannot reach the cycles that exist, and the K/N/F corrections do not need it (each is one deterministic finalization step, never
iterated). The mechanism stays an option for a future engine with an explicit level loop; an independent architectural PR is not
proposed, since no measured case would change.

### 26.11 Tests and harness

- `ExpressionSimplifierFactoringSignConsistencyTests` (Unit, `S5-Audit`, 24 cases): K (`dagfactor` 3–16 in one call, the bound
  at 24, the added work bounded by a constant per term, the repeated monomials of `bfsumcoef`, the quotient-and-sum shape, the
  non-atomic coefficient kept), N (the negated leaf minus a group in four associations, the orientations of `-(x - y)`,
  `-(x + (0 - y))`, `-1 * (x - y)`, `(x - y) * -1`, the kept `-(x + y)` and `-(1 + x)`, calls, `NaN` and `decimal` kept), F (the
  five signed pairs and their external negations, three-term chains in five associations, factored products of mixed sums as terms
  and alone, the coefficients outside the magnitude domain: `short`, `int.MinValue`, `long.MinValue`, `uint`, `NaN`, `±∞`, `±0`, `±1`;
  `int.MinValue + 1` and `-3` exact on wrapping samples; `-ε`, `-double.MaxValue`, `-1e300` with the bits of `master`), each switch
  restoring `master` for its mechanism only, and thread isolation of the switches under parallel operations and comparisons.
  Mutations of the four decisions (the bound of K, the test of N, the orientation of F1, the rebuilding of F2) each fail at least
  one of them, and were restored.
- `ExpressionSimplifierFactoringSignBoundsTests` (Unit, `S5-Audit`, 12 cases, added by the review, 26.13): the bounded walk of K,
  the partial cancellations and the limit of F2 between levels, the four free L-3 cycles.
- `ExpressionSimplifierFactoringSignSecurityTests` (Security, 7 cases, two added by the review): armed extension nodes and impersonating methods in every
  position the corrections read are read no more than by `master`, with `master`'s result; checked, lifted, unsigned and `decimal`
  arithmetic keeps `master`; observable getters, calls and a throwing call keep the value, the evaluation log and the exception
  under four policies (default, trusted declarations, aggressive, permissive without exception preservation); budgets refused
  cleanly just below the minimum and the same instance succeeding after; 3,000 nested negated differences on a 256 KiB stack.
- Updated expectations (the new orientation, documented above): `SignedCoefficients_GiveOneFactoredTree` (`-2*x + -2*y`),
  `RepeatedTerms_SharedReferencesAndCopies_SameForm`, nested#3002 (now the same tree as its sibling association), and the three
  F placements of `DualConventionResidues_GiveOneStructure` (the branch gives `2 * ((0 - c) + d)` for all four F placements of
  the set). The 39 characterizations of #727 are kept, none removed.
- `SharedFactoredProducts_CancelAndMerge` pins the cancellation partners (the `knfsharedsum` regression) and the merge of the
  oriented occurrences.
- Harness: `S5_KNF_VARIANT`, the families `knfpos`, `knfneg`, `knfopp`, `knfsharedsum`; benchmark scenarios `knfcoef16`,
  `knfcoef16x2`, `knfnegsum8`, `knfpair`, `knfprod`, `knfnest8`.

### 26.12 Residual limits

- K stops at 16 atomic terms; a coefficient holding a sum, a call or a negation keeps the historical node.
- Cost on the targeted shapes (26.13): up to +45 % on a chain of exactly 16 binary factorings (K; one call of the branch costs
  165.8 µs against 129.7 µs for the two calls `master` needs), +36 % on nested negated differences (N), +16 % on a rebuilt factored
  product (F2), +7 % on a sum of 16 negated parameters (F2's recognition of each subtracted term); constant factors, no new
  complexity class.
- F2 between levels: a subtracted group of identical mixed-sum products oriented by a level and met again added by a later level
  stays unmerged (26.9, 26.13). Fixed by F3 (§27) without changing the F2 convention: the opposite sum factors are related inside
  the canonicalization, no sum factor is physically reoriented.
- The four free L-3 cycles of 26.9 are observable regressions on their inputs, attached to the L-3 work item.
- `short` coefficients keep the sign of their holders in both factorings (outside `CoefficientMagnitude`).
- `IsNegatedSum` keeps its physical criterion (sufficient on the measured placements, 26.3).
- The `NaN` fold (gen#3391, gen#983) is the next mission; the dual convention is its own change after it.

### 26.13 Review corrections (PR #728)

The review of the first version asked for five corrections; the K/N/F conventions and their grouping are unchanged.

**P1 — the bound of the K walk.** The first `CountCoefficientTerms` recursed down the left operands of a left-associated sum
before counting any term, so its depth was not bounded by the count, and its remark claiming that no stack guard was needed was
wrong. `HasFewCoefficientTerms` is now iterative over a fixed stack held inline on the call stack (`CoefficientWalkStack`, no
allocation, no recursion) and stops after `CoefficientWalkNodes` = 32 visited nodes, additions included: the work is bounded by
the nodes it visits, not by the leaves it finds. A coefficient of at most 16 terms holds at most 30 nodes, so the cap never refuses
an admissible coefficient. Tests (`ExpressionSimplifierFactoringSignBoundsTests`): 15, 16 and 17 terms in left, right and balanced
shapes split in every way between the two coefficients; 2,000 random coefficients of 1 to 40 terms against a plain recursive
oracle (same decisions); a shared additive DAG of 2^40 occurrences and chains of 200,000 additions, left and right, on a 64 KiB
stack, reaching the helper directly; a K chain refused cleanly just below its minimal structural budget. The admission decisions of
K are unchanged (the eight variants and `reference` give the records of the first version).

**P2.1 — effects before reconstruction.** The negation of a factored product now runs, in this order, the bounded structural
recognition (`TryFindSingleSumFactor`), the effect analysis, then the collection, canonicalization and reconstruction
(`TryOrientProduct`); a product without a sum factor still stops at the first test. `NegatedProductsThatAreNotInert_AreRefusedBeforeAnyCanonicalization`
(Security) counts the additive canonicalizations: an observable call, a getter with an effect, a throwing call, an extension node
and a call of an impersonating method give exactly the count of the engine without F, and the inert control one more; moving the
effect test after the reconstruction (a temporary mutation) fails it. The extension node stays unarmed in that test: rebuilding a
framework binary node over it reads its type (`CopyBinaryExpression`, `IsLifted`) on `master` too, a read the hostile-operand test
already compares with `master`.

**P2.2 — budgets of the new additive walks.** N and F2 collect through `CollectAdditiveTermsCounted`: iterative, one structural
visit consumed per node crossed or collected, stopped at a `NaN` term before any canonicalization; N tests "every term added" before
any effect analysis. The historical collections are unchanged. `NewAdditiveCollections_AreChargedToTheStructuralBudget`: a negated
sum of 300 terms whose last term is an observable call has a higher minimal structural budget with N than without (its refused
collection is charged), and a negated additive DAG of 2^24 occurrences is refused cleanly by the budget in well under a second.

**P2.3 — partial cancellations.** F2 moved after the merges (`OrientNegativeFactoredProducts`) and cancels first every pair of an
identical subtracted and added product (the cancellation of the grouping, on these inert terms), so only the occurrences left are
oriented. With `t = 2*(x - y)`, shared or copied, free and bound, in several associations: `q + t - t - t` gives the structure of
`q - t`, `q + t + t - t` that of `q + t`, `q + t - t + t - t` gives `q` (`PartialCancellations_GiveTheRemainingOccurrence`);
`knfsharedsum` keeps its cost (425 visits at 64 occurrences, 417 on `master`). Three shapes stay apart, between levels:
`((q - t) - t) + t`, `(q - (t + t)) + t` and `(q + t) - (t + t)` give `(2 * ((0 - y) + x)) + (4 * ((0 - x) + y))` where `master`
merged them into `-2 * ((0 - y) + x)`. A level orients the subtracted group, and the later level that meets `+t` compares factors
structurally (`FactorEqualityProbe` never equalizes opposite values, and no merge of the engine adds products of opposite sum
factors; `(4 * (y - x)) + (2 * (x - y))` stays as it is on `master` too). Pinned as a limit (`OrientedGroupMetAgainLater_StaysUnmerged`:
fixed points with the source's values). Measured and rejected: writing the opposite sum factors with one sum before the merges (the
monomial merge does not merge products of a sum factor, and the orientation turned them back), orienting only where the merges run
(no effect on these shapes), and orienting added products with a negative coefficient (two new multi-pass cases, nested#180 and
gen#1427). A complete fix needs a sign-independent canonical orientation of every sum factor, the products at the root included: a
change of the F2 convention, left to a later mission. *Update (§27): mission F3 fixes the three shapes by relating opposite sum
factors in the canonicalization (a relation, not an orientation); the test is now `OrientedGroupMetAgainLater_IsMerged`.*

**P2.4 — the cost of K.** Profile of one K canonicalization at 16 terms (each step timed alone, in a fresh operation, minimum of
seven series): the canonical keys, the sort and the rebuild about 50 %, the merge of the monomials about 20 %, the search of the
common factors about 20 %, the three pre-tests (`HasAdditiveNegation`, `CountAdditiveConstants`, the walk) and the collection about
10 %. A coefficient of parameters and constants only has no common factor to find (two holders of one factor are identical
parameters, merged first; the constants are aggregated into one), so K now skips that search there, exactly; the canonicalization
of an already ordered coefficient cannot be skipped without the keys, which are the bulk of the cost. No cache, no new walk.
Benchmarks after the review (`tests/ExpressionTracingBench/run-campaign.ps1`, baseline the worktree of `b44a1c07`, A/A copy, idle
machine; full campaign of the 22 scenarios of 26.8, 3 rounds, then the scenarios out of the band alone over 7 rounds):

| Scenario | Baseline | A/A | K/N/F after the review | First version (26.8) | Allocated |
|---|---:|---:|---:|---:|---:|
| `ext-root`, `scalar`, `binary`, `lambda`, `leftsum20`, `p9family16`, `dag10`, `neg2sum16`, `negconst8`, `mixsign16`, `subcall`, `prod2x`, `m4suffix16`, `nested1179`, `knfnegsum8`, `knfpair` | | −3.1 % to +2.5 % | −3.0 % to +1.0 % | in the band | identical (±250 B) |
| `negsum16` (16 negated parameters) | 9,827 ns | +0.3 % | +7.0 % (7 rounds) | +2.3 % | 20,688 B, identical |
| `knfprod` (F2 rebuild) | 15,135 ns | −0.2 % | +16.4 % | +16.3 % | 16,275 → 20,828 B |
| `bfsum16` | 1,488,421 ns | −0.1 % | +19.0 % | +21.8 % | 1.77 → 2.38 MB (2.59 before) |
| `knfnest8` | 78,107 ns | −1.1 % | +36.0 % | +34.0 % | 137,617 → 197,930 B |
| `knfcoef16x2` (two calls) | 129,733 ns | −0.3 % | +38.7 % (7 rounds) | +47.1 % | 241,203 → 358,172 B |
| `knfcoef16` (K, the bound itself) | 114,017 ns | +0.6 % | +45.4 % (7 rounds) | +51.0 % | 211,330 → 328,732 B (375,516 before) |

Reading: the scenarios outside the shapes of the mission stay in the A/A band, `negsum16` apart: +7.0 % with identical allocations
against the binary of `master`; measured in one process between the switches it is +1.5 to +3 %, mostly F2's recognition of every
subtracted term of every canonicalization (type tests on each term, no allocation), a constant factor. The timings of `knfcoef16`
vary between campaigns (+40.6 % in a 3-round campaign, +45.4 % over 7 rounds) while its allocations are stable: K now allocates
329 KB on `dagfactor 16` (212 KB on `master`, 376 KB in the first version). **The cost of the fixed point**: on `knfcoef16` one
call of the branch is the fixed point, about 165.8 µs (114.0 µs × 1.454), against 129.7 µs for the two calls `master` needs. The
"187 µs" of the first version of 26.8 was the cost of two calls of the branch (127.6 µs × 1.471 = 187.7 µs); its one-call figure
was 169.5 µs (112.3 µs × 1.51).

**P3 — the four free cycles.** gen#1807, gen#2243, gen#3089 and gen#3771 are pinned (`FreeParameterCycles_AreStableWhenBound`):
with free parameters the result alternates with period 2 between two forms that only swap tied subtracted parameters, with the
parameters bound by a lambda the first call is a fixed point. They are observable regressions on these inputs, of the pre-existing
L-3 mechanism, attached to the L-3 work item; the canonical order of free parameters is unchanged here.

**The local history** of the states of a level (26.10) is not integrated; its design and the audit stay as written.

**Validation after the review.** Campaigns on the branch after the review (`E:\projets\knf-audit`, round-1 outputs in
`round1`): the eight variants and `reference` give the records of the first version (the table of 26.6 and the residues of 26.9
are unchanged: KNF `fixed@2` 175 free / 173 bound, 52 free cycles, 0 bound, 0 bound association-dependent placement of `signs`,
comparer 0 violation, canon the same 19 anomalies); the dual replay too (0 bound placement, the ten placements of §25.12 and gen#643
resolved, gen#3391 unchanged; dual + KNF fails only five texts pinned for the branch). The 308 complexity points have every counter of the first version (286 of the 304 points common with the baseline identical to
`master`, the 18 points of `negsum` and `subneg` changed by N as in 26.8); the DAG probes are identical (43 points common with the
baseline, 45 with the first version); the families of 26.8 keep their visits, comparer simplifications and results, with fewer
allocations (`dagfactor 64` 1.17 → 1.12 MB, `knfsharedsum 64` 791 → 733 KB, below the 761 KB of `master`). Suites: Unit Release 15,252
passed (1 pre-existing ignore), Security 500, Functional 383; Debug: the expression tests 1,735, Security 500.

## 27. Recognition of opposite sum factors (mission F3)

F2 (§26.4) carries the sign of a subtracted product of a mixed sum in its sum. A level that orients a subtracted group therefore
hands its parent a product of the opposite sum, and the parent, meeting the original orientation again, held two products whose
sum factors are opposite: no factoring of the engine relates them (§26.13). Mission F3 recognizes these opposite factors inside
one canonicalization and merges their coefficients, without changing the comparer, the factor probe or any ordinary equality.

### 27.1 Baseline and reproductions

Base `master` `7ac4a329` (#728 squash-merged). The campaigns of #728 were replayed on a worktree of that commit
(`E:\projets\f3-audit\base`): `fixed@2` 175 free / 173 bound, `fixed@3` 3, `fixed@5` 1, 52 free cycles (46 of period 2, 6 of
period 3), 0 bound cycle, comparer 0 violation, canon 19 anomalies, `signs` 0 bound association-dependent placement and 52 distinct
forms, `diff`/`effects`/`s3` one anomaly each (the pre-existing ones), `terminate` 0; the 307 complexity points and the 45 DAG probes of the baseline were measured the same way (307 points here against 308 in 26.13, in both checkouts).

The three regressions of F2 (`t = 2 * (x - y)`, any `q`), each a fixed point with the source's values:

| Source | `master` `7ac4a329` (one and two calls) | `q - t` |
|---|---|---|
| `((q - t) - t) + t` | `q + ((2 * ((0 - y) + x)) + (4 * ((0 - x) + y)))` | `q + (2 * ((0 - x) + y))` |
| `(q - (t + t)) + t` | the same | |
| `(q + t) - (t + t)` | the same | |

The trace of `((q - t) - t) + t`: the level `(q - t) - t` collects `q`, `-t`, `-t`; the merge of the identical subtracted products
gives `-(4 * (x - y))`, which F2 rebuilds as the added `4 * ((0 - x) + y)`. The parent level collects `q`, `4 * ((0 - x) + y)` and
`+t` = `2 * ((0 - y) + x)`: two added products whose sums are opposite, which no merge relates, so the result keeps both. Collected
flat (`q + t - t - t`) the same leaves gave `q - t` (F2 cancels the identical pair first), hence the association dependence.

`(4 * (y - x)) + (2 * (x - y))` was not merged on the `master` before #728 either (`b44a1c07`): a historical limit of the same
nature (no relation between opposite sum factors), not a regression of F2. F3 resolves both: the regressions and the historical
limit give `2 * ((0 - x) + y)`.

### 27.2 Why no recognition path related opposite factors

| Path | Why it fails on `2 * S + 4 * (-S)` |
|---|---|
| Binary factoring (`AdditionOfEqualsElements`, `SubstractionOfEqualsElements`, `FactorEqualityProbe`) | The probe is the comparer's equality: `S` and `-S` simplify to two different canonical sums, so the factors are different. `BuildOrientedFactoredProduct` and `CanonicalizeFactoredCoefficient` only orient a numeric factor. |
| Monomial merge (`MergeIdenticalMonomials`, `AdditiveTermAnalysis`) | `Decompose` classifies a product whose only non-numeric factor is a sum as `Opaque` (`FactorFamily`: an addition or a subtraction is not a factor family), and `IsMergeableMonomial` refuses `Opaque`: a sum factor has no atomic identity there (its key and hash are those of the whole sum). `GroupByFactors` buckets by the structural hash of the factors, so `S` and `-S` never share a bucket anyway. |
| Global factoring (`FactorCommonFactors`, `FactoringCandidate`, `FactoredValue`, `CoefficientMagnitude`) | A sum is not a factorable term (`IsFactorableTerm`: parameters, finite constants, powers of parameters, inert runtime calls), so these chains never reach it; its candidates compare with `FactorEqualityComparer`, a structural equality. |
| Grouping and cancellation (`CollectUncancelledTerms`) | Whole terms compared structurally: `t - t` only. |
| Orientation (`OrientNegativeFactoredProducts`, `TryOrientProduct`, `TryOrientNegatedProduct`) | F2 cancels identical pairs (structural) and rebuilds subtracted products; two added products of opposite sums are never compared. |

The information can be added without changing any of these contracts at one place: the canonicalization of the inert terms
(`CanonicalizeAdditiveTerms`), after the merges and after F2. There every term is inert (the pinned ones were split off), every
subtracted product of a mixed sum has been oriented (so both orientations of a logical factor are visible as added products), and
the result is rebuilt by the same keys and order as any canonical sum.

### 27.3 The oriented factor

A recognized product is `c * R * S`: `c` its single numeric coefficient of the sum's type (an implicit `1` when there is none), `R`
its other factors, `S` its single ordinary sum. Two recognized products are two orientations of one logical factor when their `R`
are the same multiset and their sums are related:

| Expression | Reference factor | Logical coefficient |
|---|---|---:|
| `2 * (x - y)` | `x - y` | +2 |
| `2 * (y - x)` | `x - y` | −2 |
| `4 * (y - x)` | `x - y` | −4 |
| `-4 * (x - y)` | `x - y` | −4 |

The reference of a group is its first member; it is never rebuilt and never canonicalized. Each member contributes its coefficient
with one sign, inverted once if the term is subtracted and once if its sum is opposite to the reference's (both together cancel):
the orientation enters the logical coefficient exactly once. `2 * (x - y) + 4 * (y - x)` is `(2 - 4) * (x - y)`; the result is
rebuilt with the magnitude `2` on the orientation in which the coefficient is positive, `y - x`, an orientation present in the group
(the reference's for a positive sum, the first opposite member's for a negative one): `2 * ((0 - x) + y)`, the form F gives to
`-(2 * (x - y))`. The choice therefore does not depend on which member comes first.

The relation is three-valued (`SumRelation`): `Same` (the same signed terms, the same constant), `Opposite` (every sign inverted,
the constants opposite), `Different` (anything else, including any inadmissible sum). An inadmissible sum is never an opposition.
`S - S = 0`, `S + (-S) = 0` and `S - (-S) = 2 * S` stay distinct: the sign of the term and the relation are two inversions of the
contribution, never one rule applied twice. `ExpressionComparer`, `FactorEqualityProbe` and every structural equality are
unchanged; no key ignoring the orientation is ever stored as an ordinary structural key (the relation stores nothing).

### 27.4 Architectures

- **F3-A, relative recognition of two factors (retained).** The relation is decided for a pair of sums, relative to the reference
  of a group, on the signed terms collected from the prepared sums. To avoid a quadratic comparison, the candidates are first
  bucketed by an order-independent hash of their other factors `R` (which does not depend on the orientation, since the sum is not
  part of it); the sums are collected only in buckets of two candidates or more, then sub-bucketed by an orientation-independent
  signature of the sum (27.16), and a candidate is compared with at most `OppositeFactorGroups` = 8 group references of its
  signature. Each comparison is bounded by `OppositeSumTerms`² hashed comparisons, a raw structural equality confirming every hash
  match.
- **F3-B, orientation-independent key.** A key shared by `S` and `-S` lets a dictionary group them directly. The first version did
  without it, the bucket of the other factors and the cap of eight groups bounding the work; the review (27.16) showed that the cap
  then made the result depend on the order past eight logical factors, and the retained design now uses such a key as a
  **prefilter** of F3-A (the signature of 27.16): never stored as an ordinary key, never a proof, the relation still deciding.
- **F3-C, physical orientation of every sum factor** (the fix §26.13 anticipated). Every product of a sum factor would be rebuilt
  with a canonical orientation of its sum, the sign moved to the coefficient or to a negation. Rejected without implementation: it
  rewrites every simple product `2 * (x - y)` that takes part in no factoring (every result holding such a product changes, against
  one changed first result for F3 on the corpus), it reintroduces a second representative of each negated product (the coefficient
  carrying the sign against the sum carrying it, the competing forms F2 removed), and its nearest measured relative, orienting the
  added products of a negative coefficient (§26.13), already added two multi-pass cases (nested#180, gen#1427).
- **F3-D, hybrid.** Not needed: one path handles the pairs and the groups with the same obligations.

### 27.5 The admissible domain

- Types: `int`, `long`, `float`, `double`, the domain of `CoefficientMagnitude` (not extended). `short` has no chains of its own;
  `decimal` (no canonicalized chains), the unsigned types (no ordinary negation), the nullable (lifted) types and every checked
  operator are outside: they keep the result of `master`.
- The term: an ordinary product (`TryFindSingleSumFactor`: the right spine of ordinary multiplications, at most 8 factors, no left
  operand followed) holding exactly one ordinary sum of an operator that does not throw (`CanonicalizesOperator`), at most one
  numeric constant of the sum's type (finite), and other factors a factory may read (`IsMergeableFactor`: type tests only).
  Two sum factors, a quotient or a power of a sum, a sum inside a call are not recognized.
- The sum: at most `OppositeSumTerms` = 16 non-constant terms, at most one constant (finite), no `NaN`, collected in at most
  `OppositeSumNodes` = 68 nodes (a canonical sum writes each subtracted term `0 - t`). Zero constants are skipped.
- The merge: only groups holding both orientations (a group of identical products keeps the historical merges and the
  cancellation of F2); a merged magnitude that is not representable (`int.MinValue`), not finite, or equal to `1` with no other
  factor keeps the group (27.9); so does a group whose members of the retained orientation are not written identically, or one of
  whose sums holds two terms of one sign whose canonical keys tie although they differ (free parameters of one type, L-3; 27.16).

### 27.6 Numeric obligations

- Integers (modular, unchecked): `-(a + b) = (-a) + (-b)` holds in the ring, so the opposition of two sums is exact, `MinValue`
  being its own opposite (`x + MinValue` and `-x + MinValue` are opposite). The coefficients are summed by `SumCoefficients`, as
  identical monomials merge (modular). A merged coefficient of `MinValue` has no positive magnitude: the group is kept, no
  orientation is inferred from it. Overflowing coefficients give the values of the source (`MinValue * S + 2 * (-S)` is
  `2147483646 * S`, as at run time); tested on extreme inputs.
- Floating point: negation is exact and round-to-nearest is symmetric, so each addition of the opposite sum is the exact negation
  of the corresponding one, signed zeros apart. Merging the coefficients of the occurrences is the distributivity and
  reassociation the binary factorings already take (S3); a cancellation to zero is the latitude `t - t` already takes (a non-finite
  input gives `NaN` on one side, `0` on the other). S3 is not widened: a non-finite coefficient or constant and every `NaN` refuse
  the candidate, and the policies (`AggressiveSimplification`, exception preservation) are unaffected since nothing is evaluated.
- `decimal`, checked and lifted operators, custom operators: outside the domain (they throw or carry other semantics).

### 27.7 Security

The terms are inert (`SplitPinnedTerms` ran before); the recognition uses type tests and framework properties, the hashes are raw
structural hashes, the equalities are `StructuralEqualsRaw` with safe constants only: no user `Equals`, no getter, no call, no
reduction of an extension node, nothing is evaluated (the coefficients are constants of the tree). Products are rebuilt by
`BuildCanonicalProduct` from factors of the tree. A refused candidate runs no additive canonicalization (F3 never canonicalizes a
sum: it reuses an orientation present in the group). Inside a simplification the comparer makes (`ComparisonMemoDepth` above zero:
a factor probe of the binary rules, a public comparison), F3 merges nothing, as the binary finishing of mission B: the factors the
rules see as equal stay those of `master`. Without that gate, diff#3627 (`z * (1 - x) + 1 + z * (x - 1)`, equal to `1` once merged)
made `AdditionOfEqualsElements` factor a whole chain by the unsimplified sum, a form the next call rewrote.

`ExpressionSimplifierOppositeFactorSecurityTests`: hostile operands (armed extension nodes, impersonating call and operator
methods in a sum, in another factor, as the operator of the product and of the sum) read nothing beyond the engine without F3 and
give its result; checked, lifted, unsigned, decimal and custom arithmetic keep its result; observable evaluations (a getter with an
effect, calls mutating a state read by the expression, a throwing call) keep values, evaluation logs and exceptions under four
policies, and an observable factor is never merged; refused recognitions run exactly the canonicalizations of the engine without F3;
the collections are charged to the structural budget (one visit per node, the minimal budget of a relation of two 16-term sums is
above their 63 nodes); a shared additive DAG of 2^24 occurrences as both sum factors is never unfolded; a chain of 3,000 opposite
products on a 256 KiB stack completes or refuses with the engine's exception.

### 27.8 Multiplicities

The terms of the canonicalization are occurrences: a shared reference collected twice is two terms, merged as two contributions.
The relation matches each term of one sum with one unused term of the other (hash, sign, raw equality), so `x + x - y` is not
the opposite of `-x + y + y`; the other factors are compared as multisets the same way. A partner of opposite orientation never
cancels more than its own contribution: `q + 2S + 2S + 2(-S) + (2(-S) + 2(-S))` gives `q + 2 * (-S)`. Shared references and copies
give the same results (`OppositeFactors_PreserveMultiplicities`, `OppositeFactors_AreIndependentOfAssociation`).

### 27.9 Termination and convergence

F3 only replaces the members of a group by at most one term built from factors of the tree: the number of terms never grows, no
rule runs, no canonicalization is re-entered, and the canonical product it builds reads the canonical keys only. A merge whose
result would be its sum alone (a magnitude of `1` and no other factor) is refused: the enclosing level would collect the sum into its
terms and a later level could no longer relate it; measured, `(2S + 3(-S)) + 2S` then gave `(0 - x) + (y + 2 * S)` while
`(2S + 2S) + 3(-S)` gave `x - y`, an association dependence the refusal removes (the three associations give the result of `master`).

### 27.10 Complexity bounds

Per canonicalization of `n` terms: the recognition of each term reads at most 8 factors of its right spine (no DAG unfolded, §24);
the sums are collected only in buckets of two candidates or more, at most 68 nodes each, counted against the structural budget; a
candidate is compared with at most 8 group references of its signature, a comparison costing at most 16² hashed term comparisons
and a raw structural equality per hash match; the signature costs one pass over the collected terms; a merging group checks its
sums for tied keys (at most 16² key comparisons per sum, keys from the operation's table) and its retained members for one writing;
the merge is linear in the group. Worst case `O(n · 8 · 16²)` hash comparisons per canonicalization, no
quadratic term in `n`. No cache, no retained metadata: the hashes come from the operation's metadata table (`record: false`), the
collected terms live for one canonicalization.

### 27.11 Campaigns

Campaigns of the branch against the baseline (`E:\projets\f3-audit`), comparing the **sets** of anomalies record by record, not
only their numbers:

| Campaign | Baseline | F3 | Difference |
|---|---|---|---|
| `terminate`, `comparer` | 0, 0 | 0, 0 | none |
| `converge` (54 anomalies), `canon` (19), `diff`, `effects`, `s3` (1 each) | | | the same records |
| `stability` free: `fixed@2` / `fixed@3` / `fixed@5` / cycles | 175 / 3 / 1 / 52 | 175 / 3 / 1 / 52 | the same 231 records |
| `stability` bound | 173 / 3 / 1 / 0 | 173 / 3 / 1 / 0 | the same 177 records |
| `signs`: bound association-dependent placements, distinct forms | 0, 52 | 0, 52 | none |
| `reference` (F3 off against on, 145,126 cases with the DAG families) | | | 1 first result changes: gen#2758 (and its `diff` twin), `x*(x - 1) + x*(1 - x)` now cancels, a fixed point; no exception changes |

With the eight F3 families added to the convergence corpus (40 cases), the 40 are fixed points after one call and 19 of them
are first results F3 improves (`reference` class `not-F|fixed`). No new multi-pass case, cycle, association-dependent placement,
grouped/level divergence, comparer violation, type change, exception or value difference. The four L-3 free cycles of #728
(gen#1807, gen#2243, gen#3089, gen#3771) are unchanged.

### 27.12 Complexity and performance

**Complexity points** (`run-audit.ps1 -Campaigns complexity -Unlimited`, the 307 points of the baseline): every counter (visits,
comparer simplifications, result size, structural visits, rule applications, user calls, re-entries) is identical. **DAG probes**
(`run-dagprobe.ps1`, §24): the 45 points identical.

**Families** (`measure`, F3 off `S5_KNF_VARIANT=KNF` against on `KNF3`, sizes 4 to 48; `profile` up to 16): the historical
families (`dagfactor`, `bfsumcoef`, `knfpos`, `knfneg`, `knfopp`, `altsign`, `negcoef`, `negprodsum`, `sharedneg`, `mixsign`,
`negsum`, `subneg`, `m4suffix`, `p`) keep their transformation visits and comparer simplifications; `knfsharedsum` loses 20 visits
at every size (the first level merges earlier, same result); structural visits grow by at most 2.4 % (`knfopp 16`, `bfsumcoef 16`:
the recognition of the sum-factor products). The F3 families:

| Family (n = 48) | Visits off → on | Comparer simplifications | Fixed point |
|---|---:|---:|---|
| `f3pair` (24 distinct opposite pairs) | 69,461 → 53,113 | 33,480 → 31,770 | both, one call |
| `f3shared` (one logical factor, 47 occurrences) | 127,765 → 825 | 106,128 → 572 | both |
| `f3cancel` (shared `t`, `u` alternating) | 8,381 → 309 | 6,852 → 288 | both |
| `f3partial` (`q - t - t + t …`) | 2,727 → 1,080 | 2,220 → 822 | both |
| `f3nomatch` (distinct sums, no partner) | 64,738 → 64,738 | 7,056 → 7,056 | both; structural visits +1.6 % at 16 |
| `f3big` (one opposite pair of `n`-term sums) | 404 → 404 | 20 → 20 | refused above 16 terms; 148 → 96 visits at 16 |
| `f3dag` (n = 16 doublings, 2^16 occurrences) | 294,961 → 294,948 | 65,544 → 65,536 | both; the sums are prepared before F3 |
| `f3ctrl` (no sum factor) | 14,429 → 14,429 | 14,024 → 14,024 | both |

The cost of the fixed point never grows: every profiled point is a fixed point after one call in both engines.

**Benchmarks** (`tests/ExpressionTracingBench/run-campaign.ps1`, baseline the worktree of `7ac4a329`, A/A copy, idle machine; the
22 scenarios of 26.8 and seven F3 scenarios over 3 rounds, then 14 over 7 rounds after the allocation-free pre-test
`HoldsSumFactor`):

| Scenario | Baseline | A/A | F3 | Allocated |
|---|---:|---:|---:|---:|
| the 22 scenarios of 26.8 but `bfsum16`, `nested1179` | | −2.5 % to +3.0 % | −3.2 % to +3.4 % | identical or +0.3 % to +1.0 % (one candidate list) |
| `nested1179` | 77,587 ns | +1.3 % | +3.5 % (7 rounds) | 66,943 → 67,471 B |
| `bfsum16` (16 products of `1 + z`, distinct other factors) | 1,814,964 ns | +1.4 % | +3.7 % (7 rounds) | 2.378 → 2.433 MB |
| `f3nomatch16` (16 products of distinct sums, no partner) | 5,458,450 ns | +1.4 % | +3.9 % (7 rounds) | 5.932 → 6.041 MB |
| `f3ctrl16` (no sum factor) | 1,319,880 ns | −0.7 % | −0.5 % | 1,525,847 → 1,526,368 B |
| `f3pair` | 29,171 ns | +1.7 % | −8.5 % | 28,190 → 28,878 B |
| `f3regress` (`((q - t) - t) + t`) | 174,181 ns | +1.2 % | −42.2 % | 150,994 → 97,174 B |
| `f3regressx2` (two calls) | 250,263 ns | +1.1 % | −52.2 % | 212,105 → 115,698 B |
| `f3big16` (opposite 16-term sums) | 323,438 ns | (noisy) | −59.4 % | 209,087 → 116,994 B |
| `f3pairs16` (16 opposite pairs) | 181.5 ms | −0.2 % | −72.2 % | 52.9 → 33.0 MB |

Reading: outside the products of a sum factor the scenarios stay in the A/A band (the pre-test reads the right spine of a product
without allocating, so a product without a sum factor costs a few type tests). Products of sum factors that find no partner pay the
recognition, a constant factor: +3.7 % on `bfsum16` (distinct other factors, one bucket each: the candidate objects only) and
+3.9 % on `f3nomatch16` (one bucket of sixteen: the sums are collected and compared, within the eight-group cap). Where F3 merges,
it removes work: the regressions of F2 cost half as much, and a chain of opposite pairs a quarter. No new complexity class.

### 27.13 The dual convention replayed

The dual variant of §25 replayed on F3 in the audit worktree `E:\wt\f3-dual` (the audit commit `4a850697` cherry-picked; F3 runs
after F2 and V1b), against the dual on `master` (`E:\wt\knf-dual`, the code of #728):

| | dual on `7ac4a329` | dual + F3 |
|---|---|---|
| `signs` bound association-dependent placements | 0 | 0 |
| the ten placements of §25.12 | one structure each | one structure each |
| gen#643 | resolved | resolved |
| new multi-pass against `master` | gen#3391 only (the `NaN` fold) | gen#3391 only, not aggravated |
| anomaly sets of every campaign | | identical, one first result more changed (gen#2758) |

The two problems are distinct, as expected. *Opposite sum factors*: under the dual too, `((q - t) - t) + t`, `(q - (t + t)) + t`
and `(q + t) - (t + t)` stay unmerged without F3 and give `q + (2 * ((0 - x) + y))` with it; `-2*(x - y) + 2*(y - x)` and
`2*(x - y) + -2*(y - x)` merge only with F3. *Coefficients carrying different signs*: `q - (-2)*(x - y) - 2*(x - y)`,
`q - t - (-2)*(x - y)`, `-2*(x - y) + -2*(y - x)` and the cancellation chains `q - t + t - …` (3, 4, 5 and 8 occurrences, shared and
copied) already give their reduced forms under the dual without F3 (the cancellation-partner rule of #728); F3 changes none of
them. No correction specific to the dual is left on these shapes; the dual stays outside the production engine.

### 27.14 Tests

- `ExpressionSimplifierOppositeFactorTests` (Unit, 20 methods, 24 results with the data rows; review additions in 27.16): identity, non-equality of opposite factors for the comparer, the
  orientation of the result whatever member comes first, different factors, the relation itself (`RelateSumFactorsForTesting`:
  associations, orders, negations, constants, `MinValue`, repeated terms counted per occurrence, `NaN`, two constants, non-finite
  constants, 16 against 17 terms, the node cap), cancellations in an addition and not in a subtraction, coefficient merges, the
  unit-merge refusal in three associations, multiplicities with shared references and copies, the five families of 27.1 and #728 in
  left, right and balanced shapes with shared references and copies, scopes (bound against free parameters of the same name),
  minimum integers with compiled values on extreme inputs, the inadmissible operands, thread isolation of the switch, and the switch
  restoring `master`.
- `ExpressionSimplifierFactoringSignBoundsTests.OrientedGroupMetAgainLater_IsMerged` replaces the limit characterization
  `OrientedGroupMetAgainLater_StaysUnmerged` with its three sources (and checks the result of #728 with F3 off); the 39
  characterizations of #727, the K/N/F tests and the four L-3 characterizations are unchanged.
- `ExpressionSimplifierOppositeFactorSecurityTests` (Security, 9 tests): 27.7, and the resource bounds (comparison counters) moved
  from the Unit class by the review (27.16).
- Mutations (each applied alone, then restored): ignoring the orientation, inverting the sign of an opposition, taking identity for
  opposition, removing the structural confirmation, removing the factor guard, removing the comparer gate, removing the budget
  charge, removing the multiplicity flags, removing the node cap: each fails at least one test (diff#3627 catches the comparer gate).
- Suites: Unit Release 15,270 passed (1 pre-existing ignore), Security 508 (3 pre-existing platform ignores), Functional 383; Debug:
  the expression tests 2,205, Security 508. Both harnesses build.

### 27.15 Remaining limits

- **The right association `q + (t - (t + t))`** gives `q + (-2 * ((0 - y) + x))`, with or without F3: the binary factoring of
  `t - 4 * (x - y)` folds the negative coefficient `-2` into a lone product, which has no partner. Pre-existing (the orientation of
  added products with a negative coefficient was measured and rejected in §26.13); pinned in `OppositeFactors_AreIndependentOfAssociation`.
- **Unit merges**: a group whose merged magnitude is `1` with no other factor keeps its terms (`2*(x - y) + 3*(y - x)`), 27.9.
- **Tied free parameters** (27.16): a sum holding two free parameters of one type with the same sign (`z - a - b`) has more than one
  canonical writing (L-3), and its group is kept, as without F3; bound, the parameters do not tie and the group merges.
- **Not recognized**: two sum factors in one product (`(x - y)*(a - b) + (y - x)*(b - a)`), quotients and powers of sums, a sum inside
  a call, sums of more than 16 terms, different other factors (`a*(x - y) + b*(y - x)`, which would need the global factoring).
- **The comparer** does not identify a source with its F3 result (`Equals(source, S(source))` is `false` on the three regressions; the
  hashes agree): its simplification merges nothing (27.7), as for the binary finishing of mission B. Compare simplified trees.
- `t - u` (`2*(x - y) - 2*(y - x)`) still needs two calls, as on `master`: the binary factoring builds `2 * ((-2 * y) + (2 * x))`,
  not an F3 shape.
- Cost: +3.7 % to +3.9 % on chains of sum-factor products without a partner (27.12).
- Unchanged and out of scope: the four free L-3 cycles, the `NaN` fold (gen#3391, gen#983), the dual convention.

### 27.16 Review corrections (PR #729)

The review kept F3-A, the relative recognition and the reconstruction conventions, and asked for four corrections.

**P1 — classification.** `OppositeFactorRecognition_IsResourceBounded` protects a resource-exhaustion limit (the comparisons stay
bounded for many candidates and shared opposite factors): it moved to `ExpressionSimplifierOppositeFactorSecurityTests` with its
assertions, following the Security > Functional > Unit order of AGENTS.md. The other new tests were reviewed: the Security class
holds the hostile operands, the observable evaluations, the refused canonicalizations, the budgets and the stack; the Unit class
keeps the canonicity, relation, multiplicity, boundary, representative and numeric tests, whose invariants are not security ones.

**P2.1 — temporary arrays.** The `stackalloc` spans of `HaveSameFactors` and `RelateSums.Matches` are cleared explicitly
(`used.Clear()`) before use, instead of relying on the zeroing of the stack (no `SkipLocalsInit` is set today, but nothing guaranteed
it). The multiplicity tests and their mutation still catch a missing flag.

**P2.2 — the boundary of the eight groups.** Reproduced: in one bucket (products of a coefficient and a sum only), past eight
distinct logical factors the ninth could not open a group, so a pair of its occurrences merged or not depending on the order of
collection. With nine and sixteen factors, four orders and three associations gave two structures, and six of the twelve
combinations needed a second call; seven and eight factors gave one. The level responsible is the first one where both
orientations of the ninth factor meet while eight other factors already hold the groups (a flat chain in the source order, or the
canonical order of a level plus the terms it adds). Correction: the candidates of a bucket are sub-bucketed by an
**orientation-independent signature** of their sum, the raw hash of each non-constant term signed relative to the sign of the term
of smallest hash, summed (a sum and its opposite invert every sign, the reference's included; the order and association do not
matter; a smallest hash held by terms of both signs falls back to the unsigned sum, a tie no order can break). The signature is a
prefilter only: the relation still decides, a collision relates nothing. Every occurrence of a logical factor reaches the same
sub-bucket whatever the order, and the cap of eight groups now applies to colliding signatures only (adversarial hash collisions;
the cost bound is unchanged). `OppositeFactorGroups_AreIndependentOfTheCollectionOrder` builds 7, 8, 9, 16 and 32 logical factors with
a merged partner (magnitude above 1), a cancelling one, a refused unit merge or none, in seven orders (partners at once, late, the
partner of the last group first, reversed, three seeded permutations) and three associations, with a shared occurrence counted
twice, free and bound: one structure, a fixed point, the source's values, at most one comparison per candidate and
canonicalization. Without the signature it fails at nine factors.

**P2.3 — the representative.** Two candidates related Same are not always written identically: free parameters of one type with
the same sign tie in the canonical order (L-3), so `z - a - b` and `z - b - a` stay two writings. Reproduced: `q + 2*r + 5*s1 + 4*s2`
(`r` the opposite sum) merged `2*r` and `5*s1` at the second level, before `4*s2` arrived, while the two other orders kept the three
terms, as `master` does in all three: a new order dependence (not a historical residue). Corrections: the members of the retained
orientation must be written identically (raw equality of the sums and of the other factors, in order), and a group one of whose sums
holds two terms of one sign with tied canonical keys although they differ is kept, as without F3; the global canonical order is not
touched and no identity or address breaks a tie. Bound, the parameters do not tie and the group merges in every order.
`Representative_DoesNotDependOnTheFirstMember` checks the two families in every order, free (the result of `master`) and bound (one
merged product), groups of several members of each orientation, shared and copied, and a historical residue of the binary merge
(`7*r1 + 7*r2` keeps the first writing) identical with F3 off. Consequence: `f3big` (a sum of free parameters subtracted together)
is no longer merged for 3 < n ≤ 16 with free parameters.

**P2.4 — numeric obligations.** `OppositeMerges_TakeTheLatitudeOfTheHistoricalMerges` evaluates the result of four opposite merges
(a merged coefficient, a cancellation, the reversed order, coefficients near the overflow) and the result of the same logical terms
written with one orientation, merged by the historical rules, on 13 values (signed zeros, ±1e308, `MaxValue`, `MinValue`, the
smallest subnormals, the infinities, `NaN`) for every pair, under three policies: bit for bit identical (`NaN` against `NaN`). F3 takes
no latitude the historical cancellations and factorings do not take (against the source, an infinite or overflowing intermediate
gives `NaN` on one side, the S3 latitude both already take); the integer cases of `OppositeFactorRecognition_HandlesMinimumIntegers`
are exact (modular). No change of the `NaN` policy or of S3 was needed.

**Validation after the review.** Campaigns (`E:\projets\f3-audit\f3d`): the anomaly sets of terminate, inventory, converge, canon,
comparer, diff, effects, s3, stability free and bound and signs are identical record by record to `master` `7ac4a329` (the 3,000
grouped seeds included); `reference`: gen#2758 and its `diff` twin, and 16 of the 40 F3 family cases, are improved fixed points; the
40 F3 family cases are fixed points after one call. The three regressions of F2 and `(4*(y - x)) + (2*(x - y))` stay resolved. Dual
replayed (`E:\wt\f3-dual` rebuilt on the review): anomaly sets identical to the dual on `master`, 0 bound placement, §25.12 and
gen#643 resolved, gen#3391 `fixed@2` as before. Complexity: the 307 points and the 45 DAG probes identical. Families: the historical
ones keep their visits and comparer simplifications; `f3pair 48` 69,461 → 18,640 visits (53,113 before the signature, the ninth and
later pairs now merge), `f3shared`, `f3cancel`, `f3partial` as in 27.12. Benchmarks: the machine was loaded during the review
campaign (A/A from −16.9 % to +40.8 %), so the targeted scenarios were measured in one process, F3 on and off interleaved, median of
six rounds: `f3nomatch16` +2.2 %, `bfsum16` +2.2 %, `knfnegsum8` +1.3 %, `knfprod` +1.0 %; `f3regress` −41 %, `f3pairs16` −93 %
(12.2 MB against 52.9 MB). Suites: Unit Release 15,276 passed (1 pre-existing ignore), Security 509 (3 pre-existing platform ignores), Functional 383; Debug: the expression tests 2,211, Security 509; both harnesses build.

## 28. Propagation, policies and finalization of `NaN` (mission NAN)

Branch `fix/expression-nan-fold-finalization`, base `master` `4b9a5c4e` (#729, F3, verified as `origin/master`). The last
prerequisite identified before the dual convention. The owner of the project validated three fold levels (§28.4); the dual
convention is not integrated and L-3 is not touched.

### 28.1 Baseline and reproductions

The campaigns of #729 were replayed on a detached worktree of the base (`E:\projets\nan-audit\base`), 4,000 seeds and 4,000 nested
compositions: `stability` free `fixed@2` 175 / `fixed@3` 3 / `fixed@5` 1 / 52 cycles (46 of period 2, 6 of period 3), bound 173 /
3 / 1 / 0, `converge` 54 anomalies, `canon` 19, `diff`/`effects`/`s3` one each, `comparer` and `terminate` 0, `signs` 0 anomaly.
The dual convention of §25 was rebuilt by cherry-picking the audit commit `a6e8c669` on each checkout (`S5_SIGN_VARIANT=dual`,
`S5_KNF_VARIANT=KNF3`).

**gen#983** (default engine, five calls):

```text
source:  (2 * (-((0 / 0) / (2 * x)))) - ((((y + 10) + (z * x)) + ((z - 1) ** ((1 - x) / (1 / x)))) + ((0.5 * (x - 1E+300)) ** 1))
pass 1: (NaN - 10) - (y + ((0.5 * (-1E+300 + x)) + ((z * x) + ((-1 + z) ** (x * (1 + (0 - x)))))))
pass 2: (NaN - y) - ((0.5 * (-1E+300 + x)) + ((z * x) + ((-1 + z) ** (x * (1 + (0 - x))))))
pass 3: (NaN - (0.5 * (-1E+300 + x))) - ((z * x) + ((-1 + z) ** (x * (1 + (0 - x)))))
pass 4: (NaN - (z * x)) - ((-1 + z) ** (x * (1 + (0 - x))))
pass 5: NaN + (0 - ((-1 + z) ** (x * (1 + (0 - x)))))
```

`0 / 0` folds to a constant `NaN` (`DivisionOfConstants`), which reaches the root as the left operand of `NaN - (10 + (y + …))`.
`SubstractionWithAddition` rebuilds `(NaN - 10) - R`: `FinishesRebuilt` refuses the non-finite constant, and
`CanonicalizeReassociation` returned `null` on a `NaN` term, deliberately leaving it to the fold of the next preparation. Each call
peels one term, then the whitelist refuses the last one, a power (inert, but outside `IsEliminableFloatingOperand`). Two causes:
an **unfinalized reassociation** and a **historical refusal** of an inert operand. Minimal reproduction: `NaN - (a + (b + x ^ y))`.

**gen#3391** (dual convention, `fixed@2`):

```text
source:  ((x - (((10 ** 1) ** -1) * ((0 / 0) / (1 / x)))) - x) - ((y * 10) - ((0 + y) - ((x / x) - z)))
pass 1: z + ((0 - (x / x)) + ((-9 * y) + (-0.1 * ((NaN * x) / 1))))
pass 2: NaN
```

`DivisionOfDivision` rewrites `NaN / (1 / x)` as `(NaN * x) / 1` and transforms the product with `TransformCore` inside the rule:
the node `NaN * x` is finalized (`Rebuilt`) but never folded, because the fold only ran in `PrepareExpression`, and the rule wraps
it. The wrapped product is two levels below the next fold, which only looks one level deep. A different cause: a **node a rule
transforms and wraps** escapes the fold. Minimal reproduction: `0.1 * (NaN / (1 / x))`. The dual convention only moves the
coefficient that exposes it; on `master` the same term was absorbed by an additive parent.

A third mechanism appeared in the branch's own campaign (32 two-call cases, `(x / y) / (0 / 0)`): the rules run before the fold,
so `DivisionOfDivision` distributes the prepared `NaN` into `y * NaN`, which the commutation rebuilds as `NaN * y` without finishing
it (a **NaN distributed by a rule**, phase I).

### 28.2 Map of the fold (phase B)

| Site | Before | After |
|---|---|---|
| `TransformWithinBoundary` (root), `PrepareExpression`, `RebuildLambdaExpression` | `FoldNaNOperand`, two paths (historical / policy) | `FoldNaNOperand`, one path |
| Flatten paths (`TransformLevel`, spine, grouped quotients) | `FoldNaNOperand` of the child results | unchanged |
| `TransformPrepared` (every node, before the rules) | — | `TryShortCircuitPrepared` (built-in type only) |
| `FinalizeExpression` (a kept binary node) | — | `TryFoldNaNOperation` |
| `CanonicalizeAdditiveTerms` | `NaN` term kept, `CanonicalizeReassociation` gave up | `TryAbsorbAdditiveNaN` before the pinned split and after the constant aggregation |
| `BuildCanonicalProduct` | `NaN` factor kept | `TryAbsorbMultiplicativeNaN` before the pinned split and after the constant fold |
| `FinishReassociation`, `FinishProduct`, `FinishDivision` | non-finite constant refused (`IsFinishableOperand`) | unchanged: the nodes they build are reached by the above |
| `TryOrientNegatedSum`, `IsAdmissibleSum`, `CollectOppositeSumTerms`, `CanonicalizeFactoredCoefficient` | refuse a `NaN` term | unchanged (never reached by a `NaN` term of a floating-point sum any more; kept as guards) |

Removed: `FoldNaNOperandHistorical`, `FoldNaNOperandWithPolicy`, `HoldsRefusedNaNFold`, the `IsInertArithmetic` step of the fold,
the `NaN` refusal of `CanonicalizeReassociation`. `IsEliminableFloatingOperand` stays as the fast path; `IsInertArithmetic` keeps its
role in the S5 P16 reuse.

### 28.3 Architecture (phase C)

Three separate decisions, in `ExpressionSimplifier.NaNFolding.cs`:

1. **Recognition** (`TryGetNaNOperand`, `IsNaNCandidateOperation`): an ordinary, method-less, unchecked, non-lifted `double`/`float`
   `+ - * /` with a `NaN` operand (the constant, its negation, or a candidate operation of two constants one of which is `NaN`,
   generalized from `c - NaN` for the derived simplifiers' rebuilt pairs), or a floating-point sum or product holding a `NaN`
   term. `Power` is excluded structurally (`Expression.Power` carries `Math.Pow`, refused by `Method is null`), so is every
   operator with a method.
2. **Authorization** (`CanAbsorbIntoNaN`, the only one): aggressive → yes without analysis; recorded refusal → no; whitelist → yes;
   ordinary permission (`CanDiscard(AnalyzeWithinOperation)`) → yes; mathematical derogation (§28.4) → yes; otherwise no, recorded.
3. **Reconstruction**: the `NaN` constant (payload kept, as before), or the `NaN` constant followed by the kept terms or factors in
   source order (`NaN + (F(1) + F(2))`), recorded as a refusal.

The path without `NaN` adds one virtual call and two type switches per transformation visit (`TryShortCircuitPrepared`), and one
scan of the collected terms per canonicalization (a type test per term).

### 28.4 Policies (phases D, E)

The API and the matrix are in [SimplificationPolicies.md](SimplificationPolicies.md) §18. `ExpressionNaNFoldingMode`
`Conservative` (default) / `Mathematical` / `Aggressive`, property `ExpressionSimplifierOptions.NaNFoldingMode`, as proposed by the
mission; no deviation. `UsesHistoricalAdmission` ignores the axis.

**Conservative** asks the ordinary permission: the historical refusals of discardable operands disappear (inert powers, total
trusted functions, widening conversions, checked floating-point arithmetic, clock reads, local blocks, invoked lambdas over pure
code).

**Mathematical** adds the walk `CanDiscardMathematically`: the infrastructure distinguishes the behavior of a member from that of
its children only at the node level, so the walk visits the call structure once, classifying each node alone
(`ExpressionMethodBehaviors.Classify`, `ExpressionBehaviorRules.IntrinsicBinary`/`IntrinsicUnary`) and lifting the exception flags
of a called member that is deterministic, side-effect free, known (verified, or declared under `TrustDeclarations`) and, unless
`AggressiveSimplification`, non-allocating. Arguments and receivers are walked with the same rule; an intrinsic operator keeps
its exceptions; a possibly null receiver keeps its runtime exception unless that category is not preserved; every other node
family needs the ordinary permission for its subtree. `S((double)(10 / i))` is kept (the division's exception), `S(F())` too,
`Math.Round(x, i)` is dropped (verified partial function).

**Aggressive** drops without analysis. The tests show by evaluation that the dropped evaluations no longer happen (calls,
assignments, throws, allocations), and that the engine still validates its input, keeps its budgets and stack guard, runs no user
code and reads no opaque node beyond the conservative mode.

### 28.5 Operators (phase F)

Folded: ordinary `+ - * /` of `double` and `float`, and the negation of a `NaN` (`TryFoldNegation`). Characterized and **not**
folded under any mode (tests `AggressiveNaN_DoesNotFoldNonAbsorbingOperators`, `NaN_PowerExceptions_ArePreserved`): `Power`
(`NaN ^ 0` and `1 ^ NaN` are `1`), `%`, comparisons (`NaN < t` is `false`), conversions, `Math.Min`/`Math.Max` and other
functions, user-defined operators, lifted nullable operators. Checked floating-point addition is an operand the fold may drop (it
cannot throw), not a recognized operator. The payload contract is unchanged (the source's constant is returned).

### 28.6 Finalization of rebuilt nodes and canonicalization (phases G, H, I)

The fold of a node the finalization keeps catches what a rule transforms and wraps (gen#3391). The canonicalizations absorb a
`NaN` term before anything groups it: each other term is asked on its own (a collection is not a permission), the kept ones stay
pinned in source order with their exceptions. A `NaN` produced while canonicalizing (`Infinity - Infinity` by
`AggregateAdditiveConstants`, `0 * Infinity` by `NormalizeProductFactors`) is absorbed by the second call of each absorption,
after the aggregation. `CanonicalizeReassociation` no longer gives up on a `NaN` term, so `NaN - (10 + R)` is `NaN` at the first
call (gen#983). The priority recognition (`TryShortCircuitPrepared`) folds a prepared `NaN` operation before its rules, so no rule
can distribute the `NaN` into a node it does not finish; only `NaN` constants are recognized, so the symbolic identities on
parameters (`x * 0 → 0`, S3) are untouched. Constant pairs keep their primitive evaluation (`NaN * 0`, `0 / NaN`, `NaN - NaN`,
`-(NaN)`, `0 - NaN` all give `NaN`). It is limited to the built-in type: a derived simplifier's rules keep observing the `NaN` node.
No second general pass was added, and `TransformCore` is never run again on a whole expression for the fold.

Effect on the values: three first results of the corpus that gave `0` now give `NaN`, the source's value
(`0 ^ (x^-2 + (-1)^0.5)`: the inner `NaN` used to be kept, and `0 ^ t → 0` hid it).

### 28.7 Refusals and complexity (phases K, O)

A refusal is recorded in the operation's `ExpressionMetadataTable` (a dictionary created by the first refusal, keyed by node, holding the deciding instance): constant-time for
the rest of the public call, never read by another instance (the comparer's own simplifier included), released with the resource
session. An unrecorded `NaN` node is analyzed (no presumption of refusal). In aggressive mode nothing is recorded or refused but
by the domain. The nested refused folds of C2b stay linear: on `NaN + (NaN * (… F()))` and `NaN + S * (NaN + S * (… F()))` the
number of behavior analyses is the same at 64, 128 and 250 levels (`NestedRefusedFolds_StayBounded`, internal counters
`NaNFoldAnalyses`, `NaNRefusalRecordHits`), and the structural visits of the default are **lower** than on the base (31,380 against
92,884 at 250 levels for the first family, 248,762 against 373,259 for the second), because a level absorbs the terms it may drop
instead of keeping them for every comparison above (measured on the first version of the branch, before the priority
recognition). The mathematical walk visits each node once and is charged to the structural
budget; the whitelist keeps its stack guard.

### 28.8 Comparer (phase L)

The comparer simplifies with the default policy, now the conservative mode: `NaN + Sin(x)` equals `NaN` for it, consistently in
`Equals` and `GetHashCode`; `NaN + F(x)` never does, whatever instance ran before. The S5 P16 reuse of the comparer's forms remains
valid without a new metadata: it requires inert arithmetic, which every mode drops, so a preparation by an instance of any mode
builds the comparer's tree. The P19d memo is per operation and keyed by the comparer's own simplifications, unaffected.

### 28.9 Interactions with K/N/F and F3 (phase M)

The `NaN` refusals of `TryOrientNegatedSum`, `IsAdmissibleSum`, `CollectOppositeSumTerms` and `CanonicalizeFactoredCoefficient` are
kept: a floating-point sum holding a `NaN` term is absorbed before the merges, orientations and F3 run, so they no longer see one
from the canonicalization, but they still guard sums built elsewhere (factored coefficients). The three F2 corrections of #729,
the 23 placements of #728, the F3 group selection, cancellations and multiplicities are unchanged (`signs` identical record by
record, §28.10).

### 28.10 Campaigns (phase R)

Branch against base, comparing the **sets** of anomalies record by record (4,000 seeds, 4,000 nested compositions):

| Campaign | Base | Branch | Difference |
|---|---|---|---|
| `terminate` (66,270), `comparer` | 0, 0 | 0, 0 | none |
| `converge` (70,745) anomalies | 54 | 54 | same records (46 + 6 L-3 cycles, 2 `error@1`) |
| `canon`, `diff`, `effects`, `s3` | 19, 1, 1, 1 | 19, 1, 1, 1 | same records |
| `stability` free: `fixed@2` / `fixed@3` / `fixed@5` / cycles | 175 / 3 / 1 / 52 | 94 / 1 / 0 / 52 | 84 records resolved, none added; no remaining case holds a `NaN` |
| `stability` bound | 173 / 3 / 1 / 0 | 92 / 1 / 0 / 0 | 84 records resolved, none added |
| `signs` (102 records), with and without the dual convention | 0 anomaly | 0 anomaly | identical records |
| `inventory` | 76 rules | 76 rules | same order |

Changed first results: `converge` 270 of 70,745 (267 held a `NaN` in the base result), `terminate` 241 of 66,270 (238),
`diff` 2, `effects` 2. Convergence categories that change: `fixed@2` → `fixed@1` 81, `fixed@3` → `fixed@1` 2, `fixed@5` → `fixed@1`
1 (gen#983), `fixed@0` → `fixed@1` 10 (the `nanabs` and `nanpow` families, now folded at the first call); none in the other
direction. The six results without a `NaN` in the base result go from `0` to `NaN`, each the value of the source (checked by
hand: `0 ^ NaN`, `(±0 ^ NaN) ^ 2`, `1E+300 * (NaN + 2^z) * 0`), where the S3 identities `0 ^ t → 0` and `t * 0 → 0` used to hide the
`NaN` the source computes. The first version of the branch, without the priority recognition, resolved 52 cases and left 32
`(x / y) / (0 / 0)` cases at `fixed@2` (§28.1); the final version resolves 84.

Classification of the differences: (1) **convergence**: every resolved multi-pass case held a `NaN` in its first result; (2) **new
conservative folds**: `nanabs` and `nanpow` families (`fixed@0` → `fixed@1`: the source was a fixed point because the default
refused the fold), `NaN + Sqrt(-(y*y))`, `NaN + (Next() ** 2 + (0 - x ** 2))` absorbing its inert term and keeping the effectful
one; three value improvements (`0` → `NaN`, the source's value); (3) **mathematical**: none on the corpus (no deterministic throwing
function in the generators; covered by the unit matrix); (4) **aggressive**: every changed record is one of the 10 `effects` seeds classified `nan-absorbed` (the simplified evaluation returns `NaN`
without exception and its log is a subsequence of the source's: `NaN * EffectLeaves.Spy`, `NaN + Fail() + …`); the other campaigns
are identical to the conservative mode. The permissive policy with the aggressive mode gives the same anomaly sets as the
permissive policy and the same 10 admitted absorptions; (5) **unauthorized regressions**: none
(no new cycle, multi-pass case, association divergence, comparer violation, type change, exception or effect difference). Under
the permissive policy of P18C (`S5_AUDIT_POLICY=permissive`), base and branch give the same anomaly sets (`converge` 54, `diff` 46,
`effects` 1, `terminate` 0).

### 28.11 The dual convention replayed (phase S)

`a6e8c669` cherry-picked on the branch (`E:\projets\nan-audit\dual`), against the dual on `master` (`E:\wt\f3-dual`):

| | dual on `4b9a5c4e` | dual on the branch |
|---|---|---|
| gen#3391 | `fixed@2` | `fixed@1` (conservative mode) |
| gen#983 | `fixed@5` | `fixed@1` |
| gen#643 | resolved | resolved |
| the ten placements of §25.12, bound association-dependent placements | one structure each, 0 | identical `signs` records |
| `converge` multi-pass (`fixed@2` / `fixed@3` / `fixed@5`) | 175 / 3 / 1 | 93 / 1 / 0 |
| cycles | 46 + 6 | 46 + 6 |

No other anomaly appears under the dual; the dual stays outside the production engine.

### 28.12 Complexity and performance (phase T)

**Complexity points** (`run-audit.ps1 -Campaigns complexity -Unlimited -StopAfterSeconds 10`, the 35 families of the script):
the 299 points both checkouts measured have identical counters (visits, rule applications, comparer simplifications, user calls,
result size, re-entries). The base crashed once on `sharedneg` n = 14 (a transient process failure; replayed alone, both
checkouts give 71 visits and 28 comparer simplifications), and stopped `e` at 18 and `r` at 14 on the 10-second wall clock, so the
branch has five more points. **DAG probes** (`run-dagprobe.ps1`, the 12 families of §24): 51 common points, identical except
`mdagnan`, where the `NaN` folds at the first level: transform visits −25 % (524,297 → 393,219 at n = 16), structural visits
262,164 → 2, the same result; `mdagnan` 20 completes the unlimited run on the branch. `mdag2` 16 and 20 were killed by the watchdog
on the base only, under load (timing, not attributed).

**Families of the mission**: on the nested refused folds the number of behavior analyses is constant in the depth (§28.7); the
mathematical walk costs one structural visit per node of the call structure (`MathematicalWalk_IsCountedInTheBudget`); the
aggressive mode analyzes nothing.

**Benchmarks** (`tests/ExpressionTracingBench/run-campaign.ps1`, baseline the worktree of `4b9a5c4e`, A/A copy of its binaries;
34 scenarios over 3 rounds, then the scenarios without `NaN` again over 5 rounds after the allocation fix below):

| Scenario | Baseline | A/A | Branch | Allocated |
|---|---:|---:|---:|---:|
| 17 scenarios without `NaN` (`scalar` … `bfsum16`, K/N/F, F3), 5 rounds | | −2.7 % to +1.2 % | +0.3 % to +4.4 % (median +2.1 %) | identical (+8 B: one field of the table) |
| `nanpow16` (`NaN + w(NaN + …)` over powers) | 1,003 µs | +1.8 % | −98.8 % | 706,546 → 13,907 B |
| `nanabs16` (over `Abs`) | 1,023 µs | +1.3 % | −98.8 % | 877,916 → 3,968 B |
| `nanrefused64` (C2b family C, 64 levels), default / mathematical / aggressive | 299–306 µs | −2.0 % to +3.8 % | −15.5 % / −12.1 % / −96.3 % | 83,513 → 52,985 / 66,897 / 4,632 B |
| `nanround-math` (`NaN + Round(x, 2)`, mathematical) | 1,874 ns | −0.2 % | −41.5 % | 2,144 → 288 B |
| `nancall-aggr` (`NaN + F()`, aggressive) | 1,559 ns | −0.4 % | −53.4 % | 2,008 → 96 B |
| `nansum16`, `nansumcalls8`, `nanprod8` | 49 / 49 / 27 µs | −2.0 % to +1.6 % | −60.1 % / −21.5 % / −65.2 % | fewer |
| `nandag10` (`NaN + dag10`) | 965 µs | +0.7 % | +3.2 % | identical |
| `nanreassoc` / `nanreassocx2` (gen#983 shape, one / two calls) | 265 µs / 372 µs | +0.8 % / −0.2 % | +2.8 % / −25.4 % | 320,745 → 319,441 B / 432,818 → 323,489 B |
| `nandivdiv` / `nandivdivx2` (`(x / y) / (0 / 0)`) | 2,126 / 4,009 ns | −0.7 % / −3.5 % | −42.5 % / −66.3 % | 2,216 → 1,312 B |

Reading: every `NaN` scenario costs less, often by an order of magnitude, and the cost of reaching the fixed point falls further
(gen#983 shape −25 % over two calls). The first measurement showed deterministic extra allocations without any `NaN` (+448 B on
`neg2sum16`, +16 KB on `f3ctrl16`): the refusal owner had been added as a field of every entry of the metadata table. It now lives
in a dictionary of the table created by the first refusal, and the allocations are back to the baseline. The path without `NaN`
keeps a small time cost, about +2 % (up to +4.4 % on `lambda`, `neg2sum16`, `negmul8`), beyond the A/A band: the priority hook is a
virtual call per transformation visit, and every additive and multiplicative canonicalization scans its terms once for a `NaN`.

### 28.13 Tests (phases P, U)

- `ExpressionSimplifierNaNFoldingTests` (Unit, `S5-NaN`): numeric operands of every class for both types, inert arithmetic, pure
  intrinsics, `NaN` produced by constant folding, gen#983 and gen#3391 fixed after one call, rebuilt nodes, priority recognition,
  power exceptions, evaluation order of kept terms, non-absorbing operators under the aggressive mode, rule admission, option
  validation, isolation (96 concurrent simplifications over the three modes), comparer.
- `ExpressionSimplifierNaNPolicyTests` (Unit, `S5-NaN`): the conservative, mathematical and aggressive tests of the mission and the
  matrix of §18.3, each checked by evaluation (outcome and call log).
- `ExpressionSimplifierNaNPolicySecurityTests` (Security): no user code run, no opaque node read or reduced, impersonated trusted
  function never trusted, structural limits (nodes, depth, work, stack) under the aggressive mode, dropped control flow compiles.
- Adapted, because they pinned a historical refusal the mission removes (assertions kept or strengthened): the C2b matrix
  (`ExpressionSimplifierPolicyNaNTests`: the default now follows the matrix; `InertPower_IsFoldedUnderEveryPolicy`,
  `Default_IsTheConservativeMode`; the examples that no longer separate the policies use an unknown call and the aggressive mode),
  `Simplify_NaNWithThrowingOrCheckedOperands_KeepsThem` (a checked double addition and a checked int-to-double conversion cannot
  throw and fold; a checked integral addition and a checked double-to-int conversion are added and still throw), and three Security
  tests of C2b, whose reference without analysis is now the aggressive mode or the internal analysis counter.
- Mutations: nineteen targeted mutations, each applied alone and restored: the unconditional aggressive mode (14 Unit + 5 Security
failures), the ordinary permission (31 + 7), the priority recognition (1), the argument walk (3), the derogation outside the
mathematical mode (7), the null receiver (1), the refusal records taken as presence (8) or removed (Security 1), the uncharged
mathematical walk (Security 1), the finalization fold (1, a derived rule wrapping a transformed node), the additive (3) and
multiplicative (3) absorptions, the order of the kept terms (1) and the rule admission of the axis (1) are detected. Equivalent or
masked, documented: removing the operator filter (`IsOrdinaryBinaryArithmetic` only covers the four operators, and
`Expression.Power` carries a method), ignoring the declaration trust or the side effects inside the walk (the prefilter of
`CanAbsorbIntoNaN` refuses unknown code and side effects of the whole operand first), sharing a refusal with another instance (a
nested public operation starts with an empty metadata table, and the comparer's simplifier, the only other instance in an
operation, applies the strictest policy, which every recorded refusal implies).

### 28.14 Remaining limits

- A derived simplifier keeps the historical order (rules, then the fold): its rules can still distribute a `NaN` that the next
  call folds.
- The mathematical walk treats a property getter, an indexer and a constructor as ordinary code (no derogation): a `[Deterministic]`
  getter that may throw keeps its operand.
- A `NaN` hidden behind more than one level of a node no fold sees (a rule building `(x * (y * NaN)) / z` raw) is folded by the
  next call; none is left in the corpus.
- The aggressive mode does not avoid preparing the operand it drops (phase J): the operand is prepared before the node's fold, as
  in every mode. Avoiding it would need the transformer to decide before preparing the sibling, a change of `ExpressionTransformer`
  deferred; the result is correct and the security validations apply.
- The path without `NaN` costs about +2 % (§28.12).
- L-3 (free-parameter ties) and the dual convention are out of scope.

### 28.15 Review corrections (PR #730)

The review kept the API, the three modes, `CanAbsorbIntoNaN` and the priority recognition, and asked for the following.

**P1.1 / P1.3 — behaviors of a call site.** Confirmed historical defect of the behavior analysis, independent of the fold:
`VisitUnary`/`VisitBinary` classified a method-bearing node by its method alone. A lifted conversion that is not lifted to null
(`(double)m`, `m` of type `S?`, a declared conversion `S -> double`, checked or not) unwraps `m` and throws
`InvalidOperationException` for `null` before the method runs, so under `TrustDeclarations` with runtime exceptions preserved the
ordinary permission (not only the derogation) dropped it. A user short-circuit (`AndAlso`/`OrElse` over a user `&`/`|`) also runs
`op_False`/`op_True`, which the node does not reference. Correction, shared by the analysis and the walk:
`ExpressionBehaviorRules.UnaryMethodSite` (`MayThrowRuntime` for an unwrapping lifted node, nothing for a node lifted to null or not
lifted) and `BinaryMethodSite` (unknown code for a user short-circuit; lifted comparisons and lifted arithmetic never unwrap into an
exception). Custom conversions are not passed through `IntrinsicUnary`. Reproductions: `ExpressionBehaviorOperatorSiteTests`
(analysis and permissions only) and `MathematicalNaN_PreservesNullableUnwrappingExceptions` (null and non-null inputs, checked and
unchecked, lifted and not lifted, four preservation sets, three modes: the unwrapping exception stays unless runtime exceptions are
not preserved or the mode is aggressive). Audited without change (P2.4): possibly null receivers, argument exceptions and nested
deterministic functions (walked), user conditionals (classified by the analysis), checked custom operators (the method decides).

**P2.1.** `CanDiscardMathematically` is a short dispatch over `CanDiscardMethodCallMathematically`, `CanDiscardBinaryMathematically`,
`CanDiscardUnaryMathematically` and the leaf case, each documenting the obligations of its node family.

**P2.2 — whitelist budget.** `IsEliminableFloatingOperand` walks occurrences without charging the budget; it now stops after 64
visits (`EliminableWhitelistVisits`) and leaves the decision to the charged analysis. Shared additive and multiplicative DAGs under
`NaN` end, in every mode and on a 256 KiB stack, with the fold or a controlled `Work`/`StructuralWork` refusal once the node limit is
lifted, and with a `Nodes` refusal under the default limits (Security tests `WhitelistFastPath_IsBoundedThenCharged`,
`SharedArithmeticDags_StayBounded`).

**P2.3 — records.** `TryFoldNaNOperation` is called with the node's own operands everywhere but in `FinalizeExpression`, whose
parameters are the prepared operands; a record is now read and written only when the operands are the node's own (by reference),
and keyed by (node, instance), so the comparer's simplifier, the only other instance in an operation, neither overwrites nor reads
it (a nested public operation starts with an empty table). Tests: `NaN_RefusalRecord_DescribesTheNodesOwnOperands` (the
finalization's own decision), `NaN_RefusalTable_KeysByNodeAndOwner`.

**P1.2 — the `effects` campaign.** The acceptance "`NaN` result and log subsequence" is removed. The conservative and mathematical
modes keep the historical strict check (the generated leaves are unknown code, never derogated). The aggressive mode is checked
against `NaNAbsorptionOracle`, built from the source alone: every necessarily-`NaN` node (a `NaN` constant, a closed subtree computed
by the framework, an ordinary IEEE operation with a `NaN` operand, an additive or multiplicative chain whose constants combine to
`NaN`, after the S3 identities `t - t`, `t * 0`, `0 / t` on inert terms) is replaced by `NaN`; an admitted difference has a log that is
a subsequence of the source's and contains the reduction's, and the outcome of the source or of the reduction. Eleven fixed `NaN`
scenarios state per mode what may change (the mathematical mode only the own `ArgumentOutOfRangeException` of a declared
deterministic function under `TrustDeclarations`). Results: under every mode the 11 scenarios are as expected; under the aggressive
mode the 10 corpus differences are all admitted by the oracle. Mutations detected by the campaign (each against the four controls,
which stay at the pre-existing anomaly): the mathematical mode dropping `EffectLeaves.Next()` (6 corpus anomalies and 10
scenarios), an unknown call dropped (2 and 9), an argument exception dropped (the scenario `NaN + Checked(10 / (int)x)`), an
evaluation outside an absorbing operation dropped (the `%` scenarios), kept evaluations moved (2 and 2) or duplicated (4 and 5).

**P3 — cost without `NaN`.** Component ablations (the branch against itself without one component, 14 scenarios, 5 rounds, A/A
spread of several percent): the priority hook about 1 %, the additive absorption about 0.5 to 0.8 %, the multiplicative absorption
and the finalization fold indistinguishable from noise. The double recognition of the hook is removed (`TryRecognizeNaNOperation`,
then `DecideNaNFold`). No other safe gain was found; the cost of about 2 % is kept and documented.

**Mutations (unit and Security suites).** The analysis without the unwrapping site (2 failures) or the short-circuit site (1), the
walk without the unary site (1), records regardless of the operands (1), an unbounded whitelist (1 + 2 Security), records keyed by
node only (1): all detected.

**Final review: the oracle.** P1: `t - t` is recognized by `ExpressionComparer.StructuralEqualsRaw` (the harness reaches it by
reflection, as its other raw checks), never by text: free parameters by reference, operators, types, methods and constant values
compared, no simplification, no user code; the inert domain is restricted to `double`/`float` parameters and constants combined by
ordinary method-less unchecked arithmetic of one type (an integral division, a checked operation, a conversion or a call is not
inert). P2: the constants of a chain are combined in the chain's type (a `float` chain in `float`), in collection order, the order
of the engine's aggregation; another order is a reassociation the S3 contract allows, and the oracle then states one admissible
result, a documented limit. Nineteen self-checks run with the campaign: the same parameter twice gives `0 / 0`, two distinct
parameters named `x` do not, and the observable call next to them stays in the reduction; an integral division and a checked
addition are not inert; `((xf + MaxF) + MaxF) - Infinity` is `NaN` in `float` and its `double` twin is not; `float` products and
subnormals overflow or underflow where `double` ones do not; signed zeros, `Infinity - Infinity`, `Infinity + -Infinity`,
`0 * Infinity`, explicit `NaN`, and a finite chain. P3: the eleven scenarios state a required fold (the aggressive mode must drop
exactly the oracle's region; the mathematical mode with trusted declarations must fold `NaN + Checked(x)`; every mode must absorb
the inert terms listed), and everything else is forbidden (no evaluation or exception may change). Mutations of the campaign, each
against four clean controls: the oracle comparing `t - t` by text (2 self-checks fail), `float` chains aggregated in `double` (3),
the mathematical mode dropping `Next()` (6 corpus anomalies, 10 scenarios), an unknown call dropped (2, 9), an argument exception
dropped (1 scenario), the required aggressive fold disabled for calls (8 scenarios, accepted as "unchanged" before P3), the required
mathematical derogation disabled (1), the required conservative absorption of a parameter term disabled (1): all detected, all
restored.

**Validation after the workstation was rebooted (2026-12-02).** The instability of 2026-11-30 to 2026-12-02 morning (antivirus
service crashing, the .NET runtime ending processes with `InternalError`, including the base harness on unchanged `master` code)
made the runs of that morning inconclusive; they are not counted. After a reboot, two full `comparer` and `stability` runs of the
base harness on `master` gave identical results without any crash, and no runtime `InternalError` occurred afterwards. Replayed on
the final code (4,000 seeds, 4,000 nested compositions, sets compared record by record):

| Campaign | Base `4b9a5c4e` | Branch | Difference |
|---|---|---|---|
| `terminate`, `comparer` | 0, 0 | 0, 0 | none |
| `converge` (70,745), `canon`, `diff`, `effects`, `s3` | 54, 19, 1, 1, 1 | the same records | none |
| `stability` free (`fixed@2` / `fixed@3` / `fixed@5` / L-3 cycles) | 175 / 3 / 1 / 52 | 94 / 1 / 0 / 52 | 84 resolved, none added, none left with a `NaN` |
| `stability` bound | 173 / 3 / 1 / 0 | 92 / 1 / 0 / 0 | 84 resolved, none added |
| `signs`, with and without the dual convention | 0 anomaly | identical records | none (0 bound association-dependent placement) |
| dual convention `converge` | gen#3391 `fixed@2`, gen#983 `fixed@5` | both `fixed@1`, gen#643 resolved | no new multi-pass case |
| first results changed | | `converge` 270 (267 held a `NaN`), `terminate` 241 (238) | the six `0 -> NaN` corrections kept |
| `effects` under the conservative, mathematical, trusted mathematical and aggressive modes | | 11 scenarios as expected, 19 oracle self-checks, 10 aggressive absorptions admitted | only the pre-existing `VALUE` anomaly |

Complexity: the 304 points of both checkouts have identical counters. DAG probes: 54 points, identical but `mdagnan` (transform
visits −25 %, structural visits to 2; `mdagnan` 20 completes); the same points are killed by the watchdog on both sides. Suites:
Release Unit 15,318 passed (1 pre-existing ignore), Security 516 (3 platform ignores), Functional 383; Debug Unit 15,318, Security
516, Functional 383. The Debug run first failed `SharedArithmeticDags_StayBounded`, a test of this review: on its 256 KiB stack the
larger Debug frames reach the engine's stack guard, a controlled refusal, which the test now accepts beside the visit budgets (the
other stack tests of the project accept it the same way).

Benchmarks (`run-campaign.ps1`, 33 scenarios, 5 rounds, after the reboot): allocations are deterministic and identical to the base
on every scenario without `NaN` (+8 B), and the `NaN` scenarios keep their gains (−17 % to −99 %, allocations divided as in §28.12).
The times of this run are not conclusive: the A/A copy of the base spread from −38.9 % to +13.4 % (background load on the
workstation), so the reference for the time cost without `NaN` remains the run of §28.12 (A/A −2.7 % to +1.2 %, branch +0.3 % to
+4.4 %, median about +2 %), which the review accepted.

## 29. The dual sign convention (mission DUAL)

Mission of 2026-12-02, base `master` `faad13a2` (#730 merged, #731 merged). The dual convention recommended by §25.9 is part of the
engine: in an additive canonicalization of the built-in simplifier, the sign of a subtracted product with an admitted direct
coefficient is carried by the coefficient, `a - (2 * x)` giving `a + (-2 * x)` and `a - (-2 * x)` giving `a + (2 * x)`. Added terms,
terms without an admitted coefficient, pinned terms and lone negations keep their representation; C2 is not part of the engine.
Code: `Utils/Expressions/ExpressionSimplifier.DualSignConvention.cs`.

### 29.1 Baseline and the experimental variant

Measured on detached worktrees of `faad13a2` (S5 campaigns 4,000 seeds and 4,000 nested compositions): anomalies `terminate` 0,
`inventory` 0, `converge` 54, `canon` 19, `comparer` 0, `diff` 1, `effects` 1, `s3` 1; stability free `fixed@2` 94, `fixed@3` 1,
52 L-3 cycles (46 of period 2, 6 of period 3), 2 `error@1`; bound `fixed@2` 92, `fixed@3` 1, no cycle; `signs` 102 records, 0
anomaly, 82 free association-dependent placements (L-3 ties), 52 distinct forms. These are the numbers of §28.15, checked again
rather than copied.

The experimental variant is the audit commit `a6e8c669` (the §25 patch replayed by the K/N/F, F3 and NAN missions), cherry-picked
on `faad13a2` without conflict; `S5_SIGN_VARIANT=dual` activated it (the effective variant printed by `signs` and `reference` read
`SignVariantDualEnabled=True`). Its recognition is `TryNegateProductCoefficient(anySign: true)`: a `Multiply` node (never
`MultiplyChecked`), neither operand opaque (type tests first), ordinary arithmetic with runtime provenance
(`IsOrdinaryBinaryArithmetic`), a direct `ConstantExpression` operand, left first, of the product's type; `short`, `int`, `long`
with `|c| > 1` and not the minimal value, `float` and `double` finite, not zero and not `±1`; the coefficient negated by
`TryNegateConstant`, only it replaced. It ran on every subtracted term after F2 (`OrientNegativeFactoredProducts`) and before F3
(`MergeOppositeFactorProducts`), `IsNegatedSum`, the keys and the sort, inside the `MergesMonomials` block (built-in type only),
pinned terms excluded. Replayed on `faad13a2`: every anomaly set identical to the base but stability (nested#3713 resolved free and
bound), 352 first `converge` results changed, no new multi-pass case or cycle, `signs` 0 anomaly with 28 distinct forms.

### 29.2 What the integration changes in the variant

The variant was integrated as it was, with four differences, each forced by a reproduction.

1. **The order of the terms (a complexity regression of the variant).** `ExpressionSimplifierComparisonMemoTests.NaturalActivation_UserCodeInvocationCount_MatchesBaseline`
   exceeded its budget (1,000,001 visits). The canonical order compares a product's coefficient by value, so the normalized terms of
   `2*T0 - 3*T1 - 4*x2 - … - 13*x11` sort as `-13*x11 < … < -3*T1 < 2*T0`: every new subtracted term goes to the head of its level
   and the terms that may reach user code (`T0`, `T1`, opaque carriers) to the tail. A chain refused by Flatten is simplified level
   by level, the binary rules of each level re-simplify the tail of the previous one, and with user code in that tail nothing is
   cached or memoized: 59,048 user `Equals` calls instead of 3 for 12 terms, 3^(n-2) (the P10/P15 limit of the families `o` and
   `r`). `master` already pays that price for the other placement of the same value class (`2*T0 + (-3)*T1 + (-4)*x2 + …`: 59,048
   calls, measured on `faad13a2`); the variant extended it to the commonest shape. The integration orders an added product whose
   admitted coefficient is negative as its magnitude subtracted (`GetDualOrderingKey`): the key compared is the key of `|c| * f`,
   derived from the term's own key in O(1) (`ExpressionCanonicalOrder.TryDeriveWithBinaryOperand` replaces the constant operand
   key; the factor is not keyed again), and the term sorts among the subtracted ones (`AnnotatedAdditiveTerm.OrdersAsNegative`, the
   tie-break `IsNegative` had). The position is a function of the value class, so the order stays equivariant, and it is the order
   the subtracted form had: both placements now cost 3 calls (`dualsubpos`, `r`/`o` families of 29.10).
2. **The orientation of a negated sum (N).** `(-(y / 0)) - ((2 * z) - (-2 * y))` gave `-((y / 0) + (2 * (z + y)))`, every other
   association of the same leaves `(0 - (y / 0)) + (-2 * (y + z))`. `SubstractionWithNegate` builds `-(q + P)`, and
   `TryOrientNegatedSum` keeps a negation whose inverted terms are all subtracted, reading the physical signs, while
   `IsNegatedSum`, which runs after the normalization, no longer sees them all subtracted. An inverted term carrying an admitted
   coefficient now counts as added (`CarriesDualSign`), so both decisions agree (the mechanism N of §25.12 in a shape the ten
   placements do not hold; pinned by `DualConvention_IsIndependentOfAssociation`).
3. **The placement.** The normalization runs after F3 instead of before it, the placement the mission asks to study: F3 relates
   opposite sums with signed coefficients whatever their physical sign (§27.3), builds its merged term with a positive magnitude,
   and every cancellation and orientation is decided on the source representation before any sign moves. Measured on the final
   code with the call moved before F3: identical anomaly sets in every S5 campaign, identical `signs` records, and not one of the
   70,745 first `converge` results differs; the placement after F3 is kept as the one that revisits no decision of F3.

4. **A construction site of the binary rules (found by the `dualfactored` family, phase U).** `q - 2*(x1 + z) - 2*(x2 + z) - …`
   (a refused chain of subtracted factored products) was a fixed point after one call on `master` and needed a second call from
   five terms on under the variant (n = 32: 154,705 visits instead of 34,803, 134,924 comparer simplifications instead of 10,788).
   On `master` a level met `(-(2 * u)) + (-(2 * v))`, and `AdditionWithNegate` gave `-(2 * u + 2 * v)`, factored in the same call;
   under the convention the canonical product is `-2 * u` while a factoring rule still writes its lone result `-(2 * v)` (C2 is not
   part of the engine), so the level met `(-2 * u) + (-(2 * v))`, which `AdditionWithNegate` rewrote as `(-2 * u) - (2 * v)`: no
   binary rule relates `-2` and `2`, the finalization gave the canonical `(-2 * u) + (-2 * v)`, and `AdditionOfEqualsElements`
   factored it only at the next call (the §20.3 mechanism: equalized coefficients factored one call later). The two
   `AdditionWithNegate` rules now build `a + ((-c) * s)` when `a` and `c * s` are both products with an admitted coefficient
   and the coefficient of `a` is `-c` (`TryAddOppositeProduct`): the sum then holds two equal coefficients, the form the
   canonicalization gives the same terms, and the factoring rule meets it in the same transformation. Two restrictions, each
   measured: applied to any `a`, the sum went through other addition rules than the difference did, and the collection order of
   tied free parameters changed between the anchored and the level by level treatments (`ExpressionSimplifierFlattenAnchoredTests`,
   second pass); applied when the coefficient of `a` is `c`, it turned a difference of equal coefficients, which
   `SubstractionOfEqualsElements` factors, into a sum of opposite ones, which nothing factors (nested#80: `1E+300` became
   `(-1E+300 * x) + (1E+300 * (1 + x))`; gen#187, gen#442, gen#3891 alike). Exact as the normalization (§29.5), same evaluations
   in the same order, built-in type only.

The switches of the variant (`SubtractedCoefficientNormalizationDisabled`, `NegatedCoefficientAbsorptionDisabled`,
`SignVariantV1Enabled`, `SignVariantC2Enabled`, `SignVariantDualEnabled`, `SignNormalizationDisabled`) and the code of V1b, V1, C1
and C2 are not in the engine. One internal thread-static switch remains, `DualSignConventionDisabled` (false by default, audits and
tests only, not an option).

**A rejected alternative.** Exempting a term left alone (to keep `-(2 * x)` for `0 - (2 * x)`) was implemented and measured: it
broke `ExpressionSimplifierFlattenTests.EveryGrouping_GivesTheLevelByLevelResult`, `(1 - (2 * d)) - 1` giving `-(2 * d)` collected
flat and `-2 * d` level by level (the inner level, of two terms, normalized it first). A decision that depends on the number of
terms of a level is a partial normalization in the sense of §25.5; it was withdrawn.

### 29.3 The normalization

A physical term is `τ = (σ, c, f)`, its value `σ · c · f`. The convention is `ν(-, c, f) = (+, -c, f)` for an admitted `c`, and the
identity otherwise; `N(σ, c, f) = (-σ, c, f)` is the inversion the collection applies to a subtracted or negated group.

- **Idempotence** `ν ∘ ν = ν`: `ν` never rewrites an added term. Measured on the engine: a second call of every result of
  `DualConvention_IsIdempotent` normalizes no term (`DualNormalizedTerms = 0`), and the corpora find no new multi-pass case (29.7).
- **Commutation** `ν ∘ N ∘ ν = ν ∘ N`: for an admitted `c` both sides give `(+, -σc, f)`. This needs the admission to be closed
  under negation: every condition is symmetric (finiteness and the magnitude of floating-point values, `|c| > 1` for the integers),
  and the only integer whose negation is not representable, the minimal value, is its own negation and is refused, while
  `MinValue + 1` and `MaxValue`, each the negation of the other, are admitted. An inversion therefore never moves a term from an
  admitted class to a refused one (the V1b defect). `DualConvention_CommutesWithGroupInversion` (one, two and three nested groups,
  two negations, both signs of the coefficient and of the net sign, free and bound).
- **Beyond the local property.** The commutation is necessary, not sufficient (§25.5): every decision taken on physical signs before
  or beside the normalization must agree with it. The audit of 29.4 found one that did not (N, fixed above); the others read logical
  signs. Association independence, permutations, grouped against level by level, values and types are measured separately (29.6).

### 29.4 Recognition, domain and placement

**Recognition** (`TryFindDualCoefficient`): the conditions of the variant, unchanged. A coefficient is searched for among the two
direct operands of the product only; a product whose canonical form has a direct coefficient is recognized (`x * (2 * y)` is
canonicalized as `2 * (x * y)` before any additive canonicalization), a quotient, a power, a sum or a nested product is never
decomposed, nothing is walked, no budget is consumed. The reconstruction (`TryNegateDirectCoefficient`) replaces the constant only,
the other operand keeping its instance, its side and its multiplicity (a shared factor stays shared); `Expression.Multiply` builds
the same method-less unchecked operator of the same type.

| Coefficient | Admitted | Reason |
|---|---|---|
| `short`, `int`, `long` with `\|c\| > 1`, `MinValue + 1` and `MaxValue` included | yes | negation exact (modular, `short` truncated as the node computes it) |
| `float`, `double` finite, not `±0`, not `±1`, subnormals and `±MaxValue` included | yes | negation exact (sign bit) |
| `±0` | no | folded or kept by the rules that own a product by zero |
| `±1` | no | never kept by a canonical product (`-1 * t` is a negation, `1 * t` not canonical) |
| infinities, `NaN` | no | owned by the finishing of mission B and the `NaN` fold |
| integral `MinValue` | no | its negation wraps to itself (and the class is closed: refused both ways) |
| `decimal` | no | its multiplication may throw; outside the inert products of the boundary |
| unsigned, nullable, enumeration, boxed or `object`-declared, user numeric types | no | no ordinary negation, lifted, or not the product's type |
| `MultiplyChecked`, custom or impersonated operator, lifted product, opaque operand | no | refused before any member of the operator is read (A-10) |

The exclusions are the variant's; none breaks the closure under negation, and a refused coefficient keeps the historical form whatever
its sign (`DualConvention_PreservesNonAdmittedCoefficients`, `DualConvention_BoundaryValuesAreExact`).

**Placement** in `CanonicalizeAdditiveTerms`: `SplitPinnedTerms`, zeros, `AggregateAdditiveConstants`, `TryAbsorbAdditiveNaN`,
`MergeIdenticalMonomials`, `FactorCommonFactors` (when the factoring policy allows it), `NegateSubtractedConstant`,
`OrientNegativeFactoredProducts` (F2), `MergeOppositeFactorProducts` (F3), **`NormalizeSubtractedCoefficients`**, `IsNegatedSum`, the
keys (`GetCanonicalKey` on the rebuilt product, a new instance, never the key of the product it replaces), `GetDualOrderingKey`, the
sort, the grouping and the reconstruction. Pinned terms never reach it; a derived simplifier never runs it (the whole block is
`MergesMonomials`, the historical canonicalization a derived simplifier keeps).

**Interactions.**

- **K** (`TryFoldFactoredCoefficient`, `CanonicalizeFactoredCoefficient`, `AggregateFactoredCoefficient`, `HasFewCoefficientTerms`,
  `IsSubtractedCoefficient`): unchanged. `IsSubtractedCoefficient` and the `allNegative` group of the global factoring decide on the
  logical signs of residues and agree with each other (a group of subtracted residues becomes the subtracted product of a positive
  sum, which has no direct coefficient, so the convention never applies to it); the bounds of 16 terms and 32 visits and the
  diff#3627 gate are untouched. gen#643 stays a fixed point after one call.
- **N**: `IsNegatedSum` runs after the normalization, so a sum is negated as a whole only when its terms are all subtracted and none
  carries an admitted coefficient; `TryOrientNegatedSum` now takes the same decision (29.2). `BuildNegation`, `BuildOrientedNegation`,
  `TryFoldNegation`, the two `SubstractionWithNegate` and `NegateWithSubstraction` are unchanged: the lone negation of a product
  keeps its node (C1 and C2 are not part of the engine). The two `AdditionWithNegate` rules add the opposite product of a pair of
  admitted products instead of subtracting it (29.2, item 4); every other operand keeps the historical difference.
- **F1/F2**: F1 still extracts the magnitude; F2 orients a subtracted product of a mixed sum before the normalization and is never
  revisited (an added product of a mixed sum with a negative coefficient, which F2 does not orient, is left as F2 leaves it, the
  documented limit of §26.4). The final cancellation of structurally equal occurrences (`CollectUncancelledTerms`) runs after the
  normalization; it groups the products of one factor by the magnitude of their coefficient and cancels them by their value sign
  (29.14.4: before the review, a factor the monomial merge does not take lost its cancellation).
- **F3**: runs before the normalization, on the representation it was designed for; Same / Opposite / Different, the
  orientation-independent signature, the bounds (8 groups, 16 terms) and the refusals are unchanged. The three shapes F2 left
  unmerged (`((q - t) - t) + t`, `(q - (t + t)) + t`, `(q + t) - (t + t)`, `t = 2 * (x - y)`) give the structure of `q - t`, and
  `(4 * (y - x)) + (2 * (x - y))` gives `2 * ((0 - x) + y)` (`DualConvention_PreservesOppositeFactorRecognition`).
- **NAN**: `TryAbsorbAdditiveNaN` runs before the merges and the normalization, `CanAbsorbIntoNaN`, the refusal records and the
  priority recognition are unchanged; a `NaN` coefficient is never admitted. gen#983 and gen#3391 stay fixed points after one call in
  the conservative mode (29.8).

### 29.5 Numeric and security guarantees

- **Values.** `a - (c * t)` and `a + ((-c) * t)` are the same ring element on the signed integers and the same bits on IEEE-754
  numbers (a subtraction is the addition of the negated operand; `(-c) * t` is `-(c * t)` bit for bit), a `NaN` product keeping the
  sign and payload IEEE-754 leaves unspecified. `DualConvention_BoundaryValuesAreExact` compares bit for bit on `double` and `float`
  (subnormal, `±MaxValue`, `1e300`, `0.5`) and exactly on `short`, `int`, `long` (`MinValue + 1`, `MaxValue`, `±2`, operands at the
  limits). No new latitude: S3 is not used.
- **Effects.** Only inert terms are rewritten; the factor is evaluated once, after the constant as before; no evaluation is added,
  removed, duplicated or moved; no exception can be added or lost (unchecked integer and IEEE-754 operators); the type is unchanged.
  `DualConvention_PreservesPinnedEvaluations` (Security): a getter with an effect, observable calls, a throwing call, a function that
  may throw, an assignment, in subtracted products next to normalized ones, under five policies (default, trusted declarations,
  aggressive, permissive, aggressive `NaN`) and two argument sets: same value, same evaluation log, same exception.
- **Hostile code.** `DualConvention_RejectsHostileOperators` (Security): an armed extension node as factor or as coefficient, an
  impersonated operator method, a call of an impersonating method, checked and lifted products: the engine reads no member of the
  extension and no member of the impersonating methods beyond what the engine without the convention reads, and gives its result.
- **Threads and re-entrance.** `DualConvention_IsIsolatedPerThreadAndReentrant` (Security): 16 parallel operations, half with the
  switch off, each with the result of its own switch; the switch is restored. A simplification run from a user `Equals` during a
  simplification belongs to that operation chain, which can run user code, so it keeps the historical canonicalization whatever the
  switch (the user-code guard of 29.14.2).
- **User code.** An operation whose input holds a constant whose comparison may call user code keeps the historical
  canonicalization, nested operations included, so the user calls the engine makes during the simplification (their number, order,
  receivers, arguments, answers and exceptions) are those of `master` (29.14.2).

### 29.6 Equivariance (phase P)

**`signs`** (9,660 trees, 480 placements, free and bound), base against branch, records compared one by one: the same 102 records
(82 association-dependent placements, all free, the L-3 ties of §25.11; 20 summary records), 0 bound association-dependent
placement, 0 unstable tree, 0 value mismatch, 0 S3 latitude case, 0 grouped/levels difference. The distinct forms fall from 52 to
28: with bound parameters every set gives one form, except `int {a, MinValue c, d}` (2, the refused coefficient, as on `master`).

**The ten placements of §25.12** (`DualConventionResidues_GiveOneStructure`, free and bound): one structure each. Placements 4 and 5
(`{a, b/e, -2c, -3d}` p3 and p21), which gave two different texts on `master` (`(-2 * c) + (0 - (3 * d))` and
`(-3 * d) + (0 - (2 * c))`), now give the same text `a + ((b / e) + ((-2 * c) + (-3 * d)))`.

**Grouped corpus** (`ExpressionSimplifierGroupedQuotientChainTests.SeededCorpus_GivesTheHistoricalStructure`, 3,000 seeds, one and
two passes, every policy on a tenth of them): identical to the level by level treatment; seeds 1346, 1973 and 2385 included
(`GroupedCorpusSeeds_GiveTheLevelByLevelStructure`).

**Association and permutations** (`DualConvention_IsIndependentOfAssociation`): every left comb, right comb and balanced tree of every
order of four signed term sets (a refused chain, an admitted one, the chain of the mechanism N, `{b/e, -2x, -2y, -2z}`; 72 trees
per four-term set, 18 for the three-term one), bound: one structure each. On `{b/e, -2x, -2y, -2z}` `master` gives two forms (`(b / e) + ((-2 * x) + (0 - (2 * (y + z))))`
for the balanced tree); the branch gives one.

### 29.7 Convergence (phase Q)

| | Base `faad13a2` | Branch |
|---|---|---|
| `converge` first results changed | | 383 of 70,745 |
| new multi-pass cases, free / bound | | 0 / 0 |
| multi-pass cases removed | | 2: gen#402, nested#3713 (free and bound) |
| stability free: `fixed@2` / `fixed@3` / L-3 cycles | 94 / 1 / 52 | 92 / 1 / 52 (same cycle records) |
| stability bound: `fixed@2` / `fixed@3` / cycles | 92 / 1 / 0 | 90 / 1 / 0 |
| gen#643, gen#983, gen#3391 | fixed points after one call | unchanged |
| gen#2611, gen#699 (the V1 residues) | not multi-pass | not multi-pass |
| `NaN` among the multi-pass cases | none | none |

No local history was needed: no cycle appeared, so none was traced within a level. The `reference` campaign (branch against the
convention switched off, 145,206 cases, the 40 points of the new `dual*` families included) classifies 8 changed results that are not fixed points (`gen#235`, `gen#243`, `gen#1830`,
`gen#3750`, `gen#3771`, `nested#3663`, `diff#1387`, `diff#3923`): each one is already not a fixed point with the convention off
(`h ≠ f`), and its second call moves the same terms (L-3 ties and the pre-existing `fixed@2` cases), with the signs in the
coefficients; every other changed result (713 of 721) is a fixed point, the 33 changed points of the `dual*` families among them.

### 29.8 Global campaigns (phase R)

Branch against base, the sets of anomalies compared record by record, under the four historical `NaN` configurations and the
permissive policy:

| Configuration | `terminate`, `comparer`, `canon`, `diff`, `effects`, `s3` | `converge` | stability free / bound | new multi-pass |
|---|---|---|---|---|
| Conservative (default) | identical records | identical records (54), forms of 2 L-3 cycles printed with the new signs | 2 resolved, none added | 0 |
| Mathematical | identical records | identical records | 2 resolved, none added | 0 |
| Mathematical, `TrustDeclarations` | identical records | identical records | 2 resolved, none added | 0 |
| Aggressive `NaN` | identical records; `effects`: 10 admitted `nan-absorbed` seeds, 11 `NaN` scenarios and 19 oracle self-checks as expected | identical records | 2 resolved, none added | 0 |
| Permissive (`trust,aggressive`) | identical records (`comparer` 20, `diff` 46, `effects` 3, the anomalies of that policy on `master`) | identical records | 2 resolved, none added | 0 |

In every configuration the first results that hold a `NaN` and change keep their `NaN` decision (a power of `NaN`, never folded, whose
exponent now carries its sign in a coefficient: `(NaN ** (-1E+300 * z)) ** 2`). Expected changes of representation, classified apart:
the signs moved into the coefficients, the flat sums the alignment of N gives where `-(…)` was kept, and the order of the magnitudes.

### 29.9 Mutations (phase T)

Each mutation applied alone to a dedicated worktree, the targeted Unit classes (241 to 261 tests: the dual, sign, chain, opaque,
memo, flatten, anchored, binary-finishing and refused-suffix classes) and Security classes run, the file restored:

| Mutation | Unit failures | Security failures |
|---|---:|---:|
| M01 only negative coefficients normalized | 71 | 2 |
| M02 only positive coefficients normalized | 48 | 0 |
| M03 the coefficient not negated (sign dropped) | 61 | 0 |
| M04 the additive sign kept after negating the coefficient | 93 | 0 |
| M05 non-finite coefficients admitted | 2 | 0 |
| M06 checked and custom operators admitted (`MultiplyChecked` accepted, `IsOrdinaryBinaryArithmetic` removed) | 0 | 1 |
| M07 the normalization before the cancellations (right after the `NaN` fold) | 8 | 0 |
| M08 the normalization after the keys (on the signed terms of each group) | 8 | 0 |
| M09 C2 (the negation of a lone product absorbed into its coefficient) | 12 | 1 |
| M10 the provenance guard lost (`IsOrdinaryBinaryArithmetic` removed) | 0 | 1 |
| M11 the opacity guard lost | 0 | 1 |
| M12 the order of the magnitudes lost | 32 | 0 |
| M13 the alignment of N lost (`CarriesDualSign` inverted) | 1 | 0 |
| M14 the construction of `AdditionWithNegate` lost (`TryAddOppositeProduct` never applies) | 1 | 0 |
| M15 the construction applied to any operand | 2 | 0 |
| M16 the construction applied whatever the coefficients (the equal-coefficient restriction lost) | 1 | 0 |
| M17 the construction applied to derived simplifiers and with the convention off (its guard lost) | 1 | 0 |

Every mutation is detected; none is kept. M06, M10 and M11 were first **masked**: on every path of the engine a checked product, a
custom or impersonated operator and an opaque operand are pinned (C-06) or refused by the canonicalization before they reach the
recognition, so no end-to-end test saw the guards (0 failure, measured twice, the second time with a declared deterministic custom
operator under trusted declarations and no preserved exception). The guards are defense in depth; they are now tested directly
(`DualConvention_RecognitionRefusesHostileProducts`, through the internal hook `RecognizesDualCoefficient`: a checked, custom,
impersonated or lifted product and an armed extension operand on either side are refused without reading the extension or calling
the impersonating method). M07 was replayed once: its first insertion point matched several methods and did not compile. M14 to M17
were run on the final code; a first run of M14 replaced the guard by an empty line (an operator precedence error of the mutation
script, `,` binding tighter than `+` in a PowerShell array), which is M17, and was replayed.

### 29.10 Complexity and performance (phase U)

**The 304 complexity points of §28.12** (`measure`, limits lifted, deterministic counters), base against the final branch: 276 points
with every work counter identical (visits, structural visits, comparer simplifications, rule applications, user calls), 28 lower,
none higher, no outcome changed. The lower ones are the P15/P16 families whose head is opaque (`z`, `e`, `k`: the canonical sums no
longer hold `0 - t` groups the comparer probes and `AdditionWithNegate` re-entered, `z16` 1,112,689 → 3,110 visits and 785,104 →
3,646 comparer simplifications, `e`/`k` alike, sizes 20 now within the time limit) and `o` (a subtracted chain of opaque terms,
`o8` 363,377 → 13,937 visits, 7,813 → 729 user calls, the cost `r` already had; `o12` and `o14` now within the limit, still
3^(n-2) user calls, the pre-existing class of §26.8). The same counters were measured on the code before the construction
correction of 29.2 (item 4): identical.

**DAG probes** (`run-dagprobe.ps1`, sizes 4–16, 60 s): 40 points common to both runs, every outcome, visit count, node count and size identical; the points present on one side only (`mdagopaque` 16 on the base, `mdaglong` 8 and `mdagq` 16 on the branch) are the largest sizes, stopped by the watchdog of one run or the other on a loaded workstation (both runs shared it with other campaigns), as in §27.12.

**Families** (`measure` and `profile`, sizes 4–32): 35 families, base against the final branch, the work counters compared point by point (visits, comparer simplifications, rule
applications, user calls):

| Families | Work counters | Fixed point | Notes |
|---|---|---|---|
| `dualsubpos`, `dualsubneg`, `dualmix`, `dualnocoef`, `altsign`, `negcoef`, `negprodsum`, `sharedneg`, `mixsign`, `negsum`, `subneg`, `knfpos`, `knfopp`, `knfsharedsum`, the eight F3 families, `nanabs`, `nanpow`, `dagfactor`, `bfsumcoef` | identical at every size | unchanged (`dagfactor` and `bfsumcoef` are not fixed points on `master` either) | smaller outputs where signs moved (`dualsubpos` 32: 189 → 127 nodes) |
| `dualshared`, `dualquot`, `dualinv`, `knfneg`, `dualfactored` | lower at every size | yes / yes | `dualquot` 32: 67,321 → 32,391 visits; `knfneg` 32: 2,858 → 2,242; `dualfactored` 32: 34,803 → 29,232 (154,705 and not a fixed point before the construction correction of 29.2) |
| `o` | lower | yes / yes | `o8` 363,377 → 13,937 visits, 7,813 → 729 user calls; sizes 10 and 12 now within the limit |
| `r`, `p`, `B` | identical (the points of the 304-point campaign above; their family runs were stopped to free the workstation for the benchmark) | unchanged | |

The normalization counters of the profile (`DualNormalizedTerms`, `DualKeptTerms`) are linear in the terms of each canonicalization
(`dualsubpos` 32: 31 products normalized; `dualnocoef` 32: 0 normalized, 6,542 subtracted terms examined and kept, one type test
each); `dualinv` 32 normalizes 527 terms over its 32 nested inversions, against 46 kept.

**Benchmark** (`run-campaign.ps1`, 32 scenarios, 5 rounds, baseline `faad13a2`, its A/A copy, the branch). The times are **not
conclusive**: the A/A copy of the baseline spread from −21.7 % to +25.9 % (the workstation had run campaigns all afternoon), so no
time gain or loss is claimed. The allocations are deterministic:

| Scenario | Baseline B/op | Branch B/op | |
|---|---:|---:|---|
| `dualsubpos16x2` (two calls) | 2,407,987 | 120,933 | −95 %: the second call finds a fixed point |
| `dualquot16` | 12,571,880 | 7,691,921 | −39 % |
| `dualinv8` | 502,196 | 373,042 | −26 % |
| `dualfactored16` | 8,244,353 | 6,902,475 | −16 % |
| `dualshared16` | 152,098 | 149,141 | −2 % |
| `dualsubpos16` | 58,005 | 62,232 | +7 % |
| `dualmix16` | 56,533 | 58,645 | +4 % |
| `negconst8` | 163,835 | 181,701 | +11 % |
| `knfnegsum8` | 83,162 | 103,010 | +24 % |
| the 23 other scenarios (`scalar`, `binary`, F3, K/N/F, mission B, M4, `NaN`, DAG, `dualsubneg16`, `dualnocoef16`) | | identical (±8 B) | |

The increases are the price of the representation, linear in the terms: a normalized product is a new node, keyed afresh by
every canonicalization that collects it (the C3a table reuses the key of an instance; the historical subtracted product kept its
instance from level to level), and an added product with a negative coefficient derives its magnitude key (one constant key and
one binary key node). The visit counts of these scenarios are identical or lower (above); no new complexity class.

### 29.11 Tests (phase O)

- `ExpressionSimplifierDualSignConventionTests` (Unit, `S5-Audit`, 27 cases): the four placements with both coefficient sides,
  refused and admitted chains; the examples of the contract; idempotence (no normalization at the second call); commutation with one,
  two and three inversions; association and permutations (72 trees per four-term set, bound); shared products and copies cancelled; K, F2/F3
  and `NaN` (three modes) preserved; the excluded domain; bit-exact boundaries on five types; no C2; the order of the magnitudes; the
  switch per thread; the comparer (the two placements equal and hashed alike, opposite values distinct).
- `ExpressionSimplifierDualSignConventionSecurityTests` (Security, 6 cases): hostile operators and nodes (end to end, under a negated
  sum, under every policy, and the recognition itself through its test hook), pinned evaluations under five
  policies, resources (linear normalization counts, a structural budget within a constant factor of the engine without the
  convention on 200-term chains, a 2,000-level product on a 256 KiB stack, a 2^24-occurrence additive DAG refused by the budget,
  clean reuse after a refusal), concurrency and re-entrance.
- The 39 characterizations of `ExpressionSimplifierSignEquivarianceTests` pass; the expected texts of placements 4 and 5 are the one
  text of the dual. The four free L-3 cycles of K/N/F (`FreeParameterCycles_AreStableWhenBound`) pass unchanged.
- The existing classes whose forms the convention changes keep every expectation of `faad13a2` on the historical engine
  (`HistoricalSignConvention`) and assert the forms of the convention next to them; the user-call expectations of the P15 scenarios
  are those of `faad13a2` with the convention on (the user-code guard). The classification and the list are in 29.14.1; the first
  version of this pull request had replaced the historical expectations instead, which the review rejected (AGENTS.md).
- `ExpressionSimplifierDualSignConventionReviewTests` (Unit, review obligations, 12 cases) and two Security cases of the review
  (29.14).

### 29.12 Remaining limits

- **Lone products.** The negation of a source product keeps its node (`-(2 * x)`, `-(-2 * x)`), and so does the negation of a sum
  reduced to one product with a negative coefficient: `-((-2 * x) - (2 * y))` keeps `-(-2 * (x + y))` (`master`: `2 * (x + y)`).
  A factoring by a binary rule (`(-2 * (x + y)) + (-2 * z)`) gives `-(2 * S)` where a canonicalization gives `-2 * S`. Folding
  either is C1 or C2, out of the mission; a separate mission would decide the representation of lone products.
- **Merged monomials of a mixed sum.** `2*(x - y) - 4*(x - y)` gives `-2 * ((0 - y) + x)` and `4*(y - x) + 2*(x - y)` gives
  `2 * ((0 - x) + y)`, as on `master` (F2 does not orient an added product, §26.4).
- **Derived simplifiers** keep the historical canonicalization (`MergesMonomials`), hence `0 - (2 * x)`.
- **User code.** A tree holding a constant whose comparison may call user code keeps the historical canonicalization, even where
  that constant is never compared (29.14.2): its canonical form depends on the presence of such a constant, and the opaque families
  keep the costs of `master` (`z`, `e`, `o`: 29.14.2, consequences). The arbitration is open.
- **L-3** is not resolved: 82 free association-dependent placements of `signs` and the 52 free cycles are the ties of free
  parameters, unchanged.
- The `-(sum)` residue of §17 (a negation of a sum whose terms are all added) is unchanged.

### 29.13 Suites and CI

On the final code: Release and Debug, Unit 15,372 passed (1 pre-existing ignore), Security 526 passed (3 pre-existing
platform ignores), Functional 383 passed; no test ignored by this mission. Both harnesses (`ExpressionSimplifierAudit`,
`ExpressionTracingBench`) build. The CI result of the final commit is recorded in the pull request (29.14.7).

### 29.14 Review of the pull request (round 1)

The review of `16df7dd7` validated the architecture (normalization after F3, local recognition, admission closed under negation,
magnitude ordering, derived keys, N alignment, the targeted construction site, no exemption of lone terms, C1 and C2 out of scope)
and asked for the corrections below. Production changes: `87f7772f` (and an equivalent lookup of the numeric types in `ExpressionUserCodeReach`); tests: `bce9f9ba`.

#### 29.14.1 The historical expectations (P1.1)

The first version had replaced the expectations of nine existing classes by those of the convention. They are restored: every
historical assertion of `faad13a2` runs on the historical engine through `HistoricalSignConvention` (the switch of this mission,
the previous value restored in `finally`, no other mechanism switched off), next to the assertion of the convention, which every
other check keeps exercising. The historical values are those of `faad13a2` (copied from its sources, not re-measured: they pass
because the switch gives `master`, 29.8).

| Class | Category | What is asserted now |
|---|---|---|
| `ExpressionSimplifierAdditiveSignTests` | 1 (representation) | `SignMatrix_IsPinned`, `Associations_ArePinned`, `CompetingForms_AreDocumented` restored as on `faad13a2` (historical engine); the dual matrix, associations and unification are the new `*_DualConvention_*` / `CompetingForms_AreUnifiedInSums` (which also records that the public comparer now identifies `x + (-2 * y)` and `x + -(2 * y)`: its contract is unchanged, it compares the simplified forms) |
| `ExpressionSimplifierNumericChainGrowthTests` | 1, 2 (comparer work) | forms, digests and typed chains: historical and dual columns; `Subclass_*`: the historical engine's tree; `NonInertChains_*`: 2,720 everywhere on the historical engine, dual 2,720 / 414 / 8 / 8 (29.14.2); the P16 user-call scenarios (`OpaqueNegatedAddition_*`): the values of `faad13a2`, convention on |
| `ExpressionSimplifierAdditiveCanonicalizationTests` | 1, 2 (zeros, nodes) | family B: the historical form, n − 1 zeros and 6n − 3 nodes on the built-in historical engine and on a derived simplifier; the dual form, no zero and 4n − 1 nodes |
| `ExpressionSimplifierOpaqueConstantInvariantTests` | 3 (user calls) | the file of `faad13a2`, unchanged, convention on (the guard); the two chains whose opaque value is a plain `object` (not user code) assert both engines; `UserCalls_AreThoseOfTheHistoricalEngine` (10 behaviors); `UncomparedOpaqueTerm_*`: see 29.14.2 |
| `ExpressionSimplifierBinaryFactoringFinalizationTests` | 1 | the reference H and the second calls of `faad13a2` on the historical engine, then the dual ones; `Nested3674AndNested3002_AreFixedPointsOnMaster_*` keeps its name and its historical assertions |
| `ExpressionSimplifierRefusedSuffixFactoringTests` | 1 | nested#1179 reduced and the signed coefficients: both engines |
| `ExpressionSimplifierFactoringSignConsistencyTests` | 1 | `SignedPairs_*` and `NegatedLeafMinusGroup_*`: both engines; `Switches_RestoreMasterPerMechanism` runs its references on the historical engine through the helper |
| `ExpressionSimplifierFactoringConsistencyTests` | 1 | the three `-(2 * (x + y))` of `faad13a2`, then `-2 * (x + y)` |
| `ExpressionSimplifierSignEquivarianceTests` | 1 | the ten placements carry a historical and a dual text (placements 4 and 5 differ) |
| `ExpressionSimplifierObservedComparisonMemoTests` (review) | 3 | `UncomparedOpaqueTerm_CostsTheSameAsSafeControl`: the equality on the historical engine; the convention on, the opaque chain costs its control on the historical engine (29.14.2) |

Category 3 (an observable behavior of the simplifier itself) is the user calls only; its new expectations are listed for
validation in 29.14.2.

#### 29.14.2 User calls made during the simplification (P1.2)

**A and B.** The evaluations of the produced tree (A) never changed: on every scenario below that produces a tree, its value is the
source's. What changed is B, the user code the engine calls while simplifying (a constant's own `Equals`, through the comparer).

**The contract.** The public remarks of `ExpressionSimplifier` ("User code during simplification") say that user code can run
while simplifying, that its exception propagates, and that the factor cache, the comparison memo and the observed memo are designed
to keep the number and order of those calls exactly as an uncached comparison would. That sentence binds the caches (an
optimization must not change the calls: S5 P3 round 6, P9, P15, P19d), not every rewrite. But the project has treated a change of
the user calls as a contract decision: P15 lists the ways to reduce them as "a contract change, not an optimization", each to be
proposed separately; `BehaviorAnalysis.md` says the policy options change "the number of user calls, so it needs its own contract
decision"; and no rewrite mission had changed the pinned sequences (ETC R1b changed the reads of extension nodes under the explicit
compatibility entry C-06). So the exact preservation is not a public guarantee, nor a security obligation (those are the budgets,
the propagation of exceptions and the absence of swallowed calls, all kept), but an invariant the project keeps unless a decision
changes it, and the P15 tests are its characterization. The first version changed it silently.

**Reproductions** (`callprobe`, 171 scenarios: 15 behaviors of `Equals` (reference, asymmetric, non-transitive, call-count
dependent, receiver dependent, throwing at the 1st, 2nd, 5th, 17th, 40th or 100th call, throwing for one receiver, re-entrant
simplification of an opaque or a plain tree, re-entrant comparison) × 8 chain shapes, the mixed chain, the P16 negated addition and
the public comparer; each call logged with its receiver, argument, answer or exception and the engine frames):

| Engine | Identical to `master` | Call log differs | Exception differs | Re-entrant results differ | Produced values differ |
|---|---:|---:|---:|---:|---:|
| switch off | 171 | 0 | 0 | 0 | 0 |
| `16df7dd7` (convention) | 61 | 96 (51 fewer calls, 1 more) | 37 | 24 | 0 |
| ablation: no normalization | 171 | 0 | 0 | 0 | 0 |
| ablation: signed order instead of magnitude | 53 | 114 (49 fewer, 13 more) | 48 | 25 | 0 |
| ablation: no N alignment | 64 | 93 | 37 | 24 | 0 |
| ablation: no construction site | 61 | 96 | 37 | 24 | 0 |
| review (the guard below) | 171 | 0 | 0 | 0 | 0 |

The cause is the normalization alone; the magnitude order limits it (without it, 13 scenarios call more), N and the construction site
play no part here. The first divergence is the second call of a descending chain (`d0~d1` then `d1~d0`) and the 28th of an ascending
one (level 4): the level the canonicalization rebuilt is `(-c * f) + R` instead of `(0 - (c * f)) + R`, so the next level is an
addition met by `AdditionOfEqualsElements` instead of a difference met by `SubstractionOfEqualsElements`, whose probes compare other
pairs, in the other order. The changes the review listed follow from it:

- `1,563 → 243`, `444 → 324` (81 nested simplifications of 4 calls), `3,127 → 487`: the subtracted chains got the cost of the added
  ones (3^(n − 2) per level structure: 243 for seven terms);
- `m0~m1 → m1~m0` and the exception `m0#2 → m1#2`, `t0~t3#40 → t4~t0#40`: the receiver and the argument swapped (the rule and its
  probe order changed), so a stateful or a receiver-dependent `Equals` answered or threw for another receiver; with a receiver that
  throws, the convention raised exceptions `master` never raised (`throwReceiver3`: 4 scenarios), and the reverse;
- the exception expected at the 400th call never came: the convention made 135 calls;
- the digests hash these sequences and the trees.

**The correction: the user-code guard.** `ExpressionResourceBudget.UserCodeReachable` decides, once per public operation and on first
use, whether the operation can run user code (`ExpressionUserCodeReach`): its input holds a constant whose comparison or hashing may
call user code, a value of a type overriding `Equals` or `GetHashCode` (a record included), a structure other than a primitive or
`decimal` (its inherited `Equals` compares its fields with their own methods), or an extension node, never read. Numeric-declared,
`null`, known-safe values (`string`, `bool`, `char`, enumerations), primitives, `decimal` and values with the equality of `object`
(a closure, a plain object) do not count. In such an operation every mechanism of the convention declines (the normalization, the
magnitude order, the N alignment, the construction site, the grouping of 29.14.4); `DualSuspensions` counts it. The decision
belongs to the operation chain: a nested operation inherits it when the enclosing one can run user code, whoever starts it (a rule,
a comparison or the user code itself: a public call made from a constant's `Equals` gets the historical form, as on `master`, and
its budget is the shared one); a nested operation inherits a negative decision only from an engine instance of the exact built-in
types (their nested inputs are parts of the enclosing trees); under a derived instance it decides on its own input. The walk is
iterative, visits each distinct node once, reads no member of an unknown node, consumes no budget (the budgets stay those of
`master`) and runs only when a term the convention would rewrite or reorder exists. The 171 scenarios are identical to `master`
(table), and so are the P15/P16 tests of `faad13a2`, convention on.

**Consequences, for validation.** The guard is exact; its price:

1. The canonical form depends on the presence of such a constant, even one never compared: `100 * opaque - 3 * x1 - …` keeps
   `0 - (3 * x1)` while the same chain over a known-safe constant gets `-3 * x1`. The P15 parity "an uncompared opaque term costs
   exactly its known-safe control" (`UncomparedOpaqueTerm_*`, `NonInertChains_*`) holds on the historical engine; the convention
   on, the opaque chain costs what its control costs on the historical engine (2,720 comparer simplifications against 414 for the
   control, n = 8).
2. The opaque families keep the costs of `master`: `z` (one opaque head, never compared), `e` (two) and `o` (all opaque) lose the
   reductions of 29.10 (`z16` 3,110 → 1,112,689 visits and 3,646 → 785,104 comparer simplifications, `z20` 5,920 → 17,823,609 visits; `e16` 3,199 → 1,112,975 visits; `o8` 729 → 7,813 user calls, `o10` 6,561 → 195,313: exactly the counters of `master`, so no regression against `master`, but the exponential classes of P15/P16 come back on these families); a chain of opaque products added with negative coefficients costs 3^(n − 2) user calls again
   (6,560 for ten terms) where the convention made 3. `dualsubpos` and the other `dual*` families hold no user code and keep their
   results (three calls on the opaque probe chain in the subtracted placement, as on `master`).
3. A public call made from user code during such an operation returns the historical form.

**Options.**

1. *Keep the guard* (implemented): the calls of `master` exactly, at the price above.
2. *Narrow the guard to constants that can be compared*: the comparer calls `Equals` only between two constant nodes of one
   declared type, and the engine compares disjoint parts of the trees it builds; a single occurrence of such a constant (`z`)
   could then only be compared with itself if a rule duplicated a sub-tree. That keeps the `z` reductions, but its exactness rests on
   the absence of duplicating rules, which is not proven (the measured corpora show 0 calls on `z` with and without the convention).
3. *Remove the guard and document the change of the contract*: of the 171 scenarios, 96 change their calls (51 make fewer, one makes
   more), receivers and arguments swap, 37 raise another exception or none; a decision of the owner, with an entry in the
   compatibility list.
4. *Revise the comparison of opaque constants* in a separate mission (the P15 proposals: at most one call per pair within a public
   call, a marker interface, an opt-in `AssumePureConstantEquality`), after which the convention could apply everywhere.

#### 29.14.3 The prepared operands of the construction site (P2.1)

`TryAddOppositeProduct` transformed `TransformCore(simplified + opposite)`: when the comparison had kept the prepared form of the
other operand, that form was prepared a second time. The forms `EqualsKeepingSimplifiedForms` keeps are exactly what preparing the
operand again builds (exact built-in type, no enclosing lambda, both operands and both forms inert arithmetic), so the sum is now
`TransformCoreWithPreparedOperands(term + opposite, kept form, PrepareExpression(opposite))`, which is `TransformCore(term +
opposite)` without the redundant preparation. The rebuilt product is not a form the comparison prepared (its preparation may reorder
or fold its factors), so it is prepared by the engine's own `PrepareExpression`, never passed as prepared. No user code is involved
(inert arithmetic only). Measured: 0 first result changed over the 70,785 cases of the S5 corpus and identical anomaly sets
(`rv-noprep`, the review engine with the former call); `ConstructionSite_PreparedAndUnpreparedPathsAgree` compares the prepared path
with the unprepared one (inside a lambda without parameters) on the `dualfactored` shape (2, 3, 5, 8 terms), the equal-coefficient
pair and the `1E+300` pair of nested#80. dualfactored, nested#80, gen#187, gen#442 and gen#3891 keep their results. Work (`measure`, nine families at 8, 16 and 32 terms, the former call against the new one): `dualfactored` 912 → 837, 5,040 → 4,585 and 29,232 → 27,057 visits, comparer simplifications 478 → 448, 2,222 → 2,040, 9,550 → 8,680, rule applications 165 → 150, 769 → 678, 3,321 → 2,886, allocations −7 %; the other families (`knfneg`, `dualshared`, `dualquot`, `dualinv`, `dualsubpos`, `dualmix`, `negcoef`) identical; the same results everywhere.

#### 29.14.4 Final cancellations (P2.2)

Reproduced (`cancelprobe`, 468 cases: 18 factor kinds × 13 shapes × shared or copied): 24 lost cancellations, for instance
`5*w - 2*(x/y) + 2*(x/y)` gave `(-2 * (x / y)) + ((2 * (x / y)) + (5 * w))` (`master`: `5 * w`). `MergeIdenticalMonomials` merges
only a parameter, a product, a power or a call factor, and does not run at all on the `AdditiveFactoring.None` paths; the other
products are cancelled by the grouping of `CollectUncancelledTerms`, which compared physical terms, and the normalization had already
rewritten the subtracted occurrence `c * f` as `(-c) * f`. The same happens across levels: an inner level gives `q + (-2 * f)`, which
the outer level met with `+ 2 * f`.

The correction groups, in a canonicalization where some term carries its sign in its coefficient, the products with an admitted
direct coefficient by factor, side, type and magnitude of the coefficient (`DualGroupingEqualityComparer`: the factor's structural
hash is read from the metadata table, so it is not hashed again at each level), and cancels them by their value sign
(`IsEffectivelySubtracted`): `(c * f) + ((-c) * f)` cancels as `(c * f) - (c * f)` does, the same identity, since `(-c) * f` is
`-(c * f)` bit for bit. Terms without such a coefficient keep the historical grouping; the partition differs from the historical one
only on the classes `{c * f, (-c) * f}`. Result: 0 lost over the 468 cases; `FinalCancellations_AreThoseOfTheHistoricalEngine`
checks 792 cases (the 18 kinds, 11 shapes including refused, linear and factorable chains and the residues of a global factoring,
shared and copied, free and bound) against the simplification of the source without the pair.

**Why the `AdditiveFactoring.None` paths need nothing more.** They canonicalize a linear chain, an anchored chain (all terms but
the pinned anchor linear), a grouped quotient chain or the linear part of a spine: their admission proves the terms distinct (no
parameter occurs twice), so no pair `t`, `-t` exists in them; and the recursion of `IsNegatedSum` collects terms that are all added.
The lost cancellations came from the levels and the grouping, not from these paths, and the correction is in the grouping every path
uses. F3 and the monomial merge are unchanged.

#### 29.14.5 The derivation of the keys (P2.3)

`DerivedMagnitudeKeys_OrderAsTheBuiltKeys`: for a product with a negative admitted coefficient (`double`, `float`, `int`, `long`,
`short`), coefficient on the left and on the right, over free, bound, homonymous and composite factors (sum, quotient, product,
call, power) under several scopes, the key derived by `TryDeriveWithBinaryOperand` compares equal, both ways, to the key built
from the product of the magnitude, orders as it against seven probes in both directions, differs from the original key, and the
original key is unchanged. `DerivedKeys_NeverAlterTheKeysOfTheirNode`: a key that is not binary is never derived; the structure,
equality and hash of a shared product the engine ordered by magnitude are unchanged. `DerivedKeys_AreNeverStoredAsTheKeysOfTheirNode`:
the same instance `-2 * x` is a term of a sum and the argument of `sin` in one canonicalization; the function-like terms keep the
order of the real keys (`sin(-2 * x)` before `sin(2 * x)`), which a stored magnitude key would tie. The canonical order of
`ExpressionCanonicalOrder` is unchanged.

#### 29.14.6 Limits (P3)

C1 and C2 stay out of scope: `-(-2 * x)` and `-(2 * x)` keep their nodes, `-((-2 * x) - (2 * y))` keeps `-(-2 * (x + y))`, a factoring
by a binary rule gives `-(2 * S)`; the representation of lone negated products is for the last sign mission. L-3 is unchanged. The
allocations of 29.10 stand (`knfnegsum8` +24 %, the rebuilt and re-keyed products); the times remain inconclusive and were not
measured again on the loaded workstation.

#### 29.14.7 The pull-request validation (P4)

The workflow `Utils pull-request validation` runs on `pull_request` (every branch) and on `workflow_dispatch`. The pull request was
opened at 18:24:11 UTC; the manual run 46939988224 was started at 18:25:56; the `pull_request` run 46940349759 was created at 18:27:37
on the same SHA `16df7dd7` (three and a half minutes after the opening) and succeeded, every job included (`changes`, `build`,
`unit-tests`, `expression-engine-debug-tests`, `functional-tests`, `security-tests`, `canonical-packages`,
`packaged-validation-ubuntu`, `packaged-validation-windows-light`, `source-gates-ubuntu`, `required`; `vsix-validation` skipped by
its scope). The comment of 18:34:30 saying that the event had triggered nothing was wrong: the run was late, not missing, and it is
the one attached to the checks of the pull request. Nothing in the workflow needs changing; the commits of this review are validated
by their own `pull_request` run.

#### 29.14.8 Campaigns of the review

On `87f7772f` (production code of the review; the later editorial change of `ExpressionUserCodeReach`, a hash-set lookup of the
numeric types, is equivalent), against `master` (`faad13a2`) and against the reviewed head (`16df7dd7`):

| Campaign | Against `master` | Against `16df7dd7` |
|---|---|---|
| `terminate`, `inventory`, `converge`, `canon`, `comparer`, `diff`, `effects`, `s3` | same anomaly sets | same anomaly sets |
| `stability` free / bound | gen#402 and nested#3713 resolved (147 → 145, 93 → 91 records), no record added | identical |
| `signs` | 0 anomaly, as before | identical |
| `reference` (switch off) | 0 first result changed over 70,745 cases | — |
| first results (`converge`, 70,785 cases) | 368 changed, 3 categories improved (gen#402, nested#3713 `fixed@2 → fixed@1`, `negcoef` 2 `fixed@1 → fixed@0`) | 15 changed: `e`, `o`, `z` at sizes 2–8, each now identical to `master` (the guard) |
| multi-pass | `fixed@2` 94 → 92, no new cycle (46 period 2, 6 period 3, as on `master`) | identical |
| NaN `Mathematical`, `Mathematical` + trusted declarations, `Aggressive`, permissive policy | same anomaly sets as `master` under the same policy, gen#402 and nested#3713 resolved | identical |
| without P2.1 (`rv-noprep`) | — | 0 first result changed, identical anomaly sets |
| complexity (304 points) | 296 identical, 8 lower (`k`), 0 higher, no outcome changed | `e`, `o`, `z` back to the counters of `master` (29.14.2), every other point identical |
| DAG probes | 40 common points identical | 40 common points identical (the largest sizes stopped by the watchdog on one side or the other, as in 29.10) |

gen#643, gen#983, gen#3391, gen#187, gen#442, gen#3891, gen#2611, gen#699 and nested#80 stay `fixed@1`; the ten placements of
§25.12 give one structure each (`DualConventionResidues_GiveOneStructure`, both engines); 0 bound association-dependent placement
(`signs`); the 3,000 grouped seeds give the level by level structure (`GroupedQuotientChainTests`).
Families (`measure` and `profile`, sizes 4–32, against `16df7dd7`): every work counter identical on `dualsubpos`, `dualsubneg`, `dualmix`, `dualnocoef`, `dualshared`, `dualquot`, `dualinv`, `altsign`, `negcoef`, `negprodsum`, `sharedneg`, `mixsign`, `negsum`, `subneg`, `dagfactor`, `bfsumcoef`, the four K/N/F families, the eight F3 families, `nanabs` and `nanpow`; `dualfactored` lower at every size (P2.1, 29.14.3); `o` back to the counters of `master` (within the 90 s limit up to 8 terms only, as on `master`). `r`, `p` and `B` are covered by the 304 complexity points.

#### 29.14.9 Mutations

`mutations-review.ps1`, 28 mutations on `bce9f9ba` (the 17 of 29.9, their patterns updated to the reviewed code, and 11 for the
obligations of the review), each run on the dual, sign, chain, opaque, memo, flatten, finishing and canonicalization classes (Unit,
337 cases) and the Security classes:

| Mutation | Unit | Security |
|---|---:|---:|
| M01–M17 (29.9) | detected by 1 to 99 cases each (M06, M10, M11 by the direct recognition test, Security) | |
| M18 user-code guard lost | 33 | 2 |
| M19 guard not inherited by nested operations | 2 | 1 |
| M20 negative decision inherited from any owner | 1 | 0 |
| M21 walk skips member bindings | 1 | 0 |
| M22 structures assumed safe | 1 | 0 |
| M23 extension nodes assumed safe | 1 | 1 |
| M24 value-class grouping lost | 1 | 0 |
| M25 value sign ignores the coefficient | 0 | 0 |
| M26 derived key stored as the node's key | 0 | 0 |
| M27 derivation replaces the wrong operand | 25 | 0 |
| M28 rebuilt product passed unprepared | 0 | 0 |

Three survive, and none of them is a weakness of the tests that a case could reveal on the current engine: M25 leaves the pair
`c * f`, `(-c) * f` in one group without cancelling it, and the binary factoring of the rebuilt node cancels it in the same call
(the 468 cases of `cancelprobe` lose nothing under it); M26 stores the magnitude key under the product, and every reader of that key
either derives the magnitude again (the annotation) or breaks the tie with the complete key of the term (the function-like order,
`DerivedKeys_AreNeverStoredAsTheKeysOfTheirNode`); M28 passes the rebuilt product unprepared, which is already the canonical form of
the kept product. The three mechanisms are kept because they are what the contracts require (the cancellation of a group by its
value signs, keys stored only for their node, a prepared operand only when it is the prepared form), not because a current case
needs them.

#### 29.14.10 Final review: the user-code guard (round 2)

**Arbitration.** The owner kept option 1 of 29.14.2 for this pull request: the guard stays, the historical number, order and identity
of the user calls during the simplification are the contract, the loss of the gains on `e`, `o`, `z` and the dependence of the
canonical form on such a constant are accepted for now. The comparison architecture of opaque constants (option 4) is a separate
mission, recorded in the roadmap with L-3 and C1/C2. The guard was audited and three defects were corrected (`19b209f9`); no public
API, option or comparer contract changed.

**P1 — the classification against the paths of the engine.** The user code a tree can make the engine run, besides an extension
node, is reached through four paths, each now covered:

| Path | Code run | Classified as possible user code |
|---|---|---|
| `ConstantsEqual` (declared types equal, not native numeric, value not `null`, receiver not known safe) | the receiver's `Equals(object)` | a value whose runtime type, or a base of it, overrides `Equals(object)` or `GetHashCode()` (an inherited override counts: the method `GetMethod` resolves is the most derived one); a hiding method (`new`), conservatively; every value type other than the primitives and `decimal` (`ValueType` itself overrides both, so a structure without override, whose fields may hold user references, is caught by the same test) |
| `HashConstantValue` | the value's `GetHashCode()` | the same |
| matching of a `ConstantNumeric` rule parameter (`NumberUtils.IsNumeric`, `Convert.ToDouble`) | the conversions of a numeric-like value | **added:** a reference type implementing `IConvertible` or `INumber<T>` (a value type already counts) |
| `object.Equals(x.Method, y.Method)`, the members of bindings, `x.Type != y.Type` | the equality of reflection and type objects | **added:** a method, constructor, field, property, indexer, comparison or `Add` method that is not a runtime reflection object (`ExpressionReflectionProvenance.IsRuntime`), and a type object that is not a runtime type (a `TypeDelegator`, a builder), checked before any member of the node that depends on it is read |

Not user code: a `null` value, a constant of a native numeric declared type (exact model, whatever its value), the known-safe values,
a primitive or `decimal` boxed in an `object` constant, a reference type with the equality of `object` and no conversion (a closure, a
plain object, an array), and a typed equality alone (`IEquatable<T>`: the comparer calls `Equals(object)`). The runtime type comes from
`object.GetType`, which is not virtual, and no method of a value is run to classify it. **Defect corrected:** the reflection could
throw (an ambiguity, a load failure); it is now caught and the type classified as possible user code, so the decision never raises an
exception during a simplification. The decisions per type sit in a `ConditionalWeakTable`, whose values (`StrongBox<bool>`) do not
reference their key: a collectible type is not kept alive (the table holds it weakly). **Defect corrected:** the numeric-like and
convertible reference types, and the foreign reflection objects, were classified as free of user code.
`UserCodeReach_FollowsTheComparerAndTheRules` covers each row (inherited override, hiding method, structure with and without
override holding a user reference, convertible value, `Complex`, typed equality alone, boxed primitive and `decimal`, `TypeDelegator`).

**P2 — the inheritance of the decision.** The decision is now an object (`UserCodeDecision`) made lazily, once, and shared:

- an operation without input (an internal walk opened outside any operation) cannot run user code;
- an outermost operation gets a pending decision on its inputs;
- a nested operation shares the enclosing decision when the enclosing owner is an instance of the exact built-in types or the
  decision is already positive; any other nested operation gets a pending decision on its own inputs, *linked* to the enclosing one, so
  it may run user code when the enclosing operation may (the link replaces the eager resolution of the first version, which walked the
  enclosing input whenever any operation opened inside it);
- the session saves the decision and the inheritance flag in the scope of every operation and restores them in `Exit`, which runs in a
  `finally` after a success, an exception or a refusal of the budget (`UserCodeDecision_IsRestoredAfterRefusal`: a refused operation
  over user code leaves no decision; the next one, over a plain tree, takes the convention).

**Why a negative decision may be shared by the engine.** In an operation owned by the exact built-in simplifier or comparer whose
decision is negative, no user code runs: the instance has no overridable hook; the four paths above are excluded by the decision; the
effect analysis reads `[Deterministic]` with `IsDefined`, which instantiates no attribute; a tracer callback runs on a refusing
session, so it cannot open an operation; custom operator methods are never invoked (the tree is not evaluated, folds use boxed
primitives). So every operation nested in it is opened by the engine, and the engine opens none: the comparer simplifies through its
internal instance, which joins the running operation (`JoinsRunningOperation`) instead of opening one, and the rules call no public
entry. The only nested operations are therefore those started by user code (only in an operation whose decision is positive, where the
nested one shares it) or by a derived instance (which never shares: its nested operations are linked). The engine builds only nodes
over runtime reflection objects and primitive constants (`Convert.ChangeType` of a number to a numeric type, `FoldConstants` of boxed
primitives), so even a nested operation it opened would receive no new value, reflection object or node that may run user code.
Mutations: G02 (no link) and G03 (any owner shares) are detected; G04 (never share) is equivalent on every path of the engine, since
the engine opens no nested operation, and is kept as the protection the argument above relies on.

**P3 — the bound of the walk.** The walk expands every object once by reference: the nodes, and the auxiliary objects that hold
others without being expressions (member assignments, member bindings, list bindings, element initializers, switch cases, catch
blocks). Its work is the number of distinct objects plus the links read from them, linear. **Defect corrected (reproduced):** member
bindings nest without any expression between two levels and were followed per occurrence: `MemberBind(m, b, b)` nested 24 times took
1,081 ms (2^24 visits), 60 times would not end; they are now deduplicated (`UserCodeReach_SharedBindingsAreWalkedOnce`, Security: 60
levels, with and without a user value, on a bounded thread). A shared expression DAG of 2^40 or 2^60 occurrences, a 100,000-deep chain
on a 256 KiB stack, an armed extension node (no member read) and the refusal and reuse of a session are covered (Security). An unknown
node or binding class is never read, only classified. The walk is not charged to the budget: under the default limits its input has
already been validated by the unfolded count (`MaxNodes`), and under lifted limits it is linear in the input the caller built, read
once per decision; it adds no complexity class.

**P4 — the cost.** `UserCodeReachScans` and `UserCodeReachVisits` (diagnostic statistics, read by the profile of the harness):
measured with the profile of the harness, one operation per family: `dualsubpos`, `B` and `knfneg` at 32 terms, one walk of 127
objects (the distinct nodes of the input); `dualfactored`, `dualquot`, `dualinv` at 32, one walk of 158–159 objects, against 120 to
4,991 canonicalizations; `k` at 16, one walk of 67; `nanabs` at 32, no term the convention would rewrite, no walk; the opaque
families stop at the first user value (`o` 8: 7 objects, `z` 12: 50, `e` 12: 47) and count one suspension per canonicalization
(`z` 12: 8,045). So an operation that does not need the decision walks nothing, an operation chain walks its input once however
many comparisons it makes (`UserCodeReach_IsDecidedOncePerOperationChain`: one walk for a 12-term refused chain and for a chain
over plain objects whose comparisons simplify subtracted sub-chains; the visits equal the distinct nodes), the type decisions are
reused, and an expression without opaque constant sees one linear walk. Allocations and work counters of the families (`measure`):
identical to the first review round within 2 % or 256 B on every common point (189 points of 33 families; `r`, `p` and `B` are covered by the complexity points); the complexity points identical (below).
Times were not measured again (workstation loaded; they stay inconclusive).

**P5 — validation.** On `19b209f9` (production) and the final tests: the campaigns were replayed, as production changed. `terminate`, `inventory`, `converge`, `canon`, `comparer`, `diff`, `effects`,
`s3`, `stability` free and bound, `signs`, `reference`, the four `NaN` configurations and the permissive policy: identical anomaly
sets to the first review round, 0 first result changed over 70,785 cases, the switch off still `master` (0 over 70,745);
gen#402 and nested#3713 resolved, gen#643, gen#983, gen#3391 `fixed@1`, 0 new multi-pass case or cycle, 0 bound association-dependent
placement. Complexity: the 305 common points identical to the first review round; against `master`, 295 identical, 8 lower (`k`),
0 higher. DAG probes: 40 common points identical. The 171 user-call scenarios identical to `master`; the 468 cancellation cases lose
nothing. Mutations of the guard: G01 (guard lost) 35 Unit and 3 Security cases, G02 (decision not linked) 1, G03 (any owner shares)
1, G05 (bindings not deduplicated) 1 Security, G07 (extension assumed safe) 2, G08 (convertible ignored) 1, G09 (foreign reflection
ignored) 1, G10 (bindings not walked) 2, G11 (inherited override ignored) 4; two are equivalent: G04 (never share, see P2) and G06
(structures assumed safe: `ValueType` overrides `Equals` and `GetHashCode`, so the override test already classifies every structure).
Suites, Debug and Release: Unit 15,372 passed (1 pre-existing ignore), Security 526 passed (3 pre-existing platform ignores),
Functional 383 passed; both harnesses build.

## 30. Opaque constants: the architecture of comparisons (mission OCE)

Audit of the comparisons of opaque constants, after PR #732 (`master` `8f028180`). The full record is
`docs/expressions/OpaqueConstantEqualityArchitecture.md`; this section summarizes it. No production code changed: the architectures
were measured on the experimental branch `exp/oce-variants` (switch `OCE_EQ_VARIANT`, an unknown value throws). The owner retained
D1g for the future integration (30.3); L-6 and L-7 are **not** resolved by this record, only by that integration once merged.

### 30.1 What was found

- **The algebraic decisions use the public relation.** The four sites that decide an identity (`FactorEqualityProbe` in
  `AdditionOfEqualsElements`/`SubstractionOfEqualsElements`, `EqualsKeepingSimplifiedForms` in `AdditionWithNegate`,
  `MultiplicationOfEqualsElements`, the two INumber trigonometric rules) compare with the public equality, which calls the
  `Equals` of constant values; every grouping, key, memo and order of the engine already uses reference identity.
- **A substitutability defect, pre-existing, under every policy.** Two constants equal by a business `Equals` (an identifier) but
  holding different state: the reads of a field of each are merged, cancelled or factored as one evaluation (`m1.Value -
  m2.Value -> 0`, the source gives `-1`): 42 wrong of the 207 cases of the substitutability matrix (14 shapes × 3 policies). Getters,
  declared methods and custom conversions are not reached (the effect gate keeps them), nor quotients, powers or the cancellation
  inside a sum (the grouping compares by reference). Pinned as it is by
  `ExpressionOpaqueConstantEqualityAuditTests.BusinessEquality_FieldReads_AreConflated_KnownDefect`.
- **`StructuralEqualsRaw` is not a strict memo identity** (it equates `p + q` and `q + p`, `-0.0` and `0.0`, `1` and `1.0`,
  alpha-equivalent lambdas); the memos keep their strict keys.
- A simplification never calls a constant's `GetHashCode` (Security test of this mission).

### 30.2 Architectures measured

A (memo of user answers per ordered pair and public operation), B = D2 (reference identity in every algebraic decision, the public
final comparison by value), D1 (the same in simplifications only, the public comparer untouched), D3 (reference identity in the
public comparer too), C (an approved equality: design only). Refinements: `g` (the dual guard keeps only conversions, foreign
reflection objects and extension nodes), `g0` (no guard), `w` (wider P3 cacheability), `p` (boxed integral primitives and `decimal`
by value).

| | 171 scenarios (calls in simplifications / public) | Substitutability (wrong / 207) | S5 anomaly sets | First results changed (70,785) | `z16` visits | `o10` user calls |
|---|---|---|---|---|---|---|
| `master` | 43,343 / 25,702 | 42 | — | — | 1,112,689 | 195,313 |
| A | 606 / 154 | 42 | identical | 0 | 1,112,689 | 8 (work still exponential) |
| D2 (guard kept) | 0 / 21 | 0 | identical but one | 0 | 1,112,689 | 0 |
| D2g | 0 / 21 | 0 | identical but one | 15 (`e`, `o`, `z`: the dual form) | 3,110 | 0 |
| D1g | 0 / 16,321 | 0 | identical but one | 15 (idem) | 3,110 | 0 |
| D3g | 0 / 0 | 0 | not run | not run | not run | not run |

"Identical but one": the harness's own expectation that a simplification propagates a throwing `Equals` (it is no longer called);
the same under the four `NaN` configurations and the permissive policy. No category or multi-pass case changed.

### 30.3 Arbitration

The owner retained **D1g** (contract option 2) for the future integration: the algebraic decisions of a simplification compare
opaque constants by reference and call no user `Equals` or `GetHashCode`; the public comparer keeps its historical policy, its
preliminary simplification included, and its historical guard; for algebraic operations the dual guard is restricted to
conversions, foreign reflection objects and extension or unknown nodes, its complete removal refused; the caches of the two
policies stay isolated; no approved-equality API; architecture A rejected. The refinement `p` (boxed integral primitives and
`decimal` by value) is conditional and kept out until its domain of substitutability is shown (`decimal` scale is observable).
D1g fixes the defect, removes the user calls of simplifications and turns `e`, `o`, `r`, `z` from exponential to polynomial (`z`
costs exactly its safe control `k` again). The change of the user calls of simplifications is accepted; a public simplification
started from a user `Equals` during a public comparison follows the algebraic policy. The decisions, the compatibility notes and the
plan of the integration pull request are in the dedicated record (§12).

### 30.4 Tests and suites

Unit `ExpressionOpaqueConstantEqualityAuditTests` (the known defect pinned as it is, 162 shapes that keep their values under every
policy, one mutable object around a side effect, the comparison domains, the non-reflexive limit of the public comparer); Security
`ExpressionOpaqueConstantEqualitySecurityTests` (a simplification never calls a constant's `GetHashCode`; a hostile hash and a
hostile `Equals` propagate and leave no operation open). Release and Debug: Unit 15,390 passed (1 pre-existing ignore), Security
528 passed (3 pre-existing platform ignores), Functional 383 passed; both harnesses build.

## 31. Opaque constants: the algebraic comparison policy (mission OCE-I)

Integration of the architecture D1g arbitrated in §30.3 (record: `docs/expressions/OpaqueConstantEqualityArchitecture.md` §13).
Base `master` `46490af6`; branch `fix/expression-algebraic-constant-equality`. No public API changed.

### 31.1 Contract

| Operation | Rules compare candidates with | Final comparison and hash | Guard of the dual convention |
|---|---|---|---|
| Public simplification (`Simplify`, `Transform`, any `ExpressionSimplifier`, derived included) | the algebraic relation: opaque values by reference, never their `Equals`/`GetHashCode`; foreign reflection and type objects refused | — | conversions, foreign reflection objects, extension and unknown nodes |
| Public comparer (`Equals`, `GetHashCode`, `ExpressionUtils.Equals`) and its own preliminary simplification | the historical relation (the values' own `Equals`) | historical | every category, value equalities included (unchanged) |
| Internal comparison of a rule | the relation of the operation it joins | — | that of the operation |

A public call made from user code selects its own policy: a public comparison from a hook of a simplifier is historical, a public
simplification from a constant's `Equals` during a public comparison is algebraic (§12.2 of the record). An internal comparison never
opens an operation to choose a policy, and a rule comparison outside any operation throws instead of falling back to
`ExpressionComparer.Default`.

### 31.2 Mechanism

- **One engine, three relations.** `ExpressionComparisonPolicy` (`PublicLegacy`, `RawGrouping`, `Algebraic`) is carried by the binding
  context of the one structural walk; the hash keeps its two historical modes (no algebraic decision hashes). Under `Algebraic`,
  `ConstantsEqual` compares opaque values by reference (native numbers by the exact model, `null`, `string`/`bool`/`char`/enumeration
  values by value), and every metadata comparison (`TypesEqual`, `MembersEqual`: node types, methods, members, constructors, indexers,
  `Add` methods, switch comparisons, catch tests, declarations, label and delegate types) refuses an object that is not the
  runtime's, even against itself, before any of its members is read; a pair is also refused before its result type is read when
  the framework would compute that type from foreign metadata or from an opaque node (`ExpressionUserCodeReach.TypeReadRisk`, review
  round §31.7), and a parameter of a foreign type is refused. The raw grouping and the public relation are unchanged.
- **Entries.** `PublicStructuralEqualsAfterSimplification` (the public final comparison), `RuleCandidatesEqual` and
  `RuleCandidatesEqualAfterSimplification` (the rules, under the running policy, formerly `EqualsWithinOperation` and
  `StructuralEqualsAfterSimplification`), `StructuralEqualsRaw` (grouping). The four algebraic sites (`FactorEqualityProbe`,
  `EqualsKeepingSimplifiedForms`, `MultiplicationOfEqualsElements`, the INumber trigonometric rules) call the rule entries; they keep
  their simplification of the candidates, their order (fast path, `x`, `y`, structure) and the P3/P15/P16 reuse of forms.
- **Policy of an operation.** `ExpressionResourceBudget.Session.ComparisonPolicy`, selected by `Enter` from the owner (comparer →
  historical; simplifier other than the comparer-internal instance → algebraic; the comparer-internal instance, an ownerless walk,
  another transformer, the optimiser, the behavior analysis → the running policy, historical when outermost), saved in `Scope`,
  restored by `Exit` after a success, an exception or a refusal. No global or environment switch; `OceAuditVariant` is not part of the
  engine.
- **Identity fast path.** Under `Algebraic`, two references to one candidate are equal without a walk only in an operation of the
  exact simplifier whose input holds no foreign metadata (a categorized decision, made once); otherwise the structural walk decides,
  and refuses foreign metadata. The historical fast path is unchanged.
- **Guard by category.** `ExpressionUserCodeReach` classifies what a tree may run (`ExpressionUserCodeRisk`: value equality,
  conversion, foreign metadata, opaque node), per runtime type in its `ConditionalWeakTable` (values do not reference their keys). A
  walk records every category met and stops at the first one asked; a complete walk decides all of them. `UserCodeDecision` answers
  per category set and releases its inputs once every category is decided. Every nested public operation with inputs has a decision
  of its own, linked to the enclosing one (review round §31.7: it was shared within one policy before): its own inputs are always
  classified, the link adds the enclosing inputs' risks of the categories asked, and a question the enclosing decision already
  answered positively is answered at once. A positive historical decision caused by a value equality never suspends a nested
  algebraic operation, a negative algebraic decision is never taken for a historical one, and a positive answer for one category
  never stands for the absence of another.
- **Memos.** Unchanged keys; every memo lives in one public operation, hence one policy; a public comparison detaches the caller's
  memo, a public simplification opens its own (`DetachComparisonMemo`). The P15 observed reuse now keeps more forms in simplifications
  (the user-call counter no longer moves for constants); eligibility is unchanged (`MightInvokeUserCodeWhenSimplified` and the
  observed-key node policy, which excludes numeric-like values). Variant `w` is not integrated.
- **`p` not integrated.** Boxed integral primitives and `decimal` stay compared by reference: the identity of a box is observable
  (`RuntimeHelpers.GetHashCode`, reference equality reachable through a call), and the scale of a `decimal` is observable
  (`decimal.GetBits`, formatting); no domain where every admitted transformation is blind to both was shown. The engine's current
  effect gate keeps such calls from the rules, but that gate is a permission, not a proof of substitutability. A missed merge
  (`2 * T((object)5) + 3 * T((object)5)` keeps two terms), never a wrong one.

### 31.3 Results

| Measure | `master` | experimental D1g (`7845ff8a`) | integrated |
|---|---|---|---|
| Substitutability matrix, wrong of 207 | 42 | 0 | **0** (output identical to D1g) |
| 171 user-call scenarios: user `Equals` in simplifications / in the public comparer | 43,343 / 25,702 | 0 / 16,321 | **0 / 16,321** |
| 171 scenarios against D1g | | | 169 identical; 2 re-entrant results differ (below) |
| Adversarial probe against D1g | | | identical |
| `z16` / `z20` / `z32` visits | 1,112,689 / not finished / — | 3,110 / 5,920 / 23,342 | **3,110 / 5,920 / 23,342** (= `k` at every size) |
| `e16` / `o10` / `o32` / `r32` visits | 1,112,975 / 9,082,143 / — / — | 3,184 / 1,395 / 43,448 / 43,419 | **3,184 / 1,395 / 43,448 / 43,419** |
| User calls of `e`, `o`, `r` (every size) | 3 / 195,313 at 10 / 3^(n−2) | 0 | **0** |

The two scenarios that differ from the experimental branch are the public simplifications started from a user `Equals` during a
public comparison (`publicComparer n=7 reentrantSimplify*`): the experimental code shared the comparer's positive decision (a value
equality) with the nested algebraic operation, which kept the historical form; the integrated guard does not inherit a decision of
another category, so the nested simplification returns the form an outermost public simplification returns (the dual form). Its calls
(3,127) are those of D1g.

S5 campaigns on the integrated engine (`E:\projets\oce-i\camp-integrated`), against `master` and the recorded D1g: every anomaly set
identical to D1g (`terminate` 0, `converge` 54, `canon` 7, `comparer` 0, `diff` 1, `s3` 1, stability free 145 and bound 91, `signs`
0, summary identical to `master`); against `master` only `effects` (the expectation "throwing `Equals` propagates", now asserted from
the public comparer, the harness adapted: 1 anomaly, the pre-existing one) and the 15 first results of `e`, `o`, `z` at sizes 2–8
(the dual form, the same 15 as D1g; `reference` counts the same 15 against the historical engine). 70,785 cases: 0 category, 0
multi-pass case, 0 cycle changed.

Complexity campaign (`run-audit.ps1 -Campaigns complexity -Unlimited`, 35 families × 9 sizes, one watched process per point): 315
points, every work counter identical to D1g; against `master` 305 common points, 279 identical, 26 lower (`e`, `o`, `r`, `z`), 0 higher,
no outcome changed. Families (`measure`, 16 families, 4 to 32 terms): the 126 points common with the D1g record have identical
visits, comparer simplifications, user calls, rule applications and output size (median allocation ratio 1.0001); the new
protections (categorized decision, identity trust, metadata refusal) add no counted work on them (their walk is the guard's, counted
by `UserCodeReachScans`). The four `NaN` configurations and the permissive policy give the anomaly sets of the D2g record, the 15
first results of `e`, `o`, `z` and no category change; with the adapted harness, `effects` gives exactly the anomalies of `master`
(1, 1, 1, 1, permissive 3). DAG probes: every point completed on both sides identical to D1g; the other points were stopped by the
60 s watchdog on one side only. Times were not used (several campaigns ran at once on the workstation): inconclusive by design.

### 31.4 Mutations

`mutations.ps1 -MutationFile mutations-oce-i.psd1` on a worktree of the branch (every mutation restored from the saved bytes; Unit
filter of the comparer, memo, dual, opaque, effect, batching and chain classes; Security `Expression*`): **18 of 18 detected**.

| Mutation | Detected by (examples) |
|---|---|
| M01 an algebraic decision calls the user `Equals` | the 0-call assertions next to every historical call sequence |
| M03 a business equality is a proof | `BusinessEquality_*`, `Simplification_CallsNoUserEquality` |
| M04 homonymous free parameters are one | `HomonymousFreeParameters_StayDistinct` |
| M05 a public comparison does not detach the caller's memo | `PublicComparison_InsideAnAlgebraicOperation_IsNotServedByItsMemo`, `NestedPublicEquals_*` |
| M07 the observed memo ignores user calls | the historical call sequences |
| M08 the guard removed in algebraic operations | `Guard_StillCoversTheRemainingUserCode`, `GuardDecision_IsInheritedByCategoryAcrossPolicies` |
| M09 the walk ignores extension nodes | `UserCodeReach_*`, `Guard_StillCoversTheRemainingUserCode` |
| M10 getters assumed inert | the A-10 and effect tests |
| M12 a re-entrant public comparison inherits the algebraic policy | `OperationPolicy_IsSelectedByTheOwner_AndRestored`, `ReentrantPublicComparison_KeepsTheHistoricalPolicy` |
| M13 public hash by reference | `PublicEqualityAndHash_AreConsistent`, `PublicComparer_KeepsTheHistoricalRelation` |
| M14 conversions ignored by the guard | `Guard_StillCoversTheRemainingUserCode` |
| M15 a decision shared between incompatible policies | `GuardDecision_IsInheritedByCategoryAcrossPolicies` |
| M16 the historical decision used by an algebraic operation | `GuardDecision_*`, `NonInertChains_KeepTheirComparerWork` |
| M17 the policy not restored | `OperationPolicy_IsRestoredAfterExceptionAndRefusal` |
| M18 a foreign metadata compared by its own `Equals` | `AlgebraicRelation_RefusesForeignOperatorMethods_WithoutCallingTheirEquality` (added after a first run where it survived: the early refusal of calls and members masked it) |
| M19 the identity fast path bypasses provenance | `IdentityFastPath_NeverBypassesTheProvenanceRefusal` |
| M20 the raw grouping changed | `AlgebraicRelation_RefusesForeignMethods_WithoutRunningThem`, two DUAL Security tests |
| M21 an algebraic decision falls back to the public comparer | `OperationPolicy_IsSelectedByTheOwner_AndRestored` |

M02 concerned D3 and was not repeated.

### 31.5 Suites

Release and Debug: Unit 15,409 (15,408 passed, 1 pre-existing ignore), Security 545 after the review round (542 passed, 3
pre-existing platform ignores), Functional 383 passed; `ExpressionSimplifierAudit`, `ExpressionTracingBench` and the three OCE probes
build.

### 31.6 Limits that remain

- The public comparer keeps its historical relation: a business equality is still equal for it, `Equals(m1.Value - m2.Value, 0)` is
  still `true`, its answers on ill-behaved equalities are those of the user equality, and its own simplification keeps the
  exponential user calls of `o` and `r`. A change of that contract (D2, D3, an explicit public policy) is a separate decision.
- A simplification is not free of user code: the conversions of numeric-like values (`ConstantNumeric` matching), the members of
  extension nodes the framework reads when it rebuilds a node, the members of foreign reflection objects the framework reads (A-10's
  residual limitation), a public comparison started from a hook of a derived simplifier.
- `p` not integrated (§31.2): two boxes of one integer, two equal `decimal` values, two equal `DateTime`, `Guid`, `BigInteger` values
  are not merged by an algebraic rule.
- Under a derived simplifier the identity fast path of the algebraic relation is not trusted: two references to one candidate are
  compared by the structural walk (a cost, not a difference of result).
- L-6 is resolved for `z` and `e`, L-7 for simplifications only; L-3 and the sign conventions C1/C2 are unchanged.

### 31.7 Review round (2026-12-07)

Review of `4fbdae3f` (CI 47330588476 green). The principle and the results of D1g are kept; the corrections concern the safety of
the classification of metadata and the sharing of guard decisions.

**Regressions reproduced and corrected.**

- **P1. Computed types read before the provenance check.** Turning the boolean walk of `ExpressionUserCodeReach` into a collection of
  categories had removed two short-circuits of `master`: `Risk(creation.Type)` read `Constructor.DeclaringType` and `Risk(index.Type)`
  read `Indexer.PropertyType` of a foreign object. One helper, `ExpressionUserCodeReach.TypeReadRisk`, now follows the chain the
  framework computes a node's type from, by type tests and field reads only, and reports foreign metadata or an opaque node before
  that read; the walk keeps collecting every category of the safe children.
- **P2. A positive decision shared with a new public operation.** A nested operation shared the enclosing decision when its owner was
  exact or the enclosing decision was known positive for the guard. With questions per category, that positive answer (a conversion)
  stood for the foreign-metadata question of the nested inputs, which were never classified: a nested algebraic operation could trust
  its identity fast path on a foreign node (reproduced at the session; the public paths that open such an operation are a hook of a
  derived simplifier and a conversion calling the public simplifier). Every nested operation with inputs now has a decision of its
  own, linked to the enclosing one, which still answers at once a question the enclosing decision answered positively; only an
  operation without inputs shares. The sharing by exact owner (`UserCodeInherited`, from mission DUAL) is removed: the engine's own
  continuations join the running operation (`JoinsRunningOperation`, `RunInternal`), so a nested public operation is always started by
  user code, on inputs nobody classified. Its cost was measured: the DUAL walk-count tests (one walk of the input, nested comparer
  operations included) and every family counter are unchanged.

**Audit of the computed types (P3.1).** Types computed from a reflection object: call (`ReturnType`), field and property (`FieldType`,
`PropertyType`), indexer (`PropertyType`), creation (`DeclaringType`). Types computed from another node: array access (the element type
of its operand), member and list initialization (their creation), conditional (its first branch, unless its type is stored), block
(its last expression, unless stored), assignment (its target), coalescing with a conversion (its right operand). Stored or constant:
unary, ordinary binary, logical binary, lambda, invocation, new array, type test, default, switch, try, loop, goto and label (the
type of a label target is a field), dynamic, runtime variables, debug information, parameter, constant. The helper follows the
second kind, conservatively when the type may be stored, and reports an opaque node (whose `Type` is user code) on the chain. The walk
of `master` read the type of a conditional and of a block over a foreign call too (pre-existing in the classification, corrected
here); the public relation and the raw grouping still read node types without this check (historical, unchanged, out of the scope of
the algebraic relation).

**P3.2, P3.3.** A constant declared with a foreign type object is no longer looked up in the set of native numeric types (its hash and
equality are user code): the value is classified by its runtime type, the declared type counted as foreign metadata, and the algebraic
relation refuses it. A parameter of a foreign type is refused by the algebraic relation, even against itself (it compared parameters
by identity before the general type check). **P3.4.** The identity fast path is trusted only for the exact simplifier and a decision
of its own inputs (P2), which now classifies the computed types (P1). **P3.5.** These guarantees hold for the algebraic relation and the
classification walk; the framework itself still reads members of foreign objects when the engine rebuilds a node (A-10's residual
limitation), and the public relation keeps its historical reads.

**Tests.** Security: hostile constructors, methods, fields, properties and indexers armed after construction, directly and through
conditionals, blocks, array accesses and member initializations, under the three category sets the engine asks (no member read, the
foreign metadata and the conversion of a safe child found, convention suspended, fast path not trusted, relation refusing, session
reusable); the nested operation under a positive decision (with its walk count: the enclosing input walked twice, the nested input
once); the answers per category of nested decisions over the transitions of policies and owners, enclosing decision pending or made,
negative or positive for each category, and their restoration after an exception and a refusal; hostile declared types of constants
and parameters. The assignment chain is covered by the helper but not constructible with an impersonated field (the framework refuses
to assign it). The historical tests stay in their domain with their assertions; the algebraic counterparts of their security
invariants (policy and decision restoration, memo detachment in both directions, budget refusal, thread isolation, cross-policy
re-entrance) are covered by `ExpressionAlgebraicConstantEqualitySecurityTests` and `ExpressionAlgebraicConstantEqualityTests`.

**Mutations.** 24 entries: 23 applicable, **23 detected** (M22 creation type read unguarded, M23 index type read unguarded, M24 indirect
chain ignored, M25 foreign declared type looked up, M26 positive decision shared, M27 foreign parameter type accepted; M25 survived a
first run with a `TypeDelegator`, whose hash is not hostile, and is detected with a hostile declared type). M15 (decision shared across
policies) no longer applies: the code it mutated is gone, its case is the sharing M26 restores.

**Results on `c481c588`** (the later commits change tests, documentation, encoding and line endings only). Probes identical to
`86afa90c` (0 wrong of 207, 171 of 171 scenarios identical, 0 / 16,321 user calls, adversarial identical). Families: the 144 points
identical (`z16` 3,110 = `k16`, `o10` 1,395; median allocation ratio 1.0). Complexity campaign: 315 points identical; against `master`
279 identical, 26 lower, 0 higher. S5, the four `NaN` configurations and the permissive policy: anomaly sets identical to `86afa90c`
but `effects`, now run with the adapted harness, which equals `master` under every configuration; 0 category, multi-pass case or cycle
changed, the 15 first results of `e`, `o`, `z` as before; `signs` and `reference` identical. DAG probes: every point completed on both
sides identical. Suites green in Debug and Release.

**Encoding.** The edits of the integration had added a byte-order mark to files that had none and normalized the line endings of the
roadmap (an 11,201-line diff); both are restored, only the lines the mission changed differ from `master`.

### 31.8 Resource review (2026-12-08)

Review of `fe673d1f` (CI 47947197209 green): the work of the new type resolution and of the decision chains.

**P9. Type resolution reproduced quadratic, now linear.** `TypeReadRisk` followed the chain of a node's computed type from scratch at
every node: the walk's reference set does not see the steps of a chain. Measured with the new counters `TypeReadRiskCalls` and
`TypeReadRiskSteps` (walk with every category, then the algebraic comparison of two copies):

| Family (n) | Chain depth | Walk visits | Walk steps before → after | Comparison steps before → after |
|---|---:|---:|---|---|
| nested blocks (200 / 400) | 200 / 400 | 201 / 401 | 20,301 / 80,601 → 401 / 801 | 40,600 / 161,200 → 800 / 1,600 |
| nested conditionals (200 / 400) | 200 / 400 | 401 / 801 | 20,501 / 81,001 → 601 / 1,201 | 40,600 / 161,200 → 800 / 1,600 |
| coalescing chains (200 / 400) | 200 / 400 | 202 / 402 | 20,302 / 80,602 → 402 / 802 | 40,600 / 161,200 → 800 / 1,600 |
| DAG of conditionals over shared blocks (200 / 400) | 400 / 800 | 601 / 1,201 | 80,801 / 321,601 → 1,001 / 2,001 | (structural comparison of a DAG: exponential in paths, historical) |
| mixed blocks, conditionals, array accesses (200 / 400) | short chains | 400 / 800 | 601 / 1,200 → 600 / 1,200 | 932 / 1,866 → 932 / 1,866 |

The correction is a memo local to the walk (`ExpressionUserCodeReach.Walk`) or to the comparison (`ParameterBindingContext.TypeMemo`),
by node reference (`ReferenceEqualityComparer`: no user code, no structural key, no global state), created at the first chain of more
than one node, so ordinary nodes never allocate it. Every node of a resolved chain records the risk of its own suffix (foreign
metadata, opaque node), so a later resolution stops at the first resolved node: each node of the chains is inspected at most once per
walk and per comparison. Allocations follow the distinct chain nodes (the memo's entries).

**P9.3. The effective read of `Expression.Type`.** Once the resolution reports no risk, the type is read from the node, and the
framework computes the type of a block, a conditional, an array access, an initialization, an assignment or a coalescing by asking the
same chain again (a recursion of the framework, not of the engine): O(depth of the chain) virtual calls per read, so O(Σ depths) for a
walk, quadratic on a single nested chain (400 nested blocks: about 80,000 framework calls, a fraction of a millisecond). The engine
cannot avoid it with the public API: a block, a conditional or a coalescing may store an explicit type different from the child's,
which only the framework's own (internal) classes know, and substituting the child's type would change the effective type of a valid
tree. That cost is the framework's, paid by every consumer reading node types (the public comparer and its hash included, before and
after this mission); it is bounded by the validated depth of the input (`MaxDepth`, 512 by default) per read, and is not counted by
the engine's counters. Documented as a residual limit, not corrected.

**P9.4. Indirect types.** An array access computes its type with `Type.GetElementType()` on the type of its operand: when that type is a
foreign type object (a parameter of a user `Type`), the call is user code. Reproduced with a hostile array type; the resolution now
reports foreign metadata for the access (and every node above it on the chain) without the call, the classification keeps the other
categories, and the algebraic relation refuses the access. Checked without finding a read of user code: the types of label targets,
loops, gotos and labels are fields of the `LabelTarget` (the type object itself is only tested by `GetType`); a foreign declared type
at the end of a chain is returned as an object and classified by `GetType`, never queried; an opaque node on a chain is reported
before its `Type` is read.

**P10. Decision chains.** `UserCodeDecision.IsKnownPossible` recursed over the linked decisions before any stack check, and `Resolve`
re-scanned the chain at every level (O(d²) for a chain of depth d). Both are iterative: the answers already known along the chain
first (a positive one ends the search, a negative one bounds it), then the own inputs of each decision below the bound, nearest first,
each walked at most once per category set; the answer is recorded on every decision of the chain it was made for. Measured with
`DecisionChainSteps` on chains of 100,000 linked decisions on a 256 KB stack: at most 2d + 2 steps per new category set, one step for a
repeated question, d walks of the own inputs in all, no stack overflow. A chain of linked decisions is in practice as deep as the
nesting of public operations, which the call stack itself bounds; the iterative form removes the dependence on it.

**Tests (Security).** `TypeResolution_IsLinearOnChains` (four families at two sizes: steps within 2 × the visits of the walk and
4 × the nodes per side of a comparison, doubling with the size), `ArrayAccess_OverAForeignArrayType_IsNeverAskedItsElementType`,
`DecisionChains_AreResolvedIterativelyAndLinearly` (no risk, near and far positives, another category, recorded answers, linear steps,
small stack). Mutations M28 (memo not kept), M29 (element-type rule ignored), M30 (answers not recorded), M31 (recursive
`IsKnownPossible`).

**Mutations after the resource review** (worktree at `7f4cac4d`, the same Unit and Security filters): 28 entries, 27 applicable, all
detected. 26 by failed tests (M01–M14, M16–M30 but M15; M22–M24 with their patterns updated to the memoized resolution), and M31
(a recursive `IsKnownPossible`) by the abortion of the Security run: the 100,000-decision chain overflows the stack of its 256 KB
thread, which ends the test host (`mutres.py` counts only the failures recorded in a `.trx`, so it lists M31 as surviving; the run
log shows the stack overflow inside `IsKnownPossible`). M15 still does not apply (its code is gone, M26 covers it).

**Results on `7f4cac4d`.** Probes identical (0 wrong of 207, 171 of 171 scenarios identical, 0 / 16,321 user calls, adversarial
identical). Families: the 144 points identical (`z16` = `k16` = 3,110, `o10` 1,395; median allocation ratio 1.002); the profiles carry
the new counters (`e32`: 145 resolutions, 151 steps; `o10`: 291 resolutions, 375 steps; `DecisionChainSteps` there counts the
questions asked of a one-decision chain). Complexity campaign: 315 points identical; against `master` 279 identical, 26 lower, 0
higher. S5, the four `NaN` configurations and the permissive policy: anomaly sets and first results identical to `c481c588`; `signs`
and `reference` identical; DAG probes identical on every point completed on both sides (`mdagnone 16` stopped by the watchdog on one
side). Suites green in Debug and Release (Unit 15,409, Security 548, Functional 383); both harnesses and the three probes build.

### 31.9 Final review (2026-12-08)

**V1 — intermediate types of an array access: a defect, fixed.** `Expression.Block(Type, …)`, `Expression.Condition(…, Type)` (and a
coalescing with a conversion) store an explicit type that may differ from the type of the child the chain follows; the framework
accepts a hostile `Type` object there as long as it is assignable from the child's type (a `TypeDelegator` over `double[]` is). An
array access over such a block computes its type with `GetElementType()` on the block's own (hostile) type. The memo of round 2
decided the element-type risk from the type at the *end* of the chain (`double[]`, runtime), so the classification answered none and
the walk then asked the hostile `GetElementType` (reproduced: the armed type threw from `Scan`, and from `TypeReadRisk` itself for the
conditional). Fix (conservative, linear): an array access of a chain whose suffix reads no foreign object reads its operand's
effective type, from the operand itself, never substituted by a child's, and reports foreign metadata when that object is foreign
(`IsForeign` asks only `GetType()`); the flag `EndTypeForeign` is gone. The read is the framework's computation of the operand's type,
O(depth) once per array access, the residual cost already documented (P9.3). Security test
`ArrayAccess_OverAnExplicitlyTypedOperand_IsNeverAskedItsElementType`: block and conditional, resolution from the access directly and
over an already memoized suffix, the classification under the three category sets, the algebraic relation; no armed call. Mutations
M23, M28 and M29 now fail it as well.

**V2 — `DecisionChainSteps`.** It counts the decisions inspected by the two searches of `Resolve` (answers already known, then own
inputs); the recording of the answer (`Record`) and the separate search of `IsKnownPossible` are not counted. The bound 2d + 2 is a
bound of these instrumented steps; a whole resolution stays O(d), with at most three passes over a chain of depth d (XML docs of the
counter).

**V3 — mutations.** 26 detected by assertions recorded in the test results; 1 (M31, recursive `IsKnownPossible`) detected by a stack
overflow of the test host, identified in the mutated method by the run log; 0 surviving; M15 not applicable. A general handling of
aborted runs in `mutres.py` is deferred (an aborted run is not counted as detected automatically).

**V4 — validation after the fix (`01042ecf`).** Probes identical (0 wrong of 207, 171 / 171 call scenarios identical, 0 user `Equals`
in algebraic decisions over opaque constants, adversarial identical). Families: 144 points identical to round 2 (`e32` 23,480, `o10`
1,395, `r16` 5,475, `z16` 3,110 visits; median allocation ratio 1.000). Complexity: 315 points identical to round 2; against `master`
279 identical, 26 lower, 0 higher. S5 and the four `NaN` / permissive configurations: anomaly sets and first results identical
(70,785 cases); `signs` and `reference` identical. DAG probes: identical on every point completed on both sides; `mdagnone 16` is
complete on both sides this time (1,703,946 / 1,441,957 visits, identical); `mdaglong 8` was stopped by the watchdog in the loaded
run and, rerun alone, is identical (66,588 / 17,216,183). Targeted mutations M22–M24, M28, M29 detected. Suites Debug and Release:
Unit 15,409, Security 549, Functional 383, 0 failure; release-warnings gate and both harnesses build.

**Residual limits (accepted at merge).**

- The framework computes the derived `Expression.Type` of a block, a conditional, a coalescing or an array access by recursing over
  the same chain: O(depth) per read, bounded by the validated depth, paid by every consumer (the public comparer too).
- The structural comparison of DAGs follows occurrences, not distinct nodes (exponential in sharing, bounded by the structural
  budget; historical).
- The historical public comparer keeps its exponential behaviors (its preliminary simplification and its occurrence walk).
- Reads of foreign metadata outside the algebraic relation and the classification (the historical public comparer, the rules'
  own reflection reads, the framework's validation at construction) are unchanged.

## 32. Lone negated products C1/C2 (mission SIGN-C, audit, no production change)

Mission of 2026-12-08, base `master` `5556049a` (#734 merged, checked against `origin/master`). The dual convention (§29) carries the
sign of a product with an admitted coefficient in the coefficient whenever a sum collects it; a lone negation keeps its node
(§29.12). The mission studied the absorption of that negation into the coefficient: **C1** `-(-2 * x)` gives `2 * x`, **C2**
`-(c * x)` gives `(-c) * x` for both signs. Not to be confused with the C1/C2 admission missions of the Flatten chains. **The
production change is rejected** (§28 of the brief: no new cycle, no new multi-pass case, no lost acquisition); the engine of
this branch is `master`. The variants live in the audit commit `43846700` of the branch `exp/signc-variants`, pushed as an
independent branch that is never to be merged; its directory `audit/signc` keeps the production candidate C2-F as a patch, the
campaign drivers and their parameters, the comparison tools, the minimal reproductions, the compact results, and the way to rebuild
C2-F on a future `master` (`audit/signc/README.md`). The full raw outputs (628 MB) stay on the audit workstation.

### 32.1 Baseline

Measured in a detached worktree of `5556049a` and checked again with the variant switch at `ref` (identical record by record):
anomalies `terminate` 0, `inventory` 0, `converge` 54, `canon` 1, `comparer` 0, `diff` 1, `effects` 1, `s3` 1 (70,785 `converge`
cases); stability free `fixed@2` 92, `fixed@3` 1, 52 L-3 cycles (46 of period 2, 6 of period 3); bound `fixed@2` 90, `fixed@3` 1,
no cycle; `signs` 102 records, 0 anomaly, 82 free association-dependent placements, 0 bound, 28 distinct forms. The four `NaN`
configurations and the permissive policy give the anomaly sets of §31. These are measured, not copied from #734.

### 32.2 Reproductions (phase B)

`master`, free and bound alike, each a fixed point after one call (harness command `signc`, 65 templates of phases B and H):

| Source | `master` | C2-F |
|---|---|---|
| `-(-2 * x)`, `-(x * -2)`, `-2 * (-x)` | `-(-2 * x)` | `2 * x` |
| `-(2 * x)`, `-(x * 2)` | `-(2 * x)` | `-2 * x` |
| `-((-2 * x) - (2 * y))` | `-(-2 * (x + y))` | `2 * (x + y)` |
| `(-2 * (x + y)) + (-2 * z)` | `-(2 * (x + (y + z)))` | `-2 * (x + (y + z))` |
| `-(2 * (x - y))` | `2 * ((0 - x) + y)` (F2) | the same |
| `-(-2 * (x - y))` | `-2 * ((0 - x) + y)` (F2) | the same |
| `-(x * (2 * y))`, `-(2 * (x * y))` | `-(2 * (x * y))` | `-2 * (x * y)` |
| `0 - (2 * x)`, `(1 - (2 * x)) - 1` | `-2 * x` (dual) | the same |
| `0 - (-2 * x)` | `2 * x` (dual) | the same |
| `w / -(2 * x)` | `-(w / (2 * x))` | `w / (-2 * x)` |
| `(-(2 * x)) ^ 2`, `z ^ (-(2 * x))`, `sin(-(2 * x))` | negation kept inside | `-2 * x` inside |

Already resolved since #727 (DUAL, K/N/F): the subtracted forms (`0 - (2 * x)`, `0 - (-2 * x)`, `(1 - (2 * x)) - 1`) and the
products of mixed sums (F2). Still present: every lone negation of a product with an admitted coefficient, whatever its source
(source negation, `MultiplicationWithNegate`, `x * -1`, `BuildCanonicalProduct`, a factoring rule, a negated sum reduced to one
product). Values: identical to the source on every sample except the signed zeros and the absorptions of the canonical sums (S3
latitude, the same classes as `master`).

### 32.3 The producers of lone negations (phase C)

| Site | Provenance | Operand prepared | Finalized after | Collected by a sum | F2 | F3 |
|---|---|---|---|---|---|---|
| `FinalizeExpression` of `Negate` (`TryFoldNegation`, N, F2) | source, `0 - t` (`SubstractionWithZero`), `(-a) - b`, `-(a - b)` | yes | — | when a parent sums it | yes | through the parent |
| `BuildOrientedNegation` | `MultiplicationWithNegate`, `x * -1`, `-1 * x`, `DivisionWithNegate`, `BuildCanonicalProduct` (negated factors), refused-chain finishing | yes | no (returned by the rule) | when a parent sums it | yes | through the parent |
| `BuildNegation` | `IsNegatedSum`, `NegateSubtractedSum`, factored coefficients of K (`IsSubtractedCoefficient`), `BuildOrientedFactoredProduct` | yes | no | rarely (a negated sum is a root or a factor) | no | no |

`IsNegatedSum` and `NegateSubtractedSum` never hand a product with an admitted coefficient to `BuildNegation` (the dual convention
has already moved its sign); the factored coefficient of K and `BuildOrientedFactoredProduct` can. Every site goes through
`TryFoldNegation`, a static method shared by every simplifier, so a new case in it would reach the derived simplifiers (C2min
below). The recognition is the one of DUAL (`TryFindDualCoefficient`, `TryNegateDirectCoefficient`, `IsDualCoefficient`,
`TryNegateConstant`): a constant number of reads, opacity and provenance first, no walk; the admitted domain is unchanged.

### 32.4 Variants (phases F, G, H)

All in `exp/signc-variants`, selected per thread by `S5_SIGNC_VARIANT`; every variant reads back its switch, and a variant the
checkout does not have fails the run (exit code 3).

| Variant | Placement |
|---|---|
| REF | `master` |
| C1 | negative coefficients only, after N and F2, built-in simplifier only |
| C2min | both signs, a third case of `TryFoldNegation` (every site, every simplifier) |
| C2-F | both signs, after N and F2 at the three sites, built-in simplifier only (`StabilizesRebuiltForms`), user-code guard |
| F-C2 | the same before F2 |
| `+nodual` | the variant with `DualSignConventionDisabled` |

**Placement against F2.** F2 orients `-(2 * (x - y))` as `2 * ((0 - x) + y)`, the form a sum gives `a - 2 * (x - y)`. C2min and F-C2
absorb first and give `-2 * ((0 - y) + x)`, so `a + -(2 * (x - y))` and `a - 2 * (x - y)` give two forms (and `-(2 * (x - y))` free and
bound differ by L-3), and `-(2 * (x - y)) + 2 * (z - y)`, factored as `2 * ((0 - x) + z)` on `master`, is left as two products. C2-F
keeps F2's priority and agrees with it on every shape of phase H; it is the only placement that satisfies the measured
interactions with F2. It remains a **candidate architecture, not validated for production**: §32.5 lists what it breaks today. C1 is partial (§25.5): `-(-(-2 * x))` keeps `-(2 * x)` where the
other placements of the class give `-2 * x`.

### 32.5 Convergence and canonicity (phases J, K, U)

Each variant against REF, the anomaly sets compared record by record (70,785 `converge` cases, stability free and bound, `signs`):

| Variant | First results changed | New multi-pass | New cycles | Removed | `signs` | Other S5 anomalies |
|---|---:|---|---|---|---|---|
| C1 | 113 | nested#3713 (free and bound) | — | — | identical records | identical |
| C2-F | 381 | nested#3713 (free and bound) | gen#3759 (free, period 2) | gen#821 | identical records | identical |
| C2min | 388 | nested#3713, gen#3367 `fixed@2` | gen#3759 | gen#821, gen#3367 `fixed@3` | identical | identical |
| F-C2 | 388 | as C2min | gen#3759 | as C2min | identical | identical |
| C2-F `+nodual` | 473 | 109 (the `0 - (c * t)` forms re-entered: `z`, `e`, `k`, `o` families, nested and generated cases) | | | | |

C2 is therefore not coherent without the dual convention (expected: it is the dual convention applied to lone terms). Under C2-F
the four `NaN` configurations (conservative, mathematical, mathematical with `TrustDeclarations`, aggressive) and the permissive
policy give the same picture: the same two additions, gen#821 removed, every other anomaly set identical; gen#983 and gen#3391 stay
fixed points (`NaN`), and no `NaN` decision changes. The `reference` campaign (C2-F against REF) classifies 379 changed `converge`
results as fixed points and 2 as not fixed (nested#3713, gen#3759); `terminate` 331 / 3, `diff` 38 / 1, `effects` 25 / 1.

**What C2-F improves.** Of the 381 changed first results, 259 keep their size and 108 shrink; the changed results held 364 negation
nodes on REF and 4 under C2-F. The lone forms of one value class become one form; nested#1470 and nested#1860 (two old residues of
C2 in #727) are fixed points with the dual form.

**What it breaks.** 14 results grow:

| Case | REF | C2-F | Mechanism |
|---|---|---|---|
| nested#3713 | `0` (one call) | `2 * ((y * A) + (y * B))`, then `0` | P3 |
| nested#80, gen#442, gen#187, gen#821, gen#3891 | factored (`1E+300`, `1`, …) | `(-1E+300 * x) + (1E+300 * (1 + x))`, … | P1 |
| gen#1499, gen#2814, gen#3458 | `(2 * (y * z)) / 0.5` | `-((-2 * (y * z)) / 0.5)` | P2 |
| gen#3759 | `-(-0.03125 + (z + (y + Q)))` | a flat sum whose `0 - z`, `0 - y` swap at every call | P4 |

10 existing Unit tests fail under C2-F (measured with the candidate in place): seven pin the lone forms (expectations a production
change would keep on the historical engine), three protect invariants — `DualConvention_FactoredChainsConvergeInOneCall`
(`1E+300 * (1 + x) + -(1E+300 * x)` is no longer factored), `Nested3674AndNested3002_AreFixedPointsOnMaster_AndFactorTheirCoefficient`
(nested#3002 gives `(-2 * (2 + z)) + (2 * (x / (z * x)))`, P1) and `DerivedKeys_NeverAlterTheKeysOfTheirNode` (a result is no longer a fixed point).

### 32.6 Old residues of C1/C2 (phase K)

| #727 residue | REF (`5556049a`) | C2-F | |
|---|---|---|---|
| gen#3759 (C2 against V1) | fixed point, negated sum | free cycle | P4, still present |
| gen#3391 (`NaN` fold) | fixed point | fixed point | resolved by NAN |
| nested#1470, nested#1860 | fixed points, `-(2 * S)` | fixed points, `-2 * S` | resolved by DUAL + K/N/F |
| gen#643, gen#402, gen#983, gen#2611, gen#699 | fixed points | fixed points | unchanged |
| the 103 `C2 alone` residues of #727 (`-2 * x` against `0 - (2 * x)`) | — | absent | resolved by DUAL (the sums carry the sign in the coefficient) |

### 32.7 The four mechanisms (each a class that already exists on `master`)

Every residue of C2-F is a source whose negation node protected it from a mechanism that `master` already applies to the dual
source of the same value. C2 does not create the mechanisms; it removes the negation that kept these sources out of them. The
mission still refuses them (a new cycle and a lost acquisition are not acceptable because their mechanism exists elsewhere).

- **P1, opposite coefficients.** `-(2 * x) + 2 * (1 + x)` gives `2` on `master` (`AdditionWithNegate` builds the difference
  `2 * (1 + x) - 2 * x`, which `SubstractionOfEqualsElements` factors), while `(-2 * x) + 2 * (1 + x)` stays unfactored: no binary
  rule relates `-c` and `c` in a sum (§29.2 item 4 restricted `TryAddOppositeProduct` to equal coefficients for this reason).
  Under C2 the negation is absorbed before the parent sees it, so the first source joins the second.
- **P2, quotient signs.** `DivisionWithNegate` extracts the sign of a negation node only: `w / -(2 * x)` gives `-(w / (2 * x))`,
  `w / (-2 * x)` keeps it. A source `-(w / -(2 * x))` folded both negations on `master`; under C2 the inner one is absorbed first and
  `-(w / (-2 * x))` keeps two signs. A sign convention for quotients (carry a negative coefficient of a factor of the numerator or
  the divisor) is a separate change.
- **P3, factored coefficient sums.** `AdditionOfEqualsElements` factors `(2 * (y * A)) + (2 * (y * B))` as `2 * ((y * A) + (y * B))`
  and leaves the common `y` to the next call: `(y - x) * (2 * y) + (x - y + 1) * (2 * y)` needs two calls on `master`, from both
  `2 * y` and `-(-2 * y)`. nested#3713 escaped it on `master` only because `-1 * (-2 * y)` stayed a negation and the constant
  `1E+300` let `SubstractionOfEqualsElements` cancel the terms; with `1000` instead of `1E+300`, `master` also needs two calls.
- **P4, L-3 next to a quotient by zero.** `(((x ^ y) / 0) / (-1000 * x)) - (z - (0.03125 - y))` is a free cycle of period 2 on `master`
  (`0 - z` and `0 - y` tie and swap), a fixed point when bound. gen#3759 reached the negated-sum form instead (its divisor
  `1E+300 / (-1 / x)` gives `-(1E+300 * x)`); under C2 it reaches the dual one.

### 32.8 Numeric exactness, effects, security, complexity

Not reached as production obligations (nothing is integrated); the properties of the candidate are those of DUAL (§29.5):
`-(c * t)` and `(-c) * t` are the same ring element on `short`, `int`, `long` and the same bits on `float` and `double` (a `NaN`
product keeping the sign and payload IEEE-754 leaves unspecified); the factor keeps its instance, its side and its single evaluation;
the recognition reads no foreign metadata beyond `TryFindDualCoefficient`; the candidate declined under the user-code guard. The
signc probe found no value difference beyond the S3 classes of `master` on its 130 cases. Mutations were not run (no mechanism is
integrated); the user-call probes of OCE were not run on the variants (their thread does not apply the audit switch), so the user
calls of C2-F are not measured.

**Complexity (phases V, W).** The 315 points of the complexity campaign (`measure`, limits lifted, deterministic counters): identical
between `master`, REF and C2-F (visits, structural visits, comparer simplifications, rule applications, user calls, output size and
the result text; none of them holds a lone negated product). DAG probes: the 40 points completed on both sides are identical; the
others were stopped by the watchdog of one run on the loaded workstation. Families (`measure` and `profile`, sizes 4–32, 48 families,
334 points): 292 identical (every historical family of the brief: `altsign`, `negcoef`, `negprodsum`, `sharedneg`, `negsum`, `subneg`,
the `dual*` families but one, K/N/F, F3, `NaN`, `dagfactor`, `e`, `o`, `r`, `z`, `k`, `p`, `B`; `z16` = `k16` = 3,110 and `o10` = 1,395
visits as in #734); `f3dag` 20 stopped by the watchdog on both sides. Changed:

| Family | n = 16 REF → C2-F | n = 32 REF → C2-F | |
|---|---:|---:|---|
| `dualfactored` | 4,585 → 2,028 | 27,057 → 10,692 | lower: the factoring rule's lone `-(2 * S)` no longer needs `TryAddOppositeProduct` |
| `scneg`, `scalt` | 568 → 505 | 1,904 → 1,777 | lower, linear |
| `scnest` | 107 → 51 | 211 → 99 | lower, linear |
| `scshared` | 145 → 153 | (comparer 296 → 266) | +5 % visits at small sizes, fewer comparer simplifications |
| `scfactneg` | 1,560 → 2,435 | 5,224 → 14,843 | **higher and superlinear** (×6.1 from 16 to 32 against ×3.3), and another term order |

`scfactneg` (`x0/q + -(2*x1 + 2*y1) + -(2*x2 + 2*y2) + …`) is a sixth reason to wait for the prerequisites: the absorbed products
`-2 * (x + y)` enter the refused chain as products with a coefficient, which every level factors again (the P1/P3 classes). No time
or allocation is claimed: the workstation ran the variants in parallel.

### 32.9 Prerequisites and recommendation

These four prerequisites are kept as they were arbitrated; none is started by this pull request. *P1 is lifted by mission SIGN-P1 (§33).*

C2-F is the placement to integrate, after four separate changes (and a new measure of `scfactneg`), each measured on its own:

1. **P1** relate opposite admitted coefficients in a binary sum, so `(-c * u) + (c * v)` meets the factoring the difference meets
   (nested#80, gen#187, gen#442, gen#821, gen#3891, nested#3002, `DualConvention_FactoredChainsConvergeInOneCall`);
2. **P2** a sign convention for quotients whose dividend or divisor carries an admitted coefficient (gen#1499, gen#2814, gen#3458);
3. **P3** finish the factored coefficient sum of `AdditionOfEqualsElements` in the same call (nested#3713);
4. **P4** L-3, the ties of free parameters (gen#3759).

Then measure C2-F against that base with the campaigns of this section; the acceptance criteria are those of the mission plus
`ExpressionSimplifierNegatedProductTests`, whose prerequisite tests then change from pinned limits to the corrected behavior. C1 is
not an alternative (partial), and neither is C2 without the dual convention. At that future integration:

- the user calls of OCE must be measured on C2-F (the 171 scenarios and the substitutability matrix): they were **not measured** in
  this mission, because the probes' thread does not apply the audit switch;
- every obligation of a production change applies in full (exactness on every admitted type, the effects and evaluation order,
  provenance and opacity, the user-code guard, derived simplifiers, mutations), the arguments of §32.8 being arguments, not proofs;
- `scfactneg` is a complexity regression to examine again once P1 and P3 are corrected, before anything else;
- the historical campaigns do not show the absence of regression on the new families: the 315 complexity points hold no lone
  negated product and were identical by construction; only the `sc*` families and the reproductions of `signc` exercise C2.

### 32.10 Tests and harness

- `ExpressionSimplifierNegatedProductTests` (Unit, `S5-Audit`, 7 cases, pin `master`): the lone negations kept, the subtracted
  products carrying their sign, F2 on mixed sums, and one test per prerequisite (P1 opposite coefficients factored only through a
  negation, P2 quotient signs, P3 the second call of factored coefficient sums with nested#3713's one-call escape, P4 the free cycle
  next to a quotient by zero, a fixed point when bound); each case free and bound, fixed points by strict structural comparison,
  values classified against the source (exact bits by default, the S3 latitude only where a test states it).
- Harness: the command `signc` (`Campaigns.SignC.cs`, `--templates <file>`), the switch `S5_SIGNC_VARIANT` (`ref` on any checkout;
  the other variants need `exp/signc-variants`, read back, exit code 3 otherwise; printed by `signs` and `reference`, and `reference`
  compares the variant with `ref`), the families `scneg`, `scalt`, `scmixsum`, `scfactneg`, `scnocoef`, `scshared`, `scnest`.
- Review (R2): the `reference` summary prints what it compares (the active variant, the reference variant, the state of the dual
  convention in each, the other selectors); `S5_SIGNC_VARIANT` together with `S5_SIGN_VARIANT` (both control the dual convention) or
  `S5_REFERENCE_SWITCH` (another comparison) is refused with exit code 3, as an absent or unknown variant is. Checked: `ref`, an
  available variant (on `exp/signc-variants`), an absent variant, an unknown one and both incompatible combinations.
- Review (R3): fixed points and cycles are decided by a strict structural comparison (`ExpressionComparer.StructuralEqualsRaw` and
  the formatted text), never `ExpressionComparer.Default`; the intermediate and final forms of P3 and both members of the P4 cycle
  are compared with their source (exact bits, two `NaN`, an infinity only against the same infinity; the S3 rounding latitude only
  for the reassociation of P3), on samples that reach an infinity and a `NaN`.
- Security count (R1): #734 reported 549, the tests discovered; this section reports 546, the tests passed. The suite is the same
  (this branch adds no Security test): 549 discovered in Release and in Debug, no filter, 546 passed, 3 not executed — the
  Authenticode tests reserved to other platforms (`HasValidAuthenticodeSignature_OnNonWindows_ThrowsPlatformNotSupportedException`,
  `TryCreate_ReturnsNull_OnNonWindowsPlatform`, `VerifyAuthenticodeSignature_OnNonWindows_ThrowsPlatformNotSupportedException`).
  Likewise Unit: 15,416 discovered (the 15,409 of #734 and the 7 cases of this branch), 15,415 passed, 1 not executed.
- Suites on this branch (no production code changed): Unit 15,415 passed in Release and in Debug (1 pre-existing not
  executed), Security 546 passed in Release and in Debug (3 pre-existing platform ignores), Functional 383 passed in Release and in
  Debug; release-warnings gate passed; the harness builds. The candidate C2-F (not kept) failed 10 Unit tests (32.5).

### 32.11 Remaining limits

- L-11 (new in the S5 table): lone negated products keep their node while sums carry the sign in the coefficient, two forms per
  value class (`-(2 * x)` and `-2 * x`, `-(-2 * x)` and `2 * x`, `-(w / (2 * x))` and `w / (-2 * x)`).
- P1–P4 above, each pre-existing on `master` for the dual sources.
- L-3, the `-(sum)` residue of §17 and the merged monomials of a mixed sum (§29.12) are unchanged.

## 33. Opposite coefficients in a binary sum (mission SIGN-P1)

Mission of 2026-12-08, base `master` `98f6ec48` (#735 merged, checked against `origin/master`), branch
`fix/expression-opposite-coefficient-factoring`. §32.9 lists four prerequisites of C2-F; this mission lifts the first one only, **P1**:
`(-c * u) + (c * v)` now meets the factoring that `(c * v) - (c * u)` meets. P2 (quotient signs), P3 (finishing of factored
coefficient sums), P4/L-3 and L-11 stay open; C1 and C2-F are not integrated. The variants live in branch `exp/p1-variants`
(never to be merged), the C2-F replay in branch `exp/p1-c2f`.

### 33.1 Baseline (phase A)

Measured in a detached worktree of `98f6ec48` (not copied from #735): anomalies `terminate` 0, `inventory` 0, `converge` 54,
`canon` 1, `comparer` 0, `diff` 1, `effects` 1, `s3` 1 (70,860 `converge` cases: the 70,785 of §32 and the 75 points of the eight
`p1*` families added by this mission, which the baseline harness builds too); stability free `fixed@2` 92, `fixed@3` 1, 52 L-3 cycles
(46 of period 2, 6 of period 3); bound `fixed@2` 90, `fixed@3` 1; `signs` 102 records, 0 anomaly, 0 bound association-dependent
placement, 28 distinct forms. The reproductions of §32.7, free and bound, each a fixed point after one call:

| Source | `master` |
|---|---|
| `-(2 * x) + 2 * (1 + x)` | `2` |
| `2 * (1 + x) - 2 * x` | `2` |
| `(-2 * x) + 2 * (1 + x)`, and its seven placements of the coefficients and of the terms | `(-2 * x) + (2 * (1 + x))` |
| `(-1E+300 * x) + 1E+300 * (1 + x)` | unfactored; the negated placement gives `1E+300` |
| `(-2 * (x - y)) + 2 * (z - y)` | `(-2 * ((0 - y) + x)) + (2 * ((0 - y) + z))` free, `(-2 * (x + (0 - y))) + …` bound (L-3); the negated placement gives `2 * ((0 - x) + z)` |
| `(-2 * (x + y)) + 2 * (x + z)`, `(-2 * (x / y)) + 2 * (z / y)` | unfactored |
| `(-2 * x) + (2 * y)`, `(-2 * (x * y)) + 2 * (x * z)` | factored by the global factoring of the canonicalization (`2 * ((0 - x) + y)`, `2 * (x * ((0 - y) + z))`) |

### 33.2 The root cause (phase C)

`AdditionOfEqualsElements` decomposes each operand as `a * b` (or augments a non-product as `1 * t`) and compares, through one
`FactorEqualityProbe` (the relation of the running operation, OCE-I): `ll`/`rl` (both non-augmented), then `ll`/`rr`, `lr`/`rl`,
`lr`/`rr`; the first equal pair is the common factor, the other two operands the coefficients; equal leading and trailing factors with a
non-constant coefficient give `2 * t` at once (S5A-05). `SubstractionOfEqualsElements` makes the same comparisons and cancels when
the coefficients are equal too. Both build with `BuildOrientedFactoredProduct` (F), which calls `BuildFactoredProduct`: the
coefficient is folded (`TryFoldFactoredCoefficient`), canonicalized for the built-in type (`CanonicalizeFactoredCoefficient`, K's
bound of 16 atomic terms for added coefficients, monomials only for a difference), or aggregated (`AggregateFactoredCoefficient`), then
the product is rebuilt canonically (`BuildCanonicalProduct`) and the identities of `MultiplicationWithZeroOrOne` applied. Nothing is
prepared again: the coefficients and the factor are prepared operands of the rule.

The historical placements reach a difference of **equal** coefficients: `-(2 * x) + 2 * (1 + x)` reaches `AdditionWithNegate`, which
builds `2 * (1 + x) - 2 * x` (the forms of the comparison reused, P16), and `SubstractionOfEqualsElements` finds `2 = 2`, swaps, and
factors `2 * ((1 + x) - x)` = `2`. The dual placement `(-2 * x) + 2 * (1 + x)` reaches `AdditionOfEqualsElements` with the coefficients
`-2` and `2`: no comparison relates them (the probe compares values, and `-2 ≠ 2`), the other factors differ, the rule returns `null`.
The canonicalization then refuses the pair too: its global factoring (C3c) indexes coefficients by magnitude but only merges
monomials whose factor part is a parameter, a product, a power or a call (`IsMergeableMonomial`), so a single sum or quotient factor
(`2 * (1 + x)`, `2 * (y / z)`) is opaque to it, while `(-2 * x) + (2 * y)` is factored there. `TryAddOppositeProduct` (§29.2 item 4)
cannot help: it builds the dual sum only for a negated product whose opposite coefficient equals the other one, precisely so that
pairs of equal coefficients keep the difference the subtraction rule factors.

### 33.3 Reproductions (phase B)

The six cases of §32.9 are C2-F residues: on `master` they are fixed points whose negation node keeps them away from the dual
placement. Their dual placements (the sign carried by the coefficient, as C2-F rewrites them) reduce to the P1 shape:

| Case | `master` (negated placement) | dual placement on `master` | dual placement, this branch | Class |
|---|---|---|---|---|
| nested#80 | `1E+300` | `(-1E+300 * x) + (1E+300 * (1 + x))` | `1E+300` | P1 |
| gen#442 | `1` | `((-1E+300 * y) + (1E+300 * (1 + y))) / 1E+300` | `1` | P1 |
| gen#821 | `2 * ((0 - (y * x)) + (x * (1 + y)))` | `(-2 * (y * x)) + (2 * (x * (1 + y)))` | the negated placement's form | P1 (then P3, as `master`) |
| gen#187 | `-0.5 * (…)` factored | `(…) * ((0.5 * x) + (-0.5 * (1 + x)))` | factored | P1 |
| gen#3891 | divisor `3 * ((0 - (z * …)) + …)` | `(-3 * (…)) + (3 * …)` | factored | P1 |
| nested#3002 | `2 * (-2 + ((0 - z) + (x / (z * x))))` | `(-2 * (2 + z)) + (2 * (x / (z * x)))` | factored | P1 |

`DualConvention_FactoredChainsConvergeInOneCall`, `Nested3674AndNested3002_AreFixedPointsOnMaster_AndFactorTheirCoefficient` and
`DerivedKeys_NeverAlterTheKeysOfTheirNode` pass unchanged (they failed under C2-F on `master`, §32.5). No case of the list is P2, P3 or
L-3 only; gen#1499, gen#2814, gen#3458 (P2), nested#3713 (P3) and gen#3759 (P4/L-3) are untouched by P1 (§33.12).

### 33.4 The domain (phases D and E)

The recognition is the one of DUAL, reused without a second definition: `TryFindDualCoefficient` on each operand (a `Multiply` node,
never checked, no opaque operand, ordinary arithmetic with the provenance read first, a direct constant operand of the product's type
admitted by `IsDualCoefficient`), then `AreOppositeDualCoefficients`: the same declared type and `a == -b` on the native boxed values
(`int`, `long`, `short`, `double`, `float`). The admitted domain is unchanged: `short`, `int`, `long` of magnitude above one and not
minimal, finite `float` and `double` other than zero and `±1`. Refused: checked, custom, impersonated and lifted operators, `decimal`,
unsigned and nullable types, enumerations, boxed values, minimal integers, signed zeros, `NaN`, infinities, `±1`, two declared types,
nearly opposite values (`2` and `-2.0000000000000004`), and a product whose other operand is a constant (a pair some fold declined,
S5A-04). No coefficient is searched inside a factor; no conversion, no tolerance, no comparer is used.

### 33.5 Variants (phases F, H, I)

In branch `exp/p1-variants`, selected per thread by `S5_P1_VARIANT` (read back; a variant the checkout does not have fails the run with
exit code 3; refused together with `S5_SIGNC_VARIANT`, `S5_SIGN_VARIANT` or `S5_REFERENCE_SWITCH`):

| Variant | Placement |
|---|---|
| REF | `master` |
| A | the recognition before the historical comparisons of `AdditionOfEqualsElements`, direct construction |
| B | the recognition after them (residual), direct construction |
| C | residual, through the historical difference `(c * v) - (c * u)` transformed from the prepared positive product |
| B+W | B with `TryAddOppositeProduct` also building the dual sum of a pair of equal coefficients |

Two measured corrections are common to every variant (§33.6). With them, A, B, C and B+W give **the same anomaly sets, the same first
results and the same family results**: 31 first results of `converge` change (2 cases of the historical corpus and 29 points of the
new `p1*` families, §33.10), 30 of them fixed points; the only new multi-pass point is `p1extra` n = 2 (P3, §33.9), accepted by
arbitration; no cycle, `signs` identical (102 records, 0 bound association-dependent placement, 28 forms). On the historical shapes of phase H (`(-2 * x) + 2 * x`, `2 * x + (-2 * x)`, `(-2 * (x + y)) + 2 * (x + y)`,
`(-2 * (x - y)) + 2 * (y - x)`, `(-2 * (x * y)) + 2 * (x * z)`, `(-2 * x) + 2 * (x * y)`) every variant keeps the result of `master`:
a pair of identical factors is cancelled by the historical comparison before the residual case is asked, and A gives the same
cancellation through the coefficient `x - x`. The variants differ in cost only (`p1*` families, n = 32, visits / comparer
simplifications): `p1flat` REF 79,251 / 73,216, A 1,959 / 244, B 3,417 / 368, C 3,550 / 554; `p1alt` 16,842 / 12,642, A 4,900 / 2,142,
B 10,322 / 3,162, C 11,852 / 4,692; every historical family is identical point by point in the five configurations. A saves the
historical comparisons on the pairs it takes, but it reverses the priority of the historical factorings (a pair with a common factor
would be decided by the coefficients first): measured equivalent today, it is a weaker contract. C re-prepares the rebuilt product.
W changes nothing measurable: the pairs of equal coefficients it would add are factored by the historical difference anyway.
**Retained: B**, with the direct construction and `TryAddOppositeProduct` unchanged (§29.2 item 4 kept).

### 33.6 Two measured corrections (phases J and K)

- **F3 keeps its pairs.** Residual, the recognition still ran before the canonicalization reached F3: `(-2 * (x - y)) + 2 * (y - x)`
  gave `2 * ((-2 * x) + (2 * y))` in two calls instead of F3's `4 * ((0 - x) + y)` in one. The recognition now declines a pair that F3
  relates (`IsRelatedSumFactorPair`: F3's own recognition of a product of one sum factor, the same other factors, `RelateSums` Same or
  Opposite), so the relation Same/Opposite/Different of F3 decides those pairs as on `master`. Bounded: the right spines are pre-tested
  (`HoldsSumFactor`), the sums collected only for two candidates, at most `OppositeSumNodes` nodes each, against the structural budget.
- **The binary finishing knows the pair.** A refused chain whose last canonicalization put such a pair at the bottom of its spine
  (`a + (-2 * x) + 2 * (1 + x)` rebuilt as `a + ((-2 * x) + (2 * (1 + x)))`) was factored only by the next call: the pre-test of
  mission B (`SharesBinaryFactor`) compares factors by raw equality. It now also accepts two operands with opposite admitted direct
  coefficients the residual case admits (`HasOppositeCoefficients`), and the finishing reruns the node through the rules as the next
  call would (§23). The chain gives `2 + a` in one call. Review R1 (§33.16) restricted that test to added pairs and to the rule's own
  decision.

### 33.7 Construction (phase G)

`BuildOrientedFactoredProduct(Subtract, v, u, c)`: exactly the call the historical difference makes once its comparisons found `c`
(the factor of the positive product first, the coefficient node of the positive product). F orients nothing (a positive factor); the
coefficient `v - u` is finished by the mechanisms of the difference (fold, canonicalization for the built-in type with the K bound,
aggregation), the product rebuilt canonically, the identities applied. No second implementation, no rule called outside its
admission, nothing prepared again. The matrix of `ExpressionSimplifierOppositeCoefficientTests` checks that the dual placement gives
the **same structure** as the negated placement, free and bound, for ten factor kinds, four sides, two orders, copied and shared
factors and three magnitudes (480 cases), plus 15/16/17-term sum factors.

### 33.8 Exactness, effects, policies, metadata (phases L to Q)

- **Exactness.** The factoring is the one of the historical difference, not a new IEEE-754 identity. On `short`, `int`, `long` the
  factored result computes the same ring element as the source (tested with the minimal and maximal factors, wrapping products,
  coefficients `2` and `MaxValue`, `-MaxValue`). On `double` and `float` it computes **the bits of the historical negated placement's
  result** on every special sample (subnormals, signed zeros, epsilon, extreme values, adjacent magnitudes, overflow to an infinity,
  absorption, `NaN`, infinities); against the source it takes the S3 latitude of the difference: `(-1E+300 * x) + 1E+300 * (1 + x)`
  gives `1E+300` where the source gives `1.0000000000000002E+300` at `x = 1.5` (rounding), `(-2 * (x / y)) + 2 * (1 + (x / y))` gives
  `2` where the source gives `NaN` at `y = 0` (the cancellation `t - t` of the symbolic contract), `(-2 * (x - y)) + 2 * (z - y)` a zero
  of the other sign: the same classes `master` gives the negated placement. The `s3` campaign is unchanged (1 anomaly, the same).
- **Effects.** `AdditionOfEqualsElements` is not an audited rule: it runs only when `HasInertOperands` proves both operands
  discardable, repeatable and reorderable, so the factoring never touches a call, an observable getter, an assignment, a throwing
  integer division or a pinned factor; `CanDiscard`, `CanRepeat`, `CanReorder` and the gate are unchanged. The `effects` campaign is
  unchanged (1 anomaly, the same), and the 171 user-call scenarios of OCE are identical to `master` (calls, order, arguments, exceptions).
- **Policies.** Conservative, Mathematical, Mathematical with `TrustDeclarations`, Aggressive and the permissive policy: anomaly sets
  identical to REF, record by record, gen#983 and gen#3391 fixed points; `NaN` factors and `NaN` products give the result of the
  negated placement under every policy (the fold decision is not bypassed: coefficients `NaN` and infinities are never admitted).
- **Comparison policy (D1g).** The recognition reads constants by their native type: no `Equals`, no `GetHashCode`, no comparer; the
  only comparisons are the historical ones of the probe, under the relation of the running operation. The user-code guard of DUAL/OCE-I
  is reused (`UserCodeReachable`, decided at the first candidate): an operation of the public comparer that can reach user code keeps
  the historical result and counts a suspension; an algebraic operation is suspended only by the categories of its policy (a value
  whose conversion may run user code), not by an opaque constant whose only user code is its equality. Re-entrance: a public
  simplification started from a user equality observes its own thread's engine. AdversarialProbe identical; the 207 substitutability
  cases all `ok`.
- **Foreign metadata.** The recognition reads node types and the provenance of the operator method first (`IsOrdinaryBinaryArithmetic`),
  never a factor: a factor whose computed type comes from an impersonating method is not asked for it, an armed extension is never
  read, an impersonated or custom operator is refused, and the engine reads exactly what it reads with the factoring off
  (`ExpressionSimplifierOppositeCoefficientSecurityTests`). No `TypeReadRisk` call is added.
- **Derived simplifiers.** Built-in type only (`StabilizesRebuiltForms`): a derived simplifier without override, one observing
  `PrepareExpression` and `FinalizeExpression`, keep the results of the switched-off engine; the binary finishing already runs for the
  built-in type only.
- **Caches and prepared forms.** No form is prepared again, no key is computed or reused for the rebuilt product (it is a new node,
  keyed by the canonicalization that collects it), `FactorEqualityProbe` and the memos (P3, P9, P15, P16, P19d), the strict keys, the C3a
  metadata, the magnitude keys and the scopes are untouched; `DerivedKeys_NeverAlterTheKeysOfTheirNode` passes unchanged.

### 33.9 The P3 dependency (phase K)

One new multi-pass point, in a family of this mission: `p1extra` n = 2, `(x0 / q) + ((-2 * (z * x1)) + 2 * (z * (1 + x1)))`. The
first call gives `(x0 / q) + (2 * ((0 - (z * x1)) + (z * (1 + x1))))`, the second `(x0 / q) + (2 * z)`. It is **P3, already present on
`master`** for both historical placements of the same value:

| Source | `master` | this branch |
|---|---|---|
| `(a / q) + (-(2 * (z * x)) + 2 * (z * (1 + x)))` | 2 calls → `(a / q) + (2 * z)` | the same |
| `(a / q) + (2 * (z * (1 + x)) - 2 * (z * x))` | 2 calls | the same |
| `(a / q) + ((-2 * (z * x)) + 2 * (z * (1 + x)))` | 1 call, unfactored | 2 calls, as the two above |

The coefficient of a factored **difference** is canonicalized with its monomials only (K finishes the common factors of an added
coefficient only, §26.2), so the common `z` of `(z * (1 + x)) - (z * x)` waits for the next call. P1 makes the dual placement meet the
historical factoring, P3 included; the construction is the historical one. Lifting it is P3 (the finishing of factored coefficient
sums), a separate change: not integrated here. Pinned by `ExpressionSimplifierOppositeCoefficientTests.FactoredDifference_KeepsTheP3LimitOfItsNegatedPlacement`.
No corpus case of `converge`, `terminate`, the stability campaigns or `signs` is affected.

### 33.10 Campaigns (phases U)

Baseline and production (B) on the same harness, record by record:

| Campaign | REF | P1 (B) |
|---|---|---|
| `terminate`, `inventory`, `comparer` | 0, 0, 0 | 0, 0, 0 |
| `converge` (70,860 cases), `canon`, `diff`, `effects`, `s3` | 54, 1, 1, 1, 1 | the same records |
| `converge` first results changed | — | 31: 2 historical corpus cases (nested#2979, gen#3666) and 28 family points, fixed points; 1 family point not fixed (`p1extra` n = 2, two calls, P3, accepted) |
| stability free | `fixed@2` 92, `fixed@3` 1, 46 + 6 cycles | `fixed@2` 93 (`p1extra` n = 2), the same cycles |
| stability bound | `fixed@2` 90, `fixed@3` 1 | `fixed@2` 91 (`p1extra` n = 2) |
| `signs` | 102 records, 0 anomaly, 0 bound association-dependent, 28 forms | identical |
| `reference` (switch `OppositeCoefficientFactoringDisabled`) | — | `converge` 31 changed = 30 not-F fixed (2 historical, 28 family points) + 1 NOT-FIXED (`p1extra` n = 2); `diff` 1 not-F fixed (diff#310, historical corpus); `terminate`, `effects`, `dag` unchanged |
| four `NaN` configurations, permissive | — | the same as REF plus `p1extra` n = 2 |
| OCE: 171 call scenarios, AdversarialProbe, 207 substitutability cases | — | identical, identical, 207 `ok` |

The changed corpus results include nested#2979, gen#3666 and diff#310 (opposite-coefficient pairs of the generated corpora, now
factored). The 3,000 seeds of the grouped/levels invariant are part of `signs` (identical records, no grouped/levels difference); the
DAG probes are identical on the 41 points both runs completed (the others were stopped by the watchdog of the loaded workstation on
one side). The ten placements of §25.12 (`DualConventionResidues_GiveOneStructure`), the three F2 residues fixed by F3, the 468
cancellation reproductions and the 792 permanent cases of the DUAL review pass unchanged.

### 33.11 Mutations (phase T)

`tests/OpaqueConstantEqualityProbes/mutations.ps1 -MutationFile` on a worktree of the branch, Unit and Security filtered on the
expression tests of DUAL, SIGN-C, F3, K/N/F, sign equivariance and this mission:

| Mutation | Result |
|---|---|
| M01 recognition disabled | detected |
| M02 equal coefficients taken as opposite | detected |
| M03 approximate magnitudes | detected |
| M04 factors of the difference swapped | detected |
| M05 coefficient sign inverted | detected |
| M06 minimal integer admitted | detected |
| M07 checked product admitted (node type filter removed) | **equivalent**: `IsOrdinaryBinaryArithmetic` refuses a checked node too (its table holds no checked operator) |
| M08 custom operator admitted | detected |
| M09 user-code guard bypassed | detected |
| M10 derived simplifiers admitted | detected |
| M11 public comparer in the F3 guard | detected |
| M12 F3 guard removed | detected |
| M13 pre-test of the binary finishing not extended | detected |
| M14 constant factor admitted | detected |
| M15 recognition before the historical comparisons | detected (after adding the counter assertion on identical quotient factors; it first survived, since A and B give the same results) |
| M16 dual switch ignored | detected |
| M17 pre-test of the finishing ignores the context (a difference) | detected (review R1) |
| M18 pre-test weaker than the rule (no guard, no F3 refusal) | detected (review R1) |
| M19 F3 test before the guard | detected by the minimal structural budget of the historical policy (review R3) |
| M20 logical signs of a group ignored | detected (review R1, after adding the group pre-test assertions; it first survived) |

Not mutated: effect permissions and key reuse, which the retained architecture does not touch (no branch of this change exists there). Round of the review (M01–M20, on the revised engine): 19 detected, M07 equivalent; Security filtered on `ExpressionSimplifierOppositeCoefficientSecurityTests`.
Every mutation was restored (the mutated file rewritten from its saved content).

### 33.12 Complexity (phases V and W)

The 315 points of the complexity campaign are identical between REF and P1 (visits, structural visits, comparer simplifications, rule
applications, user calls, sizes, results); `z16` = `k16` = 3,110 and `o10` = 1,395 visits, as in #734. Families (`measure` and `profile`,
sizes 4–32): every historical family identical point by point (`altsign`, `negcoef`, `negprodsum`, `sharedneg`, `negsum`, `subneg`,
`mixsign`, the `dual*` families, K/N/F, F3, `NaN`, `dagfactor`, `bfsumcoef`, `e`, `o`, `r`, `z`, `k`, `p`, `B`, the `sc*` families);
`f3dag` 20 stopped by the watchdog on both sides, as in §32.8. The new families change, all downwards, with more factored results:

| Family | n = 8 | n = 16 | n = 32 |
|---|---:|---:|---:|
| `p1pair` | 1,182 → 669 | 6,918 → 3,513 | 46,358 → 20,077 |
| `p1alt` | 562 → 410 | 2,826 → 1,874 | 16,842 → 10,322 |
| `p1extra` | 3,206 → 736 | 21,394 → 2,452 | 142,073 → 8,295 |
| `p1mixsum` | 1,919 → 639 | 11,939 → 3,019 | 75,667 → 17,059 |
| `p1shared` | 1,133 → 325 | 4,057 → 893 | 16,181 → 2,797 |
| `p1flat` (variants measure) | 1,555 → 273 | 10,835 → 937 | 79,251 → 3,417 |
| `p1diffmag`, `p1nocoef` (controls) | identical | identical | identical |

The recognition is constant per candidate pair (two `TryFindDualCoefficient`, one typed comparison), asked only after the historical
comparisons fail; the F3 guard collects at most two bounded sums. Counters: `OppositeCoefficientFactorings` and
`OppositeCoefficientSuspensions` (`SimplificationMetadataStatistics`, opt-in, no allocation when inactive); the historical counters are
unchanged. Times and allocations are **not claimed**: the workstation ran the campaigns, the families and the suites concurrently.

### 33.13 C2-F replayed on P1 (phase X)

Branch `exp/p1-c2f` (never to be merged): this branch plus `audit/signc/c2f-production-candidate.patch` of `exp/signc-variants`,
applied cleanly; compared with P1 by its own switch (`S5_REFERENCE_SWITCH=NegatedProductAbsorptionDisabled`):

| Case | C2-F on `master` (§32.5) | C2-F on P1 |
|---|---|---|
| nested#80, gen#187, gen#442, gen#821, gen#3891, nested#3002 (P1) | lost factorings | **unchanged**: the residues are gone |
| gen#1499, gen#2814, gen#3458 (P2) | double quotient signs | the same |
| gen#3666 (P2) | — | double quotient sign `-((-2 * …) / z)` (P1 factors its sum first, so C2-F reaches the P2 shape) |
| nested#3713 (P3) | multi-pass | multi-pass |
| gen#3759 (P4, L-3) | free cycle | free cycle |
| `scfactneg` n = 32 | 5,224 → 14,843 visits | 5,224 → 14,843 (unchanged: P3) |

Anomaly sets: `converge` +1 (gen#3759 cycle), multi-pass +nested#3713, `signs` identical, the four `NaN` configurations and the
permissive policy the same picture; 380 first results changed. P1 is therefore sufficient for its class; C2-F still waits for P2, P3
and P4, as §32.9 states.

### 33.14 Tests

- `ExpressionSimplifierOppositeCoefficientTests` (Unit): the corrected sources (§32.7) and the historical form under the switch; the
  permanent matrix (480 cases); the domain (equal, nearly opposite, different magnitudes, `±1`, zeros, infinities, `NaN`, types,
  minimal integers, checked, `decimal`, nullable, deep coefficients, constant factors); the priority of the historical comparisons
  (counter on identical quotient factors), F3's pairs, F2 shapes, 15/16/17-term sums, refused chains finished in one call, the P3 pin
  (§33.9); integer ring exactness; floating-point bits of the historical result; the five `NaN`/trust policies; the user-code guard;
  derived simplifiers; counters and switches (P1 off, DUAL off).
- `ExpressionSimplifierOppositeCoefficientSecurityTests` (Security): hostile pairs refused without reading them; reads, results and
  exceptions of hostile inputs those of the switched-off engine; structural budget of a refused chain of pairs, a 2,000-deep factor on
  a 256 KB stack, a 2^24-occurrence additive DAG as both sum factors refused by the budget, the refused instance reusable; per-thread
  isolation and re-entrance through a user equality.
- Review R1–R3: `BinaryFinishingPretest_SelectsOnlyPairsTheRuleRewrites` (internal hooks `BinaryFinishingPretestForTesting`, `BinaryFinishingGroupPretestForTesting`), `RefusedChains_LoseNoHistoricalFinishing`, `F3Refusal_IsConservative`, `UserCodeGuard_ComesBeforeTheF3Test` (Unit), `UserCodeGuard_PrecedesEveryCollection` (Security).
- Revised: `ExpressionSimplifierNegatedProductTests.OppositeCoefficients_AreFactoredInEveryPlacement` (P1 lifted, the limit kept under
  the switch) and one line of `ExpressionSimplifierDualSignConventionReviewTests.FinalCancellation_GroupsByValueClass` (another factor:
  the pair is now factored as its negated placement; the historical unfactored form kept under the switch). P2, P3 and L-3 tests are
  unchanged.

### 33.15 Remaining limits

- P2 (quotient signs), P3 (finishing of factored coefficient sums: `p1extra` n = 2, nested#3713), P4/L-3 and L-11 stay open; C1 and
  C2-F are not integrated.
- P1 covers the binary sums of two products with direct admitted coefficients of one type. Not covered: a coefficient nested in a
  factor, refused types and values, pairs inside a canonical chain whose rebuilt spine does not put them side by side (they keep the
  canonicalization's grouping), and operations that can reach user code under the guard (historical results by design).

### 33.16 Review of the pull request (R1 to R4)

Review of `8e20d8a3` (CI 48065057953). The architecture B is kept as validated (recognition after the historical comparisons, direct
construction, DUAL domain, existing permissions, DUAL/OCE guard, `TryAddOppositeProduct` unchanged, built-in simplifier only).

- **Arbitration P3.** `p1extra` n = 2 is accepted **temporarily** as the only new multi-pass case: both historical representations of the
  same value already need two calls on `master`, and the dual form joins them (§33.9, pinned by
  `FactoredDifference_KeepsTheP3LimitOfItsNegatedPlacement`). P3 is the next mission, before P2. The arbitration covers no other case.
- **R1, the pre-test of the binary finishing.** `SharesBinaryFactor` serves the last node of a refused spine (an addition or a
  subtraction) and the first two terms of a group (`HasFactorableGroup`), and `FinishRefusedBinaryPair` selects the deepest candidate
  only and keeps the historical result when its re-run changes nothing: a candidate the rule cannot rewrite would hide a historical
  candidate above it. As written in `8e20d8a3`, the opposite test accepted a terminal subtraction, a group whose first two terms have
  different signs, a pair the guard suspends and a pair F3 relates. Reproductions (`RefusedChains_LoseNoHistoricalFinishing`: eleven
  shapes — terminal addition and subtraction, a refused pair, an F3 pair, a guarded pair, a historical group or sum factor above the pair,
  with F3 and with the guard, mixed signs, a subtracted opposite pair — in both orders and both associations, with and without P1):
  **no observable loss** in `8e20d8a3` (in these reproductions the canonicalization did not rebuild those shapes at the bottom of a refused spine: F3 pairs are
  merged before, a guarded chain holds a node the finishing does not re-run, a subtracted admitted product is written in its coefficient),
  but no guarantee either. The test is now restricted to the contexts where the rule can apply: the last node only when it is an
  addition, a group only when its two terms are both logically added (the signs are tracked through the crossed subtractions), and the
  decision is the rule's (`HasOppositeCoefficients`: switches, recognition, guard, F3 refusal). No loop over candidates, the bounds of
  mission B unchanged. The reproductions give the same results, candidates and finishings as `master` wherever P1 cannot rewrite, and
  the factored fixed points elsewhere; the S5 campaigns are identical to `8e20d8a3` record by record.
- **R2, the F3 refusal.** `IsRelatedSumFactorPair` is F3's recognition and `RelateSums`, not F3's whole admission: F3 also needs an
  `int`, `long`, `float` or `double` sum, no comparison memo depth, no tied terms (`HasTiedTerms`, L-3), a group within
  `OppositeFactorGroups` signatures and a mergeable group (`TryMergeOppositeGroup`). A pair P1 refuses and F3 does not merge keeps the
  result of `master`, which had no rule for it: the refusal is conservative and never removes a factoring (`F3Refusal_IsConservative`:
  a `short` pair, homonymous free parameters, the ordinary F3 pair). 15-, 16- and 17-term sums are F3's collection bound
  (`OppositeSumTerms` = 16): a 17-term sum is not admissible, so P1 factors it as the historical difference (`LongSumFactors_StayFixedPoints`).
  The XML documentation no longer states that F3 necessarily merges the pair.
- **R3, the guard placement.** Placement A (recognition, F3 test, guard) collected the sum factors of a pair against the structural
  budget before an operation of the public comparer refused the transformation; placement B (recognition, guard, F3 test) is retained:
  a suspended operation pays the recognition only. `UserCodeGuard_ComesBeforeTheF3Test` (user calls and results of the switched-off
  engine, suspension counted) and `UserCodeGuard_PrecedesEveryCollection` (Security: the minimal structural budget of the historical
  policy equals the switched-off engine's for related, unrelated, 16-term and shared sum factors) pin it. The guard domain,
  `ExpressionUserCodeReach` and `UserCodeDecision` are unchanged.
- **R4.** §33.5 and §33.10 corrected: 31 changed `converge` results = 2 historical corpus cases + 29 family points, 30 fixed points and
  `p1extra` n = 2.
- **Validation of the revised engine.** S5 campaigns, stability free and bound, `signs`, `reference`, the four `NaN` configurations and
  the permissive policy: identical to `8e20d8a3` record by record (0 first result changed out of 70,860); the 315 complexity points
  and the families identical (the `p1*` gains kept, `z16` = `k16` = 3,110); DAG probes identical on the 42 points both runs completed
  (the interrupted ones are not counted as validated); OCE 171 call scenarios identical, 207/207 substitutability cases `ok`,
  AdversarialProbe identical but for its allocation counters. Mutations M01–M20: 19 detected, M07 equivalent. Suites in Release and
  Debug: Unit 15,434 discovered / 15,433 passed / 1 not executed (pre-existing), Security 554 / 551 / 3 (Authenticode on other
  platforms), Functional 383 / 383 / 0; release-warnings gate passed.

## 34. Finishing of factored coefficients (mission SIGN-P3)

Mission of 2026-12-08, base `master` `03234a6b` (#736 merged, checked against `origin/master`), branch
`fix/expression-factored-coefficient-finalization`. §32.9 lists four prerequisites of C2-F; SIGN-P1 lifted P1 and accepted one
temporary multi-pass point, `p1extra` n = 2, which is **P3**. This mission lifts P3 for bounded coefficients: a binary factoring
whose two coefficients are products sharing a further factor extracts that factor in the same call. P2, P4/L-3 and L-11 stay open;
C1 and C2-F are not integrated. The variants live in branch `exp/p3-variants`, the C2-F replay in branch `exp/p3-c2f` (neither to be
merged).

### 34.1 Baseline (phase A)

Measured in a detached worktree of `03234a6b` with its own harness (no SIGN-P3 family): anomalies `terminate` 0, `inventory` 0,
`converge` 54, `canon` 1, `comparer` 0, `diff` 1, `effects` 1, `s3` 1 (70,860 `converge` cases); stability free `fixed@2` 93,
`fixed@3` 1, 52 L-3 cycles (46 of period 2, 6 of period 3); bound `fixed@2` 91, `fixed@3` 1; `signs` 102 records, 0 anomaly, 0 bound
association-dependent placement, 28 forms; OCE 171 call scenarios, 207/207 substitutability cases `ok`; `z16` = `k16` = 3,110 and
`o10` = 1,395 visits. These are the references of §33.16. The baseline multi-pass set holds `p1extra` n = 2 (P3, accepted by SIGN-P1),
gen#821 and nested#2545 (P3), eleven other corpus cases, and the 52 free cycles.

For a record-by-record comparison with the new families (§34.10), REF is the production branch with the extraction switched off
(`S5_P3_VARIANT=ref`, internal switch `FactoredCoefficientExtractionDisabled`), on the same harness: 70,905 `converge` cases (the
70,860 plus 45 points of the nine `p3*` families), `converge` 55 anomalies (54 + `p3nested` n = 8, no fixed point in eight calls),
stability free `fixed@2` 123, `fixed@3` 7, `fixed@4` 1, `fixed@5` 1, `fixed@7` 1, one point without fixed point, the same 52 cycles.

### 34.2 The two classes and their root cause (phases B and C)

`AdditionOfEqualsElements` and `SubstractionOfEqualsElements` extract **one** common factor and hand the two coefficients to
`BuildFactoredProduct`, which folds them (`TryFoldFactoredCoefficient`), canonicalizes them for the built-in type
(`CanonicalizeFactoredCoefficient`), aggregates their constants (`AggregateFactoredCoefficient`) or builds the ordinary node. Nothing
there factors the coefficient by a further common factor of its terms:

- **P3-A, differences of products.** `(a / q) + ((-2 * (z * x)) + 2 * (z * (1 + x)))` (the dual placement factored by P1), the negated
  placement `-(2 * (z * x)) + 2 * (z * (1 + x))` and the difference `2 * (z * (1 + x)) - 2 * (z * x)` all reach the difference of the
  coefficients `z * (1 + x)` and `z * x`. `CanonicalizeFactoredCoefficient` selects the `CommonFactors` mode only for an added
  coefficient (`added && hasProducts`, the K domain of §26.2); a difference is canonicalized with its monomials only and gives
  `(0 - (z * x)) + (z * (1 + x))`. The next call meets `z * (1 + x) - z * x` again, through `AdditionWithNegate`, and
  `SubstractionOfEqualsElements` factors `z`: `2 * z`.
- **P3-B, sums of products.** `(2 * (y * A)) + (2 * (y * B))` with sum factors `A`, `B` gives the coefficient `(y * A) + (y * B)`. It
  is added, but K's bound refuses it: `IsAtomicCoefficientTerm` refuses a term holding a sum (diff#3627, §26.13), so the historical
  node is kept, and the next call's `AdditionOfEqualsElements` factors `y`. nested#3713 under C2-F (`a * 2y + (1 - a) * 2y`) is this
  class: its coefficient terms hold subtractions, so the monomial canonicalization of the residual `A + B` then gives `1`.
- Other mechanisms met on the way, measured: (i) a quotient factor (`(2 * (y * (a / b))) + (2 * (y * (c / d)))`): the coefficient is
  added but neither term is an additive node, so `added` is false and K's `CommonFactors` is never asked; (ii) an outer negative
  factor: F orients `(-3 * (z * x)) + (-3 * (z * (1 + x)))` into the coefficient `-(z * x) - (z * (1 + x))`, negated as a whole by
  `IsSubtractedCoefficient` (Monomials mode), and the next call factors the inner sum; (iii) an augmented operand
  (`(2 * y) + (2 * (y * (b + c)))`, coefficient `y + (y * (b + c))`): the next call's rule augments `y` as `1 * y` and factors `y`;
  (iv) nested common factors (`2 * (y * (z * A)) + 2 * (y * (z * B))`): one factor per call, three calls.

Reproductions, free and bound (first call, then second call on `master`):

| Case | Class | `master` | this branch |
|---|---|---|---|
| `p1extra` n = 2 and its two historical placements | P3-A | 2 calls → `(x0 / q) + (2 * z)` | 1 call |
| gen#821 (`2 * ((0 - (y * x)) + (x * (1 + y)))`) | P3-A | 2 calls → `2 * x` | 1 call |
| nested#2545 | P3-A | 2 calls | 1 call |
| gen#3367 | P3-A (then K) | 3 calls | 1 call |
| `a * 2y + (1 - a) * 2y` (nested#3713 under C2-F) | P3-B | 2 calls → `2 * y` | 1 call |
| `(2 * (y * (a + b))) + (2 * (y * (c + d)))` | P3-B | 2 calls | 1 call |
| `(2 * (y * (a / b))) + (2 * (y * (c / d)))` | (i) | 2 calls | 1 call |
| `(-3 * (z * x)) + (-3 * (z * (1 + x)))` | (ii) | 2 calls | 1 call |
| `(2 * y) + (2 * (y * (b + c)))` | (iii) | 2 calls | 1 call |
| `2 * (y * (z * A)) + 2 * (y * (z * B))` | (iv) | 3 calls | 1 call |
| diff#3627 | K | 1 call (fixed point) | unchanged |
| gen#643, gen#1594, gen#402 | — | fixed points | unchanged |
| `2 * sin(x) + 2 * (1 + sin(x))` | K (non-atomic) | 2 calls | unchanged: K's own limit (§34.9) |

gen#643, gen#1594 and gen#402 are fixed points on `master` and on this branch (no P3 mechanism). Not every multi-pass case is P3:
the `/ ±1`, `-(product)` and trigonometric residues of the stability campaign (`DivideWithZeroOrOne`, `FlattenAdditiveChain`,
`SubstractionWithZero`, the `*ConversionMath` rules) are untouched.

### 34.3 Variants (phases E and Y)

In branch `exp/p3-variants`, selected per thread by `S5_P3_VARIANT` (read back; a variant the checkout does not have fails the run
with exit code 3; refused together with `S5_P1_VARIANT`, `S5_SIGNC_VARIANT`, `S5_SIGN_VARIANT` or `S5_REFERENCE_SWITCH`):

| Variant | What | Reproductions of §34.2 |
|---|---|---|
| REF | `master` | none fixed |
| A | the `CommonFactors` mode of K widened to subtracted and signed coefficients, same K bound (16 atomic terms) | **none**: every reproduction holds a sum or a quotient factor, refused by `IsAtomicCoefficientTerm` |
| B | the comparison sequence of the rules on the two product coefficients, then `BuildOrientedFactoredProduct` on the residual pair | P3-A, P3-B, (i), (iv) |
| C1 | the factoring rule re-run once on the prepared coefficients | P3-A, P3-B, (i); (iv) one level only |
| C | the same, nested at most four levels | P3-A, P3-B, (i), (iv) |
| AC | A + C | as C |
| CN, Caug | C with the negated coefficient of F; Caug also admits a non-product side (augmented by the rule) | + (ii); Caug + (iii) |

A solves nothing measured: K's atomic-term refusal is exactly what P3 meets, and lifting it is what diff#3627 forbids. B and C solve
the same pairs; C is B plus what the rule does besides the comparisons (opposite coefficients of SIGN-P1, the doubled product of
S5A-05, the cancellation of a difference), which the next call also did, with one implementation and no second definition of the
priority. C on the `converge` corpus (first run, before the bound of §34.6): 11 multi-pass cases gone, none added, the anomaly sets
identical; on the families, every historical family identical point by point, but `p3grow` (a coefficient growing level by level)
went from 168,037 to 711,690 visits and from 45,596 to 863,410 comparer simplifications at n = 32. **Retained: C with the negated
coefficient (CN) and the augmented side (Caug), plus the F3 refusal and the size bound of §34.6**: the most local change that solves
P3-A and P3-B and the four mechanisms, without a second implementation of the rules.

### 34.4 The integrated extraction (phases G, H, I)

`TryExtractCoefficientFactor` (`ExpressionSimplifier.FactoredCoefficients.cs`), called by `BuildFactoredProduct` after the fold of a
pair of constants and before the canonicalization of the coefficient:

1. Switches and scope: `FactoredCoefficientExtractionDisabled` (tests and audits), built-in type only (`StabilizesRebuiltForms`,
   `MergesMonomials`), at most `CoefficientExtractionDepth` = 4 nested extractions (thread-static depth).
2. The negated coefficient of F: `-(u) - v` is `-(u + v)`; the extraction of `u + v` is negated with `BuildNegation`, as the
   canonicalization negates a coefficient whose terms are all subtracted.
3. Admission (review R2/R4.3, §34.16): at least one ordinary product (type tests and operator provenance first,
   `IsOrdinaryBinaryArithmetic`); then the bounded walk of the pair (`HasFewExtractionNodes`, §34.6), which counts every node,
   descendants of runtime static calls included, and refuses any node it cannot count; then one inert arithmetic type (`short`, `int`,
   `long`, `float`, `double`; never `decimal`), read only once the walk proved every node a framework node of runtime provenance,
   compared by reference.
4. The user-code guard of DUAL, OCE-I and SIGN-P1 (`ExpressionResourceBudget.UserCodeReachable`), counted as a suspension.
5. The F3 refusal of SIGN-P1 (`IsRelatedSumFactorPair`): two products of one sum factor in both orientations are left to F3
   (`(y * (1 + x)) - (y * (-1 - x))` gave `4 * (y * (1 + x))` through F3 at the next call; the extraction would have given
   `y * (2 + (2 * x))`, another fixed point). Conservative, as in §33.16 R2.
6. The rule of the coefficient's operator, called directly on the node `left op right` built from the prepared coefficients:
   `AdditionOfEqualsElements` or `SubstractionOfEqualsElements`, their comparisons in their order through one `FactorEqualityProbe`
   (the relation of the running operation), their construction through `BuildOrientedFactoredProduct` and `BuildFactoredProduct`.
   Nothing is prepared again, no other rule is dispatched, and the operands keep their instances. The run is one transformation
   visit and, in a traced operation, one treatment of the coefficient node attributed to the rule (review R1, §34.16).

The rule's result replaces the coefficient. `BuildFactoredProduct` then rebuilds the canonical product of the outer factor and the
coefficient's factors (`BuildCanonicalProduct`, so `NormalizeProductFactors` folds the constants and moves a negation outside), or,
for a constant coefficient (a cancellation `0`, a folded `2`), the fold of C3d and the identities of `MultiplicationWithZeroOrOne`.
The outer factor is collected **first**: the next call met the coefficient as the right operand of `factor * (u op v)` and collected it
after the factor, so factors the canonical order ties (free parameters, L-3) keep the order the second call gave them
(`(x * (y * (a + b))) + (x * (y * (c + d)))` gives `x * (y * (a + (b + (c + d))))`, the second call's form; collected last it gave
`y * (x * …)`, another tie order). No coefficient is built twice: the extracted coefficient is a result of the rule, and the residual
pair is finished once by the existing chain (fold, K canonicalization, aggregation) inside the nested `BuildFactoredProduct`.

**Signed coefficients (phase I).** Addition of two positive products: the rule. Opposite admitted coefficients: the rule's residual
case of SIGN-P1. Difference: the subtraction rule, its cancellation included. All terms subtracted: the negated coefficient of step 2;
the path of `IsSubtractedCoefficient` (negation of the canonical sum) is only reached when the extraction declines. N, F2, F3, DUAL,
P1 and the convention of lone negated products are untouched: the extraction builds nothing but what the rule builds.

### 34.5 Progression (phase F)

At least one coefficient is an ordinary product, so the inner pair is made of a direct operand of that product and either a direct
operand of the other product or, for a term the rule augments, the constant `1`; the orientation F may hand back the opposite `-l` of a
direct operand, which `BuildNegation` writes `-(l)`, `t` for `l = -(t)` or a folded constant, and which the negated-coefficient path
strips again (review R5, §34.16). Measured without that outer negation, the node count of the pair strictly decreases at every nested
level (a product loses its node and one operand; an augmented term of `k ≥ 1` nodes becomes one node), so a nested extraction
never meets its own pair again; and the rule refuses an augmented constant `1` (AUD-03), so `y - 1` never gives `(y - 1) * 1`. No
history set, no loop to a fixed point: the depth bound (4) is a resource bound, not the argument of termination. Tested: factors `1`,
`-1`, `0`, identical factors, products of products, factors present several times, `y - 1` and its products
(`Progression_NeverMeetsTheSamePairAgain`), and the mutation that admits an augmented `1` inside the extraction (M18, §34.11).

### 34.6 Resources (phases L and M)

`HasFewExtractionNodes` walks both coefficients over the fixed inline stack of K (no allocation, no recursion), counting every node
and every occurrence of a shared subtree, crossing ordinary arithmetic binaries, ordinary negations and static calls of runtime methods
(their arguments counted), taking parameters and constants as leaves and refusing any other node (review R2, §34.16), and stops at the
first node past 32: a 100,000-level product, either spine, and additive or multiplicative DAGs of 2^40 occurrences cost at most 33
visits, each charged as a structural visit of the operation (review R4), on a 256 KB stack (`AdmissionWalk_IsBoundedOnEveryShape`). The bound is what keeps a coefficient
that grows level by level at a constant cost per factoring: without it `p3grow` multiplied its comparer simplifications by 19 at
n = 32 (§34.3); with it, a pair past the bound keeps the historical coefficient and the next call factors it as before. The work added
per factoring is then the walk (≤ 33 nodes) and at most five comparisons of the rule per level, on operands of at most 32 nodes, at
most four levels. `CoefficientWalkNodes`, `FinishedCoefficientTerms`, `IsAtomicCoefficientTerm`, the DAG guards of §24 and every budget
are unchanged. Counters (`SimplificationMetadataStatistics`, opt-in, no allocation when inactive): `CoefficientExtractionAttempts`,
`CoefficientExtractions`, `CoefficientExtractionRefusals` (the rule ran and declined), `CoefficientExtractionSuspensions`, and since
the review `CoefficientExtractionDomainRefusals`, `CoefficientExtractionSizeRefusals`, `CoefficientExtractionF3Refusals`,
`CoefficientExtractionAdmissionVisits`; the comparisons the rule makes are
counted by the existing `ProbeComparisons` and `AlgebraicComparisons`. Security tests: hostile coefficients (armed extension, impersonated
operator, impersonating call) read and give what the switched-off engine reads and gives; a `p3grow` chain of 24 levels needs at most
twice the structural budget of the switched-off engine; a 2,000-deep product on a 256 KB stack; a 2^24-occurrence DAG as the common factor
refused cleanly by the budget, the refused instance reusable; per-thread isolation of the switch and of the depth.

### 34.7 Policies, comparer and effects (phases N to Q)

- **Comparisons (D1g).** The only comparisons are the rule's, through `FactorEqualityProbe`, under the relation of the running
  operation (algebraic in a simplification, historical in an operation of the public comparer); `ExpressionComparer.Default` is never
  called from the decision, and no public operation is created. The guard of DUAL/OCE-I/SIGN-P1 is reused without widening: an
  operation that can reach user code keeps the historical coefficient and calls (`UserCodeGuard_KeepsTheHistoricalResultWhereUserCodeIsReachable`:
  a user equality suspends the historical-policy operation, not the algebraic simplification; a numeric-like value suspends both).
- **Comparer consistency.** The extraction runs in the comparer's own simplifications too (it is not disabled by the memo depth), so
  `Equals`, `GetHashCode` and `SimplifyForComparison` see the same finished forms (`Comparer_EqualsAndHashesTheFinishedForms`: the
  three placements of P3-A and `2 * z` are equal, with equal hashes). The `comparer` campaign has 0 anomaly on both engines, diff#3627
  and `DerivedKeys_NeverAlterTheKeysOfTheirNode` pass unchanged, no key is computed, reused or stored for a rebuilt coefficient, and the
  memos (P3, P9, P15, P16, P19d), the strict keys, the magnitude keys, the scopes and the detachment are untouched.
- **Effects.** The factoring rules run only inside the effect gate (`AllowsRules`, they are not audited rules), so both coefficients
  are parts of inert operands; calls, observable getters, assignments, throwing integer divisions and pinned factors never reach the
  extraction (`EffectfulFactors_AreNeverExtracted`: results and evaluation log of the switched-off engine). `CanDiscard`, `CanRepeat`,
  `CanReorder` and `HasInertOperands` are unchanged. `effects` campaign identical (1 anomaly, the same).
- **Provenance and derived simplifiers.** The admission reads node types and the operator's provenance before anything else; a
  foreign operator is refused, an extension is never read. Derived simplifiers (without override, observing `PrepareExpression` and
  `FinalizeExpression`) keep the switched-off results and hook sequences (`DerivedSimplifiers_KeepTheHistoricalRules`).

### 34.8 Exactness and NaN (phases R and S)

The extraction applies no new identity: it is the factoring the next call applied, to the same prepared operands. On `short`, `int`,
`long` the result of one call is the historical second call and computes the same ring element as the source (minimal and maximal
values, wrapping products, coefficients `2`, `-3`, `MaxValue`). On `double` and `float` it computes the bits of the historical fixed
point on every special sample (signed zeros, subnormals, epsilon, `1E+300`, overflow to infinity, `NaN`, infinities); against the
source it takes the S3 latitude the historical factoring took (reassociation, `t - t`). `s3` and `diff` campaigns: the same anomaly
records. `decimal` is never admitted (its operators throw on overflow), checked, lifted and custom operators are refused by
`IsOrdinaryBinaryArithmetic`. Under Conservative, Mathematical, Mathematical with `TrustDeclarations`, Aggressive and the permissive
policy, one call gives the fixed point of the switched-off engine under the same policy (NaN common factor, NaN in a factor, opposite
infinities, zero coefficient), and gen#983 and gen#3391 stay fixed points (`NaN`): the extraction never sees a coefficient the NaN fold
decides first, since the fold runs on the prepared operands before any rule.

### 34.9 Remaining limits

- **K's limit is kept.** A residual coefficient whose terms are not atomic (a call) is not canonicalized by K, exactly as on `master`
  (`2 * sin(x) + 2 * (1 + sin(x))` needs two calls there): `2 * (y * sin(x)) + 2 * (y * (1 + sin(x)))` goes from three calls to two,
  reaching the same fixed point (`NonAtomicResidues_KeepTheLimitOfK`). Lifting it is K's arbitration (diff#3627), not this mission's.
- **F3 pairs.** A pair of opposite sum factors keeps F3's path: `(2 * (y * (1 + x))) - (2 * (y * (-1 - x)))` still needs two calls
  (`4 * (y * (1 + x))`), as on `master`.
- **Bounds.** A coefficient pair of more than 32 nodes, or a fifth nested common factor, keeps the historical behaviour (more calls,
  never a new multi-pass case): `p3sum`, `p3multi`, `p3grow`, `p3quot`, `p3shared` from n = 6 or 8, `p3nested` n = 6 and 8 (fewer
  calls than REF).
- P2 (quotient signs), P4/L-3 and L-11 stay open; C1 and C2-F are not integrated.

### 34.10 Campaigns (phases V and X)

REF (`S5_P3_VARIANT=ref`) and production (`C`) on the same harness and checkout, record by record:

| Campaign | REF | SIGN-P3 |
|---|---|---|
| `terminate`, `inventory`, `comparer` | 0, 0, 0 | 0, 0, 0 |
| `converge` (70,905 cases) anomalies | 55 | 54: the same records less `p3nested` n = 8 (no fixed point in eight calls on REF, four calls now) |
| `canon`, `diff`, `effects`, `s3` | 1, 1, 1, 1 | the same records |
| `converge` first results changed | — | 47; **0 new multi-pass case**; **39 multi-pass cases gone**: 12 of the historical corpus (nested#2180, nested#2545, gen#181, gen#235, gen#821, gen#1091, gen#1094, gen#1097, gen#1186, gen#3367, gen#3750, gen#3793), `p1extra` n = 2 and 26 points of the `p3*` families |
| stability free | `fixed@2` 123, `fixed@3` 7, `fixed@4`, `fixed@5`, `fixed@7` 1 each, 1 without fixed point, 46 + 6 cycles | `fixed@2` 93, `fixed@3` 1, `fixed@4` 1 (`p3nested` n = 8), the same 52 cycles |
| stability bound | `fixed@2` 121, `fixed@3` 7, `fixed@4`, `fixed@5`, `fixed@7` 1 each, 1 without fixed point | `fixed@2` 91, `fixed@3` 1, `fixed@4` 1; no bound cycle |
| `signs` (grouped/levels included) | 102 records, 0 anomaly, 0 bound association-dependent placement, 28 forms | identical |
| `signc` (`signc.tsv`) | — | identical byte for byte |
| `reference` (switch `FactoredCoefficientExtractionDisabled`) | — | `converge` 31 F fixed, 8 not-F fixed (REF needs three calls or more), 8 not-F NOT-FIXED (family points past the bounds of §34.6, two calls as on REF, `p3nested` n = 6 four calls fewer); `diff` 8 F + 3 not-F fixed; `effects` 1 F fixed; `terminate` 3 F fixed; `dag` 151 unchanged |
| four `NaN` configurations, permissive | — | the same picture under each: 0 new multi-pass case, the same 39 gone, the same cycles |
| OCE: 171 call scenarios, AdversarialProbe, 207 substitutability cases | — | identical, identical (but for its allocation counter), 207 `ok` |

The ten placements of §25.12, the three F2 residues fixed by F3, the 468 cancellation reproductions and the 792 permanent cases of the
DUAL review, and the 480 cases of the SIGN-P1 matrix pass unchanged (Unit suite). **`p1extra` n = 2 is closed**: the arbitration of
§33.16 is no longer needed.

### 34.11 Mutations (phase U)

`tests/OpaqueConstantEqualityProbes/mutations.ps1 -MutationFile` on a worktree of the branch, Unit filtered on the expression tests of
SIGN-P3, SIGN-P1, SIGN-C, DUAL, K/N/F, F3, sign equivariance, the comparer and the deep audit, Security on the SIGN-P3, SIGN-P1 and DUAL
security tests. First round on `37622c91`, second round of the survivors on `025376a4` (after the tests it called for):

| Mutation | Result |
|---|---|
| M01 differences not extracted (P3-A off) | detected |
| M02 sums not extracted (P3-B off) | detected |
| M03 a factor that is not common extracted | detected |
| M04 outer factor lost (one multiplicative occurrence less) | detected |
| M05 outer factor duplicated | detected |
| M06 sign of the negated coefficient lost | detected |
| M07 size bound bypassed | survived the first round; **detected** after `PairsOutsideTheAdmission_KeepTheHistoricalResult` asserted a 42-node pair |
| M08 no product required (progression invariant removed) | detected |
| M09 depth bound removed | detected |
| M10 coefficients prepared again | survived; **detected** after `Extraction_PreparesNothingAgain` (traced transformation visits) |
| M11 `decimal` admitted | **equivalent**: `AdditionOfEqualsElements` is not an audited rule and a `decimal` product (which may throw) is never inert, so the effect gate keeps every `decimal` pair away from the rule under every policy, the permissive one included (asserted) |
| M12 derived simplifiers admitted | detected |
| M13 user-code guard bypassed | detected |
| M14 public equality in the algebraic decision | survived; **detected** after `Extraction_PreparesNothingAgain` and `UserEquality_IsNeverCalledByTheExtraction` |
| M15 guard after the rule | **detected** (`UserCodeGuard_KeepsTheHistoricalResultWhereUserCodeIsReachable`); its first version kept the original guard and was equivalent by construction, rebuilt |
| M16 F3 priority removed | detected |
| M17 tie order of the rebuilt product | detected |
| M18 augmentation by `1` admitted inside the extraction | **equivalent**: the guard matters only for a coefficient that is the constant `1` or a product holding a factor `1`, and no prepared operand holds one (`MultiplicationWithZeroOrOne` folds it); the progression rests on the product admission (M08) |

Not mutated: effect permissions (`CanDiscard`, `CanRepeat`, `CanReorder`, `HasInertOperands`), the memos and the keys, which the retained
architecture does not touch (no branch of this change exists there). The 19 non-equivalent protections of SIGN-P1 are in the filtered
suites, which pass on the baseline of both rounds. Every mutation was restored (the mutated file rewritten from its saved content).

### 34.12 Complexity (phase W)

The 315 points of the complexity campaign are identical between REF and SIGN-P3 (visits, comparer simplifications, rule
applications, user calls, sizes; `z16` = `k16` = 3,110 and `o10` = 1,395 visits, as in #734 and #736); the DAG probes are identical on
the 43 points both runs completed (`mdag2` 16, `mdagmix` 16, `mdagopaque` 16 and `mdaglong` 12 stopped by the watchdog on both sides:
not counted as validated). Families (`measure`, sizes 8, 16, 32): every historical family identical point by point (`dagfactor`,
`bfsumcoef`, `B`, `knfpos`, `knfneg`, `knfopp`, `knfsharedsum`, `f3pair`, `f3shared`, `f3cancel`, `f3big`, `dualfactored`, `dualsubpos`,
`dualquot`, the `sc*` and `p1*` families but `p1extra`, `e`, `o`, `r`, `z`, `k`, `p`). The P3 families, visits / comparer
simplifications:

| Family | n = 8 | n = 16 | n = 32 |
|---|---:|---:|---:|
| `p1extra` | 736 / 569 → 252 / 168 | 2,452 / 1,997 → 524 / 360 | 8,295 / 6,945 → 1,068 / 744 (output 437 → 7 nodes) |
| `p3diff` | 727 / 567 → 243 / 166 | 2,443 / 1,995 → 515 / 358 | 8,286 / 6,943 → 1,059 / 742 |
| `p3sum` | 1,446 / 798 → 1,004 / 478 | 8,358 / 4,310 → 5,668 / 2,310 | 52,066 / 25,296 → 39,985 / 16,004 |
| `p3multi` | 2,628 / 1,710 → 1,498 / 798 | 17,516 / 11,142 → 9,126 / 4,550 | 119,441 / 74,524 → 71,279 / 36,352 |
| `p3quot` | 1,904 / 798 → 1,659 / 536 | 12,536 / 4,310 → 11,379 / 3,040 | 84,494 / 25,296 → 79,907 / 20,064 |
| `p3shared` | 1,814 / 980 → 1,185 / 544 | 10,382 / 5,700 → 6,973 / 3,080 | 64,222 / 35,278 → 49,560 / 23,386 |
| `p3grow` | 2,743 / 1,272 → **3,527 / 2,398** | 16,373 / 6,156 → 12,613 / 5,640 | 168,037 / 45,596 → 99,134 / 29,928 |
| `p3nested`, `p3wide` | visits identical, +8 / +2 comparer simplifications | identical visits | identical visits |
| `p3nomatch` (control) | visits identical, comparer +28 (+1.2 %) | +60 (+0.3 %) | +124 (+0.07 %) |

`p3grow` n = 8 is the one point above REF (+29 % visits): its first levels are within the bound, extracted and compared; from n = 16
the extractions save more than they cost. Without the bound (variant C) the same family reached 711,690 visits and 863,410 comparer
simplifications at n = 32. The control pays the refused comparisons of the rule on its pairs (no common factor), a constant per pair.
Allocations follow the visits (`p3grow` n = 32: 430 MB → 241 MB per operation). Times are **not claimed**: the workstation ran the
campaigns, the families, the mutations and the suites concurrently.

### 34.13 C2-F replayed on P3 (phase X)

Branch `exp/p3-c2f` (never to be merged): this branch plus the C2-F candidate of `exp/signc-variants` (the patch of `exp/p1-c2f`,
applied cleanly), compared with SIGN-P3 by its own switch (`S5_REFERENCE_SWITCH=NegatedProductAbsorptionDisabled`) and with the P1
replay of §33.13:

| Case | C2-F on P1 (§33.13) | C2-F on P3 |
|---|---|---|
| nested#80, gen#187, gen#442, gen#821, gen#3891, nested#3002 (P1) | unchanged | unchanged |
| nested#3713, nested#1485, nested#1670 (P3: `a * x + (1 - a) * x` of products) | not fixed (multi-pass) | **fixed points in one call** (nested#3713 gives `0`) |
| gen#1499, gen#2814, gen#3458, gen#3666 (P2) | double quotient signs | the same: `-((-2 * …) / z)` |
| gen#3759 (P4, L-3) | free cycle | free cycle (the only new `converge` anomaly, as on P1) |
| nested#1888 (`(Infinity * (2 * y)) / y`), effects#3102 (`0 - (-2 * z)`) | not fixed | not fixed: C2-F's own residues (a constant fold and a negated product it leaves), not P3 |
| `reference` NOT-FIXED | 7 | 4 (gen#3759, diff#3759, nested#1888, effects#3102) |

`scfactneg` (visits / comparer simplifications): REF 496 / 216, 1,560 / 488, 5,224 / 1,032 at n = 8, 16, 32; C2-F on P1 487 / 224,
2,435 / 840, 14,843 / 3,224; **C2-F on P3 identical to C2-F on P1**. P3 does not touch it: its coefficients are sums (`x_i + y_i`), never
products, so no extraction is admitted. The cost is the sign convention's: C2-F absorbs the negations (`NegatedProductsAbsorbed` 120 at
n = 16), so the chain `-2 * (x_i + y_i)` is factored level by level by `AdditionOfEqualsElements` (105 applications against 14, the rest
going through `AdditionWithNegate` and the global factoring without C2-F), each level comparing a growing coefficient (comparer
simplifications 488 → 840, additive canonicalizations 187 → 407 at n = 16). `dualfactored` and `scneg` are cheaper under C2-F, on P1
and on P3 alike. Still open before C2-F: **P2** (quotient signs: gen#1499, gen#2814, gen#3458, gen#3666), **P4/L-3** (gen#3759), C2-F's
own residues (nested#1888, effects#3102) and the growth of `scfactneg`, which needs a decision on the convention of the factored chain
(the binary factoring of a coefficient growing as a sum), not P3.

### 34.14 Tests

- `ExpressionSimplifierFactoredCoefficientTests` (Unit, 20 tests): the reproductions of P3-A (three placements, free and bound) and P3-B
  (nested#3713's shape, sum and quotient factors); the permanent matrix (660 cases: addition and difference, signs on the coefficient
  and on the term, the common factor on either side, numeric and symbolic outer factors, eleven factor kinds among which simple, sum,
  mixed sum, quotient, product, sum and quotient common factors, shared and copied common factors, cancelling and constant residues,
  and F3's opposite sums, free and bound), each giving in one call the fixed point of the switched-off engine, bit for bit; nested common
  factors up to the depth bound and beyond; admission refusals (`decimal`, no product, no common factor, a pair past the size bound,
  `decimal` under the permissive policy); progression (`y - 1`, factors `1`, `-1`, `0`, identical factors, products of products,
  augmented and negated coefficients); the priority of the rule's comparisons; F3 and P1 kept; K's limit kept; integer ring
  exactness; floating-point bits of the historical fixed point; the five `NaN`/trust policies; effectful factors; the user-code guard;
  no user equality and nothing prepared again; derived simplifiers; comparer equality and hash; counters and switch.
- `ExpressionSimplifierFactoredCoefficientSecurityTests` (Security, 4 tests): hostile coefficients read and give what the switched-off
  engine reads and gives; the admission walk bounded on every shape on a 256 KB stack; resource bounds (growing chain, 2,000-deep product
  on 256 KB, 2^24-occurrence DAG refused, instance reusable); per-thread isolation.
- Revised, sources kept and historical behaviour pinned under the switch: `ExpressionSimplifierNegatedProductTests.FactoredCoefficientSums_NeedASecondCall`
  becomes `FactoredCoefficientSums_AreFinishedInOneCall`, and `ExpressionSimplifierOppositeCoefficientTests.FactoredDifference_KeepsTheP3LimitOfItsNegatedPlacement`
  becomes `FactoredDifference_IsFinishedInOneCallInEveryPlacement`. P2, L-3 and C2-F tests are unchanged.

### 34.15 Validation

Suites on `025376a4` (the engine of the pull request), Release and Debug: Unit 15,454 discovered / 15,453 passed / 1 not executed
(pre-existing), Security 558 / 555 / 3 (Authenticode on other platforms), Functional 383 / 383 / 0; the test-only commits after it
were run on the filtered SIGN-P3 tests. Release-warnings gate (`eng/validate-release-warnings.ps1`) passed. The audit harness and the
three OCE probes build. Raw results are kept under the mission's output directory until the review.

### 34.16 Review of the pull request (R1 to R10)

Review of `495dd9b6` (CI 48135886215). The architecture C (the binary rules re-run on the prepared coefficients) is kept as
validated; the review asked for traceability, the real domain of the 32-node bound, the scope of the depth counter, the accounting of
the added work and the proof of progression.

- **R1, the trace.** The extraction ran `AdditionOfEqualsElements` or `SubstractionOfEqualsElements` outside `TransformCore` without a
  treatment of the active trace (AGENTS.md rule 13). It now opens a treatment of the coefficient node through `ExpressionTraceSession`,
  on the model of `TransformCoreWithPreparedOperands`: enter, the rule marked as running (`BeginRule`, so the treatments of its
  comparisons nest under it and the requesting rule of the treatment is the outer factoring), applied or declined (`RuleApplied`,
  `RuleDeclined`, a `RuleRejected` event at the detailed level), exit with the outcome of the rule (or `Unchanged`), and a failure
  recorded by an exception filter that always declines (`TreatmentFailed`), so the trace context is restored on success, refusal and
  exception. The rule's identity comes from the transformer's plan (`ExpressionTransformer.FindRuleInfo`, read only when traced);
  untraced, the cost is the read of `ExpressionResourceBudget.ActiveTrace`. Nothing is prepared, transformed, compared, walked or
  rendered for the trace. **Budget**: the run of the rule is one execution of the engine on a node and consumes one transformation
  visit, inside the treatment (as `TransformPrepared` does), so a refusal at that visit is the failure of the extraction; no
  preparation or finalization is counted because none runs. There is no rule-application budget in the engine (the budgets are the
  transformation and structural visits); the rule-application counters of the audit harness come from the trace and now include the
  extractions, which were previously unmeasured. Tests: `Trace_OpensATreatmentPerExtraction` (P3-A, P3-B, three nested levels, each
  treatment nested in the previous one; every event while an extraction is open belongs to it or to a deeper treatment),
  `Trace_RecordsRefusalsAndChangesNothing` (declined rule; results, counters, user calls and both minimal budgets identical traced and
  untraced), `Trace_RecordsFailuresAndRestoresTheContext` (a budget refusal inside the extraction recorded as its failure, the trace and
  the depth usable afterwards).
- **R2, the domain of the bound.** Confirmed: `HasFewExtractionNodes` counted any node other than an ordinary arithmetic binary or
  negation as one leaf, so `y * Sin(x1 + … + xk)` counted three nodes and the comparisons of the rule simplified arguments of any size.
  Reproduced with four families added to the harness (`p3call`: growing arguments; `p3calldag`: shared DAG arguments; `p3callnest`:
  nested calls; `p3callsame`: one argument shared by both sides): with the extraction (round 1) against REF, `p3call` n = 4 visits
  715 → 939 and comparer simplifications 372 → 566 (+31 %, +52 %), n = 8 6,439 → 7,078 and 2,816 → 3,410; `p3calldag` n = 4
  1,046 → 1,285 and 672 → 918. Two corrections were studied. **A** refuses every composite node (a call included): 0 new multi-pass case
  but gen#235, gen#1091, gen#1186 and gen#3367 (historical corpus cases fixed by round 1, R7) and the `p3callnest` gains lost.
  **B (retained)** walks the static calls of runtime methods (`ExpressionReflectionProvenance.IsRuntime`, never an instance call) and
  counts their arguments in the same bound, takes parameters and constants as leaves and refuses any other node (a conversion, a
  conditional, a member, an invocation, a lambda, an extension, a custom, impersonated or foreign operator or method) without reading
  it further. Every node of an admitted pair is now counted, so the comparisons of the rule see at most 32 nodes. With B against REF:
  `p3call` n = 4 715 → 766 visits (+7 %) and 372 → 448 comparer simplifications, n = 8 6,439 → 4,596 and 2,816 → 2,166, n = 16
  66,688 → 65,588 and 21,232 → 22,778 (+7 %); `p3calldag` n = 4 1,046 → 993, n = 16 328,540 → 334,446 (+1.8 %) and 75,438 → 80,678;
  `p3callsame` n = 4 756 → 506, n = 8 4,280 → 2,983, n = 16 32,743 → 38,724 (+18 %: 8 extractions only, the increase is the work of the
  enclosing chain on the more factored forms, +1,788 probe comparisons and +1,275 additive canonicalizations); `p3callnest` identical
  visits. `NonAtomicResidues_KeepTheLimitOfK` keeps its gain (three calls to two). **Arbitration (review, 2026-12-09):** B is retained;
  it adds one multi-pass point, `p3callsame` n = 8 (a refused chain of `2 * (y * (k + Sin(S)))` pairs whose pairs pass or exceed the
  bound with the length of `S`): REF keeps a less factored fixed point in one call, B factors the pairs within the bound and reaches K's
  non-atomic limit (L-12 of the S5 TODO); the fixed point comes at the third call and is the one `master` itself reaches from the first
  result, with the same values (`CallChainException_ReachesTheFixedPointMasterReachesFromTheFirstResult`). Accepted as `p1extra` n = 2
  was for SIGN-P1; K is not reopened.
- **R3, the depth.** Confirmed and corrected: the thread-static depth was inherited by any simplification started during an extraction
  (a comparison of the rule, a public or re-entrant call), so its result depended on the context (demonstrated: with the reset removed,
  a public simplification of four nested levels at depth 1 gives a less finished form than the same simplification alone; the comparison
  memos, keyed by the candidate only, would then store and reuse a context-dependent form). Every independent simplification now saves,
  resets and restores the depth at its boundary (`TransformWithinBoundary`, which also holds the lexical scope and the refused-chain
  marker), so the bound of four levels is per factoring and the memoized forms are those of a fresh simplification, in either order
  (`ExtractionDepth_DoesNotLeakIntoIndependentSimplifications`: public call, `Equals`, `GetHashCode` and the historical policy at depths
  1, 3 and 4; memoized structural copies in both orders; restoration after a budget refusal). **Alternation** (extraction, comparison,
  independent simplification, extraction…): bounded by size, since the input of such a simplification is a comparison candidate of a
  pair of at most 32 counted nodes and each extraction it reaches compares parts of strictly smaller pairs; it joins the operation's
  resource session (`SimplifyForComparisonInSession` runs inside the same `ExpressionResourceBudget` session), so the visit budgets and
  the stack checks stay shared. Measured with a new diagnostic (`CoefficientExtractionMaxAlternation`): 0 on eight levels of nested
  pairs (the candidates are prepared, finished operands; an unfinished candidate does not fit in a 32-node pair), structural budget below
  the switched-off engine's at every level, a reduced budget refused cleanly, a 256 KB stack enough
  (`ExtractionAlternation_IsBoundedAndShareTheBudgets`). The strict keys, the memo isolation, OCE and M05 are unchanged: no admission of
  the memos changed.
- **R4, accounting and provenance.** The admission walk is a walker of its own (AGENTS.md rule 1): each visit now consumes a structural
  visit (which also checks the stack); on a pair the bound refuses, the minimal structural budget is exactly the switched-off engine's
  plus the admission visits, and the budget just below is refused cleanly (`AdmissionWalk_IsChargedOnTheStructuralBudget`). The 315
  complexity points stay identical, structural visits included (their pairs are not walked). Counters added: `CoefficientExtractionDomainRefusals`,
  `CoefficientExtractionSizeRefusals`, `CoefficientExtractionF3Refusals`, `CoefficientExtractionAdmissionVisits`,
  `CoefficientExtractionMaxAlternation` (opt-in, no allocation). **Provenance:** the callers are the binary rules and the opposite
  coefficients of SIGN-P1, which run only inside the effect gate (their operands are proven inert); the admission nevertheless reads
  nothing hostile: type patterns of framework node classes whose constructors are internal (an extension can be none
  of them), the operator provenance before anything else, `IsRuntime` of a call's method before its arguments, and the types last, by
  reference (`ReferenceEquals`, no `Type` member is called), once every node is known to be a framework node of runtime provenance (a
  call's type is then a runtime method's return type). A parameter of a foreign `Type` differs by reference from the runtime type of the
  product and is refused; an impersonated operator or method is refused by provenance; a rebuilt coefficient (`BuildNegation`) is a
  framework node. No `TypeReadRisk` walk is needed. Security tests extended with an impersonating call inside the coefficients and as a
  factor: reads and results of the switched-off engine.
- **R5, progression.** The proof covers every path of the reused rules: the historical addition and subtraction (direct operands), the
  augmentation by `1` (the constant `1`, whose own extraction the rule refuses), the cancellation and S5A-05 (constant or
  `BuildCanonicalProduct`, no recursion), SIGN-P1 (operands of operands), and the orientation F, which hands back `BuildNegation(l)`:
  `-(l)`, `t` for `l = -(t)`, or a folded constant (`TryFoldNegation` builds nothing else), stripped again by the negated-coefficient
  path, so the pair measured without that outer negation strictly shrinks. F2 runs in the canonicalization, not in this recursion. The
  proof relies on the shapes of `TryFoldNegation`; a change there (C2-F absorbs negations into coefficients) must re-check it.
- **R6, mutations.** The 18 mutations of §34.11, re-anchored on the revised code, and 8 for the mechanisms of the review, on
  `bd96df70` (Unit filtered on the expression, comparer, deep-audit and tracing tests; Security on the SIGN-P3, SIGN-P1 and DUAL
  security tests): **24 detected, 2 equivalent**. Detected: M01–M10 (but M07 and M08 rebuilt on the new admission), M12–M17, and the new
  M19 no trace treatment, M20 rule misattributed, M21 walk not charged on the structural budget, M22 call arguments ignored, M23 a
  composite node taken as a leaf, M24 depth context mixed (the reset removed), M26 the rule's run not counted. M25 (the provenance check
  of calls in the walk removed) survived the campaign — end to end, an impersonating method's call is never inert, so the effect gate
  keeps it away from the rules — and is detected since `AdmissionWalk_RefusesForeignCallsWithoutReadingThem` tests the walk's own check
  (verified by applying it to the final code). Equivalent, the justifications of §34.11 still valid: M11 (`decimal` admitted: a `decimal`
  product may throw, so it is never inert and never reaches the rule, under every policy) and M18 (augmentation by `1` admitted inside
  the extraction: no prepared operand holds a factor `1`). No mutation was written for the memos (the review changed no memo admission:
  the reset of the depth is M24) nor for a rule-application budget (none exists).
- **R7, acquired results.** Compared with round 1 (`495dd9b6`), the historical corpus is unchanged (0 first result changed out of
  70,905 common cases): P3-A, P3-B, `p1extra` n = 2, the 12 historical cases (gen#821, nested#2545, gen#3367…), diff#3627, gen#643,
  gen#983, gen#3391 kept; no new cycle, no bound cycle, no bound association-dependent placement (`signs` identical); the 171 OCE call
  scenarios, AdversarialProbe and the 207 substitutability cases identical to `master`.
- **R8, C2-F.** The replay of §34.13 is kept unchanged (the engine of `exp/p3-c2f` is round 1's; the review does not change what C2-F
  meets on P3). Open before C2-F, each to characterize separately: P2 (gen#1499, gen#2814, gen#3458, gen#3666), L-3 (gen#3759),
  nested#1888 (`(Infinity * (2 * y)) / y`), effects#3102 (`0 - (-2 * z)`), and `scfactneg` (14,843 visits at n = 32 under C2-F on P1
  and on P3: a sign-convention cost on sum coefficients, not P3; P3 is not widened to sums for it).
- **R9, validation.** Campaigns on `bd96df70`, REF (`S5_P3_VARIANT=ref`) and SIGN-P3 on the same harness (70,925
  `converge` cases: the 70,905 of §34.10 and 20 points of the four `p3call*` families): anomaly sets identical but `p3nested` n = 8
  (fixed now), `converge` 63 first results changed, **44 multi-pass cases gone, 1 new (`p3callsame` n = 8, arbitrated)**, the same 52
  free cycles, no bound cycle; `signs` (grouped/levels) identical, `signc` identical byte for byte; the four `NaN` configurations and
  the permissive policy give the same picture record by record. Against round 1 (`495dd9b6`): 0 first result changed on the 70,905
  common cases. Complexity: the 315 points identical, structural visits included (`z16` = `k16` = 3,110, `o10` = 1,395); DAG probes
  identical on the 43 points both runs completed (`mdagmix` 16 and `mdaglong` 8 stopped by the watchdog on the loaded workstation: not
  counted). Families (8, 16, 32): every historical family identical to REF; against round 1, one more transformation visit per run of
  the rule (`p1extra` n = 8: 252 → 259; the work of the rule, now counted, R1/R4), comparer simplifications unchanged; the `p3*`
  families keep their gains (`p3grow` n = 32: 168,037 → 99,155 visits; n = 8 2,743 → 3,543, as in round 1). OCE probes: 171 call
  scenarios identical to `master`, AdversarialProbe identical but for its allocation counter, 207/207 substitutability cases `ok`
  (the engine label printed by the probes is the main checkout's `HEAD`; the probes of the reference were checked to embed the
  `Utils.dll` of `03234a6b`). Suites on `2c421d63`, Release and Debug: Unit 15,461 discovered / 15,460 passed / 1 not executed
  (pre-existing), Security 559 / 556 / 3 (Authenticode on other platforms), Functional 383 / 383 / 0; the Security test added after it
  (`AdmissionWalk_RefusesForeignCallsWithoutReadingThem`) passes in the filtered run (Security 560 discovered). Release-warnings gate (`eng/validate-release-warnings.ps1`) passed. Pull request head and CI: see §34.17.

### 34.17 Head of the reviewed pull request

Engine and tests of the review at `50448948` (pull request #737), CI run 48276319939 successful (build, unit, security, functional,
expression-engine Debug, canonical packages, packaged validation, source gates). This section is the only change after it. The pull
request is not merged; P2, L-3 (P4), L-11, L-12, `scfactneg`, nested#1888 and effects#3102 stay open; C2-F is not integrated.

## 35. Unified multiplicative sign convention (mission SIGN-QC, audit, no production change)

Mission SIGN-QC treated together SIGN-P2 (quotient signs) and C2-F (absorption of lone negated products): the sign of a multiplicative
expression is carried by an existing admitted numeric coefficient, in the order product coefficient, numerator coefficient, denominator
coefficient, and otherwise by an outer negation; no artificial `-1` is introduced and nothing is reassociated to move a sign. Base
`7b2137ab` (SIGN-P3 merged), branch `fix/expression-multiplicative-sign-convention`; variants on `exp/qc-variants` (`4197a858`,
`ed62486e`, `635aea52`, not to be merged). **Outcome: the convention reaches every expected form in one call, but it exposes a
pre-existing free-parameter tie cycle (L-3q, §35.6) and is not integrated**; this pull request carries the record and the
characterizations only.

> **Update (mission FLATTEN-MULT, §36).** L-3q and Q-R1 (§35.6) are fixed on `master` since that mission: the order of
> `AdditionWithNegate` and the tail merge of the canonical product. Replayed on the fixed engine, QC adds no multi-pass case and no
> cycle (§36.7); the figures of §35.5 and §35.6 describe the engine of `7b2137ab` and are kept as the record. `scfactneg`, effects#3102,
> R1-R3 and the validations of §35.11 still apply.

### 35.1 Baseline (phase A)

`master` `7b2137ab`, corpus of 70,925 `converge` cases (seeds 4,000, nested 4,000, seven types): `terminate`, `inventory`, `comparer` 0;
`converge` 54 anomalies; `canon`, `diff`, `effects`, `s3` 1 record each; stability free `fixed@2` 96, `fixed@3` 9, `fixed@4` 1, 46 cycles
of period 2 and 6 of period 3; stability bound `fixed@2` 94, `fixed@3` 9, `fixed@4` 1; `signs` 102 records, 0 anomaly, 0 bound
association-dependent placement. The three other `NaN` configurations (mathematical, trust, aggressive) and the permissive policy give
the same picture.

### 35.2 Placements of `master` and target (phase C)

| Source | `master` | Target (QC) |
|---|---|---|
| `-(2 * x)`, `(-x) * 2` | `-(2 * x)` | `-2 * x` |
| `-(-2 * x)`, `-2 * (-x)` | `-(-2 * x)` | `2 * x` |
| `-(x * y)` | `-(x * y)` | `-(x * y)` (no coefficient) |
| `-((2 * x) / y)` | `-((2 * x) / y)` | `(-2 * x) / y` |
| `-(x / (2 * y))`, `(-x) / (2 * y)` | `-(x / (2 * y))` | `x / (-2 * y)` |
| `(2 * x) / (-3 * y)` | `(2 * x) / (-3 * y)` | `(-2 * x) / (3 * y)` |
| `(-2 * x) / (-3 * y)` | `(-2 * x) / (-3 * y)` | `(2 * x) / (3 * y)` |
| `-(x / (-2 * y))` | `-(x / (-2 * y))` | `x / (2 * y)` |
| `(-x) / (-y)` | `x / y` | `x / y` |
| `-(x / y)` | `-(x / y)` | `-(x / y)` (no coefficient) |
| `a - ((2 * x) / y)` | `a + (0 - ((2 * x) / y))` | `a + ((-2 * x) / y)` |

The producers of final forms were mapped: `BuildOrientedNegation` (the `x * -1`, `-1 * x`, `x / -1` rules, `MultiplicationWithNegate`,
`DivisionWithNegate`, `BuildCanonicalProduct`, `FinishRefusedChain` of the global factoring), `TransformCore(Expression.Negate(...))`
(`x - 0`, `SubstractionWithNegate`, `NegateWithSubstraction`), and the logical helper `BuildNegation` (factored coefficients, negated
sums of the canonicalization, `NegateSubtractedSum`, the `-(u) - v` path of P3, `BuildOrientedFactoredProduct`). Every final negation
meets `FinalizeExpression`, so the convention is placed there and in `BuildOrientedNegation`, after `TryFoldNegation`, N and F2;
`BuildNegation` stays historical (a logical helper whose callers rely on the negation node, among them the progression of P3).

### 35.3 Variants (phases E to K)

Harness selector `S5_QC_VARIANT` (`exp/qc-variants`, `ExpressionSimplifier.MultiplicativeSignConvention.cs`): `ref`; `C` products only
(C2-F replayed on the merged engine); `Q` quotients only; `QC` both; `QCM` the coefficient before F2; `QCB` also in `BuildNegation`; `CL`
products in `BuildNegation` only. The recognition reuses the DUAL primitives (`TryNegateDirectCoefficient`, `TryFindDualCoefficient`,
`TryNegateConstant`, `IsDualCoefficient`); quotients are normalized for `float` and `double` only (signed integer division keeps the
C-06/C-09 barriers of `DivisionWithNegate`; `int.MinValue / -1` and the truncation of negative quotients are never touched), ordinary
arithmetic only (no custom, impersonated or lifted operator, no opaque operand), and every rewrite declines when user code is reachable
(`UserCodeReachable`, counters `NegatedProductSuspensions`, `QuotientSignSuspensions`). For a quotient the parity is
`outer ⊕ neg(numerator) ⊕ neg(denominator) ⊕ sign(numerator coefficient) ⊕ sign(denominator coefficient)`: the numerator coefficient takes
it and the denominator coefficient becomes positive; otherwise the denominator coefficient takes it; otherwise the outer negation.
`(-c) * t` is bit for bit `-(c * t)` and `a / (-b)` is `-(a / b)` in IEEE-754 (the sign of a product or quotient is the exclusive or of
the signs, the rounding of the magnitude is symmetric), so no value changes; the `signc` value column and the `diff` campaign are
identical.

QCM, QCB and CL were implemented and traced but not campaigned: QC failed on a mechanism they do not touch (§35.6).

### 35.4 Q alone and the dual convention of quotients (phase P)

Q alone added **132 multi-pass cases** and a cycle (nested#21): a subtracted quotient in a sum was written `a + (0 - ((2 * x) / y))`, and
the next call prepared `0 - q` as a negation which Q rewrote, `a + ((-2 * x) / y)`. The dual convention (§29) covers products only, so the
canonicalization and the finalization disagreed. The local extension measured separately (`exp/qc-variants`, active only with Q):

- `NormalizeSubtractedQuotients` (from `NormalizeSubtractedCoefficients`): a quotient term with an admitted coefficient carries its
  additive sign in that coefficient, by the same parity as the finalization;
- `GetQuotientOrderingKey`: an added quotient whose carrying coefficient is negative is ordered as its magnitude subtracted, with the
  **real key of the rebuilt quotient** derived without a walk (`ExpressionCanonicalOrder.TryDeriveWithNestedBinaryOperand` for a coefficient
  inside the numerator or denominator product); a real key is never replaced by a magnitude-only key;
- `DualGroupingEqualityComparer`, `IsEffectivelySubtracted`, `CarriesDualSign`: such quotients are grouped by magnitude and cancelled by
  their value sign;
- `HasAdditiveNegation`: a factored coefficient holding such a quotient is canonicalized (nested#2506:
  `x * (((z ** 2) / -4) + (1 + ((z ** 2) / 4)))` was cancelled only at the next call);
- `FinishDivision`: a division left as built (a non-finite constant left to the `NaN` fold) still carries its sign by the convention
  (nested#2689).

With it, 132 new multi-pass cases become 7 (`635aea52`: 5).

### 35.5 Campaigns (phases V and AI)

Same corpus and harness, record by record against the baseline:

| Variant | `converge` first changed | New multi-pass | Gone | Anomalies | Stability free / bound | `signs` |
|---|---|---|---|---|---|---|
| C (`4197a858`) | 379 | 1: gen#3759 (cycle) | 0 | 55 | 47 + 6 cycles / identical | identical |
| Q (`4197a858`) | 1,234 | 132, cycle nested#21 | 0 | 58 | — | identical |
| QC (`4197a858`) | 1,588 | 134, cycle nested#21 | 0 | 58 | — | identical |
| Q + quotient DUAL (`ed62486e`) | 1,338 | 7 | 0 | 58 | 50 + 6 cycles, `fixed@2` 99 / `fixed@2` 97 | identical |
| QC + quotient DUAL (`ed62486e`) | 1,693 | 7 | 0 | 58 | the same | identical |
| Q (`635aea52`) | 1,339 | 5 | 0 | 58 | 50 + 6 cycles, `fixed@2` 97 / `fixed@2` 95 | identical |
| **QC (`635aea52`)** | 1,694 | **5**: nested#21, nested#1511, nested#2073, gen#3759 (cycles), gen#3171 (`fixed@2`) | 0 | 58 | the same | identical |

`terminate`, `inventory`, `comparer` stay at 0 and `canon`, `diff`, `effects`, `s3` keep their single record under every variant. The
default policy, the three other `NaN` configurations (mathematical, trust, aggressive) and the permissive policy, five configurations in
all, give exactly the same five new cases under QC. `signc` under QC: 62 of 130 rows change their form
(C1/C2 normalized, e.g. `-(-2 * x)` → `2 * x`, `(-2 * (x + y)) + (-2 * z)` → `-2 * (x + (y + z))`); calls, statuses and value classes are
identical, all 130 cases are fixed points.

### 35.6 The residues

**L-3q (pre-existing, blocking).** On `master`, `(0 - x) + ((0 - y) + (z / w))` is a free cycle of period 2, and so is the same sum with
`z ** w`: Flatten refuses a chain holding a quotient or a power, so it is simplified level by level, and
`AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` rewrites `(-a) + S` as `S - a`, which collects `S` first and reverses
the tie of the two free parameters at every call (trace in the record of the mission). A product or a lone parameter in the last position
does not cycle (the chain is admitted). On `master` a subtracted quotient made the chain all-subtracted, a negated sum, which is stable;
the convention makes the quotient added with a signed coefficient and opens that path. The four cycles of QC are this mechanism, gen#3759
included (also the only new case of C). Bound, the parameters no longer tie: no bound cycle is added. Fixing it is the general L-3
(the collection order of a refused chain), out of scope.

**Q-R1 (pre-existing).** gen#3171: `(y * x) / (3 / (x ** 2))` gives `(y * (x * (x ** 2))) / 3` and needs a second call for
`(y * (x ** 3)) / 3`, on `master` too; an enclosing negation re-simplified such a term on `master`, and the convention absorbs it. Bound,
the parameters no longer tie and are ordered by position, so `y` separates `x` from `x ** 2`: `(x * (y * (x ** 2))) / 3` is a fixed point
after one call whose factors are never merged, the other face of the same limit.

**Named cases.** nested#80, nested#1485, nested#1888, nested#3002, nested#3713, gen#187, gen#442, gen#821 and `p1extra` n = 2 reach their
`master` result in one call under C and QC; `p3callsame` n = 8 keeps its three calls (L-12). Under C, gen#1499, gen#2814, gen#3458 and
gen#3666 take a double sign, `-((3 + x) / (-2.5 * ...))` (the coefficient of the denominator absorbs an inner negation while the outer one
stays: the quotient-sign doubling of §32), which QC removes (the `master` form); under QC nested#1670 and gen#3891 only move their sign
(one call). nested#1888 is unchanged by every measured variant (C, Q, QC): it is not a regression of QC. **effects#3102** regresses under C and QC: `2 + (x + ((0 - EffectLeaves.Next()) +
(0 - (-2 * z))))` instead of `... + (2 * z)` (same values, a fixed point): the subterm without user code absorbs its negation, then the
enclosing chain, which holds a user call, keeps the historical canonicalization (DUAL suspended, §29) and subtracts the signed product. The
single `effects` record of the campaign (seed 691) is identical.

### 35.7 Complexity (phases W and AL)

`measure` (unlimited budgets) of 14 families at n = 4, 8, 16, 32, REF against C and QC: `e`, `o`, `r`, `z`, `k`, `neg`, `negdiv`,
`negmul`, `dualquot`, `p1extra` identical (but for a few bytes); `dualfactored` −60 % visits and −45 % bytes at n = 32, `scneg` and
`scalt` −7 % visits; **`scfactneg` grows**: 5,224 → 14,843 visits and 5.7 → 22.5 MB at n = 32 (quadratic). Cause: the negation of each
factored group is absorbed at its own level (`-(2 * (y + z))` → `-2 * (y + z)`), so every following level meets two products with the
equal coefficient `-2` and factors them by `AdditionOfEqualsElements`, rebuilding a factor sum that grows by one group per level, where
`master` took `AdditionWithNegate` and the flat canonicalization; the cost was already observed for C2-F on SIGN-P3 (§34.13). Widening P3
to sums or reopening K was not attempted. Phase AL, production budgets only: `p3call` n = 32 ends with `ResourceLimit:StructuralWork`
(2.5 s REF, 2.9 s QC) and `p3calldag` n = 32 with `ResourceLimit:Nodes` (under 0.1 s), a clean refusal in both.

### 35.8 Decision and prerequisites

Neither C nor QC is integrated: each adds free cycles (C one, QC four), all of mechanism L-3q, and the integration condition of the
mission is no new cycle. Q alone is not validable either (the same cycles). The production code of `master` is unchanged by this mission.

The next mission is **L-3 as a whole**, L-3q being its first reproduction: it examines the 52 historical free cycles (46 of period 2,
6 of period 3), the key equalities of free parameters and the collection order of refused chains, not only the four cycles QC adds.
Separate prerequisites of a QC integration, kept apart from L-3: Q-R1; the `scfactneg` growth (absorption of factored-group negations
before a binary factoring of equal coefficients); effects#3102 (an absorption below a chain whose dual convention is suspended by user
code); the full validation of §35.11; L-11; L-12.

### 35.9 Tests

`ExpressionSimplifierMultiplicativeSignTests` (Unit, category `S5-Audit`) pins, free and bound, with strict structural identity
(`StructuralEqualsRaw` and the formatted text, never `ExpressionComparer.Default`):

- the placements of `master`: negated products, signed quotients, subtracted quotients (fixed points, bit-exact values);
- L-3q (`AddedQuotientAfterSubtractedParameters_CyclesFree`): quotient and power, free cycle of period 2 within the S3 latitude, bound
  fixed point;
- Q-R1 (`ProductDividedByQuotient_NeedsTwoCalls`): free, the two forms of the two calls, both values (the second within the S3 latitude),
  the fixed point after two calls; bound, the unmerged fixed point;
- effects#3102 (`Effects3102_KeepsTheCallAndTheDualForm`): the exact source of the corpus with the test's own effectful leaf, the form
  `2 + (x + ((0 - SignEffects.Next()) + (2 * z)))`, the fixed point, the values (within the S3 latitude of the reordered sum), one call of
  the leaf per evaluation in the order and multiplicity of the source; the leaf cannot throw. The experimental form `... + (0 - (-2 * z))`
  is documented in §35.6 only: it is a structural difference under a suspended dual convention, and no effect difference was observed.

These are limits of `master`, not contracts: the mission that lifts each one revises its test explicitly. The `scfactneg` growth is not
pinned by a production test (no visit count is frozen); its reproduction is `tests/ExpressionSimplifierAudit/sign-qc/scfactneg.ps1` on
`exp/qc-variants` (sizes 4, 8, 16, 32 of the same family; the family itself is in the harness of `master`).

### 35.10 Review points of the candidate (for a future integration)

Not confirmed defects; to be checked when QC is taken up again:

- **R1, grouping of quotient carriers.** `DualGroupingEqualityComparer` keeps the side of the coefficient in a product (DUAL), but for a
  quotient it keeps only whether the carrier is the numerator or the denominator, not the side of the coefficient inside the carrying
  product. To verify: coefficients on the left and on the right, normalized and non-normalized quotients, the partition of the grouping
  classes, the consistency of `Equals` and `GetHashCode`, the behaviour permissions, the logical signs of the terms, provenance.
- **R2, reconstruction before the guard.** `TryNormalizeQuotientSign` may build the new operands (`CoefficientCarrier.TryWithSign`) before it
  reads `UserCodeReachable`. To verify: no hostile read, no user call, exceptions preserved, the cost of refused reconstructions, and
  whether recognition and reconstruction should be separated.
- **R3, common recognition.** `TryNormalizeQuotientSign` strips direct negations of both operands before searching a coefficient, while
  `TryFindQuotientCarrier` (grouping and ordering) searches the operands as they are. To verify: that every grouping and ordering input is
  necessarily a normalized quotient, including the operations suspended by `UserCodeReachable` and the mechanism of effects#3102. The
  recognition is not to be duplicated to fix a hypothesis no case reproduces.

### 35.11 Scope of the conclusions

- **Shown locally:** the numeric identities used (`(-c) * t` is bit for bit `-(c * t)`, `a / (-b)` is `-(a / b)` in IEEE-754, the
  admission closed under negation), and the integer barriers kept by construction (quotients normalized for `float` and `double` only).
- **Measured:** the campaigns of §35.5 on the 70,925-case corpus in five configurations (default policy, three other `NaN` configurations,
  permissive), `signc`, the named cases, the 14 complexity families and phase AL, for C, Q and QC as committed (`4197a858`, `ed62486e`,
  `635aea52`). QC-M, QC-B and C-L were studied on cases only, without campaign; nothing concludes they are equivalent to QC.
- **Not run:** the full matrix of floating-point values and special constants with QC active, the OCE probes with QC really active (171
  user-call scenarios, 207 substitutability cases), the 468 DUAL reproductions and the 792 permanent cases of the DUAL review, the
  480-case P1 matrix, the progression proof of P3 under QC (the `-(u) - v` path uses `BuildNegation`, which only QCB changes), budgets and
  provenance tests, mutations, tracing validations. The experimental campaigns are not a production validation: all of these, and the
  campaigns of the final variants, are mandatory for a future integration.
- **Reproducibility:** `tests/ExpressionSimplifierAudit/sign-qc/README.md` on `exp/qc-variants` (SHAs, candidate patch, build and campaign
  commands, selectors and their refusals, parameters, comparison scripts, minimal reproductions, raw results kept outside the repository,
  rebuilding on a future `master`); the harness header and `environment.txt` name the active variant.

## 36. Multiplicative normalization and convergence (mission FLATTEN-MULT)

Mission FLATTEN-MULT examined whether the multiplicative anomalies that kept SIGN-QC experimental (§35.6, §35.8) come from rules
working on multiplicative structures that are not normalized consistently, and whether the declarative Flatten mechanism should
handle the chains of products and quotients. Base `master` `49202e0a` (PR #738, no production change since `7b2137ab`, so the
SIGN-QC baseline `run-base` is the reference of every comparison), branch `fix/expression-multiplicative-flatten-normalization`.
**Outcome: the initial hypothesis is partially confirmed.** The two blocking anomalies have causes of their own, both now fixed:
L-3 is an ordering defect of the additive rewrite `AdditionWithNegate` (no multiplicative cause), and Q-R1 is a merge the canonical
product left to the next call (the multiplicative normalization point, not a missing flattening of the quotients). No multiplicative
`[Flatten]` rule is added: the inversions are already normalized by the division rules, and a rule over `Multiply`/`Divide` chains
would either reproduce them or widen the transformations. SIGN-QC is re-evaluated on the fixed engine: its five residues are gone, but
`scfactneg` and the full validation of §35.11 still keep it out of this pull request.

### 36.1 Flatten for multiplications and divisions: what exists (phase A1)

- **The declaration.** `FlattenAttribute` declares couples of a direct and an inverse binary operation (`[Flatten(Multiply, Divide)]`
  gives `*a /b *c` for `a / (b / c)`); the engine (`ExpressionTranformer.Flatten.cs`) propagates the context, inverts it for the right
  operand of the inverse operation and for a declared unary operator, so a double inversion cancels (`a / (b / (c / d))` gives
  `*a /b *c /d`). The engine's own tests cover every row of the table of phase A2 for a transformer that declares the couple
  (`ExpressionTransformerFlattenTests`, `ExpressionTransformerFlattenDeclarationTests`); the operations are symbolic only
  (`FlattenedTerm` remarks): they never prove that a regrouping is valid for the operand types.
- **The simplifier.** `ExpressionSimplifier` declares one flatten rule, `FlattenAdditiveChain` (`[Flatten(Add, Subtract)]`, §3), with
  the admission `FlattenAdmission` (linear, anchored, spine, factorable and grouped-quotient chains, §3 to §16). **No multiplicative
  chain is flattened**: `Multiply` and `Divide` are always simplified level by level.
- **Where the inversions are normalized.** The three overloads of `DivisionOfDivision` and `FinishDivision` rewrite `(a/b)/c`,
  `a/(b/c)` and `(a/b)/(c/d)` into one quotient of products, for `IsOrdinaryFieldDivision` only (`double` and `float`; integer and
  `decimal` divisions are never reassociated, S5A-03, C-06). Level by level they compose into exactly the factors of the table of A2,
  double inversions included: every row gives its direct factors in the dividend and its inverted factors in the divisor, in one call
  (§36.6, `MixedChains_PropagateTheInversion_InOneCall`).
- **Where products are normalized.** `FinalizeExpression` gives every ordinary product to `CanonicalizeMultiplicativeExpression`, which
  collects the factors (`CollectMultiplicativeFactors`, through ordinary products only, every occurrence of a shared node, one
  structural visit per product, §24), and `BuildCanonicalProduct`, which splits the pinned factors (C-06), normalizes signs and
  constants (`NormalizeProductFactors`, C3d), absorbs `NaN`, sorts by canonical key and rebuilds a right-associated product.

### 36.2 The consumers (phase A3)

| Consumer | Before or after the multiplicative normalization | Collects or inverts itself | Rebuilds | Notes |
|---|---|---|---|---|
| `CollectMultiplicativeFactors` | the collection of every consumer below | products only, never a quotient | — | occurrences kept (DAG multiplicity), budgeted |
| `NormalizeProductFactors` | inside `BuildCanonicalProduct` | flattens a negated factor | — | signs outside the product, historical placement |
| `BuildCanonicalProduct` | the reconstruction of products (finalization, `AdditionOfEqualsElements` S5A-05, `BuildFactoredProduct` C3c, global factoring, F3, sign consistency) | — | right-associated, canonical order | the single reconstruction convention of products |
| `MultiplicationOfEqualsElements` | rules of a binary product, before its finalization | none (binary) | `b ** (e1 + e2)` | merges two operands only (Q-R1) |
| `FinishDivision`, `DivisionOfDivision` | rules of a division | the inversion of nested quotients | one quotient of two prepared products | field division only |
| `DivisionOfConstants` | rule | — | exact fold | unchanged |
| `CanonicalizeFactoredCoefficient` | factorings (K) | additive | canonical sum | unchanged |
| `AdditionOfEqualsElements`, `SubstractionOfEqualsElements` | additive rules | factor comparison (`FactorEqualityProbe`) | `BuildFactoredProduct` | unchanged |
| `AdditionWithNegate` | additive rule on `(-a) + s` | — | `s - a`, then the finalization | **the L-3 defect (§36.3)** |
| `TryFoldNegation`, `BuildNegation`, `HistoricalSignConvention` | negations, test helper | — | — | not responsible for any measured cycle (§36.3); unchanged |
| global factoring, comparers, keys, Same/Opposite/Different, magnitude grouping | additive canonicalization | read the products as built | `BuildCanonicalProduct` | unchanged; they see the products the canonicalization builds |

No consumer duplicates an inversion: only the division rules invert, and every product, whoever builds it, is rebuilt by
`BuildCanonicalProduct`. The two defects are an order and a merge, below.

### 36.3 L-3 and L-3q: the cause and the correction (phase C)

**Cause, shown on `master`.** The canonical key of a free parameter is its type alone (S4, never its name), so two free parameters of
one type tie and the stable sort of the additive canonicalization keeps their collection order. A canonical sum `(0 - a) + R` whose
chain Flatten refuses (a quotient, a power, a call, a product of a sum in `R`) is simplified again level by level at the next call:
`0 - a` becomes `-a` (`FlattenAdditiveChain` or `SubstractionWithZero`), then
`AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` rewrites `(-a) + R` as `R - a`, whose finalization collected the
terms of `R` first, `a` last. Two leading subtracted terms whose keys tie were therefore swapped at every call: `(0 - x) + ((0 - y) +
(z / w))` and `(0 - y) + ((0 - x) + (z / w))` alternate (trace: `trace "(0 - x) + ((0 - y) + (z / w))"`, the first transformation that
permits the cycle is the canonicalization of `(z / w) - y` collecting `z / w` first, the one that returns to the previous form is the
same canonicalization at the root). The hypothesis of §35.6 is confirmed and is the whole of L-3: the 52 free cycles of the baseline
(46 of period 2, 6 of period 3, `subdivR`/`subdivM`/`subdivRD`/`subdivRF`/`subdivBM` families included) are all this mechanism, and
the bound forms never cycled (bound parameters do not tie). `TryFoldNegation` and `BuildNegation` play no part.

**Correction (`ExpressionSimplifier.TieOrder.cs`).** The difference `R - a` built by the rule is marked, and its finalization, when no
subtraction rule rewrites it, collects `a` first, the position `a` has in the source; collecting the result again rebuilds it, so the
canonical form is a fixed point. Nothing else changes: the same terms, signs, merges, groupings and evaluations (no operand is
prepared, compared or evaluated in addition; the subtraction rules run as before), and a different form only when two terms tie.
The mark is the prepared node of the transformation itself (thread-static, restored in `finally`, consumed only by the finalization of
that object; since the review, §36.12 R1): the prepared path rebuilds the node and hands it to `TransformCoreWithPreparedNode`, the
re-preparing path (`TransformCore(R - a)`, operands not inert arithmetic) has the transformer's probe record the node `PrepareBinary`
builds. It follows `StabilizesRebuiltForms` (the built-in type and the level by level references of the tests; a derived simplifier
keeps its order), and on both paths it is applied only when no user code is reachable (`UserCodeReachable`, read only when the
marked difference is finalized; §36.12 R2). No order by address, hash or name is introduced, and no
iteration bound is raised. Internal switch `LeadingSubtrahendOrderDisabled` (harness `S5_REFERENCE_SWITCH`).

**Cases.** nested#21, nested#1511, nested#2073 and gen#3759 (the four L-3q cycles QC added) are fixed points in one call under QC
(§36.7); on the branch without QC they were not cycles to begin with. gen#1807, gen#2243, gen#3089, gen#3771 (the four free cycles of
K/N/F, §26.9), the cycle next to a quotient by zero (P4 of SIGN-C) and the grouped quotient chains with mixed signs (`subdivR` and
the others, whose second pass used to reorder the subtracted terms) are all fixed points in one call.

### 36.4 Q-R1: the cause and the correction (phase D)

**Cause.** gen#3171, `(y * x) / (3 / (x ** 2))`: `DivisionOfDivision` builds `(y * x) * (x ** 2)` and transforms it; the binary rule
`MultiplicationOfEqualsElements` compares `y * x` with `x ** 2` (different), and the canonicalization collects `[y, x, x ** 2]`, sorts
and rebuilds `y * (x * (x ** 2))`. The innermost node `x * (x ** 2)` is merged by the rule only at the next call. The inversion of the
inner quotient is right (the factors are those of the table of A2); the merge is the missing step, and it is the work of the next call
on the product the canonicalization just built.

**Correction (`ExpressionSimplifier.ProductPowers.cs`).** `BuildCanonicalProduct`, after sorting, makes the merges the next calls made:
the canonical product is right-associated, so the next call transforms the product of the two last factors first, where the rule merges
two factors of one base into `TransformCore(b ** TransformCore(e1 + e2))`; after a merge the enclosing node is the previous factor times
the merged one, after a node that merges nothing it is a factor times a product, which the rule never merges. `MergeEqualBaseTail`
therefore merges the last factor with the previous ones while their bases are equal, with the rule's own construction, and stops at
the first one that differs; the product is normalized and sorted again, and the new tail merged, until nothing merges. **The result is
the fixed point the historical engine reached after several calls, and nothing more**: two factors of one base the canonical order does
not bring to the tail stay apart (`x * (x * y)`, S5A-09, unchanged), the power rules keep their domain, and bound Q-R1
(`(x * (y * (x ** 2))) / 3`, `y` between `x` and `x ** 2`) keeps its historical fixed point. Conditions: built-in type
(`StabilizesRebuiltForms`), no pinned factor (it would hold the innermost node), `double` factors (the only type of `Expression.Power`),
at most `EqualBaseMergeMaxFactors` = 32 factors, bases of one node type then equal canonical keys before any comparison (two parameters: the same object), the
user-code guard read at the first candidate pair; a merged power that folds to a non-finite constant is kept as the next call kept
`EqualBaseFactorMergeDisabled`.

**Rejected first variant.** Merging any two factors of one base, wherever they are, reached forms `master` never built, among them a
semantic difference: gen#345 `y * (z * (y ** 1E+300))` gave `z * (y ** 1E+300)` (the exponent `1 + 1E+300` rounds to `1E+300`;
`y = -1` changes the sign), and gen#1094, gen#1167, gen#1226 lost a factoring the unmerged factors allowed. The tail merge changes no
case that was a fixed point of `master` (§36.8).

### 36.5 Phase B: why no multiplicative flatten rule

- **B1.** Of the hypotheses of the brief, the demonstrated ones are "a rule reconstructs with another convention" (L-3: the collection
  order of `AdditionWithNegate`) and "a normalization is left to another call" (Q-R1). Flatten is not solicited too late for products:
  it is not solicited at all, and the cases do not need it.
- **B2, B4.** The inversions are already centralized in the division rules; the reconstruction of products is already single
  (`BuildCanonicalProduct`). A `[Flatten(Multiply, Divide)]` rule would have to refuse integer and `decimal` divisions, custom, lifted and
  checked operators, equal bases (merges), constants (folds), signs and non-finite values to be provably equal to the level by level
  result (the argument of §3), so it would only change costs, or else it would rebuild every product of quotients as one quotient,
  a new normal form. **Open limit (owner decision):** the form of a product of a quotient still depends on the association,
  `(a / b) * c` gives `c * (a / b)` and `(a * c) / b` stays `(a * c) / b`; making it one quotient is a new rewrite (the reassociation
  latitude of field division, `DivisionOfDivision` takes it for nested quotients only), which this mission does not introduce.
- **B3.** Coefficients at different levels are folded once by `NormalizeProductFactors` (`(2 * x) * 3` and `2 * (x * 3)` give `6 * x`),
  quotients of constants fold (`(x / 2) / 3` gives `x / 6`, `x / (2 / 3)` gives `x / 0.6666666666666666`), and the signs keep the
  placements of §35.2 (`(2 * x) / (-3 * y)`, `-((2 * x) / y)`): the unified convention is SIGN-QC's, §36.7.
- **B5.** A chain Flatten refuses keeps the level by level treatment: L-3 changes only the collection order of one rule's difference,
  never an admission, and no global transformation is reached through it.

### 36.6 Tests

- `ExpressionSimplifierFlattenMultiplicativeTests` (Unit, `S5-Audit`): the table of A2 (one call, free and bound, values within the S3
  latitude), the coefficients and signs of B3, the merges at the tail (each source gives in one call the fixed point the historical
  engine reaches, free and bound), Q-R1 at several levels of nesting, the ties of L-3 with a quotient, a power, a call, a logarithm, a
  product of a sum and nested quotients in both associations, the left-associated sources of the historical cycle families (each with
  its historical cycle under the switch), other numeric types and custom operators, shared DAG nodes, reachable user code (an
  `IConvertible` value behind the inert carrier of the DUAL review: both corrections keep the historical engine), concurrent
  simplifications, and the cancellation `5*w - 2*(x/y) + 2*(x/y)` in three associations.
- `ExpressionSimplifierFlattenMultiplicativeResourceTests` (Security): the merge bound at 32 and 33 factors (structural check, the
  formatter truncates), no mark left after a budget refusal, deep products and tied sums (3,000 levels) on a 256 KiB stack.
- Revised characterizations of the lifted limits, each keeping its historical assertions under the switch (DUAL review rule):
  `AddedQuotientAfterSubtractedParameters_CyclesFree` and `ProductDividedByQuotient_NeedsTwoCalls`
  (`ExpressionSimplifierMultiplicativeSignTests`), `FreeParameterCycles_AreStableWhenBound`
  (`ExpressionSimplifierFactoringSignBoundsTests`), `FreeParameterTie_CyclesNextToAQuotientByZero`
  (`ExpressionSimplifierNegatedProductTests`), `Structure_IsPinned_UnderEveryPolicy` (`ExpressionSimplifierGroupedQuotientReferenceTests`,
  the second pass now equals the first). `S5A09_EqualTermsGroupedButNotCombined` is unchanged (`x * (x * y)` is not at the tail).
- Mutations: no source-order restore, no guard on the order, no guard on the merge, no factor bound: each detected (the mutations of the review are in §36.12).

### 36.7 SIGN-QC re-evaluated (phase G)

The candidate of §35 (`exp/qc-variants`, commits `4197a858`, `ed62486e`, `635aea52`, `8727e907`) was cherry-picked without change on the
final commit of this branch and campaigned with `S5_QC_VARIANT=QC` (not merged, not part of this pull request):

| QC on | New multi-pass cases against `master` | Cycles | `effects`, `diff`, `canon`, `s3` | `signs` |
|---|---|---|---|---|
| `7b2137ab` (§35.5, `635aea52`) | 5 (nested#21, nested#1511, nested#2073, gen#3759 cycles; gen#3171) | 4 new | 1 record each, identical | identical |
| this branch | **0** (and the 64 removed by the branch stay removed) | **0** | 1 record each, identical | identical |

Against the branch itself QC changes 1,693 first results and no category (stability free and bound identical). The five residues of
§35.6 are fixed points in one call (nested#21: `2 + ((0 - x) + ((0 - y) + ((z * y) / -0.25)))`, gen#3171:
`(0 - y) + (((y * (x ** 3)) / -3) * ...)`). **No modification of QC became redundant**: QC never touched the order of
`AdditionWithNegate` nor the tail merge, it only exposed them.

**What still keeps QC out (G3).**

- **`scfactneg` (phase E).** Measured on the branch (`--unlimited`, `measure scfactneg n`): QC off 496 / 1,560 / 5,224 / 18,696 visits at
  n = 8, 16, 32, 64 (the `master` figures of §35.7, the corrections change nothing); QC on 487 / 2,435 / 14,843 / 97,906 visits, 0.75 /
  3.9 / 24.0 / 157.6 MB, and at n = 64 the result is no longer one factored product (`(-2 * (x1 + y1)) + ((-2 * (x2 + y2)) + ...)`: the
  factoring of the absorbed groups stops). The cause of §35.7 is confirmed and independent of L-3 and Q-R1: each negated group
  `-(2 * (x + y))` is absorbed at its own level as `-2 * (x + y)`, so every level meets two products with the coefficient `-2` and
  factors them through `AdditionOfEqualsElements`, rebuilding a factor sum that grows by one group per level. The flattened representation
  does not help: these are additive chains of products, refused by Flatten as factorable chains only past the K bounds. A fix belongs to
  QC itself (absorb a negation only where the enclosing chain is canonicalized once, or before the binary factoring), not to this mission.
- **effects#3102 (phase F).** Unchanged on the branch: `2 + (x + ((0 - EffectLeaves.Next()) + (2 * z)))`, one call per evaluation, the
  `effects` campaign identical, the reference campaigns of both switches with 4,000 `effects` cases unchanged or equal to the historical
  second call. Under QC replayed: `... + (0 - (-2 * z))`, the same structural difference as §35.6, same values, same calls. Neither
  correction can bypass the guard: the order of L-3 on the re-preparing path and the tail merge both decline when `UserCodeReachable`
  is set, and the prepared path of L-3 is reached on inert arithmetic only. Keeping the historical form there is the decision of PR #732.
- **The review points R1-R3 of §35.10** are untouched by this mission (they concern the QC code) and stay to verify; **the validations of
  §35.11** (OCE probes with QC active, the DUAL reproductions, the P1 matrix, mutations of QC) were not run.

QC is therefore not integrated. Its convergence condition, the reason it was rejected, is now satisfied on the 70,925-case corpus;
the next integration attempt starts from `scfactneg`.

### 36.8 Campaigns (phases A4 and 13)

Corpus of 70,925 `converge` cases (seeds 4,000, nested 4,000, seven types), production budgets, record by record against `run-base`
(`master`): the default policy, the three other `NaN` configurations (mathematical, trust, aggressive) and the permissive policy give
the same figures.

| Indicator | `master` `49202e0a` | L-3, prepared path only (`c432965a`) | L-3 + first Q-R1 variant (`94d3b1fa`) | Final (`ae7b6b8e`, `f38981a4` identical) |
|---|---:|---:|---:|---:|
| Semantic defects (`diff` records, default / permissive) | 1 / 46 | 1 / — | 1 / 46 | 1 / 46 (same records) |
| Free cycles | 52 | 6 | 0 | 0 |
| New cycles | — | 0 | 0 | 0 |
| Not stable after one call, free (`fixed@2+`) | 106 | 105 | 94 | 94 |
| Not stable after one call, bound | 104 | 104 | 94 | 94 |
| New multi-pass cases | — | 0 | 0 | 0 |
| First results changed | — | 2 | 72 | 14 |
| Differences of user calls (`effects`, reference campaigns) | — | 0 | 0 | 0 |
| Unexpected exceptions (`terminate`, `error@1`) | 0, 2 | 0, 2 | 0, 2 | 0, 2 |
| Resource refusals (`terminate`) | 0 | 0 | 0 | 0 |

The 14 first results the final engine changes: 11 cases that were multi-pass and are now their historical fixed point (the reference
campaign of `EqualBaseFactorMergeDisabled` classifies all its differences `F · fixed`: 11 `converge`, 7 `terminate`, 1 `effects`, each the
historical second call), and 3 cases whose two tied free parameters now keep their source order (nested#1836, gen#2163, gen#2191: an
acceptable difference, both forms canonical). Of the 72 of the first variant, 58 were merges `master` never made, among them the
semantic difference gen#345 and the lost factorings of §36.4: it was rejected for that. `canon`, `comparer`, `s3` and `signs` (102 records,
0 association-dependent bound placement) are identical in every column.


### 36.9 L-11 and L-12 (phase H)

- **L-11** (lone negated products keep their node, two forms per value class) is still reproducible (`-(2 * x)`): it is the purpose of C
  and QC, whose convergence blockers L-3q and Q-R1 are gone; it stays open behind `scfactneg` (§36.7).
- **L-12** (K keeps a factored coefficient with non-atomic terms: `2 * sin(x) + 2 * (1 + sin(x))` needs two calls, `p3callsame` n = 8
  three) is still reproducible and unchanged: an additive limit of K, independent of the multiplicative normalization; it stays open.

### 36.10 Limits and decisions for the owner

- A product of a quotient keeps its association (`(a / b) * c` gives `c * (a / b)`, `(a * c) / b` stays): making it one quotient is a new
  rewrite of field division (§36.5), not done.
- The tie of free parameters remains (one fixed point per association, `(0 - x) + ((0 - y) + q)` and `(0 - y) + ((0 - x) + q)`): only its
  cycle is fixed. The canonical order of free parameters is not changed.
- The tail merge reaches only the historical fixed point: `x * (x * y)` and bound Q-R1 stay unmerged (S5A-09 unchanged); merging them is a
  widening of the power rules, which the first variant showed to be unsafe (gen#345).
- The re-preparing path of L-3 keeps the historical order when user code is reachable, so a chain with user code can still cycle on ties
  (none in the corpus).
- SIGN-QC: not integrated, `scfactneg` first (§36.7).

### 36.11 Performance (phase E and validation)

Complexity points (`measure <family> <n> --unlimited`, one process per point, Release, untraced timing median of up to 15 runs, the
instrumented counters measured separately), `master` (`fm-base`, `49202e0a`) against the final engine (`f38981a4`), sizes 8, 16, 32 and 64,
both runs sequential on the same idle machine. Families: `scfactneg`, `dualfactored`, `dualquot`, `p1extra`, `scneg`, `scalt`, `negmul`,
`negdiv`, `neg`, `e`, `o`, `r`, `z`, `k`, `p`, `B`, `knfpos`, `f3pair` (72 points).

- **Work:** visits, rule applications, comparer simplifications and result size are **identical on all 72 points**.
- **Allocations:** −0.1 % to +0.9 % (largest `p` n = 8, +230 bytes; `negdiv` and `negmul` +0.3 to +0.7 %: the mark of `AdditionWithNegate`
  and the tail test). The first committed tail merge allocated +2 to +12 % (the implicit exponent `1` and the keys of every product's last
  pair); the node-type prefilter of `f38981a4` removed it.
- **Time:** the points above 100 ms are within ±5 % (`dualquot` 64: 2,130 → 2,115 ms; `e` 64: 2,288 → 2,228; `k` 64: 2,190 → 2,166; `o` 64:
  3,299 → 3,389; `r` 64: 2,882 → 2,910; `z` 64: 2,260 → 2,349; `dualfactored` 64: 321 → 337; `negdiv` 64: 261 → 262). The points of a few
  milliseconds swing by ±50 % in both directions with identical work (JIT and machine noise: `scalt` and `scneg` faster, `B` 64 and
  `knfpos` 64 slower); no systematic growth.
- **`p3call` / `p3calldag` (phase AL, production budgets):** n = 32 ends with `ResourceLimit:StructuralWork` and `ResourceLimit:Nodes` on
  both engines, as in §35.7; unlimited, n = 32 exceeds the memory limit of the harness on both (known since SIGN-P3).
- **`scfactneg`:** 496 / 1,560 / 5,224 / 18,696 visits on both engines; the growth of §35.7 exists only with QC (§36.7).

No production budget was changed. Raw tables outside the repository (`E:\projets\fm\perf-table.md`, `fam-time-base`, `fam-time-d`).

### 36.12 Review of #739 (R1 to R5)

Commit `64aa1b09`. No point was a reproduced defect; each was checked, and changed where the code could be made more robust.

- **R1, identity of the L-3 mark.** The mark is no longer a pair of operand objects but **the prepared node of its own transformation**.
  On the prepared path the rule rebuilds the node itself (`CopyBinaryExpression`) and hands it to the new internal entry
  `ExpressionTransformer.TransformCoreWithPreparedNode` (`TransformCoreWithPreparedOperands` now delegates to it, unchanged
  behaviour); on the re-preparing path the transformer's thread-static probe (`ExpressionTranformer.PreparedProbe.cs`, one read in
  `PrepareBinary`, replacing the read the first version made in `PrepareExpression`) records the node `PrepareBinary` builds for the
  fresh raw difference. `FinalizeExpression` consumes the mark only for that very object: a nested treatment, a rule that rewrites the
  difference, a DAG holding the same operands in several differences or a later simplification on the same thread finalize other
  objects and keep the historical order. Marks and probes are restored in `finally` (exceptions, refusals). Tests:
  `LeadingSubtrahendMark_IsTheNodeOfItsTransformation` (shared operands, nested tied sums with their own orders, a subtraction Flatten
  refuses inside a call of the enclosing operand, a repeated simplification), `LeadingSubtrahendMark_DoesNotLeakAfterARefusal`
  (Security). The mutation "no identity check" is not observable on public inputs: canonical forms hold no subtraction the
  canonicalization finalizes while a mark is active (their `0 - t` terms are rewritten by `FlattenAdditiveChain`), so the identity is a
  guarantee by construction rather than a measured behaviour; the first version, matching operand pairs, was not observably different
  either.
- **R2, user-code guard on both paths.** The prepared path now reads `UserCodeReachable` too, when its mark is consumed (lazily, so an
  operation without such a difference walks nothing; `UserCodeReach_IsDecidedOncePerOperationChain` unchanged). Differential test
  `EnclosingUserCalls_AreThoseOfTheHistoricalEngine`: tied sums beside logging user calls, inside their arguments and beside an opaque
  value with a logging equality; the evaluation log (calls, order, arguments), the exceptions and the number of user equality calls
  during the simplification are those of the historical engine, the values agree within the S3 latitude (one case differs by one unit
  in the last place: the tie order reorders a sum).
- **R3, one power merge.** `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` and `MergeEqualBaseTail` now share
  the decomposition (`SplitPower`), the comparison (`MultiplicationBasesEqual`) and the construction (`BuildMergedPower`); the rule is
  rewritten on them with identical behaviour (same constants built in the same order, same comparison, same `double` check, same
  construction). Each caller keeps its admission: the rule an ordinary product, the tail merge the conditions of §36.4.
- **R4, NaN after the merge.** `BuildCanonicalProduct` calls `TryAbsorbMultiplicativeNaN` again after the merged factors are normalized,
  as the canonicalization of the next call did. The refusal of a merged power that folds to a non-finite constant is removed: it made
  the tail merge diverge from the next call (`(1E+300 * (1E+300 ** x)) * (y * (1E+300 ** (1 - x)))` gave an unmerged form where the
  historical fixed point is `Infinity * y`). Test `MergedPowers_FoldedAgain_FollowTheNaNPolicy`: an infinite coefficient with a power
  underflowing to zero, coefficients overflowing with a merged constant, `0` with a large power, `NaN`, `x * x ** -1`, also with the
  factors split over two operands so that the tail merge itself folds them, under six policies (default, the `NaN` modes mathematical and
  aggressive, trust, aggressive, permissive): the first call is the historical fixed point. The new absorption is defence in depth: the
  enclosing `FoldNaNOperand` absorbed the same `NaN` at the parent level, so removing it changes no public result (mutation equivalent).
- **R5, diagnostics and budgets.** The comparisons of the tail merge go through `MultiplicationBasesEqual`, attributed to
  `ComparisonOrigin.Multiplication` like those of the rule (`TailMergeComparisons_AreAttributedToTheMultiplication`: every recorded
  comparison has that origin, the merge adds two). Two parameters are compared by reference without the comparer (the comparer's own
  fast path, which records no simplification), and different node types or canonical keys stop the tail before any comparison, so the
  comparisons the diagnostics see are the ones that can merge. Keys and comparisons consume the structural budget; the factor bound is
  checked at 31, 32 (merged) and 33 (kept); a structural or transformation budget refusal during the merge is the controlled
  `ExpressionResourceLimitException` and leaves nothing behind (`TailMerge_RefusalIsControlledAndLeavesNothingBehind`). The identical
  visit and comparison counts of §36.11 are measured with the harness's instrumented runs (transformation visits, comparer
  simplifications), which count the tail merge's work; they are identical because the measured families never reach a tail merge.

Mutations of the review: origin removed and guard removed detected; identity check removed and absorption removed not observable (above).

**Point 5 of the review (Flatten multiplicative).** The conclusion of §36.5 is restated precisely: Flatten is not needed for L-3 and Q-R1
(confirmed); whether a declarative representation of direct and inverted factors would improve the multiplicative canonicalization
(`(a / b) * c` against `(a * c) / b`) is **not demonstrated either way** and stays an architectural question for a later mission, which
should examine whether such a declaration can unify the division rules and the canonical product rather than add a layer.

**Point 6 (`scfactneg`).** The next QC mission starts by determining whether the visit growth under QC causes the loss of factoring at
n = 64, follows from it, or is a second consequence of the signed-factor representation.

**Campaigns and measures on `64aa1b09`.** Against `f38981a4`: 0 first result changed on the 70,925 cases, every category identical,
free and bound; against `master` the table of §36.8 is unchanged (free 158 → 94, bound 104 → 94, 0 new, cycles 52 → 0) under the five
configurations; the reference campaign of `EqualBaseFactorMergeDisabled` still classifies all its differences `F · fixed` (11
`converge`, 7 `terminate`, 1 `effects`). Complexity (72 points, sequential, idle machine): visits and comparer simplifications identical
to `master` on every point, allocations −0.06 % to +0.69 %, points above 100 ms within ±3 % but `f3pair` n = 64 (+9.6 %, +0.3 % in the
previous run with identical work: noise).

## 37. Global multiplicative normalization (mission FLATTEN-MULT-GLOBAL)

Mission FLATTEN-MULT-GLOBAL removes the structural dependencies of the recognition of multiplicative factors: on `master`
`4c16f2ba` (PR #739) two occurrences of a parameter were merged only when the binary rule `MultiplicationOfEqualsElements` met them
as the two operands of one node, or when the tail merge of Q-R1 (§36.4) brought them to the tail of a canonical product; a power of a
product was an atomic factor; a quotient cancelled nothing. Base `master` `4c16f2ba` (tree identical to the last head `7e711ccf` of
#739, production commit `64aa1b09` included), branch `feature/expression-global-multiplicative-flatten`.

**The difference with §36.** PR #739 made the engine reach its *historical* fixed point faster (the merges of the next calls, made in
the same call, and nothing more: the first, wider variant was rejected for gen#345). This mission changes the fixed point itself, in a
delimited domain: every occurrence of a parameter is recognized whatever its association, its distance, its side of a quotient or the
integer power that encloses it, and the chain converges to a product of powers or a quotient of such products.

### 37.1 Architecture

```text
Flatten engine (ExpressionTranformer.Flatten.cs, generic, declarative)
    [Flatten(Multiply, Divide)]: extraction, inversions (a / (b / c) gives *a /b *c), budgets, provenance
    refused chain state per group (37.2), TryExtractFlattenedChain (internal, generic)

Multiplicative normalization (ExpressionSimplifier.MultiplicativeFlatten.cs)
    MultiplicativeFlattenAdmission    raw tree, before any preparation (37.3)
    FlattenMultiplicativeChain        the rule: analysis of the oriented terms
    AccumulateMultiplicativeFactor    propagation of exponents and inversions (37.5)
    MultiplicativeNormalForm          one exponent pair per parameter, two coefficients, a sign (37.4)
    BuildMultiplicativeNormalForm     one reconstruction (37.7)
    PowerOfMultiplicativeChain        the same normalization for a power outside an admitted chain

Consumers
    the additive chains (their product and quotient terms are normalized when they are prepared)
    FactorCommonFactors (GlobalFactoring.cs): integer powers of a parameter are multiplicities of their base (37.10)
```

No `ExpressionType.Power` and no `Negate` is declared in the multiplicative group: a power is analyzed by the normalization (its base
and its exponent have different roles), a negation is a sign, never an inversion. The Flatten engine receives no knowledge of
multiplications, coefficients, signs or powers; the decisions are the simplifier's.

### 37.2 Two flatten groups: the refused chain state

Until this mission the simplifier had one flatten group, so the boundary finishing of mission C3c (`FinishRefusedChain`) could mark
"inside a refused chain" with a flag. With a multiplicative group a product inside a refused sum (or a sum inside a refused product) is
the root of a chain of another group: the flag would have made it an inner node of the sum, so a sum below it would no longer be the
boundary of its own chain. The flag is now the group of the refused chain (`_refusedChainGroup`): a node of another group, like a node
of no group, is outside (`TransformOutsideRefusedChain`, which now continues to the root of that group's chain). With a single group
the state is exactly the former flag; `WithinRefusedChain` is kept for the tests that check its restoration. `FinishRefusedChain` is
called for the boundary of a refused multiplicative chain too, and returns its result unchanged (only additive roots are finished).
`TryExtractFlattenedChain` extracts the chain of a node the engine did not hand over as a root (the base of a power, the operand of a
negation) with the very extraction of the rules: the inversions are never computed by the simplifier.

### 37.3 Admission

`FlattenAdmission` dispatches the `Multiply` and `Divide` roots to `MultiplicativeFlattenAdmission` (the additive counters are not
touched). On the raw tree, before any preparation, by type tests and framework properties only, one structural visit per node:

- the root is of type `double` (the only type of `Expression.Power`; `float` and the integral types keep the levels, integer and
  `decimal` divisions are never reassociated);
- every inner node is an ordinary `double` `Multiply` or `Divide` the engine crosses (`CanFlattenThrough` and
  `IsOrdinaryBinaryArithmetic`: no custom, checked or lifted operator), an ordinary negation, or an ordinary power whose exponent is an
  integer constant of magnitude at most `2^53`;
- every leaf is a `double` parameter, a finite non-zero `double` constant (zeros, infinities and `NaN` keep the identities and the
  `NaN` policy of the levels) or an inert atomic factor (§37.20, R6);
- at most `MultiplicativeChainMaxLeaves` = 1,024 leaf occurrences, every occurrence of a shared node counted;
- every propagated exponent (the product of the exponents of the powers above a leaf) of magnitude at most `2^53`;
- ~~**global work**~~ (removed by review R1, §37.20): every admissible chain is normalized, with or without repetition, so the form of
  a product never depends on its association and `(a / b) * c` gives `(a * c) / b` (D3). The guard of user code runs only when the
  walk saw a restructuring (a repetition, a quotient, a negation, a power or an atomic factor): a product of distinct parameters is
  rebuilt as the historical canonical product.

**Known refusals.** A local cause (a leaf, an operator, an exponent) is inherited by every multiplicative node that contains it: the
walk records the multiplicative nodes of its path in the operation's table (`Session.FlattenMultiplicativeRefusals`), so each node the
levels offer afterwards is refused by one lookup. A refusal for the size records the nodes of the path proven to hold more than the
bound; a refusal for the magnitude of a propagated exponent depends on the powers above, so it records nothing. A chain without global
work no longer exists (R1). The admission of a refused chain is therefore linear in its size.

### 37.4 Intermediate representation

`MultiplicativeNormalForm` (private, mutable, one per analysis): the parameters in the order of their first occurrence, grouped by
reference (never by name: two parameters named `a` are two bases, `ReferenceEqualityComparer`), each with the sum of the exponents of
its direct occurrences and the sum of the magnitudes of its inverted ones; the product of the direct constants and the product of the
inverted constants, each raised to its exponent (`double.Pow`, as `PowerOfConstants` folds); the sign. No new `Expression` type, no
public type. A factor `a` is `a ** 1`, `1 / a ** 3` is `a` with an inverted exponent `3`. `FlattenedTerm` is used as is (its
`Operation` gives the orientation, its order the source order).

### 37.5 Propagation of exponents and inversions

`AccumulateMultiplicativeFactor` walks each term with a signed exponent (iterative, one structural visit per node, no product ever
built): a product gives its exponent to both operands; a crossed product or quotient inside a power or a negation is extracted by the
engine (`TryExtractFlattenedChain`) and each inverted term receives the opposite exponent; a power multiplies the exponent by its own
(`((a * b) ** 2) ** 3` gives `a` and `b` the exponent `6` directly, without building `(a ** 2) * (b ** 2)` or its cube); a negation
negates the chain when the exponent is odd. Every exponent and every merged sum is checked against `2^53`, so the arithmetic of the
exponents is exact integer arithmetic.

### 37.6 Domain of the transformations of powers

| Transformation | Admitted | Why |
|---|---|---|
| `(a * b) ** n`, `(a / b) ** n`, `n` integer constant, `2 <= |n| <= 2^53` | yes | an integer power of a product is the product of the powers for every real base; the differences are the rounding and the intermediate overflow or underflow of a reassociation (S3 latitude) |
| `(a ** m) ** n`, `m` and `n` integer constants, `|m * n| <= 2^53` | yes | `(a ** m) ** n = a ** (m n)` for integers and every real `a` |
| `(-a) ** n`, `n` integer | yes, the sign follows the parity | `(-a) ** 2 = a ** 2`, `(-a) ** 3 = -(a ** 3)` |
| `x ** 0` inside a chain | yes, the factor is dropped | the identity `x ** 0 = 1` the levels apply (`PowerByZeroOrOne`) |
| negative integer exponent | yes, the factor is inverted | `x ** -n = 1 / x ** n`, the rewrite of `PowerByZeroOrOne` |
| fractional exponent (`((-2) * (-8)) ** 0.5`) | **no** | `((-2) ** 0.5) * ((-8) ** 0.5)` is `NaN` where the source is `4`: a power of unknown sign is never distributed |
| symbolic exponent (`(a * b) ** x`, `(a ** m) ** n`) | **no** | the parity and the integrality are unknown; and `(a * b) ** f()` would evaluate `f` twice |
| integer exponent beyond `2^53` (`y * (y ** 1E+300)`) | **no** | `1 + 1E+300` rounds to `1E+300`: the merge of gen#345 (§36.4) would change the sign at `y = -1` |
| non-finite or zero constant | **no** | the identities and the `NaN` policy of the levels decide |

A large exact exponent costs as little as a small one: `(a * b) ** 1000000` gives `(a ** 1000000) * (b ** 1000000)` with the same
visits as the square (the exponent is a number, never a repetition of factors).

### 37.7 Reconstruction

Once, from the normal form: the numerator is the canonical product (`BuildCanonicalProduct`, the canonical order of every product of
the engine) of the direct coefficient and of the parameters of positive net exponent (`a` for `1`, `a ** n` otherwise), the
denominator the canonical product of the inverted coefficient and of the parameters of negative net exponent; the parameters of net
exponent `0` cancel (37.9); a coefficient `1` is dropped and `-1` becomes the sign, on either side; the sign is placed outside by
`BuildOrientedNegation`. The coefficient of a quotient of symbolic factors stays outside it, `c * (n / d)`, the monomial the additive
grouping and factoring read (`2 * ((x ** 2) / y)`, never `(2 * (x ** 2)) / y`, where the coefficient would hide in the dividend: the
first variant of the branch did so and lost the cancellation `q + (-2 * (x / y)) + 2 * (x / y)`). Constants never cross the bar
(`x / 3` is never `0.333... * x`); a chain without any parameter left folds to the quotient of its coefficients. **One orientation
only:** a power of a product is distributed, and no rule rebuilds a power of a product from a product of powers
(`MultiplicationOfEqualsElements` builds `(a * b) ** 2` from `(a * b) * (a * b)` in a refused chain, then transforms the power, which
`PowerOfMultiplicativeChain` distributes), so the two forms cannot cycle. The rebuilt chain holds only parameters, admitted constants
integer powers of parameters and atomic factors: the next call admits it again and gives the same form. Since the review (D3,
§37.20), every product holding an ordinary `double` quotient that a rule or a factoring builds goes through the same normal form
(`TryNormalizeProductOfQuotients`, called by `BuildCanonicalProduct`), so `x * (1 / z)` is `x / z` whoever builds it.

### 37.8 Powers outside a chain

`PowerOfMultiplicativeChain` (`[ExpressionSignature(ExpressionType.Power)]`, private, last of the power rules of the plan) applies the
same analysis and reconstruction to a power whose prepared base is a composite admissible tree and whose exponent is an integer
constant of at least `2`, so a power at the root (`(a * b) ** 2`), under a sum or in an argument is distributed without an enclosing
product. `0`, `1` and the negative exponents are rewritten first by `PowerByZeroOrOne` (a negative one into the reciprocal of the
positive power, which this rule then distributes: `(a * b) ** -2` gives `1 / ((a ** 2) * (b ** 2))`).

### 37.9 Cancellations (decision D1: accepted)

Direct and inverted occurrences of a parameter cancel: `(a * b) / (c * a)` gives `b / c`, `(a ** 3) / (a ** 2)` gives `a`, `a / a`
gives `1`. This is the composition of identities the "Symbolic-equivalence contract" (S3) already lists and the binary rules already
apply (`x ** a * x ** b = x ** (a + b)` then `x ** 0 = 1`: `x * x ** -1` gave `1` on `master`), valid for a finite non-zero `x`:
`x / x` is `NaN` for `x = 0`, `1` after the cancellation, the kind of difference of `x * 0 -> 0`. On `master` a quotient cancelled
nothing (`x / x` stayed), so this is a change of results the owner must validate. The internal switch
`MultiplicativeCancellationDisabled` keeps the two sides apart (each side still merged: `(a * b) / (a * c)`, `(a ** 3) / (a ** 2)`),
a fixed point as well; it is the alternative contract. **D1 (review of #740): accepted** as part of S3, the switch staying an internal
comparison instrument. Preconditions: an ordinary `double` chain, the cancelled occurrences being one parameter or two equivalent inert
atomic factors (§37.20, R6); a `NaN`, zero or infinite constant keeps the identities and the `NaN` policy of the levels (the chain is
not admitted); no user code is reachable.

### 37.10 Global factoring: integer powers are multiplicities

`FactorCommonFactors` indexed every factor as an atomic expression, so `a ** 2` shared nothing with `a`. An ordinary `double` power of
a parameter by an integer constant of at least `2` (`TryGetIndexedPower`) is now indexed under its base with its exponent; a candidate
keeps the smallest exponent of its holders (`MinExponent`), is factored as `a ** m` (`FactoredFactor`) and leaves `a ** (k - m)` in a
holder of exponent `k`. Two holders of one exponent give exactly the former factoring (`a ** 2` was the candidate), and the tie order of
the candidates reads the key of the factored factor, as before. Switch `PowerFactoringDisabled` (the engine before this change).

### 37.11 What the raw admission cannot see: the finishings

Two families need the prepared form, which the raw admission does not have (B3: the decision is made before any preparation, and no
operand is prepared twice):

- **The boundary of a refused chain.** `(y - 0) / y` is refused (a difference is not a leaf), and its levels give `y / y`;
  `(z * (2 + 1)) / (z * (2 + 1))` gives `(3 * z) / (3 * z)`. `FinishRefusedChain`, called once at the boundary of the refused
  multiplicative chain (never on an inner node), walks the result with the admission's walk and normalizes it
  (`FinishRefusedMultiplicativeChain`): the leaves are the levels' results, nothing is prepared again.
- **Atomic factors (B4).** In such a prepared result, and in the prepared base of a power, an inert factor of no other shape (a sum, a
  call, a power of a symbolic exponent: `IsInertAtomicFactor`, effect analysis, extension nodes never read) is an atomic factor: it keeps
  its place in the normal form, never blocks the merges around it (`((y - z) * (-2 / x)) * (1 / x)` gives
  `-2 * (((0 - z) + y) / (x ** 2))` in one call), and is never prepared again. Constants and parameters are never
  atomic (a zero, an infinity or a `NaN` keeps the levels: `x / (x / 0)` stays, the first variant of the branch took the `0` for an atomic
  factor and cancelled `x`). Since the review (R6, §37.20), two equivalent atomic factors are merged into one base with the sum of
  their exponents (`MergeAtomicFactors`): the canonical keys only preselect the pairs, the comparison of the engine decides.
- **The reciprocal of `PowerByZeroOrOne`.** `x ** -n` was rewritten into `1 / TransformCore(x ** n)`, the division not transformed; with
  the distribution of powers the positive power can become a quotient (`(x ** -2) ** -2` gave `1 / (1 / (x ** 4))`), which only the next
  call resolved. The reciprocal is now finished like the divisions of `DivisionOfDivision` (`FinishDivision`, built-in type and inert
  finite operands): `x ** 4` in one call, `(y / z) ** -2` gives `(z ** 2) / (y ** 2)`.

### 37.12 Resources

- **Admission.** One structural visit per node, every occurrence of a shared node counted up to `MultiplicativeChainMaxLeaves` = 1,024
  leaves; exponents bounded by `2^53` (checked before every multiplication or sum). Known refusals (37.3) make the admission of a refused
  chain linear: the walks, recordings and lookups of a root and of every multiplicative node below it grow by at most 2.6 when the size
  doubles (`RefusedChains_AreWalkedOnce`, a call at the bottom or at the top of a comb of 400 and 800 factors, balanced products of 1,500
  and 3,000 leaves refused for their size).
- **Inner nodes of a refused chain.** The levels of a refused chain rebuild products (canonical products, rule results), which are new
  nodes, absent from the table of refusals: walking each in full would cost the size of the chain per level. Inside a refused
  multiplicative chain an inner node is admitted up to `MultiplicativeInnerChainMaxLeaves` = 64 leaves (a size refusal under that reduced
  bound records nothing), so a small inner chain (`(-y) / (-y)`) is still normalized at its level and the cost per level is bounded.
- **DAGs.** A DAG of squared products (`s(k+1) = s(k) * s(k)`) keeps its multiplicity below the bound (`k = 8`: `(x ** 256) * (y ** 256)`)
  and is refused at the bound above it, the shared nodes proven too large recorded once; the simplification then ends with the historical
  result or the controlled refusal of the default limits (`SharedProducts_AreBounded`, `k` up to 40).
- **Exponents.** A propagated exponent is a number, never a repetition: `(a * b) ** 1000000` costs the visits of the square. Beyond `2^53`
  the chain is refused, and no exponent beyond the bound is ever built (`Exponents_AreBounded`); a tower of 3,000 squared products ends
  with a result or a controlled refusal on a 256 KiB stack (every walk is iterative).
- **State.** A budget refusal inside the admission, the analysis or a finishing leaves no refused chain state and no open operation
  (`BudgetRefusals_LeaveNothingBehind`); the normal form is a local of one analysis, the refusal table lives in the operation's session
  (`Session.FlattenMultiplicativeRefusals`, dropped by the outermost exit), so concurrent simplifications agree
  (`ConcurrentSimplifications_Agree`).
- **A pathology of the levels, removed in the domain.** A left comb `x * p0 * … * p(n-1) * x` of distinct parameters costs, level by level
  on the engine of #739, 1.2 s at 66 leaves, 4.1 s at 130 and 64 s at 258 (`Unlimited`, Release): each level canonicalizes and probes the
  whole product. The normalization treats it in 1 to 2 ms up to 1,024 leaves. Above the bound the historical cost is back: the bound is a
  guard of the normalization, the cost above it is the one of `master` (measured on `master` itself in the same terms).

### 37.13 Tests

- `ExpressionSimplifierGlobalMultiplicativeTests` (Unit, `S5-Audit`): the founding examples of the brief (§2.1 to §2.5), associations
  (combs, balanced and twelve seeded random trees of one sequence, free and bound: one form per binding), permutations, distant factors at
  sizes 1 to 128 (31/32/33 included), the distributions of the brief, negations and parity, coefficients on their side (no `0.333 * x`),
  cancellations and their switch, the numeric domain (`((-2) * (-8)) ** 0.5`, fractional and symbolic exponents, `x ** 0`, negative
  exponents, `y * (y ** 1E+300)`, `2^53` exactly, `(a * b) ** 1000000` at the cost of the square), zero and non-finite constants, atomic
  factors and their key guard, user calls never distributed nor merged with the evaluation counts of the source, parameters grouped by
  identity (two parameters named `a` are two bases, a shared DAG node counted once per path, bound parameters), other types and
  operators (`int` with integral division, `float`, `decimal`, `int?`, checked, custom operator) and the chains without global work, all
  equal to the engine of #739.
- `ExpressionSimplifierGlobalMultiplicativeResourceTests` (Security): leaf bound, linear admission of refused chains, shared products,
  exponent bounds and deep towers on a small stack, budget refusals leaving nothing behind, concurrency.
- Updated characterizations, each keeping its historical assertions under `MultiplicativeFlattenDisabled` (or `PowerFactoringDisabled`):
  the equal-base merges of §36 (`x * (x * y)` now `y * (x ** 2)`, S5A-09 resolved), the shared DAG multiplicity (`(x ** 2) * (y ** 2)`),
  the Q-R1 cases (bound and free now merged), the tail-merge resource tests (they test the merge of refused chains), the quotient chains
  `a/a + b`, gen#947, gen#459, nested#3002 (`x / (z * x)` cancels), the K test with `y / y`, the dual convention's non-admitted power (now
  `(2 * x) ** 0.5`: the square is distributed into an admitted coefficient), S5A-07 (the nested powers of products are one chain: 167
  visits against 557 for `0 + t`, the excess kept on the engine of #739), the plan and inventory snapshots (the new rule last of the power
  rules, absent from the plan of a derived simplifier), and the power factoring (`x ** 2 + x * y` now `x * (x + y)`).

### 37.14 Reference forms (phase A6, free parameters, one call)

Every row is a fixed point after one call on both engines (the `master` column is `4c16f2ba`, the branch column the final head).

| Source | `master` | Branch |
|---|---|---|
| `((a*b)*c)*(a*(b*c))` | `(a * (b * c)) ** 2` | `(a ** 2) * ((b ** 2) * (c ** 2))` |
| `a*(b*(c*(a*(b*c))))` | `a * (b * (c * (a * (b * c))))` | `(a ** 2) * ((b ** 2) * (c ** 2))` |
| `(a*(b*c))*(c*(b*a))` | `a * (b * (c * (c * (b * a))))` | `(a ** 2) * ((b ** 2) * (c ** 2))` |
| `((a*b)*c)*((d*a)*e)` | `a * (b * (c * (d * (a * e))))` | `b * (c * (d * (e * (a ** 2))))` |
| `a*(a*b)`, `(a*b)*a`, `a*(b*a)` | `a * (a * b)`, `a * (b * a)`, `a * (b * a)` | `b * (a ** 2)` (all three) |
| `x*(y*(x^2))` | `x * (y * (x ** 2))` | `y * (x ** 3)` |
| `(a*b)^2` | `(a * b) ** 2` | `(a ** 2) * (b ** 2)` |
| `(a*b)^2*(a*c)^3` | `((a * b) ** 2) * ((a * c) ** 3)` | `(b ** 2) * ((c ** 3) * (a ** 5))` |
| `((a*b)^2)^3`, `((a/b)^2)^3` | unchanged | `(a ** 6) * (b ** 6)`, `(a ** 6) / (b ** 6)` |
| `((a^2)*(b^3))^4` | unchanged | `(a ** 8) * (b ** 12)` |
| `(a/b)*c`, `(a*c)/b` | `c * (a / b)`, `(a * c) / b` | unchanged (no global work, §36.10 open) |
| `(a/b)/(c/d)`, `a/(b/c)`, `a/((b/c)/d)` | `(a * d) / (b * c)`, `(a * c) / b`, `(a * (c * d)) / b` | unchanged |
| `(a*b)/(c*a)`, `(a/b)*(b/c)` | unchanged | `b / c`, `a / c` |
| `((a*b)*(c/d))/(e*(a/b))` | `(a * (b * (c / d))) / (e * (a / b))` | `(c * (b ** 2)) / (d * e)` |
| `((a*b)^3*(a*c)^2)/(b^2)` | `(((a * c) ** 2) * ((a * b) ** 3)) / (b ** 2)` | `b * ((c ** 2) * (a ** 5))` |
| `(a/b)^3*(b^2)`, `((a*b)/c)^2*c` | unchanged | `(a ** 3) / b`, `((a ** 2) * (b ** 2)) / c` |
| `((-2)*(-8))^0.5`, `(a*b)^x`, `(a^m)^n` | `4`, unchanged, unchanged | the same (never distributed) |
| `(0-a)^2`, `(0-a)^3` | `(-a) ** 2`, `(-a) ** 3` | `a ** 2`, `-(a ** 3)` |
| `(a*b)^(0-2)` | `1 / ((a * b) ** 2)` | `1 / ((a ** 2) * (b ** 2))` |
| `(2*x)^2`, `((2*x)/(3*y))^2`, `((2*x)^2)*((3*x)^3)` | unchanged | `4 * (x ** 2)`, `4 * ((x ** 2) / (9 * (y ** 2)))`, `108 * (x ** 5)` |
| `x/3`, `(6*x)/3`, `(x/2)/3` | `x / 3`, `(6 * x) / 3`, `x / 6` | unchanged |
| `x/x`, `(a*b)/(a*b)`, `(y-0)/y` | `x / x`, `(a * b) / (a * b)`, `y / y` | `1` |
| `(x^-2)^-2` | `1 / ((1 / (x ** 2)) ** 2)` | `x ** 4` |
| `((y-z)*(-2/x))*(1/x)` | `((0 - z) + y) * ((-2 / x) * (1 / x))` | `-2 * (((0 - z) + y) / (x ** 2))` |
| `(a*(b+c))*a` | `a * (a * (b + c))` | `(b + c) * (a ** 2)` |
| `(a*b)^2+a*c` | `(a * c) + ((a * b) ** 2)` | `a * (c + (a * (b ** 2)))` |
| `(a*b)^3+(a*c)^2` | `((a * c) ** 2) + ((a * b) ** 3)` | `((a * (b ** 3)) + (c ** 2)) * (a ** 2)` |
| `(a^2)*b+a*c`, `a^3+a^2`, `x^2+x` | unfactored | `a * (c + (b * a))`, `(1 + a) * (a ** 2)`, `x * (1 + x)` |
| `(a*b)*c+(a*c)*d`, `5*w-2*(x/y)+2*(x/y)` | `a * (c * (b + d))`, `5 * w` | unchanged |
| `(a*b)/c+(a*d)/c`, `((a*b)/c)^2+(a*b)/c` | unfactored | unfactored (quotients stay atomic for the factoring, 37.17) |

### 37.15 Campaigns (before the review; the figures after it are in 37.20)

Corpus of 70,925 `converge` cases (seeds 4,000, nested 4,000, seven types), production budgets, record by record against `run-base`
(`master` `4c16f2ba`, campaigned fresh on this machine; identical to the last campaign of #739):

| Indicator | `master` `4c16f2ba` | Core (`3c3ab509`) | + finishings, atomic factors, power factoring (`be8234c7`) | Final (`3860d668`) |
|---|---:|---:|---:|---:|
| Semantic defects (`diff` `VALUE` records) | 1 | 1 (same record) | 1 (same record) | 1 (same record) |
| Cycles, free / bound | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| Not stable after one call, free | 94 | 131 | 87 | **86** |
| Not stable after one call, bound | 94 | 131 | 87 | **86** |
| New multi-pass cases (free) | — | 37 | 3 | 2 (gen#3378, gen#503: coefficients `1E+300 * 1E+300`, 37.17) |
| Removed multi-pass cases (free / bound) | — | 0 | 10 / 10 | 10 / 10 |
| First results changed (`converge`, reference campaign) | — | — | — | 2,075 of 70,925 (2,065 new fixed points, 9 the historical second call, 1 not a fixed point: gen#3411) |
| Differences of user calls (`effects`: values, exceptions, evaluation logs) | 0 | 0 | 0 | 0 (3,999 `same`, the pre-existing `VALUE` seed) |
| `effects` / `terminate` corpora, new results not fixed points | — | — | — | 8 / 1 (a cancelled `x / x` leaves `1 * s`, `t / 1` or `t ** 1` where the effect gate keeps the parent's identity rules from running; 37.17) |
| Unexpected exceptions (`error@1`) | 2 | 2 | 2 | 2 (the same) |
| Resource refusals (`terminate`) | 0 | 0 | 0 | 0 |
| `NaN` configurations (mathematical, trust, aggressive): not stable free | 94 | — | — | 86 each |
| `signs`, `comparer` (0 violation) | — | — | — | identical (the comparer only checks more hashes) |

`canon` gains independence of the association: the products of `{x, x, y}` have one form instead of three (free) and one instead of
two (bound), all `y * (x ** 2)`; `{x*y, y*z, 2}` keeps two free forms (ties of free parameters, as for every product of distinct
parameters) and merges `y`. `s3` records the new cancellation explicitly: `x / x` (`double`) is now `1`, with 16 `ieee` differences
(`x = 0`: `NaN` against `1`) and 64 `extreme` ones (`x` infinite or `NaN`), the price of the decision of 37.9.

The removed multi-pass families are the `… / 1` left by `DivisionOfDivision` around powers of calls (7), whose powers the
normalization now finishes, and three additive residues. `diff` (double): `same` 348 → 325, `extreme` 185 → 209: the cancellations and
reassociations move values only at the extreme magnitudes and at zero (S3 latitude, classified by the oracle; no oracle changed).

### 37.16 SIGN-QC and `scfactneg` (phases A7 and K)

The candidate of §35 (`exp/qc-variants`, four commits) cherry-picks without conflict on `master` and on the branch.

| `measure scfactneg n --unlimited` | n = 8 | n = 16 | n = 32 | n = 64 |
|---|---:|---:|---:|---:|
| `master`, QC off (visits) | 496 | 1,560 | 5,224 | 18,696 |
| `master`, QC on (visits) | 487 | 2,435 | 14,843 | 97,906 |
| branch, QC off (visits) | 496 | 1,560 | 5,224 | 18,696 |
| branch, QC on (visits) | 487 | 2,435 | 14,843 | 97,906 |
| result size at n = 64 (off / on) | | | | 257 / 381 (factoring lost under QC on both) |

The figures of §35.7 and §36.7 are reproduced exactly, and the branch changes none of them: `scfactneg` is an additive family
(`x0/q + -(2*x1 + 2*y1) + …`) whose products (`2 * x1`) and quotient (`x0 / q`) do no global work, so the multiplicative normalization
never runs on it. The cause established by §36.7 stands and is independent of the multiplicative representation: QC absorbs each
negated group `-(2 * (x + y))` at its own level as `-2 * (x + y)`, so every level meets two products of coefficient `-2` and factors
them through `AdditionOfEqualsElements`, rebuilding a factor sum that grows by one group per level; the growth of the visits is a
consequence of that representation (the rebuilt sums are walked and compared at each level) and the loss of factoring at n = 64 a
parallel consequence (the absorbed groups no longer form one factorable chain). QC on the branch: 3 new cases not stable after one
call (nested#233, nested#3138, nested#437: the finalization of a quotient whose coefficient QC moves to the denominator,
`(2 * (x ** 2)) / -0.5`), 0 cycle. **QC is not integrated**: its transformations stay necessary for L-11, its domain on quotients
interacts with the coefficients of the normal form, and `scfactneg` is unchanged; the next QC attempt starts from the absorption of
negated groups (absorb only where the enclosing chain is canonicalized once, or before the binary factoring). L-11 stays open; L-12 is
out of scope (no dependency).

### 37.17 Limits and decisions for the owner (updated by the review, §37.20)

- **Cancellations (37.9)** change results at `x = 0`, infinite or `NaN` (`x / x` gives `1`): accepted (D1).
- **Power factoring (37.10)** changes the canonical form of polynomials (`x ** 2 + x` gives `x * (1 + x)`, `3 * x ** 2 + 2 * x + 1` gives
  `1 + (x * (2 + (3 * x)))`): consistent with the factoring of products the engine already made (`x * y + x` gives `x * (1 + y)`), but a
  visible change. Accepted (D2).
- **The association of a product of a quotient**: decided (D3), `(a / b) * c` and `(a * c) / b` give `(a * c) / b`; a numeric
  coefficient stays outside the quotient (`2 * (x / y)`), the convention of the additive grouping.
- **Quotients in the factoring** (R7, §37.20): a common factor of numerators over one denominator is factored
  (`(a * b) / c + (a * d) / c` gives `(a * (b + d)) / c`). Still not factored: `((a * b) / c) ** 2 + (a * b) / c` (the inverted
  multiplicities are not read as powers of one quotient), and `a / c + b / c`, which keeps the linear quotient family (§15).
- **Symbolic and fractional exponents** are never merged by the normalization (they keep the adjacent merge of
  `MultiplicationOfEqualsElements`): `(a ** x) * b * (a ** x)` keeps its two powers.
- **Atomic factors**: merged when equivalent (R6, §37.20): `(x + c) * y * (c + x)` gives `y * ((x + c) ** 2)`.
- **Extreme constants** (R3, §37.20): an infinite coefficient no longer declines; only a `NaN` or zero coefficient does. gen#503 takes
  one call.
- **The pathology of long products without global work** (37.12): removed by R1 (§37.20).
- **The leaf bound** (1,024) and the inner bound (64) are guards, not measured optima.


### 37.18 Mutations (brief §16.8)

Each mutation applied alone to the final head, the targeted Unit classes (`ExpressionSimplifierGlobalMultiplicativeTests`,
`ExpressionSimplifierFlattenMultiplicativeTests`, `ExpressionSimplifierGlobalFactoringTests`, `ExpressionSimplifierDeepAuditTests`) and
the Security class of the mission run against it (`E:\projets\gm\mutations.ps1`, outside the repository).

| Mutation | Detected by |
|---|---|
| no global merge (every occurrence a base of its own) | Unit 15, Security 2 |
| no distribution (the power rule never applies) | Unit 6 |
| exponent not propagated through a power | Unit 15 |
| nested exponents added instead of multiplied | Unit 14 |
| quotient inside a power not inverted | Unit 4 |
| inversion of the root terms forgotten | Unit 8 |
| bases merged by name | Unit 1 (`Parameters_AreGroupedByIdentity`) |
| DAG multiplicity lost (each node analyzed once) | Unit 22, Security 3 |
| non-inert atomic factor accepted | Unit 1 |
| refusal bypassed (chains without global work admitted) | Unit 4, Security 2 |
| power factoring residue keeps the full power | Unit 5 |
| no cancellation of inverted occurrences | Unit 6 |
| fractional exponent admitted | Unit 1 (added after the first run: `a * a * b ** 0.5`) |
| budget not charged by the admission walk | Security 1 (added after the first run: `AdmissionWalk_ChargesTheBudget`) |
| zero constant admitted as a leaf | not observable: a zero coefficient makes the normalization decline (`BuildMultiplicativeNormalForm`), the guard by construction |
| merged exponent bound removed | not observable on the tested shapes: beyond `2^53` the historical tail merge rounds the same sum (`y ** a * y ** a`), so the result is the historical one; the bound keeps the normal form exact, it does not change a result the levels give |

Not mutated: the double inversions (computed by the engine and covered by its own tests, `ExpressionTransformerFlattenTests`), the
merge "at the tail only" (it is the engine of #739, kept under `MultiplicativeFlattenDisabled` and pinned by
`EqualBases_GiveTheHistoricalFixedPointInOneCall`), the user-code guard (no user code is reachable from an admitted leaf).

### 37.19 Performance

Complexity points (`measure <family> <n> --unlimited`, one process per point), `master` against the final head, families
`scfactneg`, `dualfactored`, `dualquot`, `p3call`, `p1extra`, `scneg`, `negmul`, `negdiv`, `neg`, `e`, `o`, `k`, `p`, `B`, `knfpos`,
`f3pair`, sizes 8 to 64: **visits and result sizes identical on all 62 points** (`p3call` n = 32 exceeds the memory limit of the harness
on both, as since SIGN-P3). These families hold no multiplicative chain with global work; their cost is the cost of the admission
walks and of the refusal lookups, below the noise of the timings (the branch's points were measured while other campaigns ran, so the
timings are not reported as a comparison). The gains are on the multiplicative families themselves (37.12: the comb with repeated ends,
64 s → 2 ms at 258 factors; S5A-07's nested powers, 557 → 167 visits). No production budget was changed.

### 37.20 Review of #740: decisions and corrections

**Decisions.** D1 (cancellations, 37.9), D2 (power factoring, 37.10) and D3 (`(a / b) * c` gives `(a * c) / b`) are accepted; the
distribution of integer powers is kept; SIGN-QC is not integrated. The switches stay internal comparison instruments.

**Corrections.**

- **R1, admission without global work.** The global-work condition of 37.3 is removed: every admissible chain is normalized, so the form
  of a product no longer depends on its association. The user-code guard is read only when the walk saw a restructuring (a repetition,
  a quotient, a negation, a power, an atomic factor). The 66 s pathology of 37.12 disappears for admissible chains.
- **R2, user code.** `UserCodeReachable` is read by the admission, the boundary finishing (`FinishRefusedMultiplicativeChain`), the power
  rule (`PowerOfMultiplicativeChain`), the normal form of rebuilt products (`TryNormalizeProductOfQuotients`) and the indexed powers and
  quotients of the factoring (`TryGetIndexedPower`, `IsMultiplicityBase`). `UserCodeReach_KeepsTheHistoricalFormsOnEveryPath` checks
  each path against the engine with every switch off.
- **R3, extreme coefficients.** Only a `NaN` or zero coefficient declines the normal form; an infinite one is kept. gen#3378 and
  gen#503 are fixed points after one call.
- **R4, units.** The audited identities `1 * s`, `s / 1`, `s ** 1` run outside the effect gate when `s` may throw or read state but is
  not observable (`IsUnitIdentityNode`); the boundary of a refused chain drops such a unit at its root. An operand that may run code of
  its own keeps its unit under the default (`F(x) * 1` stays, SimplificationPolicies.md §8.3, entry C-08).
- **R5, multiplicities.** The global factoring counts the multiplicity of a base across the factors of a term: `(a * b * a) + a ** 2`
  gives `(1 + b) * (a ** 2)`, `(a ** 2 * b * a ** 3) + a ** 4` gives `(1 + (b * a)) * (a ** 4)`.
- **R6, atomic factors.** Equivalent inert atomic factors are merged (`MergeAtomicFactors`: a parameter fast path, then canonical keys
  as a preselection and the comparison of the engine as the proof): `(x + c) * y * (c + x)` gives `y * ((x + c) ** 2)`,
  `(Sin(x) * y) / Sin(x)` gives `y`. A raw call stays a refusal of the raw admission (its signature rules read it); it is atomic in
  prepared forms only.
- **R7, quotients in the factoring.** A quotient whose operands are factorable products is read through the multiplicative
  representation (`ExpandQuotientFactors`): `(a * b) / c + (a * d) / c` gives `(a * (b + d)) / c`, `x * (c / d) + y * (c / d)` gives
  `(c * (x + y)) / d`. A quotient of two parameters keeps the linear and grouped families (`a / c + b / c` is unchanged), and a
  constant divisor keeps its quotient whole. Switch `QuotientFactoringDisabled`.
- **D3 everywhere.** `BuildCanonicalProduct` gives a product holding an ordinary `double` quotient the normal form
  (`TryNormalizeProductOfQuotients`), whoever builds it; a numeric coefficient stays outside the quotient (`2 * (x / y)`).
- **Found by the campaigns.** An atomic factor prepared into a zero, an infinity or a `NaN` (`x * (0 + 0)`) is handed to the binary
  rules in the same call (155 cases had `0 * x` after one call); the capacity of the monomial list after a factoring counts the holders,
  not the collected residues (an `ArgumentOutOfRangeException` on nested K extractions).
- **§5, IEEE.** `Distribution_DivergesFromIeeeAtTheExtremes` pins the divergence of the distribution at the extremes, within S3:
  `(a * b) ** 2` with `a = 1e200`, `b = 1e-200` is `1` on the source and `NaN` after distribution (`∞ * 0`); `(a / b) ** 2` with
  `a = b = 1e200` is `1` and `NaN` (`∞ / ∞`).

**Campaigns** (70,925 `converge` cases, same corpus and machine as 37.15):

| Indicator | `master` `4c16f2ba` | #740 before the review | After the review |
|---|---:|---:|---:|
| Not stable after one call, free / bound | 94 / 94 | 86 / 86 | **60 / 60** |
| Cycles | 0 | 0 | 0 |
| `NaN` configurations and permissive policy: not stable | 94 | 86 | 60 each |
| Unexpected exceptions (`error@1`) | 2 | 2 | 2 (the same) |
| `effects` (user calls: values, exceptions, logs) | 3,999 `same` | 3,999 `same` | 3,999 `same` (the pre-existing `VALUE` seed) |
| `comparer` violations | 0 | 0 | 0 |
| `diff` (double): `same` / `extreme` | 348 / 185 | 319 / 215 | 302 / 231 |
| First results changed (reference campaign, `converge`) | — | 2,075 | 7,134 (7,073 new fixed points, 33 the historical second call, 28 not fixed points) |

The 60 residues: 19 are the `(±∞ * a) / 1` of `DivisionOfDivision` below the root of a chain (21 on `master`), 17 the additive and power residues
(`AdditionOfEqualsElements`, `MultiplicationOfEqualsElements`) that `master` already had, and 24 new ones, mostly additive coefficients the K finishing leaves
unordered around a call (`2 * ((1 + Sin(2 * x)) + y)`, the same with the normalization switched off) and quotients rebuilt by the levels
of a refused chain (`2 * (1 / (x ** 2))`).

**Complexity points** (`measure --unlimited`, the families of 37.19): every comparable point keeps its result and needs as many or
fewer visits (`dualquot` 64: 260,343 → 85,603; `e` 64: 181,064 → 97,734; `negmul` and `negdiv`: one rule application for the whole
chain). `p3call` 32 still exceeds the memory of the harness, and `p3calldag` 32 does not end (`p3calldag` 16: 322,503 visits, identical
with the normalization switched off): both as on `master`.

**Limit L-15.** A refused chain whose refusal is only at its top (a raw call times a long product) keeps its product as an inner node,
refused above the inner bound (37.12), and the levels walk the products they rebuild again: quadratic walks, 259,122 visits and 0.5 s at
400 factors (the levels of `master` took 64 s at 258). `RefusedChains_AreWalkedOnce` pins that order.

**Not rerun.** The mutation campaign of 37.18 replaces texts of the code before the review; it was not updated.

## 38. Sub-flatten cache and consolidation of #740 (mission FLATTEN-SUBCACHE)

Branch `feature/expression-global-multiplicative-flatten`, from `208c9c5d` (review of #740) and `ec280a3b` (a missing XML `<param>`
that failed the source gates). Base `master` `4c16f2ba`.

### 38.1 Audit (phase A)

- **Plan.** The flatten groups are built by `BuildFlattenGroups` (one group per declared couple, its unary operators and rules); the
  operator index (`BuildFlattenOperatorIndex`) and `FlattenGroupOf`/`CrossingOperator` decide crossings from the declarations alone and
  `CanFlattenThrough`, a function of the node and of the transformer type (so of its plan). A dependency between groups needs the groups
  first: the sub-flatten declarations are resolved after the groups are built.
- **Extractions.** Three callers of `FlattenedChain.Extract`: `TransformChainRoot` (without provenance; the last rule received the
  engine's own array), `TryExtractFlattenedChain` (the internal extraction the multiplicative analysis reads) and
  `RebuildFlattenedChainCore` (with provenance). All three now go through `GetOrExtractFlattenedChain`.
- **Scopes.** `Session.Enter`/`Exit` already detach and restore the per-operation state of the simplifier (metadata table, admitted
  roots); internal joins share it. The sub-flatten cache follows the same lifetime.
- **Redundant work of the factoring.** `FindBestCandidate` called, for every factor that is a multiplicity of a base, `HoldsBaseBefore`
  (the factors before it) and `MultiplicityOf` (all the factors), at every round: quadratic in the factors of a term and repeated per
  round (`gffactors` 128: 98,051 factor visits for 3 terms). `MergeAtomicFactors` compared every pair of canonical keys, and the keys do
  not tell free parameters apart: every pair of `Sin(xi)` was compared structurally (`atomdistinct` 64: 679,056 comparisons).
- **Reference.** The counters (`MonomialAnalyses`, `MultiplicityQueries`/`Visits`, `QuotientExpansions`, `AtomicKeyComparisons`,
  `AtomicStructuralComparisons`; engine: `FlattenCacheStatistics`) and the families `gf*`, `atom*`, `topcall` were added first and
  measured on `208c9c5d` (run `sub-ref`).

### 38.2 `CacheSubFlatten` (phases B to F)

See `FlattenArchitecture.md`, "Sub-flatten cache". The built-in simplifier declares
`[CacheSubFlatten(ExpressionType.Multiply)]` on `FlattenAdditiveChain`: the multiplicative extractions met while a sum is treated (its
rule, or the levels of a refused sum) are kept by node identity and reused; a reuse costs one visit per term read. Transparency: with
and without the cache (`S5_SWITCHES=SubFlattenCacheDisabled`), the 70,975 cases of the convergence corpus give the same first result and
category (0 difference), and the campaigns the same figures.

### 38.3 Multiplicative analyses reused by the factoring (phases G and H, R9)

- **One analysis per term.** `FactoringAnalysis`: the family, coefficient and factors (`AdditiveTermAnalysis.Decompose`, then the
  quotient expansion of R7), the key of each factor and the multiplicity of each base, built in one pass; `FindBestCandidate`, `Holds`
  and `Residue` read it, so no factor list is walked per base or per round (`HoldsBaseBefore`, `MultiplicityOf` removed). The arrays are
  allocated only when a factor needs them.
- **Retention.** Inside a sub-flatten scope of the multiplicative group, the analysis is published as an annotation of the term node,
  stamped with the simplifier, the type, the switches and the user-code reach, and reused for the same node under the same stamp only.
  **Decision (to validate):** the analysis is computed on the node the factoring receives, prepared or rebuilt, by the same
  decomposition (one source of truth), rather than translated from `MultiplicativeNormalForm` when the multiplicative rule rebuilds a
  product: the translation would duplicate the decomposition (two representations of the same factors) for terms that the factoring
  receives as new nodes anyway. Measured: every term the factoring analyses within a scope is a new node (the reuse counter stays at 0
  on the families of §38.8); the gain of the phase is the single pass, the retention costs one dictionary entry per term, bounded.
- **Inverse factors.** The quotient expansion still builds one marker `1 / d` per divisor (the candidates compare factors); it is now
  built once per analysis, never per round or per candidate.

### 38.4 Atomic factors (R8)

`MergeAtomicFactors` groups the atomic factors before any comparison: first by the set of parameters they hold (an order-independent
signature by identity; a factor whose signature cannot be read is compatible with all), then, inside a class of two or more, by sorting
their canonical keys (`n log n`); only runs of equal keys are compared by the rule's comparison, which alone decides. A merged factor
joins the first occurrence of its class and the list is compacted once, in source order. `atomdistinct` 64: 0 key and 0 structural
comparison (679,056 before), structural visits −42 %.

### 38.5 Partial results and late refusals (R10, R11)

- **R10.** The result of `MergeAtomicFactors` is read: a partial merge (an exponent beyond the bound, user code reachable) declines the
  chain before any preparation; once an atomic factor was prepared, the analysis is used as it is (the unmerged pair stays apart),
  never declined into a second preparation.
- **R11.** A coefficient that vanishes or becomes `NaN` (`(a + b) * (1E-300 * 1E-300)`), or an atomic factor prepared into a special
  constant (`(a - a) * (b + c)`), is finished from the prepared parts: the special constants fold into one coefficient `c`, the rest is
  rebuilt with the coefficient `1`, and the binary rules run on `c * rest` without preparing its operands again
  (`TransformCoreWithPreparedNode`). Before any preparation such a chain is declined. Seven variants are fixed points after one call.

### 38.6 User-code contract (R12)

Two constants folded into one coefficient count as a regrouping for the guard of the admission (`((a * 2) * 3) * 4`, extreme or not):
in an operation that may reach user code the historical form is kept. A consultation of the cache never replaces a check: the effect,
user-code and budget checks run on every node, and a nested or re-entrant operation never sees its caller's cache.

### 38.7 Convergence (phase L)

The cases not stable after one call new against `master` after the review of #740 are 11 (the "24" of the previous report counted
families, not cases). Classification (comparison with `master`, `517a4926`, `208c9c5d`, the new engine with and without the cache):

| Case | Cause | Status |
|---|---|---|
| nested#2638, nested#3683 | a constant times a quotient built by a binary factoring (`2 * (1 / (x ** 2))`): the D3 normal form was not applied to that construction | fixed: `BuildFactoredProduct` |
| nested#1755 | a negated quotient factor (`-(1 / y)`) not recognized as a quotient of the normal form | fixed |
| nested#2498 | the reciprocal of a distributed power (`1 / (0.25 * (y² / z²))`), finished by the binary rules only | fixed: `FinishDivision` applies the normal form |
| gen#1554, nested#2106 | an atomic power `p ** e` (symbolic or beyond `2^53`) next to its parameter base: R1 admitted the chain, the binary merge of the next call was lost | fixed: `MergeParameterPowers`, the binary rule's merge from prepared operands |
| nested#3519 | a subtracted factored coefficient holding a power and a quotient, canonicalized as monomials only | fixed: the K coefficient is factored when it holds an indexed power or an expandable quotient |
| gen#3666, gen#402 | the K finishing of a coefficient around a quotient or a call (`(1 + z + x*z) / z`, `(1.5 + 2x) + Cos(0.5)`) | open (L-17) |
| nested#2586, nested#2763 | `1 / (q / ∞)`: the finishing of a division with a non-finite constant is left to the `NaN` policy of the next call | open (L-17), by design |

Every introduced regression that the existing contracts allow is fixed; no general fixed-point loop, no limit raised, no policy widened.

### 38.8 Performances (phase 19)

Profiles (`profile <family> <n>`, unlimited budgets, one process per point, hard limit 180 s): `208c9c5d` (`ref`), the final engine
without the cache (`off`) and with it (`on`). The results are identical on every comparable point; the timings were taken while other
campaigns ran and are not compared, only the visits and allocations.

| Family, n | Structural visits ref / off / on | MB ref / off / on | Other counters |
|---|---:|---:|---|
| `gffactors` 128 | 110,646 / 14,127 / 14,129 | 6.8 / 0.7 / 0.7 | multiplicity visits 98,051 → 514 |
| `gfcommon` 128 | 16,595 / 15,579 / 15,706 | 1.0 / 1.0 / 1.1 | multiplicity visits 2,159 → 637 |
| `gfpow` 128 | 1,869,015 / 1,844,571 / 1,844,951 | 79.8 / 87.4 / 85.7 | physical extractions 8,379 → 505 (7,874 reused) |
| `atomdistinct` 64 | 11,208,145 / 6,541,743 / 6,541,743 | 239.8 / 212.0 / 212.0 | atomic comparisons 679,056 → 0 |
| `dualquot` 32 | 463,196 / 463,196 / 458,856 | 71.3 / 71.5 / 70.2 | physical extractions 5,492 → 561 |
| `f3pair` 128 | 6,633,800 / 6,633,800 / 6,634,053 | 464.7 / 532.0 / 459.6 | extractions 12,287 → 8,318 |
| `scfactneg` 128 | 2,239,213 / 2,239,213 / 2,239,976 | 71.5 / 71.7 / 71.7 | identical results |
| `scneg` 128 | 387,613 / 387,613 / 395,996 | 45.4 / 45.7 / 46.4 | the cache costs +2.2 % (lookups without reuse) |
| `topcall` 400 (first call, default limits) | — | — | 3 ms (L-15 fixed) |

The cache charges one structural visit per lookup and per term reused: where products are rarely extracted twice (`scneg`, `scalt`) it
costs about 2 % of the visits; where they are (`dualquot`, `gfpow`, `f3pair`) it removes most physical extractions. The analyses of R9
cost memory on the power families (`gfpow` +7 %, their tables), and save it where terms have many factors (`gffactors` −90 %).
`scfactneg` (SIGN-QC, M4): unchanged.

### 38.9 Limits L-15 to L-18 (phase M)

- **L-15 fixed.** A raw operand that the refused root's admission walk proved admissible (its whole subtree walked without a refusal
  before the walk met the cause elsewhere) keeps the full bound inside the refused chain and is normalized at once
  (`Session.FlattenMultiplicativeAdmissible`): a raw call times a long product is linear (3 ms at 400 factors). The cache plays no part
  in it (no additive consumer).
- **L-16 (master).** A raw call at the bottom of a right-associated product (`x1 * (x2 * (… * ((x0 ** 2) * Sin(z))))`, the second call
  of `topcall`, `atomequal`) is treated level by level in exponential time, `2^n` transformation visits, on `master` as well (2, 8, 44,
  146 ms at n = 8 to 14 with the normalization off); the admission adds about a factor 7. A mission of its own.
- **L-17.** The four open cases of §38.7.
- **L-18 (`p3calldag`).** Its arguments are DAGs of `2^k` logical nodes; under the default limits n ≥ 16 is refused at once by the
  node limit, under `Unlimited` the engine follows every occurrence (by design) and n = 32 does not end, with or without the
  normalization.

### 38.10 Tests and mutations

- **Infrastructure** (`ExpressionTransformerSubFlattenCacheTests`): invalid declarations, inheritance, activation and laziness, the
  declared group only, reuse, immutability against rules corrupting their array, provenance upgrade, DAG occurrences, charged reuse and
  bounds, isolation (another plan, the same plan in a nested operation), exceptions, concurrency, reciprocal declarations and nested
  activations.
- **Simplifier** (`ExpressionSimplifierSubFlattenCacheTests`): transparency on the cases of the brief (free, bound, five policies), the
  founding examples, one multiplicity table per analysis, R8 grouping, R10/R11 special coefficients, R12 regroupings, the seven former
  multi-pass cases.
- **Historical tests (20.2).** The 28 tests run under `HistoricalMultiplicativeScope` keep their assertions on the engine of #739;
  default-engine counterparts were added for the contracts that still hold (tracing events and exports, bounded collector, linear work of
  grouped quotient chains, comparer work of the tail-sorted chain); the others are result conventions covered on the default engine by
  §37 and §38 tests.
- **Mutations** (`E:/projets/gm/mutations2.ps1`, targeted Unit and Security classes): 29 mutants. Detected: M1, M3 to M7, M9, M11 to M14,
  M17 to M20, M22, M24, C2, C5 to C8, and C1, C3, C4 after the tests were strengthened. Not detected, with the reason found: M16 (the
  exponent bound of a merge: no test merges two exponents whose sum exceeds `2^53` through the parameter path), M21 (multiplicities
  accumulated across factors: the normalization merges the occurrences of a base before the factoring reads them, so a term with two
  factors of one base rarely reaches it), M23 (a partial merge declined before preparation: once the user-code guard runs at admission,
  only an exponent overflow of two atomic factors reaches it), C9 (an analysis reused under another stamp: no analysis is reused on the
  inputs measured, §38.3). They are not proven equivalent; they are left as limits of the test suite.

### 38.11 Campaigns

| Indicator | `master` `4c16f2ba` | `208c9c5d` | Final, without cache | Final |
|---|---:|---:|---:|---:|
| Not stable after one call, free / bound | 94 / 94 | 60 / 60 | 53 / 53 | **53 / 53** |
| New multi-pass cases against `master` | — | 11 | 4 | 4 (L-17) |
| Cycles | 0 | 0 | 0 | 0 |
| `NaN` configurations, permissive policy | 94 | 60 | — | 53 each |
| `effects`: `same` / `VALUE` | 3,999 / 1 | 3,999 / 1 | 3,999 / 1 | 3,999 / 1 |
| `comparer` violations | 0 | 0 | 0 | 0 |
| `terminate` | 66,270 normal | 66,270 normal | — | 66,270 normal |
| Reference (normalization off): first results changed, not fixed points | — | 7,134, 28 | — | 7,178, 23 |

## 39. Finalization of #740 (mission FLATTEN-SUBCACHE-FINAL)

From `6e0bf500`. The decisions of the owner: keep `CacheSubFlattenAttribute`, the generic extraction cache, the global normalization,
the distribution, the cancellations, the one-pass analysis (R9) and the atomic grouping (R8); remove what has no consumer; fix or justify
R13, R14, M16, M21, M23 and the four multi-pass cases; characterize L-16.

### 39.1 What is kept and what is removed

| Component | Status |
|---|---|
| Generic Flatten extraction cache (`[CacheSubFlatten]`, scopes, bounds, copies, provenance, budgets) | **kept** |
| One-pass analysis of a factored term (`FactoringAnalysis`: factors, keys, base multiplicities) | **kept**, held by its monomial only |
| Memo of the analyses by node identity (`TryReuseFactoringAnalysis`, `PublishFactoringAnalysis`, `FactoringAnalysisContext`, `Stamp`) | **removed**: 0 reuse measured (§38.3) |
| Opaque annotations of the engine (table, accessors, bound of 4,096, counters) | **removed**: no consumer left |
| `IsSubFlattenRetained`, explicit activation `EnterSubFlattenScope(ExpressionType)` | **removed**: no production consumer (the tests probe the retention by extracting a fresh chain twice) |

Measured on `gffactors`, `gfpow`, `dualquot`, `dualfactored`, `scfactneg`, `scneg`, `scalt` (16, 64, 128): identical results, structural
visits, extractions and reuses; memory equal or lower (`gfpow` 64: 22.1 → 21.5 MB, 128: 85.7 → 84.6 MB). The gains of R8, R9, L-15 and of
the extraction cache are unchanged.

### 39.2 Multiplicities beyond `2^53` (R13, M16, M21)

**Defect confirmed.** The normalization keeps powers of one base apart when their sum passes `2^53` (`x ** 2^53 * x`). The global factoring
summed them into an exact multiplicity (`2^53 + 1`) and rebuilt the factored power through a `double`, which rounded it:
`x ** 2^53 * x * a + x ** 2^53 * x * b` gave `(a + b) * x ** 2^53`, one `x` lost (a sign error at `x = -1`).

**Strategy.** Bound the multiplicity factored out by `2^53` (the largest exponent a power rebuilds exactly); the residue keeps the rest,
removed factor by factor, each at most `2^53`. The same sum gives `x * ((a + b) * x ** 2^53)`. `PowerOfParameter` refuses any exponent
outside `[1, 2^53]` (never reached: every caller bounds what it rebuilds). Exponents are never summed through a `double`.

**Tests.** Sums `2^53 - 1`, `2^53`, `2^53 + 1`, `2^53 + 2`, `2^54`, `2^54 - 1`, `2^53 + 3`, several associations and orientations, built from
exponents each representable: the exact total exponent of each result (summed as an integer), the parity at `x = -1`, fixed points. The
factoring of multiplicities beyond `2^53`, with the residue of a partial extraction. M16 (the merge bound removed) and M21 (multiplicities
not accumulated) are detected.

### 39.3 Late refusals (R14, M23)

**Defect confirmed.** `(1E-300 * (a + b)) / (1E+300 * (a + b))`: the factors cancel, the quotient of the admissible coefficients underflows
to `0`; the normal form returned `null` and the chain was declined after `a + b` was prepared, prepared again by the levels (8 treatments of
the sum instead of 4) and left unsimplified.

**Invariant.** Only `FlattenMultiplicativeChain` prepares (it analyses the raw chain); the finishings of prepared forms
(`FinishRefusedMultiplicativeChain`, `TryNormalizeProductOfQuotients`, `TryNormalizeMultiplicativeTree`, `BuildFactorProduct`,
`PowerOfMultiplicativeChain`) prepare nothing and return their input when they decline. In the rule, every late refusal goes through one
fallback: a special atomic constant, a special coefficient, or a special quotient of the coefficients once the factors cancel: declined
before any preparation, finished from the prepared parts after one (`FinishSpecialProduct`, the binary rules and the `NaN` policy deciding).
Nine variants (`1E+300 / 1E-300`, `∞ / ∞`, commuted, two atomic factors, negated, powers, nested quotient, partial cancellation), three
`NaN` policies: no decline, fixed points, the values of the source.

**M23.** An atomic factor enters the form only once prepared (a raw atomic factor is prepared then added; a prepared subtree only follows a
preparation), and a partial merge needs two atomic factors: the refusal of a partial merge before any preparation could not be reached. It
is removed and the invariant asserted; the mutant has no object.

### 39.4 The four multi-pass cases (L-17)

| Case | Source | `master` | `6e0bf500` (first call) | Final |
|---|---|---|---|---|
| nested#2586 | `((-1 / -1) / (1E+300 / z)) ** -2` | `1 / ((z / 1E+300) ** 2)` | `1 / ((z ** 2) / Infinity)` | `Infinity / (z ** 2)`, one call |
| nested#2763 | `((1E+300 / -1) / (y / 1)) ** -2` | `1 / ((-1E+300 / y) ** 2)` | `1 / (Infinity / (y ** 2))` | `(y ** 2) / Infinity`, one call |
| gen#402 | `(((x - (-2 - (x - 0.5))) * -1) * (-(-z))) - (Cos(0.5) * (-(-z)))` | `z * (-1.5 + ((-2 * x) + (0 - Cos(0.5))))` | `-(z * ((1.5 + (2 * x)) + Cos(0.5)))` | `-(z * (1.5 + ((2 * x) + Cos(0.5))))`, one call |
| gen#3666 | `(((-x) * z) + (((-x) * z) + (2 * (-1 - z)))) / (-z)` | `(2 * (1 + (z * (1 + x)))) / z` | `2 * ((1 + (z + (x * z))) / z)` | **open**, two calls |

- **nested#2586, nested#2763.** The power of the chain is distributed, its coefficient overflows (`1E+300²`), and the reciprocal built by
  `PowerByZeroOrOne` holds a non-finite constant that the finishing of a division leaves to the next call. A negative integer power of an
  admissible chain is now its normal form at once, the form the next call's chain gives; no `x / ∞` identity is applied.
- **gen#402.** The coefficient `(1.5 + 2 * x) + Cos(0.5)` built by a binary factoring was refused by the K finishing because it holds a
  call. A coefficient whose only non-atomic terms are inert calls of constant arguments is now ordered and its monomials merged; no common
  factor is searched, so the probes the K refusal of calls protects (diff#3627) never run.
- **gen#3666 (open, justified).** The subtracted coefficient `(-1 - z) - x * z` is canonicalized as monomials; the next call's global
  factoring factors `z`. Factoring such coefficients was tried: the campaign showed that, at the inner levels of other chains, it builds
  terms holding a sum (`3 * (1 + x1 + x2)` in family `p3grow`) that the K finishing of the outer levels refuses by contract (a term holding a
  sum, diff#3627), a new two-call case. The alternatives (widening K to terms holding sums, or a symbolic-candidate-only factoring of
  coefficients) change that contract or add a factoring mode; withdrawn.

### 39.5 L-16

On a right-associated product with a raw call at the bottom (`x1 * (x2 * (… * ((x0 ** 2) * Sin(z))))`), the transformation visits are those
of `master` (16,400 at n = 12: the historical exponential). The structural visits are 2.68 times those of the engine with the normalization
switched off, at n = 10 and n = 12 alike: a constant factor. It is the admission of each node the levels rebuild (half refused by a walk of
a few nodes, half by a known refusal) and the boundary finishing of each of the `2^(n-1)` refused boundaries: every finished input is a
distinct node and every finishing rewrites it, so no repeated work can be removed without the mission of its own on the historical
exponential. The "factor 7" of §38.9 was a timing taken under load; the left-associated product of the same calls costs 2.2 to 2.3 times the
structural visits and stays polynomial. L-18 (`p3calldag` under unlimited budgets) is unchanged and confirmed by design; the default
limits refuse it at once.

### 39.6 Mutations

33 mutants (`mutations3.ps1`), **all detected**: the 24 still applicable of §38.10 (M16 and M21 now detected), C1 to C8, and seven new
ones: F1 (a multiplicity not bounded and converted inexactly), F2 (a late refusal declined after preparation), F3 (special constants not
folded), F4 (a special product not finished by the rules), F6 (constant calls refused in K), F7 (a negative power not normalized at once).
Without object: M23 (its branch is removed), C9 (the memo it covered is removed), F5 (the gen#3666 factoring is withdrawn).

### 39.7 Campaigns

The corpus holds 70,980 cases: the 70,925 of `master` and 55 cases of the audit families of §38 (all stable at once in both engines),
so the counts below compare the same set.

| Indicator | `master` | `6e0bf500` | Final |
|---|---:|---:|---:|
| Not stable after one call, free / bound | 94 / 94 | 53 / 53 | **50 / 50** |
| New multi-pass cases against `master` | — | 4 | 1 (gen#3666, §39.4) |
| Cycles, free / bound | 0 / 0 | 0 / 0 | 0 / 0 |
| `NaN` configurations, permissive policy: not stable | 94 | 53 | 50 each |
| `effects`: `same` / `VALUE` | 3,999 / 1 | 3,999 / 1 | 3,999 / 1 |
| `comparer` violations / `terminate` | 0 / 66,270 normal | 0 / 66,270 normal | 0 / 66,270 normal |
| Cache on against off (first results, categories) | — | 0 difference | 0 difference |

Tests: Unit 15,527, Security 568, Functional 383, Debug build: all pass.

### 39.8 Bounded admission of coefficients holding constant calls (R16, mission FLATTEN-SUBCACHE-FINAL-R16)

From `cc55c337`. Scope: the admission introduced for gen#402 (§39.4) only; the K contract, gen#3666 and L-16 are unchanged.

**Defect confirmed.** `HasFewTermsWithConstantCalls` ran when the K walk (`HasFewCoefficientTerms`) refused a coefficient of added
terms, and collected every additive term of both coefficients into a list (`CollectAdditiveTerms`) before checking the bound of
`FinishedCoefficientTerms` (16). On `x * (p0 + … + p(n-1) + Cos(0.5)) + x * Cos(0.5)` it put `n + 2` terms in a list to refuse it,
whatever the shape (left, right, balanced): 18 terms at `n = 16`, 402 at `n = 400`. The walk counted the stack only, no structural
work.

**Audit.**
- The coefficient admission is reached only under the `added` guard of `CanonicalizeFactoredCoefficient`: no subtraction, no negation
  and fewer than two constants along the additive spine. That guard (`HasAdditiveNegation`, on `master` as well) walks the whole spine of
  both coefficients (`2n` nodes above), uncharged: a historical linear walk, outside the scope of this mission, recorded as L-19.
- Both admissions take the same terms (the leaves under ordinary additions); under the guard every term is added. The K walk already
  stops at the bound, at the first refused term and at `CoefficientWalkNodes` (32) visits, on an inline stack, without allocating: the
  constant-call admission differs only by its admitted leaves.
- A shared DAG does not reach the admission widened through the public engine: its identical operands are merged by the preparation
  (`s + s` gives `2 * s`) and a deep one is refused by the node limit of the default budgets (from depth 20 in the tests).

**Strategy: one walk, two policies.** The K walk takes a parameter `admitsConstantCalls`; a leaf that is not an atomic term is admitted
under that policy when it is an inert call of constant arguments (`IsConstantCallTerm`: the arguments are read before the effect
analysis, so a call refused on them costs no analysis). The historical overloads call it with `false`. `HasFewTermsWithConstantCalls` is
removed, and `CanonicalizeFactoredCoefficient` makes one call, whose `hasConstantCalls` output selects the monomial canonicalization of
gen#402, the common-factor search never running there (diff#3627 kept).

**Stop conditions.** One term count and one visit count for both coefficients: the walk returns `false` at the first term past 16 (the
two coefficients together), at the first term neither atomic nor admitted, at its 33rd visit and when its stack would overflow. An
admitted coefficient of at most 16 terms holds at most 30 nodes, within the cap: the decisions are those of the collection.

**Resources.** At most 32 visits per factoring, every occurrence of a shared node counted, an inline stack, no allocation, no recursion:
like the historical walk, a constant per factoring, not charged to the budgets (charging it would change the historical walk's
accounting for no bound it lacks). Counters added for the audits: `CoefficientAdmissions`, `CoefficientAdmissionVisits`,
`CoefficientAdmitted`, `CoefficientConstantCallAdmissions`.

**Tests** (`ExpressionSimplifierCoefficientAdmissionTests`, 26): 15, 16 and 17 terms on every split and three shapes; refusals of
17 to 100,000 terms in a constant number of visits; the shared bound (`15 + 1` admitted, `16 + 1`, `1 + 16` refused, `8 + 8` admitted,
`9 + 8` refused); a refused term (call of a parameter, user call, negation, subtraction, custom addition, product holding a sum or a
call) at the start, the middle and the end, stopping at exactly the visits leading to it; a DAG of depth 1 to 1,000; 3,000 random
coefficients against the former collection as an oracle; and, through the public engine, a refusal in 32 admission visits at `n = 15`,
16, 50 and 400 (30 visits when admitted at 16 terms), the shared bound, no user call made by the simplification and the same number of
user calls in the result, a call of a parameter refused after 3 visits. gen#402, nested#2586, nested#2763 and diff#3627 unchanged.

**Mutations.** The 33 of §39.6 are detected (F6 adapted to the shared walk), and the six R16 mutants: no early stop on the bound (the
whole coefficient walked, same decisions), the bound per coefficient, no immediate stop on a refused term (same decisions, more
visits), the inertness guard bypassed, the constant arguments not required, the visit cap removed: **39/39**.

**Campaigns.** 70,985 cases (the 70,980 of §39.7 and 5 of the new family `r16coef`, all stable at once): on the common cases the first
results and categories are those of `cc55c337` (0 difference), not stable after one call 50 / 50, the only new case against `master`
gen#3666, 0 cycle, the four `NaN` configurations and the permissive policy alike, cache on against off 0 difference, `effects`
3,999 same / 1 `VALUE`, `comparer` 0 violation, `terminate` 66,270 normal.

**Cost** (`measure`, `cc55c337` / R16, results identical everywhere):

| Family | n | Transformation visits | Bytes per operation |
|---|---:|---:|---:|
| `r16coef` | 16 | 49 / 49 | 76,888 / 75,800 |
| `r16coef` | 50 | 117 / 117 | 189,952 / 187,816 |
| `r16coef` | 400 | 817 / 817 | 1,305,224 / 1,288,680 |
| `p3grow` | 16 | 10,048 / 10,048 | 25,227,792 / 25,192,692 |
| `p3call` | 16 | 64,728 / 64,728 | 95,380,826 / 95,128,537 |
| `scfactneg` | 64 | 17,751 / 17,751 | 20,083,093 / 20,083,093 |
| `dualquot` | 64 | 85,603 / 85,603 | 851,009,029 / 851,009,061 |
| `dualfactored` | 64 | 150,276 / 150,276 | 185,565,731 / 185,566,352 |
| `gffactors`, `gfpow`, `scneg`, `scalt` | 64 | identical | identical |

`p3grow` and `p3call` at 64 are refused by the structural work limit in both engines. The durations stay within the noise of the
machine (`r16coef` 400: 6.3 / 6.5 ms). The saving is the collected list, a few kilobytes; the admission work no longer depends on the
size of the refused coefficient, the remaining linear cost being the historical guard (L-19).

## 40. Multiplicative rule groups (mission FLATTEN-MULT-GROUPS, L-16)

From `master` `53ca4948` (PR #740 merged). Branch `feature/expression-multiplicative-rule-groups`. Guiding principle: the binary
source tree no longer decides which factors are compared; Flatten gives the occurrences and their orientations, the declarations
preselect the candidates of the rules, the normal form groups the factors and keeps their multiplicities, the existing rules validate
and perform the transformations, and the chain is rebuilt once.

### 40.1 L-16: reproduction and root cause (phase A)

Families of the harness (`profile <family> <n>`, `master` `53ca4948`, first and second call):

| Family | Shape | n = 6 | n = 8 | n = 10 | n = 12 | Growth |
|---|---|---:|---:|---:|---:|---|
| `l16a` | `x1 * (… * (x0 * Sin(z)))` | 67 | 103 | 147 | 199 | quadratic (comparer simplifications 42 → 156) |
| `l16b` | `x1 * (… * (x0 ** 2))` | 1 | 1 | 1 | 1 | admitted (linear structural work) |
| `l16c` | `x1 * (… * ((x0 ** 2) * Sin(z)))` | 266 | 1,036 | 4,110 | 16,400 | **exponential**, `×2` per level |
| `l16d` | `x1 * (… * ((x0 ** 2) * z))` | 1 | 1 | 1 | 1 | admitted |
| `l16cL` | the same, left comb | 265 | 1,035 | 4,109 | 16,399 | exponential (first call), its result is the right comb |
| `l16cB` | the same, balanced | 72 / 266 | 106 / 1,036 | 203 / 4,110 | 332 / 16,400 | first call polynomial, **second call exponential** |

(Transformation visits; for `l16cB` first / second call. The second call of every other family equals its first call.)

**Mechanism.** A raw call refused the whole chain (`WalkMultiplicativeTree`: a `MethodCallExpression` leaf was admitted only prepared),
so the chain was simplified level by level. At each level `PrepareBinary` transforms the suffix `x(k+1) * (…)` once; then
`MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` splits the powers (`SplitPower`) and compares `x(k)` with that
suffix (`MultiplicationBasesEqual` → `ExpressionComparer.RuleCandidatesEqual`), and the comparison simplifies the suffix again
(`SimplifyForComparison` → `SimplifyForComparisonInSession` → `TransformWithinBoundary`), in a comparison session whose levels do
the same. Without reuse: `T(n) = 2 T(n - 1) + C(n)`. The depth histogram of the comparer simplifications at n = 8 is binomial
(16, 56, 112, 140, 112, 56, 16, 2: 510 simplifications), the signature of that recurrence.

**Why only `l16c`** (phase A3). The two comparison memos are what normally cut the recurrence (each suffix simplified once per session,
then reused: quadratic, as `l16a`). P9 (`ComparisonMemo`) refuses calls; P15 (`ObservedComparisonMemo.HashBinary`) refuses every binary
node whose `Method` is set, and `Expression.Power` on `double` carries `Math.Pow`, so P15 also refuses the ordinary power its purpose was
not to exclude (it targets custom operators). `(x0 ** 2) * Sin(z)` escapes both: no suffix is ever reused.

| Expression | P9 (`IsComparisonMemoEligible`) | P15 (`IsObservedComparisonMemoEligible`) |
|---|---|---|
| `x * y` | yes | yes |
| `x ** 2` | yes | **no** (`Method` = `Math.Pow`) |
| `Sin(z)` | no (call) | yes |
| `x * Sin(z)` | no | yes |
| `(x ** 2) * Sin(z)` | no | **no** |

**Discriminating experiment** (branch `exp/l16-p15-power`, commit `598968a6`, not part of the PR): P15 admitting the ordinary `double`
power turns `l16c` into the `l16a` profile (n = 12: 16,400 → 222 transformation visits; n = 16: 358). It confirms the mechanism but
leaves the quadratic comparisons against rebuilt suffixes; it is not the resolution. The inconsistency of P15 is recorded as such (L-20,
40.11); widening the admission of a memo needs the owner's decision.

### 40.2 Inventory of the multiplicative rules (phase B)

The buckets of `Multiply` and `Divide` of the built-in plan (`inventory`, plan order), and the treatment each rule gets inside an admitted
chain. "Generic" and "selective" are the classification of the engine (`FlattenArchitecture.md`, "Pair rules").

| # | Rule | Signature | Kind | Covered by the normal form | Treatment |
|---:|---|---|---|---|---|
| 4, 5 | `MultiplicationWithZeroOrOne` (×2) | `Expression; Constant[0, 1, -1]` | generic | coefficients (a zero constant refuses the chain; `1` dropped, `-1` a sign) | normal form |
| 6 | `DivideWithZeroOrOne` | `Expression; Constant` | generic | coefficients | normal form |
| 7 | `DivideWithZero` | `Constant[0]; Expression` | generic | a zero constant refuses the chain | levels |
| 21 | `MultiplicationOfConstants` | `Constant; Constant` | selective | coefficients (constants are never atomic) | normal form |
| 22 | `Multiplication(Expression, Constant)` | `Expression; Constant` | generic | coefficients | normal form |
| 23, 24 | `Multiplication(Constant, Multiply)`, `(Multiply, Multiply)` | narrowed | selective | reassociation (products are never factors) | normal form |
| 25 | `DivisionOfConstants` | `Constant; Constant` | selective | coefficients | normal form |
| 26–29 | `MultiplicationWithNegate` (×2), `DivisionWithNegate` (×2) | `Expression; Negate` | generic | the sign | normal form |
| 30–32 | `MultiplicationOfEqualsElements` (×3) | `Multiply; Expression`, `Expression; Multiply`, `Expression; Expression` | generic | parameter exponents, `MergeAtomicFactors` | normal form (no comparison against a suffix: 40.6) |
| 33–35 | `DivisionOfDivision` (×3) | `Divide; Divide` (selective), `Expression; Divide`, `Divide; Expression` | selective / generic | the inversions of the Flatten extraction | normal form |
| 45 | `DivisionOfCosAndSinNumber` | `Call[Sin]; Call[Cos]` | selective | — | **pair rule** on atomic factors |
| 46 | `DivisionOfSinAndCosNumber` | `Call[Cos]; Call[Sin]` | selective | — | **pair rule** |
| 47 | `MultiplicationOfCosAndTanNumber` | `Call[Cos]; Call[Tan]` | selective | — | **pair rule** |
| 48 | `MultiplicationOfTanAndCosNumber` | `Call[Tan]; Call[Cos]` | selective | — | **pair rule** |
| 49 | `DivisionOfSinAndTanNumber` | `Call[Sin]; Call[Tan]` | selective | — | **pair rule** |

Outside the buckets: the call rules (`SinConversionMath` and the other `*ConversionMath`, `PowerConvertionNumber1/2`,
`PowerConversionMath`) are rules of an isolated call: they run when the analysis prepares the call, before it is classified. The
logarithm rules (`LogarithmSimplification*`) are additive: they read the term the normal form rebuilds. `AdditionOfCos2andSin2Number`
is additive as well. The power rules (`PowerByZeroOrOne`, `PowerOfConstants`, `PowerOfMultiplicativeChain`) are unchanged.

Every rule is classified; `Inventory_ClassifiesEveryMultiplicativeRule` pins the lists, so a rule added to either bucket fails until it is
classified. No rule disappears: a chain that is not admitted (a non-inert call, user code reachable, another type, an operator, a
special constant) keeps the levels with every rule, and the derived simplifiers have no multiplicative group (the flatten rule is
private).

### 40.3 Declarative preselection (phases C and D)

The engine classifies the rules of the group from the plan metadata already computed for the dispatch (`TransformRule.Parameters`,
their CLR types and cached signature attributes, `InvocationKind`, the known attribute types): no new attribute, no list of methods,
no knowledge of trigonometry. Selective rules are offered only the pairs whose operands fit both slots (`FlattenPairFit`: the parameter
check of the dispatch, never the rule body); a custom attribute makes the preselection incomplete without being called, and an
incomplete preselection keeps raw calls refused. A positive fit is not a proof: the rule still validates the pair (for the
trigonometric pairs, `TryMatchTrigonometricPair` compares the arguments with `RuleCandidatesEqual`, the comparison of the levels). A
negative fit is a proof of non-applicability. Since the review (R2, 40.14), the fits are decided by a side-effect-free counterpart
of the dispatch's check: a factor whose fit would need user code is never paired.

**The dispatcher and `TakesOverCoveredRules`** (D4). The multiplicative flatten rule keeps its two-parameter signature: it does not
receive the public dispatcher, so `TakesOverCoveredRules` stays `false` for its group, the declined and refused chains keep every
signature rule at their levels, and the additive consumers are untouched. The pairs are dispatched by the internal
`TryApplyFlattenPairRules`, which reuses the dispatcher's body (`DispatchWithinOperation`) on the preselected subset: one invocation
mechanism, the same gates, budgets and traces.

### 40.4 Admission and preparation (phase E)

`WalkMultiplicativeTree` admits an inert raw call as a leaf when the preselection of the group is complete (`AdmitsRawCalls`): the
other conditions of §37.3 are unchanged (type `double`, ordinary operators, integer exponents up to `2^53`, 1,024 leaves, the
user-code guard: a call is a restructuring, so an operation that may reach user code keeps the historical forms). An observable call
(a user method, a getter with effects) is not inert and still refuses the chain. The analysis prepares each raw call once, in source
order (`AccumulateMultiplicativeFactor`, C3), its call rules running then; the prepared form is classified: a parameter, an admissible
constant or an admissible tree is analyzed, anything else (another call, a special constant) is an atomic factor. Nothing is prepared
twice (`RawCalls_ArePreparedOnce`: one treatment per call); the late refusals keep the single fallback of R14.

### 40.5 Classification, groups and application (phases F and G)

After the equal atomic factors are merged (`MergeAtomicFactors`, R6/R8), `ApplyPairRules`:

1. nets each atomic factor (direct and inverted occurrences cancel, §37.9) and computes its fits once: four masks (left and right slot
   of the direct and of the inverse operator); a factor that fits nothing is not a candidate (parameters, constants and powers of
   parameters are never classified: they are not atomic);
2. offers each candidate the earlier ones, in the order of the form: two direct factors as `f * g`, a direct and an inverted one as
   `f / g` (the direct one on the left), two inverted ones as `f * g` in the denominator; a pair is dispatched only when a rule fits both
   slots (`fit = left.mask & right.mask`);
3. consumes `m = min` of the two multiplicities and adds the result raised to `±m` (an integer power of a product or quotient, §37.6):
   `Sin(x) ** 3 / Cos(x) ** 2` gives `Sin(x) * Tan(x) ** 2`; no exponent is developed into occurrences, and the `2^53` bounds of the form
   apply;
4. analyzes the result in a form of its own and keeps it only when it is admissible, free of special constants and coefficients, and holds
   fewer atomic occurrences than the `2m` it consumed (progress); its atomic factors are appended, classified and offered in turn (G6);
5. compacts the consumed factors once and merges equal factors again.

**Termination** (G7). Each application strictly decreases the total atomic multiplicity of the form (`PairResultMakesProgress`), and at
most `MultiplicativePairMaxAttempts` = 256 dispatches are made per form, checked before each one (R1 of the review); a pair is offered
once. Since the review (R3, 40.14) the candidates are offered in canonical order and a search interrupted by a bound is undone.

**Order** (D5). Deterministic: the factors in the order of the form (source order, then results in production order), each against the
earlier ones, the four orientations in a fixed order, the rules in plan order. No dictionary, address or reflection order is involved.

| Source (first call; every branch result is a fixed point) | `master` `53ca4948` | Branch |
|---|---|---|
| `2*a*Sin(x)*b*Cos(x)*a^2*Sin(y)/Cos(y)*3` | `6 * ((b * ((a ** 3) * (Cos(x) * (Sin(x) * Sin(y))))) / Cos(y))` | `6 * (b * ((a ** 3) * (Cos(x) * (Sin(x) * Tan(y)))))` |
| `(a*Sin(x)*b)/Cos(x)` | `(a * (b * Sin(x))) / Cos(x)` | `a * (b * Tan(x))` |
| `Cos(x)*a*b*Tan(x)` | `a * (b * (Cos(x) * Tan(x)))`, `a * (b * Sin(x))` at the **second** call | `a * (b * Sin(x))`, one call |
| `(a*Sin(x))/(b*Cos(x))`, `a*Sin(x)/(Cos(x)*b)` | `(a * Sin(x)) / (b * Cos(x))` | `(a * Tan(x)) / b` |
| `Sin(x)*a*Sin(x)/Cos(x)` | `(a * (Sin(x) ** 2)) / Cos(x)` | `a * (Sin(x) * Tan(x))` |
| `Sin(x)^3/Cos(x)^2` | unchanged | `(Tan(x) ** 2) * Sin(x)` |
| `Sin(x)*Cos(x)*Tan(x)` | `Cos(x) * (Sin(x) * Tan(x))` | `Sin(x) ** 2` |
| `a/(Cos(x)*Tan(x))`, `a/(Sin(x)/Cos(x))`, `1/(Cos(x)/Sin(x))` | `a / Sin(x)`, `a / Tan(x)`, `Tan(x)` | the same |
| `Cos(x)*Tan(x)/Sin(x)` | `1` | the same |
| `Sin(x)/Cos(x)`, `Cos(x)/Sin(x)`, `Cos(x)*Tan(x)`, `Tan(x)*Cos(x)`, `Sin(x)/Tan(x)` | `Tan(x)`, `1 / Tan(x)`, `Sin(x)`, `Sin(x)`, `Cos(x)` | the same |

Every difference is a new transformation of distant compatible factors (40.12, decision 1): an identity the rule already applied to two adjacent
factors, now applied whatever their distance and side.

(Trace texts abbreviated: `Double.` omitted.)

### 40.6 No recursive comparison (phase H)

Inside an admitted chain no factor is compared with a rebuilt suffix: the parameters are grouped by identity, the atomic factors by
`MergeAtomicFactors` (signatures, keys, then the comparison), and the pair rules compare only the arguments of the pairs their
declarations preselect. `MultiplicationOfEqualsElements` and `MultiplicationBasesEqual` no longer run on the levels of such a chain.
The comparisons of the trigonometric handlers are the levels' own, on prepared arguments (`RuleCandidatesEqual`, the memos P9 and P15
apply). No handler of the pair rules calls `TransformCore`. No cache was added: `CacheSubFlatten` and the memos are unchanged.

### 40.7 Contracts (phase I)

- **Numeric (S3).** The pair rules are the historical identities (`sin / cos = tan`, `cos * tan = sin`, `sin / tan = cos`), applied to
  factors the normal form already moves and regroups (S3 latitude: rounding, intermediate overflow or underflow, the domains of `tan`). A
  power of a pair is the pair of the powers for integer exponents (§37.6); fractional and symbolic exponents are never paired (an atomic
  power fits no call slot). A special constant (zero, infinity, `NaN`) is never paired: it keeps the special-product finishing and the
  `NaN` policy (R11, R14). `diff`: one `double` seed moves from `same` to `rounding`; the pre-existing `VALUE` seed is unchanged.
- **Effects and user code (PR #732).** Only inert calls are admitted (an observable call keeps the levels, where the effect gate stops the
  rules: linear); a call is a restructuring for the user-code guard, so an operation that may reach user code (the historical comparison
  policy with an opaque value) keeps the historical forms. `effects`: 3,999 same and the pre-existing `VALUE` seed, as on `master`.
  `ObservableCalls_KeepTheHistoricalForm`, `UserCodeReach_KeepsTheHistoricalForm`.
- **Reflection (A-10).** The fits read the signatures through the known attributes, whose `Match` checks the provenance of the method
  first (`ExpressionReflectionProvenance.IsRuntime`); a custom attribute is never constructed nor called (`CustomAttributes_AreNeverCalled`).
- **Other types and operators (I4).** The group is `double` only: `float`, integral and `decimal` chains, checked, lifted and custom
  operators keep the levels (`OtherTypes_KeepTheLevels`).
- **Derived simplifiers (I5).** The multiplicative flatten rule is private: a derived plan has no multiplicative group, no preselection,
  and keeps the levels (`DerivedSimplifier_KeepsTheLevels`).

### 40.8 Resources (phase J)

| Cost | Charged | Bound |
|---|---|---|
| admission walk (a raw call is one node) | one structural visit per node | 1,024 leaves (64 inside a refused chain) |
| preparation of a raw call | its own transformation, once | the budgets of the operation |
| classification of an atomic factor | one structural visit per selective rule and slot | the selective rules (at most 64 per operator) |
| examination of a pair of candidates sharing a rule (R4) | one structural visit, plus one per partner collected | 65,536 per normal form, strict |
| dispatch of a preselected pair (one per compatible orientation) | one transformation visit, the rules' own work | 256 per normal form, strict (R1) |
| analysis of a result | one structural visit per node | the result |

The counters (`FlattenAdmissionStatistics`): `PairClassifications`, `PairCandidates`, `PairExaminations`, `PairAttempts`, `PairApplied`,
`PairRejected`, `PairBoundReached`; zero cost when not installed (one null test). Every occurrence of a shared node is a term (DAGs keep
the limits of §24). Tests: `CollisionalGroups_AreBounded` (n sines over n cosines of distinct arguments: `min(n², 256)` dispatches),
`Examinations_AreCountedAndBounded`, `L16_DeepCombs_EndOnASmallStack` (600 levels on a 256 KiB stack), `BudgetRefusals_LeaveNothingBehind`,
`ConcurrentSimplifications_Agree`.

### 40.9 Differential campaigns (phase M)

The corpus of §39.8 plus the families of this mission: 71,045 `converge` cases (seeds 4,000, nested 4,000, seven types), production
budgets, `master` `53ca4948` (`run-grpbase`) against the final head (`a3fda5c1`, `run-grp3`), the reference campaign comparing the head
with `MultiplicativeCallGroupsDisabled`:

| Indicator | `master` | Branch |
|---|---:|---:|
| Not stable after one call (default, three `NaN` policies, permissive) | 50 each | **50 each, the same cases** (0 new, 0 removed; gen#3666 still the only one new against the master of #739) |
| Cycles | 0 | 0 |
| Unexpected exceptions (`error40.1`) | 2 | 2 (the same) |
| First results changed | — | 22, all fixed points (reference: 22 `converge`, 7 `diff`, 5 `effects` cases changed, one of them the historical second call, the others new fixed points) |
| `diff` (double): `same` / `rounding` / `extreme` / `VALUE` | 303 / 27 / 230 / 1 | 302 / 28 / 230 / 1 (the pre-existing seed) |
| `effects`: `same` / `VALUE` | 3,999 / 1 | 3,999 / 1 |
| `comparer` violations / `terminate` normal / `signs` anomalies | 0 / 66,270 / 0 | 0 / 66,270 / 0 (summaries identical) |

The 22 changed first results: the `l16far` family (5 sizes) and the trigonometric pairs of the founding examples (new transformations of
distant factors, 40.5); `-2 + ((Cos(1) / ∞) / 0)` now `NaN` (its value) and `Cos(0) / 0` now `∞ * Cos(0)` (the special-product finishing
of R11 now reaches a chain holding a call); the others are the canonical forms of §37.7 reached by chains holding calls (a coefficient on
each side of a quotient, a sign outside: `0.5 / Log(4)` gives `1 / (2 * Log(4))`, `-(-2 * (Tan(x) * (-1 / -2)))` gives
`-((2 * Tan(x)) / -2)`), exactly the forms `master` gives with parameters. No oracle changed.

**Found and fixed by the campaigns.** Two intermediate heads were campaigned. At `9bcd795e` (after the mutation G13 led to pairing the
forms that hold a special constant), five cases lost their `NaN` (`((y - y) / Sin(1)) / (y - y)` gave `1 / Sin(1)`): the netting before
the pairs cancelled the `0` of both sides. A special constant is now never netted (`SpecialConstants_AreNeverCancelled`); the final head
gives `NaN` again on the five.

### 40.10 Complexity (phase L)

`profile <family> <n>` (fresh process per point, hard limit 120 s; `master` `53ca4948` against the branch; timings taken while other
campaigns ran: compare the visits). Transformation visits of the first call / of the second call:

| Family | n | `master` | Branch |
|---|---:|---:|---:|
| `l16c` (`x1 * (… * ((x0 ** 2) * Sin(z)))`) | 8 / 12 / 16 / 64 / 256 | 1,036 / 16,400 / killed / — / — | 3 / 3 / 3 / 3 / 3 (structural 67 / 95 / 140 / 588 / 2,820) |
| `l16cL` (left comb) | 8 / 12 / 16 | 1,035 / 16,399 / killed | 3 / 3 / 3 |
| `l16cB` (balanced), second call | 8 / 12 / 16 | 1,036 / 16,400 / 262,164 | 3 / 3 / 3 |
| `l16a` (`x0 * Sin(z)` at the bottom) | 16 / 64 | 327 / 4,359 | 3 / 3 |
| `topcall`, second call | 8 / 12 / 16 | 1,036 / 16,400 / 262,164 | 3 / 3 / 3 |
| `atomequal` | 8 / 12 / 64 | 2,104 / 32,860 / killed | 45 / 69 / 381 |
| `atomfar`, second call | 8 / 12 / 16 | 1,036 / 16,400 / 262,164 | 3 / 3 / 3 |
| `atomdistinct` | 16 / 64 | 1,977 / 129,225 (6,541,743 structural, 212 MB) | 33 / 129 (4,504 structural, 0.3 MB) |
| `l16mixed` (`Sin(y1) * x1 * Cos(y2) * …`) | 8 / 12 / 64 | 1,536 / 5,199 / killed | 17 / 25 / 129 (0 pair dispatched) |
| `l16trig`, `l16tan` | 16 / 64 | 295 / 4,231 | 6 / 6 (one pair dispatched) |
| `l16far` (`Sin(z) * x1 * … / Cos(z)`) | 16 / 64 | 1,386 / 87,434 | 6 / 6, result `… * Tan(z)` (new transformation) |
| `p3call`, `p3grow` | 8 to 16 | 4,303 … 64,728; 2,656 … 10,048 | 4,221 … 64,500; identical (no inert-call product changes their sums) |

No L-16 family admitted by the treatment keeps an exponential: the structural visits grow linearly (2,820 at 256 factors, about 11 per
factor); the constant ×2.68 of §39.5 is no longer multiplied by `2^n` levels, the levels themselves are gone. The families without inert
calls in products (`gf*`, `sc*`, `dual*`, `r16coef`, `p3*`) keep their results and their visits up to a few units (the walks of the
admission of their call products).

### 40.11 Limits

- **L-16b.** A fractional or symbolic power next to the call (`(x0 ** 0.5) * Sin(z)`) keeps the chain refused and the exponential of
  `master` (32,785 visits at n = 12, both engines): the raw non-integer powers keep the adjacent merges of the levels. **Fixed** by mission
  FLATTEN-POWER (§41.4).
- **L-20.** P15 refuses the ordinary power (owner decision, 40.1); the experiment is on `exp/l16-p15-power`. **Fixed** by mission
  FLATTEN-POWER (§41.2).
- **L-21.** `Math.Pow(a, 2)` is not proven inert: its product keeps the levels and two calls, as on `master`. **Premise disproved** by
  mission FLATTEN-POWER (§41.1, §41.3): `Pow` was inert; the defect was a second preparation of the arguments, fixed.
- **Canonical form.** The normal form keeps a coefficient on each side of a quotient (§37.7: constants never cross the bar), so a chain
  that now holds a call takes the forms `master` already gives with parameters: `-(-2 * (Tan(x) * (-1 / -2)))` gives
  `-((2 * Tan(x)) / -2)` (`master`: `Tan(x)`, through the levels), exactly as `0 - (-2 * (x * (-1 / -2)))` gives `-((2 * x) / -2)` on
  `master`. A fixed point; the folding of a direct and an inverted coefficient is the owner's convention (40.12).
- **Pairs (L-22).** A group whose search needs more than 256 dispatches (17 sines over 17 cosines of distinct arguments) or 65,536
  examinations is left whole, even a valid pair among them (R3, 40.14): the price of a result independent of the order.
- **Not covered.** Observable calls (by contract, linear), the pair rules of a derived simplifier (no multiplicative group), and the
  products refused for another reason (types, operators, special raw constants, the leaf bound).

### 40.12 Decisions (owner, review of #741)

1. **D1, distant factors and multiplicities: accepted.** Compatible distant factors are brought together, multiplicities above 1 are
   paired by `k = min(m, n)`, the residues kept, the result entered with the multiplicity `k`, powers never developed, the `2^53` bounds
   kept. Not a widening of the numeric domain of the trigonometric identities: the rules, S3 and the effect guards still decide.
2. **D2, direct and inverted coefficients: kept.** The §37.7 convention stays (`-((2 * Tan(x)) / -2)` may remain); a general treatment of
   the coefficients is left to a dedicated mission, next to L-17 and L-19 in the roadmap.
3. **D3, P15 (L-20): approved in principle, in an independent PR.** The branch `exp/l16-p15-power` is not merged into #741; its results
   (40.1) are kept.
4. **D4, fractional and symbolic powers (L-16b): approved in principle, in an independent mission** that keeps `a * a ** 0.5 → a ** 1.5`
   and separates the admission of a power as an atomic factor, the merge of powers of one base and the distribution over a product
   (never generalized to non-integer exponents).

### 40.13 Mutations (phase N)

Each mutant applied alone to a worktree of the head, the targeted Unit and Security classes run against it (scripts outside the
repository, `E:\projets\gm-groups`).

**The 39 mutants of #740** (§39.6, §39.8), on the head of the mission: **all detected** (M1, M3 to M7, M9, M11, M12, M14, M16, M18 to M22,
M24, C1 to C8, F1 to F4, F6 in its R16 form, F7, R16-1 to R16-6).

**The mutants of the mission:**

| Mutant | Detected by |
|---|---|
| G1 raw calls refused again (the exponential back) | Unit (`L16_IsLinear`), Security (`L16_DeepCombs_EndOnASmallStack`, the inert-call chain of `RefusedChains_AreWalkedOnce`) |
| G2 every pair dispatched, no preselection | Unit (`Preselection_OffersOnlyFittingPairs`), Security (`CollisionalGroups_AreBounded`, `Examinations_AreCountedAndBounded`) |
| G3 quotient orientation inverted | Unit (12), Security |
| G4 every occurrence consumed (multiplicity lost) | Unit (`Residues_AreKept`) |
| G5 effect guard bypassed (any raw call a leaf) | Unit (`ObservableCalls_KeepTheHistoricalForm`), Security |
| G7 a custom parameter attribute treated as selective | Unit (`CustomAttributes_AreNeverCalled`) |
| G8 a raw call prepared twice | Unit (`RawCalls_ArePreparedOnce`) |
| G9 results not reclassified | Unit (`Results_AreOfferedAgain`) |
| G10 fits not charged | Unit (`Fits_AreTheParameterChecks`) |
| G11 dispatches not bounded | Security (`CollisionalGroups_AreBounded`) |
| G12 no merge after the pairs | Unit (`SeveralRules_EndDeterministically`) |
| G13 a special constant blocks the pairs (the first version of the branch) | Unit (`SpecialConstants_DoNotBlockThePairs`) |
| G15 an inverted pair rebuilt in the numerator | Unit (`InvertedOrientations_AreKept`) |
| G17 special constants netted (the defect of `9bcd795e`) | Unit (`SpecialConstants_AreNeverCancelled`) |
| G18 examinations not bounded | Security (`Examinations_AreCountedAndBounded`) |
| G19 examinations not charged | Security (`Examinations_AreCountedAndBounded`, added after the first run) |

Not detected, with the reason: **G6** (an incomplete preselection used): no plan reaches it (the built-in plan is complete, a derived
simplifier has no multiplicative group; the engine side is pinned by `CustomAttributes_AreNeverCalled`), without object; **G14** (no
progress condition): every built-in pair rule consumes two occurrences for one, so the condition never refuses; a guard for rules to come;
**G16** (no netting before the pairs): the reconstruction nets the factors anyway and the pair rules are consistent identities, so no
form differs on the tested shapes (not proven equivalent). Two mutants found real defects: G13 (a two-call case) and, through its fix, the
campaign defect pinned by G17.

### 40.14 Review of #741 (mission FLATTEN-MULT-GROUPS-REVIEW)

From `e9e4189e`. Same branch and PR.

**R1, strict dispatch bound.** *Confirmed statically.* The bound was checked once per pair before `TryApplyPair`, while a pair may dispatch
up to four orientations (two with the cancellation off: `Sin / Cos` and `Cos / Sin` of a factor present on both sides), so a pair begun at
255 dispatched twice. The bound is now checked immediately before each dispatch; an orientation no rule fits is never counted;
`PairBoundReached` counts only a search interrupted with work left (exactly 256 dispatches that end the search are not an interruption).
Tests: 255, 256 and 257 dispatches, two orientations per pair, the dispatches of results' factors (`Dispatches_*`), examinations at 65,536
and 66,049 (`Examinations_AreCountedAndBounded`).

**R2, side-effect-free preselection.** *Confirmed experimentally.* `FlattenPairFit` called the dispatch's parameter check. Audit of the
shipped signatures (`FlattenArchitecture.md`, "Pair rules"): `ConstantNumericAttribute.Match` converts the boxed value
(`Convert.ToDouble`: user code for a numeric type of the user, which may count, vary or throw), and `ExpressionCallSignatureAttribute.Match`
throws on a `DynamicMethod` (runtime provenance, no declaring type). The preselection (`PreselectParameter`) now decides only what it can
decide without effects: a non-constant numeric slot and a dynamic method are rejected (the rule can never apply), a convertible numeric
value of a user type is *undetermined* and the factor is never paired; everything else goes to the shipped `Match`, pure on those inputs.
The dispatch keeps its historical checks (a test counts the same conversions as the traversal of the same node). Tests:
`UserNumericConstants_*` (a `CountingNumber` implementing `INumber<T>` and `IConvertible`, counting, varying, throwing),
`DynamicMethods_AreRejectedWithoutException`, `CustomAttributes_AreNeverCalled`.

**R3, convergence at the bounds.** *Confirmed experimentally:* 17 sines over 17 cosines of distinct arguments with `Cos(z)` first and
`Sin(z)` last: the search stopped at 256 dispatches before the valid pair, the reconstruction placed the factors in canonical order, and the
second call reached `Tan(z)` (left, right and balanced associations). A first correction (count the dispatches of every initial pair, give
no pair to a group above the bound) was replaced: it ignored that a pair consumes its factors and refused `n` matching `Sin(yi) / Cos(yi)`
pairs from 17 on (family `pairmatch`). **Retained:** the candidates are offered in canonical order (`OrderCanonically`: their canonical
keys, ties in the order of the form, the order the reconstruction leaves to the next call) and the search is all or nothing (a
`PairSnapshot` restores the form when a bound interrupts it). The next call meets the same factors in the same order and takes the same
decision: 216 probes (15 to 17 noise pairs, every position of the valid pair, four associations): 0 two-call case
(`NearTheBound_TheDecisionDoesNotDependOnTheOrder`, `OversizedGroups_AreLeftWholeInEveryOrder`). **Guarantees:** within the bounds, every pair
the next call would examine was examined; at a bound, nothing is applied; so the result is a fixed point after one call whatever the order
and the association. With **bound** parameters the decision is the same in every order. With **free** parameters the canonical keys of
`Sin(z)` and `Sin(yi)` tie (they do not tell free parameters apart, L-3), so the order of the source breaks the tie and, when the
dispatches straddle the bound (15 sines over 16 cosines), decides whether the valid pair is reached: two orders may give two fixed
points, as two orders of a product of free parameters already do. Limit L-22: a valid pair in a group too large for the bounds is not
applied.

**R4, residual quadratic cost.** The candidates are indexed by the rule slots they fit (`PairIndex`): a candidate is examined only against
earlier ones sharing a rule, a factor entirely consumed is never examined, the partner reads are charged (`PairPartnerVisits`).

| Family (n) | Examinations before the review | After | Dispatches before / after |
|---|---:|---:|---:|
| `pairsin` (sines only) 64 / 512 | 2,016 / 65,536 (bound) | 0 / 0 | 0 / 0 |
| `atomdistinct` 64 | 2,016 | 0 | 0 / 0 |
| `pairsincos` (sines times cosines, all direct) 64 / 256 | 8,128 / 65,536 | 4,096 / 65,536 | 0 / 0 (no rule of a product fits: the residue is the n² pairs of quotient slots, bounded and charged) |
| `pairmatch` (n matching pairs) 64 / 256 | 18,336 / 65,536 (bound, 107 of 256 applied) | 64 / 256 (all applied) | 64 / 256 |
| `pairmulti` 64 / 128 | 32,640 / 65,536 (bound, 120 of 128) | 4,160 / 16,512 (all 128 applied) | 64 / 128 |
| `pairdiv` (k² declined dispatches) 256 / 512 | 481 / 564 | 256 / 257 | 256 / 256 (bound at 512: undone) |

The remaining quadratic cost is the examination of candidates that share a rule but have different arguments (a valid argument index
would need a per-rule proof, E4): bounded by 65,536 and charged. The L-16 families and every family without paired factors keep their
visits and results exactly (`profile`, `53ca4948`, `e9e4189e` and the head).

**Reintegration (F).** A refused result changes nothing (it is analyzed in a form of its own first); the consumed multiplicities are
exactly `min(m, n)`; the second merge after the pairs may be partial (an exponent past `2^53`): the factors stay side by side, a fixed point
(`PartialSecondMerge_KeepsBothFactors`); special constants are never netted nor paired (`SpecialConstants_*`); the user-code guard is read
before every path that pairs (admission, boundary finishing, power rule).

**G6, G14, G16.**
- **G6 (incomplete preselection used by the raw-call admission): equivalent, demonstrated.** `AdmitsRawCalls` is read only by
  `MultiplicativeFlattenAdmission`, which `FlattenAdmission` reaches only for the exact type `ExpressionSimplifier` (any derived type gets the
  engine's admission); the exact type's plan is fixed and its preselection complete (`Inventory_ClassifiesEveryMultiplicativeRule`). A
  derived simplifier declaring a multiplicative group with an unselectable rule keeps its own treatment
  (`IncompletePreselections_NeverReachTheMultiplicativeAdmission`). The completeness test of `ApplyPairRules` is kept for the finishing
  paths; the generic protection is tested on the engine (`CustomAttributes_AreNeverCalled`).
- **G14 (progress condition): detected.** The condition is a predicate of its own (`PairResultMakesProgress`), pinned by
  `ProgressCondition_RefusesResultsThatDoNotShrink`; no artificial rule is added.
- **G16 (netting before the pairs): detected.** The netting avoids dispatching cancelled occurrences: `Sin(x) * Cos(x) / (Sin(x) * Tan(x))`
  reaches `Cos(x) / Tan(x)` without any dispatch, `Sin(x) ** 3 / (Sin(x) ** 2 * Cos(x))` with one (`Netting_PrecedesThePairs`).

**Mutations.** The 39 mutants of #740 (§39.6, §39.8): all detected on the head (F6 in its R16 form). The mutants of the mission, adapted to
the review, and the new ones:

| Mutant | Property | Before the review | After | How |
|---|---|---|---|---|
| G1 to G5, G7 to G10, G12, G13, G15, G17 | admission, preselection, orientations, multiplicities, preparation, reclassification, charges, merges, special constants | detected | detected | unchanged tests |
| G6 | incomplete preselection used by the raw-call admission | not detected | **equivalent, demonstrated** | premises pinned (above) |
| G14 | progress condition | not detected | detected | `ProgressCondition_RefusesResultsThatDoNotShrink` |
| G16 | netting before the pairs | not detected | detected | `Netting_PrecedesThePairs` (dispatch counts) |
| G11 | an interrupted search not undone (R3) | (bound per form) | detected | `OversizedGroups_*`, `Dispatches_OfResultsAreBounded` |
| G18, G19 | examinations not bounded, not charged | detected | detected | `Examinations_AreCountedAndBounded` (budget against a control, partner reads counted) |
| G20 | candidates not in canonical order (R3) | new | detected | `NearTheBound_*` (15 by 16, bound parameters) |
| G21 | consumed factors examined (D5) | new | detected | `MatchingPairs_AreAllApplied` (200 pairs) |
| R1 | the dispatch bound checked once per pair (B5) | new | detected | `Dispatches_CountEveryOrientation`, `Dispatches_OfResultsAreBounded` |
| R2a | the dispatch's parameter check used for the preselection | new | detected | `UserNumericConstants_AreNeverConvertedByThePreselection` |
| R2b | an undetermined fit paired by the simplifier | new | **equivalent, demonstrated** | an atomic factor is of type `double`, and a `double` constant holds a `double`: no factor of the simplifier is ever undetermined; the engine's report is tested |
| R2c | the numeric conversion anticipated | new | detected | conversion counter |
| R2d | the dynamic-method guard removed | new | detected | `DynamicMethods_AreRejectedWithoutException` |
| R2e | an unjustified negative preselection | new | detected | `Fits_AreTheParameterChecks` |
| R4 | partner reads not charged | new | detected | `Examinations_AreCountedAndBounded` |

**Campaigns** (`run-grp5`, head `6eb0a9a2`, 71,070 cases: the 71,045 of §40.9 and 25 of the pair families):

| Indicator | `53ca4948` | `e9e4189e` | Head |
|---|---:|---:|---:|
| Not stable after one call (default, three `NaN` policies, permissive) | 50 each | 50 each, the same | 50 each, the same |
| Cycles / unexpected exceptions | 0 / 2 | 0 / 2 | 0 / 2 |
| First results changed against `master` (common cases) | — | 22 | 22, identical to `e9e4189e` |
| New cases (pair families) | — | — | 25, all fixed after at most one call |
| `diff` double `same` / `rounding` / `extreme` / `VALUE` | 303 / 27 / 230 / 1 | 302 / 28 / 230 / 1 | 302 / 28 / 230 / 1 |
| `effects`, `terminate`, `comparer`, `signs`, `canon` | reference | identical | identical |

The `same → rounding` case is gen#609, `(3 ** -1) / Tan(y * 0.5)`: `1 / (3 * Tan(0.5 * y))` against `0.3333333333333333 / Tan(0.5 * y)`, one
unit in the last place (`0.21403087197811022` against `…24`), a reassociation within S3.

**Documentation.** The roadmap's diff of `e9e4189e` (5,706 / 5,694 lines) was a change of line endings (the historical blob is CRLF) made by
the edit of the mission, with a BOM and a split line; the file is restored from its blob and only the two new sections are added (CRLF).
The BOMs added to eight other files are removed.

## 41. Coherent treatment of powers (mission FLATTEN-POWER, L-20, L-21, L-16b)

From `master` `83a36585` (PR #741 merged). Branch `feature/expression-flatten-power`, one PR, one commit per limit. Guiding principle: a
power is recognized the same way whatever its representation (`x ** y`, `Math.Pow(x, y)`, `double.Pow(x, y)`); the effect analysis, the
Flatten admission and the comparison memos keep distinct but compatible contracts; the integer powers keep their optimized path; a power
of a non-integer exponent is an atomic factor when it is not distributable; the compatible bases are merged before the chain is rebuilt;
the existing rules validate the transformations. No numeric contract and no effect guarantee is widened.

### 41.1 Audit (phase A)

Harness families (`profile <family> <n>`, `master` `83a36585`; transformation visits, first / second call; the templates gain the
functions `pow(a, b)`, `Math.Pow`, and `dpow(a, b)`, `double.Pow`):

| Family | n | `master` 83a36585 |
|---|---:|---:|
| `l16a` | 4 | 3 / 3 |
| `l16a` | 8 | 3 / 3 |
| `l16a` | 12 | 3 / 3 |
| `l16a` | 16 | 3 / 3 |
| `l16b` | 4 | 1 / 1 |
| `l16b` | 8 | 1 / 1 |
| `l16b` | 12 | 1 / 1 |
| `l16b` | 16 | 1 / 1 |
| `l16c` | 4 | 3 / 3 |
| `l16c` | 8 | 3 / 3 |
| `l16c` | 12 | 3 / 3 |
| `l16c` | 16 | 3 / 3 |
| `l16d` | 4 | 1 / 1 |
| `l16d` | 8 | 1 / 1 |
| `l16d` | 12 | 1 / 1 |
| `l16d` | 16 | 1 / 1 |
| `l16e` | 4 | 72 / 72 |
| `l16e` | 8 | 1,036 / 1,036 |
| `l16e` | 12 | 16,400 / 16,400 |
| `l16e` | 16 | killed |
| `l16f` | 4 | 72 / 72 |
| `l16f` | 8 | 1,036 / 1,036 |
| `l16f` | 12 | 16,400 / 16,400 |
| `l16f` | 16 | killed |
| `l16g` | 4 | 9 / 72 |
| `l16g` | 8 | 9 / 1,036 |
| `l16g` | 12 | 9 / 16,400 |
| `l16g` | 16 | 9 / 262,164 |
| `l16h` | 4 | 9 / 72 |
| `l16h` | 8 | 9 / 1,036 |
| `l16h` | 12 | 9 / 16,400 |
| `l16h` | 16 | 9 / 262,164 |
| `l16i` | 4 | 9 / 72 |
| `l16i` | 8 | 9 / 1,036 |
| `l16i` | 12 | 9 / 16,400 |
| `l16i` | 16 | 9 / 262,164 |
| `l16j` | 4 | 9 / 3 |
| `l16j` | 8 | 9 / 3 |
| `l16j` | 12 | 9 / 3 |
| `l16j` | 16 | 9 / 3 |
| `powdistinct` | 4 | 46 / 40 |
| `powdistinct` | 8 | 328 / 144 |
| `powdistinct` | 12 | 1,106 / 312 |
| `powdistinct` | 16 | 2,636 / 544 |
| `powsame` | 4 | 132 / 43 |
| `powsame` | 8 | 814 / 151 |
| `powsame` | 12 | 2,568 / 323 |
| `powsame` | 16 | 5,906 / 559 |
| `powfrac` | 4 | 45 / 23 |
| `powfrac` | 8 | 302 / 112 |
| `powfrac` | 12 | 995 / 264 |
| `powfrac` | 16 | 2,348 / 480 |
| `powcomposite` | 4 | 177 / 17 |
| `powcomposite` | 8 | 777 / 21 |
| `powcomposite` | 12 | 2,049 / 25 |
| `powcomposite` | 16 | 4,249 / 29 |
| `powmixed` | 4 | 101 / 25 |
| `powmixed` | 8 | 3,398 / 472 |
| `powmixed` | 12 | 170,143 / 1,897 |
| `powmixed` | 16 | killed |
| `powcalls` | 4 | 27 / 88 ¹ |
| `powcalls` | 8 | 51 / 284 ¹ |
| `powcalls` | 12 | 75 / 576 ¹ |
| `powcalls` | 16 | 99 / 964 ¹ |
| `powexp` | 4 | 279 / 71 |
| `powexp` | 8 | 1,477 / 207 |
| `powexp` | 12 | 4,003 / 407 |
| `powexp` | 16 | 8,369 / 671 |
| `powint` | 4 | 1 / 1 |
| `powint` | 8 | 1 / 1 |
| `powint` | 12 | 1 / 1 |
| `powint` | 16 | 1 / 1 |

**Findings.**
- Families A to D (a call, an integer power, both, a parameter) are linear since #741. Families E and F (a fractional or symbolic power
  next to the call) are exponential in the first call: the raw power refused the chain (`WalkMultiplicativeTree`: a raw power of a
  non-admissible exponent was a leaf only once prepared), so the chain was simplified level by level, each level comparing a factor with
  its prepared suffix (§40.1), and `(x0 ** 0.5) * Sin(z)` escapes both comparison memos (P9 refuses calls, P15 refused every operator
  node carrying a method, `Math.Pow` included: L-20).
- Families G to I (`Math.Pow`, `double.Pow`) take 9 visits in the first call (the call is inert and admitted as a raw call since #741)
  and are exponential in the **second** call: the first call converts the call into a power node of symbolic exponent, which the next
  chain refuses (the same refusal as E and F). The exponential of G to I is L-16b, not a classification defect.
- The premise of L-21 (`Math.Pow(a, 2)` not proven inert) is false: `Pow` is in `TotalFloatingFunctions` (`ExpressionEffectAnalysis`), the
  three representations are inert for an inert argument, and `a * Math.Pow(a, 2)` already takes one call on `master`. The real defect of
  L-21 is the preparation: the conversion rules returned `TransformCore(Expression.Power(left, right))`, which transformed the two
  prepared arguments a second time (`Math.Pow(x0, 2) * Sin(z)`: 9 visits instead of 7, first call).
- Traces on `master` (one call unless stated): `x ** a * Sin(z) * x ** b` gives `(x ** a) * ((x ** b) * Sin(z))` (the distant merge is
  lost, the levels only merge adjacent factors); `x ** a * x ** a` gives `x ** (2 * a)`, `x ** 0.5 * x ** 0.5` gives `x`;
  `(x ** a) ** 2` stays; `x ** a / x ** b`, `x ** a / x`, `x / x ** a` stay; `x ** a / x ** a` gives `1`;
  `(x + y) ** a * (x + y) ** b` gives `(x + y) ** (a + b)`.

### 41.2 L-20: the observed comparison memo admits the predefined operator methods (phase B)

Decision D3 of #741 (approved in principle, independent PR). `ObservedComparisonMemo.HashBinary` refused every binary node whose `Method`
was set; it now refuses only an operator method that is not the predefined operator of the runtime: `IsOrdinaryBinaryArithmetic` (the
`double` power and its `Math.Pow`, the `decimal` arithmetic operators, whose methods the framework attaches itself) and, for a negation,
`IsOrdinaryUnaryNegate`. Both read the provenance first (`ExpressionReflectionProvenance.IsRuntime`): a method that impersonates
`Math.Pow` or a `decimal` operator is refused before any of its members is read, so the key never hashes or compares it. Unchanged:
conversions, lifted operators, user-defined operators, `Quote` and `Throw` refuse the key; the strict key (oriented, parameters by
reference, constants by exact bits), the 511-node budget and the user-code counter are those of P15.

| Measure (`S5_SWITCHES=MultiplicativeCallGroupsDisabled`, `l16c`) | n = 8 | n = 12 | n = 16 |
|---|---:|---:|---:|
| `master` | 1,036 | 16,400 | killed |
| L-20 | 118 | 222 | 358 |

The experiment of §40.1 (`exp/l16-p15-power`) is reproduced: with the multiplicative rule groups switched off, family C goes back to the
quadratic profile of family A. With the groups on (the default), C was already linear (#741): L-20 matters for the chains the normal form
refuses (an observable call, user code reachable, a refused shape), which keep the levels.

Tests: `ExpressionSimplifierObservedPowerMemoTests` (Unit: eligibility table of P9 and P15, predefined and custom operator methods, strict
keys, node budget, family C with and without the memo, reuse in an activated session); `ObservedComparisonMemoKeys_NeverRunImpersonatingOperators`
(Security: traps armed, impersonated `Math.Pow`, `decimal` `op_Addition` and `op_UnaryNegation`, 0 armed call; positive controls). Switch
`ObservedComparisonMemoDisabled` (audits and tests).

### 41.3 L-21: the `Pow` calls (phase C)

- **C1, classification.** `Math.Pow`, `double.Pow`, `MathF.Pow`, `float.Pow` are total floating functions, classified by provenance
  (`ExpressionEffectAnalysis.ClassifyMethod`), never by name: a user method `Pow(double, double)` is observable, a power node over a user
  method is observable. No second list of `Pow` methods is added (D2).
- **C2, conversion.** The three conversion rules (`PowerConvertionNumber1`: `double.Pow` through `IPowerFunctions<double>`;
  `PowerConvertionNumber2`: `Math.Pow`; `PowerConversionMath`: `double.Pow`) share `ConvertPowerCall`, which builds the power node on the
  prepared arguments of the call and runs its rules through `TransformCoreWithPreparedOperands`. The arguments are evaluated once, in the
  same order. `PowerConvertionNumber1` and `PowerConversionMath` match the same method (`double.Pow`): the first one in plan order applies,
  so the second is redundant; both are `protected` members a derived simplifier may see, so they are kept (an owner decision to remove one).
- **C3, effects.** An observable argument makes the call observable; the conversion keeps the evaluations (count and order) of the
  arguments (`PowArguments_KeepTheirEffects`).
- **C4, the `float` calls** stay calls: the conversion rules are declared for `double` only (no `float` power node is built).
- **C5, measure.** `l16j` (`Math.Pow(x0, 2) * Sin(z)`) first call 9 → 7 visits, second call 3; `l16g` first call 9 → 7.

Tests: `ExpressionSimplifierFlattenPowerTests` (`PowMethods_AreClassifiedByProvenanceNotByName`, `PowArguments_KeepTheirEffects`,
`PowCalls_PrepareTheirArgumentsOnce`: the prepared arguments are transformed exactly as often as the operands of the power node,
`PowRepresentations_AreTreatedAlike`: the three representations give the same fixed point after one call).

### 41.4 L-16b: raw fractional and symbolic powers (phases D, E, F)

**Admission (D).** `WalkMultiplicativeTree` admits a raw power whose exponent is not an admissible integer as an atomic leaf when
`IsAdmissibleRawPower` holds: the treatment is on (`MultiplicativeRawPowersDisabled` off), the node is the ordinary `double` power
(`IsOrdinaryBinaryArithmetic`, provenance first), its base is not a composite factor tree (a product, a quotient, a negation or a
power: the chain would cross the factors of a base equal to another factor, `(z / w) * (z / w) ** x`, and lose the merge of the
binary rule, `(z / w) ** (1 + x)`; campaign `gen#2609`) and its whole evaluation is inert (`IsInertAtomicFactor`: base and exponent included),
and the chain admits raw calls (`AdmitsRawCalls`: the preselection of the group is complete, the condition of #741). It is a
restructuring, so an operation that may reach user code keeps the levels (`UserCodeReachable`, PR #732). The analysis prepares it once,
like a raw call (`AccumulateMultiplicativeFactor`); the base of a non-distributable power is never crossed (a fractional power of a
product is not the product of the powers, D4). The integer path is unchanged: a power of an admissible integer exponent still
distributes into `DirectExponents` / `InverseExponents` (D3), bounded by `2^53` (R13). Counter `RawPowerAdmissions`.

**Merges by base (E).** `MergeEqualBasePowers` generalizes `MergeParameterPowers` (mission FLATTEN-SUBCACHE, kept as the path of the
switch) instead of adding a second infrastructure. It runs only when the form holds a mergeable atomic power (an ordinary `double` power
that is not raised, below), once per side of the form after the cancellation of §37.9:

- **Groups.** Parameters by identity (a dictionary; the parameter's own exponent joins its powers), other bases preselected by
  `AtomicParameterSignature` then canonical key (neither is a proof) and compared by `MultiplicationBasesEqual`, the comparison of the
  binary rule, after the user-code guard (read once, before the first comparison) and charged one structural visit each
  (`PowerBaseComparisons`). Only a power is ever compared (two equal atomic factors that are not powers were merged by
  `MergeAtomicFactors`). A group holds at least one power and two occurrences (a power of multiplicity 2, one shared node or two
  copies, is a group of its own: `x ** a * x ** a` gives `x ** (2 * a)`, `(x + y) ** a * z * (x + y) ** a` gives `z * ((x + y) ** (2 * a))`).
- **Exponent (E11).** The integer part (the parameter's exponent, the multiplicity of a non-power factor) first, then each exponent
  times its multiplicity, in the order of the form (`SumGroupExponents`): two pieces by the binary rule from prepared operands; more
  pieces that are distinct parameters and finite constants by one canonicalization of a linear chain (`CanonicalizeAdditiveTerms`, as
  `FlattenAdditiveChain`); any other set by one simplification of the whole sum (its pieces, already prepared, visited once more), so its
  global treatment is the next call's (`(a + b) + (b + c) + (c + d)` gives `a + (d + 2 * (b + c))`; built piece by piece it missed the
  factoring and took two calls).
- **Result (E12).** `base ** exponent` by the power rules from prepared operands (`PowerByZeroOrOne`, `PowerOfConstants`...). A parameter,
  an admissible constant or an admissible tree (an integer power of a parameter, a quotient from a negative exponent) is analyzed in a
  form of its own and absorbed; any other result is an atomic factor in the place of the group's first power. A result that folds to a
  zero, an infinity or a `NaN` enters the raw chain as a special constant before its special-constant checks (it is finished by
  `FinishSpecialProduct`, the binary rules and the `NaN` policy deciding, as the binary merge of the adjacent factors was); elsewhere it
  declines the normalization, the binary rules merging the factors. An integer part beyond `2^53` keeps the factors apart. Counter
  `PowerBaseMerges`.
- **Never (E9, E10, D4, D5).** No merge across the fraction bar (`x ** a / x ** b`, `x ** a / x`, `x / x ** a` stay; equal factors of the
  two sides still cancel by §37.9: `x ** a / x ** a` gives `1`); no power of a power merged with its base (a power entering the form under
  an integer exponent of magnitude above 1, `(x ** a) ** 2`, is recorded in `RaisedPowers`; `(x ** a) ** 2 * x ** a` gives
  `(x ** a) ** 3` as on `master`, never `x ** (3 * a)`); no distribution of a non-integer power over a product (`(x * y) ** a`,
  `((-1) * (-1) * x) ** 0.5` stay); no merge of quotients, of non-finite exponents, of custom operators or of observable arguments.

**Results.**

| Source | `master` | Branch |
|---|---|---|
| `x ** a * Sin(z) * x ** b` (any representation) | `(x ** a) * ((x ** b) * Sin(z))` | `(x ** (a + b)) * Sin(z)` |
| `x * y * x ** 0.5` | `y * (x ** 1.5)` | the same |
| `x ** 0.5 * Sin(z) * x` | `(x ** 1.5) * Sin(z)` | the same |
| `x ** a * y * x ** b * z * x ** c` | `y * (z * (x ** (c + (a + b))))` | `y * (z * (x ** (a + (b + c))))` |
| `x ** a * x ** b * y / x ** a` | `(y * (x ** (a + b))) / (x ** a)` | `y * (x ** b)` |
| `((x ** a * y) / (x ** b * z)) * x ** c` | `(y * ((x ** a) * (x ** c))) / (z * (x ** b))`, two calls | `(y * (x ** (a + c))) / (z * (x ** b))`, one call |
| `x ** (a + b) * y * x ** (b + c) * z * x ** (c + d)` | `y * (z * (x ** (d + (a + (2 * (c + b))))))` | `y * (z * (x ** (a + (d + (2 * (b + c))))))` |
| `(x ** a) ** 2`, `(x ** 0.5) ** 2`, `(x ** 2) ** 0.5` | unchanged | unchanged |
| `x ** a / x ** b`, `x ** a / x`, `x / x ** a` | unchanged | unchanged |

The adjacent merges are the historical ones (`AdjacentPowers_KeepTheHistoricalMerges` compares each with the engine under
`MultiplicativeRawPowersDisabled`).

**Pair rules (F).** The trigonometric pairs of #741 are unchanged: a power of a call is an atomic factor, never offered to a pair rule as
a call (`Sin(x) ** y / Cos(x) ** y` stays, no `Tan(x) ** y`); its merges with the call of the same base are those of the rule
(`Sin(z) * Sin(z) ** a` gives `Sin(z) ** (1 + a)`). The bounds (256 dispatches, 65,536 examinations) and their order are unchanged; L-22
is not touched.

### 41.5 Numeric contracts and security (phases G, H)

**Numeric contracts (G).** A merge never changes the value class the binary rules give: the sum of the exponents and the merged power
are built by the same rules (`AdditionOfConstants`, `PowerOfConstants`, `PowerByZeroOrOne`) from prepared operands, and a result that
folds to a special constant is finished as the binary merge of the adjacent factors was (`FinishSpecialProduct`, R11, the `NaN` policy).
Traces, `master` and branch identical: `x ** 9007199254740992 * y * x ** a` gives `y * (x ** (9007199254740992 + a))` (the integer part
stays below `2^53`, the merge is refused beyond and the binary rules decide); `((-1) * (-1) * x) ** 0.5` stays (no distribution, D4);
`x ** 0.5 * y * x ** 0.5` gives `y * x`, as the adjacent merge; `0 ** a * y * 0 ** b` gives `0`; `x ** (1 / 0) * y * x ** a` gives
`y * (x ** (Infinity + a))`; `0.5 ** x * y * 0.5 ** (2000 - x)` gives the product of `y` by the folded `0` as `master`
(`MergedPowers_FoldedAgain_FollowTheNaNPolicy`, unchanged). The `MergedPowers_EvaluateAsTheHistoricalMerge` table compares the evaluation of
each merge with the engine under `MultiplicativeRawPowersDisabled` on zeros, negatives, `NaN`, infinities, subnormals and `2^53`; the
differential campaign is identical to the reference (41.7).

**Security (H).** The admission reads the provenance before any member of the operator method (`IsOrdinaryBinaryArithmetic`), then the
effects of the whole power (`IsInertAtomicFactor`, which classifies the method by provenance as well: the two guards are redundant on
purpose, mutation B2). A chain that may reach user code keeps the levels (the caller's `UserCodeReachable`, read again before the first
base comparison); each base comparison is charged one structural visit; the sum of the exponents and the merged power are built by the
rules, under the session's budgets. `RawPowerAdmission_NeverAdmitsImpersonatingPowers` (Security): a power node whose method impersonates
`Math.Pow` is never admitted, compared nor merged, its members are read exactly as often as under the historical engine, it is never
invoked and the result is the historical one; the real power is admitted and merged (positive control).

### 41.6 Complexity and performance (phases I, K)

Visits of the transformer, first / second call, and the median time of the first call (`profile <family> <n>`, Release, one process per
point, killed after 120 s; the times were measured with other campaigns running and are indicative, the visits are exact). Columns: `master`
`83a36585`, L-20 (`b7ad6a4e`), L-20 + L-21 (`a32ec202`), final (the branch head).

| Family | n | `master` | L-20 | L-20 + L-21 | Final |
|---|---:|---:|---:|---:|---:|
| `l16c` | 8 | 3 / 3 (0.07 ms) | 3 / 3 (0.06 ms) | 3 / 3 (0.08 ms) | 3 / 3 (0.10 ms) |
| `l16c` | 16 | 3 / 3 (0.11 ms) | 3 / 3 (0.09 ms) | 3 / 3 (0.12 ms) | 3 / 3 (0.12 ms) |
| `l16c` | 128 | 3 / 3 (0.44 ms) | 3 / 3 (0.36 ms) | 3 / 3 (0.57 ms) | 3 / 3 (0.58 ms) |
| `l16c` | 512 | — | — | — | 3 / 3 (3.37 ms) |
| `l16e` | 8 | 1,036 / 1,036 (18.29 ms) | 118 / 118 (2.30 ms) | 118 / 118 (1.74 ms) | 6 / 6 (0.12 ms) |
| `l16e` | 16 | killed | 358 / 358 (7.60 ms) | 358 / 358 (9.62 ms) | 6 / 6 (0.15 ms) |
| `l16e` | 128 | — | 17,158 / 17,158 (1461.58 ms) | 17,158 / 17,158 (407.86 ms) | 6 / 6 (0.43 ms) |
| `l16e` | 512 | — | — | — | 6 / 6 (23.48 ms) |
| `l16g` | 8 | 9 / 1,036 (0.15 ms) | 9 / 118 (0.12 ms) | 7 / 118 (0.13 ms) | 7 / 6 (0.16 ms) |
| `l16g` | 16 | 9 / 262,164 (0.14 ms) | 9 / 358 (0.15 ms) | 7 / 358 (0.14 ms) | 7 / 6 (0.16 ms) |
| `l16g` | 128 | — | 9 / 17,158 (0.43 ms) | 7 / 17,158 (0.47 ms) | 7 / 6 (0.48 ms) |
| `l16g` | 512 | — | — | — | 7 / 6 (3.50 ms) |
| `l16j` | 8 | 9 / 3 (0.10 ms) | 9 / 3 (0.11 ms) | 7 / 3 (0.10 ms) | 7 / 3 (0.12 ms) |
| `l16j` | 16 | 9 / 3 (0.13 ms) | 9 / 3 (0.13 ms) | 7 / 3 (0.13 ms) | 7 / 3 (0.16 ms) |
| `l16j` | 128 | 9 / 3 (0.43 ms) | 9 / 3 (0.50 ms) | 7 / 3 (0.57 ms) | 7 / 3 (0.49 ms) |
| `l16j` | 512 | — | — | — | 7 / 3 (1.83 ms) |
| `powdistinct` | 8 | 328 / 144 (3.01 ms) | 328 / 144 (4.16 ms) | 328 / 144 (24.50 ms) | 25 / 25 (0.20 ms) |
| `powdistinct` | 16 | 2,636 / 544 (16.53 ms) | 2,636 / 544 (9.82 ms) | 2,636 / 544 (29.96 ms) | 49 / 49 (0.38 ms) |
| `powdistinct` | 128 | killed | — | — | 385 / 385 (2.56 ms) |
| `powdistinct` | 512 | — | — | — | 1,537 / 1,537 (7.37 ms) |
| `powsame` | 8 | 814 / 151 (11.93 ms) | 814 / 151 (15.81 ms) | 814 / 151 (27.17 ms) | 26 / 13 (0.26 ms) |
| `powsame` | 16 | 5,906 / 559 (46.85 ms) | 5,906 / 559 (63.75 ms) | 5,906 / 559 (96.28 ms) | 50 / 21 (0.51 ms) |
| `powsame` | 128 | — | — | — | 386 / 133 (2.94 ms) |
| `powsame` | 512 | — | — | — | 1,538 / 517 (10.47 ms) |
| `powfrac` | 8 | 302 / 112 (3.44 ms) | 302 / 112 (6.29 ms) | 302 / 112 (4.20 ms) | 24 / 22 (0.24 ms) |
| `powfrac` | 16 | 2,348 / 480 (32.50 ms) | 2,348 / 480 (49.72 ms) | 2,348 / 480 (164.67 ms) | 48 / 46 (0.47 ms) |
| `powfrac` | 128 | killed | — | — | 384 / 382 (4.11 ms) |
| `powfrac` | 512 | — | — | — | 1,536 / 1,534 (11.88 ms) |
| `powcomposite` | 8 | 777 / 21 (22.98 ms) | 777 / 21 (18.64 ms) | 777 / 21 (44.44 ms) | 84 / 14 (0.65 ms) |
| `powcomposite` | 16 | 4,249 / 29 (32.16 ms) | 4,249 / 29 (84.80 ms) | 4,249 / 29 (71.54 ms) | 172 / 22 (1.44 ms) |
| `powcomposite` | 128 | killed | — | killed | 1,404 / 134 (9.30 ms) |
| `powcomposite` | 512 | — | — | — | 5,628 / 518 (12.86 ms) |
| `powmixed` | 8 | 3,398 / 472 (43.69 ms) | 535 / 128 (18.76 ms) | 535 / 128 (7.86 ms) | 19 / 10 (0.27 ms) |
| `powmixed` | 16 | killed | 4,428 / 280 (100.73 ms) | 4,428 / 280 (93.95 ms) | 43 / 12 (0.49 ms) |
| `powmixed` | 128 | — | — | — | 379 / 50 (5.23 ms) |
| `powmixed` | 512 | — | — | — | 1,531 / 178 (10.68 ms) |
| `powcalls` | 8 | 51 / 284 (0.40 ms) ¹ | 51 / 284 (0.36 ms) ¹ | 35 / 284 (0.28 ms) ¹ | 34 / 13 (0.35 ms) |
| `powcalls` | 16 | 99 / 964 (0.83 ms) ¹ | 99 / 964 (0.60 ms) ¹ | 67 / 964 (0.51 ms) ¹ | 66 / 21 (0.67 ms) |
| `powcalls` | 128 | 771 / 50,804 (3.06 ms) ¹ | 771 / 50,804 (3.18 ms) ¹ | 515 / 50,804 (3.34 ms) ¹ | 514 / 133 (18.70 ms) |
| `powcalls` | 512 | — | — | — | 2,050 / 517 (20.55 ms) |
| `powexp` | 8 | 1,477 / 207 (21.47 ms) | 1,477 / 207 (148.60 ms) | 1,477 / 207 (21.51 ms) | 59 / 40 (0.77 ms) |
| `powexp` | 16 | 8,369 / 671 (62.59 ms) | 8,369 / 671 (245.97 ms) | 8,369 / 671 (88.84 ms) | 115 / 64 (1.44 ms) |
| `powexp` | 128 | — | — | — | 899 / 400 (9.62 ms) |
| `powexp` | 512 | — | — | — | 3,587 / 1,552 (44.78 ms) |
| `powint` | 8 | 1 / 1 (0.08 ms) | 1 / 1 (0.09 ms) | 1 / 1 (0.10 ms) | 1 / 1 (0.09 ms) |
| `powint` | 16 | 1 / 1 (0.16 ms) | 1 / 1 (0.18 ms) | 1 / 1 (0.17 ms) | 1 / 1 (0.19 ms) |
| `powint` | 128 | 1 / 1 (1.57 ms) | 1 / 1 (3.16 ms) | 1 / 1 (17.40 ms) | 1 / 1 (4.66 ms) |
| `powint` | 512 | — | — | — | 1 / 1 (11.19 ms) |
| `atomequal` | 8 | 45 / 3 (0.28 ms) | 45 / 3 (0.33 ms) | 45 / 3 (0.33 ms) | 45 / 3 (0.29 ms) |
| `atomequal` | 16 | 93 / 3 (0.51 ms) | 93 / 3 (0.61 ms) | 93 / 3 (0.59 ms) | 93 / 3 (0.55 ms) |
| `atomequal` | 128 | 765 / 3 (7.24 ms) | 765 / 3 (4.65 ms) | 765 / 3 (21.54 ms) | 765 / 3 (6.07 ms) |
| `atomequal` | 512 | — | — | — | 3,069 / 3 (12.97 ms) |
| `atomdistinct` | 8 | 17 / 17 (0.34 ms) | 17 / 17 (0.37 ms) | 17 / 17 (0.38 ms) | 17 / 17 (0.33 ms) |
| `atomdistinct` | 16 | 33 / 33 (0.62 ms) | 33 / 33 (0.74 ms) | 33 / 33 (0.51 ms) | 33 / 33 (0.63 ms) |
| `atomdistinct` | 128 | 257 / 257 (3.98 ms) | 257 / 257 (28.23 ms) | 257 / 257 (1.91 ms) | 257 / 257 (2.34 ms) |
| `atomdistinct` | 512 | — | — | — | 1,025 / 1,025 (9.84 ms) |

¹ Not a fixed point after one call (`powcalls` on `master`: the converted powers merge in the second call).

- **L-20 alone** takes the families E and F from the exponential (`master`: 16,400 visits at n = 12, killed at 16) to the quadratic
  profile of family A (358 at 16, 17,158 at 128); **L-21** removes the second preparation (9 → 7 visits); **L-16b** makes E to I
  constant (6 visits from n = 4 to 512, both calls) and the power families linear.
- The families of #741 (`l16a` to `l16d`, `atomequal`, `atomdistinct`, `atomfar`, `topcall`) keep their visits exactly; `powint` (integer
  powers, D3) takes one visit at every size.
- Control families of the previous missions (`gffactors`, `gfpow`, `dualquot`, `dualfactored`, `p3grow`, `scfactneg`, `scneg`, `scalt`,
  `r16coef`, `pairsin`, `pairmatch`, `p3call`, n = 4 to 128): the same visits, first and second call, at every size both engines
  finished within the time limit (a point killed on one side only was a time limit under the load of the campaigns).
- Complexity (I): one walk of the chain, one dictionary per side for the parameters, one sort of the canonical keys of the candidate
  powers (`O(p log p)`), comparisons only within runs of equal keys, one sum of exponents per group (linear canonicalization or one
  simplification of the sum), one merged power per group. No cache is added (D6); the memo of the flatten rules is unchanged.

### 41.7 Campaigns (phase L)

Campaigns of the reference contract (`gm/launch.ps1`, reference switch `MultiplicativeRawPowersDisabled`, the branch head against the same
head with L-16b off; `master` `83a36585` as the stability baseline, run of #741):

| Campaign | `master` (#741) | Branch |
|---|---:|---:|
| Stability, cases not stable after one call | 50 (0 cycle) | 47 (0 cycle) |
| Stability, new multi-pass cases | — | 0 |
| Stability, cases fixed | — | 3 (`(2 * (2 ** a))` family: `2 ** (1 + a)` in one call) |
| Stability with bound parameters | 50 | 47, 0 new |
| Convergence (71,130 + 2 cases), `fixed@2` / `fixed@3` / `fixed@4` | 40 / 9 / 1 | 37 / 9 / 1 |
| Differential (4,000 seeds × 7 types), `double` same / rounding / signedZero / extreme / VALUE | 302 / 28 / 11 / 230 / 1 | identical |
| Effects (4,000 seeds) | 3,999 same, 1 VALUE | identical |
| Termination (66,270) | all normal | identical |
| `NaN` policies (math, trust, aggregate, permissive) | 40 / 9 / 1 each | 37 / 9 / 1 each |

Reference contract (branch against L-16b off): 30 first results differ, all fixed points, no new error. They are:
- the families `powsame`, `powcomposite`, `powcalls`, `powexp`, `powmixed`: the distant powers are merged (exponents in source order,
  the levels gave the reverse order);
- `gen#754`, `gen#1406`, `gen#3779`: the form `master` gives when the power is a parameter (`-(-c / w)`, `-1E+300 * w`; convention
  §37.7, an atomic power is a factor like a parameter);
- `gen#1602`: the form `master` gives for the same source with `1 ** w` folded (the factored sum `(1E-300 + …) * (x - y)` is not reached);
- `gen#759` (and `nested#501` in termination): `0`, by R11 (`w / (x / (0 ** z * y))`: the zero power is a factor of an admitted chain,
  as `(y - y) * z` already is on `master`);
- `gen#2432`, `gen#2475`, `effects#3191`: the special constant finishing (`-(z / 0)` gives `-(Infinity * z)`);
- `gen#2708`: `-0` instead of `0` (`0 ** x * (-1 * y)`: the sign of the product is kept, signed zero);
- `effects#787`: `NaN`, the value of the source, instead of `-0` (an `ieee` / `extreme` difference fixed).

The functional cases J: `gen#1554` (`-(z ** (1E+300 + x))`), `nested#2106`, `gen#402`, `nested#2586`, `nested#2763`, `diff#3627` give the
results of `master`; `gen#3666` is unchanged (`fixed@2`, the K bound is not widened).

### 41.8 Mutations (phase M)

`mutations-power.ps1`: one mutant at a time in a detached worktree of the branch head, the targeted Unit and Security classes run in
Release (`ExpressionSimplifierFlattenPowerTests`, `ExpressionSimplifierObservedPowerMemoTests`, the comparison-memo, flatten and provenance
classes).

| Mutant | Unit | Security |
|---|---|---|
| P1 L-20: every operator method refused again (`master`) | detected (6) | detected (1) |
| P2 L-20: binary provenance not checked | detected (2) | detected (1) |
| P3 L-20: unary provenance not checked | detected (2) | detected (1) |
| C1 L-21: `Pow` arguments prepared again | detected (1) | — |
| B1 L-16b: raw powers refused again | detected (4) | detected (1) |
| B2 L-16b: raw power provenance not checked | survives ² | survives ² |
| B3 L-16b: raw power effects not checked | detected (1) | — |
| B4 E9: raised powers merged with their base | detected (1) | — |
| B5 E10: the two sides merged | detected (2) | — |
| B6 L-16b: user-code guard of the comparisons removed | survives ³ | survives ³ |
| B7 L-16b: base comparisons not charged | survives ⁴ | survives ⁴ |
| B8 special merges refused in the raw chain | detected (2) | — |
| B9 special merges kept in rebuilt forms | detected (1) | — |
| B10 exponent sums never canonicalized as a linear chain | survives ⁵ | — |
| B11 composite exponent sums not simplified as a whole | detected (1) | — |
| B12 repeated power of one node not merged | detected (1) | — |
| B13 bases not compared (key only) | detected (1) | — |
| B14 integer part not bounded | survives ⁶ | — |
| B15 merged power prepared again | survives ⁵ | — |
| B16 non-power members not grouped (parameters only) | detected (1) | — |
| B17 historical switch ignored | detected (1) | — |
| B18 composite bases admitted | detected (1) | — |
| B19 merged power appended (place lost) | detected (1) | — |

² Redundant guard: `IsInertAtomicFactor` classifies the method by provenance too and refuses the impersonated power first; the two
checks are kept (defense in depth, provenance before any member read). ³ The bases compared are inert atomic factors (`IsInertAtomicFactor`), and a restructuring chain is
admitted only when no user code is reachable (`WalkMultiplicativeTree`), so the read before the first comparison is defense in depth that
no test isolates. ⁴ No observable control
isolates one structural visit per comparison (any control tree changes the merges); the count is tested (`PowerBaseComparisons`), the
charge is read in the code. ⁵ Cost only: the linear canonicalization and the single preparation are fast paths, the result is the same
and stays linear (`ExponentSums_AreLinear`, `LongProductsOfRawPowers_AreTreatedOnce` bound the growth, not the constant). ⁶ Equivalent in
output: a refused merge leaves the binary rules, which give the same `x ** (2^53 + a)`; the bound keeps the integer part exact.
Since the review (§41.10) B7, B10, B14 and B15 are detected (cost and exactness tests); B2 and B6 stay defense in depth.

### 41.9 Limits and decisions

**Limits kept (owner arbitration requested; decided by the review, §41.10: D1, D2 accepted, D3 both declarations kept, D4 kept).**
- **Zero power factor (R11).** `w / (x / (0 ** z * y))` gives `0` (`master`: `w / (x / 0)`): the zero power is now a factor of an admitted
  chain, finished by R11 as `(y - y) * z` already is on `master` (`gen#759`, `nested#501`). Consistent with R11, but a new reach of it.
- **Signed zero.** `0 ** x * (-1 * y)` gives `-0` (`master`: `0`, `gen#2708`): the sign of the product is kept.
- **Pre-existing residue reached by powers.** `-(-c / w)` (`gen#1406`) is the form `master` gives with a parameter `w`; the double negation
  over a negative coefficient is a finalization residue of `master` (S5A-05 family), now reached with an atomic power as well.
- **Redundant rule.** `PowerConvertionNumber1` and `PowerConversionMath` match the same `double.Pow`; the second never applies. Both are
  `protected`; removing one is an API decision.
- **Not done (out of scope).** No merge across the fraction bar (`x ** a / x ** b`), no distribution of non-integer powers, no merge of
  powers of powers, no `Sin ** y / Cos ** y` pair, no `float` power node, no new general cache (D6); L-22 and `gen#3666` untouched.

### 41.10 Review of #742 (mission FLATTEN-POWER-REVIEW)

The review of `c0a26a93` found two defects of the merge of the powers of one base (R2, R4), one cost defect (R1), one stability gap
(C7), and asked for decisions on four numeric or API points (D1–D4) and for the characterization of the composite bases (D5). Every
change below is in `ExpressionSimplifier.MultiplicativeFlatten.cs`; the counters are in `FlattenAdmissionStatistics`; the tests are
`ExpressionSimplifierFlattenPowerReviewTests` (`S5-Audit`).

**R2: one merge per form.** `FlattenMultiplicativeChain` merged the powers of one base (`MergeEqualBasePowers`, special constants
allowed) and then rebuilt the form with `BuildMultiplicativeNormalForm`, which merged it again (special constants refused). The second
pass met the occurrences `MergeAtomicFactors` had kept apart at the `2^53` bound and merged them with the merged power, rounding the
multiplicity (`(x + y) ** (2^53) * Sin(z) * (x + y) * (x + y) ** a` gave `((x + y) ** (2^53 + a)) * Sin(z)`, `2^53 + 1` lost). The
classification and the reconstruction are now two methods: `MergeEqualBasePowers` classifies and merges, `RebuildMultiplicativeNormalForm`
only reads the form. The raw chain and the special finishing (`FinishSpecialProduct`) merge once then rebuild (`RebuildMergedForm`); the
other callers of `BuildMultiplicativeNormalForm` (rebuilt forms, refused chains, the power of a chain) merge once with special constants
refused, as before. No fixed-point loop: one classification per form (`PowerMergeClassifications`, tested on six shapes). Under the
historical switch (`MultiplicativeRawPowersDisabled`) the reconstruction keeps `MergeParameterPowers`, the engine before L-16b.

**R4: exactness around `2^53`.** Three paths could round an integer multiplicity:
- the second pass of R2 (above);
- the residual occurrences of a base: an occurrence `MergeAtomicFactors` left apart was a member of no group, because two non-power
  members were never compared (`GroupEqualBases` skipped the pair); the residual occurrence then stayed beside the merged power, and the
  next call merged them (`x ** (2^53) * x * x ** a` gave `x ** (2^53) * x ** (1 + a)`, then `x ** (2^53 + a)`, `2^53 + 1` rounded). Every
  member of a class that holds a power is now compared, so the residual occurrence joins its group, and the bound of the integer part
  (`member.Multiplicity > 2^53 - integerPart`, B14) refuses the group as a whole;
- the constants of the exponents: `x ** (2^53) * x ** (1 + a)`, the form a call leaves, summed `2^53 + 1 + a`. The walk of the exponent
  pieces (R1) adds the magnitudes `ceil(|c|)` of the finite constants up to `2^53` (and the integer part); beyond `2^53` the group keeps
  its factors apart (`ExponentExactnessRefusals`). A constant beyond `2^53` itself (`1E+300`, gen#1554) is not counted: it is not an
  integer multiplicity, and its sum is the rounding of the binary rule (E6).

The oracle is exact: at a base of `-1` (`x = -1`, `y = 0`, `Cos(π) = -1`) and integer values of the symbolic exponents, every source
and result evaluates to `(-1) ** n`, `n` computed with `BigInteger`; twelve shapes (parameters, sums, calls, quotients, one or several
symbolic exponents, `2^53 - 1`, `2^53`, `2 * 2^53`) are fixed points after one call and keep the parity.

| Source | `master` | `c0a26a93` | Review |
|---|---|---|---|
| `x ** 2^53 * x * x ** a` | `x ** (2^53 + a)` ¹ | two calls, `x ** (2^53 + a)` ¹ | `(x ** 2^53) * (x ** (1 + a))`, stable |
| `(x + y) ** 2^53 * Sin(z) * (x + y) * (x + y) ** a` | kept apart | `((x + y) ** (2^53 + a)) * Sin(z)` ¹ | kept apart, stable |
| `(x + y) ** 2^53 * (x + y) * (x + y) ** a / (x + y)` | `(x + y) ** (2^53 + a)` | same | same, one call, exact |
| `x ** (2^53 - 1) * x * x ** a` | `x ** (2^53 + a)` | same | same (exact) |

¹ `2^53 + 1` rounded to `2^53`, the parity of the multiplicity lost. On `master` the binary rules merge the adjacent occurrences in the
first call; the review keeps those factors apart instead (an owner-visible correction of exactness, no change of a numeric policy).

**R1: the walk of the exponents.** `SumGroupExponents` collected every term of the exponents before deciding whether the sum was linear,
and charged nothing for the sums it entered. `WalkExponentPieces` is one iterative walk of the pieces (the integer part, then each
exponent or `m * e`) through the ordinary sums, differences and negations:
- each node is counted and charged one structural visit (the sums included) and `ExponentTermVisits`;
- the walk stops at `ExponentWalkMaxNodes` (`4 * MultiplicativeChainMaxLeaves`) nodes (`ExponentWalkRefusals`): the group keeps its
  factors apart; the logical size of a shared exponent is never developed (a DAG of `2^20` leaves is refused after 4,096 visits; through
  the engine the input validation refuses it first);
- the collection of linear terms (distinct `double` parameters and finite constants) stops at the first term that is not linear: a shared
  sub-sum, a repeated parameter, any other node (`ExponentLinearTerms` counts what was collected); the walk goes on only for the
  exactness of the constants (R4), collecting nothing more;
- a linear sum is canonicalized once (`ExponentLinearSums`), any other sum is prepared as a whole, two pieces are one binary sum of
  prepared operands.

**C7: reintegration of the merge results.** A merge whose result is not a power of the base (`Sin ** a * Sin ** (1 - a)` gives
`Sin`) or whose analysis produces atomic factors is offered once to `MergeAtomicFactors` and to the pair rules of #741
(`MergeAndPairAtomicFactors` with the chain's root), so `Sin ** a * Sin ** (1 - a) / Cos` gives `Tan` in one call (`c0a26a93`: two calls),
as the engine before L-16b. One round only (`PowerMergeReintegrations`): a pair result is not merged again with a power of its base.

**R3: provenance of the raised powers (kept, documented).** The raised mark is per class (`RaisedPowers` holds the power node, not its
occurrences): when a power also occurs raised (`(x ** a) ** 2`), its simple occurrences join it as integer multiplicities and are never
merged with another power of the base. Given up: `x ** b * x ** a * (x ** a) ** 2` gives `(x ** b) * ((x ** a) ** 3)` whatever the order
(`master` gave `(x ** (a + b)) * ((x ** a) ** 2)` when `x ** b` and `x ** a` were adjacent, a form of the association). Both forms have
two factors; the values are equal on the finite domain; tracking the provenance per occurrence would only restore an order-dependent
merge. Pinned by `RaisedPowers_KeepTheirClassWhateverTheOrder` (thirteen shapes, quotients included).

**D1 (zero powers), accepted.** `w / (x / (0 ** z * y))` gives `0` under every `NaNFoldingMode` (`+0` bits): the historical
`PowerOfZeroOrOne` folds `0 ** z` to `0` for every `z`, and the chain finishes it as R11 finishes `(y - y) * z`. This is the algebraic domain
of `master`; no IEEE-754 claim for `z ≤ 0`; `PowerOfZeroOrOne` is not changed and the finishing is not generalized.

**D2 (signed zeros), accepted.** `0 ** x * (-1 * y)` gives `-0` (bits of `-0.0`), `1 / (0 ** x * (-1 * y))` gives `-Infinity * (1 / y)`;
two negative coefficients give `+0`. The sign is that of the coefficient (S3 `signedZero` latitude): the source is `-0` for `y > 0`.

**D3 (redundant rule), kept with both declarations.** `PowerConvertionNumber1` (`[ExpressionCallSignature(typeof(double), "Pow")]`) and
`PowerConversionMath` match the same `double.Pow` call; the second is never reached. Its candidacy is part of the dispatch plan inventory
pinned by `ExpressionSimplifierDispatchOrderTests` (the full ordered list, `Number1` before `PowerConversionMath`), an existing test that is
not wrong; removing the attribute would change that observable inventory. Both protected methods are kept, the redundancy stays recorded
in the TODO S5 ledger (`DUPLICATE_DISPATCH`); the removal of the candidacy is left to the owner with the inventory test.

**D4 (`-(-c / w)`), kept.** The form `master` gives for a parameter `w` (gen#1406); the finalization residue (S5A-05 family) is not in
the scope of the review.

**D5 (composite bases), refusal kept; residual domain.** A power of a product, a quotient or a negation is an atomic factor of the chain,
but its bare base is a composite factor that the chain crosses: an occurrence of the bare base adjacent to the power is merged by the
binary rules as before L-16b (gen#2609: `(z / w) * (z / w) ** x` gives `(z / w) ** (1 + x)`), a separated bare occurrence stays apart (as
before L-16b), and two powers of one composite base merge by base wherever they stand (`(a * b) ** y * Sin(z) * (a * b) ** w` gives
`((a * b) ** (y + w)) * Sin(z)`). Families J (long chains ending with `(a * b) ** 0.5 * Sin(z)`, quotient and negation variants, the three
representations `**`, `Math.Pow`, `double.Pow`) give the results of the engine before L-16b (`CompositeBases_KeepTheHistoricalDomain`).

**Campaigns.** The campaigns of §41.7 were run again on the review head (`gm/launch.ps1`, reference switch `MultiplicativeRawPowersDisabled`,
`-Nan`), against the run of `c0a26a93`:

| Campaign | `c0a26a93` | Review |
|---|---:|---:|
| Stability, `fixed@2` / `fixed@3` / `fixed@4` (0 cycle, 2 `error@1` resource refusals) | 37 / 9 / 1 | 37 / 9 / 1 |
| Stability with bound parameters | identical | identical |
| Convergence, s5 (canon, comparer, differential, effects, S3, termination) | 17 / 0 / 1 / 1 / 1 / 0 anomalies | identical, the same cases |
| `NaN` policies (math, trust, aggregate, permissive) | 37 / 9 / 1 each | identical, the same anomalies |
| Signs | 0 | 0 |
| Reference contract (branch against L-16b off) | 30 first results differ | the same 30, the same results, + 15 |

The 20 additional cases of the review are the four new profile families (5 sizes each), which enter the convergence corpus; the 15 new
reference differences are those families: `powearly`, `powlate`, `powshared` (exponents in source order, and `3 * (y4 + z)` for the shared
sub-sum where the levels gave `y4 + (z + (y3 + (2 * (y4 + z))))`), and `powbig` (`(x0 ** 2^53) * (x0 ** (2 + Σ y))` where the levels round
`x0 ** (2^53 + Σ y)`). Since the historical engine is untouched by the review and the 30 differences are identical, the first results of
the corpus are those of `c0a26a93`: no expression of the corpus (71,160 cases before the new families) reaches the shapes R2, R4 and C7 change. gen#1554, nested#2106,
gen#402, nested#2586, nested#2763, diff#3627, gen#2609, effects#787 (`NaN`), gen#1406, gen#2708 are unchanged; gen#3666 stays out of scope.

**Cost.** Profiles of `prof.ps1` (one process per point, 120 s limit), first / second call transformation visits and structural visits:
- every family of §41.6 (`l16a` to `l16j`, `l16eL` to `l16fB`, `atom*`, `topcall`, `pow*`) has the transformation visits of `c0a26a93` up to
  512 factors (`l16e`: 6 / 6 at every size); the structural visits are equal except `powexp` (+2.9 % at 512: the sums of the exponents are
  charged now, R1) and `powfrac` (+2, constant);
- the control families of the previous missions (`gffactors`, `gfpow`, `dualquot`, `dualfactored`, `p3grow`, `scfactneg`, `scneg`, `scalt`,
  `r16coef`, `pairsin`, `pairmatch`, `p3call`) keep their visits at 8 to 64 (`dualquot` 64 exceeded the time limit of the run under load, its
  visits at 8–32 are equal);
- the new families (first / second call transformation visits, structural visits of the first call):

| Family | 8 | 64 | 256 | 512 |
|---|---:|---:|---:|---:|
| `powearly` | 40 / 14 (502) | 264 / 70 (3,950) | 1,032 / 262 (17,790) | above the leaf bound ¹ |
| `powlate` | 40 / 14 (494) | 264 / 70 (3,788) | 1,032 / 262 (16,430) | above the leaf bound ¹ |
| `powbig` | 26 / 13 (412) | 194 / 69 (3,700) | 770 / 261 (16,724) | above the leaf bound ¹ |
| `powshared` | 76 / 129 (856) | 580 / 4,497 (6,880) | 2,308 / 67,089 (29,552) | above the leaf bound ¹ |

¹ At 512 these families have 1,025 or 1,026 leaves, beyond `MultiplicativeChainMaxLeaves` (1,024): the chain is refused and the levels
treat it (`powlate` 733,174 visits; `powearly` and `powshared` beyond the 120 s limit). This is the bound of #740: `powsame` at 513
(1,026 leaves) takes 734,143 visits on `c0a26a93` and on the review alike. Below the bound the first call is linear, the position of
the non-linear exponent (`powearly`, `powlate`) changes nothing, and the shared sub-sum of `powshared` is walked once per occurrence,
never developed. The second call of `powshared` grows quadratically (129 → 67,089 from 8 to 256): its input is a power whose exponent
is the right comb `1 + (y1 + (… + (yn + n * (s))))`, and that cost is the additive chain's, not the merge's: the sum alone, with its
factored last term, takes the same transformation entries on `master`, `c0a26a93` and the review (55 for 9 terms, 56 as an exponent).
Recorded as **L-23** (open, additive, out of scope).

**Tests** (`ExpressionSimplifierFlattenPowerReviewTests`, 14): the walk charges each node and stops collecting at the first refusal (first,
middle, last piece), never develops a shared exponent (a DAG of `2^20` leaves stops at 4,096 visits) and its bound is inclusive (R1); the
linear path is taken once and each exponent parameter is transformed once (B10); one classification per form on six shapes (R2); the
residual occurrences join their group (R4); twelve exact BigInteger oracles around `2^53` (R4, B14); the reintegration of the merge
results in one call (C7); the raised powers on thirteen shapes (R3); the zero powers under every `NaN` fold mode (D1); the exact bits of the
signed zeros (D2); the composite bases on three representations (D5); the charge of the base comparisons, fitted exactly on four sizes
(one visit beyond `RuleCandidatesEqual`, B7); no transformation of the operands after the merged power is entered (B15).

**Mutations.** `fpr/mutations-review.ps1`: the 23 power mutants of §41.8 with the patterns of the review head, and 12 mutants of the review.

| Mutant | Unit | Security |
|---|---|---|
| P1, P2, P3 (L-20) | detected (6, 2, 2) | detected (1 each) |
| C1 (L-21) | detected (1) | — |
| B1, B3, B4, B5, B8, B9, B11, B12, B13, B16, B17, B18, B19 | detected | B1 detected |
| B2 raw power provenance not checked | survives (defense in depth, ² of §41.8) | survives |
| B6 user-code guard removed | survives (defense in depth, ³ of §41.8) | survives |
| B7 base comparisons not charged | **detected** (1, was surviving) | — |
| B10 linear path disabled | **detected** (1, was surviving) | — |
| B14 integer part not bounded | **detected** (2, was surviving) | — |
| B15 merged power prepared again | **detected** (2, was surviving) | — |
| R1a walk nodes not charged | detected (3) | — |
| R1b no node bound | detected (2) | — |
| R1c shared sums not refused | detected (1) | — |
| R1d non-linear terms accepted | detected (1) | — |
| R1e repeated parameters accepted | detected (2) | — |
| R1f collection continued after a refusal | detected (1) | — |
| R2a second classification restored | detected (2) | — |
| R4a exponent constants not bounded | detected (1) | — |
| R4b residual non-power members not compared | detected (2) | — |
| C7a merge results not reintegrated | detected (1) | — |
| C7b reintegration without the pair rules | detected (1) | — |
| C7c analyzed results not reintegrated | detected (1) | — |

33 of 35 detected (the power mutants: 21 of 23, 17 before the review). B2 and B6 are guards kept as defense in depth, as decided.

Inherited mutations, run again on the review head with their own scripts (`gm/mutations4.ps1`, `gm-groups/mutations-review3.ps1`):
- #740 (39): 38 detected, as in its final run; `F6` was already not applicable there (its helper was removed by R16); `M18` and `M22`
  needed one more line of context (the review's `MergeEqualBasePowers` and `GroupEqualBases` repeat their lines) and are detected; `M13`
  is now detected by Security as well;
- #741 (28): 26 detected, the two equivalent mutants `G6` and `R2b` survive as before; `G20` is now detected by Security as well.

**Not done (out of scope, unchanged).** L-22, a composite-base architecture (L-16c), merges across the fraction bar, the distribution of
fractional powers, general merges of nested powers, a negative-base policy, SIGN-QC, scfactneg, L-17 (gen#3666), L-19, L-11, L-12, L-18
unlimited, L-23, the sign normalizations, the comparer, any new general cache; no historical numeric policy changed.

## 42. Convergence of the finishing (mission M1 — CONVERGENCE)

Branch `fix/expression-simplifier-convergence`, base `master` `9c24820f` (the merge of #743, whose code is that of `2cdb1a70`). The audit
of #743 (`GlobalFactoringAudit.md` §B.2) found 47 cases of the corpus not stable after one call and three root causes, none a value,
effect, safety or termination defect: R1 the coefficient of a binary factoring left unfinished by K (25), R2 the `/ 1` of a
special-constant division (19), R3 the reciprocal prepared from `x ** -1` treated as an opaque term (3). This mission removes R2 and R3,
takes back the validated prototype KM for R1 (decision D-1), and rewrites the walk of K as one charged walk (L-19). No new structure,
cache, provenance infrastructure or fixed-point loop (option A of the brief); every change is a local finishing of an existing
responsibility, and each one has an internal switch that restores the engine of `master`.

### 42.1 R2 — the unit divisor after a special constant

**Cause.** `(1 / 0) / (-1 / x)`: `DivisionOfConstants` folds `1 / 0` into `Infinity`; `DivisionOfDivision` builds `(Infinity * x) / 1`
and hands it to `FinishDivision`, which declines to finish a rebuilt operand holding a non-finite constant (`FinishesRebuilt`, the
guard of #741 "never net a special constant", kept). The division keeps its divisor `1`; the next call's `DivideWithZeroOrOne`
removes it.

**Change.** When `FinishDivision` declines and the divisor is the constant `1` (`NumericValueEquals`), it applies `DivideWithZeroOrOne`
to the division it built (a rule of the same node, on operands already prepared; no re-preparation of the special constant). Only for the
built-in engine (`StabilizesRebuiltForms`); `HoldsSpecialConstant` is unchanged. Switch: `UnitDivisorFinishingDisabled`.

**Result.** The 18 cases `(a / 0) / (-1 / d)` and nested#3140 give `-(±Infinity * d)` in one call. A divisor other than `1`
(`(1 / 0) / (2 / x)`), `NaN` (`(0 / 0) / (-1 / x)`) and a non-constant divisor keep their historical results.

### 42.2 R3 — reciprocals prepared from negative powers

**Cause.** `x ** -1 + x ** -1` is admitted as a factorable chain (a power of a parameter by a finite constant); its terms are prepared
by `PowerByZeroOrOne` into `1 / x`, a quotient that the term analysis classified as `Opaque` (only parameters, products, powers and
calls are monomials), so phase A merged nothing.

**Choice.** The brief's order of preference: recognize the prepared nature first. The term analysis recognizes the reciprocal `1 / d`
(`AdditiveTermFamily.Reciprocal`: `double`, numerator exactly `1.0`, a non-constant mergeable denominator, ordinary division) as a monomial
of phase A; `MergeIdenticalMonomials` merges it with the identical terms and multiples of its chain and `BuildMergedMonomial` rebuilds
`c / d`. Phase B (`FactoringAnalysis`) is not offered reciprocals, so the linear quotients stay the business of their families (§15,
§16), the factoring is unchanged and no admission is restricted (the refusal of raw negative powers, the last option of the brief, was
not needed). Switch: `ReciprocalMergeDisabled`.

**Result.** `x ** -1 + x ** -1` → `2 / x`, `x ** -1 + x ** -1 + y` → `y + (2 / x)`, `x ** -1 + y ** -1 + x ** -1` →
`(1 / y) + (2 / x)` in one call; `x ** -1 + x ** -1 + x ** -1` → `3 / x` (the historical fixed point was `(1 / x) + (2 / x)`). Unchanged:
`x ** -1 - x ** -1` (`0`, an S3 identity of the default policy), `x ** -1 + 1 / x`, `2 * x ** -1 + 3 * x ** -1`, `x ** -2 + x ** -2`,
`Math.Pow(x, -1) + x ** -1` and `x ** -0.5 + x ** -0.5` (already one call), `2^53 / x + 1 / x` (an inexact sum of coefficients keeps the
terms apart), `x ** -1 + 0 ** -1`, `NaN` coefficients, `1 / x + a / x`, `2 / x + 3 / x`, integer division.

### 42.3 KM — small inert composite terms of K

**Cause.** `2 * sin(x) + 2 * (1 + sin(x))`: the levels factor `2 * (Sin(x) + (1 + Sin(x)))` and hand the coefficient to K
(`CanonicalizeFactoredCoefficient`), whose walk refused any term that is not atomic; the next call ordered and merged it.

**Change (decision D-1).** A term that is neither atomic nor a constant call is admitted when it is a small inert composite term
(`IsCompositeCoefficientTerm`): at most `ExtractionNodes - 1` nodes of the domain of `HasFewExtractionNodes` (parameters, constants,
ordinary arithmetic, ordinary negation, static calls of runtime methods, provenance read first), proven inert by the effect analysis, and
never while user code is reachable in the operation. A coefficient holding one is canonicalized with `AdditiveFactoring.Monomials` only:
ordered, constants aggregated, identical monomials merged, opposite terms cancelled; the common factors are not searched and the power
switch to `CommonFactors` is skipped. **Sub-sum guard.** A composite product or quotient whose sum factor is structurally equal
(`StructuralEqualsRaw`, no user code) to an addition of the coefficient spine refuses the admission: the merge would flatten the sub-sum
and lose the factor (`(a + b) + y * (a + b)` keeps its factoring into `(1 + y) * (a + b)`). Switch: `CompositeCoefficientTermsDisabled`.

**Not done.** No common-factor search in composite coefficients (D5: the remaining R1 cases need one and belong to M2); a repeated
composite quotient is an opaque monomial, ordered and not merged (`2 * (z / (a + b)) + 2 * (1 + z / (a + b))` keeps two calls, at the
same fixed point).

**diff#3627 (phase G).** The only differential seed whose class changes: `float`, `same` → `extreme`. Master
`-1f + (y + ((y / -0f) + (z * ((z * (1f + (0f - x))) + (1f + (z * (-1f + x)))))))`, M1 `-1f + (z + (y + (y / -0f)))`, the exact
algebraic value (`(z - x z) z + (1 - (z - x z)) z = z`). The test `KM_Diff3627_IsTheExactValueAndAnExtremeDifferenceOnly` simplifies the
whole source under the default policy, the permissive policy and the three `NaN` fold modes (one result for all) and evaluates both forms
on 15³ points (ordinary, extreme, infinite, `NaN` values): every point is the source's value within float rounding or a point where the
source is not finite while the result is (overflow, `∞ - ∞`), never a finite value that differs; with a user call in place of `z` the
admission does not apply, the user code is not called and the historical result is kept. The acceptance is narrow: it is the
`extreme` latitude of S3 for this exact rewriting, not a widening of S3. One other `float` seed (diff#71) changes its result inside the
`extreme` class (order of a coefficient sum only).

### 42.4 L-19 — one charged walk of the coefficient

**Cause.** Before its bounded K walk, `CanonicalizeFactoredCoefficient` walked each coefficient twice more (`HasAdditiveNegation`,
`CountAdditiveConstants`), recursively, uncharged, over the whole additive spine and occurrence by occurrence on a shared one.

**Change.** `ShapeFactoredCoefficient` decides the `added` condition and the K admission in one iterative walk:
- its first `CoefficientWalkNodes` visits are the historical K walk (same order, refusals and visit count, so
  `FlattenAdmissionStatistics.CoefficientAdmissionVisits` and the pinned tests are unchanged);
- past the K decision it goes on only while `added` is unknown, and stops at the first subtraction, negation or second constant;
- past its bounded part it memoizes the additions it has crossed, by reference, so a shared spine `s_k = s_(k-1) + s_(k-1)` is scanned
  in about `3k` visits (2^40 occurrences: under 160 visits) and never expanded;
- every visit consumes one structural visit (`ConsumeIterativeStructuralVisits`, no stack check: the walk never recurses).

The historical decision is kept: a long coefficient is not refused because it was not fully scanned (a subtraction past the bound still
makes it a coefficient with a negation). When K proved fewer than two constants, `BuildFactoredProduct` does not walk the coefficient
again for `AggregateFactoredCoefficient`. `HasAdditiveNegation` is removed; `CountAdditiveConstants` is kept for the coefficients K does
not decide (derived simplifiers, `decimal`, a declined canonicalization) and now charges its visits. `HasFewCoefficientTerms` is the K
part of the walk (tests and audits). New counters: `CoefficientCompositeAdmissions`, `CoefficientScanVisits`.

### 42.5 L-17 (gen#3666) — deferred to M2

Reduced: `(x * z) + ((x * z) + (2 * (-1 - z)))`. The binary factoring builds the coefficient `(-1 + (0 - z)) + (x * z)`, which holds a
subtraction: `added` is false by design (K canonicalizes sums of added terms only; the signed common factor `z` of `(0 - z) + x * z`
is the next call's). Finishing it needs K over coefficients with negations, i.e. the sign-consistent common-factor search of mission M2,
which no existing mechanism offers to this coefficient. Not attempted (O5).

### 42.6 Prepared operands (phase I)

The paths that build operands handed to a rule without preparing them again, and their finishing, after this mission:

| Path | Entry | Finishing of the rebuilt form |
|---|---|---|
| Reassociation of the levels | `FinishReassociation` | `TransformCoreWithPreparedOperands` when `FinishesRebuilt` |
| Rebuilt products | `FinishProduct` | the same |
| Rebuilt divisions (`DivisionOfDivision`, `PowerByZeroOrOne`) | `FinishDivision` | the same; **R2**: `DivideWithZeroOrOne` when the finishing declines on a divisor `1` |
| `AdditionWithNegate`, `TryAddOppositeProduct`, `TransformKeepingLeadingSubtrahend` | `TransformCoreWithPreparedOperands` | the rules of the node |
| Subtractions (`SubstractionWithAddition`, `SubstractionWithSubstraction`) | `FinishesRebuilt` guard | the rules of the node |
| `Pow` calls (L-21) | `ConvertPowerCall` | `TransformCoreWithPreparedOperands` |
| Power merges (L-16b) | `MergeParameterPowers`, `BuildGroupExponentPieces`, `SumGroupExponents`, `MergePowerGroup` | the same |
| Factorable chains | `FlattenFactorableChain` → `CanonicalizeAdditiveTerms` | phase A (**R3**: reciprocals), phase B |
| Binary factorings | `BuildFactoredProduct` | fold, P3 extraction, K (**KM**, **L-19**), aggregation |

No path prepares a prepared operand again; the three changes act at the finishing that already owned the form.

### 42.7 Results

**Stability** (`gm\launch.ps1 -Steps 'stability,stabilitybind,s5,signs' -Nan`, 71,180 cases, at most 8 passes), cases not stable after
one call, free and bound (identical lists at every step):

| Step | Not stable | Removed | Cases removed |
|---|---:|---:|---|
| `master` `9c24820f` | 47 | — | — |
| R2 | 28 | 19 | the 18 `(a / 0) / (-1 / d)` and nested#3140 |
| R2 + R3 | 25 | 22 | `a^b + c^d` with `b = d = -1` (3) |
| R2 + R3 + KM + L-19 (final) | **17** | 30 | `p3nomatch` n = 3, 4, 6, 8; `p3call` n = 2, 3; `p3calldag` n = 2; gen#2566 |

0 new case and 0 cycle at every step. The projection of #743 (47 - 19 - 3 - 8 = 17) is met exactly; the 8 KM cases are those of the
prototype. The 17 remaining: `p3call` n = 4, 6, 8; `p3calldag` n = 3, 4, 6, 8; `p3callsame` n = 8; `p3grow` n = 6, 8; `p3multi` n = 8;
`p3nested` n = 6, 8; `p3shared` n = 8; `p3sum` n = 8; `p3wide` n = 8; gen#3666, all needing a common factor of a coefficient (M2, D5).

**Other campaigns** (final against `master`): canon, comparer, effects (0 result changed out of 4,001), S3 and signs identical;
differential: 2 results changed out of 4,000, one class change (diff#3627, §42.3); termination: the rule-edge counts move by one or a few
(`DivideWithZeroOrOne` 83 → 82 entries, `SubstractionOfEqualsElements` 36,209 → 36,214), 0 anomaly; convergence: `fixed@2` 37 → 14,
`fixed@3` 9 → 2 (its other cases are the same). `NaN` policies (`nanmath`, `nantrust`, `nanaggr`, `permissive`): 17 not stable each, the same 17 cases as the default policy, free and bound; differential, effects, S3, canon and comparer as under the default policy (diff#3627 the only class change).

**Cost** (`measure`, one process per point, transformation visits of the first call, 32 families × 8 / 64 / 256): 91 of 96 points
identical to `master` (all `l16a` to `l16i`, `powsame`, `powshared`, `powexp`, `pairsin`, `pairmatch`, `scfactneg`, `scneg`, `scalt`,
`gffactors`, `gfpow`, `r16coef`, `dualquot`, `dualfactored`, `p3multi`, `p3nested`, `p3shared`, `p3sum`, `p3wide`, and the resource refusals
at 64 / 256 of the `p3` families, which refuse at the same limit); the five others, at n = 8:

| Family | `master` | M1 | Result |
|---|---:|---:|---|
| `p3call` | 4,221 | 3,913 | same |
| `p3calldag` | 4,694 | 4,538 | the same fixed point, one call earlier (3 instead of 4) |
| `p3nomatch` | 2,217 | 1,966 | converges in one call |
| `p3grow` | 2,656 | 2,691 (+1.3 %) | same |
| `p3callsame` | 2,522 | 3,169 (+26 %) | same (structural visits 74,616 → 114,714) |

The cost of `p3callsame` is KM's: with `CompositeCoefficientTermsDisabled` the branch gives 2,522 transformation and 75,076 structural visits
(the +460 are the charge of L-19). The main engine visits are equal (329); the difference is in the comparer simplifications of the merge of
the 45 admitted coefficients (composite terms compared by the simplifying comparer, `ComparerSimplifications` 1,132 → 1,360): each
factoring is bounded by K (16 terms of at most 31 nodes); `p3callsame` stays multi-pass (its third call extracts `y`, M2). A finer series of
`measure p3callsame n` (actions = visits + rule applications + comparer simplifications) shows a bounded factor, not a change of order:

| n | 2–6 | 7 | 8 | 10 | 12 | 16 | 64, 256 |
|---|---|---:|---:|---:|---:|---:|---|
| master | equal | 3,227 | 4,567 | 8,504 | 17,713 | 57,275 | resource limit (both) |
| M1 | equal | 3,577 | 5,635 | 12,101 | 26,033 | 65,735 | resource limit (both) |
| ratio | 1.00 | 1.11 | 1.23 | 1.42 | 1.47 | 1.15 | — |

The median time is within noise up to n = 12 (n = 8: 61.8 → 64.4 ms; n = 12: 101 → 90 ms) and about +28 % at n = 16 (≈ 175 → 230 ms);
the bytes per operation at n = 8 are +30 %. The 95 other points of the 32 families are equal, within 5 % or lower. Owner decision: accepted
as the cost of KM, or KM limited (for instance to fewer composite terms per coefficient) in M2.

**Tests.** Unit `ExpressionSimplifierConvergenceTests` (11): the 18 R2 cases free and bound against the switched-off fixed point, R2's other
special forms; the R3 variants (one call, the historical fixed point of `3 / x`, the unchanged cases including `2^53` and integer division);
the KM variants (calls, products, quotients, coefficients of a parameter), the repeated quotient, the sub-sum guard and user calls;
diff#3627 under five policies on a value grid; L-19 against the former walks on 4,000 random coefficients, its early stop, a 2^40 DAG,
200,000-addition chains on a 64 KiB stack and its exact charge (`ExpressionResourceBudget.StructuralVisits`). Security
`ExpressionSimplifierConvergenceSecurityTests` (5): no user code called under three policies (user methods, a look-alike of `Math.Sin`, a
runtime call of a user call), impersonating methods not read (provenance first), derived simplifiers unchanged by the switches, the charged
walk on a 2^30 shared spine under a small budget, per-thread switches. Three historical tests pinning K's limit on calls
(`NonAtomicResidues_KeepTheLimitOfK`, `Engine_RefusesUserCallsAndCallsOfParameters`) and diff#3627
(`Comparer_IdentifiesTheHistoricalAndTheFinishedResults`) keep their assertions under `CompositeCoefficientTermsDisabled`, the M1
result asserted alongside.

**Mutations** (`E:\projets\m1\mutations.ps1`, targeted Unit and Security classes):

Mutation campaign (clean runs: targeted Unit and Security classes of the factoring and of M1, `E:\projets\m1\mutations.ps1`): **21 of 30**
detected. A first run collided with a second one on the same worktree and was discarded; the survivors of the first clean pass led to the
follow-up cases of the convergence tests (separated quotients, a user division operator, an opaque node elsewhere in the operation, a deeper
spine sub-sum, an effectful call, a composite term past the bound, a pinned common factor), which kill R3b, KMa, KMd and KMi.

| Change | Detected | Not detected (reason) |
|---|---|---|
| R2 (4) | R2a removal, R2c switch | R2b any constant divisor (`DivideWithZeroOrOne` acts on ±1 only, declines 0); R2d derived simplifiers (their path never leaves `/ 1`: redundant guard) |
| R3 (8) | R3a, R3b numerator, R3f switch, R3g rebuild, R3h mergeability | R3c type (the pattern `{ Value: 1.0 }` matches a boxed `double` only); R3d constant denominator (`1 / c` is folded before phase A); R3e provenance (a user operator is refused before phase A: defense in depth) |
| KM (9) | KMa user-code guard, KMb sub-sum guard, KMd size bound, KMg switch, KMh calls only, KMi deep sub-sum | KMc inertness (a coefficient with an effect never reaches K: defense in depth); KMe common factors, KMf power switch (no case found where they change an admitted composite coefficient) |
| L-19 (9) | L19a–L19g, L19i | L19h aggregation walked again (cost only: the aggregation finds nothing, the result is identical by construction) |

Prior campaigns for comparison: #740 38/39, #741 26/28, #742 33/35.

**Code (phase O).** `HasAdditiveNegation` is removed (its decision is `IsAdditiveNegation` in the walk); `CountAdditiveConstants` is still
used by `AggregateFactoredCoefficient` for the coefficients K does not decide; `HasFewCoefficientTerms` is the K part of
`ShapeFactoredCoefficient`, kept for its tests and audits. New: `ShapeFactoredCoefficient`, `CoefficientShape`, `ScanAdditiveSpine`,
`IsAdditiveNegation`, `IsCompositeCoefficientTerm`, `HasSpineSumFactor`, `IsReciprocalFactor`, `ConsumeIterativeStructuralVisits`, the
three switches (`ExpressionSimplifier.Convergence.cs`).

**Not done (out of scope, unchanged).** The common-factor search in composite coefficients and the 17 remaining cases (M2), L-17
(gen#3666, M2), the factoring of reciprocals (phase B), merges of `c1 / d + c2 / d`, M3/M4, L-22, L-23, scfactneg, L-18, the 1,024-leaf
bound, any new cache; no budget or limit raised, no historical numeric policy changed beyond the accepted diff#3627.

## 43. Completeness of the global factoring (mission M2 — FACTORING-COMPLETENESS)

Branch `feature/expression-global-factoring-completeness`, base `master` `f3ec4f73` (#744). Mission M1 left 17 cases of the stability
corpus not stable after one call (§42.7), all needing a common factor that no mechanism found in the call that built the form, plus
L-17 (gen#3666), G6 and the dispersed composite factors of the audit of #743 (`GlobalFactoringAudit.md` §B, §H). M2 completes the
existing structures (D1: no second factoring engine, no relaxed admission — the prototype S of #743 regresses), each change a directed
recognition with its own internal switch; `FactoringCompletenessDisabled` sets all four and gives the engine of `master`.

| Phase | Change | Switch |
|---|---|---|
| H | common factors of the factored coefficient (K completion), merge of its `c * (sum)` pairs | `CoefficientCommonFactorsDisabled` |
| D | common divisor of the coefficients of a whole factorable chain | `CoefficientGcdDisabled` |
| B | multiplicities of atomic bases (integer powers of factorable calls) | `AtomicBaseMultiplicityDisabled` |
| E, G | sum factors dispersed in a chain, composite terms of one sum | `CompositeGroupRecognitionDisabled` |

### 43.1 H — common factors of the factored coefficient

**Cause.** K (`CanonicalizeFactoredCoefficient`) merged the monomials of a coefficient but never searched its common factors: the next
call's global factoring did (`2*(b + z) + 2*(c + z)`, the R1 residue of #743, D5 of M1).

**Change.** When K keeps the monomials, the common factors are searched in the same call, never while user code is reachable, never for a
coefficient holding an inert call of constant arguments (gen#402, the probes of diff#3627):
- an admitted coefficient holding a small composite term of KM: `AdditiveFactoring.CommonFactors`;
- an admitted coefficient of parameters: `AdditiveFactoring.MergedFactors`, the common factors only when the merge built a term
  (`x3 + x1 + x2 + x1 + x2` gives `x3 + 2 * (x1 + x2)`);
- a coefficient K does not decide (a difference, two constants, two single terms) when it is small (`HasFewExtractionNodes`), F3's
  opposite pairs excepted (`IsRelatedSumFactorPair`).
A coefficient holding a term `c * (sum)` (opaque to the global factoring, `AdditiveTermAnalysis.Decompose`) is not completed
(`IsCoefficientTimesSum`). A coefficient whose common factor was extracted keeps the factor first (`factorFirst`, the order of the next call).

**Pairs of a sum (stability `p3grow` n = 4).** The completion gives merged monomials the canonical form of the global factoring
(`c * (sum)`); a coefficient built later from completed ones may hold such a term beside another term of the coefficient `c`
(`2*x1 + 2*(1 + (x1 + x2))`), which the binary rule of the next call merged. `MergeCoefficientPairsOfASum` merges them in the same call (at
most 16 terms, `double`, engine-built inert arithmetic). Without it, the completion introduced one new multi-pass case (`p3grow` n = 4,
bound) in the default stability campaign; with it, none.

### 43.2 D — the common divisor of the coefficients

`FindBestCandidate` offers a divisor candidate (`TryFindCommonDivisor`): `double` coefficients only, each finite, integral, non-zero, of
magnitude at most 2^53, every term holding one (a term without coefficient has `1`: no divisor), magnitudes not all equal (the historical
equal-magnitude candidate keeps that case), divisor by Euclid on exact `long`s, quotients exact. Each holder keeps `|c| / g` and its sign
(`FlipsSign`). `6*a*x + 9*a*y + b` gives `b + 3 * (a * ((2 * x) + (3 * y)))`.

**Whole chains only.** A part of a chain gives up no divisor (`t_partialChainFactoring`: a factorable chain admitted inside a refused
chain of its own group, the suffix of `FinishRefusedSuffix`), since which terms it holds depends on the grouping. The comparer's reuse of
the simplified forms (`EqualsKeepingSimplifiedForms`, S5 P16) is limited to forms the partial-chain rule leaves unchanged
(`KeepsPartialChainForm`): the comparer's own session would otherwise factor a divisor the levels never see (`4*((0 - 2*x6) + 25*x0)`,
negatedInLambda, historical convention). The guard runs only once the operation has offered a divisor (`t_commonDivisorOffers`, saved,
reset and summed by the comparison-memo scope of each detached operation): before the performance review it ran on every part of every
refused chain, and `scfactneg`, where no divisor ever applies, cost 25 % more visits and 37 % more bytes than `master` and crossed the
structural budget at n = 256 (§43.6).

**Not done: linear chains (owner decision).** `6*x + 9*y` alone is a linear chain, whose contract is the exact level-by-level result
(§3, §20); a divisor there broke the differential tests of every grouping (EveryGrouping, RandomChains, AnchoredChains, GroupedQuotient),
so it is left unchanged. Extending the divisor to linear chains means changing that contract.

### 43.3 B — multiplicities of atomic bases

An integer power (2 to 2^53) of a factorable call is that call's multiplicity, as an integer power of a parameter is (I3):
`FactoringAnalysis.Bases` holds any base (`IsFactoringBase`: parameters, inert runtime calls, inert ordinary sums), `PowerOfBase` rebuilds
their powers, and the admission is widened by one directed shape only (`IsFactorableCallPower`, counted as the term's one call).
`Sin(x)**2 + Sin(x)` gives `(1 + Math.Sin(x)) * Math.Sin(x)`, `Sin(x)**3 + Sin(x)**2` gives `(1 + Math.Sin(x)) * (Math.Sin(x) ** 2)`.
**Identity guard.** A chain holding both a sine and a cosine square (any declaring type) stays refused (`t_trigonometricSquares`), so
`AdditionOfCos2andSin2Number` applies level by level. Unchanged: non-integer, negative and over-2^53 exponents, unknown or user methods,
two calls per term (`Sin(x)*Sin(y) + Sin(x)**2`), powers of sums (`(x+y)**2 + a*(x+y)`, not admitted), `(a/b)**n` (distributed into
`a**n / b**n` by the levels; negative exponents would be needed).

### 43.4 E and G — dispersed sum factors

`FinishDispersedSumFactor` recognizes, in a finished chain, a composite term `k * S` (`S` an ordinary `double` sum of factorable terms,
`k` factorable factors) whose every term `s` is also a term `r * s` of the chain, one exact ratio `r` for all (`r * cs == ct` bit for bit,
finite, non-zero), and rebuilds `(k + r) * S`; the later composite terms of the same sum merge their coefficients (`2*(x + y) + b*(x + y)`
gives `(2 + b) * (x + y)`). Greedy in the canonical order (D6): two sum factors sharing a term give the first one only. Applied:
- to a refused boundary result, after the binary finishing (E): `x + (y + a*(x + y))` → `(1 + a) * (x + y)` (O4, every grouping),
  `(x + y)*a - (x + y)` → `(-1 + a) * (x + y)` (O5);
- to the result of a whole factorable chain (G6): `a*x + a*y + x + y` → `(1 + a) * (x + y)`, `b*x + b*y + 2*x + 2*y` →
  `(2 + b) * (x + y)`;
- to every K coefficient: `(a + b) + z + y*(a + b)` → `z + (1 + y) * (a + b)`, gen#1142 `-10 - x + y*(10 + x)` → `(-1 + y) * (10 + x)`.
Never inside a comparer simplification (`_comparisonMemoDepth`), never while user code is reachable, never for a sum holding a user or
observable call; at most 16 chain terms and sums of at most 8 terms. Admission unchanged (`IsFactorableChain`).

**What E reuses.** The term decomposition is `AdditiveTermAnalysis.Decompose` and the admission predicates are `IsFactorableTerm` /
`IsFactorableFactor`, those of the global path; the coefficient `k + k' + r` is canonicalized with `AdditiveFactoring.CommonFactors`, so its
common factors are those of `FactorCommonFactors` (nested#671: `x*S + 2*x**2*S` gives `x * (S * (1 + 2*x))`), and the product is rebuilt by
`BuildCanonicalProduct`. E itself searches no common factor: it is the recognition of composite groups of `GlobalFactoringAudit.md` §H.2,
not a third factoring mechanism beside K and P3. The global path cannot take it over: a lone sum factor is no monomial for `Decompose`, and
admitting sums as first-class factors without this recognition regresses (prototype S, D-2). Delegating the group `[k*S, r*S]` to the
global factoring was tried in the review and leaves `x + (y + a*(x + y))` unchanged.

### 43.5 Review of the mission (R1–R5)

**R1 — the multi-pass cases left.** Traced through K: the 16-term bound of K (`FinishedCoefficientTerms`) refuses none of them.
- `p3grow` n = 6, 8 (first cause): the pair `2*x5 + 2*(x1 + (x2 + x3))` is born in the residue sum `FactorCommonFactors` builds inside K, below
  the level `MergeCoefficientPairsOfASum` looked at. `MergeCoefficientPairsOfASum` is applied to those residue sums, only inside K
  (`t_coefficientCanonicalizationDepth`), so a chain keeps the level-by-level result. Their residue is now the shape below.
- The 11 cases left (`p3call` n = 6, 8; `p3calldag` n = 3, 6, 8; `p3callsame` n = 8; `p3sum` n = 8; `p3wide` n = 8; `p3grow` n = 6, 8;
  `p3nested` n = 8) are one mechanism: a coefficient `y*A + y*B` of two single products whose pair exceeds the 32 nodes of
  `HasFewExtractionNodes` (`ExtractionNodes = CoefficientWalkNodes`), the bound of both the P3 extraction and the H completion; the second
  call factors `y` out of the fresh node `y*A + y*B` (`AdditionOfEqualsElements`), then K merges `A + B`.
- **The bound is still necessary.** Lifted for the H completion (experiment only, `measure --unlimited`): `p3sum` and `p3call` cost less
  (n = 32: 16,120 visits instead of 32,744, 38 MB instead of 95 MB), but `p3nested` becomes superlinear (bytes per operation 189 KB → 1.39 MB
  from n = 8 to n = 32, ×7.4 for ×4, time ×6; with the bound ×2.3): the coefficient grows level by level and is re-factored at each level, the
  argument of §14.8. No bound is raised. The only way to reach these cases without a budget would be one finishing of the coefficient of a
  root factored product at the boundary of its chain — a new mechanism, left to the owner (§43.7).

**R2 — E** is above (what E reuses). The splits of the composite terms were recomputed for each comparison (at most 16 × 16): computed once.

**R3 — cost (corrected by review R11 of #745).** Per invocation of E: at most 16 chain terms (collection at most 64 nodes, charged), and
for each composite term (at most 16): the collection of its sum (at most 8 terms), then, for each term of that sum, a search over every
chain term (at most 16) for the same term with one exact ratio, so at most 8 × 16 = 128 ratio tests **per sum factor** and
16 × 8 × 16 = 2,048 per invocation; then, for each composite term, a structural comparison of its sum with the sums of the later composite
terms (at most 16 × 15 / 2 = 120 comparisons of sums of at most 8 small terms); one canonicalization of at most 16 coefficient terms per
rebuilt group, and one of the rebuilt chain. Every term compared is small (`IsSmallTerm`) and every visit is charged, so the worst case is
a constant per invocation, which the earlier text (16 × 8) gave per sum factor only. No optimisation is made (review R11). Invocations: one per refused-chain boundary, one per
whole factorable chain, one per K coefficient (that is, per binary factoring that builds a coefficient, so up to once per level of a
level-by-level treatment), none in a comparer simplification: the total is linear in those events, not a constant of the whole
simplification. The pair merge of H costs at most 16 terms per coefficient and per residue sum of K's factoring.

**R4 — compensations.**

| Mechanism | Responsibility at its origin | Now | Duplication left | Status |
|---|---|---|---|---|
| P3 (`TryExtractCoefficientFactor`) | a further common factor of the two coefficients, by the binary rule on the pair (SIGN-P3) | the same, for pairs holding an ordinary product, ≤ 32 nodes | H covers the pairs P3 refuses (no product, depth bound): no pair is factored twice | kept |
| K (`CanonicalizeFactoredCoefficient`) | order and merge of the coefficient (C3d, K/N/F, KM) | plus the common factors (H), the pair merges, E | none: H uses the global factoring | completed |
| N, F (orientation of negated sums and factored products) | the sign K/N/F gives a sum holding both signs | unchanged | the five orientation places of `GlobalFactoringAudit.md` §H.3 | deferred to M3 (CANONICAL-FORMS) |
| F3 (`MergeOppositeFactorProducts`) | products of opposite sum factors | unchanged; E's same-sum merge is structural equality only, and H refuses F3's pairs (`IsRelatedSumFactorPair`) | none | kept |
| P1 (opposite coefficients in the binary rules) | `c*t - (-c)*t` pairs | unchanged | none found | kept |
| `HasSpineSumFactor` (KM sub-sum guard, M1) | `(a + b) + y*(a + b)` would lose its factor in the merge | refuses only the sums E cannot take over (one refusing term, two to eight small factorable terms, recognition on) | none | reduced |


**R5 — objectives, verified on the final head** (one call each, every result a fixed point; `master` is the engine with
`FactoringCompletenessDisabled`).

| Objective | Source | `master` | M2 |
|---|---|---|---|
| O1 common factors of the coefficient (H) | `(2 + 2*(y*(x1 + x2))) + 2*y` | two calls | `2 * (1 + (y * (1 + (x1 + x2))))` |
| O1 | `2*(b + y1) + 2*(c + y1) + 2*(b + y2) + 2*(c + y2)` (`m2coef` n = 2) | two calls | `4 * (b + (y1 + (c + y2)))` |
| O2 global numeric divisor (D) | `6*x*z + 9*y*z` | `z * ((6 * x) + (9 * y))` | `3 * (z * ((2 * x) + (3 * y)))` |
| O2 divisor of the holders of a symbolic factor | `6*a*x + 9*a*y + b` | `b + (a * ((6 * x) + (9 * y)))` | `b + (3 * (a * ((2 * x) + (3 * y))))` |
| O2 nested holders (§E.1) | `6*a**2*b + 9*a*b**2 + 3*a*c` | `a * ((3 * c) + (b * ((6 * a) + (9 * b))))` | `3 * (a * (c + (b * ((2 * a) + (3 * b)))))` |
| O2 linear chain (contract §3, owner decision) | `6*x + 9*y` | unchanged | unchanged |
| O3 atomic base multiplicities (B) | `Sin(x)**2 + Sin(x)` | unchanged | `(1 + Sin(x)) * Sin(x)` |
| O3 | `Sin(x)**2 - 3*Sin(x) + 2` | `2 + ((-3 * Sin(x)) + (Sin(x) ** 2))` | `2 + ((-3 + Sin(x)) * Sin(x))` |
| O3 composite base | `(a + b)**2 - 3*(a + b) + 2` | unchanged | **unchanged** (a power of a sum is not admitted) |
| O4 dispersed composite factors, every grouping (E) | `x + (y + a*(x + y))`, `y + a*(x + y) + x`, `a*(x + y) + x + y` | unchanged | `(1 + a) * (x + y)` |
| O5 subtractions (add/sub asymmetry) | `(x + y)*a - (x + y)` | `(0 - x) + ((0 - y) + (a * (x + y)))` | `(-1 + a) * (x + y)` |
| O5 | `x + y - a*(x + y)` | `(1 + (0 - a)) * (x + y)` | the same (the sign form `1 + (0 - a)` is M3's) |
| O6 the global result finished, G6 (§E.5) | `a*x + a*y + x + y` | `x + (y + (a * (x + y)))` | `(1 + a) * (x + y)` |
| O6 K coefficient holding a sub-sum (KM guard reduced) | `(a + b) + z + y*(a + b)` | `a + (b + (z + (y * (a + b))))` | `z + ((1 + y) * (a + b))` |
| successive groupings (§E.2) | `a*b + a*c + d*b + d*c`, `a*x + b*x + a*y + b*y + a + b` | factored | the same |
| L-17 (gen#3666) | stability corpus | two calls | one call (removed from the list) |
| L-14 residual | `(a / b) ** 2 + a / b` | `(a / b) + ((a ** 2) / (b ** 2))` | **unchanged, open**: the levels distribute the power of the quotient before any factoring; a quotient base needs negative exponents (§43.3) |
| L-16c | `(a * b) ** x * Sin(z) * (a * b)` | `a * (b * (((a * b) ** x) * Sin(z)))` | **unchanged, open**: the multiplicative counterpart of E (a group of atoms of a `MultiplicativeNormalForm` equal to a composite base) was not built |

### 43.6 Results

The figures of this section are those of the head of the first review (`fbaa7fcd`); the second review (§43.8) changes the stability of
`p3grow` n = 8 (back to two calls) and the `m2coef` results (now smaller than `master`).

**Stability** (`m2-final5`, the final head, against `m2-master4`, `master` `f3ec4f73` with the corpus of the M2 families, 71,200 cases;
identical under the five NaN policies, free and bound): 18 → 11 not stable after one call, 0 new, 0 cycle. Fixed in one call: `p3call` n = 4,
`p3calldag` n = 4, `p3multi` n = 8, `p3nested` n = 6, `p3shared` n = 8, `m2coef` n = 2, gen#3666 (L-17). Calls needed: `p3callsame` n = 8 3 → 2,
`p3nested` n = 8 4 → 3, `p3grow` n = 8 **2 → 3** (worse). Summary of the converge corpus: fixed@1 68,610 (`master` 68,603), fixed@2 9 (15),
fixed@3 2 (2), fixed@4 0 (1), error@1 2 (2). The same lists as before the fix of the guard of D (`m2-final4`).

**Campaigns s5 and signs.** The anomaly files are byte for byte those of `master` under the five policies (canon 17, comparer 0, 20
permissive, converge 2, diff 1, 46 permissive, effects 1, 3 permissive, inventory 0, s3 1, terminate 0, signs 0). Unchanged by the fix of the guard of D.

**Results that differ from `master`** (converge campaign, case by case, 71,200 cases): 71,177 identical, 9 smaller, 8 of equal size,
6 larger. The 6 larger ones are `m2coef` n = 4, 6, 8 (27 → 33, 35 → 57, 43 → 81 nodes) and `p3grow` n = 3, 4, 8 (23 → 25, 29 → 31,
53 → 63), all fixed points, all caused by H: a completion builds a term `c * (sum)` in an inner K, which no later level distributes
(`m2coef`: `4 * (b + …)` then shares no equal coefficient with `2 * (b + y3)`, and the binary rules give up no divisor; `p3grow`:
`1 + x1 + … + 2 * (1 + (x1 + x2))` instead of `3 + … + 3 * x1 + 2 * x2`). Applying the `c * (sum)` guard of H to every completion
changes none of them (tried): the term comes from an earlier completion. Distributing it again is a canonical form (M3); §43.7.

**Performance** (`measure`, one process per point, `master` `f3ec4f73` against M2, 36 families at n = 8, 64, 256). 108 points, 83 finished by both engines (the others are the budget refusals of `master`, identical in M2, but for `m2atom`
and `scfactneg` n = 256). Identical visits and results on 69 of the 83; on those, the bytes per operation grow by 2 to 12 % at n = 8 on
11 families (`p3sum` +12 %, `r16coef` +9 %, `p3nomatch` and `m2disp` +8 %, `dualfactored` +7 %: the checks of H, D and E on small chains) and by at most
3.6 % at n = 64 and 256 (`scneg`, `scalt`, `dualfactored`). Changes of visits or results:
- `m2atom` (powers of `Sin(z)`): `master` is exponential (n = 64: 92,879 visits, 1.1 s; n = 256: structural budget), M2 linear (190
  visits, 6 ms; n = 256: 766 visits, 24 ms);
- `p3callsame` n = 8: −24 % visits, −19 % bytes; `p3call`, `p3multi`, `p3shared` n = 8: −1 to −3 % visits, smaller results (39 instead of 51
  nodes for `p3multi` and `p3shared`); `p3calldag` n = 8: +0.1 % visits, 127 instead of 131 nodes;
- `p3grow` n = 8: +21 % visits, +11 % bytes, 79 instead of 123 nodes (and one more call, the stability list);
- `m2gcd`: identical visits, +12 to +18 % bytes (the divisor and the quotients), the factored result;
- `m2coef` n = 8: +114 % visits, +47 % bytes, the larger result above;
- `scneg`, `scalt`: identical visits, +2 to +4 % bytes;
- `scfactneg`: +25 % visits and +37 % bytes, and the structural budget at n = 256, before the fix of the guard of D (§43.2); after it, the
  counters of `master` exactly (391, 17,751 and 266,194 visits at n = 8, 64 and 256).
Timings of the points under 1 ms vary by ±30 % between runs on this machine; the counters are the comparison.

**Mutations** (a local script, not committed: 51 textual mutations of H, D, B, E/G and of the review changes R1 to R4, each run against
the targeted Unit and Security classes on a dedicated worktree, two halves on two worktrees, never two campaigns on one). The campaign
detected 29; the 22 survivors were each studied:

| Outcome | Mutations |
|---|---|
| Detected by the campaign (29) | H1, H2, H5, H6, H8, H9, D1, D2, D4, D6, D7, D8, B1, B5, E1, E5 to E8, E10 to E14, E17, R2a, R4a to R4c |
| Detected by a test added after the campaign (16) | H3, H4 (completion guards, counted completions), H11, H12 (pair merge, called directly), D5 (fractional coefficients), D9 (divisor count of nested operations), B2, B3 (gates of an atomic base), B6, B7 (call powers), E2, E3, E4 (recognition in the comparer, with user code, inexact ratios), E15 (node cap of the bounded collection), R4d, R4e (counted admissions of the KM reduction) |
| Equivalent (4) | H7 (the cost of the completion only, the results identical); D3 (the caller offers the divisor search only for two distinct magnitudes or more, `numeric.Count >= 2`, so the `distinct` test never refuses); B4 (the effect analysis, untrusted by default, already refuses a non-runtime method; the provenance test stays first, S5 A-10); E16 (the factor bound of the small product always refuses before its node cap) |
| No observable difference (2) | H10 (the pair merge in every chain: no residue sum outside K holds two `c * (sum)` terms of one coefficient), E9 (G6 on partial chains): no difference on the probes nor on the 2,000 records of the differential campaign; both kept as the bound of the Flatten contract (level-by-level results outside K, partial chains untouched) |

**Tests.** On the final production code (`fbaa7fcd`, the later commits add tests and documents only), Release and Debug builds of `Utils.sln` without error; Unit 15,667 passed and 1 skipped (15,668), Functional 383/383, Security 598 passed and 3 skipped (601). Eleven test methods (and one case of an existing one, D5) were added after the mutation campaign (Unit), each verified to pass on the engine and to fail on the mutant it targets.

### 43.7 Owner decisions

1. **The 11 multi-pass cases behind the 32-node bound** (R1): keep them, or add one finishing of the coefficient of a root factored product
   at the boundary of its chain (a new mechanism, no budget raised).
2. **The divisor on linear chains** (`6*x + 9*y`): left unchanged by the contract of §3; extending it changes that contract.
3. **The constant-call guard of the H completion** (gen#402, diff#3627): kept; lifting it needs the probes of diff#3627 rewritten.
4. **The larger results of `m2coef` and `p3grow`** (§43.6): accept them as the price of H (two more fixed in one call, `m2coef` n = 2 and
   gen#3666), or give up the completion for coefficients whose merge builds a `c * (sum)` term, or leave the distribution to M3.
5. **`p3grow` n = 8 needs three calls instead of two** (stability): same cause as the bound of point 1.
6. **`p3wide`** n = 8 stays multi-pass: same mechanism as point 1.
7. **L-14 residual and L-16c** stay open (R5): the multiplicative recognition of composite bases is M2's E for products, not built; a quotient
   base needs negative exponents.

Owner arbitration (review of #745): the 32-node bound kept; the 11 multi-pass cases and `p3wide` accepted provisionally; `p3grow` n = 8
(2 → 3 calls) corrected before merge; the larger results treated at the source, in H; the divisor on linear chains left to a separate
contract change; the constant-call guard kept and verified; L-14 and L-16c left to a mission M2b (multiplicative completeness). §43.8.

### 43.8 Second review of #745 (R7–R11)

**R7 — constant terms in the divisor.** `FindBestCandidate` offered the divisor only for two distinct non-constant magnitudes, so the
residue `6*x + 9` of `6*a*x + 9*a + b` gave none. Inside the residue sums of `FactorCommonFactors` only (`t_residueFactoringDepth`), a
`double` constant now takes part as a magnitude: `6*a*x + 9*a + b` gives `b + (3 * (a * (3 + (2 * x))))`, `4*a*x - 6*a + b` gives
`b + (2 * (a * (-3 + (2 * x))))`. The domain is that of §43.2 (a constant 7 or 9.5 offers nothing), and a whole chain `6*x + 9` keeps the
contract of the linear chains (`9 + (6 * x)`). Two historical forms change, each kept under `CoefficientGcdDisabled` in its test:
`-2*x + 2*x*y` gives `2 * (x * (-1 + y))` (was `x * (-2 + (2 * y))`), and `2*x**2 - 2*x` the same form as `2*x**2 + -2*x` already had. The
guard of the partial chains (`t_commonDivisorOffers`, §43.2) is untouched: `scfactneg` keeps the counters of `master`.

**R8 — the KM guard reduction.** Eight coefficients reaching K with a sub-sum the monomial merge or the pair of coefficients alters
(`z*(a + b + a) + z*(y*(a + b))`, `z*(a + b) + z*(a + y*(a + b))`, …) give, in one call, a fixed point no larger than the fixed point the
guard kept (recognition off, five calls), and the source's values (`SpineSubSumReduction_LosesNoFactoringOfTheGuard`). The reason: when
the merge destroys the sum, E recognizes nothing and K gives the flattened coefficient, which is what the guarded engine's next call gave;
the guard only kept a factor for a sum E does not take over (nine terms), which `RecognizesDispersedSum` still refuses. An unconditional
lift of the guard passes the new test and is killed by `SpineSubSum_IsAdmittedWhenERecognizesIt`.

**R9 — H factored intermediate results too early.** A completion (or the pair merge) turned a whole coefficient into a numeric multiple of
one sum, `2 * (2*c + 2*y2 + 2*(b + y1))`, whose constant then folded into the product's (`4 * (…)`): the enclosing level shared no equal
coefficient with it any more (`2 * (b + y3)`), and `m2coef` grew to 81 nodes at n = 8. Such a completion is withdrawn on the levels (the
historical coefficient kept, `CoefficientCompletionsWithdrawn`) and given back at the root of the refused chain
(`FinishWithdrawnCompletion`, called by `FinishRefusedChain`), whose sum receives the boundary factoring of a refused chain and E
(`CoefficientCompletionsRestored`). The slot (`t_withdrawnCompletion`) is saved, reset and restored by the comparison-memo scope of every
detached operation. The inner sum of a pair merge is factored as the next call factored it (`AdditiveFactoring.CommonFactors`), unless it
already holds a term `c * (sum)` (`2*x1 + 2*x2` in it gave `2*(x1 + x2)` one call later: `p3grow` n = 8 in three calls). No new factoring
mechanism, no budget changed. The `SharesAMonomialWithTheRest` variant (no pair merge when the merged term shares a monomial with its
siblings) was tried and dropped: `p3grow` n = 4, 6, 8 became multi-pass.

**R10 — the constant-call guard of H.** The guard read the shape of K, which classifies the calls of an added coefficient only; a
coefficient holding a subtraction (NotAdded), a difference of products or two single terms left the shape at its default, and H factored
a constant call (`z*(cos(0.5) - x) + z*(y*cos(0.5))` gave `z * ((0 - x) + ((1 + y) * cos(0.5)))` in one call). `HasFewExtractionNodes`
now tells whether the pair holds a call of constant arguments, in the same bounded walk at no extra visit, and such a pair keeps the
historical monomials (two calls, as on `master`). Tested on the four unshaped paths (`Engine_ConstantCallGuardHoldsOnTheUnshapedCoefficients`),
with the same paths over `Sin(p1)` still completed; the differential oracle is not modified.

**R11** — the cost of E is corrected in §43.5 (R3).

**Results (`m2-final6`, head `4801a4d6`, against `m2-master4`).**
- Stability: the same 11 cases not stable after one call as `m2-final5` (18 on `master`), 0 new, 0 cycle.
- Calls: `p3grow` n = 8 **3 → 2**, as on `master`. Converge corpus: fixed@1 68,610 (`master` 68,603), fixed@2 10 (15), fixed@3 1 (2),
  fixed@4 0 (1), error@1 2 (2).
- s5 and signs: the anomaly files are byte for byte those of `master` and of `m2-final5` under the five NaN policies.
- Results that differ from `master` (71,200 cases): 71,177 identical, 13 smaller, 7 of equal size, **3 larger** (6 before):
  `m2coef` n = 4, 6, 8 are now smaller than `master` (15, 19 and 23 nodes against 27, 35 and 43); `p3grow` n = 3, 4, 8 stay larger
  (23 → 25, 29 → 31, 53 → 63): their coefficient holds `2 * (1 + (x1 + x2))` beside `x1` and `1`, which `master` distributes into
  `3 + 3*x1 + 2*x2`; reaching that form means redistributing a factored group, which the review excludes (no systematic
  redistribution), so it stays with M3 (canonical forms).
- Performance (`measure`, the 108 points of §43.6 rerun on both engines, one process per point): 85 points finished, 72 with identical
  visits and results; the bytes per operation of those are as in §43.6 (`m2gcd` +12 to +18 %, at most +13 % at n = 8 elsewhere). The
  review changes two points: `m2coef` n = 8 goes from +114 % visits and +47 % bytes to **+14 % visits and −5 % bytes** (1,058 visits
  instead of 1,988, 23 nodes instead of 81); `p3grow` n = 8 goes from +21 % to **+27.5 % visits** (3,431 instead of 3,266) and from +11 % to
  +17 % bytes, the cost of the factoring of the restored sum and of the inner sums of the pair merge, for the call it saves against the
  first version of M2 (`master` needs two calls too). `scfactneg` keeps the counters of `master`; `m2atom` stays linear (766 visits at
  n = 256, where `master` crosses the structural budget).
- These campaigns and measures ran on `4801a4d6` (R7 to R10); `fe87170b` (documentation crefs) and R12 (§43.9) came after them.

### 43.9 Third review of #745 (R12) — constant calls inside composite terms

**The path around the guard.** The constant-call guard of H (gen#402, the probes of diff#3627) read `CoefficientShape.HasConstantCalls`,
which `ShapeFactoredCoefficient` sets only for a term that is itself a call of constant arguments (`IsConstantCallTerm`). A term holding
one inside a product, a quotient or another call is admitted by KM as a composite term (`IsCompositeCoefficientTerm`), whose size walk
ignored the calls: the coefficient was `Added`, `Admitted`, `HasCompositeTerms`, with `HasConstantCalls` false, and H completed it. R10
had closed the unshaped coefficients only (§43.8).

**Reproduction (before the fix, counters of `FlattenAdmissionStatistics`).** `z*(a + x*cos(0.5)) + z*(y*cos(0.5))`: one admission, one
composite admission, no constant-call admission, **one completion**; one call gave `z * (a + ((x + y) * Math.Cos(0.5)))`, which the engine
without H reaches in two calls (no other result, no numeric difference beyond the reassociation of the symbolic contract). The same
holds for a quotient (`z*(a + cos(0.5)/x) + z*(y + cos(0.5)/y)` gave `((1 / x) + (1 / y)) * cos(0.5)`, a form the engine without H never
reaches), a call of a product (`Sin(x * cos(0.5))`) and constant calls mixed with `Sin(x)` (completed, the result unchanged). So: the
classification was wrong (defect 1), H was triggered on those coefficients (defect 2), and the consequence was a different form in one
call, the historical fixed point otherwise (no regression of values was shown).

**Fix.** `IsCompositeCoefficientTerm` reads the constant-call flag of the size walk it already runs (the `HasFewExtractionNodes` overload of
R10); `ShapeFactoredCoefficient` reports it as `HasNestedConstantCalls`, apart from `HasConstantCalls`, whose meaning (and the counter
`CoefficientConstantCallAdmissions`) is unchanged; H skips a coefficient with either. No new walk: the same nodes are visited and charged,
the bounds, the provenance checks, the effect analysis and the KM admission are unchanged; `HasFewCoefficientTerms` (no composite terms)
is not concerned. Every guarded case now gives the result of the engine without H, and the same fixed point.

**Tests.** `Shape_TellsTheConstantCallsOfTheCompositeTerms` (classification: product, quotient, call of a product; a standalone constant call
keeps `HasConstantCalls`; `Sin(p1)` sets nothing; a conversion refuses the term) and `Engine_ConstantCallGuardHoldsInsideCompositeTerms`
(engine: product, quotient, call of a product, two composite terms, constant and non-constant calls mixed, standalone constant call,
refused composite term: no completion, the result and the fixed point of the engine without H, the source's values; the same composite
over `Sin(p1)` still completed). Targeted mutations: removing the propagation from the composite walk (`hasNestedConstantCalls |= …`) and
removing the guard in K are both detected (the engine test alone detects both).

**Validation (on `174c2df3`).** Unit (Expressions) 2,610 passed, 1 skipped; Security (Expressions) 331/331; the fixed points of `m2coef`
n = 2, 4, 8, `p3grow` n = 3, 4, 8, gen#402 and nested#3627 identical to `m2-final6`, with the same number of calls. One complementary
campaign only, for the risk the targeted tests leave (a case of the corpus completed through a composite constant call, which the fix
could make multi-pass): stability free and bound, default policy (`m2-r12`, isolated worktree): the anomaly files are byte for byte those
of `m2-final6` (the same 11 cases, free and bound). The s5, signs, performance and mutation campaigns were not rerun.

## 44. Multiplicative completeness (mission M2b — composite bases and multiplicities)

Branch `feature/expression-simplifier-consolidation`, base `master` `79c946b9` (#745). M2 left open L-14 (residual) and L-16c (§43.8,
R5): the multiplicative counterpart of the composite-group recognition E did not exist, and the inverse factors that the quotient
expansion prepares (R7: `a / b ** 2` is `a * (1 / b) ** 2`) were no multiplicity of any base. M2b completes the existing structures
(no second factoring engine): the `MultiplicativeNormalForm` grouping of equal bases, the `FactoringAnalysis` table and the factorable
admission. `MultiplicativeCompletenessDisabled` sets the three switches and gives the engine of `master`.

| Phase | Change | Switch |
|---|---|---|
| A2 | dispersed occurrences of a composite power base joined to their power (L-16c) | `CompositeBaseRecognitionDisabled` |
| A3 | inverse bases `1 / d` as multiplicities; linear quotients and quotient powers admitted beside them (L-14) | `InverseBaseMultiplicityDisabled` |
| A4 | integer powers of small sums admitted with their sum factors; dispersed sum terms regrouped first | `SumPowerFactoringDisabled` |

### 44.1 A2 — composite power bases (L-16c)

**Cause.** `MergeEqualBasePowers` groups the atomic factors of a normal form by base. `(a * b) ** x` is one atomic power whose base is a
product; the bare `a` and `b` of the same chain are two other atoms, so no group held them together: `(a * b) ** x * Sin(z) * (a * b)`
gave `a * (b * (((a * b) ** x) * Sin(z)))`, and the result depended on the association of the source.

**Change.** `RecognizeCompositePowerBases` (`ExpressionSimplifier.CompositeBases.cs`) runs before the grouping: for each mergeable atomic
power whose base is an ordinary product or quotient, the base is analysed with the accumulation of the normal form (prepared, so no
second preparation), at most 8 parts, no coefficient, no sign, no special constant, no raised power. Its multiplicity in the form is the
smallest count of its parts among the atoms (parameters by identity; other atomic parts by `MultiplicationBasesEqual`, charged, refused
when user code is reachable). The occurrences are consumed and the base added as an atom with that multiplicity, so the existing
grouping merges `B ** x * B ** k` into `B ** (x + k)` exactly as it merges a parameter. Occurrences no group takes are given back
(`RestoreCompositeBaseOccurrences`), so a form the grouping does not change is the historical one.

| Source | `master` | M2b |
|---|---|---|
| `(a * b) ** x * Sin(z) * (a * b)` (every association) | `a * (b * (((a * b) ** x) * Sin(z)))` | `((a * b) ** (1 + x)) * Sin(z)` |
| `a * a * b * b * (a * b) ** x` | unchanged | `(a * b) ** (2 + x)` |
| `(a / b) ** x * a / b` | unchanged | `(a / b) ** (1 + x)` |
| `z / ((a * b) ** x * a * b)` | unchanged | `z / ((a * b) ** (1 + x))` |
| `(a * b) ** 0.5 * a * b` | `a * (b * ((a * b) ** 0.5))` | `(a * b) ** 1.5` |
| `(a * b) ** x * a` | unchanged | unchanged (no complete occurrence) |

Shared factors are served greedily in the order of the form (`(a*b)**x * (a*c)**y * a*b*c`: `a` goes to the first power), a
deterministic choice; no subset search. With free parameters, the canonical tie order of `a` and `b` may give `(b * a)` in some
associations (L-3, unchanged); bound parameters give one form.

### 44.2 A3 — inverse bases (L-14)

**Cause.** The levels distribute `(a / b) ** 2` into `a ** 2 / b ** 2` before any factoring (§43.3); the quotient expansion of R7
prepares `a / b ** 2` as `a * (1 / b) ** 2`, and the residue `1 / b` of `a / b` was a reciprocal term (family `Reciprocal`), no monomial.
Moreover a chain of a linear quotient beside a quotient power was refused (linear quotients go to §15 and §16).

**Change.** `IsInverseMultiplicity` makes `1 / d` (base itself, `k = 1`) and `1 / d ** k` (base `1 / d`, exponent `k`) multiplicities of
the inverse base, `d` a parameter or an atomic base; `IsFactoringBase` and `PowerOfBase` read them. Inside a residue sum only
(`t_residueFactoringDepth`), a reciprocal (or opaque) single-factor monomial of an inverse base is mergeable (`FactoringAnalysis.Build`):
a reciprocal term of a whole chain keeps its historical treatment, which M1's R3 pins (`x ** -1 * y + x ** -1`). The factorable admission
accepts a linear quotient provisionally (`t_quotientChainAdmission`) and refuses, after the walk, a chain whose quotients are all linear
(`LinearQuotientRefusals`): `x / y + z / y` and `1 - x / y - z / y` keep §15/§16. Integer powers of a factorable quotient are admitted
(`IsFactorableQuotientPower`).

| Source | `master` | M2b |
|---|---|---|
| `(a / b) ** 2 + a / b` | `(a / b) + ((a ** 2) / (b ** 2))` | `(a * (1 + (a / b))) / b` |
| `(a / b) ** 2 - a / b` | two terms | `(a * (-1 + (a / b))) / b` |
| `(a / b) ** 3 + (a / b) ** 2` | two terms | `((1 + (a / b)) * (a ** 2)) / (b ** 2)` |
| `x / y ** 2 + z / y` | two terms | `(z + (x / y)) / y` |
| `x / y + z / y`, `a / b + c / d` | §15/§16 | unchanged |

### 44.3 A4 — powers of sums

**Cause.** D-2 of #743: no sum is a first-class factor of the global factoring, so `(a + b) ** 3 + (a + b) ** 2` and
`(a + b) ** 2 + c * (a + b)` were refused chains.

**Change.** An integer power (at least 2) of a small sum (at most 8 factorable terms, `IsAtomicBase`, both provisional admissions
suspended inside) is admitted (`IsFactorableSumPower`); a sum factor (`c * (a + b)`) only beside such a power (`SumFactorRefusals`
otherwise: D-2 stands for chains of sum factors alone). In a chain holding a sum power (`t_sumPowerChain`) a single-factor opaque term
`c * (sum)` is a monomial of the sum (`IsSumPowerMonomial`), and the dispersed terms of a sum are regrouped by E before the factoring
(`RegroupDispersedSumFactors`), which keeps the result of `master` on `(x + y) + a * (x + y) + (x + y) ** 2` and improves it.

| Source | `master` | M2b |
|---|---|---|
| `(a + b) ** 3 + (a + b) ** 2` | two terms | `(1 + (a + b)) * ((a + b) ** 2)` |
| `(a + b) ** 2 + c * (a + b)` | two terms | `(a + b) * (a + (b + c))` |
| `(a + b) ** 2 - 3 * (a + b) + 2` | three terms | `2 + ((-3 + (a + b)) * (a + b))` |
| `2 * (a + b) ** 2 + 4 * (a + b)` | two terms | `2 * ((2 + (a + b)) * (a + b))` |
| `(x + y) + a * (x + y) + (x + y) ** 2` | `((1 + a) * (x + y)) + ((x + y) ** 2)` | `(1 + (a + (x + y))) * (x + y)` |
| `(a + b) ** 0.5 + (a + b)`, `c * (a + b) + x * (a + b)` | unchanged | unchanged |
| `(a * b) ** 3 + (a * b) ** 2` | already factored | unchanged |

### 44.4 Review of #746: mixed chains need a match

The first version admitted a mixed chain on the *presence* of a composite term; several results were larger than `master`'s or needed two
calls. Corrections (`MixedChainTerms`, `ExpressionSimplifier.CompositeBases.cs`):

- a sum factor `c * S` is admitted only beside a power of **the same** sum (`(a+b) + (a+b) * (x+y) ** 2` and
  `(x+b) ** 2 + (a - a*(y+1))` keep `master`'s result), a linear quotient only beside a composite quotient of **the same** divisor
  (`d + d/x + c/(x*b)`, `a/x ** 3 + a/b`), and a form a linear quotient makes larger is not taken (`KeepSmallerQuotientForm`:
  `a/x ** 3 + a/x`);
- the refusal gives the depth of the deepest unmatched term, recorded in a table of the factorable family
  (`Session.FlattenFactorableRefusals`), so the sub-chains are not walked again. The common table of refusals is not enough: it keeps the
  shallower depth of all the families, and the linear one refuses `p1*(a+b) + p2*(a+b) + ...` at its root, so M2b added a quadratic number of
  visits (1,224,000 against 824,250 on 400 terms; 826,250 now). A suffix is offered to the admission only when it holds both members of a pair;
- a composite base is recognized only once its chain is complete, never in a refused level: `((a/b) ** 2 * (a/b) ** x) / (a/b) ** 2`
  gives `(a / b) ** x` again;
- a refused chain factors its longest *matched* suffix in the same call (`FindFactorableSuffix`, at most four admission walks):
  `a/b + 2*z/x + (y/x) ** 2`; the negated product a group leaves is collected with the other terms (`CollectNegatedTerms`).

Some results stay slightly larger than `master`'s because a common factor is taken out: `(a+b) ** 2 - (a+b) ** 3` gives
`(1 + ((0 - a) + (0 - b))) * ((a + b) ** 2)`, as `x ** 2 - x ** 3` gives `(1 + (0 - x)) * (x ** 2)`.

### 44.5 Safety, state and cost

Every recognition reads type tests and runtime reflection objects only; atomic parts are compared with the charged comparer, never when
user code is reachable (`OpaqueNode` tests). `t_sumPowerChain` is saved and reset by the comparison-memo scope like the other
thread-static flags of the factoring. New counters: `CompositeBaseCandidates`, `CompositeBaseComparisons`, `CompositeBaseRecognitions`,
`CompositeBaseRestorations`, `LinearQuotientAdmissions`, `LinearQuotientRefusals`, `SumPowerAdmissions`, `SumFactorRefusals`,
`SumPowerChains`. Tests: `ExpressionSimplifierMultiplicativeCompletenessTests` (associations, multiplicities, shared factors, exponent
contract, DAG copies, user code, historical results under each switch); `CompositeBases_KeepTheHistoricalDomain` (#742) now pins the
recognized forms and keeps the historical ones under `CompositeBaseRecognitionDisabled`.

## 45. Canonical signs (mission M3 — L-11, P2)

**Inventory.** The sign of a term is carried, during normalization, by one analytical sign: `MultiplicativeNormalForm.Negated`, the
sign of the coefficients and the magnitude index of the additive analysis. The places that write it back are `BuildNegation` (S5A-10),
`BuildOrientedNegation` (N, F), `NegateSubtractedSum`, `NegateSubtractedConstant`, `NormalizeSubtractedCoefficients` (DUAL),
`OrientNegativeFactoredProducts`, `MergeOppositeFactorProducts` (F3), `CanonicalizeFactoredCoefficient` (K), `BuildFactoredProduct`,
`TryExtractCoefficientFactor`, `FinishDivision` and `BuildCanonicalProduct`. None is redundant with another on the corpus: each writes
the sign at a different construction site, and the P1, P3, K, N, F, F3 and M2 guards still decide their own cases (every test that pins
them passes unchanged); none was removed.

**Defects.** L-11: `(-2) * (-x)` gave `-(-2 * x)`, a negation of a negative coefficient (two signs for a positive value); P2: `x / -2` and
`-(x / -2)` kept a sign in a constant denominator.

**Convention (implemented).** One analytical sign; at the reconstruction of a lone product, a **negative** leading coefficient
absorbs the negation (`-(-2 * x)` → `2 * x`), and **two signs cancel** in a plain monomial with a constant denominator
(`-(x / -2)` → `x / 2`, `(-3 * x) / -2` → `(3 * x) / 2`, `-3 / (-2 * x)` → `3 / (2 * x)`, `y - x / -2` → `y + (x / 2)`;
`CancelDenominatorSign` in the normal form, `TryCarrySignByCoefficient` and `TryCancelDivisorSign` for the negation of a quotient).
The dividend may also be a call or a sum
(`-(sin(x) / -2)` → `sin(x) / 2`, as `(-sin(x)) / -2`). **A lone sign keeps its place** (review of #746): `x / -2` stays as on `master`. The first version moved it out (`-(x / 2)`), which added
a node, made `z + x / -2` larger and wrote `(-3 * x) / -2` as `-((-3 * x) / 2)`.
**Measured exclusions.** The first version also folded `-(-3 / x)` into `3 / x` and `-((x / 0) / -2)` into `(x / 0) / 2`: the stability
campaign went from 10 to 22 cases fixed at call 2 (free and bound), all of the form `0 - (c / u)` that the canonical sums keep and that
only the next call folded. A quotient with a constant numerator and a quotient whose dividend holds a division (`IsPlainDividend` accepts
parameters, finite constants, calls, sums, and products and powers of them) keep their negation; the campaign is back to `master`'s 10. It runs after N and F (their priority kept: `-(-2 * (x - y))` keeps F2's orientation), at the three construction sites
(`BuildNegation`, `BuildOrientedNegation`, the finalization of a `Negate` node), only with the DUAL convention on, finite non-zero
`double`/`float` and `int`/`long` coefficients (`int.MinValue`, NaN, infinities and `decimal` keep their negation). Exact: negation is
exact and the IEEE-754 product and quotient are symmetric in the sign of each operand; in wrapping integral arithmetic the identities hold
modulo 2^n. Switch: `CanonicalSignConventionDisabled`.

**The convention above is the one of #746.** Its rule for a lone sign was completed by the decision of §45.1; the forms `-(4 * x)`,
`-(-3 / x)` and `0 - (c / u)` it kept are the ones of the switch `ConstantSignCarryDisabled`.

**Results.** `nested#3002` under the global multiplicative flatten switched off now factors its coefficient `2` in one call (the binary
finishing sees `2 * t` instead of `-(-2 * t)`). The historical assertions of the sign pins run under the switch (`CanonicalSignHistory`)
next to the new ones. Tests: `ExpressionSimplifierCanonicalSignTests` (matrix, exclusions, DUAL dependency, associations, bit-exact
values on signed zeros and non-finite samples).

**Not done.** The three `p3grow` results larger than `master` (§43.6) and the 11 multi-pass cases of the M2 campaign were not
reworked (no raised 32-node bound, no systematic redistribution of factored groups, as the brief requires); their state on this branch is
the one the campaign comparison of §48.1 reports.

### 45.1 The constant carries the sign (owner's decision)

**Decision.** When a product or quotient holds a constant, the constant carries the sign: the negation of the constant `4` is the constant
`-4`, and so `-(4 * x)` is `-4 * x`. Without a constant the place of the sign does not matter; the engine keeps the historical one.

| Source | #746 | now |
|---|---|---|
| `-(4 * x)` | `-(4 * x)` | `-4 * x` |
| `-(x / 2)` | `-(x / 2)` | `x / -2` |
| `-(3 / x)`, `-(-3 / x)` | unchanged | `-3 / x`, `3 / x` |
| `-((3 * x) / 2)` | `-((3 * x) / 2)` | `(-3 * x) / 2` |
| `-(y / (2 * x))`, `-(y / (-2 * x))` | unchanged | `y / (-2 * x)`, `y / (2 * x)` |
| `a - x / 2`, `a - 3 / x` | `a + (0 - (x / 2))`, `a + (0 - (3 / x))` | `a + (x / -2)`, `a + (-3 / x)` |
| `-(x * y)`, `-(x / y)` | unchanged | unchanged |

**Rules.** A sign the quotient already holds is cancelled first; then the constant of the dividend takes the sign, else the constant of the
divisor. The sums write the same term (`NormalizeSubtractedCoefficients`), the pinned terms included (`CarryPinnedSigns`: `a - 4 / i` and
`a + (-(4 / i))` on integers had two forms), so `a - t` and `a + (-t)` agree.

**Types.** `double`, `float`, `decimal`, `int`, `long` and `short`. Kept as before: `NaN`, infinite and zero constants; the least integer
(its negation wraps); an integral divisor of magnitude one (`int.MinValue / -1` overflows); and the coefficient inside a symbolic product of
an integral quotient, because `3 * i` may wrap to `int.MinValue`, its own opposite: `-((3 * i) / 4)` is `(3 * i) / -4`, not `(-3 * i) / 4`,
and `-(j / (3 * i))` keeps its negation. Residue: a decimal product or quotient is pinned in a sum, whose subtraction keeps its place
(`a - 4m * x` against `a + (-4m * x)`), as before.

**Scope.** The built-in engine only: a derived simplifier, and an operation that can run user code its policy reaches, keep the previous
forms, hence the same user calls. Switch (audits and tests): `ConstantSignCarryDisabled`, the engine of `e2fe7659`; its result file on the
sign corpus is byte for byte the one of `master`.

**Measures.** Sign corpus (12,000 cases, free and bound): 150 bound results change, 144 smaller, 5 larger, 0 new multi-pass case, 0
value difference. The 5 larger ones are sums whose every term was subtracted and which hold a term without a constant:
`-((3 / z) + ((4 / y) + (y / a)))` gives `(-4 / y) + ((-3 / z) + (0 - (y / a)))`, the form `(-4 / y) - 3 / z - y / a` already had. Stability
campaign: 10 cases fixed at call 2 and 1 at call 3, as on `master`. Complexity (315 measures) and `dagprobe` (45): the same visits, rule
applications, output sizes and outcomes on every measure; allocations within 1 % but for `negdag` (nested double negations `-(-t)`), +20 to
+24 % at every size: the constant takes each sign in turn where the second negation used to drop the first. A constant factor, not a growth.

**Tests.** `ExpressionSimplifierConstantSignTests` (every type and placement, least values, exceptions, derived simplifier, comparer);
the historical assertions run under the switch (`LoneSignHistory`) next to the new ones.

## 46. Flatten contract (C1 linear divisors, C2 additive pairs, C3 admissions)

### 46.1 C1 — the common divisor of a linear chain (opt-in)

`TryFactorLinearChainDivisor` (`ExpressionSimplifier.LinearChainDivisor.cs`) factors the greatest common divisor of the coefficients of a
linear chain with the divisor of M2 phase D (`TryGetExactMagnitude`, `GreatestCommonDivisor`): one pass over the collected terms, stopped
at the first term that brings the divisor to 1 (a long chain without a useful divisor is not analysed further), `double` only, finite
integral coefficients up to 2^53, the whole chain only (never a part, `t_partialChainFactoring`). A whole chain `c * x + c` gives its
divisor through the global factoring too (the constant term holds the divisor, as in a residue sum).

| Source | default (historical) | `LinearChainDivisorEnabled` |
|---|---|---|
| `6*x + 9*y` | `(6 * x) + (9 * y)` | `3 * ((2 * x) + (3 * y))` |
| `6*x + 9` | `9 + (6 * x)` | `3 * (3 + (2 * x))` |
| `6*x + 6` | `6 + (6 * x)` | `6 * (1 + x)` |
| `6*x + 9*y + 12*z` | three terms | `3 * ((2 * x) + ((3 * y) + (4 * z)))` |
| `6*x - 9*y` | `(6 * x) + (-9 * y)` | `3 * ((2 * x) + (-3 * y))` |
| `-4 - 2*x` | `-4 + (-2 * x)` | `2 * (-2 + (0 - x))` |

A quotient `-1` is written as a subtracted term, and the divisor is also taken from the linear result of a refused chain
(`FinishLinearChainDivisor`), so both forms are fixed points of the first call (review of #746).

### 46.2 Why C1 is off by default (arbitration)

**Decided:** a public option, `ExpressionSimplifierOptions.CommonDivisorFactoring`, off by default.

With C1 on, the Unit suite shows 10 failures, all of the same nature: the Flatten result of a chain is no longer the level by level
result (`EveryGrouping_GivesTheLevelByLevelResult`, `RandomChains_KeepTheLevelByLevelResult`, `AnchoredChains_GiveTheLevelByLevelResult`,
`SeededCorpus_GivesTheHistoricalStructure`, `Fallback_GivesTheHistoricalStructure`), and parts of a refused chain give up a divisor
(`PartsOfARefusedChain_GiveUpNoDivisor`). The divisor of a chain is not the composition of the divisors of its levels, so the invariant
"Flatten ≡ level by level" (§3, §10) cannot hold for C1 unless the levels factor too, which M2 refused on purpose (whole chains only).
The owner had to decide between: (a) keep C1 opt-in (chosen); (b) redefine the invariant for linear chains (Flatten result = level result
followed by the whole-chain divisor) and turn C1 on; (c) drop C1.

### 46.3 C2 — declarative additive pair rules (not done, design)

The multiplicative group dispatches its preselected pairs through `FlattenPairRules`/`ApplyPairRules` (§40). The additive counterpart
needs an additive pair index over the terms of a factorable chain and a consumer in `FlattenFactorableChain`; `Sin(x) ** 2 + Cos(x) ** 2`
is today recognized by the factorable walk (`t_trigonometricSquares`) and keeps giving `1` (tested). The declaration side exists
(`[Flatten(...)]` group bindings, `EnsurePairRules`); the consumer was not built in this PR: it would be a third pair path whose
interaction with the global factoring (a pair rule that rewrites two terms changes the candidates of every other term) needs its own
campaign. Kept as the next Flatten mission.

### 46.4 C3 — admission restrictions (reviewed, unchanged)

One call per product, call arguments limited to parameters and constants, and the power/composite-factor restrictions of the factorable
admission were re-examined against M2b: A2–A4 lifted the composite-base and sum-power ones in a directed way; the call restrictions stay
(they bound the comparer work on user-reachable trees, R10, and no corpus case of the missions needs them lifted).

## 47. Polynomial factoring (mission M4, opt-in)

`ExpressionSimplifier.PolynomialFactoring.cs`, public option `ExpressionSimplifierOptions.PolynomialFactoring` (off by
default, D7; the audits use the thread switch `PolynomialFactoringEnabled`). The admission of an additive
chain first tries a polynomial projection (nothing is read when the switch is off); a chain that splits is admitted and the next flatten
rule on its root returns the factored form.

- **D1 projection.** One walk of the raw chain: `c`, `x`, `c * x`, `x ** k`, `c * (x ** k)`, negations and subtractions, one `double`
  parameter, integral exponents 1..256, finite integral coefficients up to 2^53, at most 32 terms; a sparse map exponent → `BigInteger`.
- **D2** content (with the sign of the leading coefficient) and lowest power; alone they are the global factoring's and do not admit.
- **D6** substitution `u = x ** d` for the divisors `d` of the exponent gcd (largest first, reduced degree at least 2).
- **D4** degree 2: exact discriminant, primitive linear factors (Gauss's lemma), double roots as a square.
- **D5** degree 3: integer candidates, then `p / q` over the divisors of the extreme coefficients when both are at most 10^6, the
  integers beyond 10 included (`x ** 3 - 8000` keeps its root 20 since the D9 bound is 10).
- **D9** any degree: integer roots in -10..10 dividing the constant term (the owner reduced the bound from -100..100: the powers of the
  larger candidates grow the exact values needlessly), exact evaluation `Σ aᵢ pⁱ q^(n−i)`, synthetic division by `q x − p`,
  multiplicities by repeated division; a quotient of more than 64 terms is refused (no densification).
- **M4-Q degree 4** (Kronecker on bounded values, no Ferrari). A quartic without an integer root is reducible over the rationals exactly
  when it has a factor of degree 1 or 2. Its exact values at the integers of -10..10 are computed; the `k + 1` smallest non-zero ones of
  magnitude at most 10^6 are factored (trial division), every choice of divisors (signs included, the first fixed: `g` and `-g` divide
  alike) is interpolated (Lagrange, scaled by the lcm of the denominators to stay integral), and a primitive integral candidate of exact
  degree `k` whose extreme coefficients divide those of the quartic, whose values divide the other values and that divides the quartic
  exactly is a factor; `k = 1` then `k = 2`, at most 65,536 candidates for each, every candidate charged to the structural budget. Equal
  factors are merged into a power (`x ** 4 + 2 x ** 3 + 3 x ** 2 + 2 x + 1 = (x ** 2 + x + 1) ** 2`).
- **Search allowance** (review of #746). One irreducible quartic may cost 200,000 structural visits, so fifty of them exhausted the default
  budget of an expression the engine simplifies without M4. The searches of D5 and M4-Q share `PolynomialSearchAllowance` (1,000,000 visits)
  per operation; a search it cannot pay is not started and its polynomial keeps its form.
- **Growth guard.** A split that grows the term count by more than three is not taken (`x ** 7 - 1` keeps two terms; `x ** 3 - 8`, which
  grows by exactly three, splits); a quartic may grow to six terms (two quadratics, or a linear and a cubic factor).
- **D8** a chain that does not split keeps the historical result (Horner, global factoring). Irreducible factors of degree ≥ 2 are
  simplified as ordinary sums (`TransformCore`), so `x ** 3 - 8` gives `(-2 + x) * (4 + (x * (2 + x)))` in one call.

| Source | default | M4 |
|---|---|---|
| `x ** 2 - 5 * x + 6` | `6 + (x * (-5 + x))` | `(-3 + x) * (-2 + x)` |
| `2 * x ** 2 - 6 * x + 4` | `2 * (2 + (x * (-3 + x)))` | `2 * ((-2 + x) * (-1 + x))` |
| `4 * x ** 2 - 1` | `-1 + (4 * (x ** 2))` | `(-1 + (2 * x)) * (1 + (2 * x))` |
| `x ** 3 + 3 * x ** 2 + 3 * x + 1` | Horner | `(1 + x) ** 3` |
| `x ** 4 - 5 * x ** 2 + 4` | Horner in `x ** 2` | `(-2 + x) * ((-1 + x) * ((1 + x) * (2 + x)))` |
| `x ** 4 - 1` | `-1 + (x ** 4)` | `(-1 + x) * ((1 + x) * (1 + (x ** 2)))` |
| `x ** 200 - 1` | unchanged | `(-1 + (x ** 25)) * ((1 + (x ** 25)) * ((1 + (x ** 50)) * (1 + (x ** 100))))` |
| `x ** 4 + 4` | `4 + (x ** 4)` | `(2 + (x * (-2 + x))) * (2 + (x * (2 + x)))` |
| `x ** 4 + x ** 2 + 1` | Horner in `x ** 2` | `(1 + (x * (-1 + x))) * (1 + (x * (1 + x)))` |
| `x ** 4 - 101 x ** 3 + x ** 2 - 100 x - 101` | Horner | `(-101 + x) * (1 + (x * (1 + (x ** 2))))` (root beyond 10, from the values) |
| `x ** 2 + 1`, `x ** 3 - 2`, `x ** 4 + 2`, `x ** 4 + x ** 3 + x ** 2 + x + 1` | unchanged | unchanged |

**Why opt-in (§47.6, arbitration).** A factor may cancel with a denominator: `(x ** 2 - 5 * x + 6) / (x - 2)` gives `-3 + x`, defined at
`x = 2` where the source is `NaN`. The factored and expanded forms are the same polynomial, not the same IEEE-754 computation: rounding,
overflow thresholds and the values at infinities differ (`x = ∞`: `NaN` for `x ** 2 - 5 * x + 6`, `∞` for the product). That is beyond
the reassociation latitude S3. The owner decides whether a policy axis (opt-in per simplifier, like `NaNFoldingMode`) should expose it.

**Limitations.** Multivariate identities (`x ** 2 - y ** 2`, `(u + v) ** 3` with two parameters) are not projected (one parameter only);
beyond degree 4 a factor of degree 2 or more is not searched (`x ** 6 + 4` keeps its form), and beyond degree 3 an integer root outside
-10..10 is not searched; a quartic whose values at -10..10 all exceed 10^6 in magnitude is not searched either; the Horner residue of a factor kept irreducible may be factored at the next call
(`x ** 12 - 1` reaches its fixed point at call 2: the residue `-1 + x ** 2` of `1 - x ** 2 + x ** 4` is admitted on the second call).
Tests: `ExpressionSimplifierPolynomialFactoringTests`.

### 47.7 Sub-functions as variables (M4-A) and separable sums (M4-S)

Owner's requests, under the same switch (`PolynomialFactoringEnabled`), each with its own internal switch.

- **M4-A, identical sub-functions** (`PolynomialAtomsDisabled` restores the parameters alone). A variable may be an atomic call: the
  criterion of the global factoring's multiplicities (`IsAtomicBase`: a `double` call of a runtime method, its provenance checked before
  anything reads it, of inert arguments, no extension node), never while user code is reachable. A later occurrence is the same
  variable when it is structurally equal (`FactorEqualityComparer`, the additive grouping's equality). The variable is simplified once
  and shared by the factors: being inert, evaluating it once per factor instead of once per term moves no observable effect (the
  argument of `IsFactoringBase`). `cos(x) ** 2 - 2 * cos(x) + 1` gives `(-1 + Math.Cos(x)) ** 2`; every factoring of M4 (D4, D5, D9,
  M4-Q) applies (`sin(x) ** 4 + 4` gives two quadratics in `Math.Sin(x)`).
- **M4-S, separable sums** (`PolynomialSeparationDisabled`). The projection reads at most four distinct variables, each term holding
  one or none; the constants are pooled. A chain over several variables is a sum `Σ Pᵢ(uᵢ) + C` with no mixed term. A group
  `a u² + b u` (`b ≠ 0`) takes the share `b² / (4a)` of the constants when it is an integer, and is completed into `a (u + b / 2a)²` by
  the factoring of degree 2 (D4, a double root); a group of degree 1 or `a u²` keeps its terms. The sum is admitted only when every
  group of degree 2 completes, no group exceeds degree 2, and **at least two groups complete or no constant remains** (owner's choice,
  review of #746: `x ** 2 + 2 x + y` keeps `y + (x * (2 + x))`, `x ** 2 + 2 x + y + 1` gives `y + ((1 + x) ** 2)`); the constants the shares leave are a constant term
  (owner's choice: `x ** 2 + 2 x + cos(x) ** 2 - 2 cos(x) + 3` gives `1 + (((-1 + Math.Cos(x)) ** 2) + ((1 + x) ** 2))`, where the
  default keeps `3 + ((x * (2 + x)) + ((-2 + Math.Cos(x)) * Math.Cos(x)))`); the result is simplified once as an ordinary sum (its terms are no monomials any more, so it is not admitted again).
  `x ** 2 + cos(x) ** 2 + 2 * x - 2 * cos(x) + 2` gives `((-1 + Math.Cos(x)) ** 2) + ((1 + x) ** 2)`;
  `2 x ** 2 + 4 x - y ** 2 + 6 y - 7` gives the squares `2 (1 + x) ** 2` and `-(-3 + y) ** 2`.
- **M4-D, differences of two squares** (owner's request; `PolynomialSquareDifferenceDisabled` keeps the sum of squares). A separable
  sum of exactly two squares of opposite signs and no remainder, `g m² L₁² - g n² L₂²` (`Lᵢ` the linear forms of the groups, `g` the
  signed gcd of the contents, `m`, `n` exact square roots; a pure square `a u²` is the square of `u`), is the product
  `g (m L₁ - n L₂) (m L₁ + n L₂)`, simplified once: `x ** 2 + 2 x - cos(x) ** 2 + 2 cos(x)` gives
  `(2 + (x + (0 - Math.Cos(x)))) * (x + Math.Cos(x))`; `4 x ** 2 + 8 x + 4 - y ** 2` gives `(2 + (y + (2 * x))) * (2 + ((0 - y) + (2 * x)))`;
  `-x ** 2 - 2 x + y ** 2 + 2 y` gives `-((2 + (x + y)) * ((0 - y) + x))`. A remainder (`x ** 2 + 2 x - 2 y ** 2 + 4 y`, remainder 1), a ratio
  of contents that is no square, or a third group keep the sum of squares. The factors mix the two variables; they are linear, so the
  admission does not see them again (no group of degree 2).
- **Bounded shares** (review of #746). The shares total at most 1,000,000, or the magnitude of the constant of the source when it is
  larger, and every coefficient written is an exact `double`: completing `x ** 2 + 2e9 x + y + 1` introduced `1e18`, beside which `y` and
  `1` vanish (`0` instead of `6` at `x = 0, y = 5`). A difference of two squares is not bounded: its product holds no share.
- **Kept.** `Sin(x) ** 2 + Cos(x) ** 2` still gives `1`, now before any square is completed and whatever the other terms:
  `sin(x) ** 2 + cos(x) ** 2 - 2 cos(x)` gives `1 + (-2 * Math.Cos(x))` (the first version completed `cos(x)` and lost the identity)
  (`FoldTrigonometricSquares`); a user method of the same shape is never a variable.
- **Limitations.** A non-integral share (`x ** 2 + x`) refuses; a term mixing two variables
  (`x * cos(x)`) refuses; no square completion for a single variable (M4 factors it, or keeps the default).
- **One call** (review of #746). The projection reads raw monomials (`x * x`, `(x * -1) * x`, at most 8 factors), a chain whose constants
  the levels fold is projected at its boundary (`FinishPolynomialChain`), and the factors are in the canonical order of the products.
  Tests: `IdenticalSubFunctions_AreAVariable`, `DistinctOrUserSubFunctions_AreNotAVariable`, `SeparableSums_CompleteTheirSquares`, `SeparableSquareDifferences_AreProducts`,
  `SeparableSums_RefuseInexactCompletions`, `SeparableSums_KeepSmallTermsVisible`, `SeparableSums_NeedTwoSquaresOrNoRemainder`,
  `TrigonometricIdentity_ComesBeforeTheSquares`, `FactoredForms_AreFixedPoints`; Security `PolynomialAtoms_AreRuntimeAndInert`, `QuarticSearch_StaysBounded`.

## 48. Consolidation (phase E) and validation

**Consolidation.** No mechanism was removed: the inventory of §45 found no responsibility fully taken over by another (each removal
attempt would need its own campaign, and the brief forbids removals without a proving test). The new code reuses the existing
structures: the normal-form grouping (A2), `FactoringAnalysis`/`IsFactoringBase`/`PowerOfBase` (A3), the factorable admission and E (A4),
the M2 divisor (C1), the resource budget and the admission statistics everywhere.

**Validation.** See the campaign results below (§48.1) and the PR description.

### 48.1 Campaign results

Engine `77376242` (after both rounds of review corrections) against `master` `79c946b9`, same corpus, each on its own detached worktree
(`E:\wt\cons-head2`, `E:\wt\cons-master`), steps `stability`, `stabilitybind`, `s5`, `signs`; the default policy and the four
`NaN`/permissive policies (`nanmath`, `nantrust`, `nanaggr`, `permissive`; no `signs` step). The two options are measured under the default policy.

| Campaign | `master` | head | M4 on | C1 on |
|---|---|---|---|---|
| stability (free): fixed@0 / @1 / @2 / @3 | 2,577 / 68,610 / 10 / 1 | 2,573 / 68,614 / 10 / 1 | 2,573 / 68,610 / 14 / 1 | 2,573 / 68,613 / 11 / 1 |
| stability (bound): fixed@0 / @1 / @2 / @3 | 2,642 / 68,545 / 10 / 1 | 2,638 / 68,549 / 10 / 1 | 2,638 / 68,545 / 14 / 1 | 2,638 / 68,548 / 11 / 1 |
| S5 and signs anomaly files | reference | identical | identical | identical |
| four other policies | reference | identical, stability included | not run | not run |

The remaining extra multi-pass cases of the options: under M4, a sum the levels rebuild inside a larger expression and that only the next
call projects (`x * (-1 + (x ** 4))` in gen#99); under C1, a linear factor of a product (`y * (6 + (-2 * y))`, gen#2737).

**Random comparison.** 6,000 random templates aimed at the mixed chains, signs and polynomials of the review, with free and bound
parameters. By default, 594 bound results differ from `master`'s: 402 smaller, 13 larger (a common factor taken out, or a subtracted
quotient `0 - (x / 2)`), the others of the same size. One template needs a second call where `master` did not,
`2*x/z + 2*x/y + (a/a) ** 2 + (b/b) ** 2` (the constant `2` appears during the levels); 39 results in all (free and bound) need two calls,
47 on `master`. Under M4 two templates are newly multi-pass, under C1 none.

**Sizes and calls** (`complexity`, `dagprobe`).

- `complexity`: 315 measures, all `ok` on both sides; visits, comparer calls and output sizes identical on every measure. The summed median
  times are 6.7 s against 6.3 s for `master`, measured at different hours on a machine in use: no conclusion is drawn from them.
- `dagprobe`: 45 measures; outcomes and output sizes identical on every measure; the same probes exceed the 60 s watchdog on both sides.
  Structural visits grow on 18 measures: at most +0.01 % at 16 levels, +3.9 % on `mdagmix 8`, +11 % on the smallest `mdagq 4`.

- **Long refused chains** (outside those corpora, structural visits, `master` then head): `p_i*(x+q)`, 400 terms, 824,250 then 826,250;
  `p_i/(x+q_i)`, 50 terms, 7,306,000 then 7,606,000 (+4 %, the suffix search; this family is already superquadratic on `master`);
  `p_i*(x+q_i) ** 2`, 25 terms, 573,750 then 3,918.

**Not run in this PR.** The performance measures on an idle machine and the mutation campaigns. They are listed in the PR as owner
follow-ups.

**Suites** (after the corrections). Release: Unit 15,712 passed (1 skipped), Security 604 passed (3 skipped), Functional 383 passed.
Debug: Unit (Expressions) 2,647 passed (1 skipped).
