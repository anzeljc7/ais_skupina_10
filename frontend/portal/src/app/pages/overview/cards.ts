// Pieces of the overview: "Čaka na vas" card, insurance (policy) card and an application row.
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { coverage, rowText, vehicleName } from '../../core/application';
import { FORMAT_PIPES } from '../../core/format';
import { Application } from '../../core/models';
import { Downloads } from '../../core/downloads';
import { Icon } from '../../shared/icons';
import { Plate, StatusPill } from '../../shared/ui';

@Component({
  selector: 'app-todo-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, Plate, FORMAT_PIPES],
  host: { style: 'display: contents' },
  template: `@let a = app();
    @if (a.status === 'PONUDBA' && a.offer) {
      <article class="card todo-card">
        <div class="todo-head"><span class="todo-icon"><app-icon name="shield" /></span>
          <div><h3>Ponudba je pripravljena</h3><div class="vehicle"><span>{{ name() }}</span><app-plate [registration]="a.vehicle.registration" /></div></div></div>
        <div><span class="price-inline">{{ a.offer.total | money }} <small>na leto</small></span>
          <div class="muted small">{{ cover() }} · velja {{ a.offer.validUntil | daysLeft }}</div></div>
        <a class="btn primary" [routerLink]="['/vloga', a.id]" data-action="open-application">Poglej ponudbo<app-icon name="chevron" /></a>
      </article>
    } @else if (a.supplement) {
      <article class="card todo-card warn">
        <div class="todo-head"><span class="todo-icon"><app-icon name="file" /></span>
          <div><h3>Potrebujemo še {{ a.supplement.missing.length === 1 ? 'en dokument' : 'nekaj dokumentov' }}</h3>
            <div class="vehicle"><span>{{ name() }}</span><app-plate [registration]="a.vehicle.registration" /></div></div></div>
        <div><b>{{ missing() }}</b>
          <div class="muted small">Rok: {{ a.supplement.deadline | date: 'long' }} ({{ a.supplement.deadline | daysLeft }})</div></div>
        <a class="btn primary" [routerLink]="['/vloga', a.id]" data-action="open-application">Dopolni vlogo<app-icon name="chevron" /></a>
      </article>
    }`,
})
export class TodoCard {
  readonly app = input.required<Application>();
  protected readonly name = computed(() => vehicleName(this.app()));
  protected readonly cover = computed(() => coverage(this.app()));
  protected readonly missing = computed(() => this.app().supplement?.missing.map((m) => m.label).join(', ') ?? '');
}

@Component({
  selector: 'app-policy-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, Plate, FORMAT_PIPES],
  host: { style: 'display: contents' },
  template: `@let a = app();
    <article class="card policy-card">
      <div class="top"><div><div class="vehicle"><b>{{ name() }}</b><app-plate [registration]="a.vehicle.registration" /></div>
        <div class="muted small">{{ cover() }}</div></div>
        <span class="pill ok"><app-icon name="check" />Zavarovano</span></div>
      @if (a.policy && a.offer) {
        <dl class="facts"><dt>Velja</dt><dd>{{ a.policy.validFrom | date }} – {{ a.policy.validTo | date }}</dd>
          <dt>Polica</dt><dd>{{ a.policy.number }}</dd><dt>Premija</dt><dd>{{ a.offer.total | money }} na leto</dd></dl>
      }
      <div class="actions">
        <button type="button" class="btn small" data-action="download-policy" (click)="downloads.policy(a.id)"><app-icon name="download" />Prenesi polico</button>
        <a class="btn link" [routerLink]="['/vloga', a.id]" data-action="open-application">Podrobnosti</a>
      </div>
    </article>`,
})
export class PolicyCard {
  readonly app = input.required<Application>();
  protected readonly downloads = inject(Downloads);
  protected readonly name = computed(() => vehicleName(this.app()));
  protected readonly cover = computed(() => coverage(this.app()));
}

@Component({
  selector: 'a[appApplicationRow]',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, Plate, StatusPill],
  host: { class: 'row', 'data-action': 'open-application' },
  template: `<div><div class="vehicle"><b>{{ name() }}</b><app-plate [registration]="appApplicationRow().vehicle.registration" /></div>
      <div class="sub">{{ cover() }} · {{ text() }}</div></div>
    <app-status-pill [status]="appApplicationRow().status" /><app-icon name="chevron" />`,
})
export class ApplicationRow {
  readonly appApplicationRow = input.required<Application>();
  protected readonly name = computed(() => vehicleName(this.appApplicationRow()));
  protected readonly cover = computed(() => coverage(this.appApplicationRow()));
  protected readonly text = computed(() => rowText(this.appApplicationRow()));
}
