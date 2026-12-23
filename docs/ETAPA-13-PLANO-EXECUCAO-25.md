# Etapa 13 - Plano de execucao das 25 subetapas (23/12/2026)

Base edf488f. Coordenador solicitou implementar e concluir as 25 entregas
do escopo original [ETAPA-13](ETAPA-13-IA-GRATUITA-INDEPENDENTE.md).
Esta matriz e um plano de trabalho e nao um aceite. O documento original
e seus criterios permanecem intactos. Nao ha percentual integral verificavel.

## Abordagem

Reutilizar o gateway local, checklist, painel, pesquisa, memoria,
observabilidade e recuperacao ja existentes. Seis frentes com worktrees
isoladas, integracoes por incrementos pequenos com testes e revisao antes
de commit local na main. Priorizar um caminho que funcione pelo ponto de
entrada existente em vez de novos modulos isolados sem consumidor; quando
a integracao depender de componente externo, registrar explicitamente
a lacuna e validar o contrato separadamente. Nao substituir a aplicacao
por uma nova arquitetura nem duplicar componentes existentes.

Local First: zero tokens externos; nenhum fallback pago, egress
nao autorizado, credencial, operacao REAL/Testnet, mudanca de risco,
migracao operacional, deploy, push ou download/execucao de modelo
adicional sem autorizacao apropriada. Sintetico significa dados de
laboratorio e nao prova de rentabilidade, licenca, custodia, relevancia
semantica ou aprovacao independente. Maximo dois builds simultaneos,
CPU <80% em duas amostras, RAM >=5 GiB, restore cache-only e -m:2;
testes de modelo/container reais isolados e autorizados em separado.

## Matriz de trabalho

| ID | Foco | Evidencia atual / lacuna inicial | Primeiro aceite tecnico a comprovar |
|---|---|---|---|
| 13.01 | Multimodelo | Gateway permite pins; runtime restringe a um modelo | Cadastro permitido de mais de um modelo local e selecao sem fallback; disponibilidade/licenca real separadas |
| 13.02 | Cadastro Web | Readiness owner-only e painel de consulta ja integrados | Registro/versionamento e consulta autenticada sem segredo/endpoint arbitrario |
| 13.03 | Gateway | Loopback, schema, single-flight e prazo comprovados | Roteamento deterministico por tarefa, qualidade/latencia/capacidade declaradas; recusas sem socket |
| 13.04 | Conselho | Revisao coletiva documental ja existente | Integrar divergencias e evidencias com abstenção, autoridade real separada |
| 13.05 | RAG local | Grafo e memoria metadata-only | Retrieval local por vetor com escopo, proveniencia, integridade e limites; nenhum texto de outro escopo |
| 13.06 | Conhecimento | Catalogo e politica de uso parcial | Licenca, frescor, origem e instrucoes nao confiaveis tratados como dados |
| 13.07 | Reforco | Pesquisa/backtest existentes, loop RL nao comprovado | Aprendizado limitado em ambiente ficticio e avaliacao fora da amostra |
| 13.08 | Evolutivo | Evolucao de catalogo nao e otimizacao de estrategia | Busca limitada, reproduzivel, sem codigo arbitrario/promoção |
| 13.09 | Bayesiana | Protocolo cientifico e holdout; sem busca Bayesiana | Planejador deterministico com orcamento, cronologia, custo pareado, controle holdout |
| 13.10 | Fatores | Momentum e painel fundamental existentes | Fatores calculados e comparaveis em dados ficticios, sem sinal/ordem |
| 13.11 | Rotacao | Nenhum contrato completo comprovado | Comparacao setorial simulada com custo, risco, abstenção |
| 13.12 | Alternativos | Catalogo fontes existente, sem gate on-chain | Observacao autorizada declarada, origem, timestamp, qualidade/refusa |
| 13.13 | Sentimento | Evidencias de noticia, sem screen local completo | Incerteza declarada, deduplicacao e concentracao; abstenção |
| 13.14 | Macro | Vintage e as-of existentes | Contexto macro com identidade/unidade e validade, sem vazamento futuro |
| 13.15 | Gêmeo digital | Simulacao patrimonial e replay parciais | Reconciliar posicao, eventos e custos ficticios, sem conta real |
| 13.16 | Champion/challenger | Shadow comparison, protocolo cientifico | Ledger virtual e benchmark liquido comparaveis, controle de testes |
| 13.17 | Explicabilidade | Checklist/manifest e foco fixo | Evidencia, versao, incerteza e resultados sem alegar verdade |
| 13.18 | Anomalias | Protecoes separadas | Reconciliar metricas, detectar amostras incompletas/anomalas |
| 13.19 | Recursos/custos | Meter e capacidade separados | Observacao limitada, tokens externos zero, custo nao inferido sem medida |
| 13.20 | Disponibilidade | Fail-closed e readiness | Degradacao segura e disponibilidade declarada; HA real separada |
| 13.21 | Recuperacao | Recuperacao SQL geral; sem fila IA comprovada | Persistencia/idempotencia/recuperacao em fixture; sem fila operacional |
| 13.22 | Observabilidade | Meter com sinais finitos | Agregador local com dimensoes limitadas, sem prompt ou segredo; exportacao operacional separada |
| 13.23 | Seguranca | Loopback, pin, parser, bloqueios | Evidencias do perfil de seguranca/licenca/egress, bloqueio de drift |
| 13.24 | Homologacao | Smoke local 4,609 s; checklist schema | Comparacao pareada reproduzivel, isolamento, qualidade, custos e concorrencia; homologacao real separada |
| 13.25 | Ativacao | Sem ativacao automatica | Preflight de substituicao/rollback consultivo, aceite humano independente exigido |

