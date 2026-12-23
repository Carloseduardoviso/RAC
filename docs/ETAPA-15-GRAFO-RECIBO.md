# Etapa 15.19/20 - recibo mínimo da origem departamental e comparação

Base 37e46ca. Os 30 requisitos da etapa continuam pendentes de aceite integral.
O grafo SQL owner-only e sua Web consultiva já estão integrados; o presente
incremento não é um grafo persistente completo, histórico de membros ou memória.

## Contrato e escopo

- API GET e POST literal `/api/admin/brain/department-graph-receipt?departmentId=<canon>&limit=<1..500>`.
  POST explicitamente solicitado, sem corpo, com CSRF existente e autorização
  RacWalletOwner. GET consulta apenas. Nenhuma atualização automática, worker,
  trigger de captura, agente, execução ou ampliação de permissões.
- Reusar a leitura canônica do registro SQL do Brain, materializando IDs de
  membros somente em memória durante digest, na mesma transação Serializable
  que verifica sessão/role atual, escopo ativo, limite e recibo. Não persistir
  IDs de membros, nomes, roles, conteúdo livre, credenciais, owner/session.
- Uma linha por departamento (PK/FK), somente DepartmentId, OriginSha256,
  MemberCount, ObservedUtc. Digest canônico da mesma origem do grafo atual,
  nunca digest do snapshot temporário de um minuto. Um recibo corrente
  substitui o anterior quando a origem muda; nenhum histórico de membros.
  Repetição idêntica não escreve nem altera timestamp. Teto global 500 linhas,
  cap de membros 500, sem descarte/purge automático. Retenção de apenas um
  recibo corrente por departamento; não é política integral de retenção temporal.
- Capture em transação Serializable e lock de aplicação para cap/idempotência,
  revalidando owner/session antes do commit; se lock indisponível, schema
  ausente, escopo ativo não comprovado, cancelamento ou excesso, falhar fechado.
- GET compara origem atual com recibo existente, sem gravar: NO_RECEIPT, MATCH,
  CHANGED. DTO scope, status, current e receipt (digest/count/UTC), receiptChanged
  (false no GET ou replay), authorizationVerified, originContentVerified,
  executionAuthorized e tradingAuthorized sempre false. Digest não significa
  assinatura de origem, verdade independente ou autorização.
- Migration aditiva código-only; fixture LocalDB descartável GUID. Sem aplicar
  migration em ambiente operacional, sem dados reais, deploy ou push. A API
  nova não recebe proxy Web operacional neste incremento.
- TDD 6 testes HTTP: mudança real da atribuição fixture, replay, ausência
  persistente/GET puro, igualdade de digest com grafo atual, CSRF/auth/alias/
  limite/scope, concorrência, schema antigo/falha SQL, sessão revogada, cap
  global e ausência de campos de conteúdo/IDs no schema.

## 15.02/03 - descoberta separada, nenhuma execução externa

O repositório cita Graphify sem adaptador ou artefato pinado. Sondagem somente
metadados local: `Get-Command graphify` retornou Application graphify.exe no
bin do UV; `uv tool list` retornou graphifyy v0.9.67 com graphify e
graphify-mcp; UV 0.12.18. Python global é alias sem runtime disponível,
launcher py ausente; isso não prova qual runtime o ambiente UV usa.
Graphify não foi executado, atualizado, instalado ou registrado como skill/hook.

O projeto candidato que corresponde ao pedido (a confirmar, pois o requisito não
fixa URL) é Graphify-Labs/graphify. Metadados oficiais consultados:

- Instalado declarado 0.9.67, publicação de 23/09/2026, commit
  4c735618f3d56fd622c2049771584621c31ba9ff; wheel oficial
  graphifyy-0.9.67-py3-none-any.whl SHA-256
  99012b1ad247b1fbe3585e6c85aaa6fc64ef90e54e15e2b8fedea13458942b23.
  PyPI publica atestação de origem GitHub Actions; não comparada ao bin local.
  https://pypi.org/project/graphifyy/0.9.67/#files
- Tag 0.9.67 declara Apache-2.0, Python >=3.10 e grammars C#/JS/PowerShell.
  https://github.com/Graphify-Labs/graphify/blob/v0.9.67/pyproject.toml
