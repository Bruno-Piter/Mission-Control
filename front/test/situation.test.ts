import { describe, expect, test } from "vitest";
import type { Condition, Stage, Status } from "../src/api";
import { situation } from "../src/text/situation";
import { aCondition, aGroup, aResend, at, calmStatus, failingStatus } from "./samples";

const say = (condition: Partial<Condition>, status: Partial<Status> = {}) =>
  situation({ ...calmStatus, ...status, conditions: [aCondition(condition)] }, false);

describe("the sentence at the top", () => {
  test.each<[Partial<Condition>, string]>([
    [{ kind: "failures", count: 12 }, "12 cobranças falharam e não voltam sozinhas."],
    [{ kind: "failures", count: 1 }, "1 cobrança falhou e não volta sozinha."],
    [{ kind: "failures", count: 3, subject: "notifier-billingcompleted" }, "3 avisos falharam e não voltam sozinhos."],
    [{ kind: "failures", count: 2, subject: "some-new-queue" }, "2 mensagens falharam e não voltam sozinhas."],
    [{ kind: "ordersRefused", subject: "order-api" }, "A order-api não está aceitando pedidos."],
    [{ kind: "serviceDown", subject: "billing-worker" }, "billing-worker está fora do ar."],
    [{ kind: "disconnected", subject: "billing-worker" }, "billing-worker não está lendo a fila."],
    [
      { kind: "waiting", subject: "billing-worker", reason: "ProviderUnavailableException" },
      "Cobrança esperando o provedor de pagamento.",
    ],
    [
      { kind: "waiting", subject: "notifier-worker", reason: "DatabaseUnavailableException" },
      "Aviso ao cliente esperando o banco de dados.",
    ],
    [{ kind: "waiting", subject: "billing-worker", reason: null }, "Cobrança esperando outro sistema."],
    [{ kind: "lostOrders", count: 1, subject: "orders" }, "1 pedido parado sem mensagem na fila."],
    [{ kind: "lostNotices", count: 2, subject: "notices" }, "2 pedidos cobrados sem aviso ao cliente."],
    [{ kind: "eventsNotSent", count: 2, subject: "order-api" }, "2 eventos ainda não entraram na fila."],
  ])("%o", (condition, sentence) => {
    expect(say(condition).sentence).toBe(sentence);
  });

  test("says since when, for how long and how much is at stake", () => {
    expect(situation(failingStatus, false).detail.replaceAll("\u00a0", " ")).toBe(
      "Desde 14:02:11 (3 min 12 s) · R$ 3.482,10",
    );
  });

  test("gives the command that brings back what is down", () => {
    expect(say({ kind: "serviceDown", subject: "billing-worker" }).command).toBe(
      "docker compose restart billing-worker",
    );
    expect(say({ kind: "brokerDown", subject: "rabbitmq" }).command).toBe("docker compose restart rabbitmq");
    expect(say({ kind: "waiting", subject: "billing-worker" }).command).toBeUndefined();
  });

  test("with the broker down, says that the orders are safe and how many wait, if order-api said so", () => {
    expect(say({ kind: "brokerDown", count: 14 }).detail).toContain("14 eventos guardados no banco");
    expect(say({ kind: "brokerDown", count: 0 }, { orders: null }).detail).toBe("Desde 14:02:11 (3 min 12 s)");
  });

  test("a database outage that also stops the orders says it before anything else", () => {
    const conditions = [aCondition({ kind: "databaseDown" }), aCondition({ kind: "ordersRefused" })];
    const detail = "nenhum pedido novo é aceito";

    expect(situation({ ...calmStatus, conditions }, false).detail).toContain(detail);
    expect(say({ kind: "databaseDown" }).detail).not.toContain(detail);
  });

  test("only adds up the money of the queue it is about", () => {
    const groups = [aGroup({ amount: 100 }), aGroup({ queue: "notifier-billingcompleted", amount: 7 })];
    expect(say({ kind: "failures" }, { groups }).detail).toContain("100,00");
  });

  test("follows a resend message by message", () => {
    const history = { occurrences: [], discards: [], resends: [aResend({ finishedAt: null, requested: 11, sent: 7 })] };
    expect(say({ kind: "resending", severity: "active" }, { history }).sentence).toBe("7 de 11 devolvidas à fila.");
  });
});

test("nothing wrong is said as nothing to do, with what happened last", () => {
  const ended = { kind: "failures", severity: "fault", subject: "billing-ordercreated", count: 12 } as const;
  const history = {
    ...calmStatus.history,
    resends: [],
    discards: [],
    occurrences: [
      // Over already, and not written down as over yet.
      { ...ended, startedAt: at(14, 5), endedAt: null },
      { ...ended, startedAt: at(13, 34), endedAt: at(13, 40) },
    ],
  };

  expect(situation(calmStatus, false)).toMatchObject({
    sentence: "Nada a fazer.",
    detail: "Nenhuma falha no histórico.",
    title: "",
  });
  expect(situation({ ...calmStatus, history }, false).detail).toBe(
    "Última falha às 13:34:00: 12 cobranças falharam. Durou 6 min.",
  );
});

const [api, billing, notices] = calmStatus.stages as [Stage, Stage, Stage];

test.each<[Partial<Status>, string]>([
  [{ groups: null, history: null }, "falhas, histórico"],
  [{ orders: null }, "pedidos"],
  [{ stages: [api, { ...billing, ready: null, inProgress: null }, notices] }, "filas"],
  [{ stages: [api, { ...billing, alive: false }, notices] }, "billing-worker"],
])("with %o, nobody knows yet that there is nothing to do", (unseen, names) => {
  expect(situation({ ...calmStatus, ...unseen }, false)).toMatchObject({
    lamp: "calm",
    sentence: "Leitura incompleta.",
    detail: `Não deu para ver agora: ${names}.`,
  });
});

test("old data is never shown as if all was well, and has a date because it can be from another day", () => {
  expect(situation(calmStatus, true)).toMatchObject({
    lamp: "lost",
    sentence: "Sem resposta da admin-api desde 04/01 14:05:23.",
    command: "docker compose restart admin-api",
    title: "Sem dados",
  });
});

test("an admin-api that never answered has a name and a command too", () => {
  expect(situation(undefined, true)).toMatchObject({
    lamp: "lost",
    sentence: "A admin-api ainda não respondeu.",
    command: "docker compose restart admin-api",
  });
});
