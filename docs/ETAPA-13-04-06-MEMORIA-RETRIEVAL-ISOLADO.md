# Etapa 13.04–06 — plano de integração consultiva da memória e pesquisa local

Base: edf488f. Trabalho isolado. Nenhum serviço, banco ou modelo acionado.

## Escopo e lacunas

- 13.04: a política RacCollectiveMemoryReview já exige três líderes, pareceres
  distintos e não autoriza trading; RacScientificReviewConsensus informa somente
  consenso documental não verificado. Falta atrelar a memória selecionada ao
  mesmo identificador e digest de origem, com veto de risco e divergência.
- 13.05: RacBrainKnowledgeGraph e RacCognitiveMemoryConsolidation já particionam
  e projetam metadados, não autenticam conteúdo ou permissão. Falta relacionar
  declarações de embedding a origem, identidade, vigência e modelo fixo, e
  selecionar referências por similaridade.
- 13.06: ResearchAbstractUsagePolicy já exige escopo do resumo e licença
  CC0 exata; CC BY depende de revisão de atribuição. Falta exigir a mesma
  condição no fluxo de recuperação. Não admitir texto livre no contrato ou
  encaminhar documentos a prompts. Este controle estrutural não prova a
  detecção semântica de injeções nem autenticação da licença.

## Incremento aprovado para desenvolvimento

Criar RacScopedKnowledgeReview como composição interna consultiva da camada
Infrastructure, sem DI/endpoint ou leitura externa. Entrada de metadados
pré-autorizados e vetores declarados; filtro exato por escopo antes de quaisquer
validações internas; orçamentos de entradas, dimensionalidade e quantidade
de referências. Selo SHA256 canônico liga a declaração do documento, licença,
modelo e vetor. Validação da origem usa os projetores de grafo e memória
existentes, não cópias. Cada documento requer proveniência atual RESEARCH,
memória FINANCIAL/SCIENTIFIC de base EVIDENCE e o mesmo digest, com revisão
documental dos três líderes ligada ao documento, memória e digest. Dissent,
conflito, invalidade, expiração, licença não comprovada estruturalmente,
ambiguidade ou falta de evidência bloqueiam toda a seleção no escopo. Vetores
finitos, limitados e não nulos, mesmo modelo/dimensão; ranking por similaridade
de cosseno em ppm com desempate ordinal e limite explícito. A saída é um
conjunto de RacPromptClaimReview.Source com referências, hash e vigência, não
texto livre, vetores, licença, nomes de revisores ou aprovação. Selo de
contexto vincula a seleção declarada. Nenhum resultado afirma semântica,
direito de uso, origem, autorização, modelo, promoção ou negociação.

Testes primeiro: ordenação, replay, conflito, copy-on-seal, isolamento,
proveniência, validade, bloqueio de veto, ambiguidades, licença, vetores
inválidos/diferentes e nenhum contexto diante de similaridade não positiva.
Executar RED esperado tipo ausente; implementar; GREEN direcionado e
regressões RacBrainKnowledgeGraph, RacCognitiveMemoryConsolidation,
RacCollectiveMemoryReview, RacScientificReviewConsensus,
ResearchAbstractUsagePolicy e MasterArchitectureGuard.

## Não concluído por este incremento

Não existe geração efetiva de embeddings, armazenamento vetorial, RBAC por
consulta, revisão autenticada, verificação de direitos da fonte, recuperação de
trechos, RAG semântico nem integração operacional do contexto com Ollama/Ana.
Não publicar como conclusão integral 13.04–06. Sem rede, modelo, banco,
migração, dependência, consulta privada ou ordem financeira.

## Evidências executadas (23/12/2026)

- RED: PID 36092, guard CPU 47/6%, RAM 9687012/9690480 KiB, restore offline
  cache NuGet exit 0; compilação do teste falhou CS0246 pela ausência do
  contrato RacScopedKnowledgeReview, exit 1, conforme esperado.
  Log stage13-knowledge-review-red.log.
- GREEN: PID 25716, guard CPU 35/75%, RAM 9666304/9598012 KiB; Release,
  sem restore, -m:2, MaxCpuCount=1. 58/58 aprovados, zero falhas,
  zero ignorados, exit 0, duração 1s xUnit. 17 novos casos e 41 regressões
  (grafo, consolidação cognitiva, revisão coletiva e científica, licença e
  arquitetura). Apenas avisos preexistentes fora deste escopo (University
  CS8620 e InstrumentCatalog xUnit2031).
  Log stage13-knowledge-review-green.log.
- Novo componente RacScopedKnowledgeReview cria selos SHA256 canônicos de
  declarações e contexto; o digest liga a consulta, modelo, grafo,
  consolidação, referências selecionadas e pareceres declarados. Resultado
  DECLARED_REVIEW_CONTEXT indica somente consistência estrutural.
  OriginVerified, AuthorizationVerified, LicenseVerified,
  EmbeddingModelVerified, IndependentReviewVerified, SharingAuthorized,
  ExecutionAuthorized, TradingAuthorized e PromptActivationAuthorized são
  sempre false, ExternalTokens=0. Não há conteúdo livre nem autorização no
  retorno.
- Nenhuma ação operacional, persistência, consulta externa, uso de LLM ou
  alteração de comportamento de risco. Ainda faltam autenticação de
  evidências/revisores, RAG semântico integrado, armazenamento e ACL vetorial,
  verificação de direitos e origem das fontes. Subetapas 13.04–06 parciais.
