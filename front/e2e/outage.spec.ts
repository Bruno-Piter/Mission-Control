import { execFileSync } from "node:child_process";
import { expect, test } from "./console";

test.skip(!!process.env.BASE_URL, "these stop and kill containers of docker compose");

const run = (command: string) => {
  const [file = "", ...args] = command.split(" ");
  execFileSync(file, args, { stdio: "pipe" });
};

test("the page finds the console again after it was away", async ({ console }) => {
  await console.open();

  run("docker compose stop admin-api");
  await expect(console.headline).toHaveText(/^Sem contato com o console desde/);
  await console.expectAccessible();

  run("docker compose start admin-api");
  await expect(console.headline).toHaveText("Nada a fazer.");
});

test("a worker killed while charging comes back, finishes the job and charges nobody twice", async ({ console }) => {
  await console.open();
  const before = await console.orders();
  const ledger = await console.ledger();

  // The provider has the money of the first orders, and nobody on this side knows it yet.
  await console.simulate("Cobrou, mas a resposta se perdeu");
  await expect.poll(async () => (await console.ledger()).charges).toBeGreaterThan(ledger.charges);
  run("docker compose kill billing-worker");
  await console.simulate("Provedor normal");
  await expect(console.headline).toHaveText("billing-worker está fora do ar.");
  await console.expectAccessible();

  run(await console.command());
  await expect(console.headline).toHaveText("Nada a fazer.");
  await console.expectOrders({
    accepted: before.accepted + 12,
    charged: before.charged + 11,
    declined: before.declined + 1,
  });
  await expect.poll(() => console.ledger()).toMatchObject({ charges: ledger.charges + 11, twice: 0 });
});

test("orders keep coming in while the broker is dead, and are charged once it is back", async ({ console, page }) => {
  await console.open();
  const before = await console.orders();

  run("docker compose kill rabbitmq");
  await expect(console.headline).toHaveText("O RabbitMQ não responde.");
  await console.simulate("Cobrou, mas a resposta se perdeu");
  await console.simulate("Provedor normal");
  await expect(page.getByText("12 eventos guardados no banco")).toBeVisible();
  await console.expectAccessible();

  run(await console.command());
  await expect(console.headline).toHaveText("Nada a fazer.", { timeout: 90_000 });
  await console.expectOrders({
    accepted: before.accepted + 12,
    charged: before.charged + 11,
    declined: before.declined + 1,
  });
});
