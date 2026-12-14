import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling } from '@angular/router';
import { routes } from './app.routes';
import { AuthService } from './core/auth/auth.service';
import { SessionService } from './core/session.service';
import { provideSimulatedBackend } from './core/sim/provide';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'top' })),
    // data services: all simulated in the browser until the backend services exist (core/sim/provide.ts)
    provideSimulatedBackend(),
    provideAppInitializer(() => {
      const auth = inject(AuthService);
      inject(SessionService); // loads data and opens the live connection once a customer is signed in
      return auth.init();
    }),
  ],
};
