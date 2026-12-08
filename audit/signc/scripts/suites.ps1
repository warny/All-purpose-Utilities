$ErrorActionPreference = 'Continue'
$repo = 'E:\projets\All-purpose-Utilities'
$out = 'E:\projets\signc\suites'
foreach ($run in @(@('UtilsTest.Security\UtilsTest.Security.csproj','Release','security-release'), @('UtilsTest.Functional\UtilsTest.Functional.csproj','Release','functional-release'), @('UtilsTest\UtilsTest.Unit.csproj','Debug','unit-debug'), @('UtilsTest.Security\UtilsTest.Security.csproj','Debug','security-debug'))) {
    & dotnet test (Join-Path $repo $run[0]) --configuration $run[1] --logger "trx;LogFileName=$($run[2]).trx" --results-directory $out *> (Join-Path $out "$($run[2]).log")
    Add-Content (Join-Path $out 'suites.log') ("$($run[2]) exit $LASTEXITCODE")
}
Add-Content (Join-Path $out 'suites.log') 'ALL DONE'
