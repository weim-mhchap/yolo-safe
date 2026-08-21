import { initialSnapshot } from '../data/mockMonitoring';
import type { AlarmEvent } from '../types/monitoring';
import { apiBaseUrl, authorizedFetch, getAccessToken } from './authGateway';

export interface AlarmHistoryQuery {
  cameraId?: string;
  type?: string;
  status?: AlarmEvent['status'];
  from?: string;
  to?: string;
  page: number;
  pageSize: number;
}

export interface AlarmHistoryResult {
  items: AlarmEvent[];
  page: number;
  pageSize: number;
  totalCount: number;
}

const usingMockData = import.meta.env.VITE_USE_MOCK === 'true';

function createQueryString(query: AlarmHistoryQuery) {
  const parameters = new URLSearchParams({ page: String(query.page), pageSize: String(query.pageSize) });
  if (query.cameraId) parameters.set('cameraId', query.cameraId);
  if (query.type) parameters.set('type', query.type);
  if (query.status) parameters.set('status', query.status);
  if (query.from) parameters.set('from', query.from);
  if (query.to) parameters.set('to', query.to);
  return parameters.toString();
}

async function search(query: AlarmHistoryQuery, signal?: AbortSignal): Promise<AlarmHistoryResult> {
  if (usingMockData) {
    const filtered = initialSnapshot.alarms.filter(alarm =>
      (!query.cameraId || alarm.cameraId === query.cameraId) &&
      (!query.type || alarm.type === query.type) &&
      (!query.status || alarm.status === query.status) &&
      (!query.from || new Date(alarm.occurredAt) >= new Date(query.from)) &&
      (!query.to || new Date(alarm.occurredAt) <= new Date(query.to)));
    const start = (query.page - 1) * query.pageSize;
    return { items: filtered.slice(start, start + query.pageSize), page: query.page, pageSize: query.pageSize, totalCount: filtered.length };
  }
  const response = await authorizedFetch(`${apiBaseUrl}/api/alarms?${createQueryString(query)}`, { signal });
  if (!response.ok) throw new Error(`历史记录加载失败：HTTP ${response.status}`);
  return response.json() as Promise<AlarmHistoryResult>;
}

async function setDisposition(id: string, disposition: 'confirmed' | 'false-positive'): Promise<void> {
  if (usingMockData) return;
  const response = await authorizedFetch(`${apiBaseUrl}/api/alarms/${encodeURIComponent(id)}/${disposition === 'confirmed' ? 'confirm' : 'false-positive'}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' }
  });
  if (!response.ok) throw new Error(`报警处置失败：HTTP ${response.status}`);
}

function evidenceUrl(id: string, variant: 'original' | 'inference') {
  const parameters = new URLSearchParams({ access_token: getAccessToken() ?? '' });
  return `${apiBaseUrl}/api/alarms/${encodeURIComponent(id)}/evidence/${variant}?${parameters}`;
}

async function exportAll(query: Omit<AlarmHistoryQuery, 'page' | 'pageSize'>): Promise<AlarmEvent[]> {
  const first = await search({ ...query, page: 1, pageSize: 200 });
  const items = [...first.items];
  const pages = Math.ceil(first.totalCount / 200);
  for (let page = 2; page <= pages; page += 1) {
    const result = await search({ ...query, page, pageSize: 200 });
    items.push(...result.items);
  }
  return items;
}

export const alarmHistoryGateway = { search, exportAll, setDisposition, evidenceUrl };
