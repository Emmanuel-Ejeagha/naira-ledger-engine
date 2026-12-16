# Deployment Troubleshooting

Real issues encountered while deploying the Naira Ledger Engine backend to AWS ECS
Fargate, and how they were resolved. No secrets or sensitive log content are included.

## 1. PostgreSQL container startup failure

- **Problem:** The ECS task failed before the API became healthy.
- **Symptoms:** The task stopped or the API could not connect to the database.
- **Root cause:** Required PostgreSQL environment variables were missing from the task
  definition.
- **Investigation:** Reviewed the stopped task's CloudWatch logs and the container
  environment in the task definition.
- **Resolution:** Added the missing PostgreSQL environment variables and registered a
  new task definition revision.
- **Verification:** The PostgreSQL sidecar started and the API connected successfully.
- **Lessons learned:** Validate every container's environment variables before
  registering a task definition; a single missing variable can prevent the whole task
  from starting.

## 2. Missing production configuration

- **Problem:** The API exited during startup.
- **Symptoms:** The container logged a production configuration validation failure.
- **Root cause:** Required application settings (connection string, JWT secret, origins,
  and related values) were not supplied.
- **Investigation:** Read the fail-fast error, which lists the missing configuration
  keys without exposing their values.
- **Resolution:** Supplied all required environment variables for the production
  environment.
- **Verification:** The API completed startup and served requests.
- **Lessons learned:** Fail-fast configuration validation shortens diagnosis and avoids
  deploying a partially configured service.

## 3. Redis TLS mismatch

- **Problem:** The readiness check reported Redis as unhealthy.
- **Symptoms:** `/health/ready` failed on the Redis check.
- **Root cause:** Redis was running without TLS, but the application was configured to
  use TLS for Redis.
- **Investigation:** Compared the Redis sidecar configuration against the application's
  Redis settings.
- **Resolution:** Made Redis TLS explicit through the `Redis:UseTls` setting. For the
  local Redis sidecar, `Redis__UseTls=false` was configured. The image was rebuilt,
  pushed to ECR, and deployed through a new ECS task definition revision.
- **Verification:** `/health/ready` reported both PostgreSQL and Redis as Healthy.
- **Lessons learned:** TLS behavior should be explicit rather than implicitly derived
  from the environment, and any TLS change requires a new image/task revision to take
  effect.

## 4. Swagger HTTP 404

- **Problem:** Swagger/OpenAPI returned HTTP 404.
- **Symptoms:** The Swagger UI endpoint was not reachable.
- **Root cause:** Swagger was not enabled in the running configuration.
- **Investigation:** Reviewed the Swagger enablement condition and configuration.
- **Resolution:** Enabled Swagger through the application's `Swagger:Enabled` setting
  and verified the configuration took effect.
- **Verification:** Swagger UI loaded and the OpenAPI JSON was reachable.
- **Lessons learned:** Environment-gated documentation endpoints depend on the active
  configuration, not just the presence of the middleware registration.

## 5. Public IP change and security group restrictions

- **Problem:** The API became unreachable.
- **Symptoms:** Requests timed out even though the task appeared healthy.
- **Root cause:** The ISP-assigned public IP address changed, so the `/32` security
  group rule no longer matched the operator's new source IP.
- **Investigation:** Checked the security group ingress rule and the current public IP.
- **Resolution:** Updated the security group to allow the new public IP on TCP `8080`.
- **Verification:** The API was reachable again.
- **Lessons learned:** Restricting access to a single dynamically assigned client IP
  creates operational churn. Long-term access should use HTTPS through a load balancer
  or reverse proxy with a stable identity model.

## 6. CloudWatch log troubleshooting

CloudWatch Logs is the primary diagnostic tool for the Fargate task.

- Each container writes to its own stream within the task log group.
- To investigate a stopped task, review the API stream first, then PostgreSQL and Redis.
- Look for startup configuration errors, connection failures, and unhandled exceptions.
- Confirm no credentials, connection strings, tokens, or API keys appear before sharing
  any excerpt.

The observed log group for this deployment was `/ecs/naira-ledger-training-task`.
