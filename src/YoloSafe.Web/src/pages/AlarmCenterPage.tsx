import { AlertTriangle, CheckCircle2, Clock3, Eye, LoaderCircle, ShieldAlert, X } from "lucide-react";
import { useCallback, useEffect, useMemo, useState } from "react";
import { alarmHistoryGateway } from "../services/alarmHistoryGateway";
import type { AlarmEvent } from "../types/monitoring";
import { useAuth } from "../auth/AuthContext";

const DEFAULT_PAGE_SIZE = 10;

export function AlarmCenterPage({ alarms }: { alarms: AlarmEvent[] }) {
  const { can } = useAuth();
  const [rows, setRows] = useState<AlarmEvent[]>([]);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(DEFAULT_PAGE_SIZE);
  const [totalCount, setTotalCount] = useState(0);
  const [pendingCount, setPendingCount] = useState(0);
  const [closedToday, setClosedToday] = useState(0);
  const [loading, setLoading] = useState(true);
  const [actionId, setActionId] = useState<string>();
  const [evidence, setEvidence] = useState<AlarmEvent>();
  const [error, setError] = useState<string>();
  const refreshToken = `${alarms[0]?.id ?? "none"}:${alarms[0]?.status ?? "none"}:${alarms.length}`;
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));

  const load = useCallback(async (signal?: AbortSignal) => {
    setLoading(true);
    setError(undefined);
    try {
      const today = new Date();
      today.setHours(0, 0, 0, 0);
      const base = { page: 1, pageSize: 1 } as const;
      const [result, pending, confirmed, falsePositive] = await Promise.all([
        alarmHistoryGateway.search({ page, pageSize }, signal),
        alarmHistoryGateway.search({ ...base, status: "pending" }, signal),
        alarmHistoryGateway.search({ ...base, status: "confirmed", from: today.toISOString() }, signal),
        alarmHistoryGateway.search({ ...base, status: "false-positive", from: today.toISOString() }, signal),
      ]);
      setRows(result.items);
      setTotalCount(result.totalCount);
      setPendingCount(pending.totalCount);
      setClosedToday(confirmed.totalCount + falsePositive.totalCount);
      const normalizedPages = Math.max(1, Math.ceil(result.totalCount / pageSize));
      if (page > normalizedPages) setPage(normalizedPages);
    } catch (reason) {
      if (!signal?.aborted) setError(reason instanceof Error ? reason.message : "报警队列加载失败。");
    } finally {
      if (!signal?.aborted) setLoading(false);
    }
  }, [page, pageSize]);

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load, refreshToken]);

  const rangeText = useMemo(() => {
    if (totalCount === 0) return "暂无报警";
    const start = (page - 1) * pageSize + 1;
    return `${start}–${Math.min(start + rows.length - 1, totalCount)} / ${totalCount}`;
  }, [page, pageSize, rows.length, totalCount]);

  const setDisposition = async (alarm: AlarmEvent, disposition: 'confirmed'|'false-positive') => {
    if (alarm.status !== "pending" || actionId) return;
    setActionId(alarm.id);
    setError(undefined);
    try {
      await alarmHistoryGateway.setDisposition(alarm.id, disposition);
      await load();
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "报警处置失败。");
    } finally {
      setActionId(undefined);
    }
  };

  return <Page title="报警中心" subtitle="实时汇聚多路视频风险，支持确认、误报标记与处置追溯">
    <div className="summary-cards">
      <Summary icon={ShieldAlert} label="待处置" value={String(pendingCount)} tone="danger"/>
      <Summary icon={Clock3} label="队列总数" value={String(totalCount)}/>
      <Summary icon={CheckCircle2} label="今日已闭环" value={String(closedToday)} tone="success"/>
    </div>
    {error && <div className="inline-error" role="alert">{error}<button onClick={() => void load()}>重试</button></div>}
    <section className="panel alarm-panel" aria-busy={loading}>
      <div className="panel-title"><div><h2>实时报警队列</h2><p>高风险事件优先展示 · {rangeText}</p></div><span className="pulse-label">{loading ? <LoaderCircle className="spin" size={14}/> : <i/>} {loading ? "正在加载" : "实时更新"}</span></div>
      <div className="alarm-table table-wrap">
        <table><thead><tr><th>报警时间</th><th>风险类型</th><th>视频源</th><th>置信度</th><th>持续时间</th><th>状态</th><th>操作</th></tr></thead>
          <tbody>{loading ? Array.from({ length: pageSize }, (_, index) => <tr className="table-skeleton-row" key={index}><td colSpan={7}><i className="skeleton"/></td></tr>) : rows.length === 0 ? <tr className="empty-row"><td colSpan={7}>当前没有报警记录</td></tr> : rows.map(alarm => <tr key={alarm.id}>
            <td>{new Date(alarm.occurredAt).toLocaleString("zh-CN", { hour12: false })}</td>
            <td><span className={`risk-badge ${alarm.type.toLowerCase()}`}><AlertTriangle size={14}/>{alarm.title}</span></td>
            <td>{alarm.cameraName}</td><td>{(alarm.confidence * 100).toFixed(1)}%</td><td>{alarm.durationSeconds.toFixed(1)} 秒</td>
            <td><span className={`status-badge ${alarm.status}`}>{alarm.status === "pending" ? "待处置" : alarm.status === "confirmed" ? "已确认" : "误报"}</span></td>
            <td className="action-cell">{can('alarm.evidence.view')&&<button className="text-button" disabled={!alarm.snapshotPath} title={alarm.snapshotPath ? "查看原图和推理图" : "该记录没有截图"} onClick={() => setEvidence(alarm)}><Eye size={14}/>查看证据</button>}{can('alarm.confirm') && <button className="text-button accent" disabled={alarm.status !== "pending" || actionId === alarm.id} onClick={() => void setDisposition(alarm,'confirmed')}>{actionId === alarm.id && <LoaderCircle className="spin" size={14}/>}确认</button>}{can('alarm.false_positive')&&<button className="text-button" disabled={alarm.status!=="pending"||actionId===alarm.id} onClick={()=>void setDisposition(alarm,'false-positive')}>标记误报</button>}</td>
          </tr>)}</tbody>
        </table>
      </div>
      <footer className="pagination"><label>每页<select value={pageSize} onChange={event => { setPageSize(Number(event.target.value)); setPage(1); }}><option value="10">10</option><option value="20">20</option><option value="50">50</option><option value="100">100</option></select>条</label><span>第 {page} / {totalPages} 页</span><button disabled={page <= 1 || loading} onClick={() => setPage(current => current - 1)}>上一页</button><button disabled={page >= totalPages || loading} onClick={() => setPage(current => current + 1)}>下一页</button></footer>
    </section>
    {evidence && <EvidenceDialog alarm={evidence} onClose={() => setEvidence(undefined)}/>}
  </Page>;
}

