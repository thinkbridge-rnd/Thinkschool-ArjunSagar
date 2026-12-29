import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';

/** Test helper: signs in through the real AuthService, answering its login and refresh-token revocation requests. */
export function signInForTest(email = 'reader@example.test'): void {
  const http = TestBed.inject(HttpTestingController);
  TestBed.inject(AuthService).login(email, 'pw').subscribe();
  http.expectOne('/api/auth/login').flush({ access_token: 't', refresh_token: 'r', expires_in: 900 });
  http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
}
