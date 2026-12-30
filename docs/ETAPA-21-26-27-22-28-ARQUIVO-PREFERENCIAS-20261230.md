# 21.26, 21.27 e 22.28 - Arquivo local de preferencias

A interface da demonstracao permite exportar a selecao explicitamente para JSON versionado (frequencia, quantidade de periodos e categorias ordenadas) e restaurar o arquivo local escolhido. A leitura valida o formato, os campos, o limite de 4 KB, a versao e as selecoes existentes antes de alterar os filtros. A restauracao invalida a previa antiga e nao consulta automaticamente o servidor. A selecao anterior permanece se o arquivo for invalido. Nenhuma credencial, destino, conta, dado financeiro ou relatorio integra o arquivo.

RED: exportacao e restauracao inexistentes; tres testes falharam. GREEN: 14/14 Node direcionados, cinco novos testes e fluxo Edge ampliado. O navegador em perfil descartavel baixou o JSON, alterou os filtros, restaurou o arquivo e comprovou a selecao e ausencia de novas solicitacoes ao backend de fixture; arquivo de versao invalida preservou a selecao. Suite frontend: 57 aprovados, 2 ignorados, 0 falhas. Build Web: 0 erros e 0 avisos.

Limite: arquivo local por acao explicita; nao ha armazenamento no servidor, sessao real, notificacao, agendamento operacional, envio de relatorio ou homologacao independente. Nenhuma implantacao, alteracao de autorizacao ou operacao financeira.
