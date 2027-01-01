import { useEffect, useId, useRef } from "react";
import type { FailureGroup, Resend } from "../api";
import { clock, count, money } from "../text/format";
import { consequences } from "../text/resends";
import css from "./ResendDialog.module.css";

interface Props {
  /** As it was when the dialog opened. The numbers must not change while somebody reads them. */
  group: FailureGroup;
  last?: Resend;
  now: string;
  confirm: () => void;
  close: () => void;
}

export function ResendDialog({ group, last, now, confirm, close }: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const title = useId();
  const amount = count(group.open, "mensagem", "mensagens");

  useEffect(() => dialog.current?.showModal(), []);

  return (
    <dialog ref={dialog} className={css.dialog} aria-labelledby={title} onClose={close}>
      <h2 id={title}>
        Reenviar {amount} para <span translate="no">{group.queue}</span>?
      </h2>
      {group.amount > 0 && <p>Somam {money(group.amount)}.</p>}
      <p>{consequences(group)}</p>
      {last && last.failedAgain > 0 && (
        <p className={css.warning}>
          O último reenvio, das {clock(last.requestedAt, now)}, voltou a falhar. Se nada mudou desde então, estas também
          vão falhar.
        </p>
      )}
      <form method="dialog">
        {/* Focus starts here, so that pressing Enter twice does not send anything. */}
        <button type="submit">Voltar</button>
        <button
          type="button"
          className="main"
          onClick={() => {
            // Closed by the browser and not just taken off the page, so the focus goes back to where it was.
            dialog.current?.close();
            confirm();
          }}
        >
          Reenviar {amount}
        </button>
      </form>
    </dialog>
  );
}
