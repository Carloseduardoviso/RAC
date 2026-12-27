# Etapa 10 - Inventario tecnico e incremento inicial

Base auditada: 0fe813a13c59704e312d880960ee2ccc33b8b56c. Trabalho isolado.
O inventario descreve implementacoes existentes, nao homologacao operacional.

| Integracao existente | Ambiente / fonte | Capacidade efetiva e limites |
|---|---|---|
| BinancePublicMarketClient | Spot publico, referencia PAPER | Precos em USDT e candles fechados; GET anonimo; limites e rate limiting; nao oferece saldo nem ordens. |
| BinancePortfolioPricesClient | Spot publico | Cotacoes anonimas para carteira, resposta limitada. |
| DanielBinancePublicClient | Spot publico | Descoberta, exchangeInfo, ticker de 24h e analise de cobertura. |
| SamuelBinanceDepthClient | Spot publico | Livro de ofertas com cooldown e limites. |
| LucasBinancePublicClient / LucasBinanceTestnetClient | PUBLIC / TESTNET | Sondagem de saude, registro de provedores e ambientes existentes via LucasExchangeProbeRegistry. |
| BinanceSpotAccountClient / BinanceSpotActivityClient | Spot privado somente leitura | Saldos, historico e atividade; verifica permissoes read-only antes de uso. Credencial singleton DPAPI CurrentUser, nao cadastro multicontas. |
| BinanceTestnetOrderClient | Binance TESTNET isolada | Transporte Testnet existente e filtros Spot; host fixo; credencial DPAPI separada. Nao acionado por este incremento. |
| Bybit, OKX, Kraken, Coinbase | Candidatos | Nenhum adaptador identificado. Sem suporte, endpoint, conta ou homologacao presumidos. |

## Implementacao inicial

- **10.01**: inventario e primeiro contrato executavel de capacidades. IBrokerPublicMarketAdapter contem somente leitura de precos de referencia PAPER em USDT. BrokerPublicMarketRegistry.Available lista somente adaptadores publicos registrados; nao anuncia capacidades privadas nem operacionais.
- **10.02**: BrokerAccountScope estabelece identidade composta por GUID, provedor canonico e ambiente explicito. O resultado do registro carrega o escopo solicitado, sem fallback entre provedores/ambientes. Nao e cadastro persistente, autorizacao, isolamento de saldo nem uma conta existente.
- **10.03**: pendente (cadastro/tela administrativa).
- **10.04**: inventario dos dois cofres DPAPI singleton existentes, separados por ambiente/uso. Novo contrato nao transporta segredo. Segregacao multicontas, rotacao, revogacao, auditoria, ACL, recuperacao e gestao na interface permanecem pendentes.
- **10.05**: contrato/registro de adaptadores de precos de referencia com rejeicao de provedor/ambiente ausente ou divergente, dados vazios/duplicados/desconhecidos/nao positivos e carimbo futuro. Nao e cotacao bid/ask executavel; filtros, taxas, saldos, reconciliacao, ordens e cancelamento nao foram adaptados. Dados de mercado continuam publicos e compartilhados; etiqueta de conta nao representa segregacao financeira.
- **10.06**: Binance Spot publico implementa o contrato e RacMarketDataService utiliza o snapshot identificado, preservando a ingestao dos 12 pares e os controles de transporte, sem alterar banco ou configuracao. Nenhum novo provedor declarado suportado.

Nao ha novas rotas, credenciais, operacoes financeiras, migracoes, alteracao de schema, deploy, habilitacao Testnet/REAL ou mudanca das travas. A normalizacao inicial limita-se aos pares USDT ja suportados. As fases 10.07-10.25 e AC01-AC06 permanecem fora deste incremento. Nenhum requisito integral deve ser marcado concluido apenas por este documento; homologacao operacional permanece separada.

## Evidencia de regressao local

- Testes escritos antes da implementacao inicial: falha de compilacao CS0246 por ausencia dos tipos do contrato.
- Segundo ciclo RED: 5/5 casos falharam por aceitar snapshots invalidos; GREEN: todos os 16 testes selecionados passaram.
- Terceiro ciclo RED: 5/5 casos falharam por nao bloquear destino HTTP inadequado ou header de credencial sintetico. GREEN final Release: 21/21 testes selecionados passaram (15 casos novos, 6 regressoes existentes), zero falhas, exit 0.
- O novo snapshot Binance exige HTTPS, host data-api.binance.vision, porta 443, raiz sem usuario/query/fragmento e rejeita headers X-MBX-APIKEY, Authorization e Cookie antes da requisicao. A configuracao de transporte existente bloqueia redirecionamentos e cookies.
- Todos os testes novos de HTTP usam handler em memoria, sem rede externa. Nenhuma credencial real foi usada.
- Build dos projetos referenciados pelos testes em Release concluido. A suite integral e a integracao com as outras etapas precisam de evidencia separada.

## Incremento isolado 10.05/07 - limite de publicacao de referencia PAPER

Base 77d202fd396d2b318e8810a6b849e24e7633987d. O registro existente aceitava dados antigos sem limite, devolvia resultado mesmo apos cancelamento ignorado pelo adaptador, nao revalidava identidade do adaptador apos await e copiava lotes sem verificar limite/contagem. Lacunas reproduzidas com adaptadores em memoria, sem acesso externo.

- BrokerPublicMarketRegistry confirma cancelamento e identidade apos resposta e antes de publicar. Preserva escopo exato, PAPER, ausencia de fallback, precos positivos, simbolos permitidos e rejeicao de duplicidade.
- Limita contagem declarada ao universo existente, copia no maximo universo+1 elementos para detectar excedente e compara a contagem original/copias/final antes de retornar. A lista devolvida permanece somente leitura. Nao amplia o universo nem exige lote completo quando a leitura parcial ja era valida no contrato.
- A idade da observacao e conferida no momento da publicacao: timestamp invalido, futuro ou superior a tres minutos e rejeitado, alinhado ao diagnostico de cache publico ja existente. Nao prova autenticidade do instante declarado, saude da conexao, cobertura completa ou cumprimento de limite global de chamadas.
- RED: 6 falhas novas esperadas (stale, cancelamento ignorado, drift de provedor/ambiente, lista excedente enumerada indevidamente, contagem divergente), 15 regressoes aprovadas, 0 ignorados, DOTNET_EXIT=1. Guard CPU8/8/11%, memoria livre >=9385900 KiB, ACTION0, seis candidatos ociosos estaveis. Restore cache local de oito projetos.
- GREEN Release: filtro BrokerPublicMarketTests, BrokerAccountDirectoryPolicyTests e BrokerPublicFeedStatusAssessmentTests, 29/29 aprovados (6 novos e 23 regressoes), 0 falhas/ignorados, 78 ms de testes, DOTNET_EXIT=0; --no-restore, -m:1, /nr:false, UseSharedCompilation=false. Cinco avisos preexistentes CS8620/xUnit2031, nenhum erro. Guard CPU34/8/31%, memoria livre >=9195696 KiB, ACTION0 e seis candidatos ociosos estaveis.
- Revisao: somente registro consultivo de referencia PAPER e fixtures/handler em memoria. Sem novo provedor, rede real, streaming, cap de tempo de resposta, API, schema, SQL, credenciais, saldos, risco, ordem, Testnet/REAL, deploy ou push. Suite global nao executada neste ensaio. Conexao privada, homologacao externa, demais adaptadores, reconciliacao, filtros e ordens permanecem pendentes; nao marcar 10.05/07 ou etapa 10 integralmente concluidas.
