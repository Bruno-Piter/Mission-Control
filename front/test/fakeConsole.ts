import { delay, HttpResponse, http } from "msw";
import { setupServer } from "msw/node";
import type { FailureDetail, FailureItem, OrderStory, Simulation, Status } from "../src/api";

export const server = setupServer();

/** An admin-api whose state the test can change while the page is open. */
export class FakeConsole {
  /** What the page asked it to do, as "path body". */
  readonly asked: { path: string; body: unknown }[] = [];
  messages: FailureItem[] = [];
  failure?: FailureDetail;
  order?: OrderStory;
  /** Left out, like in an installation with a real provider. */
  simulation?: Simulation;
  /** How it answers an action: with a status, "silence" when the connection is lost, or "never". */
  answers: number | "silence" | "never" = 202;
  down = false;
  /** Keeps answering, always with the same look. */
  stuck = false;
  looks = 0;
  looksAtTheSimulation = 0;

  constructor(public status: Status) {
    server.use(
      http.get("/api/status", () => {
        if (this.down) return new HttpResponse(null, { status: 502 });
        if (!this.stuck) this.looks++;
        return HttpResponse.json({
          ...this.status,
          at: new Date(Date.parse(this.status.at) + this.looks).toISOString(),
        });
      }),
      http.get("/api/failures/messages", () =>
        this.down
          ? new HttpResponse(null, { status: 502 })
          : HttpResponse.json({ total: this.messages.length, messages: this.messages }),
      ),
      http.get("/api/failures/:id", () => {
        if (this.down) return new HttpResponse(null, { status: 502 });
        return this.failure ? HttpResponse.json(this.failure) : new HttpResponse(null, { status: 404 });
      }),
      http.get("/api/orders/:id", ({ params }) => {
        if (this.down) return new HttpResponse(null, { status: 502 });
        return this.order?.id === params.id ? HttpResponse.json(this.order) : new HttpResponse(null, { status: 404 });
      }),
      http.get("/api/simulation", () => {
        this.looksAtTheSimulation++;
        if (this.down) return new HttpResponse(null, { status: 502 });
        return this.simulation ? HttpResponse.json(this.simulation) : new HttpResponse(null, { status: 404 });
      }),
      http.post("/api/*", async ({ request }) => {
        const body = (await request.json()) as { scenario?: string };
        const path = new URL(request.url).pathname;
        this.asked.push({ path, body });
        if (this.answers === "silence") return HttpResponse.error();
        if (this.answers === "never") return delay("infinite");
        return HttpResponse.json(
          {
            id: path.includes("discard") ? "discard-1" : "resend-1",
            orders: body.scenario === "normal" ? [] : [this.order?.id],
          },
          { status: this.answers },
        );
      }),
    );
  }
}
