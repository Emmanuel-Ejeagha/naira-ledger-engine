# NairaLedger

A production‑grade, double‑entry digital wallet and ledger platform for the Nigerian market (NGN).  
Built with .NET 10, Clean Architecture, React + TypeScript, and financial‑first design principles.

---

## 🧭 Overview

NairaLedger provides:

- **User wallets** (one per registered user) with KYC tiers
- **P2P transfers** (NGN) with detailed receipts and reversal eligibility
- **Paystack funding** via webhooks (idempotent, signature‑verified)
- **Double‑entry ledger** – immutable, auditable, balances derived from ledger
- **Idempotency** – duplicate operations are safely detected and ignored
- **Reversals** (30‑minute window)
- **Fraud velocity checks** – automatic wallet freeze
- **Real‑time notifications** (SignalR) with persistent storage and toast popups
- **Email alerts** for debits and credits
- **CSV & PDF exports** (client‑side CSV, PDF with jsPDF)
- **QR code payments** (generate, download, share)
- **Full KYC flow** (submit, approve/reject by admin)
- **Change password**, profile management
- **Admin panel** – KYC approval, transaction reversal, create admin users

---

## 🏗 Architecture

NairaLedger follows **Clean Architecture** (Hexagonal / Onion) with strict dependency direction:

```
WebApi (presentation)
    ↓
Infrastructure (persistence, caching, external services)
    ↓
Application (use cases, commands, queries, behaviours)
    ↓
Domain (entities, value objects, domain events, repository interfaces)
```

**Domain** has zero external dependencies – no MediatR, no EF Core, no ASP.NET.  
**Application** depends only on Domain.  
**Infrastructure** implements those interfaces using PostgreSQL, Redis, Hangfire, etc.  
**WebApi** wires everything via dependency injection.

### Architecture overview

```mermaid
flowchart LR
    subgraph Client["Client"]
        FE["React frontend (Vercel)"]
    end

    subgraph Backend[".NET 10 Web API"]
        API["Naira Ledger API<br/>HTTP :8080"]
        PG[("PostgreSQL 16")]
        RD[("Redis 7")]
    end

    Paystack["Paystack (payments)"]
    SendGrid["SendGrid (email)"]

    FE -->|"HTTPS API calls"| API
    API -->|"EF Core / Npgsql"| PG
    API -->|"StackExchange.Redis"| RD
    API -->|"initialize / verify"| Paystack
    API -->|"transactional email"| SendGrid
```

Detailed application and AWS deployment diagrams are documented in
[`docs/architecture.md`](docs/architecture.md).

### Key Architectural Decisions (ADR)

All decisions are documented in [`docs/adr/`](docs/adr/):

- [ADR-001: Clean Architecture](docs/adr/ADR-001-clean-architecture.md)
- [ADR-002: Double‑Entry Ledger](docs/adr/ADR-002-double-entry-ledger.md)
- [ADR-003: JWT with ASP.NET Identity](docs/adr/ADR-003-jwt-over-auth0.md)
- [ADR-004: PostgreSQL over SQL Server](docs/adr/ADR-004-postgresql-over-sqlserver.md)
- [ADR-005: Idempotency Strategy](docs/adr/ADR-005-idempotency-strategy.md)
- [ADR-006: Webhook Design](docs/adr/ADR-006-webhook-design.md)
- [ADR-007: Concurrency Strategy](docs/adr/ADR-007-concurrency-strategy.md)

---

## 🔐 Financial Correctness

- **Double‑entry ledger**: `SUM(debits) == SUM(credits)` enforced at construction.
- **Immutable entries**: corrections only via reversal transactions.
- **Decimal precision** (`decimal(18,2)`), never `float` or `double`.
- **Idempotency keys** prevent duplicate funding/transfers.
- **Concurrency safety** via deterministic PostgreSQL wallet row locks and wallet version tokens.
- **Negative balances** prevented unless explicitly allowed.
- **Reversal window** of 30 minutes from transaction creation.
- **Fraud velocity checks** automatically freeze wallets on high‑risk patterns.

---

## 🧱 Project Structure

