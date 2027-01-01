import { count } from "./format";

type Content = [one: string, many: string, ending: "a" | "o"];

/** What each queue carries, and how the words around it have to end. */
const contents: Record<string, Content> = {
  "orders-progress": ["atualização de pedido", "atualizações de pedido", "a"],
  "billing-ordercreated": ["cobrança", "cobranças", "a"],
  "notifier-billingcompleted": ["aviso", "avisos", "o"],
};

export const contentOf = (queue = ""): Content => contents[queue] ?? ["mensagem", "mensagens", "a"];

/** "12 cobranças", "1 aviso", or only "cobranças". */
export function messages(queue: string, amount?: number) {
  const [one, many] = contentOf(queue);
  return count(amount, one, many);
}
