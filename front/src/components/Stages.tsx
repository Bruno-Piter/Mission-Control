import type { Condition, Status } from "../api";
import { stageNames, stageState } from "../text/conditions";
import { figure } from "../text/format";
import { Mark } from "./Mark";
import css from "./Stages.module.css";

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
                  eventos a enviar <b>{figure(status?.orders?.eventsToSend)}</b>
                </>
              ) : (
                <>
                  na fila <b>{figure(stage?.ready)}</b> · com o worker <b>{figure(stage?.inProgress)}</b>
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
