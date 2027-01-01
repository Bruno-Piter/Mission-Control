import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import {
  type DiscardReason,
  discardGroup,
  type FailureGroup,
  type GroupKey,
  getMessages,
  type Resend,
  resendGroup,
  type Status,
  stopResend,
} from "../api";
import { guidance, refusal } from "../text/errors";
import { clock, count, figure, isAfter, money, shortId } from "../text/format";
import { oldCharge, progress, result } from "../text/resends";
import { useAction } from "../useAction";
import { go, placeOf } from "../usePlace";
import { Action } from "./Action";
import { DiscardButton } from "./DiscardButton";
import { Discarded } from "./Discarded";
import css from "./GroupPanel.module.css";
import { sameGroup } from "./GroupTable";
import { Link, Row } from "./Link";
import { ResendDialog } from "./ResendDialog";

interface Props {
  selected: GroupKey;
  /** False when it is only here because nobody chose one. */
  opened: boolean;
  status: Status;
  lost: boolean;
}

export function GroupPanel({ selected, opened, status, lost }: Props) {
  const group = status.groups?.find((candidate) => sameGroup(candidate, selected));
  const resend = status.history?.resends.find((candidate) => sameGroup(candidate, selected));
  const discard = status.history?.discards.find((candidate) => sameGroup(candidate, selected) && !candidate.restoredAt);
  const discardIsNews = discard && (!group || isAfter(discard.discardedAt, group.lastFailedAt));
  const { title, what, next } = guidance(selected.errorType);
  const settled = status.groups !== null && !group;

  return (
    <>
      <h2 className={css.title}>{title}</h2>
      <p className={css.where}>
        <code translate="no">{selected.queue}</code> <code translate="no">{selected.errorType}</code>
      </p>
      {!settled && (
        <>
          <p>{what}</p>
          <p>{next}</p>
        </>
      )}
      {group && (
        <p className={css.facts}>
          {group.open > 0 && `${count(group.open, "aberta", "abertas")} · ${money(group.amount)} · `}
          {group.resent > 0 && `${figure(group.resent)} a caminho · `}
          desde {clock(group.firstFailedAt, status.at)}
        </p>
      )}
      {settled && <p>Nenhuma falha aberta neste grupo.</p>}

      {resend && !resend.finishedAt && <Progress resend={resend} lost={lost} />}
      {group && group.open > 0 && (!resend || resend.finishedAt) && (
        <Actions group={group} last={resend} status={status} lost={lost} />
      )}
      {/* Busy until there is a result for all of them, or each one of them would be read aloud. */}
      <p role="status" className="result" aria-busy={resend && resend.sent > resend.done + resend.failedAgain}>
        {resend?.finishedAt && result(resend, status.at)}
      </p>
      <div role="status" className="result">
        {discardIsNews && <Discarded key={discard.id} discard={discard} now={status.at} lost={lost} />}
      </div>

      {group && <Messages group={group} now={status.at} />}
      {settled && opened && (
        <Link to={{}} className={`link ${css.close}`}>
          Fechar
        </Link>
      )}
    </>
  );
}

interface ActionsProps {
  group: FailureGroup;
  last?: Resend;
  status: Status;
  lost: boolean;
}

