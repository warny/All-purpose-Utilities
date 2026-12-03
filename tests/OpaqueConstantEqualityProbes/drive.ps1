<#
.SYNOPSIS
    Runs the S5 campaigns on one checkout (the harness built inside that checkout); used by missions DUAL and OCE.

.DESCRIPTION
    Every step runs in its own process under the external watchdog of Invoke-Watched.ps1, bounded by -StepLimitSeconds: a step the
    watchdog stops is logged as "<step> exit 124 (watchdog)" in drive.log and recorded in <Out>\aborted.jsonl, and its partial
    output must not be read as a result.
#>
param(
    [Parameter(Mandatory = $true)] [string] $Root,
    [Parameter(Mandatory = $true)] [string] $Out,
    [string] $Variant = '',
    [string] $ReferenceSwitch = '',
    [string] $KnfVariant = '',
    [switch] $NoBuild,
    [int] $StepLimitSeconds = 7200,
    [string[]] $Steps = @('s5', 'stability', 'stabilitybind', 'reference', 'signs', 'complexity', 'dagprobe')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Invoke-Watched.ps1')
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$log = Join-Path $Out 'drive.log'
$aborted = Join-Path $Out 'aborted.jsonl'
function Write-Log([string] $text) { Add-Content -Path $log -Value ((Get-Date -Format o) + ' ' + $text) }

if ($Variant -ne '') { $env:S5_SIGN_VARIANT = $Variant } else { Remove-Item Env:\S5_SIGN_VARIANT -ErrorAction SilentlyContinue }
if ($ReferenceSwitch -ne '') { $env:S5_REFERENCE_SWITCH = $ReferenceSwitch } else { Remove-Item Env:\S5_REFERENCE_SWITCH -ErrorAction SilentlyContinue }
Remove-Item Env:\S5_AUDIT_BIND -ErrorAction SilentlyContinue
if ($KnfVariant -ne '') { $env:S5_KNF_VARIANT = $KnfVariant } else { Remove-Item Env:\S5_KNF_VARIANT -ErrorAction SilentlyContinue }

$harness = Join-Path $Root 'tests\ExpressionSimplifierAudit'
$project = Join-Path $harness 'ExpressionSimplifierAudit.csproj'
$exe = Join-Path $harness 'bin\Release\net9.0\ExpressionSimplifierAudit.exe'
$rootArg = $Root.TrimEnd('\') + '\'
$shell = (Get-Process -Id $PID).Path

if (-not $NoBuild) {
    Write-Log "build"
    $buildArguments = @('build', $project, '--configuration', 'Release', "-p:AuditUtilsRoot=$rootArg", '--nologo', '--verbosity', 'quiet')
    $ErrorActionPreference = 'Continue'
    & dotnet @buildArguments *> (Join-Path $Out 'build.log')
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -ne 0) { Write-Log "build failed $LASTEXITCODE"; exit 3 }
}

<#
.SYNOPSIS
    Runs one step under the watchdog and logs its exit code (124: stopped by the watchdog).
#>
function Invoke-Step([string] $name, [string] $filePath, [string[]] $arguments) {
    Write-Log "start $name"
    $code = Invoke-Watched -FilePath $filePath -ArgumentList $arguments -LimitSeconds $StepLimitSeconds -AbortLog $aborted -OutputFile (Join-Path $Out ($name + '.log'))
    Write-Log ("$name exit $code" + $(if ($code -eq 124) { ' (watchdog)' } else { '' }))
}

foreach ($step in $Steps) {
    switch ($step) {
        's5' { Invoke-Step 's5' $shell @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', ("& '" + (Join-Path $harness 'run-audit.ps1') + "' -UtilsRoot '$Root' -OutputRoot '" + (Join-Path $Out 's5') + "' -NoBuild -Campaigns terminate,inventory,converge,canon,comparer,diff,effects,s3")) }
        'stability' { Invoke-Step 'stability' $exe @('stability', '--out', (Join-Path $Out 'stability'), '--seeds', '4000', '--nested', '4000') }
        'stabilitybind' {
            $env:S5_AUDIT_BIND = '1'
            Invoke-Step 'stabilitybind' $exe @('stability', '--out', (Join-Path $Out 'stabilitybind'), '--seeds', '4000', '--nested', '4000')
            Remove-Item Env:\S5_AUDIT_BIND
        }
        'reference' { Invoke-Step 'reference' $exe @('reference', '--out', (Join-Path $Out 'reference'), '--seeds', '4000', '--nested', '4000') }
        'signs' { Invoke-Step 'signs' $exe @('signs', '--out', (Join-Path $Out 'signs'), '--seeds', '4000') }
        'complexity' { Invoke-Step 'complexity' $shell @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', ("& '" + (Join-Path $harness 'run-audit.ps1') + "' -UtilsRoot '$Root' -OutputRoot '" + (Join-Path $Out 'cx') + "' -NoBuild -Campaigns complexity -Unlimited")) }
        'dagprobe' { Invoke-Step 'dagprobe' $shell @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', ("& '" + (Join-Path $harness 'run-dagprobe.ps1') + "' -Sizes 4,8,12,16 -TimeoutSeconds 60 -Out '" + (Join-Path $Out 'dagprobe') + "' -Exe '$exe'")) }
    }
}
Write-Log 'done'
