# Etapa 01 - Checklist tecnico substituto (28/12/2026)

Autorizado pelo Coordenador Carlos em 28/12/2026 13h43, pois a lista numerada original nao foi encontrada no projeto ou historico Git pesquisado. Identificadores R01-Fxx sao novos, nao alegam reproduzir 01.XX original e nao pertencem aos 534 IDs de expansao. Base: README/COMO-EXECUTAR/RAC.slnx iniciais (428634a), revisao de fundacao 14/14 em 49bdcb3, evidencias de revalidacao 1b3b316 e registros tecnicos correlatos. A fase atual exige desenvolvimento/teste isolado, sem homologacao de producao.

| Novo ID | Criterio tecnico verificavel | Estado | Evidencia |
|---|---|---|---|
| R01-F01 | Solucao .NET organizada, API/Web e dependencias compilaveis | EVIDENCIADO | Build Release de 10 projetos b2dbf05; build de projetos referenciados e3c1c1d, zero erros. |
| R01-F02 | API e painel Web inicializam e publicam health em ambiente isolado, com modos financeiros desativados | EVIDENCIADO | ETAPA-02-17-STARTUP-CANDIDATO-62-EVIDENCIAS.md; health/API/Web e flags verificadas no ensaio candidato. |
| R01-F03 | Simulador sintetico com agentes, estado e operacoes locais ficticias, sem ordem externa | EVIDENCIADO | SimulatorCheckpointTests e revisao historica do simulador 15/15; estado/contagens preservados na restauracao. |
| R01-F04 | Contabilidade ficticia e valoracao sem fabricar dados ausentes | EVIDENCIADO | SpotPortfolioValuationTests e RacPatrimonialSimulationTests, 21/21 lote selecionado que tambem inclui F05/F06/F08. |
| R01-F05 | Bloqueio de risco e pausa preservados no checkpoint, sem desbloqueio automatico | EVIDENCIADO | SimulatorCheckpointTests; recuperacao sintetica com bloqueio e START/RESET recusados. |
| R01-F06 | Exportacao/restauracao de checkpoint e rejeicao de estado inconsistente | EVIDENCIADO | SimulatorCheckpointTests, lote 21/21. |
| R01-F07 | Consulta de mercado somente por dados publicos, parsing com fixture e sem credenciais nos testes | EVIDENCIADO | BinancePublicMarketTests 5/5, handler ficticio. |
| R01-F08 | Modelo de persistencia e chaves de mercado, banco descartavel em testes historicos | EVIDENCIADO | MarketDataMappingTests; foundation-sql-integration.trx 1/1 e foundation-sql-secret.trx 2/2 registrados. |
| R01-F09 | Painel consumindo dados sinteticos, com casos DOM de lacunas e limites | EVIDENCIADO | patrimonial-simulation.test.cjs 6/6, frontend historico 31/33. |
| R01-F10 | Instrucoes de execucao, Compose estrutural e verificacao de regressao documentada | EVIDENCIADO | COMO-EXECUTAR.md, Compose config --quiet exit0 historico, regressao Release 1346/1352 (6 ignorados) e revalidacao focada 32/32. |

Resultado: 10/10 criterios do novo checklist tecnico substituto com evidencia delimitada. O teste compartilhado e referenciado mais de uma vez nao soma casos; nao alegar regressao integral atual ou checklist original recuperado. A revisao historica 14/14 permanece preservada; esta nova base permite considerar a fundacao encerrada tecnicamente no escopo definido, sem declarar homologacao independente ou producao. Reabrir se uma fonte original surgir, se houver regressao ou novo criterio aprovado.
