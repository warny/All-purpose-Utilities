# AUDIT-FACTORING prototypes (#743) — never merge

Prototypes switched on by the environment variable `AF_PROTO` (letters): `K` inert factorable calls admitted by the K walk
(`HasFewCoefficientTerms`), `M` any term of at most 32 nodes accepted by `HasFewExtractionNodes`, `S` sums as factors of factorable
products (`IsFactorableFactor`). Base: master `2cdb1a70`.

Reproduction (Windows PowerShell 5.1):

    dotnet build tests\ExpressionSimplifierAudit\ExpressionSimplifierAudit.csproj --configuration Release '-p:AuditUtilsRoot=<worktree>\'
    $env:AF_PROTO = 'KM'
    powershell -File launch.ps1 -Root <worktree> -Tag af-protoKM -Steps 'stability,stabilitybind,s5' -NoBuild
    python compare.py <run-master> <run-protoKM>
    powershell -File probe.ps1 -List cases-all.txt -Out probe-KM.md -Exe <harness exe>

`launch.ps1` and `compare.py` are copies of the campaign scripts used by the audit (they expect `tests/OpaqueConstantEqualityProbes/drive.ps1`).
`results/` holds the summaries and anomaly lists of the three reference runs (master, K, KM); raw campaign outputs are not versioned.
