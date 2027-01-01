import { useEffect, useRef } from "react";
import css from "./App.module.css";
import type { GroupKey, Status } from "./api";
import { GroupPanel } from "./components/GroupPanel";
import { GroupTable } from "./components/GroupTable";
import { Headline } from "./components/Headline";
import { History } from "./components/History";
import { Legend } from "./components/Legend";
import { MessagePanel } from "./components/MessagePanel";
import { OrderPanel } from "./components/OrderPanel";
import { OrdersLine } from "./components/OrdersLine";
import { SimulationBar } from "./components/SimulationBar";
import { Stages } from "./components/Stages";
import { TopBar } from "./components/TopBar";
import { situation } from "./text/situation";
import { go, type Place, usePlace } from "./usePlace";
import { useStatus } from "./useStatus";
import { useTab } from "./useTab";

export function App() {
  const { status, lost, retry } = useStatus();
  const place = usePlace();
  const now = situation(status, lost);
  useTab(now);

  const chosen = place.queue && place.error ? { queue: place.queue, errorType: place.error } : undefined;
  // Nobody chose anything yet: show the oldest problem instead of an empty half of the screen.
  const shown: GroupKey | undefined = chosen ?? status?.groups?.find((group) => group.open > 0);
  const opened = chosen !== undefined || place.order !== undefined;

  const detail = useRef<HTMLElement>(null);
  useEffect(() => {
    // Whoever reads with the keyboard or a screen reader goes along when what they were on is gone,
    // either replaced by the detail or, on a phone, covered by it. Otherwise nothing moves.
    const { activeElement, body } = document;
    const gone = activeElement === body || window.matchMedia("(max-width: 900px)").matches;
    if (place.order || (place.queue && gone)) detail.current?.focus();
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
              <button type="button" className={`link ${css.back}`} onClick={() => go({})}>
                Voltar à lista
              </button>
            )}
            {status && <Detail place={place} group={shown} status={status} lost={lost} />}
          </section>
        </div>
      </main>
      <SimulationBar />
    </div>
  );
}

function Detail({ place, group, ...rest }: { place: Place; group?: GroupKey; status: Status; lost: boolean }) {
  const { order, message } = place;

  if (order) return <OrderPanel key={order} id={order} place={place} now={rest.status.at} />;
  if (!group) return <Legend />;
  if (message) return <MessagePanel key={message} id={message} group={group} {...rest} />;
  return <GroupPanel key={`${group.queue} ${group.errorType}`} selected={group} {...rest} />;
}
