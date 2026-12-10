$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$script=Join-Path $root 'tools/Triar-RacMelhorias.ps1'
$dir=Join-Path ([IO.Path]::GetTempPath()) ('rac-triagem-'+[guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $dir)
try {
 $registry=Join-Path $dir 'propostas.json'
 $inventory=Join-Path $dir 'inventario.md'
 $report=Join-Path $dir 'triagem.json'
 @(
  '- [ ] **44.01** Registro permanente de ideias e solicitacoes com origem e ID. ([origem](ETAPA-44-MELHORIA-CONTINUA.md))',
  '- [ ] **44.02** Triagem de lacunas e duplicidades contra etapas e codigo existentes. ([origem](ETAPA-44-MELHORIA-CONTINUA.md))',
  '- [ ] **32.02** Identidade, segredos e segregacao de ambientes. ([origem](ETAPA-24-43-PLANO-DIRETOR.md))'
 ) | Set-Content -LiteralPath $inventory -Encoding UTF8
 $entries=@(
  @{id='MEL-000001';titulo='Registrar ideias e solicitacoes';descricao='Registro permanente de ideias com origem e identificador';requisito='44.01'},
  @{id='MEL-000002';titulo='Registrar ideias e solicitacoes';descricao='Registro permanente de ideias com origem e identificador';requisito=''},
  @{id='MEL-000003';titulo='Corrigir contrato externo';descricao='Requisito informado que nao existe no inventario';requisito='99.99'},
  @{id='MEL-000004';titulo='Nova capacidade isolada';descricao='Criar funcionalidade sem correspondencia textual no plano';requisito=''}
 )
 ConvertTo-Json -InputObject $entries -Depth 5 | Set-Content -LiteralPath $registry -Encoding UTF8
 & $script -RegistroPath $registry -InventarioPath $inventory -SaidaPath $report
 if(-not (Test-Path -LiteralPath $report)){throw 'Triagem nao gerou relatorio.'}
 $result=Get-Content -LiteralPath $report -Raw -Encoding UTF8 | ConvertFrom-Json
 if($result.total -ne 4){throw 'Contagem inesperada'}
 $one=@($result.resultados | Where-Object {$_.id -eq 'MEL-000001'})[0]
 $two=@($result.resultados | Where-Object {$_.id -eq 'MEL-000002'})[0]
 $three=@($result.resultados | Where-Object {$_.id -eq 'MEL-000003'})[0]
 $four=@($result.resultados | Where-Object {$_.id -eq 'MEL-000004'})[0]
 if($one.statusTriagem -ne 'VINCULO_VALIDO'){throw 'Vinculo valido nao reconhecido'}
 if($two.statusTriagem -ne 'POSSIVEL_DUPLICIDADE'){throw 'Duplicidade nao encontrada'}
 if($two.registrosRelacionados -notcontains 'MEL-000001'){throw 'Duplicidade nao vinculada a proposta original'}
 if($three.statusTriagem -ne 'VINCULO_NAO_ENCONTRADO'){throw 'Vinculo invalido nao detectado'}
 if($four.statusTriagem -ne 'SEM_CORRESPONDENCIA'){throw 'Falso positivo de similaridade'}
 if(@($result.resultados | Where-Object {$_.revisaoHumanaObrigatoria -ne $true}).Count -ne 0){throw 'Revisao humana ausente'}
 $before=(Get-FileHash -LiteralPath $registry -Algorithm SHA256).Hash
 & $script -RegistroPath $registry -InventarioPath $inventory -SaidaPath $report -Check
 if(-not (Test-Path -LiteralPath $report)){throw 'Check nao encontrou relatorio'}
 if((Get-FileHash -LiteralPath $registry -Algorithm SHA256).Hash -ne $before){throw 'Triagem alterou as propostas'}
 Write-Output 'PASS: vinculo valido, duplicidade, vinculo invalido, sem correspondencia, Check e somente leitura.'
}finally{Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue}
