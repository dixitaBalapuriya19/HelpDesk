import { expect, test } from '@playwright/test';

// These checks need no accounts: they exercise the login page and the route guards for anonymous visitors.

test.describe('Anonymous access', () => {
  for (const path of ['/tickets', '/approvals', '/admin/users', '/admin/audit', '/admin/reimbursements', '/notifications']) {
    test(`redirects ${path} to the login page`, async ({ page }) => {
      await page.goto(path);
      await expect(page).toHaveURL(/\/login/);
    });
  }

  test('login form has labelled fields and does not submit empty values', async ({ page }) => {
    await page.goto('/login');
    await expect(page.getByLabel('Email address')).toBeVisible();
    await expect(page.getByLabel('Password', { exact: true })).toBeVisible();

    await page.getByRole('button', { name: /sign in/i }).click();
    await expect(page).toHaveURL(/\/login/);
  });

  test('wrong credentials show the generic error and stay on the login page', async ({ page }) => {
    // A random address cannot match an account, so this never affects real lockout counters.
    const unknownEmail = `nobody-${Date.now()}@example.invalid`;
    await page.goto('/login');
    await page.getByLabel('Email address').fill(unknownEmail);
    await page.getByLabel('Password', { exact: true }).fill('WrongPassword!1');
    await page.getByRole('button', { name: /sign in/i }).click();

    // The login component renders server errors in a role="alert" region; the server answers
    // unknown addresses and wrong passwords with the same generic message.
    await expect(page.getByRole('alert')).toHaveText('Invalid email or password.');
    await expect(page).toHaveURL(/\/login/);
    await expect(page.locator('body')).not.toContainText('WrongPassword!1');
  });
});
