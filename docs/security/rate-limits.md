# Rate limits

Every request except a CORS preflight falls under at least one written limit. This meets ASVS 2.1.3 and 2.3.2. `Features/Auth/RateLimits.cs` holds the numbers. Change this file in the same diff as any of them.

| Policy | Applies to | Counts by | Limit |
|---|---|---|---|
| `sign-in` | `POST /api/v1/auth/sign-in` | IP | 10 per minute |
| `sign-up` | `POST /api/v1/auth/sign-up`, `POST /api/v1/auth/google/sign-up` | IP | 10 per hour |
| `refresh` | `POST /api/v1/auth/refresh` | IP | 60 per minute |
| `username-check` | `GET /api/v1/auth/username-available` | IP | 30 per minute |
| `email-request` | `POST /api/v1/auth/resend-verification`, `POST /api/v1/auth/forgot-password`, `POST /api/v1/auth/delete-request` | IP | 10 per hour |
| `password-check` | `change-password`, `add-password`, `change-email`, `delete-user`, `POST /api/v1/auth/google/link`, `POST /api/v1/auth/google/unlink`, `POST /api/v1/data-export` | `sub` | 5 per minute |
| `add-member` | `POST /api/v1/workspaces/{id}/members`, `POST /api/v1/boards/{id}/members` | `sub` | 20 per minute |
| `webhook` | `POST /api/v1/webhooks/brevo` | IP | 600 per minute |
| `google-flow` | `GET /api/v1/auth/google/start`, `GET /api/v1/auth/google/callback` | IP | 20 per minute |
| `signed-in` | every request with a valid token | `sub` | 300 per minute |
| `anonymous` | every other request with no valid token | IP | 60 per minute |

Each policy is a sliding window with 6 segments. The limiter runs after authentication, so a valid token decides between `signed-in` and `anonymous`. A request with a missing or bad token counts as `anonymous`, unless it goes to sign-in, sign-up with a password or Google, refresh, the username checker, resend verification, forgot password, the delete request, the Google start or callback, or the Brevo webhook. Those eleven count only under their own policy. Email verification, password reset, confirm email change, undo email change, the delete request's preview and confirm, the invite unsubscribe, reading the Google sign-up ticket, and starting an undo with Google have no policy of their own, so they count as `anonymous`. Each takes a 256-bit token or a Data Protection payload, so guessing is hopeless. Starting a Google confirmation has no policy of its own either, so it counts as `signed-in`. It takes no secret, and its callback counts under `google-flow`. `password-check` and `add-member` count on top of `signed-in`. The two member routes share one `add-member` bucket.

Both sign-ups share one `sign-up` bucket, so a second way in doesn't double the limit.

The Google start and callback share one `google-flow` bucket. One sign-in takes a request to each, so the policy allows 10 a minute, the same as `sign-in`. They have their own policy so that Google sign-ins don't use up the password tries of everyone behind one IP. No failed Google flow counts toward a sign-in block. There is no secret to guess, and a block would let anyone lock a user out.

The webhook's bearer is a webhook token, not an access token, so the webhook never counts under `signed-in`. Brevo retries a 429 at 10 minutes, 1 hour, 2 hours, and 8 hours. A 429 delays an event without losing it.

The limiter checks every policy a request falls under before it takes a permit from any of them. A refused request spends nothing, so a 429 from `password-check` leaves the caller's `signed-in` count alone.

`email-request` covers the anonymous routes that can mail a stranger. Resend verification, forgot password, and the delete request share one bucket. The per-address cap sits behind it: no user gets more than 5 of these emails in 24 hours, whatever IP asks. `VerifyEmail`, `ResetPassword`, `ConfirmDeletion`, and `DeletionScheduled` count together toward those 5. `DeletionScheduled` counts because a pending user who asks again gets it resent. Leave Laneway sends it too, so leaving uses one of the 5 for that day. Leave Laneway itself never checks the cap. Change email sits behind `password-check`, but its confirm email goes to an address the account doesn't own yet, so the cap covers it too. It counts `ConfirmEmailChange` emails by the new address, whichever account asked, and a 6th in 24 hours sends nothing. A capped request answers exactly as it would have, and logs `MessageSkipped` with `addressCapped`.

The data export sits behind `password-check` and has three limits of its own, checked in this order after the password or the Google confirmation. A user with an export still running gets 409 `exportRunning`. Each user starts at most 5 exports in a rolling 24 hours, counted from export record start times. The 6th gets 429 `tooManyExports`, with a `Retry-After` that ends when the oldest of those starts turns 24 hours old. That code tells it apart from the `password-check` 429. At most 3 exports run at once across the server. The 4th gets 503 `exportsBusy` with `Retry-After: 30`. A dropped download still used one of the 5. The 24-hour count lives in Postgres, so it survives a restart. `GET /api/v1/data-export` reads the same count without spending it. It returns `startsLeft`, `nextStartAt` when none are left, and `lastCompletedAt`, so the app can show the limit before anyone types a password or goes to Google. The running check and the server cap live in process memory, like the counters above.

Adding a member by an email with no verified user sends an invite email. Each user sends at most 50 invite emails in 24 hours across every place, counted from `InviteSent` deliveries by inviter. The 51st answers 429 `tooManyRequests` and creates no invite. A repeat invite inside 24 hours sends no email, so it doesn't count and isn't refused. Listing and revoking a place's invites send nothing and count under `signed-in` only.

Outside Development, plain HTTP counts before it gets its `httpsRequired` 400.

The health endpoints answer plain HTTP, so the deploy script can poll the container on loopback. They count under `anonymous` like any other anonymous request.

## CORS preflights

The CORS middleware answers a preflight before the limiter runs, so preflights never count. A preflight carries no token, so the only way to count one is by IP. A browser sends one for most API calls, once per URL and method every 2 hours. Every user behind one office NAT would share a bucket, and once it ran out the browser would block the app for the whole office. A preflight touches no database and reaches no controller.

## Client IP

The IP is the socket address, or the forwarded one when the caller is a proxy in `ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks`. IPv6 counts by its /64 prefix. A request with no IP shares one bucket with every other request that has none.

Counters live in process memory. With more than one instance, each counts on its own.

## A rejected request

A client over a limit gets 429 with the `tooManyRequests` error code and a `Retry-After` of one segment, in seconds: 10 for a 1-minute window, 600 for the hour. That's the shortest possible wait, not the full one. A sliding window can stay full for up to the whole window, so a client that waits exactly `Retry-After` can get another 429. The message says "Wait at least the Retry-After delay" for that reason. The 429 carries the CORS headers, so a browser app can read it. Each rejection logs `RateLimited` and adds to `laneway.auth.rate_limit.rejections`, as the [logging inventory](logging-inventory.md) says.

The Google start and callback are full page loads, so JSON would show raw in the browser. Whichever policy refuses them, they answer with a redirect to `/sign-in?googleError=tooManyRequests` instead of a 429, with no `Retry-After`. A refused callback of a Google confirmation, of a link from settings, or of an undo with Google goes back to the screen that asked, with the same `googleError`. For an undo, the fragment carries the link's token, so the user can try again. A refused callback also deletes the flow cookie and any old sign-up ticket. Both still log `RateLimited` and add to the counter.

No setting turns the limits off. Tests run with the production numbers.
