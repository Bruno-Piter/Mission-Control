const time = new Intl.DateTimeFormat("pt-BR", { hour: "2-digit", minute: "2-digit", second: "2-digit" });
const day = new Intl.DateTimeFormat("pt-BR", { day: "2-digit", month: "2-digit" });
const number = new Intl.NumberFormat("pt-BR");
const currency = new Intl.NumberFormat("pt-BR", { style: "currency", currency: "BRL" });

export const money = (amount: number) => currency.format(amount);

export function clock(at: string, now: string) {
  const then = new Date(at);
  const today = then.toDateString() === new Date(now).toDateString();
  return today ? time.format(then) : `${day.format(then)} ${time.format(then)}`;
}

export const isAfter = (one: string, other: string) => Date.parse(one) > Date.parse(other);

const units = [
  ["d", 86_400],
  ["h", 3_600],
  ["min", 60],
  ["s", 1],
] as const;

/** The two largest units, like "2 h 14 min". */
export function duration(from: string, to: string) {
  const seconds = Math.max(0, Math.round((Date.parse(to) - Date.parse(from)) / 1000));
  const largest = units.findIndex(([, size]) => seconds >= size);
  if (largest < 0) return "0 s";

  let rest = seconds;
  const parts = units.slice(largest, largest + 2).map(([unit, size]) => {
    const amount = Math.floor(rest / size);
    rest -= amount * size;
    return amount > 0 ? `${amount} ${unit}` : "";
  });
  return parts.filter(Boolean).join(" ");
}

/** "12 cobranças", "1 cobrança", or only "cobranças" without an amount. */
export const count = (amount: number | undefined, one: string, many: string) =>
  amount === undefined ? many : `${number.format(amount)} ${amount === 1 ? one : many}`;

/** Order ids start with the time they were created, so neighbours only differ at the end. */
export const shortId = (id: string) => `…${id.slice(-8)}`;
