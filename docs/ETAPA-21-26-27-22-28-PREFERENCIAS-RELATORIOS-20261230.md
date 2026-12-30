# 21.26, 21.27 e 22.28 - Preferencias e previa do relatorio ficticio

RacSyntheticExecutiveReportPreferences permite selecionar frequencia diaria, semanal, mensal, trimestral ou anual, quantidade de periodos fechados e categorias distintas do relatorio. A demonstracao existente usa a mesma previa em codigo, preservando o pacote padrao mensal de duas janelas. Quando ha fontes correspondentes, o pacote contem somente periodos e categorias escolhidos; quando falta um periodo, o pacote integral e indisponivel, sem taxas ou valores inventados. O calendario permite previa de frequencias sem dados. Nenhum agendamento, disparo, persistencia ou alteracao de runtime.

RED: classe ausente CS0234. GREEN: 99/99 .NET (9 novos), 8/8 Web, total 107/107, zero falhas/ignorados. Validado pacote mensal de uma janela e duas categorias, custos ficticios 98,76 e contagem zero conhecida; periodo faltante bloqueia exportacao; quatro outras frequencias sem fontes permanecem indisponiveis; selecao canonica e validacao.

Limite: preferencias em memoria por chamada de codigo, sem controle na pagina nem armazenamento por usuario. O endpoint existente continua fixo. Dados operacionais, autentica sessao real, entrega de notificacoes e homologacao independente pendentes.
