# AWS Deployment — Naira Ledger Engine

This document records the practical AWS deployment journey for the Naira Ledger
Engine backend. It is written for engineers reviewing the project as a portfolio of
cloud and DevOps experience.

> **Status:** This describes a real, manually performed deployment run. Resource
> identifiers (account IDs, task ARNs, live IP addresses, security group IDs) are
> intentionally omitted for security. Where a fact was observed in the AWS console
> but is not captured in this repository, it is marked as *reported*.

## 1. Overview

The backend is a .NET 10 ASP.NET Core Web API packaged as a Docker image and deployed
to AWS using:

- Amazon Elastic Container Registry (ECR) — private image storage.
- Amazon Elastic Container Service (ECS) with the Fargate launch type.
- Amazon VPC networking with a public subnet.
- AWS IAM — a dedicated ECS task execution role.
- Amazon CloudWatch Logs — container logging.

The React frontend is deployed separately on Vercel and is not part of the ECS task.

## 2. AWS architecture

```mermaid
flowchart TB
    Client["API client / Vercel frontend"]

    subgraph VPC["Amazon VPC"]
        IGW["Internet Gateway"]
        subgraph PublicSubnet["Public subnet"]
            Task["ECS Fargate task (awsvpc)"]
            subgraph Containers["Task containers (shared network namespace)"]
                API["Naira Ledger API<br/>HTTP :8080"]
                PG[("PostgreSQL 16<br/>internal")]
                RD[("Redis 7<br/>internal")]
            end
        end
    end

    ECR[("Amazon ECR<br/>private image")]
    IAM["IAM task execution role"]
    CW["Amazon CloudWatch Logs"]

    Client -->|"HTTP :8080 (restricted /32)"| IGW
    IGW --> Task
    API -->|"localhost:5432"| PG
    API -->|"localhost:6379"| RD
    ECR -. "image pull at task start" .-> API
    IAM -. "ECR pull + log writes" .-> ECR
    IAM -.-> CW
    API --> CW
    PG --> CW
    RD --> CW
```

![AWS deployment architecture diagram](../aws-deploy-diagram.png)

ECR supplies the image during deployment only; it is not in the runtime request path.
PostgreSQL and Redis run as sidecars inside the task and communicate with the API over
`localhost` through the shared `awsvpc` network namespace.

## 3. AWS services used

| Service | Purpose | Integration |
|---|---|---|
| Amazon ECR | Private Docker image registry | Stores the API image pulled by Fargate at task start |
| Amazon ECS | Container orchestration | Runs and supervises the Fargate task |
| AWS Fargate | Serverless compute for containers | Runs the task without managing EC2 instances |
| AWS IAM | Least-privilege credentials | Task execution role grants ECR pull and CloudWatch log writes |
| Amazon VPC | Isolated network | Hosts the public subnet and internet gateway |
| Internet Gateway | Outbound/inbound internet access | Connects the public subnet to the internet |
| Security Groups | Instance-level firewall | Restricts inbound access to TCP 8080 |
| Amazon CloudWatch Logs | Centralized logging | Collects logs from all three containers |

## 4. Container architecture

The ECS task runs three containers (*reported*):

1. **Naira Ledger API** — .NET 10 application, listens on HTTP `8080`.
2. **PostgreSQL 16** — the application database.
3. **Redis 7** — refresh-token storage and cache.

The API reaches PostgreSQL and Redis through `localhost` because all containers share
the task's network namespace under `awsvpc` networking. PostgreSQL and Redis do not
publish public ports.

The API image is produced by
[`backend/NairaLedger.WebApi/Dockerfile`](../backend/NairaLedger.WebApi/Dockerfile):

- Multi-stage .NET SDK build and `aspnet` runtime.
- Runs as a non-root user.
- Exposes only port `8080`.
- Disables in-container diagnostics.

## 5. Amazon ECR image management

- The API image is stored in a private ECR repository.
- The image is built locally from the backend Dockerfile, tagged, and pushed to ECR.
- A new ECS task-definition revision references the updated image.

The repository contains a starting single-container task template at
[`deploy/aws/ecs-task-definition.template.json`](../deploy/aws/ecs-task-definition.template.json).
This template represents the API container only and is a **starting point**, not a
byte-for-byte copy of the live three-container task definition.

> *Reported* — the live task definition includes the PostgreSQL and Redis sidecar
> container definitions. Those definitions are not committed to this repository.

## 6. ECS cluster and Fargate configuration

