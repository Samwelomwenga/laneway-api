# Web app links

Every link Laneway puts in an email points at a page in the web app. This file lists those pages, so the web app knows which routes to build and what each one calls.

`WebApp:BaseUrl` (`WEBAPP__BASEURL`) is the origin every link starts with. `AppRoutes` in `Features/Message/` holds the paths.

| Route | Fragment | The page calls | Sent in |
|---|---|---|---|
| `/verify-email` | `token` | `POST /api/v1/auth/verify-email {token}` | `VerifyEmail` |
| `/forgot-password` | none | `POST /api/v1/auth/forgot-password {email}` | `PasswordChanged` |
| `/reset-password` | `token` | `POST /api/v1/auth/reset-password {token, newPassword}` | `ResetPassword` |
| `/confirm-email-change` | `token` | `POST /api/v1/auth/confirm-email-change {token}` | `ConfirmEmailChange` |
| `/undo-email-change` | `token` | `POST /api/v1/auth/undo-email-change {token, recentPassword, newPassword}` | `EmailChanged` |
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
- The delete confirm page calls preview when the user clicks to open the request, not on load. Preview answers 200 with `email`, `deletionDate`, `soleMemberWorkspaces`, `soleAdminWorkspaces`, and `soleAdminBoards`, and leaves the link usable. Each place is `{id, name}`. The confirm call answers 204, signs nobody in, ends every session, and starts Pending deletion. A 409 `lastAdmin` names the places that block it, and the link still works, so the user can hand off and come back within the hour. A 400 `invalidToken` means the link was used, replaced by a newer one, more than 1 hour old, or the user is already pending deletion.
- The undo page asks for a password the user had on Laneway in the last week and a new one. The call answers 204, signs nobody in, and ends every session, so the page sends the user to sign in at the old address with the new password. A 400 `wrongPassword` on `recentPassword` means that password isn't recent. The 5th wrong one burns the link. A 400 `noPassword` on `recentPassword` means the user has no password, and it uses up no try. A 400 on `newPassword` is the password policy, and the link still works. A 400 `invalidToken` means the link was used, burned by wrong passwords, voided by another undo, or more than 7 days old. A 409 `duplicate` means another user proved the old address since, and nothing changed.

## The forgot password page

The page takes an email and always gets a 202, whether or not a user has that address. It shows the same "check your email" message every time.

## The sign-up page from an invite

An invite links to `/sign-up#email=…`, with the invited address in the fragment. The page fills the email field from it and clears the fragment with `history.replaceState`. The person can still edit the field. Only the invited address joins the place, once its verification link is used.

## The sign-in link in `DeletionScheduled`

Asking to be deleted sends `DeletionScheduled` with the deletion date and a plain link to `/sign-in`. It carries no token, so only the password signs the user in. Sign-in works as usual during the 14 days. The session it starts gets `403 pendingDeletion`, with `data.deletionDate`, on every route but sign-in, `verify-email`, `GET /api/v1/profile`, `POST /api/v1/auth/cancel-deletion`, `GET` and `POST /api/v1/data-export`, sign-out, and sign-out everywhere. The profile carries `deletionDate` too, so the app shows "Your account will be deleted on <date>" from it. `POST /api/v1/auth/cancel-deletion` takes no body, answers 204, and clears the date. A password reset signs nobody in, so after one the user signs in here the same way.

## The public delete page

`/delete-account` takes an email and calls `POST /api/v1/auth/delete-request {email}`. It always gets a 202 and shows the same message for every address. An active user gets `ConfirmDeletion`, with a link to `/delete-account/confirm#token=…` that works for 1 hour. A user already pending deletion gets `DeletionScheduled` again, with the date they already have and no token. An unknown address gets nothing.
