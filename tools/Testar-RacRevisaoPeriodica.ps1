param(
    [ValidatePattern('^\d{4}-\d{2}-\d{2}$')]
    [string]$Data = (Get-Date).ToString('yyyy-MM-dd'),
    [ValidateSet('Debug','Release')]
    [string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'tools\RAC.MasterCli\RAC.MasterCli.csproj'
$lines = & dotnet run --project $project -c $Configuration --no-build -- revisao-periodica --data $Data
if ($LASTEXITCODE -ne 0) { throw 'Falha na validacao de revisao periodica.' }
$report = ($lines -join "`n") | ConvertFrom-Json
foreach ($name in @('revisaoIndicada','revisaoHumanaObrigatoria','evidenciasVerificadas','implantacaoAutorizada','operacaoFinanceiraAutorizada')) {
    if ($report.$name -isnot [bool]) { throw "Indicador booleano ausente ou invalido: $name" }
}
if ($report.dataReferencia -ne $Data -or
    $report.revisaoHumanaObrigatoria -cne $true -or
    $report.evidenciasVerificadas -cne $false -or
    $report.implantacaoAutorizada -cne $false -or
    $report.operacaoFinanceiraAutorizada -cne $false) {
    throw 'Resposta de revisao periodica invalida ou fora do escopo consultivo.'
}
if ($report.ultimaRevisaoDeclarada -eq $null -and
    ($report.proximaRevisaoMensalSugerida -ne $null -or
     $report.revisaoIndicada -cne $true -or
     $report.motivos -notcontains 'ULTIMA_REVISAO_NAO_INFORMADA')) {
    throw 'Historico sem revisao deve indicar pendencia sem inventar data.'
}
Write-Host "Revisao periodica validada para $Data; nenhuma autorizacao concedida."
