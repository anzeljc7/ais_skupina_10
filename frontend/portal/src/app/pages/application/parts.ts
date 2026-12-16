// Parts of the application page: 4-step progress, processing checklist, supplement card and offer card.
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { checklist, coverage, progressSteps, vehicleName } from '../../core/application';
import { uuid } from '../../core/file-store';
import { FORMAT_PIPES } from '../../core/format';
import { DOCS, isPhoto } from '../../core/labels';
import { fileProblem } from '../../core/draft.service';
import { Application, Slot, Status } from '../../core/models';
import { Downloads } from '../../core/downloads';
import { ApplicationStore } from '../../core/store/application.store';
import { ToastService } from '../../core/ui/toast.service';
import { Dialog } from '../../shared/dialog';
import { Icon } from '../../shared/icons';
import { More, Plate, UploadSlot } from '../../shared/ui';

@Component({
  selector: 'app-progress-steps',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { style: 'display: contents' },
  template: `<div class="progress" aria-label="Potek vloge">
    @for (s of steps(); track $index) {
      <div class="st" [class]="s.state" [attr.aria-current]="s.state === 'current' || s.state === 'wait' ? 'step' : null">
        <span class="dot">
          @switch (s.state) {
            @case ('done') {<app-icon name="check" />}
            @case ('stop') {<app-icon name="x" />}
            @case ('wait') {<b>!</b>}
          }
        </span>{{ s.label }}
      </div>
    }
  </div>`,
})
export class ProgressSteps {
  readonly status = input.required<Status>();
  protected readonly steps = computed(() => progressSteps(this.status()));
}

@Component({
  selector: 'app-processing-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  host: { style: 'display: contents' },
  template: `<section class="card main-card">
    <h2>{{ review() ? 'Vlogo pregleduje naš strokovnjak' : 'Pripravljamo vašo ponudbo' }}</h2>
    <p class="lead2">{{ review()
      ? 'Nekatere podatke preverimo ročno. Ko bo pregled končan, vas obvestimo v Sporočilih.'
      : 'Večino vlog obdelamo v nekaj minutah. Stran lahko zaprete, o ponudbi vas obvestimo v Sporočilih.' }}</p>
    <ul class="checklist">
      @for (item of items(); track $index) {
        <li [class.done]="item.state === 'done'" [class.now]="item.state === 'now'">
          <span class="mark">@if (item.state === 'done') {<app-icon name="check" />}</span>{{ item.text }}
        </li>
      }
    </ul>
  </section>`,
})
export class ProcessingCard {
  readonly app = input.required<Application>();
  protected readonly review = computed(() => this.app().progress === 'pregled');
  protected readonly items = computed(() => checklist(this.app()));
}

@Component({
  selector: 'app-supplement-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [UploadSlot, FORMAT_PIPES],
  host: { style: 'display: contents' },
  template: `@let s = app().supplement!;
    <section class="card main-card" id="supplement">
      <h2>Potrebujemo še {{ s.missing.length === 1 ? 'en dokument' : 'nekaj dokumentov' }}</h2>
      <p class="lead2">Brez tega ne moremo pripraviti ponudbe. Rok: {{ s.deadline | date: 'long' }} ({{ s.deadline | daysLeft }}).</p>
      <blockquote class="quote"><small>Sporočilo zavarovalnice</small>{{ s.message }}</blockquote>
      <div class="uploads">
        @for (m of s.missing; track m.slot) {
          <app-upload-slot [def]="{ slot: m.slot, label: m.label, need: 'req', hint: hint(m.slot) }" [file]="files()[m.slot]"
            (picked)="pick(m.slot, $event)" (removed)="remove(m.slot)" />
        }
      </div>
      @if (noDoc()) {
        <label class="field" style="margin-top:16px"><span>Napišite nam, zakaj dokumenta nimate</span>
          <textarea data-action="enter-supplement-message" maxlength="2000" [value]="text()" (input)="text.set($any($event.target).value)"
            placeholder="Npr. Vozilo zavarujem prvič, zato potrdila nimam."></textarea></label>
      } @else {
        <p style="margin:14px 0 0"><button type="button" class="btn link" data-action="toggle-supplement-message" (click)="noDoc.set(true)">Tega dokumenta nimam</button></p>
      }
      <div class="actions" style="margin-top:22px">
        <button type="button" class="btn primary big" data-action="send-supplement" [disabled]="!ready() || sending()" (click)="send()">
          {{ sending() ? 'Pošiljamo …' : 'Pošlji dopolnitev' }}</button>
      </div>
      <p class="small muted" style="margin:14px 0 0">To je {{ s.round }}. od največ {{ s.maxRounds }} dopolnitev. Če v roku ne odgovorite, vlogo zapremo.</p>
    </section>`,
})
export class SupplementCard {
  readonly app = input.required<Application>();
  private readonly store = inject(ApplicationStore);
  private readonly toast = inject(ToastService);

