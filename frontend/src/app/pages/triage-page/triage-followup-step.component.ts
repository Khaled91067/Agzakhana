import { CommonModule } from '@angular/common';
import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FollowUpAnswer, SymptomTriageResponse } from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';

@Component({
  selector: 'app-triage-followup-step',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './triage-followup-step.component.html'
})
export class TriageFollowupStepComponent {
  readonly i18n = inject(I18nService);

  readonly result = input.required<SymptomTriageResponse>();
  readonly accumulatedAnswers = input.required<FollowUpAnswer[]>();
  readonly isLoading = input<boolean>(false);

  readonly submitRound = output<FollowUpAnswer[]>();
  readonly skipToFinal = output<void>();
  readonly startOver = output<void>();

  readonly currentRoundSelections = signal<Record<string, string>>({});
  readonly roundNote = signal('');
  readonly validationError = signal(false);

  constructor() {
    effect(() => {
      this.result();
      this.currentRoundSelections.set({});
      this.roundNote.set('');
      this.validationError.set(false);
    });
  }

  selectOption(questionId: string, option: string): void {
    this.currentRoundSelections.update((prev) => ({
      ...prev,
      [questionId]: option
    }));
    if (this.validationError()) {
      this.validationError.set(false);
    }
  }

  onRoundNoteInput(event: Event): void {
    this.roundNote.set((event.target as HTMLInputElement).value);
  }

  onSubmit(event: Event): void {
    event.preventDefault();
    const res = this.result();
    if (!res.needsFollowUp) {
      return;
    }

    const selections = this.currentRoundSelections();
    const allAnswered = res.followUpQuestions.every((q) => !!selections[q.id]?.trim());
    if (!allAnswered) {
      this.validationError.set(true);
      return;
    }

    const note = this.roundNote().trim();
    const roundAnswers: FollowUpAnswer[] = res.followUpQuestions.map((q, idx) => ({
      questionId: q.id,
      questionText: this.i18n.isRtl() ? q.questionAr : q.questionEn,
      selectedAnswer: selections[q.id],
      additionalNote: idx === res.followUpQuestions.length - 1 && note.length > 0 ? note : null
    }));

    this.currentRoundSelections.set({});
    this.roundNote.set('');
    this.validationError.set(false);
    this.submitRound.emit(roundAnswers);
  }
}
