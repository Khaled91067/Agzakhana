import { Routes } from '@angular/router';
import { HomePageComponent } from './pages/home-page/home-page.component';

export const routes: Routes = [
  { path: '', component: HomePageComponent },
  {
    path: 'drug/:id',
    loadComponent: () =>
      import('./pages/drug-page/drug-page.component').then((m) => m.DrugPageComponent)
  },
  {
    path: 'category/:slug',
    loadComponent: () =>
      import('./pages/category-page/category-page.component').then((m) => m.CategoryPageComponent)
  },
  {
    path: 'optimizer',
    loadComponent: () =>
      import('./pages/optimizer-page/optimizer-page.component').then((m) => m.OptimizerPageComponent)
  },
  {
    path: 'triage',
    loadComponent: () =>
      import('./pages/triage-page/symptom-triage.component').then((m) => m.SymptomTriageComponent)
  },
  { path: '**', redirectTo: '' }
];
