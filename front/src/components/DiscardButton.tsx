import { useState } from "react";
import type { DiscardReason } from "../api";
import { discardReasons } from "../text/errors";
import css from "./DiscardButton.module.css";

interface Props<Target> {
  target: Target;
  question: (target: Target) => string;
  disabled: boolean;
  discard: (target: Target, reason: DiscardReason) => void;
}

/** Asks for the reason and not for a confirmation, because a discard can be undone. */
export function DiscardButton<Target>({ target, question, disabled, discard }: Props<Target>) {
  // As it was when the question was asked. What failed while the person was choosing stays out.
  const [asking, setAsking] = useState<Target>();

  return (
    <>
      <button
        type="button"
        disabled={disabled}
        aria-expanded={asking !== undefined}
        onClick={() => setAsking(asking === undefined ? target : undefined)}
      >
        Descartar
      </button>
      {asking !== undefined && (
        <fieldset className={css.reasons} disabled={disabled}>
          <legend>{question(asking)}</legend>
          {Object.entries(discardReasons).map(([reason, text]) => (
            <button
              key={reason}
              type="button"
              className="link"
              onClick={() => {
                setAsking(undefined);
                discard(asking, reason as DiscardReason);
              }}
            >
              {text}
            </button>
          ))}
        </fieldset>
      )}
    </>
  );
}
