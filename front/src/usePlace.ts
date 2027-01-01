import { useMemo, useSyncExternalStore } from "react";

/** What is open. It lives in the address, so a link to it can be pasted in the incident chat. */
export interface Place {
  queue?: string;
  error?: string;
  message?: string;
}

/** The same object until the address changes. */
export function usePlace(): Place {
  const search = useSyncExternalStore(subscribe, () => window.location.search);
  return useMemo(() => Object.fromEntries(new URLSearchParams(search)), [search]);
}

export function go(place: Place) {
  const search = new URLSearchParams(Object.entries(place).filter(([, value]) => value)).toString();
  window.history.pushState(null, "", search ? `?${search}` : window.location.pathname);
  window.dispatchEvent(new PopStateEvent("popstate"));
}

function subscribe(changed: () => void) {
  window.addEventListener("popstate", changed);
  return () => window.removeEventListener("popstate", changed);
}
