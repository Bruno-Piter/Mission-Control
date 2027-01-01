# Mission-Control

Plataforma de **integração com microsserviços** .NET 10 que demonstra:
- **Mensageria** com RabbitMQ + MassTransit
- **Idempotência** no consumidor de billing (PostgreSQL/EF Core)
- **Observabilidade** com OpenTelemetry + Jaeger
- **Admin API** para listar filas e **reprocessar DLQ**
- **Dashboard React** para operar (criar pedidos, monitorar filas e reprocessar DLQ) + experiência do usuário mais fluida


https://github.com/user-attachments/assets/3a3cd84f-b4eb-4803-97ce-4177268a2228



## 🔭 Arquitetura (alto nível)

```mermaid
flowchart LR
  subgraph UI["Front - Mission Control (Vite/React)"]
    A1[HealthStatus] -->|"GET /health, GET /queues"| AdminApi
    A2[OrderForm] -->|"PUT /orders/{id}"| OrderApi
    A3[DLQManager] -->|"POST /dlq/replay"| AdminApi
    A4[QueueMonitor] -->|"GET /queues"| AdminApi
  end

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
- **Vite + React + TS + Tailwind** (dashboard)
- **Docker Compose** (RabbitMQ + PostgreSQL + Jaeger)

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
  front/                            # Vite/React dashboard
```

## ✅ Pré-requisitos ✅

- **.NET 10 SDK**
- **Node 18+** e **npm**
- **Docker Desktop** em execução

## 🚀 Subir infraestrutura 🚀

```powershell
cd C:\...\Mission-Control
docker compose up -d
# RabbitMQ UI: http://localhost:15672  (mission/mission)
# Jaeger UI:   http://localhost:16686
```

## 🔓 CORS nas APIs 🔓

Em **OrderApi/Program.cs** e **AdminApi/Program.cs** (após `CreateBuilder`):

```csharp
builder.Services.AddCors(opt =>
{
    opt.AddPolicy("dev", p => p
        .WithOrigins("http://localhost:5173")
        .AllowAnyHeader()
        .AllowAnyMethod());
});
```

Antes de mapear rotas:
```csharp
app.UseCors("dev");
```

> Workers não precisam de CORS.

## ▶️ Executar serviços (.NET) — 5 terminais ▶️

> Ajuste o caminho base se necessário. Rode cada bloco em um **PowerShell** separado.

**(A) Order API – porta 5000**
```powershell
cd C:\...\Mission-Control
$env:ASPNETCORE_URLS="http://localhost:5000"
$env:OTEL_EXPORTER_OTLP_ENDPOINT="http://localhost:4317"
dotnet run --project .\src\OrderApi\OrderApi.csproj
```

**(B) BillingWorker**
```powershell
cd C:\...\Mission-Control
$env:OTEL_EXPORTER_OTLP_ENDPOINT="http://localhost:4317"
dotnet run --project .\src\BillingWorker\BillingWorker.csproj
```

**(C) NotifierWorker**
```powershell
cd C:\...\Mission-Control
$env:OTEL_EXPORTER_OTLP_ENDPOINT="http://localhost:4317"
dotnet run --project .\src\NotifierWorker\NotifierWorker.csproj
```

**(D) PaymentSimulator – porta 5030**
```powershell
cd C:\...\Mission-Control
dotnet run --project .\src\PaymentSimulator\PaymentSimulator.csproj
```

**(E) AdminApi – porta 5080**
```powershell
cd C:\...\Mission-Control
$env:ASPNETCORE_URLS="http://localhost:5080"
$env:OTEL_EXPORTER_OTLP_ENDPOINT="http://localhost:4317"
$env:RABBITMQ__USERNAME="mission"
$env:RABBITMQ__PASSWORD="mission"
dotnet run --project .\src\AdminApi\AdminApi.csproj
```

## 🖥️ Front (dashboard) 🖥️

```powershell
cd C:\...\Mission-Control\front
npm install
npm run dev
# http://localhost:5173
```
No painel **Configurações**:
- **Order API URL:** `http://localhost:5000`
- **Admin API URL:** `http://localhost:5080`

## 🧪 Testes 🧪

