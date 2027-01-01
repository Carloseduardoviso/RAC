# Declaracao ficticia de identidade da release candidata (02.17 / 34.04)

Contrato documental passivo e local: nenhum manifesto representa aceite real. O
arquivo de exemplo contem somente valores ficticios e nao corresponde a imagem,
commit, binario, inventario ou referencia em operacao.

- A revisao declarada vincula, de forma literal, API, Web, inventario 63 e
  referencias CI, revisao independente, integracao passiva e rollback. Campos de
  identidade ausentes sao explicitamente nulos; o validador nao completa valores.
- Cada componente declara ID da imagem, digest da base, SHA-256 de um binario
  publicado, plataforma Linux amd64, versao runtime e UID nao-root. Digest do
  manifesto OCI pode ser nulo em um artefato local sem manifesto publicado; o
  estado DECLARED_IDENTITY_ONLY nao presume sua existencia ou autenticidade.
- A referencia externa e apenas um SHA-256 de documento declarado e a revisao
  a que se refere. Nem a presenca nem o hash confirmam bytes, autoria, origem,
  integridade externa, execucao de CI, aceite independente ou rollback.
- Todos os resultados de verificacao externa, aceite e autorizacao ficam
  sempre false. O estado PENDING_IDENTITY_DECLARATIONS nao autoriza qualquer
  acao. A entrada rejeita campos extras, hosts, caminhos, credenciais e
  declaracoes de autorizacao.
- O schema JSON fixa o contrato estrutural. O validador puro tambem compara
  as revisoes e os IDs das duas imagens; ele nao e um mecanismo de validacao
  JSON Schema generico. O teste Node isolado nao coleta configuracao do host
  nem inicia servicos.
- Complementa, nao substitui, MasterMigrationManifest (arvore Git),
  RacSyntheticReleaseRollbackReview (retorno declarado em tres fases) e os
  recibos operacionais pinados. Nenhum deles e executado por este contrato.

Validacao direcionada: node --test tests/cli/candidate-release-manifest.test.cjs
