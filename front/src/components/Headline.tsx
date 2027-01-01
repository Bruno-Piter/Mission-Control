import { useState } from "react";
import type { Status } from "../api";
import { label } from "../text/conditions";
import type { Situation } from "../text/situation";
import css from "./Headline.module.css";
import { Link } from "./Link";
import { Mark } from "./Mark";

interface Props {
  situation: Situation;
  status?: Status;
  retry: () => void;
}

export function Headline({ situation, status, retry }: Props) {
  const { lamp, word, sentence, detail, command, order } = situation;
  const others = lamp === "lost" ? [] : (status?.conditions.slice(1) ?? []);

  return (
    <div className={css.headline}>
      <span className={`${css.lamp} ${css[lamp]}`}>{word}</span>
      <div className={css.what}>
        {/* Read aloud when it changes, so the time that ticks every second stays out of it. */}
        <div role="status">
          <h1>{sentence}</h1>
        </div>
        <p>{detail}</p>
      </div>
      <div className={css.side}>
        {lamp === "lost" && (
          <button type="button" onClick={retry}>
            Tentar agora
          </button>
        )}
        {command && <Command key={command} text={command} />}
        {order && (
          <Link to={{ order }} className="link">
            {status?.conditions[0]?.count === 1 ? "Abrir o pedido" : "Abrir o mais antigo"}
          </Link>
        )}
        {others.length > 0 && (
          <ul aria-label="Também agora">
            {others.map(({ kind, subject, count, severity }) => (
              <li key={`${kind} ${subject}`}>
                <Mark severity={severity} /> {label(kind, subject, count)}
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  );
}

function Command({ text }: { text: string }) {
  const [copied, setCopied] = useState(false);
  const copy = () => navigator.clipboard.writeText(text).then(() => setCopied(true));

  return (
    <p className={css.command}>
      <code translate="no">{text}</code>
      <button type="button" className="link" onClick={copy}>
        {copied ? "Copiado" : "Copiar"}
      </button>
    </p>
  );
}
