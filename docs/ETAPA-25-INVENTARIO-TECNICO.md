# Etapa 25 - memoria cognitiva: inventario e aceite tecnico

Base 439aa17f54121094ce2188b1cea7fdeb4dc64c8d. Fonte ETAPA-24-43-PLANO-DIRETOR.md, RAC-MASTER-INVENTARIO.md (25.01-25.06). Dependencias de referencia 15,20,23. Escopo isolado, fixtures sinteticas, sem uso de memoria real.

| Requisito | Reutilizacao e lacuna | Aceite mensuravel restante |
|---|---|---|
| 25.01 | RacBrainKnowledgeGraph (15) ja projeta grafo declarativo com escopo, origem, digest e validade. Nao duplicar. Graphify nao integrado. | Provar adaptador autorizado offline, proveniencia da fonte e reconstruibilidade; nenhuma instalacao nesta entrega. |
| 25.02 | RacIndividualMemoryReader (episodica), ResearchKnowledgeStore (semantica), RacTaskLifecycle (procedural), ledger e reconciliacao (financeira), ResearchFailureDiagnostics (corretiva), ResearchExperimentCatalog (cientifica). Incremento implementado: categoria tipada e base de alegacao, sem novo armazenamento. | Seis categorias aceitas por testes, evidencia/hipotese distintas; mapeamento autenticado de fonte e regras de classificacao dos seis tipos ainda pendentes. |
| 25.03 | RacBrainKnowledgeGraph deduplica envelopes/nodos e conflitos estruturais. Incremento implementado: consolidacao por proposicao (categoria, assunto, predicado, valor em hashes), divergencia de valor atual, origem sem multiplicacao e janela temporal; nao e deteccao semantica NLP. | Testar repeticao, alias, conflito, expiracao, futuro e hash adulterado; depois integrar fonte e politica autorizada de retencao/correcao. |
| 25.04 | RacAnaMemoryAwareAdvisoryCycle, RacCollectiveMemoryReviewStore e grafo 15 conectam revisoes e metadados. | Cadeia fonte/revisao/decisao independente, medicao de influencia sem causalidade inferida, auditoria e rollback. Nenhuma promocao automatica. |
| 25.05 | RacCollectiveMemorySourceVerifier, RacCollectiveMemoryAuthorizationInspection, RacCollectiveMemoryReader e RacIndividualMemoryReader preservam fronteira de acesso; grafo nao concede acesso. | Recuperacao autorizada e teste adversarial de compartilhamento, ACL de fonte, abstencao e destilacao validada; nao ler nem compartilhar dados reais. |
| 25.06 | Este inventario distingue criterio tecnico e operacional; sem marcar checklist mestre. | Responsaveis/estimativas aprovados, evidencias de integracao isolada, restauracao, latencia, seguranca e homologacao sob protocolo proprio. |

## Contrato tecnico implementado

RacCognitiveMemoryConsolidation e uma projecao deterministica de metadados previamente autorizados para uso local. Reusa RacBrainScope; aceita escopo AGENT/DEPARTMENT exato, identidade GUID de declaracao e hashes SHA-256 opacos de assunto, predicado, valor e origem. Nao recebe texto livre de memoria, documentos, credenciais ou saldos. Os seis tipos sao etiquetas declaradas, nao classificacao semantica comprovada. Base EVIDENCE significa alegacao que se declara apoiada em evidencia, nao autenticacao; HYPOTHESIS permanece hipotese. Nunca inferir permissao, autenticidade, promocao, execucao, risco ou negociacao.

Recalcular hash canonico da declaracao com datas UTC e esquema versionado; rejeitar digest divergente e validade temporal incorreta. Uma identidade com declaracoes conflitantes e excluida; um valor divergente atual para a mesma chave de proposicao impede consolidacao mesmo se maioria de fontes concorda. Repeticoes e alias da mesma origem nao contam como origens independentes; evidencia e hipotese permanecem separadas, origem comum conta uma vez. Nenhuma relacao causal, inferencia semantica ou verdade decidida automaticamente.

Escopo alheio e filtrado antes de validacao/relato; consumidor precisa autenticar e autorizar as fontes antes de chamar. Hashes nao sao anonimização e nao tornam dados sensiveis seguros para publicacao. Nao expor em endpoint nem persistir a projecao sem projeto de autorizacao/retencao. Nao ampliar ACL existente. Nao altera SQL, schema, credenciais, runtime, politicas de risco, ordens ou ambiente PAPER/REAL.

## Evidencias

- RED: 11 casos escritos antes do codigo; Release CS0246 (RacCognitiveMemoryEnvelope inexistente), DOTNET_EXIT=1. CPU 34% e 22%, RAM 9,68 e 9,94 GiB.
- GREEN: Release -m:2, 28/28 aprovados, zero falhas/ignorados, DOTNET_EXIT=0, tempo total reportado 7,983 s. Inclui 11 casos novos e 17 regressoes de RacBrainKnowledgeGraph, RacCollectiveEvidenceClassification, RacCollectiveMemoryReview e RacCollectiveMemoryAuthorizationInspection. Guard aguardou CPU 96% cair para 43% e 13%, RAM 9,25 e 9,22 GiB.
- Logs stage25-cognitive-red-20261222.log e stage25-cognitive-green-20261222.log. Nenhum SQL, schema, API/worker, integracao Graphify, memoria real, segredo, ordem financeira, alteracao de risco ou ativacao.
- Limites: ate 10.000 envelopes de entrada e validade maxima de 366 dias; datas normalizadas UTC. Hash e conjunto de valores indicam integridade da declaracao, nao sua verdade, independencia de fontes ou identidade autenticada. Colisao de ID entre declaracoes validamente seladas elimina a identidade mesmo com uma declaracao stale. A mesma origem pode aparecer nas duas bases e a contagem distinta e uniao; nao e evidencia independente.
- Incremento parcial 25.02 e 25.03; nao homologado e nenhuma subetapa integralmente concluida. Suite global nao executada nesta worktree. Restam adaptadores/integracao das seis fontes, proveniencia real, governanca de retencao, Knowledge DNA causalmente avaliado, recuperacao/destilacao autenticada, controles operacionais e homologacao isolada.
