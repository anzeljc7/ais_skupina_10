// Small shared pieces: status pill, licence plate, collapsible "more" section, upload slot and photo tile.
import { ChangeDetectionStrategy, Component, Directive, computed, input, output, signal } from '@angular/core';
import { STATUS, SlotDef } from '../core/labels';
import { size } from '../core/format';
import { Status } from '../core/models';
import { Icon } from './icons';

@Component({
  selector: 'app-status-pill',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { style: 'display: contents' },
  template: `<span class="pill {{ info().tone }}">{{ info().label }}</span>`,
})
export class StatusPill {
  readonly status = input.required<Status>();
  protected readonly info = computed(() => STATUS[this.status()]);
}

@Component({
  selector: 'app-plate',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { style: 'display: contents' },
  template: `@if (registration()) {<span class="plate">{{ registration() }}</span>}`,
})
export class Plate {
  readonly registration = input<string>();
}

/** Remembers which sections are open while the app runs (like the mock across re-renders). */
const openSections = new Map<string, boolean>();

@Component({
  selector: 'app-more',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { style: 'display: contents' },
  template: `<details class="more" [open]="open()" (toggle)="toggled($event)">
    <summary [attr.data-action]="action()"><app-icon name="chevron" />{{ title() }}</summary>
    <ng-content />
  </details>`,
})
export class More {
  readonly key = input.required<string>();
  readonly title = input.required<string>();
  readonly action = input<string>();
  protected readonly open = computed(() => openSections.get(this.key()) ?? false);

  protected toggled(e: Event): void {
    openSections.set(this.key(), (e.target as HTMLDetailsElement).open);
  }
}

export interface PickedFile {
  name: string;
  size: number;
}

const ACCEPT_DOCS = '.pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png';

/** Base for a drop target: a dragged file over the element, dropped or chosen in the file dialog. */
@Directive()
abstract class FileTarget {
  readonly picked = output<File>();
  readonly removed = output<void>();
  protected readonly dragging = signal(false);

  protected over(e: DragEvent): void {
    e.preventDefault();
    this.dragging.set(true);
  }
  protected drop(e: DragEvent): void {
    e.preventDefault();
    this.dragging.set(false);
    const file = e.dataTransfer?.files[0];
    if (file) this.picked.emit(file);
  }
  protected choose(e: Event): void {
    const el = e.target as HTMLInputElement;
    const file = el.files?.[0];
    if (file) this.picked.emit(file);
    el.value = '';
  }
}

@Component({
  selector: 'app-upload-slot',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { style: 'display: contents' },
  template: `<div class="drop" [class.filled]="file()" [class.drag]="dragging()" [attr.data-slot]="def().slot"
      (dragover)="over($event)" (dragleave)="dragging.set(false)" (drop)="drop($event)">
    <span class="drop-icon"><app-icon [name]="file() ? 'check' : def().slot.startsWith('foto') ? 'camera' : 'file'" /></span>
    <div class="grow">
      <b>{{ def().label }}</b>
      @if (def().need === 'req') {<span class="tag req">obvezno</span>}
      @if (def().need === 'rec') {<span class="tag rec">priporočeno</span>}
      @if (file(); as f) {
        <div class="file">{{ f.name }} · {{ fileSize() }}</div>
      } @else {
        <div class="hint">{{ def().hint || 'PDF, JPG ali PNG' }}</div>
      }
    </div>
    @if (file()) {
      <button type="button" class="btn small" data-action="remove-document" (click)="removed.emit()">Odstrani</button>
    } @else {
      <label class="btn small file-btn"><app-icon name="upload" />Naloži
        <input type="file" [accept]="accept" data-action="upload-document" (change)="choose($event)"
          [attr.aria-label]="'Naloži: ' + def().label" />
      </label>
    }
  </div>`,
})
export class UploadSlot extends FileTarget {
  readonly def = input.required<SlotDef>();
  readonly file = input<PickedFile>();
  protected readonly accept = ACCEPT_DOCS;
  protected readonly fileSize = computed(() => size(this.file()?.size ?? 0));
}

@Component({
  selector: 'app-photo-tile',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { style: 'display: contents' },
  template: `@if (file()) {
      <div class="photo filled" [attr.data-slot]="def().slot" [title]="file()!.name">
        <app-icon name="check" /><span>{{ def().label }}</span>
        <button type="button" class="x" data-action="remove-document" (click)="removed.emit()"
          [attr.aria-label]="'Odstrani fotografijo ' + def().label"><app-icon name="x" /></button>
      </div>
    } @else {
      <label class="photo" [class.drag]="dragging()" [attr.data-slot]="def().slot"
        (dragover)="over($event)" (dragleave)="dragging.set(false)" (drop)="drop($event)">
        <app-icon name="camera" /><span>{{ def().label }}</span>
        <input type="file" accept="image/jpeg,image/png" capture="environment" data-action="upload-document"
          (change)="choose($event)" [attr.aria-label]="'Fotografija ' + def().label" />
      </label>
    }`,
})
export class PhotoTile extends FileTarget {
  readonly def = input.required<SlotDef>();
  readonly file = input<PickedFile>();
}
