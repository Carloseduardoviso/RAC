# 18.19 - Cobertura documental de referencias fiscais ficticias

Base: f35b5af. Incremento isolado, sem regras fiscais reais.

- Registros declarados de jurisdicao, classe e referencia exigem rotulos DEMO-; intervalos de datas com inicio inclusivo e fim exclusivo.
- A consulta de uma data retorna contagem de referencias ausentes, unicas ou sobrepostas e contagem com data de revisao declarada nao futura. Nao escolhe nem interpreta regra.
- Rejeita duplicidade, periodo invalido, escopo nao ficticio e mais de 100 registros. Nenhum acesso a dados ou fonte externa.

## Evidencia
RED: CS0234 por tipo inexistente, exit 1. GREEN: 11/11 aprovados em Release (5 novos e 6 regressoes do calendario de retencao), zero falhas ou ignorados; GREEN_EXIT=0.

## Limite
Evidencia parcial de vigencia documental. Fontes oficiais, jurisdicoes e classes reais, compensacoes legais, revisao profissional e integracao permanecem pendentes. Nao calcula imposto, recomenda regra, certifica revisao, declara ou realiza pagamento/ordem.
