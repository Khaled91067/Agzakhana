import { Component, OnInit, inject } from '@angular/core';
import { Router, RouterOutlet } from '@angular/router';
import { NavbarComponent } from './components/ui/navbar/navbar.component';
import { PrescriptionDrawerComponent } from './components/prescription-drawer/prescription-drawer.component';
import { PrescriptionScannerComponent } from './components/prescription-scanner/prescription-scanner.component';
import { ToastComponent } from './components/ui/toast/toast.component';
import { DrugSearchItem } from './core/models/drug.models';
import { DrugApiService } from './core/services/drug-api.service';
import { I18nService } from './core/services/i18n.service';
import { NavigationService } from './core/services/navigation.service';
import { ThemeService } from './core/services/theme.service';
import { PrescriptionCartStore } from './core/stores/prescription-cart.store';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [
    RouterOutlet,
    NavbarComponent,
    PrescriptionDrawerComponent,
    PrescriptionScannerComponent,
    ToastComponent
  ],
  templateUrl: './app.html'
})
export class App implements OnInit {
  private readonly router = inject(Router);
  private readonly drugApi = inject(DrugApiService);
  private readonly _nav = inject(NavigationService);
  readonly cart = inject(PrescriptionCartStore);
  readonly theme = inject(ThemeService);
  readonly i18n = inject(I18nService);

  ngOnInit(): void {
    this.drugApi.loadCategoriesOnce();
    this.cart.loadSamplePrescriptions();
  }

  goHome(): void {
    void this.router.navigate(['/']);
  }

  openTriage(): void {
    void this.router.navigate(['/triage']);
  }

  onScannedDrugsAdded(payload: { drugs: DrugSearchItem[]; optimize: boolean }): void {
    this.cart.addScannedDrugs(payload.drugs, payload.optimize);
  }
}
