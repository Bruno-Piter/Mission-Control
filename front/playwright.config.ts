import { defineConfig } from "@playwright/test";

/** Against `docker compose up --build --wait`, unless BASE_URL says otherwise. */
export default defineConfig({
  testDir: "e2e",
  // One system for all of them, and some of them break it.
  workers: 1,
  timeout: 120_000,
  expect: { timeout: 30_000 },
  forbidOnly: !!process.env.CI,
  reporter: process.env.CI ? [["list"], ["html", { open: "never" }]] : "list",
  use: {
    baseURL: process.env.BASE_URL ?? "http://localhost:8080",
    viewport: { width: 1000, height: 640 },
    locale: "pt-BR",
    timezoneId: "America/Sao_Paulo",
    trace: "retain-on-failure",
  },
});
