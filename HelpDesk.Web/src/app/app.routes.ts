import { Routes } from '@angular/router';
import { authGuard, dashboardRedirectGuard, roleGuard } from './core/guards/auth.guard';
import { LoginComponent } from './features/auth/login.component';
import { ShellComponent } from './features/layout/shell.component';
import { TicketListComponent } from './features/tickets/ticket-list.component';
import { CreateTicketComponent } from './features/tickets/create-ticket.component';
import { TicketDetailComponent } from './features/tickets/ticket-detail.component';
import { ApprovalsComponent } from './features/approvals/approvals.component';
import { NotificationsComponent } from './features/notifications/notifications.component';
import { AdminDashboardComponent } from './features/admin/admin-dashboard.component';
import { AdminUsersComponent } from './features/admin/admin-users.component';
import { AdminCategoriesComponent } from './features/admin/admin-categories.component';
import { AdminSubCategoriesComponent } from './features/admin/admin-subcategories.component';
import { AdminAvailabilityComponent } from './features/admin/admin-availability.component';
import { AdminAssignmentsComponent } from './features/admin/admin-assignments.component';
import { AssigneeDashboardComponent } from './features/assignee/assignee-dashboard.component';
import { RequesterDashboardComponent } from './features/requester/requester-dashboard.component';
import { KnowledgeAssistantComponent } from './features/assistant/knowledge-assistant.component';

export const routes: Routes = [
  { path: 'login', component: LoginComponent },
  {
    path: '',
    component: ShellComponent,
    canActivate: [authGuard],
    children: [
      {
        path: '',
        pathMatch: 'full',
        canActivate: [dashboardRedirectGuard],
        component: RequesterDashboardComponent
      },
      {
        path: 'requester/dashboard',
        component: RequesterDashboardComponent,
        canActivate: [roleGuard(['Requester'])]
      },
      {
        path: 'assistant',
        component: KnowledgeAssistantComponent,
        canActivate: [roleGuard(['Requester'])]
      },
      { path: 'tickets', component: TicketListComponent },
      {
        path: 'tickets/new',
        component: CreateTicketComponent,
        canActivate: [roleGuard(['Requester', 'Admin'])]
      },
      { path: 'tickets/:id', component: TicketDetailComponent },
      { path: 'notifications', component: NotificationsComponent },
      {
        path: 'assignee/dashboard',
        component: AssigneeDashboardComponent,
        canActivate: [roleGuard(['Assignee'])]
      },
      {
        path: 'approvals',
        component: ApprovalsComponent,
        canActivate: [roleGuard(['Admin'])]
      },
      {
        path: 'admin',
        component: AdminDashboardComponent,
        canActivate: [roleGuard(['Admin'])]
      },
      {
        path: 'admin/assignments',
        component: AdminAssignmentsComponent,
        canActivate: [roleGuard(['Admin'])]
      },
      {
        path: 'admin/availability',
        component: AdminAvailabilityComponent,
        canActivate: [roleGuard(['Admin'])]
      },
      {
        path: 'admin/users',
        component: AdminUsersComponent,
        canActivate: [roleGuard(['Admin'])]
      },
      {
        path: 'admin/categories',
        component: AdminCategoriesComponent,
        canActivate: [roleGuard(['Admin'])]
      },
      {
        path: 'admin/subcategories',
        component: AdminSubCategoriesComponent,
        canActivate: [roleGuard(['Admin'])]
      }
    ]
  },
  { path: '**', redirectTo: '' }
];
