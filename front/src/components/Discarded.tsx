import { type Discard, restoreDiscard } from "../api";
import { refusal, whyDiscarded } from "../text/errors";
import { count, when } from "../text/format";
import { contentOf, messages } from "../text/queues";
import { useAction } from "../useAction";
import { Action } from "./Action";

interface Props {
  discard: Pick<Discard, "id" | "queue" | "count" | "left" | "reason" | "restoredAt">;
  now: string;
  lost: boolean;
}

export function Discarded({ discard, now, lost }: Props) {
  const restore = useAction(() => restoreDiscard(discard.id));
  const [, , ending] = contentOf(discard.queue);
  const gone = discard.count - discard.left;

  return (
    <>
      Descarte de {messages(discard.queue, discard.count)}: {whyDiscarded(discard.reason)}.{" "}
      {discard.restoredAt ? (
        `Desfeito ${when(discard.restoredAt, now)}.`
      ) : (
        <>
          {gone > 0 &&
            `${count(gone, `já estava a caminho e foi concluíd${ending}`, `já estavam a caminho e foram concluíd${ending}s`)}. `}
          {discard.left > 0 && (
            <Action
              className="link"
              off={lost || restore.isPending || restore.isSuccess}
              onClick={() => restore.mutate()}
            >
              {discard.left === 1 ? "Restaurar" : `Restaurar tod${ending}s`}
            </Action>
          )}
          {restore.error && <p role="alert">{refusal(restore.error)}</p>}
        </>
      )}
    </>
  );
}
