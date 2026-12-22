# Etapa 07 - homologacao da escala real e ativacao da pesquisa isolada

Data 2026-12-22, DESKTOP-MI73RHO, RAC_Isolated. Escopo autorizado por Carlos: pesquisa dinamica, fontes publicas, recriacao controlada apenas da API com rollback, sem negociacao real/Testnet, migrations operacionais, mudanca de risco ou promocao automatica de estrategia.

## 07.18 - escala com arquivos publicos reais: aprovada

RacStage07PublicScaleLiveTests executado exclusivamente com HTTP publico anonimo, 20 ativos de referencia predefinidos (nao inferidos como recomendacao de negociacao), periodo maio-outubro 2026. 120/120 arquivos ZIP e seus SHA256 verificados; 480 configuracoes; 2880 resultados mensais; 368,24 segundos; Release 1/1, exit 0. TradingAuthorized=false, IndependentValidation=false. Nao confundir escala com rentabilidade ou validacao independente.

Matrix SHA256 E98EC1C8E7861EE3C0D2C0E63353F3CA5622DE4D9EE12F3307F213BDFAADBFAF
Archives SHA256 4AAD61E5DE3400F0E65B966F8F2CFEF37D91CA1B4BD37881541B1EB4E80E34D8
Log %LOCALAPPDATA%/RAC-Viso-Audit/stage07-public-scale-20261222.log.

## 07.20 - ativacao operacional da pesquisa no RAC isolado

- Compose baseline reconstruido das labels do container, com arquivo de ambiente protegido existente, mounts atuais e perfis. Imagem rac-isolated-api:validated-30d8e9a e ambiente comparados sem expor segredos; zero divergencias.
- Novo overlay: compose.gabriel.dynamic.yaml, apenas Specialists__Gabriel__DynamicHistoricalEnabled=true. Comparacao do compose completo comprovou uma unica diferenca. QuantitativeMemoryEnabled, IndependentFreezeEnabled e IndependentCollectionEnabled nao foram habilitados.
- Manifesto de rollback local em %LOCALAPPDATA%/RAC-Isolated/stage07-dynamic-db5e1515278848b2a864b2802ee6e0d1/rollback-manifest.json: arquivos e hashes originais, imagem/IDs e paths, sem valores de segredos. Overlay aplicado nesse diretorio. Imagem original preservada.
- Recriacao API somente: 2e74a2acca06 -> 561b6f91ae8e; oito outros containers com IDs preservados. Imagem e flags originais, TLS/identidade SQL protegida preservadas. Health: SIMULACAO_LOCAL, ambas flags false. Nenhuma migration operacional ou ordem.
- Sonda publica de checksum em container descartavel com a mesma rede da API: HTTP 200, exit 0. Regressao Release 52/52, build solucao Release 0 avisos/0 erros.
- Ativacao confirmada em configuracao efetiva, API saudavel e rede externa de arquivo acessivel. Nao inferir que uma pesquisa dinamica completa ja foi publicada: ultimo snapshot Daniel tinha 538 mercados esperados, 525 validos, 13 rejeitados por STALE_OR_FUTURE_DATA, zero ausentes. CoverageStatus=PARTIAL_COVERAGE. A trava de cobertura permanece intacta e nao permite gerar tarefa vinculada com evidencias incompletas. Aguardar proximo snapshot completo para observar primeiro ciclo dinamico efetivo.
- 07.20 ativada no escopo de pesquisa isolada; primeira execucao dinamica vinculada e publicacao permanecem condicionadas a cobertura valida.

## 07.19 - validacao independente de rentabilidade: pendente

SQL SELECT agregado: IndependentResearchFreezes=0, IndependentResearchEvidence=0. Nenhum candidato congelado nem evidencia independente observada. V1 e V2 sao janelas prospectivas de seis meses, V2 01/01/2027 a 01/07/2027 (fim exclusivo). Historico maio-outubro reutilizado e nao independente. Nao alterar criterios, inventar uma aprovacao ou prometer rentabilidade. Manter pesquisa somente leitura e nao iniciar etapa 08 enquanto o coordenador mantiver a exigencia de concluir todas as pendencias.

Checklist 07: 19/20 no escopo de escala e ativacao operacional isolada; 07.19 pendente, com observacao de primeira execucao dinamica a verificar separadamente.
