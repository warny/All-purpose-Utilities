<#
.SYNOPSIS
    Exact text replacement helpers of the OCE scripts (mutations): Open-Src reads a file with its line endings normalized to LF,
    Rep replaces a fragment that must occur exactly once (it throws otherwise), Save-Src writes the file back with CRLF and no BOM.
#>function Open-Src([string]$path) { $script:srcPath = $path; $script:c = [IO.File]::ReadAllText($path).Replace("`r`n", "`n") }
function Rep([string]$old, [string]$new) { $o = $old.Replace("`r`n", "`n"); $n = $new.Replace("`r`n", "`n"); $i = $script:c.IndexOf($o); if ($i -lt 0) { throw "missing: $old" }; if ($script:c.IndexOf($o, $i + 1) -ge 0) { throw "ambiguous: $old" }; $script:c = $script:c.Substring(0, $i) + $n + $script:c.Substring($i + $o.Length) }
function Save-Src { [IO.File]::WriteAllText($script:srcPath, $script:c.Replace("`n", "`r`n"), (New-Object System.Text.UTF8Encoding($false))) }
