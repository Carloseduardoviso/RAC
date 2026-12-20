# Etapa 08.16 — Organização dinâmica de agentes e especialistas

Escopo autorizado: criação, contratação virtual, dimensionamento, desativação, reativação e substituição automáticos de agentes de negociação e especialistas. Preservar as etapas 01–07 e concluir as pendências anteriores da etapa 08. Os 21 agentes atuais são a equipe inicial, não um limite fixo.

## Entregas obrigatórias (pendentes)

- [ ] 08.16.01 Cadastro persistente SQL, identidade estável, migração idempotente dos 21 agentes e histórico de estados.
- [ ] 08.16.02 Fábrica de agentes baseada em competências e executores homologados, sem execução arbitrária de código.
- [ ] 08.16.03 Detecção de lacunas, demanda, oportunidades e sobrecarga; deduplicação de funções e ativos.
- [ ] 08.16.04 Fluxo automático de contratação virtual pela Ana, com avaliação de Rebeca e Carlos conforme a função.
- [ ] 08.16.05 Memória individual e coletiva, proveniência e continuidade após reinício.
- [ ] 08.16.06 Treinamento e homologação em pesquisa/PAPER antes da ativação; competências novas sem executor homologado ficam pendentes.
- [ ] 08.16.07 Métricas de desempenho, qualidade, demanda, custos e critérios auditáveis de promoção/substituição.
- [ ] 08.16.08 Agentes temporários, escalonamento automático de equipe, orçamento computacional, limites configuráveis e proteção contra oscilações.
- [ ] 08.16.09 Desativação, drenagem de tarefas, reativação e substituição; nunca abandonar posição aberta ou apagar histórico.
- [ ] 08.16.10 Escritório virtual sincronizado com cadastro, hierarquia e estado real dos agentes.
- [ ] 08.16.11 Permissões mínimas, trilha de auditoria, controle de concorrência, idempotência e recuperação após falhas.
- [ ] 08.16.12 Testes isolados SQL, concorrência, reinício, integração coletiva, regressão, backup/restauração e ativação controlada.

## Restrições

Contratação significa provisionamento de agentes virtuais, não contratação de pessoas ou serviços pagos. Nenhum agente pode elevar privilégios, remover travas de risco, habilitar operações reais ou enviar ordens Testnet sem autorização separada. Ana e Carlos mantêm funções essenciais protegidas; a equipe inicial não será removida automaticamente sem sucessão segura. Dimensionamento não aumenta exposição financeira. Preservar PAPER, posições, saldo, histórico e evidências. A aprovação automática de pessoal não equivale à aprovação financeira ou de estratégias. Limites operacionais devem ser configuráveis e homologados antes da ativação. Todas as entregas acima permanecem pendentes; este documento não representa implementação.


## Registro de implementacao parcial - 08.16.03 (2026-12-01)

- Planejamento puro de capacidade por competencia e ativo, sem provisionamento ou negociacao.
- Identidades de membros repetidas sao deduplicadas; conflitos sao rejeitados.
- Relatorios com ReportId identico e conteudo identico sao contabilizados uma vez; conflitos sao rejeitados. Relatorios sem ID continuam aditivos.
- Propostas PENDING_HOMOLOGATION reduzem novas solicitacoes, mas nao contam como capacidade registrada.
- REGISTERED representa capacidade planejada, nao disponibilidade operacional confirmada.
- Sete testes especificos aprovados em Debug; regressao completa atualizada em Debug: 706 aprovados, zero falhas, zero ignorados.
- Integracao com fontes de demanda, oportunidades e fluxo automatico de Ana ainda pendente. Nao marcar 08.16.03 como concluida integralmente.
- Nenhuma alteracao operacional, ordem ou autorizacao financeira faz parte desta entrega.

## Registro de implementacao parcial - 08.16.04 - Identificacao de ativos (2026-12-01)

- Campo Asset opcional com limite de 20 caracteres e migracao incremental OrganizationMemberAsset.
- Preenchimento restrito aos 12 agentes PAPER iniciais; especialistas permanecem sem ativo.
- Novas propostas PAPER exigem ativo valido e normalizado; especialistas rejeitam ativo.
- Persistencia transacional verifica conflitos de identidade incluindo Asset.
- 27 testes especificos aprovados em Debug, incluindo SQL isolado; regressao completa Debug: 711 aprovados, zero falhas, zero ignorados.
- Fluxo automatico da Ana, fontes de demanda e avaliacoes de Rebeca e Carlos ainda pendentes.
- Migracao operacional nao aplicada; nenhuma autorizacao financeira ou ordem enviada.
## Registro parcial - 08.16.04.11 - Coletor de demanda

