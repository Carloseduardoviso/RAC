# Etapa 08.16.22 - verificacao visual e acessibilidade do preview Web

Base fa2d84498611d67e49bb8677c41592fa5e153779, preview API/HTML/JS integrado. Objetivo: verificar em Edge real headless isolado, sem API autentica, banco, sessao real, ordens ou acesso remoto operacional. O teste serve os tres arquivos da pagina em loopback e devolve fixtures GET apenas, com cookie ficticio no perfil descartavel e CSP restritiva. Nao instalar navegador nem dependencias.

## Aceite mensuravel

- Edge via CDP e perfil temporario, larguras 320/390/1366 px, painel oculto sem sessao ou perfil operador; sessao ficticia administrador mostra painel somente consultivo.
- Labels associados aos IDs, Tab entre campos e botao, foco visivel, Enter aciona somente GET, um unico botao no formulario; status role=status/aria-live=polite/aria-atomic=true e resultado legivel sem overflow no painel, alvo toque >=44px.
- Fixtures com IDs de ate 80 caracteres, SHA de 64, posicao desconhecida, bloqueio de drenagem, declaracao negativa e flags false. Confirmar motivo, estado nao homologado, ausencia de autorizacao, sem exibicao de nome/memoria/subordinado nem injeção HTML.
- Resposta 403 limpa resultado/IDs e oculta painel; perfis operador/anonimo nao emitem consulta de sucessao. Todos requests GET, sem rotas mutaveis.
- Caso encontrado problema, corrigir exclusivamente CSS escopado e ARIA do painel novo em agent-admin.html. Nao alterar outros paineis, API, proxy, auth, credenciais, Program, banco, risco, ambiente ou producao.

## Evidencias

- Teste Edge escrito antes da correcao. Primeiras execucoes RED do harness: CDP rawKeyDown sem text para Enter nao acionava botao; diagnostico provou foco no submit, campos 80/80 caracteres, botao habilitado, nenhuma consulta. Corrigido apenas harness para keyDown com CR, sem mudar mecanismo de submissao.
- RED comportamental real: 320px, status sem aria-atomic, botao 35px, painel scrollWidth 679/clientWidth 283, resultado scrollWidth 661/clientWidth 247. Labels, foco Tab/Enter, texto de bloqueio e protecao contra injeção ja aprovados. NODE_EXIT=1, tempo 1,811s. Guard CPU19/49%, RAM9,97/9,85 GiB.
- Ajuste minimo somente agent-admin.html: CSS sob IDs do novo painel/resultado, ajuste de largura, wrapping de hashes/IDs, min-height 44px nos controles, foco visivel e aria-atomic no status. Nenhuma alteracao em outros paineis, scripts, API ou proxy.
- GREEN Edge real headless isolado: 1/1 aprovado, zero falhas/ignorados, NODE_EXIT=0, teste 2,266s e total 2,410s. Guard CPU20/24%, RAM9,76/9,73 GiB. Larguras 320/390/1366, labels, teclado e foco, alvo >=44px, painel/resultado sem overflow, anuncio atomico e texto bloqueado/nao homologado. Quatro GET de preview (tres sucesso, um 403), nenhuma mutacao, perfil operador/anonimo oculto e sem consulta, nenhum marcador privado nem script injetado.
- Logs stage08-succession-browser-red-20261222.log, stage08-succession-browser-diagnostic-20261222.log, stage08-succession-browser-layout-red-20261222.log e stage08-succession-browser-green-20261222.log.
- Teste serve arquivos estaticos em loopback, sem build .NET necessario, sem API real ou navegador/perfil pessoal. Nao houve acesso a banco, credencial real, deploy, ordem, risco ou ambiente operacional.
- Validacao visual automatizada do novo painel, nao auditoria WCAG completa do restante da pagina. O aceite browser nao equivale a homologacao operacional, nem prova autenticacao real; consulte ETAPA-08-16-22-PREVIEW-HTTP.md para teste HTTP e ETAPA-08-16-22-PREVIEW-WEB.md para proxy/DOM. Nenhuma subetapa integral concluida.
