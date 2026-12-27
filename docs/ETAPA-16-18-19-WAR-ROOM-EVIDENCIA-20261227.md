# Etapas 16.18–19 — War Room valida evidência antes da apresentação

Base auditada e validada: 38d7408ed0a44148a24935cdfdeab56f16987fe3.
Incremento do painel existente e de ETAPA-16-18-19-WAR-ROOM-TRIAGEM.md.

Falha: a página publicava os indicadores, cor de estado, tabela e instante
da consulta antes de aplicar as verificações de coerência/frescor do War
Room. Uma resposta inválida podia exibir OK ou "sem incidentes" em
contradição com a orientação de revisão manual; a cor anterior também
permanecia quando o conteúdo era limpo.

## Correção

- Validação única da forma e dos critérios existentes antes de renderizar:
  modo, ordens reais false, timestamp válido e máximo de cinco minutos,
  flags booleanas, contador, códigos conhecidos/únicos, severidade,
  status e correspondência de bloqueio PAPER, Testnet e revisões.
- Ao rejeitar evidência, manter os indicadores no marcador neutro,
  limpar tabela/cor, apresentar a orientação e o aviso genéricos de revisão
  manual. Durante consulta, aviso neutro. Erro de parsing/rede não exibe
  mensagem interna; preservar avisos específicos 401/403/503 existentes.
- Relatório validado mantém os mesmos códigos, textos fixos e textContent;
  mesmo GET read-only, nenhuma nova permissão, ação, regra financeira,
  autenticação, configuração operacional, controle ou endpoint.

## Evidência

RED Node VM, sem browser: guard CPU20/4/7%, RAM livre
10266760/10297460/10293800 KiB, ACTION0 e seis candidatos ociosos estáveis.
Exit1, onze asserções esperadas observadas (estado de evidência rejeitada
ainda visível). O filtro de saída do runner não preservou o resumo
integral do RED; não atribuir número adicional de falhas. A asserção
da limpeza foi ajustada ao marcador U+2014 já existente no HTML/JS,
não se alterou o comportamento esperado de rejeição.

GREEN Node VM: 17/17 aprovados (12 novos e 5 controles), sem falhas,
cancelados ou skips, TAP299,6594ms, exit0. Cobertura: dados antigos,
futuros, códigos desconhecidos, duplicados, severidade errada, bloqueio
PAPER/Testnet/revisões incoerentes, flag não booleana, contagem inválida,
status incompatível, falha HTTP e JSON nulo, remoção da cor anterior.
A tabela não publica mensagens/códigos de relatório rejeitado.

Regressão real Edge headless isolada: 1/1 aprovada, TAP1925,4478ms,
exit0, teclado/mobile 320/390/1366 e texto longo contendo marcação HTML
inofensiva. A fixture de acessibilidade agora utiliza incidente conhecido
e válido com timestamp atual, preservando as asserções de texto, layout,
foco e ausência de execução de script. Nenhum perfil de usuário,
credencial, API real ou rede externa foi utilizado.

Guard GREEN: primeira observação ACTION_PRESENT (sem execução), única
espera natural25s, CPU17/8/13%, RAM livre
10431824/10424588/10410492 KiB, ACTION0 e seis candidatos estáveis.
Antes do ensaio de navegador: zero perfis/processos da fixture.
Depois do teste aprovado: processo associado zero, uma pasta temporária
da própria fixture residual; wrapper encerrou exit1 exclusivamente por
essa limpeza pendente. A verificação independente confirmou o mesmo
diretório temporário por nomes Windows curto/longo, único perfil
recém-criado e ausência de pontos de reparse. Removida somente essa
pasta exata, resultado separado exit0, contagens finais 0/0. Não houve
nova execução de teste ou alteração de perfis existentes.

Total: 18 testes distintos aprovados (17 VM e 1 Edge).
Incremento técnico de apresentação segura, não encerra 16.18–19 ou a
etapa 16 integral. Fontes operacionais autenticadas, correlação de
incidentes, revisão humana, runbooks efetivos e homologação independente
permanecem pendentes. Nenhuma operação real; suite global não executada.
