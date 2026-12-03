# Backups do RAC

Use esta pasta como destino local dos arquivos de backup gerados pela aplicação RAC.

- Os arquivos de backup (`.bak`, arquivos criptografados, hashes e temporários) não devem ser versionados no Git.
- Restrinja o acesso à pasta ao usuário/serviço responsável pelo backup e aos administradores autorizados.
- Não armazene senhas ou chaves de criptografia neste diretório em texto claro.
- Esta pasta fica dentro do repositório e, portanto, **não é uma cópia externa nem protege contra perda do computador/volume**. Configure posteriormente uma segunda cópia independente.
- Antes de considerar um backup válido, execute `RESTORE VERIFYONLY WITH CHECKSUM` e faça testes periódicos de restauração isolada.
