import { Component, Input } from '@angular/core';
import { TicketStatus, getTicketStatusLabel } from '../../core/models/helpdesk.models';
import { ProgressStep, progressSteps } from '../../core/utils/progress';

@Component({
  selector: 'app-progress-track',
  standalone: true,
  template: `
    <span class="track" role="img" [attr.aria-label]="label">
      @for (step of steps; track $index) {
        <span [class]="step.state">{{ step.label }}</span>
      }
    </span>
  `
})
export class ProgressTrackComponent {
  steps: ProgressStep[] = [];
  label = '';

  @Input({ required: true }) set ticket(value: { status: TicketStatus; subCategoryName?: string | null }) {
    this.steps = progressSteps(value);
    this.label = `Progress: ${getTicketStatusLabel(value.status)}`;
  }
}
