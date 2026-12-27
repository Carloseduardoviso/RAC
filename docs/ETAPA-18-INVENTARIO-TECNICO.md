# Etapa 18 - inventario de governanca e autonomia

Base: 84a8c987db6434821dac0ca7967a0a78617a5d74. Todos os 30 IDs avaliados como indicios de implementacao, nao homologacao. Nenhum checklist ou Master Plan foi alterado.

| ID | Componentes identificados e lacuna |
|---|---|
| 18.01 | ResearchForecastCalibration e ResearchAbstentionAudit: avaliacao offline binaria; falta servico Prediction versionado com intervalos. |
| 18.02 | PaperStrategyWalkForward, IndependentResearchFreeze, ResearchForecastCalibration: insumos; faltam previsoes validadas por mercado e baseline independente. |
| 18.03 | ResearchMarketRegime e SamuelLiquidityCapacity oferecem diagnosticos; faltam previsoes de volatilidade/liquidez calibradas por regime/horizonte. |
| 18.04 | RacFinancialGoalPlanning calcula cenarios; falta projetor de proventos reconciliados com anuncio e impostos. |
| 18.05 | RacEarlyWarningAssessment e fontes de pesquisa sao insumos; falta deteccao validada de insolvencia/bolha por empresa. |
| 18.06 | RacScientificReviewConsensus e hierarquia existente: insumos; incremento de deliberacao declarada por seis competencias; falta conselho operacional e canal de auditoria ao proprietario. |
| 18.07 | Incremento sistema de assentos, hierarquia, quorum, conflito, recusa e segregacao; falta resolver identidade/competencia autenticada e delegacao real. |
| 18.08 | Incremento documenta votos, vinculos, dissenso e veto; falta ata persistente, autenticacao, custodia e aceite. |
| 18.09 | Politicas ProductionRiskGate, hierarquia e HumanApprovalPreflight protegem partes; falta Constituicao versionada integrada. |
| 18.10 | ImprovementOwnerSignature e TransitionPolicy sao insumos; falta ciclo constitucional assinado de vigencia/rollback por proprietario. |
| 18.11 | RacIndependentReviewerScreening e ScientificReviewChecklist: revisao declarada existente; incremento preserva oposicao do conselho; falta funcao contestadora dedicada e evidencia de alternativas. |
| 18.12 | ResearchDecisionAbstention e medidas de risco: guardas; incremento dissenso/veto exige revisao e nao concede operacao. Falta escalonamento autenticado. |
| 18.13 | RacFinancialGoalPlanning e RacTreasuryPlanning: planejamento isolado; falta Web por objetivo/carteira. |
| 18.14 | Modelo de metas e aportes declarados: base; falta acompanhamento persistente, prioridades e revisao autorizada. |
| 18.15 | RacFinancialGoalPlanning projeta cenarios de custos/inflacao; faltam impostos, probabilidades calibradas, perdas da sequencia e integracao patrimonial. |
| 18.16 | RafaelFinancialHealth e MiguelFinancialAudit: diagnosticos; falta versao de metodologia/conciliacao integrada. |
| 18.17 | PaperRiskDiagnostics, RafaelFinancialHealth e tesouraria: insumos; faltam pesos validados por classe, eficiencia tributaria e risco de crise. |
| 18.18 | Dados financeiros e audit existentes; nao comprovado modulo fiscal completo com proventos e relatorios. |
| 18.19 | Falta regra fiscal versionada por jurisdicao/classe/vigencia a partir de fontes oficiais e revisao humana. |
| 18.20 | ProductionRiskGate, PaperRisk e RacTreasuryPlanning: protecao e tesouraria; falta controle integrado de reserva/perda acumulada. |
| 18.21 | RacEarlyWarningAssessment e PaperRisk: insumos; falta protecao multicamadas multiativos/contraparte e estresse integrado. |
| 18.22 | DanielMarketDiscovery e ranking Gabriel: dados publicos/research; falta scanner multiativos e criterios por classe. |
| 18.23 | Ranking, tesouraria e RacFinancialGoalPlanning: insumos; falta comparacao carteira vs caixa, impostos e riscos por objetivo. |
| 18.24 | RacProjectDeliveryPlanning e adaptador mestre: planejamento consultivo relacionado; falta Mission Control Web com orcamento e responsaveis. |
| 18.25 | RacTaskLifecycle e OrganizationCapacityPolicy: controles existentes; falta acompanhamento de missoes e delegacao autorizada integrada. |
| 18.26 | Controles Paper/Testnet/REAL e governanca existentes; nao comprovado modelo versionado de niveis de autonomia e separacao do financeiro. |
| 18.27 | RacAgentAuthentication, RacAgentDelegationBinding e broker account scope: limites parciais; falta matriz granular de carteira/ambiente/acao e revogacao integrada. |
| 18.28 | ImprovementTechnologyRadar e ImprovementExperiments: investigacao local; falta laboratorio integrado Brain e comparabilidade de hardware/custo. |
| 18.29 | Gate PAPER integrado para 28 IDs nao demonstrado. |
| 18.30 | Ativacao continua bloqueada; monitoramento, rollback e aceite separados pendentes. |

