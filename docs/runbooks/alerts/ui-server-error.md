# UI server error

Tier: page. The threshold is a starting guess. Retune it once real traffic exists.

## What fired

The UI's Next server logged `RequestFailed` or `ProxyFailed` under the `Laneway.Ui.Server` scope in the last 5 minutes. `RequestFailed` comes from Next's `onRequestError`, so a server render, a route handler, or a server action threw. `ProxyFailed` means `proxy.ts` threw before routing, which fails every page that runs it. Either one means someone saw an error page. The rule pauses whenever `ui_production_hosted` is false in the Terraform.

## The first query to run

In `grafanacloud-lanewayapi-logs`:

```logql
{service_name="laneway-ui", deployment_environment_name="production"} | scope_name="Laneway.Ui.Server" | event_name=~"RequestFailed|ProxyFailed"
```

Each line carries `exception_type`, `exception_message`, and `exception_stacktrace`. A `RequestFailed` line also carries `routePath`, `routeType`, and `digest`, and its trace id opens the failed request in `grafanacloud-lanewayapi-traces`. A `ProxyFailed` line carries `route`.

Then read the container's stderr around the same minute:

```logql
{service_name="laneway-ui-boot", deployment_environment_name="production"}
```

Next prints each request error there twice, so expect pairs. Lines there with no match in the first query point at an error the SDK never saw, such as one during startup.

## Telling noise from attack

Noise looks like one route failing for everyone after a deploy, or a run of errors that all name the same `digest`. Check whether `service_version` changed just before the first line.

An attack looks like errors spread over many routes from requests nobody's client sends, such as odd methods, which show as `other`, or route patterns that only a script would hit. A flood of failing requests also looks like this, so check Cloudflare's traffic graph for `laneway-app`.

## What to do

1. Group the lines by `routePath` or `route`, and by `exception_type`. One route and one type is a bug. Many of each points at something shared, such as the API, an env var, or the proxy.
2. If one release brought it, check the UI deploy over Tailscale SSH on `laneway`:

   ```sh
   journalctl -t laneway-ui-deploy --since "1 hour ago"
   ```

   Redeploy the previous image if the new one keeps failing.
3. If the stack trace points into laneway-api calls, check the API's [UnexpectedError](unexpected-error.md) and [uptime check failing](uptime-check-failing.md) alerts first.
4. Fix the bug in laneway-ui and ship it. The alert clears 5 minutes after the last error.

## When to escalate

[Escalate to an incident](../breach.md) when the errors come from requests that look crafted, or when an exception message holds data that shouldn't reach the server log, such as a token or an email address.
