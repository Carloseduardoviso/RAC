# Indicadores ficticios de planejamento departamental no relatorio

A fonte reaproveita o comparador de planos e observacoes declaradas, no periodo fechado. Exporta dez metricas: entregas previstas/declaradas; custo previsto/declarado/desvio em BRL; quantidade de departamentos; cobertura de observacoes de custo/entrega; departamentos com meta de entrega atingida ou abaixo. A metrica anterior de metas revisadas continua separada. Valores ausentes continuam nulos, nao zeros; as contagens de cobertura permitem explicitar a falta, e a conciliacao existente impede pacote com totais desconhecidos.

O portal integra a fonte e totais ficticios declarados em separado. Janeiro declara R$ 300 de custo previsto, R$ 340 declarado e desvio R$ 40; fevereiro declara R$ 280 e desvio -R$ 20, dois departamentos atingindo a meta. O resumo SHA-256 vincula janela, metrica e resumo canonico das declaracoes. Pacote padrao com 78 linhas em dois meses; categoria Goals com 22 linhas.

RED: fonte inexistente; compilacao falhou. GREEN: 106/106 testes direcionados .NET, cinco novos e 101 de regressao; zero ignorados, cinco avisos preexistentes. Testes de totais, cobertura, dados ausentes sem ZIP, zero explicito, determinismo e exportacao do portal.

Limites: metas departamentais ficticias, nao metas patrimoniais de clientes. Nenhuma decisao de orcamento, avaliacao de pessoas, alteracao organizacional, integracao de dados reais, implantacao ou homologacao independente.
