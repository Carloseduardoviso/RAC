# RAC 3D: população humana e orçamento de renderização (proposta de implementação)

Escopo: demonstração local, somente leitura, sem autorização, dados ou operações reais. Os personagens genéricos não representam a aparência real de pessoas. O modelo de evento confirmado permanece a única fonte de deslocamentos, inclusive visita/retorno. Ordem dos líderes e quantidade de mesas/telas por papel permanecem invariáveis.

## Autoria independente e prova visual

- Ana e BTC: modelos CC0 já revisados, não modificar seus arquivos.
- Rebeca: candidata genérica de cabelo bob02, traje profissional vinho escuro e proporções próprias; Carlos: candidato genérico short03, traje azul petróleo e proporções próprias. Não atribuir fenótipo percebido de um nome a uma pessoa real. As designações são explícitas na fixture.
- Cada saída possui manifesto dos arquivos CC0 exatos, SHA-256 do GLB, proveniência MPFB/core e imagens, licença e seleção. Scripts Blender/MPFB offline em perfil isolado, fonte original preservada.
- Cada modelo deve passar estrutura GLB autocontida, <=8 MiB, <=20 mil triângulos, 53 joints esperados, 10 clipes e 50 amostras finitas de apoio de pés +/-3 cm. Três poses PNG conferidas independentemente antes de distribuição. Verificar máscara/roupa/cabelo, proporção, contato com piso, cadeira, mãos/mesa; falha visual impede integração.
- Os dois GLBs novos serão pinados em loader local fechado; falha individual preserva maquete e declara ausência em vez de falsificar o modelo. Não ampliar limite de bytes/texturas indiscriminadamente.

## População e LOD propostos

1. Separar o cache das fontes GLB verificadas das instâncias (clone de skeleton independente; geometria/texturas compartilhadas). Não carregar 21 cópias do arquivo, reusar quatro modelos/revisões com variações deliberadas aprovadas. Não inferir gênero/identidade por nome.
2. Fila de instâncias determinística por ID, foco e andar visível, com limite de rigs de detalhe configurável somente após benchmark. Não alterar posições ou regra de eventos. Descartar apenas instâncias pertencentes à cena; a fonte compartilhada só é liberada quando não há consumidores.
3. Criar humano simplificado a partir da mesma aparência autorizada e postura (novo LOD visualmente revisado) para corte/longa distância; instâncias estáticas devem manter silhueta humana, não voltar à cabeça esférica como resultado normal. Distinção clara de fallback em caso de falha de carregamento. Sem animação ativa quando fora do andar selecionado ou aba oculta. Retomar sem inventar passagem de tempo/evento.
4. Incremento test-first: 2, 3, 6, 12, 21 avatares. Medir cada nível em cutaway, andar selecionado e foco, incluindo visita+elevador+retorno, expansão para 23 membros e recriação da cena. Conservar dados renderizados e o roster acessível. Medir por modo, não inferir desempenho de 21 a partir de duas instâncias.
5. Benchmark Edge local isolado: guardar versão, dimensões do canvas/device pixel ratio, modelo de qualidade, duração, tempos de frame (p50/p95), renderer.info.render.calls/triangles, geometries/textures e contagem rigs/animados. Comparar 3 repetições com mesma fixture e aquecimento de 2s, medição de 5s. Alvo inicial de 30 fps perceptíveis em andar selecionado no notebook, limite sugerido p95 <=50ms, sujeito à evidência real (software renderer não equivale GPU). Redução de pixel ratio/sombras primeiro; só reduzir LOD quando aparência aprovada.
6. Testes infraestrutura browser não devem transformar um alvo de desempenho em aprovação falsa: registrar queda e bloquear aumento de rigs; sem esconder frames, retirar atores ou desabilitar testes para aprovação. Conferir screenshots de aparência e legibilidade, contagem de humanos distinta de disponibilidade de rigs, minutos reais e limpeza de instâncias/recursos.
7. Ajustar margem de enquadramento no corte vertical de cinco andares; nenhum piso pode tocar limite do canvas. Melhoria visual posterior: distribuir mobiliário/folhagens e iluminação quente em espaços vazios, variar skyline de forma coerente sem copiar imagem, preservando tela/nome/TV e corredores.

