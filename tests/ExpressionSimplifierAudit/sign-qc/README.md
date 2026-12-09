# SIGN-QC experimental variants (not to be merged)

Mission SIGN-QC (unified multiplicative sign convention, SIGN-P2 + C2-F). Record: `docs/expressions/SimplifierFlatten.md` §35 of
`master` (pull request #738, audit only). This branch, `exp/qc-variants`, holds the candidate engine and the harness selector; it is
kept on GitHub for a later integration attempt and must never be merged as is.

## Commits

| SHA | Content |
|---|---|
| `7b2137ab` | Reference: `master` after SIGN-P3 (#737). Every comparison of §35 is against it. |
| `4197a858` | Variants C, Q, QC, QC-M, QC-B, C-L (`ExpressionSimplifier.MultiplicativeSignConvention.cs`) and the selector `S5_QC_VARIANT`. Campaigns `run-C`, `run-Q`, `run-QC`. |
| `ed62486e` | Dual convention of subtracted quotients (normalization, magnitude grouping, value sign). Campaigns `run-Q2`, `run-QC2`. |
| `635aea52` | Ordering keys of signed quotients (`TryDeriveWithNestedBinaryOperand`), `FinishDivision` sign, signed quotients as additive negations of factored coefficients. **Candidate**: campaigns `run-Q3`, `run-QC3`, measurements `meas-*.jsonl`. |
| this folder | Reproducibility (README, scripts, patch); the harness header and `environment.txt` name the active variant. |

`candidate.patch` is `git diff 7b2137ab 635aea52 -- Utils`: the production part of the candidate (the harness part is in
`tests/ExpressionSimplifierAudit`, `AuditSupport.cs` and `Campaigns.Reference.cs`).

## Selector

`S5_QC_VARIANT` = `ref` (0, historical engine), `C` (1, lone negated products, C2-F), `Q` (2, float/double quotients), `QC` (3, both),
`QCM` (4, the coefficient before F2), `QCB` (5, QC and `BuildNegation`), `CL` (6, products in `BuildNegation` only). The selector is
thread-static (`ExpressionSimplifier.MultiplicativeSignVariant`, internal); the harness applies it and reads it back on every worker
thread (`MultiplicativeSignVariantSwitch.Apply`) and on the main thread for the header line
`SIGN-QC requested QC, effective MultiplicativeSignVariant=3`. Refused, the process failing before any case:

- an unknown value (`Unknown S5_QC_VARIANT: bogus`);
- a combination with `S5_P1_VARIANT`, `S5_P3_VARIANT`, `S5_SIGNC_VARIANT`, `S5_SIGN_VARIANT` or `S5_REFERENCE_SWITCH`;
- an engine without the selector (any checkout but this branch): `needs the SIGN-QC audit selector of branch exp/qc-variants`.

QC-M, QC-B and C-L were traced on cases only; no full campaign was run for them, and nothing says they behave as QC.

A future integration must verify the selector on every thread that runs a probe (the OCE probes run their own threads).

## Build

```powershell
dotnet build '.\tests\ExpressionSimplifierAudit\ExpressionSimplifierAudit.csproj' --configuration Release
```

Never rebuild a worktree whose harness a running campaign uses (the copy of `Utils.dll` fails or changes under it): build a second
worktree at the same commit.

## Campaigns

`launch.ps1` runs one configuration under the watchdog of `tests/OpaqueConstantEqualityProbes/drive.ps1` (taken from a reference
worktree, `-Probes`), output in `<OutRoot>\run-<Tag>`:

```powershell
# default policy: s5 (terminate, inventory, converge, canon, comparer, diff, effects, s3), stability, stabilitybind, reference, signs
pwsh -NoProfile -File .\launch.ps1 -Root 'E:\wt\qc-exp2' -Tag 'QC3' -Variant 'QC' -Probes 'E:\wt\qc-base\tests\OpaqueConstantEqualityProbes'
# the three other NaN configurations (nanmath, nantrust, nanaggr), the permissive policy and the signc probe only
pwsh -NoProfile -File .\launch.ps1 -Root 'E:\wt\qc-exp2' -Tag 'QC3' -Variant 'QC' -Steps none -Nan -SignC
# the reference: the same with -Variant '' on a worktree of the reference commit (Start-Process drops an empty argument: omit it)
```

Parameters (recorded in `environment.txt`): seeds 4,000, nested 4,000, types double, float, int, long, decimal, int?, uint, case timeout
60 s, memory 6,144 MB, production budgets (no `--unlimited`). The corpus has 70,925 `converge` cases.

Comparison, record by record:

```powershell
python .\cmpcamp.py 'E:\projets\qc\run-base\camp' 'E:\projets\qc\run-QC3\camp' -v      # converge, stability, signs, anomalies
python .\cmpmeasure.py 'E:\projets\qc\meas-ref.jsonl' 'E:\projets\qc\meas-QC.jsonl'    # complexity
```

## Minimal reproductions

- Spec forms and residues, one case: `ExpressionSimplifierAudit.exe trace "-((2 * x) / y)"` with `S5_QC_VARIANT` set.
- Named corpus cases: `cases.ps1 -Exe <exe> -Variants 'ref,C,QC' -LabelFile .\named-labels.txt` (the 17 cases of phase B) or
  `.\residue-labels.txt` (the residues of §35.6); it reports the number of calls to the fixed point and the first result.
- L-3q, on `master` too: `trace "(0 - x) + ((0 - y) + (z / w))" --events 80` (`AdditionWithNegate` reverses the tie).
- Q-R1, on `master` too: `trace "(y * x) / (3 / (x ^ 2))"`.
- effects#3102: `replay effects 3102` (`master`: `... + (2 * z)`; C and QC: `... + (0 - (-2 * z))`).
- `scfactneg` growth: `scfactneg.ps1 -Exe <exe> -Variant QC` (sizes 4, 8, 16, 32 of the same family, REF then the variant).
- Phase AL: `measure p3call 32` and `measure p3calldag 32` without `--unlimited` (clean `ResourceLimit` refusals).

## Raw results (not in the repository)

`E:\projets\qc` on the machine of the mission: `run-base` (reference, all configurations and `signc`), `run-C`, `run-Q`, `run-QC`
(`4197a858`, all configurations), `run-Q2`, `run-QC2` (`ed62486e`, default policy), `run-Q3` (`635aea52`, default), `run-QC3`
(`635aea52`, all configurations and `signc`), `meas-ref.jsonl`, `meas-C.jsonl`, `meas-QC.jsonl` (14 families × 4 sizes on `635aea52`).

## Rebuilding on a future master

1. Branch from the new `master`; apply `candidate.patch` (`git apply --3way`), resolve against the sign code of the new engine
   (`FinalizeExpression`, `BuildOrientedNegation`, `NormalizeSubtractedCoefficients`, `DualGroupingEqualityComparer`, `FinishDivision`,
   `HasAdditiveNegation`).
2. Cherry-pick the harness part (`MultiplicativeSignVariantSwitch`, `Campaigns.Reference.cs`, the header line) and this folder.
3. Re-run the reference and the variant on the same harness, then the comparisons above. Open review points before an integration:
   §35.10 of the record (grouping of quotient carriers, reconstruction before the user-code guard, recognition with or without direct
   negations) and the full validation list of §35.8.
