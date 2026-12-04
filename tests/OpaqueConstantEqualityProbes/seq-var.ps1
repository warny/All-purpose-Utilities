<#
.SYNOPSIS
    Mission OCE: the campaigns, NaN configurations, complexity and families of one variant of the experimental branch.

.DESCRIPTION
    Every harness process runs under the external watchdog of Invoke-Watched.ps1 (the harness's own --timeout does not bound the
    --unlimited measurements). A point stopped by the watchdog returns 124, is recorded in <out>\fam-<tag>\aborted.jsonl and in
    stopped.txt, writes no measurement, and ends the family (larger sizes are not attempted). Paths are those of the audit
    workstation (Root, OutRoot); adapt them.
#>
param(
    [Parameter(Mandatory = $true)] [string] $Variant,
    [Parameter(Mandatory = $true)] [string] $Tag,
    [switch] $Campaigns,
    [switch] $Nan,
    [switch] $Cx,
    [string[]] $Families = @(),
    [int[]] $Sizes = @(4, 6, 8, 10, 12, 16, 20, 24, 32),
    [string] $Root = 'E:\wt\oce-exp',
    [string] $OutRoot = 'E:\projets\oce-audit',
    [int] $MeasureLimitSeconds = 600,
    [int] $ProfileLimitSeconds = 300,
    [int] $StepLimitSeconds = 7200
)

$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'Invoke-Watched.ps1')
$drive = Join-Path $PSScriptRoot 'drive.ps1'
$log = Join-Path $OutRoot "seq-$Tag.log"
$env:OCE_EQ_VARIANT = $Variant
Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
if ($Campaigns) {
    & $drive -Root $Root -Out (Join-Path $OutRoot $Tag) -NoBuild -StepLimitSeconds $StepLimitSeconds -Steps @('s5', 'stability', 'stabilitybind', 'signs')
    Add-Content $log ((Get-Date -Format o) + " $Tag campaigns done")
}
if ($Nan) {
    foreach ($pair in @(@('nanmath', 'nan-mathematical,arithmetic,runtime,usercode'), @('nantrust', 'trust,nan-mathematical,arithmetic,runtime,usercode'), @('nanaggr', 'nan-aggressive,arithmetic,runtime,usercode'), @('permissive', 'permissive'))) {
        $env:S5_AUDIT_POLICY = $pair[1]
        & $drive -Root $Root -Out (Join-Path $OutRoot "$Tag-$($pair[0])") -NoBuild -StepLimitSeconds $StepLimitSeconds -Steps @('s5', 'stability', 'stabilitybind')
    }
    Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
    Add-Content $log ((Get-Date -Format o) + " $Tag nan done")
}
if ($Cx) {
    & $drive -Root $Root -Out (Join-Path $OutRoot "cx-$Tag") -NoBuild -StepLimitSeconds $StepLimitSeconds -Steps @('complexity', 'dagprobe')
    Add-Content $log ((Get-Date -Format o) + " $Tag cx done")
}
$exe = Join-Path $Root 'tests\ExpressionSimplifierAudit\bin\Release\net9.0\ExpressionSimplifierAudit.exe'
$familyOut = Join-Path $OutRoot "fam-$Tag"
New-Item -ItemType Directory -Force $familyOut | Out-Null
$aborted = Join-Path $familyOut 'aborted.jsonl'
foreach ($family in $Families) {
    foreach ($n in $Sizes) {
        $code = Invoke-Watched -FilePath $exe -ArgumentList @('measure', $family, "$n", '--unlimited', '--out', $familyOut, '--timeout', '60') -LimitSeconds $MeasureLimitSeconds -AbortLog $aborted -Label "$Variant-$family-$n-measure"
        if ($code -ne 0) {
            Add-Content (Join-Path $familyOut 'stopped.txt') ("$family $n measure exit $code" + $(if ($code -eq 124) { ' (watchdog)' } else { '' }))
            break
        }

        $code = Invoke-Watched -FilePath $exe -ArgumentList @('profile', $family, "$n", '--out', $familyOut, '--timeout', '60') -LimitSeconds $ProfileLimitSeconds -AbortLog $aborted -Label "$Variant-$family-$n-profile"
        if ($code -ne 0) { Add-Content (Join-Path $familyOut 'stopped.txt') ("$family $n profile exit $code" + $(if ($code -eq 124) { ' (watchdog)' } else { '' })) }
    }
}
Add-Content $log ((Get-Date -Format o) + " $Tag SEQ DONE")
