# Etapa 15.02 - Graphify: ensaio isolado e seguranca

Data: 2026-12-23. Coordenador autorizou preparar e executar ensaio descartavel com dados sinteticos, sem acesso ao repo real/credenciais. Sem instalacao host, deploy ou ativacao.

## Selecao e cadeia de suprimento

- Versao Windows 0.9.67 nao executada: GHSA-pcc4-rvhr-2pr8 afeta >=0.7.2 <0.9.70, leitura indevida de arquivos pelo extractor Fortran mesmo code-only. Evidencia: https://github.com/advisories/GHSA-pcc4-rvhr-2pr8. Instalacao host preservada.
- Candidato oficial graphifyy 0.9.70 Apache-2.0, wheel SHA256 6cb0f060b93778552511e8881c92700d7879a0023b89d69936c77cc9b42239da. 30 wheels Linux pinadas, 30.586.820 bytes, SHA256 verificados; consulta OSV 0/30 advisories nesse instante (nao garantia). Expansao declarada 158.721.037 bytes, paths de ZIP verificados. Image Python oficial linux/amd64 digest sha256:e08165d28f0b838b25aba0a791cbea74e5d7e1136c20b45652d70ce0e0663e2a; pull por digest, 44.9MB comprimido, local 183.978.821 bytes. Store containerd identifica pelo manifest digest verificado em RepoDigests, nao presumir igualdade com config digest.
- Ensaio somente fixture de tres fontes C#/JS/Python, um MD sentinela e harness. Container unico por GUID, --network none, read-only root, UID65534, sem capabilities, no-new-privileges, CPU1, 768MiB RAM, PID64, tmpfs work256MiB + tmp32MiB, tres mounts apenas artefatos read-only; sem repo RAC, segredos, Docker socket, portas, volume persistente ou rede externa. Wheelhouse travado, pip offline require hashes, extractor code-only. Guard exclusivo CPU duas amostras <80 e RAM>=8GiB; node MSBuild ocioso verificado por opcoes e delta.

## Resultado da execucao autorizada

- Tentativas preparatorias bloquearam antes do inicio por guard/interpretacao de digest/sintaxe; um container criado foi removido apos Docker rejeitar opcoes de log antes de criar task (FixtureStarted=False). Apenas compress=false ajustado mantendo max-file=1 e limite.
- Execucao efetiva unica, CPU12/23%, RAM11,17GiB, container 8b9f33..., limites/isolamento verificados, UID e loopback-only, teste TEST-NET de conexao recusada. Falha offline_pip_exit_1, exit1, OOM=false, 4,19s. FixtureStarted=True Cleanup=True; container removido, nenhum Graphify extract executado. Nenhum log raw/PII, acesso ao RAC ou instalacao host. Consentimento da execucao consumido; 15.02 nao homologada.
- Investigacao offline: NumPy sozinho expande 56.364.671 bytes acima de /tmp32MiB; pip --target usa staging temporario. Hipotese de falta de espaco, nao comprovada porque detalhes do erro foram descartados. Pins e tags revisados, nenhuma causa confirmada.
- Diagnostico novo separado, hash F4E814957380FDBC139C1E8D6A932EDA3A4BEFFE0D9C2431AE7E846946B5FECE: usar TMPDIR/TMP/TEMP em /work/pip-tmp dentro do mesmo tmpfs256MiB, sem ampliar RAM; medir espaco/permissoes e categorizar NO_SPACE/PERMISSION/HASH/WHEEL_COMPAT/RESOLUTION/UNKNOWN/TIMEOUT/LOG_BOUND sem log raw. Parse AST e 6/6 fixtures classificadoras aprovados em seco, sem pip/container. Nova execucao requer autorizacao explicita e janela exclusiva. Graphify operacional e fontes autenticadas Brain pendentes.
