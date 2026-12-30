# 39.02 e 39.05 - Navegacao acessivel do Brain e University

As duas paginas consultivas existentes receberam landmarks de navegacao nomeados; os mesmos links e destinos foram preservados. University agrupa links de consultas relacionadas, mantendo os atributos hidden originais e a regiao indisponivel enquanto todos estiverem ocultos. Mensagens de status passaram a ser atomicas. Nenhuma mudanca em JS, endpoints, credenciais, permissao ou autoridade.

RED: 2/4 browser aprovados, duas falhas por ausencia de navegacao nomeada. GREEN: 4/4 browser aprovados (Brain, University, revisao cientifica e portal de relatorios), 12 combinacoes de pagina/largura (320,390,1366), Tab/Enter reais, foco visivel, sem overflow, alvo principal de 44 px. Servidor local descartavel, sessao simulada indisponivel para Brain/University, sem dados reais ou envio de comandos.

Regressao: 38/38 Node, cinco novos (2 browser + 3 estaticos), incluindo suites existentes de Brain, University e organograma. Build RAC.Web Release: zero avisos e erros, 7,59 segundos.

Limite: acessibilidade parcial em browser desktop; tecnologias assistivas, dispositivos fisicos e navegacao ponta a ponta com dados e perfis reais pendentes. Nenhuma homologacao independente declarada.
