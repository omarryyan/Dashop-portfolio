import { DefaultHttpClient, HttpRequest, HttpResponse, NullLogger } from '@microsoft/signalr';
import { CSRF_HEADER } from '../auth/auth.models';
import { AuthService } from '@core/auth/auth.service';

/** Adds the current CSRF header to hub negotiate calls. The WebSocket itself stays a GET. */
export class CsrfSignalRHttpClient extends DefaultHttpClient {
  constructor(private readonly auth: AuthService) {
    super(NullLogger.instance);
  }

  override send(request: HttpRequest): Promise<HttpResponse> {
    const token = this.auth.csrfToken();
    const method = (request.method ?? 'GET').toUpperCase();
    if (token && method !== 'GET' && method !== 'HEAD' && method !== 'OPTIONS') {
      request.headers = { ...request.headers, [CSRF_HEADER]: token };
    }

    return super.send(request);
  }
}
