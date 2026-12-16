# Deployment screenshots

Add real AWS console screenshots here using the filenames below. Do not commit fake or
placeholder images. Redact account IDs, ARNs, live public IP addresses, and any
sensitive log content before committing.

| Filename | What to capture | What it proves | What to redact |
|---|---|---|---|
| `ecs-running-task.png` | ECS cluster showing the running Fargate task | The service is running on Fargate | Account ID, cluster/task ARNs, region identifiers |
| `ecs-container-details.png` | Task details listing API, PostgreSQL, and Redis containers | Three containers share the task | Container ARNs, task ID, environment variable values |
| `ecr-image.png` | ECR repository showing the API Docker image | The image is stored in a private registry | Registry URI account ID, image digest if sensitive |
| `cloudwatch-api-logs.png` | CloudWatch API log stream | The API produces logs | Log messages containing tokens, connection strings, or email addresses |
| `cloudwatch-postgres-logs.png` | CloudWatch PostgreSQL log stream | PostgreSQL runs and logs inside the task | Database names, users, host details |
| `cloudwatch-redis-logs.png` | CloudWatch Redis log stream | Redis runs and logs inside the task | Password/host details if present |
| `swagger-ui.png` | Swagger UI showing the API documentation | OpenAPI is reachable | Any Authorization header value in the browser |
| `health-readiness.png` | `/health/ready` response showing PostgreSQL and Redis Healthy | Readiness checks pass | Host/IP in the URL bar if sensitive |
| `security-group-ingress.png` | Security group inbound rule for TCP 8080 with a `/32` source | Inbound access is restricted to one IP | Account ID, group ID, and the source IP itself |

Capture each page with the browser address bar hidden or the sensitive portion
redacted. Prefer capturing the relevant panel only rather than the full console frame.
