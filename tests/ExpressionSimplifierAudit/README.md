# ExpressionSimplifierAudit — S5 deep-audit campaigns

Reproducible campaigns behind the S5 deep audit of `ExpressionSimplifier`
(`Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md`). The project is not part of `Utils.sln`, is not packable and is not run by
CI: the campaigns are long, and the timings depend on the machine. The deterministic regressions they found are pinned by
`UtilsTest/Mathematics/Expressions/ExpressionSimplifierDeepAuditTests.cs` (test category `S5-Audit`), which CI runs.

The harness only uses the public engine API, plus reflection on four internal diagnostics of `ExpressionComparer` and
`ExpressionCanonicalOrder` (comparer simplification capture, user-code counter, raw structural equality and hash, canonical
order); a checkout without them reports those columns as unavailable instead of failing.

## Campaigns

| Command | Brief | What it does |
|---|---|---|
| `inventory` | §3 | Rules in dispatch-plan order with their constraints, source location (portable PDB) and what their bodies call (IL scan, transitively through the simplifier's helpers); static may-reach graph and its strongly connected components; dynamic graph from `terminate-edges.tsv`. |
| `terminate` | §4 | The structural corpus of the brief, every instantiation over `x, y, z, 0, 1, -1, 2, -2, 0.5, 1e300`, plus seeded second-level compositions, under the default limits with a counting tracer. A refusal, an exception or an excessive visit count is traced again and classified by `ExpressionTraceCycleAnalyzer` (cycle, expansion, suspect), then reduced. Writes the dynamic rule-interaction edges. |
| `converge` | §5, §10 | `E(k+1) = Simplify(E(k))` for up to 8 passes, compared with a strict structural signature (no simplification during the comparison): fixed point after k passes, cycles, growth, residue shapes of the first pass and rules the second pass applies. |
| `stability` | C3d.1 | The cases of `converge`; every case that one pass does not stabilize is diagnosed: the smallest subtree of `S(E)` the second pass rewrites (parallel walk, strict structural comparison, never a hash), the first rule of the second pass that changes its input (trace), and a family key (rule and residue shapes with the leaves abstracted). The first `--reduce` cases of each family are reduced while they keep their kind (cycle or not stable) and their responsible rule; the reducer only replaces a node by a child, a parameter or a constant of the same type, so the tree keeps its types and operators. `Campaigns.RunStability` takes any case source and simplifier (external corpora, policies, derived simplifiers). |
| `canon` | §7 | Every permutation and association of term sets (free and lambda-bound), additive, multiplicative and signed: distinct forms, comparer agreement, hash agreement, stability. |
| `comparer` | §7 | Reflexivity on rebuilt copies, symmetry, transitivity, hash consistency, alpha-equivalence, `Equals(a, b)` against `Equals(S(a), S(b))`, raw equality against the S4 canonical order, curated scope cases. |
| `diff` | §8, §11 | Seeded trees over `double`, `float`, `int`, `long`, `decimal`, `int?` and `uint`, weighted towards the factoring, subtraction and division shapes, with shared subtrees; source and simplified trees compiled and evaluated on moderate and special values; differences classified (`rounding`, `signedZero`, `ieee`, `extreme` = S3 latitude; `VALUE`, `EXC-*`, `SIMPLIFY-THROWS`, `COMPILE-FAIL`, `TYPE-CHANGED` = candidates), cross-checked with the expression interpreter (`LINQ`) and reduced. |
| `effects` | §9 | Trees with effectful leaves (counter, constant call, getter with an effect, throwing call): value, exception and ordered evaluation log must be identical; fixed scenarios of user code run by the simplification itself (throwing, unstable and logging `Equals`). |
| `s3` | §8 | The identity matrix of the brief for each applicable type: simplified form and difference classes over every assignment of the domain values. |
| `signs` | §25 | Sign equivariance: signed term sets (linear, quotient, call, shared product, extreme and integral coefficients) written with every placement of each sign (coefficient, additive sign, negation) and, for each placement, many associations and orders that keep the net sign of every leaf. Per set and binding: placements whose associations give more than one form (anomalies when bound), distinct forms, unstable results, value mismatches and grouped / level by level differences (`GroupedQuotientChainsDisabled`). |
| `signc` | §32 | Mission SIGN-C: the reproductions of the negated products (the twelve of the mission, F2 shapes, quotients, powers, sums), free and bound, under the variant of `S5_SIGNC_VARIANT`: first result, fixed point, number of calls, cycle, rules applied by the first call and values compared with the source bit for bit on sample points (`signc.tsv`); `--templates <file>` adds templates. |
| `measure <family> <n>` | §6, §13 | One complexity point in a fresh process: untraced Release timing (warm-up, median of up to 15 runs) and allocations, then separate instrumented runs for visits, rule applications, re-entries, comparer simplifications (count, depth histogram), user calls and result size. |
| `profile <family> <n>` | | The cost of one point split by mechanism, in a fresh process: minimal transformation and structural budgets (bisection of the public limits), visits, rule candidates, rejections, applications and canonicalizations of the main transformation and of the comparer simplifications (comparison depth 0 against 1 and more), factor probe comparisons, comparer simplifications and memo hits, additive canonicalizations and canonical keys (internal `SimplificationMetadataStatistics`), Flatten admission counters, time, allocations, size and depth of the result. The `subdiv*` families are the quotient chains `1 - x1/x0 - …`. |
| `dagprobe <family> <n>` | | One bounded probe of a multiplicative DAG family (`mdag*`, `SimplifierFlatten.md` §24) in a fresh process: one run under the default limits, one with the node limit lifted (visit budgets kept), one unlimited, with times and allocations, the distinct and logical node counts of the input and of the result (memoized, never unfolded), and the minimal visit budgets when the unlimited run is short. `run-dagprobe.ps1` runs families and sizes, each point in its own process under the watchdog and an external kill, and stops a family at its first aborted point; `Show-DagProbe.ps1` prints the records. |
| `families` | | Lists the families (`p`, `B`, `g`, `F`, `z`, `e`, `k`, `n`, `o`, `r`, `H` of the S5 history, rebuilt from the P10–P16 characterization tests, and the re-entry families of this audit). |
| `trace "<template>"` | §12 | Simplifies a template (`x`, `y`, `z` and other letters are parameters) several times and prints each pass, the trace of the first pass and its cycle report. |
| `case "<label>"` | | The same for one case of `converge`, found by the label its record prints (`gen#2430`, `family:neg \| n=4`); pass the options of the campaign (`--seeds`, `--nested`, `--depth`) to rebuild the same corpus, and `--second-pass` to trace the second pass instead of the first (what the first pass left to do). |
| `replay diff\|effects <seed>` | §11 | Re-runs one seed verbosely (same options as the campaign). |

## Running

**Environment:** Windows PowerShell 5.1

```powershell
# Every campaign, results in a new artifacts\s5-audit\<timestamp> directory (never overwritten).
.\tests\ExpressionSimplifierAudit\run-audit.ps1

# Some campaigns only, smaller.
.\tests\ExpressionSimplifierAudit\run-audit.ps1 -Campaigns terminate,converge -Seeds 1000 -Nested 500

# Complexity of a few families, limits lifted (the default limits are reported separately); a family stops after the first
# size above 10 s, refused, timed out (90 s) or over the heap limit.
.\tests\ExpressionSimplifierAudit\run-audit.ps1 -Campaigns complexity -Families p,g,F,negsum -Unlimited -StopAfterSeconds 10 -MeasureTimeoutSeconds 90

# Against another checkout (for example a candidate fix in a worktree).
.\tests\ExpressionSimplifierAudit\run-audit.ps1 -UtilsRoot E:\worktrees\candidate -Campaigns diff,effects
```

One case or seed directly:

```powershell
$exe = '.\tests\ExpressionSimplifierAudit\bin\Release\net9.0\ExpressionSimplifierAudit.exe'
& $exe trace "(x - y) - z"
& $exe replay diff 788 --types double,float,int,long,decimal,int?,uint
& $exe measure negsum 20 --unlimited --out .\artifacts\s5-audit\manual
```

The campaigns simplify with the default policy. Set `S5_AUDIT_POLICY` to run them under another one (S5 P18 Architecture C):
`permissive` (trust declarations, aggressive, no exception preserved), or a comma-separated list of `trust`, `aggressive` and the
exception categories still preserved (`arithmetic`, `runtime`, `usercode`), for example `aggressive,runtime,usercode`.

```powershell
$env:S5_AUDIT_POLICY = 'permissive'
& $exe diff --out .\artifacts\s5-audit\permissive --seeds 1000
Remove-Item Env:\S5_AUDIT_POLICY
```

Set `S5_AUDIT_BIND=1` to run the `stability` campaign on every case wrapped in a lambda that binds its free parameters (in order
of first occurrence): the cycles that remain are not the free-parameter ties of the S4 order (documented limitation L-3).

Set `S5_SIGN_VARIANT` to run any campaign under a sign convention of `SimplifierFlatten.md` §25 and §29: `ref` (the dual convention
switched off, the engine of `master` `faad13a2`) or `dual` (the default of the engine since mission DUAL; internal switch
`DualSignConventionDisabled`). `ref` runs on any checkout; `dual` fails the run (exit code 3) on a checkout without the switch, and
so does a switch that does not read back its value. The audit variants of §25 (`V1b`, `C1`, `V1bC1`, `V1`, `V1C1`, `V1C2`, `C2`,
`dualC2`) are not part of the engine and are refused with an explicit error (harness failure, exit code 3). The summaries of `signs`
and `reference` print the requested and the effective convention. Under a convention the `reference` campaign compares it with
`ref`; without one it reads `DualSignConventionDisabled` when the checkout has it. The families `dualsubpos`, `dualsubneg`,
`dualmix`, `dualnocoef`, `dualshared`, `dualfactored`, `dualquot` and `dualinv` measure the convention.

Set `S5_KNF_VARIANT` to run any campaign under a combination of the corrections of `SimplifierFlatten.md` §26: `ref` (the three
off, the engine of `master` `b44a1c07`), `K`, `N`, `F`, `KN`, `KF`, `NF` or `KNF` (the default of the branch). The switches are
internal thread-static properties (`FactoredCoefficientFinishingDisabled`, `NegatedSumOrientationDisabled`,
`FactorOrientationDisabled`); a variant fails the run (exit code 3) when a switch it turns on is missing or does not read back its
value, and the summaries of `signs` and `reference` print the requested and the effective variant. It combines with
`S5_SIGN_VARIANT` on the audit checkout of §25 (the dual convention replayed on K/N/F). The reference campaign of the mission runs
with `S5_REFERENCE_SWITCH=FactoringSignConsistencyDisabled` (the three corrections switched off together).

The letter `3` adds the recognition of opposite sum factors of mission F3 (§27, `OppositeFactorRecognitionDisabled`): `KNF` is
then the engine of `master` `7ac4a329` (#728, F3 off), `KNF3` the default of the F3 branch, and `ref` turns all four off. The
reference campaign of F3 runs with `S5_REFERENCE_SWITCH=OppositeFactorRecognitionDisabled`; the families `f3pair`, `f3shared`,
`f3cancel`, `f3partial`, `f3nomatch`, `f3big`, `f3dag` and `f3ctrl` measure its cost.


Set `S5_SIGNC_VARIANT` to run any campaign under a negated-product variant of `SimplifierFlatten.md` §32 (mission SIGN-C): `ref`
(the engine as it is), `C1` (the negation of a product absorbed into a negative admitted coefficient only), `C2min` (both signs,
in the historical folds of `TryFoldNegation`, every simplifier), `C2F` (both signs, after the orientations N and F2, built-in
simplifier only) or `FC2` (before F2), each optionally suffixed `+nodual` (the dual convention off, the variant kept). The variants
are not part of the engine: they live in the audit commit of branch `exp/signc-variants`. `ref` runs on any checkout; any other
variant fails the run (exit code 3) on a checkout without the audit switches or when a switch does not read back its value. The
summaries of `signs` and `reference` print the requested and the effective variant, and `reference` compares the variant with
`ref` and prints the active variant, the reference variant, the state of the dual convention and the other selectors. `S5_SIGNC_VARIANT`
is refused (exit code 3) together with `S5_SIGN_VARIANT` (both set the dual convention) or `S5_REFERENCE_SWITCH` (another comparison). The families `scneg`, `scalt`, `scmixsum`, `scfactneg`, `scnocoef`, `scshared` and `scnest` measure the negated products.

Set `S5_P1_VARIANT` to run any campaign under an opposite-coefficient variant of `SimplifierFlatten.md` §33 (mission SIGN-P1): `ref` (the engine as it is), `A` (recognition before the historical comparisons of `AdditionOfEqualsElements`), `B` (residual), `C` (residual, through the historical difference), each optionally suffixed `+W` (the widened `TryAddOppositeProduct`). The variants live in branch `exp/p1-variants`; `ref` runs on any checkout, any other variant fails the run (exit code 3) on a checkout without the audit switches or when a switch does not read back; `S5_P1_VARIANT` is refused together with `S5_SIGNC_VARIANT`, `S5_SIGN_VARIANT` or `S5_REFERENCE_SWITCH`. `reference` compares the variant with `ref`; without a variant it toggles `OppositeCoefficientFactoringDisabled`, the switch of the integrated factoring. The families `p1pair`, `p1flat`, `p1alt`, `p1extra`, `p1mixsum`, `p1shared`, `p1diffmag` and `p1nocoef` measure it.

Set `S5_P3_VARIANT` to run any campaign under a factored-coefficient variant of `SimplifierFlatten.md` §34 (mission SIGN-P3): `ref` (the extraction of a further common factor off, internal switch `FactoredCoefficientExtractionDisabled`: the engine of `master` `03234a6b`) or `C` (the integrated extraction). The audit variants `C1` (one extraction), `Caug` (augmented and negated coefficients, no size bound), `A` (the bounded CommonFactors mode of K widened), `B` (the comparison sequence only), `AC` and `CN` live in branch `exp/p3-variants` (selector `FactoredCoefficientExtractionVariant`); on a checkout without that selector they fail the run (exit code 3), as does a switch that does not read back. `S5_P3_VARIANT` is refused together with `S5_P1_VARIANT`, `S5_SIGNC_VARIANT`, `S5_SIGN_VARIANT` or `S5_REFERENCE_SWITCH`; `reference` compares the variant with `ref`, and without a variant it toggles `FactoredCoefficientExtractionDisabled`. The families `p3sum`, `p3diff`, `p3multi`, `p3grow`, `p3quot`, `p3nested`, `p3wide`, `p3shared` and `p3nomatch` measure it.

Mission FLATTEN-MULT (`SimplifierFlatten.md` §36) adds two internal switches for the `reference` campaign: `S5_REFERENCE_SWITCH=LeadingSubtrahendOrderDisabled` (the collection order of `AdditionWithNegate` of `master` `49202e0a`, the free cycles of L-3) and `S5_REFERENCE_SWITCH=EqualBaseFactorMergeDisabled` (the canonical product without the tail merges of Q-R1; every difference is the historical second call, `F · fixed`). The families `scfactneg`, `dualfactored`, `p3call` and `p3calldag` measure the cost of both; `trace "(0 - x) + ((0 - y) + (z / w))"` and `trace "(y * x) / (3 / (x ^ 2))"` are the minimal reproductions.

Mission FLATTEN-MULT-GLOBAL (`SimplifierFlatten.md` §37) adds three internal switches for the `reference` campaign:
`S5_REFERENCE_SWITCH=MultiplicativeFlattenDisabled` (the global multiplicative normalization off: the engine of `master` `4c16f2ba`),
`S5_REFERENCE_SWITCH=MultiplicativeCancellationDisabled` (direct and inverted occurrences kept apart, the alternative contract of §37.9)
and `S5_REFERENCE_SWITCH=PowerFactoringDisabled` (integer powers atomic for the global factoring, §37.10). `trace "(a*b)^2*(a*c)^3"`,
`trace "((a*b)*(c/d))/(e*(a/b))"` and `trace "x^2 + x"` show the three mechanisms; the left comb `x * p0 * ... * x` measures the cost of
the levels the normalization removes (§37.12).
Mission FLATTEN-SUBCACHE (`SimplifierFlatten.md` §38) adds `S5_SWITCHES`, a comma-separated list of internal static `bool` switches of
`ExpressionSimplifier` or `ExpressionTransformer` set on the worker thread of every campaign (`S5_SWITCHES=SubFlattenCacheDisabled`
compares the engine without its sub-flatten cache; an unknown name fails the run), the `cache` counters of `profile` (the generic
extractions and the sub-flatten cache, internal `FlattenCacheStatistics`) next to the factoring counters of `admission`
(`MonomialAnalyses`, `MultiplicityQueries`, `AtomicKeyComparisons`...), and the families `gfcommon`, `gfdistinct`, `gffactors`, `gfpow`,
`gfquot`, `gfatomic`, `gfdag` (sums of products for the global factoring), `atomdistinct`, `atomequal`, `atomfar` (atomic factors, R8)
and `topcall` (a raw call times a long product, L-15), and `r16coef` (a coefficient of `n + 2` terms holding a constant call, refused past 16 terms by a bounded walk, R16). `atomequal` and the second call of `topcall` grow exponentially on `master` as
well (a raw call at the bottom of a right-associated product, treated level by level): bound their profiles with a hard time limit.
Mission FLATTEN-MULT-GROUPS (`SimplifierFlatten.md` §40) adds the internal switch `MultiplicativeCallGroupsDisabled` (raw calls refuse their
multiplicative chain and no pair rule runs: the engine of `master` `53ca4948`; `S5_REFERENCE_SWITCH=MultiplicativeCallGroupsDisabled` or
`S5_SWITCHES=MultiplicativeCallGroupsDisabled`), the counters `PairClassifications`, `PairCandidates`, `PairAttempts`, `PairApplied`,
`PairRejected` and `PairBoundReached` of `admission`, and the families `l16a` to `l16d` (a call, a power, both, a parameter at the bottom
of a right comb: L-16), `l16aL`, `l16cL`, `l16aB`, `l16cB` (left and balanced associations), `l16trig` (`Sin / Cos` at the bottom),
`l16far` (a distant `Sin ... / Cos`), `l16tan` (`Cos * Tan` at the bottom) and `l16mixed` (calls of one signature with distinct
arguments). On `master`, `l16c` and the second call of `l16cB` are exponential: bound their profiles.
The review of #741 adds the counter `PairExaminations` and the families `pairsin` (sines only: no pair examined), `pairsincos` (sines times
cosines, all direct: `n²` examinations, no dispatch), `pairdiv` (`k²` sines over cosines of distinct arguments, `k = √n`: the dispatch
bound and the oversized groups of R3), `pairmatch` (`n` matching `Sin / Cos` pairs) and `pairmulti` (`Sin`, `Cos`, `Tan` of one argument,
interleaved: transformations in sequence).
Mission FLATTEN-POWER (`SimplifierFlatten.md` §41) adds two-argument functions to the templates, `pow(a, b)` (`Math.Pow`) and
`dpow(a, b)` (`double.Pow`), next to `a ^ b` (the power node); the internal switches `ObservedComparisonMemoDisabled` (P15 off, the
comparison of L-20) and `MultiplicativeRawPowersDisabled` (raw fractional and symbolic powers refuse their chain and only the merge of
mission FLATTEN-SUBCACHE runs: the engine before L-16b; also `S5_REFERENCE_SWITCH=MultiplicativeRawPowersDisabled`); the counters
`RawPowerAdmissions`, `PowerBaseComparisons` and `PowerBaseMerges` of `admission`; and the families `l16e` to `l16i` (the families E to I of
the mission at the bottom of a right comb: `x0 ** 0.5`, `x0 ** y`, `Math.Pow(x0, 0.5)`, `Math.Pow(x0, y)`, `double.Pow(x0, y)`, each times
`Sin(z)`), `l16j` (`Math.Pow(x0, 2) * Sin(z)`), `l16eL`, `l16fL`, `l16eB`, `l16fB` (left and balanced associations), `powdistinct`
(distinct symbolic powers), `powsame` (symbolic powers of one base among parameters), `powfrac` (fractional powers, a repeated base),
`powcomposite` (powers of one composite base), `powmixed` (integer and symbolic powers of one base), `powcalls` (`Math.Pow` and
`double.Pow` of one base), `powexp` (composite exponents of one base) and `powint` (integer powers only, the control of the optimized
path). On `master`, `l16e`, `l16f` and the second call of `l16g` to `l16i` are exponential: bound their profiles.
The review of #742 (§41.10) adds the counters `PowerMergeClassifications`, `PowerMergeReintegrations`, `ExponentTermVisits`,
`ExponentLinearTerms`, `ExponentLinearSums`, `ExponentExactnessRefusals` and `ExponentWalkRefusals` of `admission`, and the families
`powearly` (a non-linear exponent first: the linear collection stops at once), `powlate` (a non-linear exponent last), `powshared`
(exponents sharing one sub-sum, never developed) and `powbig` (an integer part beyond `2^53`, the merge refused).
Mission M1 — CONVERGENCE (`SimplifierFlatten.md` §42) adds the internal switches `UnitDivisorFinishingDisabled` (R2: the `/ 1` left by a
declined finishing is kept), `ReciprocalMergeDisabled` (R3: the reciprocals prepared from `d ** -1` stay opaque terms) and
`CompositeCoefficientTermsDisabled` (KM: K admits atomic terms and constant calls only), usable in `S5_SWITCHES` to measure each step
(`S5_SWITCHES=ReciprocalMergeDisabled,CompositeCoefficientTermsDisabled` is R2 alone); the counters `CoefficientCompositeAdmissions` and
`CoefficientScanVisits` (the single walk past the K decision, L-19) of `admission` are listed by `profile` with the others.
Mission M2 — FACTORING-COMPLETENESS (`SimplifierFlatten.md` §43) adds the internal switches `CoefficientCommonFactorsDisabled` (H: K keeps
the historical monomials, no pair merge), `CoefficientGcdDisabled` (D: no common divisor of the coefficients),
`AtomicBaseMultiplicityDisabled` (B: only parameters carry a multiplicity) and `CompositeGroupRecognitionDisabled` (E/G: no dispersed sum
factor, the KM sub-sum guard as in M1), and `FactoringCompletenessDisabled`, which sets the four (the engine of `master` `f3ec4f73`); all are
usable in `S5_SWITCHES`. The counters `CoefficientDivisors`, `CoefficientSumPairMerges` and `DispersedSumFactorings` of `admission` are listed
by `profile`. The families `m2disp` (a sum factor dispersed in the chain, refused past 16 terms), `m2gcd` (coefficients 6, 12, 18, 24 of a
whole chain), `m2atom` (powers 1 to 3 of `Sin(z)`) and `m2coef` (pairs `2*(b + yi) + 2*(c + yi)`, the coefficient common factors of K)
measure each recognition and enter the convergence corpus at n = 2, 3, 4, 6, 8.
Exit codes: `0` no anomaly, `1` anomalies found, `2` usage error, `3` harness failure, `5` a case exceeded `--timeout`, `6` the
managed heap exceeded `--memory` (MB). On `5` and `6` the case is appended to `<campaign>-aborted.txt`; `run-audit.ps1` resumes
the campaign after it (`--start`, `--resume`).

## Output

Each campaign writes `<campaign>.jsonl` (one record per case), `<campaign>-anomalies.jsonl` (with the seed, the generator
options and, for the first occurrence of each signature, the reduced counterexample) and `<campaign>-summary.md`.
`environment.txt` records the commit, the machine, the runtime and the parameters; `measure.jsonl` holds the complexity points.

## Reading the results

- Timings are only comparable within one campaign on one machine; compare counters (visits, comparer simplifications, user
  calls) across machines. Measure on an idle machine, never while another campaign runs.
- `ieee`, `extreme`, `rounding` and `signedZero` differences are the latitude of the S3 symbolic contract (NaN, infinities,
  signed zeros, reassociation, extreme magnitudes). A `VALUE` difference with moderate inputs can still be a domain precondition
  of the contract (`0^x -> 0` for `x = 0`): check the reduced counterexample before calling it a defect.
- A refusal by the default limits is a controlled outcome, not a loop: `terminate` traces it and only a confirmed recurrence
  (`cycle`, `expansion`) is a rewrite loop.

Mission CONSOLIDATION (`SimplifierFlatten.md` §44–§48) adds, for `S5_SWITCHES`, the historical switches `CompositeBaseRecognitionDisabled`,
`InverseBaseMultiplicityDisabled`, `SumPowerFactoringDisabled`, `MultiplicativeCompletenessDisabled` (M2b) and
`CanonicalSignConventionDisabled` (M3), and two opt-in switches that turn a capability **on** when listed: `LinearChainDivisorEnabled`
(Flatten C1) and `PolynomialFactoringEnabled` (M4). New `admission` counters: `CompositeBaseCandidates`, `CompositeBaseComparisons`,
`CompositeBaseRecognitions`, `CompositeBaseRestorations`, `LinearQuotientAdmissions`, `LinearQuotientRefusals`, `SumPowerAdmissions`,
`SumFactorRefusals`, `SumPowerChains`, `LinearChainDivisors`, `PolynomialFactorings`. The `trace` command needs `^` for powers and
lowercase function names (`sin(x)^2`), as every template of the corpus.
