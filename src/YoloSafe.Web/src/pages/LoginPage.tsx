import { Eye, EyeOff, LoaderCircle, LockKeyhole, ShieldCheck, UserRound } from 'lucide-react';
import { useState } from 'react';
import { BrandMark } from '../components/BrandMark';
import { useAuth } from '../auth/AuthContext';

export function LoginPage() {
  const { login } = useAuth();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [visible, setVisible] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string>();

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!username.trim() || !password) { setError('请输入用户名和密码。'); return; }
    setSubmitting(true); setError(undefined);
    try { await login(username.trim(), password); }
    catch (reason) { setError(reason instanceof Error ? reason.message : '登录失败。'); }
    finally { setSubmitting(false); }
  };

  return <main className="login-page">
    <section className="login-intro" aria-label="系统介绍"><BrandMark/><div><span>INDUSTRIAL SAFETY INTELLIGENCE</span><h1>让每一路视频<br/>成为安全防线</h1><p>集中监控、实时推理、风险报警与审计追溯，都由统一身份和角色权限保护。</p></div><ul><li><ShieldCheck/>端到端接口鉴权</li><li><ShieldCheck/>角色与操作权限隔离</li><li><ShieldCheck/>登录失败自动锁定</li></ul></section>
    <section className="login-panel"><form onSubmit={event => void submit(event)}>
      <header><span>SECURE ACCESS</span><h2>登录 YOLO Safe</h2><p>请使用管理员分配的系统账号</p></header>
      <label><span>用户名</span><div className="login-input"><UserRound/><input autoFocus autoComplete="username" value={username} onChange={event => setUsername(event.target.value)} placeholder="请输入用户名"/></div></label>
      <label><span>密码</span><div className="login-input"><LockKeyhole/><input type={visible ? 'text' : 'password'} autoComplete="current-password" value={password} onChange={event => setPassword(event.target.value)} placeholder="请输入密码"/><button type="button" aria-label={visible ? '隐藏密码' : '显示密码'} onClick={() => setVisible(value => !value)}>{visible ? <EyeOff/> : <Eye/>}</button></div></label>
      {error && <div className="login-error" role="alert">{error}</div>}
      <button className="login-submit" disabled={submitting}>{submitting ? <LoaderCircle className="spin"/> : <ShieldCheck/>}{submitting ? '正在验证身份' : '安全登录'}</button>
      <footer>连续 5 次输入错误，账号将锁定 10 分钟</footer>
    </form></section>
  </main>;
}
