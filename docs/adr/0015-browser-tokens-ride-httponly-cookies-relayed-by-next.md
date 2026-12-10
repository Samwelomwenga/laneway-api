# Browser tokens ride HttpOnly cookies relayed by Next

Superseded by ADR 0016.

laneway-ui is a Next app on the same VM and hostname as the API. The Cloudflare Tunnel sends `^/api/v[0-9]+/` to the API and everything else to Next. JavaScript in the browser never sees a token. The API sets the access token and the refresh token as `HttpOnly` cookies itself, and Next never reads or changes their values. When a Next server function calls the API, Next copies the API's `Set-Cookie` onto its own response with `cookies().set`. An XSS bug in the UI can then act as the user while the page is open, but it can't carry a token away.

## The cookies

- `__Host-Http-lnw_access` holds the access token. Its `Max-Age` is 60 seconds shorter than the token's 15 minutes, so the cookie goes missing before the token expires. Next's proxy refreshes when the cookie is missing, and it can never forward a live cookie holding a dead token.
- `__Host-Http-lnw_refresh` holds the refresh token, as before.
- Both are `Secure`, `HttpOnly`, `SameSite=Lax`, `Path=/`, with no `Domain`. Lax, not Strict, because Strict drops them when a user follows a link from another site to a board. Lax still withholds them on cross-site POSTs, so every GET must stay free of side effects.
- Values stay URL-safe, which base64url gives today. Next's `cookies().set` encodes anything else and would corrupt the value.
- Attributes stay within `Secure`, `HttpOnly`, `SameSite`, `Path`, `Max-Age`, `Expires`, `Domain`, `Priority` and `Partitioned`. Next's relay copies only those, and only for names starting `__Host-Http-lnw_`.

## Reading and checking

- The bearer scheme reads the access cookie when the request has no `Authorization` header. A header wins over the cookie, so Scalar, tests, and non-browser clients keep using bearer tokens.
- `SignedInDto` returns only `AccessTokenExpiresAt` and `SessionExpiresAt`.
- `CsrfCheck` runs on every POST, PUT, and DELETE that carries either auth cookie and no `Authorization` header, plus the anonymous endpoints that had it already. Next's server client always sends `X-Laneway-Csrf: 1` and never forwards the browser's `Origin` or `Sec-Fetch-Site`. Next's own server-function Origin check guards the browser-to-Next hop.
- Next calls the API over the Compose network, not through the tunnel. It sends `X-Forwarded-For` from the visitor's `CF-Connecting-IP` and `X-Forwarded-Proto: https`. The API lists Next's static Compose address in `ForwardedHeaders:KnownProxies` next to cloudflared's. Without that, every visitor shares Next's rate-limit bucket.
- Browser calls are same-origin, so production `Cors:AllowedOrigins` is empty and `WebApp:BaseUrl` is the shared hostname.

## Considered options

- Return the access token in the body and keep it in browser memory. Any XSS could read it and send it elsewhere. Server Components and Next's proxy couldn't see the user, so every page would load user data in the browser.
- Auth.js. It adds a second session in its own cookie and can't write a rotated refresh cookie back from a Server Component.
- Better Auth. It fits only if it owns users, which would replace `Features/Auth/` and the ADR 0004 work.

## Consequences

- Moving the UI off the VM, with the API on its own subdomain, breaks `__Host-`, which forbids `Domain`. That move renames both cookies to `__Http-lnw_*`, adds a parent `Domain`, widens Next's relay allowlist to the new prefix, and puts the UI origin back in CORS. It's a small code change on both sides, not config.
- A session belongs to a user, not to one of their accounts. Switching accounts never touches these cookies.
