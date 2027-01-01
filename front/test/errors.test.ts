import { expect, test } from "vitest";
import { guidance } from "../src/text/errors";

// As the console gets them from the workers. With a name that does not match, the person is told
// that there is no guidance, and nothing else breaks.
test.each([
  "ChargeOutcomeUnknownException",
  "DatabaseUnavailableException",
  "JsonException",
  "JsonReaderException",
  "ProviderUnavailableException",
  "SerializationException",
  "UnexpectedProviderAnswerException",
  "UnknownMessageType",
])("there is guidance for %s", (type) => {
  expect(guidance(type).title).not.toBe(type);
});

// Both can be in the same queue, and the list only shows the title and the queue.
test("what is not JSON and what is JSON of another shape have different names", () => {
  expect(guidance("JsonReaderException").title).not.toBe(guidance("JsonException").title);
});

test.each(["ChargeOutcomeUnknownException", "ProviderUnavailableException", "UnexpectedProviderAnswerException"])(
  "the customer of a %s may have paid, and discarding it gives nothing back",
  (type) => {
    expect(guidance(type).next).toContain("Descartar não estorna.");
  },
);
