# Arquivo recuperavel de revisoes documentais ficticias

A colecao de declaracoes usa um snapshot local, canonico, versionado. O arquivo preserva IDs, topicos, versoes, valores concorrentes, fonte e validacao declarada; a leitura reconstroi a revisao e confere a identidade dos bytes canonicos. A adicao cria outro snapshot, sem alterar o anterior; reentrega identica nao duplica, e mesma identidade com conteudo diferente e recusada. Variantes documentais com identidades distintas continuam preservadas e revisadas, sem eleger uma como verdadeira.

O consumidor da categoria de aprendizado do relatorio utiliza a revisao do mesmo objeto de arquivo para os registros ficticios. A data da declaracao continua no recorte temporal do consumidor, nao na estrutura original de revisao. Nao ha gravacao automatica em operacao ou sobrescrita de arquivos; o chamador controla stream e local.

RED: fonte de arquivo inexistente; compilacao falhou. GREEN: 99/99 testes .NET, seis novos, 93 regressoes, zero ignorados, cinco avisos preexistentes. Arquivo descartavel foi gravado, fechado, reaberto e removido; preservou as declaracoes, versoes, fontes e conflitos. Testes de idempotencia, identidade, canonicalizacao, alteracao accidental e truncamento.

Limites: recuperacao local do conjunto ficticio, nao validacao de conhecimento real ou fonte independente. Sem acesso a documentos pessoais, banco operacional, memorizacao automatica, autorizacoes, implantacao ou homologacao independente.
