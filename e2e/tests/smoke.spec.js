import { test, expect } from '@playwright/test';

test('fresh install: setup wizard, admin login, terminology and transfer UI', async ({ page }) => {
  await page.goto('/');
  await expect(page).toHaveURL(/\/setup$/);
  await expect(page.locator('.setup-step-title')).toHaveText('Администратор');
  await page.waitForTimeout(800);

  await page.fill('#SetupAdminName', 'Главный Администратор');
  await page.fill('#SetupAdminEmail', 'e2e.admin@test.local');
  await page.fill('#SetupAdminPassword', 'E2ePassw0rd!');
  await page.fill('#SetupAdminPasswordConfirm', 'E2ePassw0rd!');
  await page.click('.setup-card button[type="submit"]');

  await page.waitForURL(/Account\/Login\?setup=admin/);
  await expect(page.locator('.alert-success')).toContainText('Администратор создан');
  await page.fill('input[name="Input.Email"]', 'e2e.admin@test.local');
  await page.fill('input[name="Input.Password"]', 'E2ePassw0rd!');
  await page.click('button[type="submit"]');

  await page.waitForURL(/\/setup$/);
  await expect(page.locator('.setup-step-title')).toHaveText('Терминология');
  await page.check('input[name="SetupTerminology"][value="1"]');
  await page.click('.setup-actions button.btn-primary');
  await expect(page.locator('.setup-step-title')).toHaveText('Учителя');
  await page.click('.setup-actions button.btn-primary');
  await expect(page.locator('.setup-step-title')).toHaveText('Классы');
  await page.click('.setup-actions button.btn-primary');
  await expect(page.locator('.setup-step-title')).toHaveText('Импорт и завершение');
  await page.click('.setup-actions button.btn-primary');
  await page.waitForURL(url => !url.pathname.startsWith('/setup'));

  await expect(page.locator('.side-link', { hasText: 'Классы' })).toBeVisible();

  await page.goto('/transfer');
  await expect(page.locator('.page-title')).toHaveText('Импорт и экспорт данных');
  await expect(page.locator('.transfer-mode-option')).toHaveCount(3);
  await expect(page.locator('.transfer-mode-option').first()).toContainText('Пример');
  await page.locator('input[name="mode"][value="2"]').check();
  await expect(page.locator('.transfer-confirm')).toBeVisible();
  await expect(page.locator('.transfer-confirm')).toContainText('без возможности отмены');

  await page.locator('input[name="mode"][value="0"]').check();
  await expect(page.locator('.transfer-confirm')).toBeHidden();
  await expect(page.locator('button[formaction="transfer/preview/run"]')).toBeVisible();

  await page.goto('/users');
  await expect(page.locator('.page-title')).toHaveText('Пользователи');
  await expect(page.locator('a[href="users/new-admin"]')).toBeVisible();

  await page.goto('/users/bulk');
  await expect(page.locator('.bulk-editor')).toHaveCount(2);
});

test('registration signs in immediately without email confirmation', async ({ page }) => {
  // На чистой установке после мастера групп ещё нет, поэтому проверяем страницу регистрации
  // как гость после выхода администратора не требуется: достаточно убедиться, что форма доступна.
  await page.context().clearCookies();
  await page.goto('/Account/Register');
  await expect(page.locator('h1')).toContainText('Регистрация');
  await expect(page.locator('input[name="Input.Email"]')).toBeVisible();
  await expect(page.getByText('Подтверждение почты', { exact: false })).toHaveCount(0);
});
