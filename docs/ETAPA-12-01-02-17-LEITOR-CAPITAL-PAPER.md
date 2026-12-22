# Etapa 12.01/12.02/12.17 — leitura de capital PAPER reconciliado

Base b0dc789. Escopo: ligacao read-only do ledger PAPER persistido ao motor existente RacCapitalReinvestmentPlanning e DTO para futura apresentacao. Nao criar rota/API, DI, schema, migration, painel operacional, decisao financeira ou novos calculos de rentabilidade. Reutilizar PaperLedgerAssessment, RacCapitalReinvestmentPlanning e tesouraria existente. RafaelCapitalReader continua fornecendo snapshot agregado aos agentes; RacStrategyService continua seu diagnostico original. Novo componente usa repositorio existente e reconcilia pares; nao duplica calculos de 14/35.

## Desenho

RacPaperCapitalReinvestmentReader interno na Infrastructure, recebe IDbContextFactory<RacDbContext> explicitamente, nenhuma autoativacao. Transacao unica Serializable, consultas AsNoTracking de conta, posicoes e fills. Ledger PAPER nao possui FK de conta: exige exatamente uma conta id=1, nunca oculta conta adicional nem agrega outra conta. Limite de fills MaxFills+1 e posicoes RacMarketSymbols.Supported.Length+1, sem metricas de prefixo truncado; timestamps da conta/fills/posicoes devem ser consistentes com snapshot e asOf, frescor validado. Nao utilizar registros futuros, conta ausente/ambiguamente atribuida, dados invalidos ou ledger inconsistente como fonte de lucro.

Sem extrato declarado, DTO sinaliza TREASURY_EVIDENCE_REQUIRED e nenhum plano; nao fabrica extrato, reserva ou compromisso a partir do caixa. Com declaracoes, scope estritamente broker_id=paper, account_id=paper-account-1, moeda BRL e todos compromissos no mesmo escopo; nao aceita evidencias de terceiros. Opt-in/reserva/percentual sao apenas declaracoes. Invoca motor ja existente com IndependentRiskReviewApproved=false invariavel, sem aceitar flag de aprovacao, sem projecao. Risco bloqueado/opt-out/tesouraria inconsistente propagados, teto de reinvestimento sempre zero. DTO PAPER/BRL, sem raw fills ou posicoes, sem rota publica, flags de negociacao/transferencia/aumento de risco/revisao autenticada sempre false. Nenhum banco operacional sera consultado nesta entrega.

## Plano de verificacao

Sete testes SQL LocalDB reais, bancos RAC_STAGE12_REINVESTMENT_TEST_GUID descartaveis, schema EnsureCreated apenas na fixture, sem migrations operacionais. Conta/fills sintéticos: reconciliacao sem fabricar extrato e RowVersion imutavel; declaracao correspondente requer revisao; escopo errado e extrato divergente falham seguro; lock preservado; ausencia e conta dupla; stale/futuro/ledger inconsistente; excesso de 20001 fills sem truncamento. RED/GREEN e regressoes focadas motor puro, ledger, tesouraria e capital. Aguardar slot antes de build. Sem fontes reais ou ajuste de risco.

Pendencias: fonte de extrato/compromissos autenticada e persistida, autorizacao independente/custodia, RBAC/API e painel, benchmarking, custos/proventos, multi-conta, integracao/homologacao. 12.01/02/17 permanecem parciais.


## Evidencia de desenvolvimento em 22/12/2026

- RED Release -m:2: CPU 30/19, restore cache local exit 0; CS0246 tipo ausente, dotnet exit 1.
- GREEN Release: CPU 37/40, 29/29 aprovados (7 SQL reais e 22 regressoes), zero falhas/ignorados/avisos CS, exit 0, 13,4185 s. Regressoes: RacCapitalReinvestmentPlanning 5, RafaelCapitalGrowth 1, RacTreasuryPlanning 4, RacFxCashExposurePlanning 12.
- Sete fixtures LocalDB em bancos GUID distintos, EnsureCreated somente fixture e EnsureDeleted ao finalizar. Contagem de metadados restrita ao prefixo RAC_STAGE12_REINVESTMENT_TEST_ confirmou 0 bancos restantes. Sem migrations ou DB RAC operacional.
- Dados sinteticos: dois fills fechados, lucro liquido 1,78 e caixa 101,78 (100 de aporte); sem extrato retorna TREASURY_EVIDENCE_REQUIRED, sem plano e sem alterar RowVersion/ledger. Declaracao correspondente retorna RISK_REVIEW_REQUIRED, teto zero, sem projecao; opt-out e risco bloqueado preservados. Ausencia/conta dupla, scope de extrato/compromisso incompatível, caixa divergente, stale/futuro/realizado inconsistente, overflow 20001 fills bloqueiam. Nao expor lucro incompleto.
- Revisao: consulta serializavel unica, sem tracking ou SaveChanges; materializacao bounded e avaliacao do snapshot apos transacao, nunca promete consistencia historica arbitraria. Reutiliza RafaelCapitalGrowth com percentual zero mesmo sem extrato, e motor de reinvestimento com revisao independente invariavelmente falsa. Defesa adicional suprime eventual teto/projecao nao nulos se politica subjacente mudar. RiskLocked representa lock persistido, diagnostico de risco separado nao altera essa coluna. Sem autenticar declaracoes, extratos, segregacao ou autorizacao de acesso futura. Flags de risco/operacao sempre negadas; sem exposicao de raw fills/posicoes.
- Logs locais stage12-reader-red-20261222.log e stage12-reader-green-20261222.log. Suite integral e revisao de integracao ficam a cargo da coordenacao. 12.01/02/17 parciais.
