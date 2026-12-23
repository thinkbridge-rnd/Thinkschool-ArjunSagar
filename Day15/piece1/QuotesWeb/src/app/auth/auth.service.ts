import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, map, tap } from 'rxjs';

/** POST /api/auth/login response (QuotesApi LoginResponse). */
interface LoginResponse {
  access_token: string;
  refresh_token: string;
  expires_in: number;
}

/** The token of one sign-in, numbered so a response can be traced back to the sign-in that authorized it. */
export interface AuthSession {
  /** Increases with every sign-in; never reused, so a later sign-in never matches an earlier one. */
  readonly id: number;
  readonly token: string;
}

/**
 * Internal-JWT sign-in. The access token lives only in this signal (memory): never in localStorage, sessionStorage,
 * cookies, the URL or logs, so a page reload means signing in again. The refresh token is not kept: it is revoked
 * (best effort) the moment it is received, so no usable long-lived credential is left behind.
 * The token is attached to requests only by authInterceptor.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly current = signal<AuthSession | null>(null);
  private readonly email = signal<string | null>(null);
  private lastSessionId = 0;

  readonly isSignedIn = computed(() => this.current() !== null);
  /** The email typed at sign-in, for display only. */
  readonly userEmail = this.email.asReadonly();

  /** The current sign-in (id and token), or null when signed out. Read by authInterceptor at send time. */
  session(): AuthSession | null {
    return this.current();
  }

  /** The current access token, or null when signed out. */
  accessToken(): string | null {
    return this.current()?.token ?? null;
  }

  login(email: string, password: string): Observable<void> {
    return this.http.post<LoginResponse>('/api/auth/login', { email, password }).pipe(
      tap((response) => {
        this.current.set({ id: ++this.lastSessionId, token: response.access_token });
        this.email.set(email);
        this.discardRefreshToken(response.refresh_token);
      }),
      map(() => undefined),
    );
  }

  signOut(): void {
    this.current.set(null);
    this.email.set(null);
  }

  private discardRefreshToken(refreshToken: string): void {
    this.http
      .post('/api/auth/logout', { refresh_token: refreshToken })
      .subscribe({ error: () => undefined });
  }
}
