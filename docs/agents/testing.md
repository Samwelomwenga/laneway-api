# Writing tests

The house rules for new tests. They exist because the suite grew to about 1,100 tests, 95% of them HTTP tests with their own host and database, and stopped fitting in CI.

## Pick the layer first

Every new test names its layer in the PR body.

- Pure. A plain class with no base type, testing a rule or a parser directly. `AbilityRuleTests` is the model. It runs in milliseconds.
- HTTP. Derives from `ApiTests` and calls the API against a real Postgres. Each one costs a host boot and a database, so it needs a reason. Good reasons are routing, binding, a status code, or a write that only the full stack shows.

Prefer the lowest layer that can fail for the bug you care about. When a rule runs behind an endpoint, test the rule as a pure test and keep one HTTP test that proves the endpoint uses it.

## Budget

A change that adds more than 5 HTTP tests says why in the PR body. Pure tests don't count.

Extend an existing test or add a row to an existing `[Theory]` before you write a new test that differs only in its input.

## Every new test fails first

Run the new test before the change that makes it pass, and see it fail for the reason you expect. A test that has never failed may not be able to.

## Leave existing tests alone

Don't edit or delete an existing test to make your change pass. If an old expectation is wrong, change it in its own commit and name the test and the reason in the PR body.

## Must test

- Authorization. Add a row to the matching `*AccessTests` class, which runs the route once for every kind of caller against `AccessExpectations`. Don't write separate 401, 403 or 404 tests for a new endpoint. ADR 0007 puts authorization in hand-written service code, so no framework layer checks it for us.
- Writes and deletes of data.
- Caps and limits.
- Migrations that change existing data.

## Never test

- The shape of a DTO or a JSON body for its own sake.
- Framework behaviour: JwtBearer rejecting a token, model binding, ASP.NET routing defaults.
- That a method was called. Assert on what the API returns or what the database holds.
- Anything on EF Core's in-memory provider or SQLite. Tests run on Postgres.

## No sleeps

Don't use `Task.Delay` or `Thread.Sleep` to wait in a test. Move time with `Time`, the `FakeTimeProvider` on `ApiTests`.

## Storage and telemetry

A test that uploads, downloads or copies a file object needs `[Trait("Category", "Storage")]`. PRs skip those tests, and main runs them.

A class that reads OpenTelemetry spans or metrics needs `[Collection(TelemetryCollection.Name)]`, so it runs alone. Every other class runs in parallel with no collection.

## Running one area

The full suite takes about five minutes. While you work, run the class you touched:

```sh
DOTNET_USE_POLLING_FILE_WATCHER=1 dotnet test Laneway.Api.sln --filter "FullyQualifiedName~CardCopyTests"
```
