# Browsers call the API directly with HttpOnly cookies

Amended 2026-12-16, 2026-12-25, and 2026-12-27.

laneway-ui is a Next app on the same VM as the API. Both answer on `laneway-app.samwelomwenga.com`. On that hostname, the Cloudflare Tunnel sends `^/api/v[0-9]+/` to the API and everything else to Next. The browser calls `/api/v1/*` on that same origin for every read and write, auth included. No server-side Next code calls the API, so there is no relay. When a call gets a 401, the browser refreshes by itself and retries. JavaScript never sees a token. An XSS bug in the UI can act as the user while the page is open, but it can't carry a token away.

## The cookies

The cookies carry over from ADR 0015.

- `__Host-Http-lnw_access` holds the access token. Its `Max-Age` is 60 seconds shorter than the token's 15 minutes. A browser then sends no cookie rather than a dead token, gets a 401, and refreshes.
- `__Host-Http-lnw_refresh` holds the refresh token.
- Both are `Secure`, `HttpOnly`, `SameSite=Lax`, `Path=/`, with no `Domain`. Lax, not Strict, because Strict drops them when a user follows a link from another site to a board. Lax still withholds them on cross-site POSTs, so every GET must stay free of side effects. [Google sign-in](#google-sign-in) has the only two exceptions.

0015's two relay rules go. Values no longer need to be URL-safe, and attributes no longer need to fit an allowlist, because nothing copies the cookies between responses.

## Reading and checking

- The bearer scheme reads the access cookie when the request has no `Authorization` header. A header wins over the cookie, so Scalar, tests, and non-browser clients keep using bearer tokens.
- The UI code sends `X-Laneway-Csrf: 1`, and the browser adds `Origin` and `Sec-Fetch-Site` on its own. `CsrfCheck` accepts an `Origin` that matches the request's own origin before it looks at `Cors:AllowedOrigins`. Every production browser call is same-origin, so production `Cors:AllowedOrigins` is empty.
- cloudflared is the only proxy in `ForwardedHeaders:KnownProxies`, and `ForwardLimit` stays 1. Cloudflare appends the visitor's address to `X-Forwarded-For`, so the rate limiter counts each visitor on their own.

## Refresh errors

`POST /auth/refresh` with no refresh cookie answers 401 `missingRefreshCookie`. A cookie the API rejects, because it is unknown, expired, or reused, answers 401 `notAuthenticated`. The browser words its sign-in notice from the code. This leaks nothing, since the browser already knows whether it sent the cookie. The bearer challenge and every other 401 keep `notAuthenticated`.

## Google sign-in

The API runs Google's authorization code flow with PKCE. Two GET routes break the rule that every GET is free of side effects, and they are the only two.

- `GET /auth/google/start` sets the flow cookie and redirects to Google. A forged start can't finish without the user, because it asks Google with `prompt=select_account`, and it never attaches Google to whoever is signed in.
- `GET /auth/google/callback` checks the flow, acts on the outcome, and redirects into the UI.

Google's return is a cross-site top-level navigation, so a header check can't protect the callback. The flow cookie does. It is `__Host-Http-lnw_google_flow`, encrypted, `HttpOnly`, `SameSite=Lax`, and lives 10 minutes. It holds the state, the nonce, and the PKCE verifier. For a flow that starts from a POST, it also says who asked, and an undo adds the undo link's token. A failed undo gives that token back to the page in the redirect's fragment, which the browser never sends to a server. The callback refuses a state that doesn't match, deletes the cookie on every outcome, and checks the ID token's nonce. Strict would break the flow, since a browser withholds Strict cookies on that navigation. A start that links Google, confirms the user, or undoes an email change is a CSRF-checked POST, never a GET.

A Google identity with no user gets the sign-up ticket, `__Host-Http-lnw_google_sign_up`. It is encrypted, `HttpOnly`, and lives 30 minutes, and it holds what Google said about the person. `GET /auth/google/sign-up` reads it for the form, and a CSRF-checked `POST /auth/google/sign-up` spends it. Nothing reaches the database before that POST.

The flow is hand-rolled on `ConfigurationManager` and `JsonWebTokenHandler`. `AddGoogle` and `AddGoogleOpenIdConnect` sign into an ASP.NET cookie scheme Laneway doesn't have, and hide the outcomes inside an event. The issuer and `RS256` are constants in the code, never read from Google's metadata.

## Considered options

- The Next relay from ADR 0015. Next server functions called the API over the Compose network and copied its `Set-Cookie` back to the browser. It needed the URL-safe and attribute rules above, Next's address in `KnownProxies`, and a forwarded visitor address. The browser can reach the API on the same origin, so the relay added a hop and nothing more.
- Return the access token in the body and keep it in browser memory. Any XSS could read it and send it elsewhere.
- Auth.js. It adds a second session in its own cookie on top of the API's.
- Better Auth. It fits only if it owns users, which would replace `Features/Auth/` and the ADR 0004 work.
- Sign in with Google in popup mode. The UI would post Google's ID token to the API, so `CsrfCheck` and the GET rule would stay as they are. We chose the flow run by the API instead.
- A Google callback that only stores the checked identity, then a UI page that POSTs to finish. Sessions would come only from CSRF-checked POSTs, but the callback would still change state and the extra hop would buy no protection that state, PKCE, and nonce don't already give. ASP.NET Core, Auth.js, Better Auth, Devise, django-allauth, Socialite, and Ory Kratos all sign the user in at the callback.

## Consequences

- Browsers call the API only through `laneway-app`. The `laneway-api` hostname stays for Brevo's webhook, Scalar, and health checks. CORS is empty, so the browser's preflight blocks a call to it from a `laneway-app` page. `CsrfCheck` also rejects that Origin on the auth routes.
- If the UI and the API ever move to separate hostnames, `__Host-` breaks, since it forbids `Domain`. That move renames both cookies to `__Http-lnw_*`, adds a parent `Domain`, and puts the UI origin back in CORS. There is no relay allowlist to widen.
- A session belongs to a user, not to one of their accounts. Switching accounts never touches these cookies.
