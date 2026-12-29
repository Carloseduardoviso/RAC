# 22.16 - Estimativa de energia e rateio ficticio (29/12/2026)

RacSyntheticEnergyCost calcula kWh a partir de potencia declarada em watts e horas ficticias; tarifa BRL/kWh explicita. Cada linha e arredondada a centavos e submetida ao rateio exato existente RacCorporateCostAttribution.
Escopo SYNTHETIC_ONLY, periodo declarado, sem leitura de medidores, controle de dispositivos, compras, alteracao de orcamento ou runtime. Valores ausentes sao rejeitados, zeros declarados sao estimativas; duplicidade de fonte e destinatario externo a lista sao rejeitados. Nenhum custo e classificado como efetivamente medido.

## Evidencia
Teste primeiro, RED CS0246 por classe ausente. GREEN 28/28 testes aprovados: cinco novos (conservacao de centavos, ausencia versus zero, multiplas linhas, duplicidade/destinatario, limites), 23 regressao de atribuicao, agrupamento departamental e metricas sinteticas. Cinco avisos anteriores nos testes University, LocalChecklist e InstrumentCatalog, sem falhas.

## Limites
Rateio de estimativas ficticias por agente/modelo validado. Telemetria de consumo real, faturas, reconciliacao operacional, cobertura de todos os recursos e homologacao integrada nao demonstradas; ID parcial.
