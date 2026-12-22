# Etapa 02.17 - Ensaio TLS isolado, perfil runtime v2, renovacao e rollback

Data 2026-12-22. Baseline de seguranca 62f72ce. A prova anterior do perfil runtime em LocalDB permanece registrada em ETAPA-02-17-PERFIL-RUNTIME-EVIDENCIAS-V2.md. Esta entrega complementa a validacao tecnica com SQL Server real em container descartavel, sem migrar ou testar a conexao operacional.

## Isolamento e controles do ensaio

- Execucao explicita -Execute e host autorizado; guard CPU <80%, RAM livre >=5 GiB antes de qualquer build e novamente antes dos containers. Build Release -m:2, restore exclusivamente cache NuGet local (NuGetAudit=false apenas para o ensaio offline; nao e auditoria de dependencias).
- Imagens preexistentes, IDs SHA-256 fixados na execucao, --pull never: SQL Server 2022 sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f; SDK 10 sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff. Nenhuma imagem baixada. Rejeita imagens com volumes declarados.
- Rede Docker internal com GUID completo e label proprietaria, sem porta publicada, sem bind/volume, sem modo privilegiado. SQL limitado a 1,5 CPU e 3 GiB (limite SQL 1536 MiB); clientes sequenciais a 0,5 CPU e 512 MiB. Inspecao preventiva da identidade, recursos e mounts antes de iniciar, removendo apenas IDs criados no ensaio e confirmados pelo label. Nenhum container/rede/volume, login, chave, certificado, banco ou tarefa preexistente foi alterado. Credenciais e certificados sinteticos gerados somente no processo/diretorio descartavel, sem leitura de credencial operacional.
- O banco RAC_TlsDrill e exclusivamente do container descartavel; tabelas e triggers sao fixtures sinteticas que reproduzem o contrato de permissao v2, nao copia do banco operacional. O perfil real deploy/sql/runtime-role.sql e aplicado apenas nesse banco. O executavel RAC.SqlTlsProbe usa RacSqlConnectionSecret.ReadProtectedRuntime e RacSqlRuntimePermissionProbe reais, sem iniciar agentes, API ou worker.

## Evidencia

- Teste de guard por AST/mock Docker: 13 casos aprovados, exit 0. Parser PowerShell 0 erros, falta de -Execute bloqueia antes do Docker. Tentativas sob CPU 82%, 86% e 92% abortadas antes de criar recursos.
- Primeira janela exclusiva: build offline aprovado, mas Windows PowerShell removeu aspas do template Go de label. Fail-closed reteve rede do proprio ensaio, sem containers. Remocao da rede exclusivamente pelo ID, label GUID, nome, internal e 0 membros confirmados; reteve 0 redes, 0 containers e nenhuma pasta. Corrigido parsing por JSON dos labels.
- Ensaio final real, PID 10996, 75,18 s, DRILL_EXIT=0. Guards CPU 7% e 22%, RAM livre 11797700 e 11964972 KiB. Build Release do probe e projetos referenciados aprovado.
- ISOLATED_SQL_READY e TRUSTED_TLS_DEDICATED_LOGIN_OK (ODBC com CA A e identidade dedicada); UNTRUSTED_CA_REJECTED (cliente sem CA A).
- RAC_SQLCLIENT_PROTECTED_RUNTIME_OK (SqlClient real com TLS validado e perfil v2), RAC_SQLCLIENT_UNTRUSTED_CA_REJECTED, RAC_SQLCLIENT_EXCESS_PRIVILEGE_REJECTED apos adicionar db_ddladmin, RAC_SQLCLIENT_RESTORED_PRIVILEGE_OK apos remover a permissao excessiva.
- Renovacao sintetica CA A/leaf A para CA B/leaf B, na mesma instancia/banco descartavel: CA B rejeitada inicialmente, depois restart exclusivamente do SQL descartavel, CA A rejeitada e CA B autorizada a passar o gate v2. RAC_SQLCLIENT_CERTIFICATE_RENEWAL_OK.
- Rollback para CA A/leaf A, restart descartavel, CA B rejeitada e CA A novamente aprovada pelo gate v2. RAC_SQLCLIENT_CERTIFICATE_ROLLBACK_OK. Ambos os certificados verificados previamente por OpenSSL para o hostname sintetico.
- DISPOSABLE_CLEANUP_COMPLETED, TLS_DRILL_OK, verificacao independente por label GUID 9dfdf527b4034b5a870b059c1ff98def: redes 0, containers 0, volumes com label 0, pasta temporaria ausente. As imagens nao declaram volumes e todos os containers tiveram mounts vazios antes de iniciar. Nenhum residuo atribuivel identificado. Aviso benigno de rehash do bundle de CA, sem falha dos clientes.

## Escopo de aceite

Evidencia tecnica de TLS validado, gate de menor privilegio atualizado, falha fechada, renovacao e rollback sinteticos. Nao demonstra rotacao da CA/certificado/identidade em ambiente operacional, aceites externos, renovacao automatica futura, SLA ou homologacao integral da etapa 02. Nao executar o perfil v2 ou migracoes no ambiente operacional sem autorizacao separada, backup, janela e verificacao de compatibilidade do schema.
