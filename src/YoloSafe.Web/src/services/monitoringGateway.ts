import * as signalR from '@microsoft/signalr';
import { initialSnapshot } from '../data/mockMonitoring';
import type { SituationSnapshot } from '../types/monitoring';
import { apiBaseUrl, authorizedFetch, getAccessToken } from './authGateway';

export interface MonitoringGateway {
  loadSnapshot(signal?: AbortSignal): Promise<SituationSnapshot>;
  subscribe(onSnapshot: (snapshot: SituationSnapshot) => void): Promise<() => Promise<void>>;
}

export class MockMonitoringGateway implements MonitoringGateway {
  async loadSnapshot(): Promise<SituationSnapshot> { return initialSnapshot; }
  async subscribe(): Promise<() => Promise<void>> { return async () => undefined; }
}

export class ApiMonitoringGateway implements MonitoringGateway {
  constructor(private readonly apiBaseUrl: string, private readonly hubUrl: string) {}

  async loadSnapshot(signal?: AbortSignal): Promise<SituationSnapshot> {
    const response = await authorizedFetch(`${this.apiBaseUrl}/api/monitoring/snapshot`, { signal });
    if (!response.ok) throw new Error(`态势数据加载失败：HTTP ${response.status}`);
    return response.json() as Promise<SituationSnapshot>;
  }

  async subscribe(onSnapshot: (snapshot: SituationSnapshot) => void): Promise<() => Promise<void>> {
    const connection = new signalR.HubConnectionBuilder()
      .withUrl(this.hubUrl, { accessTokenFactory: () => getAccessToken() ?? '' })
      .withAutomaticReconnect()
      .configureLogging(signalR.LogLevel.Warning)
      .build();
    connection.on('SituationUpdated', onSnapshot);
    await connection.start();
    return async () => { connection.off('SituationUpdated', onSnapshot); await connection.stop(); };
  }
}

export async function attachWebRtcStream(video: HTMLVideoElement, apiBaseUrl: string, cameraId: string): Promise<() => void> {
  const peer = new RTCPeerConnection();
  peer.ontrack = event => { video.srcObject = event.streams[0]; };
  peer.addTransceiver('video', { direction: 'recvonly' });
  const offer = await peer.createOffer();
  await peer.setLocalDescription(offer);
  const response = await authorizedFetch(`${apiBaseUrl}/api/cameras/${cameraId}/webrtc/offer`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(offer)
  });
  if (!response.ok) { peer.close(); throw new Error(`视频协商失败：HTTP ${response.status}`); }
  await peer.setRemoteDescription(await response.json() as RTCSessionDescriptionInit);
  return () => { video.srcObject = null; peer.close(); };
}

export const monitoringGateway: MonitoringGateway = import.meta.env.VITE_USE_MOCK === 'true'
  ? new MockMonitoringGateway()
  : new ApiMonitoringGateway(
      apiBaseUrl,
      import.meta.env.VITE_SIGNALR_HUB_URL ?? `${apiBaseUrl}/hubs/monitoring`);