### 1) Fluxo (publish → consume → publish → consume)
1. No front, **Criar Novo Pedido** (ex.: amount `123.45`).
2. `OrderApi` publica **OrderCreated** → `BillingWorker` consome, registra em `charges` e publica **BillingCompleted** → `NotifierWorker` consome e grava um aviso por pedido (nenhum e-mail é enviado).
3. Em `http://localhost:16686`, veja o trace (`order-api` → `billing-worker` → `notifier-worker`).

### 2) Repetir o mesmo pedido
Quem chama escolhe o id. Repetir o envio devolve o mesmo pedido; o mesmo id com outro valor recebe 409.
```powershell
$id = [guid]::NewGuid()
$pedido = @{ customerId="CUST-001"; amount=123.45; paymentMethod="card" } | ConvertTo-Json
1..2 | ForEach-Object { Invoke-RestMethod -Method PUT -Uri http://localhost:5000/orders/$id -Body $pedido -ContentType "application/json" }
Invoke-RestMethod http://localhost:5000/orders/$id
```

### 3) Falha e reenvio
O provedor de pagamento é um simulador e muda de comportamento sem reiniciar nada. Aqui ele passa a responder num formato que o worker não conhece:
```powershell
Invoke-RestMethod -Method PUT http://localhost:5030/simulation -Body '{"scenario":"ContractChanged"}' -ContentType "application/json"
```
Crie um pedido. A cobrança falha na primeira tentativa, sai da fila de erro e fica guardada no console. Volte o cenário para `Normal` e reenvie:
```powershell
$grupo = (Invoke-RestMethod http://localhost:5080/api/failures)[0]
$falha = (Invoke-RestMethod "http://localhost:5080/api/failures/messages?queue=$($grupo.queue)&errorType=$($grupo.errorType)").messages[0]
Invoke-RestMethod -Method POST http://localhost:5080/api/failures/$($falha.id)/resend
```
O pedido termina no mesmo trace, e o extrato do simulador (`GET /simulation`) mostra uma cobrança só.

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
  - `GET /queues` → filas (via RabbitMQ Management API)

## 🌱 Variáveis de ambiente (resumo) 🌱

| Serviço        | Variáveis                                                                                           |
|----------------|------------------------------------------------------------------------------------------------------|
| OrderApi       | `ASPNETCORE_URLS`, `OTEL_EXPORTER_OTLP_ENDPOINT`, `RABBITMQ__HOST`, (`RABBITMQ__USERNAME`/`RABBITMQ__PASSWORD`) |
| BillingWorker  | `OTEL_EXPORTER_OTLP_ENDPOINT`, `RABBITMQ__HOST`, (`RABBITMQ__USERNAME`/`RABBITMQ__PASSWORD`)                    |
| NotifierWorker | `OTEL_EXPORTER_OTLP_ENDPOINT`, `RABBITMQ__HOST`, (`RABBITMQ__USERNAME`/`RABBITMQ__PASSWORD`)                    |
| AdminApi       | `ASPNETCORE_URLS`, `OTEL_EXPORTER_OTLP_ENDPOINT`, `RABBITMQ__HOST`, `RABBITMQ__USERNAME`, `RABBITMQ__PASSWORD`, `RABBITMQ__MANAGEMENT` |

## 🧯 Troubleshooting 🧯

- **`npm i` ENOENT** → rode dentro de `front\` (onde existe `package.json`).
- **CORS bloqueando fetch** → confirme `app.UseCors("dev")` nas APIs e origem `http://localhost:5173`.
- **RabbitMQ indisponível** → `docker compose up -d` e aguarde uns 15s.
- **/queues 401** na AdminApi → confira `RABBITMQ__USERNAME/PASSWORD` (mission/mission).
- **Jaeger vazio** → confira `OTEL_EXPORTER_OTLP_ENDPOINT` em **todas** as apps.
- **Portas ocupadas** → altere `ASPNETCORE_URLS` ou encerre processos que usam 5000/5080.

## 🛣️ Roadmap 🛣️

- **Azure Service Bus** como transporte alternativo (MassTransit).
- **Cosmos DB** para idempotência/auditoria.
- **Key Vault** + **Managed Identity** para segredos/acessos.
- **API Gateway** (Sensedia/APIM): versionamento, throttling, auth, observabilidade centralizada.
- **Pipelines** (Azure DevOps/GitHub Actions): build → testes → imagens Docker → deploy.
