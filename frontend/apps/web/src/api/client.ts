const baseUrl = (import.meta.env.VITE_API_BASE_URL || '').replace(/\/$/, '');
const unsafeMethods = new Set(['POST', 'PUT', 'PATCH', 'DELETE']);

export class ApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly errors?: Record<string, string[]>,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

interface AntiforgeryResponse {
  requestToken: string;
}

async function getAntiforgeryToken(): Promise<string> {
  const response = await fetch(`${baseUrl}/api/auth/antiforgery`, {
    method: 'GET',
    credentials: 'include',
    headers: { Accept: 'application/json' },
  });
  if (!response.ok) throw await toApiError(response);
  const payload = (await response.json()) as AntiforgeryResponse;
  if (!payload.requestToken) throw new Error('The server did not return an antiforgery token.');
  return payload.requestToken;
}

async function toApiError(response: Response): Promise<ApiError> {
  let body: Record<string, unknown> = {};
  try {
    body = (await response.json()) as Record<string, unknown>;
  } catch {
    // Some transport failures have no JSON body.
  }
  const errors = body.errors as Record<string, string[]> | undefined;
  const details = errors ? Object.values(errors).flat().join(' ') : undefined;
  const message = details || (body.detail as string) || (body.title as string) || (body.error as string) || `Request failed (${response.status}).`;
  return new ApiError(message, response.status, errors);
}

export async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const method = (init.method || 'GET').toUpperCase();
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  if (init.body && !(init.body instanceof FormData)) headers.set('Content-Type', 'application/json');
  if (unsafeMethods.has(method)) headers.set('X-WorkHub-CSRF', await getAntiforgeryToken());

  let response: Response;
  try {
    response = await fetch(`${baseUrl}${path}`, { ...init, method, headers, credentials: 'include' });
  } catch {
    throw new Error('WorkHub could not be reached. Check the API server and your connection.');
  }

  if (!response.ok) {
    if (response.status === 401
      && !path.startsWith('/api/auth/login')
      && !path.startsWith('/api/auth/register')
      && !path.startsWith('/api/auth/me')
      && typeof window !== 'undefined') {
      window.dispatchEvent(new Event('workhub:unauthorized'));
    }
    throw await toApiError(response);
  }
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

export const api = {
  get: <T>(path: string) => request<T>(path),
  post: <T>(path: string, body: unknown) => request<T>(path, { method: 'POST', body: JSON.stringify(body) }),
  put: <T>(path: string, body: unknown) => request<T>(path, { method: 'PUT', body: JSON.stringify(body) }),
  patch: <T>(path: string, body: unknown) => request<T>(path, { method: 'PATCH', body: JSON.stringify(body) }),
};
