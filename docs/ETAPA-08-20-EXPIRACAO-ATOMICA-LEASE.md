# 08.20 - limpeza de expiracao atomica em homologacao temporaria

Base 423754c. Revisao identificou a corrida entre a leitura de expiracao
pelo worker e o encerramento posterior. Uma janela antiga poderia ser
expirada, encerrada pelo administrador e substituida por nova janela
autorizada antes da segunda chamada do worker; o encerramento generico
revogaria a credencial nova, mesmo que a janela estivesse vigente.

A limpeza agora usa ExpireIfDueAsync: sob a mesma transacao Serializable
e lock por agente que protegem inicio e encerramento, rele a ultima
entrada de homologacao e verifica se a expiracao atual esta vencida.
Se houver nova janela vigente, nao grava nada nem revoga credencial.
O encerramento explicito continua com a semantica anterior. Entrada
malformada/ausente permanece negada pela autenticacao, sem inventar
expiracao. A leitura preliminar do worker e apenas uma otimizacao.
Nenhuma nova rota de ativacao, permissao, credencial ou migracao.

RED PID 12972: restore somente em cache; build Release falhou com CS1061
esperado em dois pontos pela ausencia de ExpireIfDueAsync; exit 1.
As provas GREEN usam apenas banco LocalDB de nome aleatorio descartavel
e credenciais ficticias em memoria. Nenhum token/hash e publicado.
As alteracoes nao comprovam estado do ambiente operacional, sessao
real, autenticacao concorrente integral ou homologacao da etapa.

GREEN: build Release PID34248 exit 0, zero erros; SQL/HTTP sequencial PID22032
exit 0, seis aprovados (dois novos, homologacao HTTP, dois credenciais,
memoria HTTP), zero falhas/ignorados, 80.28 s. Cleanup LocalDB PID12684:
contagem dos quatro prefixos descartaveis = 0. Nenhuma ordem criada.
