import { CommonModule } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
  viewChild
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import {
  Subject,
  Subscription,
  catchError,
  debounceTime,
  distinctUntilChanged,
  map,
  of,
  switchMap,
  tap
} from 'rxjs';
import { TranslationKey } from '../../core/i18n/translations';
import {
  DrugSearchItem,
  FollowUpAnswer,
  SymptomSearchItem,
  SymptomTriageResponse,
  TriageDuration,
  TriageGender,
  TriageOnset,
  TriageSeverity,
  TriageUrgencyLevel
} from '../../core/models/drug.models';
import { DrugApiService } from '../../core/services/drug-api.service';
import { I18nService } from '../../core/services/i18n.service';
import { TriageFollowupStepComponent } from './triage-followup-step.component';
import { TriageMedicationsPickerComponent } from './triage-medications-picker.component';
import { TriageResultViewComponent } from './triage-result-view.component';

interface TriageExampleChip {
  id: 'soon' | 'routine' | 'emergency';
  key: TranslationKey;
  urgency: TriageUrgencyLevel;
  onset: TriageOnset;
  duration: TriageDuration;
  severity: TriageSeverity;
  symptomCodes: string[];
}

@Component({
  selector: 'app-symptom-triage',
  standalone: true,
  imports: [CommonModule, TriageFollowupStepComponent, TriageMedicationsPickerComponent, TriageResultViewComponent],
  templateUrl: './symptom-triage.component.html'
})
export class SymptomTriageComponent implements OnInit, OnDestroy {
  private readonly drugApi = inject(DrugApiService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  readonly i18n = inject(I18nService);

  private readonly symptomsEl = viewChild<ElementRef<HTMLTextAreaElement>>('symptomsInput');
  private readonly symptomSearchEl = viewChild<ElementRef<HTMLInputElement>>('symptomSearchInput');
  private readonly ageEl = viewChild<ElementRef<HTMLInputElement>>('ageInput');

  private readonly symptomQuery$ = new Subject<string>();
  private triageSub: Subscription | null = null;

  readonly maxSelectedSymptoms = 15;
  readonly maxSelectedDrugs = 15;

  readonly examples: readonly TriageExampleChip[] = [
    {
      id: 'soon',
      key: 'triage.exampleSoon',
      urgency: 'soon',
      onset: 'gradual',
      duration: 'few_days',
      severity: 'moderate',
      symptomCodes: ['blurred_vision']
    },
    {
      id: 'routine',
      key: 'triage.exampleRoutine',
      urgency: 'routine',
      onset: 'gradual',
      duration: 'week_or_more',
      severity: 'moderate',
      symptomCodes: ['numbness']
    },
    {
      id: 'emergency',
      key: 'triage.exampleEmergency',
      urgency: 'emergency',
      onset: 'sudden',
      duration: 'less_than_24h',
      severity: 'severe',
      symptomCodes: ['shortness_of_breath', 'chest_pain']
    }
  ];

  readonly onsetOptions: readonly { value: TriageOnset; labelKey: TranslationKey }[] = [
    { value: 'sudden', labelKey: 'triage.onsetSudden' },
    { value: 'gradual', labelKey: 'triage.onsetGradual' }
  ];

  readonly durationOptions: readonly { value: TriageDuration; labelKey: TranslationKey }[] = [
    { value: 'less_than_24h', labelKey: 'triage.durationLess24h' },
    { value: 'few_days', labelKey: 'triage.durationFewDays' },
    { value: 'week_or_more', labelKey: 'triage.durationWeekOrMore' },
    { value: 'chronic', labelKey: 'triage.durationChronic' }
  ];

  readonly severityOptions: readonly { value: TriageSeverity; labelKey: TranslationKey }[] = [
    { value: 'mild', labelKey: 'triage.severityMild' },
    { value: 'moderate', labelKey: 'triage.severityModerate' },
    { value: 'severe', labelKey: 'triage.severitySevere' }
  ];

  // Unified Symptom Chip Picker & Autocomplete signals
  readonly quickPickSymptoms = signal<SymptomSearchItem[]>([]);
  readonly selectedSymptoms = signal<SymptomSearchItem[]>([]);
  readonly symptomSearchText = signal('');
  readonly symptomSuggestions = signal<SymptomSearchItem[]>([]);
  readonly isSearchingSymptoms = signal(false);
  readonly showSymptomDropdown = signal(false);
  readonly hasSearchedSymptoms = signal(false);
  readonly highlightedSymptomIndex = signal(-1);

  // Current Medications selected by user
  readonly selectedCurrentDrugs = signal<DrugSearchItem[]>([]);

  // Step 1: Structured intake signals
  readonly symptoms = signal('');
  readonly onset = signal<TriageOnset | null>(null);
  readonly duration = signal<TriageDuration | null>(null);
  readonly severity = signal<TriageSeverity | null>(null);
  readonly ageText = signal('');
  readonly gender = signal<TriageGender | null>(null);

  readonly symptomsTouched = signal(false);
  readonly ageTouched = signal(false);
  readonly submitted = signal(false);

  // Step 2: Adaptive follow-up history
  readonly accumulatedAnswers = signal<FollowUpAnswer[]>([]);

  // Shared request & response state
  readonly isLoading = signal(false);
  readonly error = signal<string | null>(null);
  readonly result = signal<SymptomTriageResponse | null>(null);

  readonly viewStep = computed<'intake' | 'followup' | 'result'>(() => {
    const res = this.result();
    if (!res) {
      return 'intake';
    }
    return res.needsFollowUp ? 'followup' : 'result';
  });

  readonly trimmedSymptoms = computed(() => this.symptoms().trim());
  readonly symptomsLength = computed(() => this.trimmedSymptoms().length);
  readonly hasSelectedChips = computed(() => this.selectedSymptoms().length > 0);

  readonly activeSymptomOptionId = computed(() =>
    this.showSymptomDropdown() && this.highlightedSymptomIndex() >= 0
      ? `symptom-option-${this.highlightedSymptomIndex()}`
      : null
  );

  readonly symptomsErrorKey = computed<TranslationKey | null>(() => {
    const len = this.symptomsLength();
    if (len > 500) {
      return 'triage.errSymptomsMax';
    }
    if (this.hasSelectedChips()) {
      return null;
    }
    if (len === 0) {
      return 'triage.errSymptomsOrChipsRequired';
    }
    if (len < 5) {
      return 'triage.errSymptomsMin';
    }
    return null;
  });

  readonly showSymptomsError = computed(
    () => (this.symptomsTouched() || this.submitted()) && this.symptomsErrorKey() !== null
  );

  readonly parsedAgeResult = computed<{ valid: boolean; value: number | null }>(() => {
    const raw = this.ageText().trim();
    if (raw === '') {
      return { valid: true, value: null };
    }
    if (!/^\d+$/.test(raw)) {
      return { valid: false, value: null };
    }
    const parsed = Number(raw);
    if (!Number.isInteger(parsed) || parsed < 0 || parsed > 120) {
      return { valid: false, value: null };
    }
    return { valid: true, value: parsed };
  });

  readonly showAgeError = computed(
    () => (this.ageTouched() || this.submitted()) && !this.parsedAgeResult().valid
  );

  readonly hasIntakeValue = computed(
    () =>
      this.symptoms().length > 0 ||
      this.selectedSymptoms().length > 0 ||
      this.selectedCurrentDrugs().length > 0 ||
      this.onset() !== null ||
      this.duration() !== null ||
      this.severity() !== null ||
      this.ageText().length > 0 ||
      this.gender() !== null ||
      this.result() !== null
  );

  readonly activeDisclaimer = computed(() => {
    const res = this.result();
    if (!res) {
      return this.i18n.t('triage.permanentDisclaimer');
    }
    return this.i18n.pickText(res.disclaimerEn, res.disclaimerAr);
  });

  ngOnInit(): void {
    this.drugApi
      .getSymptomQuickPicks()
      .pipe(
        catchError(() => of<SymptomSearchItem[]>([])),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((picks) => this.quickPickSymptoms.set(picks));

    this.symptomQuery$
      .pipe(
        map((v) => v.trim()),
        debounceTime(250),
        distinctUntilChanged(),
        tap((q) => {
          if (q.length === 0) {
            this.symptomSuggestions.set([]);
            this.showSymptomDropdown.set(false);
            this.hasSearchedSymptoms.set(false);
            this.isSearchingSymptoms.set(false);
          } else {
            this.isSearchingSymptoms.set(true);
            this.showSymptomDropdown.set(true);
          }
        }),
        switchMap((q) =>
          q.length === 0
            ? of<SymptomSearchItem[] | null>(null)
            : this.drugApi.searchSymptoms(q, 10).pipe(catchError(() => of<SymptomSearchItem[]>([])))
        ),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((items) => {
        this.isSearchingSymptoms.set(false);
        if (items === null) {
          return;
        }
        this.symptomSuggestions.set(items);
        this.hasSearchedSymptoms.set(true);
        this.highlightedSymptomIndex.set(-1);
        this.showSymptomDropdown.set(true);
      });
  }

  ngOnDestroy(): void {
    this.triageSub?.unsubscribe();
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    const target = event.target as HTMLElement | null;
    if (!target) {
      return;
    }

    const symptomBox = this.hostRef.nativeElement.querySelector('[data-symptom-search-box]');
    if (symptomBox && !symptomBox.contains(target)) {
      this.showSymptomDropdown.set(false);
      this.highlightedSymptomIndex.set(-1);
    }
  }

  goHome(): void {
    void this.router.navigate(['/']);
  }

  onSymptomSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.symptomSearchText.set(value);
    this.symptomQuery$.next(value);
  }

  onSymptomSearchFocus(): void {
    if (this.symptomSearchText().trim().length > 0 && (this.symptomSuggestions().length > 0 || this.hasSearchedSymptoms())) {
      this.showSymptomDropdown.set(true);
    }
  }

  onSymptomSearchKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      this.showSymptomDropdown.set(false);
      this.highlightedSymptomIndex.set(-1);
      return;
    }

    const list = this.symptomSuggestions();
    if (!this.showSymptomDropdown() || list.length === 0) {
      return;
    }

    if (event.key === 'ArrowDown') {
      event.preventDefault();
      this.highlightedSymptomIndex.set((this.highlightedSymptomIndex() + 1) % list.length);
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      const cur = this.highlightedSymptomIndex();
      this.highlightedSymptomIndex.set(cur <= 0 ? list.length - 1 : cur - 1);
    } else if (event.key === 'Enter') {
      const idx = this.highlightedSymptomIndex();
      if (idx >= 0 && idx < list.length) {
        event.preventDefault();
        this.addSelectedSymptom(list[idx]);
      }
    }
  }

