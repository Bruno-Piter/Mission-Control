import { useQuery } from "@tanstack/react-query";
import { getOrder, NotFound, type OrderStory } from "../api";
import { money, shortId } from "../text/format";
import { standing } from "../text/story";
import { closeOrder, go, type Place } from "../usePlace";
import css from "./OrderPanel.module.css";
import { Story } from "./Story";

interface Props {
  id: string;
  /** What it was opened from. */
  place: Place;
  now: string;
}

export function OrderPanel({ id, place, now }: Props) {
  const { data: order, error } = useQuery({
    queryKey: ["order", id],
    queryFn: ({ signal }) => getOrder(id, signal),
    refetchInterval: 2_000,
  });

  return (
    <>
      <button type="button" className={`link ${place.queue ? "" : css.close}`} onClick={closeOrder}>
        {place.message ? "Voltar à mensagem" : place.queue ? "Voltar ao grupo" : "Fechar"}
      </button>
      <h2 className={css.title}>
        Pedido <code translate="no">{shortId(id)}</code>
      </h2>
      {order && <Order order={order} from={place.message} now={now} />}
      {error && !order && (
        <p>
          {error instanceof NotFound
            ? "Nenhum pedido tem este número."
            : "A order-api não responde. O pedido aparece aqui assim que ela voltar."}
        </p>
      )}
    </>
  );
}

function Order({ order, from, now }: { order: OrderStory; from?: string; now: string }) {
  const failure = order.events.findLast((event) => event.failure)?.failure;

  return (
    <>
      <p className={css.facts}>
        {order.customerId} · {money(order.amount)} · {standing[order.status]}
        <br />
        <code translate="no">{order.id}</code>
      </p>
      <Story events={order.events} now={now} />
      <p className={css.links}>
        {failure && failure.id !== from && (
          <button
            type="button"
            className="link"
            onClick={() => go({ queue: failure.queue, error: failure.errorType, message: failure.id })}
          >
            Ver a falha
          </button>
        )}
        {order.trace && (
          <a href={order.trace} target="_blank" rel="noreferrer">
            Abrir o trace no Jaeger
          </a>
        )}
      </p>
    </>
  );
}
