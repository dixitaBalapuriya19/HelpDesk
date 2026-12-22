# End-to-End Tests (Playwright)

## What runs without setup

`npm run e2e` always runs the anonymous tests (`unauthenticated.spec.ts`): protected routes redirect to `/login`,
the login form has labelled fields, and a failed sign-in shows the generic error. They need only the local API
(`http://localhost:5129`, the target in `proxy.conf.json`) and the Angular dev server, which Playwright starts itself.

## What needs dedicated test accounts

`roles.spec.ts` covers requester, assignee and admin access in the UI. Each suite is skipped unless its
variables are set. A skipped test is reported as skipped, not passed. Nothing in the suite creates, edits or
deletes users, and the suite never falls back to invented credentials.

| Variable | Meaning |
|---|---|
| `E2E_REQUESTER_EMAIL`, `E2E_REQUESTER_PASSWORD` | A requester (Requester A). Enables the requester suite. |
| `E2E_OWN_TICKET_ID` | A ticket owned by Requester A. Positive control: the owner can open it. |
| `E2E_OTHER_TICKET_ID` | A ticket owned by a different requester (Requester B). |
| `E2E_ASSIGNEE_EMAIL`, `E2E_ASSIGNEE_PASSWORD` | An assignee. Enables the assignee suite. |
| `E2E_ASSIGNED_TICKET_ID` | Optional. A ticket assigned to the E2E Assignee (UUID). Enables the assigned-ticket positive control test; skipped if unset. |
| `E2E_ADMIN_EMAIL`, `E2E_ADMIN_PASSWORD` | An admin. Enables the admin suite. |
| `E2E_BASE_URL` | Optional. Defaults to `http://localhost:4200`. Keep it local. |

## Creating the accounts (local database only)

1. Start the API in Development with the bootstrap admin configured in user secrets (see the root README). Sign in
   as that admin at `http://localhost:4200/login`.
2. On the Users page, create: Requester A, Requester B, an Assignee, and (optionally) a second admin. Use
   strong temporary passwords that you store in your password manager, not in the repository.
3. **Each new account must change its temporary password before the tests can use it.** The API blocks every
   endpoint except password change until the user chooses a new password. Sign in once with each account in a browser,
   complete the change-password screen, then sign out. Otherwise the role tests will stop on that screen.
4. As Requester A, create a ticket. Note its ID from the URL. Set it as `E2E_OWN_TICKET_ID`.
5. As Requester B, create a ticket. Note its ID. Set it as `E2E_OTHER_TICKET_ID`.
6. Assign Requester A's and Requester B's emails, passwords and ticket IDs to the variables in the table above.
   On PowerShell, for example: `$env:E2E_REQUESTER_EMAIL = '<email>'`. Do not write them into any file.

Only set these variables in your own shell. Do not point them at a hosted or shared environment.

## Running

```bash
cd HelpDesk.Web
npm ci
npx playwright install chromium
npm run e2e                 # all suites; role suites run only when their variables are set
```

To see which tests were skipped and why, read the list reporter output: each skip names the missing variable.

## Known limits

- The role suite checks UI routing and visible messages. It does not replace the backend authorization matrix
  (`HelpDesk.Tests/AuthorizationMatrixHttpTests.cs`), which is the enforcement check.
- Test runs create no data themselves, so repeat runs are safe. Creating tickets or comments is out of scope.