## Incremento 18.06-08 e 18.11-12 - deliberacao documental

RacParliamentDeliberation complementa (nao substitui) RacOrganizationHierarchy, RacIndependentReviewerScreening, RacScientificReviewConsensus e as politicas independentes de risco. Proposta, hash de politica vigente, autor, vigencia, quorum, grafo organizacional e seis assentos de competencias congelados em manifesto. Assentos declarados devem obedecer competencia conhecida; risco indelegavel de Carlos e auditoria separada, identidade canonica exigida no grafo (nao autentica individuos). Votos unicos vinculados a manifesto, argumentos e declaracoes de impedimento; autorevisao, conflito/indefinicao ou argumento reaproveitado nao contam. Recusa nao e voto, quorum minimo quatro, risco e auditoria obrigatorios. Veto de risco validamente declarado domina mesmo quorum ausente; oposicao de auditoria ou dissenso exige revisao. Validade temporal e troca politica bloqueiam reaproveitamento. Estado maximo e DECLARED_COUNCIL_REVIEW_READY, nao aprova proposta, autoriza acao, risco ou negociacao. Nao persiste atas nem concede acessos/procura conta/credencial.

- RED Release: restore somente cache local exit 0, CS0246 RacParliamentDeliberation ausente, exit 1. GREEN Release: 22 aprovados, zero falhas/ignorados, exit 0, 5,09 s; oito novos testes e regressoes de hierarquia, screening, consenso e revisoes existentes. Guard respeitado antes dos dois builds (RED 73%/22%, GREEN 65%/50%, RAM >10 GB).
- Casos: unanimidade documental sem aprovacao, veto mesmo sem quorum, oposicao de auditoria e dissenso, autorevisao/conflito indefinido, recusa do risco e ausencia de auditoria, troca de politica/vencimento/manifesto alterado, assentos falsificados/duplicados, votos e argumentos reaproveitados e veto por competencia errada. Digest ordenado pelo manifesto e hashes das declaracoes; invalidas estruturais contabilizadas, nao prova de custodia.
- Escopo: somente politica pura de avaliacao de declaracoes, sem integraçao com registro autenticado de identidades ou permissoes. Risco de Carlos preservado no grafo declarado, mas sua identidade/voto nao autenticados. Nao existe veredicto vinculante nem caminho de execucao. Falta persistencia de atas, aprovacao do proprietario, verificacao do documento/politica real, identidade, delegacao e escalonamento operacional; 18.06-08 e 18.11-12 continuam parciais.


## Incremento 18.07-08/11-12 - conflito de supervisao na deliberacao (2026-12-27)

Base 60ef5389e4fe03c101f06788af0a333327249789. A politica consultiva existente confiava na declaracao individual de conflito e nao confrontava a subordinacao ao proprio autor ja presente no grafo congelado. Exemplo sintetico: autora Ana e cinco subordinados diretos/indiretos declarando ausencia de conflito; foram contabilizados cinco votos. Outro exemplo: autor dinamico intermediario de auditor; antes retornava DECLARED_COUNCIL_REVIEW_READY. A lacuna afeta a qualidade documental e nao implica aprovacao ou acao real.

