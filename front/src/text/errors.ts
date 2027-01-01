import { Conflict, type DiscardReason } from "../api";

interface Guidance {
  title: string;
  what: string;
  next: string;
}

const known: Record<string, Guidance> = {
  UnexpectedProviderAnswerException: {
    title: "O provedor respondeu fora do contrato",
    what: "A resposta chegou em um formato que a cobrança não conhece. O provedor pode já ter cobrado.",
    next: "Corrija a integração, teste com uma mensagem e só então reenvie o resto. Descartar não estorna.",
  },
  ChargeOutcomeUnknownException: {
    title: "A cobrança ficou sem resposta",
    what: "O provedor recebeu a chamada e não respondeu em nenhuma das tentativas. Não dá para saber daqui se ele cobrou.",
    next: "Confirme que ele voltou e reenvie. Descartar não estorna.",
  },
  ProviderUnavailableException: {
    title: "O provedor ficou fora do ar por tempo demais",
    what: "As tentativas automáticas acabaram antes de ele voltar. Nada foi cobrado.",
    next: "Confirme que ele voltou e reenvie.",
  },
  NpgsqlException: {
    title: "O banco ficou fora do ar por tempo demais",
    what: "As tentativas automáticas acabaram antes de ele voltar.",
    next: "Confirme que o banco responde e reenvie.",
  },
  UnknownMessageType: {
    title: "Mensagem de um tipo desconhecido",
    what: "Chegou a uma fila em que ninguém sabe tratar esse tipo.",
    next: "Abra a mensagem e descubra quem publicou. Reenviar só adianta depois que o worker conhecer o tipo.",
  },
  SerializationException: {
    title: "Mensagem que não dá para ler",
    what: "O corpo não é o que o worker espera.",
    next: "Reenviar vai falhar igual. Abra a mensagem e, se não for de um pedido real, descarte.",
  },
};

export const guidance = (errorType: string): Guidance =>
  known[errorType] ?? {
    title: errorType,
    what: "Não há orientação escrita para este erro.",
    next: "Abra uma mensagem e veja o erro e o stack. Corrigida a causa, teste com uma e reenvie o resto.",
  };

export const discardReasons: Record<DiscardReason, string> = {
  solvedElsewhere: "Resolvido por fora",
  testData: "Dados de teste",
  noLongerNeeded: "Não é mais necessário",
  invalidMessage: "Mensagem inválida",
};

/** Why an action did not go through. No answer is not the same as "it was not done". */
export const refusal = (error: Error) =>
  error instanceof Conflict
    ? "A situação mudou desde a última leitura. Confira a lista e tente de novo."
    : "O console não confirmou o pedido, e ele pode ter sido registrado. Confira o histórico antes de repetir.";
