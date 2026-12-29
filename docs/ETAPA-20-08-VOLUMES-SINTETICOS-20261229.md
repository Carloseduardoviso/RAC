# 20.08 - Diagnostico de volumes sinteticos (29/12/2026)

RacSyntheticVolumeDiagnostics calcula estatisticas descritivas de volumes compradores/vendedores ja declarados em janelas ficticias fechadas. Diferencia razao agregada ponderada e media das razoes de janelas com volume positivo; denominador nulo permanece indefinido.
Roteiro explicito de janelas uniformes, disponibilidade temporal e digest canonico. Lacunas, conflitos, classificacao ausente e atraso recusam o resumo; dados futuros nao alteram o recorte. Sem ordens reais, livro de ofertas, impacto de mercado, sinais, recomendacao, previsoes ou qualquer controle do runtime.

## Evidencia
RED: classe ausente (CS0234/CS0246). GREEN: 20/20 testes aprovados (6 novos, 14 regressao de fluxos/matriz/liquidez). Cinco avisos anteriores nos testes University, LocalChecklist e InstrumentCatalog; sem falhas.

## Limite
Aritmetica e qualidade temporal em amostras artificiais isoladas. Fluxo real de ordens, qualidade de classificacao externa e integracao nao comprovados. ID permanece parcial.