```
naira-ledger-engine/
├── backend/
│   ├── NairaLedger.sln
│   ├── Directory.Build.props
│   ├── global.json
│   ├── .editorconfig
│   ├── NairaLedger.Domain/               # ✅ Completed
│   │   ├── Aggregates/                   (Wallet, Transaction)
│   │   ├── Entities/                     (LedgerEntry)
│   │   ├── ValueObjects/                 (Money, IdempotencyKey, TransactionReference, WalletTag, UserId)
│   │   ├── Enums/                        (TransactionType, TransactionStatus, LedgerEntryDirection, KycLevel)
│   │   ├── DomainEvents/                 (WalletCreated, TransferCompleted, FraudCheckTriggered, WalletFrozen, ...)
│   │   └── Interfaces/                   (IWalletRepository, ITransactionRepository)
│   ├── NairaLedger.Application/          # ✅ Completed
│   │   ├── Commands/                     (CreateWallet, FundWallet, Transfer, ReverseTransaction, Auth, KYC, Admin)
│   │   ├── Queries/                      (GetWalletBalance, GetTransactionHistory)
│   │   ├── Behaviors/                    (Idempotency, Validation)
│   │   ├── EventHandlers/                (WalletCreated, TransferCompleted, FraudCheck, WalletFrozen)
│   │   ├── Interfaces/                   (IIdempotencyStore, ILedgerQueryService, IUnitOfWork, IPaystackService, IPaymentGateway, IUserService, IEmailService, IRealTimeNotifier, ...)
│   │   ├── DTOs/                         (TransactionDto, PagedResponse)
│   │   └── Exceptions/                   (UserAlreadyExistsException)
│   ├── NairaLedger.Infrastructure/       # ✅ Completed
│   │   ├── Persistence/                  (NairaLedgerDbContext, EF Configurations, Repositories, UnitOfWork, Migrations)
│   │   ├── Identity/                     (AppUser, AppRole)
│   │   ├── Services/                     (IdempotencyStore, LedgerQueryService, TransactionQueryService, FraudDetectionService, PaystackService, PaystackPaymentGateway, EmailService, NotificationService, JwtTokenService, RedisRefreshTokenStore, UserService)
│   │   ├── Outbox/                       (OutboxMessage, OutboxPublisherJob)
│   │   ├── HealthChecks/
│   │   └── DependencyInjection.cs
│   ├── NairaLedger.WebApi/               # ✅ Completed
│   │   ├── Program.cs
│   │   ├── Middleware/                   (ExceptionHandlingMiddleware, CorrelationIdMiddleware)
│   │   ├── Endpoints/                   (Auth, Wallets, Transfers, Transactions, KYC, Admin, Webhooks)
│   │   ├── Hubs/                         (NotificationHub)
│   │   ├── Services/                     (SignalRRealTimeNotifier)
│   │   └── Authorization/               (Policies, AuthorizeCheckOperationFilter)
│   └── NairaLedger.Tests/                # ✅ Full coverage
│       ├── Domain/
│       ├── Application/
│       └── Infrastructure/
├── frontend/                             # ✅ Completed
│   ├── src/
│   │   ├── api/                          (Axios client, funding, transfers, kyc, admin, auth)
│   │   ├── components/                   (UI components, layout, SignalRProvider)
│   │   ├── features/                     (auth, dashboard, wallet, funding, transfer, transactions, kyc, notifications, qr, settings, admin)
│   │   ├── hooks/                        (useSignalR, useUserWallet)
│   │   ├── stores/                       (authStore, notificationStore)
│   │   └── ... 
│   ├── vite.config.ts
│   ├── tailwind.config.ts
│   └── ...
├── docs/
│   ├── adr/                              # ✅ All ADRs written
│   ├── api/                              # ✅ Swagger
│   └── diagrams/                         # ✅ Sequence, C4, ERD
├── docker-compose.yml
├── docker-compose.override.yml
├── .github/workflows/ci.yml                  # Backend, frontend, audits, Docker build
├── .github/workflows/deploy-aws.yml          # Manual-only OIDC deployment
└── README.md
```

