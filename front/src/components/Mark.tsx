import type { Severity } from "../api";
import css from "./Mark.module.css";

const shapes = {
  fault: <path d="M1 1h8v8H1z" />,
  caution: <path d="M5 .8 9.6 9H.4z" />,
  active: (
    <path d="M5 1a4 4 0 0 1 0 8zM5 .5a4.5 4.5 0 1 0 0 9 4.5 4.5 0 0 0 0-9m0 1a3.5 3.5 0 1 1 0 7 3.5 3.5 0 0 1 0-7" />
  ),
};

/** Each state has its own shape, and the words next to it say the same, for whoever cannot tell the colours apart. */
export const Mark = ({ severity }: { severity: Severity }) => (
  <svg className={css[severity]} viewBox="0 0 10 10" aria-hidden="true">
    {shapes[severity]}
  </svg>
);
