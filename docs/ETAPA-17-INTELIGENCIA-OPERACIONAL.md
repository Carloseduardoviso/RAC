# Etapa 17 — Inteligência Operacional e Competitividade Avançada

Planejamento aprovado em 2026-12-09. Todas as entregas pendentes. Integrar etapas 08–16, reaproveitar serviços existentes e comprovar benefício antes de ampliar infraestrutura. IA local gratuita, orçamento de tokens externos zero, fontes autorizadas, PAPER por padrão.

## Entregas
- [ ] 17.01 RAC Market Intelligence: monitoramento contínuo de fontes autorizadas, proveniência, atualização, qualidade e integração Brain; respeitar horários de negociação.
- [ ] 17.02 Monitoramento econômico global: BCB, Fed, juros, câmbio, commodities, calendário e notícias internacionais; dados com horário de publicação e revisões.
- [ ] 17.03 Eventos empresariais: CVM, B3, balanços, fatos relevantes, proventos e eventos corporativos; validação temporal e licenças.
- [ ] 17.04 Blockchain: dados públicos autorizados, liquidez, atividade e anomalias, sem inferir identidade privada ou tratar sinais isolados como certeza.
- [ ] 17.05 RAC Strategy Factory: pipeline de hipóteses, backtest, validação independente, competição, PAPER, homologação e monitoramento; integrar Alpha e laboratório.
- [ ] 17.06 Geração supervisionada de estratégias versionadas em sandbox; sem código arbitrário em produção, com revisão e testes.
- [ ] 17.07 Competição permanente com benchmarks, amostras suficientes, custos, risco, walk-forward e controle de múltiplos testes.
- [ ] 17.08 Detectar degradação, drift, perda de eficiência e recomendar suspensão/revisão com critérios predefinidos.
- [ ] 17.09 RAC Capital DNA: perfis de crescimento, renda passiva, preservação, trading, oportunidades e internacional.
- [ ] 17.10 Configuração Web por carteira de objetivos, instituições, classes, agentes, estratégias, risco, reinvestimento e autorizações; impedir dupla alocação.
- [ ] 17.11 RAC Attribution: atribuição reconciliada ao ledger por carteira, ativo, estratégia, fator e período.
- [ ] 17.12 Decompor lucros/prejuízos realizados e não realizados, proventos, câmbio, taxas e impostos; distinguir exposição, habilidade estimada e incerteza sem afirmar causalidade indevida.
- [ ] 17.13 Benchmarks adequados por classe, moeda, risco e horizonte; retornos líquidos e métricas ajustadas ao risco, metodologia versionada.
- [ ] 17.14 RAC Shadow: estratégias concorrentes em paralelo sem enviar ordens, com dados equivalentes e isolamento de capital virtual.
- [ ] 17.15 Simulação de execução realista com latência, liquidez, preenchimentos parciais, taxas e slippage; promoção apenas após evidência e autorização.
- [ ] 17.16 RAC Execution Intelligence: integrar SOR, profundidade, spread, latência, impacto, probabilidade de execução e custo líquido por quantidade.
- [ ] 17.17 Avaliar qualidade histórica de corretoras, falhas, disponibilidade, rejeições e execução efetiva, considerando diferenças de mercados e contas.
- [ ] 17.18 Otimizar custos de execução dentro de limites autorizados; evitar duplicidade de ordens, reconciliar estados ambíguos, não operar sem alternativa elegível.
- [ ] 17.19 RAC Immune System: detectar agentes, dados, memória, corretoras, código, credenciais, ordens e recursos anormais; integrar Guardian, War Room e Brain.
- [ ] 17.20 Isolamento proporcional de componentes comprometidos, suspensão segura, preservação de evidências, recuperação e reativação autorizada; não liquidar indiscriminadamente.
- [ ] 17.21 RAC Time Machine: arquitetura de eventos versionados e snapshots, retenção, integridade e rastreabilidade; ledger permanece fonte financeira oficial.
- [ ] 17.22 Reconstrução histórica de dados disponíveis, agentes, decisões, versões de código/modelos, políticas e eventos por data, respeitando acesso e retenção.
- [ ] 17.23 Replay isolado e reproduzível de incidentes e decisões, com relógio simulado e sem efeitos externos ou ordens reais.
- [ ] 17.24 RAC Resource Intelligence: monitorar CPU, GPU, VRAM, RAM, armazenamento, filas e capacidade de agentes.
- [ ] 17.25 Otimizar inferência local, cache, batching, concorrência e prioridades; medir qualidade, latência, energia e recursos.
- [ ] 17.26 Gerenciar capacidade, limitar recursos, suspender tarefas ociosas não críticas, preservar risco e recuperação; recomendar hardware sem comprar automaticamente.
- [ ] 17.27 RAC Mobile PWA: interface responsiva instalável para patrimônio, operações, agentes, metas, Brain, relatórios e incidentes; sem segredos em cache.
- [ ] 17.28 Alertas e controles móveis com RBAC, autenticação reforçada, confirmação de ações críticas, auditoria e suspensão de novas ordens; sem negociação offline ou reativação indevida.
- [ ] 17.29 Homologação integrada PAPER: fontes, atribuição reconciliada, shadow, execução, incidentes, replay, recursos, PWA, segurança, regressão e custo externo zero de IA.
- [ ] 17.30 Ativação progressiva por módulo, critérios de aceite, revisão independente, autorização humana, monitoramento e rollback.

## Tecnologias candidatas
NATS JetStream, Temporal, Debezium, Apache Parquet, Apache Iceberg, MinIO ou alternativa compatível, Open Policy Agent, Keycloak, ONNX Runtime, llama.cpp, vLLM, VectorBT, Evidently, Hypothesis, Testcontainers, k6, Toxiproxy e Sigstore. Avaliar também Event Sourcing, CDC e armazenamento versionado. Verificar licença, compatibilidade, manutenção, segurança, hardware e custo antes de adotar; não instalar ferramentas redundantes nem contratar serviços pagos.

## Restrições e dependências
Integrar 08.16, 09, 10 (SOR), 11 (carteiras), 12 (pesquisa/capital), 13 (IA local), 14 (patrimônio/defesa), 15 (Brain) e 16 (Alpha/Guardian/War Room). Priorizar Brain, Strategy Factory, Shadow, Attribution, Guardian e Immune System conforme dependências e homologação essencial. Sem promessa de rentabilidade, sem alteração autônoma de políticas de risco, elevação de privilégios, margem, alavancagem, venda descoberta, saques ou transferências automáticas. Este planejamento não autoriza ordens REAL/TESTNET, instalação, compra ou assinatura. Consolidar cronograma mestre e eliminar sobreposições antes de executar.