- RacOrganizationDemandReader consulta AgentTasks Pending e Running e cadastro de membros em transacao serializavel, sem alterar registros.
- Competencias e lideres derivados do cadastro existente de especialistas; roteamento desconhecido rejeitado.
- Capacidade por especialista informada pelo chamador; REGISTERED nao comprova disponibilidade operacional.
- Tarefas Running expiradas continuam contabilizadas ate recuperacao pela rotina existente.
- Teste SQL isolado cobre sobrecarga, capacidade, proposta pendente, tarefas concluidas, roteamento invalido e ausencia de ordens Testnet.
- Testes especificos Debug: 28 aprovados, zero falhas, zero ignorados.
- Integracao de oportunidades adicionais, motor Ana e avaliacao de lideres pendentes. Nenhuma ativacao operacional.
- Regressao completa Debug: 712 aprovados, zero falhas, zero ignorados.

## Registro parcial - 08.16.04.12 - Politica de contratacao Ana
- RacOrganizationHiringPolicy gera recomendacoes deterministicas por avaliacao e ordena por deficit de agentes, com desempate ordinal por competencia e ativo.
- Orcamento de propostas configuravel entre 0 e 1000 por avaliacao; nao e limite financeiro.
- Recomendacoes exigem revisao tecnica e de risco; nenhuma autorizacao de negociacao.
- RacOrganizationHiringReader reavalia a fila e o cadastro sob transacao serializavel e bloqueio exclusivo RAC_ORGANIZATION_PROVISIONING.
- Avaliacao somente leitura: nao reserva capacidade, nao persiste propostas e nao garante deduplicacao entre avaliacoes distintas.
- Persistencia aprovada, identidade de avaliacao vinculada a evidencia e revisao dos lideres ainda pendentes.
- Teste SQL isolado cobre quatro avaliacoes concorrentes, identidade consistente, ausencia de mutacoes durante leitura e reavaliacao apos registro de proposta.
- Testes especificos Debug: 34 aprovados, zero falhas, zero ignorados.
- Regressao completa Debug: 718 aprovados, zero falhas, zero ignorados (3m22s).

## Registro parcial - 08.16.04.13 - Avaliacao dos lideres
- Politica pura exige aprovacao de Rebeca e Carlos e evidencia vinculada ao identificador da proposta.
- Seis testes especificos Debug aprovados, zero falhas, zero ignorados.
- Identificadores declarados nao autenticam origem nem vinculam todo o conteudo da proposta.
- Autenticacao e integridade das evidencias pendentes; nenhuma contratacao automatica autorizada.
- Persistencia futura exige revalidacao de demanda sob bloqueio transacional, deduplicacao, historico e estado PENDING_HOMOLOGATION.
- Regressao completa Debug: 724 aprovados, zero falhas, zero ignorados (3m34s).

## Registro parcial - 08.16.05.01 - Auditoria de memoria
- Reutilizar AgentMessages, AgentTasks, AnaAdvisories, ResearchKnowledge, ResearchSources, ResearchSourceReviews, ResearchExecutionHistory, ResearchQuantitativeExecutions, IndependentResearchEvidence e DanielDiscoveries.
- OrganizationMembers e OrganizationLifecycle preservam identidade e historico organizacional.
- CompleteWithReportAsync vincula tarefa, especialista, lider e relatorio em transacao serializavel.
- Memoria individual deve consultar fontes por identidade e preservar referencias originais.
- Memoria coletiva deve distinguir evidencia, hipotese, resultado negativo e recomendacao; nao autoriza negociacao.
- Acesso por identidade autenticada, escopo de leitura, deduplicacao, recuperacao e testes SQL ainda pendentes.
- Auditoria de codigo somente; nenhuma migracao operacional aplicada.

## Registro parcial - 08.16.05.02 - Memoria individual
- Leitor interno de metadados de mensagens e tarefas por identidade persistente, sem duplicar dados.
- Consultas limitadas de 1 a 500 registros, ordenadas por data e identidade.
- Teste SQL isolado aprovado: 1 de 1. Regressao Debug: 725 aprovados, zero falhas, zero ignorados (3m35s).
- Recuperacao em nova instancia do leitor validada; reinicio integral e autorizacao do solicitante ainda pendentes.
- ResearchQuantitativeExecutions e ResearchKnowledge nao possuem identidade individual; nao atribuir registros sem evidencia de origem.

## Registro parcial - 08.16.05.03.03 - Persistencia coletiva
- CollectiveMemory referencia exatamente uma fonte existente: ResearchKnowledge ou ResearchQuantitativeExecutions.
- Chaves estrangeiras restritivas e indices unicos filtrados preservam referencias e impedem duplicidade.
- RegisteredBy identifica quem registrou a referencia, nao o autor original da pesquisa.
- RacCollectiveMemoryStore usa transacao serializavel e bloqueio exclusivo RAC_COLLECTIVE_MEMORY.
- Registro repetido retorna o identificador existente sem alterar o responsavel original.
- Migration 20261202030606_OrganizationCollectiveMemory gerada; nenhuma aplicacao operacional realizada.
- Teste SQL isolado: 1 aprovado, zero falhas, zero ignorados; quatro solicitacoes concorrentes e recuperacao em nova instancia verificadas.
- Autenticacao do solicitante, revisao coletiva, historico de validacao e compartilhamento autorizado ainda pendentes.
- Regressao completa Debug: 726 aprovados, zero falhas, zero ignorados (3m17s).

