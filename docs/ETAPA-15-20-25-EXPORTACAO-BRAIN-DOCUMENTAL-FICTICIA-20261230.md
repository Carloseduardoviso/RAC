# Exportacao portatil da projecao documental ficticia do Brain

ExportJson usa a projecao e consulta existentes em snapshot imutavel. Escreve em stream novo vazio, com schema, escopo ficticio, janela de apresentacao em UTC, filtro selecionado, identidades de snapshot e grafo, grupos de revisoes, valores declarados concorrentes e proveniencia por relacao. A consulta por fonte conserva todos os valores concorrentes do grupo. Nao comprova autenticidade, observacao historica independente ou permissao.

Os consumidores de arquivo local e SQL LocalDB descartavel exportam pela mesma projecao e a mesma identidade selecionada, sem escrever em seus armazenamentos. Bytes reproduzidos exatamente entre arquivo, SQL e SQL restaurado a partir do snapshot canonico; consulta vazia nao inventa nos. Janela invalida, destino existente, identidade ausente e cancelamento nao produzem saida valida nem alteram registros.

IDs de expansao com evidencia parcial ampliada: 15.04, 15.19, 20.15, 25.01, 25.05. Nao substitui os criterios originais de integracao operacional, fonte independente, custodia, UI/API real, autorizacao ou homologacao integral.

RED: compilacao falhou por ausencia dos metodos ExportJson, ExportBrainJson e ExportBrainJsonAsync (CS0117/CS1061). GREEN: 54/54 .NET direcionados, 6 novos (4 local, 2 SQL), zero falhas/ignorados, cinco avisos preexistentes; zero bancos de fixture restantes. Suite CI completa a confirmar.

Limites: exclusivamente identificadores e declaracoes de fixture, sem upload, dados reais, memoria operacional, autoridade, ativacao, deploy, migrations ou operacoes financeiras.
