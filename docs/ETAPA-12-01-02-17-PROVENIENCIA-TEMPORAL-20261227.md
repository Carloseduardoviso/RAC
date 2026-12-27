# Etapa 12.01/02/17 — coerência temporal do livro PAPER

## Correção técnica

O inventário de crescimento de capital previa reconciliação auditável e resumo somente de leitura. O escritor PAPER grava uma posição e seu BUY de entrada com os mesmos instantes de execução/abertura e de fechamento do sinal, na transação do checkpoint. O cálculo monetário existente verifica quantidades, preços e taxas pelo ID dos fills; sozinho não comprova essa correspondência temporal.

O novo validador puro `RacPaperCapitalTemporalEvidence.Matches` é reutilizado pelo planejador consultivo e pelo leitor do checkpoint PAPER. Valida limites de quantidade antes de enumerar, ausência de timestamps default, corte no timestamp do checkpoint, ordenação temporal sinal versus execução/abertura e correspondência exata dos instantes da posição com o último fill BUY do mesmo símbolo (ordem por ID, conforme o livro existente). Representações datetimeoffset do mesmo instante continuam válidas. O cálculo monetário `PaperLedgerAssessment` permanece obrigatório e inalterado. O planejador também recusa cutoff default e checkpoint sem data. A leitura conserva o status especial de limite excedido, não mostra métricas quando a proveniência temporal é inconsistente e continua sem emitir autorização.

Não muda política/limite de risco, escritor, posições, ordem, saldo, configuração, reinvestimento real, fonte externa, API de execução ou conta real. Nenhuma recomendação, garantia ou custódia autenticada é inferida de dados fictícios.

## Evidências isoladas

Base f21e0c3361025828dc4f644f49a4865a9316ccab. Teste novo imutável entre RED/GREEN SHA256 AEEC63BFB32F654CB33C8F6134C61E125032E394C02F64B92CA559FEF8D7B0A0.

- RED: 9 falhas esperadas/1 controle válido aprovado (10 casos, 14,20 s, exit 1). Sete inputs temporais ausentes/divergentes foram incorretamente avaliados como RESEARCH_PLANNING_ONLY; cutoff default não lançou erro; leitor de SQL fictício aceitou uma abertura divergente como TREASURY_EVIDENCE_REQUIRED.
- GREEN: **34/34** aprovados, 0 falhas/ignorados, 15,41 s, exit 0; 10 novos + 24 regressões em RacStage12TemporalProvenanceTests, RacCapitalReinvestmentPlanningTests, RacMacroCapitalScenarioReviewTests, RafaelCapitalGrowthTests, RacPaperCapitalReinvestmentReaderSqlTests e RacPaperCapitalReviewHttpTests. Os casos inválidos passam a recusar, controles de mesmo instante e livro coerente passam, sessão/HTTP loopback conserva contrato.
- Build Release cache local, m1, sem restore que acesse rede e sem compilação compartilhada: 0 erros, 5 avisos preexistentes de testes; EF sentinela preexistente em fixture HTTP. Guard RED CPU29/15/20%, RAM11047864/11062544/11052484 KiB, ACTION0; GREEN CPU28/11/15%, RAM10990148/11005196/10970184 KiB, ACTION0.
- LocalDB descartável: RED prefixo RAC_STAGE12_TEMPORAL_TEST_ 0→0; GREEN os três prefixos RAC_STAGE12_TEMPORAL_TEST_, RAC_STAGE12_REINVESTMENT_TEST_, RAC_STAGE12_CAPITAL_HTTP_TEST_ 0→0; sem dado operacional ou financeiro real, rede externa, migrations operacionais ou alteração de risco.

Etapa 12 continua parcial: fontes/tesouraria autênticas, custódia, validação independente, cenários de crise e aceite operacional não comprovados por este lote.
