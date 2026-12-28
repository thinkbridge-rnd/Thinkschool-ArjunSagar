import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding, withViewTransitions } from '@angular/router';
import { routes } from './app.routes';
import { provideApiHttp } from './http/provide-api-http';

// No zone.js is installed, so Angular 21 runs zoneless by default; no explicit zoneless provider is needed.
export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideApiHttp(),
    provideRouter(
      routes,
      withComponentInputBinding(), // :id → QuoteDetail's `id` input
      // Uses document.startViewTransition where it exists, otherwise navigates normally. The animation, and turning it
      // off for prefers-reduced-motion, is in styles.css.
      withViewTransitions({ skipInitialTransition: true }),
    ),
  ],
};
