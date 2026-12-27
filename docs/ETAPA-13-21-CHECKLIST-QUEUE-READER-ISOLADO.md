# 13.21 - Leitor SQL de diagnostico da fila local (evidencia isolada)

Base Git 2722bbccc20a6eb35ac63fd37790bac050662f13. Incremento do plano ETAPA-13-21-CHECKLIST-QUEUE-DIAGNOSTIC-PLANO.md, escopo GLOBAL_ACTIVE_METADATA. O contrato antes sem implementacao agora possui um reader concreto, ainda sem registro operacional.

## Implementacao e revisao

- Identidade RacSession unica autenticada; claims de owner, sessao, cargo Administrator, nome e versao da senha unicos/canonicos. Revalida a vinculacao, habilitacao, cargo, nome, expiracao e fingerprint da senha com comparacao de tempo fixo; sem retorno/log de identidade, senha ou hash.
- Contexto SQL Server fresco, AsNoTracking, transacao Serializable; duas consultas de vinculacao da sessao no mesmo contexto antes/depois da observacao, gate e cancelamento rechecados, orcamento total de leitura de 10s, relogio UTC nao regressivo. Nenhuma captura de snapshot quando a sessao/gate falha.
- Um SELECT limitado a 101 linhas do conjunto ativo (capacidade 100), projetando exclusivamente Status, UpdatedUtc e LeaseUntilUtc; contagens pending, running, expiredRunning (subconjunto), observacao UTC. Nao carrega identificadores, hashes de fila, tentativas, versoes, historico ou lease IDs. Excesso, data futura/inconsistente, schema ausente, erro ou cancelamento falham fechados, nunca como contagem vazia ficticia.
- Nenhuma SaveChanges, claim, recover, dispatch, inferencia, rede externa, alteracao de modelo, migration, grants, config, DI, ativacao ou autorizacao financeira. A rota permanece default-off e sem reader registrado no runtime. A interface e os controles HTTP existentes permanecem inalterados.

## Evidencia TDD

- RED: restore exclusivamente cache local, oito projetos; compilacao Release m:1, sem rede, 36,44s: exatamente 1 CS0246 por leitor inexistente (linha 95), 0 avisos, exit 1. Sem SQL.
- GREEN: primeira tentativa adiada antes de qualquer build/SQL por atividade concorrente na terceira amostra. Repeticao autorizada apos 25s naturais: CPU 13/13/4%, memoria livre 9651280/9628164/9625012 KiB, zero ACTION nas tres amostras, seis workers estaveis/ociosos; disco livre 157 GiB. Build Release cache-only/no-restore, m:1, 33,21s, 0 erros e cinco avisos preexistentes em outros testes.
- GREEN: 26/26 testes aprovados, 0 falhas/ignorados, exit 0, 23,8476s de processo de teste: 4 novos fatos de reader, 15 casos HTTP sinteticos existentes e 7 regressivos do writer SQL. Execucao serial entre colecoes. HTTP em Kestrel loopback com tickets ficticios e reader fake; nao confundir com reader ativo/configurado.
- Fixture LocalDB descartavel de GUID exclusivamente no prefixo RAC_LOCAL_QUEUE_DIAG_TEST_; guard de servidor e catalogo exatos, pooling desligado, reserva inexistente e DB_NAME antes de seed e descarte. Writer usa seu prefixo GUID RAC_LOCAL_CHECKLIST_TEST_. Verificacao pos-teste: contagem de catalogos dos dois prefixos = 0. Nenhum acesso a RAC/RAC_Isolated operacional.
- Evidencias do reader: identidade malformada, cancelamento e gate negados antes da criacao de contexto; agregado 98 pendentes + 2 running (1 expirado exatamente no limite); SQL capturado confirma TOP e somente colunas autorizadas, duas consultas da sessao, nenhuma escrita e rowversion preservado; 101 ativos e timestamp futuro recusados; sessao cruzada, senha/cargo/nome/habilitacao/expiracao/revogacao individualmente recusados; retirada de gate durante SELECT, clock regressivo e expiracao durante SELECT nao publicam; tentativa concorrente de DELETE da sessao (somente fixture) por segunda conexao confirmada bloqueada pelo lock serializavel (SQL 1222 com LOCK_TIMEOUT 500ms, sem aceitar timeout indistinto); schema anterior sem tabela indisponivel, nao zero ficticio.

## Limites e pendencias

Validacao tecnica local isolada do reader, nao homologacao de 13.21. A composicao endpoint+reader real em processo operacional nao foi ativada ou medida. ACL/schema/identidade SQL dedicada, grants minimos, backup/restore, custodia, adotacao operacional, worker e homologacao independente continuam pendentes. Nenhuma evidencia de disponibilidade sustentada, de execucao, de consumo da fila ou de operacao financeira; nenhum checklist integral marcado por este incremento.
