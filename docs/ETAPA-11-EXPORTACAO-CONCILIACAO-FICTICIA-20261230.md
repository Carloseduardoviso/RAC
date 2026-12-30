# Exportacao JSON da conciliacao de carteiras ficticias

ExportJson usa o consumidor existente RacSyntheticPortfolioCashReview.Build para produzir um relatorio versionado em novo stream vazio, sem modificar o cadastro. Preserva identidade e versao de carteira, instituicao/conta/moeda, intervalo e digest do relatorio, valores inteiros em unidades menores, nulos para grupos incompletos e achados de divergencia; nao agrega moedas nem comprova autenticidade. Entradas invalidas sao rejeitadas antes da escrita; arquivos existentes nao sao sobrescritos. O formato explicita SYNTHETIC_ONLY e as travas de negociacao, transferencia e custodia permanecem falsas.

IDs com evidencia parcial ampliada: 11.11, 11.35, 11.36, 11.44, 11.45, 11.48. Nao substitui criterios originais de posicoes, ativos, API/Web, persistencia oficial, reconciliacao real ou homologacao independente.

RED: cinco testes novos falharam com contrato ExportJson ausente. GREEN: 42/42 testes direcionados (5 novos), zero falhas/ignorados, cinco avisos preexistentes. Classes: RacSyntheticPortfolioCashReviewTests, RacSyntheticPortfolioRegistryTests, RacSyntheticStatementImportTests, RacPatrimonialCashFlowAuditTests, RacSyntheticPortfolioLifecycleIntegrationTests. Testes verificam bytes deterministas, versao/moedas/digest, nulo versus zero, divergencia e preservacao do destino.

Limites: dados exclusivamente ficticios, exportacao offline consultiva. Nao autentica relatorio, nao representa custodia, nao autoriza operacao, nao altera saldo e nao usa corretoras, Testnet, deploy ou migration. Suíte completa CI a confirmar no commit.
