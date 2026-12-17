# Brevo

Laneway sends email through Brevo's transactional API. Brevo calls back to `POST /api/v1/webhooks/brevo` when an address hard bounces, complains of spam, gets blocked, or unsubscribes. This page covers the dev account, the webhook token, and the Production setup.

The API refuses to start without `BREVO__APIKEY`, `BREVO__SENDEREMAIL`, and `BREVO__WEBHOOKSIGNINGKEY`. Run it through `doppler run --`. Tests don't need any of them, because `BrevoStub` stands in for Brevo.

## The dev account

Local runs send real mail through one shared dev Brevo account. It's separate from Production's, so a local bounce never lands on Production's blocklist.

- Sender: `no-reply@dev.laneway.samwelomwenga.com`, display name `Laneway (dev)`. Brevo has authenticated the `dev.laneway` subdomain, and its DNS records live in Cloudflare.
- IP blocking is off, since every developer sends from a different IP.
- The API key is named `laneway-api-dev`.
- No webhook is registered. Brevo can't reach `localhost`.
- The free plan sends 300 emails a day, shared by everyone on the account. `GET https://api.brevo.com/v3/account` shows what's left.

Doppler's `laneway-api` project, config `dev`, holds the three `BREVO__` variables. Mail goes to real inboxes, so sign up with your own address. Plus-addresses such as `you+signup1@gmail.com` give you as many test users as you need.

To try the webhook locally, use [`BrevoWebhook.http`](../../BrevoWebhook.http). It posts one Brevo-shaped event per handled type. Brevo can't reach `localhost`, so these requests stand in for it.

1. Mint a token from the dev key, as in [mint a token](#mint-a-token), and paste it into `@webhookToken`.
2. Send yourself a message, such as a change-password notice.
3. Read its `message-id` and address in psql, and paste them into `@messageId` and `@email`:

   ```sql
   SELECT "ProviderMessageId", "Address" FROM "Deliveries" WHERE "Status" = 'Sent' ORDER BY "CreatedAt" DESC LIMIT 1;
   ```

4. Send a request. It answers 204, and the API logs `AddressSuppressed`. Later mail to that address drops.

## The webhook token

Brevo doesn't sign webhook calls. It sends a static `Authorization` header, so the header holds a JWT signed with `BREVO__WEBHOOKSIGNINGKEY`. That key is never the access-token key, so neither kind of token passes as the other. The token's audience is `brevo-webhook`, only HS256 passes, and it lasts a year. ADR 0004 records this as its 13.2.1 exception.

### Mint a token

```sh
doppler run --config <dev or prd> -- dotnet run --no-launch-profile -- mint-brevo-webhook-token
```

The command prints the token and exits without starting the API. Run it from the repo root.

### Rotate the token

Mint a new one before the old one's year runs out:

1. Mint a token with the command above.
2. In Brevo's transactional webhook settings, edit Laneway's webhook.
3. Replace the bearer with the new token and save.

The old token keeps working until it expires, so nothing drops during the swap. Don't wait for the expiry. Brevo doesn't retry a 401, so every event between the expiry and the swap is lost.

A run of `WebhookRejected` warnings in the logs means the token in Brevo is wrong or expired. `reason: expired` means it's time to rotate.

### If a token leaks

Change the key. Every token minted from the old key stops working at once.

1. Make a new key with `openssl rand -base64 32`. The API needs at least 32 bytes.
2. Set it as `BREVO__WEBHOOKSIGNINGKEY` in the Doppler config, and restart the API.
3. Mint a token and paste it into Brevo, as in [rotate the token](#rotate-the-token).

A leaked token can only suppress addresses Laneway has already emailed, because an event must carry the `message-id` of a delivery to that address.

## Production

Only a real deployment needs these steps. In the existing Brevo account:

1. Authenticate `laneway.samwelomwenga.com` as the Production sending subdomain. Add `no-reply@` on it with the display name `Laneway`.
2. Add the records Brevo lists in Cloudflare's DNS with the proxy off. A proxied record hides its value. Check each record answers with the value Brevo lists:

   ```sh
   dig +short TXT laneway.samwelomwenga.com
   dig +short TXT _dmarc.laneway.samwelomwenga.com
   dig +short CNAME brevo1._domainkey.laneway.samwelomwenga.com
   dig +short CNAME brevo2._domainkey.laneway.samwelomwenga.com
   ```

   If Brevo lists a DKIM record as TXT instead of CNAME, query that name with `TXT`.
3. Keep IP blocking on, and allow the host's outbound IP. For the VM, that's its reserved IP, from `terraform -chdir=terraform/vm output -raw public_ip`. A replace keeps it.
4. Create an API key named `laneway-api-prd`. In the Doppler dashboard, project `laneway-api`, config `prd`, store it as `BREVO__APIKEY`, with `BREVO__SENDEREMAIL` beside it. Never put either in `ci`, which syncs every secret to GitHub.
5. Add a fresh `BREVO__WEBHOOKSIGNINGKEY` to `laneway-api` `prd` with `openssl rand -base64 32`. Never copy dev's.
6. Once the first deploy answers, add a transactional webhook pointing at `https://laneway-api.samwelomwenga.com/api/v1/webhooks/brevo`. Tick hard bounce, spam, blocked, and unsubscribed. Nothing else. Set its bearer to a token minted from the `prd` config.
7. `appsettings.Production.json` sets `WebApp:BaseUrl` to `https://laneway-app.samwelomwenga.com`, the hostname browsers use for both the UI and the API, and leaves `Cors:AllowedOrigins` empty. Email links point there. Don't set `WEBAPP__BASEURL` in Doppler, since it overrides this. If the UI and the API ever split hostnames, change `WebApp:BaseUrl` and add the UI origin to `Cors:AllowedOrigins`, as ADR 0016 describes.
8. Check the plan's sending limit. 300 a day won't cover Production for long.
9. Keep the Data Protection key ring in Postgres, where `MessageSetup` puts it. The unsubscribe link in an invite email is the address, protected with those keys. Keys kept anywhere a container recreate wipes would turn every unsubscribe link already sent into a 400 `invalidToken`.

An event the webhook doesn't handle logs `WebhookEventIgnored`. If those show up, someone ticked an extra box in step 6.
