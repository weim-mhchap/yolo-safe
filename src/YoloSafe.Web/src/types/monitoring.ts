export type CameraState = 'online' | 'alarm' | 'offline';
export type RiskType = 'Helmet' | 'Phone';

export interface DetectionBox {
  id: string;
  label: string;
  confidence: number;
  x: number;
  y: number;
  width: number;
  height: number;
  severity: 'warning' | 'danger';
}

export interface DetectionZoneView {
  id: string;
  cameraId: string;
  name: string;
  enabled: boolean;
  points: { x: number; y: number }[];
  strategyTypes: RiskType[];
  strokeColor: string;
  strokeStyle: 'Solid' | 'Dashed' | 'Dotted' | 'DashDot';
  updatedAt: string;
}

export interface CameraView {
  id: string;
  code: string;
  name: string;
  zone: string;
  state: CameraState;
  previewFps: number;
  inferenceFps: number;
  latencyMs: number;
  boxes: DetectionBox[];
  streamAvailable?: boolean;
  statusDetail?: string;
  displayOrder?: number;
  zones?: DetectionZoneView[];
}

export interface AlarmEvent {
  id: string;
  cameraId: string;
  cameraName: string;
  type: RiskType;
  title: string;
  confidence: number;
  durationSeconds: number;
  occurredAt: string;
  status: 'pending' | 'confirmed' | 'false-positive';
  snapshotPath?: string | null;
}

export interface SituationSnapshot {
  cameras: CameraView[];
  alarms: AlarmEvent[];
  onlineCount: number;
  todayAlarmCount: number;
  averageInferenceFps: number;
  endToEndLatencyMs: number;
  gpuLoad: number;
  gpuAvailable: boolean;
  gpuMemoryUsedMb: number;
  gpuMemoryTotalMb: number;
  inferenceQueueDepth: number;
  inferenceQueueCapacity: number;
  uptimeSeconds: number;
  serviceHealth: 'healthy' | 'degraded' | 'unavailable';
  serviceHealthDetail: string;
}
