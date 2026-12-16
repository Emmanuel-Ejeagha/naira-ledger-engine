# Images and diagrams

## Architecture diagrams

Mermaid sources are stored under [`architecture/`](architecture/) so they render on
GitHub and can be embedded in the documentation.

| File | Purpose |
|---|---|
| [`application-architecture.mmd`](architecture/application-architecture.mmd) | Frontend, API, PostgreSQL, Redis, and external integrations |
| [`aws-deployment-architecture.mmd`](architecture/aws-deployment-architecture.mmd) | ECS/Fargate task, VPC, ECR, IAM, and CloudWatch |
| [`deployment-workflow.mmd`](architecture/deployment-workflow.mmd) | Build → push → deploy → verify |

A rendered AWS deployment diagram is available at the repository root as
`aws-deploy-diagram.png` and is embedded in the README, `docs/aws-deployment.md`, and
`docs/architecture.md`.

These files are the source of truth for the diagrams embedded in
[`../architecture.md`](../architecture.md).

## Screenshots

See [`screenshots/README.md`](screenshots/README.md) for the deployment evidence that
should be captured and added manually. No generated or placeholder image files are
committed.