---

## 🚦 Current Status

| Layer             | Status      |
|-------------------|-------------|
| **Domain**        | ✅ Complete |
| **Application**   | ✅ Complete |
| **Infrastructure**| ✅ Complete |
| **WebApi**        | ✅ Complete |
| **Tests**         | ✅ Domain/Application unit tests and Docker-backed integration tests |
| **Frontend**      | ✅ Complete (React + TypeScript, all features) |

Production-readiness controls and AWS deployment assets are implemented. Live AWS,
Paystack, SMTP, and externally hosted database validation still requires the target
environment and credentials.

---

## ⚙️ Tech Stack

| Layer            | Technology                               |
|------------------|------------------------------------------|
| Backend          | .NET 10, ASP.NET Core Minimal APIs      |
| Architecture     | Clean Architecture (Domain, Application, Infrastructure, WebApi) |
| Database         | PostgreSQL (Render, EF Core 10)          |
| Caching / Locks  | Redis (Upstash, StackExchange.Redis)    |
| Background Jobs  | Hangfire (PostgreSQL storage)           |
| Auth             | JWT + ASP.NET Identity                  |
| Validation       | FluentValidation                        |
| Mediator         | MediatR 14                              |
| Testing          | xUnit, FluentAssertions, Moq, Testcontainers |
| Monitoring       | Structured Serilog/CloudWatch logs, optional OpenTelemetry OTLP traces/metrics, PostgreSQL and Redis health checks |
| Rate Limiting    | Built‑in ASP.NET Core Rate Limiting     |
| Notifications    | SignalR (Long Polling)                  |
| Payment Gateway  | Paystack (HTTP client)                 |
| Email            | SMTP                                    |
| Frontend         | React 19, TypeScript, Vite, TanStack Query, Zustand, React Hook Form, Zod, Tailwind CSS, Shadcn/UI, Sonner |
| Frontend Hosting | Vercel                                   |
| Backend Hosting  | Render                                   |
| Documentation    | Swagger / OpenAPI                       |

---

## 🚀 Getting Started

### Prerequisites

- .NET 10 SDK (10.0.100+)
- Docker & Docker Compose
- Node.js 22+ (for frontend and CI parity)

### Clone & Run with Docker (Backend only)

```bash
git clone https://github.com/Emmanuel-Ejeagha/naira-ledger-engine.git
cd naira-ledger-engine/backend

# Create your local (git-ignored) environment file and set strong values
cp .env.example .env
# edit .env: set POSTGRES_PASSWORD and a random JWT_SECRET (32+ bytes)

# Start the full stack (PostgreSQL, Redis, WebApi)
docker compose up -d --build
```

The API will be available at:
- **HTTP**: `http://localhost:8080/swagger`
- **HTTPS**: `https://localhost:8081/swagger`

Migrations and the system bank wallet are applied automatically. An administrator
account is only created when `SEED_ADMIN_PASSWORD` is set in `.env`.

### Run Backend without Docker (local development)

```bash
cd backend

# Export required configuration (never commit these values)
export ConnectionStrings__DefaultConnection="Host=localhost;Database=NairaLedgerDev;Username=nairawallet;Password=..."
export Jwt__Secret="$(openssl rand -base64 48)"
export ASPNETCORE_ENVIRONMENT=Development

# Start PostgreSQL and Redis (Docker can be used just for these)
docker compose up -d postgres redis

# Apply migrations
dotnet ef database update --project NairaLedger.Infrastructure --startup-project NairaLedger.WebApi

# Run the API
dotnet run --project NairaLedger.WebApi
```

Swagger: `http://localhost:5000/swagger` (or your configured port). If `Jwt__Secret`
is omitted in Development, an ephemeral signing key is generated at startup and
tokens are invalidated on restart.

### Production Configuration

Production startup fails fast unless the following are supplied through environment
variables or a secret manager (for example AWS Secrets Manager / SSM Parameter Store):

