# Etapa 34.03 — correção do domínio do hash NuGet e ensaio não vazio

Base isolada de comparação: 680689df223b8edf9f836ac9363bcfd2cffbb268.
O ensaio não vazio pendente no inventário técnico foi executado. Este registro
substitui a interpretação V1 que comparava diretamente project.assets.json
com os bytes físicos de todo .nupkg: pacotes em formato assinado possuem
domínios diferentes. Não implica SBOM de release, autenticidade ou homologação
operacional.

## Diagnóstico e contrato corrigido

- Ensaio V1 isolado: restore CLI/API exclusivamente cache local, build Release
  aprovado; CLI recusou corretamente a comparação, exit 2
  CACHE_ARCHIVE_HASH_MISMATCH, zero linhas, nove flags de autoridade falsas.
- Diagnóstico somente leitura: 46/46 arquivos .nupkg, total 68.602.933 bytes,
  SHA-512 físico igual ao .nupkg.sha512 local; 46/46 alegações
  project.assets.json iguais a .nupkg.metadata.contentHash; zero igualdade
  entre o SHA-512 físico e a alegação de conteúdo. Todos tinham entrada
  .signature.p7s. Isso identifica diferença de domínio, não corrupção.
- API oficial local NuGet.Packaging.PackageArchiveReader.GetContentHash
  recalculou 46/46 hashes de conteúdo correspondentes ao arquivo assets, sem
  callback que reutilize hash pré-existente. Nenhuma validação de confiança,
  certificado, assinatura ou origem foi executada.
- O manifesto V2 separa ContentSha512 (recalculado com a API oficial a partir
  do conteúdo sem metadados de assinatura) e RawArchiveSha512 (BCL SHA-512
  sobre todos os bytes), compara cada qual com a respectiva alegação do grafo
  validado e sidecar local. SignatureEntryObserved é somente indicação de
  formato. Sha512 mantém alias compatível para o hash de conteúdo.
- Positivo não vazio: CACHE_CONTENT_HASHES_MATCH, ArchiveComparisonComplete,
  ContentHashesMatchDeclaredSha512 e ArchiveBytesMatchSidecarSha512 verdadeiros;
  ArchiveBytesMatchDeclaredSha512 verdadeiro somente se todos os hashes físicos
  realmente coincidirem com os de conteúdo. Grafo vazio continua distinto, sem
  declarar coincidência. Status de recusa distingue verificador indisponível,
  sidecar ausente/inválida/divergente e conteúdo ilegível/divergente. Em qualquer
  recusa, flags de comparação falsas, zero linhas e manifesto nulo.
- Dependências exclusivamente da ferramenta MasterCli: o SDK local inspecionado
  10.0.401 (NuGet 7.9.0.42413, assembly identity 7.9.0.0). Cinco DLLs oficiais
  copiadas pelo build da ferramenta p/ diretório fixo, sem PackageReference novo,
  sem SDK global fixado, sem referência do runtime API. Cada arquivo tem SHA-256
  explícito, bytes lidos e verificados antes do carregamento em contexto privado,
  sem resolver versões NuGet alternativas. O comando recusa versão/bytes/arquivo
  incompatíveis; atualizar pins exige revisão e ensaio, não aceitação implícita.
  A cópia é um ItemGroup literal, sem Condition, para preservar as regras
  fail-closed dos inventários de arquitetura/dependências existentes.
- Mantidos caminho fixo, limite 256 pacotes, 64 MiB por arquivo, 512 MiB total,
  checagem de ancestrais/reparse, hash incremental. Sidecar local de 88 bytes
  Base64 canônico lida no mesmo handle antes/depois; não se abre arquivo por
  conteúdo de pacote, não há extração, instalação, execução de DLLs de pacote,
  fonte externa ou modificação de cache. O verificador lê estrutura do ZIP para
  computar o hash de conteúdo, não valida integridade dos arquivos extraídos.
