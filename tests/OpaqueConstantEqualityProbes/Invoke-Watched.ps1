<#
.SYNOPSIS
    Runs one process under an external watchdog (mission OCE).

.DESCRIPTION
    The audit harness's own --timeout does not bound its --unlimited measurements (a profile of z20 on master ran for more than an
    hour), so every process the OCE scripts start goes through Invoke-Watched. The process runs with its standard output and error
    redirected to temporary files.

    A process that ends within -LimitSeconds returns its own exit code; when -OutputFile is given, its standard output, then its
    standard error (under a separator line, when not empty), are appended to that file.

    A process that exceeds the limit is stopped and the function returns 124, so a caller never counts the run as a success:
    - its descendants are identified first (Win32_Process, by parent identifier, recursively, keeping only processes created after
      the root, which excludes a reused identifier);
    - the whole tree is then stopped with taskkill /T /F, whose exit code and output are kept;
    - the disappearance of the root and of every identified descendant is checked afterwards (a process whose identifier was reused
      by a newer process counts as gone);
    - both streams are always kept, even without -OutputFile, in two files of -DiagnosticDirectory (by default the directory of
      -AbortLog) whose names carry -Label (the variant, campaign and size of the run), a timestamp and the root identifier, so a later
      interruption never overwrites them; nothing is appended to -OutputFile;
    - one JSON record is appended to -AbortLog: the label, the command, the limit, the elapsed time, the request to stop the tree,
      the result of taskkill, whether the root is gone, the descendants identified and those still alive, whether the descendant
      check was possible, the paths of the two stream files and the tails of both streams.

    Limits of the descendant check: a descendant created after the enumeration (between the enumeration and taskkill) is not
    identified; taskkill /T still requests its stop, but its disappearance is not verified. The record therefore never presents the
    disappearance of the root as the disappearance of the whole tree: rootGone and descendantsAlive are separate fields, and
    descendantsChecked says whether the enumeration itself succeeded.

.OUTPUTS
    The exit code: the process's own, or 124 when the watchdog stopped it.
