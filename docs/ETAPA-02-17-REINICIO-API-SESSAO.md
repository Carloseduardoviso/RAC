# 02.17 - Reinicio controlado da API em simulacao

23/12/2026 11:03 local, com autorizacao expressa do proprietario que informou sessao aberta. Reinicio somente de rac-isolated-api-1 (mesmo ID e imagem), com verificador operacional TLS / DataProtection cifrado / ACL / health / 401 anonimo antes e depois (PID14796, exit0). Recuperacao em 7,67 segundos. Todos os nove IDs e imagens preservados; outros oito timestamps de inicio permaneceram identicos, SQL e Web nao reiniciados. Flags realOrdersEnabled=false e testnetOrderEnabled=false.

Nenhuma recriacao, nova imagem, mudanca de risco, DML, migracao ou deploy. Confirmacao da persistencia da sessao autenticada sem novo login aguarda o proprietario; 401 anonimo nao comprova essa persistencia.
