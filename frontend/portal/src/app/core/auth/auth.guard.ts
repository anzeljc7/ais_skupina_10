import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/** Pages of a signed-in customer; a guest gets the landing page. */
export const authGuard: CanActivateFn = () =>
  inject(AuthService).signedIn() || inject(Router).createUrlTree(['/']);
