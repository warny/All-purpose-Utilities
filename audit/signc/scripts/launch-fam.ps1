# Mission SIGN-C phases Q and V: NaN configurations, complexity points, DAG probes and families of one variant (worktree E:\wt\signc-exp).
param([Parameter(Mandatory = $true)] [string] $Variant)
$ErrorActionPreference = 'Continue'
$root = 'E:\wt\signc-exp'
$probes = 'E:\wt\signc-base\tests\OpaqueConstantEqualityProbes'
. (Join-Path $probes 'Invoke-Watched.ps1')
$tag = $Variant.Replace('+', '_')
$out = "E:\projets\signc\var-$tag"
$log = Join-Path $out 'launch-fam.log'
function Write-Note([string] $t) { Add-Content $log ((Get-Date -Format o) + ' ' + $t) }
Remove-Item Env:\OCE_EQ_VARIANT -ErrorAction SilentlyContinue
Remove-Item Env:\S5_SIGN_VARIANT -ErrorAction SilentlyContinue
$env:S5_SIGNC_VARIANT = $Variant
foreach ($pair in @(@('nanmath', 'nan-mathematical,arithmetic,runtime,usercode'), @('nantrust', 'trust,nan-mathematical,arithmetic,runtime,usercode'), @('nanaggr', 'nan-aggressive,arithmetic,runtime,usercode'), @('permissive', 'permissive'))) {
    $env:S5_AUDIT_POLICY = $pair[1]
    & "$probes\drive.ps1" -Root $root -Out "$out\camp-$($pair[0])" -NoBuild -StepLimitSeconds 10800 -Steps @('s5','stability','stabilitybind')
    Write-Note "nan $($pair[0]) done"
}
Remove-Item Env:\S5_AUDIT_POLICY -ErrorAction SilentlyContinue
& "$probes\drive.ps1" -Root $root -Out "$out\cx" -NoBuild -StepLimitSeconds 10800 -Steps @('complexity','dagprobe')
Write-Note 'cx done'
$exe = Join-Path $root 'tests\ExpressionSimplifierAudit\bin\Release\net9.0\ExpressionSimplifierAudit.exe'
$familyOut = Join-Path $out 'fam'
New-Item -ItemType Directory -Force $familyOut | Out-Null
$aborted = Join-Path $familyOut 'aborted.jsonl'
$families = @('altsign','negcoef','negprodsum','sharedneg','negsum','subneg','mixsign','dualsubpos','dualsubneg','dualmix','dualnocoef','dualshared','dualfactored','dualquot','dualinv','knfpos','knfneg','knfopp','knfsharedsum','f3pair','f3shared','f3cancel','f3partial','f3nomatch','f3big','f3dag','f3ctrl','nanabs','nanpow','dagfactor','bfsumcoef','negmul','negdiv','neg','e','o','r','z','k','p','B','scneg','scalt','scmixsum','scfactneg','scnocoef','scshared','scnest')
foreach ($family in $families) {
    foreach ($n in @(4, 8, 12, 16, 20, 24, 32)) {
        $code = Invoke-Watched -FilePath $exe -ArgumentList @('measure', $family, "$n", '--unlimited', '--out', $familyOut, '--timeout', '60') -LimitSeconds 300 -AbortLog $aborted -Label "$Variant-$family-$n-measure"
        if ($code -ne 0) { Add-Content (Join-Path $familyOut 'stopped.txt') ("$family $n measure exit $code"); break }
        $code = Invoke-Watched -FilePath $exe -ArgumentList @('profile', $family, "$n", '--out', $familyOut, '--timeout', '60') -LimitSeconds 300 -AbortLog $aborted -Label "$Variant-$family-$n-profile"
        if ($code -ne 0) { Add-Content (Join-Path $familyOut 'stopped.txt') ("$family $n profile exit $code"); break }
    }
}
Write-Note 'ALL FAM DONE'
