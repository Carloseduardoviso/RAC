# Etapa 08 - Ensaio de aprovacao humana consultiva

A aprovacao vincula identidade, politica RacRiskReviewer, manifesto, congelamentos e evidencias auditadas. O digest SHA-256 e a validade de cinco minutos sao verificados; a chave primaria impede reutilizacao. O consumo exige transacao e banco LocalDB isolado RAC_RESEARCH_APPROVAL_TEST_.

Validacao: testes de identidade e politica real com principals sinteticos, consumo SQL auditado, rejeicao de identidade divergente, hash incorreto, perfil nao autorizado e duplicidade. Regressao executada antes da publicacao.

Limites: sem endpoint operacional, sem migracao da tabela de aprovacoes em producao, sem autenticacao HTTP de ponta a ponta. A leitura auditada usa conexao separada da transacao de consumo. As evidencias futuras sao sinteticas; nao comprovam rentabilidade nem homologacao independente. Nenhuma autorizacao de trading, alteracao de capital ou desbloqueio de risco. A homologacao operacional permanece pendente.
