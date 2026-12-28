# 08.16.21 - Ensaio reversivel do schema 63 e imagens candidatas

Data: 2026-12-28. Base 4c3098e. Autorizado exclusivamente em isolamento.

## Imagens candidatas
- Docker desktop-linux: build Release API e Web a partir de worktree
  limpa 4c3098e e Dockerfiles existentes, ambos exit 0.
- API rac-candidate-api:20261228-4c3098e
  sha256:7c2a25fd088dcdfe7c2ef5edc8d7222b331fcedafe402dbc880cc4a8cf5f7f0f.
- Web rac-candidate-web:20261228-4c3098e
  sha256:2a5361919c635b361275c78468791574de56501ded68082f68e22155eb46f860.
  Revisao conferida nos labels, linux/amd64, usuario nao-root 1654.
  Imagens nao iniciadas nem publicadas em registry.
- A versao em execucao 9792436 tem 62 migrations em codigo; a
  candidata tem 63. A migration adicional e OrganizationDemandEvaluationEvidence.

## Ensaio SQL e capacidade
- Novo teste RacOrganizationDemandMigrationRoundTripTests utiliza
  exclusivamente banco LocalDB GUID RAC_MIGRATION63_ROUNDTRIP_*.
  Cria schema 62, insere 2 registros ficticios legados (Ids/datas/estado),
  aplica 63, reverte para 62 e reaplica 63. Verifica contagem de
  migrations 62 -> 63 -> 62 -> 63, preservacao exata dos 2 registros,
  tabela nova vazia sem backfill artificial, nenhum pedido financeiro
  e modelo EF sem mudancas pendentes nas duas aplicacoes.
- Release, restore cache-only 8 projetos, **66/66** testes aprovados
  (1 novo, 65 regressoes incluindo recursos, janela e fila SQL),
  exit 0; cinco avisos preexistentes, zero erros. Nao somar 65 anteriores.
- Ensaio de telemetria real: 3 amostras de CPU Windows 30,88% media,
  RAM 62,99%, armazenamento 53,39%; fila LocalDB ficticia 3 amostras.
  GPU/VRAM desconhecidas, politica consultiva EVIDENCE_INCOMPLETE.
  Metadados LocalDB confirmaram 0 bancos nos 3 prefixos de ensaio.
- Nove containers em execucao preservados, API HTTP 200.
  Nenhuma migration, mudanca da fila ou operacao real no ambiente ativo.

## Pendencias
Este ensaio nao e startup da imagem candidata ou atualizacao de banco
operacional. Telemetria nativa Windows nao esta conectada ao runtime
Linux; necessita fonte agregada de leitura, sem autoridade.
Fila administrativa real exige sessao legitima; aceite independente e
integracao do controle operacional pendentes. 08.16.21 permanece parcial.
