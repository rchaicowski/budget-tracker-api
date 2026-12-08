[![CI](https://github.com/rchaicowski/budget-tracker-api/actions/workflows/ci.yml/badge.svg)](https://github.com/rchaicowski/budget-tracker-api/actions/workflows/ci.yml)

# Budget Tracker API

A RESTful backend API built with **ASP.NET Core** and **PostgreSQL** for managing personal finances — accounts, transactions, categories, and budgets — with JWT authentication and per-user data isolation.

---

## Tech Stack

* **Framework:** .NET 10 / C#
* **Database:** PostgreSQL, via Entity Framework Core (Npgsql provider)
* **Authentication:** JWT Bearer tokens, passwords hashed with BCrypt
* **Logging:** Serilog (structured console logging, plus request logging)
* **Testing:** xUnit + EF Core InMemory provider
* **API Docs:** Swagger / OpenAPI (Swashbuckle), with Bearer auth support in the UI
* **Containerization:** Docker, Docker Compose (multi-stage build for a lean runtime image)
* **Caching:** Redis via `IDistributedCache` (cache-aside, with graceful fallback to PostgreSQL)
* **Version Control:** Git & GitHub

---

## Database Schema

* `users`: User accounts — username, email, BCrypt password hash.
* `accounts`: Financial accounts (Checking, Savings, Credit Card) linked to a user. Stores an **opening balance**; current balance is computed from transactions at query time.
* `categories`: Shared category list (Groceries, Rent, Utilities, Salary, Entertainment, Other), seeded via EF Core migrations.
* `transactions`: Individual income/expense entries, linked to an account and a category.
* `budgets`: One spending limit per category per user. Limits are perpetual (they persist until changed); monthly performance is computed on demand from that month's expense transactions rather than stored.

> Schema is managed through EF Core migrations (`Migrations/` folder) rather than a hand-maintained SQL file, so migrations are the source of truth for the current schema.

---

## Getting Started

### Prerequisites

* [.NET SDK](https://dotnet.microsoft.com/download) 10.0 or later
* [PostgreSQL](https://www.postgresql.org/) running locally, **or** [Docker](https://www.docker.com/) + Docker Compose (see below for the fastest path)
* [Git](https://git-scm.com/)

### Option A: Docker Compose (fastest)

Spins up the API, a Postgres instance and Redis together, with nothing to install locally:

```bash
docker compose up --build
```

The API is available at `http://localhost:8080`, with Swagger UI at `http://localhost:8080/swagger`. Data persists across restarts in a named Docker volume; run `docker compose down -v` to reset it completely.

> **Note:** `docker-compose.yml` uses its own database (`budgettracker`) and hardcoded local-only credentials for convenience — this is intentional for a throwaway local dev database, but is **not** how secrets are handled for the non-Docker setup below (which uses `dotnet user-secrets`), and won't be how this is done once the project deploys to AWS. Don't reuse these credentials anywhere real.

### Option B: Local Postgres + `dotnet run`

If you'd rather run everything locally without Docker:

1. Clone the repo and restore dependencies:
   ```bash
   git clone <repo-url>
   cd BudgetTrackerApi
   dotnet restore
   ```
2. Create a Postgres database and a dedicated app user (don't use the `postgres` superuser role):
   ```sql
   CREATE DATABASE budget_tracker_dev;
   CREATE USER budget_tracker_app WITH PASSWORD 'your-password-here';
   GRANT ALL PRIVILEGES ON DATABASE budget_tracker_dev TO budget_tracker_app;
   ```
   Then, connected to `budget_tracker_dev` specifically, grant table/sequence access:
   ```sql
   GRANT USAGE ON SCHEMA public TO budget_tracker_app;
   GRANT ALL PRIVILEGES ON ALL TABLES IN SCHEMA public TO budget_tracker_app;
   GRANT ALL PRIVILEGES ON ALL SEQUENCES IN SCHEMA public TO budget_tracker_app;
   ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT ALL ON TABLES TO budget_tracker_app;
   ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT ALL ON SEQUENCES TO budget_tracker_app;
   ```
3. Configure secrets locally (never committed — see `appsettings.json.example` for the expected shape):
   ```bash
   dotnet user-secrets init
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=budget_tracker_dev;Username=budget_tracker_app;Password=your-password-here"
   dotnet user-secrets set "Jwt:Key" "a-long-random-secret-at-least-32-characters"
   ```
4. Apply migrations:
   ```bash
   dotnet ef database update
   ```
5. Run the API:
   ```bash
   dotnet run
   ```
   Swagger UI is available at `/swagger` in development.

> **Note:** Redis is optional for local runs. If nothing is listening on `127.0.0.1:6379`, the API falls back to the database (the status endpoint is just slower). To enable caching, run `docker run -d -p 127.0.0.1:6379:6379 redis:7-alpine`.

### Running Tests

```bash
cd BudgetTrackerApi.Tests
dotnet test
```

---

## Authentication

Most endpoints require a JWT. To authenticate:

1. `POST /api/Users` to register, or `POST /api/Users/login` if you already have an account.
2. Copy the `token` field from the response.
3. In Swagger UI, click **Authorize** (top right) and enter `Bearer {token}`.
4. Authenticated requests are now scoped to that user — accounts and transactions are automatically filtered to the logged-in user, and attempting to access or modify another user's data returns `404`/`400` rather than exposing it.

---

## API Endpoints

### Users (`/api/Users`)
* `GET /api/Users` — Retrieve all users *(public — for demo purposes; no sensitive data returned)*
* `GET /api/Users/{id}` — Retrieve a single user by ID *(public)*
* `POST /api/Users` — Register a new user
* `POST /api/Users/login` — Authenticate and receive a JWT

### Accounts (`/api/Accounts`) — requires authentication
* `GET /api/Accounts` — List the current user's accounts, with computed current balance
* `GET /api/Accounts/{id}` — Retrieve one of the current user's accounts by ID
* `POST /api/Accounts` — Create a new account for the current user

### Transactions (`/api/Transactions`) — requires authentication
* `GET /api/Transactions` — List transactions on accounts owned by the current user
* `GET /api/Transactions/{id}` — Retrieve a single transaction (must belong to the current user)
* `POST /api/Transactions` — Create a transaction (requires a valid `accountId` owned by the current user and a valid `categoryId`)
* `PUT /api/Transactions/{id}` — Update a transaction (ownership re-validated on the new account too)
* `DELETE /api/Transactions/{id}` — Delete a transaction

### Budgets (`/api/Budgets`) — requires authentication
* `GET /api/Budgets` — List the current user's budgets
* `POST /api/Budgets` — Create a budget for a category (one per category per user; limit must be greater than 0)
* `GET /api/Budgets/status` — Spend vs. limit for each budget in the current month, with remaining amount (computed in a single database-side `GroupBy` query; cached in Redis per user per month, see Caching)

---

## Caching (Redis)

`GET /api/Budgets/status` is the most expensive read, so it uses a cache-aside pattern on Redis (`IDistributedCache`):

* **Key:** `budget-status:{userId}:{year}-{month}`: per user, per month, built in one place (`CacheKeyHelper`).
* **Read path:** check Redis first; on a miss, run the database query and store the JSON result with a 5-minute expiry.
* **Invalidation:** creating a budget, or creating, updating or deleting a transaction, removes that user's key so the next read recomputes.
* **Failure behavior:** every Redis call is wrapped so an outage never fails a request. The API falls back to PostgreSQL (slower, still correct). Client timeouts are 250 ms, and the cache write is skipped once a read has already failed.
* **Production:** Redis runs as a container on the same host, bound to `127.0.0.1` only, capped at 64 MB with LRU eviction. The Security Group exposes only ports 22 and 80.

---

## CI/CD & Deployment

* **Continuous Integration:** Every `push` and `pull_request` to `main` triggers a GitHub Actions workflow (`.github/workflows/ci.yml`) that restores, builds, and runs the full test suite.
* **Artifact Publishing:** On a successful build on `main`, the pipeline builds the multi-stage Docker image and publishes it to the GitHub Container Registry (GHCR), tagged with both `latest` and the immutable commit SHA:
  ```bash
  docker pull ghcr.io/rchaicowski/budget-tracker-api:latest
  ```
* **Continuous Deployment:** After a successful build and image publish on `main`, the pipeline connects over SSH to the production EC2 instance and redeploys automatically — pulling the newly published image, stopping/removing the previous container, and starting the new one with `--restart unless-stopped`. A push to `main` that passes CI is live in production within minutes, with no manual deployment step.
* **Branch protection** on `main` requires the CI job to pass before a pull request can be merged, so failing code cannot reach production.
* **Production infrastructure:** AWS EC2 (Ubuntu) running the API as a Docker container, PostgreSQL (dedicated least-privilege role, not superuser), Redis (container bound to loopback only, capped at 64 MB with LRU eviction), and Nginx as a reverse proxy. Nginx terminates TLS on port 443 using a free Let's Encrypt certificate for the server's Elastic IP (short-lived, renewed automatically) and forwards to the container; the fixed Elastic IP keeps deploys and the certificate valid across restarts.

---

## Security Notes

* Passwords are hashed with BCrypt; plaintext passwords are never stored or logged.
* All account/transaction endpoints validate that the resource belongs to the authenticated user before returning or modifying it, preventing IDOR (Insecure Direct Object Reference) access to other users' data.
* Secrets (DB credentials, JWT signing key) are kept out of source control via `dotnet user-secrets` locally; `appsettings.json` in the repo contains placeholder values only.
* Production traffic is encrypted with HTTPS (TLS terminated at Nginx). The Security Group exposes only ports 22, 80 and 443; the database and Redis are not reachable from the internet, and Redis listens on loopback only.

---

## Roadmap

* [x] Budgets endpoints (per-category limits, current-month spend-vs-budget status)
* [ ] Monthly reports/aggregation endpoint
* [ ] Filtering & pagination on transaction list
* [x] Redis caching (budget status: cache-aside, invalidation on writes, graceful fallback)
* [ ] Rate limiting on auth endpoints
* [ ] Receipt attachments (S3)
* [ ] Recurring transactions worker (Python)
* [x] Dockerized local dev environment
* [x] CI/CD via GitHub Actions (build, test, publish to GHCR, auto-deploy on merge to `main`)
* [x] AWS deployment (EC2 + Nginx + Docker, continuously deployed)
* [x] HTTPS (Let's Encrypt certificate for the Elastic IP, renewal automated)
* [ ] Redirect HTTP to HTTPS (after the first automatic renewal is verified)
* [ ] Forwarded headers (real client IPs and scheme behind Nginx)
