import type { ReactNode } from "react";
import type { Severity, Status } from "../api";
import { label, lasted } from "../text/conditions";
import { clock } from "../text/format";
import { messages } from "../text/queues";
import { outcome } from "../text/resends";
import { Discarded } from "./Discarded";
import css from "./History.module.css";
import { Mark } from "./Mark";

interface Entry {
  key: string;
  at: string;
  severity?: Severity;
  text: ReactNode;
}

/** As many of each kind as admin-api sends, `HistorySize` there. */
const LATEST = 20;

/** What happened and what was done about it, in one list. */
export function History({ status, lost }: { status: Status; lost: boolean }) {
  if (!status.history) return <p className={css.empty}>Sem leitura do histórico enquanto o PostgreSQL não responde.</p>;

  const { occurrences, resends, discards } = status.history;
  const entries: Entry[] = [
    ...occurrences.map((past) => ({
      key: `${past.kind} ${past.subject} ${past.startedAt}`,
      at: past.startedAt,
      severity: past.severity,
      text: `${label(past.kind, past.subject, past.count)}. ${lasted(past)}.`,
    })),
    ...resends.map((resend) => ({
      key: resend.id,
      at: resend.requestedAt,
      text: `Reenvio de ${messages(resend.queue, resend.requested)}: ${outcome(resend) || "nada saiu ainda"}.`,
    })),
    ...discards.map((discard) => ({
      key: discard.id,
      at: discard.discardedAt,
      text: <Discarded discard={discard} now={status.at} lost={lost} />,
    })),
  ].sort((one, other) => Date.parse(other.at) - Date.parse(one.at));

  if (entries.length === 0) return <p className={css.empty}>Nada aconteceu ainda.</p>;

  return (
    <>
      <ol className={css.history}>
        {entries.map(({ key, at, severity, text }) => (
          <li key={key}>
            <time dateTime={at}>{clock(at, status.at)}</time>
            <span className={css.mark}>{severity && <Mark severity={severity} />}</span>
            <div>{text}</div>
          </li>
        ))}
      </ol>
      {[occurrences, resends, discards].some(({ length }) => length >= LATEST) && (
        <p className={css.cut}>Só os {LATEST} mais recentes de cada tipo.</p>
      )}
    </>
  );
}
