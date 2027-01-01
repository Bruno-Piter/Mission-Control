# Mission-Control

Plataforma de **integração com microsserviços** .NET 10 que demonstra:
- **Mensageria** com RabbitMQ + MassTransit
- **Idempotência** no consumidor de billing (PostgreSQL/EF Core)
- **Observabilidade** com OpenTelemetry + Jaeger
- **Admin API** que guarda as mensagens que falharam, reenvia e diz o que parou
- **Console React** para quem está de plantão: o que parou, desde quando e o que fazer


https://github.com/user-attachments/assets/3a3cd84f-b4eb-4803-97ce-4177268a2228



## 🔭 Arquitetura (alto nível)

```mermaid
flowchart LR
  Console["Console (React)"] -->|"GET /api/status, reenviar, descartar"| AdminApi

  OrderApi[["Order API (.NET)"]] -->|"publish OrderCreated"| RabbitMQ[(RabbitMQ)]
  RabbitMQ -->|"consume"| BillingWorker[["Billing Worker (.NET + EF/PostgreSQL)"]]
  BillingWorker -->|"publish BillingCompleted"| RabbitMQ
  RabbitMQ -->|"consume"| NotifierWorker[["Notifier Worker (.NET)"]]

  AdminApi[["Admin API (.NET)"]]
  AdminApi <-->|"Management HTTP"| RabbitMQ

  subgraph Obs["Observabilidade"]
    Jaeger[(Jaeger)]
  end

  OrderApi -. OTEL .-> Jaeger
  BillingWorker -. OTEL .-> Jaeger
  NotifierWorker -. OTEL .-> Jaeger
  AdminApi -. OTEL .-> Jaeger
```

## 🧰 Tech Stack 🧰

- **.NET 10** (Minimal APIs & Worker Service), **MassTransit**, **RabbitMQ**
- **EF Core + PostgreSQL** (idempotência por `OrderId`)
- **OpenTelemetry** → **Jaeger**
- **React 19 + TypeScript + Vite + TanStack Query** (console), com CSS Modules
- **Docker Compose** com os cinco serviços, o console, RabbitMQ, PostgreSQL e Jaeger

## 🗂️ Estrutura (resumo) 🗂️

```
Mission-Control/
  docker-compose.yml
  src/
    OrderApi/
    BillingWorker/
      Data/BillingDbContext.cs      # tabela charges (uma linha por pedido)
    NotifierWorker/
    AdminApi/                       # falhas guardadas, reenvio, filas
    Shared.Contracts/               # eventos: OrderCreated, BillingCompleted
    PaymentSimulator/               # o provedor de pagamento, de mentira
    ServiceDefaults/                # telemetria, health e barramento de todos
  front/                            # console de plantão
  Dockerfile                        # as cinco imagens .NET
```

## Como rodar

Só precisa de Docker.

```
docker compose up --build --wait
```

| | |
|---|---|
| Console | http://localhost:8080 |
| Traces (Jaeger) | http://localhost:16686 |
| RabbitMQ | http://localhost:15672, `mission` / `mission` |
| OrderApi | http://localhost:8081 |

As portas só respondem nesta máquina. `docker compose down` para tudo, e com `-v` apaga também os dados.

Para mexer no código, com .NET 10 e Node 24.15 ou mais novo, suba só a infraestrutura e rode o resto em terminais separados:

```
docker compose up -d rabbitmq postgres jaeger
dotnet run --project src/PaymentSimulator
dotnet run --project src/OrderApi
dotnet run --project src/BillingWorker
dotnet run --project src/NotifierWorker
dotnet run --project src/AdminApi
cd front && npm ci && npm run dev
```

Nesse modo o console fica em http://localhost:5173 e a OrderApi na porta 5000.

## 🧪 Testes 🧪

### 1) Fluxo (publish → consume → publish → consume)
1. Envie um pedido com `PUT /orders/{id}` (exemplo no item 2).
2. `OrderApi` publica **OrderCreated** → `BillingWorker` consome, registra em `charges` e publica **BillingCompleted** → `NotifierWorker` consome e grava um aviso por pedido (nenhum e-mail é enviado).
3. Em `http://localhost:16686`, veja o trace (`order-api` → `billing-worker` → `notifier-worker`).

### 2) Repetir o mesmo pedido
Quem chama escolhe o id. Repetir o envio devolve o mesmo pedido; o mesmo id com outro valor recebe 409.
```powershell
$id = [guid]::NewGuid()
$pedido = @{ customerId="CUST-001"; amount=123.45; paymentMethod="card" } | ConvertTo-Json
1..2 | ForEach-Object { Invoke-RestMethod -Method PUT -Uri http://localhost:8081/orders/$id -Body $pedido -ContentType "application/json" }
Invoke-RestMethod http://localhost:8081/orders/$id
```

### 3) Falha e reenvio
O provedor de pagamento é um simulador, e a barra no rodapé do console muda o comportamento dele. "Provedor mudou a resposta" envia 12 pedidos e faz ele responder num formato que o worker não conhece. As cobranças falham na primeira tentativa, e o console diz o que houve e o que fazer. Clique em "Provedor normal" e reenvie por lá, ou por aqui:
```powershell
$grupo = (Invoke-RestMethod http://localhost:5080/api/failures)[0]
$falha = (Invoke-RestMethod "http://localhost:5080/api/failures/messages?queue=$($grupo.queue)&errorType=$($grupo.errorType)").messages[0]
Invoke-RestMethod -Method POST http://localhost:5080/api/failures/$($falha.id)/resend
```
Cada pedido termina no mesmo trace em que começou, e o extrato do provedor, na própria barra, mostra que ninguém foi cobrado em dobro.

## 🔌 Endpoints úteis

- **OrderApi**
  - `PUT /orders/{id}` → `{ "customerId": "ana", "amount": 99.99, "paymentMethod": "card" }`
  - `GET /orders/{id}` → pedido, situação e etapas
  - `GET /orders/summary` → totais e eventos aguardando envio

- **AdminApi**
  - `GET /api/status` → o que parou, desde quando, e onde está cada pedido aceito
  - `GET /api/failures` → falhas em aberto, agrupadas por fila e tipo de erro
  - `GET /api/failures/{id}` → a mensagem, o erro e o que já aconteceu com ela
  - `POST /api/failures/{id}/resend` → devolve a mensagem à fila de onde ela veio
  - `POST /api/resends` → o mesmo para um grupo: `{ "queue": "...", "errorType": "...", "upTo": "..." }`, com `limit` opcional
  - `GET /api/resends/{id}` → quantas foram devolvidas, concluídas, e quantas voltaram a falhar
  - `POST /api/resends/{id}/stop` → o que ainda não saiu fica em aberto
  - `POST /api/discards` e `POST /api/failures/{id}/discard` → tira da tela com um motivo; `POST /api/discards/{id}/restore` traz de volta
  - `GET /api/orders/{id}` → a história do pedido: o que o `order-api` sabe dele junto com as falhas guardadas aqui
  - `GET` e `POST /api/simulation` → só existem com `Services:PaymentSimulator` configurado: `{ "scenario": "contractChanged" }`, `offline`, `lostAnswer` ou `normal`

## 🛣️ Roadmap 🛣️

- **Azure Service Bus** como transporte alternativo (MassTransit).
- **Cosmos DB** para idempotência/auditoria.
- **Key Vault** + **Managed Identity** para segredos/acessos.
- **API Gateway** (Sensedia/APIM): versionamento, throttling, auth, observabilidade centralizada.
- **Pipelines** (Azure DevOps/GitHub Actions): build → testes → imagens Docker → deploy.
