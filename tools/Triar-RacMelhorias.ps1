[CmdletBinding()]
param(
 [string]$RegistroPath='',
 [string]$InventarioPath='',
 [string]$SaidaPath='',
 [switch]$Check
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
if(-not $RegistroPath){$RegistroPath=Join-Path $root 'docs/RAC-MELHORIAS-REGISTRO.json'}
if(-not $InventarioPath){$InventarioPath=Join-Path $root 'docs/RAC-MASTER-INVENTARIO.md'}
if(-not $SaidaPath){$SaidaPath=Join-Path $root 'docs/RAC-MELHORIAS-TRIAGEM.json'}
foreach($path in @($RegistroPath,$InventarioPath)){
 if(-not (Test-Path -LiteralPath $path -PathType Leaf)){throw "Arquivo obrigatorio ausente: $path"}
}
$entries=@((Get-Content -LiteralPath $RegistroPath -Raw -Encoding UTF8 | ConvertFrom-Json) | ForEach-Object {$_})
$canonical=@{}
foreach($line in [IO.File]::ReadAllLines($InventarioPath)){
 if($line -match '^- \[[ xX]\] \*\*(\d{2}(?:\.\d{2})+)\*\* (.*?)(?: \(\[origem\]|$)'){
  $canonical[$Matches[1]]=$Matches[2]
 }
}
function Tokens([string]$inputText){
 $normalized=$inputText.ToLowerInvariant().Normalize([Text.NormalizationForm]::FormD)
 $normalized=[regex]::Replace($normalized,'\p{Mn}','')
 $stop=@('para','como','sem','com','uma','um','por','que','das','dos','nos','nas','the','and','uma','sobre','etapa','rac','melhoria','melhorias','nova','novas')
 return @([regex]::Matches($normalized,'[a-z0-9]{4,}') | ForEach-Object {$_.Value} | Where-Object {$stop -notcontains $_} | Sort-Object -Unique)
}
$results=@()
foreach($entry in $entries){
 if(-not $entry.id -or -not $entry.titulo -or -not $entry.descricao){throw 'Registro de melhoria incompleto.'}
 $original=([string]$entry.requisito).Trim()
 $tokens=@(Tokens ([string]$entry.titulo+' '+[string]$entry.descricao))
 $matches=@()
 foreach($key in ($canonical.Keys | Sort-Object)){
  $candidate=@(Tokens $canonical[$key])
  $overlap=@($tokens | Where-Object {$candidate -contains $_}).Count
  $denom=[math]::Max(1,[math]::Min($tokens.Count,$candidate.Count))
  $score=[math]::Round($overlap / $denom,3)
  if($overlap -ge 2 -and $score -ge 0.5){
   $matches+= [pscustomobject]@{requisito=$key; score=$score; descricao=$canonical[$key]}
  }
 }
 $matches=@($matches | Sort-Object @{Expression='score';Descending=$true},requisito | Select-Object -First 5)
 $related=@($entries | Where-Object {$_.id -ne $entry.id -and (($_.titulo -eq $entry.titulo) -or ($_.requisito -and $_.requisito -eq $original))} | ForEach-Object {$_.id} | Sort-Object -Unique)
 $status=if($original -and $canonical.ContainsKey($original)){'VINCULO_VALIDO'}elseif($original){'VINCULO_NAO_ENCONTRADO'}elseif($matches.Count -gt 0 -or $related.Count -gt 0){'POSSIVEL_DUPLICIDADE'}else{'SEM_CORRESPONDENCIA'}
 $results+= [pscustomobject]@{
  id=[string]$entry.id
  statusTriagem=$status
  requisitoInformado=$original
  candidatos=$matches
  registrosRelacionados=$related
  revisaoHumanaObrigatoria=$true
 }
}
$payload=[pscustomobject]@{
 schemaVersion=1
 modo='SOMENTE_LEITURA'
 politica='Resultados heurísticos; sem aprovação, exclusão ou alteração automática.'
 total=$results.Count
 resultados=$results
}
$json=ConvertTo-Json -InputObject $payload -Depth 10
if($Check){
 if(-not (Test-Path -LiteralPath $SaidaPath)){throw 'Triagem nao gerada.'}
 $previous=([IO.File]::ReadAllText($SaidaPath)).Trim()
 if($previous -ne $json.Trim()){throw 'Triagem desatualizada.'}
}else{
 $enc=New-Object System.Text.UTF8Encoding($false)
 [IO.File]::WriteAllText($SaidaPath,$json+[Environment]::NewLine,$enc)
}
Write-Output "Triagem 44.02: $($results.Count) melhoria(s); revisao humana obrigatoria."
