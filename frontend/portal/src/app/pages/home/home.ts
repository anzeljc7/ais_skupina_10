import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { LandingPage } from '../landing/landing';
import { OverviewPage } from '../overview/overview';

/** Route '': the landing page for a guest, the overview for a signed-in customer. */
@Component({
  selector: 'app-home',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [LandingPage, OverviewPage],
  template: `@if (signedIn()) {<app-overview />} @else {<app-landing />}`,
})
export class HomePage {
  protected readonly signedIn = inject(AuthService).signedIn;
}
