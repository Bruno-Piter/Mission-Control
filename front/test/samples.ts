import type { Condition, FailureGroup, Resend, Status } from "../src/api";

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
