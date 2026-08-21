import { AlertTriangle, Check, FlipHorizontal2, LoaderCircle, MousePointer2, Pentagon, Redo2, RotateCcw, Save, Square, Trash2, Undo2, X } from 'lucide-react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useCameraStream } from '../hooks/useCameraStream';
import type { CameraView } from '../types/monitoring';
import { cameraConfigurationGateway, type DetectionZoneConfiguration, type SaveDetectionZone, type ZonePoint, type ZoneStrokeStyle, usingMockData } from '../services/cameraConfigurationGateway';
import { useAuth } from '../auth/AuthContext';

interface CameraIdentity { id: string; code: string; name: string; state: CameraView['state']; enabled: boolean; }
interface Props { camera: CameraIdentity; onClose: () => void; onChanged: (message: string) => void; }
type DrawMode = 'select' | 'rectangle' | 'polygon';

const colors = ['#32d6f4', '#ff9c45', '#a78bfa', '#2ed39a', '#ffc44c'];
const strokeStyles: { value: ZoneStrokeStyle; label: string; dash: string }[] = [
  { value: 'Solid', label: '实线', dash: '' },
  { value: 'Dashed', label: '虚线', dash: '7 4' },
  { value: 'Dotted', label: '点线', dash: '1 4' },
  { value: 'DashDot', label: '点划线', dash: '8 3 1 3' }
];

