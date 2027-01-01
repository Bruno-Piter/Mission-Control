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

const CHARGES = "billing-ordercreated";
const A_DAY = 24 * 60 * 60 * 1000;

/** The provider forgets the number of an order after a while, and would then charge it as a new one. */
export const oldCharge = (queue: string, firstFailedAt: string, now: string) =>
  queue === CHARGES && Date.parse(now) - Date.parse(firstFailedAt) > A_DAY
    ? "Cobrança com mais de um dia: o provedor pode não reconhecer mais o número do pedido. Confira o extrato dele antes de reenviar."
    : undefined;

export function consequences({ queue, firstFailedAt }: FailureGroup, now: string) {
  return [
    queue === CHARGES &&
      "Se algum pedido já foi cobrado, o provedor não cobra de novo enquanto reconhecer o número dele, em geral por um dia.",
    oldCharge(queue, firstFailedAt, now),
    "Não dá para desfazer; dá para parar no meio.",
  ]
    .filter(Boolean)
    .join(" ");
}
