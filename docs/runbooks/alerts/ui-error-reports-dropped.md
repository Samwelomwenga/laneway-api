# UI error reports dropped

Tier: notify. The threshold is a starting guess. Retune it once real traffic exists.

## What fired

`/api/browser-errors` refused at least one report in the last 15 minutes because all callers together sent over 60 in one minute. The counter is `laneway_ui_faro_dropped` with `reason="global_limit"`. Faro never saw those reports, so [UI browser errors](ui-browser-errors.md) undercounts while this fires. The limit lives in one server process and resets each minute. The rule pauses whenever `ui_production_hosted` is false in the Terraform.

## The first query to run

In `grafanacloud-lanewayapi-prom`, every drop reason:

```promql
sum by (reason) (increase(laneway_ui_faro_dropped_total{service_name="laneway-ui", deployment_environment_name="production"}[15m]))
```

`ip_limit` high too means a few addresses send most reports. Then look at what did get through:

```logql
sum by (session_id) (count_over_time({service_name="laneway-ui", deployment_environment_name="production", kind="exception"} | logfmt [15m]))
```

And the container's stderr, in case the route itself failed:

```logql
{service_name="laneway-ui-boot", deployment_environment_name="production"}
```

## Telling noise from attack

Noise looks like a real bug on a busy page, with many sessions each sending a few reports and [UI browser errors](ui-browser-errors.md) firing too.

An attack looks like a few sessions or addresses sending most of the reports, `ip_limit` drops next to `global_limit`, or reports with values no real client sends. A flood can crowd out real reports, which is the point of watching this.

## What to do

1. If a real bug drives it, follow [UI browser errors](ui-browser-errors.md). The drops stop once the fix ships.
2. If a flood drives it, check Cloudflare's traffic for `/api/browser-errors` on `laneway-app` and block the sources there.
3. Don't raise the limit to make the alert go away. It also caps what reaches Faro's free tier.

## When to escalate

[Escalate to an incident](../breach.md) when the flood lasts over an hour, or comes with other signs of attack on the UI, such as [UI server error](ui-server-error.md) firing.
