<#
.SYNOPSIS
    Runs the S5 campaigns of the K/N/F mission on one checkout (harness built inside that checkout).
#>
param(
    [Parameter(Mandatory = $true)] [string] $Root,
    [Parameter(Mandatory = $true)] [string] $Out,
    [string] $Variant = '',
    [string] $ReferenceSwitch = '',
    [string] $KnfVariant = '',
    [switch] $NoBuild,
    [string[]] $Steps = @('s5', 'stability', 'stabilitybind', 'reference', 'signs', 'complexity', 'dagprobe')
)

$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$log = Join-Path $Out 'drive.log'
function Write-Log([string] $text) { Add-Content -Path $log -Value ((Get-Date -Format o) + ' ' + $text) }

if ($Variant -ne '') { $env:S5_SIGN_VARIANT = $Variant } else { Remove-Item Env:\S5_SIGN_VARIANT -ErrorAction SilentlyContinue }
if ($ReferenceSwitch -ne '') { $env:S5_REFERENCE_SWITCH = $ReferenceSwitch } else { Remove-Item Env:\S5_REFERENCE_SWITCH -ErrorAction SilentlyContinue }
Remove-Item Env:\S5_AUDIT_BIND -ErrorAction SilentlyContinue
if ($KnfVariant -ne '') { $env:S5_KNF_VARIANT = $KnfVariant } else { Remove-Item Env:\S5_KNF_VARIANT -ErrorAction SilentlyContinue }

$harness = Join-Path $Root 'tests\ExpressionSimplifierAudit'
$project = Join-Path $harness 'ExpressionSimplifierAudit.csproj'
$exe = Join-Path $harness 'bin\Release\net9.0\ExpressionSimplifierAudit.exe'
$rootArg = $Root.TrimEnd('\') + '\'

if (-not $NoBuild) {
Write-Log "build"
$buildArguments = @('build', $project, '--configuration', 'Release', "-p:AuditUtilsRoot=$rootArg", '--nologo', '--verbosity', 'quiet')
$ErrorActionPreference = 'Continue'
& dotnet @buildArguments *> (Join-Path $Out 'build.log')
$ErrorActionPreference = 'Stop'
if ($LASTEXITCODE -ne 0) { Write-Log "build failed $LASTEXITCODE"; exit 3 }
}

function Invoke-Harness([string] $name, [string[]] $arguments) {
    Write-Log "start $name"
    $ErrorActionPreference = 'Continue'
    & $exe @arguments *> (Join-Path $Out ($name + '.log'))
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    Write-Log "$name exit $code"
}

foreach ($step in $Steps) {
    switch ($step) {
        's5' {
            Write-Log 'start s5'
            $ErrorActionPreference = 'Continue'
            & (Join-Path $harness 'run-audit.ps1') -UtilsRoot $Root -OutputRoot (Join-Path $Out 's5') -NoBuild -Campaigns terminate, inventory, converge, canon, comparer, diff, effects, s3 *> (Join-Path $Out 's5.log')
            $ErrorActionPreference = 'Stop'
            Write-Log "s5 exit $LASTEXITCODE"
        }
        'stability' { Invoke-Harness 'stability' @('stability', '--out', (Join-Path $Out 'stability'), '--seeds', '4000', '--nested', '4000') }
        'stabilitybind' {
            $env:S5_AUDIT_BIND = '1'
            Invoke-Harness 'stabilitybind' @('stability', '--out', (Join-Path $Out 'stabilitybind'), '--seeds', '4000', '--nested', '4000')
            Remove-Item Env:\S5_AUDIT_BIND
        }
        'reference' { Invoke-Harness 'reference' @('reference', '--out', (Join-Path $Out 'reference'), '--seeds', '4000', '--nested', '4000') }
        'signs' { Invoke-Harness 'signs' @('signs', '--out', (Join-Path $Out 'signs'), '--seeds', '4000') }
        'complexity' {
            Write-Log 'start complexity'
            $ErrorActionPreference = 'Continue'
            & (Join-Path $harness 'run-audit.ps1') -UtilsRoot $Root -OutputRoot (Join-Path $Out 'cx') -NoBuild -Campaigns complexity -Unlimited *> (Join-Path $Out 'cx.log')
            $ErrorActionPreference = 'Stop'
            Write-Log "complexity exit $LASTEXITCODE"
        }
        'dagprobe' {
            Write-Log 'start dagprobe'
            $ErrorActionPreference = 'Continue'
            & (Join-Path $harness 'run-dagprobe.ps1') -Sizes 4, 8, 12, 16 -TimeoutSeconds 60 -Out (Join-Path $Out 'dagprobe') -Exe $exe *> (Join-Path $Out 'dagprobe.log')
            $ErrorActionPreference = 'Stop'
            Write-Log 'dagprobe done'
        }
    }
}
Write-Log 'done'



