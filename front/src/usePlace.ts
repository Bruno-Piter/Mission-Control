import { useMemo, useSyncExternalStore } from "react";
import type { GroupKey } from "./api";

/** What is open. It lives in the address, so a link to it can be pasted in the incident chat. */
export interface Place {
  queue?: string;
  error?: string;
  message?: string;
  /** Covers the others without closing them. */
  order?: string;
}

/** The same object until the address changes. */
export function usePlace(): Place {
  const search = useSyncExternalStore(subscribe, () => window.location.search);
  return useMemo(() => read(search), [search]);
}

export function addressOf(place: Place) {
  const search = new URLSearchParams(Object.entries(place).filter(([, value]) => value)).toString();
  return search ? `?${search}` : window.location.pathname;
}

export function go(place: Place) {
  const address = addressOf(place);
  // Going where it already is would leave presses of Back that do nothing.
  if (address === (window.location.search || window.location.pathname)) return;

  window.history.pushState(null, "", address);
  window.dispatchEvent(new PopStateEvent("popstate"));
}

export const placeOf = ({ queue, errorType }: GroupKey, message?: string): Place => ({
  queue,
  error: errorType,
  message,
});

const read = (search: string): Place => Object.fromEntries(new URLSearchParams(search));

function subscribe(changed: () => void) {
  window.addEventListener("popstate", changed);
  return () => window.removeEventListener("popstate", changed);
}
