<#
.SYNOPSIS
    Mission OCE-I: builds and runs the three probes against one engine, each process under the external watchdog.

.DESCRIPTION
    -Root is the checkout whose Utils the probes reference (UtilsRoot): a master worktree, the experimental branch (with -Variant,
    exported as OCE_EQ_VARIANT) or the integrated engine. The probes print the engine they loaded (contract and commit) and refuse a
    variant the engine does not run (exit 2). Outputs: <Out>\call-<Tag>.txt (+ .extra.tsv, .stacks.txt), adv-<Tag>.txt,
    sub-<Tag>.txt, and the build and run logs; a stopped or failed process is recorded and never counted as a result.
#>
param(
    [Parameter(Mandatory = $true)] [string] $Root,
    [Parameter(Mandatory = $true)] [string] $Tag,
    [Parameter(Mandatory = $true)] [string] $Out,
    [string] $Variant = '',
    [int] $LimitSeconds = 1800
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Invoke-Watched.ps1')
New-Item -ItemType Directory -Force $Out | Out-Null
$aborted = Join-Path $Out 'aborted.jsonl'
if ($Variant) { $env:OCE_EQ_VARIANT = $Variant } else { Remove-Item Env:\OCE_EQ_VARIANT -ErrorAction SilentlyContinue }
$dotnet = (Get-Command dotnet).Source
$status = @()
foreach ($probe in @(@('CallProbe', 'OceCallProbe', "call-$Tag"), @('AdversarialProbe', 'OceAdversarialProbe', "adv-$Tag.txt"), @('SubstitutabilityProbe', 'OceSubstitutabilityProbe', "sub-$Tag.txt"))) {
    $project = Join-Path $PSScriptRoot "$($probe[0])\$($probe[0]).csproj"
    $bin = Join-Path $Out "bin-$Tag\$($probe[0])"
    $build = Invoke-Watched -FilePath $dotnet -ArgumentList @('build', $project, '-c', 'Release', "-p:UtilsRoot=$Root\", '-o', $bin, '-nologo', '-v', 'q') -LimitSeconds 900 -AbortLog $aborted -OutputFile (Join-Path $Out "build-$Tag-$($probe[0]).log") -Label "$Tag-$($probe[0])-build"
    if ($build -ne 0) { $status += "$($probe[0]) build exit $build"; continue }
    $exe = Join-Path $bin "$($probe[1]).exe"
    $target = Join-Path $Out $probe[2]
    $log = Join-Path $Out "run-$Tag-$($probe[0]).log"
    if ($probe[0] -eq 'SubstitutabilityProbe') {
        $code = Invoke-Watched -FilePath $exe -LimitSeconds $LimitSeconds -AbortLog $aborted -OutputFile $target -Label "$Tag-$($probe[0])-run"
    } else {
        $code = Invoke-Watched -FilePath $exe -ArgumentList @($target) -LimitSeconds $LimitSeconds -AbortLog $aborted -OutputFile $log -Label "$Tag-$($probe[0])-run"
    }
    $status += "$($probe[0]) exit $code"
}
$status | Set-Content (Join-Path $Out "status-$Tag.txt")
$status