- Os dois hashes e as alegações locais podem ser adulterados simultaneamente;
  a comparação não atesta origem, assinatura, frescor, identidade release ou
  custódia. Não é proteção atômica contra atacante com escrita local, hardlinks
  ou ambiente/ferramenta de execução comprometidos. As nove flags amplas
  permanecem falsas (ArtifactCommitBinding, PublisherAuthenticity, Freshness,
  PackageIntegrity, Licenses, Vulnerabilities, RuntimeGraph, Deployment, Trading).

Referências oficiais consultadas:
- https://github.com/NuGet/Home/wiki/Nupkg-Metadata-File
- https://github.com/NuGet/NuGet.Client/blob/dev/src/NuGet.Core/NuGet.Packaging/PackageArchiveReader.cs
- https://learn.microsoft.com/dotnet/core/tools/dotnet-nuget-verify
  (não executado; verificação de confiança tem escopo e requisitos distintos).

## Evidências locais RED / GREEN e CLI real

- RED, runner xUnit mínimo de sete suites, restore cache-only exit 0, compilação
  exit 1: cinco CS1061 referentes aos novos campos de comparação. Sem SQL.
- GREEN Release, sem novo restore do runner, um nó, node reuse/shared compilation
  desativados: **83 aprovados, 0 falhas, 0 ignorados**, duração 40 s, exit 0.
  Inclui regressão dos inventários/arquitetura, ZIP unsigned, entrada de assinatura
  fictícia (não certificação), distinção de domínio, adulteração de conteúdo com
  sidecar atualizada, sidecar divergente/malformada/ausente, ZIP inválido,
  ausência, tamanho, alias, junction, grafo vazio e replay.
- Guarda antes de GREEN: RAM 10068488/10046900/10059716 KiB, CPU 7/28/9%;
  0 ações concorrentes e seis workers comprovadamente ociosos. Guarda anterior
  ao restore API: 9709092/9602140/9631920 KiB, CPU 45/49/32%, mesmos seis
  ociosos, zero ações. Sem matar processos.
- CLI Release do GREEN (evidência anterior ao commit, ProductVersion de base
  680689d), SHA256
  368D22320A864E286270BB99A9C9F3A2CCE510F5B41FE2E35D3C6C19A989CA93.
  Restore do projeto API isolado somente fonte/cache local, exit 0; sem build
  de API, sem rede, sem consulta/alteração de SQL ou serviços.
- Positivo CLI real inventario-pacotes-cache --commit 680689df223b8edf9f836ac9363bcfd2cffbb268 --project src/RAC.Api/RAC.Api.csproj:
  exit 0 CACHE_CONTENT_HASHES_MATCH, 46 pacotes, 68.602.933 bytes,
  conteúdo e sidecar iguais às respectivas alegações, hash bruto diferente
  do grafo, 46 entradas de formato assinado, nove flags amplas falsas.
  Graph SHA256 65F76CA574AF08E8995C6D1DF71A43F1D149588C96FA9CFA88372F88E9ECB3AA;
  manifesto SHA256 33C2E7CE4024B4A84E98D284DA179B439FF4BF8037EAD39D9FAFF6A9D12710E9.
- Negativo: alterado somente um caractere Base64 da alegação de hash no
  project.assets.json gerado e ignorado da worktree; CLI exit 2
  CACHE_CONTENT_HASH_MISMATCH, zero linhas, manifesto nulo, nove flags falsas.
  Arquivo restaurado byte a byte no finally, SHA256 original confirmado.
  Replay positivo integral idêntico. Nenhuma alteração do cache ou checkout main.

Conclusão: prova técnica 34.03 de comparação local de hashes e regressões
aprovada. Permanecem pendentes SBOM atestado por release, cobertura de
todas as plataformas/targets, provenance/custódia, assinatura e confiança,
licenças, CVEs/SonarQube e aceite independente. A etapa 34 e a própria
34.03 permanecem parciais; não houve publicação, implantação, operações
financeiras ou homologação externa.