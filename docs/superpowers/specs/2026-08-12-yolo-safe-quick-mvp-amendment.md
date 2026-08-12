# YOLO Safe 快速 MVP 设计修订

- 日期：2026-08-12
- 状态：用户已确认
- 修订对象：`2026-08-12-yolo-safe-video-monitoring-design.md`

## 1. 修订原因

本项目是单机、离线、企业内部使用。训练好的 ONNX 模型由开发/部署人员人工复制到程序约定目录，程序重启后加载。原设计中的模型包导入、数据库激活、历史回滚、下载白名单、Pending 恢复协议以及针对本机恶意重解析点/TOCTOU 攻击的供应链防护超出首版必要范围。

## 2. 首版模型目录

```text
Models/
├─ PersonPhone/
│  ├─ model.onnx
│  ├─ labels.txt
│  ├─ manifest.json
│  └─ LICENSE.txt
└─ SafetyHelmet/
   ├─ model.onnx
   ├─ labels.txt
   ├─ manifest.json
   └─ LICENSE.txt
```

`manifest.json` 保存用途、名称、版本、模型文件、标签文件、许可证文件、SHA-256、解码器、输入尺寸、颜色顺序、归一化参数、输出契约和验证状态。

## 3. 启动行为

1. 路径由配置指定，默认是可执行程序旁的 `Models`；相对路径从 `AppContext.BaseDirectory` 解析。
2. 程序只读取固定的 `PersonPhone` 和 `SafetyHelmet` 子目录，不扫描任意压缩包，也不从网络下载。
3. 加载前检查文件存在、路径仍位于配置的模型根目录、SHA-256、非空标签与许可证、manifest 字段和 ONNX 输入输出契约。
4. 校验成功后创建 ONNX Runtime 会话；失败时视频仍可预览，检测按钮禁用并显示具体错误。
5. 报警记录保存模型用途、名称、版本和 SHA-256 快照。
6. 更换模型时停止程序，完整替换对应子目录，再启动程序。首版不支持 UI 导入、热切换和回滚。

## 4. 保留与取消

保留：CPU/CUDA/Auto、CUDA 失败回退、真实 ONNX 元数据校验、模型来源/许可证文档、报警模型快照。

取消：模型包下载器、UI 导入、数据库激活版本、自动回滚、导入事务、Pending 恢复、恶意 junction/TOCTOU 对抗。

其余视频源、检测策略、状态机、报警、SQLite、UI、保留期和验证要求不变。
