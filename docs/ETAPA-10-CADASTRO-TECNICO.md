# Etapa 10.02/10.03 - Contrato de cadastro multiconta (incremento parcial)

## Implementacao isolada

- BrokerAccountProfile utiliza BrokerAccountScope ja existente. Identidade imutavel (GUID, provedor canonico, ambiente), apelido normalizado, moeda de referencia sintatica (nao converte cotacoes), estado Disabled ou PaperPublicReadEnabled. O modelo nao inclui chaves, URLs, saldo, capital, ordens, tokens ou permissao financeira.
- BrokerProviderDeclaration descreve capacidades planejadas por provedor/ambiente. BrokerAccountDirectoryPolicy exige declarar explicitamente cada ambiente e rejeita duplicidade, flags desconhecidas e adaptador que nao corresponda a uma declaracao. BrokerProviderView distingue DeclaredCapabilities de RegisteredCapabilities, derivado do BrokerPublicMarketRegistry existente. Registro de adaptador nao comprova homologacao: OperationallyVerified e TradingAuthorized permanecem falsos.
- Register valida perfil e retorna metadata desabilitada, sem conectar nem cadastrar conta na corretora. Provedor/ambiente nao declarado e rejeitado. O GUID da conta e unico em todo o snapshot; apelido e unico por provedor/ambiente (normalizado, comparacao ordinal sem diferenca de caixa). Mesmo apelido pode existir em ambientes distintos com GUIDs distintos.
- Get e Update exigem identidade composta exata e rejeitam snapshots inconsistentes e tentativas de cruzar provedor/ambiente. A edicao preserva identidade; mudar ambiente/provedor exige novo cadastro desabilitado com outro GUID. A edicao nao pode habilitar TESTNET/REAL nem PAPER sem adaptador registrado.
- ReadRegisteredPaperQuotesAsync revalida cadastro, escopo exato, estado e adaptador antes de encaminhar ao registro de leitura publica existente. Sem fallback. As cotacoes continuam referencias em USDT, nao cotacoes executaveis ou saldos da conta. Desabilitar metadata continua permitido mesmo quando um adaptador/declaracao e removido.
- O componente nao guarda ou modifica o snapshot fornecido. Nao e repositorio em memoria, armazenamento alternativo, endpoint administrativo, mecanismo de autenticacao nem autorizacao de qualquer operacao privada ou financeira.

## Requisitos para persistencia SQL e Web

A futura integracao 10.02 precisa definir entidade de cadastro no schema compartilhado, indice unico global no AccountId, unicidade de alias normalizado por provedor/ambiente (com semantica de comparacao equivalente a OrdinalIgnoreCase, ou chave canonica versionada), constraints de ambiente/estado/moeda, escopo de proprietario, concorrencia e auditoria. A validacao e gravacao devem ocorrer atomicamente em transacao, sem usar snapshots do navegador como fonte confiavel; atualizacao deve conferir versao/rowversion e identidade imutavel. A aplicacao deve revalidar capacidade registrada no momento da leitura, preferir desabilitar em vez de excluir/extraviar historico e preservar dados quando mudar metadata de moeda. Nenhum banco ou migracao foi criado neste incremento.

A futura tela 10.03 deve carregar catalogo servidor, distinguir declaracao, implementacao e homologacao, iniciar contas Disabled, permitir renomear/selecao de moeda somente nos escopos autorizados e nao mostrar controles operacionais quando nao suportados. Teste de conexao e cofre requerem fluxo autenticado, auditoria e validacao apropriada por provedor; nunca enviar/devolver segredo salvo. Nenhuma rota foi criada.

Os dois requisitos continuam parciais; AC01, AC02 e AC04 integrais permanecem pendentes, assim como segregacao financeira, cofre operacional e homologacao multicorretoras. Nenhum dado de conta real, credencial, Testnet, ordem, deploy ou alteracao de schema foi realizado.

## Evidencia

RED inicial: CS0246 (politica inexistente) apos escrever os testes. GREEN final Release, -m:2: 31 testes selecionados aprovados, zero falhas, zero skips, DOTNET_EXIT=0; cinco casos novos e 26 regressoes do registro publico, vault e sondagem existente. Build dos projetos dependentes concluido sem warnings novos. Os novos casos cobrem catalogo declarado/registrado, cadastro desabilitado, rejeicao de habilitacao nao suportada, GUID/alias duplicados, metadata invalida, edicao e lookup de escopo cruzado, snapshots duplicados e despacho PAPER com adapter fake somente apos verificacao exata. Suite integral integrada precisa ser executada separadamente.
