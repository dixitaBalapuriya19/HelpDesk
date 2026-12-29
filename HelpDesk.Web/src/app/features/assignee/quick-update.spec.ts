import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Ticket, TicketStatus } from '../../core/models/helpdesk.models';
import { AssigneeDashboardComponent } from './assignee-dashboard.component';
import { permittedActions } from '../../testing/permitted-actions';

describe('AssigneeDashboardComponent quick update', () => {
  const ticket = { id: 't-1', ticketNumber: 'HD-1', status: TicketStatus.InProgress } as Ticket;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AssigneeDashboardComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  function setup() {
    const comp = TestBed.createComponent(AssigneeDashboardComponent).componentInstance;
    comp.openQuick(ticket);
    httpMock.expectOne('/api/tickets/t-1/permitted-actions').flush(
      permittedActions({ allowedStatuses: [TicketStatus.Blocked, TicketStatus.Resolved], canAccessInternalNotes: true })
    );
    return comp;
  }

  it('does nothing until a status or a reply is given', () => {
    const comp = setup();
    comp.saveQuick(ticket);
    httpMock.verify();
  });

  it('keeps the reply and shows the server message when the status change is refused', () => {
    const comp = setup();
    comp.quickReply = 'Checking with payroll';
    comp.quickInternal = true;
    comp.quickStatus = TicketStatus.Resolved;
    comp.saveQuick(ticket);

    const comment = httpMock.expectOne('/api/tickets/t-1/comments');
    expect(comment.request.body).toEqual({ message: 'Checking with payroll', isInternal: true });
    comment.flush({});
    httpMock
      .expectOne('/api/tickets/t-1/status')
      .flush({ message: 'Approval is required.' }, { status: 400, statusText: 'Bad Request' });
    // The ticket may have changed, so what is allowed is read again.
    httpMock.expectOne('/api/tickets/t-1/permitted-actions').flush(permittedActions());

    expect(comp.quickError()).toBe('Approval is required.');
    expect(comp.quickReply).toBe('');
    expect(comp.quickTicket()).toBe(ticket);
    httpMock.verify();
  });
});
