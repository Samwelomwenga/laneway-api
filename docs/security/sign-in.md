# Sign-in and sessions

Every way to sign in to Laneway with the controls on it, and how a session lives and ends. This meets ASVS 6.1.3 and 7.1.2. A change that adds a way to sign in, or a way to end a session, updates this file in the same diff.

## Ways to sign in

### Password

`POST /api/v1/auth/sign-in` takes an email and a password.

- The `sign-in` policy allows 10 tries per minute by IP. [Rate limits](rate-limits.md) has the details.
- Every 5th wrong password in a row starts a sign-in block on that user. The first block lasts 1 minute, and each later one is a minute longer, up to 15. It stops passwords only, so a blocked user can still sign in with Google. Wrong passwords given to change the password or email, undo an email change, delete the user, link or unlink Google, or export data count too. The count goes back to zero when the user signs in with their password or after 12 hours without a wrong password. A block doesn't end the user's sessions.
- An unknown email, a wrong password, a user with no password, and a blocked user all get the same 401 `invalidCredentials`.
- A sign-in try on a user with no password costs the same hash as a wrong password, and it never counts toward the block. Once verified, that user can set a first password through the reset link, or add one in settings after a [Google confirmation](#google-confirmation).
- An unverified user with the right password gets 403 `emailNotVerified` and no session.
- The request must pass `CsrfCheck`.

A password alone signs a user in. [ADR 0004](../adr/0004-auth-targets-asvs-l2-with-exceptions.md#633-mfa-l2) records the missing second factor.

### Google

`GET /api/v1/auth/google/start` sends the browser to Google, and `GET /api/v1/auth/google/callback` takes it back. The API runs the authorization code flow itself. [ADR 0016](../adr/0016-browsers-call-the-api-directly-with-httponly-cookies.md#google-sign-in) has the reasons.

- A Google identity with a Google link signs in its own user. The link goes by Google's `sub`, whatever address Google has for them now.
- A Google identity with no link goes by its email. When a verified user holds that email and it's a trusted Google email, the callback links Google to that user, signs them in, and emails them that it did. Trusted means `email_verified` is true, and the address ends in `@gmail.com` or Google sent `hd`. [ADR 0004](../adr/0004-auth-targets-asvs-l2-with-exceptions.md#751-and-684-full-re-authentication-l2) records why it asks for no password.
- When a verified user holds the email and it isn't trusted, the callback refuses with `emailInUse` and changes nothing.
- When no user holds the email, or only an unverified one does, the callback writes nothing to the database. It sets the sign-up ticket and sends the browser to finish [Google sign-up](#google-sign-up).
- A user has at most one linked Google identity, and an identity links to at most one user. Unique indexes hold both rules. When two links race, one ends on `failed`. So does a second Google identity with the same email as a user who already has one linked, every time it tries.
- Undoing an email change deletes a Google link made since that change. An older link stays.
- The start puts a fresh state, nonce, and PKCE verifier in the flow cookie. The cookie is encrypted, `HttpOnly`, and `SameSite=Lax`. It lasts 10 minutes, and the encrypted part carries its own expiry.
- The callback checks the state before anything else, exchanges the code with the client secret and the verifier, and checks the ID token's signature, audience, expiry, and nonce. The issuer `https://accounts.google.com` and `RS256` are constants in the code. It deletes the flow cookie and any older sign-up ticket whatever happens, and keeps no token from Google.
- `returnTo` must be a path on the web app. Anything else becomes `/`.
- The `google-flow` policy allows 20 requests per minute by IP across both routes.
- A sign-in block doesn't stop Google, and a failed Google flow never counts toward one. A Google sign-in doesn't reset the wrong password count.
- An unverified user gets `emailNotVerified` and no session.
- A user pending deletion gets the same limited session a password gives them, which can cancel the deletion.
- Every failure logs its reason, as the [logging inventory](logging-inventory.md) says.

Google alone signs a user in. Laneway can't tell whether Google asked for a second step, so it counts as one factor in ADR 0004's MFA entry. The session is Laneway's own. Signing out of Google, or losing the Google account, doesn't end it, and signing out of Laneway doesn't sign the user out of Google.

### Google sign-up

`GET /api/v1/auth/google/sign-up` returns what the ticket holds, to fill in the form. `POST /api/v1/auth/google/sign-up` creates the user. It takes the email the page showed, a username, names, a language, a time zone, the current terms version, the 18+ confirmation, and whether to keep the photo.

- The ticket is an encrypted, `HttpOnly` cookie. It holds Google's `sub`, the email, whether it's a trusted Google email, the names, the photo's URL, and the return place. It lasts 30 minutes, and the encrypted part carries its own expiry. Both routes answer 401 `noGoogleSignUp` without a live one.
- The user's email comes from the ticket, never from the form. The form's email only has to match it. Two tabs share one ticket cookie, so a second Google account picked in another tab replaces the ticket. Without the check, the first tab would show one email and sign up another. A mismatch answers 409 `googleSignUpReplaced`.
- The photo's URL comes from the ticket too, and goes in the profile unless the form says no. The API takes only an `https` URL on `lh3.googleusercontent.com`, and never stores the image.
- Each later Google sign-in updates that URL, but only when the stored one is still on that host. A removed photo stays removed. Linking Google to an existing user leaves their picture alone.
- On a trusted Google email the user starts out verified. The POST converts their invites and signs them in.
- On any other email the user starts out unverified and gets no session. Laneway emails its own verification link, under the per-address cap.
- The POST replaces an unverified user who holds the email. The row keeps its id, and loses its password, password history, terms acceptances, Google link, verification link, and any sign-in block.
- The replaced user's username is free to the new sign-up, so someone who never verified can keep their name. Password sign-up does the same. The username checker takes no email, so it still says the name is taken.
- The POST only ever creates a user. If someone linked the identity or verified the email since the ticket went out, it answers 409 `duplicate` with no field. Of two POSTs at once, the loser gets the same 409.
- The API deletes the ticket after a sign-up and after that 409. A taken username, a refused field, or a mismatched email keeps it.
- The POST shares the `sign-up` policy with password sign-up, 10 per hour by IP, and must pass `CsrfCheck`.

### Google confirmation

`POST /api/v1/auth/google/confirm` starts a trip to Google that proves a signed-in user with no password is still the one there. It returns Google's URL, and the same callback takes the browser back. It starts a new session, which is why this page lists it.

- Only a user with no password can start one. A user who has a password gives the password, and gets a 409 `hasPassword` here. When Laneway can't reach Google, the answer is a 503 `googleUnavailable`.
- The request must pass `CsrfCheck`. It counts under `signed-in` only, since it takes no secret to guess.
- It's open before the user accepts new terms and while they're pending deletion, because the data export is.
- The flow cookie names the user, the session that asked, and the screen to return to. That screen comes from a fixed list, never from a URL in the request.
- The callback ends the session that asked and starts a new one, with fresh cookies and a fresh 30 days. It finds the old session from the refresh cookie, so it works after the access cookie has gone. The session must be live and the one in the flow cookie.
- The Google identity must be the one linked to the user. Any other gets `wrongAccount`.
- Every failure leaves the session as it was.
- `GoogleConfirmedAt` marks the new session only. Cookies copied from the old session can't use it.
- The mark works once, within 5 minutes. A single update checks and clears it, so of two actions at once, one wins.
- Change email, delete user, and the data export take the confirmation in place of a password. They keep the `password-check` policy.
- `POST /api/v1/auth/add-password` takes only a confirmation, since it's for a user with no password. It has the `password-check` policy too and must pass `CsrfCheck`. Sign-up's password rules apply. It ends every other session, writes no password history, and keeps the Google link. A user who has a password gets a 409 `hasPassword`.
- A user who has a password can't use a confirmation. Leaving the password out gets a 400 `required`.
- A missing, used, or old confirmation gets a 400 `requiresGoogleConfirmation`.
- An action that Laneway refuses leaves the confirmation for the next try. That covers a taken email, a new password that breaks the rules, a place with no other admin, and every limit on the export.

A confirmation proves that the browser has a live Google session, not that someone just typed a password. [ADR 0004](../adr/0004-auth-targets-asvs-l2-with-exceptions.md#751-and-684-full-re-authentication-l2) says why Laneway accepts that.

### Linking and unlinking Google in settings

`POST /api/v1/auth/google/link` starts a trip to Google that adds a Google link to a signed-in user. It returns Google's URL, and the same callback takes the browser back.

- It takes the current password. A wrong one counts toward the sign-in block, and the `password-check` policy covers the route. The request must pass `CsrfCheck`.
- A user with no password gets a 400 `noPassword`.
- A user who already has a Google link gets a 409 `hasGoogleLink`, once the password is right. To switch Google accounts, they unlink first.
- The flow cookie names the user and the session that asked. The callback links only when the browser still has that session and it's live. It finds the session from the refresh cookie, without rotating it.
- Any Google email will do, trusted or not, whether or not it matches the user's. The link goes by Google's `sub`. Linking verifies no email and converts no invites.
- A Google identity another user has linked gets `linkedElsewhere`, and nothing changes. That includes one linked while this user was at Google.
- Linking ends no session and starts none.
- Laneway emails the user that Google was linked. The email shows the Google address masked. The API masks it before it stores the message.

`POST /api/v1/auth/google/unlink` removes the link. It takes the current password under the same policy, block, and `CsrfCheck`.

- It deletes the row, ends every other session, and emails the user.
- A user with no password gets a 409 `noPassword`, because Google is their only way in. They add a password first. The request still needs a `password` field, and an empty body gets a 400 `required`.
- A user gets a 409 `undoNeedsGoogle` for 7 days after they add a password in settings. They also get it while an email change that [only Google can undo](#undoing-an-email-change-with-google) is pending or can still be undone. The answer comes once the password is right, and gives the date they can unlink. The profile gives the same date. Without this rule, someone at the user's unlocked browser could add a password, unlink Google, and change the email, and the undo would have nothing to check.
- A user with no Google link gets a 409 `noGoogleLink`, once the password is right.
- Unlinking doesn't stop a later Google sign-in on the user's trusted Google email from linking again.

### Undoing an email change with Google

`POST /api/v1/auth/google/undo-email-change` starts a trip to Google that undoes an email change. It takes the undo link's token and returns Google's URL, and the same callback takes the browser back. It signs nobody in.

- It's for a user who had no password when they asked for the change, or in the 7 days before. A password added in settings less than 7 days before they asked doesn't count. The change's token stores the answer when the user asks, and the undo token carries it over. So someone who adds a password before or after they change the email can't switch the undo to a password they know.
- A password reset ends the 7-day wait, since it proves the user holds the address. An undone email change ends it too.
- Every other undo takes a recent password at `POST /api/v1/auth/undo-email-change`. Each route answers the wrong kind of link with a 400 `invalidToken`, and counts no try and no wrong password.
- The request must pass `CsrfCheck`. It needs no session and counts under `anonymous`.
- It refuses a dead link with a 400 `invalidToken` and a taken old address with a 409 `duplicate`, before anyone leaves for Google. The callback checks both again.
- The flow cookie holds the undo token and the user's id. The Google identity must be the one linked to the user.
- A failed trip to Google uses up none of the link's 5 tries.
- The undo restores the old address and removes the password and the password history, so the user signs in with Google again. It ends every session and any sign-in block. It voids any reset link, any delete link, any pending email change, and the undo links of later changes. It deletes a Google link made since the change.

### Verification link

`POST /api/v1/auth/verify-email` takes the token Laneway emailed at sign-up. Using it verifies the user and signs them in.

- The token is 256 random bits. It works once, for 24 hours, and only the newest one works.
- The route has no policy of its own. It counts under `anonymous`, or under `signed-in` when the browser still sends a valid access token.
- The request must pass `CsrfCheck`.

## How a session lives

Signing in creates a `Session` row and sets two cookies. The access token lasts 15 minutes, and its cookie goes a minute sooner. The refresh token changes on every refresh. [ADR 0016](../adr/0016-browsers-call-the-api-directly-with-httponly-cookies.md) has the cookie rules.

A session runs out after 7 days without a refresh, or 30 days after it started, whichever comes first. A user can have any number of sessions at once.

## How a session ends

Every authenticated request reads the session row, so an ended session stops working on the next request. The row keeps the reason in `EndReason`.

| `EndReason` | What ended it | Which sessions |
|---|---|---|
| `SignedOut` | Sign-out | This one |
| `SignedOutEverywhere` | Sign-out everywhere | All of the user's |
| `EndedFromSessionList` | The user ended it from their list of sessions | The one they picked |
| `PasswordChanged` | A password change, or adding a first password in settings | All of the user's but the one that made the change |
| `PasswordReset` | A password reset | All of the user's |
| `EmailChangeUndone` | An undone email change | All of the user's |
| `DeletionRequested` | The user asked to be deleted | All of the user's |
| `TokenReused` | An old refresh token came back more than 10 seconds after it was replaced | The one the token belongs to |
| `GoogleUnlinked` | Unlinking Google in settings | All of the user's but the one that unlinked it |
| `Replaced` | A sign-in, with a password or Google, a used verification link, or a Google confirmation in the same browser | The one the browser had |

A session that runs out gets no reason. Neither does one whose user the purge erased, though it stops working too.

### A new sign-in replaces the browser's session

A password sign-in, a Google sign-in, a Google sign-up that signs the user in, or a used verification link ends the session the browser already had, then starts its own. The old session may belong to another user. That user's sessions in other browsers stay. A [Google confirmation](#google-confirmation) replaces a session too, but only the user's own.

- The API finds the old session from the refresh cookie, because the access cookie may be gone by then. It doesn't rotate the token. A replaced refresh token still names its session, so it ends the session too.
- Both happen in one transaction. A wrong password, a block, a failed Google flow, an unverified user, or a dead link ends nothing.
- All of these routes are open to a browser signed in as a user pending deletion, so someone else can sign in on it.
