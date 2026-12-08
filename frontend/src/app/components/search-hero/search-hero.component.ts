import { CommonModule } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  OnInit,
  computed,
  effect,
  inject,
  input,
  output,
  signal
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  catchError,
  debounceTime,
  distinctUntilChanged,
  map,
  of,
  switchMap,
  tap
} from 'rxjs';
import {
  DrugSearchItem,
  DrugVariant,
  GroupedDrugCard,
  PagedResult
} from '../../core/models/drug.models';
import { SamplePrescription } from '../../core/models/order.models';
import { DrugApiService } from '../../core/services/drug-api.service';
import { I18nService } from '../../core/services/i18n.service';
import { DrugThumbnailComponent } from '../drug-thumbnail/drug-thumbnail.component';

@Component({
  selector: 'app-search-hero',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule, DrugThumbnailComponent],
  templateUrl: './search-hero.component.html'
})
export class SearchHeroComponent implements OnInit {
  private readonly drugApi = inject(DrugApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  readonly i18n = inject(I18nService);

  readonly showLandingState = input.required<boolean>();
  readonly cartDrugIds = input.required<Set<number>>();
  readonly samplePrescriptions = input.required<SamplePrescription[]>();
  readonly isLoadingSamples = input<boolean>(false);
  readonly searchTextOverride = input<string | null>(null);

  readonly drugSelected = output<DrugSearchItem>();
  readonly addToCart = output<DrugSearchItem>();
  readonly sampleSelected = output<SamplePrescription>();

  readonly searchControl = new FormControl('', { nonNullable: true });
  readonly quickSuggestions = computed(() =>
    this.i18n.isRtl()
      ? [
          { label: 'بانادول إكسترا', query: 'Panadol Extra' },
          { label: 'أوجمنتين 1 جم', query: 'Augmentin' },
          { label: 'كونكور 5 مجم', query: 'Concor' },
          { label: 'كتافلام 50 مجم', query: 'Cataflam' },
          { label: 'كونجستال', query: 'Congestal' }
        ]
      : [
          { label: 'Panadol Extra', query: 'Panadol Extra' },
          { label: 'Augmentin 1gm', query: 'Augmentin' },
          { label: 'Concor 5mg', query: 'Concor' },
          { label: 'Cataflam 50mg', query: 'Cataflam' },
          { label: 'Congestal', query: 'Congestal' }
        ]
  );

  readonly trackedPharmacies = [
    'Seif',
    'Chefaa',
    'Al-Fouad',
    'Tay',
    'Al Masry',
    'Delmar & Attalla'
  ] as const;

  readonly searchResults = signal<GroupedDrugCard[]>([]);
  readonly searchPage = signal(1);
  readonly searchPageSize = 10;
  readonly searchTotalCount = signal(0);
  readonly searchTotalPages = signal(0);
  readonly isSearching = signal(false);
  readonly showDropdown = signal(false);
  readonly searchError = signal<string | null>(null);
  readonly hasSearched = signal(false);
  readonly highlightedIndex = signal(-1);

  readonly activeOptionId = computed(() =>
    this.showDropdown() && this.highlightedIndex() >= 0
      ? `search-option-${this.highlightedIndex()}`
      : null
  );

  readonly maxCollapsedChips = 4;
  private readonly selectedVariantByBrand = signal<Record<number, number>>({});
  private readonly expandedBrands = signal<Record<number, boolean>>({});

  constructor() {
    effect(() => {
      const text = this.searchTextOverride();
      if (text !== null) {
        this.searchControl.setValue(text, { emitEvent: false });
        this.showDropdown.set(false);
      }
    });
  }

  ngOnInit(): void {
    this.searchControl.valueChanges
      .pipe(
        map((value) => value.trim()),
        debounceTime(400),
        distinctUntilChanged(),
        tap((query) => {
          this.searchError.set(null);
          if (query.length < 2) {
            this.searchResults.set([]);
            this.searchPage.set(1);
            this.searchTotalCount.set(0);
            this.searchTotalPages.set(0);
            this.hasSearched.set(false);
            this.showDropdown.set(false);
            this.isSearching.set(false);
          } else {
            this.searchPage.set(1);
            this.isSearching.set(true);
            this.showDropdown.set(true);
          }
        }),
        switchMap((query) => {
          if (query.length < 2) {
            return of<PagedResult<GroupedDrugCard> | null>(null);
          }

          return this.drugApi.searchDrugs(query, 1, this.searchPageSize).pipe(
            catchError(() => {
              this.searchError.set(this.i18n.t('hero.searchError'));
              return of<PagedResult<GroupedDrugCard>>({
                items: [],
                page: 1,
                pageSize: this.searchPageSize,
                totalCount: 0,
                totalPages: 0,
                hasPreviousPage: false,
                hasNextPage: false
              });
            })
          );
        }),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((result) => {
        this.isSearching.set(false);
        if (result === null) {
          return;
        }
        this.hasSearched.set(true);
        this.searchResults.set(result.items);
        this.searchPage.set(result.page);
        this.searchTotalCount.set(result.totalCount);
        this.searchTotalPages.set(result.totalPages);
        this.highlightedIndex.set(-1);
        this.showDropdown.set(true);
      });
  }

  getSampleBadge(sample: SamplePrescription, index: number): { label: string; classes: string } {
    const haystack = `${sample.title} ${sample.description} ${sample.titleAr ?? ''} ${sample.descriptionAr ?? ''}`.toLowerCase();
    if (
      haystack.includes('interaction') ||
      haystack.includes('duplicat') ||
      haystack.includes('paracetamol') ||
      haystack.includes('تفاعل') ||
      haystack.includes('تكرار') ||
      haystack.includes('باراسيتامول')
    ) {
      return {
        label: this.i18n.t('hero.sampleBadgeSafety'),
        classes: 'bg-rose-50 text-rose-700 ring-1 ring-rose-200 dark:bg-rose-950/50 dark:text-rose-300 dark:ring-rose-800/70'
      };
    }
    if (
      index === 0 ||
      haystack.includes('saving') ||
      haystack.includes('cheaper') ||
      haystack.includes('توفير')
    ) {
      return {
        label: this.i18n.t('hero.sampleBadgeSavings'),
        classes: 'bg-emerald-50 text-emerald-800 ring-1 ring-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:ring-emerald-800/70'
      };
    }
    return {
      label: this.i18n.t('hero.sampleBadgeMulti'),
      classes: 'bg-blue-50 text-[#0B1F3A] ring-1 ring-blue-200/70 dark:bg-blue-950/60 dark:text-blue-200 dark:ring-blue-800/70'
    };
  }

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

  selectVariant(brandId: number, variantId: number, event: Event): void {
    event.stopPropagation();
    this.selectedVariantByBrand.update((current) => ({
      ...current,
      [brandId]: variantId
    }));
  }

  isBrandExpanded(brandId: number): boolean {
    return !!this.expandedBrands()[brandId];
  }

  toggleBrandExpanded(brandId: number, event: Event): void {
    event.stopPropagation();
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

  selectBrandVariant(card: GroupedDrugCard, variant: DrugVariant): void {
    this.showDropdown.set(false);
    this.highlightedIndex.set(-1);
    this.searchControl.setValue(this.i18n.pickName(card.baseBrandName, card.baseBrandNameAr).primary, { emitEvent: false });
    this.drugSelected.emit(this.toSearchItem(card, variant));
  }

  onAddVariantClick(card: GroupedDrugCard, variant: DrugVariant, event: Event): void {
    event.stopPropagation();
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

  changeSearchPage(nextPage: number, event: Event): void {
    event.stopPropagation();
    const query = this.searchControl.value.trim();
    if (query.length < 2 || nextPage < 1 || nextPage > this.searchTotalPages() || this.isSearching()) {
      return;
    }

    this.isSearching.set(true);
    this.searchError.set(null);

    this.drugApi
      .searchDrugs(query, nextPage, this.searchPageSize)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.isSearching.set(false);
          this.searchResults.set(result.items);
          this.searchPage.set(result.page);
          this.searchTotalCount.set(result.totalCount);
          this.searchTotalPages.set(result.totalPages);
          this.highlightedIndex.set(-1);
          this.showDropdown.set(true);
        },
        error: () => {
          this.isSearching.set(false);
          this.searchError.set(this.i18n.t('hero.searchError'));
        }
      });
  }

  searchRangeStart(): number {
    const total = this.searchTotalCount();
    if (total <= 0) {
      return 0;
    }
    return Math.min((this.searchPage() - 1) * this.searchPageSize + 1, total);
  }

  searchRangeEnd(): number {
    const total = this.searchTotalCount();
    if (total <= 0) {
      return 0;
    }
    return Math.min(this.searchPage() * this.searchPageSize, total);
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    const target = event.target as HTMLElement | null;
    if (!target) {
      return;
    }
    const container = this.hostRef.nativeElement.querySelector('[data-search-container]');
    if (container && !container.contains(target)) {
      this.showDropdown.set(false);
      this.highlightedIndex.set(-1);
    }
  }

  onSearchFocus(): void {
    const query = this.searchControl.value.trim();
    if (query.length >= 2 && (this.searchResults().length > 0 || this.hasSearched() || this.searchError())) {
      this.showDropdown.set(true);
    }
  }

  onSearchKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      this.showDropdown.set(false);
      this.highlightedIndex.set(-1);
      return;
    }

