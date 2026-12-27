# Laneway

A kanban board API. Work is organized as a tree: workspace, board, list, card, label.

## Language

**Workspace**:
The top-level container that groups boards.

**Board**:
A space inside a workspace that holds lists in order.

**List**:
An ordered column on a board that holds cards.

**Card**:
One unit of work, at a position in a list. When someone says "task", they mean a card.
_Avoid_: Task, item, ticket

**Position**:
Where a list sits on its board, or a card in its list. Only the order matters, not the number.
_Avoid_: Index, order, rank

**Move**:
Putting a card in another list, a list on another board, or a board in another workspace. A move to another board brings the card's labels along as that board's labels.
_Avoid_: Transfer

**Copy**:
A new card, list, or board made from an existing one, which stays unchanged. Comments, and archived items inside the original, never come along.
_Avoid_: Duplicate, clone

**Archived**:
A board, list, card, or checklist put away without being deleted, which can be restored. Archiving a board, list, card, or checklist doesn't archive what it holds. It hides it from views above the archived item, so a card in an archived list doesn't show on its board. The archived item's own collection route still lists its unarchived children. Nothing archived, and nothing an archived item holds, can be edited. An archived board's members count as something it holds. Nobody joins it or changes roles on it, though a member can still leave or be removed. Archiving a board drops its pending invites, and restoring it doesn't bring them back. A board, list, card, or checklist has to be archived before it can be deleted, and deleting it can't be undone. A workspace, label, or check item can't be archived.
_Avoid_: Closed

**Open**:
A card or list that a board shows: not archived, and not hidden inside an archived list. A board holds at most 5,000 open cards and 500 open lists.
_Avoid_: Active, visible, unarchived

**Due date**:
When the work on a card should be finished. A card may have none.

**Complete**:
A due date marked as done. Only a card with a due date can be complete. A card with check items is complete exactly when every one of them is checked.
_Avoid_: Status, done

**Reminder**:
How long before a card's due date someone should be reminded. Only a card with a due date can have one. Nothing sends reminders yet.

**Label**:
A tag on one board, attached to that board's cards to group them. It has a name, a color, or both. A board holds at most 1,000 labels, and a card carries at most 100.
_Avoid_: Tag

**Checklist**:
A named, ordered list of check items on a card.

**Check item**:
One entry on a checklist, at a position within it.
_Avoid_: Item, checklist item, task

**Checked**:
A check item marked as done. When every check item on a card with a due date is checked, the card is complete.
_Avoid_: Complete, done, ticked

**Attachment**:
A file or a link added to a card. A file is a copy the app keeps. A link only points at a page somewhere else.
_Avoid_: Upload, asset, URL attachment

**Cover**:
The image or color shown on the front of a card. An image cover is always one of the card's own image attachments.
_Avoid_: Banner, thumbnail

### Activity

**Activity**:
The history of changes users made to a workspace, board, list, or card. Each change a user makes is one activity entry.
_Avoid_: Audit log, history, actions

**Activity entry**:
The record of one change a user made: who made it, when, and what changed. It stays after the item it describes is deleted.
_Avoid_: Action, event, log entry

**Comment**:
An activity entry holding text a user wrote on a card. Only the user who wrote it can edit or delete it, and only while they may still comment on its board. A board admin can delete any comment. No other activity entry can change.
_Avoid_: Note, reply

### People

**User**:
A person who works on boards. A user is 18 or older.
_Avoid_: Account

**Account**:
One of a user's separate identities in Laneway, like a second WhatsApp account on the same phone. A user signs in once and can own many accounts.
_Avoid_: Profile

**Member**:
A user who belongs to a workspace or a board, with one role there. A user can be a member of many places, with a different role in each.
_Avoid_: Collaborator, participant

**Role**:
What a member may do in the workspace or board they belong to. A workspace member is an admin or normal. A board member is an admin, normal, or an observer, who can read the board but not change it. The board settings decide whether observers may comment.
_Avoid_: User type, permission level, access level

**Guest**:
A board member who isn't a member of the board's workspace. Being a guest is a state, not a role: a guest is still an admin, normal, or observer on their board.
_Avoid_: External member, outside collaborator

**Former reader**:
A user who was a member of a workspace or board when it was deleted. A deleted Workspace or Public board also keeps every member of its workspace. Former readers keep reading its activity for 90 days after the deletion. Someone who joins the workspace later doesn't.
_Avoid_: Past member

**Visibility**:
Who can read a workspace or board without being its member. A board is Private, Workspace, or Public. A workspace is Private or Public. Public means any signed-in user.
_Avoid_: Privacy, access level, permission level

**Board settings**:
The rules a board admin sets for a board: who may comment on it, who may add members to it, whether workspace members may join it on their own, and its visibility.
_Avoid_: Prefs, permissions, board permissions

**Ability**:
What the caller may do in one workspace or board, worked out from their role there and the board settings. The API sends a caller's abilities so a client can hide what the API would refuse.
_Avoid_: Permissions, rights

**Actor**:
The user who makes a change. Every change has exactly one.
_Avoid_: Creator, current user

**Pending deletion**:
A user who asked to be deleted and can still undo it until their deletion date, 14 days later. Asking ends their sessions. They keep their memberships, email, and username until then, and other members see them marked as pending deletion. They can sign in, but that session can only read their own user, cancel, and sign out. They don't count as an admin when another admin steps down or asks to be deleted. Cancelling clears the date and restores everything. Being pending deletion is a state, not a role.
_Avoid_: Leaving user, deactivated user

