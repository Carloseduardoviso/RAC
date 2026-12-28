# 08.16.21 - Ponte consultiva de telemetria Windows/Linux

Data: 2026-12-28. Base dd4167e.

## Entrega
RacHostTelemetryDocument representa exclusivamente uma observacao
agregada de CPU, RAM e armazenamento do host Windows. Define documento
JSON V1 limitado a 4096 bytes, campos exatos, percentuais no dominio,
origem declarada e timestamp UTC dentro de janela de frescor. Dados
indisponiveis permanecem null; nao inclui processos, identificadores
pessoais, segredos, fila ou criterio de autorizacao.

RAC.HostTelemetry fornece duas operacoes manuais: collect no Windows
(reutiliza RacWindowsHostResourceSource), e read multiplataforma
(entrada padrao limitada e validada, sem rede, sem banco ou escrita).
A origem declarada nao e autenticada. Nenhum consumidor operacional,
scheduler, configuracao, credencial, controle financeiro ou permissoes
foi modificado. Ferramenta incluida em RAC.slnx.

## Evidencias
- RED compilacao CS0103 para API ausente, exit 1.
- GREEN Release **71/71** (5 novos, 66 regressoes, inclui migration 63,
  recursos e fila LocalDB), exit 0, zero falhas/ignorados,
  cinco avisos preexistentes. Suite global nao reexecutada.
- Publish da ferramenta portavel Release, exit 0.
- Prova Windows -> Linux real: uma amostra nativa do Windows
  28/12 13:56:57 UTC (CPU 29,41%, RAM 62,04%, armazenamento 53,44%),
  transmitida por stdin ao CLI em processo efemero da imagem Linux
  candidata API 4c3098e. Apenas publish da ferramenta montado
  read-only, rede none, sem portas, sem banco, sem iniciar a API;
  seis campos idênticos apos leitura, exit 0 e container removido.
  Nao e startup nem nova imagem da API.
- LocalDB descartavel: 0 bases nos tres prefixos de ensaio.
  Nove containers ativos preservados, API HTTP 200.

## Limites
Ponte manual e portavel comprovada. Nao substitui autenticidade,
custodia, GPU/VRAM, quotas, coleta historica persistida, integracao
operacional com a fila real ou aceite independente. Nao permite
usar documento como autoridade ou acionar controles autonomos.
08.16.21 permanece parcial. Nenhuma migration/deploy operacional.
