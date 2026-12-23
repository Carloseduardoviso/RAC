# Etapa 13.22 — observação HTTP local, isolada

## Entrega técnica parcial

Integração opt-in da observação agregada existente ao ciclo de vida da API:
- `Specialists:AnaAdvisory:LocalGatewayObservationEnabled`: somente valor explícito true na inicialização; ausente, falso ou inválido mantém desativado. Não foram modificadas configurações existentes.
- Ao iniciar, o serviço cria um único observador limitado em memória; não inicia tarefas de fundo, chamadas a modelos ou exportadores. Reload de qualquer configuração revoga a observação até reiniciar. Desativação explícita percebida em leitura também revoga. Desligamento descarta o listener.
- GET literal `/api/ana/local-gateway/diagnostic-metrics`, sem query ou corpo, sem parâmetros; política RacWalletOwner, uma identidade RacSession autenticada com um identificador GUID não vazio e uma única permissão Administrator; exige um cabeçalho X-RAC-CSRF com valor 1. O middleware existente valida sessão no ingresso. O endpoint não faz consulta SQL adicional.
- Resposta no-store/nosniff, formato text/plain; version=0.0.4 somente com snapshot reconciliado. Sem coleta, agregado incompleto, revogação ou inconsistência => 503. Nenhuma exportação anônima.
- O agregado é de processo, com rótulos fixos, sem prompt, resposta, identificador de modelo, agente, conta ou usuário. Não interpreta amostras de zero tokens externos como comprovação de ausência de tráfego, custo monetário, consumo elétrico ou execução autorizada. Não é correlação de chamadas individuais. Configuração alterada após a resposta entregue não recupera os dados que já foram lidos.

## Evidências

Worktree isolada Stage13-ObservationHttp, base 1f77c55; restauração exclusivamente do cache NuGet local (-m:2). RED 6928: CS0103, módulo ausente. Primeiro GREEN 23512: compilação da API aprovada, teste não compilou por visibilidade interna CS0122; corrigida exposição de métodos de registro e mapeamento, mantendo o runtime privado. GREEN 10672: build Release, 146 aprovados, zero falhas, zero ignorados, incluindo 8 casos HTTP novos e regressões do coletor, gateway, advisory e arquitetura. Dois avisos pré-existentes (CS8620 e xUnit2031). Sem acesso a SQL na fixture (factory sentinela); autenticação usa middleware real com ticket sintético e substituição exclusiva da validação do ticket no teste.

Os casos exercitam configuração ausente/falsa/inválida, impossibilidade de ativação posterior por reload, snapshot completo e repetível, proteção contra identidade inválida/duplicada, operador/revisor/anônimo, cabeçalho CSRF ausente/duplicado, query, corpo e POST, supressão de snapshot incompleto e revogação permanente por reload ou desativação.

## Limites de homologação

Não foi habilitada a opção na instância operacional, não foi configurado scrape Prometheus, Grafana, Loki, Tempo ou OpenTelemetry, nem verificado fluxo de telemetria operacional. Não foram alterados Docker, serviço, ordens, credenciais, migrations, configuração de host ou bancos de dados. Esta entrega não homologa 13.22 integralmente: autenticação de coletores monitorados, retenção, painéis, logs/traces sanitizados, métricas de capacidade e validação real controlada continuam pendentes. Qualquer habilitação deve manter autorização e exposição restrita, não reutilizar cookie de usuário em scrape e passar por revisão de segurança.
