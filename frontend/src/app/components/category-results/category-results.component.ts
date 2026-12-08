import { CommonModule } from '@angular/common';
import { Component, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import {
  DrugCategory,
  DrugSearchItem,
  DrugVariant,
  GroupedDrugCard
} from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';
import { DrugThumbnailComponent } from '../drug-thumbnail/drug-thumbnail.component';
import { PaginationComponent } from '../pagination/pagination.component';

@Component({
  selector: 'app-category-results',
  standalone: true,
  imports: [CommonModule, DrugThumbnailComponent, PaginationComponent],
  templateUrl: './category-results.component.html'
})
export class CategoryResultsComponent {
  readonly i18n = inject(I18nService);
  private readonly resultsTop = viewChild<ElementRef<HTMLElement>>('resultsTop');

  readonly category = input<DrugCategory | null>(null);
  readonly results = input.required<GroupedDrugCard[]>();
  readonly page = input<number>(1);
  readonly pageSize = input<number>(12);
  readonly totalPages = input<number>(0);
  readonly totalCount = input<number>(0);
  readonly isLoading = input<boolean>(false);
  readonly error = input<string | null>(null);
  readonly cartDrugIds = input.required<Set<number>>();

  readonly drugSelected = output<DrugSearchItem>();
  readonly addToCart = output<DrugSearchItem>();
  readonly clearCategory = output<void>();
  readonly pageChange = output<number>();

  readonly maxCollapsedChips = 4;
  private readonly selectedVariantByBrand = signal<Record<number, number>>({});
  private readonly expandedBrands = signal<Record<number, boolean>>({});

  getSelectedVariant(card: GroupedDrugCard): DrugVariant | null {
    if (!card.variants || card.variants.length === 0) {
      return null;
    }

    const chosenId = this.selectedVariantByBrand()[card.brandId];
    if (chosenId !== undefined) {
      const found = card.variants.find((v) => v.id === chosenId);
      if (found) {
        return found;
      }
    }

    return card.variants.find((v) => v.stockStatus === 'in_stock') ?? card.variants[0];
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

  getVisibleVariants(card: GroupedDrugCard, active: DrugVariant): DrugVariant[] {
    if (this.isBrandExpanded(card.brandId) || card.variants.length <= this.maxCollapsedChips) {
      return card.variants;
    }

    const head = card.variants.slice(0, this.maxCollapsedChips);
    if (head.some((v) => v.id === active.id)) {
      return head;
    }

    return [...card.variants.slice(0, this.maxCollapsedChips - 1), active];
  }

  getChipClasses(variant: DrugVariant, isSelected: boolean): string {
    if (isSelected) {
      return 'border-[#0B1F3A] bg-[#0B1F3A] text-white shadow-2xs dark:border-white dark:bg-white dark:text-[#0B1F3A]';
    }
    if (variant.stockStatus === 'out_of_stock') {
      return 'border-red-200 bg-red-50 text-red-700 hover:border-red-300 dark:border-red-800/60 dark:bg-red-950/40 dark:text-red-300 dark:hover:border-red-700';
    }
    return 'border-slate-300/80 bg-slate-100/80 text-slate-700 hover:border-slate-400/80 hover:bg-slate-200/70 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-200 dark:hover:border-slate-500 dark:hover:bg-slate-800';
  }

  emitSelect(card: GroupedDrugCard, variant: DrugVariant): void {
    this.drugSelected.emit(this.toSearchItem(card, variant));
  }

  emitAdd(card: GroupedDrugCard, variant: DrugVariant): void {
    this.addToCart.emit(this.toSearchItem(card, variant));
  }

  private toSearchItem(card: GroupedDrugCard, variant: DrugVariant): DrugSearchItem {
    return {
      id: variant.id,
      commercialNameEn: variant.fullName,
      commercialNameAr: variant.nameAr ?? card.baseBrandNameAr ?? '',
      concentration: variant.concentration,
      route: variant.route,
      manufacturer: null,
      referencePriceEgp: variant.price,
      imageUrl: variant.imageUrl ?? card.imageUrl ?? null,
      categorySlug: card.categorySlug,
      categoryNameEn: card.categoryNameEn,
      categoryNameAr: card.categoryNameAr
    };
  }

  handlePageChange(nextPage: number): void {
    this.pageChange.emit(nextPage);
    this.resultsTop()?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  isInCart(id: number): boolean {
    return this.cartDrugIds().has(id);
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }
}
