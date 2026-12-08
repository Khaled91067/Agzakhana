import { Injectable, signal } from '@angular/core';

export type ToastVariant = 'success' | 'info' | 'warning';

export interface ToastMessage {
  id: number;
  text: string;
  variant: ToastVariant;
}

@Injectable({
  providedIn: 'root'
})
export class ToastService {
  private nextId = 1;
  readonly toasts = signal<ToastMessage[]>([]);

  show(text: string, variant: ToastVariant = 'success', durationMs = 2500): void {
    const id = this.nextId++;
    this.toasts.update((list) => [...list.slice(-3), { id, text, variant }]);

    window.setTimeout(() => {
      this.dismiss(id);
    }, durationMs);
  }

  dismiss(id: number): void {
    this.toasts.update((list) => list.filter((t) => t.id !== id));
  }
}
