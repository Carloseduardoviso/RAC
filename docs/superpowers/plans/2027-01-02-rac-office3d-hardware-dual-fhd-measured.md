# Ensaio Full HD local de duas rotas ficticias

Escopo: apenas demonstracao 3D offline, sem API, banco operacional, conta, ordem ou evento real. L20 d9678561 + scheduler 6bff5359 + renderer ab238310 + harness b13779f3. O export de historico LocalDB descartavel permanece separado e nunca alimenta avatares.

- Node: 96/96 sem skip, inclusive consumo de bytes originalmente exportados pelo piloto.
- Edge funcional isolado (software): 1/1, 91,58 s, exit 0. Preservou rotas individuais, fixtures duplas em movimento reduzido, 21/23 pessoas, e selecao de arquivo real exportado.
- Edge hardware isolado: 1/1, 44,20 s, exit 0, guard 10,95 GiB e zero testhost/MSBuild/Blender. Intel Iris Xe, ANGLE Direct3D11 com contexto WebGL 2.0 corroborado por CDP compositing enabled, vendor Intel 32902 e renderer. Perfil temporario removido.
- Buffer real 1920 x 1080, DPR 1 em cada quadro registrado. 6 traces: ida, retorno e retorno sentado para 21 e 23 pessoas. 2116 quadros observados, 68 grupos pessoa/fase; 3406 intervalos intra-fase (os dois atores compartilham o mesmo relogio, portanto nao sao 3406 quadros independentes).
- Maior p95 intra-fase 23,0 ms (alvo de ensaio <=50 ms); resultado TARGET_MET. Sobreposicao de caminhadas: 60, 60, 59 e 60 quadros nos quatro traces de ida/volta.
- Cabine exclusiva e separacao minima entre centros segundo planejamento e grupos renderizados; estados, clips, trajetorias e terminais verificados pela fixture. Nao prova colisao de corpos, mobiliario ou terceiros, nem navegacao real, apresentacao no monitor, conclusao GPU, outras maquinas, carga operacional ou mais de dois atores.
- Os timestamps sao amostras passivas apos renderizacao instrumentada; percentis excluem transicoes de fase e incluem custo do observador. Nao equivalem automaticamente a FPS apresentado na tela.

Evidencia bruta: 2027-01-02-rac-office3d-hardware-dual-fhd-measured.json, 2.514.449 bytes, SHA256 7BEDB9CEAD10ABD0C59F815574F4BEBDCAD098820DAB66E69D5D9390666179E7. Bytes copiados do resultado original, nao regenerados.

Status e eventos continuam explicitamente ficticios, sem inferir chegada ou atividade real. Foco/rota individual, arquivo de historico textual e nomes fisicos nos monitores nao mudaram. Capturas visuais opcionais sao coletadas em outro teste, nunca durante o benchmark.

Captura opcional apos etapa reduzida: Edge funcional 1/1, 92,74 s, exit 0; 11 PNGs em diretorio dedicado, dual-visit-21 e dual-visit-23 entre eles. Sao terminais da demonstracao reduzida, nao quadros de movimento ativo.