## Registro parcial - 08.16.05.03.04 - Revisao coletiva
- Leitura interna restrita aos tres lideres cadastrados, com identificador e competencia exatos.
- Politica exige tres aprovacoes distintas; nenhuma decisao autoriza negociacao.
- Avaliacoes persistidas com chave composta, referencias restritivas e transacao serializavel.
- Repeticao identica e idempotente; conflito rejeitado.
- Trigger SQL impede UPDATE e DELETE de avaliacoes existentes; nao substitui privilegios administrativos.
- Testes especificos: 6 aprovados, zero falhas, incluindo concorrencia e trigger em LocalDB isolado.
- Identidades declaradas e EvidenceId ainda nao constituem autenticacao ou verificacao de evidencia.
- Nenhum endpoint ou executor de compartilhamento foi habilitado.
- RacSession autentica operadores humanos, nao agentes virtuais.
- Carlos possui servicos consultivos existentes, integrados ao ciclo de Ana por configuracao opt-in.
- Proxima integracao deve vincular cada avaliacao a executor confiavel e evidencia persistida verificavel, sem aceitar identidade arbitraria do solicitante.
- Nenhuma migration operacional aplicada.
- Regressao completa Debug: 731 aprovados, zero falhas, zero ignorados (3m21s).
- Servico de revisao restrito ao assembly Infrastructure, com acesso especifico para RAC.Tests.
- Trigger criado via EXEC para compatibilidade com geracao de script idempotente.
- Seis testes especificos aprovados apos as duas alteracoes; script idempotente gerado e inspecionado, ainda nao executado integralmente.
- Restricao de visibilidade nao autentica agentes. Compartilhamento permanece desabilitado.
- Regressao intermediaria Debug: 731 aprovados, zero falhas, zero ignorados (3m19s), anterior a restricao do leitor e ao bloqueio preventivo.
- Leitor restrito ao assembly Infrastructure.
- Entradas internas de lideranca retornam EVIDENCE_NOT_VERIFIED ate a integracao de um verificador confiavel. Nao persistem avaliacoes nem autorizam compartilhamento.
- Identidades fixas por metodo nao constituem autenticacao de executores.
- Regressao dos controles preventivos: 733 aprovados, zero falhas, zero ignorados (3m42s); anterior aos verificadores de fonte e identidade quantitativa.
- Verificador de existencia de fontes coletivas e identidade de configuracao/execucao quantitativa implementados.
- Filtro RacCollective: 17 testes aprovados, zero falhas, incluindo sete casos de identidade quantitativa.
- Identidade recalculada nao autentica o resultado da pesquisa nem o avaliador.
- Compartilhamento permanece bloqueado.
- Regressao dos verificadores de fonte e identidade: 740 aprovados, zero falhas, zero ignorados (3m16s), anterior aos verificadores de resultado e replay.
- Validacao estrutural e replay historico: 31 testes especificos aprovados, zero falhas; arquivos sinteticos. Origem independente e identidade dos avaliadores ainda pendentes.
- Integracao de replay com cliente de arquivos publicos Spot: 38 testes especificos aprovados, zero falhas, incluindo HTTP simulado, checksum, divergencia de resultado e cancelamento.
- Periodo suportado pelo cliente historico: maio a outubro de 2026.
- Sem download real nesta homologacao. Origem externa real, autenticacao dos executores e compartilhamento autorizado continuam pendentes.
- Regressao completa Debug: 761 aprovados, zero falhas, zero ignorados (3m24s). Compartilhamento e autenticacao de executores ainda pendentes.
- Controle de cancelamento das revisoes dos tres lideres homologado.
- Fronteira interna de identificacao por referencia de instancias compilada, ainda sem integracao aos executores operacionais.
- Regressao Debug: 762 aprovados, zero falhas, zero ignorados (3m29s). Testes coletivos: 39 aprovados.
- Identidade efetiva, testes especificos da fronteira, vinculacao das evidencias e compartilhamento autorizado permanecem pendentes. A tentativa de integracao foi bloqueada pela ferramenta remota; nenhuma liberacao de revisoes foi efetuada.
- Rastreabilidade de origem: 39 testes coletivos aprovados; leitor interno somente consulta, com DOI, hash, versao e datas. Autenticacao efetiva ainda pendente.
- Historico consolidado das avaliacoes: 39 testes coletivos aprovados, zero falhas, incluindo estados registrados, ordenacao e recuperacao em nova instancia.
- Novo teste dedicado de recuperacao com opcoes, contextos, fabrica e servicos novos em SQL isolado; homologacao pendente. Nao equivale a reinicio completo do processo ou servidor.
- Recuperacao com novos contextos, fabrica e leitores: 40 testes coletivos aprovados, zero falhas, zero ignorados (9s).
- Reabertura de conexoes SQL apos limpeza dos pools adicionada ao teste isolado; nao representa reinicio de servidor ou processo. Homologacao pendente.
- Reconexao SQL apos limpeza dos pools: 40 testes coletivos aprovados, zero falhas (7s). Teste entre processos independentes e autenticacao permanecem pendentes.
- Recuperacao entre dois processos de teste independentes: 3/3 testes aprovados (13s), incluindo metodo auxiliar. Banco LocalDB descartavel; nao representa reinicio da API operacional.
- Auditoria integrada: verificacoes cruzadas de identidade, origem, data, historico e decisao de risco adicionadas ao teste de recuperacao; homologacao pendente. Nao autentica revisores nem autoriza compartilhamento ou negociacao.
- Auditoria integrada e recuperacao entre processos de teste: 42/42 testes coletivos aprovados, zero falhas (10s). Autenticacao dos executores e reinicio integral da aplicacao permanecem pendentes.
## Registro parcial - 08.16.05.04.16 - Auditoria integrada
- RacCollectiveMemoryAuditReader consulta origem e historico em uma unica transacao serializavel, sem mutacao.
- Teste SQL isolado cobre ambas as fontes, estado pendente, rejeicao, nova instancia, cancelamento e ausencia de ordens.
- Testes coletivos Debug: 43 aprovados, zero falhas, zero ignorados (10s).
- Leitor interno, sem integracao operacional ou autenticacao de revisores. Hash registrado nao comprova autenticidade da fonte. Teste nao comprova reinicio integral da API nem concorrencia sob carga.
## Registro parcial - 08.16.05.04.20 - Reutilizacao de consultas
- Regressao anterior: 766 aprovados, zero falhas, zero ignorados, commit 5510c65 publicado.
- ProvenanceReader e HistoryReader reutilizam consultas internas em transacao existente; AuditReader usa ambas na mesma transacao serializavel.
- Testes coletivos apos refatoracao: 43 aprovados, zero falhas, zero ignorados (10s).
- Autenticacao de executores, integracao operacional, concorrencia sob carga e reinicio integral da API permanecem pendentes. Nenhuma permissao financeira concedida.
## Registro parcial - 08.16.05.04.24 - Concorrencia da auditoria
- Regressao da refatoracao: 766 aprovados, zero falhas, zero ignorados; commit cd3be39 publicado.
- Testes coletivos com concorrencia SQL isolada: 44 aprovados, zero falhas, zero ignorados (10s).
- Oito leitores, 24 consultas e uma gravacao de rejeicao concorrente; consistencia de origem, historico e estado, sem duplicidade ou ordens Testnet.
- O teste verifica estados observados, nao garante sobreposicao de todas as operacoes nem desempenho em producao.
- Integracao operacional, autenticacao de executores e recuperacao integral da API permanecem pendentes. Nenhuma migracao operacional aplicada.