function Actions({ group, last, status, lost }: ActionsProps) {
  const [asking, setAsking] = useState<FailureGroup>();
  const resend = useAction(({ of, limit }: { of: FailureGroup; limit?: number }) => resendGroup(of, limit));
  const discard = useAction(({ of, reason }: { of: FailureGroup; reason: DiscardReason }) => discardGroup(of, reason));

  const brokerDown = status.conditions.some(({ kind }) => kind === "brokerDown");
  const busy =
    lost ||
    resend.isPending ||
    discard.isPending ||
    unseen(resend.data, status.history?.resends) ||
    unseen(discard.data, status.history?.discards);
  const tested =
    last !== undefined && last.done > 0 && last.failedAgain === 0 && isAfter(last.requestedAt, group.lastFailedAt);
  // The filled button is the next step. That is "everything" only after one of them went through and
  // nothing else failed since, and it is none of them while a resend cannot work.
  const everything = tested || group.open === 1;
  const filled = tested || !guidance(group.errorType).resendFails;
  // Only the error of the most recent action.
  const { error } = resend.submittedAt > discard.submittedAt ? resend : discard;

  const send = (of: FailureGroup, limit?: number) => {
    setAsking(undefined);
    // What was only shown is now being worked on, so it stays open when it is settled.
    go(placeOf(group));
    resend.mutate({ of, limit });
  };

  const warning = oldCharge(group.queue, group.firstFailedAt, status.at);

  return (
    <>
      {/* Here and not only in the dialog, because a test with one goes out without any question. */}
      {warning && <p className="warning">{warning}</p>}
      <div className={css.actions}>
        {group.open > 1 && (
          <Action
            className={filled && !everything ? "main" : ""}
            off={busy || brokerDown}
            onClick={() => send(group, 1)}
          >
            Reenviar 1 para testar
          </Action>
        )}
        <Action
          className={filled && everything ? "main" : ""}
          off={busy || brokerDown}
          onClick={() => (group.open === 1 ? send(group) : setAsking(group))}
        >
          Reenviar {count(group.open, "mensagem", "mensagens")}
        </Action>
        <DiscardButton
          target={group}
          question={({ open }) => `Por que descartar ${count(open, "mensagem", "mensagens")}?`}
          off={busy}
          discard={(of, reason) => {
            go(placeOf(group));
            discard.mutate({ of, reason });
          }}
        />
      </div>
      {brokerDown && <p>Reenviar depende do RabbitMQ, que não responde agora.</p>}
      {error && (
        <p role="alert" className="result">
          {refusal(error)}
        </p>
      )}
      {asking && (
        <ResendDialog
          group={asking}
          last={last}
          now={status.at}
          off={busy || brokerDown}
          confirm={() => send(asking)}
          close={() => setAsking(undefined)}
        />
      )}
    </>
  );
}

/** The sample is from before this was accepted. Ids grow with time, so a later one also proves that it is newer. */
const unseen = (accepted?: { id: string }, listed: { id: string }[] = []) =>
  accepted !== undefined && !listed.some(({ id }) => id >= accepted.id);

function Progress({ resend, lost }: { resend: Resend; lost: boolean }) {
  const stop = useAction(() => stopResend(resend.id));
  const { sent, refused, skipped, requested } = resend;

  return (
    <div className={css.progress}>
      <p id={resend.id}>{progress(resend)}</p>
      <progress value={sent + refused + skipped} max={requested} aria-labelledby={resend.id} />
      <Action off={lost || stop.isPending || stop.isSuccess} onClick={() => stop.mutate()}>
        Parar
      </Action>
      {stop.error && <p role="alert">{refusal(stop.error)}</p>}
    </div>
  );
}

function Messages({ group, now }: { group: FailureGroup; now: string }) {
  const { data, error } = useQuery({
    queryKey: ["messages", group.queue, group.errorType],
    queryFn: ({ signal }) => getMessages(group, signal),
    refetchInterval: 2_000,
  });
  if (!data) return error && <p>O console não conseguiu ler as mensagens e continua tentando.</p>;

  return (
    <table className={css.messages}>
      <caption>
        {data.total > data.messages.length
          ? `As ${data.messages.length} mais antigas de ${figure(data.total)} mensagens`
          : "Mensagens, da mais antiga para a mais nova"}
      </caption>
      <thead>
        <tr>
          <th scope="col">Pedido</th>
          <th scope="col">Valor</th>
          <th scope="col">Falhou</th>
          <th scope="col">Última</th>
        </tr>
      </thead>
      <tbody>
        {data.messages.map((message) => (
          <Row key={message.id} to={placeOf(group, message.id)}>
            <th scope="row">
              <Link to={placeOf(group, message.id)}>
                {message.orderId ? <code translate="no">{shortId(message.orderId)}</code> : "sem pedido"}
              </Link>
            </th>
            <td>{message.amount === null ? "–" : money(message.amount)}</td>
            <td>{message.status === "resent" ? "a caminho" : count(message.timesFailed, "vez", "vezes")}</td>
            <td>{clock(message.lastFailedAt, now)}</td>
          </Row>
        ))}
      </tbody>
    </table>
  );
}
