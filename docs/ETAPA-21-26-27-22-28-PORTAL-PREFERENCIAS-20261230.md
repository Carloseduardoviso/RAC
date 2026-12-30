# 21.26, 21.27 e 22.28 - Interface de preferencias do relatorio ficticio

A pagina de preferencias oferece frequencia, quantidade de periodos (1 a 12) e as dez categorias. Consulta explicitamente a nova rota GET fixa do portal, preservando o endpoint anterior de download padrao. O parser converte a selecao declarada e a API reutiliza a previa existente; o resultado informa janelas disponiveis/faltantes e disponibiliza ZIP apenas quando completo. A rota usa a politica RacWalletOwner existente e o proxy dedicado de consulta; sem alteracao da politica, credenciais, dados operacionais ou estado financeiro. O navegador limpa o download ao alterar os filtros.

RED: tipo C# e modulo JS ausentes. GREEN: 81/81 .NET, 14/14 Node (8 novos .NET, 5 estaticos/funcionais JS, 1 browser), 95/95 total, sem falhas ou ignorados. Build Web sem erros/avisos. Edge em loopback usa Web Kestrel e backend ficticio que serve unicamente as consultas esperadas; selecao do ultimo mes e custo, transporte de bytes de teste, mudanca de frequencia invalida o download e janela semanal sem fonte nao oferece pacote.

Limite: logica real de geracao do pacote testada em memoria; transporte e tela com backend de fixture, sem sessao autenticada real ou consulta operacional. Preferencias nao persistidas, nenhum agendamento, notificacao, envio de relatorio ou homologacao independente.
