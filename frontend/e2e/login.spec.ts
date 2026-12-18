import { test, expect } from '@playwright/test';
import { readFileSync } from 'node:fs';

test('frontend sign-in reaches the API and establishes a secure session', async ({ page }) => {
  await page.goto('/');
  const csrf = await page.request.get('/api/auth/csrf');
  expect(csrf.status()).toBe(200);
  expect(csrf.headers()['content-type']).toContain('application/json');
  await page.getByLabel('Username', { exact: true }).fill('dev-admin');
  await page.getByLabel('Password', { exact: true }).fill(readFileSync('../secrets/dev-admin-password.txt', 'utf8').trim());
  const response = page.waitForResponse(r => r.url().endsWith('/api/auth/login') && r.request().method() === 'POST');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  expect((await response).status()).toBe(200);
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();
  await expect(page.getByRole('alert')).toHaveCount(0);
  const cookies = await page.context().cookies();
  const session = cookies.find(c => c.name === '__Host-cristore');
  expect(session?.secure).toBe(true);
  expect(session?.httpOnly).toBe(true);
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('button', { name: 'Sign in', exact: true })).toBeVisible();
});
