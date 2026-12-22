import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, map, tap } from 'rxjs';

/** POST /api/auth/login response (QuotesApi LoginResponse). */
interface LoginResponse {
  access_token: string;
  refresh_token: string;
  expires_in: number;
}

/**
 * Internal-JWT sign-in. The access token lives only in this signal (memory): never in localStorage, sessionStorage,
 * cookies, the URL or logs, so a page reload means signing in again. The refresh token is not kept: it is revoked
 * (best effort) the moment it is received, so no usable long-lived credential is left behind.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly token = signal<string | null>(null);
  private readonly email = signal<string | null>(null);

  readonly isSignedIn = computed(() => this.token() !== null);
  /** The email typed at sign-in, for display only. */
  readonly userEmail = this.email.asReadonly();

  /** The bearer token for the one place that sends it (the API service call); an interceptor will replace this. */
  accessToken(): string | null {
    return this.token();
  }

  login(email: string, password: string): Observable<void> {
    return this.http.post<LoginResponse>('/api/auth/login', { email, password }).pipe(
      tap((response) => {
        this.token.set(response.access_token);
        this.email.set(email);
        this.discardRefreshToken(response.refresh_token);
      }),
      map(() => undefined),
    );
  }

  signOut(): void {
    this.token.set(null);
    this.email.set(null);
  }

  private discardRefreshToken(refreshToken: string): void {
    this.http
      .post('/api/auth/logout', { refresh_token: refreshToken })
      .subscribe({ error: () => undefined });
  }
}