  isSymptomSelected(symptomId: number): boolean {
    return this.selectedSymptoms().some((s) => s.id === symptomId);
  }

  addSelectedSymptom(symptom: SymptomSearchItem): void {
    if (!this.isSymptomSelected(symptom.id) && this.selectedSymptoms().length < this.maxSelectedSymptoms) {
      this.selectedSymptoms.update((list) => [...list, symptom]);
    }
    this.symptomSearchText.set('');
    this.symptomQuery$.next('');
    this.showSymptomDropdown.set(false);
    this.highlightedSymptomIndex.set(-1);
    if (this.error()) {
      this.error.set(null);
    }
  }

  toggleQuickPickSymptom(symptom: SymptomSearchItem): void {
    if (this.isSymptomSelected(symptom.id)) {
      this.removeSelectedSymptom(symptom.id);
    } else {
      this.addSelectedSymptom(symptom);
    }
  }

  removeSelectedSymptom(symptomId: number): void {
    this.selectedSymptoms.update((list) => list.filter((s) => s.id !== symptomId));
  }

  onSymptomsInput(event: Event): void {
    const value = (event.target as HTMLTextAreaElement).value;
    this.symptoms.set(value);
    if (this.error()) {
      this.error.set(null);
    }
  }

  onSymptomsBlur(): void {
    if (this.symptoms().length > 0 || this.submitted()) {
      this.symptomsTouched.set(true);
    }
  }

  onAgeInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.ageText.set(value);
    if (this.error()) {
      this.error.set(null);
    }
  }

  onAgeBlur(): void {
    if (this.ageText().trim().length > 0 || this.submitted()) {
      this.ageTouched.set(true);
    }
  }

  toggleOnset(val: TriageOnset): void {
    this.onset.update((c) => (c === val ? null : val));
  }

  toggleDuration(val: TriageDuration): void {
    this.duration.update((c) => (c === val ? null : val));
  }

  toggleSeverity(val: TriageSeverity): void {
    this.severity.update((c) => (c === val ? null : val));
  }

  toggleGender(selected: TriageGender): void {
    this.gender.update((current) => (current === selected ? null : selected));
  }

  applyExample(chip: TriageExampleChip): void {
    this.symptoms.set(this.i18n.t(chip.key));
    this.onset.set(chip.onset);
    this.duration.set(chip.duration);
    this.severity.set(chip.severity);

    const picks = this.quickPickSymptoms();
    const matched = picks.filter((p) => chip.symptomCodes.includes(p.code));
    this.selectedSymptoms.set(matched);

    this.symptomsTouched.set(false);
    this.submitted.set(false);
    this.accumulatedAnswers.set([]);
    this.submitTriage(0, [], false);
  }

  resetForm(): void {
    this.triageSub?.unsubscribe();
    this.triageSub = null;
    this.symptoms.set('');
    this.selectedSymptoms.set([]);
    this.selectedCurrentDrugs.set([]);
    this.symptomSearchText.set('');
    this.showSymptomDropdown.set(false);
    this.onset.set(null);
    this.duration.set(null);
    this.severity.set(null);
    this.ageText.set('');
    this.gender.set(null);
    this.symptomsTouched.set(false);
    this.ageTouched.set(false);
    this.submitted.set(false);
    this.isLoading.set(false);
    this.error.set(null);
    this.result.set(null);
    this.accumulatedAnswers.set([]);
  }

  onSubmitIntake(event: Event): void {
    event.preventDefault();
    this.submitted.set(true);

    if (this.symptomsErrorKey() !== null) {
      if (this.symptomsLength() > 500 || this.symptomsLength() > 0) {
        this.symptomsEl()?.nativeElement.focus();
      } else {
        this.symptomSearchEl()?.nativeElement.focus();
      }
      return;
    }

    if (!this.parsedAgeResult().valid) {
      this.ageEl()?.nativeElement.focus();
      return;
    }

    this.accumulatedAnswers.set([]);
    this.submitTriage(0, [], false);
  }

  onFollowUpRoundSubmitted(roundAnswers: FollowUpAnswer[]): void {
    const res = this.result();
    if (!res || !res.needsFollowUp) {
      return;
    }

    const nextAnswers = [...this.accumulatedAnswers(), ...roundAnswers];
    const nextRound = Math.min(res.currentRound + 1, res.maxRounds);

    this.accumulatedAnswers.set(nextAnswers);
    this.submitTriage(nextRound, nextAnswers, false);
  }

  skipToFinalResult(): void {
    const res = this.result();
    const currentRound = res ? res.currentRound : 0;
    this.submitTriage(currentRound, this.accumulatedAnswers(), true);
  }

  private submitTriage(
    followUpRound: number,
    followUpAnswers: FollowUpAnswer[],
    forceFinalResult: boolean
  ): void {
    if (this.symptomsErrorKey() !== null || !this.parsedAgeResult().valid) {
      return;
    }

    this.triageSub?.unsubscribe();
    this.isLoading.set(true);
    this.error.set(null);

    this.triageSub = this.drugApi
      .suggestSpecialty({
        symptoms: this.trimmedSymptoms(),
        age: this.parsedAgeResult().value,
        gender: this.gender(),
        onset: this.onset(),
        duration: this.duration(),
        severity: this.severity(),
        associatedSymptoms: [],
        followUpRound,
        followUpAnswers,
        forceFinalResult,
        selectedSymptomIds: this.selectedSymptoms().map((s) => s.id),
        currentDrugIds: this.selectedCurrentDrugs().map((d) => d.id)
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.result.set(response);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.isLoading.set(false);
          const msg =
            err?.error?.detail ||
            err?.error?.message ||
            this.i18n.t('triage.errRequestFailed');
          this.error.set(msg);
        }
      });
  }

  getExampleChipClasses(urgency: TriageUrgencyLevel): string {
    switch (urgency) {
      case 'emergency':
        return 'border-red-200 bg-red-50/70 text-red-800 hover:border-red-300 hover:bg-red-100/80 dark:border-red-900/70 dark:bg-red-950/30 dark:text-red-300 dark:hover:border-red-700';
      case 'soon':
        return 'border-amber-200 bg-amber-50/70 text-amber-900 hover:border-amber-300 hover:bg-amber-100/80 dark:border-amber-900/70 dark:bg-amber-950/30 dark:text-amber-300 dark:hover:border-amber-700';
      case 'routine':
      default:
        return 'border-emerald-200 bg-emerald-50/70 text-emerald-900 hover:border-emerald-300 hover:bg-emerald-100/80 dark:border-emerald-900/70 dark:bg-emerald-950/30 dark:text-emerald-300 dark:hover:border-emerald-700';
    }
  }
}
