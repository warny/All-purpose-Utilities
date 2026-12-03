# Opaque-constant equality probes (mission OCE)

Reproductions of `docs/expressions/OpaqueConstantEqualityArchitecture.md`. Not part of `Utils.sln`, not packable, never run by CI.
Each probe references `Utils` through the `UtilsRoot` property (default: this checkout), so it can run against a `master` worktree
or against the experimental branch `exp/oce-variants`, whose variants are selected by the `OCE_EQ_VARIANT` environment variable
(`master`, `A`, `D1g`, `D1gp`, `D2`, `D2g`, `D2gp`, `D2g0`, `D2gw`, `D3g`, `D3gp`, …).

## Variant check

The three probes share `Shared/VariantCheck.cs`: before measuring anything, a probe determines the variant of the engine it
actually loaded and prints it on its first line (`variant master (engine without the OCE switch)`, `variant master (experimental
engine, no variant requested)`, `variant D1g`, …). It exits with code 2, writes nothing and prints the reason on the error stream
when a variant is requested but the loaded engine has no switch (the run would be `master`), when the engine rejects the requested
name as unknown, or when the engine reports another variant. A run of one engine can therefore never be presented as a run of
another.

## Probes

| Probe | What it reproduces |
|---|---|
| `CallProbe` | The 171 user-call scenarios of mission DUAL (§29.14.2 of `SimplifierFlatten.md`). On `master` its `.txt` output is identical, line for line, to the record of PR #732; `.extra.tsv` holds the call, hash and counter totals. `.stacks.txt` is diagnostic: the rule that made each call (last frame) is deterministic, the intermediate frames depend on the JIT's inlining and may differ between two runs. `cmpcalls.py <base.txt> <other.txt> [v]` classifies the differences (call logs, exceptions, re-entrant results, trees, values). |
| `AdversarialProbe` | Phase D: the behaviors of a constant's `Equals`/`GetHashCode` (non-reflexive, asymmetric, stateful, throwing, re-entrant, inconsistent hash, …) and the kinds of values (inherited, typed-only and hidden equalities, structures, boxed BCL values, convertible values, a collectible type). `cmpadv.py` compares two outputs (allocations ignored). |
| `SubstitutabilityProbe` | Phase E: the 207 cases of the substitutability matrix (`WRONG` lines are transformations that change the value); 42 on `master`, 0 under D1g. |

The behavior selectors of `CallProbe` and `AdversarialProbe` are dictionaries of documented handlers (AGENTS.md).

```powershell
dotnet build .\CallProbe\CallProbe.csproj -c Release -p:UtilsRoot=E:\wt\oce-base\ -o .\out\call-base
.\out\call-base\OceCallProbe.exe .\calls\base
$env:OCE_EQ_VARIANT = 'D1g'
dotnet build .\CallProbe\CallProbe.csproj -c Release -p:UtilsRoot=E:\wt\oce-exp\ -o .\out\call-exp
.\out\call-exp\OceCallProbe.exe .\calls\D1g
python .\cmpcalls.py .\calls\base.txt .\calls\D1g.txt
```

## Scripts and the watchdog

The harness's own `--timeout` does not bound its `--unlimited` measurements (a `profile z 20` on `master` ran for more than an
hour). Every process the OCE scripts start therefore runs under `Invoke-Watched.ps1`: past its limit, the whole process tree is
killed (`taskkill /T /F`), the run returns 124, is recorded in an `aborted.jsonl` (command, limit, elapsed time, tails of its output
and error streams, whether the tree is gone), its complete output is kept in `<log>.aborted`, and it is never counted as a result
(a stopped measurement writes no `measure.jsonl` line; the family stops there and `stopped.txt` says `exit 124 (watchdog)`).
Checked on a short reproduction (`measure z 20` on `master`, limit 5 s; a `signs` step, limit 3 s; an `s5` step, limit 25 s): exit
124, no measurement recorded, no harness process left, the output kept.

| Script | Role |
|---|---|
| `drive.ps1` | The S5 campaigns of one checkout (from mission DUAL), each step under the watchdog (`-StepLimitSeconds`). |
| `seq-var.ps1` | Campaigns, `NaN` configurations, complexity and families of one variant (`-MeasureLimitSeconds`, `-ProfileLimitSeconds`). |
| `mutations.ps1` | The twelve mutations of §7.5, each in a separate worktree, restored by `git checkout`; builds and tests under the watchdog. |
| `Invoke-Watched.ps1`, `edit-helper.ps1` | The watchdog; exact text replacements for the mutations. |
| `famtable.py`, `cmpconv.py`, `trxfailed.py` | Family tables; first results and categories of `converge`; failed tests of `.trx` files. |

Paths (`E:\projets\oce-audit`, `E:\wt\…`) are those of the audit workstation and must be adapted.