## Ampliação do cronograma — Lideranças e departamentos dinâmicos (2026-12-09)

Requisito estratégico solicitado pelo proprietário: Motor de Inteligência Organizacional RAC. Ana, Carlos e Rebeca são lideranças fundadoras, não um limite de cargos. Preservar entregas e registros anteriores; executar após as dependências de identidade, memória e autorização, antes da homologação final da organização e de qualquer operação real.

- [ ] 08.16.13 Hierarquia persistente e dinâmica, cargos e competências configuráveis, sem ciclos ou limites fixos de funções.
- [ ] 08.16.14 Detectar lacunas de liderança, sobrecarga, demanda e custo-benefício com evidências auditáveis.
- [ ] 08.16.15 Contratar virtualmente novos líderes via fábrica e executores homologados; deduplicar, autenticar, testar e ativar sob política autorizada.
- [ ] 08.16.16 Promover, rebaixar, substituir e desativar líderes com critérios de competência, qualidade, risco e custo, não apenas lucro.
- [ ] 08.16.17 Criar, fundir e desativar departamentos e equipes conforme demanda; cargos não restritos a catálogo fixo.
- [ ] 08.16.18 Delegar tarefas e permissões mínimas por escopo, com segregação de funções e revisão independente de risco.
- [ ] 08.16.19 Avaliar desempenho das lideranças, qualidade, custos, resultados ajustados ao risco e conformidade.
- [ ] 08.16.20 Reestruturar equipes, transferir agentes e sincronizar organograma, painel administrativo e escritório virtual.
- [ ] 08.16.21 Aplicar orçamento computacional, limites de capacidade, períodos de avaliação e proteção contra contratações oscilantes; aumentos de orçamento exigem autorização do proprietário.
- [ ] 08.16.22 Garantir sucessão segura, drenagem de tarefas, continuidade, memória e histórico; preservar funções essenciais de coordenação e veto independente de risco.
- [ ] 08.16.23 Homologar ciclo completo em SQL isolado e PAPER: contratação, promoção, delegação, concorrência, reinício, auditoria, reversão e regressão; aprovação antes da ativação.

Restrições: proprietário permanece autoridade máxima. Nenhum líder pode elevar privilégios próprios, alterar limites financeiros, remover travas ou autorizar ordens reais/Testnet por contratação. Sem execução arbitrária de código, contratação de pessoas ou serviços pagos. Novas competências sem executor homologado permanecem pendentes. Preservar saldo, posições, histórico e modo PAPER. Todas as novas entregas estão planejadas, não implementadas. Confirmar numeração contra a versão mais recente do repositório antes de iniciar desenvolvimento.

