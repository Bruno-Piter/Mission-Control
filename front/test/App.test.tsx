import { QueryClientProvider } from "@tanstack/react-query";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { App } from "../src/App";
import type { OrdersLine, Status } from "../src/api";
import { createQueryClient } from "../src/queryClient";
import { FakeConsole } from "./fakeConsole";
import { aCondition, aFailure, aGroup, anOrder, aResend, at, calmStatus, failingStatus } from "./samples";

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

/** The page looks once a second. */
async function change(console: FakeConsole, status: Partial<Status>) {
  console.status = { ...console.status, ...status };
  await seconds(1);
}

test("with something unread, no part of the page says that all is well", async () => {
  await open(new FakeConsole({ ...calmStatus, groups: null, history: null }));

  expect(headline()).toHaveTextContent("Leitura incompleta.");
  expect(document.body).not.toHaveTextContent(/nada a fazer|nenhuma falha/i);
});

test("what could not be read is a dash", async () => {
  const stages = calmStatus.stages.map((stage) => ({ ...stage, ready: null, inProgress: null }));
  const orders = { ...(calmStatus.orders as OrdersLine), failing: null, discarded: null, waiting: null };
  await open(new FakeConsole({ ...calmStatus, conditions: [aCondition({ kind: "brokerDown" })], stages, orders }));

  expect(headline()).toHaveTextContent("O RabbitMQ não responde.");
  expect(screen.getByText("billing-worker").closest("li")).toHaveTextContent("na fila – · com o worker –");
  expect(screen.getByText(/^Aceitos/)).toHaveTextContent(
    "Aceitos 32 = cobrados 31 + recusados 1 + em falha – + descartados – + esperando –",
  );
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
  await change(console, { history: { occurrences: [], discards: [], resends } });
  expect(await screen.findByText("Reenvio das 14:02:58: 1 devolvida à fila, 1 voltou a falhar.")).toBeVisible();
  expect(button("Reenviar 1 para testar")).toHaveClass("main");

  await change(console, { history: { occurrences: [], discards: [], resends: [aResend()] } });
  await waitFor(() => expect(button("Reenviar 12 mensagens")).toHaveClass("main"));

  await change(console, { groups: [aGroup({ open: 13, lastFailedAt: at(14, 4) })] });
  await screen.findByRole("button", { name: "Reenviar 13 mensagens" });
  expect(button("Reenviar 1 para testar")).toHaveClass("main");
});

test("sends the messages that were on screen and not the ones that failed while somebody was reading", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(button("Reenviar 12 mensagens"));
  const dialog = screen.getByRole("dialog", { name: "Reenviar 12 mensagens para billing-ordercreated?" });

  await change(console, { groups: [aGroup({ open: 16, lastFailedAt: at(14, 5, 20) })] });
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
  ["silence", "O console não confirmou a ação, e ela pode ter sido registrada."],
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

  await change(console, calmStatus);
  await waitFor(() => expect(headline()).toHaveTextContent("Nada a fazer."));
  expect(screen.getByText("sem falhas abertas")).toBeVisible();
  expect(screen.getByText("Nenhuma falha aberta neste grupo.")).toBeVisible();

  await user.click(button("Fechar"));
  expect(screen.queryByText("sem falhas abertas")).not.toBeInTheDocument();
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
  await change(console, { groups: [aGroup({ open: 16, lastFailedAt: at(14, 5, 20) })] });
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
  await change(console, { ...calmStatus, history: { occurrences: [], resends: [], discards: [discard] } });
  const [restore] = await screen.findAllByRole("button", { name: "Restaurar" });
  await user.click(restore as HTMLElement);

  expect(console.asked.at(-1)?.path).toBe("/api/discards/discard-1/restore");
});

const linkTo = (search: string) => window.history.replaceState(null, "", search);
const messageLink = "?queue=billing-ordercreated&error=UnexpectedProviderAnswerException&message=failure-1";
const detail = () => within(screen.getByRole("region", { name: "Detalhe" }));
const lines = () =>
  detail()
    .getAllByRole("listitem")
    .map((line) => line.textContent);

test("a link opens the same message for whoever gets it", async () => {
  const console = new FakeConsole(failingStatus);
  console.failure = aFailure;
  linkTo(messageLink);
  await open(console);

  expect(await detail().findByRole("heading", { name: "Pedido …a571c2e4" })).toBeVisible();
  expect(lines()).toEqual([
    "14:02:11 Cobrança falhou",
    "14:02:38 Cobrança devolvida à fila",
    "14:02:39 Cobrança voltou a falhar, 2ª vez",
  ]);
});

