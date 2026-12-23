# Etapa 13.02: API administrativa de rascunhos de modelos locais

## Escopo técnico
- `GET /api/admin/local-model-drafts/history` (opcional `?after=<0..256>`, decimal canônico; página máxima 20) e `POST /api/admin/local-model-drafts` (corpo JSON UTF-8 estrito, limitado a 8192 bytes). Não existem parâmetros de proprietário ou endpoint controlados pelo cliente.
- Política `RacWalletOwner`, sessão `RacSession`, CSRF literal `X-RAC-CSRF: 1` também no GET, rotas literais, respostas `no-store` inclusive desafios. Metadados públicos projetados sem digest, endereço do modelo, senha, identificador da sessão ou JSON persistido.
- O armazenamento revalida usuário, função, nome, fingerprint da versão de senha e sessão não expirada sob bloqueio por proprietário e transação serializável, incluindo rechecagem ao final. Histórico append-only e CAS/idempotência preservados.
- A configuração independente `Specialists:AnaAdvisory:LocalChecklist:DraftManagement:Enabled` permanece ausente/desligada por padrão. O endereço canônico local é exclusivamente o já configurado no servidor; não há cliente Ollama, consulta ao modelo ou chamada de rede. Divergência/revogação observada ou reload invalida o gate até reinício; rechecagem antes de gravar, confirmar e responder. Uma revogação após commit pode suprimir a resposta, não desfaz um rascunho inerte já persistido.
- Conflito de revisão/replay retorna 409; indisponibilidade do gate/esquema retorna 503 sem detalhes. As declarações não aprovam qualidade/licença, não promovem modelo, nem autorizam ações financeiras.

## Limites
A entrega não configura nem habilita o gate em qualquer ambiente, não altera grants ou migrations, não inicia processo operacional, não consulta dados privados, não acessa modelos reais e não habilita ordens. A aplicação de configuração e a homologação operacional são independentes. Testes usam somente LocalDB descartável GUID e listener loopback sem inferência.

## Evidencia tecnica
RED: 4 CS1061 esperados por ausencia das rotas e metodos atrelados a sessao. GREEN Release: 8 casos HTTP/sessao novos + 4 regressivos de persistencia, total 12 aprovados, 0 falhas, 0 ignorados. Fixtures GUID removidas (0 restantes dos dois prefixos). Regressao integral posterior depende da integracao coordenada.