- Launch type: **Fargate**.
- Network mode: **`awsvpc`**.
- Public IP assignment: **enabled** during this deployment run (*reported*). This is a
  deliberate convenience for the training/portfolio phase and is listed as a future
  improvement to remove.

## 7. IAM execution role

A dedicated ECS **task execution role** is used to:

- Pull the API image from ECR.
- Publish logs to CloudWatch Logs.

This is separate from any application **task role** that would grant runtime AWS API
permissions. The repository task template contains placeholders for both, but the
live deployment's task role should be verified against the current task definition
before it is described further.

## 8. VPC networking and security groups

- The task runs in a VPC public subnet (*reported*).
- Inbound access to TCP `8080` is restricted to the operator's public IP using a `/32`
  security group rule.
- PostgreSQL and Redis have no public inbound security group rules.

This configuration protects the stack during development, but it is not a production
ingress model. HTTPS termination at a load balancer or reverse proxy is a future
improvement.

## 9. Environment configuration

Production startup validates configuration and fails fast when required values are
missing. Required environment variables include:

| Variable | Purpose |
|---|---|
| `ConnectionStrings__DefaultConnection` | PostgreSQL connection string |
| `Redis__ConnectionString` | Redis connection string |
| `Redis__UseTls` | Explicit TLS control for Redis (`true`/`false`) |
| `Jwt__Secret`, `Jwt__Issuer`, `Jwt__Audience` | JWT signing configuration |
| `FrontendBaseUrl` | Verification/reset link base URL |
| `Cors__AllowedOrigins__0…N` | Allowed HTTPS frontend origins |

Redis TLS is configurable through `Redis__UseTls`. For the local Redis sidecar
deployment this was set to `Redis__UseTls=false`.

## 10. CloudWatch logging

CloudWatch Logs is configured for the API, PostgreSQL, and Redis containers using the
`awslogs` driver.

- The log group used during this deployment is: `/ecs/naira-ledger-training-task`
  (*reported*).
- Each container writes to its own log stream.
- Sensitive values (connection strings, passwords, JWTs, API keys) must never appear in
  screenshots or pasted log excerpts.

## 11. Deployment workflow

The deployment was performed manually. The repository also contains a manual GitHub
Actions workflow ([`deploy-aws.yml`](../.github/workflows/deploy-aws.yml)) that builds,
pushes to ECR, and updates the ECS service through OIDC. That workflow was not
necessarily the mechanism used for this deployment and is documented as automation
available for future use.

```mermaid
flowchart LR
    SRC["Source code"] --> BUILD["Docker build"]
    BUILD --> PUSH["Push image to ECR"]
    PUSH --> REGISTER["Update ECS task definition"]
    REGISTER --> DEPLOY["Deploy to Fargate"]
    DEPLOY --> HEALTH["Verify /health/ready"]
```

## 12. Application health verification

Readiness is exposed at `/health/ready` and checks PostgreSQL and Redis. During this
deployment the endpoint returned:

- Overall status: **Healthy**
- PostgreSQL: **Healthy**
- Redis: **Healthy**

Swagger/OpenAPI was also accessed successfully during testing.

## 13. Security considerations

- PostgreSQL and Redis are not publicly exposed.
- Port `8080` is restricted to a single `/32` source address.
- The ECS task execution role is purpose-specific.
- The API container runs as a non-root user.
- Secrets are not committed to the repository.

Current limitations that must be resolved before any real-world production use:

- Public IP assignment is enabled.
- HTTPS ingress is not yet implemented.
- The `/32` source restriction changes whenever the operator's ISP-assigned IP changes.

## 14. Cost considerations

Fargate, ECR, VPC data transfer, and CloudWatch Logs can incur charges. A single
low-traffic Fargate task with sidecar PostgreSQL and Redis is a training-scale design,
not a managed, highly available production architecture.

## 15. Limitations and future improvements

Implemented in this deployment:

- ECR image storage.
- ECS/Fargate task execution.
- Sidecar PostgreSQL and Redis.
- IAM task execution role.
- VPC public subnet and internet gateway.
- Security group restricted to a single source IP.
- CloudWatch Logs.
- Readiness verification.

Future improvements (not yet implemented):

- HTTPS ingress via Application Load Balancer or a reverse proxy.
- Disable public IP assignment and place tasks in private subnets.
- Managed RDS PostgreSQL and managed Redis with TLS.
- Secrets management instead of plain environment variables.
- A dedicated task role distinct from the execution role.
- Automated, reviewed OIDC deployment pipeline.
- CloudWatch alarms and structured log alerting.

See [`docs/troubleshooting.md`](troubleshooting.md) for the issues encountered and
resolved during this deployment.
