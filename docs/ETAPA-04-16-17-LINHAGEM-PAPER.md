# Etapa 04.16/04.17 - Vinculo declarativo de estrategia, revisao e PAPER

Data do incremento: 2026-12-22. Escopo exclusivamente isolado, consultivo e sem autorizacao financeira.

## Lacuna e incremento

O diagnostico PaperStage04Readiness ja reconcilia lucro realizado, cadencia e seguranca do PAPER, mas os registros atuais de fill, posicao e monitoramento nao carregam identidade de estrategia. Uma carteira com PnL positivo nao confirma que o retorno pertence ao candidato posteriormente avaliado. A identificacao de um motor de pesquisa nao prova equivalencia com uma implementacao PAPER.

O novo PaperStrategyLineage recebe somente evidencias declaradas de uma unica estrategia e uma execucao virtual delimitada. Valida os seguintes elementos conjuntamente:

- Par exato de configuracoes normal/stress da pesquisa, preservando o catalogo e janelas oficiais V1/V2. Recalcula as duas identidades congeladas e valida os 12 registros pela integridade ja existente em IndependentResearchArchiveEvidence.Verify. Reconstroi a coorte conforme IndependentResearchReviewReader e confere o digest do parecer consultivo; reavalia os criterios do gate na data do parecer. A janela V2 segue janeiro-junho de 2027: nao houve antecipacao nem troca da janela. Uma pesquisa com tres trades por custo continua bloqueada mesmo com hashes consistentes.
- Identidade do run inclui UUID, instante inicial, freeze escolhido, digest da coorte/parecer, motor de pesquisa e versao/hash declarados da implementacao PAPER. Execucao anterior ao parecer, referencias repetidas, faltantes ou relativas a outra versao/run, registros fora da janela/simbolo e dados alterados sao recusados.
- Vinculo exige cobertura exata de todos os fills, posicoes e amostras fornecidos (IDs por categoria), digest do conteudo de cada registro e reconciliacao positiva do ledger do simbolo. Reusa o diagnostico de 30 minutos, sem confundir essa janela com duracao final de aceite da estrategia.
- Mesmo se os dados sinteticamente consistentes corresponderem, o resultado e DECLARED_LINEAGE_MATCHED_REVIEW_REQUIRED, com Homologated, OrderPlacementEnabled e IndependentEvidenceAuthenticated sempre false. Nao concede alocacao, ordem, desbloqueio, operacao PAPER ou promocao.

## Limites importantes

A verificacao e de consistencia declarativa; digest nao comprova origem independente da fonte, autenticacao/consumo real do parecer, correspondencia da implementacao com a estrategia de pesquisa, completude da extracao ou captura dos registros no instante dos eventos. Os 12 agentes do monitor representam saude geral do motor, nao desempenho de 12 estrategias homologadas. Os tipos de registro legados nao foram alterados, nenhuma migration ou endpoint foi criado; nao vincular retroativamente o historico por mero hash. A integracao posterior deve preservar a proveniencia desde a escrita, revisao independente e correlacao com snapshots completos, sem degradar guardas.

## Evidencia de desenvolvimento

- TDD RED: RAC-Stage04-RED.log, exit 1, CS0246 por ausencia do tipo PaperStrategyLineage.
- GREEN inicial: RAC-Stage04-GREEN.log, exit 0, 22 aprovados. GREEN final: RAC-Stage04-FINAL.log, exit 0, 24/24 aprovados (7 novos + 17 existentes, zero falhas/ignorados), incluindo teste SQL LocalDB descartavel preexistente; Release, -m:2, sem suite geral concorrente.
- O teste de janela usa datas futuras **sinteticas** em fixture, nao evidencias prospectivas executadas. O caso de 3 trades por custo testa rejeicao mesmo com coorte/parecer recalculados; nao afirma reproduzir ou substituir o estudo acelerado ja documentado no projeto.
- Sem ordens reais/Testnet, alteracao do risco, deploy, push, migration operacional ou acesso ao banco em operacao. Nenhum checkbox mestre alterado.
- Status preservado: 15/17 tecnicamente atendidas; 04.16/04.17 continuam pendentes de uma estrategia realmente qualificada, evidencia autenticada e ligada a versao desde a captura, PAPER sustentado e revisao formal independente. O incremento nao significa homologacao concluida.