export function ZoneEditor({ camera, onClose, onChanged }: Props) {
  const { can } = useAuth();
  const streamCamera = useMemo<CameraView>(() => ({ id: camera.id, code: camera.code, name: camera.name, zone: '', state: camera.state, previewFps: 0, inferenceFps: 0, latencyMs: 0, boxes: [], streamAvailable: !usingMockData && camera.enabled }), [camera]);
  const stream = useCameraStream(streamCamera);
  const [zones, setZones] = useState<DetectionZoneConfiguration[]>([]);
  const [selectedId, setSelectedId] = useState<string>();
  const [mode, setMode] = useState<DrawMode>('select');
  const [polygonDraft, setPolygonDraft] = useState<ZonePoint[]>([]);
  const [rectangleStart, setRectangleStart] = useState<ZonePoint>();
  const [rectangleEnd, setRectangleEnd] = useState<ZonePoint>();
  const [mirrored, setMirrored] = useState(false);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string>();
  const [history, setHistory] = useState<ZonePoint[][]>([]);
  const [redoHistory, setRedoHistory] = useState<ZonePoint[][]>([]);
  const [draggingVertex, setDraggingVertex] = useState<number>();
  const [deleteCandidate, setDeleteCandidate] = useState<DetectionZoneConfiguration>();
  const surfaceRef = useRef<HTMLDivElement>(null);
  const savedZonesRef = useRef(new Map<string, DetectionZoneConfiguration>());
  const selected = zones.find(zone => zone.id === selectedId);
  const isDirty = zoneSignature(zones) !== zoneSignature([...savedZonesRef.current.values()]);

  useEffect(() => {
    if (usingMockData) {
      const saved = localStorage.getItem(`yolo-safe.zones.${camera.id}`);
      const local = saved ? (JSON.parse(saved) as DetectionZoneConfiguration[]).map(normalizeZone) : [];
      savedZonesRef.current = zoneMap(local);
      setZones(local); setSelectedId(local[0]?.id); setLoading(false); return;
    }
    cameraConfigurationGateway.listZones(camera.id)
      .then(items => { const normalized = items.map(normalizeZone); savedZonesRef.current = zoneMap(normalized); setZones(normalized); setSelectedId(normalized[0]?.id); })
      .catch(reason => setError(reason instanceof Error ? reason.message : '区域加载失败。'))
      .finally(() => setLoading(false));
  }, [camera.id]);

  const displayPoint = (point: ZonePoint) => ({ x: (mirrored ? 1 - point.x : point.x) * 100, y: point.y * 100 });
  const eventPoint = (event: React.PointerEvent): ZonePoint => {
    const rect = surfaceRef.current!.getBoundingClientRect();
    const displayX = clamp((event.clientX - rect.left) / rect.width);
    return { x: mirrored ? 1 - displayX : displayX, y: clamp((event.clientY - rect.top) / rect.height) };
  };
  const updateSelected = (change: Partial<DetectionZoneConfiguration>) => setZones(current => current.map(zone => zone.id === selectedId ? { ...zone, ...change } : zone));
  const remember = () => {
    if (!selected) return;
    setHistory(current => [...current.slice(-19), clonePoints(selected.points)]);
    setRedoHistory([]);
  };
  const selectZone = (id: string) => { setSelectedId(id); setHistory([]); setRedoHistory([]); };

  const createZone = (points: ZonePoint[]) => {
    const zone: DetectionZoneConfiguration = { id: `new-${crypto.randomUUID()}`, cameraId: camera.id, name: `检测区域 ${zones.length + 1}`, enabled: true, points, strategyTypes: ['Phone', 'Helmet'], strokeColor: colors[zones.length % colors.length].toUpperCase(), strokeStyle: 'Solid', updatedAt: new Date().toISOString() };
    setZones(current => [...current, zone]); selectZone(zone.id); setMode('select'); setPolygonDraft([]); setRectangleStart(undefined); setRectangleEnd(undefined);
  };

  const onSurfacePointerDown = (event: React.PointerEvent) => {
    if (mode === 'rectangle') { const point = eventPoint(event); setRectangleStart(point); setRectangleEnd(point); event.currentTarget.setPointerCapture(event.pointerId); }
    else if (mode === 'polygon') setPolygonDraft(current => [...current, eventPoint(event)]);
  };
  const onSurfacePointerMove = (event: React.PointerEvent) => {
    if (mode === 'rectangle' && rectangleStart) setRectangleEnd(eventPoint(event));
    if (draggingVertex !== undefined && selected) {
      const points = [...selected.points]; points[draggingVertex] = eventPoint(event); updateSelected({ points });
    }
  };
  const onSurfacePointerUp = (event: React.PointerEvent) => {
    if (mode !== 'rectangle' || !rectangleStart) return;
    const end = eventPoint(event);
    const left = Math.min(rectangleStart.x, end.x), right = Math.max(rectangleStart.x, end.x);
    const top = Math.min(rectangleStart.y, end.y), bottom = Math.max(rectangleStart.y, end.y);
    if (right - left >= .02 && bottom - top >= .02) createZone([{ x: left, y: top }, { x: right, y: top }, { x: right, y: bottom }, { x: left, y: bottom }]);
    else { setRectangleStart(undefined); setRectangleEnd(undefined); setError('绘制区域太小，请拖动出一个更大的范围。'); }
  };

  const save = async () => {
    if (!selected) return;
    if (!selected.name.trim()) { setError('区域名称不能为空。'); return; }
    if (selected.points.length < 3) { setError('区域至少需要三个顶点。'); return; }
    if (selected.strategyTypes.length === 0) { setError('至少选择一个安全策略。'); return; }
    setSaving(true); setError(undefined);
    try {
      const payload: SaveDetectionZone = { name: selected.name.trim(), enabled: selected.enabled, points: selected.points, strategyTypes: selected.strategyTypes, strokeColor: selected.strokeColor, strokeStyle: selected.strokeStyle };
      let saved: DetectionZoneConfiguration;
      if (usingMockData) {
        saved = { ...selected, updatedAt: new Date().toISOString() };
        const next = zones.map(zone => zone.id === selected.id ? saved : zone);
        localStorage.setItem(`yolo-safe.zones.${camera.id}`, JSON.stringify(next));
      } else saved = await cameraConfigurationGateway.saveZone(camera.id, payload, selected.id.startsWith('new-') ? undefined : selected.id);
      savedZonesRef.current.delete(selected.id);
      savedZonesRef.current.set(saved.id, cloneZone(saved));
      setZones(current => current.map(zone => zone.id === selected.id ? saved : zone)); selectZone(saved.id);
      onChanged(`${saved.name} 已保存并应用，摄像头运行时将自动重新连接。`);
    } catch (reason) { setError(reason instanceof Error ? reason.message : '区域保存失败。'); }
    finally { setSaving(false); }
  };

  const remove = async (zone: DetectionZoneConfiguration) => {
    try {
      if (!usingMockData && !zone.id.startsWith('new-')) await cameraConfigurationGateway.deleteZone(camera.id, zone.id);
      const next = zones.filter(item => item.id !== zone.id); savedZonesRef.current.delete(zone.id); setZones(next); selectZone(next[0]?.id ?? '');
      if (usingMockData) localStorage.setItem(`yolo-safe.zones.${camera.id}`, JSON.stringify(next));
      setDeleteCandidate(undefined);
      onChanged(`${zone.name} 已删除。`);
    } catch (reason) { setError(reason instanceof Error ? reason.message : '区域删除失败。'); }
  };

  const undo = () => {
    if (!selected) return;
    const previous = history.at(-1);
    if (!previous) return;
    setRedoHistory(current => [...current.slice(-19), clonePoints(selected.points)]);
    updateSelected({ points: clonePoints(previous) });
    setHistory(current => current.slice(0, -1));
  };
  const redo = () => {
    if (!selected) return;
    const next = redoHistory.at(-1);
    if (!next) return;
    setHistory(current => [...current.slice(-19), clonePoints(selected.points)]);
    updateSelected({ points: clonePoints(next) });
    setRedoHistory(current => current.slice(0, -1));
  };
  const resetSelected = () => {
    if (!selected) return;
    const saved = savedZonesRef.current.get(selected.id);
    if (saved) setZones(current => current.map(zone => zone.id === selected.id ? cloneZone(saved) : zone));
    else setZones(current => current.filter(zone => zone.id !== selected.id));
    setHistory([]); setRedoHistory([]); setPolygonDraft([]); setRectangleStart(undefined); setRectangleEnd(undefined);
    if (!saved) setSelectedId(zones.find(zone => zone.id !== selected.id)?.id);
  };
  const close = () => { if (isDirty && !window.confirm('区域还有未保存的修改，确定关闭吗？')) return; onClose(); };
  const rectanglePreview = rectangleStart && rectangleEnd ? rectPoints(rectangleStart, rectangleEnd).map(displayPoint) : [];

  return <div className="zone-editor-backdrop"><section className="zone-editor" role="dialog" aria-modal="true" aria-labelledby="zone-editor-title">
    <header><div><span>DETECTION ZONE EDITOR</span><h2 id="zone-editor-title">{camera.name} · 检测区域</h2></div><button className="icon-button" aria-label="关闭区域编辑器" onClick={close}><X/></button></header>
    <div className="zone-toolbar" role="toolbar" aria-label="区域绘制工具">
      <Tool active={mode === 'select'} label="选择" onClick={() => setMode('select')} icon={<MousePointer2/>}/>
      <Tool active={mode === 'rectangle'} label="矩形区域" onClick={() => { setMode('rectangle'); setPolygonDraft([]); }} icon={<Square/>}/>
      <Tool active={mode === 'polygon'} label="多边形" onClick={() => { setMode('polygon'); setRectangleStart(undefined); }} icon={<Pentagon/>}/>
      <button onClick={() => createZone([{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 1, y: 1 }, { x: 0, y: 1 }])}><Check/>全画面</button>
      <button disabled={history.length === 0 || !selected} onClick={undo}><Undo2/>撤销</button>
      <button disabled={redoHistory.length === 0 || !selected} onClick={redo}><Redo2/>重做</button>
      <button disabled={!selected} onClick={resetSelected}><RotateCcw/>重置</button>
      <button className={mirrored ? 'active' : ''} onClick={() => setMirrored(value => !value)} aria-pressed={mirrored}><FlipHorizontal2/>左右反转</button>
      {mode === 'polygon' && <button className="zone-complete" disabled={polygonDraft.length < 3} onClick={() => createZone(polygonDraft)}><Check/>完成绘制</button>}
    </div>
    <div className="zone-editor-body">
      <div ref={surfaceRef} className={`zone-surface mode-${mode}`} onPointerDown={onSurfacePointerDown} onPointerMove={onSurfacePointerMove} onPointerUp={onSurfacePointerUp} onPointerCancel={() => { setRectangleStart(undefined); setDraggingVertex(undefined); }}>
        {stream.imageUrl ? <img src={stream.imageUrl} className={mirrored ? 'mirrored' : ''} alt={`${camera.name}区域配置画面`}/> : <div className="zone-no-frame"><LoaderCircle className={stream.connectionState === 'connecting' || stream.connectionState === 'reconnecting' ? 'spin' : ''}/><strong>{usingMockData ? '演示模式没有实时画面' : '正在获取摄像头画面'}</strong><span>仍可使用全画面区域；连接成功后再精确绘制。</span></div>}
        <svg viewBox="0 0 100 100" preserveAspectRatio="none" aria-label="检测区域绘制层">
          {zones.map((zone, zoneIndex) => { const points = zone.points.map(displayPoint); return <g key={zone.id} className={`zone-shape ${zone.id === selectedId ? 'selected' : ''} ${zone.enabled ? '' : 'disabled'}`} onPointerDown={event => { if (mode === 'select') { event.stopPropagation(); selectZone(zone.id); } }}>
            <polygon points={points.map(point => `${point.x},${point.y}`).join(' ')} style={{ '--zone-color': zone.strokeColor, strokeDasharray: strokeDash(zone.strokeStyle) } as React.CSSProperties}/>
            <text x={points[0]?.x ?? 0} y={Math.max(4, (points[0]?.y ?? 0) - 2)}>{zone.name}</text>
            {zone.id === selectedId && mode === 'select' && points.map((point, index) => <g key={index}><circle className="zone-vertex-hit" cx={point.x} cy={point.y} r="3.8" onPointerDown={event => { event.stopPropagation(); remember(); setDraggingVertex(index); (event.currentTarget as SVGCircleElement).setPointerCapture(event.pointerId); }} onPointerUp={() => setDraggingVertex(undefined)}/><circle className="zone-vertex-dot" cx={point.x} cy={point.y} r="1.15"/></g>) }
          </g>; })}
          {polygonDraft.length > 0 && <polyline className="zone-draft" points={polygonDraft.map(displayPoint).map(point => `${point.x},${point.y}`).join(' ')}/>}
          {rectanglePreview.length > 0 && <polygon className="zone-draft" points={rectanglePreview.map(point => `${point.x},${point.y}`).join(' ')}/>}
        </svg>
        <div className="zone-hint">{mode === 'rectangle' ? '按住鼠标拖出矩形区域' : mode === 'polygon' ? '沿边界点击，至少 3 个点后点击“完成绘制”' : '点击区域后可拖动顶点调整形状'}</div>
      </div>
      <aside className="zone-sidebar">
        <div className="zone-list-heading"><strong>区域列表</strong><span>{zones.length} 个</span></div>
        <div className="zone-list">{loading ? <div className="zone-empty"><LoaderCircle className="spin"/>正在加载</div> : zones.length === 0 ? <div className="zone-empty"><Pentagon/><strong>尚未配置区域</strong><span>选择矩形、多边形或全画面开始。</span></div> : zones.map(zone => <button key={zone.id} className={zone.id === selectedId ? 'active' : ''} onClick={() => selectZone(zone.id)}><i style={{ background: zone.strokeColor }}/><span><strong>{zone.name}</strong><small>{zone.enabled ? '已启用' : '已停用'} · {zone.strategyTypes.map(strategyLabel).join('、')}</small></span></button>)}</div>
        {selected && <div className="zone-properties">
          <label><span>区域名称</span><input className="zone-name-input" type="text" value={selected.name} onChange={event => updateSelected({ name: event.target.value })}/></label>
          <label className="zone-enabled"><input type="checkbox" checked={selected.enabled} onChange={event => updateSelected({ enabled: event.target.checked })}/><span>启用该区域</span></label>
          <fieldset className="zone-appearance"><legend>区域外观</legend><span className="zone-property-label">颜色</span><div className="zone-color-options">
            {colors.map(color => <button key={color} type="button" className={selected.strokeColor.toLowerCase() === color ? 'active' : ''} style={{ '--swatch': color } as React.CSSProperties} aria-label={`选择颜色 ${color}`} aria-pressed={selected.strokeColor.toLowerCase() === color} onClick={() => updateSelected({ strokeColor: color.toUpperCase() })}/>) }
            <label className="zone-custom-color" title="自定义颜色"><input type="color" value={selected.strokeColor} onChange={event => updateSelected({ strokeColor: event.target.value.toUpperCase() })}/><span>自定义</span></label>
          </div><span className="zone-property-label">线型</span><div className="zone-stroke-options">
            {strokeStyles.map(style => <button key={style.value} type="button" className={selected.strokeStyle === style.value ? 'active' : ''} aria-pressed={selected.strokeStyle === style.value} onClick={() => updateSelected({ strokeStyle: style.value })}><svg viewBox="0 0 44 8" aria-hidden="true"><line x1="2" y1="4" x2="42" y2="4" strokeDasharray={style.dash}/></svg><span>{style.label}</span></button>)}
          </div></fieldset>
          <fieldset><legend>应用策略</legend>{(['Phone', 'Helmet'] as const).map(strategy => <label key={strategy}><input type="checkbox" checked={selected.strategyTypes.includes(strategy)} onChange={event => updateSelected({ strategyTypes: event.target.checked ? [...selected.strategyTypes, strategy] : selected.strategyTypes.filter(item => item !== strategy) })}/><span>{strategyLabel(strategy)}</span></label>)}</fieldset>
          {can('zone.delete')&&<button className="zone-delete" onClick={() => setDeleteCandidate(selected)}><Trash2/>删除区域</button>}
        </div>}
      </aside>
    </div>
    {error && <div className="zone-error" role="alert">{error}</div>}
    <footer><span>坐标由系统自动换算，用户无需输入数值。</span><div><button className="secondary-button" onClick={close}>取消</button>{can('zone.edit')&&<button className="primary-button" disabled={!selected || saving} onClick={() => void save()}>{saving ? <LoaderCircle className="spin"/> : <Save/>}{saving ? '保存中' : '保存并应用'}</button>}</div></footer>
    {deleteCandidate && <div className="zone-confirm-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) setDeleteCandidate(undefined); }}><section className="zone-confirm-dialog" role="alertdialog" aria-modal="true" aria-labelledby="zone-delete-title" aria-describedby="zone-delete-description" onKeyDown={event => { if (event.key === 'Escape') setDeleteCandidate(undefined); }}>
      <div className="zone-confirm-icon"><AlertTriangle/></div><div><span>DESTRUCTIVE ACTION</span><h3 id="zone-delete-title">删除检测区域？</h3><p id="zone-delete-description">确定删除“{deleteCandidate.name}”吗？删除后该区域绑定的安全策略将不再执行。</p></div>
      <footer><button className="secondary-button" onClick={() => setDeleteCandidate(undefined)}>取消</button><button className="danger-button" autoFocus onClick={() => void remove(deleteCandidate)}><Trash2/>确认删除</button></footer>
    </section></div>}
  </section></div>;
}

