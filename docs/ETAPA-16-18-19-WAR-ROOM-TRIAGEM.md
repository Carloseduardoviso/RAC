# Etapas 16.18–19 — War Room, triagem consultiva

Incremento no painel de segurança já existente (risk-security.html/js). Não cria outro painel, endpoint, autorização, ordem, controle de serviço ou mudança de configuração. A única consulta continua GET /api/risk/safety-monitoring, usando a sessão e a política de revisão de risco existentes. As orientações fixas dependem exclusivamente dos nove códigos do RacSafetyDiagnostics, não de mensagens do servidor, agentes ou modelos.

- Diagnóstico crítico, atenção e informativo recebem orientações estáticas, ordenadas por gravidade, para preservar bloqueios, revisar registros e encaminhar a revisão humana. Sem comandos operacionais.
- Diagnóstico sem ocorrência recebe aviso explícito de que uma consulta não comprova estabilidade, recuperação ou autorização.
- Relatório com evidência ausente, timestamp inválido/futuro/atrasado mais de cinco minutos no momento da consulta, flags incoerentes, código desconhecido, repetido, severidade incompatível ou falha HTTP produz somente orientação genérica de revisão manual. A atualização remove a triagem anterior; não é monitoramento contínuo.
- Conteúdo interpolado apenas por textContent no painel. Região identificada, status acessível, lista ordenada, sem formulários ou controles adicionais.

## Evidências

Worktree Stage16-WarRoom, base ae475da. RED PID26196: cinco falhas esperadas pela ausência da região e dos estados de triagem. GREEN PID18920: 6/6 testes Node, 0 falhas/ignorados, incluindo 5 testes VM novos e regressão Edge isolada para teclado/mobile 320/390/1366, com API e incidentes sintéticos. Exit 0. Nenhuma chamada a API real, banco ou serviço operacional.

## Mapa de dependências 16.18–24 / etapa 08

- 16.18: painel de segurança e alertas de custódia são bases; triagem integrada parcialmente, faltam fontes autorizadas de serviços, corretoras, agentes, Brain e correlação de incidentes.
- 16.19: PaperStopRecovery, PaperRecoveryApproval e RacRecoveryObjectiveAssessment existentes; coordenação operacional de runbooks, isolamento, reconciliação e recuperação autorizada ainda requerem validação, não são executados pelo painel.
- 16.20/21: RacLeadershipPerformance, GabrielPerformanceAnalysis, PaperPerformanceMath e políticas de competências/treinamento são bases; desempenho líquido, custo/amostra por papel/departamento, benchmark independente e recomendações verificadas permanecem pendentes.
- 16.22: comunicação, tarefas, credenciais e outbox versionado/SQL atômico já existentes. Entrega operacional, limites e rastreio Brain ainda precisam ser comprovados.
- 16.23/24: integração MCP local e avaliação A2A sem benefício comprovado; não instalar nem duplicar mensageria sem evidências de necessidade e escopo.
- Compartilhamento com 08.16.07/10/11/19/20/22: desempenho, sincronização do escritório, auditoria, liderança e continuidade organizacional precisam usar fontes/cadastros e painéis já existentes. Não duplicar heartbeat nem cadastro da equipe; a triagem não controla credenciais, promoção, agentes ou tarefas.
- 08.17–20: homologação, ativação controlada, estados/expiração operacionais e respectivos resultados exigem evidências distintas. As verificações sintéticas deste incremento não homologam agentes nem alteram os controles atuais.
