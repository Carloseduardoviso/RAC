# Persistencia SQL descartavel de snapshots documentais ficticios

Adaptador de infraestrutura nao registrado no runtime, destinado exclusivamente a banco LocalDB de teste com identificador gerado. A DDL versionada verifica o nome da fixture e cria uma tabela separada, sem migrations operacionais. A linha associa identidade canonica e bytes do snapshot, com tamanho limitado e chave unica. A gravacao transacional nao altera linhas anteriores; reentrega equivalente reutiliza a identidade. A leitura revalida a serializacao e o resumo, e a consulta e comparacao reutilizam o modulo existente. Nenhuma escolha de versao global ou consolidacao de verdade.

RED: adaptador inexistente; compilacao falhou. GREEN: 110/110 testes .NET direcionados, cinco novos, incluindo quatro ensaios em SQL Server LocalDB reais e descartaveis; zero ignorados e cinco avisos preexistentes. Reabertura de versoes, consulta de conflitos, concorrencia equivalente, tentativa de adicao inconsistente sem outra linha, copia incompleta recusada e conexao fora da fixture recusada antes da abertura. Consulta posterior confirmou zero bancos descartaveis com o prefixo do ensaio.

Limites: dados exclusivamente ficticios, sem autenticar fontes, ativar adaptador no Brain, usar banco operacional ou credenciais reais. Nao atesta resiliencia de producao ou homologacao independente. Sem implantacao ou migrations operacionais.
