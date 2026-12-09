# Mission SIGN-QC: campaigns of one configuration, every process under the watchdog (drive.ps1 of the base worktree).
param([Parameter(Mandatory = $true)] [string] $Root, [Parameter(Mandatory = $true)] [string] $Tag, [string] $Variant = '',
      [string[]] $Steps = @('s5','stability','stabilitybind','reference','signs'), [switch] $Nan, [switch] $Fam, [switch] $SignC, [string[]] $Families = @(), [string] $ReferenceSwitch = '', [string] $Probes = 'E:\wt\qc-base\tests\OpaqueConstantEqualityProbes', [string] $OutRoot = 'E:\projets\qc')
$ErrorActionPreference = 'Continue'
$probes = $Probes
. (Join-Path $probes 'Invoke-Watched.ps1')
$out = Join-Path $OutRoot "run-$Tag"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$log = Join-Path $out 'launch.log'
function Write-Note([string] $t) { Add-Content $log ((Get-Date -Format o) + ' ' + $t) }
foreach ($n in 'OCE_EQ_VARIANT','S5_AUDIT_POLICY','S5_SIGN_VARIANT','S5_SIGNC_VARIANT','S5_P1_VARIANT','S5_P3_VARIANT','S5_QC_VARIANT') { Remove-Item "Env:\$n" -ErrorAction SilentlyContinue }
if ($Variant -ne '') { $env:S5_QC_VARIANT = $Variant }
$Steps = @($Steps | ForEach-Object { $_ -split ',' } | Where-Object { $_ -ne '' -and $_ -ne 'none' })
Write-Note "root $Root variant '$Variant' steps $($Steps -join ',')"
if ($Steps.Count -gt 0) {
  & "$probes\drive.ps1" -Root $Root -Out "$out\camp" -NoBuild -StepLimitSeconds 10800 -Steps $Steps -ReferenceSwitch $ReferenceSwitch
  Write-Note 'campaigns done'
}
if ($SignC) {
  $exe = Join-Path $Root 'tests\ExpressionSimplifierAudit\bin\Release\net9.0\ExpressionSimplifierAudit.exe'
  & $exe signc --out (Join-Path $out 'signc') *> (Join-Path $out 'signc.log')
  Write-Note "signc exit $LASTEXITCODE"
}
if ($Nan) {
  foreach ($pair in @(@('nanmath', 'nan-mathematical,arithmetic,runtime,usercode'), @('nantrust', 'trust,nan-mathematical,arithmetic,runtime,usercode'), @('nanaggr', 'nan-aggressive,arithmetic,runtime,usercode'), @('permissive', 'permissive'))) {
    $env:S5_AUDIT_POLICY = $pair[1]
    & "$probes\drive.ps1" -Root $Root -Out "$out\camp-$($pair[0])" -NoBuild -StepLimitSeconds 10800 -Steps @('s5','stability','stabilitybind')
    Write-Note "nan $($pair[0]) done"
  }
  Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
}
if ($Fam) {
  & "$probes\drive.ps1" -Root $Root -Out "$out\cx" -NoBuild -StepLimitSeconds 10800 -Steps @('complexity','dagprobe')
  Write-Note 'cx done'
  $exe = Join-Path $Root 'tests\ExpressionSimplifierAudit\bin\Release\net9.0\ExpressionSimplifierAudit.exe'
  $familyOut = Join-Path $out 'fam'
  New-Item -ItemType Directory -Force $familyOut | Out-Null
  $aborted = Join-Path $familyOut 'aborted.jsonl'
  $families = @('altsign','negcoef','negprodsum','sharedneg','negsum','subneg','mixsign','dualsubpos','dualsubneg','dualmix','dualnocoef','dualshared','dualfactored','dualquot','dualinv','knfpos','knfneg','knfopp','knfsharedsum','f3pair','f3shared','f3cancel','f3partial','f3nomatch','f3big','f3dag','f3ctrl','nanabs','nanpow','dagfactor','bfsumcoef','negmul','negdiv','neg','e','o','r','z','k','p','B','scneg','scalt','scmixsum','scfactneg','scnocoef','scshared','scnest','p1pair','p1flat','p1alt','p1extra','p1mixsum','p1shared','p1diffmag','p1nocoef')
  if ($Families.Count -gt 0) { $families = @($Families | ForEach-Object { $_ -split ',' } | Where-Object { $_ -ne '' }) }
  foreach ($family in $families) {
    foreach ($n in @(4, 8, 12, 16, 20, 24, 32)) {
      $code = Invoke-Watched -FilePath $exe -ArgumentList @('measure', $family, "$n", '--unlimited', '--out', $familyOut, '--timeout', '60') -LimitSeconds 300 -AbortLog $aborted -Label "$Tag-$family-$n-measure"
      if ($code -ne 0) { Add-Content (Join-Path $familyOut 'stopped.txt') ("$family $n measure exit $code"); break }
      $code = Invoke-Watched -FilePath $exe -ArgumentList @('profile', $family, "$n", '--out', $familyOut, '--timeout', '60') -LimitSeconds 300 -AbortLog $aborted -Label "$Tag-$family-$n-profile"
      if ($code -ne 0) { Add-Content (Join-Path $familyOut 'stopped.txt') ("$family $n profile exit $code"); break }
    }
  }
  Write-Note 'ALL FAM DONE'
}
Write-Note 'ALL DONE'






