import { expect, test } from "./console";

/** The story that the readme tells, in the same order. */
test("an incident, from the first failure to the last order", async ({ console, page, request }) => {
  const { headline, detail } = console;

  await console.open();
  await console.expectAccessible();
  const before = await console.orders();
  const ledger = await console.ledger();

  await test.step("the provider changes its answer: twelve failures, one row", async () => {
    await console.simulate("Provedor mudou a resposta");
    await expect(headline).toHaveText("12 cobranças falharam e não voltam sozinhas.");
    await expect(page).toHaveTitle("Falha: 12 cobranças falharam · Mission Control");
    await expect(page.getByRole("row", { name: /O provedor respondeu fora do contrato/ })).toHaveCount(1);
    await console.expectAccessible();
  });

  await test.step("a test with one, before anything was fixed, fails and changes nothing", async () => {
    await console.press("Reenviar 1 para testar");
    await expect(detail).toContainText("1 devolvida à fila, 1 voltou a falhar");
    await expect(headline).toHaveText("12 cobranças falharam e não voltam sozinhas.");
  });

  await test.step("the provider is fixed, and the same test goes through", async () => {
    await console.simulate("Provedor normal");
    await console.press("Reenviar 1 para testar");
    await expect(detail).toContainText("1 devolvida à fila, 1 concluída");
    await expect(headline).toHaveText("11 cobranças falharam e não voltam sozinhas.");
  });

  await test.step("only then the other eleven go, after one question", async () => {
    await console.press("Reenviar 11 mensagens");
    await console.expectAccessible();
    await page.getByRole("dialog").getByRole("button", { name: "Reenviar 11 mensagens" }).click();
    await expect(headline).toHaveText("Nada a fazer.");
    await expect(detail).toContainText("11 devolvidas à fila, 11 concluídas");
  });

  await test.step("every order has an end, and nobody was charged twice", async () => {
    await console.expectOrders({
      accepted: before.accepted + 12,
      charged: before.charged + 11,
      declined: before.declined + 1,
    });
    // The twelve that failed, one before the fix, one after it and the other eleven.
    const calls = ledger.calls + 25;
    await expect.poll(() => console.ledger()).toEqual({ calls, charges: ledger.charges + 11, twice: 0 });
  });

  await test.step("one of the orders tells all of it, and so does its trace", async () => {
    await page.getByRole("link", { name: "Abrir um dos pedidos" }).click();
    const story = detail.getByRole("listitem");
    await expect(story.last()).toHaveText(/Cliente avisado$/);
    await expect(story.first()).toHaveText(/Pedido aceito$/);
    await expect(story.filter({ hasText: "Cobrança devolvida à fila" })).not.toHaveCount(0);
    await console.expectAccessible();

    const link = await detail.getByRole("link", { name: "Abrir o trace no Jaeger" }).getAttribute("href");
    await expect
      .poll(async () => {
        const trace = await (await request.get(`${link}`.replace("/trace/", "/api/traces/"))).json();
        const services = Object.values<{ serviceName: string }>(trace.data?.[0]?.processes ?? {});
        return [...new Set(services.map(({ serviceName }) => serviceName))].sort();
      })
      .toEqual(["admin-api", "billing-worker", "notifier-worker", "order-api", "payment-simulator"]);
  });
});