## Incremento 08.16.03 - regressao de capacidade conservadora
- Dois testes direcionados aprovados: menor capacidade entre relatorios divergentes e exclusao de membros desativados. Sem alteracao operacional. Etapa integral permanece pendente.

## Incremento 08.16.04 - rejeicao segura de competencias invalidas
- Propostas invalidas retornam INVALID_RECOMMENDATION sem autorizar negociacao. Testes direcionados aprovados. Autenticacao de evidencias e integracao operacional permanecem pendentes.

## Incremento 08.16.05 - evidencia distinta na revisao coletiva
- Politica rejeita reutilizacao de identificador de evidencia entre lideres, inclusive variacoes de caixa e espacos. Testes direcionados aprovados. Nao autentica evidencias nem libera compartilhamento operacional.

## Incremento 08.16.06 - regressao de validade de homologacao
- Testes direcionados verificam estados invalidos, expiracao malformada e preservacao da data registrada. Sem ativacao de agentes. Treinamento e homologacao de novos agentes permanecem pendentes.

## Incremento 08.16.07 - validacao de metricas
- Reutilizada politica RacLeadershipPerformance. Testes de limites rejeitam entregas inconsistentes, custos negativos e orcamento zero. Persistencia de evidencias, demanda e integracao operacional permanecem pendentes.

## Incremento 08.16.08 - limites de escalonamento
- Testes adicionais de capacidade maxima e demanda ja coberta por agentes pendentes. Politica consultiva existente preservada. Reserva persistente, agentes temporarios e integracao operacional permanecem pendentes.

## Incremento 08.16.09 - politica consultiva de drenagem
- Bloqueia recomendacao de desativacao com tarefas pendentes, posicoes abertas ou evidencia ausente. Protege lideres fundadores. Integracao SQL, autenticacao da evidencia, reativacao e substituicao permanecem pendentes.

## Incremento 08.16.10 - hierarquia no painel de atividade
- API administrativa de atividade inclui supervisor e ativo persistidos. Teste HTTP verifica contrato. Sincronizacao visual integral do escritorio permanece pendente.

## Incremento 08.16.11 - auditoria de provisionamento
- Reutilizados testes SQL concorrentes e matriz de competencias. Verifica evento persistido e repeticao idempotente por nova instancia sem duplicar historico. Recuperacao integral apos falhas permanece pendente.

## Incremento 08.16.12 - recuperacao isolada do cadastro
- Verifica identidades e historico por nova instancia SQL, bloqueio de alteracao do historico e regressao de recuperacao de memoria. Reinicio integral, backup/restauracao e ativacao controlada ainda requerem homologacao.

## Incremento 08.16.13 - validacao persistente no provisionamento
- Validador existente aplicado ao grafo SQL com novo membro dentro da transacao de provisionamento. Alteracoes de cargos e supervisores ainda requerem fluxo proprio.

## Incremento 08.16.14 - demanda por cadastro persistente
- Leitura de tarefas usa identidade, supervisor e estado do cadastro SQL, preservando competencias de especialistas existentes. Agentes pendentes nao recebem roteamento. Custo-beneficio e evidencia persistente ainda pendentes.

## Incremento 08.16.15 - rejeicao de proposta ausente
- Gate consultivo rejeita proposta nula sem excecao nem autorizacao. Autenticacao, persistencia de pareceres e contratacao de lideres permanecem pendentes.

## Incremento 08.16.16 - avaliacao consultiva vinculada ao cadastro
- Leitor SQL resolve identidade e protecao essencial persistida antes da avaliacao. Evidencia declarada nao autenticada; testes SQL especificos, persistencia das decisoes e integracao operacional pendentes.

## Incremento 08.16.17 - identidade de departamentos
- Limites de identidade e nome, rejeicao de caracteres de controle e fusao de identidades equivalentes. Persistencia SQL e autorizacao permanecem pendentes.

## Incremento 08.16.18 - expiracao de delegacao
- Preflight rejeita sentinela de validade ilimitada. Prazo maximo configuravel, autenticacao, persistencia e atribuicao efetiva continuam pendentes.

## Incremento 08.16.19 - identidade canonica da evidencia
- Rejeita espacos externos nos identificadores de membro e evidencia. Autenticacao, calculo de retorno ajustado ao risco e historico persistente continuam pendentes.

## Incremento 08.16.20 - proposta consultiva de transferencia
- Reutiliza validacao de hierarquia antes e depois da proposta. Persistencia, autorizacao e sincronizacao permanecem pendentes.

## Incremento 08.16.21 - regressao de limites de orcamento
- Testes de limite numerico e precedencia de aprovacao do proprietario. Reserva persistente e integracao operacional continuam pendentes.

## Incremento 08.16.22 - preflight consultivo de sucessao
- Reutiliza drenagem, protege fundadores e exige evidencias declaradas de memoria e homologacao. Autenticacao, transferencia persistente e homologacao operacional pendentes.

