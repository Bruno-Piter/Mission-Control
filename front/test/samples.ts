import type {
  Condition,
  Discard,
  FailureDetail,
  FailureGroup,
  FailureItem,
  OrderEvent,
  OrderStory,
  Resend,
  Status,
} from "../src/api";

/** Local time, so the tests read the same in any time zone. */
export const at = (hour: number, minute = 0, second = 0, day = 4) =>
  new Date(2027, 0, day, hour, minute, second).toISOString();

export const now = at(14, 5, 23);

export const aCondition = (over: Partial<Condition> = {}): Condition => ({
  kind: "failures",
  severity: "fault",
  subject: "billing-ordercreated",
  count: 12,
  since: at(14, 2, 11),
  reason: null,
  order: null,
  ...over,
});

export const aGroup = (over: Partial<FailureGroup> = {}): FailureGroup => ({
  queue: "billing-ordercreated",
  errorType: "UnexpectedProviderAnswerException",
  open: 12,
  resent: 0,
  firstFailedAt: at(14, 2, 11),
  lastFailedAt: at(14, 2, 13),
  amount: 3482.1,
  ...over,
});

export const aResend = (over: Partial<Resend> = {}): Resend => ({
  id: "resend-1",
  queue: "billing-ordercreated",
  errorType: "UnexpectedProviderAnswerException",
  requestedAt: at(14, 2, 58),
  finishedAt: at(14, 2, 59),
  requested: 1,
  sent: 1,
  refused: 0,
  skipped: 0,
  stopped: 0,
  done: 1,
  failedAgain: 0,
  ...over,
});

export const aDiscard = (over: Partial<Discard> = {}): Discard => ({
  id: "discard-1",
  queue: "billing-ordercreated",
  errorType: "UnexpectedProviderAnswerException",
  count: 12,
  left: 12,
  reason: "testData",
  discardedAt: at(14, 5),
  restoredAt: null,
  ...over,
});

export const aMessage: FailureItem = {
  id: "failure-1",
  orderId: "0192f6a0-0000-7000-8000-0000a571c2e4",
  amount: 120,
  status: "open",
  timesFailed: 2,
  firstFailedAt: at(14, 2, 11),
  lastFailedAt: at(14, 2, 39),
};

export const aFailure: FailureDetail = {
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
  discard: null,
};

export const anEvent = (kind: OrderEvent["kind"], over: Partial<OrderEvent> = {}): OrderEvent => ({
  at: at(14, 2),
  kind,
  detail: null,
  failure: null,
  ...over,
});

/** The order of that failure, from the beginning. */
export const anOrder: OrderStory = {
  id: "0192f6a0-0000-7000-8000-0000a571c2e4",
  customerId: "cliente-07",
  amount: 120,
  status: "accepted",
  trace: "http://localhost:16686/trace/4bf92f3577b34da6a3ce929d0e0e4736",
  events: [
    anEvent("accepted", { at: at(14, 2, 10) }),
    ...aFailure.events.map((event) => ({ ...event, failure: aFailure })),
  ],
};

/** All well, with nothing ever having gone wrong. */
export const calmStatus: Status = {
  at: now,
  conditions: [],
  stages: [
    { service: "order-api", queue: "orders-progress", alive: true, ready: 0, inProgress: 0, waiting: null },
    { service: "billing-worker", queue: "billing-ordercreated", alive: true, ready: 0, inProgress: 0, waiting: null },
    {
      service: "notifier-worker",
      queue: "notifier-billingcompleted",
      alive: true,
      ready: 0,
      inProgress: 0,
      waiting: null,
    },
  ],
  orders: { accepted: 32, charged: 31, declined: 1, failing: 0, discarded: 0, waiting: 0, eventsToSend: 0 },
  groups: [],
  history: { occurrences: [], resends: [], discards: [] },
};

export const failingStatus: Status = {
  ...calmStatus,
  conditions: [aCondition()],
  orders: { accepted: 32, charged: 19, declined: 1, failing: 12, discarded: 0, waiting: 0, eventsToSend: 0 },
  groups: [aGroup()],
};
