# The erasure ledger lives outside Postgres

Restoring a backup rolls back every deletion request and cancel made after the backup was taken. A lost request means a user who asked to be erased stays. A lost cancel is worse: the purge erases someone who changed their mind. Purges themselves aren't at risk, because a user purged after the backup is still Pending deletion in it, with their old date, and the next purge erases them again.

So each request and cancel also goes to a write-once ledger in a private Supabase Storage bucket, `erasure-ledger`. One object per event holds the user id, `requested` or `cancelled`, and the deletion date. No names or emails. The request or cancel commits a `LedgerWrite` outbox row in the same transaction as the state change, and `ErasureWorker` writes the object within seconds. A failed write retries forever, and a ledger outage never blocks the user.

The first `AccountPurger` run after each start replays the ledger before it purges anyone. It reads the stored deletion dates and the outbox rows in one snapshot, then the ledger, and takes each user's latest event. A request the database lacks schedules the user with the ledger's date. A cancel at or after the database's date clears it. If the ledger can't be read, the run purges nobody and the next run tries again. A restore always restarts the API, so nobody has to remember a step.

`ErasureWorker` deletes each object 90 days after it was written. The oldest backup is a 90-day monthly, so no restore can need an older event.

## Considered options

- A Postgres table. A restore rolls it back with everything else.
- The OCI and R2 backup buckets. They sit outside Postgres, but the API holds no keys for them, and the VM's OCI policy can only create objects.
- Grafana logs. They're outside Postgres and already hold `DeletionRequested`, but they keep 14 days.

Supabase is a different provider from the VM and both backup buckets, and the API already holds its service role key for attachments.

## Consequences

- The purge depends on Supabase. If the bucket is missing or the key is wrong, nobody is purged, and the purge overdue alert fires after a day.
- A deletion made by hand, outside the app, writes no event, so a restore from before it undoes it. The data protection records list this as an accepted gap.
- Any new path where a user asks for deletion or cancels it has to add a `LedgerWrite` in the same transaction, or a restore can lose it. The replay itself writes none, since it only restores what the ledger already holds. Nothing catches a path that forgets.
