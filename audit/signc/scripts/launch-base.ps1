# Mission SIGN-C phase A: baseline of master 5556049a (worktree E:\wt\signc-base), every process under the watchdog.
$ErrorActionPreference = 'Continue'
$root = 'E:\wt\signc-base'
$probes = Join-Path $root 'tests\OpaqueConstantEqualityProbes'
$out = 'E:\projets\signc\base'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$log = Join-Path $out 'launch.log'
function Write-Note([string] $t) { Add-Content $log ((Get-Date -Format o) + ' ' + $t) }
Remove-Item Env:\OCE_EQ_VARIANT -ErrorAction SilentlyContinue
Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
Remove-Item Env:\S5_SIGN_VARIANT -ErrorAction SilentlyContinue
& "$probes\drive.ps1" -Root $root -Out "$out\camp" -NoBuild -StepLimitSeconds 10800 -Steps @('s5','stability','stabilitybind','reference','signs','complexity','dagprobe')
Write-Note 'campaigns done'
foreach ($pair in @(@('nanmath', 'nan-mathematical,arithmetic,runtime,usercode'), @('nantrust', 'trust,nan-mathematical,arithmetic,runtime,usercode'), @('nanaggr', 'nan-aggressive,arithmetic,runtime,usercode'), @('permissive', 'permissive'))) {
    $env:S5_AUDIT_POLICY = $pair[1]
    & "$probes\drive.ps1" -Root $root -Out "$out\camp-$($pair[0])" -NoBuild -StepLimitSeconds 10800 -Steps @('s5','stability','stabilitybind')
    Write-Note "nan $($pair[0]) done"
}
Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
Write-Note 'ALL DONE'
