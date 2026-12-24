import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideApiHttp } from './http/provide-api-http';

// No zone.js is installed, so Angular 21 runs zoneless by default; no explicit zoneless provider is needed.
export const appConfig: ApplicationConfig = {
  providers: [provideBrowserGlobalErrorListeners(), provideApiHttp()],
};
