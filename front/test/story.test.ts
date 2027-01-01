import { expect, test } from "vitest";
import { story } from "../src/text/story";
import { aFailure, anEvent } from "./samples";

const tell = (...events: Parameters<typeof anEvent>[]) =>
  story(events.map((event) => anEvent(...event))).map(({ text }) => text);

test("each message that failed counts its own times", () => {
  const charge = { failure: aFailure };
  const notice = {
    failure: { id: "failure-2", queue: "notifier-billingcompleted", errorType: "DatabaseUnavailableException" },
  };

  expect(
    tell(
      ["accepted"],
      ["failed", charge],
      ["resent", charge],
      ["failed", charge],
      ["resent", charge],
      ["charged"],
      ["failed", notice],
      ["resent", notice],
      ["notified"],
    ),
  ).toEqual([
    "Pedido aceito",
    "Cobrança falhou",
    "Cobrança devolvida à fila",
    "Cobrança voltou a falhar, 2ª vez",
    "Cobrança devolvida à fila",
    "Cobrado",
    "Aviso falhou",
    "Aviso devolvido à fila",
    "Cliente avisado",
  ]);
});

test("a refusal is told in words, and with the code of the provider when there are none for it", () => {
  expect(tell(["declined", { detail: "insufficient_funds" }], ["declined", { detail: "lost_card" }])).toEqual([
    "Recusado pelo provedor: saldo insuficiente",
    "Recusado pelo provedor: lost_card",
  ]);
});

test("a decision about a message says what was decided and why", () => {
  const failure = { ...aFailure, queue: "some-new-queue" };

  expect(tell(["discarded", { failure, detail: "testData" }], ["restored", { failure }])).toEqual([
    "Mensagem descartada: dados de teste",
    "Mensagem restaurada",
  ]);
  expect(tell(["discarded", { failure, detail: "handledByPhone" }])).toEqual(["Mensagem descartada: handledByPhone"]);
});
