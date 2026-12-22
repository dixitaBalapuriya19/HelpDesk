/**
 * Local-only Playwright E2E credential preflight and safe diagnostics.
 * Never prints passwords, tokens, cookies, or authorization headers.
 */

export type E2eRole = 'requester' | 'assignee' | 'admin';

export interface RoleCredentials {
  role: E2eRole;
  expectedRoleName: 'Requester' | 'Assignee' | 'Admin';
  emailVar: string;
  passwordVar: string;
  email: string;
  password: string;
}

export interface CredentialCheck {
  configured: boolean;
  errors: string[];
  credentials?: RoleCredentials;
}

const ROLE_VARS: Record<E2eRole, { emailVar: string; passwordVar: string; expectedRoleName: 'Requester' | 'Assignee' | 'Admin' }> = {
  requester: { emailVar: 'E2E_REQUESTER_EMAIL', passwordVar: 'E2E_REQUESTER_PASSWORD', expectedRoleName: 'Requester' },
  assignee: { emailVar: 'E2E_ASSIGNEE_EMAIL', passwordVar: 'E2E_ASSIGNEE_PASSWORD', expectedRoleName: 'Assignee' },
  admin: { emailVar: 'E2E_ADMIN_EMAIL', passwordVar: 'E2E_ADMIN_PASSWORD', expectedRoleName: 'Admin' }
};

const LOCAL_HOSTS = new Set(['localhost', '127.0.0.1', '::1']);
const UUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export function assertLocalBaseUrl(baseUrl: string): string {
  let parsed: URL;
  try {
    parsed = new URL(baseUrl);
  } catch {
    throw new Error(`Invalid E2E_BASE_URL format: expected a valid local URL.`);
  }
  if (!LOCAL_HOSTS.has(parsed.hostname)) {
    throw new Error(`Refusing to run E2E tests against non-local host: ${parsed.hostname}`);
  }
  return parsed.origin;
}

function hasEdgeWhitespace(value: string): boolean {
  return value.length > 0 && value !== value.trim();
}

function hasControlChars(value: string): boolean {
  return /[\r\n\0\t]/.test(value);
}

/**
 * Validates credentials for a single role without printing or transforming secrets.
 * - If neither variable is set, returns { configured: false, errors: [] }.
 * - If only one is set, or either contains whitespace/control characters, returns descriptive errors.
 */
export function checkRoleCredentials(role: E2eRole, env: NodeJS.ProcessEnv = process.env): CredentialCheck {
  const spec = ROLE_VARS[role];
  const email = env[spec.emailVar];
  const password = env[spec.passwordVar];

  const hasEmail = typeof email === 'string' && email.length > 0;
  const hasPassword = typeof password === 'string' && password.length > 0;

  if (!hasEmail && !hasPassword) {
    return { configured: false, errors: [] };
  }

  const errors: string[] = [];

  if (!hasEmail) {
    errors.push(`${spec.emailVar} is missing while ${spec.passwordVar} is set.`);
  } else {
    if (hasEdgeWhitespace(email) || hasControlChars(email)) {
      errors.push(`${spec.emailVar} contains leading/trailing whitespace or control characters.`);
    } else if (!EMAIL_PATTERN.test(email)) {
      errors.push(`${spec.emailVar} does not look like a valid email address.`);
    }
  }

  if (!hasPassword) {
    errors.push(`${spec.passwordVar} is missing while ${spec.emailVar} is set.`);
  } else {
    if (hasEdgeWhitespace(password)) {
      errors.push(
        `${spec.passwordVar} contains leading/trailing whitespace (length=${password.length}). Re-enter it cleanly without accidental spaces.`
      );
    }
    if (hasControlChars(password)) {
      errors.push(
        `${spec.passwordVar} contains newline/tab/control characters (length=${password.length}).`
      );
    }
  }

  // Ensure different role suites never accidentally share the exact same email.
  if (hasEmail && !errors.some((e) => e.startsWith(spec.emailVar))) {
    const normalized = email.trim().toLowerCase();
    for (const [otherRole, otherSpec] of Object.entries(ROLE_VARS) as Array<[E2eRole, (typeof ROLE_VARS)[E2eRole]]>) {
      if (otherRole === role) continue;
      const otherEmail = env[otherSpec.emailVar];
      if (typeof otherEmail === 'string' && otherEmail.trim().toLowerCase() === normalized) {
        errors.push(`${spec.emailVar} matches ${otherSpec.emailVar}; assign distinct accounts to each role suite.`);
      }
    }
  }

  if (errors.length > 0) {
    return { configured: true, errors };
  }

  return {
    configured: true,
    errors: [],
    credentials: {
      role,
      expectedRoleName: spec.expectedRoleName,
      emailVar: spec.emailVar,
      passwordVar: spec.passwordVar,
      email: email!,
      password: password!
    }
  };
}

