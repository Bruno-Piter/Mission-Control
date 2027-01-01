import { useEffect, useRef, useState } from "react";
import css from "./App.module.css";
import type { FailureGroup, GroupKey, Status } from "./api";
import { GroupPanel } from "./components/GroupPanel";
import { GroupTable, keyOf } from "./components/GroupTable";
import { Headline } from "./components/Headline";
import { History } from "./components/History";
import { Legend } from "./components/Legend";
import { Link } from "./components/Link";
import { MessagePanel } from "./components/MessagePanel";
import { OrderPanel } from "./components/OrderPanel";
import { OrdersLine } from "./components/OrdersLine";
import { SimulationBar } from "./components/SimulationBar";
import { Stages } from "./components/Stages";
import { TopBar } from "./components/TopBar";
import { situation } from "./text/situation";
import { type Place, usePlace } from "./usePlace";
import { useStatus } from "./useStatus";
import { useTab } from "./useTab";

export function App() {
  const { status, lost, retry } = useStatus();
  const place = usePlace();
  const now = situation(status, lost);
  useTab(now);

  const chosen = place.queue && place.error ? { queue: place.queue, errorType: place.error } : undefined;
  const shown = useShown(chosen, status?.groups);
  const opened = chosen !== undefined || place.order !== undefined;

  const detail = useRef<HTMLElement>(null);
  useEffect(() => {
    const pane = detail.current;
    if (!pane) return;

    // Whoever reads with the keyboard or a screen reader goes along when what they were on is gone,
    // either replaced by the detail or, on a phone, covered by it. Otherwise nothing moves.
    const { activeElement, body } = document;
    const gone = activeElement === body || window.matchMedia("(max-width: 900px)").matches;
    if (place.order || (place.queue && gone)) pane.focus({ preventScroll: true });

    // Everything opens in the same box, which would still be scrolled to where the last one was left.
    pane.scrollTop = 0;
    if (pane.getBoundingClientRect().top < 0) pane.scrollIntoView();
  }, [place]);

  return (
    <div className={css.screen} data-open={opened ? "" : undefined}>
      <TopBar at={status?.at} />
      <main className={css.main}>
        <Headline situation={now} status={status} retry={retry} />
        <div className={css.overview}>
          <Stages status={status} />
          <OrdersLine orders={status?.orders} />
        </div>
        <div className={css.body}>
          <div className={css.lists}>
            {status && (
              <>
                <h2 className={css.heading}>Falhas</h2>
                {status.groups ? (
                  <GroupTable groups={status.groups} selected={shown} now={status.at} />
                ) : (
                  <p className={css.unknown}>Sem leitura das falhas enquanto o PostgreSQL não responde.</p>
                )}
                <h2 className={css.heading}>Histórico</h2>
                <History status={status} lost={lost} />
              </>
            )}
          </div>
          <section ref={detail} className={css.detail} tabIndex={-1} aria-label="Detalhe">
            {opened && (
              <Link to={{}} className={`link ${css.back}`}>
                Voltar à lista
              </Link>
            )}
            {status && <Detail place={place} group={shown} status={status} lost={lost} />}
          </section>
        </div>
      </main>
      <SimulationBar />
    </div>
  );
}

/**
 * Until one is chosen it is the first problem, and that one stays until nothing is failing. If it
 * followed the list, the button under the cursor could start to belong to another group.
 */
function useShown(chosen: GroupKey | undefined, groups: FailureGroup[] | null | undefined) {
  const [first, setFirst] = useState<GroupKey>();
  const next = chosen || groups?.length === 0 ? undefined : (first ?? groups?.find((group) => group.open > 0));
  if (next !== first) setFirst(next);
  return chosen ?? next;
}

function Detail({ place, group, ...rest }: { place: Place; group?: GroupKey; status: Status; lost: boolean }) {
  const { order, message } = place;

  if (order) return <OrderPanel key={order} id={order} place={place} now={rest.status.at} />;
  if (!group) return <Legend />;
  if (message) return <MessagePanel key={message} id={message} group={group} {...rest} />;
  return <GroupPanel key={keyOf(group)} selected={group} opened={place.queue !== undefined} {...rest} />;
}
