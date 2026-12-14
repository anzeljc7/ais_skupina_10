import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstName } from '../../core/application';
import { AuthService } from '../../core/auth/auth.service';
import { ApplicationStore } from '../../core/store/application.store';
import { Icon } from '../../shared/icons';
import { More } from '../../shared/ui';
import { ApplicationRow, PolicyCard, TodoCard } from './cards';

/** Overview: what waits for the customer, their insurances, applications in progress and closed ones. */
@Component({
  selector: 'app-overview',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, More, TodoCard, PolicyCard, ApplicationRow],
  template: `<div class="container">
    <div class="hello"><div><h1>Pozdravljeni, {{ first() }}</h1>
      <p class="muted" style="margin:6px 0 0">{{ summary() }}</p></div>
      <a class="btn primary big" routerLink="/nova" data-action="nav-new-application"><app-icon name="plus" />Zavaruj vozilo</a></div>
    @if (!store.loaded()) {
      <div class="loading">Nalagamo vaše vloge …</div>
    } @else {
      @if (store.todo().length) {
        <section class="section"><h2>Čaka na vas</h2>
          <div class="todo">@for (a of store.todo(); track a.id) {<app-todo-card [app]="a" />}</div></section>
      }
      <section class="section"><h2>Moja zavarovanja</h2>
        @if (store.insured().length) {
          <div class="policies">@for (a of store.insured(); track a.id) {<app-policy-card [app]="a" />}</div>
        } @else {
          <div class="card empty">Še nimate sklenjenega zavarovanja. <a routerLink="/nova" data-action="nav-new-application">Zavarujte vozilo</a></div>
        }
      </section>
      @if (store.ongoing().length) {
        <section class="section"><h2>V obdelavi</h2>
          <div class="rows">@for (a of store.ongoing(); track a.id) {<a [appApplicationRow]="a" [routerLink]="['/vloga', a.id]"></a>}</div></section>
      }
      @if (store.closed().length) {
        <section class="section">
          <app-more key="closed" action="show-closed-applications" [title]="'Zaključene vloge (' + store.closed().length + ')'">
            <div class="rows">@for (a of store.closed(); track a.id) {<a [appApplicationRow]="a" [routerLink]="['/vloga', a.id]"></a>}</div>
          </app-more>
        </section>
      }
    }
  </div>`,
})
export class OverviewPage {
  protected readonly store = inject(ApplicationStore);
  private readonly auth = inject(AuthService);
  protected readonly first = computed(() => firstName(this.auth.user()?.name ?? ''));
  protected readonly summary = computed(() => {
    const n = this.store.todo().length;
    if (!n) return 'Trenutno od vas ne potrebujemo ničesar.';
    return n === 1 ? 'Ena zadeva čaka na vaš odziv.' : `Zadeve, ki čakajo na vaš odziv: ${n}.`;
  });
}
