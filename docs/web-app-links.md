# Web app links

Every link Laneway puts in an email points at a page in the web app. This file lists those pages, so the web app knows which routes to build and what each one calls.

`WebApp:BaseUrl` (`WEBAPP__BASEURL`) is the origin every link starts with. `AppRoutes` in `Features/Message/` holds the paths.

| Route | Fragment | The page calls | Sent in |
|---|---|---|---|
| `/verify-email` | `token` | `POST /api/v1/auth/verify-email {token}` | `VerifyEmail` |
| `/forgot-password` | none | `POST /api/v1/auth/forgot-password {email}` | `PasswordChanged`, `GoogleLinked`, `GoogleUnlinked` |
| `/reset-password` | `token` | `POST /api/v1/auth/reset-password {token, newPassword}` | `ResetPassword` |
| `/confirm-email-change` | `token` | `POST /api/v1/auth/confirm-email-change {token}` | `ConfirmEmailChange` |
| `/undo-email-change` | `token`, and `proof=google` for a user who had no recent password | `POST /api/v1/auth/undo-email-change {token, recentPassword, newPassword}`, or `POST /api/v1/auth/google/undo-email-change {token}` with `proof=google` | `EmailChanged` |
| `/sign-in` | none | `POST /api/v1/auth/sign-in {email, password}` | `DeletionScheduled` |
| `/delete-account/confirm` | `token` | `POST /api/v1/auth/delete-request/preview {token}`, then `POST /api/v1/auth/delete-request/confirm {token}` | `ConfirmDeletion` |
| `/sign-up` | `email` | `POST /api/v1/auth/sign-up` | `InviteSent` |
| `/unsubscribe-invites` | `token` | `POST /api/v1/invites/unsubscribe {token}` | `InviteSent` |

## Rules for pages with a token

