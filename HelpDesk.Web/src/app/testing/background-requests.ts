import { HttpTestingController } from '@angular/common/http/testing';

/**
 * Exact URLs of the requests screens send on their own, without a test asking for them:
 * - the pending-approval badge in the shell and the queue on the admin overview,
 * - the recent activity on the requester dashboard,
 * - the approval history staff load on ticket details,
 * - the requester and assignee option lists on the admin ticket list.
 * Each URL is matched exactly, including its query string, so any other request stays open and fails `verify()`.
 */
const BACKGROUND_URLS = [
  '/api/approvals/pending?page=1&pageSize=1',
  '/api/tickets?page=1&pageSize=4',
  '/api/approvals/pending?page=1&pageSize=5',
  '/api/notifications?page=1&pageSize=3',
  '/api/users?page=1&pageSize=100&role=Requester&isActive=true',
  '/api/users?page=1&pageSize=100&role=Assignee&isActive=true'
];

const TICKET_APPROVALS = /^\/api\/tickets\/[^/]+\/approvals\?page=1&pageSize=20$/;

/**
 * Answers only the known background requests. Call from `afterEach` before `httpMock.verify()`.
 */
export function flushBackgroundRequests(httpMock: HttpTestingController): void {
  const emptyPage = { items: [], page: 1, pageSize: 1, totalCount: 0, totalPages: 0 };
  for (const url of BACKGROUND_URLS) {
    httpMock.match(url).forEach((req) => req.flush(emptyPage));
  }
  httpMock
    .match((req) => TICKET_APPROVALS.test(req.urlWithParams))
    .filter((req) => !req.cancelled)
    .forEach((req) => req.flush(emptyPage));
}
