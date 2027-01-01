import type { Condition, Status } from "../api";
import { stageNames, stageState } from "../text/conditions";
import { Mark } from "./Mark";
import css from "./Stages.module.css";

/** The path of an order, left to right. Numbers the broker could not give are a dash, never a zero. */
export function Stages({ status }: { status?: Status }) {
  return (
    <ol className={css.stages}>
      {Object.entries(stageNames).map(([service, name]) => {
        const stage = status?.stages.find((candidate) => candidate.service === service);
        return (
          <li key={service}>
            <h2>
              {name} <code translate="no">{service}</code>
            </h2>
            <p className={css.numbers}>
              {service === "order-api" ? (
                <>
                  eventos a enviar <b>{status?.orders?.eventsToSend ?? "–"}</b>
                </>
              ) : (
                <>
                  na fila <b>{stage?.ready ?? "–"}</b> · com o worker <b>{stage?.inProgress ?? "–"}</b>
                </>
              )}
            </p>
            <State
              condition={status?.conditions.find(({ subject }) => subject === service || subject === stage?.queue)}
            />
          </li>
        );
      })}
    </ol>
  );
}

const State = ({ condition }: { condition?: Condition }) =>
  condition && (
    <p className={css.state}>
      <Mark severity={condition.severity} /> {stageState(condition)}
    </p>
  );
