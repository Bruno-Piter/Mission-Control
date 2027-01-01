import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    // The same paths nginx serves in production, so the browser only ever knows one address.
    proxy: { "/api": "http://127.0.0.1:5080" },
  },
  test: {
    environment: "jsdom",
    setupFiles: "test/setup.ts",
    include: ["test/**/*.test.{ts,tsx}"],
    testTimeout: 15_000,
  },
});
