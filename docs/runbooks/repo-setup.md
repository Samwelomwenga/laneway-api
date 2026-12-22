# Repo setup

Everything on this page lives in GitHub and Doppler settings, not in the repo. No file exports the rulesets, so this page is the only record of them. If you change a setting by hand, change it here too.

[docs/ci.md](../ci.md) explains each required check and how to fix it when it goes red.

## Renaming a check blocks every PR

The `main` ruleset requires ten checks by name. If a job's `name:` changes in a workflow and the ruleset still lists the old name, GitHub waits for a check that never reports. Every open PR stays blocked, this one included.

A job that calls a reusable workflow reports as `<caller job> / <called job>`. `Image build / Build and scan` is the `Image build` job in `ci.yml` calling the `Build and scan` job in `image.yml`. Renaming either half renames the check, so a change to `image.yml` alone can block every PR.

A PR runs the workflow from its own branch, so the rename PR reports the new name only. Rename in this order:

1. Open the rename PR and wait for the new name to report.
2. In the `main` ruleset, swap the old name for the new one.
3. Merge the rename PR.
4. Rebase every other open PR. Until it picks up the new workflow, it reports the old name and stays blocked.

The same applies to a new required check. Add it to the ruleset only after it has reported on at least one PR. A required check that has never reported blocks every PR.

## Rollout order

GitHub's evaluate mode for rulesets is Enterprise only, so there is no dry run. Follow this order once.

