# Data breach

What the controller does when someone without permission may have accessed or taken personal data. Section 43 of the Kenya Data Protection Act 2019 and regs 37 and 38 of the Data Protection (General) Regulations 2021 set the rules. [The controller's records](../security/data-protection.md) name the controller and the processors.

Every alert runbook's "Escalate to an incident" line points here. Most incidents turn out to be no data breach. This page decides which ones are, and what happens next.

## Who decides

The controller alone decides whether a data breach happened, and the controller alone notifies. Anyone on the rota escalates to the controller, but nobody else gets authority to notify. If the controller is offline for a weekend, the clock keeps running, and the notice gives the delay's reasons under s.43(2).

## The clock

- The 72 hours to the ODPC start when the controller is reasonably sure that someone without permission accessed personal data. The first alert does not start them.
- Triage takes at most 24 hours from the first suspicion. A case still unsure after 24 hours counts as confirmed, and the 72 hours start then.
- For a processor's data breach, the clock starts when its notice arrives.
- The breach log records both times: when the controller first suspected it, and when the controller confirmed it.
- A notice sent after 72 hours says why it is late (s.43(2)). The ODPC form asks this directly.

## Report or not

Report to the ODPC in these cases:

- Every reg 37(1)(b) case: an account identifier, such as an email or username, together with a password hash, token hash, session cookie, or other data that gives access to an account. Reg 37(2) makes these notifiable whatever the risk looks like.
- Every case with a plausible real risk of harm to the people whose data it is.

When in doubt, report.

Two cases are logged but not reported. Each still gets a breach log row with the reason:

- `age`-encrypted backups exposed while the controller knows the private key is safe. The key never sits on the VM or at Cloudflare. [The backup runbook](backup.md) says where it lives.
- Data nobody outside could read. An example is a board made public by mistake that the logs show nobody opened.

## Telling users

When the ODPC hears, the affected users hear too. That is usually within the same 72 hours.

- One plain email per user, from the template below.
- Send it through Brevo transactional, from the VM. Brevo's IP blocking refuses the laptop.
- Brevo authenticates only `laneway.samwelomwenga.com`, so the sender is `BREVO__SENDEREMAIL`. The display name is "Laneway privacy". Replies go to privacy@samwelomwenga.com.
- The plan's daily sending limit caps one day's batch. Over the limit, send in phases, which s.43(7) allows, or raise the plan first.
- Password hashes and token hashes are not the encryption that s.43(6) means. Exposed hashes still mean telling users.
- Keep a copy of the email with the breach log row.

To send one email, Tailscale SSH to the VM and run:

```sh
key=$(sudo docker exec laneway-api-1 printenv BREVO__APIKEY)
sender=$(sudo docker exec laneway-api-1 printenv BREVO__SENDEREMAIL)
curl --fail --silent --show-error https://api.brevo.com/v3/smtp/email \
  --header "api-key: $key" --header 'content-type: application/json' \
  --data "$(jq --null-input --arg sender "$sender" --arg to '<email>' --rawfile text breach-email.txt \
    '{sender: {name: "Laneway privacy", email: $sender}, replyTo: {email: "privacy@samwelomwenga.com"},
      to: [{email: $to}], subject: "A security problem affected your Laneway account", textContent: $text}')"
```

`breach-email.txt` holds the filled-in template. Delete it from the VM once the batch is sent.

## When access data is exposed

When a data breach exposes passwords, password hashes, refresh tokens, or session cookies, every affected user who has a password must set a new one, and every session they have ends. Laneway has no "must reset" flag, so the controller does both in Postgres:

- Ending a session in the `Sessions` table ends access at once. Every request checks its session row, so a 15-minute access token stops working too.
- Setting `PasswordHash` to `AA==` makes every password fail. ASP.NET Core's password hasher reads it as a malformed hash and returns a failed match. The user then signs in only through "Forgot password". A reset ends every session again and clears any sign-in block. "Forgot password" sends nothing to an unverified user. That user signs up again with the same email, which replaces the hash.
- A null `PasswordHash` means the user has no password. The update skips those rows, because `AA==` would make Laneway treat them as having one.

Tailscale SSH to the VM and open psql:

```sh
sudo docker exec --interactive --tty laneway-postgres-1 psql --username=postgres --dbname=laneway
```

Then run, with the affected user ids:

```sql
BEGIN;
CREATE TEMP TABLE affected AS SELECT "Id" FROM "Users" WHERE "Id" IN ('<id>', '<id>');
UPDATE "Sessions" SET "EndedAt" = now(), "EndReason" = 'PasswordReset'
  WHERE "EndedAt" IS NULL AND "UserId" IN (SELECT "Id" FROM affected);
UPDATE "Users" SET "PasswordHash" = 'AA==', "UpdatedAt" = now()
  WHERE "PasswordHash" IS NOT NULL AND "Id" IN (SELECT "Id" FROM affected);
COMMIT;
```

When the whole `Users` table was exposed, make the first line `CREATE TEMP TABLE affected AS SELECT "Id" FROM "Users";`.

No end reason exists for an operator's reset, so the sessions record `PasswordReset`, the closest one.

The reset form refuses common and breached passwords, but it doesn't refuse the user's old one. The user email asks for a new password.

If the data breach also exposed secrets, rotate them as well. [The signing keys runbook](signing-keys.md) covers access token keys, [the Brevo runbook](brevo.md) covers its key and webhook token, and [the backup runbook](backup.md) covers database passwords.

## The ODPC notice

The ODPC takes notices through its web form at https://www.odpc.go.ke/report-a-data-breach/. The Act and the regulations set no other form. Draft the answers here first, in the form's order, then paste them in. The third column shows which reg 38(1) item each answer covers.

At the top, pick "I am notifying a personal data breach to the ODPC as a data controller".

| Form field | Answer | Reg 38(1) |
|---|---|---|
| Organization name | Laneway | |
| Contact number, mobile number, other contact details | The controller's phone number | Contact |
| Email address | privacy@samwelomwenga.com | Contact |
| Contact person name, role | The controller's name. Role: data controller, sole proprietor | Contact |
| Description of data breach | What happened, when and how the controller became aware, and the potential harm to the people affected. The form has no harm field, so the harm goes here | Date and circumstances of awareness. Potential harm |
| Categories of persons affected | Laneway users. Say whether any were people invited to a board who never signed up | Who is affected |
| Categories that apply | Usually "Contact Information" and "Identity Information" | Data affected |
| Additional details of the personal information | Each exposed field, such as email, name, username, password hash, card text | Data affected |
| Short-term measures | What was done to stop it and contain it, with times. Include forced password resets | Chronology. Actions to reduce harm |
| Medium-term measures | Fixes planned or under way | Actions to fix the cause |
| Long-term measures | Changes to this runbook, the code, or the processors | Actions to fix the cause |
| Action to prevent it happening again | The fix to the root cause | Actions to fix the cause |
| Date the breach occurred | Best estimate | Chronology |
| Reported after 72 hours of discovery? | Yes or No. If Yes, put the reasons for the delay in the box below, as s.43(2) asks. The form labels that box "If NO, please specify why", which is the form's own mistake | |
| Date the breach was discovered | The confirmation date from the breach log | Date of awareness |
| Primary cause | Malicious or Criminal Attack, System Fault, Human Error, or Other | How it happened |
| Description of how it occurred | The cause in plain words | How it happened |
| Number of data subjects, band and exact count | Best estimate from the database | Number affected |
| Other information for the ODPC | Anything not covered above, such as a processor's notice | |
| Other entities affected | The processor, if the data breach was at a processor | |
| Other authorities told | Police, if a crime was reported. Otherwise none | |
| Communicated with data subjects? | Yes, and attach the sent email. If No, the reason, which reg 38(2) requires | What users were told |
| Steps users should take | Copy from the user email | What users were told |
| Supporting documents | Processor notices or incident reports, up to 3 files | |
| Copy of report to other regulator | The police report, if there is one | |
| Request for confidentiality, and the reasons | Tick it if the notice names a security weakness that isn't fixed yet, and name that weakness as the reason | |
| Declaration, and review | Tick both | |

Save a copy of the submitted answers with the breach log row. If facts arrive later, send them as a follow-up notice, which s.43(7) allows.

## The user email

Fill in every `<...>`. Keep it plain, with no marketing and no links except the forgot password page. It covers each s.43(5) point: what happened, what Laneway did, what the user should do, who did it if known, and who to contact.

```text
Hello <first name>,

On <date>, <what happened, in one or two sentences>. It affected your Laneway account.

What was exposed: <the fields, such as your email address, your name, and a scrambled copy of your password>.

Who did it: <the person or group, if known. Otherwise: We don't know who did it.>

What we did: <the fix>. We have signed you out on every device and turned off your old password.

What you should do:
- Set a new password at https://laneway-app.samwelomwenga.com/forgot-password. Don't reuse your old one.
- If you used your old Laneway password anywhere else, change it there too.
- Be wary of emails that ask for your password or mention this problem. We will never ask for your password.

We have reported this to the Office of the Data Protection Commissioner.

Questions? Reply to this email or write to privacy@samwelomwenga.com.

Laneway
```

Drop the password lines when no access data was exposed.

## The breach log

The breach log is the breaches tab of the private sheet. [Where the private logs live](../security/data-protection.md#where-the-private-logs-live) says more. Every data breach gets one row, reported or not, as s.43(8) requires.

Each row holds:

- when the controller first suspected it
- when the controller confirmed it
- what personal data was exposed
- how many people
- the cause
- the decision to report or not, and why
- what was sent to the ODPC and to users, and when, with copies
- the fixes
- the date the controller closed the row

Rows go 5 years after the controller closes them, per [the retention schedule](../security/retention.md#the-controllers-own-records).

## Processors

A processor's notice starts the clock. Each one writes to the email on its account and posts on its status page.

| Processor | Promised notice | Status page |
|---|---|---|
| Oracle | Within 24 hours of a confirmed breach | https://ocistatus.oraclecloud.com |
| Supabase | Within 48 hours where feasible | https://status.supabase.com |
| Cloudflare | Without undue delay, no hours | https://www.cloudflarestatus.com |
| Brevo | Without undue delay, no hours | https://status.brevo.com |
| Grafana Labs | Without undue delay, no hours | https://status.grafana.com |

The last three are an accepted gap in [the controller's records](../security/data-protection.md#accepted-gaps). Section 43(3) still binds them to 48 hours by statute.

Doppler, GitHub, and Tailscale hold no user data, but a breach at any of them can expose secrets that reach it. Treat their notice as a suspicion and triage it.

## Review

The yearly audit in [the retention schedule](../security/retention.md#yearly-audit) reviews this page, the ODPC form's fields, and each processor's notice channel. There is no drill.
