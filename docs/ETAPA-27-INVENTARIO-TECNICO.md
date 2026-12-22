# Etapa 27 - Mercados e integracao financeira: inventario e incremento offline

Base 15c9e07; fonte oficial repo docs/ETAPA-24-43-PLANO-DIRETOR.md, 27.01-06. Convergencia 10,11,14; reutilizar componentes antes de expandir. Este inventario nao avalia termos, funcionalidades ou custos atuais de provedores externos; nenhuma consulta externa realizada. Estimativas relativas (P=pequeno, M=medio, G=grande, dependentes de dados e permissoes), responsaveis tecnicos por papel, nao atribuicoes operacionais.

| ID | Evidencia atual e lacuna | Aceite mensuravel futuro / frente responsavel |
| --- | --- | --- |
| 27.01 | 10: Binance spot publico PAPER e contrato IBrokerPublicMarketAdapter; legado Spot privado leitura/Testnet separado. Coinbase, Kraken, Bybit, OKX, Mercado Bitcoin candidatos sem adaptador comprovado. 11: catalogo limitado Binance/B3. | G, integracoes/seguranca: um adaptador por provedor com evidencia oficial/licenca revisada, autentificacao separada de leitura, contratos/falhas/limites, fixtures isoladas e resultados sem efeito financeiro; reconciliacao e autorizacao separadas. |
| 27.02 | 11: identidade B3 BRL com classes acoes/FII/ETF/BDR/FIAGRO/FI-INFRA declarativas, sem provedor B3 homologado; 21: MarketClock sintetico. | G, dados/integracoes: catalogo point-in-time incluindo versao, lote/tick/calendario/liquidacao, fontes licenciadas, cobertura por classe e teste negativos de ambiguidades; PAPER antes de qualquer ativacao. |
| 27.03 | 14: tesouraria e exposicao cambial de caixa; planejamento de metas. Nenhum catalogo ou integracao de renda fixa especifico comprovado. | G, dados/tesouraria: contratos por instrumento, emissor, vencimento/indexador/custos/tributos/liquidez declarados com cenarios/reconciliacao isolados; revisao profissional e origem autorizada. |
| 27.04 | 14: exposicao cambial consultiva, sem corretora, conversao ou ordem. 11: catalogo atual nao cobre mercados internacionais diretamente. | G, dados/seguranca: identidade mercado/moeda/listagem, sessoes e fonte oficial licenciada, liquidacao e exposicao por moeda segregada, sem equivalencia por ticker, margem ou alavancagem. |
| 27.05 | 10: cadastro SQL/API/Web metadata-only, cofre DPAPI, registry publico PAPER; MiguelMovement/PositionReconciliation e 14 servem como mecanismos candidatos. XP/Rico/Clear/Nubank/BTG/Inter/IBKR sem API ou termos comprovados nesta auditoria. | G, integracoes/reconciliacao: cada contrato oficial revisado antes de acesso, identificadores externos por provedor/venue e revisao, conciliacao conta/ambiente, custos/liquidacao comparaveis, erros sem fallback; roteamento operacional fora deste incremento e subordinado a homologacao/autorizacao. |
| 27.06 | Inventarios 10/11/14 e este documento delimitam sobreposicoes; integracao completa pendente. | M, coordenacao/QA: rastrear fontes e requisitos, dependencias 10/11/14/21, estimativas revisadas, casos negativos/isolados e aprovacao humana separada. Nenhum gate habilitado neste incremento. |

## Incremento 27.01/02/05 - correspondencia de identificador externo de listagem

Reutilizar RacInstrumentCatalogSnapshot exclusivamente em escopo PAPER, sem mexer no catalogo do 11, adapters/contas do 10 ou calendario do 21. Uma revisao declarativa associa chave exata (provedor/ambiente/venue/simbolo externo, caixa canonica) a identidade exata de listagem, mesma venue e versao de metadados. Nao inferir equivalencia por ticker/corretora nem mapear ativo de uma bolsa a outra. Alias de corretora B3 pode apontar para identidade B3 explicitamente declarada, nao confirmar acesso ou operabilidade. Coinbase/Kraken e demais venues permanecem sem suporte ate catalogo correspondente.

- Evidencia declarada com fonte/digest, disponibilidade point-in-time, observacao, vigencia semiaberta, idade maxima. Duplicata identica idempotente; versoes conflitantes, mapeamentos simultaneos e revisao alvo divergente sem selecao; lookup sem fallback. Snapshot canonico inclui identidade do catalogo por digest, conhecidos e politica de frescor; dados indisponiveis nao alteram snapshot historico.
- Nenhum dado financeiro, ordem, cotacao, recomendacao, conexao externa, conta ou segredo. Nao confirma autenticidade de fonte, termos/licenca ou acesso a provedores. Persistencia/importacao homologada permanece pendente.

Seis testes sinteticos escritos antes da implementacao.

## Evidencia e limites

- RED CS0246 esperado por ausencia dos tipos; DOTNET_EXIT=1.
- GREEN Release -m:2: 35 aprovados, 0 falhas, 0 skips, DOTNET_EXIT=0; seis casos novos e 29 regressoes de RacInstrumentCatalog, BrokerPublicMarket e MarketClock. Build dependente sem warnings.
- Guard RED 41/37%, RAM livre acima de 10GB; GREEN 36/16%, RAM acima de 9GB.
- RacExternalListingMap conserva somente correspondencias explicitas para identidade/version exata e metadata completa do catalogo no mesmo instante. Retem findings de conflito/ambiguidade/staleness/target invalido; sem inferencia ou fallback. Entradas exclusivamente PAPER, maximo 10000 revisoes, idade ate 365 dias, digest SHA-256 canonico, colecoes defensivas e snapshot ligado ao hash do catalogo. Metadados indisponiveis nao entram no hash historico.
- Exige catalogo proveniente do builder confiavel e metadados declarados por origem confiavel. Digests declarados nao sao assinatura, prova de acesso, licenca, autenticidade ou verificacao de instrumento. Nao e sistema persistente de custodia nem roteamento, e nao fornece identificadores reversos ao executor. Todos os resultados conservam TradingAuthorized=false, OperationallyVerified=false.
- Nenhuma chamada externa ou provedor/corretora real consultado. Sem efeito financeiro, mudanca de schema, runtime ou politica. 27.01-05 continuam parciais/pendentes de integracoes e 27.06 de homologacao integrada; nao marcar integral. Suite ampla depende de verificacao separada.
