# Etapa 39.05 — PWA local e aviso offline sem dados privados

26/12/2026. Incremento tecnico isolado na base c1ad325. Nao encerra 39.05 nem implica homologacao da etapa 39.

## Escopo

- Entrada RAC Web existente: manifest com identidade, escopo e entrada raiz locais, modo standalone, pt-BR e PNGs proprios de 192/512 px.
- Registro discreto e tolerante a erro exclusivamente em contexto seguro, no mesmo origin, sem solicitacao de permissoes, sem prompt ou instalacao forcada. Atualizacao do worker por rede.
- Intercepcao exclusiva de navegacao GET para as URLs literais / e /index.html do mesmo origin. Query ou fragmento literal, outras rotas, recursos, API, chamadas de escrita e fetches comuns nao sao tratados pelo worker. A navegacao usa rede com cache no-store; respostas HTTP (inclusive 401, 403 e 302) nao sao trocadas por aviso offline.
- Apenas rejeicao de fetch gera HTML generico 503, sem dados do usuario, formularios, scripts, acoes ou mensagens de erro da origem. Headers no-store, CSP restritiva, nosniff e no-referrer. Sem Cache Storage/IndexedDB/localStorage, sync, push, leitura de cookies, replay ou fila offline. Nenhuma mudanca de API/autenticacao, risco, autorizacao ou ordens.
- Nao altera o cache normal dos demais recursos do navegador; nao declara limpeza de cache existente, garantia contra recuperacao do historico de navegacao ou seguranca integral do browser. A consulta exige rede e sessao autorizada. Sem deploy.

## Evidencias

RED Node (RDC PID27644): NODE_EXIT=1, novos testes falharam pela ausencia do link/manifest e scripts previstos. GREEN Node (PID23288): 10/10 aprovados, zero falhas/ignorados, 0,44 s (6 novos testes e 4 regressivos PAPER). Casos negativos incluem API/login, rotas privadas, outros recursos, query mesmo vazia, fragmento literal, rota codificada, resposta HTTP 401/403/302, outro origin e metodos POST/HEAD. Resposta offline generica e ausencia de persistencia verificadas.

Build e regressao serial (PID22596, terminal exit0):
- Restore exclusivamente fonte local vazia, sem PackageReference, RESTORE_EXIT=0. Guards host RAM 8,88/8,34 GiB e CPU 42/46%, heavy0.
- Web Release -m:2 sem restore: BUILD_EXIT=0, zero avisos/erros, 11,79 s. Os cinco assets PWA constam em staticwebassets.build.json.
- Segundo guard RAM 7,63/7,53 GiB, CPU 56/44%, heavy0.
- Node 11/11 aprovados, 0 falhas/ignorados, NODE_EXIT=0, 6,84 s. Inclui browser Edge real headless, perfil descartavel, servidor HTTP loopback com allowlist de arquivos reais e API sintetica somente GET/401. O browser leu manifest sem erros, confirmou o service worker ativo com escopo exato e controle de navegacao, recebeu 401 sintetico por rede e comprovou Cache Storage vazio antes/depois. Rejeicao real de fetch (socket encerrado no fixture) mostrou resposta 503 do worker sem dados, formulários ou scripts. Servidor fechado e perfil temporario removido.
- Nenhum acesso do browser a API operacional, sessao real, credencial ou mercado; nao houve deploy nem SQL. O teste de navegador foi servido por fixture loopback, nao pela composicao operacional. Build comprova inclusao de assets; MIME/entrega do servidor operacional, dialogo de instalacao em aparelho real, iOS/Android, navegacao completa, leitor de tela, preferencias e assistente do proprietario permanecem pendentes.

## Lacunas

39.01–39.04 e 39.06 preservados. 39.05 avanca o manifest, assets e comportamento offline seguro em origem de teste; instalacao efetiva, demais interfaces, acessibilidade por tecnologias assistivas e autorizacao/aceite independente ainda nao comprovados. Checklist mestre nao modificado. Sem novo percentual de homologacao.