function Tool({ active, label, icon, onClick }: { active: boolean; label: string; icon: React.ReactNode; onClick: () => void }) { return <button className={active ? 'active' : ''} onClick={onClick}>{icon}{label}</button>; }
function clamp(value: number) { return Math.max(0, Math.min(1, value)); }
function rectPoints(a: ZonePoint, b: ZonePoint): ZonePoint[] { const left = Math.min(a.x, b.x), right = Math.max(a.x, b.x), top = Math.min(a.y, b.y), bottom = Math.max(a.y, b.y); return [{ x: left, y: top }, { x: right, y: top }, { x: right, y: bottom }, { x: left, y: bottom }]; }
function strategyLabel(strategy: string) { return strategy === 'Phone' ? '使用手机' : strategy === 'Helmet' ? '未佩戴安全帽' : strategy; }
function strokeDash(style: ZoneStrokeStyle) { return strokeStyles.find(item => item.value === style)?.dash; }
function normalizeZone(zone: DetectionZoneConfiguration): DetectionZoneConfiguration { return { ...zone, strokeColor: zone.strokeColor || '#32D6F4', strokeStyle: zone.strokeStyle || 'Dashed' }; }
function clonePoints(points: ZonePoint[]) { return points.map(point => ({ ...point })); }
function cloneZone(zone: DetectionZoneConfiguration): DetectionZoneConfiguration { return { ...zone, points: clonePoints(zone.points), strategyTypes: [...zone.strategyTypes] }; }
function zoneMap(zones: DetectionZoneConfiguration[]) { return new Map(zones.map(zone => [zone.id, cloneZone(zone)])); }
function zoneSignature(zones: DetectionZoneConfiguration[]) { return JSON.stringify([...zones].sort((a, b) => a.id.localeCompare(b.id)).map(zone => ({ id: zone.id, name: zone.name, enabled: zone.enabled, points: zone.points, strategyTypes: [...zone.strategyTypes].sort(), strokeColor: zone.strokeColor, strokeStyle: zone.strokeStyle }))); }
