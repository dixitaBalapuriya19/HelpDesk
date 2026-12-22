import { HttpTestingController } from '@angular/common/http/testing';

/**
 * Exact URLs of the requests the shell and the admin ticket list send on their own, without a test asking for them:
 * - the pending-approval badge in the shell (admins only), and
 * - the requester and assignee option lists on the admin ticket list.
 * Each URL is matched exactly, including its query string, so any other request stays open and fails `verify()`.
 */
const BACKGROUND_URLS = [
  '/api/approvals/pending?page=1&pageSize=1',
  '/api/users?page=1&pageSize=100&role=Requester&isActive=true',
  '/api/users?page=1&pageSize=100&role=Assignee&isActive=true'
];

/**
 * Answers only the known background requests. Call from `afterEach` before `httpMock.verify()`.
 */
export function flushBackgroundRequests(httpMock: HttpTestingController): void {
  const emptyPage = { items: [], page: 1, pageSize: 1, totalCount: 0, totalPages: 0 };
  for (const url of BACKGROUND_URLS) {
    httpMock.match(url).forEach((req) => req.flush(emptyPage));
  }
}
