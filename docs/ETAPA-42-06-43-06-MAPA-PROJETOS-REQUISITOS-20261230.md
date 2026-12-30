# 42.06 e 43.06 - Mapa de projetos do backlog de requisitos

MasterRequirementProjectMap reutiliza MasterGapBacklog e o grafo literal de um commit fixo para ligar caminhos de codigo e testes de cada ID ao projeto que os contem. Reutiliza a resolucao de diretorio do mapa de capacidades. Mantem caminhos fora do grafo explicitamente sem vinculo, sem presumir ausencia de codigo. Agrupa IDs por projeto e separa codigo, teste e dependencias do projeto. Nao confunde mapeamento documental com dependencia efetiva do requisito, execucao de teste, comportamento ou homologacao.

RED: classe ausente CS0234. GREEN: 18/18 testes (6 novos, 12 regressao de capacidades e impacto), zero falhas/ignorados. Consulta real duas vezes: mapa-projetos-requisitos --commit a404ff7a201f1ec0d4728286e3d77f6ab21257aa, digest reprodutivel.

| Indicador | Resultado |
|---|---:|
| IDs processados, unicos | 534 |
| Pelo menos um projeto de codigo | 533 |
| Todos os caminhos de codigo ligados | 530 |
| Pelo menos um projeto de testes | 534 |
| Todos os caminhos de testes ligados | 534 |
| Caminhos de codigo distintos fora de csproj | 6 |
| Caminhos de testes fora de csproj | 0 |

Quatro IDs tem scripts fora do grafo (32.04, 33.05, 33.06, 44.10). Somente 32.04 nao tem projeto C# de codigo vinculado, pois seu mapeamento de codigo utiliza scripts. Esses scripts nao foram movidos ou executados. Isto nao implica requisito sem implementacao.

- Grafo SHA-256: 5433AA555DE108F0A7A04A1D4C78334F8B9BC0FFB52588D241BD762E5038F41F
- Mapa SHA-256: BB07877E8D76EC44ACAB447092736440FFDA721DFE57052DA86C2B6084A98A5E

Limite: referencias do checkout atual e grafo do commit indicado, sem verificacao de que o mapa documental pertence ao commit. Sem dependencia por funcao, atribuicao real, estimativa, teste por requisito ou homologacao. Nenhuma alteracao de operacao.
