# Etapa 13.02: painel Web de rascunhos locais - plano

## Desenho
Painel estático `local-model-drafts.html/js`, consultivo e administrativo, sem navegação que dispare operações. Reutilizar o proxy autenticado existente por meio de mapeamento separado de dois caminhos literais. O cookie RacSession é enviado ao backend local configurado já existente; API permanece autoridade da sessão e do proprietário. Nenhuma chamada a modelo, endpoint arbitrário ou alteração de configuração.

Entrada explícita: UUID canônico fornecido pelo usuário, revisão esperada 0..255, operação CREATE/REPLACE/ARCHIVE, JSON de até 16 modelos validado com as mesmas fronteiras do store. A confirmação é obrigatória e revogada por alteração de qualquer campo. Digest só é enviado no POST explícito, nunca em URL, saída, console, armazenamento local ou resposta. Ao concluir/falhar/ocultar página, apagar modelos e desarmar a confirmação; sem reenvio automático. Em falha incerta, consultar histórico e usar o mesmo UUID apenas se o usuário explicitamente reconstruir a declaração. Não são realizadas consultas, salvamentos ou ativações automáticas.

Proxy: limitar corpo a 8192 bytes, JSON UTF-8 com chaves exatas e duplicatas rejeitadas; método/rota/query canônicos, CSRF singular também no GET, cookie único filtrado, encaminhar somente DTO validado e horários/recebos sem credenciais. Deadline total 15s incluindo corpo e resposta, abortar a requisição se cliente cancelar; resposta até 128 KiB para 20 revisões de até 16 modelos; verificar formato exato, UUIDs, sequência de revisões, estado, métricas e paginação coerentes, timestamps UTC válidos, indicadores de autoridade/licença/medição falsos e ausência de pins ou dados extras. Erros retornam apenas status sem corpo upstream/cookie. Sem fallback genérico nem redirecionamento.

Navegador: sessão revalidada no início, em toda operação manual e ao voltar via bfcache; trocar proprietário/expirar aborta e limpa estado sem mostrar resultado de outra sessão. Operações concorrentes canceladas por geração, prazo total, edição de seletor ou pagehide. Painel exibe somente recibo/histórico de metadados inertes, no-store e texto seguro. Expirar leitura em 60s. Sem armazenamento persistente nem console.

## Testes
- Proxy real Web com backend HTTP loopback sintético (1 suíte): GET paginado, POST explícito, corpo/CSRF/cookie/rota, adulteração de respostas, limite, timeout/cancelamento.
- DOM VM (4 casos): autorização, confirmação e POST explícito, validação, edição/revogação, resposta incerta, pagehide/bfcache, histórico e expiração.
- Nenhuma sessão, browser, modelo, SQL ou serviço externo real; nenhum grant, migration, deploy ou mudança operacional. Worktree detached 0d72f5c.

## Evidencias 23/12/2026
- RED PID14880: 5 falhas esperadas (rota 404 e script ausente).
- Release PID19364: build aprovado, 0 avisos e 0 erros; 4/5 testes iniciais, fixture DOM corrigida para nao compartilhar objeto mutavel entre cenarios adversariais.
- GREEN PID25296: 21/21 testes, zero falhas/ignorados, 118,83s (5 novos e 16 regressoes); somente backend loopback e DOM VM.
- Revisao: rota e schema confrontados com RacLocalModelDraftEndpoints e RacLocalModelDraftStore; CSS externo, renderizacao por textContent, nenhum endpoint arbitrario. API preserva gate default-off e autoridade de proprietario/sessao. Painel acessivel em /local-model-drafts.html.
- Pendente: regressao integrada, homologacao operacional independente e validacao de sessao real; nenhum modelo ativado, nenhuma consulta SQL ou alteracao operacional realizada.