## Incremento 08.16.23 - regressao integrada
- Commit de codigo ed1ad5d: 124 testes direcionados aprovados, zero falhas e ignorados, incluindo cadastro SQL isolado e politicas organizacionais. Sete projetos compilados. Homologacao integral PAPER, ativacao e integracoes persistentes permanecem pendentes.

## Incremento 08.16.21 - leitura consultiva de capacidade SQL
- Contagem persistente conservadora de membros e pendentes. Custos e demanda declarados; sem reserva transacional. Teste SQL especifico do leitor pendente.
- Regressao de recuperacao anterior: 12 aprovados, 2 probes ignorados, zero falhas.

## Incremento 08.16.21 - teste SQL do leitor de capacidade
- Valida contagem persistente contra contagem declarada, limite de membros, aprovacao de orcamento e ausencia de ordens Testnet. Reserva transacional continua pendente.

## Incremento 08.16.21 - limite transacional opt-in
- Provisionamento com teto explicito de membros sob bloqueio existente; replay idempotente preservado. Caminho legado sem teto permanece. Limite declarado nao autenticado, reserva de unidades e teste concorrente especifico pendentes.

## Incremento 08.16.21 - concorrencia de capacidade
- Oito propostas distintas disputam uma vaga em SQL isolado; verifica uma inclusao e historico correspondente. Teto opt-in; reserva de unidades e autorizacao autenticada pendentes.

## Incremento 08.16.21 - recuperacao do teto de membros
- Novo contexto e nova instancia verificam contagem persistida e rejeicao de nova proposta no teto; corrige xUnit2031. Nao equivale a reinicio integral nem reserva de unidades.

## Incremento 08.16.21 - estrutura SQL de reservas computacionais
- Entidade por membro, unidades positivas e FK restritiva; migracao gerada e regressao SQL isolada. Escrita transacional, autorizacao, liberacao e integracao operacional pendentes.

## Incremento 08.16.21 - integridade das reservas
- Reversao da migracao recusa tabela com reservas; teste SQL isolado verifica persistencia, unidades positivas e FK. Teste especifico de reversao e servico transacional pendentes.

## Incremento 08.16.21 - servico interno de reserva
- Reserva por agente pendente sob bloqueio SQL compartilhado, teto declarado e soma conservadora sem overflow; replay idempotente. Nao contabiliza consumo externo, teto nao autenticado, provisionamento atomico e liberacao pendentes.

## Incremento 08.16.21 - concorrencia de unidades
- Oito reservas disputam uma unidade restante em SQL isolado; verifica soma persistida. Cadastro e reserva ainda separados, teto declarado e sem autorizacao autenticada.

## Incremento 08.16.21 - provisionamento atomico opt-in
- Cadastro, historico e reserva na mesma transacao; rejeicao sem cadastro parcial e replay consistente. Caminhos legados, teto declarado, autorizacao e liberacao pendentes.

## Incremento 08.16.21 - concorrencia atomica
- Oito provisionamentos disputam uma unidade; verifica cadastro, historico e reserva sem registros parciais. Teto declarado e integracao operacional pendentes.

## Incremento 08.16.21 - recuperacao e replay de reservas
- Novo contexto e servico preservam teto, rejeitam replay divergente e cadastro legado sem reserva. Reinicio de processo completo e autorizacao persistente pendentes.

## Incremento 08.16.21 - leitura de reservas persistidas
- Total de unidades reservadas em decimal, sem overflow de bigint na soma; leitura consultiva, nao inclui consumo externo nem autoriza aumento.

## Incremento 08.16.21 - piso persistido da capacidade consultiva
- Leitura serializavel de membros e reservas; usa maior valor entre consumo declarado e reservas persistidas, sem dupla contagem presumida. Nao substitui medicao externa nem autorizacao do proprietario.

## Incremento 08.16.21 - validacao do consumo declarado
- Rejeita consumo negativo antes de combinar com reservas persistidas, evitando mascarar evidencia invalida.

## Incremento 08.16.21 - reversao protegida
- Teste isolado tenta reverter migracao com reservas e verifica preservacao do total apos rejeicao.

## Incremento 08.16.21 - estrutura de teto persistido
- Tabela singleton com unidades nao negativas, sem valor inicial nem autorizacao implicita. Servico de aprovacao autenticada, auditoria e enforcement pendentes.

## Incremento 08.16.21 - integridade do teto persistido
- SQL isolado verifica ausencia de autorizacao inicial, chave singleton, rejeicao de unidades negativas e persistencia de zero. Aprovacao autenticada ainda pendente.

## Ciclo consolidado 08.16.21
- Provisionamento opt-in com teto persistido e rejeicao de ausencia de configuracao; bloqueio compartilhado na leitura de capacidade; testes de zero, ausencia, replay e esgotamento. Caminhos legados, aprovacao autenticada, auditoria, medicao externa e homologacao continuam pendentes.

## Ciclo consolidado 08.16.21 - servico de teto
- Leitura e alteracao interna transacional com compare-and-set, bloqueio comum e protecao das reservas existentes; testes de concorrencia, replay e reducao invalida. Sem endpoint operacional; autenticacao do proprietario e auditoria append-only ainda pendentes.

