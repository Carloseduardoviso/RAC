# Backups do RAC

Os backups novos sao gerados em formato `.bak.enc`, com AES-256-CBC e autenticacao HMAC-SHA-256 (encrypt-then-MAC). O arquivo `.sha256` registra o hash do arquivo cifrado.

A chave aleatoria AES/HMAC fica em `%LOCALAPPDATA%\RAC-Isolated\backup-crypto\aes-hmac-key.dpapi`, protegida pelo DPAPI no escopo CurrentUser. Somente o perfil Windows que criou a chave consegue descriptografar os backups. A pasta de backups e a pasta da chave possuem ACL restrita ao usuario RAC, SYSTEM e Administradores.

**Recuperacao de desastre:** a chave DPAPI atual ainda nao possui copia de recuperacao independente. Nao reinstale o Windows, nao apague o perfil do usuario e nao migre os arquivos para outro computador antes de preparar e testar um pacote de recuperacao da chave, protegido por senha forte e guardado fora deste equipamento. Sem a chave original, os arquivos `.bak.enc` nao podem ser restaurados.

Os backups antigos em texto claro foram cifrados e validados por descriptografia temporaria e comparacao SHA-256; os originais em texto claro foram removidos somente depois da validacao. A pasta esta no mesmo computador do RAC e nao e uma copia externa.

Para gerar backup: `tools\Backup-RacSql.ps1`. Para monitorar: `tools\Monitor-RacSqlBackup.ps1`. A rotina exige o usuario Windows dono da chave DPAPI, sessao interativa e Docker Desktop ativo.
