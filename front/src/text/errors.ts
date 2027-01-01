import { Conflict, type DiscardReason } from "../api";

interface Guidance {
  title: string;
  what: string;
  next: string;
  /** Every time, so resending is never the next step. */
  resendFails?: boolean;
}

// The name that arrives is of the innermost error, so it depends on what is wrong with the body.
const unreadable: Guidance = {
  title: "Mensagem que não dá para ler",
  what: "O corpo não é o que o worker espera.",
  next: "Reenviar vai falhar igual. Abra a mensagem e, se não for de um pedido real, descarte.",
  resendFails: true,
};

const known: Record<string, Guidance> = {
  UnexpectedProviderAnswerException: {
    title: "O provedor respondeu fora do contrato",
    what: "A resposta chegou em um formato que a cobrança não conhece. O provedor pode já ter cobrado.",
    next: "Corrija a integração, teste com uma mensagem e só então reenvie o resto. Descartar não estorna.",
  },
  ChargeOutcomeUnknownException: {
    title: "Não se sabe se o provedor cobrou",
    what: "Nenhuma das tentativas trouxe uma resposta que diga se a cobrança foi feita.",
    next: "Confirme que ele voltou a responder e reenvie. Descartar não estorna.",
  },
  ProviderUnavailableException: {
    title: "O provedor ficou fora do ar por tempo demais",
    what: "As tentativas automáticas acabaram antes de ele voltar. A última não chegou a cobrar, mas uma anterior pode ter cobrado.",
    next: "Confirme que ele voltou e reenvie. Descartar não estorna.",
  },
  DatabaseUnavailableException: {
    title: "O banco ficou fora do ar por tempo demais",
    what: "As tentativas automáticas acabaram antes de ele voltar.",
    next: "Confirme que o banco responde e reenvie. Se for uma cobrança, descartar não estorna.",
  },
  UnknownMessageType: {
    title: "Mensagem de um tipo desconhecido",
    what: "Chegou a uma fila em que ninguém sabe tratar esse tipo.",
    next: "Abra a mensagem e descubra quem publicou. Reenviar só adianta depois que o worker conhecer o tipo.",
  },
  JsonException: unreadable,
  JsonReaderException: {
    ...unreadable,
    title: "Mensagem que não é JSON",
    what: "O corpo está vazio, cortado ou em outro formato.",
  },
  SerializationException: unreadable,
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

/** Inside a sentence. One that the console has and this page does not know yet is shown as it came. */
export const whyDiscarded = (reason: DiscardReason) => discardReasons[reason]?.toLowerCase() ?? reason;

/** Why an action did not go through. No answer is not the same as "it was not done". */
export const refusal = (error: Error) =>
  error instanceof Conflict
    ? "A situação mudou desde a última leitura. Confira a lista e tente de novo."
    : "O console não confirmou a ação, e ela pode ter sido registrada. Confira o histórico antes de repetir.";
