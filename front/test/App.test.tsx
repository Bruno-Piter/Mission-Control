import { QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { App } from "../src/App";
import type { DiscardReason, OrdersLine, Resend, Status } from "../src/api";
import { Boundary } from "../src/components/Boundary";
import { createQueryClient } from "../src/queryClient";
import { FakeConsole } from "./fakeConsole";
import {
  aCondition,
  aDiscard,
  aFailure,
  aGroup,
  aMessage,
  anOrder,
  aResend,
  at,
  calmStatus,
  failingStatus,
} from "./samples";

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

const headline = () => screen.getByRole("heading", { level: 1 });
const button = (name: string | RegExp) => screen.getByRole("button", { name });
const link = (name: string) => screen.getByRole("link", { name });
/** One that is off still takes the focus, so it is not `disabled`. */
const isOff = (name: string) => button(name).getAttribute("aria-disabled") === "true";
/** The column "Qtd" of the groups, from top to bottom. */
const openFailures = () => {
  const [, ...rows] = within(screen.getAllByRole("table")[0] as HTMLElement).getAllByRole("row");
  return rows.map((row) => within(row).getAllByRole("cell")[0]?.textContent);
};
const seconds = (amount: number) => vi.advanceTimersByTimeAsync(amount * 1000);
const linkTo = (search: string) => window.history.replaceState(null, "", search);
const groupLink = "?queue=billing-ordercreated&error=UnexpectedProviderAnswerException";
const messageLink = `${groupLink}&message=failure-1`;
const detail = () => within(screen.getByRole("region", { name: "Detalhe" }));

const nothing = { occurrences: [], resends: [], discards: [] };

/** The page looks once a second. */
async function change(console: FakeConsole, status: Partial<Status>) {
  console.status = { ...console.status, ...status };
  await seconds(1);
}

test.each(["", groupLink])("with something unread, no part of the page says that all is well (%s)", async (address) => {
  linkTo(address);
  await open(new FakeConsole({ ...calmStatus, orders: null, groups: null, history: null }));

  expect(headline()).toHaveTextContent("Leitura incompleta.");
  expect(screen.getByText("Sem contagem de pedidos agora.")).toBeVisible();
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

test("the same number looks the same everywhere", async () => {
  const orders = { ...(calmStatus.orders as OrdersLine), failing: 12_000 };
  const groups = [aGroup({ open: 12_000, resent: 1_500 })];
  await open(new FakeConsole({ ...failingStatus, conditions: [aCondition({ count: 12_000 })], orders, groups }));

  expect(headline()).toHaveTextContent("12.000 cobranças falharam");
  expect(screen.getByText("billing-worker").closest("li")).toHaveTextContent("12.000 falharam");
  expect(screen.getByText(/^Aceitos/)).toHaveTextContent("em falha 12.000");
  expect(openFailures()).toEqual(["12.000"]);
  expect(detail().getByText(/abertas/)).toHaveTextContent(/^12\.000 abertas .* 1\.500 a caminho/);
});

test("the tab says what is wrong too", async () => {
  await open(new FakeConsole(failingStatus));

  expect(document.title).toBe("Falha: 12 cobranças falharam · Mission Control");
});

test.each(["down", "stuck"] as const)("when the console is %s, nobody can act on old numbers", async (problem) => {
  const conditions = [aCondition(), aCondition({ kind: "unreadFailures", severity: "caution" })];
  const history = { ...nothing, discards: [aDiscard({ errorType: "another" })] };
  const { console, user } = await open(new FakeConsole({ ...failingStatus, conditions, history }));
  const actions = ["Reenviar 1 para testar", "Reenviar 12 mensagens", "Descartar", "Restaurar todas"];
  expect(actions.filter(isOff)).toEqual([]);
  expect(screen.getByRole("list", { name: "Também agora" })).toBeVisible();

  console[problem] = true;
  await seconds(8);

  expect(headline()).toHaveTextContent("Sem resposta da admin-api desde 04/01 14:05:23.");
  expect(screen.getByText("dados de 04/01 14:05:23")).toBeVisible();
  expect(screen.queryByRole("list", { name: "Também agora" })).not.toBeInTheDocument();
  expect(actions.filter(isOff)).toEqual(actions);
  await user.click(button("Reenviar 1 para testar"));
  expect(console.asked).toEqual([]);

  console[problem] = false;
  await user.click(button("Tentar agora"));
  await waitFor(() => expect(headline()).toHaveTextContent("12 cobranças falharam"));
  expect(isOff("Reenviar 1 para testar")).toBe(false);
});

test("the next step is to test with one, and only after that to send everything", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  expect(button("Reenviar 1 para testar")).toHaveClass("main");

  await user.click(button("Reenviar 1 para testar"));
  expect(console.asked).toEqual([{ path: "/api/resends", body: expect.objectContaining({ limit: 1 }) }]);

  const resends = [aResend({ done: 0, failedAgain: 1 })];
  await change(console, { history: { occurrences: [], discards: [], resends } });
  expect(await screen.findByText("Reenvio pedido às 14:02:58: 1 devolvida à fila, 1 voltou a falhar.")).toBeVisible();
  expect(button("Reenviar 1 para testar")).toHaveClass("main");

  await change(console, { history: { occurrences: [], discards: [], resends: [aResend()] } });
  await waitFor(() => expect(button("Reenviar 12 mensagens")).toHaveClass("main"));

  await change(console, { groups: [aGroup({ open: 13, lastFailedAt: at(14, 4) })] });
  await screen.findByRole("button", { name: "Reenviar 13 mensagens" });
  expect(button("Reenviar 1 para testar")).toHaveClass("main");
});

test("no resend is the next step for a message that fails the same way every time", async () => {
  await open(new FakeConsole({ ...failingStatus, groups: [aGroup({ errorType: "JsonException" })] }));

  expect(button("Reenviar 1 para testar")).not.toHaveClass("main");
  expect(button("Reenviar 12 mensagens")).not.toHaveClass("main");
});

test("sends the messages that were on screen, even when others failed while somebody was reading", async () => {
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

  expect(screen.getByRole("dialog")).toHaveTextContent("O último reenvio, pedido às 14:02:58, voltou a falhar.");
});

test.each([
  [409, "A situação mudou desde a última leitura."],
  ["silence", "O console não confirmou a ação, e ela pode ter sido registrada."],
] as const)("when the answer is %s, says what is known", async (answer, text) => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  console.answers = answer;

  await user.click(button("Reenviar 1 para testar"));

  expect(await screen.findByRole("alert")).toHaveTextContent(text);
  expect(console.asked).toHaveLength(1);
});

test("after an action the page looks again at once, and not when its turn comes", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await seconds(1);
  const { looks } = console;

  await user.click(button("Reenviar 1 para testar"));

  await waitFor(() => expect(console.looks).toBeGreaterThan(looks), { timeout: 500 });
});

