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
