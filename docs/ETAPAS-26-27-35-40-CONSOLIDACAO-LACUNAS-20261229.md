# 26.06, 27.06, 35.06 e 40.06 - Consolidacao documental de lacunas

Base 81907e8; 29/12/2026. Reuso de inventarios e ensaios consultivos existentes. Papeis sugeridos para revisores humanos, nao atribuidos; estimativas apenas de revisao documental, nao de implementacao ou homologacao integral.

| Grupo | IDs de origem | Lacuna residual | Dependencia documental | Papel humano sugerido | Estimativa de revisao | Criterio de aceite documental/isolado |
|---|---|---|---|---|---|---|
| F26-A | 26.01-03, 26.05 | Evidencia integrada de saldos e premissas nao demonstrada | Inventario 26 e cenario de retirada | Revisor contabil | 2-4 h | Separar valores declarados e reconciliados, registrar limites sem movimentacao. |
| F26-B | 26.04 | Custos e tributos reais nao comprovados | Inventario 26 e comparador de custo | Revisor contabil | 1-2 h | Conferir aritmetica de cenarios ficticios e premissas explicitas; nao emitir parecer fiscal. |
| F27-A | 27.01-03, 27.05 | Identidade, cobertura e fontes licenciadas nao verificadas integralmente | Inventario 27 e catalogo declarado | Revisor de dados | 2-4 h | Conferir identificadores e versoes de listagem em fixtures; documentar cobertura ausente, sem acesso a corretoras. |
| F27-B | 27.04 | Dados cambiais internacionais integrados nao comprovados | Inventario 27 | Revisor de dados | 1-2 h | Conferir escopos e moedas declaradas, sem conversao real. |
| F35-A | 35.01-04 | Conciliacao contabil e origem independentes pendentes | Inventario 35 e auditoria de fluxo | Revisor contabil | 2-4 h | Conferir totais, moeda segregada e eliminacao de transferencias internas ficticias; revisao profissional separada. |
| F35-B | 35.05 | Consentimento oficial e autenticidade pendentes | Inventario 35 e ciclo declarado | Revisor de privacidade | 1-3 h | Conferir limites e escopos documentados; nao acessar dados pessoais ou financeiros. |
| F40-A | 40.01-02 | Comparabilidade de metricas e integracao nao comprovadas | Inventario 40 e metricas sinteticas 40.01 | Revisor quantitativo | 2-4 h | Conferir calculos retrospectivos com series ficticias, sem previsao ou recomendacao. |
| F40-B | 40.03-05 | Custos e beneficio observados independentemente nao comprovados | Inventario 40 | Revisor de qualidade | 1-3 h | Revisar unidades, cobertura e limites dos ensaios declarados; nao confundir resultado isolado com beneficio real. |

## Referencias conferidas

- ETAPA-26-INVENTARIO-TECNICO.md; ETAPA-27-INVENTARIO-TECNICO.md.
- ETAPA-35-FLUXO-PATRIMONIAL-ISOLADO.md; ETAPA-40-INVENTARIO-TECNICO.md; ETAPA-40-01-METRICAS-SINTETICAS-20261229.md.

## Revalidacao focalizada

32/32 testes existentes aprovados: RacScenarioOpportunityCostTests (4), RacInstrumentCatalogTests (8), RacPatrimonialCashFlowAuditTests (14), RacSyntheticReturnMetricsTests (6). Cinco avisos anteriores. Sem codigo novo. Os oito grupos consolidam vinte IDs de origem sem duplicar IDs. Nao e suite integral de nenhum modulo, nem comprova dados externos, recomendacoes, retorno ou autorizacao financeira.

## Limites

26.06, 27.06, 35.06 e 40.06: evidencia documental parcial; atribuicoes efetivas, estimativas de implementacao, integracao e aceite independente ainda pendentes. Nenhuma ativacao nem acao externa.
