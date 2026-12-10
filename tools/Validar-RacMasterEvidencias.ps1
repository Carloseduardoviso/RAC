param([switch]$Check)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$docs=Join-Path $root 'docs'
$inventory=Join-Path $docs 'RAC-MASTER-INVENTARIO.md'
$plan=Join-Path $docs 'RAC-MASTER-PLAN.md'
$history=Join-Path $docs 'RAC-MASTER-HISTORICO.md'
foreach($file in @($inventory,$plan,$history)){
 if(!(Test-Path -LiteralPath $file)){throw "Documento mestre ausente: $file"}
}
$items=@(Get-Content -LiteralPath $inventory -Encoding UTF8 | Where-Object {$_ -match '^- \[[ xX]\] \*\*\d{2}(?:\.\d{2})+\*\*'})
$ids=@($items | ForEach-Object {if($_ -match '^[-] \[[ xX]\] \*\*(\d{2}(?:\.\d{2})+)\*\*'){$Matches[1]}})
if($ids.Count -lt 534){throw "Inventario com menos de 534 IDs: $($ids.Count)"}
$duplicate=@($ids | Group-Object | Where-Object Count -gt 1)
if($duplicate.Count -gt 0){throw "IDs repetidos: $(($duplicate | Select-Object -ExpandProperty Name) -join ', ')"}
$evidences=@(Get-ChildItem -LiteralPath $docs -File -Filter 'MVP-1.6.3.*.md' | Where-Object {$_.Name -match '^MVP-1\.6\.3\.[678]-'})
foreach($evidence in $evidences){
 $content=Get-Content -LiteralPath $evidence.FullName -Raw -Encoding UTF8
 if($content -notmatch '2026-12-10' -or $content -notmatch 'P0' -or $content -notmatch '(?i)teste|validac|homolog'){
  throw "Evidencia sem data, prioridade ou validacao: $($evidence.Name)"
 }
}
Write-Output "IDs unicos: $($ids.Count); evidencias PAPER 1.6.3.6-8: $($evidences.Count); duplicidades: 0"
