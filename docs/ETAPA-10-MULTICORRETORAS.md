# Etapa 10 - Plataforma multicorretoras e operacao automatica

Requisito registrado em 2026-12-02. Planejamento, nao implementacao.
Preservar integralmente etapas 01-09, pendencias da etapa 08.16 e protecoes atuais.
A Binance permanece primeira integracao Spot; outras corretoras dependem de adaptadores e homologacao individual.

## Entregas obrigatorias (pendentes)

- [ ] 10.01 Inventario das integracoes existentes, contratos de adaptadores, capacidades, ambientes e compatibilidade de cada corretora.
- [ ] 10.02 Cadastro persistente de corretoras e contas independentes, identificadores estaveis, habilitacao e estado; migracao incremental sem perder dados Binance.
- [ ] 10.03 Tela administrativa Corretoras: listar, adicionar, selecionar provedor homologado, editar nome e ambiente, cadastrar/substituir credenciais e testar conexao; campos especificos do provedor, sem exigir alteracao manual de codigo/configuracao para contas suportadas.
- [ ] 10.04 Cofre de credenciais cifradas no servidor, segregacao por conta e ambiente, acesso minimo, redacao de logs, rotacao, revogacao, auditoria e recuperacao segura; nunca devolver segredo ao navegador apos cadastro.
- [ ] 10.05 Adaptadores independentes de dados publicos, saldo, filtros, ordens, cancelamento, reconciliacao e saude; normalizar ativos, quantidade, preco, precisao, taxas e erros; registrar capacidades reais de cada provedor.
- [ ] 10.06 Adaptar Binance Spot existente; testes de regressao e migracao de configuracao sem ativar negociacao. Integrar outros provedores candidatos (Bybit, OKX, Kraken, Coinbase ou outros selecionados pelo proprietario), conforme disponibilidade regional, termos, API e homologacao. Nao prometer suporte sem adaptador.
- [ ] 10.07 Streaming de mercado por corretora, reconexao, sincronizacao, deteccao de dados atrasados, limites de requisicoes, fallback seguro e monitoramento 24/7.
- [ ] 10.08 Integrar etapa 08.16: demanda por competencia, corretora, conta, ambiente, ativo e estrategia; criar especialistas e agentes dinamicamente com deduplicacao, treinamento PAPER e executores homologados; proteger posicoes e historico na desativacao.
- [ ] 10.09 Carteira individual e consolidada: saldo, posicoes, ordens, historico, taxas, lucro/prejuizo liquido realizado e nao realizado, moeda de referencia, exposicao e capital alocado; evitar dupla contagem e reconciliar com a corretora.
- [ ] 10.10 Motor automatico de negociacao Spot por conta/corretora, orquestracao concorrente, idempotencia e reconciliacao; nenhum reenvio ambiguo; nenhum uso de margem ou alavancagem nesta entrega.
- [ ] 10.11 Risco global e por conta: capital e exposicao configuraveis, perdas, drawdown, liquidez, custos, parada de emergencia, falhas de conexao; preservar trava atual, nenhuma ampliacao automatica de capital ou privilegios.
- [ ] 10.12 Interface: configuracao por corretora, selecao de ativos e estrategias homologadas, estado PAPER/TESTNET/REAL, controle individual e global, paineis de agentes, desempenho e alertas; distinguir leitura de autorizacao de ordens.
- [ ] 10.13 Pesquisa de rentabilidade liquida apos custos, validacao fora da amostra, testes PAPER e sandbox/testnet quando suportada, falhas simuladas, integridade de dados, concorrencia, recuperacao, backup e regressao.
- [ ] 10.14 Homologacao individual por corretora e conta; revisao humana e autorizacao operacional separada antes de habilitar ordens reais. Ativacao gradual, reconciliacao, monitoramento continuo e plano de reversao.

## Regras de interface e seguranca

