import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { LenserClientService, lenserInterceptor, provideLenser } from '@tylersmart/lenser-angular';
import { appConfig } from './app.config';

describe('appConfig Lenser integration', () => {
  let httpClient: HttpClient;
  let httpMock: HttpTestingController;
  let lenserService: LenserClientService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideLenser(),
        provideHttpClient(withInterceptors([lenserInterceptor])),
        provideHttpClientTesting(),
      ],
    });

    httpClient = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
    lenserService = TestBed.inject(LenserClientService);
  });

  afterEach(() => {
    httpMock.verify();
    lenserService.destroy();
  });

  it('should register LenserClientService as enabled and expose appConfig providers', () => {
    expect(appConfig.providers).toBeTruthy();
    expect(lenserService).toBeTruthy();
    expect(lenserService.isEnabled).toBe(true);
  });

  it('should attach W3C traceparent to API calls and skip /api/_lenser/ingest', () => {
    httpClient.get('/api/version').subscribe();
    const apiReq = httpMock.expectOne('/api/version');
    expect(apiReq.request.headers.get('traceparent')).toMatch(/^00-[0-9a-f]{32}-[0-9a-f]{16}-01$/);
    apiReq.flush({ version: '1.0.0' });

    const initialPayload = lenserService.drainPayload();
    expect(initialPayload).toBeTruthy();

    httpClient.post('/api/_lenser/ingest', { spans: [] }).subscribe();
    const relayReq = httpMock.expectOne('/api/_lenser/ingest');
    expect(relayReq.request.headers.has('traceparent')).toBe(false);
    relayReq.flush({ accepted: true });

    expect(lenserService.drainPayload()).toBeNull();
  });
});
