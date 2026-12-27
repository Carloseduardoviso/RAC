# Etapa 15.03/05 — manifesto literal de artefatos de migration por commit

Incremento local e consultivo de metadados de esquema versionado, sem obter
conteudo de migrations, sem executar SQL/EF/Graphify e sem acesso a banco ou
rede. Nao substitui o catalogo de migrations efetivamente descobertas pelo
EF nem o banco de dados como fonte de verdade.

- CLI: inventario-migrations --commit <sha40>. Seletor SHA-1 completo e
  minusculo; nenhum ref, branch, caminho ou parametro de banco. Reutiliza
  leitor Git pinado, somente local, com protocolos desabilitados, ambiente
  restrito, prazo 20 s e limites de saida. Leitura da arvore (metadados)
  limitada a 2 MiB/4096 entradas; somente paths fixos de migrations EF sao
  projetados. Nenhum blob de migration ou snapshot lido.
- Schema literal RAC_LITERAL_MIGRATION_MANIFEST_V1: commit, object ID do
  snapshot, ate 512 IDs canonicos e hashes Git dos respectivos arquivos
  .cs/.Designer.cs. SHA-256 canonico da projecao, ordenacao ordinal; a
  alteracao apenas no checkout nao muda o resultado. O hash Git identifica
  o objeto referenciado pela arvore, nao verifica a disponibilidade/bytes
  do blob ou a autenticidade da origem. O legado 20261122170000_SpotActivityLedger
  e a unica excecao explicita de migration sem designer, historicamente
  declarada no proprio .cs (inspecao manual do atributo no commit base);
  outros faltantes, designers sem par, timestamps invalidos, modos nao
  regulares, aliases de caixa, subdiretorios e nomes desconhecidos falham
  fechados, sem devolver nomes arbitrarios ou metadados parciais.
- ManifestComplete corresponde somente a convencao literal validada.
  EfDiscoveryVerified, DatabaseSchemaVerified, SourceContentsVerified,
  ExecutionAuthorized, DeploymentAuthorized e TradingAuthorized false.
  Resultado incompleto exit 2 sem IDs/hashes, entrada invalida exit 1.
- O indice nao executa hooks, MSBuild, parser de C#/SQL ou migrations; nao
  permite inferir DDL, avaliar compatibilidade ou ordenar aplicacao em banco.

## Evidencia

- RED PID 14752: restore cache-only exit 0; CS0246 esperado pela ausencia
  de MasterMigrationManifest, dotnet exit 1; quatro testes novos.
- GREEN PID 29932: 57/57 aprovados, 0 falhas/ignorados, exit 0; inclui
  fixture de blobs sinteticamente grandes com sentinelas, checkout sujo,
  alteracao de blob/commit, falta de par e snapshot, arquivo estranho,
  data impossivel, symlink Git e gramaticas invalidas, mais regressoes de
  grafo/arquitetura/inventario/revisao de dependencias. Restore local
  exit 0, guard CPU 62/63%, RAM 6,85 GiB, HEAVY 1; cinco avisos anteriores
  fora de escopo.
- CLI compilada PID 33948: commit real f725965b64a62fa7e9962b0e7a28253a182932c9,
  61 migrations, 60 designers, 1 legado, snapshot Git
  c5c09224429125e4ad3bd93acc48f6857bfc567e, SHA-256
  9F42BC2045840DBD7F1DDD70E231B24BBC0989ED5A3B94725F37C9CBE0220637.
  Exit 0, replay byte a byte identico, seis flags false.
- Validacao isolada; sem suite integral nesta worktree. Integracao na main
  e regressao consolidada ficam a cargo da coordenacao de desenvolvimento.

Continuam pendentes mapeamento semantico de API/DDL e codigo, fontes
autenticadas, Graphify isolado, continuidade e homologacao da etapa 15.


## Incremento 15.03/05/21 - comparacao de artefatos versionados (2026-12-27)

Base eb882a334fa2f42ce853c11a2259eef5d157110f. Inventario existente projetava um commit por consulta; faltava comparar mudancas de migration/designer/snapshot sem ler conteudo. O comparador novo reutiliza a mesma projecao literal, nao duplica a gramática de arquivos, o formato de manifestos ou sua leitura Git.

