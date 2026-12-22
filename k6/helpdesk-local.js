// Local-only k6 load script for the Help Desk API.
//
// Run from the repository root (k6 is installed via: winget install GrafanaLabs.k6):
//   k6 run -e BASE_URL=http://localhost:5129 -e VUS=10 -e DURATION=60s k6/helpdesk-local.js
//
// What is measured:
//   - Authenticated scenarios (the application work) run only when test credentials are supplied through
//     environment variables. Never hardcode them:
//       K6_REQUESTER_EMAIL / K6_REQUESTER_PASSWORD   ticket list, filtered list, ticket detail, notifications
//       K6_ADMIN_EMAIL / K6_ADMIN_PASSWORD           overview, ticket trends and reimbursement analytics
//       (login_burst also needs K6_REQUESTER_*; it measures the login endpoint itself)
//   - Anonymous probes (health and the 401 gate) run every time. They measure rejection paths, so they are
//     tagged "probe" and have no latency threshold. They show that the server rejects anonymous requests quickly;
//     they say nothing about application performance.
//
// Rate limits: the server limits requests per client IP. Authenticated requests that receive 429 are counted in
// app_rate_limited, and that counter has a threshold of zero, so a run that was throttled fails instead of
// reporting misleading latency. Raise the limits only for your own local API process (see the README).
//
// The script refuses any base URL that is not localhost, so it cannot target hosted or production services.

import http from 'k6/http';
import { check, group, sleep } from 'k6';
import { Counter } from 'k6/metrics';

// Authenticated application requests answered with 429. Must stay at zero for a valid run.
const appRateLimited = new Counter('app_rate_limited');
// Rejections by the login limiter during the login_burst scenario. Reported, not a failure, because that
// scenario exists to exercise the limiter.
const loginRateLimited = new Counter('login_rate_limited');
// Anonymous probes answered with 429. Informational only.
const probeRateLimited = new Counter('probe_rate_limited');

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5129';
const LOCAL_HOSTS = ['http://localhost', 'http://127.0.0.1', 'https://localhost', 'https://127.0.0.1'];

if (!LOCAL_HOSTS.some((h) => BASE_URL === h || BASE_URL.startsWith(h + ':') || BASE_URL.startsWith(h + '/'))) {
  throw new Error(`Refusing to load-test a non-local host: ${BASE_URL}`);
}

const VUS = Number(__ENV.VUS || 5);
const DURATION = __ENV.DURATION || '30s';
const JSON_HEADERS = { 'Content-Type': 'application/json' };

function hasCredentials(role) {
  return !!(__ENV[`K6_${role}_EMAIL`] && __ENV[`K6_${role}_PASSWORD`]);
}

const HAS_REQUESTER = hasCredentials('REQUESTER');
const HAS_ADMIN = hasCredentials('ADMIN');

export const options = {
  scenarios: {
    probes: {
      executor: 'constant-vus',
      vus: 2,
      duration: DURATION,
      exec: 'anonymousProbes',
    },
    ...(HAS_REQUESTER
      ? {
          requester_reads: {
            executor: 'constant-vus',
            vus: VUS,
            duration: DURATION,
            exec: 'requesterReads',
          },
          login_burst: {
            executor: 'constant-arrival-rate',
            rate: 2,
            timeUnit: '1s',
            duration: DURATION,
            preAllocatedVUs: 4,
            exec: 'loginOnly',
          },
        }
      : {}),
    ...(HAS_ADMIN
      ? {
          admin_analytics: {
            executor: 'constant-vus',
            vus: Math.max(1, Math.floor(VUS / 2)),
            duration: DURATION,
            exec: 'adminAnalytics',
          },
        }
      : {}),
  },
  thresholds: {
    // Application requests: errors, latency, and no throttling.
    'http_req_failed{group:::read}': ['rate<0.01'],
    'http_req_failed{group:::analytics}': ['rate<0.01'],
    'http_req_duration{group:::read}': ['p(95)<800'],
    'http_req_duration{group:::analytics}': ['p(95)<1500'],
    app_rate_limited: ['count==0'],
    // Checks must pass for every application request.
    checks: ['rate>0.99'],
  },
};

function login(role) {
  return http.post(
    `${BASE_URL}/api/auth/login`,
    JSON.stringify({ email: __ENV[`K6_${role}_EMAIL`], password: __ENV[`K6_${role}_PASSWORD`] }),
    { headers: JSON_HEADERS, tags: { group: 'login' } },
  );
}

