import type { ComponentProps, MouseEvent } from "react";
import { addressOf, go, type Place } from "../usePlace";

/** Opens something in this page. It is a real link, so it can also be copied or opened in another tab. */
export const Link = ({ to, ...props }: { to: Place } & ComponentProps<"a">) => (
  <a {...props} href={addressOf(to)} onClick={(event) => follow(event, to)} />
);

/** A row that opens something wherever it is clicked. The link inside is the one for the keyboard. */
export const Row = ({ to, ...props }: { to: Place } & ComponentProps<"tr">) => (
  <tr {...props} onClick={(event) => follow(event, to)} />
);

function follow(event: MouseEvent, place: Place) {
  // With one of these the person wants another tab or window, and the browser does that by itself.
  if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
  event.preventDefault();
  go(place);
}