## Gate de implementação
- Aprovação dos modelos pelo revisor independente.
- Slot exclusivo para Blender/Edge: RAM livre >=8 GiB; nenhum testhost/MSBuild/Blender concorrente. Preservar trabalho e processos externos.
- Testes Node red/green antes de implementar loader/população. Teste Edge real antes de publicar. Nenhuma publicação por este ramo; integração técnica pelo coordenador com Master/CI.
## Resultado verificado (incremento técnico demonstrativo)

- Dois novos modelos autorizados pelo revisor independente: Rebeca genérica bob / vinho 3.913.912 bytes, 17.617 triângulos, 22 inputs core/23 seleção/6 imagens; Carlos genérico cabelo curto / verde petróleo 4.746.552 bytes, 17.327 triângulos, 21 core/24 seleção/7 imagens. Cada modelo contém 53 joints, 6 meshes, 10 clips, 50/50 amostras de pose e apoio dentro de 3cm. As três poses de cada modelo foram visualmente revisadas; mãos/contato e toda a animação ainda requerem refinamento.
- Quatro fontes GLB locais fixas, validadas por SHA-256, não 21 downloads. Atribuições de arte fictícias explícitas, sem inferência identitária; variação material do traje por ID, fontes e texturas compartilhadas. Cena padrão 21 humanos / 126 meshes, 4 rigs / 24 skinned meshes / 17 poses humanas estáticas; expansão 23 humanos / 138 meshes em cinco pisos. Foco por lista em qualquer pessoa promove pose a rig (5 rigs ao focar especialista), retorno restaura o LOD. Os demais não animam trabalho/visita sem evento; falha de um modelo é explicitamente indicada e não apaga o roster.
- Testes Node dirigidos 46/46, Edge real 1/1 (70,98s exit0). Confere 21/23, 4 fontes, 6/18 TVs e monitor names por pixels, margem do corte, foco, subida/descida e retorno confirmados, fallback por arquivo e WebGL, teclado/mobile/layout. A primeira execução com benchmark falhou somente na espera da descida do elevador: frame de software lento e cap histórico de 80ms. Novo relógio limita 350ms (menor fase), não pula fases nem acumula tempo de aba oculta; RED/GREEN determinístico e reteste completo passaram sem remover asserts.
- Benchmark bruto anexo: 16 medições Edge SwiftShader (software), níveis 2/3/6/12/21 em corte/andar; 3 repetições finais por modo com aquecimento 2s e janela 5s. Em 21, corte p50 817–833ms e p95 817–1683ms, andar p50 683–700ms e p95 783–1383ms. Baseline 2 já apresenta p50 433/467ms. Não atingiu alvo de fluidez, não representa hardware GPU e não é homologação de produção. Render sem eventos é sob demanda (não loop contínuo). Próximos passos: instancing de mobiliário repetido, preservando telas/nomes e sombras, benchmark comparativo; LOD de triângulos e hardware real. A vista geral mostra humanos proporcionais, mas cadeiras/monitores ocluem parte dos rostos; foco individual permite ver o modelo e câmera lateral de equipe é uma melhoria distinta.
- SHA-256 do benchmark bruto:
41a0198f8659ee9d4de820ed43ce727a5fa68f4d256964adcf269487dfad06f9
- SHA-256 das capturas PNG finais:
- agents-human.png: 060ea9e984a2f9c75fcd2ad4fc87682aa4ccd3f41d9fd633b18aefb02811dfbb
- ana-focus.png: 7a6ed5c240172646426f2246d30e9e82f8fcc85bb584f857e83e037f9cad270a
- btc-focus.png: e0732ea368109e6986f0e442b13eb930efc68b11c2e89eacb10f3980046602ac
- full-cutaway.png: 8a94ef8007f19674e345f6f7aafb3b1d8b203b70c64f2464a0c3e51c75940e05
- leaders.png: 87e4bb15b2f3cbd3a4d430fcdac7b0e480bb56d6cf46bb8a60249a5d15b6e429
- specialists.png: 6b0dd87ec12af6804f429bf660ac76742fd4a43d05ac3c80c9e3427a99453530
