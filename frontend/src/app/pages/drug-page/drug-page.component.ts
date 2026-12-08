import { Component, DestroyRef, OnDestroy, computed, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { Subscription, forkJoin } from 'rxjs';
import {
  AlternativeFilter,
  AlternativesGridComponent
} from '../../components/alternatives-grid/alternatives-grid.component';
import { DrugDetailsCardComponent } from '../../components/drug-details-card/drug-details-card.component';
import { SearchHeroComponent } from '../../components/search-hero/search-hero.component';
import {
  DrugAlternativeItem,
  DrugAlternativesResponse,
  DrugAvailabilityResponse,
  DrugDetails,
  DrugSearchItem
} from '../../core/models/drug.models';
import { SamplePrescription } from '../../core/models/order.models';
import { DrugApiService } from '../../core/services/drug-api.service';
import { I18nService } from '../../core/services/i18n.service';
import { NavigationService } from '../../core/services/navigation.service';
import { ToastService } from '../../core/services/toast.service';
import { PrescriptionCartStore } from '../../core/stores/prescription-cart.store';

@Component({
  selector: 'app-drug-page',
  standalone: true,
  imports: [SearchHeroComponent, DrugDetailsCardComponent, AlternativesGridComponent],
  template: `
    <app-search-hero
      [showLandingState]="false"
      [cartDrugIds]="cart.drugIds()"
      [samplePrescriptions]="cart.samplePrescriptions()"
      [isLoadingSamples]="cart.isLoadingSamples()"
      [searchTextOverride]="searchTextOverride()"
      (drugSelected)="onDrugSelected($event)"
      (addToCart)="cart.addSearchItem($event)"
      (sampleSelected)="onSampleSelected($event)"
    />

    <div class="mt-4 flex items-center justify-between">
      <button
        type="button"
        (click)="nav.goBack()"
        class="inline-flex min-h-[38px] items-center gap-1.5 rounded-xl border border-slate-300/90 bg-white px-3.5 py-2 text-xs font-semibold text-[#0F172A] shadow-xs transition hover:border-slate-400/70 hover:bg-slate-100 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#2563EB] dark:border-slate-700 dark:bg-slate-900 dark:text-slate-100 dark:shadow-none dark:hover:border-slate-500 dark:hover:bg-slate-800"
      >
        <span aria-hidden="true">{{ i18n.isRtl() ? '→' : '←' }}</span>
        {{ i18n.t('common.backToSearch') }}
      </button>
    </div>

    @if (detailsError()) {
      <div
        role="alert"
        class="mx-auto mt-6 flex max-w-4xl flex-col items-start justify-between gap-4 rounded-2xl border border-rose-200 bg-rose-50 p-4 text-rose-800 dark:border-rose-800/60 dark:bg-rose-950/40 dark:text-rose-200 sm:flex-row sm:items-center sm:p-5"
      >
        <div>
          <p class="font-bold">{{ i18n.t('app.loadDetailsErrorTitle') }}</p>
          <p class="mt-0.5 text-sm text-rose-700 dark:text-rose-300">{{ detailsError() }}</p>
        </div>
        <button
          type="button"
          (click)="retry()"
          class="shrink-0 rounded-xl bg-rose-600 px-4 py-2 text-xs font-semibold text-white hover:bg-rose-700 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-rose-600"
        >
          {{ i18n.t('app.retry') }}
        </button>
      </div>
    }

    <app-drug-details-card
      [drug]="selectedDrug()"
      [isLoading]="isLoadingDetails()"
      [isInCart]="isSelectedDrugInCart()"
      [availability]="availabilityResponse()"
      [isCheckingAvailability]="isCheckingAvailability()"
      [availabilityError]="availabilityError()"
      (addToCart)="cart.addDrugDetails($event)"
      (forceRefresh)="checkAvailability(true)"
      (variantSelected)="onVariantSelected($event)"
    />

    <app-alternatives-grid
      [alternativesResponse]="alternativesResponse()"
      [isLoading]="isLoadingDetails()"
      [isLoadingPage]="isLoadingAlternativesPage()"
      [activeFilter]="alternativesFilter()"
      [cartDrugIds]="cart.drugIds()"
      (selectAlternative)="onAlternativeSelected($event)"
      (addToCart)="cart.addAlternative($event)"
      (pageChange)="onAlternativesPageChange($event)"
      (filterChange)="onAlternativesFilterChange($event)"
    />
  `
})
export class DrugPageComponent implements OnDestroy {
  private readonly router = inject(Router);
  private readonly drugApi = inject(DrugApiService);
  private readonly toast = inject(ToastService);
  private readonly destroyRef = inject(DestroyRef);
  readonly i18n = inject(I18nService);
  readonly nav = inject(NavigationService);
  readonly cart = inject(PrescriptionCartStore);

  readonly id = input.required<string>();

  private loadSub: Subscription | null = null;
  private availabilitySub: Subscription | null = null;
  private alternativesPageSub: Subscription | null = null;

  readonly selectedDrugId = signal<number | null>(null);
  readonly selectedDrug = signal<DrugDetails | null>(null);
  readonly alternativesResponse = signal<DrugAlternativesResponse | null>(null);
  readonly alternativesFilter = signal<AlternativeFilter>('all');
  readonly isLoadingDetails = signal(false);
  readonly isLoadingAlternativesPage = signal(false);
  readonly detailsError = signal<string | null>(null);

  readonly availabilityResponse = signal<DrugAvailabilityResponse | null>(null);
  readonly isCheckingAvailability = signal(false);
  readonly availabilityError = signal<string | null>(null);

  readonly isSelectedDrugInCart = computed(() => {
    const currentId = this.selectedDrugId();
    return currentId !== null && this.cart.drugIds().has(currentId);
  });

  readonly searchTextOverride = computed<string | null>(() => {
    const drug = this.selectedDrug();
    if (!drug) {
      return null;
    }
    return this.i18n.pickName(drug.baseBrandName || drug.commercialNameEn, drug.baseBrandNameAr || drug.commercialNameAr).primary;
  });

  constructor() {
    effect(() => {
      const parsedId = Number(this.id());
      if (!Number.isInteger(parsedId) || parsedId <= 0) {
        void this.router.navigateByUrl('/', { replaceUrl: true });
        return;
      }
      this.loadDrugById(parsedId);
    });
  }

  ngOnDestroy(): void {
    this.loadSub?.unsubscribe();
    this.availabilitySub?.unsubscribe();
    this.alternativesPageSub?.unsubscribe();
  }

  onDrugSelected(item: DrugSearchItem): void {
    void this.router.navigate(['/drug', item.id]);
  }

  onAlternativeSelected(alt: DrugAlternativeItem): void {
    void this.router.navigate(['/drug', alt.id]);
  }

  onVariantSelected(variantId: number): void {
    if (this.selectedDrugId() === variantId) {
      return;
    }
    void this.router.navigate(['/drug', variantId]);
  }

  onSampleSelected(sample: SamplePrescription): void {
    this.cart.selectSample(sample);
  }

  retry(): void {
    const currentId = this.selectedDrugId();
    if (currentId !== null) {
      this.loadDrugById(currentId);
    }
  }

  onAlternativesPageChange(page: number): void {
    const currentId = this.selectedDrugId();
    if (currentId === null || page < 1) {
      return;
    }

    const filter = this.alternativesFilter();
    this.alternativesPageSub?.unsubscribe();
    this.isLoadingAlternativesPage.set(true);

    this.alternativesPageSub = this.drugApi
      .getDrugAlternatives(
        currentId,
        page,
        12,
        filter === 'cheaper',
        filter === 'exactConcentration'
      )
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          if (this.selectedDrugId() !== currentId) {
            return;
          }
          this.alternativesResponse.set(response);
          this.isLoadingAlternativesPage.set(false);
        },
        error: () => {
          if (this.selectedDrugId() !== currentId) {
            return;
          }
          this.isLoadingAlternativesPage.set(false);
          this.toast.show(this.i18n.t('app.alternativesPageError'), 'warning');
        }
      });
  }

  onAlternativesFilterChange(filter: AlternativeFilter): void {
    this.alternativesFilter.set(filter);
    this.onAlternativesPageChange(1);
  }

  checkAvailability(forceRefresh = false): void {
    const currentId = this.selectedDrugId();
    if (currentId === null) {
      return;
    }

    this.availabilitySub?.unsubscribe();
    this.isCheckingAvailability.set(true);
    this.availabilityError.set(null);

    this.availabilitySub = this.drugApi
      .getDrugAvailability(currentId, forceRefresh)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          if (this.selectedDrugId() !== currentId) {
            return;
          }
          this.availabilityResponse.set(response);

          if (response.referencePriceEgp !== null) {
            const syncedPrice = response.referencePriceEgp;
            this.selectedDrug.update((current) =>
              current && current.id === currentId ? { ...current, referencePriceEgp: syncedPrice } : current
            );
          }

          if (response.imageUrl) {
            const newUrl = response.imageUrl;
            this.selectedDrug.update((current) =>
              current && current.id === currentId ? { ...current, imageUrl: newUrl } : current
            );
            this.alternativesResponse.update((altRes) => {
              if (!altRes) {
                return altRes;
              }
              return {
                ...altRes,
                targetDrug:
                  altRes.targetDrug.id === currentId
                    ? { ...altRes.targetDrug, imageUrl: newUrl }
                    : altRes.targetDrug,
                alternatives: {
                  ...altRes.alternatives,
                  items: altRes.alternatives.items.map((card) => ({
                    ...card,
                    imageUrl: card.variants.some((v) => v.id === currentId) ? (card.imageUrl || newUrl) : card.imageUrl,
                    variants: card.variants.map((v) => (v.id === currentId ? { ...v, imageUrl: newUrl } : v))
                  }))
                }
              };
            });
            this.cart.updateDrugImage(currentId, newUrl);
          }

          this.isCheckingAvailability.set(false);
        },
        error: () => {
          if (this.selectedDrugId() !== currentId) {
            return;
          }
          this.isCheckingAvailability.set(false);
          this.availabilityError.set(this.i18n.t('app.availabilityError'));
        }
      });
  }

  private loadDrugById(drugId: number): void {
    this.loadSub?.unsubscribe();
    this.availabilitySub?.unsubscribe();
    this.availabilitySub = null;
    this.alternativesPageSub?.unsubscribe();
    this.alternativesPageSub = null;

    this.alternativesFilter.set('all');
    this.isLoadingAlternativesPage.set(false);
    this.selectedDrugId.set(drugId);
    this.isLoadingDetails.set(true);
    this.detailsError.set(null);

    this.availabilityResponse.set(null);
    this.isCheckingAvailability.set(false);
    this.availabilityError.set(null);

    // Fire availability concurrently with details + alternatives to eliminate the request waterfall
    this.checkAvailability(false);

    this.loadSub = forkJoin({
      details: this.drugApi.getDrugDetails(drugId),
      alternatives: this.drugApi.getDrugAlternatives(drugId, 1, 12)
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ details, alternatives }) => {
          if (this.selectedDrugId() !== drugId) {
            return;
          }

          let resolvedDetails = details;
          let resolvedAlternatives = alternatives;
          const avail = this.availabilityResponse();

          // Reconcile if live availability already arrived before details + alternatives finished
          if (avail && avail.drugId === drugId) {
            if (avail.referencePriceEgp !== null) {
              resolvedDetails = { ...resolvedDetails, referencePriceEgp: avail.referencePriceEgp };
            }
            if (avail.imageUrl) {
              const newUrl = avail.imageUrl;
              resolvedDetails = { ...resolvedDetails, imageUrl: newUrl };
              resolvedAlternatives = {
                ...resolvedAlternatives,
                targetDrug:
                  resolvedAlternatives.targetDrug.id === drugId
                    ? { ...resolvedAlternatives.targetDrug, imageUrl: newUrl }
                    : resolvedAlternatives.targetDrug,
                alternatives: {
                  ...resolvedAlternatives.alternatives,
                  items: resolvedAlternatives.alternatives.items.map((card) => ({
                    ...card,
                    imageUrl: card.variants.some((v) => v.id === drugId) ? (card.imageUrl || newUrl) : card.imageUrl,
                    variants: card.variants.map((v) => (v.id === drugId ? { ...v, imageUrl: newUrl } : v))
                  }))
                }
              };
            }
          }

          this.selectedDrug.set(resolvedDetails);
          this.alternativesResponse.set(resolvedAlternatives);
          this.isLoadingDetails.set(false);
        },
        error: () => {
          if (this.selectedDrugId() !== drugId) {
            return;
          }
          this.availabilitySub?.unsubscribe();
          this.availabilitySub = null;
          this.isCheckingAvailability.set(false);
          this.isLoadingDetails.set(false);
          this.detailsError.set(this.i18n.t('app.loadDetailsError'));
        }
      });
  }
}
