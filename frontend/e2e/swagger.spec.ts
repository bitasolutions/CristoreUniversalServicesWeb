import { test, expect } from '@playwright/test';
import { readFileSync } from 'node:fs';

test('Swagger loads and its interceptor supports cookie login and CSRF', async ({ page }) => {
  page.on('pageerror', error => console.log('Swagger page error:', error.message));
  await page.goto('https://localhost:7115/swagger');
  await expect(page.getByRole('heading', { name: 'Cristore Services Management API', exact: false })).toBeVisible();
  const statuses = await page.evaluate(async credentials => {
    const ui = (window as any).ui;
    const send = async (url: string, method: string, body?: unknown) => {
      const request = await ui.getConfigs().requestInterceptor({ url, method, headers: { 'Content-Type': 'application/json' }, ...(body ? { body: JSON.stringify(body) } : {}) });
      return fetch(request.url, { method: request.method, headers: request.headers, credentials: request.credentials, body: request.body });
    };
    const login = await send('/api/auth/login', 'POST', credentials);
    const me = await send('/api/auth/me', 'GET');
    const ready = await send('/health/ready', 'GET');
    const logout = await send('/api/auth/logout', 'POST');
    return { login: login.status, me: me.status, ready: ready.status, logout: logout.status };
  }, { username: 'dev-admin', password: readFileSync('../secrets/dev-admin-password.txt', 'utf8').trim() });
  expect(statuses).toEqual({ login: 200, me: 200, ready: 200, logout: 204 });
});


