param([switch]$Check)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$docs=Join-Path $root 'docs'
& (Join-Path $PSScriptRoot 'Atualizar-RacMasterPlan.ps1') -Check:$Check
$files=@(Get-ChildItem $docs -Recurse -File -Filter '*.md' | Where-Object { $_.Name -notmatch '^RAC-MASTER-' -and $_.FullName -notmatch '[\\/]superpowers[\\/]' })
$files+=@(Get-ChildItem $root -File -Filter '*.md')
$rows=@()
$index=@('# RAC Master Plan - Registro integral de requisitos e evidencias','','Gerado automaticamente. Checklists e registros documentais nao comprovam estado atual do codigo. IDs repetidos sao referencias, nao novas entregas.','')
# Canonical order shared with MasterDocumentGenerator: ordinal, with suffix hyphens after base names.
# Do not use culture-dependent Sort-Object for history paths.
[string[]]$paths=@($files | ForEach-Object { $_.FullName })
[string[]]$keys=@($paths | ForEach-Object { $_.Replace('-','~') })
[Array]::Sort($keys,$paths,[StringComparer]::OrdinalIgnoreCase)
foreach($filePath in $paths){
 $rel=$filePath.Substring($root.Length+1).Replace('\','/')
 $link='../'+$rel
 $index+="## [$rel]($link)"
 $index+=''
 $n=0
 foreach($line in Get-Content -LiteralPath $filePath -Encoding UTF8){
  $n++
  if($line -match '^\s*#{1,6}\s+|^\s*[-*]\s*\[[ xX]\]|^\s*\d+\.\s+|^\s*[-*]\s+.*(?:\b\d{2}\.\d{2}\b|commit|regress|teste|pendente|homolog|aprovad|conclu)'){
   $index+="- L${n}: "+$line.Trim()
   $rows += [pscustomobject]@{Source=$rel;Line=$n}
  }
 }
 $index+=''
}
$index=@($index[0..2])+@("Documentos: $($files.Count); registros extraidos: $($rows.Count).",'')+@($index[3..($index.Count-1)])
$out=Join-Path $docs 'RAC-MASTER-HISTORICO.md'
$content=($index -join "`n")+"`n"
if($Check){if(!(Test-Path $out) -or ([IO.File]::ReadAllText($out) -replace "`r`n","`n") -ne $content){throw 'Historico desatualizado'}}
else{[IO.File]::WriteAllText($out,$content,(New-Object Text.UTF8Encoding($false)))}
Write-Output "Documentos: $($files.Count); registros: $($rows.Count)"
