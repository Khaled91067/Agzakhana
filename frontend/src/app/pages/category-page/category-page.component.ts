import { Component, DestroyRef, OnDestroy, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { CategoryNavComponent } from '../../components/category-nav/category-nav.component';
import { CategoryResultsComponent } from '../../components/category-results/category-results.component';
import { SearchHeroComponent } from '../../components/search-hero/search-hero.component';
import { DrugCategory, DrugSearchItem, GroupedDrugCard } from '../../core/models/drug.models';
import { SamplePrescription } from '../../core/models/order.models';
import { DrugApiService } from '../../core/services/drug-api.service';
import { I18nService } from '../../core/services/i18n.service';
import { NavigationService } from '../../core/services/navigation.service';
import { PrescriptionCartStore } from '../../core/stores/prescription-cart.store';

@Component({
  selector: 'app-category-page',
  standalone: true,
  imports: [SearchHeroComponent, CategoryNavComponent, CategoryResultsComponent],
  template: `
    <app-search-hero
      [showLandingState]="false"
      [cartDrugIds]="cart.drugIds()"
      [samplePrescriptions]="cart.samplePrescriptions()"
      [isLoadingSamples]="cart.isLoadingSamples()"
      [searchTextOverride]="null"
      (drugSelected)="onDrugSelected($event)"
      (addToCart)="cart.addSearchItem($event)"
      (sampleSelected)="onSampleSelected($event)"
    />

    <app-category-nav
      [categories]="drugApi.categories()"
      [activeCategorySlug]="slug()"
      (categorySelected)="onCategorySelected($event)"
    />

    <app-category-results
      [category]="activeCategory()"
      [results]="results()"
      [page]="currentPage()"
      [pageSize]="pageSize()"
      [totalPages]="totalPages()"
      [totalCount]="totalCount()"
      [isLoading]="isLoading()"
      [error]="error()"
      [cartDrugIds]="cart.drugIds()"
      (drugSelected)="onDrugSelected($event)"
      (addToCart)="cart.addSearchItem($event)"
      (clearCategory)="nav.goBack()"
      (pageChange)="onPageChange($event)"
    />
  `
})
export class CategoryPageComponent implements OnDestroy {
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly drugApi = inject(DrugApiService);
  readonly i18n = inject(I18nService);
  readonly nav = inject(NavigationService);
  readonly cart = inject(PrescriptionCartStore);

  readonly slug = input.required<string>();
  readonly page = input<string | undefined>(undefined);

  private loadSub: Subscription | null = null;

  readonly activeCategory = signal<DrugCategory | null>(null);
  readonly results = signal<GroupedDrugCard[]>([]);
  readonly currentPage = signal(1);
  readonly pageSize = signal(12);
  readonly totalPages = signal(0);
  readonly totalCount = signal(0);
  readonly isLoading = signal(false);
  readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      const currentSlug = this.slug();
      const parsedPage = Math.max(1, Number(this.page()) || 1);
      if (!currentSlug) {
        void this.router.navigateByUrl('/', { replaceUrl: true });
        return;
      }

      untracked(() => {
        const cached = this.drugApi.categories().find((c) => c.slug === currentSlug) ?? null;
        if (cached) {
          this.activeCategory.set(cached);
        } else if (this.activeCategory()?.slug !== currentSlug) {
          this.activeCategory.set({
            id: 0,
            slug: currentSlug,
            nameEn: currentSlug,
            nameAr: currentSlug,
            icon: '',
            displayOrder: 0,
            drugCount: 0
          });
        }

        this.loadCategory(currentSlug, parsedPage);
      });
    });
  }

  ngOnDestroy(): void {
    this.loadSub?.unsubscribe();
  }

  onCategorySelected(category: DrugCategory): void {
    void this.router.navigate(['/category', category.slug]);
  }

  onPageChange(nextPage: number): void {
    if (nextPage < 1) {
      return;
    }
    void this.router.navigate(['/category', this.slug()], {
      queryParams: nextPage > 1 ? { page: nextPage } : {}
    });
  }

  onDrugSelected(item: DrugSearchItem): void {
    void this.router.navigate(['/drug', item.id]);
  }

  onSampleSelected(sample: SamplePrescription): void {
    this.cart.selectSample(sample);
  }

  private loadCategory(categorySlug: string, pageNum: number): void {
    this.loadSub?.unsubscribe();
    this.currentPage.set(pageNum);
    this.isLoading.set(true);
    this.error.set(null);

    this.loadSub = this.drugApi
      .getDrugsByCategory(categorySlug, pageNum, 12)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          if (this.slug() !== categorySlug) {
            return;
          }
          if (response.category) {
            this.activeCategory.set(response.category);
          }
          this.results.set(response.drugs.items);
          this.currentPage.set(response.drugs.page);
          this.pageSize.set(response.drugs.pageSize);
          this.totalPages.set(response.drugs.totalPages);
          this.totalCount.set(response.drugs.totalCount);
          this.isLoading.set(false);
        },
        error: () => {
          if (this.slug() !== categorySlug) {
            return;
          }
          this.isLoading.set(false);
          this.error.set(this.i18n.t('app.loadCategoryError'));
        }
      });
  }
}