test("an action that nobody answers is given up after a while", async () => {
  // The clock of the test does not reach the one inside the browser.
  vi.spyOn(AbortSignal, "timeout").mockImplementation((delay) => {
    const giveUp = new AbortController();
    setTimeout(() => giveUp.abort(), delay);
    return giveUp.signal;
  });
  const { console, user } = await open(new FakeConsole(failingStatus));
  console.answers = "never";

  await user.click(button("Reenviar 1 para testar"));
  await seconds(6);

  expect(await screen.findByRole("alert")).toHaveTextContent("O console não confirmou a ação");
});

test.each([
  ["Parar", { resends: [aResend({ finishedAt: null })] }],
  ["Restaurar todas", { discards: [aDiscard({ errorType: "another" })] }],
])("says so too when %s did not work", async (name, past) => {
  const { console, user } = await open(new FakeConsole({ ...failingStatus, history: { ...nothing, ...past } }));
  console.answers = 409;

  await user.click(button(name));

  expect(await screen.findByRole("alert")).toHaveTextContent("A situação mudou desde a última leitura.");
});

test("a group that was settled stays on the screen until the person closes it", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(link("O provedor respondeu fora do contrato"));
  expect(window.location.search).toBe(groupLink);

  await change(console, calmStatus);
  await waitFor(() => expect(headline()).toHaveTextContent("Nada a fazer."));
  expect(openFailures()).toEqual(["0"]);
  expect(screen.getByText("Nenhuma falha aberta neste grupo.")).toBeVisible();

  await user.click(link("Fechar"));
  expect(screen.getByText("Nenhuma falha aberta.")).toBeVisible();
  expect(window.location.search).toBe("");
});

