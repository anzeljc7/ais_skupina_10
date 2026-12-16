import { Routes } from '@angular/router';
import { authGuard } from './core/auth/auth.guard';

export const routes: Routes = [
  // guest: landing page; signed in: overview
  { path: '', loadComponent: () => import('./pages/home/home').then((m) => m.HomePage), title: 'Moj AIS' },
  // the wizard is open to guests too; they sign in or register when they submit
  {
    path: 'nova',
    loadComponent: () => import('./pages/new-application/wizard').then((m) => m.NewApplicationWizard),
    title: 'Zavarujte vozilo · Moj AIS',
  },
  {
    path: 'vloga/:id',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/application/application-page').then((m) => m.ApplicationPage),
    title: 'Vloga · Moj AIS',
  },
  {
    path: 'sporocila',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/messages/messages-page').then((m) => m.MessagesPage),
    title: 'Sporočila · Moj AIS',
  },
  {
    path: 'sporocila/:id',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/messages/messages-page').then((m) => m.MessagesPage),
    title: 'Sporočila · Moj AIS',
  },
  {
    path: 'auth/callback',
    loadComponent: () => import('./pages/auth-callback').then((m) => m.AuthCallbackPage),
  },
  { path: '**', redirectTo: '' },
];
