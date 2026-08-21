# Docker Compose 部署

YoloSafe 后端依赖 Windows 版 OpenCV/DirectShow，镜像必须在 **Windows 容器模式** 下构建。容器同时托管 ASP.NET Core API、SignalR/WebSocket 视频流和 React 静态页面，对外只暴露 `5080` 端口。

## 启动

1. 将 `.env.example` 复制为 `.env`，替换 JWT 密钥和初始管理员密码。JWT 密钥至少 32 字节。
2. 确认 `models/PersonPhone`、`models/SafetyHelmet` 中已有当前模型文件与清单。
3. Docker Desktop 切换为 Windows containers。
4. 在仓库根目录执行：

```powershell
docker compose up -d --build
docker compose ps
docker compose logs -f yolo-safe
```

访问 `http://localhost:5080`。数据、截图和日志持久化到根目录 `data/`，模型目录以只读方式挂载。

## 摄像头边界

- RTSP 摄像头适合容器部署，地址需要能从容器网络访问。
- Windows 容器无法稳定透传宿主机 USB 摄像头。需要 USB 摄像头时，建议在 Windows 主机原生运行 `YoloSafe.Server`；或把 USB 摄像头转为 RTSP 后再由容器接入。
- 初始管理员只会在用户表为空时创建。后续修改 `.env` 中密码不会覆盖数据库里的既有密码，应在“系统配置 → 用户与角色”中修改。