| Key | Requirement |
|-----|-------------|
| `ConnectionStrings__DefaultConnection` | PostgreSQL connection string; must not use development defaults |
| `Jwt__Secret` | At least 32 random bytes; never a default value |
| `Jwt__Issuer`, `Jwt__Audience` | Non-empty |
| `Redis__ConnectionString` | Redis connection string (`host:port` or `rediss://…`) |
| `Redis__UseTls` | `true`/`false`; controls Redis TLS explicitly |
| `FrontendBaseUrl` | Absolute `https://` URL used in verification/reset links |
| `Cors__AllowedOrigins__0…N` | One or more absolute `https://` origins |
| `ReverseProxy__TrustForwardedHeaders` | `true` when running behind the AWS ALB |
| `Swagger__Enabled` | Leave unset/false in production (Swagger is off by default) |
| `Hangfire__DashboardEnabled` | Leave unset/false unless the admin-only dashboard is needed |
| `Seed__AdminPassword` | Optional; set once to provision the administrator account |

Do not commit real values. Copy `backend/.env.example` for local use only.

For the manual ECS/Fargate task definition, OIDC deployment workflow, IAM/network
requirements, and release checklist, see [`deploy/aws/README.md`](deploy/aws/README.md).
No AWS resources are provisioned automatically.

### Run Frontend

```bash
cd frontend
npm install
npm run dev
```

The frontend will be available at `http://localhost:3000`. Adjust the development proxy target in `vite.config.ts` when needed. Production API and SignalR URLs are supplied through `VITE_API_BASE_URL` and `VITE_HUB_URL` at build time.

### Run Tests

```bash
cd backend
dotnet test
```

### CI/CD

The CI workflow verifies the .NET 10 SDK, restores dependencies, builds Release,
runs the full test suite, blocks vulnerable NuGet/npm dependencies, validates the
frontend, and builds the production Docker image without pushing it. AWS deployment
is a separate manual-dispatch workflow using OIDC; CI never deploys or provisions
AWS resources.

---

## 🌐 Deployed Application

