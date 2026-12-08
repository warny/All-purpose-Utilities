# Mission SIGN-C phase F/U: campaigns of one experimental variant (worktree E:\wt\signc-exp), every process under the watchdog.
param([Parameter(Mandatory = $true)] [string] $Variant, [string[]] $Steps = @('s5','stability','stabilitybind','reference','signs'), [switch] $Nan)
$ErrorActionPreference = 'Continue'
$root = 'E:\wt\signc-exp'
$probes = 'E:\wt\signc-base\tests\OpaqueConstantEqualityProbes'
$tag = $Variant.Replace('+', '_')
$out = "E:\projets\signc\var-$tag"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$log = Join-Path $out 'launch.log'
function Write-Note([string] $t) { Add-Content $log ((Get-Date -Format o) + ' ' + $t) }
Remove-Item Env:\OCE_EQ_VARIANT -ErrorAction SilentlyContinue
Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
Remove-Item Env:\S5_SIGN_VARIANT -ErrorAction SilentlyContinue
$env:S5_SIGNC_VARIANT = $Variant
Write-Note "variant $Variant"
& "$probes\drive.ps1" -Root $root -Out "$out\camp" -NoBuild -StepLimitSeconds 10800 -Steps $Steps
Write-Note 'campaigns done'
if ($Nan) {
    foreach ($pair in @(@('nanmath', 'nan-mathematical,arithmetic,runtime,usercode'), @('nantrust', 'trust,nan-mathematical,arithmetic,runtime,usercode'), @('nanaggr', 'nan-aggressive,arithmetic,runtime,usercode'), @('permissive', 'permissive'))) {
        $env:S5_AUDIT_POLICY = $pair[1]
        & "$probes\drive.ps1" -Root $root -Out "$out\camp-$($pair[0])" -NoBuild -StepLimitSeconds 10800 -Steps @('s5','stability','stabilitybind')
        Write-Note "nan $($pair[0]) done"
    }
    Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
}
Write-Note 'ALL DONE'
