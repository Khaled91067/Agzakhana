import { Injectable, inject, signal } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable, catchError, of } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  CategoryDrugsResponse,
  DrugAlternativesResponse,
  DrugAvailabilityResponse,
  DrugCategory,
  DrugDetails,
  GroupedDrugCard,
  InteractionCheckResponse,
  PagedResult,
  PrescriptionScanResponse
} from '../models/drug.models';

@Injectable({
  providedIn: 'root'
})
export class DrugApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBase = `${environment.apiBaseUrl}/api/drugs`;
  private readonly categoriesBase = `${environment.apiBaseUrl}/api/categories`;
  private readonly aiBase = `${environment.apiBaseUrl}/api/ai`;

  readonly categories = signal<DrugCategory[]>([]);
  private categoriesLoaded = false;

  loadCategoriesOnce(): void {
    if (this.categoriesLoaded) {
      return;
    }
    this.categoriesLoaded = true;
    this.getCategories()
      .pipe(catchError(() => of<DrugCategory[]>([])))
      .subscribe((cats) => this.categories.set(cats));
  }

  searchDrugs(query: string, page = 1, pageSize = 10): Observable<PagedResult<GroupedDrugCard>> {
    const params = new HttpParams()
      .set('q', query)
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    return this.http.get<PagedResult<GroupedDrugCard>>(`${this.apiBase}/search`, { params });
  }

  getCategories(): Observable<DrugCategory[]> {
    return this.http.get<DrugCategory[]>(this.categoriesBase);
  }

  getDrugsByCategory(
    slug: string,
    page = 1,
    pageSize = 12
  ): Observable<CategoryDrugsResponse> {
    const params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString());

    return this.http.get<CategoryDrugsResponse>(
      `${this.categoriesBase}/${encodeURIComponent(slug)}/drugs`,
      { params }
    );
  }

  getDrugDetails(id: number): Observable<DrugDetails> {
    return this.http.get<DrugDetails>(`${this.apiBase}/${id}`);
  }

  getDrugAlternatives(
    id: number,
    page = 1,
    pageSize = 12,
    cheaperOnly = false,
    exactConcentration = false
  ): Observable<DrugAlternativesResponse> {
    const params = new HttpParams()
      .set('page', page.toString())
      .set('pageSize', pageSize.toString())
      .set('cheaperOnly', String(cheaperOnly))
      .set('exactConcentration', String(exactConcentration));

    return this.http.get<DrugAlternativesResponse>(`${this.apiBase}/${id}/alternatives`, { params });
  }

  getDrugAvailability(
    id: number,
    forceRefresh = false
  ): Observable<DrugAvailabilityResponse> {
    const params = new HttpParams().set('forceRefresh', String(forceRefresh));
    return this.http.get<DrugAvailabilityResponse>(`${this.apiBase}/${id}/availability`, { params });
  }

  scanPrescription(file: File): Observable<PrescriptionScanResponse> {
    const formData = new FormData();
    formData.append('file', file);
    return this.http.post<PrescriptionScanResponse>(`${this.aiBase}/scan-prescription`, formData);
  }

  checkInteractions(drugIds: number[]): Observable<InteractionCheckResponse> {
    return this.http.post<InteractionCheckResponse>(`${this.aiBase}/check-interactions`, { drugIds });
  }
}
