import { expect, test, type APIRequestContext, type Browser, type BrowserContext, type Page } from '@playwright/test';
import {
  assertLocalBaseUrl,
  checkRoleCredentials,
  checkTicketIds,
  type E2eRole
} from './preflight';

/**
 * Role-based UI access. These tests need dedicated test accounts in the LOCAL database
 * (see e2e/README.md for setup). Credentials come only from environment variables; a suite is
 * skipped when its variables are not set, and fails fast if only partially configured or malformed.
 *
 * Authentication strategy (lockout-safe & artifact-safe):
 * - Each role suite performs AT MOST ONE login request in beforeAll via APIRequestContext
 *   against /api/auth/login (never in beforeEach across 6 tests).
 * - Because passwords are never typed into the DOM during role tests, failed login artifacts
 *   (error-context.md, traces, screenshots) cannot capture password values.
 * - The resulting session is held only in memory (never written to disk).
 * - If that single login attempt fails (401, 429, forced password change, wrong role),
 *   beforeAll throws a sanitized error and stops the entire role suite immediately.
 */

const TOKEN_STORAGE_KEY = 'helpdesk_jwt_token';
const USER_STORAGE_KEY = 'helpdesk_current_user';
const NOT_VISIBLE_MESSAGE = /ticket was not found|ticket could not be loaded/i;

type InMemoryStorageState = {
  cookies: [];
  origins: Array<{
    origin: string;
    localStorage: Array<{ name: string; value: string }>;
  }>;
};

interface AuthResponsePayload {
  accessToken?: string;
  user?: {
    userId?: string;
    email?: string;
    roles?: string[];
    mustChangePassword?: boolean;
  };
}

function getBaseOrigin(): string {
  return assertLocalBaseUrl(process.env['E2E_BASE_URL'] ?? 'http://localhost:4200');
}

/**
 * Authenticates ONCE via POST /api/auth/login and returns an in-memory storageState.
 * Never logs or includes passwords, tokens, or raw error bodies in thrown errors.
 */
async function authenticateOnce(request: APIRequestContext, role: E2eRole): Promise<InMemoryStorageState> {
  const origin = getBaseOrigin();
  const check = checkRoleCredentials(role);
  if (!check.configured || !check.credentials) {
    throw new Error(
      `E2E preflight failed for "${role}": ${check.errors.join(' ') || 'credentials not configured.'}`
    );
  }

  const { email, password, expectedRoleName, emailVar } = check.credentials;
  const response = await request.post(`${origin}/api/auth/login`, {
    data: { email, password },
    headers: { 'Content-Type': 'application/json' }
  });

  if (response.status() !== 200) {
    if (response.status() === 429) {
      throw new Error(
        `Login preflight failed for ${role} (${emailVar}): HTTP 429 (rate limited). Wait before retrying.`
      );
    }
    if (response.status() === 401) {
      throw new Error(
        `Login preflight failed for ${role} (${emailVar}): HTTP 401 (Invalid email or password, or account locked out). Stopped after 1 attempt to prevent lockout.`
      );
    }
    throw new Error(
      `Login preflight failed for ${role} (${emailVar}): HTTP ${response.status()}. Stopped after 1 attempt.`
    );
  }

  const payload = (await response.json()) as AuthResponsePayload;
  if (!payload.accessToken || !payload.user) {
    throw new Error(`Login preflight failed for ${role}: unexpected response shape.`);
  }

  if (payload.user.mustChangePassword) {
    throw new Error(
      `Login preflight failed for ${role} (${emailVar}): account still requires a password change on /account/password.`
    );
  }

  const roles = Array.isArray(payload.user.roles) ? payload.user.roles : [];
  if (!roles.includes(expectedRoleName)) {
    throw new Error(
      `Login preflight failed for ${role} (${emailVar}): expected role "${expectedRoleName}" but account has [${roles.join(', ')}].`
    );
  }

  return {
    cookies: [],
    origins: [
      {
        origin,
        localStorage: [
          { name: TOKEN_STORAGE_KEY, value: payload.accessToken },
          { name: USER_STORAGE_KEY, value: JSON.stringify(payload.user) }
        ]
      }
    ]
  };
}

async function openAuthedPage(browser: Browser, state: InMemoryStorageState): Promise<{ context: BrowserContext; page: Page }> {
  const context = await browser.newContext({ storageState: state });
  const page = await context.newPage();
  return { context, page };
}

function shouldSkipRole(role: E2eRole): boolean {
  const check = checkRoleCredentials(role);
  if (check.configured && check.errors.length > 0) {
    // Partial/malformed credentials must FAIL visibly rather than silently skip.
    return false;
  }
  return !check.configured;
}

