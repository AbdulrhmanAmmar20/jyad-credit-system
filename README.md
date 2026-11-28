# Credit System API

A .NET 8 API that manages user credits. Credits are only spent by executing tasks, and the
balance has to stay correct under concurrency, retries and restarts. Most of the work here
went into that core: the CRUD around it is intentionally plain.

<p align="center">
  <img src="docs/dataflow.svg" width="100%"
       alt="Animated data flow: executing a task is charged once in a single transaction and answers 202, a worker finishes the task, and the client polls for the result. Scheduled grants and the abandoned-task reaper run in the background.">
</p>

## Class diagram

![Class diagram](docs/class-diagram.png)

## Contents

- [Class diagram](#class-diagram)
- [Quick start](#quick-start)
- [Walkthrough](#walkthrough)
- [Endpoints](#endpoints)
- [How the guarantees hold](#how-the-guarantees-hold)
- [Execution model](#execution-model)
- [Assumptions](#assumptions)
- [Design decisions and trade-offs](#design-decisions-and-trade-offs)
- [Tests](#tests)
- [Project structure](#project-structure)
- [What I would do with more time](#what-i-would-do-with-more-time)

## Quick start

Requirements: Docker, and the .NET 8 SDK if you want to run outside Docker or run the tests.

**Everything in Docker**

```bash
docker compose up --build
```

Swagger UI: http://localhost:8080/swagger

**API on the host, database in Docker**

```bash
docker compose up -d postgres
dotnet run --project src/CreditSystem.Api
```

Swagger UI: http://localhost:5080/swagger

Migrations are applied automatically on startup.

**Tests**

```bash
dotnet test
```

Docker must be running: the integration tests start a throwaway PostgreSQL container with
[Testcontainers](https://dotnet.testcontainers.org/). No other setup is needed.

## Walkthrough

```bash
API=http://localhost:8080

curl -s -X POST $API/auth/register -H 'Content-Type: application/json' \
  -d '{"email":"sara@example.com","password":"correct-horse-battery"}'

TOKEN=$(curl -s -X POST $API/auth/login -H 'Content-Type: application/json' \
  -d '{"email":"sara@example.com","password":"correct-horse-battery"}' | jq -r .accessToken)

curl -s $API/me -H "Authorization: Bearer $TOKEN"
# {"id":"...","email":"sara@example.com","registeredAt":"...","balance":500}

TASK=$(curl -s -X POST $API/tasks -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' -d '{"name":"resize images"}' | jq -r .id)

curl -s -i -X POST $API/tasks/$TASK/execute -H "Authorization: Bearer $TOKEN"
# HTTP/1.1 202 Accepted   {"status":"Running","cost":14,...}

curl -s -i -X POST $API/tasks/$TASK/execute -H "Authorization: Bearer $TOKEN"
# HTTP/1.1 200 OK         {"status":"Running","cost":14,...}   (retry: nothing charged)

curl -s $API/tasks/$TASK -H "Authorization: Bearer $TOKEN"
# poll until "status" is Succeeded or Failed (10 to 40 seconds)

curl -s $API/me/credits/transactions -H "Authorization: Bearer $TOKEN"
# [{"type":"TaskCharge","amount":-14,"balanceAfter":486,...},
#  {"type":"SignupBonus","amount":500,"balanceAfter":500,...}]
```

## Endpoints

All endpoints except `/auth/*` and `/health` require `Authorization: Bearer <token>`.
Errors use RFC 7807 problem details.

| Method | Path | Description | Responses |
|---|---|---|---|
| POST | `/auth/register` | Create an account with 500 credits. Body: `{ email, password }` | 201, 400, 409 |
| POST | `/auth/login` | Get a JWT (60 min). Body: `{ email, password }` | 200, 401 |
| GET | `/me` | Profile and current balance | 200 |
| GET | `/me/credits` | Balance, grants applied so far, next grant time | 200 |
| GET | `/me/credits/transactions?limit=50` | Ledger history, newest first | 200 |
| POST | `/tasks` | Create a task (free). Body: `{ name }` | 201, 400 |
| GET | `/tasks?limit=50` | The caller's tasks, newest first | 200 |
| GET | `/tasks/{id}` | One task. Poll this after executing | 200, 404 |
| POST | `/tasks/{id}/execute` | Start the task. Safe to retry | 202, 200, 404 |
| GET | `/health` | API and database reachability | 200, 503 |

`POST /tasks/{id}/execute` returns:

- **202 Accepted** when this call started the task. The cost has been charged and the task is
  `Running`; poll `GET /tasks/{id}` for the result.
- **200 OK** when the task was resolved immediately as `Rejected` (not enough credits), or when
  the task had already been executed. In that case it is a retry: the current state is returned
  and nothing is charged.
- **404** for an unknown id and for another user's task, deliberately indistinguishable.

Task states: `Pending` -> `Running` -> `Succeeded` | `Failed`, or `Pending` -> `Rejected`.

`/auth/*` is rate limited to 10 requests per minute per IP.

## How the guarantees hold

### The balance never goes negative

The balance check and the deduction are one SQL statement:

```sql
UPDATE credit_accounts SET balance = balance - @cost
WHERE user_id = @userId AND balance >= @cost
```

If no row is updated, the task is `Rejected` and nothing is deducted. When two transactions
race on the same account, PostgreSQL makes the second one wait for the first to commit and then
re-evaluates `balance >= @cost` against the new balance. There is no window between reading
the balance and writing it, so no lost updates and no overdraft. A `CHECK (balance >= 0)`
constraint backs this up at the database level.

### A task is charged exactly once

`TaskExecutionService.StartAsync` runs in one transaction:

1. `SELECT ... FROM tasks WHERE id = @id AND user_id = @userId FOR UPDATE` locks the task row.
   A concurrent or retried call for the same task blocks here.
2. If the task is no longer `Pending`, return its current state. The blocked retry lands here
   once the first call commits.
3. Pick the random cost, run the conditional debit, append a ledger entry, set the task to
   `Running` (or `Rejected`), commit.

The ledger entry's idempotency key is `task-charge:{taskId}` with a unique index. If a second
charge for the same task were ever attempted, the insert would fail and roll back the whole
transaction, debit included. So the task id is the idempotency key, and the database enforces it
twice: through the row lock and through the unique key.

The cost is generated once and stored on the task, so a retry never re-rolls it.

### Grants are durable and exactly once

The grant schedule is stored on the account: `grants_applied` and `next_grant_at`
(registration time + 3 days, then every 3 days). `GrantScheduler` runs once at startup and then
every minute, and `GrantService` does the following per batch, in one transaction:

1. `SELECT ... FROM credit_accounts WHERE next_grant_at <= now ... FOR UPDATE SKIP LOCKED`.
2. For each account, work out how many periods are due (more than one after downtime), append
   one ledger entry per period with key `grant:{userId}:{period}`, then advance `balance`,
   `grants_applied` and `next_grant_at` together.
3. Commit.

A crash before commit leaves nothing applied, and the next run redoes it. A crash after commit
leaves the schedule already advanced, so nothing is repeated. Missed periods are caught up,
never skipped, and the schedule stays anchored to the registration time rather than drifting
to when the scheduler happened to run. `SKIP LOCKED` lets several API instances run the
scheduler at once on disjoint accounts, and the per-period unique key is the backstop.

### Every balance change is auditable

`credit_transactions` is append-only. Every change to a balance (signup bonus, task charge,
grant) writes exactly one row in the same transaction, with the resulting `balance_after`. The
tests assert after every scenario that the cached balance equals the sum of the ledger.

### Users only see their own data

The user id always comes from the validated token's `sub` claim and every query filters by it.
Another user's task returns 404, not 403, so ids cannot be probed. Passwords are hashed with
PBKDF2 (ASP.NET Core Identity's hasher). Login answers unknown emails and wrong passwords with
the same response and the same timing. Tokens are HS256 only, which rules out `alg: none` and
algorithm-swap tricks.

## Execution model

I chose **asynchronous execution: 202 Accepted plus polling**.

Holding the request open for up to 40 seconds would be simpler for the client, but proxies and
load balancers commonly time out around 30 to 60 seconds, and a client that times out tends to
retry. That turns a slow request into exactly the duplicate-execution problem this system has
to defend against. Returning quickly after the charge is committed keeps connections short and
makes the response to a retry well defined.

After the commit, the task id goes onto an in-memory `Channel`. `TaskExecutionWorker` runs each
task as its own async flow (up to 200 at once, including several for the same user), waits the
simulated 10 to 40 seconds, and marks the task `Succeeded` or `Failed` with a conditional
`UPDATE ... WHERE status = 'Running'`.

The in-memory queue is lost if the process dies. That is acceptable because the database
already says the task is `Running` and when its lease expires (max duration + 30 s).
`AbandonedTaskReaper` runs at startup and every 30 seconds, and marks expired `Running` tasks
as `Failed`. The credits stay deducted, consistent with the rule that failed tasks are not
refunded.

## Assumptions

- **Failed tasks keep their charge.** The spec's row for `Failed` says both "credits were
  deducted" and "No credits are deducted". I followed the deliverables section ("a failed task
  not refunding credits"): a failed task is charged and not refunded.
- **How tasks fail.** The spec does not say, so a started task fails with 10% probability
  (`TaskExecution:FailureRate`), part-way through its run.
- **Rejected is final.** A rejected task is not retried automatically when credits arrive. The
  user creates a new task. Its `cost` field shows the price it could not pay.
- **Grant timing.** A grant becomes due exactly every 3 days from registration and is applied
  within one scheduler interval (1 minute) of that moment, or immediately on startup if the app
  was down.
- **A task interrupted by a crash or restart ends as `Failed`**, after its lease expires.
- **Emails are case-insensitive** and stored normalized.
- **Retrying `execute` on a finished task** returns 200 with its final state rather than an error.

## Design decisions and trade-offs

**PostgreSQL, also in tests.** The guarantees depend on row locks, `SKIP LOCKED`, check
constraints and unique indexes. EF Core's in-memory provider has none of those, so concurrency
tests against it would pass even with a broken implementation. The tests run against a real
PostgreSQL 16 container instead.

**Conditional UPDATE for the debit**, over the alternatives:

- Optimistic concurrency (row version plus retry) works, but under contention on one account
  most attempts fail and retry. The conditional update never retries; it just waits briefly.
- `SERIALIZABLE` isolation also works, but turns contention into serialization failures that
  every caller must retry.
- An in-process lock per user (`SemaphoreSlim`) breaks as soon as there are two API instances.

**Ledger plus a cached balance.** The balance column makes reads cheap and gives the debit a
single row to lock. The ledger gives auditability and carries the idempotency keys. Both change
in the same transaction.

**Task id as the idempotency key** rather than an `Idempotency-Key` header. "Execute this task"
already names the operation uniquely, so a separate key would add a second identifier and a
table to store it, without making anything safer.

**Stored grant schedule** rather than computing grants lazily on read (which mutates state
during a GET) or using Hangfire or Quartz (another set of tables and a scheduler to explain, for
something one indexed query and one transaction do).

**Fail abandoned tasks instead of resuming them.** Resuming needs a durable queue or an outbox.
For simulated work, failing after the lease is simpler and matches the business rule. See below
for what I would do in production.

**Smaller choices:** migrations run on startup for convenience (in a multi-instance deployment
they should be a separate release step); three projects (Domain, Infrastructure, Api) without
MediatR or CQRS layers, which this size of service does not need; minimal APIs; `TimeProvider`
and `ITaskSimulation` are injected so tests control time and randomness.

## Tests

`dotnet test` runs 51 tests: 16 unit tests on the domain and 35 integration tests that boot the
real API against PostgreSQL. Each credit test ends by asserting `balance == SUM(ledger) >= 0`.

| Requirement | Test |
|---|---|
| Balance never negative under concurrency | `Parallel_executions_never_overdraw_the_balance`: 100 tasks at cost 7 fired at once on 500 credits. Exactly 71 succeed, 29 are rejected, 3 credits remain. |
| | `Parallel_executions_with_random_costs_drain_the_balance_but_never_below_zero`: 150 tasks with real random costs. |
| Retried execute charges once | `Concurrent_retries_of_the_same_execute_call_charge_exactly_once`: 20 simultaneous calls for one task give one 202, nineteen 200s and one ledger entry. A later retry also charges nothing. |
| Insufficient credits rejected, nothing deducted | `Task_is_rejected_without_deduction_when_cost_exceeds_balance` |
| Failed task not refunded | `Failed_task_keeps_its_charge` |
| Grants durable and exactly once | `Crash_midway_through_a_grant_leaves_nothing_applied_and_the_next_run_applies_it_once` (a command interceptor kills the transaction after the ledger insert), `Concurrent_scheduler_instances_grant_each_period_exactly_once`, `Missed_grants_are_caught_up_after_downtime...`, `Grants_and_task_charges_on_the_same_account_interleave_without_losing_updates` |
| Crash during execution | `Task_abandoned_mid_run_is_failed_by_the_reaper_and_not_refunded` |
| Per-user access | `TaskAccessTests`, `AuthTests` |

I also checked that the tests fail when the protection is removed. Replacing the conditional
debit with a read-then-write made 100 of 100 tasks succeed instead of 71. Removing
`FOR UPDATE SKIP LOCKED` from the grant query made the concurrent scheduler test fail on the
ledger's unique key.

## Project structure

```
src/
  CreditSystem.Domain/          Entities and rules. No framework dependencies.
    Credits/                    CreditAccount, CreditTransaction (ledger), CreditRules
    Tasks/                      WorkTask state machine, TaskRules
    Users/
  CreditSystem.Infrastructure/  EF Core, PostgreSQL, background jobs
    Credits/                    GrantService, GrantScheduler
    Tasks/                      TaskExecutionService, worker, reaper, simulation
    Persistence/                DbContext, entity mappings, migrations
  CreditSystem.Api/             Endpoints, JWT auth, rate limiting, Program.cs
tests/
  CreditSystem.UnitTests/
  CreditSystem.IntegrationTests/
docs/
  class-diagram.png             Rendered from class-diagram.html
```

### Configuration

| Key | Default | Meaning |
|---|---|---|
| `ConnectionStrings:CreditDb` | local compose database | PostgreSQL connection |
| `Jwt:SigningKey` | dev-only value | At least 32 bytes. Set `Jwt__SigningKey` outside development |
| `Jwt:AccessTokenLifetimeMinutes` | 60 | |
| `TaskExecution:FailureRate` | 0.1 | Probability a started task fails |
| `TaskExecution:MaxConcurrentExecutions` | 200 | Tasks running at once per instance |
| `TaskExecution:LeaseGrace` | 00:00:30 | Added to the 40 s max duration before a task counts as abandoned |
| `Grants:PollInterval` | 00:01:00 | How often due grants are checked |
| `RateLimiting:AuthRequestsPerMinute` | 10 | Per IP, on `/auth/*` |

To regenerate the diagram after editing `docs/class-diagram.html`, screenshot it with any
Chromium-based browser (Chrome or Edge):

```bash
chrome --headless=new --hide-scrollbars --force-device-scale-factor=2 --window-size=1600,1720 \
  --virtual-time-budget=10000 --screenshot=docs/class-diagram.png "file://$PWD/docs/class-diagram.html"
```

## What I would do with more time

- **Resume interrupted tasks** instead of failing them: keep the queue in the database (poll
  `Running` tasks with `SKIP LOCKED`) or use a broker, so a restart picks up where it left off.
- **Idempotency key on `POST /tasks`.** Retrying task creation can create a duplicate task. It
  costs nothing (creation is free and each task is charged once), but clients would still
  appreciate the protection.
- **Refresh tokens and revocation.** Access tokens are currently valid until they expire.
- **Observability:** OpenTelemetry traces and metrics for charge latency, rejections, grant lag
  and reaped tasks.
- **Cursor pagination** for tasks and transactions instead of `limit`.
- **Load test** (k6) against several API instances sharing one database, to measure contention on
  a single hot account.
- **Migrations as a deploy step** rather than on startup.