const otherGroup = aGroup({
  queue: "notifier-billingcompleted",
  errorType: "DatabaseUnavailableException",
  open: 2,
});

test("the result of a resend stays on the screen when nothing is failing any more", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(button("Reenviar 1 para testar"));

  await change(console, { ...calmStatus, history: { ...nothing, resends: [aResend()] } });

  await waitFor(() => expect(headline()).toHaveTextContent("Nada a fazer."));
  expect(detail().getByText(/^Reenvio pedido às 14:02:58/)).toBeVisible();
});

test("a discard can still be undone from its group when nothing is failing any more", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(button("Descartar"));
  await user.click(button("Dados de teste"));

  await change(console, { ...calmStatus, history: { ...nothing, discards: [aDiscard()] } });

  await waitFor(() => expect(headline()).toHaveTextContent("Nada a fazer."));
  expect(detail().getByRole("button", { name: "Restaurar todas" })).toBeVisible();
});

test("two discards of the same group can be undone one after the other", async () => {
  const older = aDiscard({ id: "discard-0", count: 1, left: 1, discardedAt: at(14, 4) });
  const { console, user } = await open(
    new FakeConsole({ ...failingStatus, history: { ...nothing, discards: [aDiscard(), older] } }),
  );
  await user.click(detail().getByRole("button", { name: "Restaurar todas" }));

  await change(console, { history: { ...nothing, discards: [aDiscard({ restoredAt: at(14, 6) }), older] } });
  await user.click(await detail().findByRole("button", { name: "Restaurar" }));

  expect(console.asked.map(({ path }) => path)).toEqual([
    "/api/discards/discard-1/restore",
    "/api/discards/discard-0/restore",
  ]);
});

test.each([
  ["1 já estava a caminho e foi concluída.", 11, 1],
  ["12 já estavam a caminho e foram concluídas.", 0, 0],
])("a discard says what went through after all: %s", async (sentence, left, buttons) => {
  const history = { ...nothing, discards: [aDiscard({ errorType: "another", left })] };
  await open(new FakeConsole({ ...failingStatus, history }));

  expect(screen.getByText(/^Descarte de 12 cobranças/)).toHaveTextContent(sentence);
  expect(screen.queryAllByRole("button", { name: /^Restaurar/ })).toHaveLength(buttons);
});

test("a discard from before the last failure is only in the history", async () => {
  const history = { ...nothing, discards: [aDiscard({ discardedAt: at(14, 1) })] };
  await open(new FakeConsole({ ...failingStatus, history }));

  expect(screen.getByText(/^Descarte de 12 cobranças/)).toBeVisible();
  expect(detail().queryByText(/^Descarte de/)).not.toBeInTheDocument();
});

test("the row of a group that was settled stays in its place, and so does the focus on it", async () => {
  const { console, user } = await open(new FakeConsole({ ...failingStatus, groups: [aGroup(), otherGroup] }));
  await user.click(link("O provedor respondeu fora do contrato"));

  await change(console, { groups: [otherGroup] });

  await waitFor(() => expect(openFailures()).toEqual(["0", "2"]));
  expect(link("O provedor respondeu fora do contrato")).toHaveFocus();
});

