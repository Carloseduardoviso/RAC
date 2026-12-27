# Etapa 39 — evidencias de port e ensaio Web compilado

Port seletivo nos commits 67e5902/d890e9a, base 680689d: 13 blobs finais identicos aos commits originais 5beebd2/812add6, nenhum conflito e diff check aprovado. Originais preservados.

- Node local serial: 16/16 aprovados, zero falhas/ignorados, 0,72 s, exit0.
- Guard de tres amostras: 6 workers identificados por PID/inicio, CPU delta <=0,1 s, zero ACTION; CPU 7/2/15%, RAM 10053624/10020912/9979788 KiB. Restore cache-only (fonte local vazia, sem PackageReference) 77 ms, build Web Release -m:1 no-restore/nr:false 4,19 s, zero avisos/erros, exit0; manifest de build inclui sete assets PWA e patrimonial.

## Ensaio independente de Kestrel/Edge — parcial

Fixture preparada exclusivamente na worktree, ainda NAO integrada nem aprovada: servidor Kestrel em porta dinamica loopback, API ficticia em outra porta dinamica, perfil Edge descartavel, proxy de negacao sem encaminhamento externo, sem credencial real, sem API/DB operacional. Guard de tres amostras com zero ACTION, seis workers idle e RAM >5 GiB em cada tentativa.

- Tentativa 1: Browser test exit1 na espera do resultado sintetico apos acionamento do submit via CDP rawKeyDown Enter. Perfil removido, zero perfis restantes. Nenhum ajuste no aplicativo.
- Tentativa 2: apos verificar validade dos campos e acionar o submit existente por click DOM, resultado sintetico renderizado e duas tabelas localizadas. O ensaio passou pelos checks anteriores de assets reais Kestrel (MIME manifest+json, JS e PNG, HTTP 200), API anonima 401/no-store, manifest lido sem erros, escopo/controle do service worker, cache vazio, skip link Tab/Enter focalizando o main, formulario valido e resultado sintetico. O teste interrompeu em details.open=false apos tentativa de acionar summary via CDP rawKeyDown Enter; nao comprova navegacao por teclado das regioes de tabela, overflow nos viewports ou fallback testado durante encerramento Kestrel. Browser test exit1, zero perfis restantes, processos proprios terminados.
- A comprovacao anterior do worker 503 offline em fixture HTTP/Edge e a regressao Node continuam validas; nao confundir isso com aprovacao integral do novo ensaio Kestrel/Edge.

O harness experimental permanece isolado e fora do commit; deve ser corrigido e verificado antes de eventual integracao. A etapa 39 ainda nao esta totalmente homologada. Nenhuma implantacao, alteracao operacional, ordens ou conclusao de checklist.
