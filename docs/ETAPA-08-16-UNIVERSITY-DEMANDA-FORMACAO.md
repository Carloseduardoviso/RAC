# RAC University - demanda consultiva de formacao (08.16.03 / 16.05)

## Escopo de desenvolvimento

A consulta autenticada GET /api/admin/university/formation-demand?capacityPerSpecialist=1
explica lacunas de competencias nas tarefas Pending/Running, com capacidade
unitaria declarada entre 1 e 1000. O valor nao e politica de capacidade,
disponibilidade comprovada, autorizacao orcamentaria ou recomendacao de contratacao.
Retorna somente papeis especialistas com lacuna estimada positiva apos descontar
candidatos pendentes, contagens, capacidade planejada e os modulos curriculares V1
do papel. Nenhuma identidade de candidato, plano individual, nome, descricao,
identidade de tarefa, memoria privada ou relato de evidencia e retornado.

Sessao de proprietario RacWalletOwner e registro de sessao/usuario revalidados
antes/depois no mesmo snapshot Serializable. Rota literal, sem corpo,
sem parametros extras ou codificados, sem cache. Dependencias: registry,
agent tasks e sessao RAC. Erros de schema, rota de tarefa inconsistente, SQL,
limite de fila/registro (10.000 cada) ou dados incompativeis retornam 503 generico
sem truncar a contagem. Agrupamento SQL preserva diferencas de caixa e comprimento.
As seis flags availabilityVerified, registrationAuthorized, trainingAuthorized,
certificationAuthorized, activationAuthorized e tradingAuthorized sao false.

## Evidencia

Testes HTTP reais em loopback e SQL LocalDB descartavel com dados ficticios.
RED: seis falhas esperadas (HTTP 404 da rota ausente; formation-red2.log).
GREEN: 50/50 testes de University, demanda, treinamento, hiring e provisioning;
Release compilou, sem falhas (formation-green.log). O leitor existente
mantem semantica REGISTERED; rotas em outros estados falham fechadas.
A capacidade, a demanda e o modulo nao autenticam pratica, certificacao,
liquidez, aprovacao de risco, independencia nem evidencias de formacao real.
Nenhum registro criado pelo endpoint, nenhuma fila operada, sem alteracao de
schema operacional, ordem, deploy ou push.

## Pendencias

Integrar uma consulta manual da University Web e comprovar uso em ambiente
autorizado. Validar disponibilidade/capacidade efetiva, linhagem das tarefas e
revisao independente; nenhum candidato ou agente pode ser criado por esta consulta.
Licoes e pratica autenticada, certificacao e homologacao humana/prospectiva
continuam pendentes. Nenhuma etapa ou requisito integral foi marcado concluido.