const time = new Intl.DateTimeFormat("pt-BR", { hour: "2-digit", minute: "2-digit", second: "2-digit" });
const day = new Intl.DateTimeFormat("pt-BR", { day: "2-digit", month: "2-digit" });
const number = new Intl.NumberFormat("pt-BR");
const currency = new Intl.NumberFormat("pt-BR", { style: "currency", currency: "BRL" });

export const money = (amount: number) => currency.format(amount);

/** A dash is a number that could not be read. */
export const figure = (amount?: number | null) => (amount == null ? "–" : number.format(amount));

export const dated = (at: string) => `${day.format(new Date(at))} ${time.format(new Date(at))}`;

const isToday = (at: string, now: string) => new Date(at).toDateString() === new Date(now).toDateString();

export const clock = (at: string, now: string) => (isToday(at, now) ? time.format(new Date(at)) : dated(at));

/** The same inside a sentence: "às 14:02:58", "em 03/01 às 23:58:00". */
export const when = (at: string, now: string) =>
  `${isToday(at, now) ? "" : `em ${day.format(new Date(at))} `}às ${time.format(new Date(at))}`;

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