#>
function Invoke-Watched {
    param(
        [Parameter(Mandatory = $true)] [string] $FilePath,
        [string[]] $ArgumentList = @(),
        [Parameter(Mandatory = $true)] [int] $LimitSeconds,
        [Parameter(Mandatory = $true)] [string] $AbortLog,
        [string] $OutputFile = '',
        [string] $Label = '',
        [string] $DiagnosticDirectory = ''
    )

    $stdout = [System.IO.Path]::GetTempFileName()
    $stderr = [System.IO.Path]::GetTempFileName()
    $quoted = $ArgumentList | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    $process = Start-Process -FilePath $FilePath -ArgumentList $quoted -NoNewWindow -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    try {
        $rootStart = $process.StartTime
    }
    catch {
        # The process already ended: its start time is no longer readable, and it will not be stopped anyway.
        $rootStart = Get-Date
    }

    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $finished = $process.WaitForExit($LimitSeconds * 1000)
    try {
        if ($finished) {
            $process.WaitForExit()
            if ($OutputFile -ne '') {
                Get-Content $stdout | Add-Content $OutputFile
                if ((Get-Item $stderr).Length -gt 0) {
                    Add-Content $OutputFile '----- standard error -----'
                    Get-Content $stderr | Add-Content $OutputFile
                }
            }

            return $process.ExitCode
        }

        $descendants = @()
        $descendantsChecked = $true
        try {
            $descendants = @(Get-WatchedDescendants -RootId $process.Id -RootStart $rootStart)
        }
        catch {
            $descendantsChecked = $false
        }

        $taskkillOutput = & taskkill.exe /T /F /PID $process.Id 2>&1 | Out-String
        $taskkillExitCode = $LASTEXITCODE
        $process.WaitForExit(10000) | Out-Null
        $rootGone = -not (Test-WatchedAlive -Id $process.Id -Start $rootStart)
        $alive = @($descendants | Where-Object { Test-WatchedAlive -Id $_.Id -Start $_.Start } | ForEach-Object { $_.Id })

        if ($DiagnosticDirectory -eq '') { $DiagnosticDirectory = Split-Path -Parent ([System.IO.Path]::GetFullPath($AbortLog)) }
        New-Item -ItemType Directory -Force $DiagnosticDirectory | Out-Null
        $name = if ($Label -ne '') { $Label } else { [System.IO.Path]::GetFileNameWithoutExtension($FilePath) }
        $name = ($name -replace '[^\w\.\-]+', '_') + '-' + (Get-Date -Format 'yyyyMMddTHHmmssfff') + '-' + $process.Id
        $keptStdout = Join-Path $DiagnosticDirectory ($name + '.stdout.txt')
        $keptStderr = Join-Path $DiagnosticDirectory ($name + '.stderr.txt')
        Copy-Item $stdout $keptStdout
        Copy-Item $stderr $keptStderr

        $record = [ordered]@{
            time = (Get-Date -Format o)
            label = $Label
            command = $FilePath + ' ' + ($ArgumentList -join ' ')
            limitSeconds = $LimitSeconds
            elapsedSeconds = [math]::Round($watch.Elapsed.TotalSeconds, 1)
            outcome = 'killed-by-watchdog'
            treeStopRequested = $true
            taskkillExitCode = $taskkillExitCode
            taskkillOutput = $taskkillOutput.Trim()
            rootId = $process.Id
            rootGone = $rootGone
            descendantsChecked = $descendantsChecked
            descendantsIdentified = @($descendants | ForEach-Object { $_.Id })
            descendantsAlive = $alive
            stdoutFile = $keptStdout
            stderrFile = $keptStderr
            stdoutTail = ((Get-Content $stdout -Tail 5 -ErrorAction SilentlyContinue) -join "`n")
            stderrTail = ((Get-Content $stderr -Tail 5 -ErrorAction SilentlyContinue) -join "`n")
        }
        Add-Content -Path $AbortLog -Value ($record | ConvertTo-Json -Compress)
        return 124
    }
    finally {
        Remove-Item $stdout, $stderr -ErrorAction SilentlyContinue
    }
}

<#
.SYNOPSIS
    Lists the descendants of a process (identifier and creation time), recursively, keeping only processes created after the root.
#>
function Get-WatchedDescendants {
    param([Parameter(Mandatory = $true)] [int] $RootId, [Parameter(Mandatory = $true)] [datetime] $RootStart)

    $all = @(Get-CimInstance Win32_Process -ErrorAction Stop | Select-Object ProcessId, ParentProcessId, CreationDate)
    $found = New-Object System.Collections.Generic.List[object]
    $pending = New-Object System.Collections.Generic.Queue[int]
    $pending.Enqueue($RootId)
    $seen = New-Object System.Collections.Generic.HashSet[int]
    [void]$seen.Add($RootId)
    while ($pending.Count -gt 0) {
        $parent = $pending.Dequeue()
        foreach ($candidate in $all) {
            if ($candidate.ParentProcessId -ne $parent -or $candidate.CreationDate -lt $RootStart) { continue }
            if (-not $seen.Add([int]$candidate.ProcessId)) { continue }
            $found.Add([pscustomobject]@{ Id = [int]$candidate.ProcessId; Start = $candidate.CreationDate })
            $pending.Enqueue([int]$candidate.ProcessId)
        }
    }

    return $found
}

<#
.SYNOPSIS
    Whether the process created at -Start under identifier -Id still runs (a newer process reusing the identifier does not count).
#>
function Test-WatchedAlive {
    param([Parameter(Mandatory = $true)] [int] $Id, [Parameter(Mandatory = $true)] [datetime] $Start)

    $current = Get-Process -Id $Id -ErrorAction SilentlyContinue
    if ($null -eq $current) { return $false }
    try {
        return [math]::Abs(($current.StartTime - $Start).TotalSeconds) -lt 1
    }
    catch {
        return $true
    }
}
