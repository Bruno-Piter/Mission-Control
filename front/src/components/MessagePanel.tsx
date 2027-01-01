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
import { oldCharge, result } from "../text/resends";
import { useAction } from "../useAction";
import { placeOf } from "../usePlace";
import { Action } from "./Action";
import { DiscardButton } from "./DiscardButton";
import { Discarded } from "./Discarded";
import { Link } from "./Link";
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
      <Link to={placeOf(group)} className="link">
        Voltar ao grupo
      </Link>
      {failure && <Message failure={failure} group={group} status={status} lost={lost} />}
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

function Message({ failure, group, status, lost }: Omit<Props, "id"> & { failure: FailureDetail }) {
  // Takes the number of events at the click. More of them later means that the resend had an effect.
  const resend = useAction((_events: number) => resendMessage(failure.id));
  const discard = useAction((reason: DiscardReason) => discardMessage(failure.id, reason));
  const brokerDown = status.conditions.some(({ kind }) => kind === "brokerDown");
  const { orderId, events } = failure;

  // Once accepted it leaves in a moment, or stays because the broker refused it. Until one of the
  // two is known, it would look as if nothing had been asked.
  const sent = status.history?.resends.find(({ id }) => id === resend.data?.id);
  const stayed = sent?.finishedAt && sent.sent === 0 ? sent : undefined;
  const leaving = resend.isSuccess && !stayed && events.length === resend.variables;
  const busy = lost || resend.isPending || discard.isPending || leaving;
  // Only the error of the most recent action.
  const { error } = resend.submittedAt > discard.submittedAt ? resend : discard;
  const warning = events[0] && oldCharge(failure.queue, events[0].at, status.at);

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
      <Story events={events.map((event) => ({ ...event, failure }))} now={status.at} />
      {orderId && (
        <Link to={{ ...placeOf(group, failure.id), order: orderId }} className="link">
          Ver o pedido inteiro
        </Link>
      )}

      {failure.status === "open" && warning && <p className="warning">{warning}</p>}
      {(failure.status === "open" || failure.status === "resent") && (
        <div className={css.actions}>
          {failure.status === "open" && (
            <Action off={busy || brokerDown} onClick={() => resend.mutate(events.length)}>
              Reenviar esta mensagem
            </Action>
          )}
          <DiscardButton
            target={failure}
            question={() => "Por que descartar?"}
            off={busy}
            discard={(_, reason) => discard.mutate(reason)}
          />
        </div>
      )}
      {failure.discard && (
        <div className="result">
          <Discarded
            discard={{ ...failure.discard, left: failure.discard.count, queue: failure.queue, restoredAt: null }}
            now={status.at}
            lost={lost}
          />
        </div>
      )}
      <p role="status" className="result">
        {stayed && result(stayed, status.at)}
      </p>
      {error && (
        <p role="alert" className="result">
          {refusal(error)}
        </p>
      )}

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
