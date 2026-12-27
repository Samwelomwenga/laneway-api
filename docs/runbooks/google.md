# Google sign-in

Laneway signs users in with Google through one OAuth client per environment. This page covers setting up a project, who owns it, and changing the secret. All of it is by hand, since none of it is in Terraform.

The API refuses to start without `GOOGLE__CLIENTID` and `GOOGLE__CLIENTSECRET`. Run it through `doppler run --`. Tests need neither, because `GoogleStub` stands in for Google. The API doesn't call Google at startup, so a Google outage never stops a boot.

## The two projects

| | `laneway-dev` | `laneway-prd` |
|---|---|---|
| Used by | local runs | Production |
| Publishing status | Testing | In production |
| App name | `Laneway (dev)` | `Laneway` |
| Redirect URI | `http://localhost:3000/api/v1/auth/google/callback` | `https://laneway-app.samwelomwenga.com/api/v1/auth/google/callback` |
| Doppler config, project `laneway-api` | `dev` | `prd` |

Google's policy asks for a project per tier and bars localhost URIs on a production client. Neither client accepts the other's sign-ins, because the API checks the token's audience.

The API builds the redirect URI from `WebApp:BaseUrl`. If that moves, add the new URI to the client before the deploy. A UI on another local port needs its own URI on the dev client.

## Who owns them

The operator's own Google account and `privacy@samwelomwenga.com` are both Owner on both projects, so Google's notices reach both. One of those notices is the 30-day warning before Google deletes a client nobody used for six months. `privacy@` is a Google Account with 2-step verification. A second person gets Editor on `laneway-dev`. They get `laneway-prd` only if they run Production.

## Set up a project

1. In the [Google Cloud console](https://console.cloud.google.com), create the project and add both Owners.
2. Under Google Auth Platform, set the audience to External.
3. Under Branding, set the app name from the table. Use `privacy@samwelomwenga.com` as the support email and the developer contact, and `samwelomwenga.com` as the authorized domain. For `laneway-prd`, set the homepage to `https://laneway-app.samwelomwenga.com`, with `/privacy` and `/terms` on it. Upload no logo, because a logo triggers Google's verification.
4. Create one client of type Web application with the redirect URI from the table. Add no JavaScript origins.
5. Google shows the secret once. Put it straight into Doppler with the client id, as `GOOGLE__CLIENTID` and `GOOGLE__CLIENTSECRET`. Never put either in `ci`, which syncs every secret to GitHub.
6. For `laneway-prd`, publish the app to In production. Leave `laneway-dev` in Testing. The `openid email profile` scopes need no test user list.

## Change the secret

Change it only when it leaks, or when someone who could read it leaves. Both secrets work during the swap, so nobody gets signed out or turned away.

1. On the client's page, add a second secret.
2. Set it as `GOOGLE__CLIENTSECRET` in Doppler, and restart or redeploy the API.
3. Sign in with Google once.
4. Disable the old secret, sign in once more, then delete it.

## When sign-in fails

The user sees `/sign-in?googleError=failed`. A failed Google confirmation, link, or undo puts the same `googleError` on the screen that asked. The `GoogleFlowFailed` log line has the reason, and [the logging inventory](../security/logging-inventory.md#events) explains each one. Two of them point at this setup:

- `clientRefused`: the client id or secret in Doppler is wrong, disabled, or deleted. Everyone who tries Google fails until it's fixed.
- `invalidAudience`: the ID token was issued to another client.

A wrong redirect URI never reaches the API. Google shows its own `redirect_uri_mismatch` page instead.
