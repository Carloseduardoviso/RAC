# Etapa 08.16.22 - preview de sucessao no painel Web

Base 2de80343733467cbc1928ada3744cba98b20fc38, depende do endpoint owner-only implementado em ETAPA-08-16-22-PREVIEW-HTTP.md. O painel ja possui verificacao da sessao humana e perfil Administrator; nova consulta nao concede direitos adicionais.

## Contrato implementado

- Somente GET /api/admin/organization/succession-preview?outgoingId={id}&successorId={id}. Proxy Web aceita caminho literal case-sensitive, exatamente os dois parametros unicos e na ordem canonica, IDs ASCII opacos 1-80 caracteres, RawTarget exato reconstruido; rejeita escapes, extras, duplicatas, case alterado e metodos mutaveis sem chamar backend. Nenhuma rota generica adicional.
- Encaminha somente cookie RAC.Session existente, sem Authorization ou headers de papel falsificaveis; API segue autoridade de acesso, nao confiar em UI/proxy como prova de administrador. Propaga status do backend e no-store. Nenhuma mudanca de cookie/credencial.
- Secao de consulta oculta por padrao, habilitada apenas apos verificacao de administrador ja existente, IDs digitados pelo proprietario. GET same-origin/no-store, nao oferece botao de transferencia/desativacao/ativacao/homologacao. Mostra motivos, estado cadastral, tarefas/posicoes/contagens consultivas, digest e flags confirmando ausencia de homologacao e autorizacao. Nao mostra nomes, conteudo ou metadados de memoria, subordinados, token, revisor nem detalhes internos. Usa textContent, valida os tipos e flags false; falha/alteracao de input/perda de sessao limpa resultado, resposta atrasada nao repovoa painel.
- Nenhuma alteracao operacional. Web Program.cs somente mudancas restritas desta rota, agent-admin.html e agent-admin.js somente montagem/visibilidade da secao, agent-succession-preview.js isolado. Sem alteracao de API, Program da API, banco, schema, risco, segredo, deploy ou push.

## Aceite e evidencias

Testes Node preparados: DOM simulado valida visibilidade owner, GET sem mutacao, flags, omissao de campos extras, erro 503/403, entrada invalida, resposta atrasada e limpeza do resultado. Proxy real em loopback com backend ficticio valida 401/403/200/503, no-store, encaminhamento restrito do cookie, nenhum request ao backend para escapes/duplicatas/parametros extras ou POST/PUT/DELETE. Backend simulado nao substitui teste de autenticacao SQL/HTTP da API; nao usar ambiente real. Teste visual/browser real e homologacao operacional permanecem pendentes.

- RED Release: build exit0; Node 0/3 pela ausencia do novo script e secao HTML, NODE_EXIT=1. Guard CPU29/23%, RAM8,78/8,8 GiB.
- GREEN Release: build 0 avisos/erros, DOTNET_EXIT=0; sintaxe JS exit0; 3 testes novos e broker proxy aprovados. A regressao scientific-proxy falhou startup porque o teste existente procura bin/Debug, ainda nao compilado; nao foi falha da rota.
- Verificacao final: build Debug -m:2, 0 avisos/erros, DOTNET_DEBUG_EXIT=0; Node serial 5/5 (3 novos + broker e scientific proxy), zero falhas/ignorados, NODE_EXIT=0, 3,2538s. Guard CPU33/40%, RAM8,47/8,69 GiB. Teste extra no caso DOM confirmou identificador com quebra de linha rejeitado sem GET.
- Logs stage08-succession-web-red-20261222.log, stage08-succession-web-green-20261222.log, stage08-succession-web-final-20261222.log. Fixtures loopback/mocks, nenhum acesso a banco/API ou sessao operacional.
- Incremento parcial 08.16.22: interface e proxy localmente verificados, sem prova visual browser real, deploy, aceite humano ou homologacao operacional. Nem alteracao de schema/risco, ordem, segredo, identidade ou autorizacao. Nenhuma subetapa integral concluida.
