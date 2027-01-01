import { useQuery } from "@tanstack/react-query";
import { getOrder, NotFound, type OrderStory } from "../api";
import { money, shortId } from "../text/format";
import { standing } from "../text/story";
import { type Place, placeOf } from "../usePlace";
import { Link } from "./Link";
import css from "./OrderPanel.module.css";
import { Story } from "./Story";

interface Props {
  id: string;
  /** What it was opened from. */
  place: Place;
  now: string;
}

/** Lists only show the end of a number, so that is what somebody may try first. */
const unknown = (id: string) =>
  id.length === 36 ? "Nenhum pedido tem este número." : "Use o número inteiro do pedido, com 36 caracteres.";

export function OrderPanel({ id, place, now }: Props) {
  const { data: order, error } = useQuery({
    queryKey: ["order", id],
    queryFn: ({ signal }) => getOrder(id, signal),
    refetchInterval: 2_000,
  });

  return (
    <>
      <Link to={{ ...place, order: undefined }} className={`link ${place.queue ? "" : css.close}`}>
        {place.message ? "Voltar à mensagem" : place.queue ? "Voltar ao grupo" : "Fechar"}
      </Link>
      <h2 className={css.title}>
        Pedido <code translate="no">{shortId(id)}</code>
      </h2>
      {order && <Order order={order} from={place.message} now={now} />}
      {error && !order && (
        <p>
          {error instanceof NotFound ? unknown(id) : "Não deu para ler o pedido agora. Ele aparece aqui assim que der."}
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
          <Link to={placeOf(failure, failure.id)} className="link">
            Ver a falha
          </Link>
        )}
        {order.trace && (
          <a href={order.trace} target="_blank" rel="noreferrer" className="link">
            Abrir o trace no Jaeger
          </a>
        )}
      </p>
    </>
  );
}
