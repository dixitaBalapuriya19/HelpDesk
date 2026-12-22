import { Component, HostListener, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Subject, Subscription, debounceTime, distinctUntilChanged, filter, of, switchMap, catchError } from 'rxjs';
import { NotificationItem, Ticket } from '../../core/models/helpdesk.models';
import { AdminService } from '../../core/services/admin.service';
import { AuthService } from '../../core/services/auth.service';
import { NotificationService } from '../../core/services/notification.service';
import { ThemeService } from '../../core/services/theme.service';
import { TicketService } from '../../core/services/ticket.service';
import { ViewerRole, getNotificationTarget } from '../../core/utils/workflow';

interface PageContext {
  title: string;
  breadcrumb: string;
}

@Component({
  selector: 'app-shell',
  standalone: true,
  imports: [CommonModule, RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './shell.component.html'
})
export class ShellComponent implements OnInit, OnDestroy {
  readonly authService = inject(AuthService);
  readonly notificationService = inject(NotificationService);
  readonly themeService = inject(ThemeService);
  private readonly ticketService = inject(TicketService);
  private readonly adminService = inject(AdminService);
  private readonly router = inject(Router);

  /** Open approval requests, shown as a badge on the Approvals nav item. Admins only; 0 otherwise. */
  readonly pendingApprovalCount = signal(0);

  readonly sidebarCollapsed = signal(false);
  readonly mobileMenuOpen = signal(false);
  readonly currentUrl = signal(this.router.url || '/');

  // Header search state
  readonly searchQuery = signal('');
  readonly searchOpen = signal(false);
  readonly searchLoading = signal(false);
  readonly searchError = signal('');
  readonly searchResults = signal<Ticket[]>([]);
  private readonly searchInput$ = new Subject<string>();

  // Header dropdown states
  readonly notificationsOpen = signal(false);
  readonly notificationsLoading = signal(false);
  readonly notificationsError = signal('');
  readonly recentNotifications = signal<NotificationItem[]>([]);
  readonly profileOpen = signal(false);
  readonly ownAvailability = this.ticketService.ownAvailability;
  readonly availabilityLoading = signal(false);
  readonly availabilitySaving = signal(false);
  readonly availabilityError = signal<string | null>(null);

  private readonly subscriptions = new Subscription();

  readonly userInitials = computed(() => {
    const user = this.authService.currentUser();
    if (!user) {
      return 'HD';
    }
    const first = user.firstName?.trim().charAt(0) ?? '';
    const last = user.lastName?.trim().charAt(0) ?? '';
    return (first + last).toUpperCase() || 'HD';
  });

  readonly pageContext = computed<PageContext>(() => this.resolvePageContext(this.currentUrl()));

  ngOnInit(): void {
    this.notificationService.refreshUnreadCount().subscribe({ error: () => {} });
    if (this.authService.isAssignee()) {
      this.loadOwnAvailability();
    }

    if (this.authService.isAdmin()) {
      this.loadPendingApprovalCount();
    }

    this.subscriptions.add(
      this.router.events
        .pipe(filter((event): event is NavigationEnd => event instanceof NavigationEnd))
        .subscribe((event) => {
          this.currentUrl.set(event.urlAfterRedirects || event.url);
          this.closeAllDropdowns();
          this.closeMobileMenu();
          if (this.authService.isAdmin()) {
            this.loadPendingApprovalCount();
          }
        })
    );

    this.subscriptions.add(
      this.searchInput$
        .pipe(
          debounceTime(250),
          distinctUntilChanged(),
          switchMap((term) => {
            const trimmed = term.trim();
            if (trimmed.length < 2) {
              this.searchLoading.set(false);
              this.searchError.set('');
              this.searchResults.set([]);
              return of(null);
            }

            this.searchLoading.set(true);
            this.searchError.set('');
            this.searchOpen.set(true);

            return this.ticketService.getTickets({ search: trimmed, page: 1, pageSize: 5 }).pipe(
              catchError((err) => {
                this.searchError.set(err?.error?.message ?? 'Unable to search tickets.');
                this.searchResults.set([]);
                this.searchLoading.set(false);
                return of(null);
              })
            );
          })
        )
        .subscribe((response) => {
          if (response) {
            this.searchResults.set(response.items);
            this.searchLoading.set(false);
          }
        })
    );
  }

  ngOnDestroy(): void {
    this.subscriptions.unsubscribe();
  }

  @HostListener('document:click')
  onDocumentClick(): void {
    this.closeAllDropdowns();
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    this.closeAllDropdowns();
    this.closeMobileMenu();
  }

  toggleSidebar(): void {
    this.sidebarCollapsed.update((collapsed) => !collapsed);
  }

  toggleMobileMenu(): void {
    this.mobileMenuOpen.update((open) => !open);
  }

  closeMobileMenu(): void {
    this.mobileMenuOpen.set(false);
  }

  onSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.searchQuery.set(value);
    if (value.trim().length < 2) {
      this.searchOpen.set(false);
      this.searchResults.set([]);
      this.searchError.set('');
    } else {
      this.searchOpen.set(true);
      this.notificationsOpen.set(false);
      this.profileOpen.set(false);
    }
    this.searchInput$.next(value);
  }

  onSearchFocus(): void {
    if (this.searchQuery().trim().length >= 2) {
      this.searchOpen.set(true);
      this.notificationsOpen.set(false);
      this.profileOpen.set(false);
    }
  }

  onSearchEnter(): void {
    const first = this.searchResults()[0];
    const query = this.searchQuery().trim();
    if (first) {
      this.selectSearchResult(first.id);
    } else if (query.length > 0) {
      this.closeAllDropdowns();
      void this.router.navigate(['/tickets'], { queryParams: { search: query } });
    }
  }

  selectSearchResult(ticketId: string): void {
    this.closeAllDropdowns();
    this.searchQuery.set('');
    this.searchResults.set([]);
    void this.router.navigate(['/tickets', ticketId]);
  }

  toggleNotificationsDropdown(): void {
    const next = !this.notificationsOpen();
    this.closeAllDropdowns();
    this.notificationsOpen.set(next);

    if (next) {
      this.loadRecentNotifications();
    }
  }

  openNotification(notification: NotificationItem): void {
    const navigateToTarget = () => {
      this.closeAllDropdowns();
      void this.router.navigate(getNotificationTarget(notification, this.currentRole()));
    };

    if (!notification.isRead) {
      this.notificationService.markRead(notification.id).subscribe({
        next: () => {
          this.recentNotifications.update((items) =>
            items.map((item) => (item.id === notification.id ? { ...item, isRead: true } : item))
          );
          navigateToTarget();
        },
        error: () => navigateToTarget()
      });
    } else {
      navigateToTarget();
    }
  }

  markAllNotificationsRead(): void {
    this.notificationService.markAllRead().subscribe({
      next: () => {
        this.recentNotifications.update((items) => items.map((item) => ({ ...item, isRead: true })));
      },
      error: () => {}
    });
  }

  toggleProfileDropdown(): void {
    const next = !this.profileOpen();
    this.closeAllDropdowns();
    this.profileOpen.set(next);
    if (next && this.authService.isAssignee() && !this.availabilitySaving()) {
      this.loadOwnAvailability();
    }
  }

  setOwnAvailability(isAvailable: boolean): void {
    if (this.availabilitySaving() || this.availabilityLoading()) {
      return;
    }
    const current = this.ownAvailability();
    if (current && current.isAvailable === isAvailable) {
      return;
    }

    this.availabilitySaving.set(true);
    this.availabilityError.set(null);

    this.ticketService.updateOwnAvailability(isAvailable).subscribe({
      next: () => {
        this.availabilitySaving.set(false);
      },
      error: (err) => {
        this.availabilitySaving.set(false);
        this.availabilityError.set(err?.error?.message ?? 'Failed to update availability.');
      }
    });
  }

  private loadOwnAvailability(): void {
    if (this.availabilityLoading()) {
      return;
    }
    this.availabilityLoading.set(true);
    this.availabilityError.set(null);

    this.ticketService.getOwnAvailability().subscribe({
      next: () => {
        this.availabilityLoading.set(false);
      },
      error: (err) => {
        this.availabilityLoading.set(false);
        this.availabilityError.set(err?.error?.message ?? 'Unable to load availability status.');
      }
    });
  }

  closeAllDropdowns(): void {
    this.searchOpen.set(false);
    this.notificationsOpen.set(false);
    this.profileOpen.set(false);
  }

  logout(): void {
    this.closeAllDropdowns();
    this.closeMobileMenu();
    this.ticketService.clearOwnAvailability();
    this.authService.logout(false);
    void this.router.navigate(['/login']);
  }

  /** The viewer's primary role for workflow routing and indicators, or null when signed out. */
  currentRole(): ViewerRole | null {
    if (this.authService.isAdmin()) {
      return 'Admin';
    }
    if (this.authService.isAssignee()) {
      return 'Assignee';
    }
    if (this.authService.isRequester()) {
      return 'Requester';
    }
    return null;
  }

  private loadPendingApprovalCount(): void {
    // Only the total is needed, so ask for a single row.
    this.adminService.getPendingApprovals(1, 1).subscribe({
      next: (res) => this.pendingApprovalCount.set(res.totalCount ?? 0),
      error: () => this.pendingApprovalCount.set(0)
    });
  }

  private loadRecentNotifications(): void {
    this.notificationsLoading.set(true);
    this.notificationsError.set('');

    this.notificationService.getNotifications(1, 5).subscribe({
      next: (res) => {
        this.recentNotifications.set(res.items);
        this.notificationsLoading.set(false);
      },
      error: (err) => {
        this.notificationsError.set(err?.error?.message ?? 'Unable to load notifications.');
        this.notificationsLoading.set(false);
      }
    });
  }

  private resolvePageContext(url: string): PageContext {
    const cleanUrl = url.split('?')[0];

    if (cleanUrl.startsWith('/requester/dashboard')) {
      return { title: 'Dashboard', breadcrumb: 'Workspace / Dashboard' };
    }
    if (cleanUrl.startsWith('/assistant')) {
      return { title: 'Knowledge Assistant', breadcrumb: 'Workspace / AI Assistant' };
    }
    if (cleanUrl.startsWith('/assignee/dashboard')) {
      return { title: 'Dashboard', breadcrumb: 'Ticket Management / Dashboard' };
    }
    if (cleanUrl === '/admin') {
      return { title: 'Admin Dashboard', breadcrumb: 'Overview / Dashboard' };
    }
    if (cleanUrl.startsWith('/admin/assignments')) {
      return { title: 'Assignments', breadcrumb: 'Operations / Assignments' };
    }
    if (cleanUrl.startsWith('/admin/availability')) {
      return { title: 'Assignee Availability', breadcrumb: 'Operations / Assignee Availability' };
    }
    if (cleanUrl.startsWith('/admin/users')) {
      return { title: 'User Management', breadcrumb: 'Management / User Management' };
    }
    if (cleanUrl.startsWith('/admin/categories')) {
      return { title: 'Categories', breadcrumb: 'Management / Categories' };
    }
    if (cleanUrl.startsWith('/admin/reimbursements')) {
      return { title: 'Reimbursements', breadcrumb: 'Operations / Reimbursements' };
    }
    if (cleanUrl.startsWith('/admin/audit')) {
      return { title: 'Audit Log', breadcrumb: 'Management / Audit Log' };
    }
    if (cleanUrl.startsWith('/admin/subcategories')) {
      return { title: 'Subcategories', breadcrumb: 'Management / Subcategories' };
    }
    if (cleanUrl.startsWith('/approvals')) {
      return { title: 'Reimbursement Approvals', breadcrumb: 'Operations / Reimbursement Approvals' };
    }
    if (cleanUrl === '/tickets/new') {
      return { title: 'Create Ticket', breadcrumb: 'Tickets / Create Ticket' };
    }
    if (cleanUrl.startsWith('/tickets/')) {
      return { title: 'Ticket Details', breadcrumb: 'Tickets / Details' };
    }
    if (cleanUrl === '/tickets') {
      const label = this.authService.isAdmin()
        ? 'All Tickets'
        : this.authService.isAssignee()
          ? 'Assigned Tickets'
          : 'My Tickets';
      return { title: label, breadcrumb: label };
    }
    if (cleanUrl.startsWith('/notifications')) {
      return { title: 'Notifications', breadcrumb: 'Activity / Notifications' };
    }
    return { title: 'HelpDesk', breadcrumb: '' };
  }
}
