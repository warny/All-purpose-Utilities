# Mission FLATTEN-MULT: campaigns of one checkout, every process under the watchdog (drive.ps1 of the repository).
param([Parameter(Mandatory = $true)] [string] $Root, [Parameter(Mandatory = $true)] [string] $Tag,
      [string[]] $Steps = @('stability','stabilitybind','reference','s5','signs'), [string] $ReferenceSwitch = '', [switch] $Nan, [switch] $NoBuild, [string] $QcVariant = '')
$ErrorActionPreference = 'Continue'
$probes = Join-Path $Root 'tests\OpaqueConstantEqualityProbes'
$out = "E:\projets\gm\run-$Tag"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$log = Join-Path $out 'launch.log'
function Write-Note([string] $t) { Add-Content $log ((Get-Date -Format o) + ' ' + $t) }
foreach ($n in 'OCE_EQ_VARIANT','S5_AUDIT_POLICY','S5_SIGN_VARIANT','S5_SIGNC_VARIANT','S5_P1_VARIANT','S5_P3_VARIANT','S5_QC_VARIANT') { Remove-Item "Env:\$n" -ErrorAction SilentlyContinue }
if ($QcVariant -ne '') { $env:S5_QC_VARIANT = $QcVariant }
$Steps = @($Steps | ForEach-Object { $_ -split ',' } | Where-Object { $_ -ne '' -and $_ -ne 'none' })
Write-Note "root $Root steps $($Steps -join ',') reference '$ReferenceSwitch'"
$buildSwitch = @{}
if ($NoBuild) { $buildSwitch['NoBuild'] = $true }
& "$probes\drive.ps1" -Root $Root -Out "$out\camp" -StepLimitSeconds 10800 -Steps $Steps -ReferenceSwitch $ReferenceSwitch @buildSwitch
Write-Note 'campaigns done'
if ($Nan) {
  foreach ($pair in @(@('nanmath', 'nan-mathematical,arithmetic,runtime,usercode'), @('nantrust', 'trust,nan-mathematical,arithmetic,runtime,usercode'), @('nanaggr', 'nan-aggressive,arithmetic,runtime,usercode'), @('permissive', 'permissive'))) {
    $env:S5_AUDIT_POLICY = $pair[1]
    & "$probes\drive.ps1" -Root $Root -Out "$out\camp-$($pair[0])" -NoBuild -StepLimitSeconds 10800 -Steps @('s5','stability','stabilitybind')
    Write-Note "nan $($pair[0]) done"
  }
  Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
}
Write-Note 'ALL DONE'

