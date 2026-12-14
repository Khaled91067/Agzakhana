import { CommonModule } from '@angular/common';
import { Component, ElementRef, computed, effect, inject, input, output, signal, viewChild } from '@angular/core';
import {
  AlternativeMatchType,
  DrugAlternativesResponse,
  DrugSearchItem,
  DrugVariant,
  GroupedDrugCard
} from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';
import {
  getSelectedVariant,
  toDrugSearchItem
} from '../../core/utils/drug-variant.utils';
import { DosageChipsComponent } from '../ui/dosage-chips/dosage-chips.component';
import { DrugThumbnailComponent } from '../ui/drug-thumbnail/drug-thumbnail.component';
import { PaginationComponent } from '../ui/pagination/pagination.component';

export type AlternativeFilter = 'all' | 'cheaper' | 'exactConcentration';

@Component({
  selector: 'app-alternatives-grid',
  standalone: true,
  imports: [CommonModule, DrugThumbnailComponent, DosageChipsComponent, PaginationComponent],
  templateUrl: './alternatives-grid.component.html'
})
export class AlternativesGridComponent {
  readonly i18n = inject(I18nService);
  private readonly alternativesTop = viewChild<ElementRef<HTMLElement>>('alternativesTop');

  readonly alternativesResponse = input<DrugAlternativesResponse | null>(null);
  readonly isLoading = input<boolean>(false);
  readonly isLoadingPage = input<boolean>(false);
  readonly cartDrugIds = input.required<Set<number>>();
  readonly activeFilter = input<AlternativeFilter>('all');

  readonly selectAlternative = output<DrugSearchItem>();
  readonly addToCart = output<DrugSearchItem>();
  readonly pageChange = output<number>();
  readonly filterChange = output<AlternativeFilter>();

  private readonly selectedVariantByBrand = signal<Record<number, number>>({});
  private readonly expandedBrands = signal<Record<number, boolean>>({});

  constructor() {
    effect(() => {
      this.alternativesResponse()?.targetDrug.id;
      this.selectedVariantByBrand.set({});
      this.expandedBrands.set({});
    });
  }

  readonly matchTypeBadge = computed(() => {
    const matchType: AlternativeMatchType | undefined = this.alternativesResponse()?.matchType;
    switch (matchType) {
      case 'Exact':
        return { label: this.i18n.t('alt.matchExact'), classes: 'bg-blue-50 text-[#0B1F3A] ring-1 ring-blue-200 dark:bg-blue-950/60 dark:text-blue-200 dark:ring-blue-800/70' };
      case 'IngredientAndRouteFallback':
        return { label: this.i18n.t('alt.matchFallback'), classes: 'bg-amber-50 text-amber-800 ring-1 ring-amber-200 dark:bg-amber-950/50 dark:text-amber-300 dark:ring-amber-800/70' };
      case 'None':
      default:
        return { label: this.i18n.t('alt.matchNone'), classes: 'bg-slate-100 text-[#475569] ring-1 ring-slate-200 dark:bg-slate-800 dark:text-slate-300 dark:ring-slate-700' };
    }
  });

  localizedNote(response: DrugAlternativesResponse): string {
    if (this.i18n.lang() === 'ar' && response.matchType === 'IngredientAndRouteFallback') {
      return this.i18n.t('alt.noteFallback');
    }
    return response.note ?? '';
  }

  selectFilter(filter: AlternativeFilter): void {
    if (filter === this.activeFilter()) {
      return;
    }
    this.filterChange.emit(filter);
  }

  getSelectedVariant(card: GroupedDrugCard): DrugVariant | null {
    return getSelectedVariant(card, this.selectedVariantByBrand());
  }

  getThumbnailDrugId(card: GroupedDrugCard, active: DrugVariant): number {
    if (active.imageUrl?.trim()) {
      return active.id;
    }
    const hydratedVariant = card.variants.find((v) => !!v.imageUrl?.trim());
    return hydratedVariant?.id ?? active.id;
  }

  selectVariant(brandId: number, variantId: number): void {
    this.selectedVariantByBrand.update((current) => ({
      ...current,
      [brandId]: variantId
    }));
  }

  isBrandExpanded(brandId: number): boolean {
    return !!this.expandedBrands()[brandId];
  }

  toggleBrandExpanded(brandId: number): void {
    this.expandedBrands.update((current) => ({
      ...current,
      [brandId]: !current[brandId]
    }));
  }

  emitSelect(card: GroupedDrugCard, variant: DrugVariant): void {
    this.selectAlternative.emit(toDrugSearchItem(card, variant));
  }

  emitAdd(card: GroupedDrugCard, variant: DrugVariant): void {
    this.addToCart.emit(toDrugSearchItem(card, variant));
  }

  handlePageChange(nextPage: number): void {
    this.pageChange.emit(nextPage);
    this.alternativesTop()?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  isInCart(id: number): boolean {
    return this.cartDrugIds().has(id);
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }

  formatSavings(savingsAmount: number | null | undefined): { text: string; classes: string } | null {
    if (savingsAmount === null || savingsAmount === undefined) {
      return null;
    }
    if (savingsAmount > 0) {
      return {
        text: this.i18n.t('alt.saveAmount', { amount: this.i18n.formatPrice(savingsAmount) }),
        classes: 'bg-emerald-50 text-emerald-800 ring-1 ring-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:ring-emerald-800/70'
      };
    }
    if (savingsAmount < 0) {
      return {
        text: this.i18n.t('alt.moreExpensive', { amount: this.i18n.formatPrice(Math.abs(savingsAmount)) }),
        classes: 'bg-rose-50 text-rose-700 ring-1 ring-rose-200 dark:bg-rose-950/50 dark:text-rose-300 dark:ring-rose-800/70'
      };
    }
    return {
      text: this.i18n.t('alt.samePrice'),
      classes: 'bg-slate-100 text-[#475569] ring-1 ring-slate-200 dark:bg-slate-800 dark:text-slate-300 dark:ring-slate-700'
    };
  }
}
