# RAC University — consumo autenticado do laboratório sintético V2

Incremento técnico 08.16.06, 16.03/04/05/21: GET literal
/api/admin/university/synthetic-lab?memberId=<id-canônico>. Somente proprietário RAC
autenticado (RacWalletOwner). Sem body, compressão, parâmetros extras, escolha de
papel, cenário, versão ou plano pelo chamador. Registro existente, papel e plano
canônico atual revalidados; registro, owner e sessão persistidos lidos no mesmo
snapshot Serializable, com rechecagem da sessão antes e depois da execução.
Erros 400/401/403/503 genéricos, inclusive falhas de autenticação SQL; no-store.

Executa apenas o catálogo puro e fixo RacOrganizationTrainingExerciseV2, não agente
ou treinamento. Projeção explícita: identidade selecionada, ID e status do plano,
versão/modo, hash de simulação, módulos com status e casos (ID de caso, esperado,
observado, comparação), cinco flags false. Limite de sete módulos, quatro casos
por módulo, tokens e resultados ASCII limitados e resposta UTF-8 de até 8 KiB;
inconsistência falha fechada. Não são retornados inputs JSON, hashes de inputs,
nomes, identificadores de terceiros, símbolos de fixtures, ator, memória ou
evidência privada. O hash de simulação não representa prática ou fonte autenticada.
Competência não homologada permanece sem casos; resultados de políticas simuladas
não são convertidos em TrainingPolicy.Observation.

A leitura não realiza qualquer SQL/HTTP fora do registro e sessão local do endpoint,
não grava declarações, avaliações, recibos, agente, credencial, tarefa, ordem,
não acessa rede de corretora e NÃO concede treino, certificação, ativação ou negociação.
Nenhum endpoint operacional foi invocado nesta entrega.

## Evidência

RED: 5 falhas esperadas da rota ausente (HTTP 404, stage0816-syntheticlab-api-red.log). GREEN: 54/54 testes University, V1/V2, TrainingPolicy e Certification, 0 falhas/ignorados, Release compilou, 2,2857 minutos (stage0816-syntheticlab-api-green.log). Zero bancos de fixture restantes. Fixtures Kestrel loopback,
LocalDB descartável por GUID, contas fictícias, testes owner, operador, reviewer,
registro pendente, alteração de plano, limite e contrato dos resultados, entradas
inválidas, schema ausente, papel de fundador incoerente, revogação e zero alterações
nos dados de organização, recibos, declarações ou ordens.

## Pendências

Consumidor Web manual, demais módulos especializados, evidência de execução prática
real e homologação independente. Nenhuma migration operacional, deployment, push
ou operação financeira. Não declarar etapa integralmente concluída.
