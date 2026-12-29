# 23.08 - Matriz economica sintetica (29/12/2026)

RacSyntheticEconomicMatrix agrega a correlacao descritiva existente para pares de series ficticias de pais/fator, moeda, commodity e setor, com rotulos de regiao demo, metodologia e moeda declaradas em comum. Exige alinhamento e dados disponiveis no recorte; entradas incompatíveis recusam a matriz inteira.
Cada par mostra Pearson da ultima janela, minimo/maximo observados, janelas definidas, total e tamanho da amostra; variancia nula e indefinida. A faixa empirica nao e intervalo de confianca, inferencia causal ou previsao. Digest incorpora metadados regionais e evidencias de cada par em ordem canonica.
Sem dados externos, recomendacoes, ordens, alteracao de risco ou runtime.

## Evidencia
RED: compilacao falhou pela classe ausente (CS0234/CS0246). GREEN: 23/23 testes aprovados, cinco novos e 18 regressao (correlacao, vintages macro e metricas sinteticas). Cinco avisos preexistentes nos testes University, LocalChecklist e InstrumentCatalog; sem falhas.

## Limite
Matriz descritiva ficticia isolada validada; paises e mercados reais, conversao cambial, fontes autenticadas, integracao Brain/API/Web e inferencia robusta nao comprovados. ID permanece parcial.