export function checkTicketIds(env: NodeJS.ProcessEnv = process.env): string[] {
  const errors: string[] = [];
  const own = env['E2E_OWN_TICKET_ID'];
  const other = env['E2E_OTHER_TICKET_ID'];
  const assigned = env['E2E_ASSIGNED_TICKET_ID'];

  if (own && (!UUID_PATTERN.test(own.trim()) || hasEdgeWhitespace(own))) {
    errors.push('E2E_OWN_TICKET_ID must be a valid UUID without leading/trailing whitespace.');
  }
  if (other && (!UUID_PATTERN.test(other.trim()) || hasEdgeWhitespace(other))) {
    errors.push('E2E_OTHER_TICKET_ID must be a valid UUID without leading/trailing whitespace.');
  }
  if (assigned && (!UUID_PATTERN.test(assigned.trim()) || hasEdgeWhitespace(assigned))) {
    errors.push('E2E_ASSIGNED_TICKET_ID must be a valid UUID without leading/trailing whitespace.');
  }
  if (own && other && own.trim().toLowerCase() === other.trim().toLowerCase()) {
    errors.push('E2E_OWN_TICKET_ID and E2E_OTHER_TICKET_ID must be different tickets owned by different requesters.');
  }
  return errors;
}

/**
 * Formats a secret-free diagnostic summary suitable for console output.
 */
export function formatPreflightSummary(env: NodeJS.ProcessEnv = process.env): { ok: boolean; lines: string[] } {
  const lines: string[] = [];
  let ok = true;

  const baseUrl = env['E2E_BASE_URL'] ?? 'http://localhost:4200';
  try {
    const origin = assertLocalBaseUrl(baseUrl);
    lines.push(`[OK] Base URL: ${origin}`);
  } catch (err) {
    ok = false;
    lines.push(`[FAIL] ${(err as Error).message}`);
  }

  for (const role of ['requester', 'assignee', 'admin'] as E2eRole[]) {
    const spec = ROLE_VARS[role];
    const result = checkRoleCredentials(role, env);
    if (!result.configured) {
      lines.push(`[SKIP] ${role}: ${spec.emailVar} / ${spec.passwordVar} not set`);
      continue;
    }

    const emailSet = !!env[spec.emailVar];
    const pw = env[spec.passwordVar] ?? '';
    const pwInfo = pw
      ? `SET (length=${pw.length}, edgeWhitespace=${hasEdgeWhitespace(pw)}, controlChars=${hasControlChars(pw)})`
      : 'MISSING';

    if (result.errors.length > 0) {
      ok = false;
      lines.push(`[FAIL] ${role}: email=${emailSet ? 'SET' : 'MISSING'}, password=${pwInfo}`);
      for (const e of result.errors) {
        lines.push(`       - ${e}`);
      }
    } else {
      lines.push(`[OK]   ${role}: email=SET, password=${pwInfo}`);
    }
  }

  const ticketErrors = checkTicketIds(env);
  if (ticketErrors.length > 0) {
    ok = false;
    for (const e of ticketErrors) {
      lines.push(`[FAIL] tickets: ${e}`);
    }
  } else {
    lines.push(
      `[OK]   tickets: own=${env['E2E_OWN_TICKET_ID'] ? 'SET' : 'NOT SET'}, other=${env['E2E_OTHER_TICKET_ID'] ? 'SET' : 'NOT SET'}, assigned=${env['E2E_ASSIGNED_TICKET_ID'] ? 'SET' : 'NOT SET'}`
    );
  }

  return { ok, lines };
}
