# Etapa 32 - Inventario de seguranca e hardening dos cofres legados

Base 84a8c987db6434821dac0ca7967a0a78617a5d74. Requisitos 32.01-06 do Plano Diretor, consultado com Master Plan e incrementos historicos. Evidencia local nao equivale a homologacao operacional.

| Requisito | Evidencia e lacunas |
|---|---|
| 32.01 | Parcial: RacSafetyDiagnostics/RacSafetyMonitoringService, ProductionRiskGate, MiguelIntegrityAudit e revisoes autorizadas. Guardian/Red/Blue/Immune integrados e aceite de todo escopo nao comprovados. |
| 32.02 | Parcial: autenticacao RAC/agents, CSRF, DPAPI, DataProtection, segredo SQL/TLS e perfil SQL, segregacao PAPER/TESTNET/REAL. Incrementos 32.02.01-04, Stage02 e vault multiconta 10.04 existentes. Rotacao/ACL/zero trust/segregacao operacional completos pendentes. Lacuna concreta abaixo. |
| 32.03 | Parcial: safety/monitoramento, vetos e parada, trilhas append-only de evidencias e custodia. Inviolabilidade absoluta, deteccao de fraudes/anomalias integral, privilegios operacionais e homologacao pendentes. |
| 32.04 | Parcial: scripts Backup-RacSql, Restore-RacBackupRecovery, Monitor-RacSqlBackup, RacBackupCrypto, copy offsite e ensaios RacSyntheticBackupRestoreTests/PaperBackupRecoveryTests. Historico 32.04.01 de restauracao LocalDB; RPO/RTO e recuperacao operacional integrada nao inferidos. |
| 32.05 | Parcial: identidade/segredos, MasterDependencyInventory/MasterDependencyCoverageTests e controle de fontes/licenca. Aderencia LGPD, inventario e rastreio completos, scanner de vulnerabilidades e cadeia de suprimentos homologados nao comprovados. |
| 32.06 | Parcial: MasterAudit, scorecard, deteccao de duplicidade/dependencias e incrementos 32.06.01-11. Estimativas/responsaveis, aceite e homologacao integrada ainda requerem evidencias independentes. |

## Lacuna P0 32.02 - legados DPAPI

BinanceSpotCredentialStore e BinanceTestnetCredentialStore legados usam envelope DPAPI CurrentUser em arquivos separados, com entropias distintas. Na base, File.Exists podia sondar um caminho redirecionado, File.ReadAllBytes nao tinha limite, e gravacao/read/delete nao validavam reparse points nos ancestrais. O cofre multiconta BrokerCredentialVault ja possuia inspecao top-down introduzida em 10.04. Este incremento converge a protecao de I/O cifrado entre os tres, sem substituir DPAPI ou migrar formatos.

Requisitos de aceite: bloquear junction/symlink em arquivo e todos os ancestrais antes de ler, sondar, criar, substituir ou apagar; recusar arquivos cifrados vazios/acima de 64 KiB sem desvendar; gravar somente cifra e usar temporario exclusivo; manter nomes, entropias, escopo, API publica e round-trip legado; erros de acesso nao incluem caminho ou dado do envelope. Testes exclusivamente DPAPI com valores sinteticos aleatorios em diretorios temporarios; nunca conectar cliente de corretora.

A verificacao de atributos reduz redirecionamento persistente, mas nao elimina corrida TOCTOU; ACL restrita, identidade do servico, caminho confiavel, recuperacao e validacao operacional sao bloqueantes. Nenhum arquivo/configuracao de credencial real, ACL, perfil runtime SQL, segredo SQL/Stage02, autenticacao, schema, Program, mestre, ordens, deploy, instalacao ou push foi alterado/executado. 32.02 permanece parcial.

## Implementacao e evidencias

RacLocalCredentialFile centraliza I/O cifrado. Percorre atributos desde raiz de unidade Windows ate envelope sem File.Exists em descendente antes de verificar ancestrais; recusa UNC/device e componentes de named stream (ADS). A aplicacao deve continuar configurando unidade/diretorio local confiavel (mapeamentos de unidade e ACL nao foram homologados). IsConfigured falha fechado inclusive tamanho invalido. Leitura captura comprimento uma vez, limita a 64 KiB, ReadExactly e deteccao de crescimento; zera buffer inclusive na falha. Gravacao usa CreateNew exclusivo, flush e rename; limpeza somente de arquivo temporario efetivamente criado pelo helper. Reutilizada pelos tres cofres; nenhuma mudanca nos nomes legados, entropia, formatos DPAPI ou assinaturas publicas. Nenhum arquivo real lido, salvo, migrado ou apagado.

RED: 6 falhas e 1 aprovado; quatro casos de junction temporaria (Spot/Testnet e raiz/ancestral) retornavam IsConfigured verdadeiro, e dois envelopes acima do limite eram aceitos para decodificacao. O roundtrip/isolamento de entropia ja existente passou. GREEN final Release -m:2: 21 aprovados, zero falhas/skips, exit 0 (7 casos novos e 14 regressoes de vault multiconta, Spot wallet/activity e filtros Testnet em handler fake). Build dependentes sem warnings novos. Testes Windows com junctions reais temporarias provaram bloqueio de status/ler/gravar/apagar quando aplicavel, preservacao de cifra e ausencia de criacao sob alvo redirecionado. Os dois cofres preservaram roundtrip/nomes e rejeitaram copia entre entropias. Inspecao de atributo do arquivo tambem bloqueia reparse point; teste de link direto no arquivo nao realizado. Sem HTTP externo.

Guard CPU aplicado antes dos builds: RED duas amostras 60%/25%, RAM livre 10823/11015 MiB; GREEN 73%/77%, RAM livre 10582/10502 MiB. Suite integral integrada exige evidencia separada.
