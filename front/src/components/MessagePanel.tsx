import { useQuery } from "@tanstack/react-query";
import {
  type DiscardReason,
  discardMessage,
  type FailureDetail,
  type GroupKey,
  getFailure,
  NotFound,
  resendMessage,
  type Status,
} from "../api";
import { refusal } from "../text/errors";
import { money, shortId } from "../text/format";
import { useAction } from "../useAction";
import { go, openOrder } from "../usePlace";
import { DiscardButton } from "./DiscardButton";
import css from "./MessagePanel.module.css";
import { Story } from "./Story";

interface Props {
  id: string;
  group: GroupKey;
  status: Status;
  lost: boolean;
}

export function MessagePanel({ id, group, status, lost }: Props) {
  const { data: failure, error } = useQuery({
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
      {error && !failure && (
        <p>
          {error instanceof NotFound
            ? "O console não tem esta mensagem."
            : "O console não conseguiu ler a mensagem e continua tentando."}
        </p>
      )}
    </>
  );
}

function Message({ failure, status, lost }: { failure: FailureDetail; status: Status; lost: boolean }) {
  const resend = useAction(() => resendMessage(failure.id));
  const discard = useAction((reason: DiscardReason) => discardMessage(failure.id, reason));
  const brokerDown = status.conditions.some(({ kind }) => kind === "brokerDown");
  const busy = lost || resend.isPending || discard.isPending;
  const error = resend.error ?? discard.error;
  const { orderId } = failure;

  return (
    <>
      <h2 className={css.title}>
        {orderId ? (
          <>
            Pedido <code translate="no">{shortId(orderId)}</code>
          </>
        ) : (
          "Mensagem sem pedido"
        )}
      </h2>
      <p className={css.facts}>
        <code translate="no">{failure.messageType}</code>
        {failure.amount !== null && ` · ${money(failure.amount)}`}
      </p>
      <Story events={failure.events.map((event) => ({ ...event, failure }))} now={status.at} />
      {orderId && (
        <button type="button" className="link" onClick={() => openOrder(orderId)}>
          Ver o pedido inteiro
        </button>
      )}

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
