import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { EnvironmentProviders } from '@angular/core';
import { apiOriginInterceptor } from './api-origin.interceptor';
import { authInterceptor } from './auth.interceptor';
import { errorMappingInterceptor } from './error-mapping.interceptor';
import { retryInterceptor } from './retry.interceptor';

/**
 * HttpClient with the app's interceptors. The first is outermost: a request passes auth → error mapping → retry →
 * API origin → backend, and a failure comes back retry → error mapping → auth. So:
 * - auth runs once per call; retries resend the same, already-authorized request;
 * - retry decides on the raw HttpErrorResponse of every attempt;
 * - error mapping converts only the final failure into an ApiError.
 * Used by app.config and by the specs, so tests run the same chain as the app.
 */
export function provideApiHttp(): EnvironmentProviders {
  return provideHttpClient(withInterceptors([authInterceptor, errorMappingInterceptor, retryInterceptor, apiOriginInterceptor]));
}
