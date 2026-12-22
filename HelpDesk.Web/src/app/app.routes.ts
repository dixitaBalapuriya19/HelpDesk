import { Routes } from '@angular/router';
import { authGuard, dashboardRedirectGuard, roleGuard } from './core/guards/auth.guard';
import { LoginComponent } from './features/auth/login.component';
import { ShellComponent } from './features/layout/shell.component';

// Feature screens are lazy-loaded so the initial bundle only ships login, shell and guards.
export const routes: Routes = [
  { path: 'login', component: LoginComponent },
  {
    path: 'account/forgot-password',
    loadComponent: () =>
      import('./features/auth/forgot-password.component').then((m) => m.ForgotPasswordComponent)
  },
  {
    path: 'account/reset-password',
    loadComponent: () =>
      import('./features/auth/reset-password.component').then((m) => m.ResetPasswordComponent)
  },
  {
    path: 'forgot-password',
    loadComponent: () =>
      import('./features/auth/forgot-password.component').then((m) => m.ForgotPasswordComponent)
  },
  {
    path: 'reset-password',
    loadComponent: () =>
      import('./features/auth/reset-password.component').then((m) => m.ResetPasswordComponent)
  },
  {
    // Outside the shell, so a user with a temporary password sees no navigation.
    path: 'account/password',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/auth/change-password.component').then((m) => m.ChangePasswordComponent)
  },
  {
    path: '',
    component: ShellComponent,
    canActivate: [authGuard],
    children: [
      {
        path: '',
        pathMatch: 'full',
        canActivate: [dashboardRedirectGuard],
        loadComponent: () =>
          import('./features/requester/requester-dashboard.component').then(
            (m) => m.RequesterDashboardComponent
          )
      },
      {
        path: 'requester/dashboard',
        canActivate: [roleGuard(['Requester'])],
        loadComponent: () =>
          import('./features/requester/requester-dashboard.component').then(
            (m) => m.RequesterDashboardComponent
          )
      },
      {
        path: 'assistant',
        canActivate: [roleGuard(['Requester'])],
        loadComponent: () =>
          import('./features/assistant/knowledge-assistant.component').then(
            (m) => m.KnowledgeAssistantComponent
          )
      },
      {
        path: 'tickets',
        loadComponent: () =>
          import('./features/tickets/ticket-list.component').then((m) => m.TicketListComponent)
      },
      {
        path: 'tickets/new',
        canActivate: [roleGuard(['Requester', 'Admin'])],
        loadComponent: () =>
          import('./features/tickets/create-ticket.component').then((m) => m.CreateTicketComponent)
      },
      {
        path: 'tickets/:id',
        loadComponent: () =>
          import('./features/tickets/ticket-detail.component').then(
            (m) => m.TicketDetailComponent
          )
      },
      {
        path: 'notifications',
        loadComponent: () =>
          import('./features/notifications/notifications.component').then(
            (m) => m.NotificationsComponent
          )
      },
      {
        path: 'assignee/dashboard',
        canActivate: [roleGuard(['Assignee'])],
        loadComponent: () =>
          import('./features/assignee/assignee-dashboard.component').then(
            (m) => m.AssigneeDashboardComponent
          )
      },
      {
        path: 'approvals',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/approvals/approvals.component').then((m) => m.ApprovalsComponent)
      },
      {
        path: 'admin',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/admin/admin-dashboard.component').then(
            (m) => m.AdminDashboardComponent
          )
      },
      {
        path: 'admin/reimbursements',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/admin/admin-reimbursements.component').then(
            (m) => m.AdminReimbursementsComponent
          )
      },
      {
        path: 'admin/assignments',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/admin/admin-assignments.component').then(
            (m) => m.AdminAssignmentsComponent
          )
      },
      {
        path: 'admin/availability',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/admin/admin-availability.component').then(
            (m) => m.AdminAvailabilityComponent
          )
      },
      {
        path: 'admin/users',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/admin/admin-users.component').then((m) => m.AdminUsersComponent)
      },
      {
        path: 'admin/categories',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/admin/admin-categories.component').then(
            (m) => m.AdminCategoriesComponent
          )
      },
      {
        path: 'admin/audit',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/admin/admin-audit.component').then((m) => m.AdminAuditComponent)
      },
      {
        path: 'admin/subcategories',
        canActivate: [roleGuard(['Admin'])],
        loadComponent: () =>
          import('./features/admin/admin-subcategories.component').then(
            (m) => m.AdminSubCategoriesComponent
          )
      }
    ]
  },
  { path: '**', redirectTo: '' }
];
