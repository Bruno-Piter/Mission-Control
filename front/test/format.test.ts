import { expect, test } from "vitest";
import { clock, duration } from "../src/text/format";
import { at, now } from "./samples";

test.each([
  [at(14, 5, 23), "0 s"],
  [at(14, 5, 22), "1 s"],
  [at(14, 2, 11), "3 min 12 s"],
  [at(14, 3, 23), "2 min"],
  [at(12, 0, 0), "2 h 5 min"],
  [at(13, 4, 23, 3), "1 d 1 h"],
])("an outage that started at %s lasted %s", (from, expected) => {
  expect(duration(from, now)).toBe(expected);
});

test("a clock that is ahead does not give a negative time", () => {
  expect(duration(at(14, 5, 30), now)).toBe("0 s");
});

test("the date only shows up when it is not today", () => {
  expect(clock(at(9, 1, 2), now)).toBe("09:01:02");
  expect(clock(at(23, 58, 0, 3), now)).toBe("03/01 23:58:00");
});
