# Etapa 13.17–19 — resumo diagnóstico local

Entrega incremental em continuidade à observação HTTP da etapa 13.22, base a88bf2a. A auditoria de código mostrou que a política de recursos da etapa 17 opera sobre observações declaradas; RacOperationalResourceReader não está conectado a este fluxo operacional. A comparação da etapa 40 é consumida pelo preflight de ciclo de vida sobre amostras declaradas. Não há fonte operacional de custo por tarefa da etapa 22 disponível neste fluxo. O recibo do checklist é retornado temporariamente pela sua API, não é registro persistido disponível para junção com as métricas do processo.

## Entrega técnica

GET literal /api/ana/local-gateway/diagnostic-summary: reutiliza o mesmo observador, política RacWalletOwner, sessão de administrador exata, CSRF, no-store/nosniff, rejeição de query/corpo/métodos não autorizados, opt-in explícito no startup, revogação em reload. Não há registro, ativação ou coleta adicional.

O resumo apresenta versão de evidência e códigos fixos de status/reconciliação/anomalias. Apenas agregado reconciliado contém contagens por protocolo/resultado fixo, totais de tentativas/sucesso/falha, média de latência por tentativa concluída, totais de tokens locais reportados pelo provedor nos sucessos e contagem de amostras de zero externo por contrato. SHA-256 do texto agregado canônico é uma impressão digital da evidência, não uma identidade de tarefa ou prova de origem. Sem observações ou com contagens/contratos inválidos, HTTP 503 expõe apenas diagnóstico sem totais nem hash.

Orçamento declarado de tokens externos é zero; isto não mede egress nem faturamento do host do modelo. CPU, GPU, RAM, VRAM, disco, fila, joules, custo monetário e custo por tarefa são explicitamente desconhecidos (null, NOT_COLLECTED). Não há cálculo de energia a partir de duração, correlação por tarefa, inferência de veracidade semântica, aprovação independente, autorização de ativação, execução ou negociação. Nenhum prompt, resposta, conta, modelo, agente, usuário ou credencial integra o resumo.

## Evidências

Worktree Stage13-ObservationSummary, restauração cache NuGet local, -m:2. RED 33748 compilou, mas PowerShell interrompeu a impressão do resumo pela saída de erro; repetição sem build PID9756 confirmou quatro casos com falha esperada HTTP404. GREEN PID26464: Release exit 0, 158 aprovados, zero falhas e zero ignorados, 4s de execução; 4 novos casos HTTP e regressões do observador, gateway, checklist, advisory e arquitetura. Dois avisos preexistentes CS8620/xUnit2031. A fixture usa ticket sintético com middleware de autenticação, factory SQL sentinela (zero chamadas). Sem execução de modelo, consulta externa ou coleta física no ensaio.

## Pendências

13.17: cadeia persistida de evidências explicáveis por tarefa, fontes/revisores verificáveis e validação de incerteza. 13.18: anomalias de mercado, dados e operações, alertas e bloqueios operacionais. 13.19: inventário e benchmark real de hardware autorizado, coleta de capacidade/fila/energia, custos físicos e custo por tarefa. 13.22: autenticação de coletores e homologação operacional da infraestrutura de observabilidade. Nenhuma configuração/serviço/Docker/banco/ordem financeira foi alterada.
