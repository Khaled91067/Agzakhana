import { CommonModule } from '@angular/common';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { DrugCategory } from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';

@Component({
  selector: 'app-category-nav',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './category-nav.component.html'
})
export class CategoryNavComponent {
  readonly i18n = inject(I18nService);
  readonly collapsedLimit = 8;

  readonly categories = input.required<DrugCategory[]>();
  readonly activeCategorySlug = input<string | null>(null);
  readonly categorySelected = output<DrugCategory>();

  private readonly userExpanded = signal(false);

  readonly showAll = computed(() => {
    if (this.userExpanded()) {
      return true;
    }
    const active = this.activeCategorySlug();
    if (!active) {
      return false;
    }
    const idx = this.categories().findIndex((c) => c.slug === active);
    return idx >= this.collapsedLimit;
  });

  readonly visibleCategories = computed(() =>
    this.showAll() ? this.categories() : this.categories().slice(0, this.collapsedLimit)
  );

  toggleExpanded(): void {
    this.userExpanded.set(!this.showAll());
  }
}
