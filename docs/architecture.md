# Architecture

This document describes the Naira Ledger Engine application and AWS deployment
architecture. Diagrams are Mermaid and render on GitHub.

## 1. Application architecture

The backend follows Clean Architecture with strict dependency direction:

```text
WebApi (presentation) → Infrastructure → Application → Domain
```

- **Domain** — aggregates, value objects, entities, and repository interfaces with no
  external dependencies.
- **Application** — use cases, commands, queries, validation, and idempotency.
- **Infrastructure** — EF Core persistence, Redis, Hangfire, Paystack, SendGrid, JWT.
- **WebApi** — ASP.NET Core Minimal API endpoints, SignalR, health checks, middleware.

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

## 2. AWS deployment architecture

```mermaid
flowchart TB
    Client["API client / Vercel frontend"]

    subgraph VPC["Amazon VPC"]
        IGW["Internet Gateway"]
        subgraph PublicSubnet["Public subnet"]
            Task["ECS Fargate task (awsvpc)"]
            subgraph Containers["Shared network namespace"]
                API["API container :8080"]
                PG[("PostgreSQL 16 (internal)")]
                RD[("Redis 7 (internal)")]
            end
        end
    end

    ECR[("Amazon ECR (private image)")]
    IAM["IAM task execution role"]
    CW["Amazon CloudWatch Logs"]

    Client -->|"HTTP :8080 (restricted /32)"| IGW
    IGW --> Task
    API -->|"localhost:5432"| PG
    API -->|"localhost:6379"| RD
    ECR -. "image pull at deployment" .-> API
    IAM -. "ECR pull + CloudWatch writes" .-> ECR
    IAM -.-> CW
    API --> CW
    PG --> CW
    RD --> CW
```

![AWS deployment architecture diagram](../aws-deploy-diagram.png)

ECR is a deployment-time image source, not a runtime dependency. PostgreSQL and Redis
are internal task dependencies and are not publicly exposed.

## 3. Deployment workflow

```mermaid
flowchart LR
    SRC["Source code"] --> BUILD["Docker build (Dockerfile)"]
    BUILD --> PUSH["Push image to ECR"]
    PUSH --> REGISTER["Update ECS task definition"]
    REGISTER --> DEPLOY["Deploy to Fargate"]
    DEPLOY --> HEALTH["Verify /health/ready"]
```

This is the workflow used for the manual deployment. The repository's manual
GitHub Actions deployment workflow automates the same sequence but is not claimed to
be the mechanism used for this run.

## 4. Container communication

| From | To | Transport | Notes |
|---|---|---|---|
| Browser / Vercel frontend | API container | HTTP `8080` | Restricted by security group |
| API container | PostgreSQL | TCP `5432` over `localhost` | Shared task network namespace |
| API container | Redis | TCP `6379` over `localhost` | TLS controlled by `Redis:UseTls` |
| API container | Paystack | HTTPS outbound | Payment initialization and verification |
| API container | SendGrid | HTTPS outbound | Transactional email |

## 5. Network boundaries

- Public subnet with an internet gateway provides internet connectivity.
- A security group allows inbound TCP `8080` only from a single `/32` address.
- PostgreSQL and Redis have no public inbound rules and are reachable only within the
  task's network namespace.
- Public IP assignment is currently enabled for the task.

## 6. Request flow

1. A client or the Vercel frontend sends an HTTP request to the API on port `8080`.
2. The request passes the security group and reaches the API container.
3. The API authenticates the request, then reads or writes PostgreSQL through EF Core.
4. Refresh-token and cache operations use Redis.
5. Financial writes are recorded as immutable, balanced ledger entries.
6. The response is returned to the client.

## 7. Logging and observability flow

- The API writes structured JSON logs to the console.
- The `awslogs` driver forwards container output to CloudWatch Logs.
- PostgreSQL and Redis sidecars stream their logs to their own CloudWatch streams.
- `/health/live` reports process liveness; `/health/ready` checks PostgreSQL and Redis.

OpenTelemetry OTLP export is available but opt-in via `OpenTelemetry:OtlpEndpoint` and
is not part of this deployment.

## 8. Security boundaries

- Non-root API container.
- Fail-fast production configuration validation.
- PostgreSQL and Redis kept off the public internet.
- Single-source security-group ingress.
- Purpose-specific IAM task execution role.
- No committed secrets or credentials.

Remaining gaps are documented in
[`docs/aws-deployment.md`](aws-deployment.md#15-limitations-and-future-improvements).
