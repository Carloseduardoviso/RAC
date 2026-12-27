# Etapa 15.04/11/21/27 — integridade de associação do grafo/recibo

## Correção técnica

O leitor do cadastro departamental e o leitor do grafo consultivo do RAC Brain usavam a mesma identificação do membro, mas o grafo não revalidava a regra de papéis do departamento nem exigia explicitamente o isolamento transacional prometido pelo seu método compartilhado. Um membro com papel divergente ou uma definição corrompida podia aparecer como MEMBER_OF (DECLARED_FACT) e receber um recibo MATCH apesar da inconsistência.

O método `RacBrainDepartmentGraphReader.ReadRegistryWithinTransactionAsync`, compartilhado pelo grafo e operação de recibo, agora exige transação Serializable antes da leitura. Projeta apenas ID/Active e RolesJson do departamento selecionado com DATALENGTH limitado a 64KiB no SQL, sem materializar definição excedente. Usa o validador canônico de papéis já aplicado ao cadastro owner-only (DecodeRoles/EncodeRoles), comum aos dois leitores, e verifica por ordinal o papel do membro no conjunto permitido. Metadados malformados, não canônicos, duplicados, vazios, excedentes ou incompatíveis interrompem leitura/captura; nenhum recibo é alterado nesse caso.

O digest de origem permanece V1 de **participação no cadastro**, sem papéis, nomes, conteúdo, estado de ativação, acesso a fontes autenticadas, ou dados de departamentos alheios. Mudança válida de configuração sem mudar associação não altera o digest; corrupção em outro escopo não influencia o selecionado. A regra não concede acesso, ativação, delegação nem altera a associação real. Sessão do proprietário e revalidação pre/post existentes preservadas.

## Evidência isolada verificada

Teste pinado SHA256 42E99FDBC1D60608C7A44F35A3D6C1A6DC634C2013D4287FE85ABF48AC040A15 inalterado. RED base 2513f90fffab9633f618605df27658bc772f6852; GREEN base 494d295f2ebfff7701242b7d390b5f561e969627 após fast-forward sem sobreposição. Arquivos GREEN executados: leitor B9D4873D025FB2530773CDD7E3F873CE108A5A7766458FF24192125A5E13B926, cadastro/validação 8B16A8A5C0EB050D3AD4E207FDBFD1701811D7DED046639118793A8824F8F2F8.

- RED: 8 falhas esperadas/1 controle válido, 37,68 s, exit 1. Papel divergente/alias, cinco definições inválidas e falta de transação Serializable não foram recusados na implementação anterior.
- GREEN: **56/56** aprovados, 0 falhas/ignorados, 1m54s, exit 0; nove novos e 47 regressões, classes RacBrainRegistryRoleIntegrityTests, RacBrainKnowledgeGraphTests, RacBrainDepartmentGraphReaderTests, RacBrainDepartmentGraphHttpTests, RacBrainDepartmentGraphReceiptHttpTests, RacOrganizationDepartmentFenceHttpTests, RacOrganizationDepartmentStoreSqlTests. Os testes novos confirmam alteração simulada de papel, preservação do recibo anterior, recusa de captura inicial, transação correta e seletividade do digest.
- Build Release cache local sem rede, m1/sem compilação compartilhada, 0 erros/5 avisos preexistentes de testes. Guard RED CPU16/14/26%, RAM10975100/10971708/10974640 KiB ACTION0; GREEN CPU31/9/15%, RAM10720940/10639696/10647048 KiB ACTION0 em amostras 5s, sem retry.
- LocalDB GUID descartável, RED prefixo RAC_BRAIN_ROLE_INTEGRITY_TEST_ 0→0, GREEN seis prefixos RAC_BRAIN_ROLE_INTEGRITY_TEST_, RAC_BRAIN_GRAPH_TEST_, RAC_BRAIN_HTTP_TEST_, RAC_BRAIN_RECEIPT_TEST_, RAC_DEPARTMENT_FENCE_, RAC_ORG_DEPARTMENT_ 0→0. HTTP apenas loopback com usuários fictícios. Nenhum Graphify, fonte externa, conteúdo privado, dado operacional, migração operacional ou permissão efetiva.

Etapa 15 permanece parcial: Graphify bloqueado por ambiente, fontes/custódia/ACL genuínas, integração operacional, retenção e revisão independente permanecem separados; não há homologação integral.
