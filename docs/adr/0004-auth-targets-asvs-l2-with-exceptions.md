# Auth targets ASVS L2, with exceptions

Laneway's auth targets OWASP ASVS 5.0 Level 2 in every chapter. Any L2 item it doesn't meet goes on the list below. Each entry gives the requirement and its level, what Laneway doesn't do, why, the controls that make up for it, and what closes it. A change that relaxes an L2 item adds its entry in the same diff.

L1 was turned down. The auth design already meets L2 items such as 9.2.2, 9.2.3, and 7.4.3, and an L1 label would let later work drop them without saying so.

The minimum password length is 8, which meets 6.2.1 at every level, so it isn't on the list. 6.2.1 and the Authentication cheat sheet, citing NIST SP 800-63B, ask for 15 when there's no MFA. Laneway chose 8 and leans harder on the common-password and breached-password checks.

## Exceptions

### 6.3.3, MFA (L2)

- What Laneway doesn't do: offer or require a second factor. A password alone signs a user in, and so does Google alone. Laneway can't tell whether Google asked for a second step, so it counts every Google sign-in as one factor.
- Why: the MFA effort owns enrolment and recovery. Laneway sends email now, but nothing in it enrols or recovers a second factor.
- Mitigating controls:
  - A per-user sign-in block that grows with wrong passwords, and the `sign-in` rate limit by IP (6.1.1, 6.3.1, 2.4.1).
  - The password-checked endpoints share the sign-in block's counter, and the `password-check` rate limit covers them.
  - A new password must pass a top-100k common-password list (6.2.4), a context-word check (6.2.11), and a Have I Been Pwned range lookup (6.2.12).
- What closes it: the MFA effort.

### 6.3.4, every way to sign in or set a password is documented (L2)

- The ways to sign in: a password, Google through a Google link or a trusted Google email, or the verification link once at sign-up. `docs/security/sign-in.md` lists each with its controls (6.1.3).
- The ways to set a password: change password with the current one, reset through a link sent to a verified address, and undo of an email change. A user with no password can add one in settings after a Google confirmation, or set a first one through the reset link.
- What Laneway doesn't do:
  - Follow the OWASP Forgot Password cheat sheet in two places. Notices carry no contact details, and Laneway has no support path.
  - Hold both ways to sign in to the same controls. The sign-in block stops passwords only, so a blocked user can still sign in with Google.
- Why: Laneway has no support team to send people to. A Google sign-in gives an attacker no secret to guess, and a block on it would let anyone lock a user out.
- Mitigating controls:
  - The `google-flow` rate limit, 20 per minute by IP, covers the Google start and callback.
  - Undo needs the undo link from the old address and a recent password. A recent password is any the account had from 7 days before the change was confirmed until now.
  - A user who had no password when they asked for the change, or in the 7 days before, undoes it with the undo link and a Google confirmation instead. A password added in settings doesn't count until it's 7 days old, so a stranger can't add one, change the email, and be the only person who can undo it. A password reset ends that wait. The undo with Google sets no password and clears any the user has. A failed confirmation doesn't count toward the link's 5 tries. Laneway refuses to unlink Google while an undo depends on it, and for 7 days after a password is added in settings.
  - A wrong recent password counts toward the sign-in block. The 5th wrong one burns that link.
  - The sign-in block never stops an undo, so an attacker can't lock the owner out of it. The `anonymous` limit by IP still covers the route.
  - Undo no longer restores a superseded address on the link alone, since it asks for a recent password. Every undo link lives its full 7 days, so changing twice can't void the owner's link. Neither can undoing the second change, because an undo voids only the links of later changes.
  - The leftover risk is someone who reads the old mailbox and knows a recent password. That person could already have reset the password before the change.
  - Confirming an email change ends no sessions. If an attacker changes only the email, the owner can change it back from any device that's still signed in.
  - Three more leftover risks leave the owner with no way back:
    - An expired undo link. Sign-in takes an email, not a username, and a password reset goes to the new address. A password change ends every other session, so once the attacker changes the password too, no signed-in device is left either.
    - A link burned by 5 wrong recent passwords, when the owner forgot every recent password. Reissuing a burned link would lift the only per-link cap on guesses.
    - A password someone else added more than 7 days before they asked for the change. The undo then asks for that password, which the owner never knew. The person needs the unlocked browser of a user with no password, and still has to be signed in a week later. The owner has had the "password added" email all that week, and a password reset shuts the person out.
