param([string]$Exe, [string]$Variant, [string]$Out, [string[]]$Fams, [string]$Sizes = "8,16,32")
$Fams = @($Fams | ForEach-Object { $_ -split ',' })
foreach ($n in 'S5_P3_VARIANT','S5_QC_VARIANT','S5_P1_VARIANT','S5_SIGNC_VARIANT','S5_SIGN_VARIANT','S5_REFERENCE_SWITCH','S5_AUDIT_POLICY') { Remove-Item "Env:\$n" -ErrorAction SilentlyContinue }
if ($Variant -ne '') { $env:S5_QC_VARIANT = $Variant }
Remove-Item $Out -ErrorAction SilentlyContinue
foreach ($f in $Fams) { foreach ($n in ($Sizes -split ",")) { $line = (& $Exe measure $f $n --unlimited --out "$Out.tmp" --timeout 120 2>&1 | Select-Object -Last 1) -as [string]; if (-not $line.StartsWith('{')) { $line = '{"family":"' + $f + '","n":' + $n + ',"outcome":"harness:' + ($line -replace '"','') + '"}' }; Add-Content $Out $line } }
Add-Content "$Out.done" 'DONE'


