# Etapa 15.21/22/05 — comparação consultiva de grafo literal Git

Incremento técnico local: compara duas versões imutáveis do grafo de projetos da etapa 15.03. Não é homologação integral de nenhuma subetapa.

## Contrato
CLI: comparar-grafo-projetos --base <sha40> --alvo <sha40>. Gramática exata, ambos SHA-1 completos em minúsculas validados antes de buscar raiz local. Sem refs, branches, checkout, imports, MSBuild, fontes de código, arquivos privados, egress ou alteração de estado operacional. Reutiliza a projeção limitada MasterProjectGraph e MasterPinnedGitMetadata, com leitor único, prazo global de 20 segundos para a comparação e limite agregado de 32 MiB de stdout/stderr dos subprocessos Git (incluindo ambas as projeções). Permanecem limites de árvore e blobs individuais, modos Git, escopo de projeto e limpeza própria. Mesma SHA reusa primeira projeção.

Se ambos snapshots são completos e literais, apresenta digests respectivos vinculados a commits, arestas adicionadas/removidas em ordenação determinística e endpoints diretamente afetados. Diferença de digest de commit não implica mudança na relação. Inverter a ordem inverte adições/remoções; não comprova ancestralidade nem impacto em runtime. Política de conjunto fixo de projetos: descoberta/diferença de nós desconhecidos exige revisão, não inferência. Falha fechada se qualquer origem incompleta ou não literal, digest nulo nos dois lados e nenhuma aresta ou projeto parcial, status INCOMPLETE_COMPARISON, exit 2. Entrada inválida exit 1. AncestryVerified, RuntimeImpactVerified, DeploymentAuthorized e TradingAuthorized sempre false.

## Evidências
RED Release: adição de quatro testes ao novo consumidor antes de implementar; restore local exit0, CS0103 esperado por classe MasterProjectGraphCompare inexistente, exit1.
GREEN Release: 30/30 aprovados, exit0, guard CPU20/12, RAM9,58 GiB, inclui quatro testes novos, cinco testes anteriores de grafo, dependências e arquitetura. Cobertura: commits diferentes sem mudança de grafo, alteração literal e inversão, mesma SHA, ordenação e determinismo, gramática/seletores inválidos, metadados desconhecidos e condicionais sem divulgação parcial. Build com dois avisos anteriores fora do escopo, sem falhas. Não há prova de saturação real da quota global nem de execução em sandbox sem egress.
CLI compilada executada em commits reais locais:
- Base 630b795c3e38b187f6e70f678aa4c6d690b9fdf7, digest 0BC9F473237F3A3ED130A9497B76E490E4CC348C7B3041FCE2CAB9807C655BAC;
- Alvo f749d7b7e4468d526769c5277ad42aa151722ce0, digest 862ABF13118DC632208154C31BF7B0FA6D418DA6FBDE191B13301FD6B40D379A;
- exit0, UNCHANGED_LITERAL_GRAPH, 0 adições/remoções/projetos afetados, quatro flags false.
- Alvo inexistente SHA de zeros: INCOMPLETE_COMPARISON exit2, zero arestas/projetos em ambos lados e ambos digests nulos.

Sem alteração ao cronograma de aceite, jobs automáticos, histórico persistido, eventos, UI de impacto, causalidade, Graphify, publicação ou operação financeira. Restam mapeamento de código, API e schema por commit, proveniência autenticada, atualização incremental e homologação integrada.