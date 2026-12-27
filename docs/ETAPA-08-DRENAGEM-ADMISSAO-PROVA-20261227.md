# Etapa 08.16.09/16/22/23 — admissão e drenagem de tarefas

Correção de segurança P1 no lote técnico isolado, conforme regra de governança confirmada em 27/12/2026: não admitir novas tarefas para membro em drenagem; não abandonar trabalho existente. Este lote não altera estado de agente, perfil, permissão, migração operacional, execução financeira ou aceite externo.

## Mudança verificada

- Quatro caminhos persistentes de criação recebem a mesma guarda de membros canônicos (identidade ordinal e estado exato REGISTERED/ACTIVE), dentro da transação serializable: enqueue direto, dispatcher, novas tarefas de solicitação de Ana e criação vinculada após relatório de Daniel.
- Solicitação de Ana é um lote: novos participantes indisponíveis implicam zero novas tarefas/mensagens. Replay já persistido mantém idempotência, com applock transacional por identidade determinística.
- Relatório e conclusão originais continuam persistidos quando a nova tarefa vinculada não é admissível. Claim, renew, finish e recuperação de lease existentes não recebem restrição de admissão nova.
- Leitura de drenagem contabiliza como pendente qualquer status não comprovadamente terminal exato (BIN2 + DATALENGTH, sem lease). Situação desconhecida/corrompida nunca vira evidência de fila vazia.

## Evidências

Base eeea5dfb5ea094ef1e94fe1c6bd8befa69d803f6. Teste novo, SHA256 D213B5410AEADE1C85570CD50FEB10AD53C78F2CF0721B1F83CD76401006C269, permaneceu idêntico entre RED e GREEN.

RED: 4/4 falharam conforme esperado, exit 1 (admissão direta, dispatcher, relatório vinculado e status corrompido), 24,38 s. GREEN: 32/32 aprovados, zero falhas/ignorados, exit 0, 56,97 s. 4 novos + 28 regressões, 11 classes: RacOrganizationDrainAdmissionSqlTests, RacOrganizationDrainReaderSqlTests, RacOrganizationLifecycleIntegrationSqlTests, RacAgentTaskSqlIntegrationTests, RacSpecialistDispatcherSqlTests, RacAnaReviewRequestStoreTests, RacDynamicCollectiveSqlTests, RacAtomicCompletionSqlTests, RacCollectiveSchedulingSqlTests, RacOrganizationDrainPolicyTests, RacTaskLifecycleTests.

Build Release com cache local, sem rede, m1 e sem compilação compartilhada; 0 erros, 5 avisos preexistentes de nulidade/analisador. Guarda RED CPU 32/4/23%, RAM 11476388/11437540/11445164 KiB, ACTION0; guarda GREEN CPU 13/14/17%, RAM 11306636/11275432/11281676 KiB, ACTION0. LocalDB descartável: contagem residual RED 0→0 e GREEN 0→0 nos 17 prefixos de testes. Nenhum acesso ao banco operacional, ordem real ou Testnet.

## Limites

Não representa desativação efetiva, promoção, certificação ou homologação independente. Ensaio específico de transição de estado, revisão independente e aceite operacional permanecem separados. Cronograma mestre deve registrar este lote técnico após integração; a etapa 08 segue parcial.
