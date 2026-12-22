# Etapa 04.16/04.17 - Captura declarativa desde execucao PAPER isolada

Data: 2026-12-22. Ensaio tecnico em SQL LocalDB descartavel. Nao altera o motor nem o ambiente operacional.

## Contrato da captura

- PaperExecutionCapture congela um manifesto de execucao identificada por UUID, versao do avaliador, digest de artefatos carregados, digest de configuracao/risco, instante inicial, snapshot SQL inicial e digests de cada entrada prevista. InputDigest inclui candles e digest da resposta de cotacao. Uma conta inicial deve ser nova, ativa e sem trava, sem fills/posicoes/amostras/decisoes anteriores.
- Cada frame liga o manifesto, entrada esperada, snapshot anterior e posterior, sequencia e digest do frame anterior, timestamp observado e estado de risco/execucao. Fills, decisoes e amostras que ja existiam nao podem ser apagados ou alterados; novas linhas precisam ter timestamp no intervalo registrado. A captura rejeita ordem real/Testnet, conta indevida, referencias fora de sequencia e continuidade inexistente do ciclo persistido. Trava/pausa e preservada como evidencia de bloqueio, nao como progresso saudavel.
- Verify recalcula manifesto e cada frame a partir das entradas/snapshots originais, compara versao/hash e configuracao observados, exige todos os frames completos e identifica modificacoes. Retorno CAPTURE_CONSISTENT_REVIEW_REQUIRED ou CAPTURE_CONSISTENT_RISK_BLOCKED e apenas consultivo. Homologated, OrderPlacementEnabled e IndependentEvidenceAuthenticated sempre false.
- O contrato e somente memoria, sem schema novo, storage paralelo, endpoint ou worker. Um hash nao constitui assinatura independente, prova de instante confiavel ou equivalencia com o motor de pesquisa; captura atomica persistida e custodia desde o commit ainda requerem desenho separado. O comportamento atual dos servicos PAPER e monitor nao foi alterado.

## Ensaio de execucao real do codigo, dados exclusivamente sinteticos

PaperExecutionCaptureSqlTests cria banco LocalDB RAC_PAPER_LINEAGE_TEST_<GUID>, executa EnsureCreated e remove exclusivamente esse banco no finally. Contabiliza fingerprints SHA256 dos assemblies realmente carregados de API/Application/Domain/Infrastructure, a versao RacStrategyEvaluator.Version e constantes PaperRisk, sem mudar esses limites. Manifesto congela ambas as entradas antes dos ciclos. Cotacoes de BTC e USDTBRL passam pelo cliente publico real com HttpMessageHandler sintetico: exatamente dois GETs interceptados, sem chamadas de rede, credenciais, endpoints privados ou destinatarios externos.

RacPaperTradingService.RunCycleAsync real gera BUY e SELL no SQL, sem semear fills ou posicoes. Configuracao opt-in de alvo liquido 2% e apenas fixture de ensaio anteriormente coberta pelos testes do projeto; nao implica recomendacao, configuracao operacional ou promessa de retorno. O monitor RacPaperMonitoringService.ObserveAsync grava uma amostra real do ensaio apos os ciclos. Confere ledger reconciliado com resultado virtual positivo, zero ordens/testnet e conta sem habilitacao Testnet. Verifica rejeicoes com versao/risco alterado, prova incompleta, adulteracao de fill e trava de risco real na conta descartavel. O caso no-op demonstra que capturar dois snapshots iguais sem progresso real do ciclo nao representa execucao.

Esta unica amostra de monitor nao comprova 30 minutos de continuidade. Nem a captura do algoritmo SMA/RSI/ATR executado nem os dados artificiais demonstram equivalencia com uma estrategia futura efetivamente qualificada no gate de pesquisa. Nenhum recibo de aprovacao foi fabricado ou consumido. V2 independente janeiro-junho/2027 permanece intacta, sem antecipacao, e o checklist integral 04 permanece 15/17.

## Evidencias

- TDD RED: RAC-Stage04-CAPTURE-RED.log, exit 1, CS0246 tipo inexistente.
- GREEN inicial: RAC-Stage04-CAPTURE-GREEN.log, exit 0, 18/18, incluindo o ensaio acima e regressoes de PnL, lineage e prontidao.
- RED comportamental de no-op: RAC-Stage04-CAPTURE-NOOP-RED.log, exit 1, Assert.Throws nao lancou excecao antes da exigencia de novo LastCycleUtc.
- GREEN final: RAC-Stage04-CAPTURE-FINAL.log, exit 0, 19/19 aprovados (2 casos novos e 17 regressoes; zero falhas/ignorados), Release -m:2. Nenhuma suite geral concorrente.