| Component   | URL |
|-------------|-----|
| **Frontend** | [https://naira-ledger-engine.vercel.app](https://naira-ledger-engine.vercel.app) |
| **Backend API** | [https://naira-ledger-engine-1.onrender.com](https://naira-ledger-engine-1.onrender.com) |
| **Health Check** | [https://naira-ledger-engine-1.onrender.com/health/live](https://naira-ledger-engine-1.onrender.com/health/live) |

> The Render backend is kept alive 24/7 using **cron-job.org**, which pings the health endpoint every 5 minutes to prevent the free tier from sleeping.

---

## ☁️ AWS Cloud Deployment

The backend has also been deployed to AWS as a hands-on cloud engineering exercise.

Implemented AWS services:

- **Amazon ECR** — private registry for the API Docker image.
- **Amazon ECS (Fargate)** — runs the backend task without managing EC2 instances.
- **AWS IAM** — dedicated task execution role for ECR image pull and CloudWatch writes.
- **Amazon VPC** — public subnet with an internet gateway.
- **Security Groups** — inbound TCP `8080` restricted to a single `/32` source.
- **Amazon CloudWatch Logs** — centralized logs for the API, PostgreSQL, and Redis.

Container architecture:

- One ECS Fargate task runs three containers: the API, PostgreSQL 16, and Redis 7.
- The API reaches PostgreSQL and Redis through `localhost` over the shared task network
  namespace.
- PostgreSQL and Redis are not publicly exposed.

![AWS deployment architecture diagram](aws-deploy-diagram.png)

Deployment verification:

- `GET /health/ready` returned **Healthy** for overall status, PostgreSQL, and Redis.
- Swagger/OpenAPI was accessed successfully during testing.

Documentation:

- [AWS deployment](docs/aws-deployment.md)
- [Architecture](docs/architecture.md)
- [Deployment troubleshooting](docs/troubleshooting.md)
- [Screenshots checklist](docs/images/screenshots/README.md)

Future improvements (not yet implemented):

- HTTPS ingress through a load balancer or reverse proxy.
- Private subnets with public IP assignment disabled.
- Managed RDS PostgreSQL and managed Redis with TLS.
- Secrets management and a dedicated application task role.
- CloudWatch alarms and automated deployment with review gates.

The Render deployment above and the AWS deployment are separate environments. See
[`docs/aws-deployment.md`](docs/aws-deployment.md) for the full AWS journey and its
limitations.

---

## 📘 API Documentation & Testing

Swagger UI is enabled automatically in Development and can be enabled in other
environments with `Swagger__Enabled=true`. It is disabled by default in production.
All endpoints are documented with summaries, descriptions, and response types.

The Hangfire dashboard (`/hangfire`) is restricted to authenticated users in the
`Admin` role.

### 🔑 Step‑by‑Step Testing Guide (Swagger / Postman)

#### 1. Register a user
- `POST /api/v1/auth/register`
- Body: `{ "email": "demo@nairawallet.ng", "fullName": "Demo User", "password": "<your-strong-password>" }`
- Save the `walletId`.

#### 2. Login
- `POST /api/v1/auth/login` with same credentials.
- Copy the `accessToken`.

#### 3. Authorise Swagger
- Click **Authorize** → enter `Bearer <accessToken>`.

#### 4. Check wallet balance
- `GET /api/v1/wallets/{walletId}/balance`

#### 5. Initiate Paystack funding
- `POST /api/v1/wallets/{walletId}/fund`
- Body: `{ "amount": 5000, "callbackUrl": "https://example.com" }`
- Returns an authorization URL; in production redirect the user.

#### 6. Simulate webhook (funds credit)
- `POST /api/v1/webhooks/paystack` with Paystack event payload and signature. After processing, balance increases.

#### 7. P2P transfer
- Register a second user, copy their `walletId`.
- `POST /api/v1/transfers`
- Body: `{ "fromWalletId": "...", "toWalletId": "...", "amount": 500, "idempotencyKey": "unique-key-001" }`

#### 8. Transaction history
- `GET /api/v1/transactions?walletId=...&pageSize=10`

#### 9. KYC submission & admin approval
- `POST /api/v1/kyc/submit` (user; own wallet only)
- `POST /api/v1/kyc/approve` (admin; sign in with the administrator account you provisioned via `Seed__AdminPassword`)

#### 10. Real‑time notifications
- Open two browsers, log in as two different users.
- Transfer money between them – both will see a toast and a persistent notification in the Notification Center.

#### 11. Health checks
- Liveness: `GET /health/live`
- Readiness: `GET /health/ready`

A Postman collection will be provided in `docs/api/`.

---

## 🛡 Financial Safeguards

- All monetary operations use `decimal(18,2)`.
- Transaction construction enforces `SUM(debits) == SUM(credits)`.
- Idempotency keys prevent double spending; typed responses are stored transactionally in PostgreSQL.
- Wallet balance derived from immutable ledger – never stored as mutable field.
- Optimistic concurrency (`Version` token) prevents lost updates.
- Fraud velocity checks freeze wallets automatically on high‑risk patterns.
- Reversals only allowed within 30 minutes.
- All financial writes are atomic and auditable.
- Webhook processing is idempotent and signature‑verified.

---

## 📊 Roadmap

- [x] Domain layer
- [x] Application layer
- [x] Infrastructure layer (EF Core, Redis, Hangfire, Identity, Paystack)
- [x] WebApi layer (Minimal APIs, JWT, Rate Limiting, SignalR, Health Checks)
- [x] Frontend (React SPA with all features)
- [x] Real‑time notifications (SignalR) + persistent storage
- [x] Admin panel (KYC approval, reversal, user management)
- [x] Deployed frontend (Vercel)
- [x] Deployed backend (Render)
- [x] Enhanced monitoring (OpenTelemetry, CloudWatch alarms guidance)
- [ ] Grafana dashboards
- [ ] PDF statements, CSV exports, QR payments (partially implemented)
- [x] AWS ECS/Fargate deployment assets (manual dispatch; no automatic provisioning)

---

## 🤝 Contributing

Please follow Clean Architecture rules. All financial code must be tested with xUnit. See `.editorconfig` for style conventions.

---

## 📄 License

MIT