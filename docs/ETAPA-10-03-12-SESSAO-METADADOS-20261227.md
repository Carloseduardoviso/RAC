# Etapa 10.03/10.12 — Metadados de corretoras e sessão do proprietário

Base auditada: e933f1dfa1aa6beabdaa0754167b6ddb18b39e74. Desenvolvimento isolado, 27/12/2026.
Correção P1: a sessão protegida era validada no pipeline HTTP mas as consultas/escritas
assíncronas de metadados não vinculavam a operação à mesma sessão persistida.
Revogação, substituição, mudança de papel e expiração posteriores à autenticação
permitiam publicação de dados ou confirmação de alterações e auditoria.

- Seis endpoints existentes (lista, provedores, conta exata, diagnóstico de cache,
  cadastro e alteração) reutilizam prova canônica do proprietário e versão de senha.
  A sessão exata, identidade, papel, usuário habilitado e expiração são conferidos
  na mesma transação serializável da operação; não aceitar substituição da sessão.
- Escritas mantêm lock por proprietário e rowversion, revalidam antes da decisão
  e imediatamente antes do commit. Expiração durante INSERT/UPDATE reverte o
  registro e o evento do gatilho. No-op também revalida; escopo ausente/cruzado
  mantém resposta 404 não reveladora. A resposta utiliza apenas o recibo da
  própria transação. Negativa de sessão = 403 sem corpo e no-store.
- Diagnóstico lê a conta e o cache público limitado dentro da mesma transação,
  sem executar adaptadores. Saúde do coletor continua metadado assíncrono,
  não prova de conectividade. Contrato dos chamadores internos preservado.
- Nenhuma rota, capacidade, esquema, credencial, saldo, operação financeira,
  migração operacional, rede de corretora, TESTNET/REAL ou implantação adicionada.

## Evidência executável

RED: 11/11 falhas esperadas em HTTP loopback + LocalDB descartável (GUID),
sem operações reais. Sessão revogada ou substituída, papel rebaixado, senha
trocada, usuário desabilitado, expiração durante SELECT/INSERT/UPDATE e no-op.
Respostas indevidas 200/201: INSERT chegou a duas contas e três eventos,
UPDATE chegou a três eventos ou mudou a conta; leituras indevidas preservavam
dados mas revelavam resposta. Release compilado com cinco avisos preexistentes.
Guard CPU31/8/14%, memória livre 10991220/10934796/10938492 KiB, ACTION0,
seis candidatos ociosos estáveis. Oito projetos restaurados exclusivamente
do cache local. VSTest 1,3062 min, exit1, prefixo RAC_BROKER_SESSION_FENCE_
antes/depois 0.

GREEN Release: 47/47 testes aprovados (11 novos + 36 regressões existentes),
zero falhas/ignorados, VSTest 1,3322 min, exit0. Asserções confirmam 403
sem corpo/no-store, conta original/rowversion/eventos inalterados e zero
ordens ou chamadas a provedor. Inclui API e Web loopback existentes
(cadastramento/escopo/CSRF/versão, diagnóstico), persistência SQL,
política de cadastro, registro/cache públicos e cofre sintético DPAPI.
Guard inicialmente ACTION_PRESENT (nenhum ensaio iniciado), única espera
natural de 25 s e nova amostragem CPU4/22/27%, RAM
10816144/10826436/10803208 KiB, ACTION0, seis candidatos ociosos.
Execução cache-only, no-restore, m:1, node reuse/shared compilation desativados.
Três prefixos GUID de LocalDB (RAC_BROKER_SESSION_FENCE_, RAC_BROKER_METADATA_HTTP_,
RAC_BROKER_METADATA_TEST_) limpos antes e depois = 0.

Este resultado comprova o incremento de segurança em ambiente sintético, não
o encerramento integral de 10.03/10.12 ou da etapa 10. Permanecem pendentes
as integrações privadas, demais adaptadores, credenciais operacionais,
streaming, reconciliação, revisão de risco e homologação externa.
Suite global não executada neste incremento.
