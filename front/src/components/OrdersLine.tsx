import { Fragment } from "react";
import type { OrdersLine as Orders } from "../api";
import css from "./OrdersLine.module.css";

/** Every accepted order is in exactly one of these, so the sum always closes. */
export function OrdersLine({ orders }: { orders?: Orders | null }) {
  if (orders === null) return <p className={css.line}>Sem contagem de pedidos: a order-api não responde.</p>;

  const parts: [string, number | undefined][] = [
    ["cobrados", orders?.charged],
    ["recusados", orders?.declined],
    ["em falha", orders?.failing],
    ["esperando", orders?.waiting],
  ];
  if (orders?.discarded) parts.splice(3, 0, ["descartados", orders.discarded]);

  return (
    <p className={css.line}>
      Aceitos <b>{orders?.accepted ?? "–"}</b>
      {parts.map(([name, amount], index) => (
        <Fragment key={name}>
          {" "}
          <span>
            {index === 0 ? "=" : "+"} {name} <b>{amount ?? "–"}</b>
          </span>
        </Fragment>
      ))}
    </p>
  );
}
