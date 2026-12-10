# Plano de migração dos scripts PowerShell para C# — RAC
Data: 2026-12-10. Estratégia: migrar por paridade comprovada, em ordem de menor risco, sem ativar serviços.

## Convertidos em C# nesta entrega
| Script anterior | Substituto C# | Estado |
|---|---|---|
| `Registrar-RacMelhoria.ps1` | `RAC.MasterCli` / `ImprovementRegistry` | Código e testes locais |
| `Triar-RacMelhorias.ps1` | `RAC.MasterCli` / `ImprovementTriage` | Código e testes locais; funcionalidade 44.02 ainda parcial |
| `Validar-RacMasterEvidencias.ps1` | `RAC.MasterCli` / `MasterEvidenceValidator` | Código e testes locais |

Os três comandos de negócio agora utilizam C# no pipeline onde aplicável. A geração documental do Master Plan permanece com o script PowerShell até substituição independente.

## Pendentes de migração
| Grupo | Scripts | Cautela |
|---|---|---|
| Cronograma e histórico | `Atualizar-RacMasterPlan.ps1`, `Atualizar-RacMasterCompleto.ps1` | Paridade de saída, IDs e ordenação; evitar alterações documentais involuntárias |
| Backup de banco | `Backup-RacSql.ps1`, `Copy-RacBackupOffsite.ps1`, `Export-RacBackupRecovery.ps1`, `Restore-RacBackupRecovery.ps1`, `Test-RacSqlBackupRestore.ps1` | Criptografia, hashes, retenção, testes de restauração; `RacBackupCrypto.psm1` é dependência adicional |
| Operação e observabilidade | `Install-RacServiceWatchdog.ps1`, `Monitor-RacSqlBackup.ps1`, `Watch-RacServices.ps1` | Serviços, tarefas agendadas, privilégios e alertas |
| Preflight e inicialização | `Preflight-Mvp123.ps1`, `Start-RacPaperLocal.ps1` | Segredos, banco correto, modo PAPER e nenhuma negociação Testnet/REAL |

## Segurança e aceitação
- Não apagar scripts legados até comparação de comportamento, testes e rollback para cada grupo.
- Validar JSON legado sem perder campos adicionais; nunca escrever em registro produtivo durante testes.
- Testar em arquivos temporários e infraestrutura isolada. Preservar backups existentes e bloqueios financeiros.
- CI remoto, homologação em ambiente definitivo e migração dos demais 12 scripts ainda pendentes.
- Não confundir migração de linguagem com aprovação automática de propostas ou operações.
