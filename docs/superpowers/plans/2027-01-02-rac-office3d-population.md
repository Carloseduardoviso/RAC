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

## Otimização de chamadas de desenho e ângulo de pessoas

- Geometrias repetidas opacas em cada piso agrupadas em InstancedMesh por material/geometria/flags de sombra, transformações locais exatas. Não agrupa telas, placas de nome, TV declarada, personagens, itens nomeados, transparência, hierarquias móveis, escala negativa, hooks e camadas especiais. Disposição de buffer por instância na limpeza; fontes compartilhadas não são descartadas prematuramente.
- Teste real de estrutura: 112 batches, 1.232 meshes repetidos, 1.120 chamadas de desenho poupadas no corte de 21 integrantes. Render padrão Edge SwiftShader (mesmo notebook, viewport 1317x988 corte / 1317x741 andar, DPR1) reduziu calls 1.555→435 (-72,0%) corte e 1.357→244 (-82,0%) andar. Triângulos corte 499.511 iguais; andar 357.771→359.983 pelas fronteiras de culling em batch. Não houve redução geométrica neste incremento.
- Benchmark anexo: 16 janelas / 82 intervalos de frame brutos, níveis 2/3/6/12/21, três repetições completas 21 por modo. Corte 21 p50 700–817ms e p95 850–1633ms; andar p50 700–717ms e p95 717–1400ms. Não comprova fluidez nem ganho consistente de FPS, ambiente software limitado por rasterização/triângulos. Não confundir com GPU real; próxima LOD geometry-only de 6–8k tri por pose estática é trabalho separado.
- Seletor opcional Pessoas (corte de TVs e janelas) aproxima diagonalmente de frente. Para andar individual oculta somente os grupos de TVs e arquitetura/vidro/LED da janela, não remove do projeto, não muda assentos/papéis/nomes/monitores/personagens. Visão padrão Painéis mantém todas as TVs, skyline, monitores e ordem já aprovados; visão integral conserva arquitetura e TVs. Foco individual restaura elementos padrão. Capturas finais mostram perfis/rostos e placas traseiras; monitores ainda ocluem parte do corpo, não é render fotorealista.
- Node dirigido 50/50. Edge completo com benchmark 1/1 (186,53s); ajuste exclusivamente visual de enquadramento e LED janela posteriormente retestado Edge 1/1 (78,57s). Todas as provas de nomes/6 TVs líderes/18 TVs especialistas por pixels, 21/23 humanos, seleção individual, rota/retorno/fallback permanecem aprovadas. O novo ângulo tem TV visível=0 somente no corte selecionado; restaurado ao voltar Painéis. Não há dado operativo.
- Benchmark bruto SHA-256:
1161305b3b36952faa89b509bd5ba74e8a28c54265e2638d43ef8026f3f4371b
- SHA-256 capturas finais:
- agents-human.png: 5227831a3dad0e4a18edff5ec2040e2cff7be33dfa4accd4b2373af3ed2b1528
- ana-focus.png: 3b770dee7311308e66332fc8ddade0e567d402f72889f36d88785945bc8406d8
- btc-focus.png: e86746e93fc8cfa1f901701e9d68963fd68e8713162c75ecd93cee3d345984a4
- full-cutaway.png: acda92b6e927981087c0af10d19320efc6c5d4c16172c490b22c79e67b8f1b53
- leaders.png: e64be93629950ac3869057526d50a1f0b33ea5fcb07849d9860ba77c162596f7
- people-agents.png: 0a22f71e3ad5d572c1bb7939a6d4c3f6528490ba9eec76b1c2f7afa846b35259
- people-leaders.png: 3b3738ccdb0e3e78f696a270ead70c0a7ae58f81ee168ae6ddf1da9685d59dd4
- people-specialists.png: 557a6d2e697226078736e6707f7a3dc123d332769f92f4b0caae0d339fdfc06e
- specialists.png: 66802bde623e29a456882cc160d0214589cc4b3b7eb0ce15e5028faf8b12c442

## Escala e ocupação compacta solicitadas pelo Carlos

