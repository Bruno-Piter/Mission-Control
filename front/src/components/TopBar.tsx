import { clock } from "../text/format";
import css from "./TopBar.module.css";

/** Says when the numbers are from, which stays true when they stop coming. */
export const TopBar = ({ at }: { at?: string }) => (
  <div className={css.bar}>
    <strong>Mission Control</strong>
    <span className={css.note}>demonstração local</span>
    <span className={css.at}>{at ? `dados de ${clock(at, at)}` : "sem dados ainda"}</span>
  </div>
);
