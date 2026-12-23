# UI browser errors

Tier: notify. The threshold is a starting guess. Retune it once real traffic exists.

## What fired

3 or more distinct Faro sessions reported an exception in the last 15 minutes. A session is one browser tab, so a fault reached several people. The rule skips reports with `source: api`, because a laneway-api 5xx has its own alerts in laneway-api. Reports reach Faro only through the UI's `/api/browser-errors`, which drops any exception with no frame from `/_next/static/`. The rule pauses whenever `ui_production_hosted` is false in the Terraform.

## The first query to run

In `grafanacloud-lanewayapi-logs`, the reports by session:

```logql
sum by (session_id, type, value) (count_over_time({service_name="laneway-ui", deployment_environment_name="production", kind="exception"} | logfmt | context_source!="api" [15m]))
```

Each line carries `page_url` as a route pattern, `app_version`, `context_source`, and a minified `stacktrace`. laneway-ui's alerting runbook says how to resolve a frame with the release's source maps.

If any report holds a `context_digest`, a server component failed too. Look for its `RequestFailed` line under `{service_name="laneway-ui"}`, and for the container's own copy:

```logql
{service_name="laneway-ui-boot", deployment_environment_name="production"}
```

## Telling noise from attack

Noise looks like one `type` and `value` on one `page_url`, often right after a deploy, from sessions on the new `app_version`. Stale tabs on the old release after a deploy also report chunk load errors for a while.

An attack looks like many sessions in a few seconds with the same report, or values that no real client would send. Someone can post to `/api/browser-errors` by hand. The route limits each IP to 10 a minute and all callers to 60, so [UI error reports dropped](ui-error-reports-dropped.md) firing at the same time points at a flood.

## What to do

1. Group by `type`, `value`, and `page_url`. One group is one bug.
2. Resolve its top frames from the release's source maps, as laneway-ui's alerting runbook says.
3. If the bug came with a release, redeploy the previous image, then fix it in laneway-ui.
4. If the reports look fabricated, ignore them and watch the dropped counter.

## When to escalate

[Escalate to an incident](../breach.md) when a report's `value` holds data that shouldn't leave the browser, such as a token or an email address, or when the stack points at a script that isn't ours.
