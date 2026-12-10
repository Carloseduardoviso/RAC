$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$script=Join-Path $root 'tools/Registrar-RacMelhoria.ps1'
$dir=Join-Path ([IO.Path]::GetTempPath()) ('rac-melhoria-test-'+[guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $dir)
$jobs=@()
try {
 $path=Join-Path $dir 'registro.json'
 & $script -Tipo IDEIA -Titulo 'Primeira ideia teste' -Descricao 'Primeiro registro sem efeitos operacionais.' -Origem 'teste automatizado' -RegistroPath $path | Out-Null
 & $script -Tipo FEEDBACK -Titulo 'Segundo feedback teste' -Descricao 'Segundo registro com ID proprio e seguro.' -Origem 'teste automatizado' -RegistroPath $path | Out-Null
 $entries=@((Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json) | ForEach-Object {$_})
 if($entries.Count -ne 2 -or $entries[0].id -ne 'MEL-000001' -or $entries[1].id -ne 'MEL-000002') {throw 'Sequencia de IDs invalida'}
 if(@($entries | Where-Object {$_.status -ne 'PROPOSTA'}).Count -ne 0) {throw 'Estado indevido'}
 $before=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
 & $script -Tipo IDEIA -Titulo 'Simulacao de melhoria' -Descricao 'Nao persistir esta entrada de teste temporaria.' -Origem 'teste automatizado' -RegistroPath $path -DryRun | Out-Null
 if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $before) {throw 'DryRun modificou o arquivo'}
 $jobs=@(1..4 | ForEach-Object {
  Start-Job -ScriptBlock {
   param($scriptPath,$file,$index)
   & $scriptPath -Tipo OPORTUNIDADE -Titulo ('Registro concorrente '+$index) -Descricao 'Teste de concorrencia e identificadores unicos.' -Origem 'teste automatizado' -RegistroPath $file
  } -ArgumentList $script,$path,$_
 })
 $jobs | Wait-Job | Out-Null
 foreach($job in $jobs){
  if($job.State -ne 'Completed'){throw "Job falhou: $($job.State)"}
  $job | Receive-Job -ErrorAction Stop | Out-Null
 }
 $entries=@((Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json) | ForEach-Object {$_})
 if($entries.Count -ne 6 -or @($entries.id | Sort-Object -Unique).Count -ne 6) {throw "Concorrencia inconsistente: $($entries.Count) entradas"}
 Write-Output 'PASS: registros, IDs unicos, status PROPOSTA, DryRun e 4 concorrentes.'
} finally {
 $jobs | Remove-Job -Force -ErrorAction SilentlyContinue
 Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
}