  protected readonly files = signal<Partial<Record<Slot, File>>>({});
  protected readonly noDoc = signal(false);
  protected readonly text = signal('');
  protected readonly sending = signal(false);
  /** One key per supplement draft (a retry is not a second supplement). */
  private readonly idempotencyKey = uuid();

  /** Enabled when all requested slots have a file, or the customer wrote why they do not have it. */
  protected readonly ready = computed(
    () =>
      this.app().supplement!.missing.every((m) => this.files()[m.slot]) ||
      (this.noDoc() && this.text().trim().length > 0),
  );

  protected hint(slot: Slot): string {
    return slot in DOCS ? DOCS[slot as keyof typeof DOCS].hint : 'Fotografija pri dnevni svetlobi';
  }

  protected pick(slot: Slot, file: File): void {
    const problem = fileProblem(file, isPhoto(slot));
    if (problem) {
      this.toast.show('Datoteke ne moremo sprejeti', `${file.name}: ${problem}`, undefined, 'alert');
      return;
    }
    this.files.update((f) => ({ ...f, [slot]: file }));
  }

  protected remove(slot: Slot): void {
    this.files.update((f) => {
      const next = { ...f };
      delete next[slot];
      return next;
    });
  }

  protected async send(): Promise<void> {
    this.sending.set(true);
    try {
      await this.store.sendSupplement(this.app().id, {
        idempotencyKey: this.idempotencyKey,
        files: this.files(),
        message: this.noDoc() ? this.text() : '',
      });
      this.toast.show('Dopolnitev prejeta', 'Hvala. Vlogo nadaljujemo.', undefined, 'check');
      window.scrollTo(0, 0);
    } catch {
      this.toast.show('Dopolnitve nismo mogli poslati', 'Poskusite znova.', undefined, 'alert');
    } finally {
      this.sending.set(false);
    }
  }
}

