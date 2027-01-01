import { useEffect, useId, useRef } from "react";
import type { FailureGroup, Resend } from "../api";
import { count, money, when } from "../text/format";
import { consequences } from "../text/resends";
import { Action } from "./Action";
import css from "./ResendDialog.module.css";

interface Props {
  /** As it was when the dialog opened. The numbers must not change while somebody reads them. */
  group: FailureGroup;
  last?: Resend;
  now: string;
  /** The broker can go away while it is open. */
  off: boolean;
  confirm: () => void;
  close: () => void;
}

export function ResendDialog({ group, last, now, off, confirm, close }: Props) {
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
      <p>{consequences(group, now)}</p>
      {last && last.failedAgain > 0 && (
        <p className={css.warning}>
          O último reenvio, pedido {when(last.requestedAt, now)}, voltou a falhar. Se nada mudou desde então, estas
          também vão falhar.
        </p>
      )}
      <form method="dialog">
        {/* Focus starts here, so that pressing Enter twice does not send anything. */}
        <button type="submit">Voltar</button>
        <Action
          className="main"
          off={off}
          onClick={() => {
            // Only the browser closing it gives the focus back to where it was.
            dialog.current?.close();
            confirm();
          }}
        >
          Reenviar {amount}
        </Action>
      </form>
    </dialog>
  );
}
