import { ArrowDown, ArrowUp, Camera, CheckCircle2, Cpu, LoaderCircle, Pentagon, RefreshCw, Save, ShieldCheck, Usb, X } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { Page } from './AlarmCenterPage';
import type { CameraView } from '../types/monitoring';
import { cameraConfigurationGateway, usingMockData, type ServerCameraConfiguration } from '../services/cameraConfigurationGateway';
import { ZoneEditor } from '../components/ZoneEditor';
import { useAuth } from '../auth/AuthContext';

type SourceType = 'rtsp' | 'usb';

interface CameraConfig {
  id: string;
  code: string;
  name: string;
  sourceType: SourceType;
  primaryUrl: string;
  secondaryUrl: string;
  deviceIndex: number | null;
  enabled: boolean;
  state: CameraView['state'];
  displayOrder: number;
}

interface DiscoveredCamera { deviceIndex: number; label: string; }

const storageKey = 'yolo-safe.camera-configs';

function createConfigs(cameras: CameraView[]): CameraConfig[] {
  const saved = localStorage.getItem(storageKey);
  if (saved) {
    try { return JSON.parse(saved) as CameraConfig[]; } catch { localStorage.removeItem(storageKey); }
  }
  return cameras.map((camera, index) => ({
    id: camera.id,
    code: camera.code,
    name: camera.name,
    sourceType: 'rtsp',
    primaryUrl: `rtsp://192.168.1.${101 + index}/Streaming/Channels/101`,
    secondaryUrl: `rtsp://192.168.1.${101 + index}/Streaming/Channels/102`,
    deviceIndex: null,
    enabled: camera.state !== 'offline',
    state: camera.state,
    displayOrder: camera.displayOrder ?? index
  }));
}

function mapServerCamera(camera: ServerCameraConfiguration): CameraConfig {
  return {
    id: camera.id,
    code: camera.code,
    name: camera.name,
    sourceType: camera.sourceType,
    primaryUrl: camera.primaryUrl,
    secondaryUrl: camera.secondaryUrl,
    deviceIndex: camera.deviceIndex,
    enabled: camera.enabled,
    state: camera.runtimeState,
    displayOrder: camera.displayOrder
  };
}

function toServerCamera(camera: CameraConfig) {
  return {
    code: camera.code,
    name: camera.name,
    sourceType: camera.sourceType,
    primaryUrl: camera.primaryUrl,
    secondaryUrl: camera.secondaryUrl,
    deviceIndex: camera.deviceIndex,
    enabled: camera.enabled,
    displayOrder: camera.displayOrder
  };
}

