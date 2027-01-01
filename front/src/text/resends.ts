import type { FailureGroup, Resend } from "../api";
import { count } from "./format";

const many = (amount: number, one: string, other: string) => (amount > 0 ? [count(amount, one, other)] : []);

/** What became of each message, and never "sent successfully": back in the queue is not done yet. */
export function outcome(resend: Resend) {
  const { sent, done, failedAgain, refused, skipped, stopped } = resend;
  const unknown = sent - done - failedAgain;

  return [
    ...many(sent, "devolvida à fila", "devolvidas à fila"),
    ...many(done, "concluída", "concluídas"),
    ...many(failedAgain, "voltou a falhar", "voltaram a falhar"),
    ...many(unknown, "sem resultado ainda", "sem resultado ainda"),
    ...many(refused, "recusada pelo RabbitMQ e continua aberta", "recusadas pelo RabbitMQ e continuam abertas"),
    ...many(skipped, "já tinha saído da lista", "já tinham saído da lista"),
    ...many(stopped, "não saiu, o reenvio foi parado", "não saíram, o reenvio foi parado"),
  ].join(", ");
}

export function consequences(group: FailureGroup) {
  const charges = group.queue === "billing-ordercreated";
  return [
    charges && "Se algum pedido já foi cobrado, o provedor reconhece o número dele e não cobra de novo.",
    "Não dá para desfazer; dá para parar no meio.",
  ]
    .filter(Boolean)
    .join(" ");
}