test("closing a group takes the focus back to the lists", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(link("O provedor respondeu fora do contrato"));
  await change(console, calmStatus);

  await user.click(await screen.findByRole("link", { name: "Fechar" }));

  expect(screen.getByRole("region", { name: "Falhas e histórico" })).toHaveFocus();
});

test.each([
  ["Parar", "Detalhe", { resends: [aResend({ finishedAt: null })] }, { resends: [aResend()] }],
  [
    "Restaurar todas",
    "Falhas e histórico",
    { discards: [aDiscard({ errorType: "another" })] },
    { discards: [aDiscard({ errorType: "another", restoredAt: at(14, 6) })] },
  ],
])("when %s leaves the screen the focus stays close to it", async (name, region, before, after) => {
  const { console } = await open(new FakeConsole({ ...failingStatus, history: { ...nothing, ...before } }));
  button(name).focus();

  await change(console, { history: { ...nothing, ...after } });

  await waitFor(() => expect(screen.getByRole("region", { name: region })).toHaveFocus());
});

test("a page that only opened takes the focus from nobody", async () => {
  await open(new FakeConsole(failingStatus));
  await seconds(3);

  expect(document.body).toHaveFocus();
});

test("a screen reader hears of a problem once, however many messages fail", async () => {
  const { console } = await open(new FakeConsole(calmStatus));
  const aloud = screen.getAllByRole("status")[0];
  expect(aloud).toHaveTextContent("Nada a fazer.");

  await change(console, failingStatus);
  await waitFor(() => expect(aloud).toHaveTextContent("Falha: cobranças falharam."));

  await change(console, { conditions: [aCondition({ count: 16 })] });
  await waitFor(() => expect(headline()).toHaveTextContent("16 cobranças falharam"));
  expect(aloud).toHaveTextContent("Falha: cobranças falharam.");
});

test("a screen reader hears what came of a resend when all of it is known", async () => {
  const { console } = await open(new FakeConsole(failingStatus));
  const result = detail().getAllByRole("status")[0];
  expect(result).toBeEmptyDOMElement();

  await change(console, { history: { occurrences: [], discards: [], resends: [aResend({ done: 0 })] } });
  await waitFor(() => expect(result).toHaveTextContent("1 sem resultado ainda"));
  expect(result).toHaveAttribute("aria-busy", "true");

  await change(console, { history: { occurrences: [], discards: [], resends: [aResend()] } });
  await waitFor(() => expect(result).toHaveTextContent("1 concluída"));
  expect(result).toHaveAttribute("aria-busy", "false");
});

test("the group that nobody chose stays the same until nothing is failing", async () => {
  const { console } = await open(new FakeConsole({ ...failingStatus, groups: [aGroup(), otherGroup] }));
  expect(detail().getByRole("heading", { name: "O provedor respondeu fora do contrato" })).toBeVisible();

  await change(console, { groups: [otherGroup] });
  expect(await detail().findByText("Nenhuma falha aberta neste grupo.")).toBeVisible();
  expect(detail().getByRole("heading", { name: "O provedor respondeu fora do contrato" })).toBeVisible();
  expect(openFailures()).toEqual(["0", "2"]);

  await change(console, { groups: [] });
  expect(await detail().findByRole("heading", { name: "Como ler esta tela" })).toBeVisible();
});

test("closing a group that was settled goes on to the next problem", async () => {
  const { console, user } = await open(new FakeConsole({ ...failingStatus, groups: [aGroup(), otherGroup] }));
  await user.click(link("O provedor respondeu fora do contrato"));
  await change(console, { groups: [otherGroup] });

  await user.click(await screen.findByRole("link", { name: "Fechar" }));

  expect(detail().getByRole("heading", { name: "O banco ficou fora do ar por tempo demais" })).toBeVisible();
});

