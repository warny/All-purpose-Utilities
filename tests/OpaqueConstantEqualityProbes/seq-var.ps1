param([string]$Variant, [string]$Tag, [switch]$Campaigns, [switch]$Nan, [switch]$Cx, [string[]]$Families = @(), [int[]]$Sizes = @(4, 6, 8, 10, 12, 16, 20, 24, 32))
$ErrorActionPreference = 'Continue'
$Root = 'E:\wt\oce-exp'
$drive = 'E:\projets\oce-audit\drive.ps1'
$log = "E:\projets\oce-audit\seq-$Tag.log"
$env:OCE_EQ_VARIANT = $Variant
Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
if ($Campaigns) {
    & $drive -Root $Root -Out "E:\projets\oce-audit\$Tag" -NoBuild -Steps @('s5', 'stability', 'stabilitybind', 'signs')
    Add-Content $log ((Get-Date -Format o) + " $Tag campaigns done")
}
if ($Nan) {
    foreach ($pair in @(@('nanmath', 'nan-mathematical,arithmetic,runtime,usercode'), @('nantrust', 'trust,nan-mathematical,arithmetic,runtime,usercode'), @('nanaggr', 'nan-aggressive,arithmetic,runtime,usercode'), @('permissive', 'permissive'))) {
        $env:S5_AUDIT_POLICY = $pair[1]
        & $drive -Root $Root -Out "E:\projets\oce-audit\$Tag-$($pair[0])" -NoBuild -Steps @('s5', 'stability', 'stabilitybind')
    }
    Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
    Add-Content $log ((Get-Date -Format o) + " $Tag nan done")
}
if ($Cx) {
    & $drive -Root $Root -Out "E:\projets\oce-audit\cx-$Tag" -NoBuild -Steps @('complexity', 'dagprobe')
    Add-Content $log ((Get-Date -Format o) + " $Tag cx done")
}
$exe = Join-Path $Root 'tests\ExpressionSimplifierAudit\bin\Release\net9.0\ExpressionSimplifierAudit.exe'
foreach ($family in $Families) {
    foreach ($n in $Sizes) {
        & $exe measure $family $n --unlimited --out "E:\projets\oce-audit\fam-$Tag" --timeout 60 *> $null
        if ($LASTEXITCODE -ne 0) { Add-Content "E:\projets\oce-audit\fam-$Tag\stopped.txt" "$family $n exit $LASTEXITCODE"; break }
        & $exe profile $family $n --out "E:\projets\oce-audit\fam-$Tag" --timeout 60 *> $null
    }
}
Add-Content $log ((Get-Date -Format o) + " $Tag SEQ DONE")
