import { expect, test } from "vitest";
import { consequences, oldCharge, outcome, progress } from "../src/text/resends";
import { aGroup, aResend, at, now } from "./samples";

const notices = { queue: "notifier-billingcompleted" };

test.each([
  [{ requested: 11, sent: 11, done: 11 }, "11 devolvidas à fila, 11 concluídas"],
  [{ requested: 1, sent: 1, done: 0, failedAgain: 1 }, "1 devolvida à fila, 1 voltou a falhar"],
  [{ requested: 11, sent: 11, done: 9 }, "11 devolvidas à fila, 9 concluídas, 2 sem resultado ainda"],
  [
    { requested: 11, sent: 8, done: 8, refused: 3 },
    "8 devolvidas à fila, 8 concluídas, 3 recusadas pelo RabbitMQ e continuam abertas",
  ],
  [
    { requested: 11, sent: 4, done: 4, stopped: 7 },
    "4 devolvidas à fila, 4 concluídas, 7 não saíram, o reenvio foi parado",
  ],
  [
    { ...notices, requested: 3, sent: 2, done: 2, refused: 1 },
    "2 devolvidos à fila, 2 concluídos, 1 recusado pelo RabbitMQ e continua aberto",
  ],
])("%o", (resend, text) => {
  expect(outcome(aResend(resend))).toBe(text);
});

test("while it runs, the words agree with the whole", () => {
  expect(progress(aResend({ sent: 0 }))).toBe("0 de 1 devolvida à fila");
  expect(progress(aResend({ sent: 1, requested: 11 }))).toBe("1 de 11 devolvidas à fila");
  expect(progress(aResend({ sent: 1, requested: 11, ...notices }))).toBe("1 de 11 devolvidos à fila");
});

test("a charge that failed days ago may be a new one for the provider", () => {
  const { queue, firstFailedAt } = aGroup();
  const yesterday = at(14, 0, 0, 3);

  expect(oldCharge(queue, firstFailedAt, now)).toBeUndefined();
  expect(oldCharge(queue, yesterday, now)).toMatch(/^Cobrança com mais de um dia/);
  expect(oldCharge(notices.queue, yesterday, now)).toBeUndefined();
  expect(consequences(aGroup({ firstFailedAt: yesterday }), now)).toContain("Confira o extrato dele antes");
});
