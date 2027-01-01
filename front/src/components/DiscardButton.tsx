import { useRef, useState } from "react";
import type { DiscardReason } from "../api";
import { discardReasons } from "../text/errors";
import { Action } from "./Action";
import css from "./DiscardButton.module.css";

interface Props<Target> {
  target: Target;
  question: (target: Target) => string;
  off: boolean;
  discard: (target: Target, reason: DiscardReason) => void;
}

/** Only asks why. A discard can be undone, so there is nothing to confirm. */
export function DiscardButton<Target>({ target, question, off, discard }: Props<Target>) {
  // As it was when the question was asked. What failed while the person was choosing stays out.
  const [asking, setAsking] = useState<Target>();
  const button = useRef<HTMLButtonElement>(null);

  return (
    <>
      <Action
        ref={button}
        off={off}
        aria-expanded={asking !== undefined}
        onClick={() => setAsking(asking === undefined ? target : undefined)}
      >
        Descartar
      </Action>
      {asking !== undefined && (
        <fieldset ref={show} className={css.reasons}>
          <legend>{question(asking)}</legend>
          {Object.entries(discardReasons).map(([reason, text]) => (
            <Action
              key={reason}
              className="link"
              off={off}
              onClick={() => {
                // The reasons go away, and the focus with them.
                button.current?.focus();
                setAsking(undefined);
                discard(asking, reason as DiscardReason);
              }}
            >
              {text}
            </Action>
          ))}
        </fieldset>
      )}
    </>
  );
}

/** On a small screen the answers would be below what is visible. */
const show = (reasons: HTMLFieldSetElement | null) => reasons?.scrollIntoView({ block: "nearest" });
