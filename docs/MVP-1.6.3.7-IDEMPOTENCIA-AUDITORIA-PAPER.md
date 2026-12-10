# MVP 1.6.3.7 - Idempotencia e limite da auditoria PAPER

Data: 2026-12-10. Onda A / P0. Escopo estritamente consultivo; nenhuma ativacao de PAPER, TESTNET ou REAL.

- Chave idempotente SHA-256 por identificador autenticado do revisor, versao da conta, recomendacao e justificativa normalizada (trim). Repetir a mesma solicitacao na mesma versao nao cria evento extra; revisores distintos e justificativas distintas continuam auditaveis.
- Verificacao de duplicidade realizada sob transacao SQL serializavel e locks de atualizacao/intervalo sobre a tabela de auditoria; respeita autorizacao da rota e mantem a conta bloqueada.
- Serializacao de evidencias antes de gravar: quando `AuditEvent.Description` excede 4.000 caracteres, o registro e recusado sem truncamento ou alteracao de estado. Campo JSON inclui `idempotencyKey`; nenhuma credencial e gravada.
- Dois novos testes em banco SQL LocalDB descartavel: repeticao do mesmo revisor/revisor distinto; excesso realista de evidencias por multiplas posicoes. A primeira execucao encontrou erro no fixture acima de 500 caracteres em `PaperAccount.RiskReason`, corrigido sem alterar esquema da aplicacao.
- Validacao de integracao selecionada: `dotnet test tests/RAC.Tests/RAC.Tests.csproj --no-restore --filter 'FullyQualifiedName~PaperRecoveryDecisionServiceTests|FullyQualifiedName~ProductionRiskPolicyHttpHomologationTests' --verbosity quiet`: **9 aprovados, 0 falhas, 0 ignorados**. Nao constitui regressao completa ou homologacao operacional.
- Proxima etapa: testar concorrencia/retry HTTP e reforcar o contrato de resposta observavel; nenhuma autorizacao para executar ordens reais.
