# RAC — migração incremental de PowerShell para C# (.NET 10)
Data: 2026-12-10. Etapas 44.01 e 44.02. Nenhuma ação operacional ou financeira autorizada.

## Primeira entrega
- Projeto C# `tools/RAC.MasterCli`, adicionado à solução.
- `ImprovementRegistry.Register` substitui a regra de negócio de `Registrar-RacMelhoria.ps1`: valida entrada, preserva `docs/RAC-MELHORIAS-REGISTRO.json`, aloca ID MEL incremental, bloqueia escrita simultânea e oferece simulação.
- `ImprovementTriage.Analyze/Generate` substitui a regra de negócio de `Triar-RacMelhorias.ps1`: lê o inventário e o cadastro, verifica vínculo canônico, recomenda candidatos textuais e detecta duplicidades prováveis, exigindo sempre revisão humana.
- xUnit `MasterCliMigrationTests`: gravação concorrente, dados preexistentes, DryRun, validação, triagem e relatório apenas de leitura.
- O workflow passa a conferir a triagem por C#; os scripts PowerShell das duas funcionalidades ficam preservados somente para comparação/rollback até consolidar a migração.
- O formato JSON permanece compatível com os registros existentes. A triagem foi regenerada por C# e comparada com `--check`.

## Comandos
```powershell
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- registrar --tipo IDEIA --titulo "Exemplo de melhoria" --descricao "Descrição suficiente para validação local." --origem "usuário" --dry-run
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- triar
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- triar --check
dotnet test tests/RAC.Tests/RAC.Tests.csproj --filter "FullyQualifiedName~MasterCliMigrationTests"
```

## Pendências
- Ainda precisam ser migrados os geradores e validadores do Master Plan e os scripts de backup, restauração, watchdog, preparação e manutenção operacional. Eles não foram removidos nem substituídos sem equivalência verificada.
- A análise 44.02 continua parcial: requisitos anteriores, inspeção semântica do código e revisão humana ainda não concluídos.
- Não habilitar execução REAL/TESTNET, alterar políticas ou executar rotinas de infraestrutura por consequência dessa migração.
