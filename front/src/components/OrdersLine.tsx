import { Fragment } from "react";
import type { OrdersLine as Orders } from "../api";
import { figure } from "../text/format";
import css from "./OrdersLine.module.css";

/** Every accepted order is in exactly one of these, so it always adds up. */
export function OrdersLine({ orders }: { orders?: Orders | null }) {
  if (orders === null) return <p className={css.line}>Sem contagem de pedidos agora.</p>;

  const parts: [string, number | null | undefined][] = [
    ["cobrados", orders?.charged],
    ["recusados", orders?.declined],
    ["em falha", orders?.failing],
    ["esperando", orders?.waiting],
  ];
  if (orders && orders.discarded !== 0) parts.splice(3, 0, ["descartados", orders.discarded]);

  return (
    <p className={css.line}>
      Aceitos <b>{figure(orders?.accepted)}</b>
      {parts.map(([name, amount], index) => (
        <Fragment key={name}>
          {" "}
          <span>
            {index === 0 ? "=" : "+"} {name} <b>{figure(amount)}</b>
          </span>
        </Fragment>
      ))}
    </p>
  );
}
