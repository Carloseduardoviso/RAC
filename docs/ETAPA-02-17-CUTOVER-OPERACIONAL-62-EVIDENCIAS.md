# Etapa 02.17 - corte operacional 49 a 62 no RAC_Isolated

Data: 26/12/2026 (UTC-04). Escopo: ambiente local de simulacao do RAC no
DESKTOP-MI73RHO, expressamente autorizado pelo Coordenador Carlos. Nao envolve
producao externa, credenciais externas, ordem financeira real ou Testnet.

## Resultado operacional comprovado

- Execucao controlada run 61a07913f6584e419b387364db3b6f71, sessao 51274, exit 0.
  Controlador d7d4b97, SHA F07CD8B99AD4BCB9EC29646FDB7167E2AEE2F91A0AC9FA48C99579776E629929.
  Banco alvo original RAC_Isolated (SQL container d1170ef... preservado), nao
  uma copia ou LocalDB. API e Web originais quiescidos sem parar SQL, proxy
  ou servicos de observabilidade.
- Backup novo da janela COPY_ONLY/CHECKSUM/VERIFYONLY, criptografia autenticada
  e roundtrip, restauracao em instancia privada SQL2022 descartavel, DBCC e
  igualdade dos seis digests. Backup criptografado e recibos protegidos
  retidos na custodia local da janela. Nenhum conteudo ou segredo divulgado;
  recursos de prova removidos.
- Sessao SQL proprietaria exclusiva: baseline49, 13/13 batches fixados,
  precommit62 duas vezes, COMMIT62, postcommit62 duas vezes e MULTI_USER.
  Verificacoes de perfil runtime/ACL, metadata, 17 novos objetos inicialmente
  vazios e preservacao financeira previstas no gerador transacional aprovadas.
  As 13 migrations foram efetivamente aplicadas no banco original.
- Consulta independente final: 62 migrations, 82 tabelas, ONLINE,
  MULTI_USER. Estado financeiro agregado e trava observados antes e depois
  da retomada foram identicos: DB|62|82|ONLINE|MULTI_USER|0|4|2|1|1|0.
  Nenhuma ordem real ou Testnet habilitada.

## Retomada do ambiente

- API candidata 17e0f13834928147efaea657c4382b1099125d371a7869cecc325c5ac47fee0b
  saudavel, health 200 SIMULACAO_LOCAL, flags real/Testnet false e acesso
  anonimo /api/auth/me 401. Worker principal produziu marcador de tick pausado
  (1), sem fatal da API (0) na observacao. Nao prova operacao sustentada.
- A primeira retomada Web recusou volume externo de DP antigo inexistente,
  antes de recriar Web; API candidata permanecia saudavel. Diagnostico
  --dry-run somente leitura confirmou a causa. Nenhum volume ficticio criado.
- Acrescentado somente overlay DP protegido ja existente a cadeia Web
  antes do override da imagem. JSON efetivo do servico Web byte-identico,
  hash de configuracao 107f2eaf09ece094bc2f5a90216983189c0bd6832293dced8672990679d94a87,
  volume protegido existente. Dry-run exit0 anunciou somente recriacao/start
  de rac-isolated-web-1; retomada Web autorizada sessao61127 exit0.
- Web candidato 5df2d0f0abb052ad1ead40e17b56dac25e71a32d6a88bc83a5a8e2ea990a523a
  saudavel; health HTTP 200 via proxy Web com flags seguras, auth/me 401.
  Outros oito IDs preservados durante essa retomada. Ao final nove containers
  ativos, SQL/API/Web healthy, sete servicos fora do escopo de substituicao
  preservados. Correcao documental e do controlador de retomada para
  reproducibilidade sem nova execucao.

## Escopo de homologacao

02.17: corte, recuperacao e seguranca operacional local desse upgrade
verificados; 62/62 migrations concluidas no alvo original. Isso nao constitui
100% de homologacao integral da Etapa 02. Permanecem nao comprovados ou adiados:
fluxo independente de novo login/logout na nova versao (o proprietario
confirmou acesso normal, sem especificar se houve nova autenticacao), alerta externo (proprietario manteve alerta interno),
custodia/offsite e recuperacao em host independente (ambiente externo ainda
inexistente), RPO/RTO integral de desastre, renovacao/custodia independente
e aceite humano formal. Sem deploy externo ou autorizacao financeira.

Referencias: [plano e recibos](ETAPA-02-17-PLANO-SQL-OPERACIONAL-62.md),
[consolidacao da seguranca](ETAPA-02-17-HOMOLOGACAO-SEGURANCA.md),
[contrato operacional](ETAPA-02-17-UPGRADE-OPERACIONAL-RECIBOS-PLANO.md).

## Verificacao adicional do ingresso local - 20h20 UTC-04

- Web no host loopback http://127.0.0.1:15081/api/health: HTTP 200.
- Caddy proxy HTTPS com CA local explicitamente verificada no proprio
  container (curl sem -k): health 200 e /api/auth/me 401. O cliente Windows
  sem essa CA explicita retornou exit60, indicando a CA Caddy nao confiada
  nesse cliente; nao foi alterado o trust store. Nao confundir o teste
  estrito aprovado com confianca do cliente Windows.
- Naquele instante, a confirmacao de acesso do proprietario ainda estava pendente.

## Confirmacao do proprietario - 20h22 UTC-04

O Coordenador Carlos confirmou explicitamente acesso normal ao RAC apos a
atualizacao. A observacao complementa o health/401 anonimo e a retomada comprovados.
Nao especificou se houve novo login ou continuidade de sessao; nao foram
solicitados nem registrados senha/token. O fluxo completo de novo login/logout
independente continua nao demonstrado. Homologacao operacional local de corte e
retomada 02.17 verificada, sem homologacao integral independente da etapa.