test("from a message to its whole order and back, with the focus going along", async () => {
  const console = new FakeConsole(failingStatus);
  console.failure = aFailure;
  console.order = anOrder;
  linkTo(messageLink);
  const { user } = await open(console);

  await user.click(await screen.findByRole("button", { name: "Ver o pedido inteiro" }));
  expect(await detail().findByText(/cliente-07/)).toHaveTextContent("aceito, sem resultado da cobrança");
  expect(lines()[0]).toBe("14:02:10 Pedido aceito");
  expect(screen.getByRole("link", { name: "Abrir o trace no Jaeger" })).toHaveAttribute("href", anOrder.trace);
  expect(screen.queryByRole("button", { name: "Ver a falha" })).not.toBeInTheDocument();
  expect(screen.getByRole("region", { name: "Detalhe" })).toHaveFocus();

  await user.click(button("Voltar à mensagem"));
  expect(window.location.search).toBe(messageLink);
  expect(screen.getByRole("region", { name: "Detalhe" })).toHaveFocus();
});

test("somebody asks about an order: from its number to the failure that stopped it", async () => {
  const console = new FakeConsole(failingStatus);
  console.failure = aFailure;
  console.order = anOrder;
  const { user } = await open(console);

  await user.type(screen.getByRole("textbox", { name: "Pedido" }), `  ${anOrder.id} {Enter}`);
  expect(screen.getByRole("region", { name: "Detalhe" })).toHaveFocus();
  await user.click(await screen.findByRole("button", { name: "Ver a falha" }));

  expect(window.location.search).toBe(messageLink);
  expect(await screen.findByRole("button", { name: "Reenviar esta mensagem" })).toBeEnabled();
});

test("says so when no order has that number, whatever was typed", async () => {
  const { user } = await open(new FakeConsole(calmStatus));

  await user.type(screen.getByRole("textbox", { name: "Pedido" }), "a/b{Enter}");

  expect(await screen.findByText("Nenhum pedido tem este número.")).toBeVisible();
});

test("an order that could not be read shows up by itself as soon as it can", async () => {
  const { console, user } = await open(new FakeConsole(calmStatus));
  console.down = true;
  await user.type(screen.getByRole("textbox", { name: "Pedido" }), `${anOrder.id}{Enter}`);
  expect(await screen.findByText(/^Não deu para ler o pedido agora/)).toBeVisible();

  console.order = anOrder;
  console.down = false;
  await seconds(2);

  expect(await screen.findByText(/cliente-07/)).toBeVisible();
});

test("an order that stopped without a message can be opened from the headline", async () => {
  const lost = aCondition({ kind: "lostOrders", subject: "orders", count: 1, order: anOrder.id });
  const console = new FakeConsole({ ...calmStatus, conditions: [lost] });
  console.order = { ...anOrder, events: anOrder.events.slice(0, 1) };
  const { user } = await open(console);

  await user.click(button("Abrir o pedido"));

  await waitFor(() => expect(lines()).toEqual(["14:02:10 Pedido aceito"]));
});

test("a scenario says what it did, and the provider says what it charged", async () => {
  const console = new FakeConsole(calmStatus);
  console.order = anOrder;
  console.simulation = { scenario: "normal", ledger: { calls: 0, charged: 0, doubleCharges: 0 } };
  const { user } = await open(console);
  const bar = within(await screen.findByRole("region", { name: "Simulação" }));
  expect(bar.getByText("Extrato do provedor: nenhuma chamada ainda")).toBeVisible();

  console.simulation = { scenario: "lostAnswer", ledger: { calls: 25, charged: 11, doubleCharges: 0 } };
  await user.click(bar.getByRole("button", { name: "Cobrou, mas a resposta se perdeu" }));
  expect(console.asked).toEqual([{ path: "/api/simulation", body: { scenario: "lostAnswer" } }]);
  expect(await bar.findByText("Extrato do provedor: 25 chamadas, 11 cobranças, nenhuma em dobro")).toBeVisible();
  expect(bar.getByRole("button", { current: true })).toHaveTextContent("Cobrou, mas a resposta se perdeu");

  await user.click(bar.getByRole("button", { name: "Provedor normal" }));
  await user.click(bar.getByRole("button", { name: "Abrir um dos pedidos" }));
  expect(window.location.search).toBe(`?order=${anOrder.id}`);
});

test("without a simulated provider there is no bar, and nobody keeps asking for it", async () => {
  const { console } = await open(new FakeConsole(calmStatus));
  await seconds(10);

  expect(screen.queryByText("Simulação")).not.toBeInTheDocument();
  expect(console.looksAtTheSimulation).toBe(1);
});
