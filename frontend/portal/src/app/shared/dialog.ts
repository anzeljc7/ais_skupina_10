import { AfterViewInit, ChangeDetectionStrategy, Component, ElementRef, inject, output } from '@angular/core';

/** Modal window over a backdrop; closes on Escape or a click on the backdrop. Shown with @if by its parent. */
@Component({
  selector: 'app-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'closed.emit()' },
  template: `<div class="modal-backdrop" (click)="$event.target === $event.currentTarget && closed.emit()">
    <div class="modal" role="dialog" aria-modal="true" tabindex="-1"><ng-content /></div>
  </div>`,
})
export class Dialog implements AfterViewInit {
  readonly closed = output<void>();
  private readonly host = inject(ElementRef<HTMLElement>);

  ngAfterViewInit(): void {
    (this.host.nativeElement.querySelector('.modal') as HTMLElement).focus();
  }
}