test("a row opens wherever it is clicked, and is one step to come back from", async () => {
  const { user } = await open(new FakeConsole(failingStatus));
  const steps = window.history.length;

  await user.click(screen.getByRole("cell", { name: "12" }));
  expect(window.location.search).toBe(groupLink);
  await user.click(link("O provedor respondeu fora do contrato"));

  expect(window.history.length).toBe(steps + 1);
});

test("with Ctrl the browser opens it in another tab, and this one stays where it is", async () => {
  await open(new FakeConsole(failingStatus));
  const group = link("O provedor respondeu fora do contrato");
  expect(group).toHaveAttribute("href", groupLink);

  let left = false;
  const browser = (event: Event) => {
    left = !event.defaultPrevented;
    event.preventDefault();
  };
  window.addEventListener("click", browser, { once: true });
  fireEvent.click(group, { ctrlKey: true });

  expect(left).toBe(true);
  expect(window.location.search).toBe("");
});

test("on a phone the focus follows what was opened, and only once", async () => {
  vi.spyOn(window, "matchMedia").mockReturnValue({ matches: true } as MediaQueryList);
  const { user } = await open(new FakeConsole(failingStatus));

  await user.click(link("O provedor respondeu fora do contrato"));
  expect(screen.getByRole("region", { name: "Detalhe" })).toHaveFocus();

  button("Descartar").focus();
  await seconds(3);
  expect(button("Descartar")).toHaveFocus();
});

test("nothing can be resent without the broker, and it says so", async () => {
  await open(new FakeConsole({ ...failingStatus, conditions: [aCondition({ kind: "brokerDown" }), aCondition()] }));

  expect(["Reenviar 1 para testar", "Reenviar 12 mensagens", "Descartar"].map(isOff)).toEqual([true, true, false]);
  expect(screen.getByText("Reenviar depende do RabbitMQ, que não responde agora.")).toBeVisible();
});

test("the question before a resend cannot be answered after the broker went away", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(button("Reenviar 12 mensagens"));
  const confirm = within(screen.getByRole("dialog")).getByRole("button", { name: "Reenviar 12 mensagens" });

  await change(console, { conditions: [aCondition({ kind: "brokerDown" }), aCondition()] });
  await waitFor(() => expect(confirm).toHaveAttribute("aria-disabled", "true"));
  await user.click(confirm);

  expect(screen.getByRole("dialog")).toBeVisible();
  expect(console.asked).toEqual([]);
});

test("a discard asks why, takes what was on screen and can be undone", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));

  await user.click(button("Descartar"));
  await change(console, { groups: [aGroup({ open: 16, lastFailedAt: at(14, 5, 20) })] });
  await screen.findByRole("button", { name: "Reenviar 16 mensagens" });
  const reasons = screen.getByRole("group", { name: "Por que descartar 12 mensagens?" });
  await user.click(within(reasons).getByRole("button", { name: "Dados de teste" }));
  expect(button("Descartar")).toHaveFocus();
  expect(console.asked.at(-1)).toEqual({
    path: "/api/discards",
    body: expect.objectContaining({ reason: "testData", upTo: at(14, 2, 13) }),
  });

  await change(console, { ...calmStatus, history: { occurrences: [], resends: [], discards: [aDiscard()] } });
  const [restore] = await screen.findAllByRole("button", { name: "Restaurar todas" });
  await user.click(restore as HTMLElement);

  expect(console.asked.at(-1)?.path).toBe("/api/discards/discard-1/restore");
});

test.each([
  ["Reenviar 1 para testar", {}],
  ["Parar", { resends: [aResend({ finishedAt: null, requested: 12, sent: 7 })] }],
  ["Restaurar todas", { discards: [aDiscard({ errorType: "another" })] }],
])("%s is asked only once while the numbers are still from before it", async (name, past) => {
  const history = { occurrences: [], resends: [], discards: [], ...past };
  const { console, user } = await open(new FakeConsole({ ...failingStatus, history }));

  await user.click(button(name));
  await seconds(2);
  await user.click(button(name));

  expect(console.asked).toHaveLength(1);
});