- What closes it: when MFA adds recovery codes, undo should accept one in place of a recent password. A longer link lifetime, a "send a new undo link" request, and operator restores were turned down. Operator restores need a support path.

### 6.3.8, enumeration (L3)

6.3.8 is an L3 item, so it isn't strictly owed at L2. It stays listed because some answers still show whether an account exists.

- Closed: sign-up by email. Past the username check, sign-up always answers 202 with no session. A new address, an unverified user's address, and a verified user's address all get the same reply, and the taken path still runs the password policy and the hash.
- What Laneway doesn't do: hide whether a username is taken, or whether another user has an email in two places. Sign-up and the username checker answer 409 or `false` for a taken username. An unverified user's username is free to a sign-up with that user's own address, so a 202 on a username the checker calls taken shows which unverified address holds it. Change email, and its confirm link, answer 409 when a verified user has the new email. The undo link answers 409 when a verified user took the old one since. An unverified user's address doesn't count as taken. Adding a member by email answers 201 `active` when a verified user has the address and 201 `invited` when none does. A Google sign-in answers `emailInUse` when a verified user holds the email and Google doesn't vouch for it. The Google sign-up answers 409 when a verified user took the email, or a user linked the Google identity, after the flow began. Linking Google in settings answers `linkedElsewhere` when another user has that Google identity linked.
- Why: usernames are public handles, so a taken one isn't a secret. Someone who never used their link can sign up again with the same username, and the new sign-up replaces that user anyway. A verified user's username stays taken whatever the address. Change email keeps its 409 because only a signed-in user who gives their password or a Google confirmation can ask. Adding by email is an accepted exception, per [ADR 0010](0010-invites-convert-on-a-verified-address.md). Only someone who may add members to a place can ask. `emailInUse`, `linkedElsewhere`, and the Google sign-up's 409 show only to someone who just signed in to that Google account, so nobody can test a list of addresses. The realistic case is a former owner of the address. A vague reply would strand the real user.
- Mitigating controls: the `sign-up` limit of 10 per hour per IP and the `username-check` limit of 30 per minute per IP cap username harvesting. The checker looks up usernames only, never emails. Change email needs an access token and the current password or a Google confirmation, and the `password-check` limit of 5 per minute by `sub` caps it. Adding a member needs an access token and the right to add members to a place, and the `add-member` limit of 20 per minute by `sub` caps it. Each user sends at most 50 invite emails in 24 hours, and a 51st answers 429. The `google-flow` limit of 20 per minute per IP caps the Google start and callback, the Google sign-up shares the `sign-up` limit, and the redirect URL never carries the address. Forgot password runs under the `email-request` limit of 10 per hour per IP. Sign-in resists enumeration with one 401 for an unknown user or a wrong password. An unknown email runs a dummy hash, and so does a user with no password. That covers the hash cost only. A real user with a wrong password costs one more write, the failed sign-in count, so that reply comes a little later. The `sign-in` limit of 10 per minute per IP caps how many timing samples one client gets. The user accepted that gap over doing a real write on every unknown-email sign-in, as with forgot password. The 403 for an unverified user only comes with the right password.
- Closed: forgot password. It always answers 202 with the same body, for an unknown address, an unverified user, a suppressed address, a capped user, and a verified owner. The leftover gap is timing: a verified owner costs one token insert and one delivery insert. The user accepted that gap over padding every reply to match.
- What closes it: nothing planned. The username, change-email, add-by-email, and Google answers stay as accepted risk under the limits above.

### 7.5.1 and 6.8.4, full re-authentication (L2)

A user with a password gives it before every change to how they sign in, so they meet 7.5.1. Two cases don't.

A user with no password, or one undoing an email change they asked for before they had one:

- What Laneway doesn't do: ask for a full re-authentication before this user changes their email, undoes an email change, or adds a password. They give a Google confirmation, which proves only that the browser has a live Google session. Laneway doesn't check how long ago Google authenticated them, which 6.8.4 asks for. Asking to be deleted and the data export take the same confirmation.
- Why: Google documents no `max_age` and no `prompt=login`. It sends `auth_time` only when the client asks for it and a setting allows it. Laneway turned down `auth_time` and an extra email link.
- Mitigating controls:
  - Laneway assumes the weakest case, one factor of unknown age. That is the fallback 6.8.4 asks for.
  - The confirmation must come from the linked `sub`, and `prompt=select_account` makes the user pick an account.
  - For a signed-in user, it ends the current session and starts a new one (7.2.4). Only the new session counts as confirmed, so copied cookies from the old one can't use the confirmation. It lasts 5 minutes and covers one change.
  - Each change sends a security email.
  - The leftover risk is someone at the user's unlocked browser with Google signed in.
