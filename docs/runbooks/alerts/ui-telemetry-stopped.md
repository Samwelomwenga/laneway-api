# UI telemetry stopped

Tier: notify. The threshold is a starting guess. Retune it once real traffic exists.

## What fired

The UI sent no `nodejs_eventloop_utilization_ratio` samples for 10 minutes. The Next server exports its Node runtime metrics every 60 seconds even at zero traffic, through the same exporter as its logs and traces. So this fires when the UI server is down, its exporter broke, or Grafana refuses the `laneway-ui-prd` token. The rule fires on no data and pauses whenever `ui_production_hosted` is false in the Terraform.

## The first query to run

In `grafanacloud-lanewayapi-prom`:

```promql
nodejs_eventloop_utilization_ratio{service_name="laneway-ui", deployment_environment_name="production"}
```

Then read the container's stderr, which Alloy ships without the SDK:

```logql
{service_name="laneway-ui-boot", deployment_environment_name="production"}
```

Lines there after the metrics stopped mean the server runs but its export fails. No lines either means the container or Alloy stopped.

## Telling noise from attack

Noise looks like a deploy or a host restart that ran longer than 10 minutes, or a token that expired on the rotation day. If [UI uptime check failing](ui-uptime-check-failing.md) fired too, the UI is down, so start there.

An attack looks like metrics going quiet while the UI still answers requests. Someone who could change the UI's config or its token could hide its server errors. Grafana can't tell the two apart, so check the UI from outside.

## What to do

1. Open `https://laneway-app.samwelomwenga.com/api/health`. It should answer `ok`.
2. Over Tailscale SSH on `laneway`, check the container with `docker ps --filter name=laneway-ui-1`.
3. Check the token with the `curl` loop in laneway-ui's Grafana runbook. Run it with `--project laneway-ui`, so it reads the UI's token. A 401 means the token expired or someone revoked it. Rotate it as that runbook says.
4. If the token works and the container runs, check that Doppler `laneway-ui` `prd` still holds every `OTEL_EXPORTER_OTLP_*` key, then redeploy the UI.

## When to escalate

[Escalate to an incident](../breach.md) when the token works, the keys are in place, and the export still stops, or when someone changed the `laneway-ui-otlp` access policy or the Doppler keys without a planned edit.
