import { useEffect, useRef } from "react";
import css from "./App.module.css";
import type { GroupKey } from "./api";
import { GroupPanel } from "./components/GroupPanel";
import { GroupTable } from "./components/GroupTable";
import { Headline } from "./components/Headline";
import { History } from "./components/History";
import { Legend } from "./components/Legend";
import { MessagePanel } from "./components/MessagePanel";
import { OrdersLine } from "./components/OrdersLine";
import { Stages } from "./components/Stages";
import { TopBar } from "./components/TopBar";
import { situation } from "./text/situation";
import { go, usePlace } from "./usePlace";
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

  const detail = useRef<HTMLElement>(null);
  useEffect(() => {
    // On a phone the detail takes the place of the list, so whoever reads with the keyboard or
    // a screen reader has to go there too. On a wide screen nothing was covered and nothing moves.
    if (place.queue && window.matchMedia("(max-width: 900px)").matches) detail.current?.focus();
  }, [place]);

  return (
    <div className={css.screen} data-open={chosen && ""}>
      <TopBar at={status?.at} />
      <Headline situation={now} status={status} retry={retry} />
      <div className={css.overview}>
        <Stages status={status} />
        <OrdersLine orders={status?.orders} />
      </div>
      <main className={css.body}>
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
          {chosen && (
            <button type="button" className={`link ${css.back}`} onClick={() => go({})}>
              Voltar à lista
            </button>
          )}
          {status && shown && place.message && (
            <MessagePanel key={place.message} id={place.message} group={shown} status={status} lost={lost} />
          )}
          {status && shown && !place.message && (
            <GroupPanel key={`${shown.queue} ${shown.errorType}`} selected={shown} status={status} lost={lost} />
          )}
          {status && !shown && <Legend />}
        </section>
      </main>
    </div>
  );
}
