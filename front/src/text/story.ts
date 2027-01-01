import type { DiscardReason, OrderEvent, OrderStory } from "../api";
import { discardReasons } from "./errors";
import { contentOf } from "./queues";

export const standing: Record<OrderStory["status"], string> = {
  accepted: "aceito, sem resultado da cobrança",
  charged: "cobrado, cliente ainda não avisado",
  declined: "recusado",
  notified: "cobrado, cliente avisado",
  inconsistent: "cobrado e recusado ao mesmo tempo",
};

const refusals: Record<string, string> = {
  insufficient_funds: "saldo insuficiente",
  unknown: "sem motivo informado",
};

export function story(events: OrderEvent[]) {
  // More than one message about the same order can fail, and each of them counts its own times.
  const failures = new Map<string | undefined, number>();

  return events.map((event) => {
    const message = event.failure?.id;
    if (event.kind === "failed") failures.set(message, (failures.get(message) ?? 0) + 1);
    return { at: event.at, text: line(event, failures.get(message) ?? 0) };
  });
}

function line({ kind, detail, failure }: OrderEvent, failures: number) {
  const [one, , ending] = contentOf(failure?.queue);
  const what = one.charAt(0).toUpperCase() + one.slice(1);

  switch (kind) {
    case "accepted":
      return "Pedido aceito";
    case "charged":
      return "Cobrado";
    case "declined":
      return `Recusado pelo provedor: ${refusals[detail ?? "unknown"] ?? detail}`;
    case "notified":
      return "Cliente avisado";
    case "failed":
      return failures === 1 ? `${what} falhou` : `${what} voltou a falhar, ${failures}ª vez`;
    case "resent":
      return `${what} devolvid${ending} à fila`;
    case "done":
      return `${what} concluíd${ending}`;
    case "discarded":
      return `${what} descartad${ending}: ${discardReasons[detail as DiscardReason].toLowerCase()}`;
    case "restored":
      return `${what} restaurad${ending}`;
  }
}
