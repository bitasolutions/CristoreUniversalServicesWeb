import { defineConfig } from '@playwright/test';
export default defineConfig({ testDir: './e2e', use: { baseURL: 'https://localhost:4200', ignoreHTTPSErrors: true, channel: 'msedge', headless: true }, reporter: 'list', outputDir: 'test-results' });
