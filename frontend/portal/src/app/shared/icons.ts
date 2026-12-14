import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

type Shape =
  | { path: string }
  | { circle: [cx: number, cy: number, r: number] }
  | { rect: [x: number, y: number, w: number, h: number, rx: number] };

/** Outline icons, 24x24 (the same set as the mock). */
const ICONS = {
  shield: [{ path: 'M12 3l7 3v5c0 5-3.5 8.5-7 10-3.5-1.5-7-5-7-10V6z' }, { path: 'M9 12l2 2 4-4' }],
  file: [{ path: 'M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z' }, { path: 'M14 3v5h5M9 13h6M9 17h4' }],
  camera: [
    { path: 'M4 8h3l2-3h6l2 3h3a1 1 0 0 1 1 1v9a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z' },
    { circle: [12, 13, 3.5] },
  ],
  check: [{ path: 'M5 12l5 5L20 7' }],
  clock: [{ circle: [12, 12, 9] }, { path: 'M12 7v5l3 2' }],
  download: [{ path: 'M12 4v11M7 10l5 5 5-5M5 20h14' }],
  upload: [{ path: 'M12 16V5M7 10l5-5 5 5M5 20h14' }],
  chevron: [{ path: 'M9 6l6 6-6 6' }],
  back: [{ path: 'M15 6l-6 6 6 6' }],
  alert: [{ circle: [12, 12, 9] }, { path: 'M12 8v5M12 16v.01' }],
  x: [{ path: 'M6 6l12 12M18 6L6 18' }],
  plus: [{ path: 'M12 5v14M5 12h14' }],
  lock: [{ rect: [5, 11, 14, 10, 2] }, { path: 'M8 11V7a4 4 0 0 1 8 0v4' }],
  mail: [{ rect: [3, 5, 18, 14, 2] }, { path: 'M3 7l9 6 9-6' }],
  bell: [{ path: 'M6 17v-6a6 6 0 0 1 12 0v6l1.5 2h-15z' }, { path: 'M10 21h4' }],
  bolt: [{ path: 'M13 3L5 14h6l-1 7 8-11h-6z' }],
} satisfies Record<string, Shape[]>;

export type IconName = keyof typeof ICONS;

@Component({
  selector: 'app-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { style: 'display: contents' },
  template: `<svg class="ic" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"
      stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
      @for (s of shapes(); track $index) {
        @if ('path' in s) {
          <svg:path [attr.d]="s.path" />
        } @else if ('circle' in s) {
          <svg:circle [attr.cx]="s.circle[0]" [attr.cy]="s.circle[1]" [attr.r]="s.circle[2]" />
        } @else {
          <svg:rect [attr.x]="s.rect[0]" [attr.y]="s.rect[1]" [attr.width]="s.rect[2]" [attr.height]="s.rect[3]" [attr.rx]="s.rect[4]" />
        }
      }
    </svg>`,
})
export class Icon {
  readonly name = input.required<IconName>();
  protected readonly shapes = computed<Shape[]>(() => ICONS[this.name()]);
}
