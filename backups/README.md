# Backups do RAC

Os backups novos sao gerados em formato `.bak.enc`, com AES-256-CBC e autenticacao HMAC-SHA-256 (encrypt-then-MAC). O arquivo `.sha256` registra o hash do arquivo cifrado.

A chave aleatoria AES/HMAC fica em `%LOCALAPPDATA%\RAC-Isolated\backup-crypto\aes-hmac-key.dpapi`, protegida pelo DPAPI no escopo CurrentUser. Somente o perfil Windows que criou a chave consegue descriptografar os backups. A pasta de backups e a pasta da chave possuem ACL restrita ao usuario RAC, SYSTEM e Administradores.

**Recuperacao de desastre:** a chave DPAPI atual ainda nao possui copia de recuperacao independente. Nao reinstale o Windows, nao apague o perfil do usuario e nao migre os arquivos para outro computador antes de preparar e testar um pacote de recuperacao da chave, protegido por senha forte e guardado fora deste equipamento. Sem a chave original, os arquivos `.bak.enc` nao podem ser restaurados.

Os backups antigos em texto claro foram cifrados e validados por descriptografia temporaria e comparacao SHA-256; os originais em texto claro foram removidos somente depois da validacao. A pasta esta no mesmo computador do RAC e nao e uma copia externa.

Para gerar backup: `tools\Backup-RacSql.ps1`. Para monitorar: `tools\Monitor-RacSqlBackup.ps1`. A rotina exige o usuario Windows dono da chave DPAPI, sessao interativa e Docker Desktop ativo.

## Pacote de recuperacao da chave

O modulo 	ools\RacBackupCrypto.psm1 inclui Export-RacBackupRecoveryPackage. A funcao solicita a senha duas vezes com entrada segura, exige no minimo 16 bytes UTF-8, deriva chaves com PBKDF2 (600.000 iteracoes), cifra o material AES/HMAC com AES-256-CBC e autentica o pacote com HMAC-SHA256. A funcao valida o pacote antes de informar sucesso. Gere o pacote diretamente em uma midia independente e mantenha a senha em local separado do pacote. Nao use F: como destino externo: e volume fixo local deste mesmo computador.

Exemplo apos conectar uma unidade externa e confirmar sua letra:

Import-Module .\tools\RacBackupCrypto.psm1 -Force
$destino = 'X:\RAC-Recovery\RAC-Backup-Recovery.rackey'
Export-RacBackupRecoveryPackage -Path $destino

A exportacao de producao ainda nao foi executada; o teste realizado usou senha temporaria e arquivo descartavel, removido ao final. A restauracao da chave em outro perfil/computador e o teste de desastre permanecem pendentes.
