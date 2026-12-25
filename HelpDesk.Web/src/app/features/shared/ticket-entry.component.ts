import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Ticket, getTicketStatusCssClass, getTicketStatusLabel } from '../../core/models/helpdesk.models';
import { ProgressTrackComponent } from './progress-track.component';

/** One request as a requester reads it: date, headline, progress and status. */
@Component({
  selector: 'app-ticket-entry',
  standalone: true,
  imports: [CommonModule, RouterLink, ProgressTrackComponent],
  template: `
    <a class="entry" [routerLink]="['/tickets', ticket.id]">
      <span class="entry-date"><b>{{ ticket.createdAtUtc | date: 'dd' }}</b>{{ ticket.createdAtUtc | date: 'MMM' }}</span>
      <span class="entry-story">
        <h3>{{ ticket.title }}</h3>
        <p>
          <span class="mono">{{ ticket.ticketNumber }}</span>. {{ ticket.subCategoryName }}.
          {{ ticket.assigneeName ? 'With ' + ticket.assigneeName : 'Not yet assigned' }}.
          Updated {{ (ticket.updatedAtUtc || ticket.createdAtUtc) | date: 'mediumDate' }}.
        </p>
        <app-progress-track [ticket]="ticket" />
      </span>
      <span class="pill" [ngClass]="statusCssClass(ticket.status)">{{ statusLabel(ticket.status) }}</span>
    </a>
  `
})
export class TicketEntryComponent {
  @Input({ required: true }) ticket!: Ticket;

  readonly statusLabel = getTicketStatusLabel;
  readonly statusCssClass = getTicketStatusCssClass;
}
