<#
.SYNOPSIS
    Runs one process under an external watchdog (mission OCE).

.DESCRIPTION
    The audit harness's own --timeout does not bound the --unlimited measurements (a profile of z20 on master ran for more than an
    hour), so every harness process the OCE scripts start goes through this function. The process runs with its standard output
    and error redirected to files. When it exceeds -LimitSeconds, its whole process tree is killed (taskkill /T /F), the function
    checks that no process of the tree is still alive, appends one JSON record to -AbortLog (command, limit, elapsed time, tails of
    the output and error streams, whether the tree is gone) and returns 124, so the caller never counts the run as a success; the
    complete output of a stopped process is kept in <OutputFile>.aborted, never appended to -OutputFile. A process that ends in time
    returns its own exit code; its output is appended to -OutputFile when one is given.

.OUTPUTS
    The exit code: the process's own, or 124 when the watchdog stopped it.
#>
function Invoke-Watched {
    param(
        [Parameter(Mandatory = $true)] [string] $FilePath,
        [string[]] $ArgumentList = @(),
        [Parameter(Mandatory = $true)] [int] $LimitSeconds,
        [Parameter(Mandatory = $true)] [string] $AbortLog,
        [string] $OutputFile = ''
    )

    $stdout = [System.IO.Path]::GetTempFileName()
    $stderr = [System.IO.Path]::GetTempFileName()
    $quoted = $ArgumentList | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    $process = Start-Process -FilePath $FilePath -ArgumentList $quoted -NoNewWindow -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $finished = $process.WaitForExit($LimitSeconds * 1000)
    try {
        if ($finished) {
            $process.WaitForExit()
            if ($OutputFile -ne '') { Get-Content $stdout | Add-Content $OutputFile }
            return $process.ExitCode
        }

        # Kill the whole tree (the harness may start workers), then check that nothing of it survives.
        & taskkill.exe /T /F /PID $process.Id *> $null
        $process.WaitForExit(10000) | Out-Null
        $alive = $null -ne (Get-Process -Id $process.Id -ErrorAction SilentlyContinue)
        $record = [ordered]@{
            time = (Get-Date -Format o)
            command = $FilePath + ' ' + ($ArgumentList -join ' ')
            limitSeconds = $LimitSeconds
            elapsedSeconds = [math]::Round($watch.Elapsed.TotalSeconds, 1)
            outcome = 'killed-by-watchdog'
            treeGone = -not $alive
            stdoutTail = ((Get-Content $stdout -Tail 5 -ErrorAction SilentlyContinue) -join "`n")
            stderrTail = ((Get-Content $stderr -Tail 5 -ErrorAction SilentlyContinue) -join "`n")
        }
        Add-Content -Path $AbortLog -Value ($record | ConvertTo-Json -Compress)
        if ($OutputFile -ne '') { Get-Content $stdout | Set-Content ($OutputFile + '.aborted') }
        return 124
    }
    finally {
        Remove-Item $stdout, $stderr -ErrorAction SilentlyContinue
    }
}
