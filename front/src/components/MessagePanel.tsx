import { useQuery } from "@tanstack/react-query";
import {
  type DiscardReason,
  discardMessage,
  type FailureDetail,
  type GroupKey,
  getFailure,
  resendMessage,
  type Status,
} from "../api";
import { refusal } from "../text/errors";
import { clock, money, shortId } from "../text/format";
import { story } from "../text/story";
import { useAction } from "../useAction";
import { go } from "../usePlace";
import { DiscardButton } from "./DiscardButton";
import css from "./MessagePanel.module.css";

interface Props {
  id: string;
  group: GroupKey;
  status: Status;
  lost: boolean;
}

export function MessagePanel({ id, group, status, lost }: Props) {
  const { data: failure, isError } = useQuery({
    queryKey: ["failure", id],
    queryFn: ({ signal }) => getFailure(id, signal),
    refetchInterval: 2_000,
  });

  return (
    <>
      <button type="button" className="link" onClick={() => go({ queue: group.queue, error: group.errorType })}>
        Voltar ao grupo
      </button>
      {failure && <Message failure={failure} status={status} lost={lost} />}
      {isError && !failure && <p>O console não encontrou esta mensagem.</p>}
    </>
  );
}

function Message({ failure, status, lost }: { failure: FailureDetail; status: Status; lost: boolean }) {
  const resend = useAction(() => resendMessage(failure.id));
  const discard = useAction((reason: DiscardReason) => discardMessage(failure.id, reason));
  const brokerDown = status.conditions.some(({ kind }) => kind === "brokerDown");
  const busy = lost || resend.isPending || discard.isPending;
  const error = resend.error ?? discard.error;

  return (
    <>
      <h2 className={css.title}>
        {failure.orderId ? (
          <>
            Pedido <code translate="no">{shortId(failure.orderId)}</code>
          </>
        ) : (
          "Mensagem sem pedido"
        )}
      </h2>
      <p className={css.facts}>
        <code translate="no">{failure.messageType}</code>
        {failure.amount !== null && ` · ${money(failure.amount)}`}
      </p>

      <ol className={css.story}>
        {story(failure).map(({ at, text }) => (
          <li key={`${at} ${text}`}>
            <time dateTime={at}>{clock(at, status.at)}</time> {text}
          </li>
        ))}
      </ol>

      {(failure.status === "open" || failure.status === "resent") && (
        <div className={css.actions}>
          {failure.status === "open" && (
            <button type="button" disabled={busy || brokerDown} onClick={() => resend.mutate()}>
              Reenviar esta mensagem
            </button>
          )}
          <DiscardButton
            target={failure}
            question={() => "Por que descartar?"}
            disabled={busy}
            discard={(_, reason) => discard.mutate(reason)}
          />
        </div>
      )}
      {error && <p role="alert">{refusal(error)}</p>}

      <div className={css.raw}>
        <details open>
          <summary>Erro</summary>
          <pre lang="en">{failure.errorMessage}</pre>
        </details>
        <details>
          <summary>Corpo</summary>
          <pre translate="no">{failure.body}</pre>
        </details>
        {failure.stackTrace && (
          <details>
            <summary>Stack</summary>
            <pre translate="no">{failure.stackTrace}</pre>
          </details>
        )}
        <details>
          <summary>Headers</summary>
          <pre translate="no">
            {Object.entries(failure.headers)
              .map(([name, value]) => `${name}: ${value}`)
              .join("\n")}
          </pre>
        </details>
      </div>
    </>
  );
}
