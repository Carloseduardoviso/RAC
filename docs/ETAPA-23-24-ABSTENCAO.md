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
