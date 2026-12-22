# Etapa 10.02 - Persistencia SQL de metadados (incremento parcial)

Base 49a30f9fe6f445d3badb58e29edea2c7f59b3622, worktree isolada. Complementa ETAPA-10-CADASTRO-TECNICO.md, sem substituir a politica de cadastro existente. Esta entrega nao configura uma corretora externa.

## Schema aditivo de codigo

Migration 20261222192847_BrokerAccountMetadata adiciona apenas duas tabelas rac:

- BrokerAccountMetadata: AccountId GUID PK unico global; OwnerId GUID; provedor/ambiente imutaveis; apelido, moeda de referencia, estado; CreatedUtc/UpdatedUtc; rowversion SQL. Alternate key composta AccountId/OwnerId/Provider/Environment para FK de auditoria. Indice unico OwnerId/Provider/Environment/DisplayName com collation Latin1_General_100_CI_AS; normalizacao NFC/trim e validacao OrdinalIgnoreCase na politica de dominio. A collation SQL pode rejeitar apelidos adicionais conservadoramente; nunca substitui a validacao do dominio.
- BrokerAccountMetadataEvents: sequencia identity e FK composta que vincula conta, proprietario, provedor e ambiente; operacao CREATED/UPDATED, metadata anterior/nova e horario UTC do banco. Nao inclui credenciais, tokens, conexoes, saldos, ordens ou autorizacao financeira.

Checks limitam escopo, formato canonico do provedor/moeda, tamanho de apelido, estado e ambiente (apenas PAPER pode ter PaperPublicReadEnabled). Default Disabled; trigger TR_BrokerAccountMetadata_IdentityAudit impede criacao ativa, exclusao, mudanca da identidade, retrocesso de UpdatedUtc e gera evento automaticamente na mesma transacao SQL. Trigger TR_BrokerAccountMetadataEvents_AppendOnly bloqueia UPDATE/DELETE; DbContext impede escrita direta via EF no historico e exclusao do cadastro. Down recusa descarte se existir cadastro ou evento. Nenhuma migration anterior foi editada.

## Contrato interno

BrokerAccountMetadataStore usa policy existente para validar cadastro/edicao. Apenas lista/consulta registros do OwnerId do caller, com escopo exato incluindo GUID/provedor/ambiente. Cadastro com GUID global e apelido unico por proprietario/provedor/ambiente. Transacao Serializable + sp_getapplock por proprietario protege validacao/gravar; banco garante unicidade inclusive entre proprietarios; rowversion obrigatorio na atualizacao impede sobrescrita perdida. Atualizacao identica nao gera outro evento. Cadastro inicia Disabled; habilitar leitura PAPER depende do adapter registrado. Testnet e Real ficam desabilitados. Nao invoca adaptador nem testa conexao. Leitura de metadados nao concede permissao financeira.

## Limites de autorizacao e operacionalizacao

OwnerId e parametro de uma API interna ainda **nao exposta**: a futura camada precisa autenticar e autorizar o proprietario, nunca confiar em OwnerId recebido diretamente do navegador. O banco nao pode comprovar que um adaptador esteja registrado no processo; habilitacao PAPER e checada pelo store, nao deve haver escrita direta pelo runtime fora do contrato. Auditoria registra owner/metadata e hora DB, nao identifica autenticidade do ator por si; acessos privilegiados podem alterar schema e forjar INSERT direto se concedido. Revisao de privilegios precisa impedir INSERT direto na tabela de eventos (trigger via ownership chaining; nenhuma necessidade de conceder INSERT ao caller), UPDATE/DELETE e desativacao de trigger. A seguranca da identidade do servico e ACL/custodia de chaves continuam pendentes.

A migration foi gerada usando RAC_SQLSERVER_CONNECTION explicita LocalDB de design, sem CONNECTION_FILE e sem aplicar em banco operacional. Teste usa apenas SQL LocalDB descartavel com nome RAC_BROKER_METADATA_TEST_<GUID>. Nenhum endpoint, tela, DI, Program, auth, roles/runtime SQL, credenciais, ordens, saldo privado, configuracao de risco, deploy ou push. Cadastro de metadados, nao conta externa. 10.02 continua parcial ate integracao e homologacao do cadastro; 10.03 (Web), AC01/AC02/AC04 e isolamento financeiro continuam pendentes.

## Evidencias locais

- RED inicial CS0246/CS1061: store e DbSets inexistentes apos escrever teste. Build Infrastructure Release: 0 avisos/0 erros.
- Migration aditiva gerada com model snapshot: 169 linhas acrescentadas, nenhuma removida, DbContext: 11 linhas acrescentadas, nenhuma removida. EF migrations has-pending-model-changes (design-only LocalDB, CONNECTION_FILE removido) exit 0: sem alteracoes pendentes.
- GREEN final Release -m:2: 32 testes selecionados aprovados, 0 falhas, 0 ignorados, exit 0 (1 teste SQL integrado e 31 regressoes Stage10). Banco LocalDB descartavel migrado e removido em finally.
- SQL direto: unique alias case-insensitive (2601/2627), criacao de metadata ativa (51032), mudanca de owner, estado invalido, DELETE cadastro e UPDATE/DELETE auditoria rejeitados. Down 51034 com dados impediu rollback destrutivo; migration/historico foram preservados.
- O teste de concorrencia, stale rowversion, no-op e separacao owner/ambiente preservou quantidades de conta/evento esperadas. Trigger registra CREATE/UPDATE atomicamente na mesma instrucao; criacao invalida nao deixou cadastro nem auditoria.
- Usuario WITHOUT LOGIN criado exclusivamente no LocalDB de teste: GRANT INSERT cadastro e DENY INSERT/UPDATE/DELETE evento. INSERT legitimo no cadastro gerou auditoria via ownership chaining; INSERT direto forjado foi rejeitado SQL 229, apenas um evento legitimo permaneceu. REVERT e limpeza do banco no teste. Nenhum perfil runtime operacional foi modificado; aplicar a futura regra de privilegios somente em autorizacao separada.
- Suite integral integrada requer evidencia separada.
