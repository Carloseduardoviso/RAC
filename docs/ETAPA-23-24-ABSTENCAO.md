# RAC - Etapa 23.24: abstencao de decisoes de pesquisa

Implementacao parcial: src/RAC.Application/ResearchDecisionAbstention.cs.
Testes: tests/RAC.Tests/ResearchDecisionAbstentionTests.cs.

A politica isolada reavalia a calibracao binaria, exige evidencias
independentes verificadas e revisao independente de risco, devolve motivos
de abstencao e nunca autoriza negociacao.

Validacao em 20/12/2026: dotnet test tests/RAC.Tests/RAC.Tests.csproj --filter
"FullyQualifiedName~ResearchDecisionAbstentionTests|FullyQualifiedName~ResearchForecastCalibrationTests" --no-restore
Resultado: 10 aprovados, 0 falhas, 0 ignorados.

Limites: os indicadores de evidencia e revisao sao fornecidos pelo chamador;
nao provam autenticidade nem independencia. Integracao ao fluxo decisorio,
persistencia de auditoria e homologacao independente permanecem pendentes.
Nenhuma ordem PAPER, Testnet ou REAL foi enviada. O checklist permanece aberto.

## Integracao consultiva
RacResearchPromotionGate.Evaluate agora exige dados de calibracao, baseline
predeclarado e revisoes independentes de evidencia e risco. Chamadas sem
esses dados sao bloqueadas por padrao. Testes com dados sinteticos nao
representam evidencias operacionais. Validacao direcionada: 18 aprovados,
0 falhas, 0 ignorados (calibracao, abstencao e gate de pesquisa).
O gate consultivo ainda nao possui chamador no fluxo operacional;
persistencia auditavel e homologacao humana pendentes.

## Auditoria offline executavel
Comando manual: dotnet run --project src/RAC.HistoryResearch -- --forecast-abstention-audit input.json new-report.json
Entrada JSON estrita: BaselineProbability e Observations (lista de ForecastIssuedUtc,
OutcomeObservedUtc, Probability, OutcomeOccurred, OutOfSample e SourceVerified).
Limites: 4 MiB e 10000 observacoes. Campos duplicados, ausentes ou extras sao rejeitados.
Relatorio inclui SHA-256 da entrada, data UTC, diagnostico de calibracao e motivos
de abstencao; flags de origem informadas no arquivo nao equivalem a verificacao
independente. A decisao offline permanece bloqueada. Codigo de retorno 0 significa
relatorio gravado, nao aprovacao. O arquivo de destino deve ser novo.
Testes: 27 aprovados, 0 falhas; build do CLI sem avisos/erros. Smoke test isolado
confirmou persistencia do relatorio, hash, recusa de sobrescrita e de autorizacao
forjada. O hash nao autentica a fonte nem torna o arquivo imutavel. Ainda falta
integracao com fonte verificada, registro operacional e homologacao independente.

## Verificacao offline por replay
Comando manual: dotnet run --project src/RAC.HistoryResearch -- --verify-forecast-abstention-audit input.json report.json
Recalcula a auditoria no instante UTC do relatorio e compara toda a estrutura
JSON, sem aceitar campos duplicados, data futura, hash divergente ou flags
de autorizacao adulteradas. Limite do relatorio: 64 KiB. Codigo 0 significa
consistencia offline, nao autenticacao. Codigo 3 indica falha. Nao altera arquivos.
37 testes direcionados aprovados, build do CLI sem erros/avisos; smoke test
confirmou replay valido, recusa de relatorio forjado e de entrada alterada.
Nao autentica origem, instante historico ou aprovacao humana; se ambos os
arquivos forem substituidos coerentemente, nao comprova cadeia de custodia.
A integracao operacional e homologacao independente continuam pendentes.
