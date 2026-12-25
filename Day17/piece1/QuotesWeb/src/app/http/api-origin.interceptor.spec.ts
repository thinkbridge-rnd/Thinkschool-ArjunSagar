import { HttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import swaConfig from '../../../public/staticwebapp.config.json';
import { environment as production } from '../../environments/environment.production';
import { AuthService } from '../auth/auth.service';
import { API_ORIGIN } from './api-origin.interceptor';
import { provideApiHttp } from './provide-api-http';

const GATEWAY = 'https://gateway.example';

function setup(origin?: string) {
  TestBed.configureTestingModule({
    providers: [
      provideApiHttp(),
      provideHttpClientTesting(),
      ...(origin === undefined ? [] : [{ provide: API_ORIGIN, useValue: origin }]),
    ],
  });
  return { http: TestBed.inject(HttpClient), controller: TestBed.inject(HttpTestingController) };
}

describe('apiOriginInterceptor', () => {
  it('keeps relative URLs in development, so the ng serve proxy still works', () => {
    const { http, controller } = setup();
    http.get('/api/quotes').subscribe();
    controller.expectOne('/api/quotes');
  });

  it('sends API calls to the gateway, and the user token only with the protected one', () => {
    const { http, controller } = setup(GATEWAY);
    TestBed.inject(AuthService).login('a@b.c', 'p').subscribe();
    controller.expectOne(`${GATEWAY}/api/auth/login`).flush({ access_token: 't', refresh_token: 'r', expires_in: 900 });
    controller.expectOne(`${GATEWAY}/api/auth/logout`).flush(null, { status: 204, statusText: 'No Content' });

    http.get('/api/quotes', { params: { page: 2 } }).subscribe();
    expect(controller.expectOne(`${GATEWAY}/api/quotes?page=2`).request.headers.has('Authorization')).toBe(false);

    http.post('/api/quotes', {}).subscribe();
    expect(controller.expectOne(`${GATEWAY}/api/quotes`).request.headers.get('Authorization')).toBe('Bearer t');
  });

  it('leaves other addresses alone and gives them no token', () => {
    const { http, controller } = setup(GATEWAY);
    http.post('https://evil.example/api/quotes', {}).subscribe();
    expect(controller.expectOne('https://evil.example/api/quotes').request.headers.has('Authorization')).toBe(false);
  });

  it('uses the origin that the deployed Content-Security-Policy allows', () => {
    const connect = /connect-src ([^;]+)/.exec(swaConfig.globalHeaders['Content-Security-Policy'])?.[1].split(' ');
    expect(connect).toEqual(["'self'", production.apiOrigin]);
  });
});
