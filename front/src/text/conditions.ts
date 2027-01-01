import type { Condition, ConditionKind, Occurrence, Severity, Status } from "../api";
import { clock, count, duration, money } from "./format";

export const stageNames: Record<string, string> = {
  "order-api": "Pedidos",
  "billing-worker": "Cobrança",
  "notifier-worker": "Aviso ao cliente",
};

export const severityNames: Record<Severity, string> = {
  fault: "Falha",
  caution: "Atenção",
  active: "Em curso",
};

type Content = [one: string, many: string, ending: "a" | "o"];

/** What each queue carries, and how the words around it have to end. */
const contents: Record<string, Content> = {
  "orders-progress": ["atualização de pedido", "atualizações de pedido", "a"],
  "billing-ordercreated": ["cobrança", "cobranças", "a"],
  "notifier-billingcompleted": ["aviso", "avisos", "o"],
};

export const contentOf = (queue = ""): Content => contents[queue] ?? ["mensagem", "mensagens", "a"];

/** "12 cobranças", "1 aviso". */
export function messages(queue: string, amount: number) {
  const [one, many] = contentOf(queue);
  return count(amount, one, many);
}

/** Names a condition in the tab and in the history, where there is no room for a sentence. */
export function label(kind: ConditionKind, subject: string, amount: number): string {
  switch (kind) {
    case "databaseDown":
      return "PostgreSQL sem resposta";
    case "brokerDown":
      return "RabbitMQ sem resposta";
    case "ordersRefused":
      return `${subject} sem banco`;
    case "serviceDown":
      return `${subject} fora do ar`;
    case "failures":
      return `${messages(subject, amount)} ${amount === 1 ? "falhou" : "falharam"}`;
    case "lostOrders":
      return `${count(amount, "pedido parado", "pedidos parados")} sem mensagem na fila`;
    case "lostNotices":
      return `${count(amount, "pedido cobrado", "pedidos cobrados")} sem aviso ao cliente`;
    case "waiting":
      return `${stageNames[subject] ?? subject} em espera`;
    case "disconnected":
      return `${subject} sem ler a fila`;
    case "unreadFailures":
      return "Falhas que o console ainda não leu";
    case "eventsNotSent":
      return "Eventos que o RabbitMQ não aceitou";
    case "resending":
      return `${count(amount, "mensagem", "mensagens")} a caminho`;
  }
}

export interface Words {
  sentence: string;
  /** Follows "desde quando" on the second line. */
  detail?: string;
  /** What brings it back, ready to paste. */
  command?: string;
}

export function explain(condition: Condition, status: Status): Words {
  const { kind, subject, count: amount, reason } = condition;

  switch (kind) {
    case "databaseDown": {
      const unread = "falhas e histórico ficam sem leitura até ele voltar";
      const refused = status.conditions.some((other) => other.kind === "ordersRefused");
      return {
        sentence: "O PostgreSQL não responde.",
        detail: refused ? `nenhum pedido novo é aceito; ${unread}` : unread,
        command: start("postgres"),
      };
    }

    case "brokerDown":
      return {
        sentence: "O RabbitMQ não responde.",
        // Without an answer from order-api, it is not known whether orders still come in.
        detail:
          status.orders === null
            ? undefined
            : amount > 0
              ? `pedidos continuam entrando: ${count(amount, "evento guardado", "eventos guardados")} no banco`
              : "pedidos continuam entrando e ficam guardados no banco",
        command: start("rabbitmq"),
      };

    case "ordersRefused":
      return {
        sentence: `A ${subject} não está aceitando pedidos.`,
        detail: "ela responde, mas não alcança o banco dela",
        command: start("postgres"),
      };

    case "serviceDown":
      return {
        sentence: `${subject} está fora do ar.`,
        detail:
          subject === "order-api" ? "nenhum pedido novo é aceito" : amount > 0 ? messagesWaiting(amount) : undefined,
        command: start(subject),
      };

    case "failures": {
      const [one, , ending] = contentOf(subject);
      const value = (status.groups ?? [])
        .filter((group) => group.queue === subject)
        .reduce((sum, group) => sum + group.amount, 0);
      return {
        sentence:
          amount === 1
            ? `1 ${one} falhou e não volta sozinh${ending}.`
            : `${messages(subject, amount)} falharam e não voltam sozinh${ending}s.`,
        detail: value > 0 ? money(value) : undefined,
      };
    }

    case "lostOrders":
    case "lostNotices":
      return {
        sentence: `${label(kind, subject, amount)}.`,
        detail: "não há o que reenviar: a mensagem não está em nenhuma fila nem entre as falhas",
      };

    case "waiting":
      return {
        sentence: `${stageNames[subject] ?? subject} esperando ${waitedFor(reason)}.`,
        detail: `${amount > 0 ? `${messagesWaiting(amount)}; ` : ""}tudo segue por conta própria quando ele responder`,
      };

    case "disconnected":
      return {
        sentence: `${subject} não está lendo a fila.`,
        detail: `o processo responde e tenta reconectar sozinho${amount > 0 ? `; ${messagesWaiting(amount)}` : ""}`,
      };

    case "unreadFailures":
      return {
        sentence: "Há falhas que o console ainda não leu.",
        detail: count(amount, "mensagem na fila de erro", "mensagens na fila de erro"),
      };

    case "eventsNotSent":
      return {
        sentence: `${count(amount, "evento ainda não entrou", "eventos ainda não entraram")} na fila.`,
        detail: "salvos junto com os pedidos; saem quando houver uma fila para receber",
      };

    case "resending":
      return resending(status, amount);
  }
}

