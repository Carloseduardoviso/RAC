[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][ValidateSet('IDEIA','SOLICITACAO','INCIDENTE','FEEDBACK','OPORTUNIDADE')][string]$Tipo,
 [Parameter(Mandatory=$true)][ValidateLength(8,160)][string]$Titulo,
 [Parameter(Mandatory=$true)][ValidateLength(15,1200)][string]$Descricao,
 [Parameter(Mandatory=$true)][ValidateLength(3,240)][string]$Origem,
 [string]$IdRequisito='',
 [string]$Responsavel='',
 [string]$RegistroPath='',
 [switch]$DryRun
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$docs=Join-Path $root 'docs'
$path=if($RegistroPath){[IO.Path]::GetFullPath($RegistroPath)}else{Join-Path $docs 'RAC-MELHORIAS-REGISTRO.json'}
$directory=Split-Path -Parent $path
if(-not (Test-Path -LiteralPath $directory -PathType Container)){throw 'Diretorio de registro inexistente.'}
$enc=New-Object System.Text.UTF8Encoding($false)
if($Titulo -match '[\r\n]' -or $Origem -match '[\r\n]' -or $IdRequisito -match '[\r\n]' -or $Descricao -match '[\x00-\x08]') {throw 'Campo invalido.'}
if($IdRequisito -and $IdRequisito -notmatch '^\d{2}(\.\d{2})+$'){throw 'IdRequisito deve ter formato NN.NN ou NN.NN.NN.'}
if($Responsavel.Length -gt 100){throw 'Responsavel excede limite.'}
# Registro apenas de propostas: nenhuma permissao financeira ou execucao.
# O lock exclusivo cobre leitura, geracao do ID e escrita; execucoes simultaneas nao sobrescrevem entradas.
$lockPath=$path+'.lock'
$lock=$null
for($attempt=0;$attempt -lt 60;$attempt++){
 try {
  $lock=New-Object System.IO.FileStream($lockPath,[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
  break
 } catch [System.IO.IOException] {
  if($attempt -eq 59){throw 'Registro ocupado; tente novamente.'}
  Start-Sleep -Milliseconds 100
 }
}
try {
 $entries=@()
 if(Test-Path -LiteralPath $path){
  $raw=[IO.File]::ReadAllText($path,$enc)
  if(-not [string]::IsNullOrWhiteSpace($raw)){
   $parsed=$raw | ConvertFrom-Json
   $entries=@($parsed | ForEach-Object {$_})
  }
 }
 $known=@($entries | ForEach-Object { $_.id })
 if(@($known | Where-Object {$_ -notmatch '^MEL-\d{6}$'}).Count -gt 0) {throw 'Registro contem ID invalido.'}
 if(@($known | Group-Object | Where-Object {$_.Count -gt 1}).Count -gt 0) {throw 'Registro contem ID duplicado.'}
 $seq=1
 while($known -contains ('MEL-{0:D6}' -f $seq)){$seq++}
 $id='MEL-{0:D6}' -f $seq
 $entry=[ordered]@{
  id=$id
  tipo=$Tipo
  titulo=$Titulo.Trim()
  descricao=$Descricao.Trim()
  origem=$Origem.Trim()
  requisito=$IdRequisito
  responsavel=$Responsavel.Trim()
  status='PROPOSTA'
  criadoUtc=[DateTimeOffset]::UtcNow.ToString('o')
 }
 if($DryRun){$entry | ConvertTo-Json -Depth 5;return}
 $entries+=([pscustomobject]$entry)
 $json=ConvertTo-Json -InputObject @($entries) -Depth 6
 $tmp=Join-Path $directory ('.RAC-MELHORIAS-' + [guid]::NewGuid().ToString('N') + '.tmp')
 try {
  [IO.File]::WriteAllText($tmp,$json + [Environment]::NewLine,$enc)
  Move-Item -LiteralPath $tmp -Destination $path -Force
 } finally {if(Test-Path -LiteralPath $tmp){Remove-Item -LiteralPath $tmp -Force}}
 Write-Output "Registrado $id; status PROPOSTA; nenhuma ativacao executada."
} finally {if($null -ne $lock){$lock.Dispose()}}
