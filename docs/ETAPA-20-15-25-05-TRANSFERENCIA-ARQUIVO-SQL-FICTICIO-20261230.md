# Transferencia e restauracao de snapshots documentais ficticios

O adaptador de LocalDB descartavel oferece importacao explicita de arquivo/stream canonico com identidade esperada, validada antes de abrir o banco. Reutiliza gravacao transacional idempotente. Exportacao consulta a identidade exata e grava somente em stream novo, vazio e posicionavel, preservando bytes anteriores. A recuperacao nao escolhe fontes nem modifica versoes anteriores.

RED: metodos de importacao/exportacao ausentes; compilacao falhou. GREEN: 115/115 testes .NET direcionados, cinco novos ensaios SQL reais em LocalDB descartavel, zero ignorados, cinco avisos preexistentes. O ensaio transferiu snapshot de repositorio de arquivos ao SQL, exportou arquivo e restaurou em outro banco descartavel, preservando identidade, conflitos, bytes e consulta. Confirmou recusa de identidade divergente/truncamento antes de inserir, exportacao para stream inadequado sem sobrescrita e reimportacao sem duplicidade. Consulta posterior confirmou zero bancos de fixture restantes.

Limite: portabilidade do snapshot ficticio, nao backup completo do banco operacional, garantia de desastre ou consolidacao Brain real. Sem migrations, implantacao, compartilhamento externo ou homologacao independente.
