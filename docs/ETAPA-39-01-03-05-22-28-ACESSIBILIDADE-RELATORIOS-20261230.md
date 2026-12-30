# 39.01, 39.03, 39.05 e 22.28 - Acessibilidade nas paginas de revisao e relatorios

Incremento de HTML/CSS em scientific-review.html e executive-report-demo.html: atalho de teclado para main focalizavel, navegacao nomeada, foco visivel, alvos de toque de pelo menos 44 pixels e layout responsivo. Regioes de status da revisao cientifica anunciam a mensagem atomica. Sem alteracao de JS, APIs, sessoes, autorizacao, formularios ou flags.

RED no Edge real: 0/2 testes (revisao sem main e portal sem foco do main). GREEN: 2/2 browser em 320x640, 390x844 e 1366x768; Tab/Enter reais, foco visivel, IDs unicos, sem overflow horizontal e alvo principal de 44 pixels. Servidor loopback exclusivo com GET ficticio da fila vazia; nenhuma decisao registrada, credencial ou API real. Perfil descartavel e acesso externo bloqueado.

Regressao: 17/17 Node aprovados (2 browser, 4 estaticos novos para o CI, 11 existentes), zero falhas/ignorados. Build RAC.Web Release: zero avisos e erros, 7 segundos.

Limite: verifica teclado e layout nas larguras testadas, nao representa instalacao PWA em telefone, leitor de tela, WCAG integral ou homologacao por perfis. Integracao operacional e demais paginas pendentes.
