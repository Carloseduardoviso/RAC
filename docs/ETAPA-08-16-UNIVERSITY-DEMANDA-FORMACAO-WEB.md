# RAC University — demanda por competência (Web)

## Incremento 08.16.03 / 16.05

Em RAC University, o proprietário autenticado tem acesso ao link "Demanda consultiva de formação".
A página permite declarar uma hipótese inteira de 1 a 1000 tarefas por especialista, consultar
manualmente e visualizar apenas competências com lacuna positiva, contagens agregadas e os módulos
V1 dessas competências. Sem IDs de membro/tarefa/candidato, nomes, descrição, plano individual ou
memória. Não cria candidatos, agentes ou formação e não comprova capacidade real.

O proxy Web usa somente GET literal /api/admin/university/formation-demand?capacityPerSpecialist=N
com uma única sessão RAC canônica, sem encaminhar cabeçalhos de identidade, corpo, cookies alheios
ou respostas de erro privadas. Rejeita aliases de cookie (caixa ou codificação), inclusive se houver
um cookie aparentemente válido. No-store; 15 s totais (cabeçalhos e corpo), cancelamento pelo cliente,
8 KiB, sem compressão ou redirecionamento. Valida campos exatos sem duplicidade, seis competências
permitidas em ordem ordinal, módulos exatos, contagens inteiras limitadas e coerência da lacuna
estimada. As seis flags de autoridade/disponibilidade são obrigatoriamente false.

Na página, a sessão é conferida antes da exibição e revalidada antes de cada consulta; orçamento
total 20 s. Alteração da hipótese, falha, expiração e pagehide limpam imediatamente o resultado e
invalidam respostas antigas. Nenhum armazenamento local ou envio automático.
Capacidade planejada e candidatos pendentes são hipóteses/contagens, nunca competência comprovada.
Nenhuma lacuna positiva não comprova capacidade efetiva ou ausência de demanda.

## Evidências

RED inicial: cinco falhas esperadas (404 na nova rota Web e script DOM ausente).
GREEN inicial: 19/19 testes University incluindo HTTP real em loopback com upstream fictício,
DTO inválido, autenticação, rota, cancelamento de corpo e testes de DOM. Builds
Release, Debug e Homologation sem erros. Revisão de ambiguidade de cookie adicional:
RED 200 indevido com alias + cookie válido, corrigido para 401 e revalidação das mesmas três consultas.
GREEN final: 19/19 testes University, 0 falhas, 3 builds sem avisos/erros. Os logs de execução permanecem no registro de auditoria local.

## Limites

Não foi consultada fila real, nem executado treinamento, verificação de disponibilidades,
criação de agente, operação financeira, migração operacional ou deployment.
A aprovação independente, evidência de prática/competência, integração operacional e homologação
das etapas completas permanecem pendentes. Este incremento não marca aceite integral.
