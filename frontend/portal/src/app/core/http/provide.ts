import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { EnvironmentProviders, Provider } from '@angular/core';
import { ApplicationsApi, CustomerHub, MessagesApi, OffersApi, PoliciesApi } from '../api/apis';
import { authInterceptor } from './auth.interceptor';
import { HttpApplicationsApi, HttpMessagesApi, HttpOffersApi, HttpPoliciesApi } from './http-apis';
import { SignalRHub } from './signalr-hub';

/** The real services behind the gateway (:8090). */
export const provideHttpBackend = (): (Provider | EnvironmentProviders)[] => [
  provideHttpClient(withInterceptors([authInterceptor])),
  { provide: ApplicationsApi, useExisting: HttpApplicationsApi },
  { provide: OffersApi, useExisting: HttpOffersApi },
  { provide: PoliciesApi, useExisting: HttpPoliciesApi },
  { provide: MessagesApi, useExisting: HttpMessagesApi },
  { provide: CustomerHub, useExisting: SignalRHub },
];
