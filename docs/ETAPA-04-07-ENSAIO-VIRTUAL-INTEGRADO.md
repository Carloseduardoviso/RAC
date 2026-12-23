# Etapas 04.16/04.17 e 07.19 - ensaio virtual integrado

Data 2026-12-23. Base 0beddb3. A pedido do coordenador, ampliar o ensaio tecnico sem aguardar as coletas reais. Somente testes e dados declarados em memoria, sem usar ou alterar o RAC_Isolated, LocalDB, relogio, candidato congelado, criterios, agendamento, ordem, saldo, risco ou credenciais.

## Lacuna tecnica e escopo

Os ensaios anteriores ja cobrem cada componente: replay retrospectivo real publico dos seis meses fora da matriz, 12 replays / 20 testes aprovados, resultado cientifico RESEARCH_REJECTED (tres trades por custo); validacao de janela, revisao, conciliacao, lineage e captura tecnica. O caso positivo de PaperStrategyLineageTests tinha 12 registros V2 declarados e 31 amostras simuladas; PaperCaptureLineagePreflightTests cobria apenas captura sem trades/revisao. Faltava ligar ambos os checks pelo mesmo manifesto, frames bruto/declarado, referencia e ledger final. Este ensaio reusa fixtures existentes com dois controles integrados, nao inventa resultado de replay do motor nem reproduz estrategia de mercado.

## Ensaio positivo hipotetico

- Seis meses virtuais Jan-Jun/2027, dois niveis de custo por mes, 12 registros de controle declarados em memoria. No fechamento virtual de cada mes, 2/4/6/8/10 registros continuam VALIDATION_PENDING; somente 12 registros no asOf virtual 01/07 alcançam HUMAN_REVIEW_REQUIRED. Mesmo 12 registros hipoteticos em asOf explicito antes da janela continuam VALIDATION_PENDING. Nao altera relogio do host, prazo, coletor nem registros prospectivos.
- O gate real de aprovacao recusa a declaracao de revisor sem autenticacao/autoridade. O bundle de revisao usado pelo checker de lineage e uma declaracao de fixture apenas; nao gera recibo autenticado nem aprovacao humana. IDs/hash e dados pertencem ao teste, nunca a base real.
- Captura virtual em memoria com 39 frames/ciclos declarados, 31 amostras finais progressivas (30 min), inputs e manifesto encadeados, 2 fills ficticios (1 fechamento com conciliacao positiva), zero ordem REAL/Testnet e posicao final vazia. Resultado integrado DECLARED_CAPTURE_AND_LINEAGE_REVIEW_REQUIRED, CaptureVerified=true, identificador de run vinculado. Homologated, OrderPlacementEnabled, IndependentEvidenceAuthenticated, AnchorAuthenticated e ImplementationEquivalenceProven permanecem false. Nao prova execucao do motor, equivalencia, custodia, retorno real ou operacao sustentada.

## Controles negativos

- Seis meses x dois custos de controle rejeitado, tres trades por custo, zero meses positivos e fator de lucro insuficiente, hashes recalculados apenas para desafiar a barreira. Classificador RESEARCH_REJECTED e preflight REVIEW_NOT_ELIGIBLE.
- Sem revisao: RESEARCH_APPROVAL_REQUIRED; referencia faltante: LINEAGE_INCOMPLETE_OR_MISMATCHED; trava terminal: CAPTURE_CONSISTENT_RISK_BLOCKED. Todos sem permissão, sem hash de run aceito, mesmo com captura consistente quando aplicavel.
- Ensaios inteiramente locais; nenhuma identidade autenticada, nenhum resultado ficticio inserido no cronograma como aceite, nenhuma conexao com mercado ou persistencia de evidencia V2.

## Resultado verificado

- 23/12/2026, PID30164, guard CPU15/4%, RAM8,35 GiB, zero builds ativos; restore somente cache NuGet local exit0; Release -m:2 serial. 48/48 testes aprovados, zero falhas/ignorados, suite 5,6724 s, DOTNET_EXIT=0. Dois novos testes integrados em PaperStrategyLineageTests.Virtual.cs, aprovados em 207ms e 188ms; 46 regressoes de janela/gate/classificacao/recomendacoes/arquivo/revisao/promotion/ledger/readiness/capture/lineage. Teste SQL de API e testes live excluidos; nenhum DB criado. Log stage04-07-virtual-rehearsal-20261223.log.
- Alteracao apenas nos testes e este documento, sem codigo de producao; o contrato passa sem modificar limites ou julgamentos. Resultado tecnico de ensaio aprovado, nao homologacao. 04 continua 15/17; 07 continua 19/20. Proxima coleta genuina preservada (05/02/2027 para janeiro encerrado), resultado real da janela Jan-Jun apenas apos 01/07/2027 e sujeito a revisao independente. O retrospectivo negativo permanece intacto.