function EvidenceDialog({ alarm, onClose }: { alarm: AlarmEvent; onClose: () => void }) {
  return <div className="modal-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) onClose(); }}><section className="evidence-dialog" role="dialog" aria-modal="true" aria-labelledby="evidence-title"><header><div><span>ALARM EVIDENCE</span><h2 id="evidence-title">{alarm.title} · {alarm.cameraName}</h2></div><button className="icon-button" aria-label="关闭证据预览" onClick={onClose}><X/></button></header><div className="evidence-grid"><figure><img src={alarmHistoryGateway.evidenceUrl(alarm.id, "original")} alt={`${alarm.cameraName} 报警原图`}/><figcaption>原始截图</figcaption></figure><figure><img src={alarmHistoryGateway.evidenceUrl(alarm.id, "inference")} alt={`${alarm.cameraName} 带检测框推理图`}/><figcaption>推理图 · 方框与置信度</figcaption></figure></div></section></div>;
}

function Summary({ icon: Icon, label, value, tone = "" }: { icon: typeof ShieldAlert; label: string; value: string; tone?: string }) {
  return <div className={`summary-card ${tone}`}><Icon/><div><span>{label}</span><strong>{value}</strong></div></div>;
}

export function Page({ title, subtitle, children }: { title: string; subtitle: string; children: React.ReactNode }) {
  const { user } = useAuth();
  return <section className="management-page"><header className="page-header"><div><span>OPERATIONS CENTER</span><h1>{title}</h1><p>{subtitle}</p></div><div className="operator"><i/> 系统在线　{user?.displayName} · {roleLabel(user?.role)}</div></header>{children}</section>;
}

function roleLabel(role?: string) { return role === 'Administrator' ? '管理员' : role === 'Operator' ? '操作员' : '访客'; }
