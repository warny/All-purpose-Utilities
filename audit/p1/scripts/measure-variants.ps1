$exe='E:\wt\p1-exp\tests\ExpressionSimplifierAudit\bin\Release\net9.0\ExpressionSimplifierAudit.exe'
$fams='p1pair','p1flat','p1alt','p1extra','p1mixsum','p1shared','p1diffmag','p1nocoef','dualfactored','dualsubpos','dualquot','dualinv','altsign','negcoef','sharedneg','scfactneg','scneg','scalt','scmixsum','scnocoef','scshared','scnest','knfpos','knfopp','f3pair','f3big','bfsumcoef','dagfactor','e','o','r','z','k'
$out='E:\projets\p1\variants-measure'
New-Item -ItemType Directory -Force $out | Out-Null
foreach($v in 'ref','A','B','C','B+W'){
  $env:S5_P1_VARIANT=$v
  $file=Join-Path $out ($v.Replace('+','_')+'.jsonl')
  Remove-Item $file -ErrorAction SilentlyContinue
  foreach($f in $fams){ foreach($n in 8,16,32){ $line = & $exe measure $f $n --unlimited --out "$out\tmp" --timeout 120 2>&1 | Select-Object -Last 1; Add-Content $file $line } }
}
'DONE'
