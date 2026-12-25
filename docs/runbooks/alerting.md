# Alerting

Grafana alerts the operator in two tiers. Page goes to Grafana IRM and Telegram. IRM pushes to the mobile app, then emails after 15 minutes without an ack. Notify goes to email and Telegram. No SMS and no phone calls. The rota is the operator alone.

`terraform/alerting` holds the contact points, their message template, the notification policy tree, the IRM escalation, and the rules. The repo is the source of truth. Provenance stays on, so the Grafana UI locks what Terraform made, and a change made there is drift. Each rule links its playbook in [alerts/](alerts/) from its `runbook_url`.

A merge to `main` that touches `terraform/alerting` plans it in CI. The apply waits for the operator to approve the `alerting` environment. [The Terraform runbook](terraform.md) covers the state, the secrets, and the tokens every root shares. The three IRM notification rules are the one part Terraform doesn't manage. The operator sets them by hand.

## Rules

| Rule | Source | Fires when | Tier |
|---|---|---|---|
| [Sign-in failure ratio](alerts/sign-in-failure-ratio.md) | `laneway.auth.sign_in.attempts` | over 50% `wrong_password` or `unknown_account` in 15 min, with at least 20 attempts | notify |
| [Refresh token reused](alerts/refresh-token-reused.md) | `laneway.auth.refresh{result=reused}` | any in 5 min | page |
| [Delivery failed at Error](alerts/delivery-failed.md) | LogQL | any in 5 min | page |
| [WebhookRejected run](alerts/webhook-rejected-run.md) | LogQL | 5 or more in 15 min | notify |
| [One clientIp burst](alerts/client-ip-burst.md) | LogQL, `Laneway.*` Warnings by `clientIp` | 30 or more from one address in 10 min | notify |
| [UnexpectedError](alerts/unexpected-error.md) | LogQL | any in 5 min | page |
| [Unknown value or field](alerts/unknown-value-or-field.md) | LogQL on `errorCodes` | any in 15 min | notify |
| [Id scan](alerts/id-scan.md) | `laneway.authorization.denials.unknown_target` | 20 or more in 10 min | notify |
| [Admin granted](alerts/admin-granted.md) | LogQL, `MemberAdded` or `MemberRoleChanged` with `role` Admin | any in 5 min | notify |
| [Made public](alerts/made-public.md) | LogQL, `VisibilityChanged` to Public | any in 5 min | notify |
| [Logging stopped](alerts/logging-stopped.md) | No Data on `dotnet.process.cpu.count` | no data for 10 min | page |
| [Backup failed](alerts/backup-failed.md) | LogQL, `laneway-backup` `result=failed` or `error=list-failed` | any in 5 min | notify |
| [Uptime check failing](alerts/uptime-check-failing.md) | Synthetic Monitoring `probe_all_success` on `/health/ready` | under 50% of runs pass in 10 min | page |
| [UI uptime check failing](alerts/ui-uptime-check-failing.md) | Synthetic Monitoring `probe_all_success` on the UI's `/api/health` | under 50% of runs pass in 15 min | page |
| [UI server error](alerts/ui-server-error.md) | LogQL, `Laneway.Ui.Server` `RequestFailed` or `ProxyFailed` | any in 5 min | page |
| [UI telemetry stopped](alerts/ui-telemetry-stopped.md) | No Data on `nodejs.eventloop.utilization` | no data for 10 min | notify |
| [UI browser errors](alerts/ui-browser-errors.md) | LogQL, Faro `kind=exception` by `session_id`, skipping `source: api` | 3 or more sessions in 15 min | notify |
| [UI error reports dropped](alerts/ui-error-reports-dropped.md) | `laneway_ui_faro_dropped{reason=global_limit}` | any in 15 min | notify |
| [No backup in 26 hours](alerts/no-backup-in-26-hours.md) | LogQL `absent_over_time`, `laneway-backup` `result=ok` | none in 26 hours, checked hourly | notify |
| [Backup older than its period](alerts/backup-older-than-its-period.md) | LogQL `last_over_time` on `laneway-backup` `oldest_hours`, by store and prefix | a dump 2 days past its prefix's period, checked hourly | notify |
| [Log usage](alerts/log-usage.md) | LogQL `bytes_over_time`, whole stack | over 1.33 GB in a day | notify |
| [Purge overdue](alerts/purge-overdue.md) | LogQL, `Laneway.Api.AccountPurger` `PurgeOverdue` | any in 2 hours, checked hourly | notify |

