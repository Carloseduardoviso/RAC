# Etapa 39 - Web e mobile: inventario tecnico e acessibilidade

Base 0e77d38, 2026-12-22. Referencia: ETAPA-24-43-PLANO-DIRETOR; dependencias 15/16/17/19/22. Nenhum ID considerado homologado.

| ID | Cobertura e lacuna |
|---|---|
| 39.01 | RAC.Web index.html/app.js, carteira/posicoes PAPER, historico, broker-admin (etapa 10) e simulador patrimonial ficticio. Incremento de semantica, foco, grade responsiva e calendarios acessiveis no simulador (12/12 testes Node). Falta dashboard executivo integrado, multiativo e verificacao em navegador/tecnologias assistivas. |
| 39.02 | Trading floor, agent-admin e paineis de agentes/advisories. Falta Brain/University e organograma integrados com controles de acesso e navegacao assistiva. |
| 39.03 | improvements, scientific-review, laboratorio/pesquisa no index, Master CLI. Falta integrar Master Plan/competicao/projetos e evidencia de interfaces completas. |
| 39.04 | risk-security.html, paper-risk-review, ana-advisories, paineis de diagnostico. Incremento: navegacao por teclado, landmark, tabela nomeada e responsividade em pagina somente leitura de seguranca. Falta demais relatorios/alertas integrados e homologacao por perfis. |
| 39.05 | HTML responsivo, viewport e incremento de acessibilidade mobile existentes. Manifest/PWA local e aviso offline sem cache de dados: 11/11 testes, Edge em loopback e build Web aprovado ([evidencia](ETAPA-39-05-PWA-SEM-CACHE-PRIVADO.md)). Faltam instalacao efetiva em dispositivo, preferencias, assistente, revisao de seguranca e testes manuais com tecnologias assistivas/permissoes. |
| 39.06 | Inventario e regressoes isoladas; falta decompor tarefas, responsaveis/estimativas, navegabilidade geral, aceite de seguranca e homologacao. |

## Incremento 39.04/05

Pagina risk-security existente e somente leitura: proposta de skip link visivel ao foco, main semantico focalizavel por teclado, nav nomeada, aviso atomico, tabela com caption e cabeceiras scope col, regiao rolavel nomeada com tabindex e foco visivel. Tabela larga permanece contida na regiao; texto extenso quebra, cards e cabecalho responsivos, botao alvo de toque de pelo menos 44px. Sem mudanca de API, JS de consulta, sessao, autenticacao, permissao, conteudo privado, rotas, service worker, cache ou PWA. Nenhuma ativacao/confirmacao de ordem.

Teste de navegador em loopback serve exclusivamente HTML/JS da pagina e GET simulado com incidente longo, nao executa API real nem credenciais. Perfil de navegador temporario isolado; usa instalacao existente, sem dependencias novas. Verifica teclado Tab/Enter, landmarks, tabela, foco, overflow em viewports 320/390/1366 e texto nao executado. Nao equivale a teste completo WCAG, leitor de tela ou dispositivo real.

## Evidencia
- RED navegador Edge/Node real: 0/1 aprovado, falha esperada "Missing keyboard bypass and focusable main landmark", NODE_EXIT=1, RAC-Stage39-RED.log. Incidente sintetico ja renderizava.
- GREEN navegador: 1/1 aprovado, 0 falhas/ignorados, NODE_EXIT=0, RAC-Stage39-GREEN.log; viewports 320x640, 390x844 e 1366x768, Tab/Enter real via DevTools, foco visivel, sem overflow horizontal da pagina, scroll de tabela contido em mobile, botao >=44px, texto HTML malicioso permanece texto e somente GET sintetico.
- GREEN regressao Node serial: 10/10 aprovados (1 novo browser +9 testes existentes de pareceres/risco PAPER), zero falhas e ignorados, 2,495s, NODE_EXIT=0, RAC-Stage39-FINAL.log. Guard CPU 20%/27%, RAM 9,24/9,41 GiB, sem testhost.
- Build Web Release -m:2: 0 avisos, 0 erros, DOTNET_EXIT=0, 7,92s; RAC-Stage39-WEB-BUILD.log. Asset HTML consta na manifest staticwebassets.build.json com fingerprint. Guard CPU 50%/43%, RAM 9,37/9,46 GiB. Nao foi executada suite .NET, deploy ou API real.
- Checklist mestre permanece inalterado; validacao manual com leitor de tela, contraste integral, dispositivos reais e PWA completa pendentes.

## Incremento 39.01/39.05 — simulador patrimonial ficticio acessivel

26/12/2026, base do incremento 5beebd2. Na pagina existente patrimonial-simulation.html/.js, adicionados skip link e unico main focalizavel, foco visivel, campos/controles com grade limitada ao contenedor e alvos de toque previstos de 44 px; status atomico informa conclusao sem regiao live contendo toda a tabela. Controle cambial indica o grupo que controla. Cada calendario hipotetico tem caption com ID unico e nome por cenario (referencia/estresse), regiao rolavel nomeada focalizavel, cabecalhos com scope col e datas como scope row. Resultados continuam nos mesmos elementos, sem alterar calculo, payload, autorizacao, sessao, endpoints ou flags financeiras.

RED PID24620: 4/6 aprovados; 2 falhas esperadas (ausencia do bypass/main e role da regiao rolavel), NODE_EXIT=1. GREEN PID8580: 12/12 aprovados (6 patrimonial, incluindo 2 novos contratos de markup/DOM simulado, e 6 PWA), 0 falhas/ignorados, 0,56 s, NODE_EXIT=0. Guarda estatica confere IDs unicos e unico main; teste dinamico confirma captions distintas, escopo de cabecalhos e limpeza de resultados, sem chamada adicional. Code review: diff restrito a CSS/semantica/renderizacao, fixture e documento; requisitos de autorizacao e seguranca regressivos mantidos.

Este lote foi exclusivamente Node local leve com fixtures sinteticas, sem browser real, build, teste de leitor de tela, medida real de tamanho/overflow, API operacional, SQL ou deploy. Nao presume conformidade WCAG completa nem homologacao. Permanecem a validacao manual de teclado, responsividade, contraste e tecnologias assistivas, dashboard integrado, multiativos e demais requisitos 39.01-39.06. Checklist mestre inalterado.