// Each VU signs in once in setup() and reuses the token. The login endpoint is measured by login_burst.
export function setup() {
  const tokens = { requester: null, admin: null };
  if (HAS_REQUESTER) {
    const res = login('REQUESTER');
    check(res, { 'setup: requester login is 200': (r) => r.status === 200 });
    tokens.requester = res.status === 200 ? res.json('accessToken') : null;
  }
  if (HAS_ADMIN) {
    const res = login('ADMIN');
    check(res, { 'setup: admin login is 200': (r) => r.status === 200 });
    tokens.admin = res.status === 200 ? res.json('accessToken') : null;
  }
  if ((HAS_REQUESTER && !tokens.requester) || (HAS_ADMIN && !tokens.admin)) {
    throw new Error('Authentication failed in setup; check the K6_* credentials. The run was aborted.');
  }
  return tokens;
}

function authHeaders(token) {
  return { headers: { Authorization: `Bearer ${token}`, ...JSON_HEADERS } };
}

// Authenticated GET that records throttling separately from ordinary failures.
// The group tag comes from the enclosing group() block (for example "::read"), which the thresholds select on.
// Setting a "group" tag here would override it, so none is set.
function getAuthed(url, token) {
  const res = http.get(url, authHeaders(token));
  if (res.status === 429) {
    appRateLimited.add(1);
  }
  return res;
}

export function anonymousProbes() {
  group('probe health', () => {
    const res = http.get(`${BASE_URL}/api/health`, {
      tags: { group: 'probe' },
      responseCallback: http.expectedStatuses(200, 429),
    });
    check(res, { 'health answers 200 (or 429 when throttled)': (r) => r.status === 200 || r.status === 429 });
    if (res.status === 429) probeRateLimited.add(1);
  });

  // Anonymous requests must be rejected with 401. The reports policy and the global limiter run before
  // authentication, so under load they may answer 429 instead; that is recorded as a probe rejection.
  group('probe auth gate', () => {
    for (const path of ['/api/tickets', '/api/notifications', '/api/admin/reports/overview']) {
      const res = http.get(`${BASE_URL}${path}`, {
        tags: { group: 'probe' },
        responseCallback: http.expectedStatuses(401, 429),
      });
      check(res, { [`${path} rejects anonymous (401, or 429 when throttled)`]: (r) => r.status === 401 || r.status === 429 });
      if (res.status === 429) probeRateLimited.add(1);
    }
  });
  sleep(1);
}

export function requesterReads(data) {
  if (!data.requester) return;

  group('read', () => {
    const list = getAuthed(`${BASE_URL}/api/tickets?page=1&pageSize=20`, data.requester);
    check(list, {
      'ticket list is 200': (r) => r.status === 200,
      'ticket list has an items array': (r) => Array.isArray(r.json('items')),
    });

    const firstId = list.status === 200 ? list.json('items.0.id') : null;
    if (firstId) {
      const detail = getAuthed(`${BASE_URL}/api/tickets/${firstId}`, data.requester);
      check(detail, {
        'ticket detail is 200': (r) => r.status === 200,
        'ticket detail returns the requested id': (r) => r.json('id') === firstId,
      });
    }

    const filtered = getAuthed(`${BASE_URL}/api/tickets?page=1&pageSize=20&status=1&priority=2`, data.requester);
    check(filtered, { 'filtered ticket list is 200': (r) => r.status === 200 });

    const unread = getAuthed(`${BASE_URL}/api/notifications/unread-count`, data.requester);
    check(unread, { 'unread count is 200': (r) => r.status === 200 });

    const notifications = getAuthed(`${BASE_URL}/api/notifications?page=1&pageSize=10`, data.requester);
    check(notifications, { 'notifications list is 200': (r) => r.status === 200 });
  });
  sleep(1);
}

export function adminAnalytics(data) {
  if (!data.admin) return;
  const to = new Date().toISOString();
  const from = new Date(Date.now() - 30 * 24 * 3600 * 1000).toISOString();
  const range = `fromUtc=${encodeURIComponent(from)}&toUtc=${encodeURIComponent(to)}`;

  group('analytics', () => {
    const overview = getAuthed(`${BASE_URL}/api/admin/reports/overview?${range}`, data.admin);
    check(overview, {
      'overview is 200': (r) => r.status === 200,
      'overview has totalTickets': (r) => typeof r.json('totalTickets') === 'number',
    });

    const trends = getAuthed(`${BASE_URL}/api/admin/reports/ticket-trends?${range}`, data.admin);
    check(trends, {
      'ticket trends is 200': (r) => r.status === 200,
      'ticket trends has a points array': (r) => Array.isArray(r.json('points')),
    });

    const reimbursements = getAuthed(`${BASE_URL}/api/admin/reports/reimbursements?${range}`, data.admin);
    check(reimbursements, { 'reimbursement summary is 200': (r) => r.status === 200 });
  });
  sleep(1);
}

export function loginOnly() {
  const res = login('REQUESTER');
  if (res.status === 429) {
    loginRateLimited.add(1);
    return;
  }
  check(res, { 'login_burst: login is 200': (r) => r.status === 200 });
}
