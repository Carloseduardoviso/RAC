# 11.03 - Cobertura declarativa de corretoras

Base fe283d7, 2026-12-28. Requisito original ETAPA-11-MULTIATIVOS.md: cadastro Web de corretoras tradicionais e contas, capacidades/adaptadores, controles e homologacao. O cadastro Web existente lista provedores, capacidades declaradas/registradas e metadados; somente adaptador publico PAPER registrado e apresentado na selecao existente. Provedor declarado sem adaptador nao equivale a cadastro disponivel, conta conectada ou integracao B3.

Incremento exclusivamente de apresentacao: mostra contagem de declaracoes por provedor/ambiente, referencias publicas PAPER registradas e zero homologacoes operacionais confirmadas no contrato atual. A contagem fica vazia durante recarga/erro; catalogo vazio confirmado tem zero declaracoes. Nao altera criterios de selecao, registro, API, sessao, autorizacoes, cofre, persistencia ou adaptadores.

Ensaio DOM em worktree destacada: baseline 4/4; RED 4 aprovados/2 falhas esperadas por falta de contagem; GREEN 6/6 (2 novos), exit 0. Fixtures incluem candidato EXEMPLO_B3 declarado sem adaptador, que aparece somente no catalogo e nao na selecao, e catalogo vazio. Fetch simulado, sem acesso a rede, contas externas ou banco operacional. Testes anteriores preservados.

Permanece parcial: fontes/licencas oficiais, cadastro e adaptadores tradicionais efetivos, custodia, verificacao independente, integracao operacional. Nenhum deploy, ordem, alteracao de risco ou ativacao.
