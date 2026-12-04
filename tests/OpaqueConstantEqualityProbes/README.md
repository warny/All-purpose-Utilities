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
hour). Every process the OCE scripts start (harness runs, builds, tests) therefore runs under `Invoke-Watched.ps1`. Past its
limit, the descendants of the process are identified (`Win32_Process`, by parent, created after the root), the tree is stopped with
`taskkill /T /F`, and the run returns 124 and is never counted as a result (a stopped measurement writes no `measure.jsonl` line;
the family stops there and `stopped.txt` says `exit 124 (watchdog)`). One JSON line of `aborted.jsonl` records the label (variant,
campaign, size), the command, the limit, the elapsed time, the request to stop the tree, the exit code and output of `taskkill`,
whether the root is gone, the descendants identified and those still alive, whether that check was possible, and the paths of the
two files that keep the complete standard output and error (named after the label, a timestamp and the process identifier, so
never overwritten, and kept even without an output file). The disappearance of the root is never presented as the disappearance
of the tree: a descendant created between the enumeration and `taskkill` is stopped by `/T` but not verified. Checked on short
reproductions: a process that ends normally or with an error keeps its exit code and its two streams in its log; a process past
its limit, and one with a child, are stopped (child identified, then verified gone); a `measure z 20` on `master` (limit 5 s), a
`signs` step (3 s) and an `s5` step (25 s) return 124 with no measurement recorded and no harness process left.

`drive.ps1` builds the harness under the watchdog too: a build that fails or is stopped is logged with its exit code and ends the
campaign (exit 3), so no step runs on an older harness. `mutations.ps1` saves the exact content of the mutated file and writes it
back in a `finally` block (a local change unrelated to the mutation survives), never runs a test after a failed or stopped build,
deletes the `.trx` files of an earlier run of the same entry, and records each entry in `mutation-status.jsonl` (`baseline`,
`tested`, `not-applicable`, `not-compilable`, `interrupted`); `mutres.py <out>` classifies only complete, fresh entries as
`detected` or `survived` against the baseline of their variant and reports every other one without counting it.

| Script | Role |
|---|---|
| `drive.ps1` | The S5 campaigns of one checkout (from mission DUAL), each step under the watchdog (`-StepLimitSeconds`). |
| `seq-var.ps1` | Campaigns, `NaN` configurations, complexity and families of one variant (`-MeasureLimitSeconds`, `-ProfileLimitSeconds`). |
| `mutations.ps1`, `mutres.py` | The twelve mutations of §7.5 on a worktree of the experimental branch (`-MutationFile` for short reproductions), and their classification. |
| `Invoke-Watched.ps1`, `edit-helper.ps1` | The watchdog; exact text replacements for the mutations. |
| `famtable.py`, `cmpconv.py`, `trxfailed.py` | Family tables; first results and categories of `converge`; failed tests of `.trx` files. |

Paths (`E:\projets\oce-audit`, `E:\wt\…`) are those of the audit workstation and must be adapted.
