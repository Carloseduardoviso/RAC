# Etapas 08.16.06 / 16.03 / 16.06 — Entrada humana de declaracao de pratica

Entrega parcial: o store V1 append-only de declaracoes de treinamento
existia sem consumidor HTTP. O painel University somente consultava
contagens. Agora a API permite registrar deliberadamente declaracao
humana, sem transformar exercicio sintetico em evidencia real.

## Contrato

POST literal /api/admin/university/practice-declarations
Autenticacao RacSession, politica RacRiskReviewer existente (Administrador
ou RiskReviewer), X-RAC-CSRF: 1 unico. A leitura permanece owner-only.
JSON UTF-8 no maximo 4096 bytes, sem query/body comprimido/chunked,
campos exatos, sem duplicatas, 1–7 observacoes.
Campos: memberId canonico, planId SHA-256 uppercase do plano atual,
captureAcknowledged true, observations [{moduleId, evidenceSha256,
passed, observedUtc}]. observedUtc usa UTC YYYY-MM-DDTHH:mm:ss.fffffffZ.
Sem corpo de evidencia, caminho, link, memoria privada, identidade
de revisor fornecida pelo chamador ou flags de autoridade.

Sessao, papel, nome, versao da credencial e identidade humana distintos
do membro revalidados dentro da transacao Serializable com applock
existente. Plano/cadastro atuais, schema, escopo, horario e integridade
V1 conferidos. Limite 100 declaracoes por membro/plano (mesmo do leitor),
DATALENGTH antes de materializar, sem sucesso parcial quando ha
corrupcao. Repeticao exata continua idempotente inclusive no limite.
Expiracao apos SaveChanges reverte transacao. Sem migracao nova.
Retorno no-store somente assessmentSha256, created, assessmentStatus,
verificationStatus DECLARED_UNVERIFIED; originVerified, practiceVerified,
certificationAuthorized, activationAuthorized e tradingAuthorized falsos.

## Criterios restantes

A identidade distinta autenticada nao prova independencia real, custodia
da origem do artefato, pratica isolada, horario da observacao, competencia
ou aprovacao. Nao usar digest de catalogo sintetico como pratica observada.
Faltam fonte explicitamente compartilhavel/ACL e proveniencia de licoes
Brain, criterio predeclarado ligado ao artefato de pratica real, executor
isolado e registro autenticado de supervisao, revisao independente por
pessoa distinta, politica de revogacao/validade e homologacao. A API nao
cria Review/PracticalEvidence de RacCompetencyCertification nem certifica.
UI manual de entrada ainda pendente; leitura existente nao ampliada.
Aprovacao real do usuario/revisor e ambiente autorizado sao indispensaveis
para efeito operacional. Nenhuma credencial real, dados reais, ordem,
ativacao, operacao financeira ou deploy realizados; testes LocalDB GUID
descartaveis e HTTP loopback somente.

## Evidencias
RED HTTP 4/4 falhas esperadas (404 rota ausente). GREEN Release
26/26, zero falhas e ignorados, 1,0370 min, incluindo regressao
store/reader/assessment idempotency/integrity/certificacao. Final
2/2, 18,0930 s (um teste repetido), total 27 distintos. Autoria
distinta, fingerprint de senha alterado, sessao expirada apos
SaveChanges (rollback comprovado), idempotencia, cap e readback owner
testados. Dois avisos preexistentes de testes adjacentes. LocalDB
GUID descartavel, nenhuma chamada operacional.
