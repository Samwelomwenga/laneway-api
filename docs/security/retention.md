# Retention schedule

How long Laneway keeps personal data in each store, and what removes it. This is the working copy of the schedule that reg 19 of the Data Protection (General) Regulations 2021 asks for. It also meets ASVS 14.1.2 and 14.2.4. The privacy policy states the main periods, and the yearly audit at the bottom checks that the two agree.

Each row shows the store as it is today. "The accounts PR" below means the accounts and export PR of the data protection build, which brings Pending deletion, the purge, and the export. A PR that changes a store, its period, or what removes it changes its row in the same diff. A row marked "not built yet" names the store a later PR adds, and that PR fills the row in. [The controller's records](data-protection.md) list the processors behind each outside store.

## Postgres

| Store | Purpose | Period | What removes it | Code or config |
|---|---|---|---|---|
| User row and profile | The account itself | Until the purge. Asking to be deleted sets `DeletionDate` 14 days out and ends sessions. The row keeps its memberships, email, names, and profile until then. Within an hour of the date the purge blanks the email, password hash, the date a password was added, phone, bio, location, and picture, renames the user "Deleted user", sets `DeletedAt` and `PurgedAt`, and keeps the id. It removes their memberships and export records, deletes workspaces where they were the only member with their boards, and rewrites their name in activity entries. The email and username can sign up again | `AccountPurger`, hourly, one transaction per user. The "Purge overdue" alert fires a day after a missed date | `AuthService.DeleteUserAsync`, `Features/User/AccountPurger.cs` |
| Accounts | Sign-in methods tied to a user | As the user row | `AccountPurger` | `Features/Account/` |
| Google link | Signs the user in with Google. A row holds the user id, the id Google gives their Google account (`sub`), and the date it was linked. No Google email or token | Until the user unlinks Google, or the purge. An unverified user's link goes with the user after 7 days, or as soon as a new sign-up or another user's email change takes their address. Undoing an email change deletes a link made since the change | `AccountPurger`. `AuthSweeper` for unverified users, by cascade. `AuthService` when the user unlinks Google, or someone takes the address or undoes an email change | `Features/Auth/ExternalLogin.cs` |
| Terms acceptance rows and `AgeConfirmedAt` | Proof the user accepted each terms version and confirmed their age. A row holds the user id, the terms version, the privacy policy version shown, and the time. No IP or user agent | As the user row. A sign-up that takes over an unverified user's address replaces that user's rows, and an unverified user's rows go with the user after 7 days | `AuthSweeper` for unverified users, by cascade. `AccountPurger` deletes the rows and clears the column | `TermsAcceptance`, `User.AgeConfirmedAt`, written by `AuthService.SignUpAsync` and `AuthService.SignUpWithGoogleAsync` |
| Export records | When the user downloaded their data, for the 5-a-day limit and the Profile row. A record holds the user id, the start and completion times, the format version, and the file count. The zip itself streams to the user and is never stored | 1 year after the export starts, or the purge if that comes first | `ExportRecordSweeper`, hourly, and `AccountPurger` | `ExportRecordSweeper.KeptFor`, `Features/DataExport/` |
| Work content: workspaces, boards, lists, cards, checklists, labels, attachment rows | The product | Until a user deletes it | The delete itself | Each feature's service |
| Activity entries in a live board | History and comments, per [ADR 0002](../adr/0002-activity-entries-hold-comments-and-outlive-items.md) | Life of the board, deleted cards and lists included | The board's deletion starts the next row's clock | `Features/Activity/` |
| Activity entries and former readers of a deleted workspace or board | Let former readers read or copy what they need | 90 days after the deletion. A deleted workspace takes only its own entries, not those of its boards, which each keep their own date. An entry for a card moved between boards stays while either board is live. Places the purge deletes count from the purge. Places deleted before this release have no row and stay, because Laneway had no users yet | `DeletedPlaceSweeper`, hourly. Each delete writes a `DeletedPlaces` row with the date, and the sweeper removes the row last | `DeletedPlaceSweeper.KeptAfterDeletion`, `Features/Membership/FormerReader.cs` |
| Sessions and their refresh tokens | Sign-in, and the session list in Profile | 30 days after the session ends | `SessionSweeper`, hourly. Refresh tokens go with their session by cascade | `SessionSweeper.KeptAfterFinish` |
| Auth tokens: verify, reset, email change, undo | One-time links | Until they expire | `AuthSweeper`, hourly | `AuthToken` |
| Password history | Lets an undone email change ask for a password the user had recently | 14 days after the password is replaced, or until the user undoes an email change with Google | `AuthSweeper`. `AuthService` on that undo | `PasswordHistoryEntry.KeptFor` |
| Unverified users | Sign-ups that never verified | 7 days after sign-up or the last change | `AuthSweeper` | `AuthSweeper.UnverifiedLife` |
| Deliveries | What email went to which address, and its status | 30 days | `DeliverySweep`, run by `DeliveryWorker` | `DeliverySweep.DeliveryLife` |
| Invites | Pending invites to an email address | Until they expire, 30 days after they are sent | `InviteSweeper`, hourly | `Invites.Lifetime` |
| Copy jobs | Background board and list copies | 7 days after the job finishes | `CopyJobSweep`, run by `CopyJobWorker` | `CopyJobSweep.JobLife` |
| Suppressions | Addresses that bounced, complained, or unsubscribed, so Laneway never mails them again | Forever, by the communication map's decision | Nothing | `Features/Message/Suppression.cs` |
| Erasure ledger outbox rows | A deletion request or cancel waiting for its ledger write | Seconds, until the write lands. A failed write retries and never gives up | `ErasureWorker` deletes the row once the object is written | `LedgerWrite`, `Features/User/ErasureWorker.cs` |
| Brevo log outbox rows | The address to erase from Brevo's logs after a purge | Until Brevo confirms the delete, at most 30 days. The purge writes the row in the same transaction as the scrub | `ErasureWorker` deletes the row when Brevo confirms, and drops it with a warning 30 days after the purge | `BrevoLogDelete`, `Features/User/ErasureWorker.cs` |

## Files and outside stores

| Store | Purpose | Period | What removes it | Code or config |
|---|---|---|---|---|
| Attachment files in Supabase Storage | Files users upload to cards | Follow the attachment row, about a minute after it goes. Supabase's own system logs may stay 365 days under its DPA s.11.2(b). | `PendingObjectDrainer`, every minute | `Features/Attachment/PendingObjectDrainer.cs` |
| Erasure ledger in Supabase Storage, bucket `erasure-ledger` | Replays deletion requests and cancels after a restore. Each object holds a user id, `requested` or `cancelled`, and the deletion date | 90 days per object, as long as the oldest backup | `ErasureWorker`, hourly, by the time in the object's name | `Features/User/SupabaseErasureLedger.cs`, [ADR 0018](../adr/0018-the-erasure-ledger-lives-outside-postgres.md) |
| Backups in OCI Object Storage | Restore after loss or corruption | `daily/` and `predeploy/` 30 days, `monthly/` 90 days | OCI lifecycle rules. The nightly backup logs each prefix's oldest object, and the [backup older than its period](../runbooks/alerts/backup-older-than-its-period.md) alert fires 2 days past the period. The check starts on the VM replace that ships it. | `terraform/vm/backups.tf`, `terraform/vm/laneway-backup.sh`, `terraform/alerting/rules.tf` |
| Backups in Cloudflare R2, bucket `laneway-backups` | The one copy outside Oracle | `daily/` and `predeploy/` 30 days, `monthly/` 90 days | R2 lifecycle rules. The Cloudflare dashboard sets the rules, not Terraform. The same nightly check and alert as OCI. | [The Cloudflare runbook](../runbooks/cloudflare.md), `terraform/vm/laneway-backup.sh`, `terraform/alerting/rules.tf` |
| Grafana Cloud logs and traces, Faro error reports | Security, abuse handling, and debugging | Up to 30 days. 14 today on the free tier | Grafana's stack retention. Logs keep the full client IP for those 14 days. | [The logging inventory](logging-inventory.md) |
| VM journal | Host and container logs on the VM | 30 days or 2 GB, whichever comes first. The 30 days starts on the VM replace that ships it. Until then, 2 GB with no time limit. | journald's `MaxRetentionSec` and `SystemMaxUse` | `terraform/vm/cloud-init.yaml`, `journald.conf.d/laneway.conf` |
| Brevo transactional logs | Delivery records and email bodies, which Brevo keeps for spam checks | 1 month, the shortest Brevo allows. Brevo stores no previews, because the setting is off. | Brevo's retention setting. After a purge, `ErasureWorker` also calls `DELETE /v3/smtp/log/{address}` for the purged address | Brevo account settings, set by hand |
| Cloudflare edge analytics | Traffic stats for the tunnel's hostnames | At least 31 days | Cloudflare's own retention. Laneway has no setting. | None |
| Grafana IRM notification logs | Which alert went where | 30 days | Grafana's own retention. Laneway has no setting. | None |
| Grafana alert groups | Alert history | No automatic end | The yearly audit deletes resolved groups older than 30 days by hand | None |

Brevo also tracks clicks on links in Laneway's emails, and only Enterprise customers can turn that off. Two settings limit it. Anonymous transactional tracking is on, so a click is kept without the contact or the IP. "Track contacts whose consent is unknown" is set to No, so opens count only in aggregate. Both sit under Settings in the one Brevo account behind the shared dev and prd key.

## The controller's own records

These live in one private Google Sheet, in the Google account behind the privacy inbox. [The controller's records](data-protection.md#where-the-private-logs-live) say more.

| Store | Purpose | Period | What removes it |
|---|---|---|---|
| Rights request log, and the mail threads | Proof each request was answered in time | 2 years after the request closes | The controller deletes the row and the thread by hand |
| Breach log, and the notices sent | The s.43(8) record of every data breach, reported or not | 5 years after the data breach closes | The controller deletes the row by hand |

## Yearly audit

Once a year, and whenever a new store or processor arrives, the controller audits:

- this file, row by row, against the code and config it names
- [the controller's records](data-protection.md)
- [the breach runbook](../runbooks/breach.md), the ODPC form's fields, and each processor's notice channel
- that the privacy policy's periods agree with this file

The audit also deletes Grafana alert groups resolved more than 30 days ago, and rows past their period in the private sheet. Each audit adds a line below.

| Date | What it found and changed |
|---|---|
| | No audit has run yet. The first is due by 2027-12-31. |
