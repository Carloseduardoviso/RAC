# RAC University — interface de captura explícita de demanda de liderança

## 08.16.14 / 16.05, incremento Web

Link de administrador na University e página própria. Limites declarados canônicos (1 a 1000)
para subordinados e tarefas abertas, confirmação explícita por checkbox inicialmente desmarcado
e botão dedicado. A confirmação é consumida a cada clique, exigindo uma nova ação consciente
para outra captura. A interface revalida a sessão de administrador antes de enviar o POST.
Não existe captura na carga da página, no retorno, na mudança de campo ou em segundo plano.

O proxy encaminha somente o POST literal /api/admin/university/leadership-demand-receipts,
com uma única sessão RAC canônica e X-RAC-CSRF: 1. Corpo JSON até 512 bytes, três campos
exatos e acknowledgement booleano true; reserializa apenas limites canônicos e confirmação.
Rejeita query, aliases de cookie, compressão/chunked, parâmetros extras, campos duplicados
e outros métodos. Orçamento total 15 s incluindo leitura do upload e resposta, 8 KiB no
retorno, no-store, sem encaminhar cabeçalhos de identidade/erro privado ou redirecionamento.
O contrato explícito verifica SHA-256 V1, Created, dois limites iguais aos enviados,
contagens inteiras limitadas, status DECLARED_THRESHOLDS_METADATA_ONLY e seis flags false.

No navegador, 20 s totais para verificação e captura, controle de geração, cancelamento,
sem repetição automática ou armazenamento local. Mudança de limite, expiração, falha,
saída da página ou resposta inválida limpam o painel e invalidam a confirmação.
Se o POST já foi enviado, resultado incerto é explicitamente informado: o servidor
pode ter registrado a evidência e o navegador não deve afirmar que nada foi capturado.

Somente agregados e digest são exibidos, nunca identificadores de agentes, nomes,
descrições, JSON de evidência, autor ou dados privados. Nenhum registro de agente,
proposta, treinamento, certificação, ativação, reserva, ordem ou permissão é criado.
O servidor existente mantém a responsabilidade por sessão, arquivo imutável e idempotência;
o recibo consultivo não é prova de autoria, capacidade real ou aprovação independente.

## Evidências

RED: 5 falhas esperadas (HTTP 404 da rota ainda ausente e script DOM inexistente).
GREEN: 24/24 testes University, 0 falhas; builds Release, Debug e Homologation com 0 avisos/erros. Logs stage0816-leadershipreceiptweb-red.log e -green.log.
Testes DOM e upstream HTTP fictício em loopback, sem consultar ou capturar dados reais.
Nenhuma migration operacional, deploy, push ou ordem.
Homologação operacional, capacidade/competência real e aprovação independente pendentes.
