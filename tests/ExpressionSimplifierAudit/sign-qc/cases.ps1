param([string]$Exe, [string]$Variants, [string]$LabelFile)
$Labels = @(Get-Content $LabelFile)
foreach ($v in ($Variants -split ",")) {
  $env:S5_QC_VARIANT = $v; "== $v"
  foreach ($l in $Labels) {
    $p = @(& $Exe case $l --seeds 4000 --nested 4000 2>&1 | Select-String '^pass' | % { $_.Line.Substring(8) })
    if ($p.Count -eq 0) { "{0,-28} (no case)" -f ($l.Split(' ')[0]); continue }
    $calls = 1; for ($i = 1; $i -lt $p.Count; $i++) { if ($p[$i] -ne $p[$i-1]) { $calls = $i + 1 } }
    $name = if ($l.StartsWith('family:')) { $l } else { $l.Split(' ')[0] }
    "{0,-28} calls={1} | {2}" -f $name, $calls, $p[0].Substring(0, [Math]::Min(120, $p[0].Length))
  }
}
Remove-Item Env:\S5_QC_VARIANT -ErrorAction SilentlyContinue