RacParliamentDeliberation reutiliza a hierarquia validada e congelada no manifesto. Percorre cadeia ordinal exata do assento em direcao aos superiores e identifica autor da proposta como supervisor direto ou indireto; voto nao conta, motivo AUTHOR_SUPERVISORY_CONFLICT, quorum e revisao obrigatoria avaliam somente votos admissiveis. Recusa continua registrada, sem contagem. Para nao suprimir objeção de risco pelo proprio conflito estrutural, VETO e OPPOSE validamente vinculados a membro/manifesto/prazo, sem duplicidade ou evidencia reutilizada, competencia correta, sem auto-revisao/conflito de autoria ou financeiro, podem permanecer como objecoes documentais nao contadas. Divergencia/indefinicao da declaracao de supervisao nao converte esta objeção em voto independente; os motivos do screening continuam registrados. Veto de risco domina o estado consultivo mesmo sem voto independente, permanecendo RISK_REVIEW_REQUIRED quando aplicavel. Outros conflitos, voto invalido/duplicado ou autorevisao continuam bloqueados. Nenhuma identidade, voto, proposta, regra financeira ou permissao operacional e criada/alterada. As cinco flags existentes de independencia/aprovacao/autorizacao permanecem falsas; a hierarquia declarada nao autentica individuos nem prova ausencia dos outros conflitos.

- RED Release: restore cache-only exit0, build aprovado, 18 casos (8 antigos + 10 novos), 9 aprovados e 9 falhas esperadas, VSTest 4,26s exit1; reproduziu contagem 5 em vez de 0, readiness indevida e falta de preservacao documental do veto sob conflito. Guarda 3 amostras RAM ~9,26 GiB, CPU0/30/9, ACTION0, seis compiladores ociosos comprovados. Log stage18-council-review-red-20261227.log.
- GREEN inicial: guarda recusou variacao de conjunto de compiladores 0 -> 6 antes de qualquer build; nenhum processo encerrado. Repeticao autorizada apos repouso natural 25s, guarda integral 3 amostras RAM ~8,73-8,76 GiB CPU10/9/2 ACTION0, seis ociosos comprovados. GREEN Release -m:1 /nr:false UseSharedCompilation=false exit0, 37/37 (10 novos e 27 regressoes Council, IndependentReviewerScreening, Hierarchy, HierarchyValidation, ScientificReviewConsensus e GovernanceFeedbackTrail), zero falhas/ignorados, VSTest 2,70s. Cinco warnings preexistentes CS8620/xUnit2031 fora dos arquivos alterados, zero erros/avisos novos. Log stage18-council-review-green-20261227.log.
- Casos: autoria Ana exclui votos subordinados diretos/indiretos, veto do risco presente com supervisao declarada false/true/null mas contagem zero, veto com conflito financeiro ou vinculo invalido/duplicado nao se valida, cadeia dinamica transitiva bloqueia somente auditor afetado, recusa permanece, oposicao/abstencao subordinada nao contam; replay por ordenacao preserva resultado/digest. As guardas anteriores de prazo, politica, manifesto, competencia e unanimidade consultiva permanecem.
- Sem DB, migration, rede, API, voto real, credencial, ordem, configuracao, risco, deploy ou push. Incremento tecnico aprovado em teste isolado; etapa 18 permanece parcial. 18.08 ainda requer ata consultiva autenticada/persistida e 18.06/07/11/12 integracao do conselho, revisores e escalonamento; nao confundir esses requisitos de software com custodia/identidade autenticada e aceite operacional independente.

## Proximas lacunas tecnicas (separadas de homologacao externa)

18.01-05 servico Prediction versionado por tempo/mercado, intervalos, proventos e sinais empresa; 18.06-12 ata API/persistencia autenticada, ciclo constitucional consultivo e contestacao; 18.13-19 Web metas, persistencia, saude reconciliada, tributacao versionada; 18.20-23 integracao protecao/reserva/scanner multiativos versus caixa; 18.24-28 Mission Control, niveis/matriz consultiva de autonomia e laboratorio Brain; 18.29 regressao PAPER integrada isolada; 18.30 runbook/rollback controlado sem ativacao. Diagnosticos/guardas/projecoes existentes sao insumos, nao substituem as integracoes. Fontes autorizadas/licencas, series independentes, regras fiscais oficiais/revisao, identidade/conta/credencial operacional, custodia, aceite externo e ativacao real sao evidencias separadas. Nao esperar essas validacoes externas para implementar e testar tecnicamente os modulos, nem declarar conclusao integral onde codigo/integracao ainda falta.
