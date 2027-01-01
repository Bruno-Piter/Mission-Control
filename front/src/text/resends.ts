import type { FailureGroup, Resend } from "../api";
import { count, figure, when } from "./format";
import { contentOf } from "./queues";

/** How far it got while it runs: "7 de 11 devolvidas à fila". */
export function progress({ queue, sent, requested }: Resend) {
  const [, , ending] = contentOf(queue);
  return `${figure(sent)} de ${figure(requested)} devolvid${ending}${requested === 1 ? "" : "s"} à fila`;
}

const many = (amount: number, one: string, other: string) => (amount > 0 ? [count(amount, one, other)] : []);

/** What became of each message. One that is back in its queue has no result yet. */
export function outcome({ queue, sent, done, failedAgain, refused, skipped, stopped }: Resend) {
  const [, , e] = contentOf(queue);
  const unknown = sent - done - failedAgain;

  return [
    ...many(sent, `devolvid${e} à fila`, `devolvid${e}s à fila`),
    ...many(done, `concluíd${e}`, `concluíd${e}s`),
    ...many(failedAgain, "voltou a falhar", "voltaram a falhar"),
    ...many(unknown, "sem resultado ainda", "sem resultado ainda"),
    ...many(
      refused,
      `recusad${e} pelo RabbitMQ e continua abert${e}`,
      `recusad${e}s pelo RabbitMQ e continuam abert${e}s`,
    ),
    ...many(skipped, "já tinha saído da lista", "já tinham saído da lista"),
    ...many(stopped, "não saiu, o reenvio foi parado", "não saíram, o reenvio foi parado"),
  ].join(", ");
}

export const result = (resend: Resend, now: string) =>
  `Reenvio pedido ${when(resend.requestedAt, now)}: ${outcome(resend)}.`;

const A_DAY = 24 * 60 * 60 * 1000;

export function consequences({ queue, firstFailedAt }: FailureGroup, now: string) {
  const charges = queue === "billing-ordercreated";
  const old = Date.parse(now) - Date.parse(firstFailedAt) > A_DAY;

  return [
    charges &&
      "Se algum pedido já foi cobrado, o provedor não cobra de novo enquanto reconhecer o número dele, em geral por um dia.",
    charges && old && "Aqui há falhas com mais de um dia: confira o extrato do provedor antes.",
    "Não dá para desfazer; dá para parar no meio.",
  ]
    .filter(Boolean)
    .join(" ");
}
