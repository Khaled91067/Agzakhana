import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  OptimizeOrderRequest,
  OptimizeOrderResponse,
  SamplePrescription
} from '../models/order.models';

@Injectable({
  providedIn: 'root'
})
export class OrderApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBase = `${environment.apiBaseUrl}/api/orders`;

  optimizeOrder(request: OptimizeOrderRequest): Observable<OptimizeOrderResponse> {
    return this.http.post<OptimizeOrderResponse>(`${this.apiBase}/optimize`, request);
  }

  getSamplePrescriptions(): Observable<SamplePrescription[]> {
    return this.http.get<SamplePrescription[]>(`${this.apiBase}/sample-prescriptions`);
  }
}
