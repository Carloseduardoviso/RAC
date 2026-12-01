# Checklist de ativacao controlada V2

1. Confirmar regressao completa, commit e push.
2. Conferir versao implantada, API/Web e estado PAPER bloqueado.
3. Backup COPY_ONLY CHECKSUM, RESTORE VERIFYONLY e teste de restauracao isolada.
4. Revisar SQL da migracao e aplicar somente apos autorizacao operacional.
5. Verificar coluna WindowVersion, indice composto e preservacao dos registros.
6. Habilitar pesquisa historica, memoria e congelamento V2 somente em configuracao autorizada; manter coleta desativada inicialmente.
7. Validar arquivos publicos reais, manifesto completo e congelamento antes de 2027-01-01 UTC. Nao retroagir datas.
8. Validar auditoria Ana, ausencia de alteracao financeira e ausencia de ordens.
9. Habilitar coleta somente apos homologacao; primeiro mes completo disponivel a partir de fevereiro de 2027.
10. Em falha, desativar flags de pesquisa e preservar evidencias. Nao desbloquear PAPER nem executar downgrade destrutivo.

Nenhum passo operacional foi executado por este checklist. Validacao independente final a partir de julho de 2027; nao equivale a autorizacao de trading.
