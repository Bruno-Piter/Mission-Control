import type { FailureGroup, GroupKey } from "../api";
import { guidance } from "../text/errors";
import { clock, money } from "../text/format";
import { go } from "../usePlace";
import css from "./GroupTable.module.css";
import { Mark } from "./Mark";

interface Props {
  groups: FailureGroup[];
  selected?: GroupKey;
  now: string;
}

/** Oldest first and always in the same order, so a row never moves under the cursor. */
export function GroupTable({ groups, selected, now }: Props) {
  // One that was settled while open stays until the person leaves it. Otherwise the row would
  // vanish with the focus on it, along with the result of what was just done.
  const settled = selected && !groups.some((group) => sameGroup(group, selected)) ? selected : undefined;

  if (groups.length === 0 && !settled) return <p className={css.empty}>Nenhuma falha aberta.</p>;

  return (
    <table className={css.groups}>
      <thead>
        <tr>
          <th scope="col">Erro</th>
          <th scope="col">Qtd</th>
          <th scope="col">Desde</th>
          <th scope="col" className={css.extra}>
            Última
          </th>
          <th scope="col" className={css.extra}>
            Valor
          </th>
        </tr>
      </thead>
      <tbody>
        {groups.map((group) => (
          <tr key={`${group.queue} ${group.errorType}`} aria-current={sameGroup(group, selected) || undefined}>
            <th scope="row">
              <Name of={group} severity={group.open > 0 ? "fault" : "active"} />
              <code translate="no">{group.queue}</code>
              {group.resent > 0 && <small>{group.resent} a caminho</small>}
            </th>
            <td>{group.open}</td>
            <td>{clock(group.firstFailedAt, now)}</td>
            <td className={css.extra}>{clock(group.lastFailedAt, now)}</td>
            <td className={css.extra}>{money(group.amount)}</td>
          </tr>
        ))}
        {settled && (
          <tr aria-current>
            <th scope="row">
              <Name of={settled} />
              <code translate="no">{settled.queue}</code>
            </th>
            <td colSpan={4}>sem falhas abertas</td>
          </tr>
        )}
      </tbody>
    </table>
  );
}

const Name = ({ of: { queue, errorType }, severity }: { of: GroupKey; severity?: "fault" | "active" }) => (
  <button type="button" onClick={() => go({ queue, error: errorType })}>
    <span>{severity && <Mark severity={severity} />}</span>
    {guidance(errorType).title}
  </button>
);

export const sameGroup = (one: GroupKey, other?: GroupKey) =>
  one.queue === other?.queue && one.errorType === other.errorType;
