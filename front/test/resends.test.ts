import { expect, test } from "vitest";
import { outcome } from "../src/text/resends";
import { aResend } from "./samples";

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
])("%o", (resend, text) => {
  expect(outcome(aResend(resend))).toBe(text);
});