test("a discard is asked only once while the numbers are still from before it", async () => {
  const { console, user } = await open(new FakeConsole(failingStatus));
  await user.click(button("Descartar"));
  await user.click(button("Dados de teste"));
  await seconds(2);

  await user.click(button("Descartar"));

  expect(console.asked).toHaveLength(1);
  expect(screen.queryByRole("button", { name: "Dados de teste" })).not.toBeInTheDocument();
});

test("one that is on its way is not told as failed", async () => {
  const console = new FakeConsole({ ...failingStatus, groups: [aGroup({ open: 1, resent: 1 })] });
  console.messages = [aMessage, { ...aMessage, id: "failure-2", status: "resent" }];
  await open(console);

  const [, open_, resent] = within(await detail().findByRole("table")).getAllByRole("row");
  expect(open_).toHaveTextContent("2 vezes");
  expect(resent).toHaveTextContent("a caminho");
});

test.each([
  ["messages of a group", groupLink],
  ["message", messageLink],
])("the %s stays on the screen while a new look at it fails", async (_, address) => {
  const console = new FakeConsole(failingStatus);
  console.messages = [aMessage];
  console.failure = aFailure;
  linkTo(address);
  await open(console);
  await detail().findByText("…a571c2e4");

  console.down = true;
  await seconds(3);

  expect(detail().getByText("…a571c2e4")).toBeVisible();
});

test("the messages of a group show up by themselves once they can be read", async () => {
  const console = new FakeConsole({ ...failingStatus, groups: [aGroup(), otherGroup] });
  console.messages = [aMessage];
  const { user } = await open(console);
  console.down = true;
  await user.click(link("O banco ficou fora do ar por tempo demais"));
  expect(await detail().findByText(/^O console não conseguiu ler as mensagens/)).toBeVisible();

  console.down = false;
  await seconds(2);

  expect(await detail().findByRole("link", { name: "…a571c2e4" })).toBeVisible();
});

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

  await user.click(await screen.findByRole("link", { name: "Ver o pedido inteiro" }));
  expect(await detail().findByText(/cliente-07/)).toHaveTextContent("aceito, sem resultado da cobrança");
  expect(lines()[0]).toBe("14:02:10 Pedido aceito");
  expect(link("Abrir o trace no Jaeger")).toHaveAttribute("href", anOrder.trace);
  expect(screen.queryByRole("link", { name: "Ver a falha" })).not.toBeInTheDocument();
  expect(screen.getByRole("region", { name: "Detalhe" })).toHaveFocus();

  await user.click(link("Voltar à mensagem"));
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
  await user.click(await screen.findByRole("link", { name: "Ver a falha" }));

  expect(window.location.search).toBe(messageLink);
  expect(await screen.findByRole("button", { name: "Reenviar esta mensagem" })).toBeVisible();
});

test("looking up an order does not close the group that was open", async () => {
  const console = new FakeConsole(failingStatus);
  console.order = anOrder;
  linkTo(groupLink);
  const { user } = await open(console);

  await user.type(screen.getByRole("textbox", { name: "Pedido" }), `${anOrder.id}{Enter}`);
  await user.click(await screen.findByRole("link", { name: "Voltar ao grupo" }));

  expect(window.location.search).toBe(groupLink);
});

async function openMessage(failure = aFailure) {
  const console = new FakeConsole(failingStatus);
  console.failure = failure;
  linkTo(messageLink);
  const page = await open(console);
  await detail().findByRole("heading", { name: "Pedido …a571c2e4" });
  return page;
}

