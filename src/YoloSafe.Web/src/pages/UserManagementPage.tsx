import { CheckCircle2, X } from 'lucide-react';
import { useEffect, useState } from 'react';
import { UserManagement } from '../components/UserManagement';
import { Page } from './AlarmCenterPage';

export function UserManagementPage() {
  const [notification, setNotification] = useState<{ tone: 'success' | 'error'; message: string }>();
  useEffect(() => {
    if (!notification) return;
    const timer = window.setTimeout(() => setNotification(undefined), 4200);
    return () => window.clearTimeout(timer);
  }, [notification]);

  return <Page title="用户管理" subtitle="维护登录账号、所属角色和账号状态">
    <UserManagement onMessage={(tone, message) => setNotification({ tone, message })}/>
    {notification && <div className={`toast ${notification.tone}`} role={notification.tone === 'error' ? 'alert' : 'status'}>{notification.tone === 'success' ? <CheckCircle2/> : <X/>}<span>{notification.message}</span><button aria-label="关闭提示" onClick={() => setNotification(undefined)}><X size={15}/></button></div>}
  </Page>;
}
