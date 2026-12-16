import { ChangeDetectionStrategy, Component, computed, effect, inject, input, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { vehicleName } from '../../core/application';
import { FORMAT_PIPES } from '../../core/format';
import { MessageKind } from '../../core/models';
import { ApplicationStore } from '../../core/store/application.store';
import { Icon, IconName } from '../../shared/icons';

const KIND_ICON: Partial<Record<MessageKind, IconName>> = {
  offer: 'shield',
  supplement: 'file',
  policy: 'check',
  rejection: 'alert',
};

/** Simulated inbox (no real e-mail is sent): list and reader; opening a message marks it read. */
@Component({
  selector: 'app-messages-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, FORMAT_PIPES],
  template: `<div class="container">
    <div class="page-head"><div><h1>Sporočila</h1><p>Obvestila o vaših vlogah in zavarovanjih.</p></div></div>
    <div class="inbox">
      <div class="rows"><ul class="msg-list">
        @for (m of store.sortedMessages(); track m.id) {
          <li><a [routerLink]="['/sporocila', m.id]" data-action="open-message" [class.unread]="!m.read" [class.sel]="m.id === id()">
            <span class="msg-icon {{ m.kind }}"><app-icon [name]="icon(m.kind)" /></span>
            <span><div class="subj">{{ m.subject }}</div><time>{{ m.at | date: 'time' }}</time></span></a></li>
        } @empty {
          <li class="empty">{{ store.loaded() ? 'Ni sporočil.' : 'Nalagamo …' }}</li>
        }
      </ul></div>
      <section class="card reader">
        @if (selected(); as m) {
          <span class="msg-icon {{ m.kind }}"><app-icon [name]="icon(m.kind)" /></span>
          <h2>{{ m.subject }}</h2>
          <p class="muted small">{{ m.at | date: 'time' }}@if (vehicle()) { · {{ vehicle() }}}</p>
          <p class="body">{{ m.body }}</p>
          <div class="actions">
            <a class="btn primary" [routerLink]="['/vloga', m.applicationId]" data-action="open-application">{{ cta() }}<app-icon name="chevron" /></a>
            <button type="button" class="btn link" data-action="mark-message-unread" (click)="markUnread(m.id)">Označi kot neprebrano</button>
          </div>
        } @else {
          <div class="empty"><app-icon name="mail" /><p style="margin-top:8px">Izberite sporočilo.</p></div>
        }
      </section>
    </div>
  </div>`,
})
export class MessagesPage {
  readonly id = input<string>();
  protected readonly store = inject(ApplicationStore);
  private readonly router = inject(Router);

  protected readonly selected = computed(() => this.store.messages().find((m) => m.id === this.id()));
  private readonly application = computed(() => {
    const m = this.selected();
    return m ? this.store.application(m.applicationId) : undefined;
  });
  protected readonly vehicle = computed(() => (this.application() ? vehicleName(this.application()!) : ''));

  /** Button by message kind and the application's current state. */
  protected readonly cta = computed(() => {
    const m = this.selected();
    const a = this.application();
    if (m?.kind === 'supplement' && a?.status === 'CAKA_DOPOLNITEV') return 'Dopolni vlogo';
    if (m?.kind === 'offer' && a?.status === 'PONUDBA') return 'Poglej ponudbo';
    if (m?.kind === 'policy') return 'Odpri polico';
    return 'Odpri vlogo';
  });

  constructor() {
    // opening a message marks it read (once per selection)
    effect(() => {
      const id = this.id();
      if (id && this.store.loaded()) untracked(() => void this.store.setRead(id, true));
    });
  }

  protected icon(kind: MessageKind): IconName {
    return KIND_ICON[kind] ?? 'mail';
  }

  protected async markUnread(id: string): Promise<void> {
    await this.router.navigate(['/sporocila']);
    await this.store.setRead(id, false);
  }
}
