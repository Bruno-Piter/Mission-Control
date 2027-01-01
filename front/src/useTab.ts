import { useEffect } from "react";
import type { Situation } from "./text/situation";

const drawings: Record<Situation["lamp"], string> = {
  calm: "<rect x='2.5' y='4.5' width='11' height='7' fill='none' stroke='#b4b3ac'/>",
  lost: "<path d='M2 8h12' stroke='#b4b3ac' stroke-width='2' stroke-dasharray='3 1.5'/>",
  fault:
    "<rect x='2' y='4' width='12' height='8' fill='#f96457'/><path d='M8 5.5v3M8 9.5v1.2' stroke='#131310' stroke-width='1.6'/>",
  caution:
    "<rect x='2' y='4' width='12' height='8' fill='#f8b734'/><path d='M5 8h6' stroke='#131310' stroke-width='1.6'/>",
  active: "<rect x='2' y='4' width='12' height='8' fill='#60bdeb'/>",
};

/** Says it in the tab too, for when the console is not the one in front. */
export function useTab({ lamp, title }: Situation) {
  useEffect(() => {
    document.title = title ? `${title} · Mission Control` : "Mission Control";
  }, [title]);

  useEffect(() => {
    const svg = `<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'><rect width='16' height='16' rx='2' fill='#131310'/>${drawings[lamp]}</svg>`;
    document.querySelector("link[rel=icon]")?.setAttribute("href", `data:image/svg+xml,${encodeURIComponent(svg)}`);
  }, [lamp]);
}
