# Repositorio local de snapshots documentais ficticios

A camada de infraestrutura oferece repositorio explicito em diretorio isolado ja existente. Cada snapshot canonico e armazenado por seu resumo de evidencias, em arquivo separado. A gravacao usa arquivo temporario proprio no mesmo diretorio, fecha, confere reabertura e publica sem substituir arquivo existente. O chamador escolhe a identidade anterior para adicionar declaracoes e recebe a identidade resultante; snapshots anteriores permanecem disponiveis. Nao existe uma cabeca global ou escolha automatica de versao.

A reentrega de conteudo igual reutiliza a mesma identidade; dois escritores do mesmo snapshot convergem sem duplicar. Se uma copia existente estiver inconsistente, a leitura e reutilizacao falham sem sobrescrever. A identidade declarada nao comprova autenticidade real. O diretorio e controlado pelo chamador, sem cadastro operacional automatico.

RED: repositorio de infraestrutura inexistente; compilacao falhou. GREEN: 99/99 testes .NET direcionados, seis novos e 93 de regressao; zero ignorados, cinco avisos preexistentes. Ensaios usaram diretorios descartaveis, incluindo reabertura das duas versoes, idempotencia, conflito sem escrita, copia inconsistente, concorrencia equivalente e identidade ausente.

Limites: persistencia local estritamente ficticia; sem garantia de recuperacao apos desligamento abrupto, compartilhamento, indexacao Brain, SQL operacional, ativacao ou homologacao independente.