    const results = this.searchResults();
    if (!this.showDropdown() || results.length === 0) {
      return;
    }

    if (event.key === 'ArrowDown') {
      event.preventDefault();
      const next = (this.highlightedIndex() + 1) % results.length;
      this.highlightedIndex.set(next);
      document.getElementById(`search-option-${next}`)?.scrollIntoView({ block: 'nearest' });
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      const current = this.highlightedIndex();
      const next = current <= 0 ? results.length - 1 : current - 1;
      this.highlightedIndex.set(next);
      document.getElementById(`search-option-${next}`)?.scrollIntoView({ block: 'nearest' });
    } else if (event.key === 'Enter') {
      const idx = this.highlightedIndex();
      if (idx >= 0 && idx < results.length) {
        event.preventDefault();
        const card = results[idx];
        const active = this.getSelectedVariant(card);
        if (active) {
          this.selectBrandVariant(card, active);
        }
      }
    }
  }

  applyQuickSuggestion(term: string): void {
    this.searchControl.setValue(term);
    this.highlightedIndex.set(-1);
    this.showDropdown.set(true);
  }

  clearSearch(): void {
    this.searchControl.setValue('');
    this.searchResults.set([]);
    this.searchPage.set(1);
    this.searchTotalCount.set(0);
    this.searchTotalPages.set(0);
    this.hasSearched.set(false);
    this.searchError.set(null);
    this.highlightedIndex.set(-1);
    this.showDropdown.set(false);
  }

  isInCart(id: number): boolean {
    return this.cartDrugIds().has(id);
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }
}
