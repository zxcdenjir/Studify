import { defineConfig } from '@playwright/test';

const baseURL = process.env.BASE_URL || 'http://localhost:18080';
const channel = process.env.PW_CHANNEL || undefined;

export default defineConfig({
  testDir: './tests',
  timeout: 120000,
  expect: { timeout: 15000 },
  fullyParallel: false,
  workers: 1,
  use: {
    baseURL,
    channel,
    headless: true,
    trace: 'retain-on-failure',
    ignoreHTTPSErrors: true
  },
  reporter: [['list']]
});