**Deleted user**:
A user who is gone for good. Once a pending deletion's date passes, the purge erases their email, name, and profile and keeps only their id. Work they did in shared places stays and shows "Deleted user", and so do their activity entries. Names other people typed into text stay as typed. The user can no longer be looked up, and their email and username can sign up again.
_Avoid_: Removed user, inactive user, disabled user

**Terms version**:
One published wording of the terms of service, named by the date it takes effect. Only a material change makes a new terms version. A fixed typo does not.
_Avoid_: Terms revision, terms update

**Terms acceptance**:
A user's agreement to one terms version, at one time. A user makes one at sign-up and one each time a new terms version takes effect. It is a contract, not consent.
_Avoid_: Consent, agreement

**Privacy policy**:
The notice that tells users what Laneway does with their personal data. Users read it. They do not accept it.
_Avoid_: Privacy terms, privacy consent

**Data export**:
A copy of everything Laneway holds about one user, which the user downloads themselves. It holds their own work and activity, with other people shown only as labels. It is not a copy of a board or a workspace.
_Avoid_: Backup, board export, download

**Data breach**:
Personal data that someone without permission accessed or took. The controller decides whether one happened, and a suspicion is not a data breach until the controller is reasonably sure. Every data breach is recorded, whether or not anyone is told.
_Avoid_: Incident, leak, security event

**Session**:
One stretch of a user being signed in on one device. It starts when the user signs in, uses their verification link, or signs up with Google on a trusted Google email. It ends when they sign out, sign out everywhere, or ask to be deleted, when they change or add their password or unlink Google from another session, when their password is reset or their email change is undone, or when it runs out. It also ends when the user ends it from their list of sessions, or when Laneway sees one of its old refresh tokens used again. A new sign-in, a used verification link, a Google confirmation, or such a Google sign-up in the same browser ends it and starts another. A user can have several at once.
_Avoid_: Login, token family

**Password reset**:
Setting a new password through a link Laneway emails to a verified user who forgot theirs. A user who signs in with Google and has no password can use it to set a first one, and their Google link stays. The link works for 1 hour, and only the newest one works. A reset ends every session and any sign-in block, and signs nobody in.
_Avoid_: Password recovery

**Email change**:
Moving a user's sign-in address to a new one. The user asks with their password, or with a Google confirmation if they have no password. Laneway emails the new address a link that works for 24 hours. The address moves only when someone uses that link. Laneway then emails the old address with a link to undo the change for 7 days. A password reset cancels a pending email change, and a confirmed change voids any live reset link.
_Avoid_: Email update, email swap

**Undo email change**:
Taking back an email change through the link sent to the old address. It needs a password the user had from 7 days before the change until now, and it sets a new one. A user who had no password in the 7 days before they asked for the change gives a Google confirmation instead. So does one who added a password in settings in those 7 days. That sets no password and removes any the user has. Either way it restores the old address, ends every session and any sign-in block, and voids the undo link of every later change, any reset link, any link to delete the user, and any pending email change. The undo link of an earlier change keeps working. It also removes a Google link made since the change. Five wrong recent passwords burn the link.
_Avoid_: Revert email, email rollback

**Password history**:
The hashes a user's password had before each change, reset, or undo, with when each was replaced. Laneway never shows it. It exists so undoing an email change can ask for a password the user had recently. Laneway deletes each row 14 days after it was replaced, or all of them when the user undoes an email change with Google.
_Avoid_: Old passwords, previous passwords

**Profile**:
The signed-in user's own data, which only they can see or change. Other users see a smaller summary of it.
_Avoid_: Me, account

**Sign-in block**:
A stretch of time when a user can't sign in with their password, because someone typed the wrong password for them too many times. Wrong passwords count the same whether they come from signing in, changing the password or email, deleting the user, linking or unlinking Google, or exporting their data, and a block stops all of them. It ends on its own, and it gets longer the more wrong passwords keep coming. The user's existing sessions keep working, and the user can still sign in with Google.
_Avoid_: Lockout, locked account, suspended user

**Verified user**:
A user who has proved they own their email, either by using the link Laneway sent to it or by signing up with Google on a trusted Google email. Until then the user is unverified. An unverified user can't sign in or be added as a member. Someone else who signs up with the same email takes their place.
_Avoid_: Confirmed user, activated account, pending user

**Google link**:
The tie between a user and one Google identity, which lets the user sign in with Google. A user has at most one, and a Google identity links to at most one user. It follows the Google identity, not its email, so the user keeps signing in with Google after their address at Google changes. The user can unlink it in settings, but not while they have no password, in the 7 days after they add one there, or while undoing an email change depends on it.
_Avoid_: Linked Google account, social account, connected account

**Trusted Google email**:
An address Google vouches for: a Gmail address, or one in a Google Workspace domain, that Google marks as verified. Signing in with Google on one proves the user owns it. Signing in on any other address proves nothing about the email.
_Avoid_: Verified Google email

**Google confirmation**:
Signing in with Google again to prove it's you before a sensitive step, such as an email change, an undo, adding a password, deleting the user, or a data export. Laneway accepts one only from a user who has no password, or who had none before the email change they are undoing, and only for the Google identity they're linked to. One confirmation covers one step.
_Avoid_: Google re-auth, step-up
