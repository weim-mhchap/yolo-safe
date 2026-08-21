import { apiBaseUrl, authorizedFetch } from './authGateway';

export const usingMockData = import.meta.env.VITE_USE_MOCK === 'true';

export interface ServerCameraConfiguration {
  id: string;
  code: string;
  name: string;
  sourceType: 'rtsp' | 'usb';
  primaryUrl: string;
  secondaryUrl: string;
  deviceIndex: number | null;
  enabled: boolean;
  runtimeState: 'online' | 'alarm' | 'offline';
  displayOrder: number;
  updatedAt: string;
}

export interface SaveServerCamera {
  code: string;
  name: string;
  sourceType: 'rtsp' | 'usb';
  primaryUrl: string;
  secondaryUrl: string;
  deviceIndex: number | null;
  enabled: boolean;
  displayOrder: number;
}

export interface ServerDiscoveredCamera { deviceIndex: number; name: string; }

export interface ZonePoint { x: number; y: number; }
export type ZoneStrokeStyle = 'Solid' | 'Dashed' | 'Dotted' | 'DashDot';

export interface DetectionZoneConfiguration {
  id: string;
  cameraId: string;
  name: string;
  enabled: boolean;
  points: ZonePoint[];
  strategyTypes: ('Phone' | 'Helmet')[];
  strokeColor: string;
  strokeStyle: ZoneStrokeStyle;
  updatedAt: string;
}

export interface SaveDetectionZone {
  name: string;
  enabled: boolean;
  points: ZonePoint[];
  strategyTypes: ('Phone' | 'Helmet')[];
  strokeColor: string;
  strokeStyle: ZoneStrokeStyle;
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await authorizedFetch(`${apiBaseUrl}${path}`, {
    ...init,
    headers: { 'Content-Type': 'application/json', ...init?.headers }
  });
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { detail?: string } | null;
    throw new Error(problem?.detail ?? `后端请求失败：HTTP ${response.status}`);
  }
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}

export const cameraConfigurationGateway = {
  list: () => request<ServerCameraConfiguration[]>('/api/cameras'),
  discoverUsb: () => request<ServerDiscoveredCamera[]>('/api/cameras/discover/usb'),
  save: (camera: SaveServerCamera, id?: string) => request<ServerCameraConfiguration>(
    id ? `/api/cameras/${encodeURIComponent(id)}` : '/api/cameras',
    { method: id ? 'PUT' : 'POST', body: JSON.stringify(camera) }),
  setEnabled: (id: string, enabled: boolean) => request<ServerCameraConfiguration>(`/api/cameras/${encodeURIComponent(id)}/enabled`, { method:'PUT', body:JSON.stringify({ enabled }) }),
  setDisplayOrder: (id: string, displayOrder: number) => request<ServerCameraConfiguration>(`/api/cameras/${encodeURIComponent(id)}/display-order`, { method:'PUT', body:JSON.stringify({ displayOrder }) }),
  listZones: (cameraId: string) => request<DetectionZoneConfiguration[]>(`/api/cameras/${encodeURIComponent(cameraId)}/zones`),
  saveZone: (cameraId: string, zone: SaveDetectionZone, zoneId?: string) => request<DetectionZoneConfiguration>(
    `/api/cameras/${encodeURIComponent(cameraId)}/zones${zoneId ? `/${encodeURIComponent(zoneId)}` : ''}`,
    { method: zoneId ? 'PUT' : 'POST', body: JSON.stringify(zone) }),
  deleteZone: (cameraId: string, zoneId: string) => request<void>(
    `/api/cameras/${encodeURIComponent(cameraId)}/zones/${encodeURIComponent(zoneId)}`,
    { method: 'DELETE' })
};
