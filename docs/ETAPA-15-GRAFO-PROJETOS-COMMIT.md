# Etapa 15.03 — Incremento de grafo literal de projetos por commit

Status: implementado e testado localmente no escopo de ProjectReference literal. Não é homologação integral de 15.03, 15.02 ou da etapa 15.

## Consumidor e limites

- CLI: grafo-projetos --commit <SHA-1 hexadecimal completo, minúsculo> [--projeto <caminho canônico conhecido>].
- Consulta somente a árvore Git local fixada, não HEAD implícito, branch, revisão abreviada, checkout ou arquivos de trabalho. Não lê blobs de código, pacote, configuração privada ou extensão de build.
- Verifica commit e raiz. Enumera metadados restritos a paths definidos, com limite de 2 MiB/4096 entradas, 1 MiB por blob, 20 segundos de orçamento de leitura/processamento; falha fechada em metadados desconhecidos, links, gitlinks, encoding inválido e limites. ProcessStartInfo ArgumentList, sem shell, protocolos negados, configuração global/sistema e ambiente herdado de credenciais excluídos; não implica isolamento de rede comprovado por sandbox.
- Utiliza MasterArchitectureGuard (etapa 34) para XML e política de arestas; não executa MSBuild, imports, extensões ou hooks. Extensões: somente presença, não conteúdo.
- Resultado ordenado e digest SHA-256 do grafo integral vinculado ao commit. Consulta opcional mostra apenas dependências diretas e reversas do projeto, conservando digest integral. Sem inferir dependências transitivas, referências dinâmicas ou semântica de código. Metadados incompletos retornam zero nós/arestas e digest nulo; estado limitado explícito nas construções não avaliadas.
- Flags EvaluatedBuildGraphVerified, DeploymentAuthorized, TradingAuthorized são false. Sem API de escrita, promoção de autoridade, permissões, ordem, publicação ou alterações de banco. Scratch privado GUID; limpeza apenas de entradas próprias, sem remoção recursiva de conteúdo inesperado.

## Evidências

- RED: primeiro teste antes da implementação não compila (CS0103 esperado MasterProjectGraph inexistente).
- Primeira execução GREEN compilou, mas falhou ao remover objetos Git readonly de fixtures Windows. Correção do teardown de fixtures com verificação de links e atributos. Regressão final: 26/26 aprovados, código de saída 0, incluindo cinco testes novos e guard/inventário de dependências. Testes cobrem replay/dirty checkout, consulta direta/reversa, SHA inválido, paths e aliases, metadados desconhecidos, symlink de índice, conditional/extension e blob acima do limite.
- CLI compilada executada no commit 630b795c3e38b187f6e70f678aa4c6d690b9fdf7: LITERAL_GRAPH, 13 nós, 17 arestas, exit 0; consulta RAC.Application 4 nós e 3 arestas, exit 0, mesmo digest 0BC9F473237F3A3ED130A9497B76E490E4CC348C7B3041FCE2CAB9807C655BAC; três flags false.
- Build Release via dotnet test; regressão completa e integração na main sob coordenação. Não implantado.

## 15.02 — avaliação somente leitura do Graphify

Graphifyy 0.9.67 consta localmente, não executado nem instalado nesta rodada. Metadados Apache-2.0 e Python >=3.10. RECORD local: 239 registros, 236 arquivos verificados por hash+tamanho, zero divergências nesses arquivos, 1 sem hash e 2 fora do escopo não lidos (4.751.785 bytes). Isso não comprova procedência da distribuição nem segurança de dependências. Distribuição oficial versionada: https://pypi.org/project/graphifyy/0.9.67/#files ; SHA-256 do wheel publicado 99012b1ad247b1fbe3585e6c85aaa6fc64ef90e54e15e2b8fedea13458942b23, publicação commit 4c735618f3d56fd622c2049771584621c31ba9ff. Documentação versionada: https://github.com/Graphify-Labs/graphify/blob/v0.9.67/README.md .
O modo code-only documentado não substitui bloqueio de rede e minimização. Antes de qualquer uso, autorização separada, verificação de wheel e dependências/licenças/vulnerabilidades, execução em sandbox sem egress e sem credenciais, fonte sintética allowlisted, sentinelas de exclusão, sem hooks/MCP/watch/integração automática, verificação do resultado e tráfego zero. Ainda pendente; não houve leitura de código pelo Graphify. Não há evidência de grafo semântico, de APIs, schema, análise de código, ou integração Graphify operacional homologada.