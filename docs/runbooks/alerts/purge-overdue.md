# Purge overdue

Tier: notify. The one-day grace is a starting guess. Retune it once real deletions have run.

## What fired

`AccountPurger` logged `PurgeOverdue`. It runs hourly and erases each user whose deletion date has passed. After each run it counts users more than a day past their date with no `PurgedAt`, and it logs `PurgeOverdue` with that count in `Overdue` when it isn't zero. The rule fires on any such line in the past 2 hours. It pauses whenever `production_hosted` is false in the Terraform.

A user still in the database a day after their date breaks the [retention schedule](../../security/retention.md) and the promise in the deletion email. The usual cause is a purge that fails every hour for the same user. Each failure logs `PurgeFailed` with the user id and the exception, and rolls back that user alone.

## The first query to run

In `grafanacloud-lanewayapi-logs`, over the last day:

```logql
{service_name="laneway-api", deployment_environment_name="production"} | scope_name="Laneway.Api.AccountPurger" | event_name=~"PurgeFailed|PurgeOverdue|SweepFailed|LedgerReplayFailed"
```

`PurgeFailed` names the user in `UserId` and carries the exception. `SweepFailed` means the run failed before it reached any user, most often because the database was down. `LedgerReplayFailed` means the first run after a start couldn't read the erasure ledger in Supabase, so no run purges anyone until it can.

## Telling noise from attack

Noise looks like a single `PurgeOverdue` right after a long outage. The API was down past someone's date plus a day, and the next run purges them and clears the alert.

An attack looks like a purge blocked on purpose, such as a trigger or a long-held lock on the user's rows. A `PurgeFailed` exception that names a database object nobody on the rota created points there.

## What to do

1. Read the `PurgeFailed` exception. A constraint or a missing column after a deploy means a migration changed something the purge touches. Fix the purge, ship it, and the next hourly run retries the user.
2. With `LedgerReplayFailed` lines, read the exception. A missing `erasure-ledger` bucket, a rotated service role key, or a Supabase outage are the likely causes. Fix it and the next hourly run replays and purges.
3. With no `PurgeFailed` lines, check that the API is running and `SweepFailed` is quiet. A purger that never runs logs nothing per user.
4. The alert clears once a run logs no `PurgeOverdue`, within 2 hours of the fix.

## When to escalate

[Escalate to an incident](../breach.md) when a user stays unpurged more than 7 days past their date, or when someone blocked the purge on purpose. Both mean personal data Laneway promised to erase is still there.
