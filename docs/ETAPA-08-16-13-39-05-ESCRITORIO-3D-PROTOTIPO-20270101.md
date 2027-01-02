# Escritorio RAC 3D - incremento de prototipo isolado

Data 01/01/2027 (Porto Velho). Base remota b51e9692. Worktree rac-office3d-20270101. Referencias parciais: 08.16.13 (distribuicao visual de membros declarados), 39.05 (interface responsiva/acessivel). A cena legada nao foi alterada.

## Implementado
- Layout puro parametrizado por capacidade: andares de agentes, especialistas a direita e lideres no ultimo, seat Rebeca/Carlos/Ana esquerda/centro/direita; uma estacao de dois computadores por agente/especialista aprovado. Vagas por grupo preservadas a partir do snapshot anterior; andares superiores deslocam-se. Limite defensivo de 512 membros por snapshot, nunca truncamento silencioso.
- Projecao de eventos declarados confirmados, com UTC, sequencia, identidade e frescor de 60s. Desconhecido em ausencia, incoerencia, futuro, duplicacao, evento nao confirmado, destinatario ausente ou desconhecido. Percursos entre andares com elevador; retorno exige cadeia de eventos confirmados. Nenhuma inferencia de atividade pelos sinais de negociacao.
- Pagina separada office3d-demo.html: WebGL2 real, dados ficticios 21/23 membros, tres/cinco andares, selecao de andar, maquete humana geometrica original, movimento em evento de fixture, elevador, modo movimento reduzido e fallback textual. Sem CDN, API, operacoes, credenciais ou runtime ativo.
- Three.js oficial 0.188.0, MIT, apenas build/three.core.js, build/three.module.js e LICENSE preservados do tarball oficial. SHA512 verificado contra registry, arquivos SHA256 em provenance.json. Whitespace upstream preservado por atributo restrito a three.core.js; sem scripts de instalacao ou dependencia global.

## Evidencias
- Especificacao/plano 1639eeb1. RED core 7728d8d5 (modulo ausente); GREEN 5eed6bc1: 29/29 Node (8 novos, 21 regressoes de trading-floor).
- RED demo 55a5928a: quatro falhas por arquivos ausentes; GREEN b6db9b35: 33/33 Node (12 novos, 21 regressoes).
- Edge real via servidor estritamente loopback, WebGL2 software no perfil descartavel, 1/1 em 8,1s. Verificados render nao vazio (captura PNG), 21->23 membros e 3->5 andares, lideres no topo, navegacao, ascendencia/descendencia animadas, movimento reduzido, viewport 390/1920 sem overflow, buffer limitado a 1920x1080, fallback textual sem WebGL e requisicoes exclusivamente GET de arquivos locais. Nenhuma API ou navegador existente alterado. Teste tambem cobre preservacao de estados desconhecidos; sem evidencia de FPS ou qualidade visual fotorealista.
- Teste explicito integra glob browser ja existente. Nenhuma alteracao workflow, painel original, API, banco ou runtime. Sem CI remoto neste worktree.

## Limites e proximos gates
Prototipo geometrico nao e render fotorealista, nem dados reais, nem prova de atividade/homologacao. Falta produzir/importar modelos humanos rigados com materiais/licencas e poses realistas, cadeira/mesa e ambiente final, aperfeicoar caminhos sem colisao e eleicao de camera; ligar roster e eventos auditados a fonte estritamente de leitura existente com verificacao de identidade/autorizacao/frescor, reconectar e manter desconhecido sem fonte. Medir desempenho do hardware, confirmar Full HD nativo e validar qualidade por revisao visual independente. Integrar somente apos revisao e aprovacao do coordenador. Nenhuma operacao real autorizada.