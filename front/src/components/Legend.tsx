import css from "./Legend.module.css";
import { Mark } from "./Mark";

/** Fills the detail while there is nothing to open. */
export const Legend = () => (
  <>
    <h2 className={css.title}>Como ler esta tela</h2>
    <ul className={css.legend}>
      <li>
        <Mark severity="fault" /> Falha: não passa sozinha, alguém precisa agir.
      </li>
      <li>
        <Mark severity="caution" /> Atenção: passa sozinha, basta acompanhar.
      </li>
      <li>
        <Mark severity="active" /> Em curso: mensagens voltando para a fila.
      </li>
    </ul>
  </>
);
