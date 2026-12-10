param([switch]$Check)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$docs = Join-Path $root 'docs'
$items = @()
$seen = @{}
$files = Get-ChildItem $docs -Filter 'ETAPA-*.md' | Where-Object { $_.Name -match '^ETAPA-(\d{2,})-(?:\d{2,}-)?[A-Z]' -and [int]$Matches[1] -ge 10 -or $_.Name -eq 'ETAPA-08-16-ORGANIZACAO-DINAMICA.md' } | Sort-Object Name
foreach ($f in $files) {
  foreach ($line in Get-Content -LiteralPath $f.FullName -Encoding UTF8) {
    if ($line -match '^\s*-\s*\[([ xX])\]\s+(\d{2}(?:\.\d{2})+)\s+(.+)$') {
      $state=$Matches[1]; $id=$Matches[2]; $desc=$Matches[3]
      if ($id -match '^08\.16\.(\d+)$' -and [int]$Matches[1] -lt 13) { continue }
      if ($id -match '^10\.(\d+)$' -and [int]$Matches[1] -lt 21) { continue }
      if ($seen.ContainsKey($id)) { throw "ID duplicado: $id" }
      $seen[$id]=$true
      $stage=[int]($id.Split('.')[0])
      $items += [pscustomobject]@{ Id=$id; Stage=$stage; State=$state; Description=$desc; File=$f.Name }
    }
  }
}
if ($items.Count -lt 534) { throw "Inventario incompleto: $($items.Count)" }
$lines = @('# RAC Master Plan - Inventario integrado de expansoes','', 'Gerado por tools/Atualizar-RacMasterPlan.ps1. Nao editar manualmente. Ver RAC-MASTER-PLAN.md para dependencias, prioridades e regras.','', "Total: $($items.Count) subetapas. Status conforme checklist de origem; nao comprova implementacao.",'')
foreach ($group in ($items | Group-Object Stage | Sort-Object {[int]$_.Name})) {
  $lines += "## Etapa $($group.Name) - $($group.Count) subetapas"
  $lines += ''
  foreach ($item in $group.Group) {
    $lines += "- [$($item.State)] **$($item.Id)** $($item.Description) ([origem]($($item.File)))"
  }
  $lines += ''
}
$out = Join-Path $docs 'RAC-MASTER-INVENTARIO.md'
$content = ($lines -join "`n") + "`n"
if ($Check) {
  if (!(Test-Path $out) -or (([IO.File]::ReadAllText($out) -replace "`r`n","`n") -ne $content)) { throw 'Inventario desatualizado. Execute Atualizar-RacMasterPlan.ps1.' }
} else { [IO.File]::WriteAllText($out,$content,(New-Object Text.UTF8Encoding($false))) }
Write-Output "Total: $($items.Count); IDs unicos: $($seen.Count)"
$items | Group-Object Stage | Sort-Object {[int]$_.Name} | ForEach-Object { Write-Output "$($_.Name): $($_.Count)" }
