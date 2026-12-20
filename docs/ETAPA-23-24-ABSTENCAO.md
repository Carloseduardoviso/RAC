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
