import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling } from '@angular/router';
import { routes } from './app.routes';
import { environment } from '../environments/environment';
import { AuthService } from './core/auth/auth.service';
import { provideHttpBackend } from './core/http/provide';
import { SessionService } from './core/session.service';
import { provideSimulatedBackend } from './core/sim/provide';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'top' })),
    // data services: the real ones behind the gateway, or the simulator in the browser (environment.simulator)
    ...(environment.simulator ? provideSimulatedBackend() : provideHttpBackend()),
    provideAppInitializer(() => {
      const auth = inject(AuthService);
      inject(SessionService); // loads data and opens the live connection once a customer is signed in
      return auth.init();
    }),
  ],
};
