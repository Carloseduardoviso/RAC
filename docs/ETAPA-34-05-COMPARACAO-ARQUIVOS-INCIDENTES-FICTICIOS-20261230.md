# 34.05 — Consulta comparativa de relatórios de interrupções fictícias

Incremento técnico parcial: o armazenamento local de exportações canônicas, anteriormente somente consultável individualmente, agora compara duas identidades SHA-256 explicitamente informadas, cada uma com janela e corte de revisão próprios. As duas janelas e o escopo fictício precisam corresponder. Não existe seleção de versão mais recente ou recomendação.

- Reutiliza Query, Read e a validação de consistência do arquivo já arquivado; não reavalia recibos nem altera arquivos.
- Preserva os dois relatórios íntegros, incluindo seus cortes, hashes documentais e de evidência, valores e contagens de revisão desconhecidas (null) versus zero.
- As cinco métricas têm valor e hash antes/depois e diferença numérica calculada somente entre valores conhecidos. Cada evento é exibido pelo identificador declarado com status ADDED, MISSING, CHANGED ou UNCHANGED; as linhas mostram as declarações anteriores/posteriores, inclusive recibo ausente ou revisão expirada. MISSING significa ausência da declaração, não resolução do evento.
- A direção é explícita, inclusive quando o candidato antecede o outro corte. Nenhuma associação de causa ou validação de aprendizado é inferida. A comparação exige a mesma janela para evitar apresentar totais de populações temporais diferentes como revisão equivalente.

## Verificação local isolada

Base 045342f1919424cd313a6f926588d0f9f04be670, worktree destacada no DESKTOP-MI73RHO via Remote Desktop Commander. RED: seis testes, compilação falhou por Compare ausente (CS1061, exit 1). GREEN: 31 aprovados, 0 falhas e 0 ignorados, seis novos e 25 regressões, filtros RacSyntheticIncidentLearningReport, RacSyntheticIncidentReportSource e RacTechnicalIncidentLearning. Cinco avisos preexistentes na compilação. RAM inicial RED 10,19 GiB, GREEN 10,07 GiB.

Cobertura: recibo ausente e posterior, inversão e remoção de declaração, zero conhecido, identidade/janela/corte incorretos, mudança de validade temporal sem reavaliação, idempotência descritiva e rejeição de escopos/janelas diferentes. Os testes utilizam exportações sintéticas e diretórios temporários descartáveis.

## Limites

Evidência parcial 34.05, não encerramento integral. Sem autenticidade de fontes, validação independente, atribuição causal, decisão, recomendação, armazenamento operacional, integração Brain/API/Web ou dados reais; nenhum efeito em autorização, registros operacionais ou negociação. Não se altera a matriz mestre nesta entrega.

Consolidacao central em 31/12: 31/31 .NET direcionados, zero falhas e ignorados; DOTNET_EXIT=0.
