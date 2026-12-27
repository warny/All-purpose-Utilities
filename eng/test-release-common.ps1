<#
.SYNOPSIS
Validates cross-platform behavior of the shared release helpers.
#>
[CmdletBinding()]
param()
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Release.Common.ps1")

$pathCases = [ordered]@{
    'Utils\Utils.csproj' = 'Utils/Utils.csproj'
    'Utils/Utils.csproj' = 'Utils/Utils.csproj'
    'Utils\Nested/Utils.csproj' = 'Utils/Nested/Utils.csproj'
}
foreach ($case in $pathCases.GetEnumerator()) {
    $actual = ConvertTo-RepositoryPath $case.Key
    if ($actual -cne $case.Value) {
        throw "Path normalization failed for '$($case.Key)': expected '$($case.Value)', got '$actual'."
    }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot "Utils/Utils.csproj"
$relative = Get-RepositoryRelativePath $repoRoot $project
if ($relative -cne 'Utils/Utils.csproj') {
    throw "Repository-relative path normalization failed: got '$relative'."
}

$fingerprintRoot = Join-Path ([IO.Path]::GetTempPath()) "release-fingerprint-$([guid]::NewGuid().ToString('N'))"
try {
    $first = Join-Path $fingerprintRoot "first"
    $second = Join-Path $fingerprintRoot "second"
    New-Item (Join-Path $first "nested") -ItemType Directory -Force | Out-Null
    New-Item (Join-Path $second "nested") -ItemType Directory -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $first "nested/B.g.cs"), "second")
    [IO.File]::WriteAllText((Join-Path $first "A.g.cs"), "first")
    [IO.File]::WriteAllText((Join-Path $second "A.g.cs"), "first")
    [IO.File]::WriteAllText((Join-Path $second "nested/B.g.cs"), "second")
    $firstHash = Get-GeneratedOutputFingerprint $first
    $secondHash = Get-GeneratedOutputFingerprint $second
    if ($firstHash -cne $secondHash) {
        throw "Generated-output fingerprints depend on file enumeration order or root path."
    }
    [IO.File]::WriteAllText((Join-Path $second "nested/B.g.cs"), "changed")
    if ((Get-GeneratedOutputFingerprint $second) -ceq $firstHash) {
        throw "Generated-output fingerprint did not detect a content change."
    }
} finally {
    Remove-Item $fingerprintRoot -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "Release common helper tests passed."

$nativeRoot = Join-Path ([IO.Path]::GetTempPath()) "release-native-$([guid]::NewGuid().ToString('N'))"
try {
    New-Item $nativeRoot -ItemType Directory -Force | Out-Null
    $pwsh = Join-Path $PSHOME $(if ($IsWindows) { "pwsh.exe" } else { "pwsh" })
    $missingExecutable = "release-test-missing-executable-$([guid]::NewGuid().ToString('N'))"
    $startFailureLog = Join-Path $nativeRoot "start-failure.log"
    try {
        Invoke-NativeCommand -FilePath $missingExecutable -LogPath $startFailureLog | Out-Null
        throw "A missing executable did not fail during process startup."
    } catch {
        if ($_.Exception.Message -notmatch [regex]::Escape($missingExecutable)) { throw "Process startup failure lost the executable name: $($_.Exception.Message)" }
    }
    if (-not (Test-Path $startFailureLog)) { throw "Process startup failure did not create a log." }
    $startFailureContent = Get-Content $startFailureLog -Raw
    if ($startFailureContent -notmatch "COMMAND START" -or $startFailureContent -notmatch "COMMAND END.+FAILED") {
        throw "Process startup failure log does not contain durable START and FAILED END markers."
    }

    $success = Invoke-NativeCommand -FilePath $pwsh -ArgumentList @("-NoProfile", "-Command", "[Console]::Out.Write('hello output'); [Console]::Error.Write('hello error')") -Timeout ([TimeSpan]::FromSeconds(10)) -LogPath (Join-Path $nativeRoot "success.log")
    if ($success.ExitCode -ne 0 -or $success.StandardOutput -notmatch "hello output" -or $success.StandardError -notmatch "hello error") { throw "Native stdout/stderr capture failed." }

    $streamLog = Join-Path $nativeRoot "streaming.log"
    $commonScript = Join-Path $PSScriptRoot "Release.Common.ps1"
    $streamJob = Start-Job -ScriptBlock {
        param($CommonScript, $PowerShellPath, $LogPath)
        . $CommonScript
        Invoke-NativeCommand -FilePath $PowerShellPath -ArgumentList @("-NoProfile", "-Command", "Write-Output 'early-line'; Start-Sleep -Seconds 2; Write-Output 'late-line'") -Timeout ([TimeSpan]::FromSeconds(10)) -LogPath $LogPath | Out-Null
    } -ArgumentList $commonScript, $pwsh, $streamLog
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(5)
        while ((-not (Test-Path $streamLog) -or -not (Select-String -LiteralPath $streamLog -SimpleMatch "early-line" -Quiet)) -and [DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 50
        }
        if (-not (Test-Path $streamLog) -or -not (Select-String -LiteralPath $streamLog -SimpleMatch "early-line" -Quiet)) { throw "Native output was not written progressively." }
        if ($streamJob.State -ne "Running") { throw "Streaming test command completed before progressive output was observed." }
        Wait-Job $streamJob -Timeout 10 | Out-Null
        Receive-Job $streamJob -ErrorAction Stop | Out-Null
    } finally {
        Remove-Job $streamJob -Force -ErrorAction SilentlyContinue
    }

    $spaced = Join-Path $nativeRoot "argument with spaces.txt"
    $argumentScript = Join-Path $nativeRoot "echo-argument.ps1"
    Set-Content -LiteralPath $argumentScript -Value 'param([string] $Value) [Console]::Write($Value)'
    $argumentResult = Invoke-NativeCommand -FilePath $pwsh -ArgumentList @("-NoProfile", "-File", $argumentScript, $spaced) -Timeout ([TimeSpan]::FromSeconds(10)) -LogPath (Join-Path $nativeRoot "spaces.log")
    if ($argumentResult.StandardOutput -cne $spaced) { throw "A native argument containing spaces was not preserved." }

    $previousNativeErrorPreference = $PSNativeCommandUseErrorActionPreference
    try {
        # GitHub's PowerShell host promotes native non-zero exits to errors. ApiCompat
        # uses such exits to report reviewable diagnostics, so IgnoreExitCode must
        # still return the complete result under that host preference.
        $PSNativeCommandUseErrorActionPreference = $true
        $failed = Invoke-NativeCommand -FilePath $pwsh -ArgumentList @("-NoProfile", "-Command", "exit 7") -Timeout ([TimeSpan]::FromSeconds(10)) -LogPath (Join-Path $nativeRoot "failure.log") -IgnoreExitCode
        if ($failed.ExitCode -ne 7) { throw "Non-zero native exit code was not returned." }
    } finally {
        $PSNativeCommandUseErrorActionPreference = $previousNativeErrorPreference
    }
    try { Invoke-NativeCommand -FilePath $pwsh -ArgumentList @("-NoProfile", "-Command", "exit 8") -Timeout ([TimeSpan]::FromSeconds(10)) -LogPath (Join-Path $nativeRoot "throw.log") | Out-Null; throw "Non-zero command did not throw." } catch { if ($_.Exception.Message -notmatch "exit code: 8") { throw } }

    $sentinel = Join-Path $nativeRoot "child-survived.txt"
    $childScript = "Start-Sleep -Seconds 4; Set-Content -LiteralPath '$($sentinel.Replace("'", "''"))' survived"
    $parentScript = "Start-Process -FilePath '$($pwsh.Replace("'", "''"))' -ArgumentList @('-NoProfile','-Command',`"$childScript`"); Start-Sleep -Seconds 30"
    $timeoutWatch = [Diagnostics.Stopwatch]::StartNew()
    try { Invoke-NativeCommand -FilePath $pwsh -ArgumentList @("-NoProfile", "-Command", $parentScript) -Timeout ([TimeSpan]::FromSeconds(1)) -TerminationTimeout ([TimeSpan]::FromSeconds(1)) -LogPath (Join-Path $nativeRoot "timeout.log") | Out-Null; throw "Timed command did not throw." } catch { if ($_.Exception.Message -notmatch "timed out") { throw } }
    $timeoutWatch.Stop()
    if ($timeoutWatch.Elapsed -ge [TimeSpan]::FromSeconds(4)) { throw "Native timeout path was not bounded: $($timeoutWatch.Elapsed)." }
    Start-Sleep -Seconds 5
    if (Test-Path $sentinel) { throw "Timed command left a child process running." }
} finally {
    Remove-Item $nativeRoot -Recurse -Force -ErrorAction SilentlyContinue
}

# Relative links of a packed README are broken on nuget.org.
$relative = @(Get-RelativeReadmeLink "[a](../docs/A.md) [b](B.md#part) ![c](images/c.png 'title') [d](LICENSE.txt)`n[e]: ../E.md")
if (($relative -join ' ') -ne '../docs/A.md B.md#part images/c.png LICENSE.txt ../E.md') { throw "Relative README links were not all found: $($relative -join ' ')." }
if ((@(Get-RelativeReadmeLink "[a](<../A.md>)`n[b]: <B.md>") -join ' ') -ne '../A.md B.md') { throw "Relative links between angle brackets were not found." }
$accepted = @(Get-RelativeReadmeLink "[a](https://host/A.md) [b](#part) [c](mailto:a@host.org) [default|-illi=>form](end)`n[d]: https://host/d`n[e](<https://host/A.md>)`n[f]: <https://host/A.md>")
if ($accepted.Count) { throw "Absolute links, anchors and samples must be accepted: $($accepted -join ' ')." }
if (@(Get-RelativeReadmeLink '').Count) { throw "An empty README has no relative link." }

# A SourceLink retrieval is retried only when every error is a temporary refusal of the source host.
$unavailable = "https://host/a.cs`nerror: url failed ServiceUnavailable: Backend.max_conn reached"
if (-not (Test-TransientSourceLinkFailure $unavailable)) { throw "A temporary refusal of the source host must be retried." }
if (-not (Test-TransientSourceLinkFailure "$unavailable`r`nerror: url failed TooManyRequests: Too Many Requests")) { throw "Several temporary refusals must be retried." }
if (Test-TransientSourceLinkFailure "$unavailable`nerror: url failed NotFound: Not Found") { throw "A missing document must not be retried." }
if (Test-TransientSourceLinkFailure "$unavailable`nerror: checksums do not match") { throw "A wrong checksum must not be retried." }
if (Test-TransientSourceLinkFailure "") { throw "A failure without any reported error must not be retried." }

$failedGateOutput = @()
$gateInformation = @()
try {
    Invoke-ReleaseGate -Name "expected-failure" -DisplayName "Expected failure" -Action { throw "planned" } -InformationVariable gateInformation
    throw "A failing release gate did not throw."
} catch {
    $failedGateOutput += @($gateInformation | ForEach-Object MessageData)
    $failedGateOutput += @($_.Exception.Message)
}
if (-not @($failedGateOutput | Where-Object { $_ -match "END expected-failure.+FAILED" })) {
    throw "A failing release gate did not emit its END marker and duration."
}
