# Activity keeps name copies and the purge rewrites them

An activity entry copies the username, first name, and last name of each user it names into `Data`. That is the actor, and for member entries the member too. ADR 0002 set this up so an entry still reads right after the rows it names are gone. The Kenya Data Protection Act makes a deleted user's name personal data that has to go. We keep the copies anyway. When `AccountPurger` erases a user, it rewrites every copy of their name to "Deleted user" and keeps the id.

To find those entries, each entry lists the users it names in `UserIds`, a `uuid[]` column with a GIN index. `ActivityWriter` fills it with the actor and, when the data implements `INamesMember`, the member. Npgsql translates `UserIds.Contains(id)` to `@>`, which the index serves, so the purge stays in LINQ.

## Considered options

- Store only ids in `Data` and look names up when the entry is read. Erasure would then be the user row's scrub alone. But every activity read would join users for the actor and the member, and the scrubbed row would need a stand-in name. Entries already copy workspace, board, list, and card names for the same reason, so users would be the one thing read live.
- Rewrite names with a JSON path scan over every entry and no `UserIds`. Nothing would find the rows short of reading the whole table.

## Consequences

- A new data record that names a second user has to implement `INamesMember`, or a name for it lands in `Data` that the purge never finds. Nothing else catches that.
- Entries written before the `UserIds` column list nobody. Laneway was pre-launch with no real users when it shipped, so there is no backfill.
- An entry shows the name the user had when it was written. Changing your name doesn't change old entries.
- ADR 0002's last consequence ends at the purge. Before it, a deleted user's entries still show their name. After it, they show "Deleted user".
