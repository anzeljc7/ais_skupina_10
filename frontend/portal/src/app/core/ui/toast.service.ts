import { Injectable, signal } from '@angular/core';
import { IconName } from '../../shared/icons';

export interface Toast {
  id: number;
  title: string;
  text: string;
  link?: string;
  icon: IconName;
}

/** Short notices at the top right; each disappears after 6 seconds. */
@Injectable({ providedIn: 'root' })
export class ToastService {
  readonly toasts = signal<Toast[]>([]);
  private next = 1;

  show(title: string, text: string, link?: string, icon: IconName = 'bell'): void {
    const toast: Toast = { id: this.next++, title, text, link, icon };
    this.toasts.update((list) => [...list, toast]);
    setTimeout(() => this.dismiss(toast.id), 6000);
  }

  dismiss(id: number): void {
    this.toasts.update((list) => list.filter((t) => t.id !== id));
  }

  clear(): void {
    this.toasts.set([]);
  }
}
