# Etapa 10.03 - Tela administrativa de metadados

Continua 10.03 sobre API validada em 69d76cd. Pagina /broker-admin.html, acessivel pelo link Corretoras (somente sessao administrador na nav existente). Estilo escuro e componentes RAC.Web existentes, layout responsivo, rotulos e estados acessiveis. O link oculto nao e uma medida de autorizacao: todas as consultas/mutacoes continuam exigindo RacWalletOwner na API.

## Fluxo

- Verifica sessao via /api/auth/me antes de consultar catalogo e registros. Somente Administrator/canViewWallet.
- Exibe capacidade declarada versus adaptador registrado; explicita ausencia de homologacao/operação. Criacao oferece apenas ambiente PAPER com capacidade publica registrada, sempre cadastro Disabled, sem informar GUID/proprietario/estado na criacao.
- Lista perfil com GUID/provedor/ambiente, apelido, moeda de referencia e estado. Todos os dados recebidos sao inseridos como textContent ou valor de campo; nenhuma injeção HTML, nem campo de segredo, saldo, ordem ou URL de corretora.
- Edicao vincula escopo exato e rowversion carregado; GUID/provedor/ambiente nao sao editaveis. Estado PAPER_PUBLIC_READ_ENABLED somente se adapter publico registrado; Testnet/Real legados somente Disabled. Usa PUT com JSON e CSRF, sem ownerId no payload.
- 401/403, 409 e 503 recebem mensagens locais. Erros de resposta ou dados inesperados limpam dados/edicao e desabilitam mutacoes ate atualizar manualmente. Nenhum reenvio automatico em conflito ou falha ambigua, nenhuma informacao sensivel de erro da API e exibida. Botao desabilitado e guarda busy evitam submissao repetida.

## Proxy Web

Allowlist fixa: GET root/providers/item, POST root, PUT item exato. Item exige GUID D nao vazio com 36 caracteres, provedor ASCII canonico e ambiente PAPER/TESTNET/REAL; compara RawTarget com path literal para rejeitar escapes e exige ausencia de query. Sem autorizacao adicional em outras rotas PUT, DELETE/PATCH, POST item ou caminhos de segredo. Mantem limite de 16 KiB e JSON. CSRF exatamente uma ocorrencia igual a 1 (POST/PUT); encaminha somente cookie RAC.Session e header existente ao backend configurado. Sem novo backend, chamada de corretora, redirecionamento, cookie compartilhado ou credencial.

A tela, API e persistencia sao exclusivamente metadata. Nao cadastramos conta na corretora, nao testamos conexao, nao acessamos saldo, cofre, ordem, risco ou segredos. Credenciais, selecao de provedores homologados adicionais, validacao operativa, permissoes SQL e AC01/AC02/AC04 integrais permanecem pendentes; nao representa 10.03 integral concluida. Sem API/auth/schema/runtime/master, deploy, push ou operacoes.

## Evidencia local

- RED JS: ENOENT do script ainda nao implementado; RED proxy real: HTTP 404 em vez de 401 esperado pela rota nova.
- GREEN final Node: 8/8 aprovados, zero falhas/skips (3 novos testes DOM, 1 novo proxy real com backend fake isolado, 4 regressoes cientificas existentes, incluindo Edge). Verificou nome malicioso inserido como texto, payload exato, CSRF, CAS, estados e erros fail closed; proxy verificou 401/403/409, cookie unico, cabecalho de owner nao encaminhado, URL percent-encoded/%2F, GUID/path/metodo/query invalido, CSRF ausente/ambiguo, JSON/16KiB e ausencia de chamadas proibidas.
- Build Web Release -m:2: zero avisos e zero erros. Regressao final C# Release -m:2: 34 aprovados, zero falhas/skips, exit 0.
- O teste HTTP existente foi ampliado para iniciar o executavel Web real exclusivamente em loopback, com backend explicitamente apontado para API fixture RacAuthentication e SQL LocalDB descartavel. Serviu broker-admin.html, login real Operator/admin, anonimo 401, Operator 403, query/PUT outro path bloqueados, CSRF ausente 403, POST/PUT legitimos e stale 409. Conferiu eventos SQL corretos, isolamento das contas, zero TestnetOrders e zero chamadas do provider. Processos e banco descartavel removidos em finally.
- Nenhuma migracao, chamada externa ao provider, credencial real ou alteracao operacional. Suite integral integrada necessita evidencia separada.
