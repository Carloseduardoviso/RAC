# 16.13 — Inventario de declaracoes de dependencia por commit

Entrega parcial do requisito "Analise continua de codigo e dependencias em
copia isolada, somente leitura por padrao, rastreabilidade por commit e
protecao de segredos".

Novo CLI local: inventario-dependencias-declaradas --commit <sha40>.
Reutiliza MasterPinnedGitMetadata (objeto Git local SHA-1 canonico,
projecao imutavel em memoria delimitada, sem checkout, rede, hooks,
lazy fetch, replace, ambiente de credenciais ou acesso a .cs/obj).
Somente 13 csproj conhecidos e RAC.slnx; extensoes detectadas por
presenca, nunca executadas. XML DTD proibido, resolver null, 1 MiB
por blob, leitor Git bounded e timeout total 20s.

Somente PackageReference direto de ItemGroup, Include e Version
literais (token seguro e versao estavel numerica canonica de tres
componentes). Metadados IncludeAssets/ExcludeAssets/PrivateAssets
conhecidos aceitos mas nao exibidos. Sem avaliar MSBuild, expandir
propriedades, interpretar ranges/overrides, importar props ou
acessar fontes. Condicionais, duplicatas, caminho desconhecido,
SDK externo, imports, extensoes, schema malformado e caps
(128 declaracoes/projeto; 1024 total) rejeitam o inventario INCOMPLETE_METADATA
sem dados parciais. Commit invalido rejeitado. Digest SHA-256 canonico
vinculado ao commit e resultado ordenado; projeto sem declaracao e
distinto de inventario incompleto. Sem valor desconhecido/segredo,
sem escrita na origem nem anexar project.assets.json ao commit.

Flags de pacote resolvido, transitivas, atualidade, integridade,
vulnerabilidades, deploy e operacao financeira sempre falsas.
Inventario anterior de cache NuGet permanece intacto. Nao comprova
SBOM, versao instalada, grafo avaliado, vulnerabilidade, licencas
ou origem/custodia de artefato. Analise semantica geral, continuidade
programada, artefato de restore autenticado e homologacao independente
continuam pendentes. Nenhum checkbox ou aceite marcado.

Evidencia: RED CS0246 (novo tipo ausente). GREEN 48/48, zero
falhas/ignorados, Release 56,3546 s, incluindo metadados pinados,
inventario anterior, descoberta e guardas grafo/arquitetura.
Dois avisos de testes preexistentes nao alterados.
CLI real em commit 5926446 (sem build/restore na consulta): 13
projetos, 12 ocorrencias PackageReference declaradas, digest
409E992C41C2C50FB3D5DEE8CC83484E26D2D594F1DF6DD61528459ED5B7CE01,
replay identico, exit 0, Git status inalterado, sete flags falsas.
Apenas resumo do metadado projetado; nenhuma fonte/caminho privado
ou valor desconhecido exibido. Nao representa pacotes resolvidos.
