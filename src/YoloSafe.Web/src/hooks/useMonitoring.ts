import { useEffect, useState } from 'react';
import { monitoringGateway } from '../services/monitoringGateway';
import type { SituationSnapshot } from '../types/monitoring';

export function useMonitoring() {
  const [snapshot, setSnapshot] = useState<SituationSnapshot>();
  const [error, setError] = useState<string>();

  useEffect(() => {
    const controller = new AbortController();
    let unsubscribe: (() => Promise<void>) | undefined;
    monitoringGateway.loadSnapshot(controller.signal)
      .then(value => { setSnapshot(value); return monitoringGateway.subscribe(setSnapshot); })
      .then(stop => { unsubscribe = stop; })
      .catch(reason => { if (!controller.signal.aborted) setError(reason instanceof Error ? reason.message : '态势数据加载失败'); });
    return () => { controller.abort(); void unsubscribe?.(); };
  }, []);

  return { snapshot, error };
}
