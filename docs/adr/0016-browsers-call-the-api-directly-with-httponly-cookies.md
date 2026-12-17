# Browsers call the API directly with HttpOnly cookies

Amended 2026-12-16.

laneway-ui is a Next app on the same VM as the API. Both answer on `laneway-app.samwelomwenga.com`. On that hostname, the Cloudflare Tunnel sends `^/api/v[0-9]+/` to the API and everything else to Next. The browser calls `/api/v1/*` on that same origin for every read and write, auth included. No server-side Next code calls the API, so there is no relay. When a call gets a 401, the browser refreshes by itself and retries. JavaScript never sees a token. An XSS bug in the UI can act as the user while the page is open, but it can't carry a token away.

## The cookies

The cookies carry over from ADR 0015.

- `__Host-Http-lnw_access` holds the access token. Its `Max-Age` is 60 seconds shorter than the token's 15 minutes. A browser then sends no cookie rather than a dead token, gets a 401, and refreshes.
- `__Host-Http-lnw_refresh` holds the refresh token.
- Both are `Secure`, `HttpOnly`, `SameSite=Lax`, `Path=/`, with no `Domain`. Lax, not Strict, because Strict drops them when a user follows a link from another site to a board. Lax still withholds them on cross-site POSTs, so every GET must stay free of side effects.

0015's two relay rules go. Values no longer need to be URL-safe, and attributes no longer need to fit an allowlist, because nothing copies the cookies between responses.

## Reading and checking

- The bearer scheme reads the access cookie when the request has no `Authorization` header. A header wins over the cookie, so Scalar, tests, and non-browser clients keep using bearer tokens.
- The UI code sends `X-Laneway-Csrf: 1`, and the browser adds `Origin` and `Sec-Fetch-Site` on its own. `CsrfCheck` accepts an `Origin` that matches the request's own origin before it looks at `Cors:AllowedOrigins`. Every production browser call is same-origin, so production `Cors:AllowedOrigins` is empty.
- cloudflared is the only proxy in `ForwardedHeaders:KnownProxies`, and `ForwardLimit` stays 1. Cloudflare appends the visitor's address to `X-Forwarded-For`, so the rate limiter counts each visitor on their own.

## Refresh errors

`POST /auth/refresh` with no refresh cookie answers 401 `missingRefreshCookie`. A cookie the API rejects, because it is unknown, expired, or reused, answers 401 `notAuthenticated`. The browser words its sign-in notice from the code. This leaks nothing, since the browser already knows whether it sent the cookie. The bearer challenge and every other 401 keep `notAuthenticated`.

## Considered options

- The Next relay from ADR 0015. Next server functions called the API over the Compose network and copied its `Set-Cookie` back to the browser. It needed the URL-safe and attribute rules above, Next's address in `KnownProxies`, and a forwarded visitor address. The browser can reach the API on the same origin, so the relay added a hop and nothing more.
- Return the access token in the body and keep it in browser memory. Any XSS could read it and send it elsewhere.
- Auth.js. It adds a second session in its own cookie on top of the API's.
- Better Auth. It fits only if it owns users, which would replace `Features/Auth/` and the ADR 0004 work.

## Consequences

- Browsers call the API only through `laneway-app`. The `laneway-api` hostname stays for Brevo's webhook, Scalar, and health checks. CORS is empty, so the browser's preflight blocks a call to it from a `laneway-app` page. `CsrfCheck` also rejects that Origin on the auth routes.
- If the UI and the API ever move to separate hostnames, `__Host-` breaks, since it forbids `Domain`. That move renames both cookies to `__Http-lnw_*`, adds a parent `Domain`, and puts the UI origin back in CORS. There is no relay allowlist to widen.
- A session belongs to a user, not to one of their accounts. Switching accounts never touches these cookies.