## Ciclo consolidado 08.16.21 - auditoria de teto
- Historico transacional com identidade declarada, valores anterior e novo, trigger append-only e testes SQL. Autenticacao do proprietario no endpoint e integracao operacional ainda pendentes.

## Ciclo consolidado 08.16.21 - autorizacao HTTP
- Endpoints de consulta e alteracao de teto computacional exclusivos da politica RacWalletOwner, identidade derivada da sessao autenticada, auditoria SQL e testes HTTP isolados. Integracao operacional, medicao externa e homologacao integral pendentes.

## Ciclo consolidado 08.16.21 - avaliacao com teto persistido
- Leitor consultivo opt-in exige teto persistido e aplica menor limite entre configuracao e aprovacao; testes de ausencia e excesso. Integracao do fluxo de contratacao, evidencia temporal persistida e homologacao operacional pendentes.

## Ciclo consolidado 08.16.21 - pre-revisao de contratacao
- Caminho consultivo opt-in limita propostas pela avaliacao de capacidade e teto persistido; testes de teto ausente e insuficiente. Leituras em transacoes distintas nao autorizam cadastro; evidencia temporal persistida e integracao operacional pendentes.

## Ciclo consolidado 08.16.21 - intervalo persistido
- Avaliacao com teto persistido recupera ultima proposta de provisionamento do historico SQL e impede omissao do intervalo pelo solicitante. Teste com novo contexto. Avaliacoes consecutivas persistidas e imposicao transacional no cadastro ainda pendentes.

## Ciclo consolidado 08.16.21 - registro de avaliacoes
- Registro SQL de observacoes de demanda derivadas do cadastro, identificador unico, intervalo minimo e exclusao mutua. Testes isolados de repeticao e recuperacao. Politica de intervalo declarada pelo chamador; consumo de sequencia e integracao operacional pendentes.

## Ciclo consolidado 08.16.21 - sequencia persistida
- Leitura estrita substitui contagem declarada por observacoes SQL recentes, consecutivas, espacadas e posteriores ao ultimo provisionamento. Janela conservadora de duas vezes o intervalo e limite de 1000 observacoes. Demanda por papel e configuracao persistida do intervalo ainda pendentes.

## Ciclo consolidado 08.16.21 - limites temporais conservadores
- Piso tecnico de um minuto e duas observacoes na leitura estrita; janela maxima de 30 dias e 1000 observacoes. Registro rejeita repeticao imediata mesmo com intervalo declarado menor. Configuracao persistida pelo proprietario permanece pendente.

## Ciclo consolidado 08.16.21 - esquema de politica temporal
- Politica SQL singleton com limites de intervalo e sequencia, identidade do proprietario e data. Sem configuracao inicial automatica. Servico autorizado, auditoria e consumo da politica ainda pendentes.

## Ciclo consolidado 08.16.21 - servico de politica temporal
- Servico interno transacional com bloqueio compartilhado de provisionamento, controle otimista, validacao, idempotencia e recuperacao. Autenticacao do proprietario no endpoint, historico imutavel e consumo da politica pendentes.

## Ciclo consolidado 08.16.21 - auditoria de politica temporal
- Historico SQL append-only de alteracoes, identidade e valores anteriores/novos na mesma transacao. Teste de exclusao rejeitada. Endpoint autenticado e consumo operacional pendentes.

## Ciclo consolidado 08.16.21 - API de politica temporal autenticada
- Endpoints GET/POST `/api/admin/organization/evaluation-policy` com sessao RAC `RacWalletOwner`; GET e POST respondem com `tradingAuthorized=false`.
- POST exige CSRF, limites de 60 a 2592000 segundos e 2 a 1000 lacunas, identidade de proprietario derivada da sessao, versao `ExpectedRecordedUtc` para compare-and-set, trilha de alteracoes SQL append-only e sem mutacao quando os valores nao mudam.
- Proxy RAC.Web atualizado na allowlist exata; nao habilita criacao de agentes, ordens financeiras ou mudancas automaticas de limites.
- Teste HTTP/SQL com LocalDB descartavel verifica 401 anonimo, 403 para operador e revisor, CSRF, validacao de parametros, criacao, idempotencia, conflito por versao antiga, auditoria e ausencia de ordens.
- Permanecem pendentes consumo da politica temporal pelo leitor estrito e fluxo de contratacao, homologacao funcional integrada e qualquer implantacao operacional.

## Incremento 08.16.21 - consumo da politica temporal persistida pelo leitor estrito

- O leitor opt-in de capacidade com orçamento persistido passa a exigir a politica de avaliacao temporal configurada pelo proprietario; se ausente, retorna EVALUATION_POLICY_NOT_CONFIGURED sem candidatos, alteracoes de membros ou autorizacao financeira.
- O intervalo e o numero de observacoes persistidos formam pisos obrigatorios; entradas do chamador so podem endurecer o criterio. O bloqueio e conservador, e preserva os demais gates de capacidade e o cooldown por ultimo provisionamento.
- Teste SQL LocalDB descartavel verifica ausencia de orçamento, ausencia da politica, bloqueio sem autorizacao, recuperacao de configuracao e regressao de capacidade. Regressao direcionada de 40 testes aprovada, zero falhas.
- Permanecem pendentes autenticacao operacional de consumidores, revisao independente, evidencia de demanda por papel, garantia atomica no provisionamento de producao e homologacao. Nenhuma operacao REAL ou TESTNET.

