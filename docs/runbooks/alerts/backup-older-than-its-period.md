# Backup older than its period

Tier: notify. The 2 days of slack is a starting guess. Retune it once real months have run.

## What fired

A bucket holds a dump older than its prefix's period plus 2 days. `daily/` and `predeploy/` keep 30 days and `monthly/` keeps 90, so the rule fires past 768 and 2208 hours. Each nightly `laneway-backup` run lists both buckets after its uploads. For each prefix it logs a line like `store=r2 prefix=daily objects=30 oldest_hours=701`. The rule reads the last such line per store and prefix from the past 26 hours. It runs hourly and pauses whenever `production_hosted` is false in the Terraform.

A lifecycle rule that stopped deleting fires it. That breaks the [retention schedule](../../security/retention.md). Once the accounts PR adds the erasure ledger, it breaks that too. The ledger replays deletion requests for 90 days, so a restore from an older dump would bring back people the ledger has forgotten.

A run that can't list a bucket logs `error=list-failed store=<store>`, and [backup failed](backup-failed.md) fires on that line instead of this rule. The run still ends `result=ok` when both uploads worked. A night with no listing at all leaves this rule quiet, and [no backup in 26 hours](no-backup-in-26-hours.md) covers it.

## The first query to run

In `grafanacloud-lanewayapi-logs`, over the last 2 days:

```logql
{service_name="laneway-backup", deployment_environment_name="production"} |= "oldest_hours="
```

The line with the high `oldest_hours` names the store and the prefix.

## Telling noise from attack

Noise looks like one store a few hours past the line. Neither OCI nor R2 promises to delete on the exact day, and the next night's line clears it.

An attack looks like a rule deleted or changed when nobody on the rota did it. Someone who wants old data kept around can do that in the Cloudflare dashboard or in OCI's lifecycle policy. Check who changed it before you fix it.

## What to do

1. For `store=r2`, read the rules back with the `cf r2 buckets lifecycle get` line in [the Cloudflare runbook](../cloudflare.md#the-bucket). A wrong prefix, a trailing space most of all, or a wrong `maxAge` is the usual cause. Fix it in the dashboard, then read it back again.
2. For `store=oci`, plan `terraform/vm` from the laptop as in [the Terraform runbook](../terraform.md#plan-terraformvm-from-the-laptop). Drift on `oci_objectstorage_object_lifecycle_policy.backups` means someone changed the rules outside Terraform, and the apply puts them back. No drift means OCI isn't running the rule. Check the `object_storage_lifecycle` policy in `terraform/oci-bootstrap/vm.tf`, since OCI needs it to delete objects.
3. The rules act within a day or so of the fix. The alert clears after the next nightly run logs a lower `oldest_hours`.

## When to escalate

[Escalate to an incident](../breach.md) when a rule changed and nobody on the rota changed it. Escalate too when the old dump is more than 90 days old and someone asked for erasure in that time, since a restore would bring them back.
