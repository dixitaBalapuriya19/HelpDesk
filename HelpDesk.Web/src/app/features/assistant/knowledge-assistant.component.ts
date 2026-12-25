import { Component, ElementRef, ViewChild, inject, signal, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  KnowledgeCitation,
  KnowledgeConversationTurn
} from '../../core/models/helpdesk.models';
import { TicketService } from '../../core/services/ticket.service';

export interface AssistantChatMessage {
  id: string;
  role: 'user' | 'assistant';
  text: string;
  canAnswer?: boolean;
  suggestCreateTicket?: boolean;
  citations?: KnowledgeCitation[];
}

import { Ticket, getTicketStatusLabel } from '../../core/models/helpdesk.models';

@Component({
  selector: 'app-knowledge-assistant',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <div class="assistant-shell">
      <div class="page-header">
        <div>
          <h1>Ask the assistant</h1>
          <p class="subtitle">
            Ask questions about HelpDesk tickets, attachments, reimbursements, and payroll support workflows
          </p>
        </div>
        <div class="inline-actions">
          <button
            type="button"
            class="btn btn-outline"
            [disabled]="loading() || messages().length === 0"
            (click)="clearConversation()"
          >
            Clear Conversation
          </button>
          <a routerLink="/tickets/new" class="btn btn-primary">+ New ticket</a>
        </div>
      </div>

      <div class="queue-layout">
      <div class="card assistant-card">
        <div class="assistant-welcome">
          <strong>How I can help:</strong> I answer questions using verified HelpDesk support guides.
          I cannot access personal salary, bank, or tax records or confirm company-specific HR policies.
        </div>

        <div class="assistant-chat-body" #chatBody>
          <div class="assistant-suggestions">
            <div class="assistant-section-label">Suggested questions</div>
            <div class="assistant-chips">
              @for (prompt of suggestedQuestions; track prompt) {
                <button
                  type="button"
                  class="assistant-chip"
                  [disabled]="loading()"
                  (click)="askQuestion(prompt)"
                >
                  {{ prompt }}
                </button>
              }
            </div>
          </div>

          @if (messages().length > 0) {
            <div class="assistant-messages" aria-live="polite">
              @for (msg of messages(); track msg.id) {
                <div
                  class="assistant-msg"
                  [class.assistant-msg-user]="msg.role === 'user'"
                  [class.assistant-msg-bot]="msg.role === 'assistant'"
                >
                  <div class="assistant-msg-role">
                    {{ msg.role === 'user' ? 'You' : 'HelpDesk Assistant' }}
                  </div>
                  <div class="assistant-msg-text">{{ msg.text }}</div>

                  @if (msg.role === 'assistant' && msg.citations && msg.citations.length > 0) {
                    <div class="assistant-citations">
                      <span class="assistant-citations-label">Sources</span>
                      @for (c of msg.citations; track c.articleId) {
                        <span class="pill" [attr.title]="c.topic">{{ c.title }} ({{ c.topic }})</span>
                      }
                    </div>
                  }

                  @if (msg.role === 'assistant' && (msg.suggestCreateTicket || msg.canAnswer === false)) {
                    <div class="assistant-escalation">
                      <span class="meta-text">Need direct help from Finance &amp; Payroll support?</span>
                      <a routerLink="/tickets/new" class="btn btn-primary btn-sm">Create Support Ticket</a>
                    </div>
                  }
                </div>
              }
            </div>
          }

          @if (loading()) {
            <div class="assistant-typing">
              <span class="spinner spinner-sm" aria-hidden="true"></span>
              <span>Finding verified HelpDesk guidance...</span>
            </div>
          }
        </div>

        @if (error()) {
          <div class="alert alert-error" style="margin-bottom: 0;">{{ error() }}</div>
        }

        <form class="assistant-input-bar" (ngSubmit)="submitInput()">
          <input
            type="text"
            name="questionInput"
            [(ngModel)]="questionInput"
            maxlength="1000"
            placeholder="Ask a question about HelpDesk..."
            aria-label="Ask a support question"
            [disabled]="loading()"
          />
          <button
            type="submit"
            class="btn btn-primary"
            [disabled]="loading() || !questionInput.trim()"
          >
            Send
          </button>
        </form>
      </div>

      <aside class="card" aria-label="Your recent tickets">
        <h2>Your recent tickets</h2>
        <p class="meta-text">For your reference. The assistant does not read them.</p>
        @for (t of recentTickets(); track t.id) {
          <a class="side-link" [routerLink]="['/tickets', t.id]">
            <span>{{ t.title }}</span>
            <span class="meta-text">{{ statusLabel(t.status) }}</span>
          </a>
        } @empty {
          <p class="meta-text">No tickets to show.</p>
        }
      </aside>
      </div>
    </div>
  `
})
export class KnowledgeAssistantComponent implements OnInit {
  private readonly ticketService = inject(TicketService);

  @ViewChild('chatBody') private chatBodyRef?: ElementRef<HTMLDivElement>;

  readonly suggestedQuestions = [
    'How do I raise a support ticket?',
    'How do I submit a reimbursement request?',
    'What is the process for checking my ticket status?',
    'How can I attach supporting documents?',
    'What information should I provide when reporting a salary discrepancy?',
    'Where can I find information about tax declarations?'
  ];

  readonly messages = signal<AssistantChatMessage[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  questionInput = '';

  readonly statusLabel = getTicketStatusLabel;
  readonly recentTickets = signal<Ticket[]>([]);

  ngOnInit(): void {
    this.ticketService.getTickets({ page: 1, pageSize: 4 }).subscribe({
      next: (res) => this.recentTickets.set(res.items ?? []),
      error: () => this.recentTickets.set([])
    });
  }

  submitInput(): void {
    const trimmed = this.questionInput.trim();
    if (!trimmed || this.loading()) {
      return;
    }
    this.questionInput = '';
    this.askQuestion(trimmed);
  }

  askQuestion(question: string): void {
    const trimmed = question.trim();
    if (!trimmed || this.loading()) {
      return;
    }

    const history: KnowledgeConversationTurn[] = this.messages()
      .slice(-6)
      .map((m) => ({ role: m.role, content: m.text }));

    this.messages.update((items) => [
      ...items,
      {
        id: `u-${Date.now()}-${items.length}`,
        role: 'user',
        text: trimmed
      }
    ]);

    this.loading.set(true);
    this.error.set(null);
    this.scrollToBottom();

    this.ticketService
      .askKnowledgeAssistant({
        question: trimmed,
        conversationHistory: history.length > 0 ? history : undefined
      })
      .subscribe({
        next: (res) => {
          this.messages.update((items) => [
            ...items,
            {
              id: `a-${Date.now()}-${items.length}`,
              role: 'assistant',
              text: res.answer,
              canAnswer: res.canAnswer,
              suggestCreateTicket: res.suggestCreateTicket,
              citations: res.citations ?? []
            }
          ]);
          this.loading.set(false);
          this.scrollToBottom();
        },
        error: (err) => {
          this.error.set(err?.error?.message ?? 'Unable to reach the Knowledge Assistant right now.');
          this.loading.set(false);
        }
      });
  }

  clearConversation(): void {
    this.messages.set([]);
    this.error.set(null);
  }

  private scrollToBottom(): void {
    setTimeout(() => {
      const el = this.chatBodyRef?.nativeElement;
      if (el) {
        el.scrollTop = el.scrollHeight;
      }
    });
  }
}