- What closes it: MFA or passkeys, which give this user a factor Laneway checks itself. A user leaves the exception sooner by adding a password.

A trusted auto-link:

- What Laneway doesn't do: ask a verified user to re-authenticate before a Google sign-in on their trusted Google email adds a Google link. Unlinking Google in settings doesn't stop a later sign-in from linking it again. Laneway doesn't check how long ago Google authenticated them here either.
- Why: whoever controls that address can already take the user over through forgot password, so a password step adds friction and no safety.
- Mitigating controls:
  - Laneway assumes the same weakest case, one factor of unknown age.
  - Only a trusted Google email links. Google must send `email_verified` as true, and the address must be Gmail or come with `hd`. Laneway refuses any other address a verified user holds. That user can link Google in settings, which takes the password.
  - `prompt=select_account` makes the user pick an account at Google.
  - Laneway emails the address that Google was linked, and says to secure Google and reset the password if it wasn't them.
  - Unlinking takes the current password and ends every other session.
  - Undoing an email change deletes any Google link made since the change. Someone who moves a user to their own Gmail address and signs in with Google there loses that way in.
  - The leftover risk is that an auto-link is quieter than a reset. A reset ends every session, and an auto-link ends only the one the browser already had.
- What closes it: the MFA effort. Once a user has a second factor, an auto-link must ask for it.

### 7.5.2, re-authentication before ending sessions (L2)

- What Laneway doesn't do: ask for the password before a user ends one of their sessions or signs out everywhere. A live session is enough.
- Why: someone who spots a stranger's session should be able to end it at once.
- Mitigating controls:
  - The list shows only times and the browser's user agent. It shows no IP address and no token.
  - Ending a session only takes access away. The worst someone with a stolen session can do here is sign the user out, and the user can sign back in.
  - A thief who ends the user's other sessions still can't change the password without the current one, or the email without the current password or a Google confirmation.
- What closes it: nothing planned.

### 13.2.1, short-lived service credentials (L2)

- What Laneway doesn't do: give the Brevo webhook a short-lived credential. Its bearer is a JWT that lasts a year.
- Why: Brevo sends only a static header and doesn't sign requests.
- Mitigating controls:
  - The JWT has its own key, `BREVO__WEBHOOKSIGNINGKEY`, never the access-token key. Its audience is `brevo-webhook`, only HS256 passes, and the endpoint checks `exp` and `nbf` (9.1.1 to 9.1.3, 9.2.1 to 9.2.4).
  - The key lives in Doppler (13.3.1, 13.3.2). The yearly `exp` gives the L3 rotation in 13.3.4. Changing the key kills every token at once.
  - An event suppresses an address only when its `message-id` matches a delivery to that address. A leaked token can only suppress addresses Laneway already emailed.
  - The `webhook` rate limit, 600 per minute by IP, covers the route.
- What closes it: Brevo signing webhooks, or fetching each event back from Brevo's events API before suppressing.

### 16.4.2, logs protected from access and edits (L2)

- What Laneway doesn't do: record who read the logs, or make them tamper evident by cryptography. The free tier of Grafana Cloud doesn't record who ran which query. Nothing chains or signs log entries.
- Why: the budget allows only a free tier, per [ADR 0012](0012-grafana-cloud-for-telemetry-without-sentry.md). Grafana's audit logs cover changes and failed sign-ins, and only by support ticket.
- Mitigating controls:
  - Logs live in Grafana Cloud, apart from the app (16.4.3). A breached app can't reach them.
  - Tamper evidence is access control. Only the tokens and readers below can touch the logs.
  - The app's token holds `logs:write`, `traces:write`, and `metrics:write` only. It can't read or delete.
  - No standing token holds `logs:delete`. The operator makes one only to purge a leaked never-logged item, then revokes it, as [the Grafana runbook](../runbooks/grafana.md#purge-a-leaked-item) says.
  - Readers are named people, each with MFA. There is no shared login, and the free tier allows 3 users.
- What closes it: a Grafana plan that records queries, or a move to a backend that does.