- Uma conta possui provedor, apelido, ambiente, moeda de referencia, campos de credenciais exigidos pelo provedor e estado. Campos variam conforme o adaptador (API Key, Secret e passphrase quando exigida).
- Testar conexao nao equivale a autorizar operacoes. Credenciais de leitura e negociacao seguem privilegio minimo; nao solicitar permissao de saque ou transferencia.
- PAPER deve funcionar sem credenciais privadas quando dados publicos forem suficientes. TESTNET/SANDBOX apenas quando suportado pelo provedor. REAL desabilitado por padrao.
- Cada conta possui credenciais e configuracao independentes. Suporte simultaneo depende de isolamento de saldos, posicoes, ordens, estrategia, limites e circuit breakers.
- URLs, endpoints e capacidades sao definidos por adaptadores homologados, nao por enderecos arbitrarios digitados na interface.
- Nenhuma chave, segredo ou passphrase em logs, Git, historico de chat ou armazenamento do navegador. Interface mascara valores e permite substituicao sem revelar segredo anterior.
- Especialistas podem identificar oportunidades e propor agentes; aprovacao organizacional nao concede permissao financeira.
- Objetivo: buscar rentabilidade liquida sustentavel; lucro nao garantido. Nao operar automaticamente quando evidencia, dados ou reconciliacao forem insuficientes.

## Dependencias

Concluir e registrar pendencias das etapas 08.16 (organizacao dinamica, memoria, autenticacao e homologacao) e 09 (ativacao controlada). A arquitetura pode ser desenvolvida em paralelo apenas em componentes isolados, sem pular criterios de aceitacao.
Nenhuma ordem real ou Testnet, alteracao financeira, migracao operacional ou remocao de trava foi autorizada por este documento.

## Comparacao inteligente entre corretoras e arbitragem Spot

Requisito complementar: identificar a melhor compra e a melhor venda entre contas e corretoras homologadas, buscando resultado liquido positivo, sem presumir lucro garantido.

- [ ] 10.15 Arbitragem: cotacoes simultaneas bid/ask, livro de ofertas, profundidade por quantidade, normalizacao de moeda e ativo, carimbo temporal, deteccao de cotacao atrasada e divergencias de identidade do ativo.
- [ ] 10.16 Motor de oportunidades: comparar melhor compra e venda executaveis, calcular resultado liquido apos taxas de negociacao, spread, slippage, conversao cambial, rebalanceamento e custos aplicaveis; excluir mercados sem liquidez ou dados confiaveis.
- [ ] 10.17 Coordenacao: Daniel monitora oportunidades, Samuel valida liquidez e custos, Gabriel pesquisa e homologa estrategias, Rafael verifica capital, Lucas verifica disponibilidade das corretoras, Rebeca analisa evidencias, Carlos avalia risco, Ana coordena agentes dinamicos por conta, ativo e estrategia.
- [ ] 10.18 Execucao simulada de arbitragem: validar saldos independentes, inventario previamente alocado, risco de preenchimento parcial e divergencia entre pernas, concorrencia, idempotencia, reconciliacao, plano de contingencia, limites por conta e parada global; nao pressupor transferencia instantanea ou execucao atomica entre corretoras.
- [ ] 10.19 Painel de oportunidades: melhor compra/venda, quantidade executavel, taxas, lucro liquido estimado, idade das cotacoes, capital, estado e motivo de aprovacao/rejeicao. Configurar habilitacao por corretora, ativo, estrategia e limites de risco.
- [ ] 10.20 Homologar estrategias com dados historicos e prospectivos, PAPER e ambiente de testes quando disponivel, falhas simuladas, resultados negativos, reconciliacao e revisao humana antes de ativacao real. A ativacao 10.14 deve aguardar estas entregas quando arbitragem fizer parte do escopo autorizado.

Regras: exemplo DOGE a R$2 em uma corretora e R$4 em outra e hipotetico; comparar ask executavel de compra com bid executavel de venda, nao dois precos de compra. Diferenca de preco nao comprova oportunidade. Nao habilitar saques, transferencias automaticas, margem ou alavancagem nesta entrega. Nao autorizar ordens reais por este registro. Risco residual e perdas permanecem possiveis, inclusive apos homologacao.

