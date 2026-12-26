# Data protection records

The controller's records under the Kenya Data Protection Act 2019 and its 2021 regulations. The Office of the Data Protection Commissioner (ODPC) can ask to see them, and this page is what the controller shows. It is not legal advice.

The data controller is Samwel Omwenga, a sole proprietor who runs Laneway. Every question, rights request, and complaint goes to privacy@samwelomwenga.com. Laneway has no data protection officer. The [privacy policy](https://laneway-app.samwelomwenga.com/privacy) is the public data protection policy that reg 23 asks for. [The retention schedule](retention.md) is the working copy of its periods.

A PR that changes a store, a processor, a telemetry field, or a legal basis updates this page in the same diff. So does any change that crosses a registration threshold below.

## Registration

Laneway does not register with the ODPC. It is exempt under reg 13(2) of the Data Protection (Registration of Data Controllers and Data Processors) Regulations 2021, which needs both of these:

- annual turnover or revenue below KES 5 million
- fewer than 10 employees

The exemption also ends if Laneway processes data for any Third Schedule purpose, such as direct marketing as its main business, health care, or financial services (reg 13(4)). A kanban app is none of them.

If Laneway crosses either threshold or takes on a Third Schedule purpose, it registers, and the PR that notices updates this section. Being exempt from registration leaves every other duty in the Act in place (reg 13(3)).

## DPIA screening

Section 31 of the Act asks for a data protection impact assessment before processing that is likely to be high risk. Reg 49(1) of the General Regulations lists what counts. Screened 2026-12-23:

| Reg 49(1) trigger | Applies? |
|---|---|
| (a) Automated decisions with legal or similar effect | No. Laneway makes no decisions about users. |
| (b) Large-scale reuse of data for a new purpose | No. Laneway uses the data only to run the service. |
| (c) Biometric or genetic data | No. |
| (d) A change that raises the risk | No. This screening is the baseline. |
| (e) Sensitive data, or data about children or vulnerable groups | No. Laneway doesn't ask for sensitive data. Users must be 18 or older. Sign-up asks them to confirm it and stores when they did in `AgeConfirmedAt`, with no birth date. |
| (f) Combining datasets from different sources for different purposes | No. |
| (g) Large-scale processing | No. Laneway is pre-launch. |
| (h) Large-scale monitoring of a public area | No. |
| (i) Innovative technology or organisational solutions | No. A web app on common tools. |
| (j) Processing that stops someone using a right | No. |

So no DPIA is needed. Users can type anything into a card, sensitive facts included, but Laneway doesn't process that text as sensitive data.

The age gate keeps children out. The ODPC's guidance note on children's data, section 9.5, asks for a DPIA on age checks that let children in with a parent's consent. Laneway's check exists to keep them out, so 9.5 doesn't apply. Taking on users under 18 reopens this screening, and allowing them triggers (e).

## Transfer record

Every processor below sits outside Kenya, so each is a transfer under Part VI of the Act. This is the record reg 41(2) asks for, one row per processor and data set.

Every transfer rests on s.48(c), necessity. Oracle, the Cloudflare tunnel, Supabase, and Brevo rest on s.48(c)(i), the contract with the user, because the service can't run without them. Cloudflare R2 and Grafana Labs rest on s.48(c)(vi), legitimate interest, with the balancing tests below. The vendors' standard contractual clauses back each one up as evidence that safeguards exist. They don't bind any vendor to Kenyan law.

| Processor and data set | Started | Legal entity | Region | Basis | Data | Agreement, version, accepted | Subprocessors |
|---|---|---|---|---|---|---|---|
| Oracle: the VM, its block volume, and OCI backups | 2026-11-13, continuous. Backups nightly at 23:00 UTC and before each migration | The Oracle entity named in the tenancy's Cloud Services Agreement | `eu-frankfurt-1`, Germany. Oracle may reach it from anywhere for support (DPA s.6.2) | s.48(c)(i) | Everything in Postgres, terms acceptance rows and age confirmations included, the VM journal, and `age`-encrypted dumps | Data Processing Agreement for Oracle Services, version 2025-08-14, part of the Cloud Services Agreement (s.5.2(b)). Accepted at tenancy sign-up, on or before 2026-11-13 | My Oracle Support article LEGAL14, ["IaaS/PaaS (Oracle Cloud Infrastructure (OCI) Services)"](https://support.oracle.com/support/?anchorId=&kmContentId=10035005&page=sptemplate&sptemplate=km-article). Needs a sign-in. This page copies none of its contents |
| Cloudflare: the tunnel and edge | 2026-11-13, continuous | Cloudflare, Inc. | Global edge | s.48(c)(i) | All traffic to Laneway's hostnames. TLS ends at the edge, so Cloudflare sees requests, the client IP, and edge analytics | Customer DPA version 6.4, in force from 2026-04-03, part of the self-serve terms. Accepted with those terms | [cloudflare.com/gdpr/subprocessors](https://www.cloudflare.com/gdpr/subprocessors/) |
| Cloudflare: R2 bucket `laneway-backups` | 2026-11-13, nightly and before each migration | Cloudflare, Inc. | Location hint `WEUR`, Western Europe, best effort. No jurisdiction | s.48(c)(vi) | `age`-encrypted Postgres dumps. Cloudflare holds no key | As the row above | As the row above |
| Supabase: Storage | 2026-10-05, continuous | Supabase Pte. Ltd., Singapore | AWS `eu-central-1`, Frankfurt | s.48(c)(i) | Files users attach to cards, and the erasure ledger: user ids, event kinds, and dates, no names or emails | Data Processing Addendum, part of the terms. The page shows no version date. Checked 2026-12-22. Accepting the terms signs its SCCs (s.12.2). Accepted on or before 2026-10-05 | [supabase.com subprocessor list](https://supabase.com/legal/customer-resources/subprocessor-list) |
| Brevo: transactional email | 2026-10-24, continuous | Brevo SAS, Paris | OVH France, Google Cloud Belgium, and US subprocessors | s.48(c)(i) | Recipient address, each email's body with its links, delivery logs, and anonymous click counts | Terms of Service version 2025-10-01, DPA as Appendix 3. Accepted with the terms, on or before 2026-10-24 | Annex 2 of the DPA in the [terms](https://www.brevo.com/legal/termsofuse/) |
| Grafana Labs: logs, traces, metrics, and Faro error reports | 2026-10-27, continuous | Grafana Labs, Inc., New York | `prod-eu-west-2`, AWS Germany. US access possible (DPA s.10.b) | s.48(c)(vi) | Log lines with user id and the full client IP, traces, laneway-ui's error reports | Data Processing Agreement ver. 2026.11.09, signed and emailed to Grafana 2026-12-23 | [grafana.com/legal](https://grafana.com/legal) |

Grafana got telemetry from 2026-10-27, before its DPA was signed. Laneway had no real users then, only test data.

Telegram and the operator's mailbox get alert messages, but the standing rule below keeps personal data out of them. Neither is a processor of user data, so neither has a row. Brevo is its own controller for the click statistics it keeps, under its own privacy notice. An effort that adds a processor, such as a new email vendor, adds its row in its own PR.

Google is its own controller for Google sign-in, not a processor, so it has no row. It signs the person in under its own terms and privacy policy, and only if they choose it. Laneway gets their name, email, photo URL, and the id Google gives their Google account (`sub`). Google profile photos load straight from Google, so Google sees the IP of whoever views one.

## Balancing tests

Four kinds of processing rest on legitimate interest, under s.30(1)(b)(vi) for the processing and s.48(c)(vi) for the transfers.

### Faro error reports

- Purpose: find and fix errors users hit in laneway-ui, so the service keeps working and stays secure.
- Necessity: without reports, the controller learns of a broken screen only when someone writes in. Each report holds a random session id that dies with the tab, the route pattern, the error name and message, app stack frames, and for an API failure the API's trace id and status. No user id, IP, or user agent reaches Grafana. laneway-ui's report route rebuilds each batch from an allowlist before it forwards it.
- The user's side: a message is free text, and the trace id ties a report to API logs that hold the user id and IP. Grafana keeps reports up to 30 days. Users can object by email, and Laneway has no in-app switch.
- Result: the interest holds, because the payload is thin and short-lived. If objections stop being rare, a switch in Profile is the fix.

### The full client IP in logs for 14 days

- Purpose: spot and block abuse, such as sign-in bursts and scraping, and investigate incidents.
- Necessity: cutting the address to /24 or /64 merges strangers behind one prefix, and an address can't be blocked at the proxy without the whole of it. 14 days is Grafana's free tier retention.
- The user's side: an IP can locate a person roughly and links their requests. Logs are readable only by named people with MFA, the app's token can only write, and lines age out. No alert message carries the address.
- Result: the interest holds for 14 days. The move to Grafana Pro raises it to 30, the longest a session lives, and this test covers that.

### The Grafana transfer

- Purpose: keep logs and alerts off the box they watch, so an outage or intrusion on the VM can't hide its own trail.
- Necessity: a self-hosted stack such as SigNoz needs at least 4 GB of RAM, which the VM can't spare beside Postgres and the app, per [ADR 0012](../adr/0012-grafana-cloud-for-telemetry-without-sentry.md). Of the free hosted options, only Grafana Cloud takes logs, traces, and metrics in the EU. A stack on the VM would also stop alerting when the VM goes down.
- The user's side: Grafana is in the US and can reach the EU stack from there. The stack sits in Germany, the data is what the two tests above describe, and the DPA is signed. The DPA has no delete-or-return clause, listed under accepted gaps.
- Result: the interest holds.

### The R2 backup transfer

- Purpose: keep one backup copy outside the Oracle tenancy, so losing the account or the region doesn't lose every backup. The monthly restore test reads from it.
- Necessity: the VM, its volume, and the OCI bucket all sit in one Always Free tenancy. R2 is the only copy elsewhere.
- The user's side: a dump holds everything in Postgres. Every dump is `age`-encrypted before it leaves the VM, and the private key never sits on the VM or at Cloudflare. Lifecycle rules delete old dumps, and the location hint keeps them in Western Europe on a best-effort basis.
- Result: the interest holds. Cloudflare holds only ciphertext.

## Standing rules

- No alert title, summary, label, or annotation reaches a message with an IP, user id, `sub`, email, or name. The `Laneway` message template in `terraform/alerting/routing.tf` prints no label but the rule name, so "One clientIp burst" can carry a `clientIp` label and its messages still hold no IP. [The logging inventory](logging-inventory.md#alerting) and [the alerting runbook](../runbooks/alerting.md#changing-a-rule) hold the rule too.
- Adding web vitals, Faro user meta, tracing, session replay, or a persistent session id to Faro is a new data protection decision. The Faro balancing test gets redone before it ships. Any Faro change in laneway-ui comes back to this page.

## Rights requests

The controller handles every rights request by hand from privacy@samwelomwenga.com. Nothing in the product handles them.

The API now has the export, `POST /api/v1/data-export`, and Pending deletion, with its purge. The screens that call them, the Profile button, Leave Laneway, and `/delete-account`, ship with the UI PR of the data protection build. Until then, the controller answers access, portability, and erasure requests by hand.

Identity:

- A request counts only if it comes from the account's email address.
- From any other address, the controller sends a one-line confirmation to the account email and waits for the reply. No ID documents.
- Someone who lost the account's mailbox gets a written refusal with the reason and their right to complain to the ODPC.

Deadlines run in calendar days from the day the email arrives. Time spent waiting on the identity check counts against them. Every request is free.

| Right | Deadline | What the controller does |
|---|---|---|
| Access | 7 days | Points the user at the export in Profile |
| Correction | 14 days | Points the user at profile settings and email change |
| Erasure | 14 days | Points the user at Leave Laneway or `/delete-account` |
| Objection | 14 days | Weighs it, see below |
| Restriction | 14 days | Stops the disputed processing by hand, tells the user in writing, and records it. Laneway has no restricted account state |
| Portability | 30 days | The user downloads their export and confirms the recipient from the account email. The controller emails the zip from the privacy address. A refusal goes out in writing within 7 days |

An access, correction, or erasure request closes when the user acts, or after 14 days. If the user says they can't use the self-serve route, the controller does it for them.

An objection can cover Faro reports, the client IP in logs, or R2 backups. None of them can be switched off for one person. An upheld objection deletes that user's log lines and reports wherever the controller can find them, and offers account deletion as the complete remedy. A refusal gives written reasons and names the ODPC.

Each request gets one row in the private log: received date, sender, account, right, due date, identity check, outcome, closed date, and a link to the mail thread. Open requests carry the `privacy/open` mailbox label, and the controller reads the log weekly.

## Accepted gaps

- Cloudflare, Brevo, and Grafana promise breach notice "without undue delay", with no hours. Their self-serve terms can't change. Oracle gives 24 hours and Supabase 48. The Act's 48-hour duty in s.43(3) binds each of them by statute anyway.
- Grafana's DPA has no general clause to delete or return data when the agreement ends, which reg 24(2)(e) asks for. Its data ages out within 30 days regardless.
- No operator path puts someone else's account into Pending deletion. A confirmed report of a minor, or an erasure request from someone who can't use the app, gets handled by hand. A by-hand deletion writes no erasure ledger event, so restoring a backup taken before it would undo it. If such requests stop being rare, the fix is a console command that calls the same service as Leave Laneway.

## Where the private logs live

The rights request log and the breach log are two tabs of one private Google Sheet. The sheet is in the Google account behind the privacy inbox, and its address stays out of every repo. The controller deletes rows one at a time as they expire, on the periods in [the retention schedule](retention.md#the-controllers-own-records). [The breach runbook](../runbooks/breach.md) says what a breach row holds.

## Review

The yearly audit in [the retention schedule](retention.md#yearly-audit) covers this page. It also runs when a new store or processor arrives.
