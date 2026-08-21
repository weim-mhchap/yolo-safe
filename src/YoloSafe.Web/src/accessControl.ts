import type { Permission } from './services/authGateway';

export type Page = 'wallboard' | 'alarms' | 'history' | 'settings' | 'users' | 'roles';

const pages: ReadonlyArray<{ page: Page; path: string; permission: Permission }> = [
  { page: 'wallboard', path: '/', permission: 'page.wallboard' },
  { page: 'alarms', path: '/alarms', permission: 'page.alarms' },
  { page: 'history', path: '/history', permission: 'page.history' },
  { page: 'settings', path: '/settings', permission: 'page.settings' },
  { page: 'users', path: '/users', permission: 'page.users' },
  { page: 'roles', path: '/roles', permission: 'page.roles' }
];

export function pageFromPath(pathname: string): Page {
  return pages.find(item => item.path === pathname)?.page ?? 'wallboard';
}

export function pathForPage(page: Page): string {
  return pages.find(item => item.page === page)?.path ?? '/';
}

export function permissionForPage(page: Page): Permission {
  return pages.find(item => item.page === page)?.permission ?? 'page.wallboard';
}

export function resolveAccessiblePage(page: Page, permissions: readonly string[]): Page {
  const allowed = new Set(permissions);
  if (allowed.has(permissionForPage(page))) return page;
  return pages.find(item => allowed.has(item.permission))?.page ?? 'wallboard';
}

export function togglePermission<T extends string>(current: readonly T[], permission: T): T[] {
  return current.includes(permission) ? current.filter(item => item !== permission) : [...current, permission];
}

export function setGroupPermissions<T extends string>(current: readonly T[], group: readonly T[], selected: boolean): T[] {
  const groupSet = new Set(group);
  return selected ? [...new Set([...current, ...group])] : current.filter(item => !groupSet.has(item));
}
