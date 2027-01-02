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