import type { Scenario, Simulation } from "../api";
import { count, figure } from "./format";

export const scenarios: Record<Scenario, { button: string; effect: string }> = {
  contractChanged: {
    button: "Provedor mudou a resposta",
    effect: "A resposta vem em outro formato, e esperar não resolve.",
  },
  offline: {
    button: "Provedor fora do ar",
    effect: "As cobranças esperam na fila até ele voltar.",
  },
  lostAnswer: {
    button: "Cobrou, mas a resposta se perdeu",
    effect: "Ele cobra, a conexão cai e a cobrança é tentada de novo.",
  },
  normal: {
    button: "Provedor normal",
    effect: "O provedor voltou. O que já falhou espera um reenvio.",
  },
};

/** The statement of the provider, the only place where a double charge would show up. */
export function ledger({ ledger: { calls, charged, doubleCharges } }: Simulation) {
  if (calls === 0) return "nenhuma chamada ainda";

  const charges = charged === 0 ? "nenhuma cobrança" : count(charged, "cobrança", "cobranças");
  return `${count(calls, "chamada", "chamadas")}, ${charges}, ${doubleCharges === 0 ? "nenhuma" : figure(doubleCharges)} em dobro`;
}
