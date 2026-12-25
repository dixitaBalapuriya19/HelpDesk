import { flushBackgroundRequests } from '../../testing/background-requests';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { KnowledgeAssistantComponent } from './knowledge-assistant.component';

@Component({ standalone: true, template: '<div>Create Ticket</div>' })
class StubCreateTicketComponent {}

describe('KnowledgeAssistantComponent (Phase 8B)', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [KnowledgeAssistantComponent],
      providers: [
        provideRouter([{ path: 'tickets/new', component: StubCreateTicketComponent }]),
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    flushBackgroundRequests(httpMock);
    httpMock.verify();
  });

  it('sends suggested question, displays grounded answer and source citations', () => {
    const fixture = TestBed.createComponent(KnowledgeAssistantComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    comp.askQuestion(comp.suggestedQuestions[0]);

    const req = httpMock.expectOne('/api/ai/knowledge-assistant/ask');
    expect(req.request.method).toBe('POST');
    expect(req.request.body.question).toBe('How do I raise a support ticket?');
    req.flush({
      answer: 'Open Create Ticket, select Finance & Payroll, and submit your details.',
      canAnswer: true,
      suggestCreateTicket: false,
      citations: [
        {
          articleId: 'kb-raise-ticket',
          title: 'Raising a Support Ticket',
          topic: 'Ticket Creation'
        }
      ]
    });

    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Open Create Ticket, select Finance & Payroll');
    expect(text).toContain('Raising a Support Ticket (Ticket Creation)');
  });

  it('sends bounded conversation history on follow-up and shows Create Ticket CTA on fallback', () => {
    const fixture = TestBed.createComponent(KnowledgeAssistantComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    comp.askQuestion('How can I attach supporting documents?');
    httpMock.expectOne('/api/ai/knowledge-assistant/ask').flush({
      answer: 'You can upload PDF, JPG, PNG, or DOCX files up to 10 MB.',
      canAnswer: true,
      suggestCreateTicket: false,
      citations: [{ articleId: 'kb-attachments', title: 'Attaching Supporting Documents', topic: 'Attachments' }]
    });

    comp.questionInput = 'What is my current salary?';
    comp.submitInput();

    const followUp = httpMock.expectOne('/api/ai/knowledge-assistant/ask');
    expect(followUp.request.body.conversationHistory.length).toBe(2);
    followUp.flush({
      answer: 'I cannot access personal salary records. Please create a ticket.',
      canAnswer: false,
      suggestCreateTicket: true,
      citations: []
    });

    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Create Support Ticket');
  });

  it('handles API errors and clears conversation cleanly', () => {
    const fixture = TestBed.createComponent(KnowledgeAssistantComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    comp.askQuestion('How do I submit a reimbursement request?');
    httpMock
      .expectOne('/api/ai/knowledge-assistant/ask')
      .flush({ message: 'Service unavailable' }, { status: 503, statusText: 'Service Unavailable' });

    fixture.detectChanges();
    expect(comp.error()).toBe('Service unavailable');
    expect(comp.loading()).toBe(false);

    comp.clearConversation();
    fixture.detectChanges();
    expect(comp.messages().length).toBe(0);
    expect(comp.error()).toBeNull();
  });
});
