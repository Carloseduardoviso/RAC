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

## Exportacao e restauracao independente da chave

Os scripts `tools/Export-RacBackupRecovery.ps1` e `tools/Restore-RacBackupRecovery.ps1` automatizam, respectivamente, a exportacao do pacote `.rackey` e sua restauracao para um arquivo DPAPI protegido no perfil Windows de destino. A exportacao gera tambem um sidecar `.sha256`; a restauracao exige e confere esse hash antes de solicitar a senha. A restauracao recusa sobrescrever um arquivo de chave existente.

Exportar (somente depois de conectar e confirmar um destino independente):

```powershell
.\tools\Export-RacBackupRecovery.ps1 -Destination 'X:\RAC-Recovery\RAC-Backup-Recovery.rackey'
```

Restaurar em outro perfil/Windows, para um caminho de chave novo:

```powershell
.\tools\Restore-RacBackupRecovery.ps1 -Package 'X:\RAC-Recovery\RAC-Backup-Recovery.rackey' -DestinationKeyPath "$env:LOCALAPPDATA\RAC-Isolated\backup-crypto\aes-hmac-key.dpapi"
```

A senha deve ser guardada separadamente do pacote. Nao armazene pacote e senha juntos. Nao use o mesmo disco/host RAC como copia externa. O destino externo ainda nao foi identificado; nenhum pacote operacional foi exportado.

Teste tecnico em 2026-12-02: sintaxe PowerShell aprovada; pacote temporario gerado e validado; restauracao para DPAPI temporario aprovada; bytes da chave restaurada comparados com a chave operacional e iguais. Todos os artefatos temporarios removidos. Este teste valida o escrow/recuperacao da chave no mesmo perfil Windows; nao substitui o teste de recuperacao em outro computador/perfil nem o RESTORE do banco a partir de backup externo.

## Copia externa verificada

O script `tools/Copy-RacBackupOffsite.ps1` copia backups `.bak.enc` e seus sidecars SHA-256 para um destino UNC (NAS/servidor) ou para uma unidade USB identificada pelo Windows como barramento USB. Ele confere o hash de origem antes da cópia e compara novamente o hash do arquivo copiado com o sidecar. Gera `RAC-Backups\transfer-manifest.json`.

Copiar somente o backup mais recente:

```powershell
.\tools\Copy-RacBackupOffsite.ps1 -Destination '\\SERVIDOR\COMPARTILHAMENTO\RAC'
```

Copiar todos os backups retidos:

```powershell
.\tools\Copy-RacBackupOffsite.ps1 -Destination 'X:\RAC' -All
```

O script recusa discos locais fixos, inclusive F:, para evitar tratar outra particao do mesmo computador como offsite. Destinos precisam estar conectados e acessiveis. Nenhuma copia externa foi realizada porque o operador ainda nao identificou ou conectou o destino escolhido como `other`. Mantenha o pacote de recuperacao e a senha em locais seguros separados dos backups.


### Verificacao de pacote sem arquivo temporario

`Test-RacRecoveryPackage` valida HMAC, descriptografa em memoria e compara o material diretamente com a chave DPAPI operacional atual. Nao cria arquivo DPAPI temporario no perfil. Senha incorreta ou pacote adulterado devem ser rejeitados.

### Monitoramento criptografico

O monitor executa SHA-256 do arquivo cifrado, HMAC-SHA256 e descriptografia AES-256 do backup mais recente, descartando o arquivo plaintext temporario ao terminar. Um backup adulterado deve falhar na verificacao HMAC. Esta validacao nao equivale a restaurar o banco SQL.
