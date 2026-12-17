# Etapa 44.06 — Revisão de desempenho e melhorias (parcial)

Data: 2026-12-17. Revisão documental consultiva; não coleta telemetria ao vivo, altera serviços ou autoriza operações financeiras.

## Entrega local
- `tools/RAC.MasterCli/ImprovementPerformanceReview.cs` lê cadastro MEL, inventário e `RAC-MELHORIAS-REVISAO-OBSERVACOES.json` (schema 1), recalcula contexto documental do scorecard 43.03 e gera `RAC-MELHORIAS-REVISAO-DESEMPENHO.json`.
- Categorias: DESEMPENHO, INCIDENTE, DIVIDA_TECNICA, FEEDBACK, VALOR_REALIZADO. Cada observação associa ID REV, requisito canônico, componente, ambiente, período explícito, descrição, referência e eventual ID MEL coerente. Incidentes aceitam severidade e estado declarado; o relatório lista registros MEL de incidentes e feedback sem observação vinculada da categoria correspondente. Vínculo não significa tratamento, resolução ou aceite humano.
- Medição comparativa inclui indicador, unidade, direção desejada (MAIOR_MELHOR/MENOR_MELHOR), baseline e resultado declarados, período anterior não sobreposto, referências e declaração de método comparável. Variação absoluta = resultado menos baseline; sem comparabilidade ou dados suficientes, permanece nula. Resultado favorável, regressão ou estabilidade são classificações declaradas, não prova independente.
- Contexto documental e contagens não equivalem a desempenho operacional ou retorno. Ausência de observações não prova ausência de incidentes ou dívida. Contagens de incidentes abertos e regressões se referem às observações registradas, não ao universo de incidentes únicos. Data de referência explícita permite reprodução.
- Sugere investigar correção em caso de incidente, dívida ou regressão; validar melhora quando declarada; revisar ações propostas (CORRIGIR, SIMPLIFICAR, AVALIAR_APOSENTADORIA, MANTER, INVESTIGAR) somente com justificativa. Nada é executado automaticamente; evidenciaVerificada, aprovado e alteracaoAutorizada sempre false. Pendências de preenchimento são distintas da validação humana obrigatória.
- A revisão inicial REV-000001 registra a dívida técnica documental já indicada em 44.08 (gerador PowerShell legado e CI remoto sem homologação), sem inventar incidentes, métricas, ganhos ou perdas. Nenhum registro MEL novo é criado e nenhuma situação de proposta é alterada.
- Rejeita duplicidades, vínculos incorretos, períodos inválidos, evidências de medição mal definidas e ações inválidas. O relatório não sobrescreve as entradas diretas e falhas preservam a última saída.
- Testes focados `FullyQualifiedName~Master`: 39 aprovados, 0 falhas, 0 ignorados, exit 0, computador 080001325ADPLAN. Oito casos adicionados (incluindo três parâmetros de comparação), cobrindo lacunas, regressão, estabilidade, melhora, ausência de medição, incidentes/feedback e proteção dos arquivos.
- Workflow local inclui `desempenho --check`; execução CI remota e regressão integral ainda não realizadas.

## Uso local
```powershell
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- desempenho
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- desempenho --check
```
Preencher observações apenas com medições e referências reais, preservando segregação de ambientes. Coleta automática de telemetria e logs, verificação de evidências, deduplicação de incidentes ao longo do tempo, análise de causalidade, revisão independente, execução de mudanças e homologação continuam pendentes.