1. Merge the build PR with both rulesets off.
2. Set up [Doppler and Telegram](#doppler-and-telegram).
3. Open a test PR. Confirm these checks report, spelled exactly like this:
   - `Build & format`
   - `Tests`
   - `Secret scan`
   - `Vulnerable packages`
   - `Trivy filesystem scan`
   - `CodeQL (SAST)`
   - `Workflow lint`
   - `PR title`
   - `Terraform check`
   - `Image build / Build and scan`
4. Turn on the rest of the [repo settings](#repo-settings).
5. Rewrite `DEfault_RULES` as the [`main` ruleset](#ruleset-main).
6. Create the [`main-merge-lock` ruleset](#ruleset-main-merge-lock).
7. On the test PR, push a change that turns one check red. The merge button must stay blocked, and a Telegram alert must arrive. Revert it, and squash merge once everything is green. The merge button must offer only squash, and the commit on main must take the PR title.
8. Try `git push origin main` from a local checkout. GitHub must refuse it.

## Repo settings

Settings, General, Pull Requests:

- Allow squash merging only. Turn off merge commits and rebase merging.
- Default squash commit title: pull request title (`PR_TITLE`). `PR title` checks the title because it becomes the commit on main.
- Default squash commit message: pull request description (`PR_BODY`).
- Automatically delete head branches: on.

Settings, Actions, General:

- Require actions to be pinned to a full-length commit SHA: on. zizmor's `Workflow lint` catches an unpinned action on the PR. This setting refuses to run one at all.

Settings, Advanced Security:

- Dependabot alerts: on.
- Dependabot security updates: on. Version updates come from `.github/dependabot.yml` and need no toggle.
- Code scanning default setup: leave off. `ci.yml` runs CodeQL in advanced setup, and the two can't run side by side.

## Ruleset `main`

Settings, Rules, Rulesets. Edit `DEfault_RULES` in place and rename it to `main`.

- Enforcement status: Active.
- Bypass list: empty. Not even the owner skips these rules.
- Target branches: the default branch.

Rules:

- Restrict deletions.
- Require linear history.
- Block force pushes.
- Require a pull request before merging:
  - Required approvals: 0.
  - Dismiss stale pull request approvals when new commits are pushed: on.
  - Require conversation resolution before merging: on.
  - Allowed merge methods: squash only.
- Require status checks to pass:
  - Require branches to be up to date before merging: on. A PR's checks then run on the tree that lands, so two PRs that pass alone can't merge into a main that fails to build. The cost is that each merge makes every other open PR update its branch and rerun CI. A merge queue would batch that, but merge queues need an organization-owned repo, and this one is user-owned. PRs skip the storage tests, so a storage break still shows up only in `main.yml`, after the merge.
  - Add the ten checks from step 3 of the rollout. Pin each one to the GitHub Actions app, integration id `15368`. Then a commit status with the same name from some other source can't satisfy the check.
- Require code scanning results:
  - Tool: CodeQL.
  - Alerts: errors. Security alerts: high or higher.
  - The `CodeQL (SAST)` job stays green with findings, so this rule does the blocking. Trivy isn't listed, because its job fails on its own.

Leave out "Require signed commits". It checks the commits on the PR branch too, so every unsigned commit there blocks the merge. GitHub signs each squash commit it creates, and with restrict updates a squash merge is the only way into main. So main ends up signed without the rule.

Leave out "Require code quality results". GitHub Code Quality is a paid per-committer product, and this personal-account repo has no Code quality settings page. With nothing reporting, the rule would block every PR.

## Ruleset `main-merge-lock`

Create a new ruleset.

- Name: `main-merge-lock`.
- Enforcement status: Active.
- Target branches: the default branch.
- Bypass list: the Repository admin role, in pull requests only mode.

Rules:

- Restrict creations.
- Restrict updates.

Restrict updates with no bypass would stop every merge, the owner's too. A bypass on `main` would fix that, but it would also let the owner skip the required checks. So these two rules live here, where only the admin role gets past them, and only through a PR. Rulesets stack, so that PR still has to pass everything in `main`.

## Ruleset `release-tags`

Pushing a `v*` tag publishes a release, as the `release.yml` section of [docs/ci.md](../ci.md#releaseyml) says. This ruleset makes sure only the admin can push one, and that nobody moves or deletes one afterwards. Create it before the first tag.

Create a new tag ruleset.

- Name: `release-tags`.
- Enforcement status: Active.
- Target tags: include by pattern, `refs/tags/v*`.
- Bypass list: the Repository admin role, in always mode. Tags don't go through PRs, so pull requests only mode would block the admin too.

Rules:

- Restrict creations.
- Restrict updates.
- Restrict deletions.

A tag is never moved or reused, so the admin bypass is for creating tags, not changing them. To check the ruleset, have a collaborator without admin rights push a `v*` tag. GitHub must refuse it.

## GHCR package

The first release creates the `laneway-api` package on GHCR, linked to this repo. GitHub may create it private. The deploy and the weekly rescan pull it without a token, so it must be public.

1. After the first release, open the repo's Packages, `laneway-api`, Package settings.
2. Under Danger Zone, change the visibility to public.
3. Run `docker pull ghcr.io/<owner>/laneway-api@sha256:<digest>` while logged out of GHCR. It must succeed.

GitHub can't make a public package private again.

## Doppler and Telegram

The `notify` section of [docs/ci.md](../ci.md#notify) says what the alert does and which two secrets it reads. Doppler holds them and syncs them to GitHub. The workflow never calls Doppler.

1. Create the bot. In Telegram, message `@BotFather`, send `/newbot` and keep the token it returns.
2. Send `/start` to the bot from the chat that should get alerts. In a group, mention the bot instead, since a bot in privacy mode ignores plain group messages. Then open `https://api.telegram.org/bot<token>/getUpdates` and copy `message.chat.id`.
3. In Doppler, create a project `laneway-api` with a `ci` config. Add `TELEGRAM_BOT_TOKEN` and `TELEGRAM_CHAT_ID` and nothing else. A sync pushes every secret in its config, so anything else added here lands in GitHub too.
4. In the `ci` config, add a GitHub integration sync to `Samwelomwenga/laneway-api`, target Actions secrets.
5. Add a second sync from the same config, target Dependabot secrets.
6. Check that both secrets appear under Settings, Secrets and variables, in Actions and in Dependabot.

Step 7 of the rollout tests it. If no message arrives, check the `notify / Send` job log for the missing-secrets warning.

## Dependabot checks

`.github/dependabot.yml` runs weekly on Mondays.

- After the build PR merges, open Insights, Dependency graph, Dependabot. The config must parse with no errors.
- On the first Monday after that, check the PRs. Packages that match a group arrive in one PR per group: `aspnetcore-efcore`, `fluentvalidation`, `test`, `dotnet-images` and `actions`. `dotnet-images` is the `docker` entry's one group, and holds every base image in the `Dockerfile`. Other NuGet packages, SDK updates, and Terraform provider updates arrive one per PR. Dependabot reads every folder under `terraform/`, so a new root needs no config edit. Each PR passes the required checks.
- Titles start like this:
  - NuGet, grouped or not: `chore:` alone. `include: scope` adds no scope to NuGet titles, so `chore: Bump Supabase.Storage ...` is correct.
  - SDK: `chore(deps):`.
  - Base images and Terraform providers: `chore(deps):`, expected from their entries' settings. Neither has opened a PR yet, so check the first of each.
  - Actions: `ci(deps):`.
- No Dependabot PR may offer a major version of ASP.NET Core, EF Core, Npgsql, the SDK or the base images. Those ignores hold each major until a deliberate retarget PR moves Laneway to the next one.
