import { ArrowLeft, Radio } from 'lucide-react';
import type { CameraView } from '../types/monitoring';
import { CameraCard } from './CameraCard';

export function FocusOverlay({ camera, mirrored, onToggleMirror, onClose }: { camera?: CameraView; mirrored: boolean; onToggleMirror: () => void; onClose: () => void }) {
  if (!camera) return null;
  return <div className="focus-overlay" role="dialog" aria-modal="true" aria-label={`${camera.name}全屏监控`}>
    <div className="focus-topbar">
      <button className="ghost-button" onClick={onClose}><ArrowLeft size={18}/> 返回态势大屏</button>
      <div><Radio size={16}/><span>{camera.name}</span><small>{camera.code} · {camera.zone}</small></div>
      <span className="live-pill"><i/> LIVE</span>
    </div>
    <CameraCard camera={camera} hero mirrored={mirrored} onToggleMirror={onToggleMirror} onSelect={() => undefined} onExpand={() => undefined}/>
  </div>;
}
