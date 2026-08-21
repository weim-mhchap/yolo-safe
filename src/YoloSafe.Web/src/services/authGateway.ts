export type UserRole = string;
export type Permission = 'page.wallboard' | 'page.alarms' | 'page.history' | 'page.settings' | 'page.users' | 'page.roles' |
  'monitor.view' | 'alarm.view' | 'user.view' | 'role.view' | 'alarm.evidence.view' | 'alarm.confirm' | 'alarm.false_positive' | 'history.export' |
  'camera.discover' | 'camera.create' | 'camera.edit' | 'camera.enable' | 'camera.reorder' | 'camera.delete' | 'zone.edit' | 'zone.delete' | 'inference.edit' |
  'user.create' | 'user.edit' | 'user.enable' | 'user.password.reset' | 'user.delete' |
  'role.create' | 'role.edit' | 'role.permissions.assign' | 'role.delete';

export interface AuthenticatedUser {
  id: string;
  username: string;
  displayName: string;
  role: UserRole;
  permissions: Permission[];
}

interface LoginResponse { accessToken: string; expiresAt: string; user: AuthenticatedUser; }

const tokenKey = 'yolo-safe.access-token';
export const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? '';
export const usingMockAuth = import.meta.env.VITE_USE_MOCK === 'true';

export function getAccessToken() { return sessionStorage.getItem(tokenKey); }
export function clearAccessToken() { sessionStorage.removeItem(tokenKey); }

export async function authorizedFetch(input: RequestInfo | URL, init: RequestInit = {}) {
  const token = getAccessToken();
  const headers = new Headers(init.headers);
  if (token) headers.set('Authorization', `Bearer ${token}`);
  const response = await fetch(input, { ...init, headers });
  if (response.status === 401 && token) {
    clearAccessToken();
    window.dispatchEvent(new Event('yolo-safe:unauthorized'));
  }
  return response;
}

async function login(username: string, password: string): Promise<AuthenticatedUser> {
  if (usingMockAuth) {
    if (username !== 'admin' || password !== 'Admin@123456') throw new Error('演示模式用户名或密码错误。');
    const user: AuthenticatedUser = { id: 'mock-admin', username: 'admin', displayName: '系统管理员', role: 'Administrator', permissions: [
      'page.wallboard','page.alarms','page.history','page.settings','page.users','page.roles','monitor.view','alarm.view','user.view','role.view',
      'alarm.evidence.view','alarm.confirm','alarm.false_positive','history.export','camera.discover','camera.create','camera.edit','camera.enable','camera.reorder','camera.delete',
      'zone.edit','zone.delete','inference.edit','user.create','user.edit','user.enable','user.password.reset','user.delete','role.create','role.edit','role.permissions.assign','role.delete'
    ] };
    sessionStorage.setItem(tokenKey, 'mock-access-token');
    sessionStorage.setItem(`${tokenKey}.user`, JSON.stringify(user));
    return user;
  }
  const response = await fetch(`${apiBaseUrl}/api/auth/login`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ username, password })
  });
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { detail?: string } | null;
    throw new Error(problem?.detail ?? '登录失败，请检查用户名和密码。');
  }
  const result = await response.json() as LoginResponse;
  sessionStorage.setItem(tokenKey, result.accessToken);
  return result.user;
}

async function current(): Promise<AuthenticatedUser | undefined> {
  if (!getAccessToken()) return undefined;
  if (usingMockAuth) {
    const stored = sessionStorage.getItem(`${tokenKey}.user`);
    return stored ? JSON.parse(stored) as AuthenticatedUser : undefined;
  }
  const response = await authorizedFetch(`${apiBaseUrl}/api/auth/me`);
  if (!response.ok) return undefined;
  return response.json() as Promise<AuthenticatedUser>;
}

export const authGateway = { login, current };
