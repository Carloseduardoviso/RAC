# Etapa 02.17 - Revisao do ensaio candidato de schema 63

Data: 01/01/2027. Estado: roteiro documental em revisao, sem execucao.
Base de codigo: 2030cab9e82705301533367762e87f4b7c56c1dc.
Referencia historica: [ensaio 62](ETAPA-02-17-STARTUP-CANDIDATO-62-EVIDENCIAS.md) e [ensaio LocalDB 63](ETAPA-08-16-21-MIGRATION63-ENSAIO-20261228.md).

## Matriz de evidencias e lacunas

| Criterio | Evidencia atual | Estado |
| --- | --- | --- |
| Identidade da candidata | Builds API e Web, revisao conferida, artefatos presentes, Web estatica 4/4 HTTP 200 | Verificado em isolamento |
| Inventario | 62 IDs anteriores preservados, exatamente um novo ID; fonte e SHA-256 conferidos | Verificado em codigo |
| Transicao e retorno de schema | Ensaio descartavel 62 -> 63 -> 62 -> 63, dois registros ficticios preservados, sem backfill, zero residuos | Verificado em LocalDB |
| Perfil de acesso SQL | 1/1 teste dedicado aprovado utilizando migration atual e perfil existente em banco descartavel; zero residuos | Verificado em LocalDB |
| Contrato HTTP | 14/14 testes de curriculo e consulta dos membros, sem operacoes reais; 15/15 testes do navegador local e Ana 3/3 adicionais | Verificado localmente |
| CI remoto | #1213 (09569d16), 42/42 passos aprovados: Web e build-and-test; #1211 e #1212 superados, causas anteriores inconclusivas | Verificado no commit 09569d16 |
| Integracao integral da candidata | Nao houve startup da nova API nem prova de integracao entre os tres servicos | Pendente |
| Aceite independente | Nenhum aceite atribuido pela revisao documental | Pendente |

## Identidade e integridade

- API 2030cab9: sha256:2c30290330fd39dacf2163f13315f9fd314b775aaef8005a38e1f56bfd4cabac.
- Web 2030cab9: sha256:4caacd4dbaf1fd4437fb95709df6bb1fdcd12e460449b888c7ece5301a35afff.
- Inventario anterior de 62 IDs: SHA-256 8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0.
- Inventario atual de 63 IDs: SHA-256 E6EB30D2839708C16A1A4D3BD3B65E2B4B2449ECDA9605174A4CD2A15B2D866B.
- Metodo: IDs a partir dos arquivos de migracao no commit, ordenados ordinalmente, unidos por LF, UTF-8 sem terminador final; sha 62 confere com o pin historico. Novo ID: 20261227000000_OrganizationDemandEvaluationEvidence.
- CandidateBootstrap historico e os dois scripts .review.ps1 continuam vinculados a 62. Nao atualizar somente a contagem, nao remover o bloqueio de execucao, nem reutilizar evidencias de outra imagem.

## Criterios de aceite para eventual novo ensaio

1. Revisao independente da nova especificacao e de sua compatibilidade com o inventario completo/fixo, artefatos verificados e perfil protegido; nenhum acesso ao banco ou credenciais operacionais.
2. Ambiente exclusivamente descartavel, com identidade unica, recursos limitados, sem portas externas, sem rede de operacao ou dados reais. Registrar baseline do ambiente atual e criterios de interrupcao antes de qualquer ensaio.
3. Confirmar schema 63 em alvo ficticio, integridade e principio do menor privilegio, sem alteracao dos artefatos historicos. Qualquer divergencia interrompe o ensaio.
4. Somente verificacoes passivas de integracao e saudabilidade, usando dados ficticios e contexto de teste. Nao ativar agentes, negociar ou conceder autoridade financeira.
5. Registrar resultados efetivamente observados, ausencia de residuos e preservacao dos servicos originais. Submeter a revisao humana e distinguir aceite local de homologacao operacional.

Este documento nao e um script de execucao, nao permite deployment nem migration operacional. O roteiro antigo permanece inerte. A versao instalada 9792436 continua distinta da candidata e os 534 itens do inventario permanecem sem nova homologacao.

## Verificacao automatizada

- Verificacao automatizada adicionada: RacCandidateSchemaInventoryTests confere os metadados do assembly EF, 63 IDs unicos e ordenados, ultimo ID e os digests 62/63, com conexao fechada antes e depois. Release: 3/3 testes direcionados aprovados (1 novo, roundtrip 63 e perfil SQL), zero residuos. Nenhuma alteracao no runtime ou no bootstrap historico.
