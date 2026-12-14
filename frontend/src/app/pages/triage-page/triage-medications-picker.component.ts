import {
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  OnInit,
  inject,
  input,
  output,
  signal
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, debounceTime, distinctUntilChanged, map, of, switchMap, tap } from 'rxjs';
import { DrugSearchItem } from '../../core/models/drug.models';
import { DrugApiService } from '../../core/services/drug-api.service';
import { I18nService } from '../../core/services/i18n.service';
import { PrescriptionCartStore } from '../../core/stores/prescription-cart.store';
import { toDrugSearchItem } from '../../core/utils/drug-variant.utils';

@Component({
  selector: 'app-triage-medications-picker',
  standalone: true,
  templateUrl: './triage-medications-picker.component.html'
})
export class TriageMedicationsPickerComponent implements OnInit {
  private readonly drugApi = inject(DrugApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  readonly cart = inject(PrescriptionCartStore);
  readonly i18n = inject(I18nService);

  readonly selectedDrugs = input.required<DrugSearchItem[]>();
  readonly maxSelected = input<number>(15);
  readonly selectedDrugsChange = output<DrugSearchItem[]>();

  private readonly medQuery$ = new Subject<string>();

  readonly medSearchText = signal('');
  readonly medSuggestions = signal<DrugSearchItem[]>([]);
  readonly isSearchingMeds = signal(false);
  readonly showMedDropdown = signal(false);

  ngOnInit(): void {
    this.medQuery$
      .pipe(
        map((v) => v.trim()),
        debounceTime(250),
        distinctUntilChanged(),
        tap((q) => {
          if (q.length < 2) {
            this.medSuggestions.set([]);
            this.showMedDropdown.set(false);
            this.isSearchingMeds.set(false);
          } else {
            this.isSearchingMeds.set(true);
            this.showMedDropdown.set(true);
          }
        }),
        switchMap((q) =>
          q.length < 2
            ? of<DrugSearchItem[] | null>(null)
            : this.drugApi.searchDrugs(q, 1, 6).pipe(
                map((paged) =>
                  paged.items
                    .flatMap((card) => card.variants.slice(0, 2).map((v) => toDrugSearchItem(card, v)))
                    .slice(0, 8)
                ),
                catchError(() => of<DrugSearchItem[]>([]))
              )
        ),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((drugs) => {
        this.isSearchingMeds.set(false);
        if (drugs === null) {
          return;
        }
        this.medSuggestions.set(drugs);
        this.showMedDropdown.set(true);
      });
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    const target = event.target as HTMLElement | null;
    if (target && !this.hostRef.nativeElement.contains(target)) {
      this.showMedDropdown.set(false);
    }
  }

  onMedSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.medSearchText.set(value);
    this.medQuery$.next(value);
  }

  isDrugSelected(drugId: number): boolean {
    return this.selectedDrugs().some((d) => d.id === drugId);
  }

  addCurrentDrug(drug: DrugSearchItem): void {
    const current = this.selectedDrugs();
    if (!this.isDrugSelected(drug.id) && current.length < this.maxSelected()) {
      this.selectedDrugsChange.emit([...current, drug]);
    }
    this.medSearchText.set('');
    this.medQuery$.next('');
    this.showMedDropdown.set(false);
  }

  removeCurrentDrug(drugId: number): void {
    this.selectedDrugsChange.emit(this.selectedDrugs().filter((d) => d.id !== drugId));
  }

  importFromPrescriptionCart(): void {
    const cartItems = this.cart.items();
    if (cartItems.length === 0) {
      return;
    }

    const current = this.selectedDrugs();
    const existingIds = new Set(current.map((d) => d.id));
    const merged = [...current];
    for (const item of cartItems) {
      if (merged.length >= this.maxSelected()) {
        break;
      }
      if (!existingIds.has(item.id)) {
        existingIds.add(item.id);
        merged.push(item);
      }
    }
    this.selectedDrugsChange.emit(merged);
  }
}
