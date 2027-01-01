import type { FailureGroup, GroupKey } from "../api";
import { guidance } from "../text/errors";
import { clock, figure, money } from "../text/format";
import { placeOf } from "../usePlace";
import css from "./GroupTable.module.css";
import { Link, Row } from "./Link";
import { Mark } from "./Mark";

interface Props {
  groups: FailureGroup[];
  selected?: GroupKey;
  now: string;
}

/** Always by queue and error, which do not change, so that no row moves under the cursor. */
export function GroupTable({ groups, selected, now }: Props) {
  const rows: GroupKey[] = [...groups];
  // One that was settled while open stays until the person leaves it. Otherwise the row would
  // vanish with the focus on it, along with the result of what was just done.
  if (selected && !groups.some((group) => sameGroup(group, selected))) rows.push(selected);
  rows.sort((one, other) => keyOf(one).localeCompare(keyOf(other)));

  if (rows.length === 0) return <p className={css.empty}>Nenhuma falha aberta.</p>;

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
        {rows.map((row) => {
          const group = groups.find((candidate) => sameGroup(candidate, row));
          return (
            <Row key={keyOf(row)} to={placeOf(row)} aria-current={sameGroup(row, selected) || undefined}>
              <th scope="row">
                <Link to={placeOf(row)}>
                  <span>{group && <Mark severity={group.open > 0 ? "fault" : "active"} />}</span>
                  {guidance(row.errorType).title}
                </Link>
                <code translate="no">{row.queue}</code>{" "}
                {group && group.resent > 0 && <small>{figure(group.resent)} a caminho</small>}
              </th>
              <td>{figure(group?.open ?? 0)}</td>
              <td>{group && clock(group.firstFailedAt, now)}</td>
              <td className={css.extra}>{group && clock(group.lastFailedAt, now)}</td>
              <td className={css.extra}>{group && money(group.amount)}</td>
            </Row>
          );
        })}
      </tbody>
    </table>
  );
}

export const keyOf = ({ queue, errorType }: GroupKey) => `${queue} ${errorType}`;

export const sameGroup = (one: GroupKey, other?: GroupKey) => other !== undefined && keyOf(one) === keyOf(other);
