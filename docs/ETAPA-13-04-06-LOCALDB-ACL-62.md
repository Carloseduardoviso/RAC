# Etapa 13.04-06 - ACL declarativa: LocalDB 62 e transporte inerte
Data: 2026-12-24, Porto Velho.

- Regressao completa anterior main 15e6157: 2530 testes aprovados, 16 ignorados, zero falhas, 22,4082 min. Manifesto de 61 migrations, quatro grafos de cache, sete verificadores mestre e guardas offline de upgrade aprovados.
- Commit local 70dc711 (origem feb143c1): oito blobs identicos. 22/22 testes focados aprovados e build Release API com 0 avisos/erros.
- Alvo autorizado exclusivamente RAC de desenvolvimento em LocalDB, baseline 61/62. Dois backups COPY_ONLY CHECKSUM verificados (17.944.576 bytes cada). Primeiro clone GUID restaurado, DBCC e contagens conferidos, migration 20261223172000_KnowledgeAclReceipts aplicada no clone, EF exit0, 62/62 e contagens anteriores exatas; duas novas tabelas vazias. Segundo backup verificado e ausencia de sessoes confirmada antes da aplicacao no RAC de desenvolvimento.
- Banco RAC de desenvolvimento: 62/62, EF exit0, PENDING=0 UNKNOWN=0, DBCC aprovado, contagens anteriores exatas, duas tabelas vazias e dois triggers append-only habilitados. Clone removido; backups preservados fora do Git. Sem dados de linhas exportados.
- Commit local 7f58d17 (origem 1041a4b): seis blobs identicos. Regressao de transporte na main 25/25, zero falhas ou ignorados. Escopo de declaracao/consulta/revisao/revogacao local, CSRF, sessao/roles, gate default-off. Nenhum Program mapping, flag, grant, origem real, retrieval, embedding ou autoridade ativado.
- Desenvolvimento e teste local nao comprovam direitos/custodia/autorizacao independente; adotacao operacional, fontes e embeddings continuam pendentes. Nenhuma migration operacional, Docker, ordem, credencial, deploy ou push executados. Ensaio de copia SQL2022 49-59 ainda aguarda Docker.
