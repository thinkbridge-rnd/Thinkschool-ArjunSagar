# Thinkschool - Arjun Sagar

ThinkSchool Apprentice Software Engineer learning and implementation repository.

## Repository structure

Each day contains individual pieces representing assessment tasks.

## Day 1 - Backend Foundations

1. Environment setup
2. Hello World in C# and TypeScript
3. ASP.NET Core Quotes API
4. Refactoring OrderController
5. AI-assisted development
6. Domain-driven design
7. Collection aggregate

## Day 2 - Backend Fundamentals

1. Dependency injection
2. Async and cancellation tokens
3. Domain unit tests
4. Rich domain models
5. JWT, OAuth 2.0 and OpenID Connect
6. JWT authentication
7. Refresh token rotation

## Day 3 - Security and Testing

1. Microsoft Entra ID
2. Authorization policies
3. Securing API endpoints
4. Testing pyramid
5. xUnit, FluentAssertions and NSubstitute
6. WebApplicationFactory integration testing
7. SQL Server integration testing using Testcontainers

## Development workflow

- Create a separate branch for each practical task.
- Preserve completed task implementations in their respective folders.
- Review and test changes before committing.
- Open a pull request and verify CI before merging into main.

Historical workflow files are preserved inside individual task folders.
Active GitHub Actions workflows are maintained in the root .github/workflows directory.
Day 4 CI and coverage details (active app: Day4/piece7/QuotesApi): Day4/piece7/QuotesApi/CI.md. Logging: Day4/piece7/QuotesApi/LOGGING.md. Tracing (OpenTelemetry + Jaeger): Day4/piece7/QuotesApi/TRACING.md. Azure Application Insights, Key Vault and alert: Day4/piece7/QuotesApi/AZURE.md. Configuration (IOptions, precedence, secrets): Day4/piece7/QuotesApi/docs/CONFIGURATION.md. Earlier Day 4 tasks: Day4/piece1, Day4/piece2, Day4/piece4, Day4/piece5, Day4/piece6.
Day 5 Task 1 (diagnose a slow endpoint using traces; active app: Day5/piece1/QuotesApi): CI and coverage: Day5/piece1/QuotesApi/CI.md. Tracing (OpenTelemetry + Jaeger): Day5/piece1/QuotesApi/TRACING.md.
Day 5 Task 2 (container image from dotnet publish without a Dockerfile; active app: Day5/piece2/QuotesApi): CI and coverage: Day5/piece2/QuotesApi/CI.md. Day 5 Task 1 stays in Day5/piece1/QuotesApi.
Day 5 Task 3 (Azure Container Apps fundamentals: resource group and Consumption environment): Day5/piece3/task3-container-apps-environment.txt.
Day 5 Task 4 (deploy QuotesApi to Azure Container Apps with azd; active app: Day5/piece4/QuotesApi): azure.yaml and infra/ in that folder; CI and coverage: Day5/piece4/QuotesApi/CI.md.
Day 5 Task 5 (verify the deployed QuotesApi in Application Insights with KQL; active app: Day5/piece5/QuotesApi): infra/ in that folder enables Azure Monitor through Key Vault; CI and coverage: Day5/piece5/QuotesApi/CI.md.
Day 5 Task 6 (Polly resilience for the Entra metadata backchannel; active app: Day5/piece6/QuotesApi): Extensions/EntraBackchannelExtensions.cs and Quotes.Tests.Integration/Resilience; CI and coverage: Day5/piece6/QuotesApi/CI.md.
Day 7 Task 1 (joins and CTEs on a fresh QuotesDay7 database in the quotes-n1-sql container; scripts in Day7/piece1): schema.sql generated from the Day 5 Task 6 SQL Server migration plus a Day 7 only Quotes.CreatedAt, seed data, author-summary.sql (CTE with window functions), verify.sql; run with Day7/piece1/run.sh.

## Technology stack

.NET 10, C#, ASP.NET Core, EF Core, SQLite, SQL Server,
Microsoft Entra ID, xUnit, FluentAssertions, NSubstitute,
Testcontainers, Docker and GitHub Actions.
