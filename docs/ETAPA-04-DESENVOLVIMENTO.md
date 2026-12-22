# Etapa 04 - Motor PAPER: realizacao liquida de lucro

Data: 2026-12-22. Escopo: 04.08 no checklist historico de 17 subetapas. Apenas simulacao local e SQL descartavel.

## 04.08 - Controle de realizacao de lucro - implementacao tecnica
- PaperProfitRealizationPolicy centraliza a contabilidade de saida virtual, incluindo slippage, taxa de entrada, taxa de saida, caixa recebido, resultado realizado e retorno liquido.
- Alvo de retorno liquido opcional pela configuracao Paper:MinimumNetProfitPct (ausente por padrao). Nao escolhe percentual nem liga estrategia; somente valor positivo previamente definido para simulacao. Nenhum valor percentual de teste representa recomendacao ou configuracao operacional.
- Stop ATR e saida observacional originais mantem precedencia. Ganho bruto insuficiente para cobrir custos nao dispara alvo. Saida por alvo impede reentrada no mesmo ativo/candle do ciclo, com auditoria BLOCKED_PROFIT_EXIT. O caixa e o fill PAPER continuam no mesmo checkpoint SQL atomico.
- Protecao: alvo opcional recusado se submissao Testnet for autorizada em codigo ou estado Testnet estiver habilitado. Nenhuma alteracao no executor, parametros de risco ou flags de operacao. Nenhuma migration exigida. Nao habilitar o alvo em ambiente operacional sem aprovacao e depois de homologacao de estrategia.
- Testes: isolamento LocalDB com preco sintetico, alvo desativado preserva posicao, alvo habilitado realiza fill SELL exclusivamente virtual, caixa e PnL reconciliados, nenhum registro de ordem REAL/Testnet. Regressao Release: 73 aprovados, zero falhas, incluindo cinco testes novos e as suites PAPER/Testnet simuladas. Foi reproduzida e corrigida reentrada no mesmo ciclo (1 falha anterior).
- Situacao: 04.08 implementada e testada tecnicamente. Etapa 04 permanece parcial (14/17 atividades do checklist tecnico historico). Ainda faltam 04.15 avaliacao de rentabilidade liquida independente, 04.16 homologacao de estrategias e 04.17 operacao PAPER sustentada com estrategias homologadas. Resultados sinteticos nao comprovam lucro futuro.

## 04.15 - Avaliacao da rentabilidade liquida - implementacao tecnica
- PaperLedgerAssessment reconcilia compras e vendas virtuais pelo ativo, ordem e quantidade. Recalcula resultado bruto sobre precos executados, desconta uma vez as taxas de entrada/saida, exclui aportes e posicoes ainda nao realizadas. Compara o PnL gravado com tolerancia contabil maxima de R$ 0,01 por fechamento e no total; indica retorno sobre custo das operacoes encerradas, nao retorno da carteira ou rentabilidade futura.
- Dados ausentes, venda sem compra, duplicidade, quantidade divergente, posicao aberta inconsistente, divergencia do PnL ou historico acima do limite de 20000 fills bloqueiam o calculo; sem trades encerrados, retorna NO_CLOSED_TRADES e lucro nulo, nunca zero fabricado.
- RacStrategyService.ValidationAsync passa a retornar paperNetProfitability e stage04Readiness no relatorio autenticado existente, sem escrita, sem mercado externo e sem migration.
- 04.15 implementada e testada tecnicamente. Regressoes SQL em LocalDB descartavel comprovam conciliacao, ausencia de mutacao e nenhuma ordem.

## 04.16 e 04.17 - suporte tecnico de homologacao, sem aprovacao ficticia
- PaperStage04Readiness exige PnL conciliado positivo e gate existente de revisao de pesquisa independente, mas mesmo ambos presentes nao permitem homologacao automatica nem substituem rastreabilidade de estrategia por versao.
- Verificacao de continuidade usa janela diagnostica de 30 minutos de amostras persistidas, cadencia, ciclos recentes e progressivos, 12 agentes prontos, carteira ativa, sem bloqueio, saldo ou drawdown invalido. Janela e apenas evidencia diagnostica, nao duracao de aceite arbitraria. Amostras sinteticas testam sucesso e falhas.
- O relatorio diferencia estado de estrategia e continuidade, manteve Homologated e OrderPlacementEnabled false e nao autoriza ativacao. O inventario historico de 08.08 tem 10368 linhas revisadas sem candidato elegivel (retorno positivo, amostra minima e saidas resolvidas); MVP-1.6.1 registrou zero trades fechados na janela. Nao ha evidencia nova para contrariar esses resultados ou homologar estrategia rentavel.
- Regressao final Release: 95/95 aprovados, incluindo conciliacao, casos negativos, endpoints de diagnostico, gates e testes PAPER/Testnet simulados. Build Release verificado com zero avisos e erros.
- Situacao: as 15 atividades de implementacao tecnica (04.01-04.15) estao atendidas no escopo local; 04.16 e 04.17 possuem suporte tecnico verificavel, mas permanecem pendentes de evidencias reais de estrategia homologada e operacao PAPER sustentada com essa estrategia. Checklist integral 15/17; nao anunciar 17/17 homologado. Nenhum alvo ativado, ordem enviada, deploy ou migration operacional.
