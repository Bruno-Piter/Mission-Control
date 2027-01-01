import type { OrderEvent } from "../api";
import { clock } from "../text/format";
import { story } from "../text/story";
import css from "./Story.module.css";

export const Story = ({ events, now }: { events: OrderEvent[]; now: string }) => (
  <ol className={css.story} aria-live="polite">
    {story(events).map(({ at, text }) => (
      <li key={`${at} ${text}`}>
        <time dateTime={at}>{clock(at, now)}</time> {text}
      </li>
    ))}
  </ol>
);
