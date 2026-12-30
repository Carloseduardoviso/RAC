# Primeiro lote das sete frentes isoladas RAC - 30/12/2026

Base 3e01e778. Cinco worktrees distintas para desenvolvimento, CI e auditoria acompanhados separadamente. O lote amplia evidencia parcial, nao encerra integralmente as frentes ou as etapas.

| Frente | Entrega isolada | Ensaios |
|---|---|---|
| 1 CI e qualidade | CI #1163, #1165 e #1166 aprovados, 30 passos cada; #1164 falhou em sessao de teste University (HTTP 500, 3584 passaram, 16 ignorados, 1 falhou); reteste local 1/1, causa nao reproduzida. | Aguardar CI do lote; nao desativar testes. |
| 2 Etapa 08 | Curriculo e revisao de recapacitacao por coorte ficticia, 08.16.16/16.03/16.08. | 28/28, 5 novos |
| 3 Etapas 10-12 | Cadastro e extratos ficticios reconciliados por carteira e moeda, 11.11/35/36/44/45/48. | 42/42, 6 novos |
| 4 Etapas 13-16/25 | Projecao de arquivo ficticio no grafo Brain, 15.04/15.19/20.15/25.01/25.05. | 38/38, 6 novos |
| 5 Etapas 17-23 | Oito indicadores de revisao de propostas no relatorio de risco, 22.14/21.26/21.27/22.28/39.01/39.05. | 135/135 .NET, 5 novos; 25/25 Node |
| 6 Etapas 24/26-44 | Consulta local do cronograma documental na Web, 38.03/39.03/39.05. | 31/31 Node, 6 novos; 1/1 Edge real (novo) |
| 7 Auditoria | 44 etapas, 534 IDs unicos, matrizes sem divergencias; 36 IDs com dependencia externa (35 tambem tecnicas). | Auditoria inicial, nao final. |

Integracao conjunta: 243/243 .NET direcionados sem falhas/ignorados, 5 avisos preexistentes; suite frontend 71 aprovados, zero falhas, 2 opt-in ignorados (73 total). 29 novos testes no total e 22 IDs com evidencia parcial ampliada. Os ensaios de cada frente se sobrepoem; nao somar os totais isolados com a regressao consolidada.

Situacao preservada: 532/534 com evidencia parcial; 22.21/22.22 avaliacao independente defensiva pendente; 2 checkboxes historicos marcados e 0 homologados no avaliador. 8 etapas encerradas em escopo tecnico comprovado; 36 parciais. Nenhuma promocao de checklist ou aceite. O encerramento tecnico depende de integracao representativa e criterio por ID; validar separadamente os gates externos. Sem mudancas operacionais, credenciais, permissoes, autorizacao financeira, deploy ou migrations.

- Consulta do cronograma local: ensaio Edge headless 1/1 aprovado, selecao real do JSON 534 IDs e viewports 320,390,1366; sem upload.
