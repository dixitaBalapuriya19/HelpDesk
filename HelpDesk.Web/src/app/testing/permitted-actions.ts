import { PermittedActions } from '../core/models/helpdesk.models';

/** A permitted-actions response for component tests: nothing is allowed unless a test says so. */
export function permittedActions(overrides: Partial<PermittedActions> = {}): PermittedActions {
  return {
    allowedStatuses: [],
    canReopen: false,
    canCreateReimbursement: false,
    canRequestApproval: false,
    canAccessInternalNotes: false,
    ...overrides
  };
}
