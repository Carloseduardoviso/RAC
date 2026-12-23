# Etapas 08.16.06 / 16.03 — API University de catalogos sinteticos V3/V4

Incremento tecnico consultivo, nao encerra nenhuma etapa ou homologacao.
Catalogos V3 cientifico/replay e V4 auditoria/coordenacao agora possuem
um consumidor HTTP restrito. Nao executam V1/V2 nem alteram seus digests;
o endpoint V2 anterior continua com o contrato e selecao originais.

- GET literal /api/admin/university/synthetic-lab-catalog?memberId=<canonical>&version=3|4
- Somente sessao autenticada de owner; registro e plano V1 atuais no mesmo
  snapshot Serializable. Sessao revalidada antes e depois da execucao.
- Query canonicamente ordenada; seletor fechado; nenhum input de caso,
  papel, planId ou identificador de prova fornecido pelo solicitante.
- Somente resultados do catalogo escolhido; modulos fora dele ficam
  NOT_VERIFIED. Plano sem executor homologado nao ganha exercicios.
- Verifica digest e consistencia por reexecucao deterministica da versao
  escolhida; nao autentica evidencia humana nem valida treinamento.
- 8 KiB, 7 modulos, 4 casos por modulo no maximo; no-store em erros/sucesso;
  payload, autor, evidencias privadas e hashes internos nao sao projetados.
- Cinco flags falsas: agentExecutionVerified, trainingApproved,
  certificationAuthorized, activationAuthorized, tradingAuthorized.
- Nenhuma alteracao de dados, avaliacao, treino, ativacao, permissao,
  ordem, deploy, sinais ou consumo de fonte real.

Validacao em LocalDB descartavel, fixtures HTTP loopback e testes de
dominio. V3/V4 sao somente simulacoes de software. UI ainda exige trabalho;
pratica, independencia, sessao operacional e homologacao externa nao
sao comprovadas por estes exercicios. Sem migracao de ambiente real.

Evidencia tecnica: RED 3/3 HTTP 404 (rota ausente), GREEN 27/27,
zero falhas/ignorados, Release (1,0247 min). Inclui V2 HTTP/curriculo,
V3/V4 dominio, consulta dos dois perfis por versao, perfis sem catalogo,
digest deterministico, autoridade, revogacao, plano incorreto, schema
ausente, inputs nao canonicos e ausencia de efeitos.
