# Etapa 04.16/17 - Preflight integrado de captura bruta e linhagem

Base 866193e. Documentos anteriores 04-16-17-LINHAGEM-PAPER, 04-16-17-CAPTURA-ISOLADA, 04-DESENVOLVIMENTO e 07-VALIDACAO-PROSPECTIVA-V2: 15/17 historicos atendidos; homologacao continua pendente. V2 janeiro-junho/2027 congelada, 0/12 de evidencias no preflight documentado; retrospectivo acelerado RESEARCH_REJECTED (3 trades por custo). Nao alterar janelas, criterios, dados, risco ou aprovacoes.

## Lacuna tecnica

PaperExecutionCapture.Verify recebe digests de inputs fornecidos, nao seus dados brutos. PaperStrategyLineage.Evaluate recebe run, fills, posicoes e monitores separadamente; a chamada nao exige que sejam a mesma captura. Contratos separados nao comprovam vinculacao desde a coleta. Este incremento propoe uma unica entrada consultiva:

1. Conferir run/manifest/head/versao/implementacao/risco contra ancora **declarada** pelo chamador, separada do bundle. A ancora nao autentica custodiante, instante ou fonte.
2. Recalcular digest de cada input a partir de candles e corpo de cotacao bruto declarados, usar UTF-8 estrito (sem alias de surrogate invalido), validar candles fechados ate o ciclo persistido ou, em bloqueio, observacao da transicao. O corpo nao comprova origem nem representacao de resposta HTTP real.
3. Reusar PaperExecutionCapture.Verify no transcript completo, impedir truncamento/mutacao, risco bloqueado preservado. Nao aceitar prova observada depois da avaliacao; ciclo persistido nao pode ser futuro nem regredir ou sumir, mesmo se conta bloqueada. O snapshot terminal e copiado privadamente e esta mesma copia passa pela verificacao da captura e serve a linhagem.
4. Somente com revisao de pesquisa existente, construir Run a partir do manifest verificado e usar **exclusivamente** fills/posicoes/monitores do ultimo snapshot verificado ao chamar PaperStrategyLineage.Evaluate. Referencias de linhagem declaradas sao verificadas pelo gate existente, nao criadas automaticamente. Sem revisao, RESEARCH_APPROVAL_REQUIRED; sem identidade/dados/continuidade validos, bloqueio.
5. Homologated, OrderPlacementEnabled, IndependentEvidenceAuthenticated, AnchorAuthenticated e ImplementationEquivalenceProven sempre false. Nenhum recibo, lucro, pesquisa independente ou continuidade e fabricado.

## Limites

Nao substitui captura atomica, custodia autenticada e persistencia, verificacao independente do algoritmo equivalente, dados reais prospectivos ou operacao PAPER sustentada com estrategia qualificada. Nos testes novos a captura e sequencia declarada em memoria sem fills, lucro, aprovacao ou chamada externa. Nao tocar banco RAC_Isolated/V2, risco, servicos, schema, Program, credenciais ou ambiente operacional. Regressao aproveita testes LocalDB descartavel existentes; nenhuma ordem REAL/Testnet ou implantacao.

## Evidencias

- RED inicial: CS0234/CS0246 tipo ausente, DOTNET_EXIT=1, RAC-Stage04-Preflight-RED.log.
- GREEN inicial Release: 13/13, 4 novos +9 regressoes (inclui captura SQL descartavel), exit 0, RAC-Stage04-Preflight-GREEN.log.
- RED hardening comportamental: 4/5, 1 falha esperada, estado bloqueado com LastCycleUtc futuro foi aceito como captura consistente bloqueada; exit 1, RAC-Stage04-Preflight-HARDEN-RED.log. Corrigido exclusivamente no preflight para impedir ciclo futuro/regressivo; nenhum criterio externo alterado.
- GREEN final Release: 14/14, 5 novos +9 regressoes, zero falhas/ignorados, 8,0564s, DOTNET_EXIT=0, RAC-Stage04-Preflight-FINAL.log. Guard CPU 63%/51%, RAM livre 8,56/8,52 GiB, sem testhost na partida. Unico teste SQL de execucao usa LocalDB exclusivamente descartavel RAC_PAPER_LINEAGE_TEST_GUID; suite integral nao iniciada.
- Testes novos usam conta declarada sem lucro/trades, rejeitam troca de manifest/head/risco/run, mutacao de snapshot, cotacao bruta divergente, candles futuros mesmo rehash, alias UTF16, prova futura, ciclo futuro bloqueado e pesquisa incompleta sem recibo; captura valida sem revisao permanece RESEARCH_APPROVAL_REQUIRED.
- Checklist permanece 15/17, sem homologacao adicional. Nenhuma evidencia V2 criada/alterada, nenhuma consulta externa, credencial, ordem real ou Testnet, deploy, migration operacional ou push.
