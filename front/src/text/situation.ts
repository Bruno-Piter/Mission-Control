import type { Severity, Status } from "../api";
import { calm, explain, label, missing, restart, severityNames } from "./conditions";
import { clock, dated, duration } from "./format";

export interface Situation {
  lamp: Severity | "calm" | "lost";
  /** Inside the lamp. */
  word: string;
  sentence: string;
  detail: string;
  command?: string;
  /** The order to look at first. */
  order?: string;
  /** Short enough for a browser tab. */
  title: string;
  /** Read aloud in place of a sentence that changes with every message that fails. */
  spoken?: string;
}

export function situation(status: Status | undefined, lost: boolean): Situation {
  if (lost) {
    return {
      lamp: "lost",
      word: "Sem dados",
      sentence: status ? `Sem resposta da admin-api desde ${dated(status.at)}.` : "A admin-api ainda não respondeu.",
      detail: status
        ? "O que está abaixo é dessa hora. As ações voltam quando ela responder."
        : "Ela pode estar subindo.",
      command: restart("admin-api"),
      title: "Sem dados",
    };
  }

  if (!status) return { lamp: "calm", word: "Lendo", sentence: "Lendo a situação.", detail: "", title: "" };

  const [worst] = status.conditions;
  if (!worst) {
    const unseen = missing(status);
    return unseen.length > 0
      ? {
          lamp: "calm",
          word: "Parcial",
          sentence: "Leitura incompleta.",
          detail: `Não deu para ver agora: ${unseen.join(", ")}.`,
          title: "",
        }
      : { lamp: "calm", word: "Normal", sentence: "Nada a fazer.", detail: calm(status), title: "" };
  }

  const { sentence, detail, command } = explain(worst, status);
  const since = `Desde ${clock(worst.since, status.at)} (${duration(worst.since, status.at)})`;
  return {
    lamp: worst.severity,
    word: severityNames[worst.severity],
    sentence,
    detail: detail ? `${since} · ${detail}` : since,
    command,
    order: worst.order ?? undefined,
    title: `${severityNames[worst.severity]}: ${label(worst.kind, worst.subject, worst.count)}`,
    spoken: `${severityNames[worst.severity]}: ${label(worst.kind, worst.subject)}.`,
  };
}
