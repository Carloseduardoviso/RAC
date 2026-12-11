# RAC — Etapa 43.03: scorecard de valor, qualidade e sustentabilidade (parcial)

Data: 2026-12-10. Ferramenta em C# .NET 10: tools/RAC.MasterCli/MasterValueScorecard.cs.

O scorecard de leitura técnica reúne oito indicadores: vínculos código/testes, revisão humana pendente, checklist marcado, benefícios comprovados, ausência de comprovação dos benefícios, custo/consumo de infraestrutura, continuidade/recuperação e referências não homologadas no catálogo. As contagens documentais são identificadas como CONTAGEM_DOCUMENTAL e distinguem-se de métricas econômicas e ambientais, que permanecem com valores nulos e estado SEM_MEDICAO_HOMOLOGADA ou SEM_EVIDENCIA_INDEPENDENTE.

A saída docs/RAC-MASTER-SCORECARD.json é determinística, usa o inventário, backlog, auditoria, revisão de prioridades, maturidade e catálogo existentes. Não conclui lucro, desempenho financeiro, retorno, qualidade funcional nem impacto ambiental. Seu indicador geral EVIDENCIAS_PENDENTES não equivale à situação operacional real do RAC.

Teste xUnit tests/RAC.Tests/MasterValueScorecardTests.cs garante classificação de resultados não medidos, contagem documental, ausência de autorização financeira e recusa de arquivo desatualizado em --check. CI passa a validar scorecard --check.

Comandos:
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- scorecard
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- scorecard --check

Pendências: fontes primárias de receitas/custos, telemetria confiável de recursos, intervalos de referência, benchmarks e validação humana; vincular critérios mensuráveis por requisito e homologação independente. Nenhuma negociação REAL/TESTNET, transferência ou alteração de política é autorizada.
