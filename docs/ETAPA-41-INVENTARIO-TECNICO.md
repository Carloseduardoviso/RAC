# Etapa 41 - simulacao avancada: inventario e aceite

Base 53e28aa96e920ddd22f36cbc6ead3ae349299656; ETAPA-24-43-PLANO-DIRETOR.md e RAC-MASTER-INVENTARIO.md 41.01-41.06. Entrega isolada com observacoes operacionais ficticias; nenhuma conta, saldo, credencial, ordem, host ou banco operacional acessado.

| ID | Reutilizacao/lacuna | Aceite restante |
|---|---|---|
| 41.01 | 14 e 26 ja fornecem planejamento/projecoes hipoteticas e RacScenarioOpportunityCost; nao duplicar. | Validar aporte, inflacao, custos, tributacao e sensibilidade por periodo, comparabilidade e incerteza sem prometer rentabilidade. |
| 41.02 | 15/25 grafo/consolidacao declarativa, historicos e ledger conciliado, RacMacroVintageSnapshot para informacao macro point-in-time. | Versoes de modelo e premissas, dados/proveniencia autorizados, reconciliacao e desempenho fora de amostra; nao inferir perfil real. |
| 41.03 | RacFrozenDecisionAudit, RacFixedHoldoutReplay, ResearchExperimentReplay, RacCollectiveEvidenceReplayInspection ja cobrem pesquisa. Incremento implementado: replay de diagnostico operacional com corte de disponibilidade declarada e relogio da decisao. | Reproduzir cenarios atrasados, faltantes, stale, conflitantes, integridade e alertas no tempo correto; fonte real e politica historicamente versionada ainda pendentes. |
| 41.04 | PaperLiquidityStressAudit, PaperRecoveryRiskAssessment, RacRecoveryObjectiveAssessment e 33 N-1 sintetico. Incremento implementado: stress de atraso e ausencia de evidencia operacional sem ordens, preservando alertas da politica existente. | Sandbox regulatorio autorizado, restricoes jurisdicionais atuais e testes de cenarios de estresse sob protocolo especifico. Nao declarar aceite regulatorio. |
| 41.05 | ResearchExperimentCatalog/Replay, ResearchStrategyCandidates, RacScenarioOpportunityCost, RacFixedHoldoutReplay. | Validacao independente de hipoteses, comparacao liquida com caixa, vies/selecao, explicabilidade e risco; nao criar otimizador financeiro nesta entrega. |
| 41.06 | Inventario e criterios deste documento, sem alterar checklist mestre. | Responsaveis, estimativas, evidencias de integracao, validacao independente de dados/versoes, homologacao isolada e revisao formal. |

## Contrato implementado 41.03/04

RacOperationalDecisionReplay reutiliza RacSafetyDiagnostics.Evaluate (funcao pura) e entradas ficticias com instante de observacao, instante em que ficaram disponiveis, ID opaco, fonte sintetica e envelope digest canonico. Filtro por fonte exata e disponibilidade antes de incluir metadados no resultado; observacoes posteriormente conhecidas nao alteram resultado anterior. Seleciona observacao mais recente conhecida (nao a ultima recebida), sem usar futuro, sem fallback silencioso quando fonte conhecida for adulterada, identidade conflitante ou escolha ambigua. Se observacao ausente ou stale, nao emite status diagnostico. Data da decisao substitui ObservedUtc *somente na chamada de avaliacao* para detectar ciclo/monitor atrasado; envelope original permanece ligado ao hash e sua propria idade e conferida. Comunicacao, risco, Testnet e dados operacionais representados exclusivamente em fixtures; alertas nao causam efeito.

Modelo nao autentica origem, nao prova momento da disponibilidade, nao comprova que diagnostico corresponde a politica/decisao historica (implementacao atual, versao de contrato fixa), nao recebe ordem, nao executa ou aprova, nao altera risco ou runtime. Nenhum sandbox regulatorio, adaptador financeiro, banco/schema, API, worker, deploy ou push. Hashes sao declarativos, nao assinatura.

## Evidencias

- RED Release: oito casos escritos antes do codigo, CS0246 (RacDiagnosticReplayEnvelope/Result inexistentes), DOTNET_EXIT=1, guard CPU42/34%, RAM8,74/9 GiB.
- GREEN Release -m:2: 27/27 aprovados, 8 novos e 19 regressoes das classes RacSafetyDiagnostics, RacMacroVintageSnapshot e RacFrozenDecisionAudit. Zero falhas/ignorados, DOTNET_EXIT=0, 5,0913 s. Guard aguardou CPU90% cair para 16/30%, RAM9,04/9,05 GiB.
- Logs stage41-diagnostic-replay-red-20261222.log e stage41-diagnostic-replay-green-20261222.log.
- Contrato limita a 10.000 observacoes e idade maxima explicitamente informada de ate um dia. SHA vincula esquema, fonte, corte, idade maxima, hashes distintos das evidencias conhecidas e resultado. Reavaliacao usa politica atual: nao prova versao historica nem autenticidade da origem/corte. Nao trata entregas futuras, outros escopos ou ausencia como sucesso; diagnostico permanece consultivo.
- Nenhum dado real, ordem, SQL, credencial, risco, runtime, deploy ou push. Suite global nao executada aqui. Incremento parcial 41.03/04; regulatorio, dados/versoes autenticadas, integracao e homologacao continuam pendentes, nenhuma subetapa integral concluida.
