# Etapa 26.05 - Cenario exclusivamente sintetico de retiradas

Base adadbe28eb546fec9ee7da7c03b60bbbe0d0f50e; incremento isolado de engenharia financeira, sem ativacao operacional.

## Limite tecnico

- Contrato puro, explicitamente sintetico, para uma conta declarada com corretora/conta/moeda identicas no pedido e na evidencia. Reutiliza RacTreasuryPlanning.Evaluate sem alterar a reconciliacao, atualidade, reservas ou compromissos.
- Congela populacoes declaradas limitadas (1–366 premissas, ate 10000 compromissos); datas UTC entre a data de referencia e o fim do horizonte declarado de ate 365 dias. Rejeita IDs duplicados ou invalidos, quantias nao positivas ou acima do limite da tesouraria, escopo incorreto e modo nao sintetico.
- Agrega somente quantias hipoteticas declaradas por dia, acumulado e saldo hipotetico restante, excluindo duplo desconto, agrupamento de contas/moedas, FX, entradas, retornos ou liquidez futura inferida. Divergencia/obsolescencia/comprometimento ou total acima da margem declarada bloqueia tudo, sem resultados parciais.
- Digest SHA256 canonico liga tesouraria, escopo, horizonte e premissas; nao autentica origem/custodia. Sem IDs de conta/corretora/carteira/premissas expostos no resultado, sem destinatario, ordem, transferencia, retirada real ou recomendacao. Cinco indicadores de autoridade/recomendacao/evidencia independente permanecem falsos; sem API, runtime, banco ou rede.

## Evidencia executada

- RED inicial, teste apenas, SHA256 3C535797E4FE28783637103FD0EFD1EEE1936D375A853DF6747BB3FFBFA5EEB7, restore cache-only exit 0; compilacao dos projetos dependentes concluida. CS0234 linha 3 coluna 30: contrato RacSyntheticWithdrawalPlanning nao existia em RAC.Application; exit 1, **zero testes executados**. CPU 16/1/21%; RAM livre 10553816/10529908/10571376 KiB; ACTION/BACKUP 0 e ACTIVE 0 nas tres amostras.
- GREEN, mesma base e teste exato; implementacao SHA256 8440ED5558EF76E9B6CE9A3A11DEF34404CDD5CEC7CFB84433D68A6790F65A93. Restore local exit 0, Release serial sem reutilizacao de nos; zero erros e cinco avisos preexistentes em RacUniversityFormationDemandHttpTests, RacUniversityPracticeEvidenceHttpTests, RacLocalChecklistQueueSqlTests (2) e RacInstrumentCatalogArchiveSqlTests. Testes filtrados RacSyntheticWithdrawalPlanningTests (8), RacTreasuryPlanningTests (4), RacScenarioOpportunityCostTests (4): 16/16 aprovados, zero falhas/ignorados, VSTest 4,3577 s, exit 0.
- Guarda GREEN: CPU 9/11/9%; RAM livre 10662732/10631096/10601680 KiB; ACTION/BACKUP 0 e ACTIVE 0 nas tres amostras. Sem SQL, rede, dados reais, chamadas financeiras ou artefatos de fixture. Nao foi rodada suite geral.
- Vetor ficticio: margem declarada 500 (1000 liquidado menos reserva 300 e compromisso 200); acumulados hipoteticos 100 e 500, restante 400 e zero. Total acima em 0,01 bloqueado integralmente. Regressao inclui escopo, limites, frescor, divergencia, duplicidade, ordem canonica e nao exposicao de IDs.

Etapa 26 segue parcial: faltam origem autenticada de saldo, liquidez/compromissos reais, metodo e aprovacao independente, integracao e homologacao operacional. Nenhuma conclusao financeira, legal, tributaria ou autorizacao de retirada/transferencia.
