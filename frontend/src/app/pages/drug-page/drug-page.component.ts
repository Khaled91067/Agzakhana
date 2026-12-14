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
import { UserLocationService } from '../../core/services/user-location.service';
import { PrescriptionCartStore } from '../../core/stores/prescription-cart.store';

@Component({
  selector: 'app-drug-page',
  standalone: true,
  imports: [SearchHeroComponent, DrugDetailsCardComponent, AlternativesGridComponent],
  templateUrl: './drug-page.component.html'
})
export class DrugPageComponent implements OnDestroy {
  private readonly router = inject(Router);
  private readonly drugApi = inject(DrugApiService);
  private readonly toast = inject(ToastService);
  private readonly userLocation = inject(UserLocationService);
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
  readonly pickupOnly = signal(false);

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

  onPickupOnlyChange(value: boolean): void {
    if (this.pickupOnly() === value) {
      return;
    }
    this.pickupOnly.set(value);
    this.checkAvailability(false);
  }

  checkAvailability(forceRefresh = false): void {
    const currentId = this.selectedDrugId();
    if (currentId === null) {
      return;
    }

    this.availabilitySub?.unsubscribe();
    this.isCheckingAvailability.set(true);
    this.availabilityError.set(null);

    const coords = this.userLocation.coords();

    this.availabilitySub = this.drugApi
      .getDrugAvailability(currentId, forceRefresh, {
        lat: coords?.lat,
        lng: coords?.lng,
        pickupOnly: this.pickupOnly()
      })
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
            this.alternativesResponse.update((altRes) =>
              altRes ? this.applyHydratedImage(altRes, currentId, newUrl) : altRes
            );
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
              resolvedDetails = { ...resolvedDetails, imageUrl: avail.imageUrl };
              resolvedAlternatives = this.applyHydratedImage(resolvedAlternatives, drugId, avail.imageUrl);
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

  private applyHydratedImage(
    response: DrugAlternativesResponse,
    drugId: number,
    imageUrl: string
  ): DrugAlternativesResponse {
    return {
      ...response,
      targetDrug:
        response.targetDrug.id === drugId
          ? { ...response.targetDrug, imageUrl }
          : response.targetDrug,
      alternatives: {
        ...response.alternatives,
        items: response.alternatives.items.map((card) => ({
          ...card,
          imageUrl: card.variants.some((v) => v.id === drugId) ? (card.imageUrl || imageUrl) : card.imageUrl,
          variants: card.variants.map((v) => (v.id === drugId ? { ...v, imageUrl } : v))
        }))
      }
    };
  }
}
