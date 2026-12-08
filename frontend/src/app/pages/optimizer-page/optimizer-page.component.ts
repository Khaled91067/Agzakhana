import { Component, OnInit, inject } from '@angular/core';
import { Router } from '@angular/router';
import { OptimizerResultViewComponent } from '../../components/optimizer-result-view/optimizer-result-view.component';
import { SearchHeroComponent } from '../../components/search-hero/search-hero.component';
import { DrugSearchItem } from '../../core/models/drug.models';
import { SamplePrescription } from '../../core/models/order.models';
import { PrescriptionCartStore } from '../../core/stores/prescription-cart.store';

@Component({
  selector: 'app-optimizer-page',
  standalone: true,
  imports: [SearchHeroComponent, OptimizerResultViewComponent],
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

    <app-optimizer-result-view />
  `
})
export class OptimizerPageComponent implements OnInit {
  private readonly router = inject(Router);
  readonly cart = inject(PrescriptionCartStore);

  ngOnInit(): void {
    if (!this.cart.isOptimizing() && !this.cart.optimizationResult() && !this.cart.optimizationError()) {
      if (this.cart.count() > 0) {
        this.cart.optimize(false);
      } else {
        void this.router.navigateByUrl('/', { replaceUrl: true });
      }
    }
  }

  onDrugSelected(item: DrugSearchItem): void {
    void this.router.navigate(['/drug', item.id]);
  }

  onSampleSelected(sample: SamplePrescription): void {
    this.cart.selectSample(sample);
  }
}
