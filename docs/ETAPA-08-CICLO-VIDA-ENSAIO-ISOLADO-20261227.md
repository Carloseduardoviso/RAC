# Etapa 08.16.09/16/22/23 — ensaio isolado de transições de ciclo de vida

## Escopo aprovado

Regra sintética de 27/12/2026: promotor e revisor distintos, veto de risco, aprovação do proprietário e evidência antes de mudanças; drenagem sem abandonar tarefas. Este lote usa somente o serviço interno `RacOrganizationLifecycleRehearsalStore`, sem DI/rota/worker, catálogo LocalDB descartável `RAC_LIFECYCLE_REHEARSAL_<GUID>` e membros `fixture-life-*` de papel AUDIT, sem credencial ou reserva. Não executa uma mudança real.

- REGISTERED → DRAINING preserva a fila preexistente; a admissão de novas tarefas já está bloqueada pelo lote anterior.
- DRAINING → DEACTIVATED exige a leitura de drenagem serializable: zero tarefas não terminalmente comprovadas, zero posições, zero subordinados e membro não essencial.
- DRAINING → REGISTERED reverte a drenagem previamente registrada, sem apagar a fila ou histórico.
- DEACTIVATED → REGISTERED exige a declaração sintética completa dos módulos de competências do plano atual do membro, posterior à desativação, e digest exato do histórico de continuidade. **Não** é certificação, verificação de memória operacional, promoção/contratação real, autorização de executor ou concessão de permissão.
- Operação requer recibos distintos de proprietário e risco, sessão fictícia atual e TTL, digest da prévia, revalidação antes/depois, applock de provisionamento e transação serializable. CAS EF rowversion; auditoria append-only com versão pós-alteração, replay exato sem mutação e rollback se falhar antes do commit.

## Evidências verificadas

Base e933f1dfa1aa6beabdaa0754167b6ddb18b39e74. Teste RED/GREEN preservado SHA256 2AE845BF3EB75DE80D73F54F1259893A8182F5ACECE57B6A8CB031BA0781DFB6. Código GREEN SHA256 A332B59920ECB7429C2F22A50373887CA842EA3ADAFAD83C535A43F1CCB388DA (bytes de execução).

RED: 4/4 falhas esperadas em descoberta do contrato inexistente, sem criação de fixture (4,76 s, exit 1). GREEN: **19/19** aprovados, 0 falhas e 0 ignorados (4 novos + 15 regressões), 28,57 s, exit 0; classes RacOrganizationLifecycleRehearsalSqlTests, RacOrganizationDrainAdmissionSqlTests, RacOrganizationDrainPolicyTests, RacTaskLifecycleTests. Os novos testes exercitam o serviço em SQL real LocalDB: preservação de tarefa pendente/corrompida e histórico em reversão; desativação e reativação fictícias com exigência de declarações completas e digest; veto, consentimentos iguais/vencidos, prévia obsoleta, rollback após save; rejeição de catálogo não-fixture antes de conexão.

Release cache local, sem rede, build 0 erros e 5 avisos preexistentes. Guard RED CPU 8/4/5%, RAM 11045012/11012748/11014652 KiB, ACTION0; GREEN CPU 12/10/9%, RAM 10878332/10845736/10862036 KiB, ACTION0. Contagem residual RED 0→0; GREEN 0→0 nos dois prefixos exatos ensaio/admissão. Nenhuma migração operacional, ordem real/Testnet ou alteração de permissão.

Pendente: prática e competência autênticas, memória real independente e custódia, avaliação e aprovação operacionais. Não declarar etapa 08/16 integralmente homologada por esta evidência sintética.
