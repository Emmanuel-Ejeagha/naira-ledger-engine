# AWS ECS/Fargate deployment

This directory contains the API task-definition template. Deployment is deliberately
**manual**: the GitHub workflow runs only through `workflow_dispatch`, and no AWS
resources are created by the repository's CI workflow.

> **Cost warning:** ALB, NAT, Fargate, RDS, ElastiCache, Secrets Manager, ECR, and
> CloudWatch can incur charges. Review the AWS pricing and remove unused resources
> after a portfolio demonstration.

## 1. Target architecture

- Public ALB with an HTTPS listener and an ACM certificate.
- ECS Fargate tasks in private subnets, with public IP assignment disabled.
- Outbound internet access through NAT (or suitable VPC endpoints plus NAT for
  Paystack/SMTP). Tasks must be able to reach ECR, Secrets Manager, CloudWatch,
  Paystack, and the configured SMTP service.
- RDS PostgreSQL and ElastiCache Redis in private subnets. Their security groups
  must accept connections only from the ECS task security group.
- CloudWatch Logs for structured JSON application logs.
- Secrets Manager for the database connection string, Redis connection string,
  and JWT signing key. The ECS task role needs no AWS permissions by default.

The ALB target group uses `ip` targets on port `8080`. Terminate TLS at the ALB;
the container intentionally listens on HTTP only.

## 2. IAM and GitHub configuration

Create separate ECS execution and task roles trusted by `ecs-tasks.amazonaws.com`.
The execution role normally uses `AmazonECSTaskExecutionRolePolicy` plus a scoped
policy allowing `secretsmanager:GetSecretValue` only for the application secrets.
Add `kms:Decrypt` only if those secrets use a customer-managed KMS key.

For GitHub deployment, configure an OIDC provider and a role trusted by
`token.actions.githubusercontent.com`. Restrict its trust policy to this repository,
the `production` environment, and the intended ref. Grant only the permissions needed
for ECR push, ECS task-definition read/registration, ECS service update, and
`iam:PassRole` on the two ECS roles.

Repository variables:

| Variable | Example meaning |
|---|---|
| `AWS_REGION` | Deployment region |
| `ECR_REPOSITORY` | Existing ECR repository name |
| `ECS_CLUSTER` | Existing ECS cluster name |
| `ECS_SERVICE` | Existing ECS service name |
| `ECS_TASK_DEFINITION` | `naira-ledger-api` |

Repository secret: `AWS_DEPLOY_ROLE_ARN`, containing the OIDC deployment role ARN.
Protect the `production` GitHub environment with required reviewers where possible.

## 3. Secrets and configuration

Create these Secrets Manager secrets before registering the task:

| Task environment variable | Secret contents |
|---|---|
| `ConnectionStrings__DefaultConnection` | Full PostgreSQL connection string, including credentials and `SSL Mode=Require` |
| `Redis__ConnectionString` | TLS-enabled ElastiCache connection string (`rediss://…` or equivalent TLS configuration) |
| `Jwt__Secret` | Random signing key of at least 32 bytes |

Store secret values directly in Secrets Manager; do not put them in the task JSON,
GitHub variables, workflow logs, command history, or this repository.

Optional Paystack and SMTP settings use `Paystack__SecretKey`, `Smtp__Host`,
`Smtp__Port`, `Smtp__Username`, `Smtp__Password`, `Smtp__FromAddress`, and
`Smtp__FromName`. Add them to the task definition when those integrations are used;
passwords and API keys must be entries under `secrets`, not `environment`.

`Seed__AdminPassword` is intentionally absent. If an administrator must be created,
add it temporarily as a secret, deploy once, sign in, change the password, and then
remove the seed secret from a subsequent task-definition revision.

## 4. Register the initial task definition

Build and push an image to ECR, then set the following local environment variables
without recording secret values:

- `EXECUTION_ROLE_ARN`, `TASK_ROLE_ARN`
- `API_IMAGE_URI` (an immutable ECR tag or digest)
- `FRONTEND_BASE_URL`, `FRONTEND_ORIGIN` (absolute HTTPS URL/origin)
- `DATABASE_CONNECTION_SECRET_ARN`, `REDIS_CONNECTION_SECRET_ARN`, `JWT_SECRET_ARN`
- `LOG_GROUP_NAME`, `AWS_REGION`

Render and register the template:

```bash
cd deploy/aws
envsubst < ecs-task-definition.template.json > ecs-task-definition.json
aws ecs register-task-definition --cli-input-json file://ecs-task-definition.json
```

The rendered file contains secret ARNs, not secret values. Treat it as deployment
configuration and do not commit it.