- Aumentada escala uniforme de cada estação (personagem, cadeira, mesa, gabinetes, monitores e TVs) 1.3×. Elevador e ator móvel recebem a mesma escala, e projeção dos pontos lógicos de rota aplica transformação visual consistente por andar, sem mudar IDs, ordem, posições lógicas, status ou origem de eventos.
- Laje útil 34×16→30,5×13,8 unidades (544→420,9, -22,6% de área). Espaçamento vertical visual 10→9,5, com altura de TVs escaladas abaixo de 7,8 e separação física. Especialistas continuam fila horizontal à direita do elevador, deslocada visualmente para aproveitar espaço; 6 estações sem sobreposição, 12 agentes em grade 4×3, líderes esquerda/centro/direita na mesa compartilhada. Janelas, LED, lounge e plantas adaptados ao novo envelope.
- Câmera/perspectiva enquadram os membros maiores; corte cinco andares completo, sem cortar a laje inferior. Foco individual preserva proporções. Capturas comparativas default, mesmo viewport: largura mediana em pixels da faixa de nome de monitor líderes 47→60 (+28%), especialistas 37→46 (+24%), agentes 46→60 (+30%); áreas de faixa 170→326, 92→160, 160→313 pixels. Contagens 3/6/12 nomes e 6/18 TVs preservadas, sem inventar métricas operacionais. Esta medida é visual (não FPS).
- Node dirigido 54/54; Edge completo 1/1 (80,55s exit0), 21/23 humanos, expansão, 6/18 TVs por pixels, nomes, corte de Pessoas, foco, rota/elevador/retorno, fallback e mobile. Escala e bounds das estações/TV/rota verificados. Benchmark de desempenho deve ser repetido após futura integração LOD de triângulos; o presente incremento não afirma fluidez.
- Quatro candidatos LOD geometry-only já gerados em Blender isolado, 7.026–7.796 tri, ~191–229 KiB, sem textura duplicada. Revisão aprovou apenas distância (não close/ação): contrato estrutural preparado separadamente, ainda não carregado neste snapshot. Integração posterior condicionada à distância projetada, fonte original em foco/movimento, fallback alto e benchmark.
- Capturas finais SHA-256:
- agents-human.png: 8b86f259e650880dd38161dd0cdc4725fd6570da34b0a01bbe2a34d147089084
- ana-focus.png: 42b092091dc7abd6627f3a9ad89f2cba8fb03d2550476fc755ea162cedba56b3
- btc-focus.png: 3fa8957861c7d48015a2602b2f14528c8821243cb1f972cc341275346c7bcae4
- full-cutaway.png: 6cd4facdaf4e79b39b70d5a691be2e72abc2fae743f5f64cdb02cd054a06d417
- leaders.png: 3cc90af14116ed04f4dd4b5c41967e8a3c53dc63047342a650432e9b368df4c4
- people-agents.png: cf6c16412892b133b971a7d64b78f9117741f38453da57f5ac1d27f7a57f7b8c
- people-leaders.png: d1b3471b2e4ae5d69de820a930756e80acb7e3684299cfca518cc7d189508b5c
- people-specialists.png: a4f021914b08cdc13b8fb891ebd12aadf888661cbfebfabe40840653d8e4f0e1
- specialists.png: cec726152c99dec45d31d2f582f23215ade729fa50962faa2055ee895d717cfe

## LOD de geometria estática aprovado somente à distância

