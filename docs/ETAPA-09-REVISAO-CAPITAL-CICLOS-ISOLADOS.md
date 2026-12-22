# Etapa 09 - Revisao consultiva de capital em tres ciclos isolados

Data: 2026-12-22. Base 99dcc8b. Sem ativacao do RAC_Isolated, credenciais, ordem real/Testnet, mudanca de risco ou deploy.

## Implementacao e seguranca

- RafaelPersistedCollectiveReview.Matches antes verificava somente avaliacao de capital agregado e UpdatedUtc; contagens de posicoes/fills, lucro realizado e LastCycleUtc divergentes ou ausentes/inadequados podiam produzir match indevido. Agora exige reconciliacao exata dos quatro campos e data de ciclo nao posterior ao relatorio, com tipos validos. Nao altera o ledger.
- RacAnaPersistedCapitalReview diferencia proveniencia historica da validade corrente: uma mensagem Carlos dentro da janela nao estende a validade da fonte Rafael citada. Se Rafael antecede a janela corrente, marca CAPITAL:RAFAEL_EVIDENCE_EXPIRED e RISK_REVIEW_REQUIRED; nao produz CAPITAL:PERSISTED_EVIDENCE_MATCHED. O historico fica preservado para auditoria. TradingAuthorized permanece false.
- Teste integrado usa worker real RacAnaAdvisoryWorker, DI da revisao consultiva opt-in, SQL LocalDB descartavel, TimeProvider controlado. Verifica PeriodicTimer de um minuto e janela de 15 minutos, sem esperar tempo real. Rafael publica relatorio sintetico usando leitura efetiva de capital do banco, Carlos recebe mensagem de revisao sintetica; nenhum parecer humano ou fonte operacional e presumido. ReviewRequestsEnabled e CarlosBatchEnabled false; nenhum executor de ordens iniciado.
- Tres ciclos t, t+1min, t+2min: Rafael tem 14, 15 e 16 minutos de idade; Carlos ainda tem 15 minutos no terceiro. Primeiros dois reconciliam evidencia e persistem somente um fingerprint, terceiro rejeita fonte expirada e revisa risco em nova linha. Carlos futuro excluido. Saldo PAPER 80, posicao e fill ficticios, trava de simulacao persistida ativa, mensagens e contagens de ordens/posicoes/execucoes/tasks conferidos por snapshot SQL antes/depois, inalterados; zero ordens e zero tasks.

## Evidencias

- RED Release, processo 17612, stage09-capital-red-20261222.log: 9 testes esperadamente falharam, exit 1, 44,0946 s. Oito casos unitarios retornavam match indevido; o ensaio SQL completou tres ciclos mas nao emitiu a rejeicao explicita da fonte expirada.
- Primeiro GREEN Release em paralelo, processo 25196, stage09-capital-green-20261222.log: 22/24 aprovados, 2 falhas, exit 1, 1,9139 min. Regressao SQL changed: timeout de conexao pos-login LocalDB; novo ensaio worker expirou espera de canal sob concorrencia. Não considerar essa rodada aprovada. Mudanca de teste: timeout de observacao iniciado apos preparar o banco (nao durante as migrations/seed) e execucao serial do xUnit.
- Reteste serial process 12276, stage09-capital-green-serial-20261222.log: 24/24 aprovados, 0 falhas, 0 ignorados, exit 0, 1,0357 min. Includes regressao de ciclos matched/changed/missing, ativacao opt-in, integridade de relatorios, worker e fingerprint.
- SQL novo teste [30 s]: ISOLATED_ANA_CAPITAL_CYCLE_OK cycles=3 virtual_minutes=0,1,2 window_minutes=15 duplicate_rows=0 advisories=2 expired_rafael_rejected=true future_carlos_excluded=true financial_state_unchanged=true. Banco exclusivo removido no finally.

## Limites de homologacao

O ensaio demonstra logica, idempotencia, validade temporal e isolamento de persistencia em LocalDB, nao a ativacao operacional, tres minutos de observacao real em servicos implantados, fontes reais, disponibilidade continuada, aceite humano ou autorizacao financeira. A etapa 09 permanece com homologacao operacional pendente. Nenhuma order, migration em ambiente operacional, configuracao de risco, secret, deploy ou push foi executada.
