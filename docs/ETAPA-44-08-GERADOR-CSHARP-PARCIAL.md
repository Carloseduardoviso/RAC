# Etapa 44.08 — Migração documental para C# (parcial)

Data: 2026-12-17.

## Entrega local

O gerador `tools/RAC.MasterCli/MasterDocumentGenerator.cs` passou a reproduzir a geração de `docs/RAC-MASTER-INVENTARIO.md` e `docs/RAC-MASTER-HISTORICO.md`, preservando a estrutura existente do PowerShell. A comparação integral local com o resultado dos scripts existentes não apontou diferenças após a correção da ordenação de arquivos históricos com sufixos. A origem documental continua sendo a única fonte para os checklists; não se presume implantação ou homologação a partir das marcações.

O comando `gerar-master --check` apenas compara os dois documentos sem gravar arquivos. A gravação exige a opção explícita `gerar-master --write`; sem ela, o gerador atua como verificador. Os scripts `tools/Atualizar-RacMasterPlan.ps1` e `tools/Atualizar-RacMasterCompleto.ps1` são preservados para rollback, e a geração continua independente dos módulos de negociações financeiras.

## Validação

- Equivalência de inventário e histórico contra a versão PowerShell em Windows local, incluindo 534 IDs canônicos.
- Testes xUnit verificam geração determinística, ordem de histórico, 534 IDs, modo sem escrita, escrita explícita, idempotência, detecção de duplicidade/ausência de requisitos e exclusão de fontes geradas ou temporárias.
- O workflow Windows recebeu uma checagem de equivalência C# adicional **após** o build. A checagem PowerShell anterior continua ativa, mantendo comparação cruzada sem substituir prematuramente o gerador original.
- CI remoto ainda não executado/homologado. A etapa 44.08 continua documentalmente parcial, embora o checklist original esteja marcado. Commit/MR e testes de execução em ambientes limpos ainda pendentes.

## Comandos

```powershell
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- gerar-master --check
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- gerar-master --write
.\tools\Atualizar-RacMasterCompleto.ps1 -Check
```

A execução de `--write` deve ser revisada antes de um MR; para verificações normais utilize apenas `--check`. Não foram feitas alterações operacionais, aprovações financeiras, commits, push ou implantação.
