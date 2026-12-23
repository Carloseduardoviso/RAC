# 13.21 - fila duravel exclusiva do checklist local (plano)

Base inspecionada: 000e107. O fluxo atual RacLocalAdvisoryService e consultivo, sincrono, sem fila e sem persistencia de recibo. RacAgentTaskStore tem lease/rowversion/recuperacao, mas as tarefas exigem especialistas organizacionais e os leitores de demanda e lideranca rejeitam rotas desconhecidas. Introduzir um servico ali quebraria dashboards ou exigiria impersonacao indevida. O outbox Stage20 aceita apenas TaskRequest, Report e RiskNotice (CK_Outbox_Kind 0..2), rota organizacional estrita e o produtor vincula AgentMessages. Nao alterar esses contratos.

## Contrato e limite
- Nova tabela restrita dbo.RacLocalChecklistJob, sem grant e sem DbSet publico, sem registro DI/worker/endpoint; nenhuma inferencia, ordem ou ativacao. Nao e uma segunda fila generica.
- PK KeySha256 (idempotency digest sintetico), RequestSha256 imutavel (somente digest de manifesto/protocolo/perfil), ambos exatamente 64 hex canonicos. Nenhum texto de modelo, prompt, usuario, saldo ou segredo.
- CreatedUtc, UpdatedUtc, status (Pending/Running/Completed/Failed), Attempts, LeaseId/LeaseUntilUtc, CompletionLeaseId/ReceiptSha256, rowversion. Estado e digests verificados tambem em CHECK SQL; conclusao somente com recibo e lease de conclusao. Digest e declarativo, nao valida autenticidade ou resposta real.
- Enqueue por chave com transacao serializable (key-range e limite maximo 100 pendentes/em execucao); retorno idempotente de chave+request igual preserva lease e status, conflito rejeitado. Claim por chave exata, uma concessao por CAS. Reusar RacTaskLifecycle para transicoes puras (identidade exclusivamente interna; nenhuma RacAgentTaskRecord). Lease cinco minutos, maximo tres tentativas, recuperar expirados em lote maximo 100. Relogio via TimeProvider UTC, rejeitar retrocesso. Sem chamada real ou automatic recovery service.
- Complete atomico na mesma linha com lease corrente e digest, preserva recibo e lease de conclusao para replay exato apos retorno perdido; stale/foreign/conflicting rejeita. Nenhum RacAgentMessage ou efeito de negocio. Resultado explicitamente ExecutionAuthorized/TradingAuthorized=false.
- Falha SQL/transacao nao autoriza sucesso. Replay apos resultado incerto reconcilia dados persistidos. Todas as conexoes pelo factory dedicado/fresh; somente SQL Server. Rejeitar digest malformado antes do acesso.
- Migration proposta 20261223150000_LocalChecklistJob (sem colisao em main 4fa1622), Designer e RacDbContextModelSnapshot atualizados; Down sob lock exclusivo recusa qualquer historico. Valida somente LocalDB descartavel com prefixo RAC_LOCAL_CHECKLIST_TEST_; sem migracao operacional.
- Historico nao descartado automaticamente; limite de pendencias nao constitui politica de retencao. ACL/custodia, backup/restore fisico, monitoramento real, disparo/consumo autorizado e homologacao operacional ainda pendentes.

## TDD
RacLocalChecklistQueueSqlTests: concorrencia de enqueue/claim e replay, conflito; expiracao/renovacao, fencing e restart; tres tentativas; isolamento de tarefas organizacionais; hashes invalidos e jobs desconhecidos; limite ativo e replay; upgrade/downgrade descartavel e bloqueio Down com historico. RED antes de produto, GREEN com slot e regressao de lifecycle, AgentTasks, Outbox, gateway. Nao alterar checklist mestre sem evidencias.

## Evidencia tecnica isolada
- RED PID 5272: restore cache-only exit 0, compilacao teste exit 1 (CS0246 esperado, adaptador inexistente).
- GREEN PID 25388: Release, 41/41 aprovados, 0 falhas, 0 ignorados, 45 s. Sete testes novos LocalDB e 34 regressoes dirigidas de AgentTasks/outbox/lifecycle. CPU 45/27, memoria livre >9 GiB, max2 MSBuild e threads de teste limitadas.
- Migration upgrade/downgrade descartavel, modelo sem mudancas pendentes, bloqueio de rollback com historico e replay verificados. DBs de teste descartadas pelo fixture; consulta de metadados LocalDB master com prefixo exato RAC_LOCAL_CHECKLIST_TEST_* retornou 0.
- O lock transacional nomeado do servico serializa somente operacoes nesta fila; rowversion EF protege a mutacao. Renova lease mantendo timestamp monotono. Nao registra DI/worker/API, nao concede acesso operacional. Sem migracao live, consulta de dados reais, prompt, IA ou operacao financeira. Recibo e digest declarados, nao prova de autenticidade, recuperacao fisica ou execucao externa.
- 13.21 permanece parcialmente atendida: backup/restore fisico de fila, servico automatico, integracao autorizada e homologacao operacional nao foram exercitados.
