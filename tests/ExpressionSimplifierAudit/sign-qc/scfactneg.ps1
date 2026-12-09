# SIGN-QC: minimal reproduction of the scfactneg growth (x0/q + -(2*x1 + 2*y1) + -(2*x2 + 2*y2) + ...), REF against a variant, at the
# sizes 4, 8, 16 and 32 of the same family. Production budgets are lifted (--unlimited) as in the measurements of section 35.7; the
# counts are work measures, never pinned by a production test.
param([Parameter(Mandatory = $true)] [string] $Exe, [string] $Variant = 'QC', [string] $Sizes = '4,8,16,32')
foreach ($v in @('ref', $Variant)) {
    $env:S5_QC_VARIANT = $v
    foreach ($n in ($Sizes -split ',')) {
        $line = & $Exe measure scfactneg $n --unlimited --out (Join-Path $env:TEMP 'scfactneg-tmp') --timeout 120 2>&1 | Select-Object -Last 1
        '{0,-4} n={1,-3} {2}' -f $v, $n, $line
    }
}
Remove-Item Env:\S5_QC_VARIANT -ErrorAction SilentlyContinue