## Incremento 08.16.21 - pre-revisao de contratacao bloqueada por politica temporal

- O leitor de contratacao opt-in interrompe o fluxo quando a capacidade estrita retorna zero candidatos ou o orcamento de propostas e zero, sem criar propostas, membros, reservas ou ordens. Propostas permitidas sao recalculadas a partir de lacunas sob bloqueio de leitura, sem equivaler a aprovacao de registro.
- Teste isolado SQL confirma que ausencia da politica temporal persistida impede recomendacoes, mesmo com orcamento configurado e capacidade declarada. Regressao direcionada: 41 testes aprovados, zero falhas.
- Revisao de capacidade, aprovacao humana autenticada, revalidacao atomica na persistencia de provisionamento e homologacao operacional continuam pendentes. Nenhuma transacao financeira.

## Incremento 08.16.21 - revalidacao transacional opt-in de propostas

- Criado `RegisterWithinPersistedPolicyAsync` no servico de provisionamento: caminho isolado explicito sob transacao serializavel e bloqueio exclusivo compartilhado com os leitores, sem modificar os metodos legados.
- Antes de persistir, exige teto computacional e politica temporal do proprietario presentes no SQL, vagas, supervisao, demanda sustentada com observacoes persistidas recentes, lacuna atual da funcao/carteira e disponibilidade de unidades.
- Cadastro pendente de homologacao, evento de ciclo de vida e reserva de computacao sao escritos na mesma transacao; tentativas concorrentes revalidam os limites e nenhuma ordem REAL/TESTNET e autorizada.
- LocalDB descartavel confirma negativa sem teto, politica ou demanda e uma unica inclusao dentre seis concorrentes. Regressao direcionada `RacOrganization`: 93 testes aprovados, zero falhas; verificacao do progresso mestre consistente.
- O metodo nao e exposto na API, nao autentica aprovacao humana e nao deve ser usado operacionalmente. Faltam vinculacao de aprovacao do proprietario, pareceres independentes, revisao de permissao, homologacao e integracao ao fluxo normal.

## Incremento 08.16.21 - preflight de autorizacoes humanas declaradas

- Criado `RacOrganizationHumanApprovalPreflight` na camada Application para exigir, de forma consultiva, declaracao de proprietario vinculada ao ID da proposta e pareceres tecnico e de risco independentes.
- Rejeita declaracoes vazias, identidades ausentes, propostas divergentes, pareceres negativos e reuso de referencias de evidencia entre proprietario e revisores.
- Mesmo com todas as declaracoes consistentes, o resultado e `UNVERIFIED_DECLARATIONS_REVIEW_REQUIRED`, com `RegistrationAuthorized=false` e `TradingAuthorized=false`. Nenhuma declaracao se transforma em aprovacao autenticada.
- Nove testes de preflight e revisao direcionados e 96 testes organizacionais de regressao aprovados, sem falhas; progresso mestre conferido. Sem alteracao de schema, API, banco operacional ou executor.
- Faltam verificacao de identidade e custodia das evidencias, registro SQL de autorizacoes independentes, integracao com preflight transacional, homologacao humana e rollout. O cadastro protegido isolado nao foi automaticamente habilitado.

## Incremento 08.16.21 - trilha persistente de declaracoes humanas

- Adicionada entidade `RacOrganizationHumanApprovalRecord`, migracao EF `OrganizationHumanApprovalDeclarations` e `RacOrganizationHumanApprovalStore` para registrar declaracoes ligadas a proposta virtual (SHA-256 canonico), conta RAC autenticada, papel declarado, evidencia e horario.
- O registro verifica sessao autenticada, ID GUID, usuario habilitado no banco, nome e papel atuais, restricao de papel OWNER/RESEARCH/RISK, referencias de evidencia distintas e imutabilidade de identidade e conteudo da proposta.
- Integridade append-only via regras no EF, gatilho SQL para UPDATE/DELETE e rollback de migracao negado se existirem registros; índices impedem repeticao por proposta, papel e conta.
- Apenas `DECLARED_UNVERIFIED` pode ser persistido. Recibos retornam `RegistrationAuthorized=false` e `TradingAuthorized=false`. Nenhum endpoint foi adicionado e nenhuma ordem ou agente foi ativado.
- Teste LocalDB descartavel cobre tres contas distintas, declaracoes auditaveis, negacao de ator sem sessao/papel, tentativas duplicadas e bloqueio de UPDATE/DELETE. Regressao organizacional: 97 testes aprovados, nenhuma falha; progresso mestre consistente.
- Pendente: vinculo transacional a aprovacao humana verificada e ao provisionamento, identidade e custodia das evidencias externas, autenticacao de papeis de pesquisador independentes, homologacao e liberacao operacional.
