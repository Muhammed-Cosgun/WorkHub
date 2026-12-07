import { afterEach, describe, expect, it, vi } from 'vitest';
import { request } from './client';

afterEach(() => vi.unstubAllGlobals());

describe('API client', () => {
  it('includes cookies on authenticated safe requests', async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({ userId: 'u1' }), { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    await request('/api/auth/me');

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][1]).toMatchObject({ credentials: 'include', method: 'GET' });
  });

  it('fetches an antiforgery token and attaches it to unsafe requests without storing it', async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify({ requestToken: 'csrf-once' }), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ organizationId: 'org-1' }), { status: 201 }));
    vi.stubGlobal('fetch', fetchMock);

    await request('/api/organizations', { method: 'POST', body: JSON.stringify({ name: 'Team' }) });

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/auth/antiforgery');
    const options = fetchMock.mock.calls[1][1] as RequestInit;
    expect(options.credentials).toBe('include');
    expect(new Headers(options.headers).get('X-WorkHub-CSRF')).toBe('csrf-once');
    expect(new Headers(options.headers).get('Content-Type')).toBe('application/json');
  });

  it('preserves conflict status and problem details for stale writes', async () => {
    vi.stubGlobal('fetch', vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify({ requestToken: 'csrf' }), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ title: 'Conflict', detail: 'Reload the task.' }), {
        status: 409, headers: { 'Content-Type': 'application/problem+json' },
      })));

    await expect(request('/api/tasks/1', { method: 'PATCH', body: '{}' }))
      .rejects.toMatchObject({ name: 'ApiError', status: 409, message: 'Reload the task.' });
  });

  it('signals expired sessions from authenticated API calls', async () => {
    const browserEvents = new EventTarget();
    const onUnauthorized = vi.fn();
    browserEvents.addEventListener('workhub:unauthorized', onUnauthorized);
    vi.stubGlobal('window', browserEvents);
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ title: 'Unauthorized' }), { status: 401 })));

    await expect(request('/api/organizations')).rejects.toMatchObject({ status: 401 });
    expect(onUnauthorized).toHaveBeenCalledOnce();
  });
});