- The token goes in the fragment, as `/verify-email#token=…`. A fragment never reaches a server, so the token stays out of access logs and proxies.
- The page reads the token, then clears the fragment with `history.replaceState` before doing anything else.
- The page calls the API only after the user clicks a button. Mail scanners open links to check them, and a call on page load would spend the token.
- The page sets `Referrer-Policy: same-origin`. That sends no Referer to other origins, and the token rides in the fragment, which never enters one. `same-origin` keeps a real `Origin` on the page's writes, which `CsrfCheck` reads.
- The verify call answers like sign-in. It sets the access and refresh cookies, so the page signs the user in. If the browser already had a session, that one ends, even when it belongs to another user. A 400 `invalidToken` means the link was used, replaced by a newer one, or more than 24 hours old, and the browser's session stays.
- The reset call answers 204 and signs nobody in, so the page sends the user to sign in with the new password. It works the same for a user who had no password. A 400 `invalidToken` means the link was used, replaced by a newer one, voided by an email change or an undo, or more than 1 hour old. Any other 400 is the password policy refusing `newPassword`. The link still works, so the page lets the user pick another.
- The confirm call answers 204 and signs nobody in. Sessions that were signed in stay signed in, so the page tells the user to use the new address next time. A 400 `invalidToken` means the link was used, replaced by a newer request, cancelled by a password reset or an undo, or more than 24 hours old. A 409 `duplicate` means another user proved that address after the request, and nothing changed.
- The unsubscribe call answers 204, signs nobody in, and needs no sign-in. From then on Laneway sends no invite email to that address. Every other email still goes out. A repeat click answers 204 too. A 400 `invalidToken` means the link was altered or the API's Data Protection keys changed since it went out. The link doesn't expire.
- The delete confirm page calls preview when the user clicks to open the request, not on load. Preview answers 200 with `email`, `deletionDate`, `soleMemberWorkspaces`, `soleAdminWorkspaces`, and `soleAdminBoards`, and leaves the link usable. Each place is `{id, name}`. The confirm call answers 204, signs nobody in, ends every session, and starts Pending deletion. A 409 `lastAdmin` names the places that block it, and the link still works, so the user can hand off and come back within the hour. A 400 `invalidToken` means the link was used, replaced by a newer one, more than 1 hour old, voided by undoing an email change, or the user is already pending deletion.
- With `proof=google` in the fragment, the undo page works as [Undoing an email change with Google](#undoing-an-email-change-with-google) says. Without it, the page asks for a password the user had on Laneway in the last week and a new one. The call answers 204, signs nobody in, and ends every session, so the page sends the user to sign in at the old address with the new password. It also removes a Google link made since the change. A 400 `wrongPassword` on `recentPassword` means that password isn't recent. The 5th wrong one burns the link. A 400 `noPassword` on `recentPassword` means the user has no password, and it uses up no try. A 400 on `newPassword` is the password policy, and the link still works. A 400 `invalidToken` means the link was used, burned by wrong passwords, voided by undoing an earlier change, more than 7 days old, or needs Google. A 409 `duplicate` means another user proved the old address since, and nothing changed.

## The forgot password page

The page takes an email and always gets a 202, whether or not a user has that address. It shows the same "check your email" message every time.

## The sign-up page from an invite

An invite links to `/sign-up#email=…`, with the invited address in the fragment. The page fills the email field from it and clears the fragment with `history.replaceState`. The person can still edit the field. Only the invited address joins the place, once its verification link is used.

## The sign-in link in `DeletionScheduled`

Asking to be deleted sends `DeletionScheduled` with the deletion date and a plain link to `/sign-in`. It carries no token, so the user signs in with their password or with Google. Sign-in works as usual during the 14 days. The session it starts gets `403 pendingDeletion`, with `data.deletionDate`, on every signed-in route but `GET /api/v1/profile`, `POST /api/v1/auth/cancel-deletion`, `GET` and `POST /api/v1/data-export`, `POST /api/v1/auth/google/confirm`, sign-out, and sign-out everywhere. The profile carries `deletionDate` too, so the app shows "Your account will be deleted on <date>" from it. `POST /api/v1/auth/cancel-deletion` takes no body, answers 204, and clears the date. A password reset signs nobody in, so after one the user signs in here the same way.

## Signing in with Google

The sign-in page links to `/api/v1/auth/google/start?returnTo=…` as a plain link, not a `fetch`. `returnTo` is the path to open afterwards, up to 1,024 bytes. A longer one becomes `/`. The browser goes to Google and back, and the API ends the trip with a redirect:

- Signed in: `returnTo`, with the session cookies set. If the browser already had a session, that one ends, even when it belongs to another user.
- Not a user yet: `/sign-up/google`. See [the Google sign-up page](#the-google-sign-up-page).
- Anything else: `/sign-in?googleError=…`, and the browser keeps the session it had.

| `googleError` | What happened |
|---|---|
| `cancelled` | The user turned back at Google |
| `emailNotVerified` | The user hasn't used their verification link yet. Offer the resend |
| `emailInUse` | A user already has this email, and Google doesn't prove the person owns it. Tell them to sign in with their password |
| `tooManyRequests` | A rate limit refused the start or the callback |
| `failed` | Anything else. The log has the reason |

The URL never carries an email address.

## Confirming with Google

A user with no password confirms with Google before adding a password, and before a change or a data export that would ask for one. The page calls `POST /api/v1/auth/google/confirm {returnTo}` and sends the browser to the `url` in the answer. The redirect loses anything typed, so confirm first and show the form after.

`returnTo` names a screen:

| `returnTo` | Where the browser comes back |
|---|---|
| `Profile` | `/settings/profile` |
| `Email` | `/settings/email` |
| `Password` | `/settings/password` |
| `Leave` | `/settings/leave` |
| `PendingDeletion` | `/`, where the app shows the pending deletion screen |
| `AcceptTerms` | `/`, where the app shows the accept screen |

The browser comes back with one of these:

| Query | What happened |
|---|---|
| `googleConfirmed=1` | Confirmed. The browser has a new session, and the confirmation covers one change or export within 5 minutes |
| `googleError=wrongAccount` | The user picked a Google identity other than the one linked to them |
| `googleError=cancelled` | The user turned back at Google |
| `googleError=tooManyRequests` | A rate limit refused the callback |
| `googleError=failed` | Anything else. The log has the reason |

- After `googleConfirmed=1`, send `POST /api/v1/auth/change-email {newEmail}`, `POST /api/v1/auth/delete-user {}`, or `POST /api/v1/data-export {}` with no `password`. To add a password, send `POST /api/v1/auth/add-password {newPassword}`.
- A 400 `requiresGoogleConfirmation` from any of the four means there is no confirmation, or it is used or over 5 minutes old. Offer "Confirm with Google" again.
- Any other refusal, such as a 409 for a taken email or a 400 for a weak new password, keeps the confirmation. The user can fix the problem and send it again within the 5 minutes.
- After any `googleError`, the browser keeps the session it had.
- When the flow cookie is missing or over 10 minutes old, the API can't tell which screen asked. The browser goes to `/sign-in?googleError=failed`.
- `/` sends the user on to a workspace, so read the query before that redirect drops it.
- A 409 `hasPassword` means the user has a password, so ask for that instead. From `add-password`, send them to change password. A 503 `googleUnavailable` means Google didn't answer. The user can try again.

## Linking and unlinking Google in settings

A user with a password links Google from the "Password and Google" pane at `/settings/password`. The page calls `POST /api/v1/auth/google/link {password}` and sends the browser to the `url` in the answer. The browser comes back to `/settings/password` with one of these:

| Query | What happened |
|---|---|
| `googleLinked=1` | Google is linked, and Laneway emailed the user about it |
| `googleError=linkedElsewhere` | Another user has that Google identity linked |
| `googleError=cancelled` | The user turned back at Google |
| `googleError=tooManyRequests` | A rate limit refused the callback |
| `googleError=failed` | Anything else. The log has the reason |

- The browser keeps the session it had, whatever the outcome.
- When the flow cookie is missing or over 10 minutes old, the browser goes to `/sign-in?googleError=failed`, as it does for a confirmation.
- `googleError` can also come from [a confirmation](#confirming-with-google) started on the same pane. `linkedElsewhere` only ever comes from a link.
- A 400 `wrongPassword` on `password` counts toward the sign-in block, and a 429 with `Retry-After` means a block is running.
- A 409 `hasGoogleLink` means the user already has Google linked. A 503 `googleUnavailable` means Google didn't answer. The user can try again.

`GET /api/v1/profile` says what the pane shows. `hasPassword` is false for a user whose only way in is Google. `googleLinkedAt` is when Google was linked, or null when it isn't. `googleUnlinkableAt` is when the user can unlink Google, or null when no date holds it back. While it has a date, the pane shows the date and offers no unlink.

To unlink, the page calls `POST /api/v1/auth/google/unlink {password}`. It answers 204, keeps this session, and ends every other one. A wrong password and a running block answer as they do for a link. A 409 `noPassword` means Google is the user's only way in, so they add a password first. The pane reads `hasPassword` and offers them no unlink. A 409 `undoNeedsGoogle` means Google is how the user would undo an email change. They added a password less than 7 days ago, or they changed their email, or asked to, when they had no password that counts. `data.unlinkableAt` is the same date as the profile's `googleUnlinkableAt`. Confirming a pending change moves it to 7 days after the confirm. This 409 comes only once the password is right. A 409 `noGoogleLink` means there is nothing to unlink.

## Undoing an email change with Google

`/undo-email-change#token=…&proof=google` is the link for a user who had no password in the 7 days before they asked for the change, or who first added one in settings in those 7 days. The page shows "Confirm with Google" in place of the password form. `proof` only picks the form. The API goes by what it stored with the link.

On a click, the page calls `POST /api/v1/auth/google/undo-email-change {token}` and sends the browser to the `url` in the answer. A 400 `invalidToken` means the link was used, voided by undoing an earlier change, more than 7 days old, or needs a password. A 409 `duplicate` means another user proved the old address since. A 503 `googleUnavailable` means Google didn't answer, and the user can try again.

The browser comes back to `/undo-email-change` with one of these:

| Query | What happened | Token back in the fragment |
|---|---|---|
| `googleUndone=1` | The old address is back, every session ended, and any password is gone. The user signs in with Google | no |
| `googleError=cancelled` | The user turned back at Google | yes |
| `googleError=wrongAccount` | The user picked a Google identity other than the one linked to them | yes |
| `googleError=failed` | Google or the check of its answer failed. The log has the reason | yes |
| `googleError=tooManyRequests` | A rate limit refused the callback | yes |
| `googleError=linkExpired` | The link died while the user was at Google | no |
| `googleError=emailTaken` | Another user proved the old address while the user was at Google | no |

- A token comes back as `#token=…&proof=google`, the same as in the email. The page clears it from the fragment first, as it does with the email's link.
- A failed trip to Google uses up none of the link's tries.
- When the flow cookie is missing or over 10 minutes old, the API can't tell it was an undo. The browser goes to `/sign-in?googleError=failed`. The emailed link still works.

## The Google sign-up page

`/sign-up/google` finishes a sign-up that started at Google.

- On load it calls `GET /api/v1/auth/google/sign-up`, which answers 200 with `email`, `emailTrusted`, `firstName`, `lastName`, `photoUrl`, and `returnTo`. The names and `photoUrl` can be null. The user can't edit the email, because the API takes it from the ticket.
- It then calls `POST /api/v1/auth/google/sign-up {email, username, firstName, lastName, language, timeZone, termsVersion, ageConfirmed, keepPhoto}`. `email` is the one the GET answered with. Send `keepPhoto: false` when the user removed the photo. Without it, the API keeps the photo.
- A 200 means the user is signed in, so the page opens `returnTo`. A 202 has no `data` and sets no session. Laneway emailed a verification link, so the page goes to `/check-your-email`. `emailTrusted` tells the page which to expect.
- A 401 `noGoogleSignUp` from either call means the ticket is missing or over 30 minutes old. Refreshing the session doesn't help. The user starts again with Google.
- A 409 `duplicate` with no field means someone took the Google identity or the email meanwhile. The user starts again with Google, and the notice can't say it timed out.
- A 409 `googleSignUpReplaced` with no field means the ticket now holds another email. The user picked another Google account in a second tab, and both tabs share the cookie. The ticket stays. The page calls the GET again and shows the new email before the user signs up.
- The username checker answers `false` for a name held by the unverified user this sign-up replaces, but the POST accepts it. Show the checker's answer as a hint and don't block the button on it.
- A 409 `duplicate` on `username`, or any 400, keeps the ticket, so the user can fix the field and send it again.

## The public delete page

`/delete-account` takes an email and calls `POST /api/v1/auth/delete-request {email}`. It always gets a 202 and shows the same message for every address. An active user gets `ConfirmDeletion`, with a link to `/delete-account/confirm#token=…` that works for 1 hour. A user already pending deletion gets `DeletionScheduled` again, with the date they already have and no token. An unknown address gets nothing.
