import {
  Activity,
  AlertTriangle,
  ArrowRight,
  Bot,
  Clock3,
  Gauge,
  MonitorDot,
} from "lucide-react";
import { useEffect, useMemo, useState } from "react";
import { BrandMark } from "../components/BrandMark";
import { CameraCard } from "../components/CameraCard";
import { FocusOverlay } from "../components/FocusOverlay";
import type { CameraView, SituationSnapshot } from "../types/monitoring";

export function WallboardPage({
  snapshot,
  onOpenManagement,
}: {
  snapshot: SituationSnapshot;
  onOpenManagement: () => void;
}) {
  const [selectedId, setSelectedId] = useState(snapshot.cameras[0]?.id);
  const [focused, setFocused] = useState<CameraView>();
  const [clock, setClock] = useState(new Date());
  useEffect(() => {
    const timer = window.setInterval(() => setClock(new Date()), 1000);
    return () => clearInterval(timer);
  }, []);
  const orderedCameras = useMemo(
    () =>
      [...snapshot.cameras].sort((a, b) =>
        a.id === selectedId ? -1 : b.id === selectedId ? 1 : 0,
      ),
    [snapshot.cameras, selectedId],
  );
  const activeAlarms = snapshot.alarms.filter(
    (alarm) => alarm.status === "pending",
  );

  return (
    <main className="wallboard">
      <header className="command-header">
        <BrandMark />
        <div className="command-title">
          <span>SITUATIONAL AWARENESS</span>
          <h1>全域安全态势中心</h1>
        </div>
        <div className="command-actions">
          <div className="clock">
            <strong>
              {clock
                .toLocaleString("zh-CN", { hour12: false })
                .replaceAll("/", "-")}
            </strong>
            <small>稳定运行 18天 06:42</small>
          </div>
          <button className="management-button" onClick={onOpenManagement}>
            进入管理中台 <ArrowRight size={17} />
          </button>
        </div>
      </header>

      <section className="situation-strip" aria-label="实时态势指标">
        <div className="matrix-title">
          <strong>实时监控矩阵</strong>
          <span>点击画面切换主视角 · 双击进入全屏</span>
        </div>
        <Metric
          icon={MonitorDot}
          value={`${snapshot.onlineCount} / ${snapshot.cameras.length}`}
          label="在线摄像头"
          tone="success"
        />
        <Metric
          icon={AlertTriangle}
          value={activeAlarms.length}
          label="当前报警"
          tone="danger"
        />
        <Metric
          icon={Activity}
          value={snapshot.todayAlarmCount}
          label="今日报警"
        />
        <Metric
          icon={Bot}
          value={snapshot.averageInferenceFps.toFixed(1)}
          label="平均推理 FPS"
        />
        <Metric
          icon={Clock3}
          value={snapshot.endToEndLatencyMs}
          label="端到端延迟 ms"
        />
        <div className="view-tabs" aria-label="大屏布局">
          <button>均分</button>
          <button className="active">态势</button>
          <button>轮巡</button>
        </div>
      </section>

      <section className="wallboard-workspace">
        <div className="camera-mosaic">
          {orderedCameras.map((camera) => (
            <CameraCard
              key={camera.id}
              camera={camera}
              hero={camera.id === selectedId}
              onSelect={() => setSelectedId(camera.id)}
              onExpand={() => setFocused(camera)}
            />
          ))}
        </div>
        <aside className="intel-rail">
          <div className="rail-heading">
            <strong>实时风险事件</strong>
            <span>{activeAlarms.length} 条待处置</span>
          </div>
          <div className="risk-list">
            {snapshot.alarms.map((alarm) => (
              <article
                className={`risk-card ${alarm.type.toLowerCase()}`}
                key={alarm.id}
              >
                <div>
                  <strong>{alarm.title}</strong>
                  <time>
                    {new Date(alarm.occurredAt).toLocaleTimeString("zh-CN", {
                      hour12: false,
                    })}
                  </time>
                </div>
                <span>
                  {alarm.cameraName} ·{" "}
                  {snapshot.cameras.find((x) => x.id === alarm.cameraId)?.code}
                </span>
                <small>
                  置信度 <b>{(alarm.confidence * 100).toFixed(1)}%</b>　持续{" "}
                  {alarm.durationSeconds.toFixed(1)} 秒
                </small>
              </article>
            ))}
          </div>
          <div className="gpu-panel">
            <div
              className="gpu-ring"
              style={
                {
                  "--load": `${snapshot.gpuLoad * 3.6}deg`,
                } as React.CSSProperties
              }
            >
              <span>
                <strong>{snapshot.gpuLoad}%</strong>GPU LOAD
              </span>
            </div>
            <div className="health-bars">
              <Health label="显存占用" value="5.8 / 12 GB" width="72%" />
              <Health label="推理队列" value="2 / 9" width="36%" />
              <Health label="服务健康" value="运行正常" width="92%" success />
            </div>
          </div>
        </aside>
      </section>
      <FocusOverlay camera={focused} onClose={() => setFocused(undefined)} />
    </main>
  );
}

function Metric({
  icon: Icon,
  value,
  label,
  tone = "",
}: {
  icon: typeof Gauge;
  value: string | number;
  label: string;
  tone?: string;
}) {
  return (
    <div className={`metric ${tone}`}>
      <Icon size={18} />
      <strong>{value}</strong>
      <span>{label}</span>
    </div>
  );
}

function Health({
  label,
  value,
  width,
  success,
}: {
  label: string;
  value: string;
  width: string;
  success?: boolean;
}) {
  return (
    <div className="health-row">
      <div>
        <span>{label}</span>
        <strong className={success ? "success-text" : ""}>{value}</strong>
      </div>
      <i>
        <b style={{ width }} />
      </i>
    </div>
  );
}
