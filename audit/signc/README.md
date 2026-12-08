# Mission SIGN-C — experimental material (not for merge)

Branch `exp/signc-variants`, independent of `master` and **never to be merged**. It holds the experimental variants of the
absorption of a lone negation into an admitted coefficient measured by `docs/expressions/SimplifierFlatten.md` §32 (PR #735), on
base `master` `5556049a`.

## Contents

| Path | What it is |
|---|---|
| commit `43846700` | The variants REF, C1, C2min, C2F, FC2 behind thread-static audit switches (`NegatedProductVariant`, `NegatedProductVariantWithoutDual`), the harness switch `S5_SIGNC_VARIANT`, the `signc` probe and the `sc*` families. |
| `c2f-production-candidate.patch` | The production candidate C2-F (`TryAbsorbNegatedProduct` at the three negation sites after N and F2, internal switch `NegatedProductAbsorptionDisabled`, counters `NegatedProductsAbsorbed` and `NegatedProductSuspensions`), diff against `5556049a`. **Not validated for production.** |
| `scripts/` | The campaign drivers: `launch-base.ps1` (baseline), `launch-var.ps1 -Variant <v>` (S5, stability free and bound, reference, signs), `launch-fam.ps1 -Variant <v>` (the four `NaN` configurations, the permissive policy, complexity, DAG probes, 48 families at sizes 4–32), `suites.ps1`. Paths are those of the audit workstation (`E:\wt\signc-base`, `E:\wt\signc-exp`, `E:\projets\signc`). |
| `tools/` | `cmpcamp.py <base camp> <other camp> [-v]` (anomaly sets record by record, `converge` first results, stability, `signs`), `cmpmeasure.py <a.jsonl> <b.jsonl>` (work counters point by point). |
| `reproductions/` | The minimal reproductions: `extra-h.txt` (F2 interactions), `extra-k.txt` (P1 opposite coefficients), `extra-3713.txt` (P3), `extra-3759.txt` (P4 and P2), traces of nested#3713 under REF and C2F. Run with `ExpressionSimplifierAudit.exe signc --templates <file>`. |
| `results/` | The compact outputs: summaries, anomaly sets, `signc.tsv`, `measure.jsonl`, `dagprobe.jsonl`, drive logs, for `base` and every `var-*` run. The full raw outputs (628 MB: every record of every campaign) stay on the audit workstation in `E:\projets\signc`. |

## Campaign parameters

S5 campaigns 4,000 seeds and 4,000 nested compositions (`drive.ps1` of `tests/OpaqueConstantEqualityProbes`), stability free and
bound (`S5_AUDIT_BIND=1`) on the same corpora, `reference` and `signs` with 4,000 seeds, `NaN` configurations through
`S5_AUDIT_POLICY` (`nan-mathematical,arithmetic,runtime,usercode`, `trust,nan-mathematical,arithmetic,runtime,usercode`,
`nan-aggressive,arithmetic,runtime,usercode`, `permissive`), every step under the watchdog (`Invoke-Watched.ps1`, step limit
10,800 s), harness built in Release. Launch the drivers with `pwsh` (Windows PowerShell 5.1 logs empty exit codes).

## Rebuilding C2-F on a future `master`

1. Lift the prerequisites first (§32.9 of `SimplifierFlatten.md`): P1 opposite coefficients, P2 quotient signs, P3 factored
   coefficient sums, P4 L-3. C2-F measured before them is rejected.
2. Create a worktree of the new `master` and apply the candidate:
   `git apply --3way audit/signc/c2f-production-candidate.patch` (the three sites are `FinalizeExpression` after
   `TryOrientNegatedProduct`, `BuildOrientedNegation` after `TryOrientNegatedProduct`, and `BuildNegation`, which becomes an
   instance method). If the context moved, reapply by hand: the method `TryAbsorbNegatedProduct` (in
   `ExpressionSimplifier.DualSignConvention.cs`) is self-contained and reuses `TryNegateDirectCoefficient`.
3. Keep the order fold → N → F2 → absorption at every site (C2min and F-C2 contradict F2), the gate `StabilizesRebuiltForms`, the
   dual switch (C2 without the dual convention adds 109 multi-pass cases) and the user-code guard.
4. Replay the campaigns of §32 with these drivers against the new base, the OCE user-call probes (not measured in SIGN-C), and the
   families, `scfactneg` first. Revise `ExpressionSimplifierNegatedProductTests`: its prerequisite tests pin limits of
   `5556049a`, not contracts. The exactness, security and effect obligations of a production change all apply.
