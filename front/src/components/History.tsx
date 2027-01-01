import type { ReactNode } from "react";
import { type Discard, restoreDiscard, type Severity, type Status } from "../api";
import { label, lasted } from "../text/conditions";
import { discardReasons, refusal } from "../text/errors";
import { clock } from "../text/format";
import { messages } from "../text/queues";
import { outcome } from "../text/resends";
import { useAction } from "../useAction";
import css from "./History.module.css";
import { Mark } from "./Mark";

interface Entry {
  key: string;
  at: string;
  severity?: Severity;
  text: ReactNode;
}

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
    <ol className={css.history}>
      {entries.map(({ key, at, severity, text }) => (
        <li key={key}>
          <time dateTime={at}>{clock(at, status.at)}</time>
          <span className={css.mark}>{severity && <Mark severity={severity} />}</span>
          <div>{text}</div>
        </li>
      ))}
    </ol>
  );
}

export function Discarded({ discard, now, lost }: { discard: Discard; now: string; lost: boolean }) {
  const restore = useAction(() => restoreDiscard(discard.id));
  const reason = discardReasons[discard.reason].toLowerCase();

  return (
    <>
      Descarte de {messages(discard.queue, discard.count)}: {reason}.{" "}
      {discard.restoredAt ? (
        `Desfeito às ${clock(discard.restoredAt, now)}.`
      ) : (
        <button type="button" className="link" disabled={lost || restore.isPending} onClick={() => restore.mutate()}>
          Restaurar
        </button>
      )}
      {restore.error && <p role="alert">{refusal(restore.error)}</p>}
    </>
  );
}