CLI: comparar-migrations --base <sha40> --alvo <sha40>. Ambos os seletores SHA-1 completos minusculos validados antes de descobrir a raiz. Reusa MasterPinnedGitMetadata e CancellationToken unicos, prazo global 20s, teto agregado 32 MiB de saida Git e limites anteriores de arvore 2 MiB/4096 entradas e 512 migrations; mesma SHA reusa o primeiro manifesto. Somente metadados das arvores, sem opcoes de path/ref, checkout, blobs, EF, SQL, MSBuild, rede ou Graphify. Mantem o contrato previo do inventario unitario.

Comparacao deterministica por ID exato ordinal: adicionadas/removidas (object IDs literais), modificadas (hash anterior/novo de migration e designer, indicadores separados), snapshot anterior/novo e indicador de mudanca. Rename de ID nao implica equivalencia semantica: adicao/remocao literal. Mudanca apenas do commit/digest do manifesto nao e mudanca de artefato; snapshot-only e mudanca. A excecao historica de designer opcional permanece visivel. Qualquer manifesto incompleto/indisponivel resulta INCOMPLETE_MIGRATION_COMPARISON exit2 com listas vazias, hashes/indicador de snapshot nulos, sem resultados parciais; gramatica invalida exit1. CHANGED_LITERAL_MIGRATIONS e UNCHANGED_LITERAL_MIGRATIONS exit0. Oito flags (ancestralidade, discovery EF, schema, conteudo, compatibilidade, execucao, deploy e trading) sempre falsas. Nao prova existencia dos bytes dos blobs, semantica DDL, ordem/ancestralidade, compatibilidade, rollback, aplicacao de migrations, schema operacional ou autorizacao.

### Evidencias verificadas

- RED: primeira guarda interrompeu antes do restore porque worker nao estava ocioso; nao houve encerramento de processos. Repeticao autorizada apos repouso natural 25s: tres amostras RAM ~8,95-9,03 GiB, CPU11/2/11, acao concorrente 0, seis compiladores ociosos comprovados. Restore cache-only exit0; Release m1 /nr:false UseSharedCompilation=false falhou como esperado CS0246 (MasterMigrationCompare ausente nos helpers previamente criados), exit1. Log stage15-migration-compare-red-20261227.log.
- GREEN: Release exit0, 64/64 testes aprovados, zero falhas/ignorados, VSTest 41,76s. Seis novos cobrindo adicao/remocao, edicoes diferenciadas de migration/designer, inversao, snapshot-only, designer legado, replay/checkout sujo, incompletude/commit inexistente, gramatica e flags; 58 regressoes de MasterProjectGraph, inventario de dependencias declaradas e arquitetura. Cinco avisos CS8620/xUnit2031 preexistentes em quatro arquivos de teste nao alterados; nenhum novo/erro. Guarda de tres amostras RAM ~9,32-9,34 GiB, CPU15/4/12, acao 0 e seis ociosos comprovados. Log stage15-migration-compare-green-20261227.log.
- Smoke CLI compilado em metadados Git locais (worktree, sem dados de banco): 886fe4693fdd033e4c4a288d4c71facb8e8fc49b -> eb882a334fa2f42ce853c11a2259eef5d157110f, exit0, UNCHANGED_LITERAL_MIGRATIONS, 0 adicionadas/removidas/modificadas, snapshot false. 15e6157f963a5de269cd55cd289aa40de89e1693 -> 70dc71188cf2eab98121b18f17f27f69947ab5e3, exit0, CHANGED_LITERAL_MIGRATIONS, 1 adicao, 0 remocoes/modificacoes, snapshot true. eb882a3 -> SHA inexistente de zeros, exit2 INCOMPLETE_MIGRATION_COMPARISON, 0/0/0, ambos digests, blobs e indicador snapshot nulos. Oito flags false nos tres. Guarda CPU0/7/7, RAM ~9,20-9,22 GiB, acao 0 e seis ociosos comprovados.
- Revisao: apenas CLI/metadados e fixtures de Git sinteticos, sem leitura/execucao de conteudo de migration, SQL, Graphify, fontes autenticadas/privadas, rede, mudanca de noexec, configuracao, agente, operacao financeira, deploy ou push. Incremento funcional e testado, nao homologacao. Permanecem mapeamento de codigo/API e proveniencia real, Graphify, atualizacao automatica/eventos, custodia, validacao independente e homologacao integral 15.
