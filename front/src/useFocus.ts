import { type RefObject, useEffect, useRef } from "react";
import type { Place } from "./usePlace";

type Pane = RefObject<HTMLElement | null>;

/**
 * Moves the focus along with what opens and closes, for the keyboard and for screen readers. What
 * had it often leaves the screen, because it was pressed or because the numbers changed, and the
 * browser would then start again from the top of the page.
 */
export function useFocus(place: Place, lists: Pane, detail: Pane) {
  const last = useRef<{ element: Element; pane: HTMLElement | null }>(undefined);

  useEffect(() => {
    const remember = ({ target }: FocusEvent) => {
      if (target instanceof Element) last.current = { element: target, pane: target.closest("section") };
    };
    document.addEventListener("focusin", remember);
    return () => document.removeEventListener("focusin", remember);
  }, []);

  useEffect(() => {
    const pane = detail.current;
    if (!pane) return;

    // On a phone the detail covers the lists, along with whatever was pressed to open it.
    const covered = window.matchMedia("(max-width: 900px)").matches;
    if (place.order || (place.queue && (isNowhere() || covered))) pane.focus({ preventScroll: true });
    else if (!place.queue && isNowhere() && last.current) lists.current?.focus({ preventScroll: true });

    // Everything opens in the same box, which would still be scrolled to where the last one was left.
    pane.scrollTop = 0;
    if (pane.getBoundingClientRect().top < 0) pane.scrollIntoView();
  }, [place, lists, detail]);

  useEffect(() => {
    if (isNowhere() && last.current?.element.isConnected === false) last.current.pane?.focus({ preventScroll: true });
  });
}

const isNowhere = () => document.activeElement === document.body;
