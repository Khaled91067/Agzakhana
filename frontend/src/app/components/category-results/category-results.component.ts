import { CommonModule } from '@angular/common';
import { Component, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import {
  DrugCategory,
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

@Component({
  selector: 'app-category-results',
  standalone: true,
  imports: [CommonModule, DrugThumbnailComponent, DosageChipsComponent, PaginationComponent],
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

  private readonly selectedVariantByBrand = signal<Record<number, number>>({});
  private readonly expandedBrands = signal<Record<number, boolean>>({});

  getSelectedVariant(card: GroupedDrugCard): DrugVariant | null {
    return getSelectedVariant(card, this.selectedVariantByBrand());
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
    this.drugSelected.emit(toDrugSearchItem(card, variant));
  }

  emitAdd(card: GroupedDrugCard, variant: DrugVariant): void {
    this.addToCart.emit(toDrugSearchItem(card, variant));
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
