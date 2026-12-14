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
  private readonly timers = new Map<number, ReturnType<typeof setTimeout>>();
  readonly toasts = signal<ToastMessage[]>([]);

  show(text: string, variant: ToastVariant = 'success', durationMs = 2500): void {
    const id = this.nextId++;
    this.toasts.update((list) => {
      const overflowCount = Math.max(0, list.length - 3);
      for (let i = 0; i < overflowCount; i++) {
        this.clearTimer(list[i].id);
      }
      return [...list.slice(-3), { id, text, variant }];
    });

    const timer = setTimeout(() => {
      this.dismiss(id);
    }, durationMs);
    this.timers.set(id, timer);
  }

  dismiss(id: number): void {
    this.clearTimer(id);
    this.toasts.update((list) => list.filter((t) => t.id !== id));
  }

  private clearTimer(id: number): void {
    const handle = this.timers.get(id);
    if (handle !== undefined) {
      clearTimeout(handle);
      this.timers.delete(id);
    }
  }
}
