import { CommonModule } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import {
  DrugAvailabilityResponse,
  DrugDetails,
  DrugVariant,
  PharmacyAvailabilityItem
} from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';
import { DrugThumbnailComponent } from '../drug-thumbnail/drug-thumbnail.component';

@Component({
  selector: 'app-drug-details-card',
  standalone: true,
  imports: [CommonModule, DrugThumbnailComponent],
  templateUrl: './drug-details-card.component.html'
})
export class DrugDetailsCardComponent {
  readonly i18n = inject(I18nService);
  readonly maxCollapsedChips = 4;

  readonly drug = input<DrugDetails | null>(null);
  readonly isLoading = input<boolean>(false);
  readonly isInCart = input<boolean>(false);
  readonly availability = input<DrugAvailabilityResponse | null>(null);
  readonly isCheckingAvailability = input<boolean>(false);
  readonly availabilityError = input<string | null>(null);

  readonly addToCart = output<DrugDetails>();
  readonly forceRefresh = output<void>();
  readonly variantSelected = output<number>();

  readonly isDosagesExpanded = signal(false);

  constructor() {
    effect(() => {
      // Collapse dosage bar when navigating to a different brand
      this.drug()?.baseBrandName;
      this.isDosagesExpanded.set(false);
    });
  }

  readonly visibleSiblingVariants = computed<DrugVariant[]>(() => {
    const current = this.drug();
    const variants = current?.siblingVariants ?? [];
    if (this.isDosagesExpanded() || variants.length <= this.maxCollapsedChips) {
      return variants;
    }

    const head = variants.slice(0, this.maxCollapsedChips);
    if (!current || head.some((v) => v.id === current.id)) {
      return head;
    }

    const activeVariant = variants.find((v) => v.id === current.id);
    return activeVariant ? [...variants.slice(0, this.maxCollapsedChips - 1), activeVariant] : head;
  });

  readonly inStockPharmacies = computed<PharmacyAvailabilityItem[]>(() => {
    const avail = this.availability();
    if (!avail) {
      return [];
    }
    return avail.pharmacies
      .filter(
        (p) =>
          p.isAvailable &&
          p.statusNote !== 'ScrapeFailed' &&
          p.livePriceEgp !== null &&
          p.livePriceEgp !== undefined &&
          p.livePriceEgp > 0
      )
      .sort((a, b) => (a.livePriceEgp ?? Number.POSITIVE_INFINITY) - (b.livePriceEgp ?? Number.POSITIVE_INFINITY));
  });

  toggleDosagesExpanded(): void {
    this.isDosagesExpanded.update((v) => !v);
  }

  onVariantClick(variant: DrugVariant): void {
    const currentId = this.drug()?.id;
    if (variant.id === currentId) {
      return;
    }
    this.variantSelected.emit(variant.id);
  }

  getVariantChipClasses(variant: DrugVariant, isSelected: boolean): string {
    if (isSelected) {
      return 'border-[#0B1F3A] bg-[#0B1F3A] text-white shadow-2xs dark:border-white dark:bg-white dark:text-[#0B1F3A]';
    }
    if (variant.stockStatus === 'out_of_stock') {
      return 'border-red-200 bg-red-50 text-red-700 hover:border-red-300 dark:border-red-800/60 dark:bg-red-950/40 dark:text-red-300 dark:hover:border-red-700';
    }
    return 'border-slate-300/80 bg-slate-100/80 text-slate-700 hover:border-slate-400/80 hover:bg-slate-200/70 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-200 dark:hover:border-slate-500 dark:hover:bg-slate-800';
  }

  getStatusBadge(item: PharmacyAvailabilityItem): { label: string; classes: string } {
    if (item.statusNote === 'ScrapeFailed') {
      return { label: this.i18n.t('details.statusUnavailable'), classes: 'bg-amber-50 text-amber-800 ring-1 ring-amber-200 dark:bg-amber-950/50 dark:text-amber-300 dark:ring-amber-800/60' };
    }
    if (item.isAvailable) {
      return { label: this.i18n.t('details.statusInStock'), classes: 'bg-emerald-50 text-emerald-800 ring-1 ring-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:ring-emerald-800/70' };
    }
    return { label: this.i18n.t('details.statusOutOfStock'), classes: 'bg-rose-50 text-rose-700 ring-1 ring-rose-200 dark:bg-rose-950/50 dark:text-rose-300 dark:ring-rose-800/60' };
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }

  formatCheckedAt(isoDate: string): string {
    return this.i18n.formatDate(isoDate);
  }
}
