import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { filter, map } from 'rxjs';
import { initials } from '../core/application';
import { AuthService } from '../core/auth/auth.service';
import { DraftService } from '../core/draft.service';
import { ApplicationStore } from '../core/store/application.store';
import { Icon } from '../shared/icons';

@Component({
  selector: 'app-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, RouterLinkActive, Icon],
  host: { '(document:click)': 'closeMenu($event)' },
  template: `<header class="topbar">
    <div class="container topbar-inner">
      <a class="brand" routerLink="/" data-action="nav-home">
        <span class="brand-mark"><app-icon name="shield" /></span>
        <span class="brand-name">Zavarovalnica AIS</span>
      </a>
      @if (user(); as u) {
        <nav class="nav" aria-label="Glavni meni">
          <a routerLink="/" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }" data-action="nav-home">Pregled</a>
          <a routerLink="/sporocila" routerLinkActive="active" data-action="nav-inbox">Sporočila
            @if (unread()) {<span class="badge" [attr.aria-label]="unread() + ' neprebranih'">{{ unread() }}</span>}
          </a>
        </nav>
        <div class="topbar-right">
          @if (showCta()) {
            <a class="btn primary small hide-sm" routerLink="/nova" data-action="nav-new-application">Zavaruj vozilo</a>
          }
          <div class="user">
            <button type="button" class="user-btn" data-action="toggle-user-menu" aria-haspopup="menu"
              [attr.aria-expanded]="menuOpen()" aria-label="Uporabniški meni" (click)="menuOpen.set(!menuOpen())">
              <span class="avatar">{{ avatar() }}</span><span id="user-name">{{ u.name }}</span>
            </button>
            @if (menuOpen()) {
              <div class="menu" role="menu">
                <div class="menu-head"><b>{{ u.name }}</b><small>{{ u.email }}</small></div>
                <button type="button" role="menuitem" data-action="logout" (click)="logout()">Odjava</button>
              </div>
            }
          </div>
        </div>
      } @else {
        <div class="topbar-right">
          <button type="button" class="btn small" data-action="login" (click)="login()">Prijava</button>
        </div>
      }
    </div>
  </header>`,
})
export class Header {
  private readonly auth = inject(AuthService);
  private readonly store = inject(ApplicationStore);
  private readonly router = inject(Router);
  private readonly draft = inject(DraftService);

  protected readonly user = this.auth.user;
  protected readonly unread = this.store.unreadCount;
  protected readonly avatar = computed(() => initials(this.user()?.name ?? ''));
  protected readonly menuOpen = signal(false);

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map((e) => (e as NavigationEnd).urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );
  /** The overview has its own big call to action, and the wizard is the action itself. */
  protected readonly showCta = computed(() => {
    const path = this.url().split(/[?#]/)[0];
    return path !== '/' && !path.startsWith('/nova');
  });

  protected login(): void {
    // a guest in the wizard keeps the draft and comes back to it
    const inWizard = this.router.url.startsWith('/nova');
    void this.auth.login({ returnUrl: inWizard ? '/nova' : '/' });
  }

  protected logout(): void {
    this.menuOpen.set(false);
    this.draft.reset();
    void this.auth.logout();
  }

  protected closeMenu(e: Event): void {
    if (this.menuOpen() && !(e.target as HTMLElement).closest('.user')) this.menuOpen.set(false);
  }
}