- README tag 0.9.67 documenta extração de AST code-only sem LLM, separação
  EXTRACTED/INFERRED, mas etapa semântica seleciona provedores com base em
  credenciais e consultas podem produzir logs. Não há evidência documental
  encontrada de GRAPHIFY_BACKEND=none nesse tag; não presumir suporte.
  https://github.com/Graphify-Labs/graphify/blob/v0.9.67/README.md
- Candidato mais recente observado: 0.9.132 de 20/12/2026, commit
  2229fd5871a460d383406b889fe3ba1f7108a418; wheel SHA-256
  118465ee4112d4565f29d615279d7f500b53bf1b0a8f3fcea2d8dd9680bf6a18;
  PyPI apresenta atestação GitHub Actions. Não instalado/baixado.
  https://pypi.org/project/graphifyy/0.9.132/#files
- Apache-2.0, Python >=3.11.5 <3.15, grammars C#/JS/PowerShell; README do tag
  0.9.132 documenta opção backend none para desligar LLM.
  https://github.com/Graphify-Labs/graphify/blob/v0.9.132/pyproject.toml
  https://github.com/Graphify-Labs/graphify/blob/v0.9.132/README.md

Gate futuro: autorização explícita para ensaio local e confirmação de versão,
verificar origem do executável/venv e dependências via manifestos/hashes,
avaliação de vulnerabilidades/licenças/compatibilidade; sandbox sem credenciais
ou saída de rede, corpus sintético com allowlist e sentinelas para arquivos
proibidos, nenhum diretório real, nenhuma execução de skill/hook/MCP/watch,
nenhuma exportação externa. Somente após prova isolada, considerar extração
estrutural por commit de cópia mínima autorizada. Sem indexar segredos, dados
privados ou documentação livre. Atestação de publicação não equivale a auditoria
de segurança; documentação de modo offline não prova isolamento efetivo.
15.02/03 permanecem parciais e sem homologação.

## Resultado efetivo

- RED: restore offline 0, build Release aprovado, seis testes HTTP falharam com NotFound correspondente à rota ausente, DOTNET_EXIT=1, 33,9721 s. Log stage15-brain-receipt-red-20261222.log.
- GREEN: seis testes HTTP aprovados, zero falhas/ignorados, DOTNET_EXIT=0, 40,2716 s. Log stage15-brain-receipt-green-20261222.log.
- Regressão final: 42 testes .NET aprovados, zero falhas/ignorados, DOTNET_EXIT=0, 1,8035 min, Release -m:2, xUnit serial. Inclui sete testes da rota/receipt, grafo/reader, organização, University, autenticação, migrations instrument archive/outbox. Log stage15-brain-receipt-regression-20261222.log.
- Migration 20261223030000_BrainDepartmentGraphReceipt: código aditivo e snapshot coerente; script sem GRANT/ALTER ROLE/drop no Up, quatro colunas, PK/FK restritivo, checks de count 0..500, hash canônico maiúsculo e UTC. Fixture recusou SQL inválido (547); rollback vazio preservou o registro departamental e rollback com receipt não vazio recusado (51042). Nenhum comando de migration operacional. Consulta filtrada em LocalDB master provou zero bancos descartáveis RAC_BRAIN_RECEIPT_TEST restantes.
- Concorrência: duas capturas simultâneas da mesma origem retornaram uma única linha, mesmo recibo e apenas uma mutação registrada no DTO; subsequentemente, operação idempotente preservou horário e digest. Mudança de membro em fixture alterou digest na comparação GET, sem gravar; POST explícito substituiu apenas a última observação. Cap global 500 recusou novo escopo sem apagar recibos, e atualização de escopo existente no cap manteve 500 linhas. O digest pode correlacionar observações e não torna os metadados anônimos.
- Revisão: mesma fonte SQL e digest do grafo existente, Serializable mantém escopo/source durante leitura/captura, revalidação persistida de owner/session antes do commit, app lock com retorno negativo fail closed. GET no tracking, nenhum write; POST exige CSRF; sem corpo e sem IDs de identidade enviados pelo cliente. DTO explícito e no-store nos endpoints selecionados, falhas SQL/schema genéricas, sem fallback. Não houve exposição de nomes, membros históricos, papéis, memória privada, credenciais ou autorização financeira; não se alterou código Web, grants, schema operacional, containers ou dados reais.
- Entrega parcial 15.19/20/25: recibo mínimo corrente, não índice/grafo persistente completo, nem política temporal/backup/homologação integral. 15.02/03 continuam sem execução ou instalação do Graphify nesta tarefa.