test("a message is sent again only after it shows what became of the last time", async () => {
  const { console, user } = await openMessage();
  await user.click(button("Reenviar esta mensagem"));
  await seconds(2);
  await user.click(button("Reenviar esta mensagem"));
  expect(console.asked).toHaveLength(1);

  const again = [
    { at: at(14, 5, 24), kind: "resent", detail: null } as const,
    { at: at(14, 5, 25), kind: "failed", detail: null } as const,
  ];
  console.failure = { ...aFailure, events: [...aFailure.events, ...again] };
  await seconds(2);
  await waitFor(() => expect(isOff("Reenviar esta mensagem")).toBe(false));
  await user.click(button("Reenviar esta mensagem"));
  expect(console.asked).toHaveLength(2);
});

test.each([
  ["group", groupLink],
  ["message", messageLink],
])("the page of a %s says when a charge is too old to be sent again without looking", async (_, address) => {
  const yesterday = at(14, 0, 0, 3);
  const console = new FakeConsole({ ...failingStatus, groups: [aGroup({ firstFailedAt: yesterday })] });
  console.failure = { ...aFailure, events: [{ at: yesterday, kind: "failed", detail: null }] };
  linkTo(address);
  await open(console);

  expect(await detail().findByText(/^Cobrança com mais de um dia/)).toBeVisible();
});

test("a message is not sent again without the broker", async () => {
  const { console } = await openMessage();
  expect(isOff("Reenviar esta mensagem")).toBe(false);

  await change(console, { conditions: [aCondition({ kind: "brokerDown" })] });

  await waitFor(() => expect(isOff("Reenviar esta mensagem")).toBe(true));
});

test("a message that the broker refused says so and can be sent again", async () => {
  const { console, user } = await openMessage();
  await user.click(button("Reenviar esta mensagem"));

  const resends = [aResend({ sent: 0, done: 0, refused: 1 })];
  await change(console, { history: { occurrences: [], discards: [], resends } });

  expect(await detail().findByText(/1 recusada pelo RabbitMQ e continua aberta/)).toBeVisible();
  expect(isOff("Reenviar esta mensagem")).toBe(false);
});

test.each([
  ["group", groupLink, "Reenviar 1 para testar"],
  ["message", messageLink, "Reenviar esta mensagem"],
])("an error of a %s leaves the screen when something else is asked for", async (_, address, resend) => {
  const console = new FakeConsole(failingStatus);
  console.failure = aFailure;
  linkTo(address);
  const { user } = await open(console);
  console.answers = 409;
  await user.click(await screen.findByRole("button", { name: resend }));
  expect(await screen.findByRole("alert")).toHaveTextContent("A situação mudou desde a última leitura.");

  console.answers = 202;
  await user.click(button("Descartar"));
  await user.click(button("Dados de teste"));

  await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
});

test.each([
  [1, "Restaurar"],
  [12, "Restaurar todas"],
])("a discard of %i can be undone from the page of the message", async (count, name) => {
  const { console, user } = await openMessage({
    ...aFailure,
    status: "discarded",
    discard: { id: "discard-1", count, reason: "testData" },
  });

  await user.click(button(name));

  expect(console.asked.at(-1)?.path).toBe("/api/discards/discard-1/restore");
});

test("the history says when it is not all of it", async () => {
  const resends = Array.from({ length: 20 }, (_, index) => aResend({ id: `resend-${index}` }));
  const past = (some: Resend[]) => ({ history: { occurrences: [], discards: [], resends: some } });
  const { console } = await open(new FakeConsole({ ...calmStatus, ...past(resends) }));
  expect(screen.getByText("Só os 20 mais recentes de cada tipo.")).toBeVisible();

  await change(console, past(resends.slice(1)));
  await waitFor(() => expect(screen.queryByText(/mais recentes/)).not.toBeInTheDocument());
});

test("a discard for a reason that this page does not know yet does not take the page down", async () => {
  const discards = [aDiscard({ errorType: "another", reason: "handledByPhone" as DiscardReason })];
  await open(new FakeConsole({ ...failingStatus, history: { occurrences: [], resends: [], discards } }));

  expect(screen.getByText(/^Descarte de 12 cobranças: handledByPhone\./)).toBeVisible();
});

