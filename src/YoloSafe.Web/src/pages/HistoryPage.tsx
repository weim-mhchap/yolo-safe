import { CalendarRange, Download, LoaderCircle, Search } from "lucide-react";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Page } from "./AlarmCenterPage";
import { alarmHistoryGateway } from "../services/alarmHistoryGateway";
import type { AlarmEvent, CameraView } from "../types/monitoring";
import { useAuth } from "../auth/AuthContext";

interface Filters {
  cameraId: string;
  type: string;
  startDate: string;
  endDate: string;
}

const initialFilters: Filters = {
  cameraId: "",
  type: "",
  startDate: "",
  endDate: "",
};

function toApiFilters(filters: Filters) {
  return {
    cameraId: filters.cameraId || undefined,
    type: filters.type || undefined,
    from: filters.startDate
      ? new Date(`${filters.startDate}T00:00:00`).toISOString()
      : undefined,
    to: filters.endDate
      ? new Date(`${filters.endDate}T23:59:59.999`).toISOString()
      : undefined,
  };
}

function csvCell(value: string | number) {
  return `"${String(value).replaceAll('"', '""')}"`;
}

export function HistoryPage({ cameras }: { cameras: CameraView[] }) {
  const { can } = useAuth();
  const [draftFilters, setDraftFilters] = useState(initialFilters);
  const [filters, setFilters] = useState(initialFilters);
  const [rows, setRows] = useState<AlarmEvent[]>([]);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(10);
  const [totalCount, setTotalCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [exporting, setExporting] = useState(false);
  const [error, setError] = useState<string>();
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(undefined);
      try {
        const result = await alarmHistoryGateway.search(
          { ...toApiFilters(filters), page, pageSize },
          signal,
        );
        setRows(result.items);
        setTotalCount(result.totalCount);
      } catch (reason) {
        if (!signal?.aborted)
          setError(
            reason instanceof Error ? reason.message : "历史记录加载失败。",
          );
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [filters, page, pageSize],
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(() => {
    if (page > totalPages) setPage(totalPages);
  }, [page, totalPages]);

  const rangeText = useMemo(() => {
    if (totalCount === 0) return "暂无记录";
    const start = (page - 1) * pageSize + 1;
    return `显示 ${start}–${Math.min(start + rows.length - 1, totalCount)} 条`;
  }, [page, pageSize, rows.length, totalCount]);

  const applyFilters = () => {
    setPage(1);
    setFilters(draftFilters);
  };

  const exportCsv = async () => {
    setExporting(true);
    setError(undefined);
    try {
      const items = await alarmHistoryGateway.exportAll(toApiFilters(filters));
      const header = [
        "报警编号",
        "报警时间",
        "视频源",
        "自动检测类型",
        "置信度",
        "人工处置",
      ];
      const lines = items.map((item) =>
        [
          item.id,
          new Date(item.occurredAt).toLocaleString("zh-CN", { hour12: false }),
          item.cameraName,
          item.title,
          `${(item.confidence * 100).toFixed(1)}%`,
          item.status === "confirmed"
            ? "已确认"
            : item.status === "false-positive"
              ? "误报"
              : "待处置",
        ]
          .map(csvCell)
          .join(","),
      );
      const blob = new Blob(
        [`\uFEFF${header.map(csvCell).join(",")}\r\n${lines.join("\r\n")}`],
        { type: "text/csv;charset=utf-8" },
      );
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement("a");
      anchor.href = url;
      anchor.download = `YOLO-Safe-报警记录-${new Date().toISOString().slice(0, 10)}.csv`;
      anchor.style.display = "none";
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      window.setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "报警记录导出失败。");
    } finally {
      setExporting(false);
    }
  };

  return (
    <Page
      title="历史查询"
      subtitle="检索报警记录、原始截图与带检测标注的推理证据"
    >
      <section className="panel filter-panel">
        <label>
          视频源
          <select
            value={draftFilters.cameraId}
            onChange={(event) =>
              setDraftFilters((current) => ({
                ...current,
                cameraId: event.target.value,
              }))
            }
          >
            <option value="">全部视频源</option>
            {cameras.map((camera) => (
              <option value={camera.id} key={camera.id}>
                {camera.name}
              </option>
            ))}
          </select>
        </label>
        <label>
          风险类型
          <select
            value={draftFilters.type}
            onChange={(event) =>
              setDraftFilters((current) => ({
                ...current,
                type: event.target.value,
              }))
            }
          >
            <option value="">全部类型</option>
            <option value="Helmet">未佩戴安全帽</option>
            <option value="Phone">行走使用手机</option>
          </select>
        </label>
        <label>
          开始日期
          <div className="date-input">
            <CalendarRange size={16} />
            <input
              type="date"
              value={draftFilters.startDate}
              onChange={(event) =>
                setDraftFilters((current) => ({
                  ...current,
                  startDate: event.target.value,
                }))
              }
            />
          </div>
        </label>
        <label>
          结束日期
          <div className="date-input">
            <CalendarRange size={16} />
            <input
              type="date"
              value={draftFilters.endDate}
              onChange={(event) =>
                setDraftFilters((current) => ({
                  ...current,
                  endDate: event.target.value,
                }))
              }
            />
          </div>
        </label>
        <button
          className="primary-button"
          onClick={applyFilters}
          disabled={loading}
        >
          <Search size={16} />
          查询
        </button>
        {can('history.export')&&<button
          className="secondary-button"
          onClick={() => void exportCsv()}
          disabled={exporting}
        >
          {exporting ? (
            <LoaderCircle className="spin" size={16} />
          ) : (
            <Download size={16} />
          )}{" "}
          {exporting ? "导出中" : "导出 CSV"}
        </button>}
      </section>
      {error && (
        <div className="inline-error" role="alert">
          {error}
          <button onClick={() => void load()}>重试</button>
        </div>
      )}
      <section className="panel history-panel" aria-busy={loading}>
        <div className="panel-title">
          <div>
            <h2>报警记录</h2>
            <p>
              共 {totalCount} 条，{rangeText}
            </p>
          </div>
          {loading && (
            <span className="loading-caption">
              <LoaderCircle className="spin" size={15} />
              正在加载
            </span>
          )}
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>报警编号</th>
                <th>报警时间</th>
                <th>视频源</th>
                <th>自动检测类型</th>
                <th>置信度</th>
                <th>人工处置</th>
                <th>证据</th>
              </tr>
            </thead>
            <tbody>
              {loading ? (
                Array.from({ length: Math.min(pageSize, 8) }, (_, index) => (
                  <tr className="table-skeleton-row" key={index}>
                    <td colSpan={7}>
                      <i className="skeleton" />
                    </td>
                  </tr>
                ))
              ) : rows.length === 0 ? (
                <tr className="empty-row">
                  <td colSpan={7}>没有符合条件的报警记录</td>
                </tr>
              ) : (
                rows.map((row) => (
                  <tr key={row.id}>
                    <td className="mono">{row.id}</td>
                    <td>
                      {new Date(row.occurredAt).toLocaleString("zh-CN", {
                        hour12: false,
                      })}
                    </td>
                    <td>{row.cameraName}</td>
                    <td>{row.title}</td>
                    <td>{(row.confidence * 100).toFixed(1)}%</td>
                    <td>
                      <span className={`status-badge ${row.status}`}>
                        {row.status === "confirmed"
                          ? "已确认"
                          : row.status === "false-positive"
                            ? "误报"
                            : "待处置"}
                      </span>
                    </td>
                    <td>
                      <button className="text-button">原图</button>
                      <button className="text-button accent">推理图</button>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
        <footer className="pagination">
          <label>
            每页
            <select
              value={pageSize}
              onChange={(event) => {
                setPageSize(Number(event.target.value));
                setPage(1);
              }}
            >
              <option value="10">10</option>
              <option value="20">20</option>
              <option value="50">50</option>
              <option value="100">100</option>
            </select>
            条
          </label>
          <span>
            第 {page} / {totalPages} 页
          </span>
          <button
            disabled={page <= 1 || loading}
            onClick={() => setPage((current) => current - 1)}
          >
            上一页
          </button>
          <button
            disabled={page >= totalPages || loading}
            onClick={() => setPage((current) => current + 1)}
          >
            下一页
          </button>
        </footer>
      </section>
    </Page>
  );
}
