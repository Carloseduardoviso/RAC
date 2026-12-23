# Etapas 08.16.06 / 16.03 / 16.06 — Entrada humana University Web

Consumidor de POST practice-declarations ja existente, sem alteracao
no store ou na politica de acesso. Tela separada porque revisor de risco
nao possui acesso de leitura ao curriculo owner. Links na navegacao
autorizada e no curriculo owner, sem IDs no URL. Revalida sessao
Administrator/RiskReviewer e canReview antes de cada envio.
Nao consulta curriculo, lista, memoria, ou dados do owner para o revisor;
ID/PlanId/modulo/evidenceSha256/horario UTC e resultado informados
manualmente pelo humano. Uma a sete observacoes, sem valor sugerido
ou resultado preselecionado. Ack explicitamente marcado e renovado
para cada clique. Sem retry automatico, sem persistencia de dados
no navegador, limpeza no sucesso/saida/perda de sessao.

Proxy literal POST, cookie de sessao unico, CSRF 1 unico, ate 4096 bytes
UTF-8, JSON estrito e sem duplicatas, tokens e horario canonicos,
1–7 observacoes distintas. Reserializa DTO allowlist; descarta headers
arbitrarios. Prazo total 15s (upload, envio, resposta), 8 KiB, no-store,
cancelamento; API decide o papel/escopo/plano/sessao.
Browser prazo total 20s, invalida snapshot em alteracao de campo e
pagehide; falha depois do envio significa registro nao confirmado,
nao autoriza tentar novamente automaticamente.

Recibo estrito de SHA, created, estado estrutural e DECLARED_UNVERIFIED,
cinco flags falsas. A tela nao comprova origem, pratica, independencia,
certificacao, ativacao ou negociacao. Nenhuma fonte de evidencia,
arquivo, texto, identidade privada, credencial ou ordem obtida.
Sem dados/revisores reais, migration, operacao, deploy ou push.

Faltam criterios predeclarados ligados a artefato de pratica isolada
com origem autenticada e supervisao independente, licoes Brain autorizadas,
validade/revogacao efetivas e homologacao operacional. Nenhum checklist
integral marcado. Validacao por DOM e upstream sintetico loopback.

## Evidencia tecnica
RED cinco falhas esperadas (proxy 404 e quatro casos DOM ausentes).
GREEN 38/38 testes University, zero falhas/ignorados, 99,7887 s,
incluindo cinco novos testes de fluxo, limites, seguranca, recibo,
cancelamento e nao repeticao. Release, Debug e Homologation zero
erros ou avisos. Sessao de revisor testada em mock; acesso real nao
exercido. Nenhuma chamada operacional ou alteracao de politica.