## Criterios obrigatorios de aceite multicorretoras

Os cinco requisitos abaixo sao obrigatorios e detalham as entregas existentes, sem substituir ou duplicar suas etapas.

- [ ] AC01 (10.03): escolher uma corretora homologada diretamente na tela, adicionar varias contas e editar o cadastro sem alterar codigo ou arquivos de configuracao.
- [ ] AC02 (10.03/10.04): cadastrar, substituir e revogar API Key, API Secret e campos adicionais exigidos pelo provedor na interface protegida; testar conexao, mascarar segredos e nunca solicitar permissao de saque.
- [ ] AC03 (10.07/10.10/10.11): monitorar e operar simultaneamente em varias contas homologadas, com isolamento por conta e ambiente, reconciliacao, controles de risco globais e individuais e autorizacao real separada.
- [ ] AC04 (10.02/10.12): configurar individualmente ambiente, ativos, estrategias, capital, limites, habilitacao e parada de cada conta; preservar configuracoes e historico das demais contas.
- [ ] AC05 (08.16/10.08/10.17): criar dinamicamente agentes e especialistas por demanda, competencia, corretora, conta, ambiente, ativo e estrategia; deduplicar, treinar e homologar antes da ativacao. Nenhum provisionamento concede autorizacao financeira.

Demonstrar todos os criterios com testes de interface, integracao SQL, simulacao multicorretoras, isolamento de contas e regressao antes da ativacao operacional. Preservar protecoes existentes e todas as pendencias anteriores. Cadastro e teste de conexao nao autorizam ordens reais.


## Roteamento inteligente de ordens Spot (SOR) — 2026-12-09

Requisito complementar obrigatório do proprietário: escolher automaticamente a melhor corretora elegível para cada ordem normal de compra ou venda, independentemente de existir arbitragem. Complementa 10.03, 10.07, 10.10–10.16 e AC01–AC05.

- [ ] 10.21 Interface Web: configurar modo automático SOR ou seleção manual por conta/estratégia, corretoras elegíveis, prioridade de desempate, limites de slippage, idade de cotação e custos; somente adaptadores homologados.
- [ ] 10.22 Comparador de preços executáveis por quantidade e moeda de referência: menor custo total de compra e maior receita líquida de venda, incluindo profundidade, taxas, spread sem dupla contagem, slippage e conversão aplicável; excluir dados vencidos, mercados incompatíveis e contas sem saldo/inventário ou autorização.
- [ ] 10.23 Roteador integrado ao motor Spot e risco global: revalidar cotação, saldo, filtros e limites antes de enviar; reservar capital, usar idempotência e reconciliar estados ambíguos antes de qualquer fallback. Não vender ativos indisponíveis na conta, nem pressupor transferências instantâneas. Sem saques, transferências automáticas, margem ou alavancagem.
- [ ] 10.24 Painel Web de comparação por ativo e quantidade, preço bruto, custo líquido, liquidez, taxas, horário, conta selecionada e justificativa de seleção/rejeição; histórico auditável e alertas. Se nenhuma opção elegível, não operar.
- [ ] 10.25 Homologar SOR em PAPER e sandbox/testnet quando disponível: compra, venda, empate, saldo insuficiente, taxas, cotação vencida, falhas, preenchimento parcial, concorrência, isolamento e regressão. Exigir autorização separada antes de REAL; ativação 10.14 depende destes critérios quando SOR estiver no escopo.

- [ ] AC06: cadastrar e habilitar várias contas pela Web sem alterar código para provedores suportados; demonstrar seleção automática pelo melhor resultado líquido executável, inclusive quando o menor preço anunciado não é o menor custo. Demonstrar bloqueio seguro quando nenhuma conta é elegível. Comparar somente ambientes compatíveis; nunca encaminhar ordem PAPER/TESTNET para REAL.

Planejamento, não implementação. Preservar etapas existentes, Binance como primeira integração Spot, proteções e autorização financeira separada. Nenhuma ordem ou alteração operacional autorizada por este registro.
