import { QueryClientProvider } from "@tanstack/react-query";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { App } from "../src/App";
import { createQueryClient } from "../src/queryClient";
import { FakeConsole } from "./fakeConsole";
import { aCondition, aGroup, aResend, at, calmStatus, failingStatus } from "./samples";

beforeEach(() => void vi.useFakeTimers({ shouldAdvanceTime: true }));
afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

async function open(console: FakeConsole) {
  render(
    <QueryClientProvider client={createQueryClient()}>
      <App />
    </QueryClientProvider>,
  );
  await screen.findByText(/^dados de/);
  return { console, user: userEvent.setup({ advanceTimers: vi.advanceTimersByTime }) };
}

const headline = () => screen.getByRole("status");
const button = (name: string | RegExp) => screen.getByRole("button", { name });
const seconds = (amount: number) => vi.advanceTimersByTimeAsync(amount * 1000);

test("what the broker could not tell is a dash and not a zero", async () => {
  const unknown = calmStatus.stages.map((stage) => ({ ...stage, ready: null, inProgress: null }));
  await open(new FakeConsole({ ...calmStatus, conditions: [aCondition({ kind: "brokerDown" })], stages: unknown }));

  expect(headline()).toHaveTextContent("O RabbitMQ não responde.");
  expect(screen.getByText("billing-worker").closest("li")).toHaveTextContent("na fila – · com o worker –");
});

test("the tab says what is wrong too", async () => {
  await open(new FakeConsole(failingStatus));

  expect(document.title).toBe("Falha: 12 cobranças falharam · Mission Control");
});

test.each(["down", "stuck"] as const)("when the console is %s, nobody can act on old numbers", async (problem) => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  expect(button("Reenviar 1 para testar")).toBeEnabled();

  console[problem] = true;
  await seconds(8);

  expect(headline()).toHaveTextContent("Sem contato com o console desde 14:05:23.");
  for (const action of ["Reenviar 1 para testar", "Reenviar 12 mensagens", "Descartar"])
    expect(button(action)).toBeDisabled();

  console[problem] = false;
  await user.click(button("Tentar agora"));
  await waitFor(() => expect(headline()).toHaveTextContent("12 cobranças falharam"));
  expect(button("Reenviar 1 para testar")).toBeEnabled();
});

test("the next step is to test with one, and only after that to send everything", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  expect(button("Reenviar 1 para testar")).toHaveClass("main");

  await user.click(button("Reenviar 1 para testar"));
  expect(console.asked).toEqual([{ path: "/api/resends", body: expect.objectContaining({ limit: 1 }) }]);

  const resends = [aResend({ done: 0, failedAgain: 1 })];
  console.status = { ...failingStatus, history: { occurrences: [], discards: [], resends } };
  expect(await screen.findByText("Reenvio das 14:02:58: 1 devolvida à fila, 1 voltou a falhar.")).toBeVisible();
  expect(button("Reenviar 1 para testar")).toHaveClass("main");

  console.status = { ...console.status, history: { occurrences: [], discards: [], resends: [aResend()] } };
  await waitFor(() => expect(button("Reenviar 12 mensagens")).toHaveClass("main"));

  console.status = { ...console.status, groups: [aGroup({ open: 13, lastFailedAt: at(14, 4) })] };
  await screen.findByRole("button", { name: "Reenviar 13 mensagens" });
  expect(button("Reenviar 1 para testar")).toHaveClass("main");
});

test("sends the messages that were on screen and not the ones that failed while somebody was reading", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(button("Reenviar 12 mensagens"));
  const dialog = screen.getByRole("dialog", { name: "Reenviar 12 mensagens para billing-ordercreated?" });

  console.status = { ...failingStatus, groups: [aGroup({ open: 16, lastFailedAt: at(14, 5, 20) })] };
  await screen.findByRole("button", { name: "Reenviar 16 mensagens", hidden: true });
  expect(dialog).toHaveAccessibleName("Reenviar 12 mensagens para billing-ordercreated?");
  await user.click(within(dialog).getByRole("button", { name: "Reenviar 12 mensagens" }));

  expect(console.asked).toEqual([{ path: "/api/resends", body: expect.objectContaining({ upTo: at(14, 2, 13) }) }]);
});

test("warns before sending everything when the last try failed again", async () => {
  const history = { occurrences: [], discards: [], resends: [aResend({ done: 0, failedAgain: 1 })] };
  const { user } = await open(new FakeConsole({ ...failingStatus, history }));

  await user.click(button("Reenviar 12 mensagens"));

  expect(screen.getByRole("dialog")).toHaveTextContent("O último reenvio, das 14:02:58, voltou a falhar.");
});