@Component({
  selector: 'app-offer-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, More, Plate, Dialog, FORMAT_PIPES],
  host: { style: 'display: contents' },
  template: `@let a = app(); @let o = a.offer!;
    <section class="card main-card">
      <div class="offer-top">
        <div><div class="muted small">Ponudba {{ o.number }}</div><div class="price-big">{{ o.total | money }} <small>na leto</small></div></div>
        @if (open()) {
          <span class="pill warn"><app-icon name="clock" />Velja {{ o.validUntil | daysLeft }}, do {{ o.validUntil | date }}</span>
        } @else {
          <span class="pill mute">Potekla {{ o.validUntil | date }}</span>
        }
      </div>
      <div class="cover">
        <div class="cover-row"><app-icon name="check" /><div><b>Obvezno avtomobilsko zavarovanje (AO)</b>
          <span class="muted small">Krije škodo, ki jo z vozilom povzročite drugim.</span></div><span class="amt">{{ o.mtpl | money }}</span></div>
        @if (+o.casco > 0) {
          <div class="cover-row"><app-icon name="check" /><div><b>Kasko</b>
            <span class="muted small">Krije škodo na vašem vozilu. Franšiza {{ a.deductible }} %.</span></div><span class="amt">{{ o.casco | money }}</span></div>
        }
      </div>
      @if (open()) {
        <div class="actions">
          <button type="button" class="btn primary big" data-action="accept-offer" (click)="accepting.set(true)">Sprejmi ponudbo</button>
          <button type="button" class="btn" data-action="download-offer" (click)="downloads.offer(a.id)"><app-icon name="download" />Ponudba v PDF</button>
        </div>
      } @else {
        <div class="notice info"><app-icon name="alert" /><div>Ponudba je potekla, ker je niste sprejeli v 30 dneh. Za novo ponudbo oddajte novo vlogo.</div></div>
        <a class="btn primary" routerLink="/nova" data-action="nav-new-application">Zavaruj vozilo</a>
      }
      <div style="margin-top:20px">
        <app-more [key]="'explain-' + a.id" action="show-price-explanation" title="Kako smo izračunali ceno">
          <div class="explain">
            <p style="margin:0">{{ o.justification }}</p>
            <ul>@for (c of o.considered; track c) {<li>{{ c }}</li>}</ul>
            <p class="meta">Tarifa {{ o.tariff }}, pravila {{ o.rulesVersion }}. Podatke iz vaših dokumentov smo preverili v evidencah.</p>
          </div>
        </app-more>
      </div>
    </section>
    @if (accepting()) {
      <app-dialog (closed)="accepting.set(false)">
        <h2>Sprejem ponudbe</h2>
        <div class="vehicle"><b>{{ name() }}</b><app-plate [registration]="a.vehicle.registration" /></div>
        <p class="muted small" style="margin:4px 0 0">{{ cover() }} · ponudba {{ o.number }}</p>
        <div class="total"><span>Letna premija</span><b>{{ o.total | money }}</b></div>
        <label class="confirm"><input type="checkbox" data-action="agree-terms" [checked]="agreed()" (change)="agreed.set($any($event.target).checked)" />
          <span>Strinjam se z <button type="button" class="btn link" data-action="open-terms" (click)="openTerms($event)">zavarovalnimi pogoji</button>.</span></label>
        <p class="small muted" style="margin:14px 0 20px">Po sprejemu izdamo polico in jo pošljemo v Sporočila. Plačilo premije ni del prototipa.</p>
        <div class="actions" style="justify-content:flex-end">
          <button type="button" class="btn" data-action="cancel-accept-offer" (click)="accepting.set(false)">Prekliči</button>
          <button type="button" class="btn primary" data-action="confirm-accept-offer" [disabled]="!agreed() || saving()" (click)="accept()">Sprejmem ponudbo</button>
        </div>
      </app-dialog>
    }`,
})
export class OfferCard {
  readonly app = input.required<Application>();
  /** false: the offer expired (POTEKLA). */
  readonly open = input(true);
  protected readonly downloads = inject(Downloads);
  private readonly store = inject(ApplicationStore);
  private readonly toast = inject(ToastService);

  protected readonly accepting = signal(false);
  protected readonly agreed = signal(false);
  protected readonly saving = signal(false);
  protected readonly name = computed(() => vehicleName(this.app()));
  protected readonly cover = computed(() => coverage(this.app()));

  protected openTerms(e: Event): void {
    e.preventDefault();
    this.toast.show('Zavarovalni pogoji', 'Pogoji so del storitve Offers, ki še ni izvedena; v aplikaciji se odpre PDF pogojev.');
  }

  protected async accept(): Promise<void> {
    this.saving.set(true);
    try {
      await this.store.acceptOffer(this.app().id);
      this.accepting.set(false);
      window.scrollTo(0, 0);
    } catch {
      this.toast.show('Ponudbe nismo mogli sprejeti', 'Poskusite znova.', undefined, 'alert');
    } finally {
      this.saving.set(false);
    }
  }
}
