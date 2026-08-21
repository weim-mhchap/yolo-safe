import { FlipHorizontal2, LoaderCircle, Maximize2, Signal, WifiOff } from 'lucide-react';
import { useCameraStream } from '../hooks/useCameraStream';
import type { CameraView } from '../types/monitoring';

interface Props {
  camera: CameraView;
  hero?: boolean;
  mirrored: boolean;
  onSelect: () => void;
  onExpand: () => void;
  onToggleMirror: () => void;
}

export function CameraCard({ camera, hero, mirrored, onSelect, onExpand, onToggleMirror }: Props) {
  const stream = useCameraStream(camera);
  const boxes = stream.metadata?.boxes ?? camera.boxes;
  const isLive = stream.connectionState === 'online';
  const isConnecting = stream.connectionState === 'connecting' || stream.connectionState === 'reconnecting';
  const effectiveState = isLive ? (boxes.some(box => box.severity === 'danger') ? 'alarm' : 'online') : camera.state;
  const statusLabel = effectiveState === 'alarm' ? '报警中'
    : isLive ? (hero ? '在线 · 实时流' : '在线')
      : isConnecting ? '连接中'
        : effectiveState === 'offline' ? '离线' : hero ? '在线 · 演示画面' : '在线';
  const previewFps = stream.metadata?.previewFps ?? camera.previewFps;
  const inferenceFps = stream.metadata?.inferenceFps ?? camera.inferenceFps;
  const latencyMs = stream.metadata?.latencyMs ?? camera.latencyMs;

  return <article
    className={`camera-card ${hero ? 'hero' : ''} ${effectiveState}`}
    tabIndex={0}
    role="button"
    aria-label={`${camera.name}，${statusLabel}，单击切换为主画面`}
    onClick={onSelect}
    onDoubleClick={onExpand}
    onKeyDown={event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); onSelect(); } }}
  >
    <header className="camera-header">
      <div><strong>{camera.name}</strong><span>{camera.code}</span></div>
      <span className="camera-status">{isConnecting ? <LoaderCircle className="spin" size={13}/> : effectiveState === 'offline' ? <WifiOff size={13}/> : <Signal size={13}/>} {statusLabel}</span>
    </header>
    <div className="factory-scene" aria-label={isLive ? `${camera.name}实时视频` : `${camera.name}状态画面`}>
      {stream.imageUrl ? <img className={`camera-stream-image ${mirrored ? 'mirrored' : ''}`} src={stream.imageUrl} alt=""/> : <>
        <i className="beam beam-a"/><i className="beam beam-b"/><i className="beam beam-c"/>
        <i className="conveyor"/><i className="machine"/><i className="person person-a"/><i className="person person-b"/>
      </>}
      {boxes.map(detection => <div key={detection.id} className={`detection-box ${detection.severity}`} style={{ left: `${mirrored ? 100 - detection.x - detection.width : detection.x}%`, top: `${detection.y}%`, width: `${detection.width}%`, height: `${detection.height}%` }}>
        <span>{detection.label} · {(detection.confidence * 100).toFixed(1)}%</span>
      </div>)}
      {(camera.zones ?? []).filter(zone => zone.points.length >= 3).map((zone, index) => <div className="camera-zone-overlay" key={zone.id}>
        <svg viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true"><polygon style={{ '--zone-color': zone.strokeColor || '#32D6F4', strokeDasharray: zoneDash(zone.strokeStyle) } as React.CSSProperties} points={zone.points.map(point => `${(mirrored ? 1 - point.x : point.x) * 100},${point.y * 100}`).join(' ')}/></svg>
        {hero && <span style={{ left: `${(mirrored ? 1 - zone.points[0].x : zone.points[0].x) * 100}%`, top: `${zone.points[0].y * 100}%` }}>{zone.name} · {index + 1}</span>}
      </div>)}
      {!isLive && camera.streamAvailable && <div className="stream-message">
        {isConnecting ? <LoaderCircle className="spin"/> : <WifiOff/>}
        <strong>{isConnecting ? '正在建立实时视频流' : '视频源无法连接'}</strong>
        <span>{stream.connectionState === 'reconnecting' ? '连接中断，正在自动重试' : camera.statusDetail}</span>
      </div>}
      {!camera.streamAvailable && camera.state === 'offline' && <div className="offline-message"><WifiOff/><strong>视频源离线</strong><span>{camera.statusDetail}</span></div>}
      {hero && <div className="hero-caption"><strong>{camera.name}</strong><span>{camera.zone} / {isLive ? '后端实时采集与推理' : camera.statusDetail}</span></div>}
      <button className={`mirror-button ${mirrored ? 'active' : ''}`} aria-label={`${mirrored ? '取消' : '启用'}${camera.name}左右反转`} title={mirrored ? '取消左右反转' : '左右反转'} aria-pressed={mirrored} onClick={event => { event.stopPropagation(); onToggleMirror(); }}><FlipHorizontal2 size={15}/></button>
      <button className="expand-button" aria-label={`全屏查看${camera.name}`} onClick={event => { event.stopPropagation(); onExpand(); }}><Maximize2 size={15}/></button>
    </div>
    <footer className="camera-metrics">
      <span>PREVIEW <b>{previewFps.toFixed(1)} FPS</b></span>
      <span>INFERENCE <b>{inferenceFps.toFixed(1)} FPS</b></span>
      {hero && <span>LATENCY <b>{latencyMs.toFixed(0)} ms</b></span>}
      <strong>{effectiveState === 'alarm' ? boxes.find(box => box.severity === 'danger')?.label : boxes.length ? `检测到 ${boxes.length} 个目标` : effectiveState === 'offline' ? '连接中断' : '未发现异常'}</strong>
    </footer>
  </article>;
}

function zoneDash(style: string) { return style === 'Solid' ? undefined : style === 'Dotted' ? '1 4' : style === 'DashDot' ? '8 3 1 3' : '7 4'; }
