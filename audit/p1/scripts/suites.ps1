$ErrorActionPreference='Continue'
Set-Location E:\projets\All-purpose-Utilities
foreach($cfg in 'Release','Debug'){
 foreach($p in @(@('unit','UtilsTest\UtilsTest.Unit.csproj'),@('security','UtilsTest.Security\UtilsTest.Security.csproj'),@('functional','UtilsTest.Functional\UtilsTest.Functional.csproj'))){
  $out="E:\projets\p1\suites\$($p[0])-$cfg"
  dotnet test $p[1] -c $cfg --logger "trx;LogFileName=$($p[0])-$cfg.trx" --results-directory E:\projets\p1\suites *> "$out.log"
  Add-Content E:\projets\p1\suites\status.txt "$($p[0]) $cfg exit $LASTEXITCODE"
 }
}
Add-Content E:\projets\p1\suites\status.txt 'ALL DONE'
