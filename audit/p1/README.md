# Mission SIGN-P1 — experimental material (not for merge)

Branch `exp/p1-variants`, based on `master` `98f6ec48`, **never to be merged**. It holds the variants of the factoring of opposite
coefficients measured by `docs/expressions/SimplifierFlatten.md` §33 (branch `fix/expression-opposite-coefficient-factoring`).

| Path | What it is |
|---|---|
| `Utils/Expressions/ExpressionSimplifier.OppositeCoefficients.cs` | The variants behind thread-static audit switches: `OppositeCoefficientVariant` (`null` = REF, `A`, `B`, `C`), `OppositeProductWidened` (W), `OppositeCoefficientF3GuardOff`, `OppositeCoefficientPretestOff`. |
| `tests/ExpressionSimplifierAudit` | `S5_P1_VARIANT` (read back, exit code 3 on a checkout without the switches) and the `p1*` families. |
| `scripts/` | `launch.ps1 -Root <worktree> -Tag <t> [-Variant <v>] [-Nan] [-Fam] [-ReferenceSwitch <s>]`, `measure-variants.ps1`, `suites.ps1`, `mutations-sign-p1.psd1` (for `tests/OpaqueConstantEqualityProbes/mutations.ps1 -MutationFile`). Paths are those of the audit workstation (`E:\wt\p1-base`, `E:\wt\p1-exp`, `E:\wt\p1-c2f`, `E:\projets\p1`). Launch with `pwsh`. |
| `tools/` | `cmpcamp.py`, `cmpmeasure.py` (from SIGN-C), `cmpvariants.py` (family costs of the five configurations). |
| `reproductions/` | Templates for `ExpressionSimplifierAudit.exe signc --templates <file>` (single-letter placeholders). |
| `results/` | Summaries, anomaly sets and logs of `base` (REF), `A`, `B`, `C`, `BW` and `c2f` (C2-F on P1), family measures, `signc` tables, mutation statuses. The full raw outputs stay in `E:\projets\p1`. |

C2-F on P1 lives in branch `exp/p1-c2f`: the production branch plus `audit/signc/c2f-production-candidate.patch`, compared with
`S5_REFERENCE_SWITCH=NegatedProductAbsorptionDisabled`.
