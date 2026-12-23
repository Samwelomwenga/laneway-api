# UI uptime check failing

Tier: page. The threshold is a starting guess. Retune it once real traffic exists.

## What fired

Under half the Synthetic Monitoring runs against `https://laneway-app.samwelomwenga.com/api/health` passed in the last 15 minutes. London and North Virginia each probe every 300 seconds, so the window holds about 6 runs. A run passes on a 200 with the body `ok` within 5 seconds, over TLS and IPv4. `/api/health` is a laneway-ui route handler that answers `ok` without calling the API or running `proxy.ts`. So this fires when the Tunnel's `laneway-app` route is broken or the UI container is down, never because the API is. One probe region failing alone keeps the ratio at half and doesn't fire. A deploy that rolls back inside 5 minutes fails one or two runs and doesn't either. The check turns off and the rule pauses whenever `ui_production_hosted` is false in the Terraform.

## The first query to run

In `grafanacloud-lanewayapi-prom`, the success ratio for each probe:

```promql
sum by (probe) (increase(probe_all_success_sum{job="laneway-ui-health"}[15m])) / sum by (probe) (increase(probe_all_success_count{job="laneway-ui-health"}[15m]))
```

Both probes near 0 means the UI is down for everyone. One probe near 0 and the other near 1 means a probe region or the path from it is broken. In Testing & synthetics, then Synthetics, the `laneway-ui-health` check's logs show each failed run's status and body.

Then, in `grafanacloud-lanewayapi-logs`, the UI container's stderr:

```logql
{service_name="laneway-ui-boot", deployment_environment_name="production"}
```

A startup error or a run of request errors here points at the UI itself. If [uptime check failing](uptime-check-failing.md) fired too, start there, since both hostnames share the Tunnel and the VM.

## Telling noise from attack

Noise looks like a deploy that took longer than usual, a Cloudflare incident, or a Grafana probe outage. Check the Cloudflare and Grafana status pages.

An attack looks like the endpoint answering with a body or a certificate that isn't ours, or Cloudflare showing a second connector on the `Laneway-API` Tunnel. Someone holding `TUNNEL_TOKEN` can run their own `cloudflared` and take traffic for the hostname. A flood that keeps the UI too busy to answer looks the same as an outage from outside, so check Cloudflare's traffic graph for `laneway-app`.

## What to do

1. In the Cloudflare dashboard, open Zero Trust, then Networks, Tunnels. `Laneway-API` must show Healthy with one connector, and its `laneway-app` routes must still send `^/api/v[0-9]+/` to `http://api:8080` and everything else to `http://ui:3000`.
2. Over Tailscale SSH on `laneway`, check the container and its healthcheck:

   ```sh
   docker ps --filter name=laneway-ui-1
   docker inspect --format '{{.State.Health.Status}}' laneway-ui-1
   ```

   A missing or restarting container, or `unhealthy`, means the UI is down. `healthy` means the fault is between the VM and the probes, so go back to step 1.
3. Read the container's last lines with `docker logs --tail 100 laneway-ui-1`. A crash loop shows the same startup error over and over.
4. Check whether a UI deploy just rolled back:

   ```sh
   journalctl -t laneway-ui-deploy --since "1 hour ago"
   ```

   `result=rolled-back` means the new image failed its healthcheck and the old one is back. The alert clears once runs pass again. `result=rollback-failed` means the old image failed too, and the container logs from step 3 hold the reason.

## When to escalate

[Escalate to an incident](../breach.md) when the endpoint answers with content that isn't ours, the Tunnel shows a connector you didn't start, or the `laneway-app` routes changed without a planned edit.
