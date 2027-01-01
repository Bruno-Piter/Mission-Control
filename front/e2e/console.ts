import AxeBuilder from "@axe-core/playwright";
import { test as base, expect, type Locator, type Page } from "@playwright/test";

export class Console {
  readonly headline: Locator;
  readonly detail: Locator;
  readonly simulation: Locator;

  constructor(readonly page: Page) {
    this.headline = page.getByRole("heading", { level: 1 });
    this.detail = page.getByRole("region", { name: "Detalhe" });
    this.simulation = page.getByRole("region", { name: "Simulação" });
  }

  async open() {
    await this.page.goto("/");
    await expect(this.headline).toHaveText("Nada a fazer.");
  }

  press = (name: string | RegExp) => this.page.getByRole("button", { name, exact: true }).click();

  simulate = (name: string) => this.simulation.getByRole("button", { name }).click();

  /** What the screen says to type in a terminal. */
  command = () => this.page.getByText(/^docker compose/).innerText();

  /** "Aceitos 12 = cobrados 11 + recusados 1 + em falha 0 + esperando 0" */
  async orders() {
    const line = await this.page.getByText(/^Aceitos/).innerText();
    return {
      accepted: read(line, /Aceitos (\S+)/),
      charged: read(line, /cobrados (\S+)/),
      declined: read(line, /recusados (\S+)/),
      failing: read(line, /em falha (\S+)/),
      waiting: read(line, /esperando (\S+)/),
    };
  }

  async expectOrders(totals: { accepted: number; charged: number; declined: number }) {
    await expect.poll(() => this.orders()).toEqual({ ...totals, failing: 0, waiting: 0 });
  }

  /** "Extrato do provedor: 25 chamadas, 11 cobranças, nenhuma em dobro" */
  async ledger() {
    const line = await this.simulation.getByText(/^Extrato do provedor/).innerText();
    return {
      calls: read(line, /(\S+) chamada/),
      charges: read(line, /(\S+) cobrança/),
      twice: read(line, /(\S+) em dobro/),
    };
  }

  async expectAccessible() {
    const { violations } = await new AxeBuilder({ page: this.page }).analyze();
    expect(violations.map(({ id, nodes }) => `${id}: ${nodes.map(({ target }) => target).join(", ")}`)).toEqual([]);

    // Small phones, and anybody who zooms a laptop to 400%. Only a block of code may scroll sideways.
    const size = this.page.viewportSize();
    await this.page.setViewportSize({ width: 320, height: 640 });
    const sideways = await this.page.evaluate(() =>
      [document.documentElement, ...document.body.querySelectorAll<HTMLElement>(":not(pre)")]
        .filter(({ clientWidth, scrollWidth }) => clientWidth > 0 && scrollWidth > clientWidth)
        .map(({ tagName, className }) => `${tagName} ${className}`),
    );
    expect(sideways).toEqual([]);
    if (size) await this.page.setViewportSize(size);
  }
}

/** "1.234" has thousands in it. A dash is a number that could not be read, so it must not pass for zero. */
function read(text: string, pattern: RegExp) {
  const found = text.match(pattern)?.[1] ?? "nenhuma";
  return found === "nenhuma" ? 0 : Number(found.replaceAll(".", ""));
}

export const test = base.extend<{ console: Console }>({
  console: async ({ page }, use) => use(new Console(page)),
});

export { expect };
