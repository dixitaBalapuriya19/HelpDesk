import { Component, HostListener, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule, NgTemplateOutlet } from '@angular/common';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Subject, Subscription, debounceTime, distinctUntilChanged, filter, of, switchMap, catchError } from 'rxjs';
import { NotificationItem, Ticket } from '../../core/models/helpdesk.models';
import { AdminService } from '../../core/services/admin.service';
import { AuthService } from '../../core/services/auth.service';
import { NotificationService } from '../../core/services/notification.service';
import { ThemeService } from '../../core/services/theme.service';
import { TicketService } from '../../core/services/ticket.service';
import { ViewerRole, getNotificationTarget } from '../../core/utils/workflow';

export interface NavItem {
  path: string;
  label: string;
  exact: boolean;
  short?: string;
}

interface NavGroup {
  key: string;
  title: string;
  /** Rendered as a drop-down in the masthead. */
  menu?: boolean;
  items: NavItem[];
}

const NAV_STYLE_KEY = 'helpdesk_nav';

const item = (path: string, label: string, short = label): NavItem => ({
  path,
  label,
  short,
  exact: path === '/admin' || path === '/tickets'
});

interface PageContext {
  title: string;
  breadcrumb: string;
}

@Component({
  selector: 'app-shell',
  standalone: true,
  imports: [CommonModule, NgTemplateOutlet, RouterOutlet, RouterLink, RouterLinkActive],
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

  readonly today = new Date();
  readonly sideNav = signal(localStorage.getItem(NAV_STYLE_KEY) === 'side');
  readonly openMenu = signal<string | null>(null);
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

  /** The same groups feed the masthead, side index, phone drawer and tab bar. */
  readonly navGroups = computed<NavGroup[]>(() => {
    this.authService.currentUser();
    if (this.authService.isAdmin()) {
      return [
        { key: 'home', title: '', items: [item('/admin', 'Overview'), item('/tickets', 'All tickets', 'Tickets')] },
        { key: 'finance', title: 'Finance', items: [item('/approvals', 'Approvals'), item('/admin/reimbursements', 'Reimbursements')] },
        { key: 'team', title: 'Team', menu: true, items: [item('/admin/users', 'Users'), item('/admin/assignments', 'Assignments'), item('/admin/availability', 'Availability')] },
        { key: 'setup', title: 'Setup', menu: true, items: [item('/admin/categories', 'Categories'), item('/admin/subcategories', 'Subcategories'), item('/admin/audit', 'Audit log')] }
      ];
    }
    const requests = [item('/requester/dashboard', 'Front page', 'Home'), item('/tickets', 'My tickets', 'Tickets'), item('/assistant', 'Ask the assistant', 'Assistant')];
    if (this.authService.isAssignee()) {
      const desk: NavGroup = { key: 'desk', title: '', items: [item('/assignee/dashboard', 'My desk', 'Desk'), item('/tickets', 'Assigned tickets', 'Tickets')] };
      return this.authService.isRequester()
        ? [desk, { key: 'requests', title: 'Requests', items: [requests[0], requests[2]] }]
        : [desk];
    }
    return this.authService.isRequester() ? [{ key: 'requests', title: '', items: requests }] : [];
  });

  readonly tabItems = computed<NavItem[]>(() => {
    const first = this.navGroups()[0]?.items.slice(0, 2) ?? [];
    return [...first, this.canCreate() ? item('/tickets/new', 'New ticket', 'New') : item('/notifications', 'Notifications', 'Notices')];
  });

  readonly canCreate = computed(() => {
    this.authService.currentUser();
    return this.authService.isAdmin() || this.authService.isRequester();
  });

  readonly crumbs = computed<{ label: string; path?: string }[]>(() => {
    const labels = this.pageContext().breadcrumb.split(' / ').filter(Boolean);
    const home = this.authService.isAdmin() ? '/admin' : this.authService.isAssignee() ? '/assignee/dashboard' : '/requester/dashboard';
    return labels.map((label, i) => ({
      label,
      path: i === labels.length - 1 ? undefined : i === 0 ? home : '/tickets'
    }));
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

  isGroupActive(group: NavGroup): boolean {
    const url = this.currentUrl().split('?')[0];
    return group.items.some((entry) => url.startsWith(entry.path));
  }

  toggleMenu(key: string): void {
    const next = this.openMenu() === key ? null : key;
    this.closeAllDropdowns();
    this.openMenu.set(next);
  }

  toggleNavStyle(): void {
    this.sideNav.update((side) => !side);
    this.sidebarCollapsed.set(false);
    localStorage.setItem(NAV_STYLE_KEY, this.sideNav() ? 'side' : 'masthead');
    this.closeAllDropdowns();
  }

  skipToContent(event: Event): void {
    event.preventDefault();
    document.getElementById('main-content')?.focus();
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
    this.openMenu.set(null);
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
    const home = this.authService.isAdmin() ? 'Overview' : this.authService.isAssignee() ? 'My desk' : 'Front page';
    const list = this.authService.isAdmin() ? 'All tickets' : this.authService.isAssignee() ? 'Assigned tickets' : 'My tickets';
    const page = (title: string, ...trail: string[]): PageContext => ({ title, breadcrumb: [home, ...trail].join(' / ') });

    if (cleanUrl === '/admin' || cleanUrl === '/requester/dashboard' || cleanUrl === '/assignee/dashboard') {
      return { title: home, breadcrumb: home };
    }
    if (cleanUrl === '/tickets') {
      return page(list, list);
    }
    if (cleanUrl === '/tickets/new') {
      return page('New ticket', list, 'New ticket');
    }
    if (cleanUrl.startsWith('/tickets/')) {
      return page('Ticket details', list, 'Ticket details');
    }
    const names: Record<string, string> = {
      '/assistant': 'Ask the assistant',
      '/notifications': 'Notifications',
      '/approvals': 'Approvals',
      '/admin/reimbursements': 'Reimbursements',
      '/admin/assignments': 'Assignments',
      '/admin/availability': 'Availability',
      '/admin/users': 'Users',
      '/admin/categories': 'Categories',
      '/admin/subcategories': 'Subcategories',
      '/admin/audit': 'Audit log'
    };
    const name = names[cleanUrl];
    return name ? page(name, name) : { title: 'HelpDesk', breadcrumb: '' };
  }
}
