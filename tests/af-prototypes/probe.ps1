# Mission AUDIT-FACTORING: runs the harness trace on each template, prints source, passes, number of calls and the rules of pass 1.
param([string] $List, [string] $Out, [string] $Exe = 'E:\projets\af\bin\ExpressionSimplifierAudit.exe')
$exe = $Exe
$sb = New-Object System.Text.StringBuilder
foreach ($line in Get-Content $List) {
    if ($line.Trim() -eq '' -or $line.StartsWith('#')) { if ($line.StartsWith('##')) { [void]$sb.AppendLine(''); [void]$sb.AppendLine($line) }; continue }
    $output = & $exe trace $line 2>&1 | ForEach-Object { "$_" }
    $passes = @($output | Where-Object { $_ -match '^(source|pass \d+):' })
    $rules = @()
    $inBalances = $false
    foreach ($o in $output) {
        if ($o -like 'Rule balances*') { $inBalances = $true; continue }
        if ($inBalances -and $o -match '^\s+(\w+): (\d+):') { $rules += "$($matches[1])x$($matches[2])" }
    }
    $calls = ($passes | Where-Object { $_ -like 'pass*' }).Count
    [void]$sb.AppendLine("### ``$line``")
    foreach ($p in $passes) { [void]$sb.AppendLine("    $p") }
    [void]$sb.AppendLine("    rules(pass1): $($rules -join ', ')")
}
Set-Content -Path $Out -Value $sb.ToString() -Encoding UTF8
