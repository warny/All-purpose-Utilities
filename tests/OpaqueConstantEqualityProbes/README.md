# Opaque-constant equality probes (mission OCE)

Reproductions of `docs/expressions/OpaqueConstantEqualityArchitecture.md`. Not part of `Utils.sln`, not packable, never run by CI.
Each probe references `Utils` through the `UtilsRoot` property (default: this checkout), so it can run against a `master` worktree
or against the experimental branch `exp/oce-variants`, whose variants are selected by the `OCE_EQ_VARIANT` environment variable
(`master`, `A`, `D1g`, `D1gp`, `D2`, `D2g`, `D2gp`, `D2g0`, `D2gw`, `D3g`, `D3gp`, …). A probe refuses a requested variant the
engine does not have (exit code 2); the engine itself throws on an unknown value.

| Probe | What it reproduces |
|---|---|
| `CallProbe` | The 171 user-call scenarios of mission DUAL (§29.14.2 of `SimplifierFlatten.md`). On `master` its `.txt` output is identical, line for line, to the record of PR #732. `cmpcalls.py <base.txt> <other.txt> [v]` classifies the differences (call logs, exceptions, re-entrant results, trees, values). |
| `AdversarialProbe` | Phase D: the behaviors of a constant's `Equals`/`GetHashCode` (non-reflexive, asymmetric, stateful, throwing, re-entrant, inconsistent hash, …) and the kinds of values (inherited, typed-only and hidden equalities, structures, boxed BCL values, convertible values, a collectible type). `cmpadv.py` compares two outputs. |
| `SubstitutabilityProbe` | Phase E: the 207 cases of the substitutability matrix (`WRONG` lines are transformations that change the value); 42 on `master`. |

```powershell
dotnet build .\CallProbe\CallProbe.csproj -c Release -p:UtilsRoot=E:\wt\oce-base\ -o .\out\call-base
.\out\call-base\OceCallProbe.exe .\calls\base
$env:OCE_EQ_VARIANT = 'D1gp'
dotnet build .\CallProbe\CallProbe.csproj -c Release -p:UtilsRoot=E:\wt\oce-exp\ -o .\out\call-exp
.\out\call-exp\OceCallProbe.exe .\calls\D1gp
python .\cmpcalls.py .\calls\base.txt .\calls\D1gp.txt
```

The scripts are the ones the record was measured with; their paths (`E:\projets\oce-audit`, `E:\wt\…`) are those of that
workstation and must be adapted: `drive.ps1` (the S5 campaigns of one checkout, from mission DUAL), `seq-var.ps1` (campaigns,
`NaN` configurations, complexity and families of one variant), `mutations.ps1` (the twelve mutations of §7.5, each in a separate
worktree, restored by `git checkout`), `famtable.py` (family tables), `cmpconv.py` (first results and categories of `converge`),
`trxfailed.py` (failed tests of `.trx` files).
