import { expect, test } from '@playwright/test';

const password = 'WorkHub!e2e-Password-2026';

test('browser user completes account, organization, project and task lifecycle', async ({ page, request, baseURL }) => {
  const email = `e2e-${crypto.randomUUID()}@example.test`;

  await page.goto('/register');
  await page.getByLabel('Your name').fill('Release Readiness User');
  await page.getByLabel('Work email').fill(email);
  await page.getByLabel('Password').fill(password);

  // Verify the API rejects a cookie-authenticated unsafe request without its CSRF header.
  const csrfFailure = await request.post(`${baseURL}/api/auth/register`, {
    data: { email: `csrf-${email}`, displayName: 'CSRF check', password },
  });
  expect(csrfFailure.status()).toBe(400);

  await page.getByRole('button', { name: 'Create account' }).click();
  await expect(page.getByText('Account created')).toBeVisible();
  await expect(page).toHaveURL(/\/login$/);

  await page.getByLabel('Work email').fill(email);
  await page.getByLabel('Password').fill('WrongPassword!2026');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('alert')).toContainText('Email or password is incorrect');

  await page.getByLabel('Password').fill(password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Good work starts here.' })).toBeVisible();
  await expect(page.getByText(email)).toBeVisible();

  // Auth state must be recovered from the server cookie after a full browser reload.
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Good work starts here.' })).toBeVisible();

  await page.getByRole('button', { name: 'New organization' }).click();
  await page.getByLabel('Organization name').fill('E2E Release Team');
  await page.getByRole('dialog').getByRole('button', { name: 'Create organization' }).click();
  await page.getByRole('link', { name: /E2E Release Team/ }).first().click();
  await expect(page.getByRole('heading', { name: 'E2E Release Team', level: 1 })).toBeVisible();

  await page.getByRole('button', { name: 'New project' }).click();
  await page.getByLabel('Project name').fill('Release checklist');
  await page.getByLabel('Description').fill('Production readiness verification');
  await page.getByRole('button', { name: 'Create project' }).click();
  await page.getByRole('link', { name: /Release checklist/ }).click();

  await page.getByRole('button', { name: 'New task' }).click();
  await page.getByLabel('Task title').fill('Verify browser release flow');
  await page.getByLabel('Description').fill('Created by Playwright against real services');
  await page.getByRole('button', { name: 'Add task' }).click();
  await page.getByRole('link', { name: /Verify browser release flow/ }).click();
  await expect(page.getByRole('heading', { name: 'Verify browser release flow' })).toBeVisible();

  await page.getByLabel('Title').fill('Verify browser release flow (edited)');
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('Task details saved.')).toBeVisible();

  await page.getByLabel('Move to').selectOption('InProgress');
  await page.getByRole('button', { name: 'Update status' }).click();
  await expect(page.getByText('Task status updated.')).toBeVisible();
  await expect(page.locator('.current-status')).toContainText('In progress');

  // Advance the same task through a second browser request while this page retains an old version.
  const taskUrl = new URL(page.url());
  const [, , organizationId, , projectId, , taskId] = taskUrl.pathname.split('/');
  const concurrentUpdate = await page.evaluate(async ({ organizationId, projectId, taskId }) => {
    const tokenResponse = await fetch('/api/auth/antiforgery', { credentials: 'include' });
    const token = (await tokenResponse.json() as { requestToken: string }).requestToken;
    const taskPath = `/api/organizations/${organizationId}/projects/${projectId}/tasks/${taskId}`;
    const current = await fetch(taskPath, { credentials: 'include' }).then(response => response.json());
    const response = await fetch(taskPath, {
      method: 'PUT', credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'X-WorkHub-CSRF': token },
      body: JSON.stringify({ title: 'Changed in another session', description: 'newer version', priority: 'High', version: current.version }),
    });
    return response.status;
  }, { organizationId, projectId, taskId });
  expect(concurrentUpdate).toBe(200);

  await page.getByLabel('Title').fill('Stale browser edit');
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByRole('alert')).toContainText('changed in another session');

  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await page.goto('/');
  await expect(page).toHaveURL(/\/login$/);
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible();
});