test("a link to a message cannot ask the console for something else", async () => {
  linkTo(`${groupLink}&message=../status`);
  await open(new FakeConsole(failingStatus));

  expect(await detail().findByText("O console não tem esta mensagem.")).toBeVisible();
});

const Undrawable = () => {
  throw new Error("nobody expected this");
};

test("a page that could not be drawn says so, here and in the tab", () => {
  vi.spyOn(console, "error").mockImplementation(() => {});
  render(
    <Boundary>
      <Undrawable />
    </Boundary>,
  );

  expect(headline()).toHaveTextContent("Esta tela parou por um erro.");
  expect(button("Tentar agora")).toBeVisible();
  expect(document.title).toBe("Sem dados · Mission Control");
});

test.each([
  ["another order", anOrder.id.replace("c2e4", "c2e5"), "Nenhum pedido tem este número."],
  ["the end that the lists show", "a571c2e4", "Use o número inteiro do pedido, com 36 caracteres."],
  ["something else", "a/b", "Use o número inteiro do pedido, com 36 caracteres."],
])("says so when the number is of %s", async (_, typed, answer) => {
  const console = new FakeConsole(calmStatus);
  console.order = anOrder;
  const { user } = await open(console);

  await user.type(screen.getByRole("textbox", { name: "Pedido" }), `${typed}{Enter}`);

  expect(await screen.findByText(answer)).toBeVisible();
});

test("what is opened starts from its beginning", async () => {
  const console = new FakeConsole(failingStatus);
  console.failure = aFailure;
  linkTo(messageLink);
  const { user } = await open(console);
  const pane = screen.getByRole("region", { name: "Detalhe" });
  pane.scrollTop = 300;

  await user.click(link("Voltar ao grupo"));

  expect(pane.scrollTop).toBe(0);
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

  await user.click(link("Abrir o pedido"));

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
  await user.click(link("Abrir um dos pedidos"));
  expect(window.location.search).toBe(`?order=${anOrder.id}`);
});

test("what a scenario does is said before the provider gets its first call", async () => {
  const console = new FakeConsole(calmStatus);
  const ledger = { calls: 0, charged: 0, doubleCharges: 0 };
  console.simulation = { scenario: "normal", ledger };
  const { user } = await open(console);
  expect(await screen.findByText(/^Não faz parte do console/)).toBeVisible();

  console.simulation = { scenario: "offline", ledger };
  await user.click(screen.getByRole("button", { name: "Provedor fora do ar" }));

  expect(await screen.findByText("As cobranças esperam na fila até ele voltar.")).toBeVisible();
});

test("a simulation that was not confirmed says that some orders may be out", async () => {
  const console = new FakeConsole(calmStatus);
  console.simulation = { scenario: "normal", ledger: { calls: 0, charged: 0, doubleCharges: 0 } };
  const { user } = await open(console);
  console.answers = "silence";

  await user.click(await screen.findByRole("button", { name: "Provedor fora do ar" }));

  expect(await screen.findByRole("alert")).toHaveTextContent("parte deles pode ter saído");
});

test("the statement of the provider goes away when it could not be read again", async () => {
  const console = new FakeConsole(calmStatus);
  console.simulation = { scenario: "normal", ledger: { calls: 25, charged: 11, doubleCharges: 0 } };
  await open(console);
  expect(await screen.findByText(/^Extrato do provedor: 25 chamadas/)).toBeVisible();

  console.down = true;
  await seconds(3);

  expect(await screen.findByText("Sem leitura do extrato agora.")).toBeVisible();
});

test("without a simulated provider there is no bar, and nobody keeps asking for it", async () => {
  const { console } = await open(new FakeConsole(calmStatus));
  await seconds(10);

  expect(screen.queryByText("Simulação")).not.toBeInTheDocument();
  expect(console.looksAtTheSimulation).toBe(1);
});
