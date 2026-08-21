import { useEffect, useState } from 'react';
import type { CameraView, DetectionBox } from '../types/monitoring';
import { apiBaseUrl, getAccessToken } from '../services/authGateway';

export interface CameraStreamMetadata {
  type: 'frame';
  frameId: number;
  capturedAt: string;
  width: number;
  height: number;
  boxes: DetectionBox[];
  previewFps: number;
  inferenceFps: number;
  latencyMs: number;
  droppedFrames: number;
}

type ConnectionState = 'placeholder' | 'connecting' | 'online' | 'reconnecting' | 'offline';

function createStreamUrl(cameraId: string) {
  const apiUrl = new URL(apiBaseUrl || window.location.origin);
  apiUrl.protocol = apiUrl.protocol === 'https:' ? 'wss:' : 'ws:';
  apiUrl.pathname = `/api/cameras/${encodeURIComponent(cameraId)}/stream`;
  apiUrl.search = new URLSearchParams({ access_token: getAccessToken() ?? '' }).toString();
  return apiUrl.toString();
}

export function useCameraStream(camera: CameraView) {
  const [imageUrl, setImageUrl] = useState<string>();
  const [metadata, setMetadata] = useState<CameraStreamMetadata>();
  const [connectionState, setConnectionState] = useState<ConnectionState>(camera.streamAvailable ? 'connecting' : 'placeholder');

  useEffect(() => {
    if (!camera.streamAvailable) {
      setConnectionState('placeholder');
      return;
    }
    let disposed = false;
    let socket: WebSocket | undefined;
    let reconnectTimer: number | undefined;
    let attempt = 0;
    let currentObjectUrl: string | undefined;
    let pendingMetadata: CameraStreamMetadata | undefined;

    const connect = () => {
      if (disposed) return;
      setConnectionState(attempt === 0 ? 'connecting' : 'reconnecting');
      socket = new WebSocket(createStreamUrl(camera.id));
      socket.binaryType = 'blob';
      socket.onopen = () => { attempt = 0; setConnectionState('connecting'); };
      socket.onmessage = event => {
        if (typeof event.data === 'string') {
          try {
            const parsed = JSON.parse(event.data) as CameraStreamMetadata;
            if (parsed.type === 'frame') { pendingMetadata = parsed; setMetadata(parsed); }
          } catch { setConnectionState('offline'); }
          return;
        }
        if (!(event.data instanceof Blob) || !pendingMetadata) return;
        const nextUrl = URL.createObjectURL(event.data);
        if (currentObjectUrl) URL.revokeObjectURL(currentObjectUrl);
        currentObjectUrl = nextUrl;
        setImageUrl(nextUrl);
        setConnectionState('online');
      };
      socket.onerror = () => socket?.close();
      socket.onclose = () => {
        if (disposed) return;
        attempt += 1;
        setConnectionState(attempt >= 3 ? 'offline' : 'reconnecting');
        const delay = Math.min(10_000, 750 * 2 ** Math.min(attempt - 1, 4));
        reconnectTimer = window.setTimeout(connect, delay);
      };
    };

    connect();
    return () => {
      disposed = true;
      if (reconnectTimer !== undefined) window.clearTimeout(reconnectTimer);
      socket?.close(1000, 'component disposed');
      if (currentObjectUrl) URL.revokeObjectURL(currentObjectUrl);
    };
  }, [camera.id, camera.streamAvailable]);

  return { imageUrl, metadata, connectionState };
}
