# Mission Control

[Português](README.md)

Twelve charges failed during the night. Whoever is on call needs to know whether the customers have paid, and whether the charges can be sent again without charging anybody twice.

Mission Control is the console that the person on call opens. It shows what stopped, since when and what to do about it, and it puts failed messages back in their queues without losing any or charging anybody twice. The tests stop the worker between two lines of code, cut the connection to the broker and to the database and, at the end, check what the payment provider charged.

C# and .NET 10, RabbitMQ 4.4, MassTransit 8, PostgreSQL 18, OpenTelemetry, React 19, TypeScript and Docker. Transactional outbox, idempotent consumers, publisher confirms, a DLQ with resend and distributed tracing.

![The console with twelve failed charges grouped into a single row, and the button that resends one of them as a test](docs/console.png)

Behind the console there is a complete flow, from order to charge to customer notice: four services that talk over RabbitMQ, each with its own database, and a simulated payment provider that can be broken in three ways. The project follows one rule:

> If an error will go away by itself, the message waits in the queue. If not, it shows up in the console at once, for somebody to deal with.

A personal project by [Bruno Piter](https://github.com/Bruno-Piter). The console speaks Portuguese; code, API and commits are in English.

## Run it

```
docker compose up --build --wait
```

You need Docker (Engine 25 or newer) and these ports free: 8080, 5080, 8081, 5672, 15672, 5432, 16686 and 4317.

- Console: http://localhost:8080
- Traces in Jaeger: http://localhost:16686
- RabbitMQ: http://localhost:15672, with `mission` / `mission`
- Orders API: http://localhost:8081/orders/summary, with the totals in JSON

To send an order without going through the console:

```sh
curl -i -X PUT http://localhost:8081/orders/7d0f1c52-3f0e-4a53-9d0a-2f6b8a3c1e77 \
  -H 'content-type: application/json' \
  -d '{"customerId":"ana","amount":120,"paymentMethod":"card"}'
```

The caller picks the id. Repeating the call creates no second order and no second charge, and another amount under the same id gets a 409. To follow the order, paste the id into the "Pedido" (order) field at the top of the console.

## One incident in one minute

![The whole incident: failures show up, a test fails again, the provider is fixed, the rest is resent and one order shows each step](docs/incidente.gif)

1. "Provedor mudou a resposta" (the provider changed its answer), at the bottom, sends 12 orders and makes the provider reply in a format that billing does not know. All twelve fail for the same reason, so the console groups them into a single row.
2. "Reenviar 1 para testar" (resend one as a test), before fixing anything. The message fails again, and the group still has 12.
3. "Provedor normal" (provider back to normal) and another test, which now goes through.
4. The other 11 messages go in a single resend. The numbers add up: of the 12 orders, 11 were charged and 1 had its card declined. "Extrato do provedor" (the provider's statement), at the bottom, shows that nobody paid twice, even though the provider had already charged on the first attempt, before giving the wrong answer.
5. "Abrir um dos pedidos" (open one of the orders), also at the bottom. The screen shows each step with its time and links to the trace, a single one from start to finish, with the attempt that failed and the one that worked.

After that, take something down: press "Cobrou, mas a resposta se perdeu" (it charged, but the answer got lost) and, in the next few seconds, run `docker compose kill billing-worker`. The console shows the command that brings the service back. Once it is back, the orders finish, and the statement still has no double charge.

## The path of a message

```mermaid
flowchart TB
    console["admin-api<br/>stores before<br/>the ack"] -. resend .-> q1@{ shape: das, label: "billing" }
    orders["order-api<br/>order and event<br/>in a transaction"] --> q1
    q1 --> billing["billing-worker<br/>the order id<br/>is the key"]
    billing -.-> error@{ shape: das, label: "error" }
    billing --> q2@{ shape: das, label: "notice" }
    billing <--> provider(["payment<br/>provider"])
    q2 --> notifier["notifier-worker<br/>one notice<br/>per order"]
    error -.-> console
```

The cylinders are RabbitMQ queues, and the dotted line is the path of a failure that will not go away by itself. A resend goes back to the queue where the message failed. Through the exchange, every service that subscribes to the event would get it again.

## What is guaranteed, and the test that shows it

| Promise | Test |
|---|---|
| If the broker is down when an order is accepted, the event goes out once the broker is back, even if the API restarts before that | [An order accepted without the broker is announced when it comes back](tests/IntegrationTests/OrderTests.cs#L19) |
| The event of an accepted order waits until there is a queue to receive it | [An event that no queue receives waits until there is one](tests/IntegrationTests/OrderTests.cs#L48) |
| The worker can die after any step, and the order is charged once | [A worker that dies after any step charges once and still publishes](tests/IntegrationTests/BillingTests.cs#L39) |
| A lost answer is asked for again with the same key, and the order is charged once. Against a provider that ignores keys, the same test counts one double charge | [A lost answer is asked again and only the key prevents a double charge](tests/IntegrationTests/BillingTests.cs#L61) |
| A provider outage shorter than the wait produces no failures. The wait is [20 minutes](src/ServiceDefaults/RetryOptions.cs#L24); in the test, 1 minute | [An outage at the provider ends without a single failure](tests/IntegrationTests/BillingTests.cs#L123) |
| An unreadable message reaches the console and holds up nothing behind it | [A message nobody can read is kept like any other and blocks nothing](tests/IntegrationTests/FailureIntakeTests.cs#L44) |
| A resend only reaches the service where the message failed | [Resending reaches only the service that failed](tests/IntegrationTests/ResendTests.cs#L121) |
| A resend interrupted by a restart carries on from where it was, and nobody is charged twice | [A resend cut in half by a restart goes on and nobody pays twice](tests/IntegrationTests/GroupResendTests.cs#L72) |
| Ten people resend the same group at the same time, and it goes out once | [Ten people resending the same group send it once](tests/IntegrationTests/GroupResendTests.cs#L142) |
| A customer who was charged and never told shows up in the console | [A customer who was charged and never told is noticed](tests/IntegrationTests/StatusTests.cs#L85) |
| What the console could not see shows as a dash, never as a zero | [Without the broker the queues are unknown and the events are counted](tests/IntegrationTests/StatusTests.cs#L130), and [on the screen](front/test/App.test.tsx#L72) |

## How it was tested

There are 111 unit tests, 75 integration tests and 133 front-end tests. The integration tests use a real RabbitMQ and a real PostgreSQL and take one to four minutes, depending on the machine. A [TCP proxy](tests/IntegrationTests/Support/Wire.cs) cuts the connection halfway through a test to simulate an outage, and the worker that dies is one [stopped for good between two lines of code](tests/IntegrationTests/Support/Freeze.cs). In the browser, [Playwright](front/e2e) goes through the incident above and, in other tests, takes down admin-api, the worker and the broker. Those screens also go through axe, which looks for accessibility problems.

The tests themselves were checked with mutation testing: each protection (the `ON CONFLICT`, `mandatory`, the wait for the broker's confirm) was taken out of the code, one at a time, and the tests that should notice ran again. At least one had to fail. There were more than two hundred protections. In the first round, six could be removed from the services and twenty-one from the front end without any of those tests noticing. The missing tests are in [this commit](https://github.com/Bruno-Piter/Mission-Control/commit/4a5c4c1) and [this one](https://github.com/Bruno-Piter/Mission-Control/commit/dd7fb95).

## What the first version got wrong

This is the second version. The first one is at the tag [v1.0.0-original](https://github.com/Bruno-Piter/Mission-Control/tree/v1.0.0-original) and, before anything was changed, it ran against a real broker to bring the defects out:

- [It stored the charge and then published the event](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/BillingWorker/Program.cs#L86-L111). If something failed in between, the message came back, the worker found the charge, logged it as a duplicate and stopped. The customer was never told, and replaying from the error queue ended the same way.
- It [answered 202](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/OrderApi/Program.cs#L72-L73) to an order that no queue had received.
- When it replayed to a queue that no longer existed, it [deleted the message](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/AdminApi/Program.cs#L107-L109) and answered `"replayed": 1`.
- It put messages back [without persistence](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/AdminApi/Program.cs#L97-L105), and a broker restart wiped them out.
- With 200 messages that always fail and `count=5000`, it claimed to have replayed 417: it [kept picking up](https://github.com/Bruno-Piter/Mission-Control/blob/v1.0.0-original/src/AdminApi/Program.cs#L91-L110) the ones that had just failed again.

## What I learned

- The broker confirms a message that no queue received, and drops it. Without `mandatory`, nobody finds out.
- Turning `mandatory` on opened another hole. MassTransit announces each error with a `Fault<T>` event that nobody subscribes to here. The broker started to return the announcement, and the failed message [no longer made it to the error queue](src/ServiceDefaults/Messaging.cs#L62-L64).
- Catching the exception was not enough. In MassTransit, when something published through the context of a message fails, the message fails with it, even if the exception was caught. One that had already been processed went to the error queue only because the console could not be told. Now the news goes out [on the bus](src/ServiceDefaults/ResentFilter.cs#L23-L26).
- After a timeout nobody knows whether the charge was made. Asking again with the same key is how to find out.
- A resent message can fail again before its resend is on record. The new failure [waits for that to be saved](tests/IntegrationTests/ResendTests.cs#L71) instead of getting lost.
- To the broker, a dead worker, one that is starting and one that is reconnecting are the same thing: a queue without consumers. The console [asks the worker itself](src/AdminApi/Situation/Neighbours.cs#L62-L66).
- A database that accepts the connection and never answers is more trouble than one that is down. Cancelling the query opens another connection, which waits too. The console [stops waiting](src/AdminApi/Situation/Sampler.cs#L89-L94) and keeps looking at the rest.
- The counts on the RabbitMQ management page are up to five seconds old. Asked for [without the statistics](src/AdminApi/Broker/ManagementApi.cs#L44-L48), they come from the queue itself.

## Decisions

Each one lists the rejected alternatives and the cost (in Portuguese):

1. [An outbox in order-api and nowhere else](docs/adr/0001-outbox-so-na-order-api.md)
2. [Waiting in the queue instead of stopping the consumer](docs/adr/0002-esperar-na-fila.md)
3. [Failures leave the error queue and go to PostgreSQL](docs/adr/0003-falhas-no-postgresql.md)
4. [What "resend" guarantees, and for how long](docs/adr/0004-o-que-reenviar-garante.md)
5. [Staying on MassTransit 8](docs/adr/0005-ficar-no-masstransit-8.md)

## Limits

- The console sends no alerts outside the page. Somebody has to have it open.
- There is no login, which is why every port only answers on the machine itself.
- The broker is a single node, and there is no guaranteed order between messages.
- The key that prevents a double charge expires: Stripe, for example, removes its keys once they are at least 24 hours old. After that, if the provider charged and the worker never found out, a resend charges again. The console warns when a failure is more than a day old, and decision 4 explains the case.
- The simulated provider keeps its keys in memory, and a restart wipes the keys and the statement.
- The customer notice is only a row in a database: no e-mail is sent.
- The console is meant to run as a single instance. A second one does not repeat any resend, but it can write the same outage to the history twice.
- The order totals read the whole table, and nothing deletes old failures. Fine at this size.

## Where to start reading

- [OrderCreatedConsumer.cs](src/BillingWorker/OrderCreatedConsumer.cs): the charge, which can start over after a crash on any line.
- [ResendRunner.cs](src/AdminApi/Resending/ResendRunner.cs): one transaction per message, open until the broker confirms.
- [Diagnosis.cs](src/AdminApi/Situation/Diagnosis.cs): the rules that decide what the screen says, with no clock, network or database.
- [BillingTests.cs](tests/IntegrationTests/BillingTests.cs): the crashes halfway through a charge.

## Work on it

With .NET 10 and Node 24.15 or newer. The ports are the same as those of the whole system, so take it down first with `docker compose down`.

```
docker compose up -d --wait rabbitmq postgres jaeger
dotnet test

cd front
npm ci
npm test
cd ..
```

Each service in `src/` runs with `dotnet run`, and the console with `npm run dev`, at http://localhost:5173.

The browser test needs everything up:

```
docker compose up --build --wait
cd front
npx playwright install chromium
npm run e2e
```

[MIT](LICENSE) licence.
