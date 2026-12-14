import { CommonModule } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { TranslationKey } from '../../core/i18n/translations';
import {
  SymptomTriageResponse,
  TriageConfidenceLevel,
  TriageUrgencyLevel
} from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';

@Component({
  selector: 'app-triage-result-view',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './triage-result-view.component.html'
})
export class TriageResultViewComponent {
  readonly i18n = inject(I18nService);

  readonly result = input.required<SymptomTriageResponse>();
  readonly startOver = output<void>();

  readonly checkedQuestions = signal<Record<number, boolean>>({});

  constructor() {
    effect(() => {
      this.result();
      this.checkedQuestions.set({});
    });
  }

  readonly primarySpecialty = computed(() => {
    const res = this.result();
    return this.i18n.pickName(res.primarySpecialtyEn, res.primarySpecialtyAr);
  });

  readonly secondarySpecialty = computed(() => {
    const res = this.result();
    if (!res.secondarySpecialtyEn && !res.secondarySpecialtyAr) {
      return null;
    }
    return this.i18n.pickName(res.secondarySpecialtyEn, res.secondarySpecialtyAr);
  });

  readonly activeReasoning = computed(() => {
    const res = this.result();
    return this.i18n.pickText(res.reasoningEn, res.reasoningAr);
  });

  readonly activeRedFlagWarning = computed(() => {
    const res = this.result();
    return this.i18n.pickText(res.redFlagWarningEn, res.redFlagWarningAr) || null;
  });

  readonly activeMatchedRule = computed(() => {
    const res = this.result();
    return this.i18n.pickText(res.matchedRiskRuleEn, res.matchedRiskRuleAr) || null;
  });

  readonly activeConsiderations = computed<string[]>(() => {
    const res = this.result();
    return this.i18n.isRtl()
      ? (res.possibleConsiderationsAr.length > 0 ? res.possibleConsiderationsAr : res.possibleConsiderationsEn)
      : (res.possibleConsiderationsEn.length > 0 ? res.possibleConsiderationsEn : res.possibleConsiderationsAr);
  });

  readonly activeQuestions = computed<string[]>(() => {
    const res = this.result();
    return this.i18n.isRtl()
      ? (res.questionsForDoctorAr.length > 0 ? res.questionsForDoctorAr : res.questionsForDoctorEn)
      : (res.questionsForDoctorEn.length > 0 ? res.questionsForDoctorEn : res.questionsForDoctorAr);
  });

  toggleQuestionChecked(index: number): void {
    this.checkedQuestions.update((current) => ({
      ...current,
      [index]: !current[index]
    }));
  }

  getUrgencyStyles(urgency: TriageUrgencyLevel): {
    banner: string;
    badge: string;
    titleKey: TranslationKey;
    descKey: TranslationKey;
  } {
    switch (urgency) {
      case 'emergency':
        return {
          banner:
            'border-red-300 bg-red-50 text-red-900 dark:border-red-800/80 dark:bg-red-950/50 dark:text-red-100',
          badge: 'bg-red-600 text-white dark:bg-red-500 dark:text-white',
          titleKey: 'triage.urgencyEmergency',
          descKey: 'triage.urgencyEmergencyDesc'
        };
      case 'soon':
        return {
          banner:
            'border-amber-300 bg-amber-50 text-amber-950 dark:border-amber-800/80 dark:bg-amber-950/40 dark:text-amber-100',
          badge: 'bg-amber-600 text-white dark:bg-amber-500 dark:text-slate-950',
          titleKey: 'triage.urgencySoon',
          descKey: 'triage.urgencySoonDesc'
        };
      case 'routine':
      default:
        return {
          banner:
            'border-emerald-300 bg-emerald-50 text-emerald-950 dark:border-emerald-800/80 dark:bg-emerald-950/40 dark:text-emerald-100',
          badge: 'bg-emerald-600 text-white dark:bg-emerald-500 dark:text-slate-950',
          titleKey: 'triage.urgencyRoutine',
          descKey: 'triage.urgencyRoutineDesc'
        };
    }
  }

  getConfidenceStyles(confidence: TriageConfidenceLevel): {
    classes: string;
    labelKey: TranslationKey;
  } {
    switch (confidence) {
      case 'high':
        return {
          classes:
            'bg-emerald-50 text-emerald-800 ring-1 ring-emerald-200 dark:bg-emerald-950/60 dark:text-emerald-300 dark:ring-emerald-800/70',
          labelKey: 'triage.confidenceHigh'
        };
      case 'low':
        return {
          classes:
            'bg-amber-50 text-amber-800 ring-1 ring-amber-200 dark:bg-amber-950/60 dark:text-amber-300 dark:ring-amber-800/70',
          labelKey: 'triage.confidenceLow'
        };
      case 'medium':
      default:
        return {
          classes:
            'bg-blue-50 text-[#0B1F3A] ring-1 ring-blue-200 dark:bg-blue-950/60 dark:text-blue-200 dark:ring-blue-800/70',
          labelKey: 'triage.confidenceMedium'
        };
    }
  }
}
