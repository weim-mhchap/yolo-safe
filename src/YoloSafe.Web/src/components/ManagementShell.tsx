import { AlarmClock, ArrowLeft, Camera, History, LogOut, Settings, ShieldCheck, Users } from 'lucide-react';
import { BrandMark } from './BrandMark';
import type { Page } from '../App';
import { permissionForPage } from '../accessControl';
import { useAuth } from '../auth/AuthContext';

const nav: { label: string; items: { page: Page; label: string; icon: typeof Camera }[] }[] = [
  { label: '业务管理', items: [
    { page: 'alarms', label: '报警中心', icon: AlarmClock },
    { page: 'history', label: '历史查询', icon: History }
  ] },
  { label: '系统管理', items: [
    { page: 'settings', label: '系统配置', icon: Settings },
    { page: 'users', label: '用户管理', icon: Users },
    { page: 'roles', label: '角色管理', icon: ShieldCheck }
  ] }
];

export function ManagementShell({ page, onNavigate, children }: { page: Page; onNavigate: (page: Page) => void; children: React.ReactNode }) {
  const { user, can, logout } = useAuth();
  return <div className="management-shell">
    <aside className="management-sidebar">
      <BrandMark/>
      <nav aria-label="管理中台导航">{nav.map(group => {
        const items = group.items.filter(item => can(permissionForPage(item.page)));
        return items.length > 0 && <section className="sidebar-nav-group" key={group.label}><span>{group.label}</span>{items.map(item => <button key={item.page} className={page === item.page ? 'active' : ''} aria-current={page === item.page ? 'page' : undefined} onClick={() => onNavigate(item.page)}><item.icon size={18}/>{item.label}</button>)}</section>;
      })}</nav>
      <div className="sidebar-account"><span>{user?.displayName}</span><small>{roleLabel(user?.role)}</small></div>
      <button className="back-wall" onClick={() => onNavigate('wallboard')}><ArrowLeft size={18}/>返回态势大屏</button>
      <button className="sidebar-logout" onClick={logout}><LogOut size={18}/>退出登录</button>
    </aside>
    <main className="management-content">{children}</main>
  </div>;
}

function roleLabel(role?: string) { return role === 'Administrator' ? '管理员' : role === 'Operator' ? '操作员' : '访客'; }
