import { clock, dated } from "../text/format";
import { go, usePlace } from "../usePlace";
import css from "./TopBar.module.css";

/** Says when the numbers are from, which stays true when they stop coming. */
export function TopBar({ at, lost }: { at?: string; lost: boolean }) {
  const place = usePlace();

  return (
    <header className={css.bar}>
      <strong>Mission Control</strong>
      <form className={css.open} action={(form) => go({ ...place, order: String(form.get("order")).trim() })}>
        <label htmlFor="order">Pedido</label>
        <input id="order" name="order" required autoComplete="off" spellCheck={false} />
        <button type="submit">Abrir</button>
      </form>
      <span className={css.at}>{at ? `dados de ${lost ? dated(at) : clock(at, at)}` : "sem dados ainda"}</span>
    </header>
  );
}
