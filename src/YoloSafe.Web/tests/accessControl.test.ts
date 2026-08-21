import assert from 'node:assert/strict';
import test from 'node:test';

const access = await import('../src/accessControl.ts').catch(() => ({} as Record<string, unknown>));

test('users and roles are independent permission-protected routes', () => {
  assert.equal(typeof access.pageFromPath, 'function');
  assert.equal(typeof access.pathForPage, 'function');
  assert.equal(typeof access.permissionForPage, 'function');
  assert.equal((access.pathForPage as (page: string) => string)('users'), '/users');
  assert.equal((access.pathForPage as (page: string) => string)('roles'), '/roles');
  assert.equal((access.permissionForPage as (page: string) => string)('users'), 'page.users');
  assert.equal((access.permissionForPage as (page: string) => string)('roles'), 'page.roles');
});

test('unauthorized page falls back to the first page the user can access', () => {
  assert.equal(typeof access.resolveAccessiblePage, 'function');
  const resolve = access.resolveAccessiblePage as (page: string, permissions: string[]) => string;
  assert.equal(resolve('users', ['page.history']), 'history');
  assert.equal(resolve('roles', ['page.users']), 'users');
  assert.equal(resolve('roles', ['page.roles']), 'roles');
});

test('permission card helpers toggle one permission and grant or clear a group', () => {
  assert.equal(typeof access.togglePermission, 'function');
  assert.equal(typeof access.setGroupPermissions, 'function');
  const toggle = access.togglePermission as (current: string[], permission: string) => string[];
  const setGroup = access.setGroupPermissions as (current: string[], group: string[], selected: boolean) => string[];
  assert.deepEqual(toggle(['page.wallboard'], 'page.users'), ['page.wallboard', 'page.users']);
  assert.deepEqual(toggle(['page.wallboard', 'page.users'], 'page.users'), ['page.wallboard']);
  assert.deepEqual(setGroup(['page.wallboard'], ['page.users', 'page.roles'], true), ['page.wallboard', 'page.users', 'page.roles']);
  assert.deepEqual(setGroup(['page.wallboard', 'page.users'], ['page.users', 'page.roles'], false), ['page.wallboard']);
});
