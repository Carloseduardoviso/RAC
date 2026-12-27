# Etapa 14.17/18 — continuidade patrimonial declarativa mensal

Base isolada 57ca7041857a0167178807b9d7e5789054fd4ba0.
Requisitos 14.17 (inteligência contábil, relatórios mensais/anuais auditáveis)
e 14.18 (conciliação por conta/moeda/instituição). O inventário da etapa 14
aponta razão multiclasse e conciliação autenticada como lacunas. Este incremento
não modifica nem substitui o motor de capital da etapa 12, a tesouraria,
o painel de projeções ou a auditoria individual de caixa da etapa 35.

## Lacuna / implementação consultiva

RacPatrimonialCashFlowAudit concilia um intervalo semiaberto individual,
por conta nativa, com abertura/fechamento, movimentos, saldo intermediário,
contagem esperada e pares de transferência. Entretanto, dois meses
individualmente conciliados podem ter divergência compensada entre contas
na abertura/fechamento agregado; uma evidência ou ID de transferência pode
ser reutilizado em meses diferentes. Nenhuma soma de saldos mensais deve
ser interpretada como patrimônio anual.

RacPatrimonialPeriodContinuity compõe o auditor existente (sem alterar seus
arquivos) e exige modo SYNTHETIC_PAPER, dono/contas declarados, 2–12 meses
calendário UTC consecutivos, início em primeiro dia à meia-noite, cutoff no
fim da série ou posterior e partição exata, sem meses ausentes/duplicados.
Limites globais: até 64 contas, 10.000 declarações de extrato e 10.000
movimentos, inclusive registros posteriores ao cutoff. Escopo mantém
titular/instituição/conta/moeda, inclusive na validação de elementos futuros;
nenhum dado estrangeiro é retornado. Dentro de um mês, reutiliza os limites,
validação, deduplicação e regras de contabilidade do auditor existente.

- Exige fechamento anterior = abertura seguinte, exatamente por conta e moeda,
  em unidades monetárias mínimas inteiras. Divergências que se compensam no
  agregado não passam. Compara IDs de evidências globalmente, IDs de linha por
  conta e IDs de pares de transferência entre meses. Reutilizações entre
  meses bloqueiam, mesmo se cada auditoria mensal passar. Duplicatas idênticas
  intramês permanecem idempotentes. Transferências em trânsito entre meses
  permanecem bloqueadas, pois não existe evidência suficiente no par mensal;
  nenhum ajuste ou movimento fictício é inventado.
- Relatório somente se todos os meses e toda continuidade forem conciliados:
  linhas mensais por moeda com SHA-256 dos respectivos audits e total nativo
  do horizonte (saldo inicial do primeiro mês e final do último, não soma
  de saldos), soma das categorias de fluxo, transferências internas separadas
  e cheque abertura + variação externa = fechamento. Moedas BRL/USD/EUR
  nunca são agregadas/conversas entre si. Sem saldo real, preço, taxa cambial,
  recomendações, alocação, projeções de retorno ou alteração de risco.
- Qualquer falha retira **todos** os valores, linhas e manifesto; findings
  genéricos não expõem IDs de contas/fonte. Input fora do escopo ou malformado
  rejeitado antes de retornar dados. Digest SHA-256 vincula modo, escopo,
  horizonte/cutoff e auditorias/linhas canônicas; ordem de entrada e offset
  UTC equivalentes não alteram o cálculo. Dados posteriores ao cutoff não
  integram a evidência (dentro dos limites estabelecidos).
- TradingAuthorized, TransferAuthorized, SpendingAuthorized, CustodyVerified,
  RealBalancesVerified e ReturnGuaranteed permanecem false. O digest não
  autentica extrato, identidade ou custódia; não garante completude da
  população nem substitui contabilidade profissional ou autorização.

## Ensaios sintéticos

- RED: restore do runner mínimo exclusivamente cache local exit 0;
  compilação exit 1 com quatro CS0246 por RacPatrimonialPeriodContinuity
  inexistente. Guarda 9369412/9348492/9321524 KiB, CPU 3/0/15%, zero
  ações concorrentes, seis workers comprovadamente ociosos.
- GREEN Release, um nó, sem node reuse/shared compilation, sem novo restore:
  **47 aprovados, 0 falhas, 0 ignorados**, 426 ms, exit 0. Onze testes novos
  e 36 regressões em seis suites puras: continuidade, cash audit, simulação
  patrimonial, tesouraria, metas e exposição FX. Guarda 9708236/9694556/
  9693480 KiB, CPU 15/8/8%, zero ações concorrentes, seis ociosos. Nenhum
  processo encerrado.
- Fixture fictícia 2 meses: BRL saldo de abertura 1.500, contribuição 200,
  despesa 100, provento 50, saldo final 1.650, variação externa 150 (em
  unidades mínimas); USD abertura 300, contribuição 100, fechamento 400.
  Deslocamento artificial compensado de +100/-100 na abertura BRL de duas
  contas é recusado mesmo que cada mês feche isoladamente. Transferências
  internas 200 somadas e desacopladas da variação externa. Reuso de evidência,
  linha, transferência, falta/duplicação de mês, mês não conciliado,
  transferência cruzando partição e escopo estrangeiro futuro são recusados.
- Replays intramês, ordem invertida, cutoff inclusivo e evidência futura
  testados. Fixture fictícia de 12 meses: abertura 1.000, 12 contribuições
  de 100, fechamento 2.200, sem somar saldos; datas com offset -04:00
  canonicalizadas para UTC.

## Pendências

14.17/18 permanecem parciais: extratos/fills autenticados, eventos em trânsito
e estornos, ativos multiclasse e carteira real, prova de custódia e população
completa, persistência idempotente transacional, permissões e integração
operacional/Web, revisão independente e homologação PAPER. O contrato não
aloca, não movimenta, não recomenda e não habilita operação. Nenhuma
consulta a fontes externas, banco, conta real, credenciais ou serviço,
nenhum deploy, mudança de risco ou publicação.