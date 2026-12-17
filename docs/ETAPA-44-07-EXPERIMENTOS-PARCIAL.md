# Etapa 44.07 - Experimentos controlados (parcial)

Data: 2026-12-17. Validador documental somente leitura; nenhum experimento operacional e nenhuma ordem financeira sao executados pelo modulo.

## Entrega local

- Entrada: RAC-MELHORIAS-EXPERIMENTOS-PLANOS.json (schema 1, dataReferencia explicita). Saida derivada: RAC-MELHORIAS-EXPERIMENTOS.json.
- Cada EXP-000001 etc. exige requisito canonico, eventual MEL coerente, hipotese, responsavel declarado, data do plano, protocolo, isolamento, criterio de interrupcao, plano de reversao e criterio objetivo (indicador, unidade, MAXIMO ou MINIMO inclusivo, limite e tolerancia de reproducao nao negativa).
- Somente LABORATORIO e PAPER sao ambientes aceitos. Para cada execucao, RUN com ID unico dentro do experimento, data, executor, versao, hashes SHA-256 declarados de entrada e configuracao (64 caracteres hexadecimais), referencia e resultado medido. Declaracoes explicitas de isolamento, nenhuma ordem e nenhuma alteracao externa sao obrigatorias para pacote apto; ausencias ou violacoes resultam em bloqueio. Nao sao verificados conteudo de evidencias, identidade, isolamento real ou hashes contra artefatos.
- Exige pelo menos duas reproducoes de laboratorio com a mesma entrada, versao e configuracao, resultados dentro da tolerancia declarada e cumprimento do criterio em todas as medicoes. Exige ao menos uma execucao PAPER posterior ou no mesmo dia das reproducoes (granularidade de data), mesma versao/configuracao e criterio atendido; SHA da entrada PAPER pode ser diferente. Divergencia de versao/configuracao, criterio nao atingido, revisao rejeitada ou sequencia incorreta bloqueiam; lacunas de reproducao ou revisao impedem pacote completo.
- Revisao independente declarada deve identificar revisor distinto do responsavel e dos executores (comparacao textual, nao autenticacao), data igual ou posterior a todas as execucoes, parecer, referencia e todos os IDs de execucao revisados.
- Estados: PLANEJADO, EVIDENCIAS_PENDENTES, BLOQUEADO, PACOTE_DECLARADO_PARA_REVISAO. Mesmo o ultimo estado nunca significa homologacao: evidenciaVerificada, homologadoPaper e ativacaoAutorizada permanecem false e revisaoHumanaObrigatoria permanece true.
- Rejeita entradas malformadas, campos desconhecidos e IDs/vinculos inconsistentes, ambientes REAL/TESTNET, datas invalidas e tentativas de sobrescrever fontes diretas. Relatorio deterministico por data de referencia; --check detecta desatualizacao sem escrever.
- Registro inicial vazio de forma intencional: ainda nao existe plano assinado com responsavel e evidencias auditaveis. Os dados de laboratorio/PAPER no xUnit sao fixtures sinteticas exclusivas dos testes, nao resultados operacionais reais.
- Testes locais focados FullyQualifiedName~Master: 50 aprovados, 0 falhas, 0 ignorados (11 novos casos), maquina 080001325ADPLAN. Workflow inclui experimentos --check; CI remoto e suite integral ainda nao homologados.

## Uso local

    dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- experimentos
    dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- experimentos --check

## Pendencias de homologacao

Designar responsavel real e revisor independente, congelar protocolo e artefatos antes da execucao, verificar segregacao de ambiente e hashes, executar reproducoes em laboratorio e PAPER sem ordens, comprovar criterios de aceite e reversao, obter revisao humana e autorizacao separada para eventual ativacao. O modulo nao executa protocolos, modifica servicos, envia ordens, testa reversao automaticamente, autentica revisores ou comprova cadeia de custodia. Nenhuma operacao REAL/TESTNET, contratacao ou implantacao foi habilitada.

