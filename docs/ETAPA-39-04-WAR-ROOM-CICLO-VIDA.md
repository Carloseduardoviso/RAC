# Etapa 39.04 — validade temporal e ciclo de vida do War Room

Incremento tecnico isolado de seguranca/usabilidade do painel consultivo. Base Git:
`916ef337eb8a4fe2746d8670d48ac01f077c7fc1`.

## Defeito e correcao

O painel verificava a validade do diagnostico apenas no recebimento e aceitava
a fronteira de cinco minutos. Uma aba suspensa, retorno do cache de navegacao
ou resposta de consulta obsoleta podia manter ou repor indicadores/incidentes
sem revalidacao. A correcao usa o instante da observacao mais cinco minutos
como limite exclusivo; no limite ou depois, a evidencia deixa de ser valida.
O temporizador e limitado, recalculado pelo relogio atual e protegido por
identidade e geracao. O retorno de visibilidade verifica o relogio sem nova
consulta; uma inversao anterior a observacao limpa o painel. O evento
`pagehide` cancela consulta/temporizador, invalida a geracao, retira textos,
tabela, indicadores e cor anteriores, mantendo apenas orientacao manual
generica. O `pageshow` persistido refaz a consulta somente leitura existente;
as continuacoes de fetch/JSON, erro e finally obsoletos nao alteram a interface
ou o botao de uma consulta mais nova.

A rota permanece `GET /api/risk/safety-monitoring`, com credenciais same-origin
e cache no-store. Nenhum endpoint, HTML, regra de risco, flag, ordem, permissao
ou configuracao operacional foi alterado.

## Evidencias verificaveis

Comando executado em Node, sem servidor ou navegador, usando exclusivamente
respostas, relogio, timers, DOM e eventos simulados em VM:

    node --test --test-concurrency=1 tests/RAC.Web.Tests/war-room-lifecycle.test.cjs tests/RAC.Web.Tests/war-room-runbook.test.cjs

- RED (fonte original SHA256 97904E07CA5947EE18EB87E6165E251FBCA017619AF528E740E0D124452B5CB0): 23 testes, 17 aprovados, seis falhas esperadas, zero ignorados, exit 1. Ausencia de timer em dois casos, aceitacao do limite exato, ausencia de visibilitychange e ausencia de pagehide em dois casos.
- GREEN: 23/23 aprovados, seis novos e 17 preexistentes, zero falhas/ignorados, exit 0; duracao reportada 383,6929 ms.
- `node --check src/RAC.Web/wwwroot/risk-security.js`: exit 0.
- Guardas RED CPU 8/9/5%, RAM livre 9068736/9087452/9114504 KiB; GREEN CPU 24/24/27%, RAM livre 8839720/8822188/8816068 KiB; ACTION=0 e seis workers ociosos em ambos.
- Os 17 testes antigos mantem seus casos e assertions; somente stubs inertes do ambiente de navegador foram acrescentados ao harness. Os seis testes novos foram preservados entre RED/GREEN.

| Arquivo | SHA256 validado GREEN |
| --- | --- |
| src/RAC.Web/wwwroot/risk-security.js | BA2C8FC0BF33EBEB29D6AC515739A9B6F298CE3C17A512541E14E50A830517B7 |
| tests/RAC.Web.Tests/war-room-lifecycle.test.cjs | 318CA499F30466EACF3C06F4A709FAA75B2803CE047AAAD60E706B36D4EAF3AD |
| tests/RAC.Web.Tests/war-room-runbook.test.cjs | 389A951AB7C93D5A969E15157485EFCDFEF5C72D5A609DE77E1B7D94478602C2 |

## Limites

Nao houve navegador real, acesso a perfil de usuario, rede, API real, banco,
dados privados reais, deploy ou operacao financeira. O teste existente de
acessibilidade Edge foi somente inspecionado; nao foi reexecutado neste
incremento e nao cobre eventos de ciclo de vida. Homologacao real de
navegador/bfcache, leitores de tela e dispositivos permanece pendente,
assim como as demais lacunas da etapa 39. A validacao sintetica deste
incremento nao comprova homologacao operacional nem amplia autoridade.
