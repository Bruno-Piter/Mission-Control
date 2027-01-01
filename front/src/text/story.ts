import type { DiscardReason, FailureDetail } from "../api";
import { discardReasons } from "./errors";

type Event = FailureDetail["events"][number];

/** What happened to one message, one line for each time something did. */
export function story({ events }: FailureDetail) {
  let failures = 0;
  return events.map((event) => {
    if (event.kind === "failed") failures++;
    return { at: event.at, text: line(event, failures) };
  });
}

function line({ kind, detail }: Event, failures: number) {
  switch (kind) {
    case "failed":
      return failures === 1 ? "Falhou" : `Voltou a falhar, ${failures}ª vez`;
    case "resent":
      return "Devolvida à fila";
    case "done":
      return "Concluída";
    case "discarded":
      return `Descartada: ${discardReasons[detail as DiscardReason].toLowerCase()}`;
    case "restored":
      return "Restaurada";
  }
}