/** The same thing in two or three words, for the stage where it happens. */
export function stageState({ kind, count: amount, reason }: Condition): string {
  switch (kind) {
    case "ordersRefused":
      return "sem banco";
    case "serviceDown":
      return "fora do ar";
    case "waiting":
      return `esperando ${waitedFor(reason)}`;
    case "disconnected":
      return "não está lendo a fila";
    case "eventsNotSent":
      return "sem fila para receber";
    default:
      return `${amount} ${amount === 1 ? "falhou" : "falharam"}`;
  }
}

/** What could not be read this time, and may be wrong without showing. */
export function missing({ groups, orders, history, stages }: Status): string[] {
  const parts: [unseen: boolean, name: string][] = [
    [groups === null, "falhas"],
    [orders === null, "pedidos"],
    [history === null, "histórico"],
    [stages.some(({ ready }) => ready === null), "filas"],
    ...stages.map(({ alive, service }): [boolean, string] => [!alive, service]),
  ];
  return parts.filter(([unseen]) => unseen).map(([, name]) => name);
}

/** The line under "nothing to do": the last failure, if there was one. */
export function calm(status: Status): string {
  if (status.orders?.accepted === 0) return "Nenhum pedido ainda.";

  const last = status.history?.occurrences.find((past) => past.severity === "fault" && past.endedAt);
  return last?.endedAt
    ? `Última falha às ${clock(last.startedAt, status.at)}: ${label(last.kind, last.subject, last.count)}. ${lasted(last)}.`
    : "Nenhuma falha no histórico.";
}

export const lasted = ({ startedAt, endedAt }: Occurrence) =>
  endedAt ? `Durou ${duration(startedAt, endedAt)}` : "Ainda em aberto";

function resending(status: Status, amount: number): Words {
  const running = status.history?.resends.find((resend) => !resend.finishedAt);
  return running
    ? { sentence: `${running.sent} de ${running.requested} devolvidas à fila.` }
    : { sentence: `${count(amount, "mensagem devolvida", "mensagens devolvidas")} à fila, sem resultado ainda.` };
}

const start = (service: string) => `docker compose up -d ${service}`;

const messagesWaiting = (amount: number) => `${count(amount, "mensagem espera", "mensagens esperam")} na fila`;

const awaited: Record<string, string> = {
  ProviderUnavailableException: "o provedor de pagamento",
  ChargeOutcomeUnknownException: "o provedor de pagamento",
  DatabaseUnavailableException: "o banco de dados",
};

/** The console does not write the reason down, so it is missing for a few seconds after a restart. */
const waitedFor = (reason: string | null) => awaited[reason ?? ""] ?? "outro sistema";
