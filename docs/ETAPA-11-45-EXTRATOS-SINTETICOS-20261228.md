# 11.45 - Importacao consultiva de extratos sinteticos (28/12/2026)

- Fixture CSV declarada, com origem e conta ficticias SYNTH_, moeda, periodo UTC, saldo inicial/final, quantidade e linhas de movimentos.
- Validacao estrita do formato, identificadores, duplicidade, datas, valores, limites de tamanho e categorias; reconciliacao pelo RacPatrimonialCashFlowAudit sem autoridade para negociar, transferir ou gastar.
- A evidencia registra hash do conteudo declarado; nao autentica instituicao nem comprova custodia.
- 26/26 testes aprovados, 8 novos e 18 regressoes, Release, filtro RacSyntheticStatementImportTests|RacPatrimonialCashFlowAuditTests|RacSyntheticPortfolioRegistryTests. RED inicialmente falhou por tipo ausente; primeiro GREEN falhou em 2 casos por convencao de IDs; corrigida normalizacao e nova execucao aprovada (exit 0).
- Escopo parcial: nao importa extratos reais, posicoes, formatos de corretoras, credenciais ou dados de terceiros; API/Web e repositorio operacional nao integrados. Nenhuma operacao, ativacao ou migration.