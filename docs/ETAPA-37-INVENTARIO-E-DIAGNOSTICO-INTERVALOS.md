# Etapa 37 — inteligencia preditiva: inventario e diagnostico sintetico

Base 0e77d38. Fonte: ETAPA-24-43-PLANO-DIRETOR.md e RAC-MASTER-INVENTARIO.md. Convergencia 18/19/23 e laboratorio 29. Nenhum requisito integral homologado aqui.

| ID | Evidencia existente | Lacuna e criterio futuro |
|---|---|---|
|37.01|ResearchForecastCalibration/ResearchCalibrationCohort (eventos binarios), ResearchMarketRegime, pesquisa historica|Metodos validos por tarefa e horizonte, variaveis exogenas point-in-time, modelos avaliados sem vazamento em amostra independente; sem previsao real neste trabalho. Dep.:18,19,23.|
|37.02|RacEarlyWarningAssessment dominios de liquidez/contraparte/proventos e inteligencia patrimonial|Dados autenticados e validacao separada por fluxo/provento/risco, desfechos e incerteza; sem dados ou recomendacao real. Dep.:14,18,23,31.|
|37.03|RacEarlyWarningAssessment e RacScenarioOpportunityCost, pesquisas replay e stress|Cenarios alternativos validados e cobertura por crise, revisao independente; nao confundir cenarios com probabilidades. Dep.:18,23,29.|
|37.04|ResearchForecastCalibration e coorte binaria, ResearchDecisionAbstention, RacMetaEvaluation; RacBlockResampling quantis descritivos de media|Lacuna de diagnostico de intervalos declarados continuos. Incremento sintetico e isolamento de metodologia descritos abaixo. Falta validacao estatistica, drift real e integracao independente, sem alterar politicas de risco. Dep.:19,23,29.|
|37.05|RacEarlyWarningAssessment distingue alerta/watch/normal incompleto, sem diagnostico de crise historico|Avaliar baseline, falsos positivos/negativos, atrasos e definicao de evento com protocolo independente e completo. Dep.:23,29,31; nao modificar alerta existente.|
|37.06|Inventario e evidencias de modulos anteriores|Consolidar responsabilidades, estimativas, dependencias e homologacao isolada por requisito; nenhuma ativacao nesta frente.|

## Desenho 37.04

RacPredictionIntervalDiagnostics recebe apenas protocolo declaradamente SYNTHETIC_METHOD_ONLY e valores genericos de exercicio, sem ativo, fonte, ordem, modelo ou sinal. Nao gera intervalos nem calcula previsao. Diagnostica valores observados e limites ja fornecidos em dois blocos consecutivos e disjuntos de indices inteiros fixados pelo protocolo, 30–1000 casos por bloco, sem omitir ou duplicar. Baseline fixo, nominal entre 0.5 e 0.99, limites de cobertura/score explicitos e identicos nas duas janelas. Valores finitos em amplitude limitada. Requer cobertura completa das duas janelas, rejeita caso nao previsto, duplicata, intervalo invertido ou valor invalido.

Cobertura empirica = numero de valores dentro do intervalo fechado / numero de casos. Interval score = largura + (2 / alpha) * distancia para fora do limite; alpha = 1 - nominal. Isso penaliza tanto amplitudes excessivas como misses; baseline usa exatamente os mesmos desfechos, cobertura nominal e metrica. Relatar misses abaixo/acima, largura/score medio e score baseline, diferenca assinada da cobertura (referencia - holdout) e score (holdout - referencia), nao confundir deterioracao observada com drift estatistico comprovado. Abstencao se janela tem cobertura abaixo de nominal menos tolerancia, score nao melhora estritamente baseline ou deterioracao ultrapassa limites predeclarados. Ausencia/erro estrutural suprime ambas metricas. Hash deterministico reproduz dados/protocolo declarados; nao prova preregistro, origem sintetica, independencia, validade de cobertura ou desempenho futuro.

Nao duplica coorte binaria, reamostragem ou comparador meta: nao treina, estima, gera sinais/intervalos, faz teste de significancia, confirma drift, pretende causalidade, usa dados reais ou alimenta operacao. Nenhuma autorizacao de previsao real, promocao de modelo, confianca probabilistica, recomendacao ou negociacao. Interface offline e sem conectores.

## Plano de testes
RED e GREEN (aguardar janela), regressao focal de calibracao, abstencao, coorte, meta, reamostragem. Testes sinteticos: score manual, misses inclusivos, baseline, cobertura e deterioracao, dados ausentes/duplicados/invalidos, protocolo nao sintetico, empate, hash. Pendente revisao estatistica independente, custodia e amostra verdadeiramente independente, avaliacao real apenas se autorizada. Nenhum gate de risco modificado.


## Evidencia tecnica em 22/12/2026

- RED Release: guard CPU 60/44, restore apenas cache local exit 0, CS0246 classe inexistente, dotnet exit 1.
- GREEN Release -m:2: guard CPU 34/34, 50/50 aprovados (10 novos e 40 regressoes), zero falhas/ignorados, nenhum aviso/erro CS, exit 0, 4,7954 s.
- Regressao focal: ResearchForecastCalibration, ResearchDecisionAbstention, ResearchCalibrationCohort, RacMetaEvaluation, RacBlockResampling, RacEarlyWarningAssessment.
- Exercicio sintetico 30+30: observado dentro de intervalo [0,2] e baseline [-2,2] produz score 2 e 4; dois misses em 30 produzem cobertura 28/30, score 100/30, score baseline 140/30. Janela com 6 misses queda cobertura 0,2 e aumento score 4, abstencao mesmo com baseline pior. Empate ou intervalos excessivamente largos nao passam. Dados invalidados, caso omitido/duplicado e modo nao sintetico nao retornam metricas.
- Limites de protocolo: 30–1000 casos por bloco, valores genericos em [-1000000,1000000], nominal 0,5–0,99, score e tolerancias finitos, baseline constante declarado; digest canonico com normalizacao decimal. Cobertura declarada nao equivale a confianca verificada. Nenhum sinal, modelo, preco, ativo, ordem, dado real, conexao, alteracao de risco ou liberacao de operacao.
- Logs locais stage37-interval-red-20261222.log e stage37-interval-green-20261222.log. Suite integral, integracao e revisao independente ficam a cargo da coordenacao. 37.04 parcial; sem homologacao.
