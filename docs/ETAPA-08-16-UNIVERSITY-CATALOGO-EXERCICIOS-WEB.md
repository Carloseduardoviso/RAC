# Etapas 08.16.06 / 16.03 — University Web: catalogos sinteticos V3/V4

A consulta University existente oferece selecao explicita V2 (padrao),
V3 cientifico/replay ou V4 auditoria/coordenacao. Nenhuma consulta automatica
ou persistencia de selecao; somente clique explicito com sessao owner
revalidada e curriculo atual. Troca de versao cancela resultado em andamento
e limpa a exibicao, tal como troca de membro e saida da pagina.

V2 conserva rota e contrato; V3/V4 usam GET literal
/api/admin/university/synthetic-lab-catalog?memberId=<canonical>&version=3|4.
Proxy compartilha fronteira de seguranca: cookie unico, no-store, prazo total
15s, limite 8192 bytes, cancelamento e descarte de credenciais/headers extras.
Browser 20s e generation guard. Projecao e allowlist de casos e resultados
por versao, plano corrente, 7x4, cinco flags de autoridade falsas.
Sem private inputs, evidencia de pratica, criacao de agentes, treino,
certificacao, operacoes financeiras, sinais, deploy ou dados reais.

Validacao exclusivamente com DOM fixture e upstream loopback simulado.
Nao comprova treino, independente, competencia ou homologacao externa.

Evidencia: RED 3 falhas esperadas (HTTP 404, seletor ausente em dois
casos DOM), 5 aprovados. GREEN 32/32, zero falhas/ignorados no conjunto
University (83,134s); builds Release, Debug e Homologation zero erros
e avisos. Controles de versao, escopo, plano, cancelamento, duplicidades,
payloads excessivos, cookies e resultados fora de allowlist verificados.