test.each([
  [409, "A situação mudou desde a última leitura."],
  ["silence", "O console não confirmou o pedido, e ele pode ter sido registrado."],
] as const)("when the answer is %s, says what is known", async (answer, text) => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  console.answers = answer;

  await user.click(button("Reenviar 1 para testar"));

  expect(await screen.findByRole("alert")).toHaveTextContent(text);
});

test("a group that was settled stays on the screen until the person closes it", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(button("O provedor respondeu fora do contrato"));
  expect(window.location.search).toBe("?queue=billing-ordercreated&error=UnexpectedProviderAnswerException");

  console.status = calmStatus;
  await waitFor(() => expect(headline()).toHaveTextContent("Nada a fazer."));
  expect(screen.getByText("resolvido")).toBeVisible();
  expect(screen.getByText("Nenhuma falha aberta neste grupo.")).toBeVisible();

  await user.click(button("Fechar"));
  expect(screen.queryByText("resolvido")).not.toBeInTheDocument();
  expect(window.location.search).toBe("");
});

test("on a phone the focus follows what was opened, once, and not every time the numbers change", async () => {
  vi.spyOn(window, "matchMedia").mockReturnValue({ matches: true } as MediaQueryList);
  const { user } = await open(new FakeConsole(failingStatus));

  await user.click(button("O provedor respondeu fora do contrato"));
  expect(screen.getByRole("region", { name: "Detalhe" })).toHaveFocus();

  button("Descartar").focus();
  await seconds(3);
  expect(button("Descartar")).toHaveFocus();
});

test("nothing can be resent without the broker, and it says so", async () => {
  await open(new FakeConsole({ ...failingStatus, conditions: [aCondition({ kind: "brokerDown" }), aCondition()] }));

  expect(button("Reenviar 1 para testar")).toBeDisabled();
  expect(button("Descartar")).toBeEnabled();
  expect(screen.getByText("Reenviar depende do RabbitMQ, que não responde agora.")).toBeVisible();
});

test("a discard asks why, takes what was on screen and can be undone", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));

  await user.click(button("Descartar"));
  console.status = { ...failingStatus, groups: [aGroup({ open: 16, lastFailedAt: at(14, 5, 20) })] };
  await screen.findByRole("button", { name: "Reenviar 16 mensagens" });
  const reasons = screen.getByRole("group", { name: "Por que descartar 12 mensagens?" });
  await user.click(within(reasons).getByRole("button", { name: "Dados de teste" }));
  expect(console.asked.at(-1)).toEqual({
    path: "/api/discards",
    body: expect.objectContaining({ reason: "testData", upTo: at(14, 2, 13) }),
  });

  const { queue, errorType } = aGroup();
  const discard = {
    id: "discard-1",
    queue,
    errorType,
    count: 12,
    reason: "testData",
    discardedAt: at(14, 5),
    restoredAt: null,
  } as const;
  console.status = { ...calmStatus, history: { occurrences: [], resends: [], discards: [discard] } };
  const [restore] = await screen.findAllByRole("button", { name: "Restaurar" });
  await user.click(restore as HTMLElement);

  expect(console.asked.at(-1)?.path).toBe("/api/discards/discard-1/restore");
});

test("a link opens the same message for whoever gets it", async () => {
  const console = new FakeConsole(failingStatus);
  console.failure = {
    id: "failure-1",
    queue: "billing-ordercreated",
    messageKey: "key",
    messageType: "OrderCreated",
    orderId: "0192f6a0-0000-7000-8000-0000a571c2e4",
    amount: 120,
    status: "open",
    errorType: "UnexpectedProviderAnswerException",
    errorMessage: "The provider answered 200 without a known status.",
    stackTrace: null,
    traceId: null,
    body: "{}",
    headers: {},
    events: [
      { at: at(14, 2, 11), kind: "failed", detail: null },
      { at: at(14, 2, 38), kind: "resent", detail: null },
      { at: at(14, 2, 39), kind: "failed", detail: null },
    ],
  };
  window.history.replaceState(
    null,
    "",
    "?queue=billing-ordercreated&error=UnexpectedProviderAnswerException&message=failure-1",
  );
  await open(console);

  const detail = screen.getByRole("region", { name: "Detalhe" });
  expect(await within(detail).findByRole("heading", { name: "Pedido …a571c2e4" })).toBeVisible();
  expect(
    within(detail)
      .getAllByRole("listitem")
      .map((line) => line.textContent),
  ).toEqual(["14:02:11 Falhou", "14:02:38 Devolvida à fila", "14:02:39 Voltou a falhar, 2ª vez"]);
});