export function SettingsPage({ cameras }: { cameras: CameraView[] }) {
  const { can } = useAuth();
  const [configs, setConfigs] = useState<CameraConfig[]>(() => createConfigs(cameras));
  const [editing, setEditing] = useState<CameraConfig>();
  const [zoneCamera, setZoneCamera] = useState<CameraConfig>();
  const [discovered, setDiscovered] = useState<DiscoveredCamera[]>();
  const [discovering, setDiscovering] = useState(false);
  const [loadingConfigs, setLoadingConfigs] = useState(!usingMockData);
  const [savingCamera, setSavingCamera] = useState(false);
  const [togglingId, setTogglingId] = useState<string>();
  const [reordering, setReordering] = useState(false);
  const [notification, setNotification] = useState<{ tone: 'success' | 'error'; message: string }>();
  const enabledCount = useMemo(() => configs.filter(camera => camera.enabled).length, [configs]);

  useEffect(() => {
    if (usingMockData) return;
    const controller = new AbortController();
    cameraConfigurationGateway.list()
      .then(items => { if (!controller.signal.aborted) setConfigs(items.map(mapServerCamera)); })
      .catch(error => { if (!controller.signal.aborted) setNotification({ tone: 'error', message: error instanceof Error ? error.message : '摄像头配置加载失败。' }); })
      .finally(() => { if (!controller.signal.aborted) setLoadingConfigs(false); });
    return () => controller.abort();
  }, []);

  useEffect(() => {
    if (!notification) return;
    const timer = window.setTimeout(() => setNotification(undefined), 4200);
    return () => window.clearTimeout(timer);
  }, [notification]);

  useEffect(() => {
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return;
      setEditing(undefined);
      setDiscovered(undefined);
    };
    window.addEventListener('keydown', closeOnEscape);
    return () => window.removeEventListener('keydown', closeOnEscape);
  }, []);

  const persistLocal = (next: CameraConfig[]) => {
    setConfigs(next);
    localStorage.setItem(storageKey, JSON.stringify(next));
  };

  const saveCamera = async () => {
    if (!editing) return;
    if (!editing.name.trim()) {
      setNotification({ tone: 'error', message: '摄像头名称不能为空。' });
      return;
    }
    if (editing.sourceType === 'rtsp' && !editing.primaryUrl.trim()) {
      setNotification({ tone: 'error', message: 'RTSP 摄像头必须填写主码流地址。' });
      return;
    }
    const exists = configs.some(camera => camera.id === editing.id);
    setSavingCamera(true);
    try {
      let saved = editing;
      if (usingMockData) {
        const next = exists ? configs.map(camera => camera.id === editing.id ? editing : camera) : [...configs, editing];
        persistLocal(next);
      } else {
        saved = mapServerCamera(await cameraConfigurationGateway.save(toServerCamera(editing), exists ? editing.id : undefined));
        setConfigs(current => exists ? current.map(camera => camera.id === editing.id ? saved : camera) : [...current, saved]);
      }
      setEditing(undefined);
      setNotification({ tone: 'success', message: `${saved.name} 的配置已保存到${usingMockData ? '本机浏览器' : '后端服务'}。` });
    } catch (error) {
      setNotification({ tone: 'error', message: error instanceof Error ? error.message : '摄像头保存失败。' });
    } finally {
      setSavingCamera(false);
    }
  };

  const discoverDevices = async () => {
    if (!usingMockData) {
      setDiscovering(true);
      try {
        const devices = await cameraConfigurationGateway.discoverUsb();
        setDiscovered(devices.map(device => ({ deviceIndex: device.deviceIndex, label: device.name })));
        if (devices.length === 0) setNotification({ tone: 'error', message: '后端所在电脑没有发现可用的 USB 摄像头。' });
      } catch (error) {
        setNotification({ tone: 'error', message: error instanceof Error ? error.message : '后端设备发现失败。' });
      } finally {
        setDiscovering(false);
      }
      return;
    }
    if (!navigator.mediaDevices?.enumerateDevices || !navigator.mediaDevices?.getUserMedia) {
      setNotification({ tone: 'error', message: '当前浏览器不支持摄像头发现，请使用最新版 Edge 或 Chrome。' });
      return;
    }
    setDiscovering(true);
    let stream: MediaStream | undefined;
    try {
      stream = await navigator.mediaDevices.getUserMedia({ video: true, audio: false });
      const devices = await navigator.mediaDevices.enumerateDevices();
      const camerasFound = devices
        .filter(device => device.kind === 'videoinput')
        .map((device, index) => ({ deviceIndex: index, label: device.label || `USB 摄像头 ${index + 1}` }));
      setDiscovered(camerasFound);
      if (camerasFound.length === 0) setNotification({ tone: 'error', message: '没有发现可用的 USB 摄像头。' });
    } catch (error) {
      const permissionDenied = error instanceof DOMException && (error.name === 'NotAllowedError' || error.name === 'SecurityError');
      setNotification({
        tone: 'error',
        message: permissionDenied ? '摄像头权限被拒绝。请在浏览器地址栏允许摄像头权限后重试。' : `设备发现失败：${error instanceof Error ? error.message : '未知错误'}`
      });
    } finally {
      stream?.getTracks().forEach(track => track.stop());
      setDiscovering(false);
    }
  };

  const addDiscoveredCamera = (device: DiscoveredCamera) => {
    const existing = configs.find(camera => camera.sourceType === 'usb' && camera.deviceIndex === device.deviceIndex);
    if (existing) {
      setDiscovered(undefined);
      setEditing(existing);
      setNotification({ tone: 'error', message: `${device.label} 已存在，请直接修改配置。` });
      return;
    }
    const sequence = configs.length + 1;
    setDiscovered(undefined);
    setEditing({
      id: `new-${crypto.randomUUID()}`,
      code: `CAM-${String(sequence).padStart(2, '0')}`,
      name: device.label,
      sourceType: 'usb',
      primaryUrl: '',
      secondaryUrl: '',
      deviceIndex: device.deviceIndex,
      enabled: true,
      state: 'online',
      displayOrder: configs.reduce((maximum, camera) => Math.max(maximum, camera.displayOrder), -1) + 1
    });
  };

  const toggleCamera = async (camera: CameraConfig, enabled: boolean) => {
    const changed = { ...camera, enabled };
    setTogglingId(camera.id);
    try {
      if (usingMockData) persistLocal(configs.map(item => item.id === camera.id ? changed : item));
      else {
        const saved = mapServerCamera(await cameraConfigurationGateway.setEnabled(camera.id, enabled));
        setConfigs(current => current.map(item => item.id === camera.id ? saved : item));
      }
      setNotification({ tone: 'success', message: `${camera.name} 已${enabled ? '启用' : '停用'}。` });
    } catch (error) {
      setNotification({ tone: 'error', message: error instanceof Error ? error.message : '启停状态保存失败。' });
    } finally {
      setTogglingId(undefined);
    }
  };

  const moveCamera = async (index: number, direction: -1 | 1) => {
    const targetIndex = index + direction;
    if (targetIndex < 0 || targetIndex >= configs.length || reordering) return;
    const next = [...configs];
    const current = { ...next[index] };
    const target = { ...next[targetIndex] };
    const currentOrder = current.displayOrder;
    current.displayOrder = target.displayOrder === currentOrder ? targetIndex : target.displayOrder;
    target.displayOrder = target.displayOrder === currentOrder ? index : currentOrder;
    next[index] = target;
    next[targetIndex] = current;
    setConfigs(next);
    if (usingMockData) {
      persistLocal(next);
      return;
    }
    setReordering(true);
    try {
      await Promise.all([
        cameraConfigurationGateway.setDisplayOrder(current.id, current.displayOrder),
        cameraConfigurationGateway.setDisplayOrder(target.id, target.displayOrder),
      ]);
      setNotification({ tone: 'success', message: '攝像頭展示順序已更新。' });
    } catch (error) {
      const restored = await cameraConfigurationGateway.list().catch(() => undefined);
      if (restored) setConfigs(restored.map(mapServerCamera));
      setNotification({ tone: 'error', message: error instanceof Error ? error.message : '攝像頭排序保存失敗。' });
    } finally {
      setReordering(false);
    }
  };

  return <Page title="系统配置" subtitle="统一维护摄像头、推理策略和报警规则，配置变更将记录审计日志">
    <div className="settings-grid">
      {(can('camera.discover')||can('camera.edit')||can('camera.enable')||can('camera.reorder')||can('zone.edit')||can('zone.delete'))&&<section className="panel camera-config">
        <div className="panel-title"><div><h2><Camera size={19}/> 摄像头管理</h2><p>已启用 {enabledCount} / {configs.length} 路；RTSP 和 USB 设备均由后端服务连接</p></div>{can('camera.discover')&&<button className="secondary-button" onClick={() => void discoverDevices()} disabled={discovering}>{discovering ? <LoaderCircle className="spin" size={15}/> : <RefreshCw size={15}/>} {discovering ? '正在发现' : '发现设备'}</button>}</div>
        <div className="camera-config-list" aria-busy={loadingConfigs}>{loadingConfigs ? Array.from({ length: 5 }, (_, index) => <div className="camera-config-skeleton" key={index}><i className="skeleton"/><span className="skeleton"/></div>) : configs.map((camera, index) => <div key={camera.id}>
          <span className={`device-dot ${camera.enabled ? camera.state : 'offline'}`}/>
          <strong>{camera.name}</strong>
          <small>{camera.code} · {camera.sourceType === 'usb' ? `USB · 设备 ${camera.deviceIndex ?? '待选择'}` : 'RTSP / WebRTC'}</small>
          {can('camera.reorder')&&<div className="camera-order-controls"><button aria-label={`上移${camera.name}`} disabled={index === 0 || reordering} onClick={() => void moveCamera(index, -1)}><ArrowUp size={14}/></button><button aria-label={`下移${camera.name}`} disabled={index === configs.length - 1 || reordering} onClick={() => void moveCamera(index, 1)}><ArrowDown size={14}/></button></div>}
          {(can('zone.edit')||can('zone.delete'))&&<button className="text-button camera-zone-button" onClick={() => setZoneCamera(camera)}><Pentagon size={15}/>区域</button>}
          {can('camera.edit')&&<button className="text-button camera-edit-button" onClick={() => setEditing({ ...camera })}>编辑</button>}
          {can('camera.enable')&&<label className="switch" aria-label={`${camera.enabled ? '停用' : '启用'}${camera.name}`}><input type="checkbox" checked={camera.enabled} disabled={togglingId === camera.id} onChange={event => void toggleCamera(camera, event.target.checked)}/><i/></label>}
        </div>)}</div>
      </section>}

      {can('inference.edit')&&<section className="panel strategy-config"><div className="panel-title"><div><h2><Cpu size={19}/> 推理与报警</h2><p>所有判断阈值均可配置，不写死在前端</p></div></div><div className="form-grid"><label>执行设备<select defaultValue="auto"><option value="auto">Auto（CUDA 优先）</option><option value="cuda">CUDA</option><option value="cpu">CPU</option></select></label><label>检测置信度<input type="number" defaultValue="0.50" min="0" max="1" step="0.05"/></label><label>手机行为策略<select defaultValue="proximity"><option value="proximity">Proximity</option><option value="pose">Pose Temporal</option></select></label><label>手机持续时间（秒）<input type="number" defaultValue="2"/></label><label>安全帽策略<select defaultValue="head"><option value="head">Head Coverage</option><option value="direct">Direct Detection</option></select></label><label>安全帽持续时间（秒）<input type="number" defaultValue="1"/></label><label>漏检容忍（秒）<input type="number" defaultValue="0.5" step="0.1"/></label><label>报警冷却（秒）<input type="number" defaultValue="5"/></label></div><div className="config-footer"><span><ShieldCheck size={17}/>摄像头配置已接通后端；推理策略保存接口将在运行管线阶段接入。</span><button className="primary-button" onClick={() => setNotification({ tone: 'success', message: '推理与报警配置已保存在当前页面。' })}><Save size={16}/>保存配置</button></div></section>}
    </div>

    {editing && <div className="modal-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) setEditing(undefined); }}><section className="config-modal" role="dialog" aria-modal="true" aria-labelledby="camera-dialog-title">
      <header><div><span>CAMERA CONFIGURATION</span><h2 id="camera-dialog-title">{configs.some(camera => camera.id === editing.id) ? '编辑摄像头' : '添加摄像头'}</h2></div><button className="icon-button" aria-label="关闭摄像头编辑" onClick={() => setEditing(undefined)}><X/></button></header>
      <div className="modal-form">
        <label><span className="field-label">摄像头名称<strong aria-label="必填">*</strong></span><input autoFocus value={editing.name} onChange={event => setEditing({ ...editing, name: event.target.value })}/></label>
        <label><span className="field-label">摄像头编号</span><input value={editing.code} onChange={event => setEditing({ ...editing, code: event.target.value })}/></label>
        <label><span className="field-label">接入类型</span><select value={editing.sourceType} onChange={event => setEditing({ ...editing, sourceType: event.target.value as SourceType })}><option value="rtsp">RTSP 网络摄像头</option><option value="usb">USB 本机摄像头</option></select></label>
        {!configs.some(camera=>camera.id===editing.id)&&<label className="modal-toggle"><span className="field-label">启用状态</span><span><input type="checkbox" checked={editing.enabled} onChange={event => setEditing({ ...editing, enabled: event.target.checked })}/> 保存后立即启用</span></label>}
        {editing.sourceType === 'rtsp' ? <>
          <label className="full-field"><span className="field-label">主码流地址<strong aria-label="必填">*</strong></span><input value={editing.primaryUrl} onChange={event => setEditing({ ...editing, primaryUrl: event.target.value })} placeholder="rtsp://192.168.1.100/stream/main"/><small>用于单路放大和录像，请在后端安全保存用户名与密码。</small></label>
          <label className="full-field"><span className="field-label">子码流地址</span><input value={editing.secondaryUrl} onChange={event => setEditing({ ...editing, secondaryUrl: event.target.value })} placeholder="rtsp://192.168.1.100/stream/sub"/><small>用于九宫格预览和推理，建议使用较低分辨率。</small></label>
        </> : <label className="full-field"><span className="field-label">USB 设备序号</span><input value={editing.deviceIndex ?? ''} readOnly/><small>设备序号由后端 DirectShow 发现，不建议手工修改。</small></label>}
      </div>
      <footer><button className="secondary-button" onClick={() => setEditing(undefined)} disabled={savingCamera}>取消</button><button className="primary-button" onClick={() => void saveCamera()} disabled={savingCamera}>{savingCamera ? <LoaderCircle className="spin" size={16}/> : <Save size={16}/>} {savingCamera ? '保存中' : '保存摄像头'}</button></footer>
    </section></div>}

    {discovered && <div className="modal-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) setDiscovered(undefined); }}><section className="config-modal device-modal" role="dialog" aria-modal="true" aria-labelledby="device-dialog-title">
      <header><div><span>DEVICE DISCOVERY</span><h2 id="device-dialog-title">发现 USB 摄像头</h2><p>以下设备来自后端服务所在电脑</p></div><button className="icon-button" aria-label="关闭设备发现" onClick={() => setDiscovered(undefined)}><X/></button></header>
      <div className="discovered-list">{discovered.length === 0 ? <div className="empty-devices"><Usb/><strong>没有发现摄像头</strong><span>确认设备已经连接到运行 YoloSafe.Server 的电脑。</span></div> : discovered.map(device => <article key={device.deviceIndex}><Usb/><div><strong>{device.label}</strong><small>DirectShow 设备 {device.deviceIndex}</small></div>{can('camera.create')&&<button className="secondary-button" onClick={() => addDiscoveredCamera(device)}>添加到配置</button>}</article>)}</div>
    </section></div>}

    {zoneCamera && <ZoneEditor camera={zoneCamera} onClose={() => setZoneCamera(undefined)} onChanged={message => setNotification({ tone: 'success', message })}/>}

    {notification && <div className={`toast ${notification.tone}`} role={notification.tone === 'error' ? 'alert' : 'status'}>{notification.tone === 'success' ? <CheckCircle2/> : <X/>}<span>{notification.message}</span><button aria-label="关闭提示" onClick={() => setNotification(undefined)}><X size={15}/></button></div>}
  </Page>;
}
