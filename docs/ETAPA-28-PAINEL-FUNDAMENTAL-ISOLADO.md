# Etapa 28 - Mapa tecnico e especificacao de painel fundamental (isolado)

Baseline 578478c, 2026-12-22. Plano oficial ETAPA-24-43-PLANO-DIRETOR.md, 28.01-06. Toda evidencia deste incremento sera declarativa e sintetica, sem precos, sinais, estrategias executaveis, recomendacoes, ranking, alocacao, alteracao de risco ou acesso a rede.

## Inventario e lacunas nao duplicadas

| ID | Reuso existente | Lacuna / criterio futuro |
| --- | --- | --- |
| 28.01 | ResearchMarketRegime, PaperStrategyWalkForward, RacFixedHoldoutReplay, ResearchExperimentReplay | Mapear momentum/tendencia/reversao e horizontes aos experimentos versionados do 07/19; exigir janela, dados fechados, custos, baselines e teste fora da amostra. Nao criar duplicata. |
| 28.02 | RacInstrumentCatalog (11), plano 13.10, pesquisa 07/19 | Falta painel comparavel de demonstrativos anuais point-in-time para dados de value/growth/quality/dividend growth. Primeiro incremento: qualidade e completude, sem calcular fatores ou sinais. |
| 28.03 | Catálogo 11, planos 13.10 e 23.17/28 | Falta historico verificavel de pertencimento ao universo, emissor, setor, classe e eventos corporativos, pesos, neutralizacao e superposicao de fatores. Gate de cobertura no painel nao prova sobrevivencia/representatividade nem classificacao setorial. |
| 28.04 | ResearchMarketRegime, RacCandidateRobustnessScreen, RacStrategyEvaluator, 19/23 | Mapear regime e validacao, exigir dados temporais, exposicoes e benchmarks, sem implementar otimizacao de carteira ou mudar limites. |
| 28.05 | ResearchExperimentCatalog, ResearchStrategyCandidates, ResearchMarketRegime, Study/SHADOW 07 | Lacunas de hipotese estatistica, estabilidade, multiplicidade, custos e limites spot; nao implementar arbitragem, ajuste automatico, sinais ou execucao. |
| 28.06 | Master Plan/DAG 22, custodia de pesquisa 15/23, politica de risco existente | Evidencia por ID e teste reproduzivel/revisao independente. Responsavel proposto equipe pesquisa com auditor independente; estimativas/tarefas condicionadas a inventario real e fonte autorizada. Nenhuma homologacao integrada ou ativacao neste incremento. |

## Contrato implementado 28.02/03

Painel puro RacFundamentalPanelAudit construido com roster historico declarado antes/no cutoff, catalogo real RacInstrumentCatalog.Build com identidade B3/Equity/BRL e idade metadata configurada; exercicios anuais completos corrente/anterior separados por um ano, mesma data de fechamento. A revisao mais recente conhecida no cutoff e selecionada integralmente; publicacao posterior ao encerramento anual, disponibilidade >= publicacao, ambas antes/no cutoff; revisoes futuras nao alteram resultado/fingerprint historico. Versao invalida/conflitante ou cronologia inconsistente bloqueia a linha. Ausencia ou conflito no catalogo/fiscal permanece no denominador do universo esperado. Nao usa a lista de ativos presentes para excluir os ausentes.

Demonstrativos declarativos: receita, lucro liquido, patrimonio, caixa operacional, dividendos. Escala e moeda explicitas e base contábil declarada; apenas BRL em unidades e IFRS consolidado comparaveis neste escopo inicial. Ausencia permanece nula e nao e inferida de versao anterior; zero de dividendos e prejuizo nao sao ausência. Sem calcular ratios, ponderacoes, previsoes, desempenho, comparacoes de ativos ou recomendacoes. Fingerprint deterministico, refs de fonte/hash declarados; nao autentica fonte, periodo, representatividade do universo ou identidade historica de emissor. Roster e cutoff sao insumos de pesquisa, nao prova de inexistencia de vies de sobrevivencia.

## Evidencia tecnica

Testes sinteticos: snapshot e fingerprint identicos se adicionar revisao ainda indisponivel, selecao versao conhecida, ordem invariavel, periodos e escala/moeda/base contábil, perda/zero/ausencia, falta de catalogo ou filing preservada, conflito e cronologia, stale, entradas invalidas, zero autorizacoes.

- Novo RacFundamentalPanelAudit puro, sem adaptador de mercado. Limites declarativos: ate 1000 instrumentos esperados, 10000 revisoes de metadata/filing por entrada, valores absolutos ate 10^15 unidades, idade fiscal 1-730 dias e idade metadata ate 365 dias. A inclusao de revisoes futuras dentro do limite nao altera selecao, status, campos ou hash; a capacidade maxima da entrada e validada separadamente. Horarios UTC e decimal G29 canonicos.
- RED com testes antes da implementacao: CS0234/CS0246 tipo inexistente, DOTNET_EXIT=1, PID30404. Restore exclusivamente cache NuGet local (NuGetAudit=false para evitar rede no ensaio; nao e auditoria de dependencias).
- GREEN Release -m:2 e xUnit serial, filtro RacFundamentalPanelAuditTests, RacInstrumentCatalogTests e ResearchForecastCalibrationTests: 25 aprovados (11 novos, 14 regressao), 0 falhas e 0 ignorados, 6,1575 s testes, DOTNET_EXIT=0, PID30308. Build referenciado completo, recurso guard CPU21%, RAM livre 9857272 KiB.
- Fixtures exclusivamente sinteticas: revisao futura (inclusive dados malformados) invisivel ao cutoff; revisao conhecida substitui integralmente a anterior; igualdade de hash com ordem, offset UTC e escala decimal equivalentes; cutoff inclusivo, rejeicao de periodo anual incorreto e de retrospectiva do roster; identidade e fonte verificadas estruturalmente; conflito, cronologia, dados faltantes, catalogo ausente/stale, moeda/escala/basis incompativeis. Prejuizo (net income negativo) e dividendo zero preservados; ausencia nula jamais empresta valor antigo. Denominador preserva membro esperado sem catalogo/filing. Estado DATA_COMPARABLE significa apenas que as condicoes estruturais declaradas foram satisfeitas, nao dados autorizados, conselho financeiro ou aptidao operacional.

## Pendencias

28.02/03 recebem apenas gate metodologico de dados; 28.06 recebe mapa/evidencia parcial. Ainda faltam origem licenciada/autenticada de demonstrativos e universo historico, deduplicacao de emissores/classes, eventos corporativos/retificacoes e periodos fiscais irregulares (aqui deliberadamente restritos a dois anos completos alinhados), validade de metadados, classificacao setorial historica, regras de contabilizacao e revisao independente. A comparabilidade de campos nao comprova fator, retorno, vantagem ou cobertura do mercado. Nenhum dado real, ativo negociavel, preco, sinal, ranking, resultado de backtest, alteracao de risco/patrimonio, operacao, deploy, credencial ou homologacao integral foi usado/realizado.
