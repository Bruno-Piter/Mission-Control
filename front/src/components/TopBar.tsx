import { clock } from "../text/format";
import { openOrder } from "../usePlace";
import css from "./TopBar.module.css";

/** Says when the numbers are from, which stays true when they stop coming. */
export const TopBar = ({ at }: { at?: string }) => (
  <header className={css.bar}>
    <strong>Mission Control</strong>
    <form className={css.open} action={(form) => openOrder(String(form.get("order")).trim())}>
      <label htmlFor="order">Pedido</label>
      <input id="order" name="order" required autoComplete="off" spellCheck={false} />
      <button type="submit">Abrir</button>
    </form>
    <span className={css.at}>{at ? `dados de ${clock(at, at)}` : "sem dados ainda"}</span>
  </header>
);