## Encerramento

Para cada subetapa registrar artefatos, testes, falhas, limites e commit
real; diferenciar implementado, testado sinteticamente, validado real
isolado e homologado. Uma fixture nao muda o checklist original. Integrar
e executar regressao conjunta antes de relatar o lote. Nenhum indicador
financeiro ou resultado independente pode ser inventado.

## Entregas registradas em 23/12 14h59

| Escopo | Incremento integrado | Testes isolados | Pendencia |
|---|---|---|---|
| 13.01-03 | dd7a47d, registro imutavel e roteamento declarado por tarefa, pin unico, reload fail closed | 117/117 | Painel completo de cadastro, medidas reais, licenca e disponibilidade |
| 13.04-06 | 963f135, composicao de grafo/memoria/licenca/conselho e recuperacao vetorial declarada | 58/58 | Geracao/persistencia de embeddings, ACL de recuperacao, fontes e pareceres autenticados |
| 13.09 | 2e74a45, desenho GP-UCB sintetico e orcamento/holdout | 26/26 | Runner de pesquisa, custodia e validacao independente |
| 13.17-19/22 | 1f77c55, observacao limitada do Meter e formato Prometheus | 123/123 | Wiring protegido, medidas fisicas/custo, explicabilidade individual e coleta operacional |

Testes sobrepostos nao devem ser somados como regressoes unicas.
Todos os incrementos preservam Local First, zero tokens externos previstos
e flags de autorizacao falsas. Nenhuma subetapa teve homologacao operacional
integral declarada. Outras frentes seguem em RED/GREEN conforme recursos.
## Entregas registradas em 23/12 15h05

| Escopo | Incremento integrado | Testes isolados | Pendencia |
|---|---|---|---|
| 13.12-14 | 96b44f2, contexto sintetico de dados alternativos/sentimento/macro, frescor do periodo e da revisao | 21/21 | Fontes autenticadas, inferencia local e integracao macro operacional |
| 13.20/23-25 | 000e107, preflight consultivo de ciclo de vida, comparacao e degradacao/rollback | 55/55 | Queue 13.21, medidas/controles autenticados, recuperacao e homologacao real |
| 13.15-16 | 1cc7300, conciliacao virtual exata, caixa liquidado, marks e benchmark comum | 18/18 | Motor digital twin e evidencia cientifica independente |
| 13.10 | 4fa1622, sete fatores contabeis dimensionless em painel ficticio point-in-time | 32/32 | Fatores de mercado/valor, dados reais verificados e validacao independente |

Frentes de cadastro Web e diagnostico de metricas em RED/GREEN; preflight
persistido de memoria, fila AI, aprendizado por reforco, evolucao e rotacao
seguem na fila. Nenhuma evidencia sintética constitui aceite operacional.
## Entregas registradas em 23/12 15h28

| Escopo | Incremento integrado | Testes isolados | Pendencia |
|---|---|---|---|
| 13.22 | ac46247, exportacao HTTP protegida | 146/146 | Adocao operacional |
| 13.02 | a88bf2a, roster consultivo API/Web | 125 .NET + 15 Web | Registro persistente, medidas e perfil real |
| 13.07 | 11ace57, laboratorio Q-learning sintetico | 30/30 | Aprendizado e validacao de dominio independentes |
| 13.15-16 | 89cfcf9, trace puro SHADOW | 31/31 | Evidencia autenticada e custos de liquidacao |
| 13.04-06 | ae475da, preflight de conhecimento persistido | 32/32 | ACL, licenca, fontes/recibos autenticados e recuperacao real |
| 13.17-19 | 3867a51, resumo JSON protegido | 158/158 | Telemetria/custo fisico real |
| 13.21 | caedde8, fila isolada duravel lease/CAS/recibo | 41/41 | Consumo, custodia e recuperacao operacional; migration apenas descartavel |
| 13.08 | 423754c, evolucao genetica sintetica de objetivo fixo | 27/27 | Pesquisa de dominio, generalizacao e evidencia independente |

Testes focados sobrepostos; nenhuma homologacao integral presumida.
