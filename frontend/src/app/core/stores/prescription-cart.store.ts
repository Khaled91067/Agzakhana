import { DestroyRef, Injectable, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { Subscription, catchError, of } from 'rxjs';
import {
  DrugDetails,
  DrugSearchItem,
  InteractionCheckResponse
} from '../models/drug.models';
import { OptimizeOrderResponse, SamplePrescription } from '../models/order.models';
import { DrugApiService } from '../services/drug-api.service';
import { I18nService } from '../services/i18n.service';
import { OrderApiService } from '../services/order-api.service';
import { ToastService } from '../services/toast.service';
import { UserLocationService } from '../services/user-location.service';

@Injectable({
  providedIn: 'root'
})
export class PrescriptionCartStore {
  private readonly drugApi = inject(DrugApiService);
  private readonly orderApi = inject(OrderApiService);
  private readonly toast = inject(ToastService);
  private readonly i18n = inject(I18nService);
  private readonly userLocation = inject(UserLocationService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  private optimizeSub: Subscription | null = null;
  private interactionSub: Subscription | null = null;

  readonly items = signal<DrugSearchItem[]>([]);
  readonly allowAlternatives = signal(true);
  readonly pickupOnly = signal(false);
  readonly isDrawerOpen = signal(false);
  readonly isScannerOpen = signal(false);

  readonly samplePrescriptions = signal<SamplePrescription[]>([]);
  readonly isLoadingSamples = signal(false);

  readonly isOptimizing = signal(false);
  readonly optimizationResult = signal<OptimizeOrderResponse | null>(null);
  readonly optimizationError = signal<string | null>(null);

  readonly interactionResult = signal<InteractionCheckResponse | null>(null);
  readonly isCheckingInteractions = signal(false);
  readonly interactionError = signal<string | null>(null);

  readonly count = computed(() => this.items().length);
  readonly drugIds = computed(() => new Set(this.items().map((d) => d.id)));

  constructor() {
    // Proactively run debounced interaction check when drawer opens with 2+ drugs
    effect((onCleanup) => {
      const open = this.isDrawerOpen();
      const itemCount = this.items().length;
      const hasResult = this.interactionResult() !== null;
      const isChecking = this.isCheckingInteractions();
      const hasError = this.interactionError() !== null;

      if (!open || itemCount < 2 || hasResult || isChecking || hasError) {
        return;
      }

      const timer = setTimeout(() => {
        this.checkInteractions();
      }, 350);

      onCleanup(() => clearTimeout(timer));
    });
  }

  openDrawer(): void {
    this.isDrawerOpen.set(true);
  }

  closeDrawer(): void {
    this.isDrawerOpen.set(false);
  }

  openScanner(): void {
    this.isScannerOpen.set(true);
  }

  closeScanner(): void {
    this.isScannerOpen.set(false);
  }

  setAllowAlternatives(allow: boolean): void {
    this.allowAlternatives.set(allow);
  }

  setPickupOnly(pickupOnly: boolean, reoptimizeIfActive = false): void {
    if (this.pickupOnly() === pickupOnly) {
      return;
    }
    this.pickupOnly.set(pickupOnly);
    if (reoptimizeIfActive && this.optimizationResult() !== null && this.items().length > 0) {
      this.optimize(false);
    }
  }

  async toggleSortByNearest(): Promise<void> {
    if (this.userLocation.hasLocation()) {
      this.userLocation.clearLocation();
      if (this.optimizationResult() !== null && this.items().length > 0) {
        this.optimize(false);
      }
      return;
    }

    const granted = await this.userLocation.requestLocation();
    if (granted) {
      if (this.optimizationResult() !== null && this.items().length > 0) {
        this.optimize(false);
      }
      return;
    }

    const key = this.userLocation.status() === 'unsupported' ? 'location.unsupported' : 'location.denied';
    this.toast.show(this.i18n.t(key), 'warning');
  }

  loadSamplePrescriptions(): void {
    this.isLoadingSamples.set(true);
    this.orderApi
      .getSamplePrescriptions()
      .pipe(
        catchError(() => of<SamplePrescription[]>([])),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((samples) => {
        this.samplePrescriptions.set(samples);
        this.isLoadingSamples.set(false);
      });
  }

  addSearchItem(item: DrugSearchItem): void {
    if (this.drugIds().has(item.id)) {
      return;
    }
    this.items.update((list) => [...list, item]);
    this.resetInteractionState();
    const displayName = this.i18n.pickName(item.commercialNameEn, item.commercialNameAr).primary;
    this.toast.show(this.i18n.t('toast.addedToCart', { name: displayName }), 'success');
  }

  addDrugDetails(drug: DrugDetails): void {
    this.addSearchItem({
      id: drug.id,
      commercialNameEn: drug.commercialNameEn,
      commercialNameAr: drug.commercialNameAr,
      concentration: drug.concentration,
      route: drug.route,
      manufacturer: drug.manufacturer,
      referencePriceEgp: drug.referencePriceEgp,
      imageUrl: drug.imageUrl
    });
  }

  addScannedDrugs(drugs: DrugSearchItem[], optimize: boolean): void {
    const existingIds = this.drugIds();
    const newItems = drugs.filter((d) => !existingIds.has(d.id));
    if (newItems.length > 0) {
      this.items.update((list) => [...list, ...newItems]);
      this.resetInteractionState();
      this.toast.show(
        newItems.length === 1
          ? this.i18n.t('toast.addedScannedSingle')
          : this.i18n.t('toast.addedScannedPlural', { count: newItems.length }),
        'success'
      );
    }

    if (optimize && this.items().length > 0) {
      this.optimize(false);
    } else if (this.items().length > 0) {
      this.isDrawerOpen.set(true);
    }
  }

  removeItem(drugId: number): void {
    const removed = this.items().find((d) => d.id === drugId);
    this.items.update((list) => list.filter((d) => d.id !== drugId));
    this.resetInteractionState();
    if (removed) {
      const displayName = this.i18n.pickName(removed.commercialNameEn, removed.commercialNameAr).primary;
      this.toast.show(this.i18n.t('toast.removedFromCart', { name: displayName }), 'info');
    }
  }

  clearCart(): void {
    this.items.set([]);
    this.optimizationResult.set(null);
    this.optimizationError.set(null);
    this.resetInteractionState();
    this.toast.show(this.i18n.t('toast.clearedCart'), 'info');
  }

  updateDrugImage(drugId: number, imageUrl: string): void {
    this.items.update((list) =>
      list.map((item) => (item.id === drugId ? { ...item, imageUrl } : item))
    );
  }

  selectSample(sample: SamplePrescription): void {
    this.items.set([...sample.drugs]);
    this.resetInteractionState();
    this.allowAlternatives.set(true);
    this.isDrawerOpen.set(false);
    const title = this.i18n.isRtl() ? (sample.titleAr || sample.title) : sample.title;
    this.toast.show(this.i18n.t('toast.loadedSample', { title }), 'info');
    this.optimize(false);
  }

  checkInteractions(): void {
    const ids = this.items().map((d) => d.id);
    if (ids.length < 2) {
      return;
    }

    this.interactionSub?.unsubscribe();
    this.isCheckingInteractions.set(true);
    this.interactionError.set(null);

    this.interactionSub = this.drugApi
      .checkInteractions(ids)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.interactionResult.set(response);
          this.isCheckingInteractions.set(false);
        },
        error: (err) => {
          this.isCheckingInteractions.set(false);
          this.interactionError.set(
            err?.error?.detail || err?.error?.message || this.i18n.t('app.interactionsError')
          );
        }
      });
  }

  optimize(forceRefresh = false): void {
    const cart = this.items();
    if (cart.length === 0) {
      return;
    }

    this.optimizeSub?.unsubscribe();
    this.isDrawerOpen.set(false);
    this.isOptimizing.set(true);
    this.optimizationError.set(null);
    if (this.router.url !== '/optimizer') {
      void this.router.navigate(['/optimizer']);
    }

    if (cart.length >= 2 && this.interactionResult() === null && !this.isCheckingInteractions()) {
      this.checkInteractions();
    }

    const coords = this.userLocation.coords();

    this.optimizeSub = this.orderApi
      .optimizeOrder({
        drugIds: cart.map((d) => d.id),
        allowAlternatives: this.allowAlternatives(),
        forceRefresh,
        lat: coords?.lat,
        lng: coords?.lng,
        pickupOnly: this.pickupOnly()
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.optimizationResult.set(response);
          this.isOptimizing.set(false);
        },
        error: () => {
          this.isOptimizing.set(false);
          this.optimizationError.set(this.i18n.t('app.optimizeError'));
        }
      });
  }

  private resetInteractionState(): void {
    this.interactionSub?.unsubscribe();
    this.interactionSub = null;
    this.interactionResult.set(null);
    this.interactionError.set(null);
    this.isCheckingInteractions.set(false);
  }
}
