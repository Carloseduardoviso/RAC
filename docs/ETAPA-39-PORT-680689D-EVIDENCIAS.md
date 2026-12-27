# Etapa 39 — evidencias de port e ensaio Web compilado

Port seletivo nos commits 67e5902/d890e9a, base 680689d: 13 blobs finais identicos aos commits originais 5beebd2/812add6, nenhum conflito e diff check aprovado. Originais preservados.

- Node local serial: 16/16 aprovados, zero falhas/ignorados, 0,72 s, exit0.
- Guard de tres amostras: 6 workers identificados por PID/inicio, CPU delta <=0,1 s, zero ACTION; CPU 7/2/15%, RAM 10053624/10020912/9979788 KiB. Restore cache-only (fonte local vazia, sem PackageReference) 77 ms, build Web Release -m:1 no-restore/nr:false 4,19 s, zero avisos/erros, exit0; manifest de build inclui sete assets PWA e patrimonial.

## Ensaio independente de Kestrel/Edge — parcial

Fixture preparada exclusivamente na worktree, ainda NAO integrada nem aprovada: servidor Kestrel em porta dinamica loopback, API ficticia em outra porta dinamica, perfil Edge descartavel, proxy de negacao sem encaminhamento externo, sem credencial real, sem API/DB operacional. Guard de tres amostras com zero ACTION, seis workers idle e RAM >5 GiB em cada tentativa.

- Tentativa 1: Browser test exit1 na espera do resultado sintetico apos acionamento do submit via CDP rawKeyDown Enter. Perfil removido, zero perfis restantes. Nenhum ajuste no aplicativo.
- Tentativa 2: apos verificar validade dos campos e acionar o submit existente por click DOM, resultado sintetico renderizado e duas tabelas localizadas. O ensaio passou pelos checks anteriores de assets reais Kestrel (MIME manifest+json, JS e PNG, HTTP 200), API anonima 401/no-store, manifest lido sem erros, escopo/controle do service worker, cache vazio, skip link Tab/Enter focalizando o main, formulario valido e resultado sintetico. O teste interrompeu em details.open=false apos tentativa de acionar summary via CDP rawKeyDown Enter; nao comprova navegacao por teclado das regioes de tabela, overflow nos viewports ou fallback testado durante encerramento Kestrel. Browser test exit1, zero perfis restantes, processos proprios terminados.
- A comprovacao anterior do worker 503 offline em fixture HTTP/Edge e a regressao Node continuam validas; nao confundir isso com aprovacao integral do novo ensaio Kestrel/Edge.

Naquela janela o harness experimental permaneceu isolado e fora do commit. Nenhuma implantacao, alteracao operacional, ordens ou conclusao de checklist.

## GREEN — Kestrel/Edge real, teclado e offline

Terceira execucao, harness corrigido sem alterar aplicativo: CDP keyDown com text/unmodifiedText e keyUp para teclas de ativacao de texto, em vez de rawKeyDown isolado. Trace restrito a eventos trusted do controle sintetico (sem dados ou credenciais). Mesmo artefato Release ja compilado, nenhuma nova compilacao nem alteracao de fonte do Web. Tres amostras do guard: CPU 11/5/7%, RAM 9769108/9642576/9662280 KiB, seis workers inequivocamente ociosos e zero ACTION. Teste 1/1 aprovado, zero falhas/ignorados, BROWSER_EXIT=0, 2,18 s para teste e 7,17 s para suite. OWNED_PROFILES_LEFT=0, encerrados processos e servidores proprios.

Checks reais no Web Kestrel loopback e Edge isolado:
- Manifest e worker/registro/PNGs servidos com HTTP 200 e MIME correto (manifest+json, JavaScript, PNG); manifest parseado pelo browser sem erros, escopo raiz e worker ativo/controlando navegacao; cache vazio.
- API ficticia configurada exclusivamente na porta loopback: 401/no-store anonimo e autorizacao ficticia, nenhum cookie/Authorization real. Skip link visivel foco Tab e Enter leva ao unico main.
- Formulario valido, envio pelo Enter com keydown e click trusted, exatamente um POST SYNTHETIC_PAPER, CSRF de fixture, resultado hipotetico renderizado. Os dois summaries focaveis/tabIndex 0 e inicialmente fechados expandem por Space real com keydown/keyup/click trusted; Tab entra na regiao rolavel com foco visivel. Captions unicas e correctos scope col/row.
- Viewports 320/390/1366 sem overflow horizontal do documento; tabela com scroll contido em mobile, botao >=44 px, main unico e IDs sem duplicatas.
- Cache Storage vazio antes/depois. Ao encerrar exclusivamente o processo Kestrel do fixture, navegacao raiz produziu 503 do service worker, sem formularios, scripts, botoes ou resposta privada. Sem operacao real, sem rede externa (proxy deny), sem credenciais, sem API/DB operacional. O novo harness passou integralmente e pode ser integrado.

Limites: teste em navegador desktop headless, viewport emulado, API sintetica, sem instalar em dispositivo real, validacao WCAG completa ou teste de leitor de tela. Etapa 39 permanece parcial; sem homologacao de todos os requisitos 39.01–06.