Create the ECS service with:

- Desired count: **1**.
- Public IP: disabled.
- Deployment maximum: **100%**; minimum healthy: **0%** for the single-task
  portfolio setup. This prevents old and new tasks from running startup migrations
  concurrently, at the cost of a short deployment interruption.
- ALB health check: `GET /health/live` (not `/health/ready`). Dependency failures
  should not make the ALB repeatedly replace otherwise healthy tasks.
- Deregistration delay: approximately 30 seconds. Set the ALB idle timeout high
  enough for SignalR long polling (for example 120 seconds).

Use `/health/ready` for external dependency/readiness monitoring. It checks both
PostgreSQL and Redis and will fail when either dependency is unavailable.

## 5. Deploy updates

Run **Deploy API to AWS ECS (manual)** from GitHub Actions. The workflow:

1. Assumes the configured role through OIDC; no long-lived AWS keys are stored.
2. Builds with `backend/.dockerignore`, excluding `.env`, build output, and tests.
3. Pushes an immutable image tagged with the commit SHA by default.
4. Renders the current task definition with the new image and updates the service.
5. Waits for ECS service stability.

The application currently applies EF migrations and seed data at startup. Back up
RDS before a migration and retain one task during deployment. Scaling out safely
requires moving migrations to a separate release step and adding a distributed
SignalR backplane; do not simply increase desired count.

## 6. Post-deployment checks

- ALB targets become healthy on `/health/live`.
- `/health/ready` returns healthy when PostgreSQL and Redis are reachable.
- CloudWatch contains one JSON event per line and no credentials or connection
  strings.
- Registration, login, wallet creation, transfer replay, and KYC authorization work
  through the HTTPS ALB endpoint.
- Swagger is unavailable and the Hangfire dashboard remains disabled unless
  explicitly enabled with admin authorization.
- Paystack webhook signature verification and SMTP delivery are tested separately
  with environment-specific credentials.

## 7. OpenTelemetry and CloudWatch alarms

Native ECS, ALB, RDS, and ElastiCache metrics need no application changes. For
application traces and runtime/HTTP metrics, run an ADOT/OpenTelemetry collector
(for example as an ECS sidecar) and set this task environment variable:

```text
OpenTelemetry__OtlpEndpoint=http://localhost:4317
```

Use the collector's actual endpoint and configure its own CloudWatch/X-Ray export
permissions. Do not set the endpoint when no collector is listening. If the endpoint
is absent or empty, the application does not start the OTLP exporters.

Traces cover ASP.NET Core requests and outbound HTTP calls; metrics cover ASP.NET
Core, outbound HTTP, and the .NET runtime. SQL statement capture is intentionally
not enabled. Request paths are retained, but query strings are removed so email
verification tokens and SignalR access tokens are not exported. Production Serilog
request logs also exclude query strings and emit JSON to CloudWatch.

Create alarms appropriate to the deployment's traffic and portfolio budget. A useful
starting set is:

| Signal | CloudWatch source | Suggested condition |
|---|---|---|
| Unhealthy API targets | `AWS/ApplicationELB`, `UnHealthyHostCount` | Greater than 0 for two consecutive periods |
| API server errors | `AWS/ApplicationELB`, `HTTPCode_Target_5XX_Count` | Sustained count above the expected baseline |
| High API latency | `AWS/ApplicationELB`, `TargetResponseTime` | p95 above the agreed threshold |
| Fargate saturation | `AWS/ECS`, `CPUUtilization`, `MemoryUtilization` | Sustained utilization above 80% |
| Database capacity | `AWS/RDS`, `FreeStorageSpace`, `DatabaseConnections` | Storage low or connections near the configured limit |
| Redis pressure | `AWS/ElastiCache`, `DatabaseMemoryUsagePercentage`, `Evictions` | Memory near capacity or evictions above 0 |
| Application failures | CloudWatch Logs JSON filter such as `{ $.Level = "Error" }` | Error count above 0; tune expected third-party failures separately |
| Outbox failures | Log filter matching `Failed to publish outbox message` | Alert on recurring failures or attempts reaching the dead-letter limit |

Route actionable alarms through SNS to an operator email/queue. Avoid paging on a
single transient Paystack, SMTP, or Redis failure; use consecutive periods and
review dead-lettered outbox messages before replaying anything.

For rollback, deploy the previous immutable image. A previous image may still
require the newer database schema, so destructive migrations need a separate
backward-compatibility and restore plan. Keep RDS automated backups enabled and
test restoration before treating the deployment as more than a portfolio demo.