Every rule filters on `deployment_environment_name="production"`, except log usage. The cap covers the whole stack, staging included, so that rule counts every stream. Uptime check failing filters on its check's `job`, `laneway-api-ready`, and UI uptime check failing on `laneway-ui-health`, because Synthetic Monitoring metrics carry no environment label. Every threshold is a starting guess.

Every message uses the `Laneway` template in `routing.tf`. It prints each alert's title, summary, value of query `A`, and playbook link. It takes the title from `alertname` and prints no other label, except that a `DatasourceError` message names the failed rule from `rulename`. Keep each rule's main query on ref id `A`, or its message loses the value.

A rule whose query fails sends Grafana's `DatasourceError` alert, which routes to notify whatever the rule's tier. The notification policy groups by rule for 5 minutes, so a storm of 500s sends one page.

Log usage uses the fallback rule, not the Cost Management usage alert. The Terraform provider has no resource for Cost Management alerts, so the built-in one would live only in the UI. The rule counts line bytes, so it reads lower than the billed figure.

Logging stopped stays paused while `production_hosted` is false. Nothing runs in production before hosting exists, so the rule would page all day.

The three backup rules stay paused on the same flag. Backups that run on the VM before the flip may not reach Loki, so no backup in 26 hours could fire on its first hourly check. All three read the `laneway-backup` journal tag that Alloy ships from the VM. [The backup runbook](backup.md#logs) lists its `error=` values.

The uptime check probes `https://laneway-api.samwelomwenga.com/health/ready` from London and North Virginia every 120 seconds, about 43,200 runs a month. A run passes on a 200 with the body `Healthy` within 5 seconds, over TLS and IPv4. Its own alerting stays off, `alert_sensitivity = "none"`, so uptime check failing is the only rule that reads it. The rule pages when under half the last 10 minutes' runs passed. One broken probe region keeps the ratio near half, and a quick rollback passes again inside the window, so neither pages. The check stays disabled and the rule paused while `production_hosted` is false. The provider reaches Synthetic Monitoring at `sm_url`, which defaults to `https://synthetic-monitoring-api-eu-west-2.grafana.net`. That host comes from the plugin's `apiHost` setting, not from the stack's region. The provider's own region table maps this stack to `eu-west`, which answers `403 tenant is disabled`. If `apiHost` ever changes, set `TF_VAR_SM_URL` in Doppler to match.

The UI check, `laneway-ui-health`, probes `https://laneway-app.samwelomwenga.com/api/health` from the same two probes every 300 seconds, about 17,280 runs a month. Both checks together make about 60,480 of the free tier's 100,000. A run passes on a 200 with the body `ok` within 5 seconds, over TLS and IPv4. That route never calls the API, so an API outage doesn't fail it. UI uptime check failing pages when under half the last 15 minutes' runs passed, about 6 runs. A 10-minute window would hold only 4. The check stays disabled and the rule paused while `ui_production_hosted` is false. That flag defaults to `false` and is separate from `production_hosted`, so the hand-started demo UI on `laneway-app` never pages. The UI's go-live flips it.

The other four UI rules read laneway-ui's own telemetry under `service_name="laneway-ui"`. Its OTLP logs carry `scope_name` and `event_name`, like the API's. Faro exceptions land in Loki with the stream label `kind="exception"`, and their logfmt line holds `session_id` and `context_source`. UI telemetry stopped watches `nodejs_eventloop_utilization_ratio`, one series that runtime-node exports every 60 seconds. On 2026-12-16 a laptop run with the `prd` keys sent each signal, and every rule's query matched it. The UI's whole metric set was 123 series.

## Before the first apply

### The service account

1. In the stack, open Administration, then Users and access, then Service accounts. Add one named `terraform-alerting` with the Viewer role. The provider reads IRM's plugin settings through Viewer's `plugins.app:access`.
2. Under its permissions, add `fixed:alerting.provisioning:writer`, `fixed:folders:creator`, and the IRM app's Editor role. The alerting role alone can't create the rules' folder or the IRM integration. Once you pick the IRM role, write its exact name here.
3. Add a token that expires in 90 days at most. Copy it.

### IRM

1. Sign in to IRM once as the operator, so it knows the user.
2. Install the Grafana IRM mobile app, sign in, and connect it from the operator's IRM profile.
3. On the operator's IRM profile, delete the default notification rules and add three in this order: notify by mobile app, wait 15 minutes, notify by email. Terraform used to own these, but the provider manages personal rules only with an IRM API token. Keeping them by hand drops that token.

### Telegram

The CI bot can post these too. Make a separate chat for alerts, add the bot, and read the chat id from `https://api.telegram.org/bot<token>/getUpdates` after one message.

### Doppler

Make a Doppler project `laneway-alerting` with one config, `prd`. Keep it apart from `laneway-api`, so the app never holds a token that can change alerting. Add these in the dashboard, not the shell:

```sh
TF_TOKEN_APP_TERRAFORM_IO=<HCP owners team token>
TF_VAR_GRAFANA_AUTH=<service account token>
TF_VAR_OPERATOR_USERNAME=<the operator's Grafana username>
TF_VAR_OPERATOR_EMAIL=<the operator's email>
TF_VAR_TELEGRAM_BOT_TOKEN=<bot token>
TF_VAR_TELEGRAM_CHAT_ID=<chat id>
TF_VAR_SM_ACCESS_TOKEN=<Synthetic Monitoring token, see below>
```

Doppler stores names in uppercase only. Terraform matches variable names exactly, so `scripts/terraform-plan.sh` lowercases each `TF_VAR_` name before it plans. A bare `terraform plan` under `doppler run` doesn't see them.

[The Terraform runbook](terraform.md) says how to make the HCP token, the service token, and the two GitHub environments.

### Synthetic Monitoring

The uptime check on `/health/ready` runs in Grafana Synthetic Monitoring. Terraform needs the plugin set up and a token for it.

1. In the stack, open Testing & synthetics, then Synthetics. Click Get started to set up the plugin. It creates the stack's Synthetic Monitoring tenant.
2. Open its Config page and generate an access token. Grafana shows it once.
3. In the Doppler dashboard, project `laneway-alerting`, config `prd`, add it as `TF_VAR_SM_ACCESS_TOKEN`.

The token doesn't expire. If it leaks, generate a new one on the same page and replace the Doppler value.

### Data source ids

The rules query `grafanacloud-logs` and `grafanacloud-prom`, the uids Grafana Cloud gives its default data sources. A uid isn't the display name. Explore and the playbooks show the names, `grafanacloud-lanewayapi-logs` and `grafanacloud-lanewayapi-prom`. Open Connections, then Data sources, and check each one's uid in its URL. If they differ, set `TF_VAR_LOGS_DATASOURCE_UID` and `TF_VAR_METRICS_DATASOURCE_UID` in Doppler.

Both uids are the defaults. The operator checked the prom one on 2026-10-29 and the logs one on 2026-10-30, so Doppler needs neither override.

### Check the labels the rules use

Every rule but logging stopped treats no data as OK. A wrong label name makes a rule return nothing and never fire. So check the labels against real data first. Run the arrival check in [the Grafana runbook](grafana.md#check-the-data-arrives), then in Explore:

1. In `grafanacloud-lanewayapi-logs`, run `{service_name="laneway-api", deployment_environment_name="production"} | event_name="RequestCompleted" | scope_name="Laneway.Request"`. Lines must come back. If none do, open one line's details and read the field names Loki gave the event name and the category, then fix `rules.tf` to match.
2. Run the same with `| severity_text="Warning"` after a slow or refused request, and check a `clientIp` field shows.
3. In `grafanacloud-lanewayapi-prom`, run `dotnet_process_cpu_count{deployment_environment_name="production", job="laneway-api"}` and `laneway_auth_csrf_rejections_total{deployment_environment_name="production"}`. Both must return a series. If the label is missing, Grafana didn't promote `deployment.environment.name`, and it sits on `target_info` only.
4. Force each field the newer rules filter on, then find it in Explore:
   - Send `POST /api/v1/workspaces` with a body that has an extra field, such as `{"name": "Test", "bogus": 1}`. Its `RequestCompleted` line must show `errorCodes` as `["unknownField"]`, quotes included. If Loki stores it another way, fix the `errorCodes` regex in `rules.tf`.
   - Make a member of a test board admin. The `MemberRoleChanged` line must show `role` `Admin`.
   - Make the test board public. The `VisibilityChanged` line must show `visibility` `Public`.
   - Request a board by a random id. `laneway_authorization_denials_unknown_target_total{deployment_environment_name="production"}` must return a series within a minute.
5. Paste each rule's `expr` from `rules.tf` into Explore. Each must parse.

On 2026-10-29 every step passed. All twelve rule queries ran in Explore without an error. The unknown value or field, id scan, admin granted, and made public queries each returned a value after their event was forced, so `errorCodes` keeps its quotes in Loki and the regex matches.

## Apply

1. If you want, plan locally first, as [the Terraform runbook](terraform.md#run-terraform-locally) shows.
2. Merge the PR. `Terraform alerting` starts on `main`.
3. Read the change list in the `Plan` job's summary. It shows each address and its action, and nothing else.
4. In the run, click Review deployments, tick `alerting`, and approve. `Apply` plans again, checks the list didn't move, and applies.

## Check a test alert arrives

1. In Alerting, open Contact points. On `Laneway page`, click Test. The phone gets a push, and Telegram gets a message. Leave the IRM alert group unacknowledged for 15 minutes, and the email arrives. Then acknowledge it.
2. On `Laneway notify`, click Test. Email and Telegram each get a message.
3. Check that no email or Telegram message shows a label, such as `instance=Grafana`. Each starts with `Firing: TestAlert`.
4. Write the date each one passed here.

Both passed on 2026-11-02, after the first apply through CI.

## Once production is hosted

The `production_hosted` default in `terraform/alerting/variables.tf` is `true`. The value stays out of Doppler. The flip turned on five things: logging stopped, backup failed, no backup in 26 hours, the uptime check, and uptime check failing. Nothing in `terraform/vm` or the app reads the flag.

Before the flip, the operator checked production by hand. Each check passed on the date beside it:

- The request log's `clientIp` is the caller's address, not cloudflared's. 2026-11-15.
- Responses carry `Strict-Transport-Security`. 2026-11-15.
- A Brevo webhook event reaches `/api/v1/webhooks/brevo`. 2026-11-15, a hard bounce from a sign-up to an address that does not exist.
- The first nightly backup lands in OCI and R2. 2026-11-15.
- The first restore from R2 succeeds on the laptop, with its time and dump age in [the restore log](backup.md#restore-log). 2026-11-15.
- Alloy ships its six sources and nothing else. 2026-11-15, with a marked test line for each `laneway-host` match.
- A forced Postgres error reaches Loki with no `STATEMENT:` line. 2026-11-15.
- One ad hoc run of the uptime check passes from both probes. 2026-11-15.

If production goes down on purpose for more than 10 minutes, set the default back to `false` first. Otherwise logging stopped and uptime check failing page, and no backup in 26 hours notifies the next day.

`ui_production_hosted` is a second flag, for laneway-ui. Its default is `false`, and it turns on the UI uptime check and every rule whose title starts with UI. The UI's go-live flips it. Before the flip, check these by hand and write the date beside each:

- `laneway-ui-1` stderr lines reach Loki as `{service_name="laneway-ui-boot"}`.
- One ad hoc run of the `laneway-ui-health` check passes from both probes.

## Changing a rule

Edit `terraform/alerting/rules.tf`, its playbook, its row in the Rules table above, and its row in the Alerting section of [the logging inventory](../security/logging-inventory.md#alerting) in the same diff. No title, summary, or annotation may hold an IP, user id, `sub`, email, or name. A per-person label, like `clientIp`, goes on a notify rule only, where the message template hides it. Every rule names a `playbook`, and `AlertPlaybookTests` fails when the file is missing, lacks the five headings, or the inventory row's title, tier, or playbook disagrees with `rules.tf`. Merge the PR, read the change list, and approve the gate.