test.describe('Requester access', () => {
  test.skip(shouldSkipRole('requester'), 'E2E_REQUESTER_* variables not set');

  let sessionState: InMemoryStorageState;

  test.beforeAll(async ({ request }) => {
    const ticketErrors = checkTicketIds();
    if (ticketErrors.length > 0) {
      throw new Error(`E2E ticket preflight failed: ${ticketErrors.join(' ')}`);
    }
    sessionState = await authenticateOnce(request, 'requester');
  });

  for (const path of ['/admin/users', '/admin/audit', '/admin/reimbursements', '/approvals']) {
    test(`cannot open ${path}`, async ({ browser }) => {
      const { context, page } = await openAuthedPage(browser, sessionState);
      try {
        await page.goto(path);
        await expect(page).not.toHaveURL(new RegExp(`${path}$`));
      } finally {
        await context.close();
      }
    });
  }

  test('can open its own ticket (positive control)', async ({ browser }) => {
    test.skip(!process.env['E2E_OWN_TICKET_ID'], 'E2E_OWN_TICKET_ID not set');
    const { context, page } = await openAuthedPage(browser, sessionState);
    try {
      await page.goto(`/tickets/${process.env['E2E_OWN_TICKET_ID']}`);
      await expect(page.getByText('Loading ticket details...')).toHaveCount(0);
      await expect(page.locator('.alert-error')).toHaveCount(0);
      await expect(page).toHaveURL(new RegExp(`/tickets/${process.env['E2E_OWN_TICKET_ID']}$`));
    } finally {
      await context.close();
    }
  });

  test("cannot open another requester's ticket", async ({ browser }) => {
    test.skip(!process.env['E2E_OTHER_TICKET_ID'], 'E2E_OTHER_TICKET_ID not set');
    const { context, page } = await openAuthedPage(browser, sessionState);
    try {
      await page.goto(`/tickets/${process.env['E2E_OTHER_TICKET_ID']}`);
      await expect(page.getByRole('alert').filter({ hasText: NOT_VISIBLE_MESSAGE })).toBeVisible();
    } finally {
      await context.close();
    }
  });
});

test.describe('Assignee access', () => {
  test.skip(shouldSkipRole('assignee'), 'E2E_ASSIGNEE_* variables not set');

  let sessionState: InMemoryStorageState;

  test.beforeAll(async ({ request }) => {
    const ticketErrors = checkTicketIds();
    if (ticketErrors.length > 0) {
      throw new Error(`E2E ticket preflight failed: ${ticketErrors.join(' ')}`);
    }
    sessionState = await authenticateOnce(request, 'assignee');
  });

  test('can open assignee dashboard', async ({ browser }) => {
    const { context, page } = await openAuthedPage(browser, sessionState);
    try {
      await page.goto('/assignee/dashboard');
      await expect(page).toHaveURL(/\/assignee\/dashboard$/);
      await expect(page.locator('.alert-error')).toHaveCount(0);
    } finally {
      await context.close();
    }
  });

  for (const path of [
    '/admin/users',
    '/admin/audit',
    '/admin/reimbursements',
    '/approvals',
    '/admin/assignments',
    '/tickets/new',
    '/assistant'
  ]) {
    test(`cannot open ${path}`, async ({ browser }) => {
      const { context, page } = await openAuthedPage(browser, sessionState);
      try {
        await page.goto(path);
        await expect(page).not.toHaveURL(new RegExp(`${path}$`));
      } finally {
        await context.close();
      }
    });
  }

  test('cannot open an unassigned ticket', async ({ browser }) => {
    test.skip(!process.env['E2E_OTHER_TICKET_ID'], 'E2E_OTHER_TICKET_ID not set');
    const { context, page } = await openAuthedPage(browser, sessionState);
    try {
      await page.goto(`/tickets/${process.env['E2E_OTHER_TICKET_ID']}`);
      await expect(page.getByRole('alert').filter({ hasText: NOT_VISIBLE_MESSAGE })).toBeVisible();
    } finally {
      await context.close();
    }
  });

  test('can open an assigned ticket (positive control)', async ({ browser }) => {
    test.skip(
      !process.env['E2E_ASSIGNED_TICKET_ID'],
      'E2E_ASSIGNED_TICKET_ID not set — assign a dedicated ticket to the E2E Assignee first'
    );
    const { context, page } = await openAuthedPage(browser, sessionState);
    try {
      await page.goto(`/tickets/${process.env['E2E_ASSIGNED_TICKET_ID']}`);
      await expect(page.getByText('Loading ticket details...')).toHaveCount(0);
      await expect(page.locator('.alert-error')).toHaveCount(0);
      await expect(page).toHaveURL(new RegExp(`/tickets/${process.env['E2E_ASSIGNED_TICKET_ID']}$`));
    } finally {
      await context.close();
    }
  });
});

test.describe('Admin access', () => {
  test.skip(shouldSkipRole('admin'), 'E2E_ADMIN_* variables not set');

  let sessionState: InMemoryStorageState;

  test.beforeAll(async ({ request }) => {
    sessionState = await authenticateOnce(request, 'admin');
  });

  for (const path of ['/admin/users', '/approvals', '/admin/reimbursements', '/admin/audit']) {
    test(`can open ${path}`, async ({ browser }) => {
      const { context, page } = await openAuthedPage(browser, sessionState);
      try {
        await page.goto(path);
        await expect(page).toHaveURL(new RegExp(`${path}$`));
      } finally {
        await context.close();
      }
    });
  }
});