- Blender 4.5.17 portátil offline, a partir dos quatro GLBs CC0 exatos já aprovados (sem fontes adicionais). Pose idle_seated assada, decimação por componente: preservados olhos/eyebrows, corpo65%, tecido20%, cabelo40%, sapato28%; 6 meshes/UV/material IDs, zero textura/rig/animação/URI duplicados. Resultados locais aprovados em visual 900×900 somente a distância (algumas quinas/fendas de roupa/cabelo no close): male-base 18.139→7.349 tris, 216.332B; female-ponytail 19.287→7.796, 228.652B; female-bob 17.617→7.130, 202.408B; male-short 17.327→7.026, 191.376B. Total 838.768B de geometria adicional. SHA/pin e proveniência por arquivo. Bounds originais e reduzidos, apoio de pé e UV conferidos. Não usar em foco/ação.
- Loader local limitado a arquivos pinados, source SHA, digest imutável, geometria sem dependências externas, bounds Blender→Three até 3,5cm e material original por identificador. Reutiliza as texturas da fonte, descarta placeholders/geometrias próprias somente quando devido. Se faltar/invalidar LOD, conserva pose humana detalhada. Se faltar fonte principal, fallback declarado existente.
- Quatro rigs originais (líderes/BTC) e foco/ações sempre detalhados; poses estáticas podem entrar no LOD até 150px projetados (cálculo conservador a partir do canvas/render depth) e sair acima de 180px, histerese; ocultos usam LOD mas reentrada visível exige limiar150. Nenhuma posição/estado/identidade é inferida. 21 humanos / 17 poses LOD no corte; expansão 23 / 19 LOD, foco de especialista sobe para rig. Cena preservada, sem novos downloads de textura.
- Node 57/57; Edge completo 1/1 (80,62s exit0), verificou quatro LODs realmente instalados, 21/23 humanos, LOD fallback vs ausência do modelo principal, teto de triângulos de humanos <220mil no corte, nomes/6 TVs líderes/18 TVs especialistas por pixels, foco e rota/retorno, mobile. Capturas default/ângulo pessoas conferidas, sem diferença grosseira perceptível na distância. Benchmark same-scale high vs auto ainda pendente; não afirmar FPS.
- SHA-256 capturas funcionais:
- agents-human.png: 0ea191038e6e627c70b9d44f3b1d1e7a179d068d6c092de7074af3260e52ac65
- ana-focus.png: 42b092091dc7abd6627f3a9ad89f2cba8fb03d2550476fc755ea162cedba56b3
- btc-focus.png: 5e9e5ac50a9ed35679c51a08e099bc467d13193ae201a535065d563f5cb5a57d
- full-cutaway.png: 7a894a157a2abefdb6f76c41686b3e6faa42a980b040517dd00b7238025dc7d7
- leaders.png: 3cc90af14116ed04f4dd4b5c41967e8a3c53dc63047342a650432e9b368df4c4
- people-agents.png: 0010261fc882c671dc1659b640ca19f79e963e7bce8db151c7493654ba6c83f2
- people-leaders.png: d1b3471b2e4ae5d69de820a930756e80acb7e3684299cfca518cc7d189508b5c
- people-specialists.png: e3eb51a5f9510c13b374c28727a8ddc5c741939b577aeb4a05f9716d1e076302
- specialists.png: 78e36f1309d35f7d01d531fd513a4c048f40d4b0de32576a68e8e186abb0864a

### Benchmark LOD comparativo na mesma escala compacta

- Edge SwiftShader software, mesmo dispositivo e cena, mesma resolução/DPR1 (corte 1317×988, andar 1317×741), modo high forçado vs auto por distância, 21 humanos. 22 janelas, 136 intervalos brutos, três repetições de 2s de aquecimento + 5s por modo/detalhe. Não altera operação nem eventos; benchmark só na fixture local.
- Triângulos dos humanos 381.137→197.370 (-48,2%); cena renderizada corte 499.439→315.672 (-36,8%), andar 359.935→241.518 (-32,9%). Draw calls iguais 435/244; texturas iguais108 (sem duplicação). Geometrias GPU reportadas 226→202.
- Três repetições completas 21: p50 corte high733–817ms / auto600–633ms (mediana 816,6→616,6, -24,5%); andar high700–750 / auto550–583 (mediana 700→566,7, -19,0%). p95 corte high767–1700 / auto633–1367, andar high850–1417 / auto633–1150ms. Amostragem pequena/variável; não prova fluidez (alvo inicial p95≤50ms não atingido), não é benchmark GPU real/FHD. Resultado é redução mensurável da geometria e tempos neste ensaio, não homologação de produção.
- Edge funcional+benchmark completo 1/1 (229,09s exit0), além do ensaio funcional anterior 80,62s. Os mesmos testes 21/23, pixels/TVs/nomes, foco, rota, fallback de LOD/fonte e mobile foram mantidos. Raw SHA-256:
5818d705f94ee97ddf945ffc944ccf8f00cc30e6bcccf54fa759eaf4f1bf4997
