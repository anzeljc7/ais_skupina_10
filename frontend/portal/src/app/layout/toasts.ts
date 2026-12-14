import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ToastService } from '../core/ui/toast.service';
import { Icon } from '../shared/icons';

@Component({
  selector: 'app-toasts',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon],
  template: `<div class="toasts" aria-live="polite">
    @for (t of toasts(); track t.id) {
      <div class="toast">
        <span class="t-icon"><app-icon [name]="t.icon" /></span>
        <div>
          <b>{{ t.title }}</b><span class="muted small">{{ t.text }}</span>
          @if (t.link) {<br /><a [routerLink]="t.link" (click)="dismiss(t.id)">Odpri</a>}
        </div>
        <button type="button" class="x-btn" aria-label="Zapri obvestilo" (click)="dismiss(t.id)"><app-icon name="x" /></button>
      </div>
    }
  </div>`,
})
export class Toasts {
  private readonly service = inject(ToastService);
  protected readonly toasts = this.service.toasts;
  protected dismiss(id: number): void {
    this.service.dismiss(id);
  }
}
