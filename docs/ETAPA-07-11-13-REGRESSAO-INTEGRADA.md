# Regressao integrada 07.20, 11.02 e 13 (23/12/2026)

Commit testado 6fc5be7. .NET Release -m:2 xUnit serial: PID10316 271 aprovados, 2 opt-in externos ignorados (coleta publica CVM e arquivo publico pesquisa), zero falhas, exit0, suite 2m48s. Web Node PID2928 12/12 aprovados, zero falhas/skip, exit0, 56.512s. 283 testes aprovados distintos por suite. Dois avisos preexistentes no build .NET, sem novo erro.

07.20 metricas agregadas de idade e tempo de GET; sem novas chamadas, alteracao do limite 120s ou prova de cobertura da fonte. 13 consulta manual de metadados do modelo sem inferencia: gate owner/CSRF, timeout, cancelamento e flags false comprovados. 11 deduplicacao apenas para seis campos semanticos iguais, contagem de linhas brutas e limite 10k; qualquer conflito posterior rejeita a fonte toda. Ensaio publico unico separado PID29280 do commit 6a94155: REJECTED / CsvSyntax em 696 ms, sem registros/hash/contagens/timestamps, flags false; nenhuma repeticao. Homologacao da fonte pendente.

Nenhuma operacao financeira, deploy, migracao operacional ou envio de dados privados.
