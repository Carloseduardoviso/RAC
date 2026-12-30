# Energia estimada ficticia no relatorio executivo

A estimativa de energia reutiliza o calculo de watts, horas e tarifa e o rateio exato de centavos ja existente. A fonte de relatorio aceita somente entradas declaradas com identificadores ficticios, destinatarios declarados e periodo fechado. Explicita consumo estimado em KWH, custo estimado em BRL, quantidade de linhas declaradas, destinatarios com estimativa e total de destinatarios. Zero conhecido nao implica cobertura completa; valores ausentes ou duplicados sao recusados. A ordem da fonte e do rateio nao altera seu resumo SHA-256.

O portal preserva a metrica anterior demo-cost, sem somar automaticamente os custos estimados a ela. Janeiro declara 1 kWh, R$ 1 e cobertura de 1/2; fevereiro declara 2 kWh, R$ 1,81 e cobertura de 2/2. Totais ficticios de revisao sao declarados separadamente e passam pelo contrato e conciliacao ja utilizados. O pacote padrao contem 38 linhas em dois meses; a categoria Costs exporta seis metricas por mes.

RED: tipo da fonte ainda inexistente; compilacao falhou. GREEN: 106/106 testes direcionados .NET, 5 novos e 101 de regressao, zero ignorados, cinco avisos preexistentes. Validacao de arredondamento e cobertura, entradas incompletas e duplicadas, determinismo e ZIP da selecao Costs.

Limites: valores estimados nao constituem medicao ou fatura real. Sem coleta de telemetria, dados operacionais, alteracoes de orcamento, acionamento de dispositivos, armazenamento por usuario ou notificacoes. Sem implantacao ou homologacao independente.
