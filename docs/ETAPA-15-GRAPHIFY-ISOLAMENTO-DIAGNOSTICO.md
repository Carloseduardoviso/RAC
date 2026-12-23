# Etapa 15.02 — Graphify: diagnóstico de isolamento e proposta de camada imutável

## Resultado técnico observado (não homologação)

O Graphify instalado no host (graphifyy 0.9.67) não foi executado nem alterado.
A versão de ensaio 0.9.70 contém a correção publicada para
[GHSA-pcc4-rvhr-2pr8](https://github.com/advisories/GHSA-pcc4-rvhr-2pr8).
O wheel oficial validado por SHA-256
6cb0f060b93778552511e8881c92700d7879a0023b89d69936c77cc9b42239da
e 29 dependências compõem o lock offline. O conjunto total tem 30 artefatos,
30.586.820 bytes comprimidos e 158.721.037 bytes expandidos. A consulta OSV
anterior não encontrou alertas para essas versões naquele instante; não é
garantia de ausência de vulnerabilidades.

Ensaios isolados explicitamente autorizados pelo responsável:

| Ensaio | Evidência | Resultado |
|---|---|---|
| 1 | Instalação offline no temporário de 32 MiB | Falha; hipótese de espaço, não confirmada diretamente |
| 2 | TMPDIR em /work dentro dos limites existentes | Instalação, pip check e versão passaram; extração falhou (UNKNOWN) |
| 3 | CLI oficial em módulo, classificador fechado | MODULE_IMPORT após detecção e antes da fase AST |
| 4 | Somente diagnóstico direcionado de importação | ST_NOEXEC verdadeiro em /work e /work/site; ABI CPython 3.14.11 compatível, binding presente; primeira importação tree_sitter falhou NATIVE_MAP_DENIED |

No diagnóstico 4: exit 1, OOM false, 6,22 s, sem extração. CPU 13/20% e RAM
8,55 GiB antes do start, nenhum worker ativo. A execução parou no primeiro
erro; os outros quatro imports não foram tentados. Container exato
20f5ec250a4e982236043b6cf53adfd6b836df33b19002b4e65a11583086edb8
removido; zero containers remanescentes com a etiqueta de ensaio.
Evidência fechada: fixture-import-diagnostic-result.json no diretório de auditoria.
Nenhum código RAC, credencial, socket Docker, egress ou memória privada
foi disponibilizado. A evidência comprova NOEXEC e recusa de mapeamento
nativo no Tree-sitter; é consistente com a falha anterior, sem afirmar
que outras bibliotecas já foram verificadas.

A inspeção estática do wheel (sem import) encontrou 92 módulos Python do
Graphify, 54 alcançáveis por imports incondicionais a partir de llm/extract,
112 arestas, nenhum módulo/símbolo interno ou raiz externa ausente nessa
aproximação. O binding Tree-sitter ELF64 x86-64 declara libc.so.6 e
libpthread.so.0, GLIBC até 2.17; SHA-256 do binding
f05c80dabaa84a2ea794f5aded9c83223834b8ddbfbd8073858c3dac36398c1a.
O contrato oficial de saída por --out DIR é DIR/graphify-out/graph.json;
a expectativa de caminho dos primeiros ensaios era incorreta, mas não
explica a falha antes do retorno da extração.

## Alternativa proposta — NÃO executada, exige autorização separada

Não habilitar execução no tmpfs gravável. Em vez disso, compor uma imagem
descartável em duas fases a partir da mesma imagem oficial Linux/amd64:

docker.io/library/python@sha256:e08165d28f0b838b25aba0a791cbea74e5d7e1136c20b45652d70ce0e0663e2a

1. Contexto segregado exclusivamente com Dockerfile, requirements.lock e
   exatamente os 30 wheels públicos aprovados. Verificar hash/bytes de cada
   artefato, ausência de links/reparse e cardinalidade; nenhum código ou
   outro arquivo do RAC. Sem ARG de segredo, ADD URL, frontend remoto,
   mounts de host ou autenticação. Nada de pip host.
2. Fase instaladora com UID/GID 65534 e pip por argumentos fixos:
   --no-index --find-links /opt/graphify-input/wheels --require-hashes
   --only-binary=:all: --no-cache-dir --no-compile
   --target /tmp/graphify-site -r /opt/graphify-input/requirements.lock.
   Sem scripts de build a partir de sdists ou instalação global. O destino
   temporário do build não é o tmpfs do runtime. A camada final copia
   somente /tmp/graphify-site para /opt/graphify/site com owner root,
   não copia wheels/lock/contexto ou dados de build para o runtime.
3. Build só se for possível comprovar resolução exclusivamente local da
   imagem pinada e rede isolada do builder e das etapas, sem parse/exec
   externo. --network none protege os RUN, mas por si só não garante
   que o resolvedor de imagem/frontend não consulte registro. Não usar
   builder remoto, pull, frontend externo ou cache compartilhado.
   Verificar previamente se o builder local suporta limites de CPU/RAM,
   timeout, isolamento e ausência de acesso ao host; caso não permita
   comprová-los, interromper e não improvisar build com maior privilégio.
   O build é um escopo separado do container runtime.
4. Verificar imagem gerada, arch, parent/layers, tamanho <=1 GiB, ID/digest
   local real após build e labels de propriedade. Sem publicar, exportar
   nem ativar no host. Pin de entrada e lock são reproduzibilidade de
   conteúdo/dependências, não prova de ID byte a byte determinístico:
   timestamps e metadados de build podem variar. Não aceitar tag mutável
   como identidade. Remoção posterior exclusivamente da imagem/container
   próprio comprovado, sem prune/global wipe; cache do builder precisa
   ser segregado ou não criado. Não remover a base de uso do usuário.
5. Runtime só após nova aprovação: UID/GID 65534, ALL caps removidas,
   no-new-privileges, network none, read-only root, IPC none, 1 CPU,
   768 MiB memória/swap, 64 PIDs, /work 256 MiB e /tmp 32 MiB explicitamente
   rw,nosuid,nodev,noexec. Apenas montagem read-only da fixture de diagnóstico
   contendo harness.py; nenhuma montagem de wheels, lock, código/corpus,
   credenciais, socket ou outros mounts. Verificação de flags efetivas:
   /work e /tmp NOEXEC; /opt/graphify/site e / readonly; site não gravável
   pelo usuário, root-owned, site permite mapeamento nativo somente da
   camada imutável. A leitura e importação do binding já pinado é esperada,
   não permite carregar código de volume gravável. Controle de imagem,
   CPU/RAM/slots, logs fechados e cleanup antes e depois.
6. O harness proposto verifica os cinco imports em ordem, cada um limitado
   a 8 s, para no primeiro erro e retorna apenas enums/flags. Sem pip no
   runtime, sem CLI extract, sem corpus e nenhuma chamada a LLM. Só após
   resultado positivo e autorização de extração sintética separada
   poderá haver teste de grafo. Mesmo sucesso não aprova Graphify operacional.

## Artefatos estáticos da proposta

Diretório readonly-image-plan sob a auditoria local (não no projeto
operacional): Dockerfile SHA-256
7D65936B9B701EC79FD235A9CD958209E125560352116341626908666F864075;
runtime-import-only/harness.py SHA-256
B2A8D263EA567411305424EBE6DD882C2C05617CA7828E494BE70DA8792090BB.
Validação estática: 6 checks do Dockerfile, AST externo/interno válidos,
24 classificadores e 8 projeções aprovados; cinco checks statvfs; sem comando
pip/extract no runtime, sem pacote importado, sem build ou novo container.
Não existe imagem final gerada. O plano não altera a configuração de
execução, não libera tmpfs gravável para execução, não resolve homologação
e não permite rodar código real do RAC. Etapa 15.02 segue parcial/pendente.