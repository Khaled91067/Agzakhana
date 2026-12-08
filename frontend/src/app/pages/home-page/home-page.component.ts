import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { CategoryNavComponent } from '../../components/category-nav/category-nav.component';
import { SearchHeroComponent } from '../../components/search-hero/search-hero.component';
import { DrugCategory, DrugSearchItem } from '../../core/models/drug.models';
import { SamplePrescription } from '../../core/models/order.models';
import { DrugApiService } from '../../core/services/drug-api.service';
import { PrescriptionCartStore } from '../../core/stores/prescription-cart.store';

@Component({
  selector: 'app-home-page',
  standalone: true,
  imports: [SearchHeroComponent, CategoryNavComponent],
  template: `
    <app-search-hero
      [showLandingState]="true"
      [cartDrugIds]="cart.drugIds()"
      [samplePrescriptions]="cart.samplePrescriptions()"
      [isLoadingSamples]="cart.isLoadingSamples()"
      [searchTextOverride]="''"
      (drugSelected)="onDrugSelected($event)"
      (addToCart)="cart.addSearchItem($event)"
      (sampleSelected)="onSampleSelected($event)"
    />

    <app-category-nav
      [categories]="drugApi.categories()"
      [activeCategorySlug]="null"
      (categorySelected)="onCategorySelected($event)"
    />
  `
})
export class HomePageComponent {
  private readonly router = inject(Router);
  readonly drugApi = inject(DrugApiService);
  readonly cart = inject(PrescriptionCartStore);

  onDrugSelected(item: DrugSearchItem): void {
    void this.router.navigate(['/drug', item.id]);
  }

  onCategorySelected(category: DrugCategory): void {
    void this.router.navigate(['/category', category.slug]);
  }

  onSampleSelected(sample: SamplePrescription): void {
    this.cart.selectSample(sample);
  }
}
