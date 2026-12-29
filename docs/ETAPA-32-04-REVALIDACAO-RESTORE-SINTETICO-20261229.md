# 32.04 - Revalidacao de restauracao sintetica

Escopo: ensaio existente em SQL LocalDB descartavel com nomes GUID, somente dados ficticios.
RacSyntheticBackupRestoreTests cria a origem descartavel com schema e marcador sintetico, gera backup com checksum, verifica e restaura em banco distinto, executa DBCC CHECKDB e reconcilia o marcador e tabelas vazias. O teste remove os bancos e arquivos temporarios. Nenhum backup de producao utilizado.

## Evidencia
1/1 teste de integracao existente aprovado em Windows; duracao do teste 13 s, cinco avisos anteriores de compilacao. Nenhuma alteracao de codigo.

## Limite
Nao comprova RPO/RTO ou recuperacao do ambiente real, chaves ou armazenamento externo. Evidencia parcial.
