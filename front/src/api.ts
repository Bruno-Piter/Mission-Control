export type Severity = "fault" | "caution" | "active";

export type ConditionKind =
  | "databaseDown"
  | "brokerDown"
  | "ordersRefused"
  | "serviceDown"
  | "failures"
  | "lostOrders"
  | "lostNotices"
  | "waiting"
  | "disconnected"
  | "unreadFailures"
  | "eventsNotSent"
  | "resending";

export interface Condition {
  kind: ConditionKind;
  severity: Severity;
  /** The service or queue it is about. */
  subject: string;
  count: number;
  since: string;
  /** The type of the error that keeps messages waiting. */
  reason: string | null;
  /** The oldest one, when it is about orders that stopped. */
  order: string | null;
}

export interface Stage {
  service: string;
  queue: string;
  alive: boolean;
  /** Null when the broker could not be asked. */
  ready: number | null;
  inProgress: number | null;
  waiting: { since: string; reason: string } | null;
}

export interface OrdersLine {
  accepted: number;
  charged: number;
  declined: number;
  /** These three are null while the console's own database is away. order-api alone cannot tell them apart. */
  failing: number | null;
  discarded: number | null;
  waiting: number | null;
  eventsToSend: number;
}

export interface FailureGroup {
  queue: string;
  errorType: string;
  open: number;
  /** Back in the queue, with no result yet. */
  resent: number;
  firstFailedAt: string;
  lastFailedAt: string;
  /** Of the open ones. */
  amount: number;
}

export interface Occurrence {
  kind: ConditionKind;
  severity: Severity;
  subject: string;
  startedAt: string;
  endedAt: string | null;
  count: number;
}

export interface Resend {
  id: string;
  queue: string;
  errorType: string;
  requestedAt: string;
  finishedAt: string | null;
  requested: number;
  sent: number;
  refused: number;
  skipped: number;
  stopped: number;
  done: number;
  failedAgain: number;
}

export type DiscardReason = "solvedElsewhere" | "testData" | "noLongerNeeded" | "invalidMessage";

export interface Discard {
  id: string;
  queue: string;
  errorType: string;
  count: number;
  /** Still discarded. The others were already on their way and went through. */
  left: number;
  reason: DiscardReason;
  discardedAt: string;
  restoredAt: string | null;
}

/** One look at the whole system. Null in `orders`, `groups`, `history` and the queue counts is "could not look". */
export interface Status {
  at: string;
  /** Worst first. */
  conditions: Condition[];
  stages: Stage[];
  orders: OrdersLine | null;
  groups: FailureGroup[] | null;
  history: { occurrences: Occurrence[]; resends: Resend[]; discards: Discard[] } | null;
}

export type FailureStatus = "open" | "resent" | "done" | "discarded";

export interface FailureItem {
  id: string;
  orderId: string | null;
  amount: number | null;
  status: FailureStatus;
  timesFailed: number;
  firstFailedAt: string;
  lastFailedAt: string;
}

export interface FailureDetail {
  id: string;
  queue: string;
  messageKey: string;
  messageType: string;
  orderId: string | null;
  amount: number | null;
  status: FailureStatus;
  errorType: string;
  errorMessage: string;
  stackTrace: string | null;
  traceId: string | null;
  body: string;
  headers: Record<string, string | null>;
  events: FailureEvent[];
  /** While it is discarded. All of `count` come back together. */
  discard: { id: string; count: number; reason: DiscardReason } | null;
}

export interface FailureEvent {
  at: string;
  kind: "failed" | "resent" | "done" | "discarded" | "restored";
  detail: string | null;
}

/** What every service knows about one order, put together. */
export interface OrderStory {
  id: string;
  customerId: string;
  amount: number;
  status: "accepted" | "charged" | "declined" | "notified" | "inconsistent";
  /** The address of its trace. */
  trace: string | null;
  events: OrderEvent[];
}

export interface OrderEvent {
  at: string;
  kind: FailureEvent["kind"] | "accepted" | "charged" | "declined" | "notified";
  detail: string | null;
  /** The message about the order that this happened to, when it is one that failed. */
  failure: Pick<FailureDetail, "id" | "queue" | "errorType"> | null;
}

export type Scenario = "contractChanged" | "offline" | "lostAnswer" | "normal";

export interface Simulation {
  scenario: Scenario;
  /** What the provider itself says that it charged. */
  ledger: { calls: number; charged: number; doubleCharges: number };
}

export type GroupKey = Pick<FailureGroup, "queue" | "errorType">;

/** Something changed since the sample that the person decided on. */
export class Conflict extends Error {}

/** 404. Any other error says nothing about whether it exists. */
export class NotFound extends Error {}

export const getStatus = (signal: AbortSignal) => read<Status>("/api/status", signal);

export const getMessages = ({ queue, errorType }: GroupKey, signal: AbortSignal) =>
  read<{ total: number; messages: FailureItem[] }>(
    `/api/failures/messages?${new URLSearchParams({ queue, errorType })}`,
    signal,
  );

export const getFailure = (id: string, signal: AbortSignal) =>
  read<FailureDetail>(`/api/failures/${encodeURIComponent(id)}`, signal);

export const getOrder = (id: string, signal: AbortSignal) =>
  read<OrderStory>(`/api/orders/${encodeURIComponent(id)}`, signal);

export const getSimulation = (signal: AbortSignal) => read<Simulation>("/api/simulation", signal);

export const runSimulation = (scenario: Scenario) => post<{ orders: string[] }>("/api/simulation", { scenario });

/** Takes the group as it was on screen. What failed after that is not part of the decision. */
export const resendGroup = ({ queue, errorType, lastFailedAt }: FailureGroup, limit?: number) =>
  post<{ id: string; requested: number }>("/api/resends", { queue, errorType, upTo: lastFailedAt, limit });

export const resendMessage = (id: string) => post<{ id: string }>(`/api/failures/${id}/resend`);

export const stopResend = (id: string) => post(`/api/resends/${id}/stop`);

export const discardGroup = ({ queue, errorType, lastFailedAt }: FailureGroup, reason: DiscardReason) =>
  post<{ id: string; count: number }>("/api/discards", { queue, errorType, upTo: lastFailedAt, reason });

export const discardMessage = (id: string, reason: DiscardReason) => post(`/api/failures/${id}/discard`, { reason });

export const restoreDiscard = (id: string) => post(`/api/discards/${id}/restore`);

const PATIENCE = 5_000;

async function read<T>(path: string, signal: AbortSignal): Promise<T> {
  return answer(await fetch(path, { signal: AbortSignal.any([signal, AbortSignal.timeout(PATIENCE)]) }));
}

async function post<T>(path: string, body: unknown = {}): Promise<T> {
  return answer(
    await fetch(path, {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify(body),
      signal: AbortSignal.timeout(PATIENCE),
    }),
  );
}

async function answer<T>(response: Response): Promise<T> {
  if (response.status === 409) throw new Conflict();
  if (response.status === 404) throw new NotFound();
  if (!response.ok) throw new Error(`${response.url} answered ${response.status}`);
  return response.status === 204 ? (undefined as T) : response.json();
}
