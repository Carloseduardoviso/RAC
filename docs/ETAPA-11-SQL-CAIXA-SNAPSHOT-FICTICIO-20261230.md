# Persistencia e recuperacao SQL descartavel de caixa ficticio

RacSyntheticPortfolioCashSqlStore, adaptador interno nao registrado, usa schema de fixture exclusivo stage11-portfolio-cash-fixture-v1.sql. Somente LocalDB descartavel com nome de fixture GUID, sem migrations operacionais. Persiste bytes canonicos de RacSyntheticPortfolioCashSnapshot por identidade imutavel, sem sobrescrita; leitura reprisa validacao e conciliacao. Exportacao de arquivo/relatorio recuperado usa stream novo; importacao verifica identidade esperada. Idempotencia concorrente de mesmo snapshot validada.

Reproduziu byte a byte o snapshot e JSON da amostra real do painel local, inclusive restauracao em segundo banco descartavel. Mantem historico de versoes, divergencia BRL sem inventar total e USD separado. Identidade indisponivel, importacao divergente e destino existente nao alteram registros. Nenhum saldo, custodia, autenticidade, permissao ou operacao real comprovados.

IDs de expansao com evidencia parcial ampliada: 11.11, 11.35, 11.36, 11.44, 11.45, 11.48. SQL isolado e consumidor de arquivo comprovados; repositorio operacional, posicoes por ativo, API/Web ponta a ponta operacional, custodia e homologacao independente permanecem pendentes.

RED: compilacao falhou por tipo RacSyntheticPortfolioCashSqlStore ausente (CS0246). GREEN: 66/66 .NET direcionados (6 novos, zero falhas/ignorados, cinco avisos preexistentes); dois retestes 1/1 de concorrencia, zero bancos de fixture restantes (prefixo exclusivo). Suite CI completa a confirmar.

Limites: dados ficticios, sem conexao operacional, DI/rota publica, ordens, transferencias, deploy ou migration.

Revalidacao sobre main 1e633fca (CI Web Release incorporado em paralelo): 66/66 direcionados, cleanup0; codigo/testes do candidato 9c0aacb3 preservados.
