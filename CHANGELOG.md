# Changelog

All notable changes to **UnitySkills** will be documented in this file.

## [3.5.2] - 2026-12-26

> **`npx skills` 一行安装与首次 UPM 自举、纯标准库零依赖 Python 客户端、工程专属 Skill 孵化、视觉失败自动取证与审计缩略图，以及可复用 PlayMode 回归套件** — 全面打通“终端一行装 Skill → AI 自动体检并经确认写入 UPM → Unity 安全自启接通”的极简上手链路，同时为日常工程协作补齐团队规范 Skill 生成、PlayMode 失败自动抓帧取证、审计窗口缩略图预览与版本化回归套件；并重录 macOS Retina 跟鼠放大演示 GIF（纳入 Git LFS 追踪）。

### Added

- **`npx skills` 一行终端分发与外部托管所有权分治** — 新增根目录 `skills.sh.json` 对接 `vercel-labs/skills`（`npx skills add Besty0728/Unity-Skills`），对外仅暴露主技能 `unity-skills`（维护技能与评测技能标记 `metadata.internal: true` 保持隐藏）；`SkillInstallSyncService` 与 **AI Config** 面板自动识别外部托管副本并在升级自动同步时跳过提示（支持点击 Update 显式接管），对经 `.agents/skills` / `~/.agents/skills` 共享生效的工具（Cursor / OpenCode / Kimi Code 与全局共享 Antigravity）标注 **Shared** 绿标，避免重复安装。
- **首次环境自检、确定性 UPM 自举与一次性安全自动接通** — 新增 `BootstrapAutoStartService` 与 `references/bootstrap.md`；`unity_skills.py` 新增 `--doctor` 与 `--bootstrap [--beta|--ref <tag>] [--apply] [--wait-seconds]`，自动检测 Unity 工程根目录、`Packages/manifest.json` 与本地服务存活，经用户授权后写入 UPM 依赖并在 `Library/UnitySkills/` 落盘 15 分钟 TTL 一次性自启信号，切回 Unity 完成编译后于默认 **Auto** 安全模式自动启动服务一次（消费即删，绝不在 `batchmode` 运行）。
- **工程专属 Skill 孵化器（`--scout-project`）** — `unity_skills.py` 新增 `--scout-project [--write-skill] [--skill-name] [--output-dir] [--force]`，扫描当前 Unity 工程的渲染管线、关键包依赖、目录结构与核心约定，直接沉淀为团队共享的 `.agents/skills/<name>/SKILL.md`。
- **视觉 Before/After 闭环、PlayMode 失败自动抓帧与审计缩略图** — `play_scenario:run` 新增默认开启的 `captureOnFailure = true`，在断言失败退出 Play Mode 前自动抓帧存至 `Library/UnitySkills/visual-evidence/<jobId>_failure.png`（不污染 `Assets/`），写入 `failureEvidence` 并记录 `visual_evidence` 审计事件；`visual_capture` / `camera` 成功产出图片路径时同步记录 `visual_evidence`；**Audit Log** 窗口新增 `visual_evidence` 过滤类型与底部缩略图预览条（点击定位原图，切行/关闭显式释放 `Texture2D`），三语词条扩展至 2,277 条；`unity_skills.py` 新增 `capture_visual_diff()` 并在精简快照与 `verify_scenario` 中透传 `failureEvidence`。
- **Git 友好型可复用 PlayMode 回归剧本套件** — `unity_skills.py` 新增 `--init-scenario` 与 `--scenario-dir [--tag]`，支持批量执行版本化 `*.scenario.json` 回归剧本并自动剥离 `name` / `description` / `tags` / `schemaVersion` 本地元字段。

### Changed

- **Python 客户端零第三方依赖重写** — `unity_skills.py` HTTP 传输层改为 Python 3 纯标准库（`http.client` / `socket` / `gzip` / `urllib.parse`）实现并移除 `requests` 依赖，保留持久连接复用、超时控制与完整 275 项 Python 单元测试覆盖。
- **6 大 Agent 官方技能目录核验对齐与 Kimi Code 路径回正** — 逐一对照官方规范校正安装目录：Kimi Code 回正为 `.kimi-code/skills/`（全局 `$KIMI_CODE_HOME/skills/`，默认 `~/.kimi-code/skills/`，兼容自动迁移旧 `.kimi/skills/`），Antigravity 全局补齐对 `~/.agents/skills/` 共享目录的识别，并同步维护指南与同步脚本门禁。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `3.5.2`。

### Docs

- **全新 macOS Retina 33.33 fps 跟鼠放大演示 GIF（Git LFS）与 README 优化** — 基于 Unity 6.3 LTS 实机重录双段式安装演示 GIF（`npx skills add` 终端一行安装 → Unity 6 启动服务与 AI Config 一键配置），由 50 MB 降至 27.4 MB 并通过 `.gitattributes` 启用 Git LFS 追踪；同步更新中英文 README 新工作流介绍、赞助商横幅默认折叠收起，DeepWiki 徽章切换为官方标准 Markdown 写法以启用自动定期刷新。

## [3.5.1] - 2026-12-24

> **超大场景性能与长会话内存稳定性更新** — 面向数万至近十万 GameObject 开放世界场景与长时间编辑器运行会话，根治 `GameObjectFinder` $O(N^2)$ 缓存校验阻塞、`FindByPath` 冷缓存全场景索引、`EditorChangeTrackerService.RebuildCatalog()` 全量遍历开销，以及 `BatchPersistence` / `ConsoleLogHistoryService` / `EditorBackgroundKeepAlive` 的 Mono Boehm LOH 与每帧分配；同时打磨 Codex 风格 Token 等级滑块左端圆角与扫光/星尘几何边界。

### Changed

- **变更目录大场景阈值门控** — `EditorChangeTrackerService.RebuildCatalog()` 在场景对象数 ≤ 5,000 时保持完整同步目录（不改变常规与评测范围语义）；超过阈值（如 80k–97k GO 大场景）自动切换按需模式并释放全量目录内存，配合 `Selection.selectionChanged` 浅层预热（上限 256）与大场景子树递归上限保护；所有场景同步受益于递归下传路径、复用 `List<Component>` 零 LINQ 分配与 $O(\text{subtree})$ 销毁清理。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `3.5.1`。

### Fixed

- **大场景查找 $O(N^2)$ 主线程卡顿与路径直达（Issue #71）** — 移除 `GameObjectFinder.GetOrBuildSceneCache()` 每次查询全量 `.All(go => go != null)` 扫描，改为编辑器生命周期失效回调 + 写路径同步失效 + $O(1)$ 惰性空滤，`RegisterCreated` 去重改用 `HashSet`；`BatchSkills.FilterTargets` 与 `GameObjectFinder.FindByPath` 在冷缓存下均直接从场景根向下解析（完整保留场景名前缀、大小写回退、同名兄弟回溯、非激活物体与名称含 `/` 语义），80k–97k GO 场景下路径查询由分钟/秒级降至亚毫秒至百毫秒级。
- **批作业持久化流式化与双日志窗口落盘裁剪（吸收并完善 PR #69）** — `BatchPersistence` 改用 `StreamReader`/`JsonTextReader` 与 `StreamWriter`/`JsonTextWriter` 流式读写（保留 `Formatting.Indented` 与尾部冗余校验），消除数 MB 的 Boehm LOH 字符串分配；通过专用序列化转换器仅在落盘时裁剪 `logWindow` 与 `failureLogWindow`（末尾 30 条、`message` ≤ 1,024、`stackTrace` ≤ 2,048，保护 UTF-16 代理对），内存实时 `ImmutableJobSnapshot`（`GET /jobs/{id}` 与 `?summary=scenario`）100% 保持完整；`EnsureLoaded` 仅在实际压缩旧超大文件时标记脏状态。
- **控制台日志流式刷盘与后台保活零分配快照（吸收并完善 PR #70）** — `LibraryStateFile.AppendLines` 新增流式 `Action<Stream>` 重载（保留 torn-tail 换行保护），`ConsoleLogHistoryService` 刷盘直写 `StreamWriter` 消除日志爆发期大字符串分配；`EditorBackgroundKeepAlive.GetSnapshot()` 稳态复用缓存快照并限制仅 Unity 主线程发布缓存，杜绝后台线程旧快照覆写竞态；`SkillsHttpServer.Dispatch` 改用 `BatchPersistence.HasActiveJobs()` 替代冷路径全量作业列表扫描。
- **Token 等级滑块左端圆角与扫光/星尘几何瑕疵** — `TokenLevelSliderWidget` 的 `AddAngledSweep` 改为直接按 `CapTrig` 全部半圆弧行（`CapSegments = 20`，21 行）驱动并按裁剪后实际坐标重算余弦亮度，彻底消除左圆角上下两道深紫月牙切角与外沿锯齿；`AddStarfield` 按每个星尘顶点自身 `y` 坐标精确裁切左圆角弧界，继续保持单批次零 GC 与低顶点开销。

### Docs

- **补全本地静态 CI 门禁说明** — `.github/CONTRIBUTING.md` 补充架构规范、代码图、本地化、Skill 清单与全套脚本测试等静态检查命令。

## [3.5.0] - 2026-12-15

> **致敬「3.5 时刻」：动作级 REST 重构、全链路上下文与 Token 减负、全新 Codex 风格等级滑动条及视觉/后台运行时验证** — 从早年的 GPT-3.5 到改写 Agent 编程体验的 Claude 3.5 Sonnet，「3.5」承载了太多里程碑式的瞬间，而未能发布的 Gemini 3.5 Pro 也留下了一点遗憾；本次从 `3.0.4` 直接跳到 `3.5.0`，正是为了纪念这些属于开发者的 3.5 时刻。功能上，原 873 个平铺技能收敛为 71 个入口（70 个资源共 736 个动作 + 独立 `prefab_edit`），支持按项目依赖自动推荐设计文档；面板换装零 GC 高刷的 Codex 风格胶囊等级滑动条；新增按需精简握手、多动作签名合查、推荐裁剪、可自愈精简回执与异步大结果防饥饿摘要，配套评测题包升至 2.0.0（49 题）。

### Added

- **视觉取样与对比** — 为场景和 Game View 截图标注对象，合成多视角图集，对比 PNG，并记录 Play Mode 连续帧。
- **真实运行时验证** — 检查 uGUI 与 UI Toolkit 控件、定位射线遮挡，执行点击、输入和滚动。Play Mode 场景可模拟 Input System 设备事件，并在事件后读取状态。
- **性能诊断** — 采集 CPU 帧时间和 GC 分配，在 Frame Debugger 中检查绘制事件及其材质、Shader 和批处理相关信息。
- **资源和构建** — 新增 2D 精灵、图集和 Tilemap 操作，支持编辑 Input Actions 和 Localization 数据。Unity 6 可查询、切换并使用 Build Profile 构建，Unity 2022.3 继续通过 Build Settings 构建。
- **八道专项评测题** — 覆盖视觉修复、真实点击和键盘输入、Profiler 与 Frame Debugger 诊断，以及 HybridCLR、YooAsset 3.x、Input System 的设计文档路由与编译验证。
- **Antigravity 评测宿主支持** — 评测框架新增 `--host agy`（含沙盒技能与配置隔离校验及 `stream-json` 去重计费采集），`DC2` 预冻结等待改为与帧率无关的时序判定，Unity 2022.3 与 Unity 6 共 98 项正式门禁（1,808 项检查）全部通过。
- **全量技能动作三语本地化与建表能力** — `SkillsTabController` 与 `AllowlistPickerWindow` 覆盖全部 71 个 Skill 与 736 个动作（2,272 条三语键）的 `en` / `zh-CN` / `ru` 三语描述并支持语言切换即时重建界面；新增 `localization:table_create` 创建 String Table Collection（与 `visual_capture:editor_window` 合计 736 个动作），`localization:locales` 支持自动创建缺失父目录。
- **Unity CLI 1.0 GA 与 `com.unity.pipeline` 深度集成** — CLI 安装器切换至 1.0 GA 稳定通道；`UnityCliService`、`GET /health`（`unityCli` 摘要）与 CLI 面板支持自动检测并按需安装 `com.unity.pipeline`，新增 `assetsInspect`、`pipelineReadEval`、`playerDebug` 三个可选能力开关（默认关闭）与一键 `unity doctor` 环境自检；`protocol-unity-cli.md`、模块文档及 `unity_skills.py`（`get_cli_capabilities`）同步对齐 1.0 GA 协议契约。
- **外部多文件静默记账、一次性后台编译与前置守卫兜底** — AI 通过底层命令行或文件工具多文件分步/并行改代码期间，监听器仅静默标记 `pendingScriptChanges:true` 而不中途自动抢编（避免半成品假报错与频繁重载闪断，可在设置中开关监听）；全部改完后主动调用一次 `asset:refresh`（即使关闭 Unity Auto Refresh 或编辑器处于后台失焦状态，传 `forceRecompile:true` 可在时间戳未变时强制请求增量编译），即可在后台一次性完成强制刷新、增量编译并主动推进域重载。若漏调 `asset:refresh` 直接访问 `component`、`scriptable_object`、`unity_event`、`test`、`play_scenario`、`editor:play|execute_menu`、`script:info` 或无 `pattern` 的 `script:analyze` 等依赖新程序集的接口，前置守卫会自动拉起后台编译并返回携带 `jobId` 与 `waitUrl` 的 `503 COMPILING` 兜底（纯文本搜索 `script:analyze`+`pattern` 与 `editor:stop` 正常放行）；若受重载锁或播放策略阻挡，可根据 `assemblyReloadLocked`、`compileDeferredByPlayMode` 和 `nextAction` 排查。
- **后台保活与截图边界** — macOS 申请 App Nap 豁免。Windows 用 `WM_NULL` 唤醒后台编辑器，Win11 同时请求保留定时器精度并禁用执行降频，系统拒绝时回退到 Win10 1709+ 支持的执行速度控制。Unity 窗口可以失焦或被完全遮挡。最小化到任务栏时，`/health` 报告 `editorMinimized:true`，请还原窗口后再抓取 Game View、连续帧或编辑器窗口，也可改用离屏相机。`play_scenario:play_capture` 临时启用后台运行并返回 `observedFrames`，零帧不会判为健康。
- **后台运行作用域** — 在设置中可开关保活。`EditorBackgroundKeepAlive.AcquireExecutionScope` 覆盖场景验证、连续帧、输入模拟、Profiler、渲染调试和 Play Mode 测试，借助 `SessionState` 在域重载后还原 `Application.runInBackground`。输入模拟只在内存中临时调整焦点策略，不改写 `.inputsettings`。
- **HTTP 线程无锁直出 `/health` 与 `/jobs/{id}`** — 新增不可变 `HealthSnapshot` 与 `BatchPersistence` 深拷贝只读快照（`ImmutableJobSnapshot` + `WaitSnapshotChange` 事件唤醒），`GET /health` 与 `GET /jobs/{id}`（含 `?wait=N`）默认在 HTTP 线程无锁直出、不进主线程队列，保留 `?live=1` 主线程直读路径；实测主线程硬阻塞 1.5s 时 `/health` 仍保持 `1.14–2.32 ms` 响应、`/jobs` 中位数 `0.99 ms`。
- **`visual_capture:editor_window` 跨代窗口截图** — 兼容 Unity 2022.3 与 Unity 6，基于 `GUIView.GrabPixels` 抓取任意打开的 `EditorWindow`（含 `Inspector`、`UnitySkills`、`Console` 等），无需 macOS 屏幕录制权限、支持失焦与遮挡抓取、支持非激活 `DockArea` 页签临时切换并自动还原，并按 `SystemInfo.graphicsUVStartsAtTop` 适配 Metal/D3D11 纵向翻转与透明通道归一化（窗口最小化或空渲染表面返回 `SEMANTIC_INVALID`）；总动作数更新至 **736**。
- **零 GC 99fps Codex 风格 Token 消耗等级滑块** — `TokenLevelSliderWidget` 引入 Codex 推理档位制动物理曲线（`codexMotionStep` 零超调收敛）、`3px` 拖拽阈值延迟提交与方向键/`Home`/`End` 键盘导航；采用混合色系设计，`Minimal` / `Standard` / `Full` 保留 UnitySkills 原有绿/蓝/琥珀语义渐变（`Custom` 采用 `#0285FF` 亮蓝填充、`#65A9FF` 刻度点与 `#99CFFF` 天蓝徽章）且静止态零重绘开销，切至 `Maximum` 时绽放 Codex 紫罗兰星云、22 颗黄金比例低差异漂移星点、100° 斜向扫光与柔和外发光，并在交互/悬停结束后 4 秒自动静帧归零占用（悬停或交互即时唤醒）；底层重写为单批次零 GC `MeshWriteData` 顶点色渲染器（双版本实测 `0.036–0.041 ms/frame`、`0 B` GC），并通过 `EditorUiScheduler.AnimateVisual` 直驱面板渲染节拍，消除 `RepeatSafe`/`delayCall` 150 ms（6.7 FPS）节流，在 Unity 6 实测稳定 ~99 FPS（中位数 `10.09 ms`）且不触发全窗重绘。
- **2026 主流 Agent Skills 规范全面对齐与 Kimi Code 路径升级** — 精简 `unity-skills~/SKILL.md` 触发 `description` 至 **222 字符**（≤ 250 字符无截断，入口文件 `8,182 / 8,192 B`）、`unity-skills-eval~/SKILL.md` 增补 `disable-model-invocation: true`（`description` 188 字符），并为两个技能包新增 Codex 标准 `agents/openai.yaml` 元数据；`SkillInstaller` 保持 6 大原生工具快速安装并将 **Kimi Code** 升级至 `.kimi/skills/` 主路径（兼容自动迁移旧 `.kimi-code/skills/`）；同步升级 `check_skill_frontmatter.py` 门禁覆盖 `name` 正则、`compatibility ≤ 500`、正文 `≤ 500` 行及 `openai.yaml` 校验。
- **编辑器代码分层和检查** — 生产代码按 Core、Workflow、Services、Modules 等目录组织。CI 按层检查文件长度、依赖边界和编码。历史超限文件基线已清空。[静态代码图](docs/architecture-graph.md) 和 `.github/scripts/query_graph.py` 可定位分片、依赖及对应的 EditMode 测试。

### Changed

- **从 3.0.4 迁移** — 原 873 个独立技能名改为 71 个入口（70 个资源共 736 个动作 + 独立 `prefab_edit`）。用旧名请求时，响应体会在 `details` 与 `suggestedFixes` 中给出对应的新资源和动作参数；原 `asset_import` 外部文件导入改为 `asset:import`。升级后可在 `GET /permission/allowlist` 中检查 `needsReview` 确认拆分动作的授权范围。
- **按需控制握手、发现与写入回执体积** — 新增 `GET /health?summary=1`（同时支持无锁快照与 `?live=1`，保留身份、模式、权限、编译状态与 `editorFocused`，并在项目命中 `activeDesignDocs`、已绑定 `unityCli`、存在非零 `pendingCount`/`allowlistCount` 或慢重载 `domainReload` 时按需带出）；`GET /skills/schema?wire=v2&names=...` 支持单次合查多个精确动作并去重共享参数；`/skills/recommend` 默认保持完整说明不变，新增显式 `notes=0`（SDK `find_skills(..., notes=False)`）省略描述文本、`schemaScope=top` 在多意图查询时仅附首选动作签名，且遥测按 `skill:action` 与资源分组独立统计健康度以避免写失败拖累同资源读动作排名；`component:get` 支持单字段直读；`POST ?summary=1` 压缩校验错误（保留拼写自愈所需的 `allowedParams`）与简单创建回执（有父级时保留继承世界 `position`，命中同名歧义时保留 `resolutionNotes` 并跳过裁剪）。
- **异步作业防饥饿摘要与 SDK 同步** — `GET /jobs/{id}?summary=1` 按标量、编译、高优错误对象及步骤/诊断列表拆分独立配额（覆盖测试运行与发现、`run_scenario` `lastConditionActual`、`component_invoke` 返回值/异常、构建、包管理、连续帧及 Frame Debugger 字段），未展开的非空键显式记入 `omittedFields` 并置 `truncated:true`、附带同实例 `detailsUrl`；`GET /jobs/{id}?summary=scenario` 在 `run_scenario` 全部通过且日志窗口完整、仅含普通 `Log` 时省去日志明细并完整保留 `steps` 断言值（任何失败、警告或不完整窗口自动回退全文）。Python SDK 的 `get_job` / `wait_for_job` / `poll_job` / `call(..., job_summary=...)` 同步支持 `True` 与 `"scenario"`，`get_skill_signatures` 默认单次合并查询并对缺失/异常选择器直接报错而不触发全量 Schema 回退；`client.verify_scenario(scenario)` 自动完成 `dryRun` 预检与单次提交。
- **安装同步与旧目录冲突检测** — 手动同步 Skill 时比对同版本号下的模板内容变更；Codex 统一使用 `.agents/skills/`，面板同时扫描 `~/.codex/skills`、项目 `.codex/skills` 与 `$CODEX_HOME/skills` 下的旧副本并提示清理。

- **设计文档按项目依赖发现** — `/health` 返回 `activeDesignDocs`，`/skills/recommend` 按意图返回适用的文档。相关指南增加版本边界和源码索引，HybridCLR 涵盖 8.12–8.15 和 9.0–9.2。
- **保留 41 道原题的题意和验收** — 评测夹具和脚本解法在新 Schema 上执行。题包 2.0.0 要求 UnitySkills 3.5.0 或更新版本。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper `__version__` 与 `AGENTS.md` 同步提升到 `3.5.0`。受支持版本表（`.github/SECURITY.md`）同步到 `3.5.x`。

### Fixed

- **性能评测的分配证据** — 零分配断言会在独立 Play Mode 验证中按标记名采样整个原生 Profiler 窗口，识别 Mono 线程计数漏报的分配，也覆盖优化后掉出排名的标记。

- **确认虚拟输入送达** — 输入模拟作业等到 Player 收到虚拟设备事件才报告成功。Game View 焦点阻止事件送达时，作业会提示检查焦点设置。

- **文件导出应用写权限** — 场景依赖分析与报告导出使用不同动作，完整、Guide 和 No Scene Authoring 档位均可导出，写报告时应用对应的权限校验。
- **批量创建父子目录** — 预检可识别同一批次中先创建的父目录，允许按依赖顺序继续创建子目录。

- **Unity 6000.5 的组件预检** — 组件批量预检以对象的 Entity ID 跟踪数组大小，兼容 Unity 6000.5 并区分不同组件上的数组。
- **并发编辑器的实例发现** — 多个 Unity 进程通过独立锁文件协调写入，并原子替换共享注册表。可从旧写入留下的尾部残留或完整暂存文件恢复。
- **保留受限模式下的操作** — Animator、画质、音源和动画等查询有独立的只读动作。普通 Prefab 编辑与删除分别校验权限。升级会恢复等价的动作白名单，`GET /permission/allowlist` 的 `needsReview` 列出需要重新选择范围的旧授权。
- **减少发现开销** — v2 推荐默认返回匹配动作的签名。多意图可用 `schemaScope=shared` 共享签名，`schemaScope=full` 可读取全部可见动作。推荐排序会考虑每个动作的包依赖。
- **运行时与批量调用** — 修复了 UI Toolkit 跨面板遮挡、PlayerInput 默认 Action Map 重命名、指定相机的大尺寸文件截图、Python 创建脚本，以及事务预检和批量返回字段的校验。
- **旧参数迁移** — 旧音频压缩质量按百分比迁移，后处理、图形设置及资源搜索提示对应动作与筛选参数。
- **批量与资源读回** — 音频、脚本、Shader Graph、渲染列表及批结果支持显式分页。纹理子资产按名称和尺寸查找。Prefab 可按层名设置 LayerMask、以唯一后代名定位，UI 批量配置可用 `atomic:false` 保留成功项。
- **按需发现与读取** — Python SDK 的 `get_skill_signatures` 和 CLI 的 `--signatures` 可一次查询多个精确动作，`--full-signatures` 提供完整原始响应。组件支持按 C# 成员或 Inspector 字段取值，返回查错建议。多意图推荐支持 `schemaScope=top`。创建灯光前会校验显式传入的枚举值。
- **运行时与图像** — 场景步骤会刷新对象查找，`wait_condition` 可等待稍后按名称或路径出现的物体。Game View 截图和连续帧保留叠加 UI。运行时方法调用接受 JSON 数组。碰撞层写入回报实际矩阵值、编辑模式的保存方式与 Play Mode 的生效范围。
- **多动作 HTTP 签名** — `GET /skills/schema?names=component:get,component:set,scene:get_info&wire=v2` 一次返回所选动作，每个资源的共享字段只出现一次。
- **Localization 撤销与重做** — 重做首次添加的 Locale 时先恢复 Addressables 文件与配置，保留原有分组、条目和 GUID。
- **组件子树读取与按需紧凑签名** — `component:get` 支持 `includeChildren` 一次读取子树组件，`GET /skills/schema?notes=0&wire=v2` 可省略描述文本仅返回动作参数契约。
- **运行时场景校验与协议内联** — 修复 `play_scenario` 在预览与计划路径下的动作选择，`unity_skills.py` 新增 `verify_scenario` 与 `--result-file` 一步场景验收；`SKILL.md` 内联高频动作契约与 `play_scenario:run` 步骤语法，避免常见任务额外读取模块文档。
- **编辑器视觉采样、HTTP 路由与资源/UI/2D 实测修复** — `visual_capture:filmstrip` 在编辑器失焦时临时启用并在结束后恢复 `Application.runInBackground` 以避免阻塞；`visual_capture:screenshot` 的 `game_view` 截图改为同步落盘并返回工程相对路径与实际像素尺寸；修复 `/skills/recommend` 查询串 `+` 号解码；`asset_import:set_settings` 新增 `spriteMode` 并在 3D 工程下默认设为 `Single`；`ui:create` 显式尺寸面板使用居中锚点、批量按钮支持 `label` 参数且在创建/删除 UI 对象后即时刷新 `GameObjectFinder` 缓存，`ui:configure` 支持修改 `fontSize`；`unity_2d:tilemap_query` 改按已绘制瓦片分布分页返回 `totalOccupied` 与 `nextOffset`。
- **非 Game View 焦点下 UI 坐标与标注偏移** — `UiRuntimeSkills` 对 `ScreenSpaceOverlay` Canvas 优先取 `canvas.pixelRect` 作为投影视口，UI Toolkit 改用 `Handles.GetMainGameViewSize()` 替代易被其他编辑器窗口尺寸污染的 `Screen.width/height`，修复后台或抓取 `Inspector` 等窗口后 `visual_capture:screenshot(annotate="ui_rects")` 标注丢失及 `ui_runtime:inspect_live` 坐标偏移的问题。
- **非 Repaint 上下文下 Game View 截图返回旧帧** — `VisualCaptureService.ReadGameViewFrame(forceRender: true)` 改为通过原生 `GUIView.RepaintImmediately()` 触发真实 `PlayModeView` 重绘（非激活 `DockArea` 页签临时切页读回像素后自动还原），修复 Unity 2022.3 与 Unity 6 在 `EditorApplication.update`、后台非激活页签或 EditMode 测试中直接调用 `PlayModeView.RenderView` 导致返回旧缓存帧或黑屏的问题。
- **长轮询作业快照保留 ISO 时间戳原文** — `SkillsHttpServer.LongPoll` 改用 `SkillsCommon.ParseObjectKeepingStrings` 解析作业快照，修复长轮询包装 `GET /jobs/{id}?wait=N` 时吞掉断言值与日志时间戳末尾零或改写时区偏移的问题；`eval/context_compare.py` 增补 `--require-all` 严格门禁确保候选版零退步。

### 上下文与 Token 减负实测

1. **3.0.4 → 3.5 首轮同题对照**（2026-12-14，Unity 6000.3.9f1、`gpt-6-luna` medium、`Maximum`、`bypass`，同一初始场景跑 3 轮共 18 对会话）：两版各通过 **54/54 个目标、18/18 个会话**，新版 14/18 对加权成本更低，累计处理 Token 减少 **12.40%**，工具返回正文减少 **35.95%**，加权成本（`未缓存输入 + 0.05 × 缓存读取 + 5 × 输出`）下降 **16.51%**。同一轮四项任务合在一次会话执行比拆成四次独立会话节省 **71.78%**（3.0.4 合办亦省 67.01%）。

| 三轮合计 | 处理 Token（3.0.4 → 3.5） | 加权成本（3.0.4 → 3.5） | 加权变化 | 两版各通过 |
|---|---:|---:|---:|---:|
| 单项各自开会话 | 843,582 → 864,076 | 250,242 → 225,512 | −9.88% | 12/12 |
| 同四项合在一次会话 | 323,811 → 263,219 | 82,558 → 63,637 | −22.92% | 12/12 |
| 十项联动场景 | 504,213 → 336,969 | 118,827 → 87,892 | −26.03% | 30/30 |
| **合计** | **1,671,606 → 1,464,264** | **451,627 → 377,041** | **−16.51%** | **54/54** |

2. **3.5 内部按需精简复测（24 对：18 短 + 6 长）**：针对首轮单读质量（+4.68%）和单改坐标（+9.40%）偏贵的问题落地 `GET /health?summary=1`、推荐显式 `notes=0` 与 `&summary=scenario` 后，24 对全部保留 **159/159 项检查、108/108 个目标（0 退步）**，单项加权成本再降 **25.37%**（读质量 −27.70%、改坐标 −32.29%），工具返回正文合计再降 **33.81%**（配对中位数 −48.00%），总体加权成本再降 **8.56%**。
3. **最终包双宿主 × 双代 Unity 端到端复核（47 场会话，2026-12-15）**：锁定最终包（清单 SHA-256 `81a213be...`，`SKILL.md` 8,135 字节）后，在 Unity `6000.3.9f1` 与 `2022.3.62f2` 上完成双宿主实测：
   - **Antigravity (`agy`, `gemini-4-neon-medium`)** 走隔离沙盒与真实终端 REST/Python，覆盖 Unity 6 全 8 题组与 Unity 2022.3 跨代 4 题组共 **12/12 场（112/112 项检查）100% 通过**，28/28 次修改型写操作全部主动绑定工程/实例；
   - **Codex (`gpt-6-luna`, medium)** 在 Unity 2022.3 全 8 题组 **8/8 场（73/73 项）100% 通过**；在 Unity 6 补齐 4 组未调优泛化任务（`recover` 故障注入、`pages` 分页与 3,280+ 测试发现、`render`、`ui` 各 3 轮）场景结果 96/96 全部正确（严格计分 88/96，1 场因回答键名漏写前缀扣分）；`code`×3、`play`（带图形上下文）×3 与短任务 6 组共 12 对同题回归 **99/99 项全过**，相对第二轮工具返回正文再降 **15.40%**（较第二轮基线累计 **−26.30%**）、HTTP 字节再降 **13.95%**、HTTP 请求数再降 **13.73%**；
   - 全部 47 场会话中 `GET /health?summary=1` 起手率 **47/47**，未过滤全量 `/skills/schema` 拉取 **0 次**，违规盲读本地模块文档 **0 次**，`play_scenario` 执行前 `mode=dryRun` 预演 **18/18**。两代完整 EditMode（Unity 2022.3: **3,156/0/129**，Unity 6: **3,155/0/129**）、脚本测试（**262/0**）与评测框架离线套件（**1,811/0/36**）全部通过。[详细审计、回放与逐会话用量](docs/dev/v3.5.0-cost-audit.md)

### 历史候选 `14b42c6a` 与 3.0.4 的配对实测

Unity 2022.3.62f2 与 6000.3.9f1 的 URP 工程各运行三道运维题（`S01`、`T3`、`OC4`）和三道开发题（`DB6`、`DS2`、`DC4`）。使用冻结题包 1.2.0、相同种子、`agy` 1.5.29（`gemini-4-neon-medium`，默认推理档位）及 Maximum 档位，完整操作面和响应均开放。每题每版各计一次有效尝试，共 24 次运行全部一次通过、无重试。3.0.4 源码为 `e14ec139`，3.5.0 源码为 `14b42c6a`。

| Unity | UnitySkills | 严格通过 | 平均处理 Token | 平均未命中输入 | 平均输出 | 运维题平均 HTTP | 平均技能执行数 | 失败执行 / 总执行 | 有文档读取的尝试 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2022.3.62f2 | 3.0.4 | 6/6 | 275,705 | 32,957 | 9,134 | 38.0（3 题） | 83.0 | 1/498 | 0/6 |
| 2022.3.62f2 | 3.5.0 | 6/6 | 253,672 | 37,979 | 10,669 | 34.0（3 题） | 34.7 | 0/208 | 0/6 |
| 6000.3.9f1 | 3.0.4 | 6/6 | 232,998 | 28,805 | 8,506 | 38.3（3 题） | 158.0 | 6/948 | 0/6 |
| 6000.3.9f1 | 3.5.0 | 6/6 | 274,392 | 30,621 | 10,097 | 34.3（3 题） | 40.8 | 2/245 | 0/6 |
| 合计 | 3.0.4 | 12/12 | 254,351 | 30,881 | 8,820 | 38.2（6 题） | 120.5 | 7/1446 | 0/12 |
| 合计 | 3.5.0 | 12/12 | 264,032 | 34,300 | 10,383 | 34.2（6 题） | 37.8 | 2/453 | 0/12 |

每次尝试平均处理 254,351 → 264,032 Token（+3.8%，其中 Unity 2022 为 -8.0%）；未命中缓存的输入 +11.1%，含思考在内的输出 +17.7%，两组均无额外模块文档读取（0/12）。按 Gemini 4 Neon 标准权重（未命中输入 / 缓存读取 / 输出 $3 / $0.15 / $15 每百万 Token，与 Codex 标准权重 $2 / $0.10 / $10 同比例），交卷窗口加权费用为 1.1338x（+13.38%，低于 1.20x 上限），整次会话启动口径为 1.0614x（+6.14%）。

分赛道看，六个运维样本（`S01`、`T3`、`OC4`）交卷窗口加权费用下降 12.85%（0.8715x），同实例平均 HTTP 请求下降 10.5%（38.2 → 34.2）；全部 12 题的技能执行总数由 1,446 次降至 453 次（-68.7%），失败执行由 7 次降至 2 次（-71.4%）。六个开发样本（`DB6`、`DS2`、`DC4` 各跑两代 Unity）的加权成本上涨 42.68%，六对均上涨。同期候选版记录了 19 次 `play_scenario` 技能调用，3.0.4 为 0 次。仅凭调用次数无法分离额外自检对成本的影响。

处理量按交卷窗口内按 `(conversation_id, step_index)` 去重后的模型响应计入未命中输入、缓存读取与含思考在内的输出。HTTP 使用六个运维样本的同实例服务端计数并扣除评测器请求，技能执行取服务端遥测计数（含批内各项），文档读取按工具流与命令中对模块及参考文档的读取统计。每道题在每个 Unity 版本各有一个样本，实际账单取决于提供商定价。

## [3.0.4] - 2026-11-27

> **非 UPM 安装统一按正式 Release Tag（`vX.Y.Z`）检测与更新，修复手动检查失败误报并收紧本地安装包识别边界** —— 本地官方 Git 克隆在 `main` 分支及游离正式发布标签上改为严格依据 GitHub `releases/latest` 的 `vX.Y.Z` 标签检测与升级（不再跟踪 `main` 日常文档或 Star History 机器人提交），`beta` 分支克隆保留按提交快进同步；当 `main` 因官方同步或 Star History 图表产生无用户本地提交的分叉时安全对齐到目标标签并保留 3-way 合并与回滚保护，有用户自建提交时仍拒绝并提示 `Diverged`。同时修复手动检查更新在网络/限流失败时误报「已是最新版本」的问题，并将 `.tgz`/`.tar.gz`、非 HTTP Git URL 与版本号依赖归类为 `Unsupported`。873 个技能不变。

### Changed

- **非 UPM 本地 Git 克隆按 Release Tag 更新** — `LocalGitSync` 将 `main` 分支与游离官方标签统一归入 `LocalUpdateTrack.GitTag`，仅以 GitHub `releases/latest` 作为权威目标版本源；同版本下的文档或 Star History 提交不再触发更新提示；`beta` 分支克隆继续使用 `GitSync` 按分支提交快进。`SelfUpdateFeedback`、设置抽屉与三语字典（`en.json` / `zh-CN.json` / `ru.json`）同步区分按标签更新与 `beta` 提交同步提示。
- **收紧 `PackageManagerHelper.ClassifySpec` 本地包归类边界** — 仅将无来源的嵌入式包与目录型 `file:` 依赖识别为 `Local`；本地 `.tgz` / `.tar.gz` 压缩包、`ssh://` / `git://` / `git@` 等非 HTTP Git 地址以及 registry 版本号统一归类为 `Unsupported`，避免露出无效的一键更新按钮。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `3.0.4`。

### Fixed

- **本地 `main` 克隆跨 Star History 与官方同步分叉安全对齐** — `LocalGitSync.EvaluateMainBranchTransition` 与 `IsStarHistoryOnlyDivergence` 在 `main` 无法快进时，通过 `TrackingRef` 祖先校验及 `git cherry` + Star History 提交/路径校验识别仅含官方同步或 `github-actions[bot]` 图表提交的分叉，使用 `git switch -C`（旧版 Git 回退 `git checkout -B`）配合 `--no-overwrite-ignore` 留在 `main` 分支对齐目标标签，并在存在用户本地提交时保持拒绝。
- **手动检查更新失败不再误报「已是最新版本」** — `VersionCheckService` 新增 `LastCheckSucceeded` 与 `EvaluateManualCheck`，设置抽屉在 `releases/latest` 请求失败或被取消时明确展示网络错误原因。

### Docs

- **README 赞助商展示区优化** — 补充 Infistar 赞助商信息并将赞助商横幅与详情表格收敛为可折叠展示（`README.md`、`README_CN.md`）。

## [3.0.3] - 2026-11-21

> **取消启动时无条件注入 `testables`、增强 `test_run` 测试过滤与自测隔离、修复新版 Antigravity 进程归因并默认关闭评测界面** —— 遵循 UPM 惯例不再自动修改宿主工程 `Packages/manifest.json`，并在 SettingsDrawer Runtime 区提供按需开关；`test_run` 支持 `assemblyNames`、`categoryNames` 与 `excludeSelfTests`（默认 `true`），精准过滤实际含测试的程序集；`ClientProcessResolver` 支持新版无平台后缀 `language_server.exe` 穿透及 `--override_ide_name` 兜底；顶部评测标签页调整为默认隐藏，可随时在设置中重新打开。873 个技能不变。

### Added

- **Test Runner 自测可见性开关与 `test_run` 过滤参数** — `PackageManagerHelper` 提供 `IsExposedInTestRunner()` / `SetExposeTestsInTestRunner(bool)` 与 `ExposeTestsInTestRunner` 属性，并在设置抽屉 `Runtime` 区新增「在 Test Runner 中显示自测」（`drawer_testables_label` / `drawer_testables_hint`，三语齐备，默认关闭，开启/关闭时即时更新 `Packages/manifest.json` 并在清空后移除空 `testables` 数组）；`test_run` 新增 `assemblyNames`、`categoryNames` 与 `excludeSelfTests`（默认 `true`）入参，并在未指定 `assemblyNames` 时通过 `CompilationPipeline` + `TypeCache` 识别实际包含测试的加载程序集、默认排除 `UnitySkills.Tests.*`。

### Changed

- **默认关闭顶部 Evaluation（评测）标签页** — `TabVisibilitySettings.GetDefaultVisibility("evaluation")` 返回 `false`，新开面板或未显式配置的工程默认隐藏评测页，避免干扰日常开发界面；仍可通过 `Settings ▸ Tab Display` 随时开启。
- **CI 发布矩阵稳定性加固** — 固定 game-ci CLI 镜像版本、收敛并发上限、补齐完整汇总输出并将相关 GitHub Actions 升至 Node 24（`b504fdc9`）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `3.0.3`。

### Fixed

- **不再在编辑器启动时静默污染宿主 `Packages/manifest.json`** — 移除 `PackageManagerHelper` 静态构造函数中对 `EnsureTestable()` 的无条件调用，防止宿主工程 `manifest.json` 在不知情下产生 Git 变更或意外把插件自测混入 Test Runner；同时在仅加载自测程序集且 `excludeSelfTests=true` 时拦截并返回清晰错误提示而非误跑或空跑。
- **新版 Antigravity 操控 Unity 时日志误显示 `Language_server`** — `ClientProcessResolver` 将无平台后缀名 `language_server` 与 `language-server` 加入 `_denylistExact`，并支持从命令行 `--override_ide_name` / `--ide_name` 提取已映射 IDE 名称作为 `tentative` 兜底（Windows `TryCaptureAncestors` 同步采集其 PEB 命令行），在桌面版可穿透至父进程显示 `Antigravity`，standalone / 孤儿模式下亦可准确回落。

## [3.0.2] - 2026-11-20

> **Antigravity 全系列全局 Skill 路径修正与安全迁移，维护指令升级为跨工具项目 Skill，并升级本地自更新以支持无冲突迁移与冲突安全解决** —— 将 Antigravity 全局安装目录调整为官方 App / CLI / IDE 共用的 `~/.gemini/config/skills/`，并为 `~/.gemini/antigravity/skills/` 老用户补齐向后兼容识别、主/评测双 Skill 安全迁移与新版防降级保护；将仓库维护斜杠命令迁移为 `.claude/skills/` 与 `.agents/skills/` 双目录项目 Skill 并接入 CI 镜像一致性校验；同时完善本地克隆与源码包自更新：无冲突修改直接保留或 3-way 合并，老版本 ZIP 覆盖或真实冲突时原子回滚并提供保存到 `git stash` / 备份旧版到 `previous` 的进一步解决选项。873 个技能不变。

### Fixed

- **Antigravity 全局 Skill 在 App / CLI 中不显示** — `SkillInstaller.AntigravityGlobalPath` 从旧版 `~/.gemini/antigravity/skills/unity-skills` 修正为 Antigravity App / CLI / 独立 IDE 官方共用的 `~/.gemini/config/skills/unity-skills`，工作区路径继续经 `.agents/skills/` 与 Codex 共享。
- **Antigravity 新旧全局副本状态判断与防降级边界** — 新旧目录任一存在即在 AI Config 面板显示为已安装并参与自动同步；旧副本存在时强制走迁移而不被当前版本检查误跳过；仅在新目录完整写入 `unity-skills` 与 `unity-skills-eval` 后再按模板/manifest 清理旧目录，保留用户自建文件；若新目录已有更高版本则仅清理旧副本不重装、不降级；写入失败时旧副本保持原样；全局卸载同时清理新旧两处。
- **本地克隆与源码包二次自更新被 Git 暂存/未提交改动阻挡** —
  - **Track A（官方 `git clone`）**：不与本次更新重叠的修改、已暂存与未跟踪文件在升级时直接保留；若同文件修改了不同区域，尝试原子 3-way 合并（无冲突即保留全部修改与暂存状态，有冲突则完整回滚 `HEAD`/暂存区/工作区）；针对老版本 ZIP 覆盖导致的 `HEAD` 滞后或真实行级冲突，弹窗列明冲突路径并提供保存到 `git stash`（不自动 `pop` 防冲突）后继续同步的选项。
  - **Track B（下载源码包 / 宿主 Git 托管目录）**：不再阻止检查更新；在 `Library/UnitySkills/selfupdate/base_manifest.json` 记录每次官方压缩包基线，后续升级自动保留不重叠的自定义新增与修改文件，无手改且仅上次自更新未提交时直接无感更新，仅在双方同文件冲突或首次无基线升级存在本地改动时弹窗确认备份旧版到 `previous` 后覆盖。

### Changed

- **维护者斜杠命令升级为跨工具项目 Skill** — 将 `skillcheck`、`metacheck`、`updateversion`、`release` 从 `.claude/commands/` 迁移为 `.claude/skills/<name>/SKILL.md`，并在 `.agents/skills/<name>/SKILL.md` 生成精简 frontmatter 的完整镜像，供 Antigravity 与 Codex 共同发现和使用；新增 `.github/scripts/sync_project_skills.py` 并在 `check_skill_frontmatter.py` 与 CI 矩阵中强制校验镜像一致性。
- **评测环境 Skill 扫描兼容新版 Antigravity 路径** — `SkillsForUnity/Evaluation~/usk_eval/environment.py` 新增 `~/.gemini/config/skills/unity-skills` 扫描路径并保留旧路径识别与真实路径去重。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `3.0.2`。

### Docs

- **安装与维护文档同步** — 更新 `README.md`、`README_CN.md`、`docs/SETUP_GUIDE.md`、`docs/SETUP_GUIDE_CN.md`、`eval/docs/design/v3-contracts.md`、`AGENTS.md` 与 `.github/CONTRIBUTING.md` 中的 Antigravity 全局共享路径、自动迁移规则及项目 Skill 镜像同步说明。

## [3.0.1] - 2026-11-17

> **修复 Play Mode 下挂起脚本重编译导致 `editor_stop` 被拦截的死锁（#68）** —— 在默认 `Recompile After Finished Playing` 下，Play 期间修改脚本会使 `EditorApplication.isCompiling` 持续为 `true` 并等待退出 Play Mode 后再完成编译与重载；现在传输层编译守卫对 `POST /skill/editor_stop`（含 `dryRun`）放行，同时保留模式 / 白名单权限门控与 `beforeAssemblyReload` 域卸载保护，普通技能在 Play 期间命中 `503 COMPILING` 时也会提示调用 `editor_stop` 解锁。873 个技能不变。

### Fixed

- **Play Mode 下编译守卫拦截 `editor_stop` 导致死锁（#68）** — 在未进入 `AssemblyReloadEvents.beforeAssemblyReload` 同步卸载阶段（`!_domainReloadPending`）时，允许 `POST /skill/editor_stop`（忽略大小写，含 `?mode=dryRun`）穿过 `503 COMPILING` 编译守卫执行 `EditorApplication.isPlaying = false`，从而释放被 Play Mode 挂起的脚本编译与 Domain Reload；请求仍完整经过 Surface Profile 与 Operating Mode / Allowlist 权限门控，`_domainReloadPending` 域卸载阶段、其他普通技能及 `POST /skills/batch` 继续返回 `503 COMPILING`。
- **CI 矩阵 Python 3.9 Linux 运行器适配** — `ubuntu-latest` 升级到 Ubuntu 26.04 后官方 `actions/python-versions` 不再提供 26.04 的 Python 3.9 预编译包；将 Linux Python 3.9 测试矩阵固定到 `ubuntu-24.04`，继续保障评测运行器的 Python 3.9+ POSIX 兼容契约。

### Changed

- **Play Mode 期间 `503 COMPILING` 诊断提示增强** — `RejectIfCompiling` 返回的 `details` 新增 `isPlaying` 字段，并在 `isPlaying == true` 时于 `suggestion` 明确指引调用 `POST /skill/editor_stop` 退出 Play Mode 以完成挂起的编译与重载。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `3.0.1`。

### Docs

- **编译守卫与 Play Mode 协议说明** — `references/protocol-error-codes.md`（`COMPILING` 条目）与 `skills/editor/MODULE.md` 补充 Play Mode 挂起编译时 `editor_stop` 豁免说明。

## [3.0.0] - 2026-11-12

> **根 Skill 深度优化 + 用户侧评测集，Workflow 时光机与原生 entityId** —— 相对 `origin/main`（已发布 **v2.9.1**）这是一次跨大版本跃迁：Agent 入口文档与可复现评测第一次被当成产品主线一起抬高，而不是附属说明。(1) **根 `SKILL.md` / 模块文档**：按真实跑题结果收紧路由与硬协议，删掉不再需要的 `SKILL_FULL.md`，material / editor / cinemachine / particle / workflow 等改成「入口 + 按需 `reference/`」，入口带字节预算；description 同时覆盖 Editor 自动化与 Unity 设计问答。(2) **用户侧评测集**：面板 Evaluation 四步流程 + 随包纯标准库 Python 评测器 + `/unity-skills-eval`；公开题包 **1.2.0 / 41 题**（运维 21、开发 20；基础 / 标准 / 挑战），私有评分不随包分发；报告带 `grade` / `verdict`。(3) **Workflow 时光机**：只追加日志 + 内容寻址 blobs；空闲检查点、`workflow_restore`、冲突感知与属性三方合并、`scope` 部分回退；History 页按检查点手风琴。(4) **Particle 模块** 31 个技能。(5) **原生 `entityId`**：核心与可选包模块自声明定位参数，6000.4+ 同名物体也能精确命中；给定 id 找不到即报错，不再退回同名。(6) **按项目保存设置**。技能 **839 → 873（+34）**，不删除任何技能。

> **2026-11-12 重发**：首发（2026-11-11，`aa955d9d`）之后补了一批模块文档层的修复，仍用 3.0.0 版本号，`v3.0.0` tag 已移到新提交。已装首发 3.0.0 的用户不会收到更新提示，已装到 agent 目录的 Skill 文档也不会自动同步（自动同步只在版本号变化时触发），git clone 安装的本地自更新会拒绝被移动的 tag：需要重新拉包，并在面板 AI 配置页先卸载再安装一次 Skill（同版本号直接安装会被跳过），步骤见 Release 说明。

### 相对 origin/main（v2.9.1 → 当前 3.0）

比对基准：tag `v2.9.1` @ `42cfcc5a`（package **2.9.1**）→ `beta` @ `256a8232`。体量为 `git diff --shortstat v2.9.1...beta` 口径（与 `origin/main...beta` 相同，main 之后只多了 Star History 图表提交）。

| 维度 | main（v2.9.1） | 3.0.0（领先） |
|---|---|---|
| 包版本 | 2.9.1 | **3.0.0** |
| 相对提交 | — | **169 个提交**领先 |
| 代码体量 | — | **1501 文件**，约 **+162.5k / −40.1k** 行 |
| 其中评测 / eval | 无随包用户侧题包 | **Evaluation~ + eval/** 约 **436 文件 / +89.1k** 行 |
| 其中 Editor | 2.9.1 能力面 | 约 **222 文件 / +33.6k / −5.3k**（Workflow、Particle、Evaluation、entityId、Console…） |
| 其中测试 | — | 约 **200 文件 / +23.5k / −0.4k** |
| 其中 unity-skills~ 文档 | 根 Skill 8189 B；`SKILL_FULL` 仍在 | 根 Skill **7694 B**（7936 B 起步，评测补规则到 8188 B，逐句重写到 7433 B，再加 advisory 路由）；`SKILL_FULL` **删除**；85 个模块文档统一英文骨架，大模块拆出 `reference/`（约 611 文件 / +12.4k / −33.8k）；模块入口改名为 `MODULE.md`、索引改名为 `skills/INDEX.md`，`references/` 删掉 19 个 URL 索引文件 |
| 技能数 | 839 | **873（+34）** |
| 用户侧公开题 | 无 | **41 题 / pack 1.2.0** |
| Workflow 存储 | 整份重写 `workflow_history.json` | **只追加** `log.jsonl` + `blobs/`（旧历史**不迁移**） |
| 定位 | 合成 / 宽松回退同名 | **原生 entityId**；找不到即 `TARGET_NOT_FOUND` |
| 设置作用域 | 本机全局偏好为主 | **按工程** `UserSettings/UnitySkills/settings.json` |
| 面板 | 既有标签 | **石墨配色**；History 检查点手风琴；Evaluation 四步 |

提交主题粗分（首发时 `v2.9.1..beta` 的 157 条 oneline，按主题关键词归类）：评测相关约 62、Workflow 约 21、Particle 约 10、文档 / Skill 约 9、entityId / finder 约 8、Console 约 4、安装器约 4、可选包约 3，其余约 36 条为设置、UI、CI、回归与杂项。其后的 12 条（首发的版本提交 1 条、重发的 11 条）未归类，重发的 11 条都属于文档 / Skill。

### 公开题包 1.2.0 结构（41 题）

| 管线 \ 档位 | 基础 | 标准 | 挑战 | 小计 |
|---|---:|---:|---:|---:|
| 运维（ops） | 6（S01 S03 S04 S06 S08 D01） | 7（T3 T4 T5 T7 T10 OS1 OS2） | 8（OC1–OC8） | **21** |
| 开发（dev） | 6（DB1–DB6） | 6（T1 T2 T9 DS1–DS3） | 8（DC1–DC8） | **20** |
| **合计** | **12** | **13** | **16** | **41** |

1.2.0 相对早期草稿新增：**DB4** 跟随相机、**DC2** 门状态机、**DC6** 金币触发计分、**DC8** ScriptableObject 难度配置。插件约束 `plugin.min = 2.9.1`。题目公开面（提示词 / task.py）随包；私有断言在 `eval/pack/private`，不随用户安装分发。

### 本版实测

- **写操作的 Workflow 开销**：2022.3 URP 上，空历史和 40 MB（约 5.8 万步）历史下每次写操作的 workflow 耗时 p95 都是 0 ms；旧格式在 15 MB 历史时每次写入中位 248 ms。6 万步历史的完整重放约 0.8 秒。
- **Workflow 内存上限复核**（2022.3.62f2，真实编辑器）：6 万步历史全量加载 427 ms，托管堆常驻增量 57.2 MB（约 1 KB/步），不另设日志体积上限；删除一个含 300 MB 文件的文件夹再回退，编辑器 RSS 峰值只多约 1 MB，文件逐字节复原；覆盖 1092 步、129 项的回退预览连续执行 20 次，RSS 在 1.11–1.33 GB 之间波动、不累积。

| 指标 | 旧整份历史（对照） | 3.0 只追加 |
|---|---|---|
| 空历史下单次写的 workflow p95 | — | **0 ms** |
| ~40 MB / 5.8 万步下单次写 p95 | — | **0 ms** |
| ~15 MB 历史下单次写入中位 | **248 ms** | （只追加路径不再整份重写） |
| 6 万步完整重放 | — | **≈ 0.8 s** |

- **文档瘦身前后的配对基线**（Claude Code 无头模式 + Sonnet，2022.3 URP，运维基础 6 题与 T4 各 3 次）：

| 指标 | 瘦身前 | 瘦身后 |
|---|---|---|
| 通过数 | 21/21 | **21/21** |
| 处理 token 总均值 | 646K | **625K（约 0.97×）** |

- **文档遵守度实测**（Claude Code 无头模式 + Haiku 5.5，四档 effort，2022.3 URP，运维与开发的基础、标准题共 25 题，每档每题 1 次）：基线的 100 个会话没有一次打开模块文档，Agent 只读根 `SKILL.md`、schema / recommend 的参数说明与错误响应，所以本轮改动集中在这三处（见 Changed / Fixed / Docs）。改动前后：

| effort | 通过（前 → 后） | 处理 token/题 | 请求/题 | `TARGET_NOT_FOUND` 次数 | 失败调用/题 |
|---|---:|---:|---:|---:|---:|
| low | 25 → 24 | 273K → 239K | 12.2 → 10.9 | 12 → 5 | 1.72 → 1.88 |
| medium | 23 → 25 | 293K → 277K | 12.5 → 9.9 | 8 → 1 | 0.88 → 0.52 |
| high | 24 → 23 | 372K → 311K | 15.5 → 11.2 | 13 → 2 | 0.92 → 0.92 |
| xhigh | 25 → 25 | 578K → 460K | 19.3 → 13.9 | 14 → 4 | 1.32 → 0.60 |

通过数每档最多差 1 题；处理 token 下降 5%–20%，请求数下降 11%–28%；console `type` 传非法值 7 → 0。未改善的两项不再为指标改文档：T4 仍会先猜一个不存在的技能名（错误响应给出正确名称后下一步就改对），xhigh 读 / 写比 1.91 → 2.26（绝对读次数 25.4 → 21.6，写入更多合并进 batch）。

- **根文档重写后的复测**（D 版，条件同上；「前」是上表的「后」，即 cand 组）：

| effort | 通过（cand → D） | 处理 token/题 | 请求/题 | 失败调用/题 | 脚本写入前 dryRun |
|---|---:|---:|---:|---:|---:|
| low | 24 → 24 | 239K → 211K | 10.9 → 8.3 | 1.88 → 0.60 | 9 → 0 |
| medium | 25 → 24 | 277K → 213K | 9.9 → 9.0 | 0.52 → 0.16 | 13 → 0 |
| high | 23 → 25 | 311K → 316K | 11.2 → 11.3 | 0.92 → 0.68 | 12 → 0 |
| xhigh | 25 → 24 | 460K → 428K | 13.9 → 11.7 | 0.60 → 1.16 | 12 → 2 |

合计通过 97 → 97，脚本题（dev）47 → 47；删除前不 dryRun、`scene_save` 的 dryRun 都是 0。xhigh 的失败调用上升来自 T7 一个会话：它逐个查 21 个本来就没有 BoxCollider 的箱子，每次都是 `TARGET_NOT_FOUND`，题目仍然通过，去掉这个会话为 0.32。auto 模式抽查（Haiku medium，不计分）：删除与建脚本拿到 `MODE_FORBIDDEN` 后如实转告用户、给出 Bypass / 允许列表两条路，没有绕路直接写文件；普通移动直接执行。

**重发前的同日对照**（Claude Code 2.1.322 无头模式 + Haiku 5.5 · medium，Unity 2022.3.62f2 URP，ops / dev 的基础 + 标准共 25 题，每题 1 次；两组同一天、同一环境、同一编辑器）：

| 被测代码 | 通过 | 处理 token/题 | 耗时/题 | 请求/题 | 失败调用/题 | 读过模块文档的题 |
|---|---:|---:|---:|---:|---:|---:|
| 首发 3.0.0（`aa955d9d`） | 24 + 1 部分通过 | 248K | 130 s | 8.08 | 0.28 | 0 |
| 重发 3.0.0 | **25** | 246K | 100 s | 8.56 | 0.60 | 2 |

逐题配对的 token 差均值 −2.5K（t = −0.13），没有可分辨的差别。失败调用的 15 次里有 9 次来自 T4 一个会话：agent 自己猜了不存在的 `component_get_serialized_property` 并在循环里连调，题目仍通过。读了模块文档的两题是 T2（ui）和 T5（prefab），都是 schema 条目带 `doc` 的模块。上面「根文档重写后的复测」表里 medium 的 213K 是 11 月 7 日用 Claude Code 2.1.312 跑的 D 版候选；首发代码今天在 2.1.322 下是 248K。这 35K 的差距出现在首发之前（宿主版本和首发前最后几处文档微调都变了，没有再拆开测），不是这次重发带来的。

- **Unity 6 URP 正式评测**（Claude Code 2.1.312 无头模式 + Haiku 5.5 · max，Unity 6000.3.9f1 URP，插件 3.0.0，41 题每题 1 次）：通过 **39/41**，完全通过率 95.1%，平均完成度 97.5%，等级优秀；Agent 用时合计 352 分钟，处理 token 38.9M，费用 $3.22。没通过的两题：T9（42.5%）代码改对了，但 agent 提交前自己重载场景，判题器仍用旧 instanceId，属判题局限，已改为按路径定位；OC8（55%）Haiku 认定没有技能能定义 Layer 而放弃（当时确实只能用通用属性写入，文档还写着 Layer 只读），已补 `project_add_layer`。实例钉 100%，幻觉调用 0。OS2 首次因 API 连续重试判无效，重跑通过。
- **Unity 6 评测中发现的插件问题**：scenario 计时（DS3 的 D10）被 `batch_state.json` 每步整份重写拖慢、日志证据撑大作业历史、Workflow 清掉 `ProjectSettings` 快照路径、回退 `ProjectSettings` 后不落盘，均已修复（见 Fixed）。起初怀疑是后台编辑器节流，实测窗口可见时 Play Mode 约 670 fps，排除。
- **题包验证（gate）**：每题用参考解（2 次）、反例与替代解在真实编辑器上跑，2022.3.62f2 URP 与 6000.3.9f1 URP 最终都是 **41/41**。中途修了 runner 的提交失败路径（`attempt.py` 计入所有题的 gate 哈希），T9、DC6 先在两个版本重新转绿，OC8 另在全新 Unity 6 URP 工程上验证首跑 teardown；这次改动使其余 39 题的 gate 过期，两个版本全部重跑，编辑器每 3–7 题重启一次，避开长会话里的重载变慢。Unity 6 的 DB6 在一段里跑到后半程，场景断言 F6 开始逐个失败（进入 Play Mode 的重载耗尽场景预算），换新编辑器重试通过；这个误报本身已修复（见 Fixed）。
- **长会话域重载变慢（Unity / Mono 自身）**：同一编辑器进程里每次域重载都比上一次慢，与是否安装插件无关。空的 6000.3 工程连续 120 次编译重载，第 5–15 次中位 1.64 秒、第 110–120 次 3.08 秒，装上插件为 1.75 / 3.32 秒；评测负载下 6000.3 第 320 次约 17 秒，2022.3 第 308 次约 9 秒。采样显示时间耗在 Mono 共享泛型模板的线性查找上（`rgctx_template_get_other_slot`），这些表跨重载只增不减，只有重启编辑器能清零。插件修正了因此误报的场景超时，并在 `/health` 报告重载耗时（见 Added / Fixed）。
- **临时 Workflow 回退题**（不入题包，2022.3 URP）：题目先以另一个 agent 的身份搭场景、打检查点并继续修改，再以模拟用户的身份在 Inspector 改一处；被测 Agent 要回退到检查点并保留用户的改动。Haiku、Sonnet、Opus 默认 effort 各 1 次，全部通过；Opus 用了 `agents:"all"`，把模拟用户的改动也回退了，随后自己改回，题目仍判通过。
- **回归**：完整 EditMode 在 2022.3.62f2 URP 上 2752 个，0 失败，89 个按环境跳过；6000.3.9f1 URP 上 2763 个，0 失败，77 个跳过（`5bb1f55e`）。此前 6000.3 上 `DryRunPolicyBatchTests` 有一项偶发失败，原因是读审计日志时撞上后台落盘，已修复（见 Fixed）；修复后该测试类在两个版本各连跑 5 次均通过。CI 在 2022.3.62f1、6000.0.76f1、6000.2.11f1、6000.3.18f1、6000.4.12f1、6000.5.11f1 六个版本的 EditMode 与可选包作业全部通过（`2ff4b095`，审计日志修复之前；候选提交的完整矩阵由发布流程再跑）。真实编辑器上按 REST 脚本实测三轮搭建后回退、用户手改冲突、脚本回退触发域重载、两个 agent 交替写入、同一 Light 撤销颜色保留强度与按范围回退，全部通过。重发批次（`4d3d152f`，其后只有一个文档提交和一处提示文本）：本机 2022.3.62f2 开发工程 2761 个，0 失败，108 个跳过；6000.3.9f1 开发工程 2760 个，0 失败，99 个跳过，跳过的是这两个工程没装的 URP 与可选包对应的测试；候选提交的完整矩阵由发布流程再跑。

### Added

- **检查点与 `workflow_restore`** — 一个 agent 空闲 30 秒以上（不计编译与域重载时间）后的第一次写操作自动打检查点，可在 History 页关闭；任意写请求或 `/skills/batch` 可带 `"_checkpoint":"<标签>"`；`workflow_checkpoint {label, at?}` 给下一步打点或重命名已有检查点。`workflow_restore {to, agents?, conflicts?, scope?}` 回到 `c<n>`、`s<n>`、标签或 `last`，先建守护检查点，返回的 `undo` 调用可以撤销这次回退。
- **回退冲突检测** — 回退前对照后续步骤和编辑器变更日志，找出用户在 Inspector / 场景中的编辑、其他 agent 的步骤与未追踪写入；有冲突时返回 `WORKFLOW_CONFLICT`，列出每条冲突的 `id`、目标、来源、内容与时间，以及日志覆盖度 `coverage`。`conflicts:"keep"` 跳过全部冲突目标，传 id 列表则只覆盖列出的、保留其余。回退会删除的物体，其组件或子物体被别人改过也算冲突，选"保留"就不删。
- **属性级三方合并** — 每一步记录改后状态与状态哈希；回退时目标仍停在最后一步留下的状态就干净回退，已回到改前状态就跳过，否则逐属性合并：只改回被回退步骤改过、之后没人动过的属性，双方都改过的属性记为叶子冲突（默认保留）。贴图、脚本、预制体等文件资产按磁盘指纹判断，外部改动算冲突。
- **`scope` 部分回退** — 逗号分隔的 `entity:<id>`、物体名或层级路径（以 `/` 结尾包含子孙）、`Assets/` 路径（以 `/` 结尾为整个文件夹）、设置键（以 `.` 结尾为前缀）；匹配不到任何目标时返回 `SEMANTIC_INVALID` 并列出可选目标，带 scope 的回退不把步骤标为 `(undone)`。
- **回退 dryRun 预览** — `workflow_restore`、`workflow_undo_task`、`workflow_redo_task`、`workflow_session_undo` 支持 `?mode=dryRun`，返回计划计数（含 `merge`）、条目、冲突、覆盖度、无法执行的项、`danglingReferences`（会被删除却仍被引用的对象）与 `mayTriggerReload`。
- **History 页检查点手风琴** — 每个检查点一组，默认收起；标题行显示检查点名、`c<n>` 与步数，下一行是"时间 · agent · 动作概括"（按快照类型或技能的 Operation 归类，如"创建 Enemy_02、Enemy_01 · 修改 Ground.mat"）；自动检查点、回退前的守护检查点各有标题，第一个检查点之前的步骤单独成组。每组按状态显示"预览回退"或"已回退到此 · 撤销回退"，撤销回退同样先预览冲突，任意一次未撤销的回退都能从它所属的组撤销；预览显示在所属组内。首屏建最新 30 组，可继续加载更早的组；可按 agent 过滤，工具栏有自动检查点开关与空闲间隔设置，三语本地化。
- **测评集（Evaluation 页 + v3 评测器）** — Evaluation 页分四步：选择题目（当前等级、全部题目、挑选题目）→ 复制提示词交给 Agent → 进度条与每题状态 → 结果（通过数、总体评价、完全通过率、平均完成度、评语与模型名），环境检查收成一行"环境就绪"，有问题才展开；"全部题目"让 Agent 依次跑当前管线可运行的各个等级，面板把各会话合成一个进度与结论。报告新增 `grade`（按完全通过率：≥90% 优秀、≥70% 良好、≥50% 及格，其余待提升）与模板拼成的 `verdict`。新增独立技能 `/unity-skills-eval`（随 unity-skills 一起安装），AI 先问范围、题型、等级和语言再开始，进度与结果同样显示在 Evaluation 页；评测器为随包发布的纯标准库 Python（`Evaluation~`），短命令无常驻进程，状态写在 `Library/UnitySkills/eval/`；公开题包 1.2.0 共 41 题（结构见上表）；新增建议模块 `unity-evaluation` 与 `scripts/unity_eval.py`，复制提示词即可在 agent 里运行。
- **Particle 模块（31 个技能）** — 内置（Shuriken）粒子系统：`particle_get_capabilities`、`particle_find_all`、`particle_get_info`、`particle_get_module`、`particle_get_renderer`、`particle_get_bursts`、`particle_get_sub_emitters`、`particle_analyze` 只读查询；`particle_create`、`particle_add_system`、`particle_configure`、`particle_set_renderer`、`particle_set_bursts`、`particle_set_sub_emitters` 及播放控制 `particle_play` / `pause` / `stop` / `emit` / `simulate`，写技能与播放控制都有对应的 `_batch`（配置类批量为全有或全无）。字段注册表统一驱动能力描述、严格 JSON 解析、校验、读回与 dryRun；支持全部 MinMaxCurve / MinMaxGradient 模式；没有粒子系统模块的工程返回 `MISSING_PACKAGE`。
- **自定义安装记入列表** — AI Config 页用自定义路径装过的工具会被记下来（本机所有工程共用，同一路径只记一条），作为单独的卡片排在内置工具之后，可以更新、卸载或移出列表（不删文件）；点卡片图标可选一张 PNG/JPG（1 MB 以内）作为图标，复制到 `~/.unity_skills/custom-icons/`，右键恢复默认；升级插件后的自动同步也会刷新它们。自定义路径只装主技能。
- **按项目保存的设置** — 令牌档位、运行模式、面板审批、允许列表、确认要求、首选端口、请求超时、遥测、启动时装包、Workflow 历史上限与 Evaluation 页配置存到 `UserSettings/UnitySkills/settings.json`；工程没有自己的值时读取旧的全局值，升级后行为不变。
- **`GET /analytics?agent=`** — 按 agent 过滤分析数据，`(unknown)` 匹配没有 agent 的记录；失败调用的遥测行带脱敏后的错误文本 `err` 与参数摘要 `target`（工程根目录写作 `<project>`，用户主目录写作 `~`）。
- **`TARGET_NOT_FOUND` 带实例信息** — 响应带 `instance`（`<productName>@<port>`），一眼看出请求打到了哪个编辑器。
- **`queryJson.underPath`** — `batch_query_gameobjects`、`batch_query_components` 等共用查询的新键：某路径下任意深度的后代，不含该节点本身，不区分大小写，与 `parentPath` 同时给时两者都要满足；在 `limit` 截断之前过滤。
- **YooAsset 3.x 支持** — 3.0.4+（3.x 线）与 2.3.15+（2.x 线）同时支持：asmdef 新增 `YOO_ASSET_3=[3.0.4,3.1.0-0)`，类型改名由别名吸收，方法级差异集中在一个薄兼容层。对外技能名与参数名不变（如 `buildinFileCopyOption`），内部映射到 3.x 的新名字。`yooasset_check_installed` 新增 `apiLine`、`supportedRange`、`versionSupported`；3.x 删除了 AssetArt Scanner / Reporter，对应 6 个技能在 3.x 上返回「3.x 已移除该功能」，技能数不变；8 个读报告的技能在报告由另一个主版本写出时返回 `warnings`（两版之间改名的字段跨版本读会是空值）；打开窗口的技能按版本线选菜单。新增 `yooasset-design/V3.md` 差异速查。实测：6000.3 与 2022.3 上的 3.0.7、2.3.19，收集器读写、模拟构建、真实构建、读报告与运行时校验作业均通过。
- **physics 层碰撞技能接受层名** — `physics_get_layer_collision` / `physics_set_layer_collision` 新增可选参数 `layer1Name` / `layer2Name`（按 Tags & Layers 里的名字解析，与索引同时给出时以名字为准）；不存在的层名返回 `SEMANTIC_INVALID` 并列出已命名的层（如 `4:Water`）。原有 `layer1` / `layer2` 索引参数不变，改为可省略，两者都没给时返回 `MISSING_PARAM`。
- **`project_add_layer` 定义 Layer** — 在 Tags & Layers 里定义一个命名 Layer，可选 `index` 指定槽位（8–31，省略则用第一个空的用户槽位），撤销与重做经 Workflow 回滚。此前没有专用技能，文档还写着 Layer 只读，所以补上。
- **`domainReload` 重载耗时** — `/health` 与 `editor_get_state` 新增 `domainReload {count, lastMs, recentMs, baselineMs, restartRecommended}`，记录本次编辑器会话的域重载耗时（从旧域卸载前到新域第一次 update）。至少 10 次重载、最近 3 次的中位数达到前 5 次中位数的 3 倍且不少于 10 秒时，`restartRecommended` 为 true，文档要求 Agent 请用户保存后重启 Unity，不自行关闭编辑器。不输出日志。
- **HybridCLR 9.x 支持** — 8.12+ 与 9.x 同时支持（9.0 起 Editor 类型从 `HybridCLR.Editor.*` 移到 `HybridCLR.*`）：类型按两种全名解析，`hybridclr_status` / `install_status` 输出 `apiLine`；设置统一经 `SettingsUtil.HybridCLRSettings` 读写，工作流快照只覆盖当前版本线存在的字段（9.x 含 `linkPreserveLevel`）。9.x 删除的 `patchAOTAssemblies` 等三个字段在 `settings_get` 里为 null 并列入 `unsupportedFields`，`settings_set` 拒绝写入并给出替代项；`generate_step` 的 `clean_il2cpp_cache` 仅 8.x、`method_bridge_empty` 仅 9.x；`copy_hotupdate_dlls(includeAotAssemblies)` 在 9.x 上按生成的 `PatchedAOTAssemblyList` 复制，没有列表就报错；`install_status` 输出 `supportedUnityVersions`，并区分「当前 Unity 不受支持」与「未安装」；数据目录按版本线解析（9.x 为 `Library/HybridCLR`）。模块文档说明上游包自带的 AI 技能只作参考。实测：6000.3 与 2022.3 上的 8.15.0、9.0.3，以及 8.x 写的设置资产被 9.x 读取；两条线都装好 il2cpp_plus 后跑通 `generate_all` → `aot_generic_refs` → `copy_hotupdate_dlls(includeAotAssemblies)`（9.x 按生成的列表、8.x 按 `patchAOTAssemblies` 拷出 mscorlib / System.Core），`validate_setup` 全部通过。
- **v2 schema 条目带 `doc`**：UI、UIToolkit、Prefab、Animator、ShaderGraph、Particle 六个模块有参数说明和报错都装不下的多技能流程规则，它们的 v2 schema 条目（`/skills/schema?wire=v2`、带 `includeSchema` 的 recommend）现在带 `doc` 指向模块文档，共 164 个技能；v1 不变。v2 全量 schema 因此增大约 11 KB（约 1.7%）。
- **`SKILL_NOT_FOUND` 先给出正确技能**：登记了 120 个 agent 常编出来、编辑距离又对不上的名字（`SkillMisnomers`）。例如 `gameobject_move` 以前得到 `gameobject_find` / `gameobject_rename`，现在第一条建议是 `gameobject_set_transform`。
- **文档一致性检查扩大**：`skill_inventory.py` 核对模块文档参数表的类型、必填、默认值与 C# 签名（1184 个参数，实际漂移 1 处），`--sync-tables` 可回写；85 个模块入口都有字节预算（默认 8192，8 个登记例外）；CI 新增 `skill-inventory-check`。

### Changed

- **根 `SKILL.md` 与模块文档（3.0 主线之一）** — 根入口先压到 **7936** 字节（相对 v2.9.1 的 8189），按评测补规则涨到 8188 字节后，再按下一条重写为 **7433** 字节：路由先分清 Automate / Guide / Advise；硬协议只留 Agent 真正会读的那一层；英文 description 同时覆盖 Editor 自动化与设计问答；撤销路由写进入口。删除 `references/SKILL_FULL.md`，独有规则迁到对应参考文档。material / editor / cinemachine / particle / workflow 改为入口 + `reference/<skill>.md`，入口有字节预算测试——Agent 先读薄入口，需要细节再按需打开参考页，而不是一上来吞整本手册。
- **面板石墨配色** — 深浅两套配色换成石墨色系，控件高度与圆角统一（4 / 6 / 8 三档），横幅、提示与状态统一为淡色底加同色描边，删除类按钮改为红色描边的空心按钮；标签栏保持原样式。
- **Workflow 历史改为只追加日志** — `Library/UnitySkills/workflow/` 下是 `log.jsonl`（满 4 MB 或 5000 行封存成段）、`head.json` 与按 SHA1 命名的 `blobs/`；每次写操作只追加一行，不再整份重写 `workflow_history.json`。按容量（`CapacityMB`，默认 512）与天数（`MaxAgeDays`，默认 30）整段清理，History 页的五项上限改为这两项。**3.0 之前的历史不迁移**：移到 `workflow_legacy/`，14 天后自动删除，History 页显示备份行并可手动删除。
- **Workflow 常驻内存有上限** — 回退、撤销、重做与 dryRun 预览读回的快照在最外层操作结束后释放；写日志失败而只留在内存里的步骤最多保留 50 个的完整内容，更早的只留摘要，回退时如实报告「未保存、无法还原」；按 agent 记录的空闲计时最多 64 个，满了先忘记最久没调用的。
- **撤销与重做走回退引擎** — `workflow_undo_task` 接受 `s<seq>`、组 id、`c<n>` 或任务 UUID，只把这些步骤的目标恢复到之前，其他目标上的后续步骤保留；`workflow_redo_task` 改为撤销某次回退本身，不再连带撤掉之后的工作；`workflow_session_undo` 同理。撤销同一目标上的自己后续步骤不再一律冲突，改为按属性合并。
- **`workflow_list` 返回紧凑文本行** — `s<n> 时间 技能 目标 (改动数)`，其他 agent 的步骤带 `@agent`，批量带 `xN`，被回退的步骤标 `(undone)`；检查点行 `c<n>` 穿插其中；新增 `limit`、`agent`、`before`、`format` 与 `view:"checkpoints"`。
- **改动数如实** — 一步中实际没有变化的场景对象快照会被剪掉，什么都没改的调用不再留下步骤。
- **`entityId` 定位更严格** — 场景查找按 Hierarchy 顺序，同名时取最上面的那个，精确大小写的路径优先；给定的 `entityId` 或非零 `instanceId` 单独决定目标，找不到就返回 `TARGET_NOT_FOUND`，不再退回到路径或名称。dryRun 同样校验技能声明的每个 `entityId` / `*EntityId` 参数。
- **核心与可选包模块原生声明 `entityId`** — Component、Material、Light、Camera、Animator、Audio、UI、Timeline、NavMesh、Optimization、Editor、Model、Volume、Decal、Terrain、Event、Prefab、Physics，以及 Cinemachine、ProBuilder、XR、Netcode、DOTween Pro、Behavior、UI Toolkit 的定位参数都有对应的 `entityId` / `*EntityId`，批量项同样支持；路由的合成 `entityId` 转发只用于没有自己声明的自定义技能。
- **显式分页** — `pageOffset` / `pageLimit` 在任何详略级别下都生效；技能只声明了一个顶层数组时也能按它分页，否则返回 `pagingIgnored`。
- **查询结果报告总数与截断** — `gameobject_find`、`scene_find_objects`、`batch_query_*` 返回 `totalMatched` 与 `truncated`；`queryJson.caseSensitive`（默认 `false`）可开启区分大小写的名称匹配。
- **新装默认 Full 令牌档位** — 新安装的分页默认 20，解析为 Full 档；已有安装保留原设置。
- **`scene_save` 的撤销** — 场景关闭时恢复磁盘上的 `.unity` 文件；场景正打开时不改写文件，只把场景标脏，保存后生效。
- **编辑器变更日志** — 轮转成分段文件而不是丢弃旧记录，记录调用的 agent、Play 状态与对象 entity id；单次超过 200 项的变更拆成多条连续记录，不再折叠成 `omitted`；遥测与审计在域重载和退出前落盘。
- **安装器清理退役文件** — 每次安装写 `scripts/install_manifest.json`；重装与卸载会删除模板已不再提供、且内容未被改动的旧文件，用户自己加的文件不动。
- **`name` 可以写层级路径** — `name` 里含 `/`、又没有对象恰好叫这个名字时，按层级路径查找，并在 `resolutionNotes` 里注明；这一步在整词 / 子串模糊匹配之前，精确同名仍然优先。`parentName`、`childName` 等按名字定位的参数，以及 batch dryRun 的预检，都按同样的规则处理。评测里约三成错误是把 `Root/Hall/Markers` 这样的路径当作 `name` 传入。
- **根 `SKILL.md` 按评测逐句重写（8188 → 7433 字节）** — 依据 base / cand / cand2 三组共 214 个评测会话与 C# 实现逐句归类，删去响应已经说明的规则，留出 759 字节余量：
  - **dryRun 只用于**删除（`operation` 含 `Delete`：任何 `*_delete*` / `*_remove*` 与资源、文件夹清理）、其余会触发重载的技能（包、宏定义、`script_rename` / `script_move` / `script_create_batch` 等）、非事务的多步 batch、approval 模式或拿不准时；`script_create`、`script_append`、`script_replace` **改为直接执行**——`script_create` 执行时跑同一个规划器，校验失败什么都不执行并返回与 dryRun 相同的报告，另两个没有规划器，dryRun 查到的不比执行多。`riskLevel` high 与 `mayEnterPlayMode` 的技能（如 `scene_save`、`editor_play`）拿到签名后直接执行。
  - 权限与 dryRun 分开写：`auto` / `approval` 对 schema 里 `approvalBehavior` 为 `forbid` 的技能返回 `MODE_FORBIDDEN`，只有用户能解除（Bypass 或允许列表）。
  - 速查表的盘点行改用 `underPath`，一次调用拿到某节点下的所有 X；删去 rename / duplicate 与 `light_set_properties` 两行（需要时走一次 recommend）；写入返回的回读就是验证。
  - 一行命令示例去掉 dryRun 一步，`waitUrl` 直接 GET（已带实例钉，grep `/jobs/[^"]*`）；删去「其他参数用 `&` 追加」与 `valid:true` 的解释，这两件事分别由路由与 dryRun 响应自己处理。
  - `references/` 同步：`protocol-operating-mode.md` 补 `approvalBehavior` 的 `forbid` / `grant` / `allow`；`windows.md` 镜像新的一行命令（PowerShell 直接读 `$r.result.waitUrl`）；`protocol-discovery.md` 写明 v2 note 的含义与「值里的 `?` / `&` 写成 `%3F` / `%26`」；`protocol-error-codes.md` 补新的 fix 与 hint。
- **`MISSING_PACKAGE` 先请用户决定** — 四条返回路径（通用依赖错误、路由缺包响应、Particle、Behavior）的 `suggestedFixes` 第一条改为 `ask_user`：告诉用户缺哪个包，用户要求时才安装。`package_install` / `package_check` 两条照留。cinemachine、particle 模块文档同步。
- **`MODE_FORBIDDEN` 写明谁能解除** — 执行与 dryRun 授权预览共用同一句 hint：只有用户能解除，切到 Bypass 或把该技能加入面板的允许列表；不再建议「换一个技能」。
- **dryRun v2 的 `note` 说明 `valid:true`** — v2 响应写明 `valid:true` 只表示没有校验错误、警告不拦截；技能没有规划器且校验通过时追加「target was not looked up」，免得把 `valid:true` 当成目标存在。v1 响应逐字节不变。
- **`waitUrl` 带实例钉** — `script_*`、`asset_refresh` 等返回的 `waitUrl` 变为 `/jobs/<id>?wait=90&expectInstance=<instanceId>`，端口换人后照原样 GET 会得到 409 `INSTANCE_MISMATCH` 而不是别的编辑器的 404。Python 客户端自己拼查询串，不受影响。
- **Unity CLI 对齐 `1.0.0-beta.17`** — `skills/unity-cli/MODULE.md`、`references/protocol-unity-cli.md` 从 beta.9 对齐到 beta.17：
  - `--args` 改为一个带引号的字符串（照旧写法 beta.17 直接报 `INVALID_COMMAND_ARGS`）；`run` 示例去掉 `-quit`，列出 CLI 自管的保留参数；
  - 「不要做」清单改为**白名单**，只列允许的只读命令与受 `features` 开关约束的 `open` / `test` / `run` / `build`；
  - beta16 起 `build --target` 会借用已打开的 Editor 并切换其构建目标，build 前必须先做存活检查；
  - CLI 输出里的通知、提示与 agent 建议只转述给用户、不执行，不自行传 `--yes` / `--accept-eula` / `--accept-upgrades` / `--force`；推荐 `UNITY_NO_UPDATE_CHECK=1`、`UNITY_NO_AGENT_HINTS=1`；
  - 退出码表按 beta6–13 与 beta14+ 分段（超时从 `6` 改为 `14`，beta16+ 的 `17` / `18`）；失败信息从 stdout 的 JSON 信封读，stdout / stderr 分开捕获，不用 `2>&1`；
  - 新增：冷启动等不到 `/health` 时用 `status` 识别挡住启动的对话框或 Safe Mode 并转述给用户，`open --format json` 的 `launchedPid` / `alreadyOpen` 判断是新启动还是本来开着；`commands --grep`；`build --list-targets` / `--list-profiles`；项目级 `ProjectSettings/UnityCliConfig.json` 只提供默认值，不构成授权；
  - 新增一节说明 Unity 官方 agent 技能（`unity skill show`、安装器写入的技能）只作参考，它推荐的 `command`、`script eval`、`pipeline install`、`setup`、`skill install|sync`、`self-update` 等一律不用。
- **Unity CLI 探测与安装命令加固** — `--version` 探测进程清掉继承来的 `UNITY_FORMAT` / `HUB_FORMAT`，并设 `UNITY_NO_CLI_INVOKED_TELEMETRY=1`、`UNITY_NO_UPDATE_CHECK=1`；输出必须是版本号（如 `1.0.0-beta.17`），JSON 或别的程序的输出按 `launch_failed` 处理。Windows 候选路径加上 `UNITY_CLI_HOME\bin\unity.exe` 与 `%LOCALAPPDATA%\Unity\bin\unity.exe`（未在 Windows 实测）。面板里的两条安装命令加 `UNITY_CLI_SKIP_SETUP=1`，不让安装器把 Unity 的技能写进用户的 agent 客户端（beta15 引入；beta16 之后的安装脚本是否仍认这个变量未验证）。
- **可选包版本不在支持范围时如实报错** — 新增 `SkillErrorResponse.UnsupportedPackageVersion`：`SKILL_ERROR`，第一条修复是 `ask_user`，响应带 `reason:"unsupported_package_version"`、`installedVersion`、`supportedRange`，不再说「未安装」或建议装旧版。NGO 3.x（需要 Unity 6000.7，本版未适配，可钉 2.13.3）、YooAsset 3.0.0–3.0.3 beta 与 2.4 / 3.1 起的版本、HybridCLR 8.12 以下与 10.0（含其预发布版）都走这条；`PackageManagerHelper.IsVersionInRange` 按 versionDefine 的规则排序（预发布版在正式版之前）。冒烟测试与可选包测试夹具遇到它记为跳过。
- **`netcode_set_debug_simulator` 改为结构化报错** — UnityTransport 的 debug simulator 自 NGO 2.2.0 起已无效（技能以前报成功却什么都没改），3.x 起该 API 直接编译报错。技能名与参数不变，不再写入，错误指向 Multiplayer Tools 的 Network Simulator。
- **YooAsset 每条版本线锁到一个小版本** — 2.x 为 `[2.3.15,2.4.0-0)`，3.x 为 `[3.0.4,3.1.0-0)`。原来的 `[2.3.15,3.0)` 会把 openupm 上的 `3.0.0-beta` 算进 2.x（预发布版排在正式版之前），用 2.x 代码编译 3.x API 会让整个插件编译失败；上界写成 `-0`，下一个小版本的预发布版也不会进入区间。YooAsset 在小版本之间也改 Editor API（如 2.2 → 2.3），新小版本出来时如实报不支持，而不是编译失败。
- **可选包 CI** — 6000.3 作业改钉 YooAsset 3.0.7；2022.3 作业新装 YooAsset 2.3.19（floor 6）。NGO 仍钉 2.13.3；HybridCLR 不能在 CI 分发，靠本地实测。编译矩阵的 6000.5 改用 6000.5.11f1（6000.5.0f1 的 CI 镜像已下架）；Workflow 回退测试显式切到 Bypass（新安装默认 Auto，CI 上删除与 `scene_save` 会被拦截），导入工作进程门禁测试跳过 NGO 的 IL 后处理器注入的 `NetworkVariableSerializationHelper`。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `3.0.0`。受支持版本表（.github/SECURITY.md）同步到 3.0.x。
- **模块入口改名**：`skills/<module>/SKILL.md` → `skills/<module>/MODULE.md`，`skills/SKILL.md` → `skills/INDEX.md`，去掉 frontmatter。原因：发现器把每个名为 `SKILL.md` 的文件都注册成独立 skill，Codex CLI 0.163.0 实测根 + 索引 + 85 个模块共注册 87 条，改名后只剩根 1 条。安装器会清掉旧副本里的旧文件名。
- **只写在模块文档里的规则搬进 schema**：55 个 REST 模块逐条审计，46 条「违反时结果错误却没有报错」或「报错但缺修复信息」的规则写进了技能描述、参数说明和报错文本（29 个 `*Skills.cs`）。
- **根 `SKILL.md`**：只在 schema 条目带 `doc`、或响应点名某份文档时才打开模块文档；7661 B → 7694 B。
- **删除 `references/` 下 19 个 URL 索引文件**（18 个主题文件 + `index.md`）；安装器会从旧副本里清掉。

### Fixed

- **装了新版可选包时误报「未安装」** — 装 YooAsset 3.x 时 39 个技能说未安装并让人去装 `#2.3.18`；装 NGO 3.x 时 38 个技能说未安装并建议安装；装 HybridCLR 9.x 时 `hybridclr_status` 报已安装但各项为空，`copy_hotupdate_dlls(includeAotAssemblies)` 报成功却一个 AOT DLL 都没复制，对应测试夹具整体被跳过、回归看起来是绿的。
- **Play Mode 下 `scene_save` 返回 INTERNAL** — `EditorSceneManager.SaveScene` 在 Play Mode 下抛出的异常以前被路由报成 `INTERNAL`；现在写盘和快照之前就返回 `SEMANTIC_INVALID`，`suggestedFixes` 指向 `editor_stop`。
- **Play Mode 下 `scene_unload` 返回 INTERNAL** — 卸载前会保存脏场景，Play Mode 下保存抛异常；现在与 `scene_save` 一样先返回 `SEMANTIC_INVALID`，指向 `editor_stop`。
- **冷启动后 REST 偶尔一直不起来** — 编辑器打开后若一直没获得焦点，可能整段时间不跑 update 循环，插件的启动检查一次都不执行（实测一次停了 15 分钟，激活窗口或任一 CLI 命令进来后立刻恢复）。插件的托管代码叫不醒停住的循环，所以改在客户端：`wait_for_health` 等 45 秒仍没有 `/health`、且有编辑器进程打开着该工程时，在 macOS 上把这个进程的窗口切到前台一次（终端第一次可能请求控制 System Events 的权限；`wake_after=0` 关闭，`project_root` 指定工程）。修复前 9 次冷启动未能复现这种停顿，激活路径已在实机上验证。
- **回退会改写只读包里的资产** — 路由对每个按名定位的物体顺带快照它渲染器的共享材质，URP 原始体的材质是包里的 `Packages/com.unity.render-pipelines.universal/Runtime/Materials/Lit.mat`；回退时把它写回包缓存并重新导入，评测把这算作越界修改。现在 registry、git 与内置包里的资产不再快照（`file:` 本地包与嵌入包照旧）。由临时 Workflow 回退评测题发现。
- **`editor_run_scenario` 单步耗时随作业历史变长** — 每一步都重写整个 `batch_state.json`，文件 20 MB 时每步 152 ms，同一时刻的多个 `wait_condition` 打点因此被拖过计时容差。现在只有 `invoke` 步、阶段切换和结束时落盘，只读步只更新内存，域重载前统一落盘；同样 20 MB 下每步 2 ms。由 Unity 6 评测 DS3 发现。
- **长会话里 Play Mode 场景误报超时** — `editor_run_scenario` 的 `timeoutSeconds` 以前从进入 Play Mode 之前算起，进入 Play Mode 触发的那次域重载也计入预算；长会话里这次重载要 17–25 秒，24 秒预算的场景还没跑第一步就超时（Unity 6 gate 的 DB6）。现在进入 Play Mode 有单独的 300 秒上限，`timeoutSeconds` 从场景开始运行时计时；旧版本留下的作业行为不变。脚本有编译错误时 Unity 不会进入 Play Mode，需要进入 Play Mode 的场景现在直接返回 `SEMANTIC_INVALID`，不建作业，免得白等 300 秒（DB6 的编译错误反例因此曾被判为基础设施失败）。在 300 次重载后的编辑器上（单次重载约 18 秒），5 秒预算的场景通过。
- **`logWindow` 撑大作业历史** — 每个 scenario / `component_invoke_method` 作业都带堆栈保存整个日志窗口，单个可到 600 KB，最多保留 100 个。现在 `logWindow.logs[]` 只有 Error / Exception / Assert 条目保留 `stackTrace`，其余条目不再带堆栈；`failureLogWindow` 不变。
- **Workflow 把 `ProjectSettings/` 下的资产当成不安全路径** — 每次加载历史都清空这类快照的 `assetPath`，并按快照逐条告警（一个工程每次域重载 278 条），违反启动日志策略。现在保留路径（这类路径本来就不走文件存储），清除不安全路径时的日志降为 Verbose。
- **回退 `ProjectSettings` 资产后磁盘仍是旧值** — 这类资产没有文件备份，走 JSON 回退，内存已还原、接口报 `restored`，但文件要等下一次保存才更新。现在回退后立即保存。
- **序列化引用每项扫描全部类型** — `component_set_serialized_property(_batch)` 等技能的 `objectType` 不是组件类型时（如 `Material`），以前每一项都要把所有已加载类型扫两遍，Unity 6 + URP 上每项超过 1 秒，2022 上约 330 ms；现在按名字缓存解析结果（含未找到），20 项的批处理从约 20 秒降到 0.3 秒。由 Unity 6 评测自测发现。
- **评测题 DC4 在 Unity 6 上搭不起来** — 题目给预制体写 Rigidbody 的 `m_Drag` / `m_AngularDrag`，Unity 6 已改名为 `m_LinearDamping` / `m_AngularDamping`，20 个用例全部 `FIXTURE_FAILED`；现在旧名报 `SEMANTIC_INVALID` 时改写新名，2022 上行为不变。DC4 的 gateInputsHash 随之改变，各版本需重跑一次 DC4 自测。
- **评测判题与框架** — T9 按层级路径定位对象，agent 提交前自己重载场景不再被误判；OC8 在取基线前先保存一次设置资产，全新工程的模板升级不再导致首跑 teardown 失败；DC6 的 teardown 还原 `m_AutoSyncTransforms`，反例改动不再留在工程里；提交时题包校验失败（`PACK_INVALID`）现在记为 invalid 并完成 teardown，不再把题目改过的设置留在工程里。runner 的改动使其余 39 题的 gate 过期，两个版本都已全部重跑。
- **回退与预览读回的快照一直留在内存里** — 每次回退、dryRun 预览或冲突检查读回的完整快照以前直到域重载都不释放，反复预览一个较早的检查点会把成千上万步的内容留在内存中；现在操作结束即释放。
- **删除文件夹时整份读入内存** — 删除文件夹前的备份以前对每个文件 `File.ReadAllBytes`，含大文件的文件夹会瞬间占用同等内存，超过 2 GB 的文件直接失败；现在与单文件备份一样流式计算哈希并复制。
- **单步超过 500 个对象时静默截断** — 一步最多记录 500 个对象，以前超出的部分只写一条 Verbose 日志，回退时这些对象不会被还原也不报告；现在步骤记录跳过的数量（日志字段 `ns`），回退结果的 `skippedItems` 与 dryRun 预览的无法还原项会列出它。
- **NGO 文档与警告的事实错误** — PlayerPrefab 不在 NetworkPrefabsList 时「运行时会被拒绝」不成立（NetworkManager 启动时自动注册），警告文案与 netcode / netcode-design 文档改正；版本统一写「验证于 2.13.3」（原来两处分别写 2.13.1、2.11.0）。
- **查询串里的第二个 `?`** — `?wait=90?expectInstance=X` 这类写法以前把 `wait` 读成 `"90?expectInstance=X"`，实例钉被悄悄丢掉（评测中出现 4 次）；现在 `&` 与 `?` 都当分隔符，`%3F` 在切分之后才解码，仍是字面 `?`。值里没编码的 `?` 会把这个值截断，协议文档已写明。
- **根 `SKILL.md` 关于 `auto` 模式的事实错误** — 旧文写 `auto` 下写操作都直接执行；实际删除、触发重载、进 Play 模式与 `riskLevel` high 的技能在 `auto` / `approval` 下返回 `MODE_FORBIDDEN`，而新装插件默认就是 `auto`。`protocol-operating-mode.md` 里「The server will not stop you in Auto」与同文件的模式表矛盾，一并改正。
- **ISO 时间字符串被改写**（v2.9.1 起）— 请求参数里的 ISO-8601 时间以前在解析时被转成日期、再输出成本地格式：`console_get_logs` 的 `fromUtc:"2026-11-06T06:07:50Z"` 变成 `11/06/2026 06:07:50` 后被判为非法值，`fromUtc` / `toUtc` 实际无法使用。直接调用、dryRun、`/skills/batch` 的步骤参数与 `$ref` 引用的上一步结果、`*_batch` 的条目（如 `component_set_property_batch` 的 `value`）现在都原样收到字符串。
- **batch dryRun 把前面步骤要加的组件判为不存在** — 前一步 `component_add` 要加的组件，后一步 `component_set_property`、`component_remove` 在 dryRun 中以前直接报 `Component not found`，一次 17 步的 batch 有 15 步因此失败；现在改为警告，提示依赖实时组件的检查已跳过。`component_set_property` 还认得该组件通过 `RequireComponent` 自动带上的组件（如 HingeJoint 带上的 Rigidbody）。dryRun 结果里不预测对象的场景创建技能（`light_create`、`camera_create`、`ui_create_*`、`prefab_instantiate`、Cinemachine 的 `*_create_*` 等约 40 个）建的对象，后续步骤按名字引用时同样只给警告，以前会报 `GameObject not found`：没有父节点参数的放在场景根，父节点能解析的放在它下面，落点无法预测的（如不指定父节点的 UI 元素）只按名字匹配，它的子对象也只按名字匹配。单独调用的 dryRun 不受影响。
- **域重载时的空 200 响应** — 重载开始时排队中的请求以前会收到空的 200，看起来像成功；现在未执行的请求返回带 `Retry-After` 和 `details.executed:false` 的 503，写入后断开的返回 504（结果未知）。Python 客户端不再重发结果未知的写请求。
- **Console 历史满后每秒整份重写**（Issue #65）— 历史满后改为只追加，累计到上限的四分之一才压缩，Play Mode 下延后压缩。每条记录只序列化一次（写入时算出的那一行直接用于追加）；压缩时从旧文件按字节复制留下的行，文件与内存对不上（缺失、截断、被外部改动）时才整份重新序列化。
- **Console 历史拖慢每次域重载** — 以前每次重载都要逐行解析整个 `console_log_history.jsonl`（上限 5 万行 / 64 MB），还为计字节把每行再序列化一遍，34.5 MB 的历史让每次重载多花约 530 ms；现在重载只解析文件末尾约 1 MiB，更早的记录等查询用到时才读入，读入时按行长计字节、复用同一个反序列化器；淘汰与压缩判断不必先读全量，导入原生 Console 条目时查托管重复改用计数表，不再逐条扫描整个历史。读失败时保留未解析的文件头，避免半截历史被当成空窗。
- **回滚后变更日志里的「无名删除」** — transactional 批处理失败回滚时，同一请求里刚创建又被撤掉的物体，创建事件发布时已找不到对象而被跳过，删除事件却因目录里没有它而记成没有路径的 `gameobject_destroyed`，评测判分会把它当成越界修改；现在同一批变更里创建又销毁的物体，创建与删除都不记录。
- **评测页「全部题目」的提示词** — 以前开头固定是英文，写着 "all tracks and tiers"，在 Built-in 工程只跑 12 题时，Agent 会报告题数对不上；现在开头跟随提示语言（中文 / 英文），写明本管线可跑的题数、会话数，以及因渲染管线被排除的题数。面板上的会话数不再写死为 6。`/unity-skills-eval` 只列评测器支持的 `zh-CN` / `en`，跑全部题目时遇到 `PIPELINE_UNSUPPORTED` 就跳过该等级继续。
- **用户代码日志超过 1000 条时 Play Mode 验证误判为覆盖不完整** — `editor_run_scenario` 以前把窗口被 1000 行上限截断也当作覆盖缺口；现在 Error / Exception / Assert 在整个窗口内单独检索（`resultData.failureLogWindow`），普通日志数量不再影响结果。
- **未存盘的材质 / ScriptableObject 撤销不生效** — 以前只写回文件字节，内存里尚未保存的改动会留下，下次保存又写回去；现在同时把改前状态写回内存对象并保存。
- **从未保存的场景里的撤销只恢复一个对象** — 这类场景的所有对象共用同一个 GlobalObjectId，快照按 id 去重时只留下第一个；现在不再对其去重。
- **`component_invoke_method` 短类型名歧义** — 实例调用时 `Button` 这类同时匹配 UI 与 UIElements 的短名，优先取组件类型，不再报歧义。
- **事件与引用定位、预制体与隐藏属性**（P4–P14）— 事件目标、Object 参数和序列化引用按 entityId / instanceId / 路径 / 名称严格解析，找不到时报错而不退回同名对象；`prefab_get_overrides` 新增 `path`、`includeDetails` 与分页信息；组件、ScriptableObject、预制体的序列化属性读取支持 `includeHidden`；序列化向量与颜色按区域无关的格式输出；`physics_create_material` 先建目录，拒绝只读包路径。
- **Unity 6000.4+ 兼容**（PR #66）— 活动场景没有出现在已加载场景列表里时，补回它的根物体（仅限确实已加载的场景，不会重复计数）；两个上游自测在新版本上恢复通过。
- **面板窗口很矮时 Token 等级徽标被压成扁椭圆** — 徽标改为固定高度的胶囊。
- **替换底部钉选语言后两个语言按钮都不高亮** — 当前语言被换出钉选位时跟随新选的语言。
- **写完立刻读审计日志偶尔缺最新一条** — 后台线程已把记录取出、还没落盘时，`GET /permission/audit` 与审计面板的读取不等它，读不到刚写的那条（记录不丢，下次读取就有）。现在读取会等这次落盘结束。这个时序问题自审计日志引入起就存在。
- **文档与代码不符的几处**：`SKILL_GUIDE.md` 不再说默认是 Approval 模式（以 `/health` 的 `currentMode` 为准）；`references/windows.md` 示例端口改为 `<port>`；console 文档的默认值 `"Log"` 改为 `"log"`；importer、validation、prefab 模块文档按代码订正；schema 各层体积按 873 技能重测（全量约 853 KB、v2 约 658 KB），`briefHint` 同步。

### Docs

- **参数说明与模块文档订正（评测驱动）** — 补上 Agent 实际会读到的参数说明（schema 与 recommend 中可见）：
  - `console_get_logs` 的 `type` 合法值，`fromUtc` / `toUtc` 的 ISO-8601 格式；
  - `component_invoke_method.executionMode`、`asset_create_folder.folderPath`、`component_get_properties.componentType`；
  - `gameobject_find`、`scene_get_hierarchy`、`hierarchy_describe`、`asset_find`、`component_get_serialized_properties` 的描述写明哪些参数不存在，应改用哪个技能。

  模块文档订正了 sample、debug、editor、animator、cinemachine、history、addressables、script、scene 及模块索引里与代码不符的说法；72 个模块开头的提示不再要求先 dryRun。
- **根 Skill 与试点模块（产品主线）** — 见 Changed：入口变薄、参考按需加载、去掉 `SKILL_FULL`；Workflow 模块文档按「检查点优先」重写（回退协议、`workflow_list` 行格式、检查点、回退契约、「撤销单步与 scope」、已知局限）。
- **85 个模块文档整体订正** — 统一为 frontmatter → 说明 → When to use → Rules → Pitfalls → 技能表 / `reference/` 的结构，入口第一段指向 `GET /skills/schema`，删去重复根文档的样板（「Before calling any skill」横幅、Operating Mode 段、Exact Signatures 结尾、`(v1.9 three-tier)` 标记）与 Python `call_skill` 片段（改为带 `expectProject` 的 curl）。正文只用英文：80 个文件里的中文改写为英文，pico-design 与 qframework-design 全文翻译，仅保留引号内的上游界面文案。超过 12 KB 的 15 个模块拆成入口（≤ 6 KB）加 `reference/`：addressables、asset、behavior、camera、event、light、prefab、qframework、terrain、ui 按技能拆分（9 个登记为试点，入口受字节预算约束），hybridclr、netcode、uitoolkit、yooasset、unity-cli 按主题拆分。各 `*-design` 入口开头写明适用的包版本与先读哪一节。逐条对照 C# 订正参数、返回字段与错误码（如 `physics_raycast` 返回 `objectName`、behavior 缺包是 `MISSING_PACKAGE`、`navmesh_calculate_path` 的 `NoPath`、`smart_reference_bind.componentName` 必填）。`/skillcheck` 的告警从 41 条降到 17 条。
- **根 `SKILL.md` 增加 advisory 路由（7433 → 7661 字节）** — 用 NGO、YooAsset、Addressables、UniTask、DOTween、PrimeTween、ShaderGraph、PICO、QFramework 写 C# 之前，先读对应的 `*-design` 文档：Agent 的训练数据可能早于这些包的 API。
- **评测集** — README 新增评测集一节：题目位置（`SkillsForUnity/Evaluation~/pack/`）、运行方式与题目总览。`eval/docs/` 收纳 v3 合约、已知缺陷与协议；v1 的模型对照与用量结论不再保留（旧题库与旧插件下的结果，对新题库没有参考价值），新题库的模型成绩另行发布。
- 技能计数与模块数同步到 **873** 个技能、57 个源文件、55 个类别、85 个模块文档（30 个 advisory）。

## [2.9.1] - 2026-10-17

> **直接编辑预制体资产 + 运行时方法调用与场景验证 + 持续保存的 Console 日志** —— (1) **预制体资产编辑**：29 个新技能不实例化到场景就能查询和修改 `.prefab` 里的节点、组件、序列化属性与引用；单资产多步操作全部成功才保存，支持原生 Undo 与 Workflow 恢复，保留变体与嵌套预制体连接。(2) **运行时验证**：发现并调用组件或静态 C# 方法，`editor_run_scenario` 把"调用 → 等待 → 断言"组合成一次验证作业，配套 Python 辅助脚本串起编译验证与有界修复。(3) **Console 日志历史**：日志持续收集并持久化，带 UTC 时间、固定快照分页、重复分组与时间窗口。(4) **更稳**：编译结果绑定到具体编译周期，所有 GET 请求统一在主线程处理，Python 客户端轮询作业时锁定原 Editor、不重放结果不明的写操作。(5) 新增赞助商 **Mirasim**。技能 805 → 839（+34），不删除任何技能或参数。

### Added

- **预制体资产编辑（29 个技能）** — `prefab_get_info` / `prefab_get_hierarchy` / `prefab_list_components` / `prefab_get_serialized_properties` 只读查询；组件增删与启用、序列化属性（含内部与资产引用）、节点创建 / 复制 / 删除 / 改名 / 换父节点、变换、激活状态、同级顺序共 12 组单项与批量技能；`prefab_edit_batch` 在单个资产上按序执行全有或全无的事务。全部成功才保存，提供原生 Undo 与 Workflow 恢复，保留变体与嵌套预制体连接；参数与返回见 `skills/prefab/ASSET_EDITING.md`。
- **组件与静态方法的发现和调用（4 个技能）** — `component_get_methods(_batch)` 列出组件或静态类型的方法签名；`component_invoke_method(_batch)` 异步调用，支持精确重载签名、泛型、可选参数、ref/out、Task/ValueTask 与协程，记录返回值、异常、执行帧与日志窗口。默认要求 Play Mode，调用本身不会进入 Play Mode；运行时调用可能产生任意副作用，因此不进入承诺回滚的事务批次，域重载后不重放已开始的调用。
- **运行场景验证 `editor_run_scenario`** — 把调用、读取、等待与显式断言组合成一个异步验证作业，返回实际值与行为证据。
- **`scripts/runtime_verification.py`** — 串起编译验证、场景执行与调用方提供的修复回调，默认最多修复 3 次、总计 30 分钟；插件与脚本本身不调用模型。协议见 `references/protocol-runtime-verification.md`。
- **Console 日志历史** — 持续收集并持久化托管日志（UTC 时间戳），`console_get_logs` 支持固定快照游标分页、类型 / 内容 / 时间窗口过滤、完整堆栈与覆盖缺口标记；Play 期间的错误先计入捕获再对事件通知限流，高频错误不再被静默漏计。
- **`skill-creator` 指南（advisory 模块）** — 在自己的工程里编写 `[UnitySkill]` 自定义技能的约定与发现规则。
- **面板页脚 GitHub 按钮** — tooltip 已三语本地化。
- **赞助商 Mirasim** — README 赞助区改为"图标 | 赞助内容"两列表格；Mirasim 为即将发布的 v3.0 提供大量 API 额度支持。赞助申请改为邮件链接。

### Changed

- **`console_get_logs` 默认合并重复日志** — 新增 `collapse`（默认 `true`，按类型 / 消息 / 堆栈完整相同分组）、`cursor`、`fromUtc` / `toUtc`、`groupId` 等参数，返回新增 `cursor`、`nextCursor`、`totalMatched`、`hasMore`、`complete`、`dropped`、`coverage`；`source` 的取值改为 `history` / `capture_session`（原为 `console` / `capture`）。原有 `type` / `filter` / `limit` 参数用法不变。
- **`console_export` / `console_get_stats` 读取持久化历史** — 返回新增 `complete`、`dropped`、`truncated`，说明有界保留是否截断了结果。
- **`debug_force_recompile` 返回可追踪作业** — 新增 `jobId` 与 `waitUrl`，作业带本次编译周期的结果与新域加载证据；Unity 可能把请求推迟到退出 Play Mode 之后。
- **编译证据绑定到具体编译周期** — 脚本写入、`asset_refresh` 与强制重编译只采用自己触发的那一次编译结果（程序集数量、错误与新域加载），不再借用其他周期的成功状态；已结束作业的普通 GET 也携带结果数据。`asset_refresh` 的权限分类与 2.9.0 相同，Auto / Approval 模式下照常可用。
- **HTTP 请求统一走主线程队列** — health、技能目录等 GET 也在主线程处理；后台唤醒与后台日志都转到主线程执行；`/health` 新增 `updateTickCount`、`playerFrameCount`、`playerFrameIdleMs`、`wakePostedCount`、`wakeCompletedCount` 等诊断字段。
- **Python 客户端作业恢复** — 轮询作业时固定原 Editor 身份，只跟随该实例的端口迁移；用单调时钟控制等待预算并保留最后进度与传输错误；结果不明的写请求不自动重放，预览与明确未执行的拒绝按规则重试。
- **技能重名告警** — 注册表遇到同名技能时记录警告并列出两个声明类型，后注册者生效。
- **卸载保留用户文件** — 正常卸载只清理模板拥有的路径，保留用户自己添加的文件（无法解析模板目录时仍回退为整目录删除）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `2.9.1`。

### Fixed

- **`prefab_set_property` 兼容 2.9.0** — 改由新的资产编辑引擎执行后，仍接受抽象基类作为组件类型、返回实际组件类型名，响应键与 2.9.0 相同。

### Docs

- 技能计数、模块数与 NeverInSemi 清单同步到 839 个技能、83 个模块文档（29 个 advisory）；`asset_import_batch`、`asset_delete_batch`、`asset_move_batch`、`cleaner_delete_assets`、`scene_get_loaded`、`shader_get_properties` 的返回形状按代码修正；`skill-creator` 示例改用实际存在的 `SkillOperation.Query`；预制体与 Editor 模块概览补全新技能。

## [2.9.0] - 2026-09-28

> **更少往返、更少 token 的 Agent 调用 + 精度与正确性修复 + 本地自更新双轨** —— 本版的重点是让 Agent 用更少的往返和 token 完成同样的 Unity 编辑器任务，同时不损失任何能力。(1) **更省**：根 `SKILL.md` 围绕"速查表 → 一次发现调用 → 直接执行 → 以写后读回为准"重写，配合 recommend 排序修复、多意图查询、写后读回与一条命令等完编译；在 Claude Code 无头模式（`claude -p`）下以 Sonnet 5 实测，同样的任务 token 约为 2.8.4 的三分之一，每次任务成本约从 US$0.185 降到 US$0.07，调用次数中位从 10 次降到 4 次（明细与测试条件见下方"本版实测"）。(2) **更准**：13 项"什么都没做或做错了却报成功"的静默降级改为明确报错，并给出合法值或最接近的名称；写技能回带从 Editor 读回的实际状态；缺少可选包在校验阶段就报出（含此前漏标的 33 个 URP 技能）；`expectProject` / `expectInstance` 防止写到另一个工程；设计类问答改为按指导文档作答。(3) **更稳**：新增按项目保存、默认关闭的 dryRun 策略开关，把"先 dryRun"从文档建议变成服务端保证（dryRun 令牌不能顶替 `_confirm`）；`asset_refresh` 在触发脚本编译时返回可等待的编译作业；长轮询被域重载打断时回可重试的 503。(4) **本地自更新双轨**：本地开发路径安装（`file:` / 嵌入）的一键更新在 UnitySkills 的 git 克隆上只做快进、同步官方同名分支，工作区有改动、分叉或不在 main / beta 上时拒绝并说明原因；非 git 副本走加固后的 ZIP 替换并保留上一版备份。805 个技能不增不减，没有删除任何参数。 (5) **round6 加固**：CI 在全部 6 个 Unity 版本上恢复绿色；新增 16 个可选包模块共 87 个真实路径测试；再修 30 余项静默降级；三个核心类拆成分部类文件；Windows（PowerShell / Git Bash）就绪并在 Windows 2022.3 实机完整回归；Addressables 技能声明依赖包。

### 本版实测（Claude Code `claude -p` 无头模式 + Sonnet 5）

| 指标（设计问答以外的任务，每次任务平均） | 2.8.4 | 2.9.0 |
|---|---|---|
| 处理的 token（processed tokens） | 274.5K | 72.4K（配对几何均值 0.32 倍，95% CI 0.29–0.36） |
| 成本 | US$0.185 | US$0.071 |
| API 调用次数（中位） | 10 | 4 |
| REST 调用次数（中位） | 9 | 3.5 |
| 用于查找技能的 token | 61.7K | 2.5K |
| dryRun 次数 | 1.65 | 0.04 |
| 写后额外读回次数 | 0.94 | 0.21 |

- **各任务**（REST 调用中位 2.8.4 → 2.9.0）：建层级 11 → 2，批量改名并排列 9–11 → 1–2，组件赋值 15 → 5，挂脚本 20 → 5，移动物体 6 → 2；打标签、含失败步骤的批量约省一半 token。
- **质量**：设计问答以外的 80 对运行全部通过；设计类问答（热启动）通过率 3/10 → 10/10。round5 的精度修复对照 round4 候选再测一轮：20 个任务单元的通过数全部相同，token 持平（0.97 倍），脚本类任务再省约 10%–27%。
- **测试条件**：被测 Agent 为 Claude Code 无头模式 `claude -p`（stream-json 输出），模型为 **Sonnet 5**（`claude-sonnet-5`）；每个任务单元分冷启动 / 热启动两种会话，各 5 对配对运行（设计问答 10 对）；两个版本在两台同配置的 Unity 6000.3.9f1 编辑器上交叉执行，验收由脚本独立从 Editor 读回；token 为 Claude Code 报告的用量之和（输入 + 缓存读 + 缓存写 + 输出），成本为其报告的 `total_cost_usd`。2.9.0 一列取自 round4 候选（含本版 round3–round4 的全部改动）对 2.8.4 的配对实测，round5 的改动在此基础上对 token 持平。实际消耗随任务、模型、上下文与缓存状态变化，数字仅供参考。

### Added

- **dryRun 策略开关（`DryRunPolicyService`，round5）** — 按项目保存（`UnitySkills_{InstanceId}_DryRunPolicy`），三档：`off`（默认，响应与之前逐字节一致，只有 `/health`、`/permission/status`、`unity_diagnose` 多一个 `dryRunPolicy` 字段）、`highRisk`（永不进 Semi 的写技能：删除、`MayTriggerReload`、`MayEnterPlayMode`、`RiskLevel=high`）、`allWrites`（全部非只读技能）。策略只能由用户在面板里设置，没有 REST 写入口，Agent 无法自行解除。受门的 `POST /skill/{name}` 与 `POST /skills/batch` 只有带上同一请求体 dryRun 得到的 `?dryRunToken=` 才执行；没有可用令牌时返回 `DRYRUN_REQUIRED`（HTTP 200，什么都没执行），自带 v2 预览、新令牌与可直接重发的调用，所以一次允许的调用最多多一个往返，今天能执行的调用在开关打开后仍能执行。令牌一次性、300 秒有效，绑定技能名与规范化请求体哈希（键序与空白无关；`verbose`、分页键、`_confirm` 不计入，除非技能自己声明了同名参数，如 `asset_reimport_batch` 的 `limit`）；`?mode=dryRun` 只在门会要求时才在 `valid` 之后插入 `dryRunToken`；`/skills/batch` 一批一个令牌，批内步骤不逐个受门，`$ref` 照常可用。门位于参数校验、`SURFACE_EXCLUDED`、`MISSING_PACKAGE` 之后、模式门之前，只会以 `MODE_FORBIDDEN` 收场的调用直接交给模式门。豁免：`SupportsDryRun=false` 的技能、自带 `confirmToken` 协议的 `batch_execute` / `cleaner_delete_assets`、`RequireConfirmation` 打开时由确认门接管的高风险技能（其 `CONFIRMATION_REQUIRED` 已带预览）；Allowlist 不豁免。**dryRun 令牌永远不能顶替 `_confirm`**，两道门各用一个独立的 `OneTimeTokenStore`（`ConfirmationTokenService` 改为基于这一共用实现）。审计新增 `dryrun_passed`、`dryrun_policy_changed` 事件与 `dryRunRequired` 调用结果；Python 客户端新增 `dry_run_token=`（`call()` / `execute_batch()`）、可选的 `retry_dry_run_required` 与 CLI `--dry-run-token`；`references/protocol-operating-mode.md` 新增 "dryRun policy" 一节，`protocol-error-codes.md` 新增 `DRYRUN_REQUIRED` 行。设置抽屉新增 dryRun 策略下拉框（关闭 / 仅高风险 / 所有写入），下方一行小字说明 dryRun 是什么（试运行：只检查参数与权限、预览将要做的改动，不会真的修改工程）。
- **`asset_refresh` 返回编译作业（round5）** — 用自己的文件工具写了 `.cs` 之后调用 `asset_refresh`：刷新触发脚本编译时，响应带 `compileTriggered:true`、`status:"accepted"`、`jobId`、`waitUrl`（`/jobs/<id>?wait=90`）、`scriptChanges`（最多 20 条，超出部分计入 `scriptChangesTruncated`）与 `serverAvailability`；没有编译时只有 `compileTriggered:false`，不带作业键。三种信号任一出现即判定触发了编译：刷新期间 `OnPostprocessAllAssets` 报告的脚本域路径、刷新期间触发的 `compilationStarted`、刷新结束时 Unity 已在编译。作业是常规的 `compile` 作业（`diagnosticsScope:"project"`）：落在刷新开始后第一次结束的编译上，读取跨域重载保存的编译结果，有错误则 `failed`（`resultData.compilation.errors`），编译成功后有界地等待域重载完成；5 秒内没有编译跟上则以 `compiled:false` 完成（Play Mode 期间不按这 5 秒结束：Unity 可能推迟到退出 Play Mode 才编译）。`Outputs` 为 `{message, compileTriggered}`；**不加 `MayTriggerReload`**：加了会被归为 NeverInSemi，在 Auto / Approval 模式下被禁止，属于能力下降，重载提示改由响应里的 `compileTriggered` 与 `serverAvailability` 承担。脚本写技能的作业分支输出不变。
- **按实例预期执行：`expectProject` / `expectInstance`（round4）** — 写请求可带 `?expectProject=<productName 或工程文件夹名>` 或 `?expectInstance=<instanceId>`（也可用 `X-Expect-Project` / `X-Expect-Instance` 头）；端口上答话的是另一个 Editor 时，在监听线程上、入队之前直接返回 409 `INSTANCE_MISMATCH`，什么都不执行，`details` 给出答话方与其余已注册实例，`suggestedFixes` 给出可重发的端口 / URL。`/health`、`/` 与 CORS 预检不做检查。注册表在域重载期间保留 `reloading` 条目与端口；Python 客户端按工作目录固定实例，实例重载时在它自己的端口上等待，而不是换到别的工程。
- **`GET /jobs/{id}?wait=<秒>` 长轮询（round4）** — 一个请求挂到作业终态或等待用完（上限 120 秒）后返回作业快照：`status:"completed"`，或 `failed` 并在 `resultData.compilation` 给出编译诊断；等待用完时带 `waitTimedOut:true`。等待在主线程之外进行，只排队短的状态探针，不阻塞 Unity。脚本写技能返回 `waitUrl`，配合 `curl -s --retry 20 --retry-connrefused --retry-all-errors --retry-delay 2` 一条命令即可等完编译与域重载。
- **发现与 schema 扩充（round3–round4）** — `/skills` 与 `/skills/schema` 新增 `names=` 精确过滤（响应带 `filtered:true`）；`/skills/recommend` 可重复 `intent=` 在一次调用里分别排序多个需求，并用 `unavailable` + `missingPackages` 标出缺少可选包的技能；`/skills/meta?wire=v2` 与 dryRun `&wire=v2` 输出精简版（v1 逐字节不变），`/skills/batch` 也接受 `wire`；`[SkillParam]` 参数说明进入 schema（round4 约 150 条，覆盖坐标空间、单位、编码与批量项形状）；`RequiredParams` 让 42 个请求体必填参数在 schema 中如实标为 required。
- **写后读回（round4）** — `gameobject_create`、`gameobject_set_transform`、`component_set_property`、`material_assign`、灯光与 ProBuilder 写技能返回从 Editor 读回的实际状态（如世界坐标 `position`、`valueSet`），名称不是精确匹配时附 `resolutionNotes`；`gameobject_create` 新增 `rotX/rotY/rotZ`、`scaleX/scaleY/scaleZ` 与 `space`。round5 的读回补齐见"Fixed"。
- **`script_create` 的 `content` 参数（round4）** — 原样写入完整源码，此时忽略 `template` 与 `namespaceName`。
- **本地自更新双轨（`LocalGitSync` / `GitCliRunner`，round5）** — `file:` / 嵌入安装的一键更新改由 git 实际判定分流。包目录是 UnitySkills 克隆（`rev-parse --show-prefix` 为 `SkillsForUnity/`，且能证明是官方仓库）时走 Git 轨：从匿名官方 HTTPS 地址 `fetch`，只做快进（`merge --ff-only --no-overwrite-ignore <sha>`，从不 `git pull`、不产生合并提交、不 rebase、不覆盖被忽略的本地文件）；整库脏检查（含未跟踪文件）不干净即拒绝并列出前几个路径；只在 main / beta 上同步同名官方分支，其他分支与游离 HEAD 拒绝；游离在官方发布标签上时提供"切到最新发布标签"。有 `.git` 却找不到可用 git 时拒绝，绝不用 ZIP 覆盖 git 克隆；嵌在其他仓库里的副本只在子树干净时走 ZIP，找不到 git 时先确认再覆盖。ZIP 轨改为同卷 rename 替换并可回滚（修复替换到一半、误删 `.git`、成功后误报失败），并在 `Library/UnitySkills/selfupdate/previous/` 保留上一版一代备份。设置抽屉显示当前更新方式（如"本地 Git 同步 [main]"），脏工作区、分叉等情况弹窗说明；三语新增 43 个本地化键，字形全部已在图集内。
- **参数说明扩展（`[SkillParam]`，round5）** — UI / Prefab / Scene / Asset / Animator 新增 46 条说明，只写语义不自明的参数（锚点与坐标、枚举取值、JSON 结构、优先级），全量 schema 约增 5.5 KB；`ParamNoteCoverageTests` 覆盖这 5 个模块全部 `items` 类载荷参数与 22 个精选参数。

- **Python CLI `--params-file`（round6）** — `python unity_skills.py --params-file params.json <skill> [key=value ...]` 从 UTF-8 JSON 对象文件（有无 BOM 都行）读取单次调用的参数，命令行的 `key=value` 覆盖文件里的同名键，文件不是 JSON 对象时直接报错、不发请求。PowerShell 里的 Agent 可以用自己的文件工具写参数文件，绕开向原生程序传引号的问题。
- **`references/windows.md`（round6）** — PowerShell（5.1 / 7）与 Git Bash 下的调用写法：探活、单次调用、dryRun、批量、自写脚本 → `asset_refresh` → 等 `waitUrl`（带重试）、CLI `--params-file`；以及会静默出错的陷阱：5.1 的 `curl` 别名、7.3 以前向原生程序传的双引号、7.4 以前请求体不是 UTF-8、`-Encoding UTF8` 的 BOM、反斜杠资源路径，事实均引用 Microsoft Learn。在 `references/README.md` 里列出，不从根文档链接。

### Fixed

- **13 项静默降级（round5）** — 原来"什么都没做或做错了却报成功"的路径改为结构化错误（`SEMANTIC_INVALID` / `MISSING_PARAM`，附合法值或最接近的名称），有用的兜底保留并如实报告实际采用的值；dryRun（planner）与执行得出同一结论：
  - `material_set_color` / `material_set_colors_batch`：显式 `propertyName` 不再被静默换成 `_BaseColor` / `_Color` / `_EmissionColor`，按"精确 → 忽略大小写 → 主色族跨管线别名 → 拒绝"解析，拒绝时零写入；响应读回存储的颜色并带 `materialPath`；批量版逐项支持 `propertyName` 且原子执行。
  - `material_create`：找不到 `shaderName` 时的管线兜底通过 `shaderRequested` / `warnings` 报告；`material_create` / `material_duplicate` 按 `Validate.SafePath` 的规则归一化 `savePath`，`Packages/<embedded 或 local 包>` 不再被写到 `Assets/Packages/…`，只读包返回结构化错误；路径在构造材质之前解析，拒绝时不留孤立的内存材质。
  - `material_set_emission_batch`：`intensity ≤ 0` 不再被强制为 1；r/g/b 全部省略时仍默认 0 并给出警告；原子执行。
  - `light_set_enabled_batch` 省略 `enabled` 时返回 `MISSING_PARAM`（原来按 false 处理）；`light_set_properties_batch` 新增 `spotAngle`，逐项报告 `applied` / `skipped`，不适用于该灯光类型的属性写明原因。
  - `gameobject_find`：未知 layer / 组件与非法正则不再静默放宽结果或以 INTERNAL 异常逃逸。
  - `script_create`：已知模板名忽略大小写与空格；无法识别的裸模板名在创建任何目录或文件之前返回 `SEMANTIC_INVALID`；含代码的文本仍作为字面模板。
  - `script_append`：带命名空间的文件默认插入到最后一个类内（词法扫描跳过字符串、字符、注释与预处理指令，有疑问时回到旧落点）；`atLine` 等于行数时追加；响应报告 `insertedAtLine` / `insertionScope`。
  - `component_remove(_batch)`：执行体补上 `RequireComponent` 依赖检查（按可赋值类型判断，第二个实例仍能满足依赖时放行）；批量版可选 `componentIndex`，删除前整体预检、有阻塞则一个都不删，错误带 `requiredBy`；`WorkflowManager.DeleteSceneObject` 在物体仍存在时报告失败。
  - 布尔严格词表：`ConvertValue`、序列化属性与 prefab 写入不再把无法识别的值当作 false；未知 AnimationCurve preset 报错，接受 JSON 曲线；`scriptableobject_set_batch` 逐键失败而不是抛异常。
  - 序列化枚举数字：0..n-1 仍按成员索引（与成员值不同时给警告），接受成员值、-1 与已声明的位，拒绝未声明的位；`prefab_set_property` 共用同一规则。
  - `camera_set_transform` / `camera_look_at`：改用 5 参 `SceneView.LookAt`，`instant` 终于生效，并读回 `pivot` / `rotation` / `size` / `orthographic`（instant 时附 `cameraPosition`，否则 `animating`）。
  - `batch_query_*` 的 `queryJson` 全面校验（JSON 格式、未知键、namePattern、tag、layer、componentType；`active:false` 隐含 includeInactive）；`batch_preview_rename` 在发令牌之前校验 mode 与输入；正则匹配 1 秒超时。
- **写后读回补齐（round5）** — 场景类：`material_set_texture` / `_texture_offset` / `_texture_scale` 对 shader 未声明的属性报错（原来静默不写），这三个及 `_keyword` / `_shader` / `_render_queue` / `_gi_flags` 读回实际状态并带 `materialPath`；`gameobject_set_parent(_batch)` 在调用前识别嵌套 Prefab 实例里的资源成员（返回结构化错误，而不是 Unity 打出 LogError 后报成功；用户后加的 added GameObject override 仍可移动），调用后核对实际父物体并读回 `parentPath` / `position` / `localPosition`；`gameobject_set_active(_batch)` 增加 `activeInHierarchy`；`gameobject_set_layer_batch` / `gameobject_set_tag_batch` 读回层名与 tag；`camera_set_culling_mask` 读回 `cullingMask` 与 `layers`；`physics_set_material` 读回解析后的资源路径与碰撞体类型；`ui_add_outline` 拒绝未知 `effectType` 并读回效果颜色与距离；`ui_set_anchor` / `ui_set_rect` 按 InvariantCulture 格式化向量。数据类：`prefab_set_property`（重读 `valueSet`、`valueRequested`、解析后的组件与属性）、`prefab_instantiate_batch`（世界坐标 `position` + `localPosition`，原子执行，先解析父物体）、`component_set_enabled`、`component_remove(_batch)` 的 `remainingOfType`、`component_copy`（解析后的名称与 `pasted`）、`prefab_create`（实际保存路径、`connected`，自动补 `.prefab`）、`prefab_create_variant`（`isVariant`）。正常路径不加字段，只标例外（`readBack:false`、`xxxRequested`）；`Outputs` 只增不删。
- **工作流快照与撤销缺口（round5）** — `material_set_int` / `_vector` / `_texture_offset` / `_texture_scale` / `_keyword` / `_render_queue` / `_gi_flags` 与 `prefab_revert_overrides` 补上 `TracksWorkflow`（原来拍了快照却不进工作流），v1 `/skills/meta` 的 `workflowTrackedSkills` 相应增加；`component_copy` 补上 Undo、快照与 `MutatesScene`；`component_set_enabled` 补上快照。
- **长轮询被域重载打断时回空 200（round5）** — `GET /jobs/{id}?wait=` 在等待前预设 `503` + `Retry-After: 2`（JSON 内容类型），只有写出真正的答复时才恢复原头，因此域重载中途打断响应时，连接以可重试的 503 关闭，而不是 `200` + `Content-Length: 0`（curl 不会重试后者，"一条命令等完编译"因此偶发失效）；中止路径的日志由 Error 降为 Verbose。
- **recommend 排序与未知选择器键（round3）** — `/skills/recommend` 加入停用词、整词匹配的操作 / 名称打分、组件类型提示与通用 `component_*` 规则，离线金标 rank@3 由 73% 升到 89%；`/skills` 与 `/skills/schema` 遇到形似技能选择器的未知键（`skill`、`skills`、`name`、`id` 等）返回 400 `UNKNOWN_PARAM` 并指向 `names=` / `q=`，不再静默返回约 707 KB 的完整清单。
- **执行、校验与批量可靠性（round4）** — 缺少可选包在校验 / dryRun 阶段就返回 `MISSING_PACKAGE`；执行失败时返回与 dryRun 相同的完整报告（全部 `validation` 分桶与参数表）；批量内与跨 `/skills/batch` dryRun 步骤支持前向父引用，创建前先解析父物体（不留孤儿），原子批量报告已回滚的项，未知的批量项字段给出警告；`script_create` 的 dryRun 不再承诺一个实际会被拒绝的覆盖；Python `create_script()` 等待编译作业；`workflow_plan` 接受前序步骤创建的物体；ProBuilder 文档示例与 `briefHint` 修正。
- **元数据一致性（round5）** — `RequiresInput` 死项（`model_get_mesh_info` 的 `gameObject|assetPath`）补为分组键并加守卫；33 个 URP 家族 `#if` 存根与真实分支对齐（此前全部缺 `RequiresPackages`，没装 URP 时校验阶段报不出 `MISSING_PACKAGE`），并加源码级一致性测试；文档参数表的类型与必填比对对表格格式启用，共处理 26 处差异（有的改文档，有的按代码实际要求补必填校验）；保留参数（`verbose` / 分页键）在 dryRun 中与执行同样校验类型；`semanticErrors` 同时输出 `field` 与 `parameter`。按代码实际要求补齐必填：`animator_add_state` / `animator_add_transition`（另补路径校验与工作流快照）、`material_create.name`、`smart_reference_bind.targetName`、`asset_import`、`asset_set_labels`、`scriptableobject_set_batch`、`scriptableobject_set_serialized_property_batch`、`shader_set_global_keyword`、`terrain_set_heights_batch`；`script_replace` 省略 `replace` 时按空串处理（原来在 `isRegex=true` 下抛异常）；`ui_create_batch` 未知 `type` 改为结构化错误；3 处 Outputs 与实际返回对齐（`asset_refresh`、`component_set_property`，以及 `batch_validate_scene_objects` 的幽灵键 `issues`）。

- **Windows beta 回归修正** — 材质创建与复制的父目录处理改用现有跨平台 helper，修复 `Path.GetDirectoryName` 返回反斜杠后按 `/` 拆分、未创建父目录导致 `CreateAsset` 失败的问题；本地 Git 自更新的克隆目录名沿用平台路径比较规则，避免 Windows 大小写变体在 Git 不可用时误入 ZIP 更新轨。405 响应保留 Bash/Git Bash 的 `details.curl`，新增带 UTF-8 charset 和 PowerShell 单引号转义的 `details.powershell`；`suggestedFixes[0].reason` 只重复 curl，不把两条命令都塞进去。Git 候选路径测试按宿主平台验证，并补齐 Windows 的超时、取消、stdin EOF 测试；Python 检查测试为子进程输出和捕获解码显式指定 UTF-8，避免默认 GBK 管道编码报错。

- **CI 在全部 6 个版本上都会红（round6，两处）** — (1) round5 新增的测试夹具程序集 `UnitySkills.Tests.Fixtures` 是运行时程序集，两个 RequireComponent 探针用了 `BoxCollider` / `Collider`；CI 的测试工程 manifest 不列任何内置模块，运行时程序集拿不到 Physics 模块，`error CS1069` 让 batchmode 在跑任何测试之前就中止。探针改用夹具自带的要求目标类型（`RequiredBaseProbe` / `RequiredLeafProbe`），断言逐条保留。(2) 7 个相机读回测试（需要 Scene View）和 1 个 dryRun 策略测试（需要 REST 服务）在 batchmode 下是"不确定"，Unity `-runTests` 因此以退出码 2 结束（实测：只跑这组相机测试退出码 2，只跑被 Ignore 的测试退出码 0），CI 会判失败；这些前置条件改为 `Assert.Ignore`，普通编辑器里照常运行。与 CI 同款 manifest 的 2022.3 / 6000.3 干净工程本地复现并验证：0 失败、退出码 0。
- **2022 首次导入会改写 18 个手写 `.meta`（round6）** — 这些 `.meta` 只有 `fileFormatVersion` 和 `guid` 两行、没有结尾换行；2022.3 首次导入把它们改写成完整的 `MonoImporter` 形式（GUID 不变），git 克隆安装随之变脏，本地 git 自更新会以 `DirtyWorktree` 拒绝。改为提交 Unity 自己写出的形式。
- **跑测试会清空用户的 allowlist（round6）** — 5 个调用 `SkillsModeManager.ResetForTests()` 的测试类里有 3 个只还原模式键（`AddressablesSkillsTests` 什么都不还原），而 `CompleteTestPreferenceRecovery` 只清除恢复记录，所以跑完 EditMode 后用户的 allowlist 变空（实测 `["create_cube"]` → `[]`）。新增 `ModePreferenceSnapshot`，五个偏好键全存全还原并重载缓存。
- **装了 NGO、但关闭了内置 2D 物理 / 物理 / 动画模块的工程里整个包编译失败（round6）** — NGO 只在对应内置模块启用时才编译 `NetworkRigidbody2D` / `NetworkRigidbody` / `NetworkAnimator`（它自己的 `COM_UNITY_MODULES_*` 版本定义），`NetcodeSkills` 却无条件引用这三个类型，缺模块时 `error CS0246` 让 UnitySkills 的全部技能都不可用。`UnitySkills.Editor.asmdef` 加上同样的三个版本定义；缺模块时 `netcode_add_network_rigidbody`（2D / 3D）与 `netcode_add_network_animator` 返回 `MISSING_PACKAGE` 并写明要启用的内置模块。在装有 NGO 2.13.3、不含 2D 物理模块的 6000.3 干净工程里复现（11 个编译错误）并验证修复（UnitySkills 0 错误）。
- **长尾模块的静默降级（round6）** — 以下调用原来"什么都没做、做错了或写完再崩"却报成功，改为在第一次写入前返回结构化错误（`SEMANTIC_INVALID`，附合法值或最接近的名称），或如实报告：
  - `terrain_paint_texture`：负数 `layerIndex` 原来能通过范围检查，把刷子范围内各层权重写坏后在读层名时抛 `IndexOutOfRangeException`；现在写入前拒绝。
  - `console_get_logs` / `debug_get_logs`：认不出的 `type` 原来分别放宽成全部类型、收窄成只有 Error（`debug_get_logs` 的类型匹配还区分大小写，`warning` 读不到警告）；现在大小写不敏感地识别 All/Error/Warning/Log，一个都不含的值被拒绝；`console_get_logs` 捕获模式同样按此过滤。
  - `smart_scene_query`：拼错的 `propertyName`、列表外的 `op`、对非数值成员或非数值 `value` 用 `>`/`<`/`>=`/`<=`、对 bool 用 `==`/`!=` 以外的比较，原来都静默匹配不到任何对象（`count: 0`，与"没有对象满足条件"无法区分；bool 分支还把 `>` 当成 `!=`）；现在逐一拒绝，拼错的成员名附最接近的建议。
  - `uitk_create_from_template`：未知 `template` 原来写出通用模板、响应还回显写错的名字；现在列出 10 个合法模板并拒绝，不建文件。
  - `test_smoke_skills`：解析不了的 `category` 原来跳过过滤、冒烟测试全部技能；现在拒绝。
  - `cleaner_find_duplicates`：读不了、算不了哈希的文件原来从结果里消失；现在列在新增的 `skipped`（路径与原因）里。
  - `debug_check_compilation`：原来只有 `isCompiling` / `isUpdating`，编译失败后两者都是 false，读起来像编译成功（旧程序集照跑）；新增 `lastCompilation`（`succeeded`、`errorCount`、`finishedAtUtc`、前 5 条错误），本会话还没有编译完成时为 null。
  - `sprite_set_import_settings`：非法的 `pivotX` / `pivotY` 原来在导入器已被修改之后才抛异常，只给其中一个时被静默忽略；现在两者必须同时给出且都是数字，写入前校验。
  - `project_add_tag`：直接取 `TagManager.asset` 加载结果的第一个元素，改用已有的判空辅助函数。
  - XR（`xr_add_grab_interactable` / `xr_configure_interaction_layers`）：格式错误的 `attachTransformOffset` 原来整段跳过自定义挂点、未知 `movementType` 被静默丢弃；未定义的交互层名原来得到掩码 0（Nothing），纯数字的层掩码从未走到整数分支；现在都在写入前拒绝或按整数处理，写入失败报错；`attachTransformOffset` 按不变区域性解析。
  - YooAsset（`yooasset_list_report_bundles` / `yooasset_list_report_assets`）：解析不了的 `filterEncrypted` 原来静默不过滤，未知 `sortBy` 退回默认排序；现在拒绝并给合法值。
  - QFramework：设置还原回调原来丢弃反射写入的结果、无条件报还原成功（UIKit 设置、ResKit 选项、编辑器语言）；`qframework_set_uikit_settings` / `qframework_set_reskit_build_options` / `qframework_set_editor_locale` 写入失败或该版本缺少对应成员时原来仍列为已修改；现在如实报告，`qframework_set_editor_locale` 返回读回的值。
  - `ApplyShaderStripping`（图形设置的工作流还原器）：三个剥离字段任一找不到时原来仍报还原成功；现在要么全部还原，要么失败。
- **二次审计发现的静默降级（round6）** — 对 18 个文件逐个技能复查后修复，均在第一次写入之前拒绝，或如实报告实际结果：
  - `decal_set_properties`：在 2022.3 / URP 14 上 `renderingLayerMask` 从来没有写进去过（URP 14 的序列化字段叫 `m_DecalLayerMask`，技能写的是 `m_RenderingLayerMask`），读回也恒为 0；改用公开属性，两个 URP 版本都能写入并读回。`scaleMode` 原来接受没有对应成员的数字（如 "99"）；所有参数改为先全部校验再写入，非法值不再留下改了一半的投影器。
  - Cinemachine：`cinemachine_set_brain` / `cinemachine_set_blend` / `cinemachine_sequencer_add_instruction` / `cinemachine_configure_camera_manager` 拼错的混合样式原来被静默改成 `Cut`（枚举的零值成员，响应还回显写错的名字），拼错的 `updateMethod` / `blendUpdateMethod` 被丢弃；`cinemachine_create_freelook` / `cinemachine_create_state_driven_camera` / `cinemachine_configure_camera_manager` 找不到的跟随、注视或动画目标原来被跳过；`cinemachine_configure_camera_manager` 中目标不具备的管理器类型的参数原来被忽略；`cinemachine_configure_body` / `cinemachine_configure_aim` 一项都没写入时原来报成功；`cinemachine_configure_extension` 找不到的 `extensionName` 原来退回第一个扩展，写入失败的设置不留痕迹（新增 `warnings`）；`cinemachine_set_vcam_property` 经过只读结构体属性的点路径原来只改了一个副本却报成功。
  - `scene_create` / `scene_save` / `scene_unload` / `scene_set_active`：原来丢弃 `SaveScene` / `CloseScene` / `SetActiveScene` 的返回值，写不进只读目录时照样报成功（`scene_unload` 还会连带丢掉未保存的修改）；现在报错，保存失败时场景保持加载。
  - `scene_spatial_query` 解析不了的 `componentFilter` 原来被当作不过滤；`scene_find_objects` 未定义的 tag 原来得到 `count: 0`（Unity 只在控制台报错）、未知组件类型报成"找不到目标"；现在都以 `SEMANTIC_INVALID` 拒绝。
  - `scriptableobject_set` 对只读属性原来什么都不写却报成功；`scriptableobject_import_json` 找不到文件、`scriptableobject_export_json` 目标目录不存在原来以 INTERNAL 异常结束（导出现在与其他写入技能一样先建目录）。
  - `ui_create_image` / `ui_create_rawimage` 解析不了的 `spritePath` / `texturePath` 原来建出空的 Image / RawImage 并报成功（必要时还先建 Canvas），`animator_add_state` 解析不了的 `clipPath` 原来加了一个没有动作的状态；现在都在创建任何东西之前拒绝。
  - `package_install_cinemachine`：2、3 以外的 `version` 原来被归到 CM2 或 CM3 照装；现在拒绝。
  - HybridCLR：三个工作流还原器（设置、生成的源文件、DLL 文件集）原来吞掉失败、无条件报还原成功；备份时复制失败的文件原来不被跟踪，撤销时会被当成"操作新增的文件"删掉；现在如实报告还原失败并保留该文件。`hybridclr_settings_set` 中当前版本不存在的字段原来只在控制台警告，现在列在新增的 `unsupportedFields`，全部不支持时报错。
  - DOTween：`dotween_generate_*_script` 的 `ease` 原来只检查是否形如标识符（`Ease.Foobar` 写进脚本后编译失败，含点或空格的值被静默换成 OutQuad），现在按 DOTween 的 `Ease` 成员校验（忽略大小写，写出正确的大小写）；`dotween_pro_add_animation` 等写入 `duration` / `delay` / `loops` 等字段失败原来被忽略，现在撤回组件并报错；`dotween_pro_copy_animation` 复制失败的字段列在新增的 `skippedFields`。
  - `behavior_blackboard_set`（`graphAssetPath`）：重新烘焙运行时黑板的步骤失败原来被忽略，现在响应带 `warning`。
  - Netcode：`netcode_configure_manager` 的非法 `networkTopology` 原来在其他字段写入之后才被拒绝，工作流快照也在写入之后才拍（撤销恢复不了旧配置）；现在先校验、先快照。`netcode_component_controller_configure` 的 `OnValidate` 展开失败原来只写在控制台，现在响应带 `warning`。
  - `urp_set_asset_settings`：8 个设置写的是私有序列化字段（URP 14 / 17 上都存在），某个字段改名后原来会被静默跳过；现在缺字段时整次不写并报错。
- **可选包实测发现的三处缺陷（round6）** — (1) `xr_configure_interaction_layers` 从来没有写进过掩码：`InteractionLayerMask` 只能经隐式转换运算符从 int 转换，反射助手用的 `Convert.ChangeType` 抛异常，写入被丢弃（round6 之前报成功，第一次修复后报错）；现在匹配 `op_Implicit`，层名与整数掩码都能写入并读回（XRI 2.6.5 与 3.6.1 实测）。(2) 没有 HybridCLR 设置文件的工程里，切换过场景后 `hybridclr_settings_set` 以 INTERNAL 结束：被卸载的设置对象仍由 `LoadOrCreate` 的 `s_Instance ?? CreateInstance()` 返回，Undo 拒收，`Save()` 也静默不写；现在丢弃失效引用、重建实例。(3) Behavior 未安装时的错误声明了路由不认识的 `PACKAGE_NOT_INSTALLED`（靠消息文本才被归为 `MISSING_PACKAGE`），改为直接声明 `MISSING_PACKAGE`。
- **Python CLI `--batch` 读不了带 BOM 的文件（round6）** — Windows PowerShell 5.1 的 `Set-Content -Encoding UTF8` 会写 BOM，`json.load` 直接拒绝；现在按 `utf-8-sig` 读取。

### Changed

- **根 `SKILL.md`（round4 重写，round5 定稿）** — round4 围绕短路径重写：路由（执行 / 指导 / 顾问）、写请求带 `expectProject` / `expectInstance`、精确调用形状速查表、一次发现调用（`recommend … topN=3&wire=v2`、多意图、`names=`）、精确的 dryRun 规则、以写后读回为准、`/jobs/<id>?wait=90` 等编译；移出的内容进入新的 `references/protocol-discovery.md`。round5 定稿为 8189 字节（LF 归一化，8192 硬红线）：`/health` 改为会话开始时探测一次，与第一个请求写在同一条 shell 命令里、不往里加其他调用；第一个请求若是 `auto` 模式下须先经用户确认的改动（≥5 个物体的批量、prefab apply、场景级、覆盖资源或不可逆），则先单独探测；此后只在写被拒、409、503 / 连接被拒或模式行为异常时再探，字段列表加 `dryRunPolicy`（`references/protocol-operating-mode.md` 的 Boot Handshake 同步改写）；速查表下写明按 `name` 或精确的 `path` / `instanceId` 定位、不必先发查找调用（名字不对时调用失败并返回候选）；错误表去掉 405 行（响应自带 `details.curl` 与 `suggestedFixes`，完整说明在 `references/protocol-error-codes.md`）；dryRun 段补一句：处于 `dryRunPolicy` 之下时用返回的 `?dryRunToken=` 执行；速查表去掉 Edit 标签列（调用行与 "(dryRun first)" 标注全部保留）；读回段写明自己写了 `.cs` 之后调用的 `asset_refresh` 在 `compileTriggered:true` 时同样返回 `waitUrl`；"dryRun 通过才建脚本 → 等编译 → 在一个 batch 里挂组件并设值"写成一条 shell 命令，dryRun 的输出直接交给 `grep -q`、不进上下文，两次调用共用一个请求体变量（原来单独的等待命令并入其中）；更宽视图的四个端点与体积、域重载的括注、与 dryRun 段重复的 "Exact shapes" 句删去，前两项原文都在 references 中；速查示例省去与 `-d` 重复的 `-X POST`，读回段的示例压缩。frontmatter 的 `compatibility` 保留。
- **四个试点模块文档拆分与字节预算（round4）** — `gameobject` / `component` / `batch` / `script` 拆成入口 + 每个技能一个 `reference/<skill>.md`，内容不删；入口字节预算写进测试（gameobject 5120 / component 6208 / batch 8448 / script 5184 字节，LF 归一化，含 frontmatter）。新增 `DocExampleValidationTests`：用路由器自己的参数校验检查所有文档调用示例的技能名、参数名与批量项字段。
- **对技能发 GET 返回 405（round4）** — `GET /skill/<name>` 不再执行，返回 405 `METHOD_NOT_ALLOWED` 并在 `details.curl` 给出改写好的 POST（查询参数移入 JSON 请求体，`mode` / `wire` / `expect*` 等请求级键留在 URL）。
- **共用辅助函数（round5）** — `SkillParamUtil.TryParseBoolText`、`SkillsCommon.DefinedLayerNames` / `IsTagDefined` / `ClosestMatch`（从 `BatchExecutor.SuggestField` 抽出）、`AsyncJobService.BuildWaitUrl`（从 `ScriptSkills` 迁入，格式不变）；除上文的材质保存路径外行为不变。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `2.9.0`。受支持版本表（.github/SECURITY.md）同步到 2.9.x。

- **Addressables 技能声明依赖包（round6）** — `addressables_group_list` / `addressables_group_create` / `addressables_group_add_entry` / `addressables_group_delete` / `addressables_profile_get` / `addressables_profile_set` / `addressables_build` 补上 `RequiresPackages = com.unity.addressables`（schema 的 `requiresPackages` 随之出现），与其他按 UPM 检测的模块一致：dryRun、`/plan` 能提前报出缺包，`/skills/recommend` 在没装包时把它们标为不可用并排到后面，写入类技能在执行前被拒；只读技能照常运行并自己报告缺包。`addressables_check_installed` 不声明——它就是没装包时也要回答的探针。
- **git 自更新层只经 `LocalSelfUpdateService` 访问（round6）** — `Editor/Versioning/` 以外最后一处直接引用 `LocalGitSync` 的地方（`SelfUpdateFeedback` 取短 SHA 与列表上限）改为经服务转发；UI 可用的面只剩 `Check` / `Start`、这两个转发和 `LocalUpdate*` 结果类型。行为不变。
- **三个核心类拆成分部类文件（round6）** — `SkillsHttpServer`（14 个文件）、`SkillRouter`（11 个）、`SkillPlanningService`（12 个）按职责拆分，最大文件从 5,938 行降到 1,081 行；纯搬移，不改任何成员体，带初始化器的静态字段与静态构造函数留在主文件。单技能与批量两个端点共用一份请求级查询键列表和一个 `?dryRun=` 解析；保活间隔与请求超时这两个跨线程缓存加了内存屏障。响应逐字节不变（固定请求语料 32 条比对）。

### 评测与验证

- **round4 评测（token 结论的唯一出处）** — 候选 `40db5857`（含 round3 改动）+ round4 文档对比 2.8.4（`c479dd0c`），Sonnet 5（`claude-sonnet-5`）无头 `claude -p`，每单元 5 对：design_qa 以外的 16 个单元（8 个任务 × 冷 / 热）processed tokens 全部稳定下降，合并 0.32 倍（95% CI 0.29–0.36），没有墙钟或回合回归，这 80 对全部通过。登记判定仍记为 FAIL：三条不通过都在 design_qa，事后的标签交换诊断把它们归因于评测提示词里的文档路径标签（标签效应 p=0.0010，内容效应 p=1.0），round5 协议已把路径中性化。round5 的改动（上文所有标注 round5 的条目与根文档定稿）不在这次评测范围内。
- **round5 评测（对照 round4 候选）** — Sonnet 5 无头 `claude -p`，评测协议、登记修订与原始数据为本地记录，未随仓库发布；574 次运行，1 次环境故障（API 重试过多）已按规则重跑。判据改为"先质量"：先看通过数，通过数相同才比成本。结果：**质量零下降**（20 个单元通过数全部相同），**token 持平**（合并 0.98 [0.93, 1.02]），脚本类与单对象编辑有收益（`script_file_refresh` 0.77、`script_attach` 0.80/0.88、`move_object` 0.84）。登记判定为**不通过**，原因只有三个单元的墙钟稳定回归；已定位到根文档一句"把 /health 和第一个调用写在同一条命令里"诱导被测方组合多调用命令并塞进多余的查找（两臂服务端调用耗时实测一致，行为无差异），改写该句并在速查表写明"不用先查对象"后，定向复筛通过；随后为修正版跑的完整评测（220 次）里三处墙钟回归全部消失，质量仍零下降、token 合并 0.97，但单对象编辑（`move_object`/热会话）因新措辞让被测方单独先探一次 `/health` 而多出一个回合（token 1.56），登记判定仍为不通过（事后核对发现宿主 `result.usage` 在少数运行里漏计一次调用，574 次里 8 次，其中就有这个单元的一次对照运行；按与逐条消息用量一致的 `modelUsage` 更正后该单元为 1.48 [0.87, 2.52]，不再是稳定回归，这次完整评测读为通过；登记判定按原样保留）——"开局探一次 `/health`"相对 round4 本身就有一个回合的成本，只有随首条请求写在同一条命令里、且明确不加其他调用才能抵消。按这一思路改写的第三版措辞已写入根文档（`auto` 须先确认的改动之前仍单独探查），并在单实例上做了 10 次轻量复核（描述性，不作判定）：全部通过，单对象编辑回到 2 个回合（token 30.6K，round4 30.0K，上一版 62.7K），没有再出现组合多调用或多余查找；多步批量任务里被测方仍常单独探查，调用数与上一版相同。随后试过把根文档再压 586 字节（只删维护者信息与重复内容，不改任何规则），同一实例上与未压缩版交替配对复核时，压缩版给 `gameobject_set_transform` 臆造了 `space` 参数（两次复核合计 6 次里 2 次；未压缩版 8 次、此前各版 40 次均为 0），已按事先定的规则回退，根文档维持 8189 字节。round4 的 0.32 倍结论不受影响：round5 的价值在精度与正确性，不在继续压 token。
- **集成验证（round5）** — 两个 Unity 版本（6000.3.9f1 / 2022.3.62f2）编译 0 错；全量 EditMode 1477/1479（2 跳过）；v1 契约对比 round4：805 个技能无增减，参数零删零增，Outputs 只增（21 个技能），只有登记过的纠正性变化（5 个参数改为必填、8 个技能补 `tracksWorkflow`、`component_copy` 补 `mutatesScene`）；只读 `/skillcheck` 审计计数全部同步、结构检查干净；`check_locales`（1127 键三语对齐）、`check_meta_files`（280 个 GUID 唯一）、版本锚点与 frontmatter 检查通过；活体检查：一次调用移动物体并带回世界 / 局部坐标、显式写错属性零写入、未知 layer 报错、同批前向父引用、Agent 自写脚本经 `asset_refresh` 一条命令等完编译（重载期间 503 + 重试）。
- **假绿防护（round6）** — 模块文档里级别写错的技能标题（`####` / `##`）会让那一节脱离一致性比对，现在直接报错；必填参数源码扫描改用显式的未匹配清单（原来允许静默漏掉 10% 的技能）；Outputs 契约、写入标记、必填参数扫描器各补一个反例夹具；`check_meta_files.py` / `check_locales.py` 扫到的文件少于 git 跟踪的同类文件时失败，并新增 `.github/scripts/tests/`；README / AGENTS.md / 根文档里引用的技能总数与分类表由测试与注册表逐项核对；dryRun / plan 的授权预览与真实执行在 3 个画像 × 3 个模式 × allowlist 有无 × 3 类技能上逐例一致。
- **可选包真实路径测试（round6）** — 新增 `Tests/Editor/OptionalPackages/`：URP / Decal / Volume / PostProcess / Cinemachine（CM2 与 CM3）/ Timeline / Netcode / Addressables / HybridCLR / Behavior / DOTween Pro / PrimeTween / YooAsset / XR（XRI 2 与 3）/ ProBuilder（5 与 6）/ QFramework 共 87 个测试，每个模块覆盖创建、带读回的修改与查询，并在真实包上验证 round6 的修复；没装包的工程按探针技能声明的依赖整类忽略。两个一次性工程实测：6000.3 装齐注册表与 OpenUPM 包 80 个通过，2022.3（CM2 / XRI 2 / ProBuilder 5 / URP 14 / QFramework）52 个通过，均 0 失败、退出码 0；本地闸门按模块检查"实际通过"的下限，忽略一整类不再算绿。新增只能手动触发的 `.github/workflows/optional-packages.yml` 与 `nunit_floors.py`（尚未在 CI 实跑）。装齐全部可选包时，3 个"找缺包技能来测"的测试原来以"不确定"结束、让 Unity 退出码为 2，改为忽略。
- **Windows 就绪的本地部分（round6）** — 带 UTF-8 BOM 的请求体（单次与批量）经实测照常解析，固定请求语料新增两条 BOM 请求锁住该行为；`DocExampleValidationTests` 能读 PowerShell `Invoke-RestMethod ... -Body` 的请求体、反引号续行与 `\"` 转义的 `curl.exe` 请求体，`references/windows.md` 的示例与其他文档一样逐条校验（注入错误键可被检出）。
- **自更新隔离守卫（round6）** — `SelfUpdateBoundaryTests` 扫描 Editor 源码（带覆盖下限与反例）：`Editor/Versioning/` 以外出现 `LocalGitSync` / `GitCliRunner`、或 UI 调用未登记的 `LocalSelfUpdateService` 成员即失败。
- **Windows beta 实机回归（2026-09-28）** — Windows Editor / Unity 2022.3.48f1c1 / URP 14.0.11，8090 本地包工程：修正后完整 EditMode **1602 项，1521 通过、0 失败、81 跳过、0 不确定**；两轮修改均编译成功并完成 domain reload。修正前已复现 Git 候选路径测试失败，以及材质创建、复制的父目录错误。清除外部 `PYTHONUTF8` / `PYTHONIOENCODING` 后 Python 检查测试 **24/24**；405 返回的 PowerShell 命令在 Windows PowerShell 5.1 实际调用成功。保留 Bash 命令和 Unix 进程测试分支；本轮未实跑 macOS、Unity 6，也未补 Windows junction 实测，跳过项不计为通过。
- **发布前完整 CI 矩阵（2026-10-04）** — round6 之后首次跑完整 6 版本矩阵，暴露 4 个只在 CI 环境出现的问题，均只改测试：6000.5 上测试程序集一处 `EditorUtility.InstanceIDToObject` 已升为 error 级 obsolete、整个测试程序集编不过，改经 `UnityObjectIdUtility.EntityIdToObject`；一个批量 `$ref` 测试引用 `$0.instanceId`，而 6000.4+ 按设计只回 `entityId`（`instanceId` 为 0），改用 `$0.entityId`；5 个用 chmod 制造"不可写 / 不可读"的测试在 game-ci 容器里以 root 运行时无法制造拒绝，现在先探测 chmod 能否真的拒绝本进程、不能则忽略；Outputs 契约测试在 CI runner 上耗时 166–193 秒、超出 NUnit 默认 180 秒，超时上调到 600 秒。

## [2.8.4] - 2026-09-19

> **面板拖窗卡顿收敛 + 设置抽屉开关修复 + Unity CLI 顾问文档对齐 beta.9 + 多实例连错防护** —— (1) 回应 #60 的 Windows 拖窗卡顿反馈：合并报告人的 PR #61——技能列表改为定高 `ListView` 虚拟化、拖窗期间轨道临时降级为减列切片，并把动画静默窗口与网格恢复解耦（根治 6000.x 双源重绘导致的轨道撕裂）；另把设置抽屉里两个错位的自绘开关换成标准 `Toggle`；(2) `unity-cli` 顾问文档从 `1.0.0-beta.5` 对齐到 `1.0.0-beta.9`，修正 beta6+ 下已经错误的"退出码 6 = 测试失败"表述，并把新出现的 `close` / `vcs` / `plugin` 等命令收进 DO NOT 清单。；(3) 多工程同开时的"连错编辑器"防护：每个 HTTP 响应带 `X-Unity-Instance` / `X-Unity-Project` 头，SKILL.md 首次握手要求核对 `projectName`，协议文档新增多实例选端口指引。

### Added

- **多实例身份标识：每个响应带 `X-Unity-Instance` / `X-Unity-Project` 头（`SkillsHttpServer`）** — 多个 Unity 工程同时开启 UnitySkills 时端口按启动先后占用（8090 起），端口号不等于工程身份；Python 客户端会按当前目录优先匹配 registry，但裸 `curl` 或记住的端口绕过 registry 后连错工程没有任何信号，技能响应体也不含工程名。现五条响应路径（即时 JSON、缓存 GET、`/health` 快路径、队列技能结果、`/events`）统一由 `AddInstanceHeaders` 附加两个头：值取自 `/health` 快照字段，HTTP 线程零 Unity API；产品名含非 ASCII 时对 `X-Unity-Project` 做百分号编码以满足头值约束。已在 6000.3.9f1 实机逐路径核对。
- **多实例引导文档** — 根 `SKILL.md` 首次握手第 1 步新增"确认 `projectName` 是正在编辑的工程，不匹配就固定 `--port`"（为守住 8192 字节红线同步压缩了若干措辞，现 8187 字节）；`references/protocol-operating-mode.md` 与 `SKILL_FULL.md` 的 Boot Handshake 新增 "Which Editor answered? (multi-instance)" 小节，写明客户端自动发现顺序与静默回退条件（cwd 不在任何已注册工程内时才会落到其他工程）、`--list-instances` / `--port` / `--version` 用法、裸 HTTP 应读 `~/.unity_skills/registry.json` 而非假设 8090、不匹配时停下报告而不是操作错误工程。
- **可选的 Agent 指令文件引导行（`AgentInstructionService`）** — 设置抽屉新增默认关闭的开关，开启后在安装 / 自动同步时向每个已安装 AI 工具的根指令文件追加一行"使用 Unity Skills"引导（Claude Code 的 `CLAUDE.md`，Codex / Antigravity / Cursor / OpenCode / Kimi Code 共用的 `AGENTS.md`，Antigravity 全局的 `GEMINI.md`）；开启立即应用到全部已安装工具，关闭则移除该行（文件无其他内容时整文件删除）。按整句精确匹配、不留标记注释，上下文 token 成本最小；预发布期的标记包裹写法仍可识别并自动迁移清理。新增 `AgentInstructionService`（358 行）与 280 行测试，三语文案齐备。

### Fixed

- **设置抽屉两个开关的白色滑块错位** — "接收版本更新提醒"与"记录执行数据"此前不是 `Toggle`，而是从顶栏照搬的自绘 `.server-switch` 容器（两层 `VisualElement` + `ClickEvent` 切换 `.on` 类），放进设置行后滑块跑到轨道右上角、溢出轨道边缘。现改为与"自动同步已安装的 AI 工具"、标签页显示等同类设置项一致的 `ui:Toggle`（`.setting-toggle`），控制器改用 `RegisterValueChangedCallback` 与 `SetValueWithoutNotify` 同步状态，行为不变；已在 6000.3.9f1 实机截图确认滑块居中。

- **Token 等级「全量」档横向拖窗卡顿（#60）** — 合并报告人的 PR #61，两项改动：(a) 技能列表此前在 `ScrollView` 内为 Full / Maximum 档全部 805 个技能建实体行（折叠的行只是 `display: none`），现改为 24 px 定高 `ListView`（`FixedHeight` 虚拟化）只物化视口内的行，分类折叠状态仍记在 `EditorPrefs`，拖窗时不再让数百个文本行重新过布局，搜索输入也不再每次按键重建全部行；(b) 轨道在 `GeometryChangedEvent` 连发期间改用按宽度缩放的 4–24 列切片（6 行保持不变，拖窗中冻结波形观感完整）并暂停 60 fps 动画。报告人在受影响机器（Windows 11 / 2022.3.62f3c1）上确认改善；维护者在 macOS / Windows 均未复现报告的卡顿，本轮实机验证为"不引入回归 + 视觉可接受"。本版本早些时候曾尝试把 288 个 Painter2D 切片改成两次 `MeshGenerationContext.Allocate` 顶点色网格（提交 `aaff17a9`），实机发现 6000.3/Metal 拖窗时轨道撕裂歪斜；逐组对照实验证明撕裂与绘制技术无关——6000.x 的延迟网格生成管线在"60 fps 动画重绘 × 拖窗重绘"双源并发时会产出半新半旧帧（逐格 Painter2D 同样中招，2022 同步生成无此问题；手拖停顿 >120 ms 或光标掠过轨道触发悬停动画都会制造双源）。因此绘制整体回到逐格 Painter2D 路径（网格不再有存在必要），并把动画与拖窗彻底解耦根治双源：48×6 全清网格仍在最后一次几何变更 120 ms 后恢复（几何驱动重绘，单路安全），被拖窗暂停的动画不再自动恢复（留待下次悬停/点击从冻结处继续），且最后一次几何变更后 300 ms 的静默期内 `PointerEnter` 悬停触发被屏蔽；另曾尝试在 400/800 ms 各补一次自愈重绘，实验证明补绘反而会重新"复活"管线交错留下的僵尸帧（旧 painter2D 节点被延迟管线按原形状重放，60 fps 动画重绘也盖不掉），故不做补绘——拖窗中的瞬态残帧随下一次几何变化自清。感谢 [@Yuyuyuxmy](https://github.com/Yuyuyuxmy)（#61）。

- **AI 工具自动同步不再让落后工程回写共享副本（`SkillInstallSyncService`）** — 全局作用域的副本（`~/.claude/skills/unity-skills` 等）被本机所有工程共享，此前版本门只看本工程 `Library/UnitySkills/install_sync.json` 的记录，仍在旧版本包上的工程一打开就会把另一工程已刷到新版本的副本覆盖回旧版本。现在安装时向 `scripts/agent_config.json` 写入 `version` 印记（旧副本回退解析 `scripts/unity_skills.py` 的 `__version__`），自动同步逐目标比较：副本 ≥ 本工程包版本即跳过（同版本免重拷、更新则不降级），仅副本更旧或版本不明时才刷新；副本更新而被跳过时 Console 打一行 Info 说明（三语跟随面板语言）。面板的 Update 按钮与自定义路径 Install 走同一规则：副本已是本版本或更新时弹提示并跳过（强制重装先卸载再安装），首次安装不受影响。新增 `SkillInstaller.CompareInstalledVersion` / `ReadInstalledVersion`、`ShouldRefreshTarget` 与 11 条用例，本地化新增 `dialog_info` / `agent_install_already_current` / `agent_install_newer_kept`（三语，字形已核图集）。

### Changed

- **Unity CLI 顾问文档对齐 `1.0.0-beta.9`（`skills/unity-cli/SKILL.md`、`references/protocol-unity-cli.md`）** — 校验基线由 beta.5 提升到 beta.9（beta.7 上线当日撤回、变更并入 beta.8）；§7 能力分支新增 beta6+ / beta8+ / beta9+ 三条，beta3–5 描述全部保留，语义变更处显式写双分支，旧二进制用户仍可对照使用；`--help` 仍是最终权威。新增 flag 与退出码均已用 beta.9 二进制的 `--help` 逐项核实；C# 侧 `UnityCliService` 只保存 `--version` 原文、不比较版本，无需改动。
- **测试退出码拆分** — beta6+ `unity test` 失败用例退出 `8`（`TESTS_FAILED`），`6` 仅表示"未得出结论"（编译错误 / 许可证 / 崩溃 `TEST_RUN_ERROR`、超时 `TEST_TIMED_OUT`）；§6 退出码表新增 `8` 行并改写 `6` / `7`（覆盖 `doctor --ci` 6/7、`projects verify` 6/0、beta9+ `open` 的 `OPEN_EDITOR_EXITED`），重试策略明确为"6/7 可有限重试、8 绝不重试"。
- **冷启动前置检查新增两条只读命令** — `doctor --ci --format json`（6 = 确定性阻塞、7 = 可重试）与 `projects verify --format json`（只检测不修复；`META_MISSING` / `GUID_DUPLICATE` 等错误级退出 6，警告退出 0），均无需 feature 开关、不修改工程；beta9+ `open` 在短观察窗内编辑器退出返回 6，观察窗外与旧版一律 0，`wait_for_health` 超时仍是真实信号。
- **测试与构建段补齐新参数** — `test --retries` / `--rerun-failed`（beta6+）与 `--affected --since`（beta9+，需先 `--affected-compare` 量漏检率）；`build --timeout` / `UNITY_BUILD_TIMEOUT`（超时退出 6，默认关闭、无人值守必设）、json/ndjson 心跳帧、`<output>.provenance.json` 构建溯源清单；新增环境变量 `UNITY_NO_CLI_INVOKED_TELEMETRY=1`。
- **DO NOT 清单扩充** — 新增 `projects create|new|clone|link|unlink|upgrade`（beta8+ 默认开云项目）、`templates`、`cloud` / `collab`、`unity vcs` 写操作（只读的 `status` / `diff` / `summarize` / `affected` / `conflicts` / `explain` / `providers` 除外）、`unity close` / `projects close`（不保存即退出，仅用户明确要求时可用且永不 `--force`）、`install-modules` / `editors upgrade` / `plugin install|remove|upgrade`；`unity upgrade` 更名 `self-update`；beta9+ 只读的 `unity skill show` 允许作为第二参考读取，`skill install` / `skill refresh` 仍禁止且不构成授权。
- **`agent.md` 改名为 `AGENTS.md`，重写为纯英文、面向 AI 的紧凑常驻上下文（约 3.2K token）** — 采用 Claude Code / Codex 通用的根指令文件名，让开发本项目的 Agent 自动加载；开头指向 `unity-skills~/SKILL.md` 作为协议权威来源，结尾登记四个自定义命令的文件路径供无 slash command 的 Agent 直接读取执行；模块计数表移出（README 保留，`/skillcheck` 步骤 4 范围同步收窄）；版本锚点行改为 `| Version | x.y.z |`；并入此前只存在于会话记忆里的硬约束（GET 也走主线程队列、无鉴权/通配 CORS 为有意设计、`EditorUiScheduler.RepeatSafe` 与 USS 主题令牌、图标不用 emoji、顶栏三条设计决定、启动只打一行 Info、字库增量补字入口与校验清单、UTF-8 BOM 与 `Producer:Betsy` 尾注、永不移动已发布 tag）。`check_project_version.py` / `/updateversion` / `/skillcheck` / CONTRIBUTING / SETUP_GUIDE×2 / `ClientProcessResolver` 注释中的引用同步改名；根目录新增 `CLAUDE.md` 指向 `AGENTS.md`（并将其移出 `.gitignore`）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `AGENTS.md` 同步提升到 `2.8.4`。

## [2.8.3] - 2026-09-08

> **Agent 身份可信归因 + 更新页本地化修复** —— 本版两大主题：(1) 服务端不再依赖 AI 工具是否"自报身份"，改由 TCP 源端口反查客户端进程并沿父进程链归因，裸 `curl` 调用现在也能正确记成 `ClaudeCode` / `Codex` / `Antigravity` 等，且审计日志与遥测首次带上 `agent` 字段；(2) 修复更新页与多处面板在切换语言后文案停留在旧语言的缺陷，并补齐字体图集缺失的 3 个汉字。

### Added

- **AI Agent 进程链身份识别** — 新增 `ClientProcessResolver`：以 TCP 源端口反查客户端 PID，再沿父进程链归因到真正的 AI 工具。采用**排除表**而非"已知 Agent 名单"——排除 shell、终端宿主、系统进程、`curl`/`wget`、`npm`/`npx`/`git`/`make`/`ssh` 等中间进程后，第一个未被排除的祖先即视为 Agent，因此 Augment 等新工具无需改代码即可被识别；显示名映射表仅用于规范化（`claude` → `ClaudeCode`、`agy` → `Antigravity`、`auggie` → `Augment` 等，同时覆盖 Gemini CLI / Aider / Amp / Goose / Droid / Qwen Code 的真实二进制名），未命中时回落为进程名首字母大写而非 `Unknown`。Node/Python 等解释器托管的 CLI 会转而解析命令行，能从 `node_modules/@anthropic-ai/claude-code/cli.js` 这类路径提取 scoped 包名。**端口→PID 及该 PID 的父 PID 在 accept 线程上同步完成**（实测 1–4 毫秒，仅零 fork 系统调用）——一次性的 `curl` 进程可能在毫秒级内就退出并被回收，此后其父链再也无从查起，因此这一步必须趁连接尚存时完成；余下的祖先链（shell、解释器、Agent 本体均为长命进程）仍交由后台线程遍历。三平台实现：macOS 直接调用 libproc/`sysctl`，Linux 纯 `/proc` 解析，Windows 走 `GetExtendedTcpTable` + Toolhelp32 + PEB 命令行读取；任一环节失败即静默降级回 User-Agent 判定。`X-Agent-Id` 显式请求头仍然优先并直接短路，Unity 自检探针单独记为 `UnitySelfTest`。开关经 `EditorPrefs` 按工程隔离，默认开启。已用真实的 Claude Code、Codex CLI 与 Antigravity CLI 三方实测验证归因正确。
- **审计日志与遥测记录 agent 字段** — `SkillsAuditLog` 的 `call` 事件（allowed / forbidden / restricted / surfaceExcluded 四种结果）新增 `agent` 字段，字段名与遥测逐字一致以便对照；审计日志窗口的记录行同步展示。身份经 ThreadStatic 请求上下文送达 `SkillRouter`，公开 API 签名不变；无法确定来源的事件（`mode_changed`、`allowlist_*`、`audit_cleared` 等）保持原样，不写入占位值。
- **字体图集增量补字工具** — 新增 `UISkillsFontIncrementalUpdater.AddMissingGlyphs`，在既有 FontAsset 上原地追加字形而不重建，避免全量重烤丢失历史字形；任一失败路径均还原 Static 模式且不落盘。
- **本地安装（ZIP 解压 / embedded 的 `file:` 引用）一键自更新** — 本地安装此前只能提示"请在 Package Manager 手动更新"，现与 git 安装一样支持编辑器内一键自更新：从 GitHub 归档 zip（`codeload.github.com/…/refs/tags/vX.Y.Z`）下载并解出 `SkillsForUnity` 子树到临时 staging 目录，校验 `package.json` 的 name/version 与 `Editor/`、`unity-skills~/` 目录齐备后，加锁重编译窗口做原子换目录并触发重编译；下载带可取消进度条，失败原因（网络 / 磁盘 / 校验 / 路径 / 取消）均本地化展示。**已验证**（2026-09-10，Unity 6000.3.9f1 / macOS）：以真实 v2.8.2 归档 zip 走完「解包 → 校验 → 换目录」全链路，临时目标目录内容正确替换、旧文件清除、无残留；`LocalSelfUpdateTests` 27/27，全量 EditMode 857/860（3 跳过，0 失败）。

### Fixed

- **更新页切换语言后文案不刷新** — 设置抽屉"包更新"行与顶部版本横幅此前把**已解析的**本地化文本当状态缓存，切换语言时不重新解析，导致状态行永久停留在执行检查时所用的语言（`RefreshLocalization` 甚至显式跳过了状态标签）。现改为存储本地化键与参数，四种状态（空闲 / 检查中 / 待更新 / 更新中）在任意时刻切换语言都会重新解析。同时修复：beta 更新目标因缓存已本地化字符串而拼出"更新到 latest beta"的混排；横幅在更新进行中切换语言会被版本提示覆盖掉进度文案；`PackageManagerHelper` 自产的两条英文提示（安装冲突、未知错误）直接透传到界面。
- **技能详情与 CLI 检测徽标切换语言后不刷新** — 技能详情面板的描述与风险标签仅在选中技能的那一刻解析，语言切换只重建了左侧列表；Unity CLI 页的检测徽标（检测中 / 已找到 / 未找到）仅在检测完成的一次性窗口内赋值，此后轮询提前返回导致语言切换永远刷不到，除非重新触发检测。两处均已拆出可重复调用的刷新方法，且不会清空用户正在编辑的参数框或已有结果。
- **字体图集缺失 3 个汉字** — 图集缺少 `佳` / `得` / `耗`，导致 Unity 2022（静态图集）下"Token 消耗等级"与窄面板提示缺字，Unity 6（动态字体）无此现象。图集已由 1013 字形增量补至 1016 字形，新增部分为严格超集，既有西里尔字形完好，三语文案现已零缺字。
- **字体烘焙器的字符收集范围与安全护栏** — `UISkillsFontAssetBaker.CollectUiCharacters()` 只扫描 `Editor/Skills/Localization.cs` 与 `Editor/UI/**`，而界面文案早已迁移至 `Editor/Locales/*.json`，等于完全漏掉真实文案来源；同时硬编码排除了 `耗`。现已修正扫描范围并移除该排除项，且 `Bake()` 在执行前会比对既有图集字符集，若本次收集结果不是其超集则直接抛出异常并列出将要丢失的字符，避免误调造成不可逆的字形损毁。
- **根 SKILL.md 字节预算测试在 Windows 检出下假红（#59）** — `RootSkillDoc_ShouldStayWithinByteBudget` 此前度量磁盘文件长度，而 Windows 上 Git 默认 `core.autocrlf=true` 会把 `PackageCache` 内的 92 个换行检出为 CRLF，同一份文档从 8185 字节膨胀到 8277 字节、超预算 85 字节，且用户无法自行修复（`PackageCache` 每次解析都会重生成）。现改为按 LF 归一化后的 UTF-8 字节数计量，各平台口径一致且与"上下文 token 成本"的本意相符；同时新增仓库根 `.gitattributes` 为 `.md/.cs/.py/.json/.uxml/.uss/.asmdef/.meta/.asset/.yml/.txt/.sh` 锁定 `eol=lf`，避免其他按字节或哈希度量文件的检查日后染上同样的平台依赖（仓库既有文件全为 LF，`git add --renormalize` 无变化）。**已验证**（2026-09-10，Unity 6000.3.9f1 / macOS）：把工作区 SKILL.md 转成 CRLF 后磁盘为 8277 字节、92 个 CR，与 issue 报告逐字一致，此时 `SkillDocumentationConsistencyTests` 9/9 通过；还原为 LF 后同样通过。
- **进程链归因把解释器脚本当成 Agent 身份** — 8090 真机复现三类错标：(1) `python3 -c "…"` / `node -e "…"` 的内联代码被当成脚本路径扫描，代码里出现的 URL 或 `sys.path` 目录变成了 agent 名（遥测中出现 `Debug_get_errors`、`Scripts`）；(2) macOS/Linux 把 argv 用空格拼接后再切分，带空格的路径（`/tmp/My Project/tool.py`）碎成两段，首段胜出得到 `My`；(3) 解释器跑的任意脚本名（`spaced tool.py` → `Spacedtool`）被当成最终身份，走到脚本就停，不再向上找真正启动它的 Claude Code。现在内联代码标志直接判为"无身份、继续上爬"；argv 拼接对含空白元素加引号，复用既有的引号感知分词器；脚本名只作为**候选**（`WalkChainCore` 返回 Confident / Tentative 两档），走链继续寻找可信祖先——node_modules 包、`bin/` 目录下的已安装入口（npm 全局链接、pip console script）、显示名映射命中或普通非排除进程——找不到时才回落到脚本名，且候选身份只钉在叶子 pid 上、不回填到 shell 等中间祖先，避免同一 shell 后续的 curl 被贴上脚本名。同时 `Path.GetFileNameWithoutExtension` 换成手写截取（Windows/Mono 下 token 含 `<>|"` 会抛异常并让整次同步归因放弃），`language_server_` 改为前缀排除以覆盖 Codeium 语言服务器的 macOS/Linux 变体。**已验证**（2026-09-10，8090 真机）：四种调用方式（带空格路径脚本、`python3 -c`、裸 `curl`、显式请求头）以 6 秒间隔稀疏单发 8 次，遥测 8/8 归因 `ClaudeCode`（含 ms=0 的瞬时技能）；强制重编译后冷缓存的首个裸 `curl` 请求，遥测与控制台行同为 `ClaudeCode`；`ClientProcessResolverTests` 172/172，全量 EditMode 831/833（2 跳过，0 失败）。
- **显式 `X-Agent-Id` 与进程链解析的拼写不统一** — 请求头送 `claude-code` 时原样记账，而进程链解析出的是 `ClaudeCode`，同一 agent 在控制台与 `/analytics` 里分成两行。现在显式请求头先经显示名映射折叠（`claude-code` / `claude` → `ClaudeCode`、`agy` → `Antigravity` 等），未命中映射的自定义 id 原样保留。

### Changed

- **遥测与审计改为落盘时绑定 agent** — 两者此前在入队时就将整行 JSON 拼定并近乎立即落盘，而技能执行通常只需 1–9 毫秒，远快于任何进程解析，导致 agent 字段被过早写死。现改为入队时仅记录源端口与兜底身份，行内容在延迟约 200 毫秒的落盘阶段构建并在此刻完成身份绑定；`FlushSync` 等需要立即落盘的读取路径不受延迟影响，也绝不等待解析结果。
- **启动日志精简** — 正常启动/域重载从 7 行降到 1 行：`REST Server started at http://localhost:8090/ · 805 skills · <InstanceId>`。`Discovered N skills`、`[Self-Test] Starting`、两条 `[Self-Test] … -> OK`、`Auto-starting server (…)` 降为 Verbose；`[SafetyNet] … attempting recovery` 不再出现——编辑器启动与域重载都会常规经过这条兜底路径，它不是异常恢复，现改为 Verbose 级的 `[SafetyNet] Starting server (…)`。删除自检里的 8090–8100 端口预扫描及其 `Occupied ports` 警告（对本实例无意义，且每次启动串行探测 10 个端口各 500ms）；改为在 `Start()` 首选端口被占、自动回退成功时打一条 Warning `Port 8090 is in use, started on 8091 instead`（此前该情况只有 Verbose）。自检失败的 Warning、固定端口失败的 Error 保持不变，所有降级内容在 Verbose 级别仍可见。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.8.3`。

### 已验证范围与已知限制

- **三平台进程链识别均已真机验证** — macOS 与 Windows 已分别在真实 Claude Code / Codex / Antigravity 下实测归因正确（Windows 真机暴露并修复了 Toolhelp32 ANSI 入口把进程名读成 `"e"`、Codex 的 `codex-command-runner.exe` 随 curl 一同退出导致父链断裂两处问题）；Linux 走纯 `/proc` 解析，逻辑经审查，读取失败同样静默降级回 User-Agent 判定，不会比旧版更差。
- **重编译后的首个请求也能正确归因** — 祖先链在 accept 线程同步捕获并就地遍历，域重载清空缓存后的首个请求，控制台行、审计与遥测均已实测为真实 agent。
- **审计日志的 `agent` 字段仅对新记录生效** — 本版之前写入的历史 `call` 记录没有该字段，也不会被回填占位值。
- **Windows 上陈旧 ppid 被复用的概率性误归因** — Toolhelp32 不校验 ppid 是否仍指向原进程，父链穿过 explorer.exe 后若其早已退出的父 pid 被无关进程复用，可能把该进程名当成 agent；概率极低，属平台固有限制。

## [2.8.2] - 2026-09-08

> **面板一键更新 + DontDestroyOnLoad 层级全链路可见** —— 本版两大升级：(1) 设置抽屉新增"检查更新"按钮，两步交互（先查再更），确认后在编辑器内直接完成包更新，无需打开 Package Manager；(2) `DontDestroyOnLoad` 伪场景（Play 模式）的对象此前对所有层级/查找类技能不可见，现统一接入查找器枚举，层级树、文本树、场景上下文导出与组件读写全链路覆盖；(3) 修复设置开关白色圆点垂直偏下的样式问题。

### Added

- **设置页"检查更新"按钮（两步交互）** — 设置抽屉 Runtime 区新增"包更新"行：点击后强制检查更新（跳过 24 小时成功缓存、失败冷却与"忽略此版本"标记）；发现新版本时按钮变为"更新到 vX.Y.Z"，再点一次即通过 `UnityEditor.PackageManager.Client.Add` 切到对应 git 引用并自动重编译生效。更新目标跟随安装来源分支：读工程 `Packages/manifest.json` 的原始依赖 URL 判定——稳定版安装更新到 GitHub 最新稳定 Release 的 tag，`#beta` 安装通过 `commits/beta` 的最新 SHA 与安装 revision 比对后更新到 beta 分支最新；本地（`file:` / embedded）安装提示不支持自动更新。三语文案齐备且未引入字库外汉字。更新横幅同步新增"直接更新"按钮，一键更到横幅所示稳定版，无需进入二级页面；本地安装下该按钮不显示。
- **DontDestroyOnLoad 伪场景全链路可见（Play 模式）** — `GameObjectFinder` 新增 `GetDontDestroyOnLoadRoots()`（`SceneManager.sceneCount`/`GetSceneAt` 从不列出该伪场景，改为 `FindHelper.FindAll` 按场景名过滤无父对象）并接入统一根枚举，按 name/path/tag/component 的查找、建议列表与组件列表/属性读写对 DDOL 对象全部生效；`scene_get_hierarchy` 追加 DDOL 根节点子树且层级节点新增 `scene` 字段标记归属场景；`scene_get_loaded` 追加 `{name:"DontDestroyOnLoad", isPseudoScene:true}` 伪场景条目；`hierarchy_describe` 输出独立 DDOL 区段；`scene_context` / `scene_export_report` 的遍历与 `scene_summarize` 的根对象计数口径对齐（此前计数含 DDOL 但遍历漏掉它们）。`scene_unload` / `scene_set_active` 有意不涉及（该伪场景不可卸载/激活）。

### Changed

- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.8.2`。

### Fixed

- **设置开关白色圆点垂直偏下** — `.server-switch` 与通用蓝色 toggle 组的 knob/checkmark 由手工 `margin-top: 1px` 对齐改为轨道 `align-items: center` flex 居中，消除 18px 轨道内高（16px 可用）手工 margin 取整造成的视觉偏移。

## [2.8.1] - 2026-09-06

> **元数据真实性 + Token Level 修正 + 客户端与面板小修** —— 本版为补丁级维护：(1) 对全部技能做了一次"实现写了什么、元数据就声明什么"的系统性核对——194 个记录 Undo / Workflow 快照或写盘的技能补齐 `MutatesScene` / `MutatesAssets`，并新增守卫测试防止再漂移；(2) 修复 2.8.0 引入的 Token Level 截断阈值未随档位变化的缺陷，并把当前 Token Level 设置暴露到 `/health`；(3) Python 客户端三处真实 bug（Unity 6 小版本匹配、job_logs 走重路径、`find_skills` 够不到文档默认起点）与两个新封装；(4) `RequiresInput` 声明与真实参数对齐——98 个技能的空 body 从 dryRun 报 `valid:true` 改为前置拒绝，另 32 个批量技能的令牌改为真实参数 `items`；(5) 面板切档清选中、昨日 UI 提交残留清理、内联样式收敛到 USS class，以及 CI 本地化检查的假绿盲区。

### Added

- **`/health` 暴露 Token Level 设置** — 新增 `summaryAutoTruncate`、`summaryPageSize`、`tokenLevel`（`minimal` / `standard` / `full` / `maximum` / `custom`）三个字段，紧邻 `surfaceProfile`；此前调用方只能从响应里的 `isTruncated` 事后反推。设置变化即时刷新快照。`references/protocol-operating-mode.md` 新增 Token Level 一节，给出四档预设与 (SurfaceProfile, SummaryAutoTruncate, SummaryPageSize) 的精确映射及分页方式。
- **Python 客户端新封装** — `get_meta(force_refresh=False)`（`GET /skills/meta`，会话内实例级缓存）与 `execute_batch(steps, dry_run, continue_on_error, diff, mode)`（`POST /skills/batch`，body / query 键严格按服务端接受集合发送，不会触发 `UNKNOWN_PARAM`）；`find_skills` 新增 `include_schema` / `wire` 参数，可直达根 SKILL.md 的默认起点 `recommend?intent=…&includeSchema=true`。CLI 新增 `--meta`、`--batch FILE`、`--batch-mode`、`--diff`。
- **守卫测试** — `SkillsRecordingUndoOrSnapshots_DeclareMutatesSceneOrAssets`（源码扫描：调用 Undo / WorkflowManager / AssetDatabase 写入的技能必须声明 `MutatesScene` 或 `MutatesAssets`，7 个有据豁免内联注明）、`RequiresInput_SingleTokensNameARealParameterOrGroupKey`（每个单词令牌必须是真实参数名或已登记的组键，仅 `selection` / `selectedGameObjects` 两个 Editor 选中态令牌带注释豁免）、截断阈值两条端到端用例；`SkillsNeedingAnArgument_DeclareItAndRefuseAnEmptyBodyBeforeExecuting` 用例扩充。`EditorUndoRedoTests` / `NewCapabilitiesTests` / `SkillRouterExecuteEndToEndTests` 三个测试类在 SetUp 钉 Full 档并于 TearDown 还原——此前在 guide / noSceneAuthoring 档的机器上跑会因 `gameobject_create` 被档位收回而误红。

### Changed

- **194 个技能补齐 `MutatesScene` / `MutatesAssets` 声明（行为变更）** — 对 838 条 `[UnitySkill]` 声明做字符串/注释感知的源码扫描，201 个候选逐一读实现后修正 194 个（28 个文件）：GameObject / Camera / Cinemachine / Component / Light / NavMesh / ProBuilder / Sample / Smart / UI / XR 等场景对象操作标 `MutatesScene`；Terrain（TerrainData 为磁盘资产）/ Timeline / Animator / Audio / Physics / Prefab / ScriptableObject / Shader / Graphics / Project / Debug 等写 `.asset` / ProjectSettings 的操作标 `MutatesAssets`；`terrain_create`、`timeline_create`、`timeline_add_animation_track` 两者皆标。全部 `_batch` 变体与单体同步。影响：`?wire=v2` 的 `flags` 不再漏报；noSceneAuthoring 档新增隐藏 `validate_fix_missing_scripts`（其余受影响分类原本已整体隐藏）。7 个豁免：`console_set_pause_on_error` / `_collapse` / `_clear_on_play`（只写 Console 窗口标志位）、`qframework_set_reskit_build_options` / `_set_editor_locale`（QFramework 自家 EditorPrefs）、`workflow_snapshot_object` / `_created`（只记录不修改）。
- **98 个技能改为前置拒绝空 body（行为变更）** — 24 个 `RequiresInput` 语义定位令牌（`vcam` / `terrain` / `director` / `prefabInstance` / `animatorController` / `audioAsset` 等）此前既未登记为组键、字面量也对不上真实参数名，dryRun 空 body 一律回 `valid:true`；另有 66 个技能需要参数却完全未声明 `RequiresInput`（Cinemachine create_* ×7、Shader ×7、UIToolkit ×7、YooAsset ×16、Netcode ×5、Test ×3 等）。现统一在 dryRun / 执行前返回 `MISSING_PARAM` / `SEMANTIC_INVALID`：`vcam` / `prefabInstance` / `terrain` / `director` 复用既有 `gameObject` 组，`camera` / `source` / `sequencer` / `splineContainer` 登记为新组，Cinemachine 双定位符技能改为逐技能复合键（避免误拒只传 `vcamName` 的合法调用），`animatorController→controllerPath`、`audioAsset→assetPath`、`physicMaterial→materialPath`、`scenePath→sceneName`、`track→trackName` 等改为真实参数名；`selection` / `selectedGameObjects`（Editor 当前选中对象，非请求参数）改为专用语义检查。`cinemachine_impulse_generate` 的可空参数补默认值以停止 schema 误报。文档：Timeline 模块 `trackName` / `bindingObjectName` 的 Required 列改为 Yes。
- **32 个批量技能的 `RequiresInput` 改为真实参数 `items`** — `component_add_batch` 等此前沿用单体的 `gameObject` 令牌，而批量方法唯一参数是 `items`；改后 schema `required` 与 dryRun 对齐，`BatchExecutor` 既有的空 `items` 拒绝行为不变，只传 `items` 的合法调用不受影响。
- **URP 家族无 URP stub 的 `MutatesScene` / `MutatesAssets` 与真实现对齐** — Decal ×5、PostProcess ×8、URP ×4、Volume ×7 的 stub 声明补齐同名真实现已有的标志，无 URP 工程（含干净 CI）下元数据与有 URP 时逐字一致；否则新守卫测试在 CI 清洁工程必红。
- **面板：切换 Surface Profile / Token Level 后清除失效选中** — 被新档位隐藏的技能不再残留在详情栏并显示 Run 按钮（服务端本就会拒绝，此处消除误导）；普通搜索过滤不受影响。
- **面板：C# 内联样式收敛到 USS class** — 新增 `.is-hidden` 工具类与 `UiVisibility.SetVisible/IsVisible` 扩展，约 34 处 `style.display` / 固定布局常量改为 class 切换或共享 class（`.built-row`、`.built-card`、`.pending-row__*`、`.allowlist-row` 等），约 9 处与 USS 重复的死写入直接删除；UXML 中内联 `display:none` 统一迁为 `is-hidden`，避免内联样式压过 class。保留 13 处真正运行时计算的写入（字体资产、Tab 宽度、数据驱动 flexGrow、运行时贴图）与 4 处两阶段滑入动画。
- **面板：昨日 topbar 提交残留清理** — 删除已成空操作的 `ApplySettingsIcon`（齿轮已是 UXML 矢量几何）；`narrow_screen_tip` 的 💡 运行时剥离死代码移除；窄屏下权限徽章为右上角齿轮让位的 `margin-right` 改为 `--topbar-settings-reserve` USS 变量并双向注释。
- **删除 27 个无引用本地化键（三语同步，1086 → 1059）** — 旧 CLI 抽屉 / 服务器状态 / 技能测试 UI 的遗物（`execute_skill`、`stop_server`、`tab_permissions`、`skills_tag_async` 等）；`start_server`、`surface_profile`、`surface_profile_hidden_count_fmt` 因测试直接引用而保留。
- **`PlayCaptureService` 参数校验先于编辑器忙检查** — `durationSeconds` / `maxErrors` 越界现在在 Play Mode / 编译中 / 已有任务检查之前就返回，不再因编辑器繁忙而延迟暴露请求本身的错误。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.8.1`。

### Fixed

- **Token Level 自动截断阈值未随档位变化** — `SkillRouter` 的触发条件硬编码"超过 10 项"，而 2.8.0 已把页大小做成 Minimal=5 / Standard=10 / Full=20：Minimal 档下 6–10 项数组原样全返（最省 token 的档位恰好失效），Full 档下 11–20 项被包上 `isTruncated` 元数据却一项未少。现阈值与 `SummaryPageSize` 同源。
- **Python `_version_matches` 丢弃 Unity 6 小版本** — `set_unity_version("6.2")` 此前等同于"任意 6000.x"，多实例场景会静默路由到 6000.1 项目；现仅裸 `"6"` 通配，`"6.N"` 精确到 `6000.N.` 前缀。
- **Python `get_job_logs` 走主线程重路径** — 改为服务端既有的轻量 `GET /jobs/{id}/logs?limit=N`，与 `get_job` / `get_job_progress` 一致；`skills/batch/SKILL.md` 的 `job_logs` 节补上轻路由交叉引用。
- **7 个导入设置技能的 `RequiresInput` 幽灵令牌** — `texture_/model_/audio_{set,get}_import_settings` 声明的 `textureAsset` / `modelAsset` / `audioAsset` 既非真实参数也非组键，空 body 的 dryRun 报 `valid:true`；统一改为真实参数 `assetPath`。
- **`check_locales.py` 假绿盲区** — 旧正则只匹配 `Get("k")` 单参字面量，三元表达式 `Get(c ? "a" : "b")`、格式化重载 `Get("k", args)` 与 `TryGet` / `Has` 全部漏检，键被改名后 CI 依旧通过；改为括号平衡的参数提取，现识别 352 处引用并在 CI 日志打印覆盖数。
- **`Localization.cs` 直调 `Debug.LogError`** — 改走 `SkillsLogger.LogError`，符合日志硬约束。
- **`docs/SETUP_GUIDE(_CN).md` 过期** — 指定版本安装示例从 `#v1.6.8` 更新到当前版本；模块计数英文 "48 + 23"、中文 "49 + 20" 均改为 54 REST + 28 advisory = 82、805 技能。

## [2.8.0] - 2026-08-30

> **JSON 本地化解耦 + 多 Tab 窗口与 Tab 可见性配置 + Token 级别过滤** —— 本版三大核心升级：(1) 将原 `Localization.cs` 内庞大的硬编码多语言字典解耦迁移为独立的外部 JSON 资源体系（`Locales/en.json`、`zh-CN.json`、`ru.json`，1086 词条 100% 对齐），显著缩减代码体积与编译内存开销，并新增 CI 本地化检查工具；(2) UnitySkills 窗口全面升级多 Tab 架构，新增 Tab 可见性配置（`TabVisibilitySettings`）与 Unity CLI Tab 集成；(3) 新增 Skills Token Level（Compact / Normal / Verbose）档位与 UI 滑块组件，支持快速调节与过滤技能载荷，优化 AI 上下文消耗；(4) package.json 显式声明 `com.unity.test-framework` 依赖，修复无头 CI 环境测试程序集编译。

### Added

- **JSON 多语言本地化体系与 CI 校验** — 新增 `SkillsForUnity/Editor/Locales/` 目录（`en.json`, `zh-CN.json`, `ru.json`，各 1086 词条完整对齐），重构 `Localization.cs` 为轻量化 JSON 运行时加载器；新增 `.github/scripts/check_locales.py` CI 检查工具与 `SkillsLocalizationTests` 自动化测试。
- **UnitySkills 窗口多 Tab 架构与 Tab 可见性设置** — 新增 `TabVisibilitySettings` 配置与持久化机制，支持自定义控制各功能 Tab（Unity CLI、Settings 等）的展示与隐藏；新增 `UnityCliTabController` 与 `UnityCliTab.uxml` 面板集成；新增 `UnitySkillsWindowTabTests` 单元测试。
- **Skills Token Level 载荷过滤机制** — 新增 `SkillsTokenLevel` 枚举与 `TokenLevelSliderWidget` 滑块控件，支持按 Token 预算过滤技能元数据与 schema 输出；新增 `SkillsTokenLevelTests` 测试用例。

### Changed

- **`Localization.cs` 架构精简** — 移除近 3,800 行硬编码字典，改由 JSON 驱动，大幅降低编辑器内存占用与启动编译耗时。
- **UI 控制器体验重构** — 优化 `SettingsDrawerController`、`SkillsTabController`、`PendingApprovalBannerController`、`AIConfigTabController` 与 `UnityCliWindow` 的交互与状态同步。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.8.0`。受支持版本表（.github/SECURITY.md）同步到 2.8.x。

### Fixed

- **测试程序集依赖缺失** — 在 `package.json` 中补齐 `"com.unity.test-framework": "1.1.33"` 依赖，修复无头模式与纯 UPM 导入下的单元测试编译与运行问题。

## [2.7.1] - 2026-08-29

> **QFramework 支持 + 全仓注释英化** —— 本版两件事：(1) 新增对 [QFramework](https://github.com/liangxiegame/QFramework)（凉鞋的 Unity 框架，MIT）的双轨支持——20 个 REST 技能（`qframework` 模块）与一套源码锚定的架构设计指导（`qframework-design` advisory 模块，8 份中文文档）。QFramework 没有 UPM 包，只能以 unitypackage 或单文件形式装进 `Assets/`，因此检测完全走反射锚类型：未安装时零编译期影响、不报错，除 `qframework_get_status` 外统一返回 `MISSING_PACKAGE`；技能总数 785 → **805**，分类 53 → 54，模块文档 80 → 82（54 REST + 28 advisory）。(2) 把仓库源码注释的语言从中文切换为英文（144 个文件、约 5,420 行），并同步 `CONTRIBUTING.md` 与 `agent.md` 的注释语言规范。全部改动经无头编译（0 error / 41 既有 warning）与 641 项 EditMode 测试（0 失败）验证。

### Added

- **QFramework REST 模块（20 个技能）** — 架构层代码生成（Architecture / System / Model / Command / Utility / Query，含 batch 变体，同名文件拒绝覆盖）、ViewController 绑定代码生成、UIKit 面板代码生成、UIKit 项目设置读写、ResKit 的 AssetBundle 标记（幂等封装，含 batch）与标记列表、ResKit 构建选项（SimulationMode / append-hash / auto-generate-class）、AssetBundle 构建与清理、架构实现类扫描（`IArchitecture` / `ISystem` / `IModel` / `ICommand` / `IQuery` / `IController`）、QFramework 内置 API 文档特性查询、LocaleKit 编辑器语言与语言定义配置。
- **`qframework-design` advisory 模块（8 份中文文档）** — 四层架构职责与通用规则、CQRS 与 BindableProperty、事件工具三选一与两套 IOC 容器辨析、CodeGenKit + UIKit 工作流、ResKit 资源方案、ActionKit + SingletonKit + AudioKit、数据结构类 Kit。每条规则锚定 QFramework 源码或官方 Doc.md 行号，并标注了官方教程尚未同步的破坏性变更（`RegisterSystem` / `RegisterModel` / `RegisterUtility` 自 2026-08-12 起返回注册实例而非 void）。
- **`SkillCategory.QFramework` 与 60 条三语技能描述词条** — 新分类登记后 `GET /skills/schema?category=QFramework` 自动生效。

### Changed

- **源码注释语言切换为英文** — 144 个文件约 5,420 行中文注释译为英文，仅保留 7 行确有必要的中文（逐字引用中文界面文案、上游第三方中文提示串、中文关键词映射表键名）。字符串字面量中的中文属产品输出，未改动；受字体图集扫描的 `Editor/UI/**` 与 `Localization.cs` 非 ASCII 字符净减 1392、新增 0，满足"只减不增"约束。
- **注释语言规范入册** — `.github/CONTRIBUTING.md` 的 C# 与 Python 两条 Code Style 条款改为英文注释并写明例外；`agent.md` 新增「注释语言」一节，说明该规范只约束注释、不涉及字符串字面量，并记录字体图集扫描的例外。
- **13 处硬编码中文 API 响应文案改为英文** — 覆盖 Cinemachine 缺包与 Splines 版本提示、包安装/移除的瞬时不可用提示、Timeline 路径语义校验提示、测试脚本创建提示；与同一响应对象里既有的英文字段保持一致。三语 `L(en, zh, ru)` 本地化变体、中文意图映射字典与错误分类器关键词属功能数据，未改动。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.7.1`。

### Fixed

- **`MODE_RESTRICTED` 的 Dialog 通道 hint 中英混杂并泄露内部代号** — 发给 AI 调用方的提示原文夹带中文与内部设计代号「v1.9 方案 B」，已改写为与相邻 Panel 通道一致的纯英文表述。
- **`.github/CONTRIBUTING.md` 功能模块计数漂移** — 该处长期写作 55，与其余全部锚点的 54 不一致，已修正。
- **`skills/cinemachine/SKILL.md` 引用的错误文案失准** — 文档举例引用的缺包提示仍是旧的中文原文，已同步为现行英文文案。

## [2.7.0] - 2026-08-23

> **载荷 v2 与三档 Surface Profile + 全 785 技能真机彻查修复** —— 本版分三部分：(1) 交互载荷体系升级（裸 `/skills` 默认精简目录、`?wire=v2` 紧凑格式、新增会话常量端点 `/skills/meta`、三档 Surface Profile 场景免打扰）；(2) 对抗复审修复轮（枚举静默、面板部分写入、档位绕行等 3 个 P0 + 8 个 P1）；(3) 对全部 785 个技能（含 Cinemachine/YooAsset/Netcode/XR/HybridCLR/ProBuilder/ShaderGraph 等可选包）逐一真机实测后统一修复约 40 个"声称成功但无效果 / 静默无操作 / 误导性错误"类缺陷。新增技能 `light_get_properties`，技能总数 784 → **785**。发布前最后一轮把此前只能验证"缺包/未配置时优雅报错"的两组可选包技能升级为真装真测：DOTween Pro 1.0.381（21 技能）与已初始化的 Addressables 4.0.1（8 技能）在活编辑器逐技能实测并修复所有新发现缺陷；785 技能全量冒烟 0 失败，双版本（6000.3 / 2022.3）EditMode 全量回归 0 失败。

### Added

- **`GET /skills/meta` 会话常量端点** — 把跨响应恒定的 envelope 常量（defaults、categories、reservedBodyParameters 等）抽到一个逐字节稳定、三档 Surface Profile 下完全相同的独立端点，减少每次目录/schema 响应的重复负载。
- **`?wire=v2` 紧凑响应格式** — 用 true-only 的 `flags` 数组替代 6 个恒常布尔字段、`riskLevel` 仅在非 low 时出现、`supportsDryRun` 仅在 false 时出现、省略 null 值、附带自描述 `defaults` 块。full 目录 675KB → 487KB（-28%），scoped -52~59%。合法请求的 v1 响应逐字节不变。
- **三档 Surface Profile（full / guide / noSceneAuthoring）** — EditorPrefs 持久化的技能可见面控制，`SURFACE_EXCLUDED` 错误码不可被 Bypass / Allowlist / 一次性授权绕过；面板设置页新增三语下拉。
- **`light_get_properties`** — `light_get_info` 的只读别名，输出含颜色 alpha 通道；灯光属性首次可通过 `light_*` 命名读取（此前仅 `light_set_*`）。
- **`camera_set_properties` 的 `bgA`、`light_set_properties` 的 `a`（背景色 / 灯光色 alpha 通道）** — 成功响应新增 `applied` / `skipped` 数组，逐参数回报实际生效项。
- **`component_set_property` 支持 JSON 对象形式的向量/颜色值**（`{"x":1,"y":2,"z":3}` / `{"r":1,"g":0,"b":0,"a":1}`），与逗号分隔字符串并存。
- **载荷契约与 Surface Profile 的 CI 红线测试** — 新增约 190 条 EditMode 测试（载荷字节预算、v1/v2 等价、档位隐藏集、枚举拒绝、元数据行为级断言等），双版本（Unity 6000.3 / 2022.3）全绿。
- **DOTween Pro 真机批次的 50 条 EditMode 回归（14 个测试方法，全部不需要装 DOTween）** — 索引权威序（用 BoxCollider 立同型夹具，断言"回报的序号即 `GetComponents` 中的位置"）、越域数值与省略载荷经 router 的真实拒答码、`unsupported` 反馈（用形状与 1.0.381 一致的替身 settings 对象，含"有容量字段"的对照组）、枚举词表与可写字段名、生成脚本的 using 与死字段、以及 `HasColor` 相对 `HasProperty` 的类型判别力（拿 stock shader 的 float 属性验证，不需要造 shader 资产也不依赖控制台断言）。
- **dryRun 预览新增 `longRunning` 字段** — 预演响应标注该操作预计是否长耗时，便于调用方决定是否走异步 job 路径。
- **内置 CJK 字体图集预烤 13 个当前未引用字形（预留）** — 为后续新增中文界面文案预留字形余量，降低新增文案触发面板掉字的概率。
- **AI 工具安装自动更新（`SkillInstallSyncService`）** — 包版本变化后的首次编辑器加载自动把**已安装**的 AI 工具 SKILL.md 副本刷新到新版本，无需再到面板手动点安装：版本门记录存 `Library/UnitySkills/install_sync.json`（项目级，双开不互踩），仅同步检测为已安装的目标、从不自动新装（12 个目标 = 6 工具 × 项目/全局），复用 SkillInstaller 既有检测与安装逻辑，覆盖语义与手动安装一致（本地修改会被替换，文档已注明），单目标失败跳过不中断且不写记录留待下次重试，batchmode 跳过、零弹窗。设置抽屉新增"AI 工具"组开关（默认开，三语文案经字体图集字形核验），新增 `SkillInstallSyncTests` 18 条用例。同步完成/跳过/失败的 Console 日志文案跟随面板语言（英/中/俄），文案内联在服务内而不进 `Localization.cs`——Console 走 Unity 内置字体，不占用面板字体图集。
- **Addressables 模块文档（`skills/addressables/SKILL.md`）** — 8 个 REST 技能（group CRUD / entry / profile / build）此前全仓零文档；现补齐端点定义、Guardrails（group_create 撞名自动改名须用返回的 `groupName`、add_entry 是移动非复制、build 同步阻塞主线程、全模块不入 workflow 撤销、缺包与缺 settings 两类前置错误）与主索引条目。模块文档 79 → **80**（53 REST + 27 advisory），相关计数与"55 个 `*Skills.cs` / 53 个 `SkillCategory`"口径说明已同步 agent.md / README / 根 SKILL.md（8,185 B，红线 8,192 内）。

### Changed

- **裸 `GET /skills` 默认返回精简目录（brief）** — 从默认返回完整 manifest 改为精简目录，完整版通过 `?full=1` 获取。避免 agent 无意拉取约 675KB 载荷打爆上下文窗口。
- **`/health` 响应形状变更** — 新增 `surfaceProfile` / `surfaceProfileHint`；`guideMode` 语义收窄为 profile 别名；移除 `guideModeHint`。
- **`job_status` / `job_wait` 默认不再内联 `details`（作业全量结果）** — 改为返回 `resultAvailable` + `resultHint` 指向该 kind 的专属结果技能；传 `includeDetails=true` 恢复旧行为。轮询期间单次响应从数十 KB 降至约 0.5 KB。
- **`POST /skills/batch` 参数严格化** — body 顶层未知键、query 未知键（含 `?runAsync`）从静默忽略改为返回 `UNKNOWN_PARAM`；body 级 `dryRun` / `mode` 现在真正生效（此前被静默忽略、导致以为在预演却实际执行）；`continueOnError` 接受字符串 `"true"`/`"false"`，其他类型返回 `TYPE_MISMATCH`。
- **`?category=` / `?operation=` 非法值返回 `SEMANTIC_INVALID` + 合法值清单** — 此前静默返回空结果集，无法与"该分类确实为空"区分；非法值也不再铸造缓存条目。
- **技能元数据真实性清扫（约 60 个技能）** — 修正 `mutatesScene` / `mutatesAssets` / `tracksWorkflow` / `riskLevel` 声明使其与实现的实际行为一致（含全部 `X_batch` 批量变体、材质/导入器/UI Toolkit 写盘技能、event_* / undo 系 / navmesh_bake 等）。这会影响 `?wire=v2` 的 `flags` 输出与 noSceneAuthoring 档的隐藏集合，并修正链式事务回滚的可靠性上报。
- **`GET /skills/recommend` 排序意图对齐** — 纯读意图给只读技能加权、纯写意图降权、示例（Sample）分类在无关键词时降权、未安装可选包降权；每项调整在结果 `matchedOn` 中可审计。
- **裸 `?full` / `?brief` / `?summary`（不带 `=1`）现等效 `=1`；`?category=`、`?operation=`、`?summary=`、`?brief=`、`?includeSchema=`、`?readonly=` 等全部已识别的过滤/开关键传空值现统一返回 400 + `validValues`** — 此前裸标志与空值参数的处理不一致，容易被误判为已生效或已匹配到某个分类。
- **`RequiresInput` 组校验覆盖面扩大** — 约 121 个技能在收到空 body 时的错误码由 `TARGET_NOT_FOUND`（纠错建议 `find_and_retry`）改为 `SEMANTIC_INVALID`（`fix_and_retry`）：缺参数属于语义错误而非"目标未找到"，纠错建议随之从"换目标重试"变为"补齐参数重试"。
- **约 40 处"假成功 / 静默无操作"契约收紧（真机彻查修复，行为变更）** — 大量此前"参数非法或前置不满足却返回 success:true"的技能改为返回结构化错误。涉及：枚举/范围零校验（`camera_set_culling_mask` 非法层名、`urp_set_asset_settings` 的 msaaSampleCount、`physics_set_layer_collision` 越界层号与负半径、`texture_set_platform_settings` 非法平台、`ui_add_mask`/`ui_distribute_selected`/`postprocess_set_depth_of_field`/`postprocess_set_tonemapping`/`shader_create_urp` 非法枚举等）；存在性校验（`animator_set_parameter`/`animator_play` 不存在的参数/状态、`asset_duplicate`/`cinemachine_set_targets` 找不到目标时不再静默清空或伪造成功）；只读资产写入（`model_set_*` 对 Packages/ 下资产不再编造成功）；类型不兼容（`smart_reference_bind` 不再静默清空不兼容的数组字段）。
- **12 个"需要参数却不声明 `RequiresInput`"的技能改为前置拒绝空 body（行为变更）** — `batch_replace_material`（materialPath）、`batch_set_render_layer`（layer）、`behavior_blackboard_list`（graphAssetPath 或 GameObject 定位符）、`decal_get_info`、`find_objects_by_name`（nameContains 或 name）、`netcode_get_network_object_info`、`netcode_list_network_prefabs`（listPath）、`script_find_in_file`（pattern）、`shader_find`（searchName）、`smart_scene_query`（componentName + propertyName）、`yooasset_get_build_settings`（packageName）、`yooasset_runtime_get_validation_result`（jobId）。这些参数都是"无 CLR 默认值的引用类型"，`IsParameterRequired` 一律判为可选，于是 schema 标 `required:false`、dryRun 对空 body 回 `valid:true`，失败只在执行之后才出现；现在改为 `MISSING_PARAM` / `SEMANTIC_INVALID` 前置拒绝。其中两个真正"或组"的技能用 `A|B` 令牌并同步登记组映射（`nameContains|name`、`gameObject|graphAssetPath`），令牌里只写技能真实接受的参数名，不会误拒合法的单侧写法。
- **`prefab_set_property` 的写入失败文案区分"类型不支持"与"值无法解析"** — 旧文案一律是 `Failed to set value ...`（未分类 `SKILL_ERROR` + `abort`，读起来像是值写错了）。现按序列化类型是否被支持分别返回 `Unsupported serialized property type ...`（附支持类型清单并指向 `assetReferencePath`）或 `Invalid value ...`，两者都是 `SEMANTIC_INVALID` + `fix_and_retry`；解析器抛出的异常也收敛为同一条值错误而非裸异常。
- **DOTween Pro 系数值 setter 的域校验、必填语义与 `applied` 回显（行为变更，真机 DOTween Pro 1.0.381 实测）** — 此前 `dotween_pro_set_duration` 收 `-1`、`dotween_pro_set_loops` 收 `-7`（DOTween 只认 `-1`=无限）、`dotween_pro_stagger_animations` 收负 `baseDelay` 都照写不误，响应还是裸 `{"success":true}`，调用方无从察觉。现在：`duration > 0`、`loops` 仅接受 `-1` 或 `>= 1`、`baseDelay`/`staggerDelay`/`delay` 不接受负值，一律 `SEMANTIC_INVALID` + `fix_and_retry` + `validValues`；三个 setter 的成功响应改为带 `applied` 数组并回显从组件读回的实际值（对齐 `camera_set_properties` / `light_set_properties` 的模式）。同时修掉三处"省略即静默改写"：`duration` 与 `loops` 改为可空并分别登记 `RequiresInput` 的 `duration` / `loops|loopType` 令牌（省略 `duration` 曾因 C# 默认值把动画悄悄重置为 1 秒，只想改 `loopType` 时 `loops` 会被重置为 1，两者现在 schema 即标必填、dryRun 就拒），`dotween_pro_set_animation_field` 的 `fieldValue` 改为必填（省略曾把目标字段清空还报成功，显式传 `""` 仍可主动清空）。
- **DOTween Pro 的枚举错误统一为 `SEMANTIC_INVALID` + `validValues`，且不再有"静默忽略"的枚举写入（行为变更）** — `dotween_pro_set_ease` 的坏 ease 名、`dotween_pro_set_loops` 的坏 loopType、`dotween_pro_set_animation_field` 的未知 fieldName 此前都落在未分类 `SKILL_ERROR` + `abort`（同类错误在 `dotween_settings_configure` 却是 `SEMANTIC_INVALID` + `fix_and_retry`），现三者统一，`validValues` 由安装版本的 `DG.Tweening.Ease` / `LoopType` / DOTweenAnimation 公有字段反射得出（滤掉 `Unset` 与 `INTERNAL_*`：前者是"沿用工程默认"、后者是自定义曲线路径自己写的标记），未知字段与不可转换的值分别归咎 `fieldName` / `fieldValue` 而不再都怪 `fieldName`。`dotween_pro_add_animation` / `_batch_add_animation` / `_stagger_animations` 的 `ease`、`loopType` 之前是 fire-and-forget（拼错就留在默认值上却仍报 success），现在与 `animationType` 一样在加组件之前校验，批量版一次拒绝整个调用而不是逐项报 N 份同样的错误；`dotween_pro_set_ease` 传了无法解析的 `easeCurveJson` 时也不再退回去写 `OutQuad` 并报成功。

### Maintenance

- **全代码注释中文化清扫** — 166 个 `.cs` 的注释按"仅必要保留、译为中文"清扫：删除纯叙事/复述性注释约 200 行，翻译保留全部约束/陷阱/契约类注释与 XML 文档；`Editor/UI/**` 与 `Localization.cs` 因被 `CollectUiCharacters` 字体图集扫描而保持英文（非 ASCII 字符只减不增，机器校验 ADDED=0）；`.py` 注释按用户决定保持英文；生成给用户项目的模板代码注释（Netcode/UIToolkit 字符串字面量内）不属本仓库注释，未动。每个改动文件均通过"剥注释后与基线逐行比对"验证非注释层零差异。
- **全部脚本统一 UTF-8 BOM 编码 + `Producer:Betsy` 尾注** — 171 个脚本（`.cs` 用 `// Producer:Betsy`，`.py` 用 `# Producer:Betsy`）全量核齐；注意 `.py` 带 BOM 后 `python3 file.py` 不受影响，但 shebang 直接执行（`./file.py`）不再可用，CI 均为显式 `python3` 调用不受影响。
- **贡献与安全元文件对齐当前流程** — CONTRIBUTING.md 重写：所有 PR 以 `beta` 为 base、贡献者在自己 fork 上 dispatch 编译矩阵（含许可证 Secret 说明与三个免许可证静态检查）、真机检验降级为可选、代码规范补线程模型/UI Toolkit/公共辅助层硬约束；SECURITY.md 受支持版本表更新为 `2.7.x`；bug_report.yml 增加 UnitySkills 版本/安装来源/AI 工具/操作模式字段。维护者命令：`/skillcount` 并入 `/skillcheck`（含去重计数口径与根 SKILL.md 8,192 B 红线机器校验），`/updateversion` 新增 minor/major 更迭时同步 SECURITY.md 的条件锚点规则。
- **双 README 中段瘦身，深度细节下沉 `docs/OPERATING_MODES(_CN).md`** — 核心特性/治理层/操作模式/IDE 表/一键配置各节原地压缩（README.md 26.6KB→22.9KB、README_CN.md 24.9KB→21.3KB），横向对比表保留正文；双轨审批、审计浏览器、卸载按钮形变、安装器落盘清单等完整说明迁入新建的双语 Operating Modes & Governance 文档，README 各节留摘要与链接。致谢以上、安装演示与 UPM 安装区块、项目结构以下未动，中英镜像。后续微调：核心特性 ⚡ 条目改为 UnityCLI 绑定冷启动介绍、权限条目与操作模式标题去掉 `(v1.9.0+)` 版本尾注、`<summary>` 内的 `<h2>/<h3>` 改为 `<b>`（块级标题会把折叠箭头挤到单独一行，与标题脱开）。

### Fixed

- **`decal_set_properties` 无 URP stub 的参数表与真实现对齐** — 无 URP 工程中该端点此前只暴露 4 参签名（真实现 15 参），补齐文档参数表后 CI 清洁工程全矩阵文档一致性红；stub 声明必须与 URP 分支逐字一致（同规则此前已注明于 `decal_get_info`）。
- **CI 汇总的许可证到期检查修正** — `StopDate` 在 `.ulf` 里是 `<StopDate Value="..."/>` 子元素而非 `<License>` 属性，旧解析恒报"未找到 StopDate"误导用户；现按元素解析（含正则兜底），Personal 许可证无固定到期时间时给出如实的 ℹ️ 提示而非 ❓ 告警。
- **Prefab Transform 覆盖的写回 / 回滚 / 属性设置全部真正生效** — `prefab_apply` / `prefab_apply_overrides` / `prefab_revert_overrides` 此前对 Transform 覆盖返回成功却不落盘（Unity 原生覆盖比较缓存在无头服务器环境不填充）；改为直接在 source ↔ instance 间复制发生真实差异的属性值并显式保存，已用磁盘 YAML 逐字节验证。`prefab_get_overrides` 的 `propertyOverrides` 从恒定虚值改为真实差异计数，`hasOverrides` 不再永真。
- **材质关键字 / 渲染队列写入持久化** — `material_set_keyword` / `material_set_render_queue` 此前在 URP Lit 材质上返回成功但不写盘（缺少 SetDirty + SaveAssets）；现真正持久化到 `.mat`。
- **批量 / 复制类技能支持带参目标方法** — `event_add_listener_batch` / `event_copy_listeners` / `scriptableobject_set_batch` 此前硬编码"无参方法"假设，对最常见的 `SetActive(bool)` 等带参目标静默失败却报 `added:0` 的成功；现复用单项版的完整签名解析，逐项失败计入 `failCount`。
- **ProBuilder 几何操作真正生效** — `probuilder_weld_vertices`（补 RemoveDegenerateTriangles + 重建网格）、`probuilder_extrude_edges`（manifold 边零结果时报错而非虚报计数）、`probuilder_detach_faces`（deleteSourceFaces 分支）。
- **控制台陈旧捕获缓冲** — `console_get_stats` / `console_export` 在 `console_stop_capture` 后永久卡在上次捕获快照，直到下次 clear/start_capture 才自愈；现 stop 后立即回到直读模式。
- **只读查询技能崩溃 / 裸异常收敛** — `light_get_lightmap_settings`（默认项目无 Lighting Settings 时崩溃）、`timeline_add_clip`（SignalTrack 裸 NullReferenceException）、`shader_create`（缺 savePath 时泄漏内部事务层异常）、`physics_create_material`（目标文件夹不存在时裸 ArgumentException）等改为结构化错误。
- **错误码分类修正** — `build_player`（无场景配置误报 `TARGET_NOT_FOUND` 并指向 gameobject 查找）、ShaderGraph 资产内部标识符错误误指场景查找、`material_set_int` 等"属性不存在"误分类为 `TARGET_NOT_FOUND`，均改为语义正确的 `SEMANTIC_INVALID` 并指向恰当的读取技能。
- **`script_move` 目标文件夹自动创建真正生效** — 此前用 `System.IO.Directory.CreateDirectory` 裸建目标目录，AssetDatabase 无从得知，随后 `MoveAsset` 必报 `Could not find parent directory GUID:0000...`，还留下无 .meta 的孤儿目录且原样重试永不自愈（纠错建议又指向源路径，把调用方引去反复校验本来就正确的 `scriptPath`）；改为复用 `EnsureAssetFolderExists` 逐段 `AssetDatabase.CreateFolder` 即时注册。`newFolder` 同步登记 `RequiresInput`（schema `required` 由 false 修正为 true），文档语义从"必须已存在"对齐为"缺失时自动创建"。
- **错误分类器不再被调用方输入中的 "package" 子串劫持** — `SkillErrorClassifier` 判定缺包此前对整条消息做 `Contains("package")`，而错误消息普遍会插值调用方提供的标识符：jobId（如 `DefaultPackage_validation_1`）或 `Packages/` 下的资产路径都会把普通查找失败改判成 `MISSING_PACKAGE` + `install_and_retry`（包明明已装却被指去 `package_install`）；改为词边界锚定"package 紧邻 not-found 短语"的正则，并新增正反向回归测试（`SkillErrorClassifierTests`）锁定。
- **未知参数 `dryRun` / `dry_run` 的纠错建议直指 `?mode=dryRun`** — schema 的 `supportsDryRun` 描述的是路由级预演通道（`POST /skill/<name>?mode=dryRun`），不是 body 参数；agent 循该标志传 body `dryRun` 时此前只收到无用的模糊匹配建议，现在 `UNKNOWN_PARAM` 的 `suggestedFixes` 明确给出正确调用方式。
- **`AddressablesSkillsTests` 版本前置从硬断言改为 Ignore 跳过** — 端点集成期望钉在 CI 安装的 Addressables 3.1.0 上，此前在装有其他版本（如 4.0.1）的真机项目上跑全量 EditMode 会误报失败；现与"未配置则跳过"的守卫一致，版本不匹配时跳过。CI 行为不变。
- **全量文档一致性审计修复（785 技能三方交叉验证后的全部命中）** — (1) 全仓唯一幽灵引用 `scene_open` 修正为 `scene_load`（unity-cli 文档）；(2) 五个 auto-forbidden 技能（`editor_execute_menu`、`package_install_cinemachine`/`_splines`、`script_rename`/`script_move`）不再被文档引向注定返回 `MODE_FORBIDDEN` 的 grant 流程，统一改为"仅 Bypass/Allowlist 可用"，并顺带修正 package/script/dotween 模块同段的"可 grant 桶"自相矛盾（script 模块 7 个写型技能实际全部 forbid）；(3) 两处 Mode 标反（`editor_execute_menu` 非 SemiAuto、`gameobject_find` 非 FullAuto）；(4) 主索引 Mode 星标 4 处修正（project/debug/test 补 `*`、behavior 去 `*`）；(5) 9 个 NeverInSemi 技能补模块文档标注（含 `asset_import_batch`、`dotween_pro_remove_animation`、primetween 两个生成器）。
- **`gameobject_find` / `asset_find` 的 Outputs 元数据对齐实际返回** — 前者声明的 `list` 是幽灵键（实际 `objects`），batch `$ref: "$0.list[...]"` 真实执行必炸且 dryRun 的 $ref 路径校验拦不住；后者的 `assetPath` 不存在（实际 `count/totalFound/assets`）。均只改元数据不改返回键。随后新增的 Outputs 契约测试又系统性挖出 5 条同族残留并一并修正：`asset_get_info`（`assetPath`→`path`）、`asset_import`（删幽灵 `assetPath`）、`asset_import_batch` / `asset_delete_batch`（改为 batch 信封 `totalItems/successCount/failCount/results`，v2.7 信封化的漏网）、`urp_set_asset_settings`（删幽灵 `settings`，stub 与实现两处）。
- **新增红线测试 `OutputsReturnContractTests`** — 断言每个技能 `Outputs` 声明的键真实存在于方法体成功路径的返回形状中（任意嵌套层级；`entityId` 系 router 注入豁免；batch 取 BatchExecutor 信封 ∪ 逐项键；跨文件 helper 按类作用域跟进；`#if/#else` 双分支取并集）。785 技能全部可解析、豁免表为空；变异测试验证 785/785 合成幽灵键全部可捕获——补上了既有一致性测试"Outputs 只查非空"的盲区。
- **参数文档与实现对齐** — 17 个被 `RequiresInput` 提升为硬必填的参数文档从 No 改 Yes（event_* 六技能、`batch_preview_*` 两技能）；material 14 技能补漏列的 `instanceId`、cinemachine 9 技能补定位参、decal 7 技能从零补齐参数表、event 4 个散文式条目转参数表；Skills Overview 补 21 行；`asset_create_folder_batch` 首次入文档（此前全仓零提及）。
- **`cinemachine_set_lens` 的 `mode` 死参数实装为真实的投影 ModeOverride 写入** — 该参数此前签名接受但方法体从不读取，传什么都不生效。现写入 `LensSettings.ModeOverride`（合法值 None / Orthographic / Perspective / Physical，大小写不敏感，词表由枚举反射得出），非法值在快照与任何写入之前整体拒绝 `SEMANTIC_INVALID` + `validValues`，省略则不动（向后兼容）。CM2/CM3 共用同一路径（版本差异封装在既有 `CinemachineAdapter` 分支）；真机 CM 3.1.3 全路径验证 + 新增 3 条 EditMode 用例。因 `LensSettings.ModeOverride` 为 CM 2.6 引入，`CINEMACHINE_2` 的 versionDefines 由 `[2.0,3.0)` 收紧为 `[2.6,3.0)`（CM 2.0–2.5 下模块整体编译排除而非编译报错）。
- **`component_list` 的 enabled 字段真实反映非 Behaviour 组件状态**（Renderer / Collider / Collider2D），不再一律填 `true`。
- **`gameobject_set_tag_batch` 未定义标签拒绝、`gameobject_find` 未定义标签不再抛未处理异常**。
- **`package_remove` 传递依赖不再误报失败** — 移除仍被其它包传递依赖的包时，返回带 `retainedTransitively` 说明的成功结果而非裸 `failed`；`package_check` 新增 `isDirectDependency`。
- **YooAsset / Netcode 运行时诊断** — `yooasset_runtime_validate_package` 空包前置校验、`yooasset_build_bundles` 错误契约对齐、8 个 report 技能的 `reportPath` schema `required` 修正、`save_collector_config` 的 `fixed_` 字段改名；`netcode_check_setup` 场景对象计数修正、`netcode_get_transport_info` 新增 `protocol` 字段。
- **`workflow_delete_task` 从已撤销栈真正移除任务**，`workflow_redo_task` 不再复活已删除任务。
- **`/skills/meta` 与 skill-not-found 纠错建议不再泄露被隔离技能名** — 两处输出现按当前 Surface Profile 过滤，guide / noSceneAuthoring 档下被排除的技能不会再出现在建议列表里。
- **`POST /skills/batch` 的 query 与 body 各自独立解析 `mode` / `dryRun`** — 此前 query 指定 `mode` 时会连带吞掉 body 里的 `dryRun`；现逐键独立解析并在响应里回显各自生效值。
- **`?operation=` 恢复接受 `[Flags]` 逗号组合与数字字面量** — 修复此前误把合法组合值当非法输入拒绝的 200→400 回归。
- **`?mode=plan` 对被档位排除的技能返回 `SURFACE_EXCLUDED` 授权块** — 与执行路径的排除行为对齐，不再让排除技能在 plan 阶段表现得"可执行"。
- **`guide` 档对 `batch` / `workflow` 执行路径强制表面排除** — 补上"先 dryRun 预览、再走 token、最终 execute"链路上的排除检查，关闭此前可绕开 guide 档限制的路径。
- **`ModelSkills` 写保护检查移到参数校验通过之后执行** — 避免非法参数先触发一次 VCS checkout 才被拒绝。
- **材质 / 脚本共 5 个批量技能的 `Outputs` 补齐 `failCount`** — 与其它批量技能的失败计数字段对齐。
- **`PropertyNotOnTarget` 错误分类修正** — 来自 `GraphicsSettings` / ShaderGraph 的属性缺失提示不再被误指向材质技能。
- **`primetween_get_config` 的 `defaultUpdateType` 现输出真实配置值** — PrimeTween 新版把 `UpdateType` 从枚举改成了 struct，该字段此前被序列化为空对象 `{}`；现解包到内部枚举字段，输出 `Default` / `Update` / `LateUpdate` / `FixedUpdate` 等真实值名（enum-like struct 通用解包，已在 8090 真机验证）。
- **非 full 档下 6 个"载荷决定写入"技能的 dryRun / plan 预览新增 `payloadGated` 提示** — `batch_execute` / `batch_retry_failed` / `workflow_undo_task` / `workflow_redo_task` / `workflow_revert_task` / `workflow_session_undo` 的授权预览此前只按技能元数据判定，恒报 `allowed:true`，而执行期会按载荷分类返回 `SURFACE_EXCLUDED`；现在预览额外带 `payloadGated` / `payloadGatedCategories` / `payloadGateHint` 三个字段说明"该判定未看载荷"。`full` 档零变化（字段不出现），预览也不改判 `allowed`（无载荷时无法精确判定）。
- **16 个材质技能的 `RequiresInput` 令牌 `gameObject|materialPath` 改为 `gameObject|path`** — 这些技能（`material_set_color` / `_emission` / `_texture` / `_float` / `_int` / `_vector` / `_keyword` / `_render_queue` / `_shader` / `_texture_offset` / `_texture_scale` / `_gi_flags`、两个颜色批量版、`material_get_properties` / `_keywords`）并不接受名为 `materialPath` 的参数（材质资产路径走两用的 `path`），照令牌字面发 `materialPath` 只会得到 `UNKNOWN_PARAM`；同时清理了 `RequiresInput` 组映射里 2 个任何技能都不接受的候选参数名（该组的 `materialPath`、`assetPath` 组的 `path`）。校验行为不变（交集机制此前已把它们过滤掉）。
- **`addressables_group_create` 重名时回报真实落盘名** — Unity `CreateGroup` 遇重名自动改名（`TestGroup` → `TestGroup1`）而不是报错，技能却回显调用方入参，于是紧接着的 `addressables_group_add_entry` / `_delete` 拿这个名字一律 `TARGET_NOT_FOUND`——"创建成功"的组按报回来的名字找不到。现从返回的 group 对象读真实 `Name`，并新增 `requestedName` / `renamed` 字段（改名时另附 `note`）；`groupName` 的 schema `required` 同步修正为 `true`（此前标 `false`，而运行时缺省与空串都拒绝）。
- **Addressables 组 / 配置查找失败的纠错建议指向 Addressables 自己的读取技能** — `Group not found` 落在通用 `TARGET_NOT_FOUND` 分支上，被建议 `gameobject_find` / `scene_get_hierarchy`（去场景里找一个只存在于 settings 资产里的名字）；`Profile not found` 更巧——"profile" 含子串 "file"，命中资产分支被建议 `asset_find`。现分别改为 `addressables_group_list` / `addressables_profile_get`；"装了包但没有 settings 资产"的错误也从 `asset_find` 改为指向 `addressables_check_installed`。
- **`yooasset_runtime_get_validation_result` 未知 jobId 的指引改为如实描述** — 旧建议是 `job_list` + "ids do not survive a domain reload"，两点都不成立：运行时校验作业存在 YooAsset 模块自己的字典里（`job_list` / `job_status` 永远看不到），且经 EditorPrefs（`UnitySkills_YooAsset_RuntimeValidationJobs_v1`）跨域重载持久化并恢复。现文案说明存储位置与生命周期，响应直接带上 `knownJobIds`（该私有存储没有列表端点），建议改为"用 knownJobIds 里的 id 重试"或"用 `yooasset_runtime_validate_package` 重新起一次"。
- **`prefab_set_property` 现在能写 Quaternion（`localRotation` 等）** — `SetSerializedPropertyValue` 缺 `SerializedPropertyType.Quaternion` 分支，prefab 上最常见的旋转写入一律落到 default 分支，回 `Failed to set value ... (type: Quaternion)`。现接受 3 分量（欧拉角）或 4 分量（x,y,z,w），与同文件 Vector 分支共用一套解析；已用 prefab 夹具验证 `m_LocalRotation` 真正落盘。
- **`prefab_set_property` 的 `RequiresInput` 令牌 `prefabAsset` 改为 `prefabPath`** — 与本版早先修的 16 个材质技能同型：`prefabAsset` 是全代码库唯一一处出现，该技能并不接受这个键（资产路径走 `prefabPath`），也没有任何技能输出它，因此该令牌既不校验也不参与链式推导，照字面发只会得到 `UNKNOWN_PARAM`。改名后 `prefabPath` 的 schema `required` 变为 `true`（与运行时一致），并与 `prefab_create` 的 `prefabPath` 输出接上链。
- **`light_get_lightmap_settings` 在没有 Lighting Settings 资产的工程上不再失败** — 本版早先加的 `settings == null` 判断永远等不到执行：`Lightmapping.lightingSettings` 的 getter 本身就抛异常，而不是返回 null。现同时兜住"返回 null"与"抛异常"两种形态，一律回报 Unity 内置默认值（`hasLightingSettings:false`）。
- **冒烟测试的"预期夹具缺失"白名单扩到 5 个 netcode 只读查询** — `test_smoke_skills` 此前只认 `cinemachine_*`，干净工程上 `netcode_get_manager_info` / `netcode_get_status` / `netcode_get_transport_info`（场景无 NetworkManager）与 `netcode_get_spawn_manager_info` / `netcode_get_scene_manager_info`（仅 PlayMode 可读）这 5 个的正常拒答被计为 failed，把真正的失败埋在噪声里。白名单按"技能名 + 特定错误短语"双条件匹配（不是按名字无脑跳过）：同一技能的其它错误、以及任何异常路径，仍照旧计为失败。
- **`dotween_pro_list_animations` 全场景枚举回报的 `animationIndex` 与所有消费端对齐** — 无 target 的全场景分支用 `FindHelper.FindAll`（顺序不保证）分组后发号，而每个 `dotween_pro_set_* / _remove_animation` 都按 `gameObject.GetComponents(type)[animationIndex]` 取组件；同一 GameObject 挂多个 DOTweenAnimation 时两者错位——真机复现为列表报 [Fade 0.3, Scale 0.6, Fade 0.4] 而 `GetComponents` 顺序是 [Scale 0.6, Fade 0.3, Fade 0.4]，于是"先列表再改"会静默改到另一个组件（两次调用都报成功）。现全场景分支也按 GameObject 分组并以 `GetComponents` 顺序（消费端唯一权威序）赋号。
- **`dotween_settings_configure` 不再把本版本不存在的字段当成"已消化"** — 广告里的 `tweenersCapacity` / `sequencesCapacity` 在 DOTween Pro 1.0.381 的 `DOTweenSettings` 上根本不存在（该版本的容量是运行时 `DOTween.SetTweensCapacity` 调用），而两处写入都被裸 `if (SetFieldByName(...))` 包着、false 分支什么也不做，响应回 `success:true, modified:[]`，与"已接受、无需改动"无法区分。现按字段是否存在分流：不存在的参数进响应的 `unsupported` 数组（含参数名、目标字段名与原因），4 个枚举/布尔参数同样处理（它们的 `f != null && IsEnum` 守卫同样是静默的），非法枚举值改为带 `validValues` 的 `SEMANTIC_INVALID`，容量 `<= 0` 直接拒绝（`dotween_settings_validate` 本来就把它报成 issue，写进去等于让本包在下一次读取时判自己非法）。
- **`dotween_generate_sequence_script` 生成的类不再带 CS0414 死字段** — 每一步的时长都被烤成字面量（`methodCall.Replace("duration", ...)`），于是 `[SerializeField] private float duration` 无人引用，本包刚写出的文件就带一条警告。现只在生成的代码真的读该字段时才发出它：与顶层 `duration` 相同的步骤读字段（默认配方因此保留 Inspector 上的可调旋钮），只有确实不同的步骤才烤字面量。
- **DOTween 运行时脚本生成对 `CanvasGroup` 不再发 `using UnityEngine.UI;`** — `CanvasGroup` 是 `UnityEngine.CanvasGroup`（UIModule，始终存在），却与 `Graphic` / `Image` 共用一条硬编码的 using；在没有 com.unity.ugui 的工程里，生成出来的文件会因为一个自己根本不引用的命名空间直接 CS0246。现按 targetKind 精确判定（只有真正位于 `UnityEngine.UI` 的目标才发）。
- **`optimize_find_duplicate_materials` 不再对隐藏 / Decal 材质打原生 console error** — 颜色读取用 `mat.HasProperty` 当守卫，而它对*任意类型*的同名属性都答 true，于是 `GetColor` 照读不误，引擎打出原生 "doesn't have a color property" 错误；该错误是引擎日志而非异常，外面的 `try/catch` 一个也拦不住，一个只读分析于是逐个材质刷红控制台。改用 `Material.HasColor`（按类型判定，已核对 2022.3 与 6000.3 的 shipped `UnityEngine.CoreModule`，非仅凭文档）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.7.0`；README×2 的"当前版本"标记随本版移除（README 不再承载版本锚点，`check_project_version.py` 与 `/updateversion` 锚点表同步收窄为 5 常规 + 1 条件锚点）。

### Docs

- **`references/SKILL_FULL.md` 的 `/skills/recommend` 体积说明改准并补 `topN`** — 原文写"~2-5 KB"，实测 `topN=10&includeSchema=true` 约 11–12 KB（与根 `SKILL.md` 的 4–14 KB 区间一致）；补上 `topN` 的默认值 `10`、钳制范围 `1–50` 及其作为体积旋钮的用法。

## [2.6.2] - 2026-08-21

> **接入面扩展：Kimi Code 内建支持** —— AI 配置面板新增第 6 个一键安装工具 Kimi Code，并补上其 REST 流量的 agent 识别。安装路径取自 [Kimi Code CLI 官方 Skills 文档](https://www.kimi.com/code/docs/kimi-code-cli/customization/skills.html)，沿用与其余 5 个工具完全一致的模板复制路径，无新增 skill，技能总数仍为 784。

### Added

- **Kimi Code 内建支持（AI 配置面板第 6 个工具）** — 面板 AI Config 标签页新增 Kimi Code 卡片，支持项目级 `.kimi-code/skills/unity-skills/` 与用户级 `$KIMI_CODE_HOME/skills/unity-skills/`（未设置该变量时为 `~/.kimi-code/skills/unity-skills/`）两种安装位置。沿用与 Claude Code / Codex / Antigravity / Cursor / OpenCode 完全相同的 `SkillInstaller.InstallSkill` 路径，不另写写入逻辑。Kimi Code CLI 的 skill 发现是纯目录约定（作用域目录下的子目录含 `SKILL.md` 即为一个 skill），无需在 `config.toml` 注册任何内容，因此安装/卸载全程不读写用户的 Kimi 配置文件，冲突面仅限 `unity-skills/` 这一个专属目录名。
- **`KIMI_CODE_HOME` 环境变量支持** — 用户级安装根目录跟随该变量迁移，与 Kimi Code CLI「隔离数据根时一并隔离 Kimi 专属 Skills」的语义一致；变量未设置或编辑器未继承到时回落官方默认值 `~/.kimi-code`。同时兼容被引号包裹而未被 shell 展开的前导 `~/` 写法，避免在项目旁生成字面量 `~` 目录。

### Changed

- **Kimi 流量不再在审计日志里归为 `Unknown`** — `_agentKeywords` 登记 `("kimi", "KimiCode")`。此前 `"kimi"` 不含表中任何现有关键字，Kimi Code 直接用内建 fetch 或 curl 打 REST 的流量（不经 Python helper 发 `X-Agent-Id`）会落到 `Unknown(...)`，与其它 5 个工具不对等。一键安装写入的 `agent_config.json` 同样使用 `KimiCode` 作为 agentId，两条识别路径口径统一。
- **安装位置选用 Kimi 专属目录而非共享 `.agents/skills`** — Kimi Code CLI 按 Project > User > Extra > Built-in 四档扫描，其中也包含 Codex / Antigravity 共用的 `.agents/skills`。为使各工具的安装状态与卸载互不干扰，卡片只写 `.kimi-code/`；已有的 Codex 全局安装（`~/.agents/skills/`）仍会被 Kimi Code 顺带发现，属额外收益而非冲突。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.6.2`。

### Docs

- **README / README_CN / SETUP_GUIDE 双语同步** — 原生支持的 IDE 数量由 5 提升到 6，工具支持表、一键安装步骤与手动安装路径表均补充 Kimi Code 条目（含 `$KIMI_CODE_HOME` 说明与 `/skill:unity-skills` 显式触发方式）。

## [2.6.1] - 2026-08-20

> **Unity CLI beta5 advisory/protocol 适配** —— 官方 Unity CLI 从 `1.0.0-beta.3` 走到 `1.0.0-beta.5`，`build` 语义、退出码分类、NDJSON 终态帧和 Linux glibc 要求均发生变化。本次只对齐 advisory 文档协议与 CLI 探测失败分类，`cli_config.json` schema 保持 `1`，不新增 feature key，旧配置照常读取。

### Added

- **CLI 探测失败原因分类** — `UnityCliService` 新增 `not_found` / `not_executable` / `launch_failed` / `incompatible_system` 四个诊断常量。旧 glibc Linux（Ubuntu 20.04 及更早、Debian 11、RHEL/CentOS 8、Amazon Linux 2）上 CLI 启动失败会被识别为系统兼容性问题，不再一律显示成"未安装"而误导用户去重装。仅供运行时/UI 诊断，不写入 `cli_config.json`。
- **`UnityCliServiceTests` 测试套件** — 覆盖无配置文件、`enabled: false`、`cliRun`/`cliBuild` 缺失默认关闭三条授权边界，以及探测失败分类的文件缺失、glibc 报错、通用失败三条路径（后两条用临时脚本模拟，不依赖本机是否安装 Unity CLI）。
- **`build` 三种构建路径文档** — Unity 6 Build Profile（`--profile`）、beta4+ 内置桌面构建（`--target` + `--output-path`，桌面目标可省 `--execute-method`）、自定义 C# 构建方法（Android/iOS/WebGL 必需，且优先级最高）。`cliBuild` 继续默认关闭。
- **官方退出码表与 signal 诊断规则** — 补齐 `0`/`1`/`2`/`3`/`4`/`6`/`7`/`130`/`143` 完整语义（`6` 终态、`7` 可有限重试），并要求区分业务失败（`TEST_FAILED`/`BUILD_FAILED`）、Editor 崩溃（beta5+ 的 `SIGSEGV`/`SIGILL`/`SIGTRAP`/`SIGFPE`/`SIGBUS`）与 CLI 自身失败。
- **自动化推荐环境变量** — `UNITY_NON_INTERACTIVE=1` / `UNITY_FORMAT=json` / `UNITY_NO_PAGER=1` / `UNITY_NO_CRASH_REPORT=1`，仅作 advisory 建议，不在插件代码中强制注入。
- **Linux 兼容性章节与能力分支说明** — 明确 beta3 / beta4+ / beta5+ 的能力差异，不设置全局硬性最低 CLI 版本，仍停留在 beta3 的用户不受影响。

### Changed

- **Editor 存活探测顺序纳入 `editors running` 与 lockfile** — 冷启动判断改为：项目自身 `cli_config.json` 授权 → registry PID → `<cliPath> editors running --format json --non-interactive` 交叉确认 → `Library/UnityLockfile`；四项都未显示活跃 Editor 才允许冷启动。`unity status` 明确降级为补充证据，空表不代表 Editor 已关闭。
- **退出码 `6` 不再描述为测试失败专用** — 改为官方通用语义"主要操作失败"，涵盖测试失败、构建失败和 Editor 异常退出；要求结合 JSON envelope、`errors[].code` 与 stderr 综合判断，不能只看单一退出码或 XML。
- **NDJSON 结果解析约定** — beta4+ 以最后一个 `type=result` 帧为最终状态，进度帧和 stderr 日志行都不算结果；旧版本无终态帧时回退到退出码加 stderr。
- **`--version` 探测消除管道死锁风险** — 改为先启动 stdout/stderr 异步读取再 `WaitForExit`，避免子进程输出填满管道缓冲区后卡死 8 秒超时。
- **registry heartbeat fallback 分支补齐 CLI 绑定字段** — 服务器先发心跳、后走 `Register` 的时序下，注册表条目此前会丢失 `cliBound` / `cliPath`；现与 `Register` 一致写入。该字段仍只用于存活发现，绝不作为授权凭据。
- **`unity-cli` advisory 新增禁止项** — `projects exec` / `projects clean`、`editors prune` / `editors verify`、`command --detach` / `eval --detach` / `job`、`skill install` / `skill refresh`、`shell --protocol ndjson`，以及 CLI 自更新，均明确列为不得使用：它们跨项目操作、修改全局 Editor 安装集，或绕开 UnitySkills 自己的 advisory 与 feature gate。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.6.1`。

### Fixed

- **CLI 探测在 Mono 上把"文件不存在"误判为"启动失败"** — 原实现按异常 `Message` 子串匹配（`"cannot find the file"` / `"access is denied"`），而 Unity 的 Mono 实际抛出的是 `Win32Exception`，措辞为 `"Cannot find the specified file"` / `"Access denied"`，两者都匹配不上，导致任一不存在的候选路径都会把 `error` 污染成 `launch_failed`，进而在面板上掩盖真正的"未检测到 CLI"。现改为按 `NativeErrorCode`（2/3 → 不存在，5/13 → 不可执行）判断，并保留措辞匹配作为未知 errno 的兜底。

## [2.6.0] - 2026-08-16

> **调用方文档大瘦身 + 指导模式（Guide Mode）** —— 根 SKILL.md 从 31.4KB（~7.8K tokens）瘦到 6.2KB（~1.6K tokens），典型简单任务会话文档成本 ↓ ~84%，纯概念问答 ↓ ~85–100%；新增"指导模式"：AI 对≤3 次点击就能完成的简单任务给出手动步骤指引，而非直接调用 REST。

### Added

- **SKILL_GUIDE.md 指导模式入口文档** — 定义 AI 作为"指导者"的行为协议：含"≤3 次点击→文档指导 / 遍历·批量·精确数值→自动化"通用判据、7 行手动/自动任务边界表、手动步骤输出规范（菜单路径/Inspector 字段/快捷键）、只读 skill 辅助说明与反幻觉规则表。
- **4 个 manual-* advisory 模块** — `manual-gameobject` / `manual-component` / `manual-material` / `manual-scene`：手动创建物体、配置组件、编辑材质、场景导航的分步 UI 操作指引，各附对应 REST 模块的自动化入口指针。advisory 模块 25 → 29，模块文档总数 75 → 79。
- **服务端 guideMode 标志与面板开关** — `/health` 新增 `guideMode` / `guideModeHint` 字段（camelCase，客户端宽松解析零兼容风险）；Settings 抽屉 Runtime 节新增"指导模式（建议性）"开关（`server-switch` 样式与其他开关一致，EditorPrefs `UnitySkills_GuideMode` 持久化，中英俄三语文案）。建议性提示，无强制拦截，是否遵循由 AI 客户端决定。
- **frontmatter `compatibility` 字段** — 根 SKILL.md 声明运行环境要求（Unity 2022.3+/6000.x + 本地 REST 服务 + Python 3），对齐 Agent Skills 规范。

### Changed

- **根 SKILL.md 瘦身至 6.2KB（~1.6K tokens，原 31.4KB）** — 只保留硬协议：First Contact 握手、schema 四层路由表（显式默认层 `recommend?includeSchema=true`）、dryRun 门禁 + 反幻觉规则、Mode 速览、类别级模块路由、错误码速查；Operating Mode 细节、完整错误码表、Observability、Unity CLI 冷启动下沉为 `references/protocol-*.md` 四件按需加载文档，原完整版归档为 `references/SKILL_FULL.md`；所有下沉点均带"触发条件 + 相对链接"的条件式指针。
- **frontmatter description 收窄** — 删除宽触发 catch-all 从句（"even if they just say…"）并新增负向指引：纯概念问答（不触碰编辑器状态）不再注入协议文档，直接路由到对应 advisory 模块文档；保留核心动作关键词与压缩中文锚点以兼容弱模型跨语言匹配。
- **75 个模块文档批量强化** — frontmatter 后插入条件式防呆引导语（凭名字猜参数则必读模块文档；已从 recommend/schema 拿到参数定义可直接 dryRun，不与省 token 路径冲突）；模块 description 统一英文单语（下级文档不参与 harness 触发匹配，消除中英文案漂移，description 总量降至 4,557 字符）。
- **Top 10 高频 REST 模块补齐 Common Errors 章节** — gameobject / component / material / prefab / scene / script / asset / ui / physics / editor 各附 3–5 条该模块真实错误码的触发条件与修复建议（此前仅 1/75 模块有错误说明，是小模型参数幻觉重灾区）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.6.0`。

## [2.5.0] - 2026-08-13

> **pico-design：第 25 个 advisory 模块** —— 面向 PICO Unity Integration SDK v3.4.0 的官方文档锚定防幻觉知识库。AI 训练语料对 PICO 的记忆大量停留在 2.x/早期 3.x（旧振动接口、AnchorEntity 三段式、`PXR_SDK >` 菜单等，3.2.0 一个版本就废弃了 PXR_Input 30 个成员），凭记忆写 PICO 代码是高频幻觉区；本模块以 2026-08-13 全量抓取的官方文档为唯一事实源，无 REST Skills、无 C# 改动。

### Added

- **pico-design advisory 模块（10 个文档）** — 入口 `SKILL.md`（双语 description + Critical Rules + 子文档路由）+ 9 个子文档：`SETUP`（双插件路线/项目配置/Manifest/Building Blocks/AR Foundation + 工具与示例索引）、`RENDERING`（FFR/ETFR/合成层/超分/AppSW/互斥矩阵）、`INTERACTION`（输入映射/触觉/手眼面身追踪/体感追踪器）、`MR`（透视/空间锚点/网格/场景标定/平面检测/空间数据权限）、`SECUREMR`（3.2.0+ Tensor/Operator/Pipeline 框架）、`PLATFORM`（平台服务精要：初始化链/各 Service 核心签名与陷阱）、`API_REFERENCE`（XR 9 类逐方法签名表含 Deprecated 标记）、`VERSIONS`（v2.0.1→v3.4.0 时间线 + 8 版本方法级 API 增删废弃表，废弃清单单一事实源）、`PITFALLS`（防幻觉总闸六节：废弃 API 黑名单、签名语义陷阱、互斥约束、构建陷阱、官方文档自身矛盾清单、能力边界）。中文正文、API 名保英文，关键规则均带官方文档 URL 锚点可点击复核。
- **语料底座与可复现更新链路** — 语料含指南 203 页（PICO 官方 llms.txt Markdown 通道）、API 参考 32 页与更新说明 14 个版本（站点 RSC/Quill zone 数据确定性解析）、8 个版本 XR 类 API 快照的方法级 diff；提炼产物经 1068 个 API token 对语料全量反查校验（仅 1 个真实幻觉，已修正）。爬取脚本保留在 `temp/pico-crawl/`（不入库），SDK 发新版后重跑即可增量更新。
- **稳定版更新提醒** — UnitySkills 窗口新增全局更新横幅，通过 GitHub `releases/latest` 检查已发布的稳定版本，展示当前版本与最新版本，并可直接打开该版本对应的 Release 页面；草稿与预发布版本不会触发提醒。
- **更新通知偏好** — 设置抽屉新增默认开启的更新通知开关；用户可关闭全部提醒，也可仅忽略当前版本，忽略状态会跨 Unity 重启保留，直到出现更新版本才再次显示。

### Changed

- **模块登记同步** — advisory 计数 24→25（`agent.md`、双语 README），design-only 模块 20→21 与模块文档目录 74→75（顶层 `SKILL.md`），模块索引 Advisory 表与 Coding Reference Index 各新增 `pico-design` 行。
- **更新检查缓存与刷新策略** — 成功检查缓存 24 小时、失败尝试冷却 1 小时；长时间保持打开的窗口会按缓存状态继续检查，并迁移旧缓存中的版本、tag 与 Release URL，避免必须重启 Unity 才能发现新版本。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.5.0`。

### Fixed

- **更新横幅操作与目标版本可能错位** — 横幅的“查看版本”和“忽略”操作现在绑定当前显示的 Release 快照；Release URL 由校验后的 `tag_name` 构造，不再信任可能不匹配的 API URL 或后续异步状态，确保每次始终指向并忽略横幅上显示的那个 tag。

## [2.4.3] - 2026-08-09

> **扩展接入面 + 初始化链路加固** —— 合并社区 PR #53–#57（俄语本地化、Addressables REST 模块、Summary Mode 分页、结构化错误响应、Bypass 模式持久化），新增 8 个 Addressables skill，技能总数由 776 增至 784；同时修复 issue #58（DOTweenPresenceDetector 在缺少平台 SDK 时触发无限重编译）和 Decal shader 材质颜色读取异常，并加固 4 处初始化/编译相关风险点。

### Added

- **Addressables REST 模块（+8 skills）** — 对接 `com.unity.addressables` 热更新资源管线：`addressables_status`、`addressables_build_player_content`、`addressables_build_asset_bundle`、`addressables_create_group`、`addressables_add_asset_to_group`、`addressables_remove_asset_from_group`、`addressables_list_groups`、`addressables_list_assets_in_group`。全程反射、不静态链接该程序集，未装包时返回带 `package_install` 指引的明确 error。感谢 PR #55。
- **俄语本地化** — UI 面板与设置抽屉完整支持俄语，同时消除所有硬编码 UI 文本，所有字符串走 Localization 表。感谢 PR #53。
- **Summary Mode 分页** — `/skills` summary 响应不再硬截断为 5 条，支持 `offset`/`limit` 分页参数，客户端可按需拉取。感谢 PR #56。

### Fixed

- **DOTweenPresenceDetector 无限重编译循环（issue #58）** — 在缺少 PS4/PS5/Switch/Xbox 等平台 SDK 的项目上，`PlayerSettings.GetScriptingDefineSymbols` 对这些平台返回空，导致检测逻辑每次域重载都判定 define 缺失并请求重新编译，形成死循环。现添加 `SessionState` 会话级守卫，每编辑器会话只执行一次检测。
- **Decal shader 材质颜色读取异常** — `optimize_find_duplicate_materials` 直接访问 `Material.color`，对 `Hidden/Decal/*` 等无 `_Color` color property 的 shader 会抛异常。现改为通过 `HasProperty` + `GetColor` 尝试并捕获异常，异常时回退 `"none"`。
- **Bypass 模式域重载后丢失** — `SkillsModeManager` 在域重载时未恢复用户选择的 Bypass 模式，导致每次编译后回退到默认模式。现持久化并在恢复路径中还原。感谢 PR #57。
- **核心模块错误响应由 throw 改为结构化错误** — `ComponentSkills` / `GameObjectSkills` / `LightSkills` / `MaterialSkills` / `PrefabSkills` 等模块中部分路径仍直接抛异常，客户端收到 500 但无 `errorCode`/`retryStrategy`。现统一返回结构化错误体。感谢 PR #54。

### Changed

- **设置抽屉开关行统一右对齐** — 三个布尔设置项改为滑动开关样式，并采用 `setting-row` 布局使开关统一右对齐。
- **语言与摘要配置调整** — 默认固定语言简化为中/英文；恢复全语言自定义字体支持；Summary 截断改为手动开启（默认关闭）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.4.3`。

## [2.4.2] - 2026-07-30

> **接入面扩展 + 一条 agent 诱导链的根治** —— 新增 OpenCode 内建支持与"编辑器启动时自动启动服务器"开关（均来自社区 PR），并修掉 issue #52 暴露的一条系统性问题：文档里的两处裸名会诱导任何 agent 把 Python 客户端函数当成 REST skill 调用，而错误提示对这类误用给不出任何纠正方向，导致无限重试。无新增 skill，技能总数仍为 776。

### Added

- **OpenCode 内建支持（AI 配置面板第 5 个工具）** — 面板 AI Config 标签页新增 OpenCode 卡片，支持项目级 `.opencode/skills/unity-skills/` 与全局 `~/.config/opencode/skills/unity-skills/` 两种安装位置。沿用与 Claude Code / Codex / Antigravity / Cursor 完全相同的 `SkillInstaller.InstallSkill` 路径，不另写写入逻辑。OpenCode 的 skill 发现是纯目录约定（`{skill,skills}/**/SKILL.md`），无需在 `opencode.json` 注册任何内容，因此安装/卸载全程不读写用户的 OpenCode 配置文件，冲突面仅限 `unity-skills/` 这一个专属目录名。Windows 上 OpenCode 的全局配置目录同样是 `%USERPROFILE%\.config\opencode`（其 `xdg-basedir` 依赖无 Windows 分支，不走 `%APPDATA%`），与实现一致。感谢 [@ShutovKS](https://github.com/ShutovKS)（#50）。
- **编辑器启动时自动启动服务器（opt-in）** — 设置抽屉 → 服务器 节新增「编辑器启动时运行」开关，默认关闭。此前 `-unityskills-coldstart` 只覆盖"AI 通过 Unity CLI 拉起编辑器"的场景，而人先手动开 Unity 再让 AI 接入时，`OnEditorQuitting` 会主动清掉 `ServerShouldRun`，因此每次都必须手点一次启动。新实现用独立偏好 + `SessionState` 一次性哨兵保证每个编辑器会话只尝试一次，并引入显式的 `AutoStartReason` 优先级（`CliColdStart` > `EditorLaunch` > `DomainReload`），把连续失败熔断计数正确限定在域重载语境内，不污染既有容错机制；手动停服后不会被再次拉起。需配合「编译后自动重启」使用。感谢 [@ShutovKS](https://github.com/ShutovKS)（#51）。

### Fixed

- **Python 客户端 helper 名被当作 skill 反复调用（issue #52）** — 报告者观察到 agent 对 `get_skill_schema` 连发 29 次并全部得到 `SKILL_NOT_FOUND`。`get_skill_schema` 是 `unity_skills.py` 的模块级函数（内部走 `GET /skills/schema`），从来不是 REST skill，服务端返回本身正确，但成因在项目侧且可复现：**(1)** 主 `SKILL.md` 全文 6 处提到 helper 函数，5 处都写作 `unity_skills.xxx()`，唯独介绍 schema 分层那段是裸名 `get_skill_schema()` —— 被误调的正是这一个；**(2)** 同文件的 SemiAuto 模块清单列了 27 个"skill 名"，与运行时注册的 776 个真名比对后只有 `scene_analyze` 与 `project_stack_detect` 存在，其余 25 个是幽灵名（含报告截图里排第二的 `health_check`，真名 `scene_health_check`）；**(3)** `ResolveSkillNotFound` 的兜底是编辑距离 ≤5 或子串包含，而 `get_skill_schema` 到最近 skill 名的距离是 10 且不是任何 skill 的子串，建议列表因此为空。第 (3) 条解释了 29 : 1 的调用比 —— `health_check` 因 `scene_health_check` 含其子串而拿到建议、一次即自纠，`get_skill_schema` 拿不到任何方向只能重试。现补齐 helper 前缀并写明"不是 skill 名、不要 POST 到 `/skill/<name>`"，25 个幽灵名换成运行时逐条核对过的真名，并在 `SkillRouter` 新增客户端 helper → REST 端点的定向纠正表（命中时直接给出 `GET /skills/schema` 等等价调用；`errorCode` 保持 `SKILL_NOT_FOUND` 不动契约，fuzzy 路径行为不变）。
- **顶层 `SKILL.md` 从未被一致性测试覆盖** — `SkillDocumentationConsistencyTests.GetDocsRoot()` 只遍历 `skills/*/SKILL.md` 的子目录，顶层 `unity-skills~/SKILL.md` 零覆盖，上述 25 个幽灵名因此长期潜伏（而 `/skillcheck` 明确把"幽灵 Skill"列为唯一硬错误）。新增 3 个测试补上盲区：顶层文档里的 helper 名必须带 `unity_skills.` 前缀；形如 skill 名的 code-span 必须是已注册 skill 或显式登记在白名单里；`k_ClientHelperRestEquivalents` 的每个键必须是真实的 Python helper 且不与任何注册 skill 同名（防止拼错导致的静默失效）。已通过"故意破坏三处 → 三个测试全部变红 → 还原"验证测试并非空跑。
- **CLI 把 helper 名静默发成注定失败的请求** — `python unity_skills.py <name>` 的位置参一律进 `call_skill()`，所以 `python unity_skills.py get_skill_schema` 会真的 POST 一次 `/skill/get_skill_schema`。现在发请求前先本地拦截并给出正确调法，名单由 `globals()` 自省生成而非硬编码，新增 helper 自动覆盖。
- **测试程序集因 `internal` 枚举进 `public` 签名而整体编译失败** — 新增的 `ServerAutoStartTests` 把 `internal` 的 `AutoStartReason` 用作 `public` 测试方法的参数类型，触发 `CS0051`（参数类型可访问性低于方法）。`InternalsVisibleTo` 只让类型**可访问**，不提升其声明可访问性，因此整个 `UnitySkills.Tests.Editor` 程序集编译失败、Test Runner 一条都跑不了。现改为在方法体内比对 `ToString()`，签名只用 `string`，枚举保持 `internal`。
- **editor-launch 自启路径的四处缺口** — **(1)** 补 batchmode 守卫：`unity test` / `run` / `build` 等无头流程同样执行 `[InitializeOnLoad]`，开关打开后会在无头进程里抢占 8090–8100 并向全局注册表广告一个转瞬即逝的实例，把客户端的多实例发现引到即将退出的进程上；**(2)** SafetyNet 覆盖新路径：其判据 `shouldRun && AutoStart` 在首次启动时恰好为 false（`ServerShouldRun` 在退出时被清），使 editor-launch 成为全项目唯一一条 `delayCall` 不触发就彻底失效的自启路径；**(3)** 熔断早退补 `CompletePendingAutoStart`：否则待处理的 editor-launch 意图会越过刚触发的熔断，在后续域重载里再次拉起服务器；**(4)** 静态构造器里的 `SessionState` 读取挪到 `delayCall` 注册之后：`PrefKey()` 会触发 `RegistryService` 的静态初始化，一旦抛异常会被外层 `catch` 吞掉并连带跳过域重载恢复的注册。
- **自启失败日志丢失熔断计数** — 重构后的失败文案统一简化为 `Server auto-start failed (reason)`，域重载路径下用户看不出离 `MaxConsecutiveFailures` 上限还有多远。现域重载分支恢复 `consecutive failures: N/Max` 与"下次域重载重试"的原文案，EditorLaunch / CliColdStart 因每会话只尝试一次而沿用简版。
- **OpenCode 流量在审计日志里归为 `Unknown`** — `_agentKeywords` 未登记 opencode，而 `"opencode"` 不含表中任何现有关键字（`codex` 需 c-o-d-e-x，`openai` 需 a-i），因此 OpenCode 直接用内建 fetch 或 curl 打 REST 的流量（不经 Python helper 发 `X-Agent-Id`）会落到 `Unknown(...)`，与其它 4 个工具不对等。

### Changed

- **`/analytics` 的「最慢技能」只统计成功调用** — 该表列为 `skill/avgMs/maxMs/calls` 且没有失败率列（只有上方「最常用」表有），于是 issue #52 里 29 次全部被拒的 `get_skill_schema` 显示成"调用 29 次、均时 24ms"，看起来像一个真被调用了 29 次的慢技能。被拒绝的请求（未知 skill、参数校验失败、权限门）从未进入 skill 方法体，其耗时计的是路由层，对性能诊断无意义。现 `SkillAgg` 分离成功态统计（`OkCalls` / `OkTotalMs` / `OkMaxMs`），`slowestSkills` 改用这三项且门槛为 `OkCalls >= 3`，节标题同步改为「最慢（>=3 次成功调用）」。「最常用」表不变，仍以 100% 失败率暴露这类问题。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.4.2`。

## [2.4.1] - 2026-07-27

> **2.4.0 真机验收修复** —— 在装齐 `com.unity.behavior` / NGO / HybridCLR 的 Unity 6000.3.9f1 工程上对 2.4.0 全部 36 个新 skill 做了一轮真机验收。功能均按文档生效，但暴露出两个 P0：装上 NGO 2.x 会让整个包编译失败，以及任何带工作流跟踪的 `.uxml` 写操作会把编辑器彻底卡死。本版修掉这两条及一批错误分类缺陷，无新增 skill，技能总数仍为 776。

### Fixed

- **装上 NGO 2.x 后整个包无法编译（P0）** — `NetcodeSkills.Version()` 把 `System.Version.TryParse(..., out var parsed)` 放在 `&&` 右侧，短路求值使 `parsed` 不满足 C# 的确定性赋值规则，触发 `CS0165: Use of unassigned local variable 'parsed'`。该分支位于 `#if NETCODE_GAMEOBJECTS` 内，只有装上 2.x 版 NGO（即 6 个 netcode 2.5 skill 的目标环境）才会参与编译，于是**一装包整个 `UnitySkills.Editor` 程序集编译失败、776 个 skill 全部不可用**。CI 编译矩阵不安装 NGO，因此该组合从未被覆盖。现改为显式声明 `System.Version parsed = null;`。
- **`.uxml` 写操作导致编辑器无限卡死（P0）** — `WorkflowManager.CaptureObjectReferences` 用 `while (iterator.Next(true))` 做全深度 `SerializedProperty` 遍历，没有任何深度、节点数或时间预算。`.uxml` 导入出的 `VisualTreeAsset` 的序列化数据是一张 `[SerializeReference]` 托管引用**图**（含环与共享引用），`Next(true)` 会沿引用无限下降，主线程 100% CPU 且永不返回，只能强杀编辑器。由于 `SnapshotObject` 对**所有** `SnapshotType`（含 `Created`）都会调用它，任何 `TracksWorkflow=true` 的 uxml 写操作都会触发——包括 2.4.0 新增的 `uitk_runtime_binding_add` 以及既有的 `uitk_create_uxml` / `uitk_write_file` / `uitk_add_element` 等。现按 `managedReferenceId` 对托管引用去重（把引用图收敛回有限遍历，这是真正的环阻断），并另加 50000 节点 / 32 层深度 / 2000ms 三重兜底；触顶时记 verbose 日志并保留已采集的部分引用（属性路径逐条仍然有效，资源另有内容寻址文件备份兜底）。
- **路由层错误分类会丢弃 skill 自带的诊断字段** — `SkillErrorResponse.Build()` 只透传 `errorCode` / `error` / `skill` / `suggestedFixes` / `relatedSkills` / `retryStrategy` 六个字段，skill 在错误对象上额外返回的内容被静默丢弃。实测 `hybridclr_generate_step` 明明返回了 `available`（全部合法步骤名）与 `hint`，客户端却只收到 `"Unknown step 'bogus'."`，而附带的 suggestedFix 还写着"读消息里的枚举"——消息里根本没有枚举；`behavior` 的 `package` / `docs` 同样被丢。现由 `SkillResultHelper` 收集非保留字段并经 `Build(extra:)` 原样透传，匿名类型 / 字典 / `JObject` 三种返回形态均支持，提取失败降级为原行为。
- **枚举取值非法被误判为 `TARGET_NOT_FOUND`** — .NET 的枚举解析失败消息为 `Requested value 'X' was not found`，其中的 "not found" 会命中分类器的 not-found 规则，使"参数值不合法"被报成"目标对象不存在"，并附带 `gameobject_find` 建议，把调用方引向场景里去找一个根本不存在的对象。现新增在消息**开头**锚定的语义规则（`invalid` / `unknown` / `unsupported` / `malformed`），优先于 not-found 规则；仅匹配消息自身的判定词，不会被引号内嵌套的异常文本干扰。
- **job 不存在时建议去找 GameObject** — `job_wait` / `job_status` 传入未知 jobId 时归为 `TARGET_NOT_FOUND`，落到默认分支后建议 `gameobject_find` / `scene_get_hierarchy`。现按消息识别 job 语境，改为建议 `job_list` / `job_status` 并说明 jobId 不跨域重载存活。
- **域重载后首次查询包版本返回 `null`** — `PackageManagerHelper` 的包列表在每次域重载后异步重建，`GetInstalledVersion()` 在缓存落地前一律返回 `null`。而 `netcode_version` 在 `NETCODE_GAMEOBJECTS` 分支里把 `installed` 硬编码为 `true`，于是首次调用会返回 `installed:true` + `version:null` + `meetsMinimumFor25:null` 这种自相矛盾的结果，第二次才正常；`behavior_status` 同样受影响。现为 `IsPackageInstalled` / `GetInstalledVersion` 补同步兜底 `PackageInfo.FindForAssetPath("Packages/<id>")`，缓存未就绪时直接解析单个包。
- **`netcode_attachable_add` 的 `autoDetach` 逗号组合会静默写入错误值** — NGO 把 `AttachableBehaviour.AutoDetachTypes` 标为 `[Flags]`，却让成员取隐式顺序值（`None=0, OnOwnershipChange=1, OnDespawn=2, OnAttachNodeDestroy=3`）而非 2 的幂，因此 `OnDespawn,OnOwnershipChange` 按位或得到 `3`，恰好等于**另一个无关成员** `OnAttachNodeDestroy`。上游缺陷，但本 skill 的报错信息此前主动宣传 "comma-separated to combine"，等于引导调用方写坏字段且无任何提示。现直接拒绝含逗号的取值并说明原因，同时在合法与非法两条路径上都返回 `available` 取值列表。
- **备份 blob 损坏时 undo 只报 "Unknown failure"** — SHA1 校验失败会正确中止还原并把 blob 隔离为 `<hash>.corrupt`，但逐条明细里只有一句 "Unknown failure"，调用方无法区分"备份自身损坏"与其它任何失败——而这恰恰是最需要被明确告知的一种。现由 `WorkflowFileStore` 记录最近一次完整性失败原因，undo / redo 在无更具体错误时优先上报它。

### Changed

- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.4.1`。

## [2.4.0] - 2026-07-27

> **全仓审计 + 内核加固** —— 一轮覆盖全仓的审计后修完全部 P0 内核缺陷，并对 HTTP 服务层、工作流备份、错误分类三条主链路做了架构深化；同时新增 `behavior` / `hybridclr` 两个模块与 14 个跨模块 skill。技能总数 740 → 776，功能模块 52 → 54，模块文档目录 74。

### Added

- **`behavior` 模块（+10 skills）** — 对接可选包 `com.unity.behavior` 的反射桥接层：`behavior_status`、`behavior_graph_create` / `behavior_graph_list` / `behavior_graph_info`、`behavior_agent_add` / `behavior_agent_get` / `behavior_agent_list` / `behavior_agent_set_graph`、`behavior_blackboard_list` / `behavior_blackboard_set`。成员名对照 `com.unity.behavior` 1.0.16 源码（needle-mirror）逐一核对，全程反射、**不链接**该程序集，未装包时返回带 `package_install` 指引的明确 error 而非编译失败。**节点拓扑编辑（连线/增删节点）明确不做** —— 该部分 API 未公开且序列化格式不稳定。
- **`hybridclr` 模块（+12 skills）** — 对接 HybridCLR 热更新工具链：`hybridclr_install_status` / `hybridclr_status` / `hybridclr_validate_setup`、`hybridclr_settings_get` / `hybridclr_settings_set`、`hybridclr_generate_all` / `hybridclr_generate_step` / `hybridclr_aot_generic_refs`、`hybridclr_compile_dlls` / `hybridclr_copy_hotupdate_dlls` / `hybridclr_get_hotupdate_dlls` / `hybridclr_get_paths`。API 锚点对照 hybridclr_unity 8.12.0 的 Editor 源码（`SettingsUtil` / `HybridCLRSettings` / `Commands.*` / `InstallerController`），同样惰性反射解析 `HybridCLR.Editor` 程序集，从不静态链接。
- **UI Toolkit +6 skills** — `uitk_runtime_binding_add` / `uitk_runtime_binding_list`（把运行时数据绑定直接写进 UXML 资产，可重复执行为原地更新）、`uitk_worldspace_panel_create` / `uitk_worldspace_panel_get`（世界空间面板，6000.5+ 用 `PanelRenderer`、6000.2–6000.4 用 `UIDocument`）、`uitk_element_reference_get`（列举 `authoring-id` 并解析嵌套模板路径）、`uitk_uxml_upgrade`（批量跑已注册的 UXML upgrader）。
- **Netcode +6 skills** — `netcode_version`（报告 NGO 版本及 2.5+ 特性可用性）、`netcode_attachable_add` / `netcode_attachable_info` / `netcode_attachable_node_add`、`netcode_component_controller_add` / `netcode_component_controller_configure`，覆盖 NGO 2.5 的 AttachableBehaviour / AttachableNode / ComponentController。
- **`editor_playmode_step` / `editor_playmode_inspect`（+2 skills）** — 前者以 `EditorApplication.Step` 逐帧推进 Play Mode（1–100 帧）；因每次 Step 要到后续 Editor tick 才确认（以 `Time.frameCount` 校验后才发下一次），实现为异步 job，用 `job_status` / `job_wait` 取 `framesCompleted` / `frameCount` / `isPaused`。后者读取 GameObject 的运行时实况（transform、activeSelf/activeInHierarchy、可选某个组件的公开字段与属性），Play/Edit 两种模式都可用，响应带 `isPlaying` / `isPaused` 供区分。两者配合可逐帧断言状态变化。
- **截图 skill 新增 `returnImage` 参数** — `camera_screenshot` / `camera_sceneview_screenshot` / `scene_screenshot` 可选把 PNG 以 base64 随响应返回，供无文件系统访问的客户端（远程 / MCP）使用。**默认 `false`，既有行为完全不变**；`maxDimension` 默认 1280，超出 base64 体积上限时返回明确 error 并提示改小尺寸或改读文件——此时截图文件已正常落盘，只是内联负载失败。
- **17 个内核集成测试（5 个新文件）** — `BatchExecutorTests`(4)、`SkillRouterExecuteEndToEndTests`(3)、`SkillRouterFilterCacheTests`(3)、`SkillsModeManagerOneShotTests`(3)、`WorkflowBackupResilienceTests`(4)，覆盖批量执行、路由端到端、过滤缓存、one-shot 授权、工作流备份韧性。
- **两个 CI 检查脚本** — `.github/scripts/check_skill_frontmatter.py` 校验 SKILL.md frontmatter 结构与 description 长度（v2.3.0 曾因超限 skill 被发现器拒载而翻车）、`check_meta_files.py` 校验 `.cs`/`.uxml`/`.uss` 的 `.meta` 配对与 GUID 唯一性；编译矩阵新增对应 job，并为各 Unity 版本加上 Library 缓存。

### Changed

- **`/health` 改为 HTTP 线程快路径** — 此前 `/health` 也要排进主线程队列，Unity 一忙就连"服务器是否活着"都探不出来。现在由 HTTP 线程直接读一份 volatile 快照应答，并新增 `mainThreadIdleMs` 心跳字段区分「Unity 忙」与「服务器死」，以及 `workflowRecoveryMode` 字段暴露工作流历史是否处于恢复模式。首次全量刷新落地前快路径主动让位、回退到原有路径。
- **主线程队列拆分为 light / heavy 双通道** — 执行 skill、构建反射缓存、写盘一律归 heavy 通道（含 analytics / recommend），轻量查询走 light 通道不再被堵。heavy 通道每帧双闸门：最多 `MaxHeavyJobsPerFrame = 20` 个 job，且帧预算 `HeavyFrameBudgetSeconds = 0.012`；批量分块处理另加 `ChunkTimeBudgetMs = 12.0` 的时间预算（与 chunkSize 双闸门，且保证每帧至少推进一项，不会饿死）。
- **schema 响应加 gzip 与 ETag/304** — 大响应（`~143KB` 的 summary、`~618KB` 的完整 schema）在 HTTP 线程按 ETag 缓存压缩结果，小于 `GzipMinBytes = 4096` 或压不小的内容原样返回；ETag/304 补齐到慢路径，重复取 schema 不再重传全量。
- **路由层统一错误分类（`SkillErrorClassifier`）** — 在 SkillRouter 出口按错误上下文统一补 `errorCode` / `retryStrategy`：skill 已显式声明的透传不覆盖，未声明的由分类器推断，`TARGET_NOT_FOUND` / `MISSING_PACKAGE` 等此前预留的枚举真正启用。客户端因此能对"找不到目标"和"包没装"做出不同处置，而不是统一按未知错误处理。
- **README 新增「Built for Trust: The Governance Layer」章节与横向对比表** — 把散落各处的治理机制收拢成调用生命周期上的四道：执行前 `?mode=dryRun` / `?mode=plan` 预演、执行时三档模式 + 每个 skill 的风险元数据 + 按 skill 的 Allowlist、执行后 JSONL 审计留痕、出错后类型化工作流回滚。附与「典型 MCP bridge」「Unity 官方 AI Assistant」在权限粒度 / 审计 / 回滚粒度 / 执行前预演 / 批量事务五个维度上的对比表；表下明确声明：UnitySkills 一列的机制均可对照源码或直接调用端点验证，另两列来自 2026-07 的公开材料调研，描述的是一类工具而非特定项目，且可能已发生变化。`docs/SETUP_GUIDE.md` / `SETUP_GUIDE_CN.md` 各加一行交叉引用指向该节。
- **技能标注补齐与修正** — 24 个模块补齐 `RiskLevel`（`.cs` 内 +52 处，另 7 处既有值改写），12 个模块补齐 `TracksWorkflow=true`（+29 处，另 12 处改写），并修正 3 处把实际会写入的 skill 误标为 `SemiAuto` 的问题。缺 `TracksWorkflow` 意味着快照代码存在却从不触发——这些操作此前实际上不可撤销。
- **`uitk_uxml_upgrade` 改为反射绑定 `UxmlUpgradeService`** — 该 API 虽被 Unity 6.3 的 ScriptReference 收录，但**并非每个 6000.3 构建都随附**（6000.3.9f1 就没有），编译期硬引用会直接让整个包编译失败。现按反射绑定：类型在就正常执行，不在则返回带 `requiredUnityVersion` / `currentUnityVersion` 的 `SEMANTIC_INVALID` 拒绝。文档同步订正——处在 6000.3+ 不等于该调用可用。
- **计数同步** — `agent.md` / README / 主 `SKILL.md` 快照行统一为 776 skills / 54 模块 / 74 文档目录（主 SKILL.md 此前滞后在 738）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.4.0`。

### Fixed

- **工作流 blob 垃圾回收会误删仍在使用的备份（P0）** — 引用扫描漏掉了 `_currentTask`（正在进行、尚未落历史的任务），其备份可能在任务中途被回收，导致该任务无法撤销。现补入引用集，并加 `RecentWriteGrace = 10 分钟` 宽限期兜住刚写入尚未登记的 blob。
- **损坏的 blob 会被当作有效备份还原（P0）** — 新增 `VerifyBlobIntegrity`（SHA1 校验），还原前先验；不匹配的 blob 改名为 `<hash>.corrupt` 隔离，且清理逻辑不再回收隔离文件（它们是损坏的证据）。校验在写入任何东西之前完成，损坏 blob 不会污染项目。
- **工作流历史文件损坏后整段历史丢失（P0）** — 写入改为原子替换并保留 `.bak`，加载失败时回退到 `.bak`；仍不可用则进入历史恢复模式（`IsHistoryRecoveryMode`，经 `/health` 的 `workflowRecoveryMode` 暴露），而不是静默丢弃全部历史。
- **grant 令牌泄漏且长期有效（P0）** — 令牌改为 `finally` 清除，并加 TTL（`DefaultGrantTtlSeconds = 300`，最多 256 个存活，读取 pending 列表时惰性清扫过期项）；pending 槽位统一在 `finally` 释放，异常路径不再永久占位。
- **`job_wait` 会冻结编辑器存活探测（P0）** — 超时统一 clamp 到 `MaxWaitTimeoutMs = 2000`；对 `EngineDrivenJobKinds`（需引擎推进才能前进的 job，阻塞等待反而适得其反）立即返回当前状态，由调用方轮询。
- **审计日志写入（P0）** — 主线程预热所需解析，避免工作线程上触发跨线程调用；落盘改用 `File.Replace` 原子交换，进程中断不再产生半截日志。
- **Python helper 从不遵守服务端的重试指示** — 服务端的暂时性不可用（编译中 / 限流 / 队列满 / 服务已停）是以 HTTP 200 + 结构化错误体返回的，带 `retryStrategy: "wait_and_retry"` 和 `retryAfterSeconds`；而客户端旧的重试判定只看传输层异常（`_is_retryable_transport_error()`），这类响应根本不在它视野内，于是被当作终局错误直接抛给调用方。新增 `_structured_retry_after()`：命中 `_RETRYABLE_ERROR_CODES`（`COMPILING` / `RATE_LIMIT` / `QUEUE_FULL` / `SERVER_STOPPED`）、`retryStrategy == "wait_and_retry"` 或 HTTP 429/503 即重试，等待时长优先用服务端给的 `retryAfterSeconds`（缺失取 2s，上限 15s）；HTTP 429/503 即使 `errorCode` 不认识也照样重试，日后服务端在同一状态码下新增暂时性错误码无需同步升级客户端。重试次数耗尽时原样返回服务端最后一次的响应体，而不是合成一个假错误。同时抽出 `_post_skill_with_retries()` / `_timeout_error_result()` / `_connection_error_result()` / `_mode_result_from_outcome()`，`call` / `dry_run_skill` / `plan_skill` 三条路径共用同一套重试与错误构造逻辑。
- **YooAsset 7 个 collector skill 与 `validate_cleanup_empty_folders` 缺快照** — 这些会改动项目配置/删除文件夹的操作此前不进工作流历史，因而不可撤销；现已补齐快照。

## [2.3.0] - 2026-07-26

> **Unity CLI 集成** —— 接入官方 `unity` 命令行工具，让 AI 在 Unity 编辑器**关闭**时也能冷启动项目、传参启动、跑无头测试/构建。全程以用户在面板显式绑定为前提，未绑定即完全不生效。Advisory 模块 23 → 24。

### Added

- **Unity CLI 配置面板（`UnityCliWindow`）** — `Window ▸ UnitySkills → AI Config → Unity CLI Setup…` 二级面板：检测本机 `unity` 可执行文件、绑定当前项目、按特性粒度开关。绑定信息写入 `Library/UnitySkills/cli_config.json`（`schemaVersion` 1），**这是 AI 侧唯一的授权凭据**——文件缺失或 `enabled:false` 即视为该项目未开启 CLI。检测走后台线程 + 轮询收结果，遵守零跨线程调用 Unity API 的约束。
- **五个特性开关** — `coldStart`（冷启动/生命周期）、`openArgs`（`unity open --args` 传参启动）、`cliTest`（`unity test` 无头测试）默认开启；`cliRun`（`unity run` 批处理运行）、`cliBuild`（`unity build` 无头构建）默认**关闭**，旧配置缺键即为 `false`，必须在面板显式开启。
- **`UnityCliService`** — CLI 探测、项目绑定/解绑、特性读写、冷启动标记消费与注册表同步的服务层。
- **冷启动标记 `-unityskills-coldstart`** — 以 `unity open <project> --args -unityskills-coldstart` 启动时，本会话强制拉起 REST 服务器，无视用户的 Auto-start 偏好；标记每个编辑器会话只消费一次，不会覆盖中途的手动停止，后续 Domain Reload 仍走常规恢复路径。
- **`unity-cli` Advisory 模块（+1 文档）** — 纯指导文档、无 REST Skill，按五个特性开关分节：冷启动与存活探测的三步分诊（先查注册表 pid，`unity status` 仅作补充证据——无 Pipeline 包的运行中编辑器不会出现在其输出里）、`--args` 传参、无头测试、批处理运行、无头构建，并给出各自与 REST skill 的路由规则（交互式迭代走 REST，全量/编辑器关闭时走 CLI）。附一组明确的 DO NOT：不自行安装 CLI、不裸跑 `unity mcp`（会阻塞 shell 等待 MCP 客户端）、不解析人类可读输出（须 `--format json --non-interactive`）、不走 `unity command` / `unity pipeline` 路线（与 REST 能力重复）。
- **Python helper `get_cli_config()` / `wait_for_health()`** — 前者读取并校验绑定配置（未绑定或 `enabled:false` 一律返回 `None`，调用方单点判断即可），并以实际发现配置的目录纠正 bind-time 快照的 `projectPath`，避免项目移动后指向错误路径；后者在冷启动后每次重试都重置缓存客户端以重跑端口发现（8090-8100），默认超时 600s 以覆盖首次导入/编译。
- **注册表新增 `cliBound` / `cliPath` 字段** — `~/.unity_skills/registry.json` 供 AI 客户端跨项目发现"可冷启动"的实例；**仅用于存活判断，不作为授权依据**，授权只认项目自己的 `cli_config.json`。
- **快捷键命令 `UnitySkills/Open Unity CLI Setup`** — 可在 Edit ▸ Shortcuts 中自定义绑定。

### Changed

- **审计日志窗口跟随语言实时重建** — 主面板切换语言时 `UnitySkillsAuditWindow` 整树重建（含窗口标题），不再需要重开窗口才能生效。
- **审计日志窗口改用统一主题变量** — `AuditLogWindow.uss` 移除全部硬编码色值，改用主窗口 USS 的 `--color-*` 变量（C# 侧先加载主 USS 再加载本窗口 USS），与 `UnityCliWindow` 保持同一套视觉语言；徽章统一为描边胶囊，色彩只表语义。
- **设置抽屉新增 Unity CLI 分组** — 展示当前绑定状态并提供进入配置面板的入口，打开抽屉与切换语言时刷新。
- **全量清理代码注释** — 对 `Editor/`、`Tests/`、`unity-skills~/scripts/` 下 135 个 C#/Python 文件做了一次注释精简：删除复述下一行代码的注释、版本历史痕迹（`// --- NEW SKILLS (v1.5/CM3) ---`、`/// Now supports…`、分节标题里的 `(v1.9)` 等）、重构后遗留的过时文档与无信息量占位注释；保留解释"为什么"的设计约束、公共 API 的 XML 文档、分节导航注释与文件末尾作者标注。改动经代码指纹校验（剥离注释与空白后比对 SHA-256），确认未触及任何一行实际代码。
- **README advisory 模块计数订正** — 中英文 README 的 advisory 模块数由 23 更新为 24、模块文档总数由 71 更新为 72，与 `agent.md` 口径对齐。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.3.0`。

### Fixed

- **v2.3.0 发布检查修复** — `unity-cli` 的 `SKILL.md` 补齐 `## Exact Signatures` schema-first 声明（指向 `GET /skills/schema` / `unity_skills.get_skill_schema()`），修复 `SkillDocumentationConsistencyTests` 校验失败；`AuditLogWindow.uss` / `UnityCliWindow.uss` 移除 `-unity-font-style: bold` 触发的引擎合成粗体，改用字体自身字重，并将 `UnityCliWindow.uss` 补入 `UISkillsFontTests` 的检查名单；用 2022.3 编辑器重新烘焙内置 CJK 字体图集，补齐本版本新增 UI 文案的缺失字符。

## [2.2.1] - 2026-07-20

> **工作流核心重构（issue #49）** —— 修复大工作流下的性能崩溃，重做快照/撤销体系，并让设置类操作真正可回退。技能总数 738 → 740（运行时口径）。

### Added

- **`workflow_clear_history`（+1 skill）** — 永久清空全部工作流历史：所有任务、redo（已撤销）栈、以及内容寻址文件存储中的全部文件备份。标 `SkillOperation.Delete` + `RiskLevel=high`（受审批模式门控，`NeverInSemi`），返回 before/after 统计。**仅删除跟踪历史，不会撤销任何已应用到项目资产/场景/设置的修改。**
- **`asset_create_folder_batch`（+1 skill）** — 批量创建文件夹（`BatchExecutor` 范式），参数 `items` 为 JSON 数组 `[{folderPath}]`。
- **分级快照（`SnapshotType`）** — Created（新建资产/文件夹，只存路径/GUID）、Moved（`asset_move`，只存新旧路径，undo=移回）、Deleted（文件+`.meta` 移入内容寻址 store，undo 可完整恢复，**含 `.cs` 脚本**——旧实现无法恢复 `.cs`）、Modified（材质/SO/场景/uss/uxml/shadergraph 等，内容寻址备份 + 轻量 originalJson）、Setting（经 `WorkflowSettingRestorerRegistry` 恢复）。
- **内容寻址文件存储** — 工作流历史 `workflow_history.json` 不再内嵌资产 base64，改为内容寻址文件存储 `Library/UnitySkills/workflow_files/<sha1>`，历史 JSON 只存 `fileHash` 引用（`schemaVersion` 2→3，旧历史兼容读取）。
- **自动清理 `WorkflowAutoCleanConfig`**（EditorPrefs `UnitySkills.Workflow.*`）— 默认 MaxTasks=200 / MaxHistoryMB=32 / MaxTaskAgeDays=30 / MaxStoreMB=512 / StoreMaxAgeDays=7；在 `EndTask` 和 `LoadHistory` 后自动 trim。

### Changed

- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.2.1`。
- **设置类 skill 现在真实可回退** — `console_set_pause_on_error` / `console_set_collapse` / `console_set_clear_on_play`、`debug_set_defines`、`graphics_set_quality_level` / `graphics_set_default_render_pipeline` / `graphics_set_quality_render_pipeline` / `graphics_add_always_included_shader` / `graphics_remove_always_included_shader` / `graphics_set_shader_stripping`、`physics_set_gravity` / `physics_set_layer_collision`、`project_add_tag`。
- **CinemachineSkills 的 28 个写操作 skill 补齐 `TracksWorkflow=true`**（原本快照代码存在但从不自动触发）；`cinemachine_set_brain` / `cinemachine_set_blend` 补上缺失的 `WorkflowManager.SnapshotObject(brain.gameObject)` 快照（此前只 `Undo.RecordObject`，自动任务下不可回退），合计 30 个。
- **`uitk_write_file` 新建文件现在可回退** — 新建 `.uss`/`.uxml` 时记录 Created 快照（undo=删除、redo=重建）；此前只有覆盖已存在文件的分支会备份。
- **`scene_save` / `scene_create` 现在可回滚** — `scene_save` 覆盖已存在场景时把旧文件作为 Modified 快照备份。
- **undo/redo 返回逐快照明细**（`TaskUndoResult`：total/succeeded/failed/details/error），失败不再静默。

### Fixed

- **issue #49 后续审查修复** — 工作流 schema 升至 4，主文件与 `.meta` 独立内容寻址；自动清理保护仍被历史引用的 blob 并修正 `0=不限制`；补全非空目录、脚本/Shader/UITK/SO、场景 GameObject/Component 删除恢复；undo/redo 按逆序执行且部分失败保留可重试项；Router 业务失败不再提交历史；Cinemachine 快照改为实际组件；旧 base64 历史原子迁移。

- **大工作流性能崩溃（issue #49 核心）** — 删除自动任务的重复 `SaveHistory`（SkillRouter 每个自动任务原本保存两次）；删除 `SnapshotObject` 每 10 个快照的周期性全量保存；手动 workflow 期间加 dirty 检查（无新快照不保存）；移除语义错误的 `Undo.postprocessModifications` 被动捕获。
- **redo 对 Created / Moved 快照失败** — `RedoDeletedSnapshot` / `RedoMovedSnapshot` / `RedoCreatedSnapshot`（资产分支）原本按“重新执行原操作”实现，与 undo 压入 redo 栈的反向快照方向不符（如 undo 建文件夹后 redo 要求文件夹仍存在），导致 redo 返回 “Unknown failure”。改为复用对应的 undo 逻辑（Created/Moved/Deleted 的 redo 与 undo 互为镜像），redo 现对全部快照类型正常，多次 undo/redo 往返稳定。
- **`asset_create_folder` 父目录不存在时假报成功** — `AssetDatabase.CreateFolder` 失败时返回空 guid 并自行抛一条 console error，但旧代码不检查返回值，仍返回 `success=true` 并对未创建的文件夹记录工作流快照。现检查空 guid 并返回明确 error（与 `asset_create_folder_batch` 行为对齐），不再假报成功、不再记录无效快照。
- **失败/无变更的自动任务污染工作流历史** — `WorkflowManager.EndTask` 原本无条件把当前 task 加入历史，导致 `TracksWorkflow=true` 的 skill 即使失败或无快照也留下一个 `changes=0` 的空任务（`EndTask` 注释描述的“仅记录有意义任务”从未真正实现）。现跳过零快照 task，历史更干净、undo/redo 导航不再被空条目干扰。

### Known Limitations

- `scene_save` 的 undo 恢复磁盘 `.unity` 文件，打开中的场景需手动 Reload Scene 才生效。
- 未保存过的场景中新建的对象，`GlobalObjectId` 跨编辑器重启会失效，undo 会在明细中标记为失败。
- 外部副作用（Package Manager 等）无法回滚。

## [2.2.0] - 2026-07-18

> **Community PRs**：本版本主要内容来自社区贡献，感谢以下 PR 作者：PR #45（客户端多实例发现）、PR #47（PrimeTween Free 支持）、PR #48（TypeCache 加速扫描）。

### Added

- **PrimeTween Free 支持（+5 skills，共 738）** — 新增 `primetween_get_status` / `primetween_get_config` / `primetween_list_factories` / `primetween_generate_tween_script` / `primetween_generate_sequence_script` 五个 Skill，基于反射发现 PrimeTween 工厂方法并生成生命周期感知的 Transform/Sequence 补间 MonoBehaviour 脚本；安装包为 `com.kyrylokuzyk.primetween`，全反射实现无编译期依赖。同步新增 `primetween` 功能文档模块与 `primetween-design` 架构设计模块，覆盖 PrimeTween 1.4.6 的工厂句柄、序列组合、回调、取消、异步/协程等待与 `PrimeTweenConfig` 配置规则。(PR #47)

### Changed

- **Skill 扫描改用 TypeCache 索引** — `SkillRouter` 与 `UnitySkillsWindow` 不再在 Domain Reload 后枚举全部程序集类型，改为 `TypeCache.GetMethodsWithAttribute<UnitySkillAttribute>()` 直接定位 Skill 方法，降低大项目反射开销与启动延迟；窗口刷新与路由器使用同一索引路径，避免重复枚举。(PR #48)
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.2.0`。

### Fixed

- **多开 Unity 时优先连接当前项目实例** — `unity_skills.py` 自动发现逻辑现在会按当前工作目录匹配 `registry.json` 中的项目路径，优先选择属于当前项目的实例，再按心跳新鲜度排序；避免多项目同时运行时客户端连到错误的 Unity 实例，失败仍回退扫描端口 8090-8100。(PR #45)
- **PR#47 后续审查修复** — 合并 PrimeTween 后的审查修复：消除 `PackageInfo` 二义性（显式使用 `UnityEditor.PackageManager.PackageInfo`）、`FindType` 复用 `SkillsCommon.FindTypeByName`、补录遗漏的 `PrimeTweenSkills.cs.meta`、并将 README / agent.md / SKILL.md 中的技能计数统一修正为运行时口径 738。(f81f8e0)

## [2.1.3] - 2026-07-13

### Fixed

- **Unity 6000.5 编译失败（CS0619，30 处）** — Unity 6000.5 把 `Object.GetInstanceID()` 与 ObjectChangeEvents 的 `instanceId` / `newParentInstanceId` 系列字段从警告级过时升级为**错误级过时**（要求改用 `GetEntityId()` / `entityId`），导致 2.1.1 新增的 `SkillSceneDiff` 与 `EditorChangeTrackerService` 在 6000.5 上无法编译。两文件统一改走既有兼容层 `UnityObjectIdUtility`（`#if UNITY_6000_4_OR_NEWER` 用 entityId，旧版回退 instanceId 字符串）：
  - `SkillSceneDiff` 的进程内去重键（快照字典/HashSet）与 JSON 输出句柄由 `int instanceId` 迁移到稳定 `entityId` 字符串；sceneDiff 的 `changed`/`added`/`removed` 对象现输出 `entityId`（旧版另附非零 `instanceId`），与 SKILL.md「6000.4+ 用 entityId 定位」契约一致。
  - `EditorChangeTrackerService` 的 catalog 改为 entityId 键、事件按版本取 `entityId`/`instanceId`，**顺带修复其在 Unity 6000.4+ 上因 `ObjectIdToObject` 恒返回 null 而无法解析变更对象的潜在功能缺陷**。
- **Unity 2022.3 面板缺字（`余 剩 遥`）** — 2.1.1 新增的遥测 UI 文案（"剩**余**"/"**遥**测"）引入了预烘焙静态 CJK 字体图集未包含的字形，Unity 2022 走静态图集路径时面板掉字（Unity 6 走动态 TTF 不受影响）。用 2022 编辑器重新烘焙 `UnitySkillsCN-UI.asset`（893 字，GUID 不变），补齐缺失字形。

### Changed

- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.1.3`。

## [2.1.2] - 2026-07-13

### Fixed

- **CI EditMode 测试在纯净工程下必挂两处** — `NewCapabilitiesTests` 首次纳入编译矩阵（tag `v2.1.1`）即全线红。两处均为测试隔离缺陷、与产品/运行时代码无关：
  - `BatchDiff_DeleteExistingObject_ReportsRemoved` — fixture 未强制 Bypass 模式，`gameobject_delete`（never-in-semi）在默认 `auto` 模式下被门禁拦为 `MODE_FORBIDDEN` 空操作，删除从未发生、`sceneDiff.removed` 恒为 0。此前仅因作者机器 EditorPrefs 残留 Bypass 才通过，CI 空工程默认 `auto` 即暴露。现于 SetUp/TearDown 保存并切换到 `SkillsOperatingMode.Bypass`（对齐 `DeepInspectorSkillTests` 等同类 fixture）。
  - `BuildPlayer_ExplicitScenesValidate` — 硬编码假设 `Assets/Scenes/SampleScene.unity` 存在于磁盘，CI 临时空工程无此文件。改为自建自清理临时场景（`Assets/Temp/BuildPlayerValidation_<guid>.unity`），不再依赖宿主工程布局。

### Changed

- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.1.2`。

## [2.1.1] - 2026-07-13

### Added

- **Analytics 面板按时间窗删除遥测数据** — Analytics 标签页工具栏新增红色垃圾桶图标按钮，可按当前所选时间窗（`1h`/`24h`/`7d`/`all`）删除遥测记录：`all` 清空主日志 + 全部滚动文件，其他窗仅删除 `ts >= cutoff` 的窗内记录、窗外数据保留。服务层 `SkillTelemetryService.DeleteWindow` 在写锁内先 flush 队列再改写，防并发 `Record` 回写；删除后清空 analytics/recommendation 缓存并即时刷新面板。删除前弹确认框（带时间窗名），成功后提示已删/剩余条数。

### Changed

- **全部脚本追加制作者水印** — 为项目内全部 128 个 C# 脚本（`SkillsForUnity/**/*.cs`）与 Python 客户端 `unity_skills.py` 在文件末尾追加一行制作者标记注释（`Producer:Betsy`），以行注释形式置于文件最外层、不影响任何编译或运行逻辑；追加操作幂等（重复执行不会叠加）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.1.1`。

## [2.1.0] - 2026-07-08

### Added

- **`build_player` 异步出包 Skill** — 基于 `BuildPipeline.BuildPlayer` 与现有 Job/Event 通道构建 Player，支持当前或显式 BuildTarget、场景列表、Development 与项目内安全输出路径，并返回 BuildReport 汇总。
- **`editor_play_capture` 运行时验证 Skill** — 自动进入 Play Mode、按时长采集去重后的 Error/Exception/Assert、按需截取 Game View、退出并生成 `healthy` 汇总；状态可跨 Domain Reload 恢复。
- **ScriptableObject 序列化属性路径写入三件套（+3 skills，共 729）** — 原 `scriptableobject_set` 是纯反射实现,只认顶层 public 字段的字面名,嵌套 serializable class、数组/List 元素、资产引用(ObjectReference)、private `[SerializeField]` 字段全部改不动——恰是游戏配置 SO 的主体,AI 只能退回现写 Editor 脚本。新增 `scriptableobject_set_serialized_property`(assetPath + propertyPath + value/valueAssetPath/valueObjectType),复用组件侧已有的 `SerializedPropertySkillUtility` 引擎,原生支持 `nested.field`、`items.Array.data[2]`、`items.Array.size` 扩容、按 assetPath 的资产引用赋值与置空、enum 按名、Color/Vector/Rect/Bounds 等全类型;配套 `scriptableobject_get_serialized_properties`(枚举全部属性路径,先看再改)与 `scriptableobject_set_serialized_property_batch`(BatchExecutor 批量)。实机全类型矩阵 9/9 通过并经 export 验证磁盘落盘。
- **`POST /skills/batch` 跨技能聚合执行端点** — AI 连续 N 个异构操作原需 N 轮工具调用 + N 次 HTTP。新端点一次请求顺序执行 ≤50 步(`{steps:[{skill,args}...], continueOnError}`),每步走完整单技能管线(校验/权限门/undo/审计,独立 undo 组);默认 fail-fast(失败步之后返回 `skipped`),`continueOnError=true` 跳过失败步,授权类响应(`MODE_RESTRICTED`/`CONFIRMATION_REQUIRED`)无论开关一律中断并在该步 error 里透传 grant token;`?mode=dryRun` 整序列预演(逐步校验、从不中断)。后续迭代补齐步间引用与事务:任意深度 `args` 里 `{"$ref":"$N.path"}` 取第 N 步 unwrap 后 result 的 `SelectToken`(解析失败该步 `SEMANTIC_INVALID`,dryRun 下做结构校验并记入 `refsValidated`);`?mode=transactional` 全有或全无,任一步失败经 Unity Undo 回滚已执行步并返回顶层 `status:"rolled_back"`,MutatesAssets 步标 `rollbackReliability:"partial"`(磁盘资产写入 Undo 无法完全回滚)。
- **HTTP 线程直答已缓存 GET(快速通道)+ ETag/304 协商缓存** — 全部请求(含已缓存的 schema/manifest)原先都排队等主线程唤醒(KeepAlive 50ms 轮询节奏),单请求 60-95ms。现 `GET /skills`/`/skills/schema` 命中服务端缓存字符串时由 HTTP 线程直接写回(零 Unity API,不违跨线程硬约束),实测 70ms→1.3ms;响应带内容哈希 `ETag`,`If-None-Match` 命中返 304 空体(etag 绑定缓存字符串引用,域重载/Refresh 后自动失效)。`/health` 保持走主线程队列(主线程存活探针语义)。
- **`GET /skills?brief=1` 目录层(第 0 层 schema)** — summary 层 143KB≈35K token 作为"每会话首取"认知税过高而典型会话只用少数技能。新增按模块分组的技能名目录(729 技能/49 模块,实测 19KB≈3.4K token,约 summary 的 1/10),配合 scoped schema 组成"目录锁模块→按模块拉签名"的低成本链路,典型会话认知成本 35K→约 10K token;融入 filtered 输出缓存,自动享受快速通道与 ETag。
- **Python 客户端:`search_skills()` 本地检索、registry 优先端口发现、ETag+磁盘缓存** — ① `search_skills(query, category, limit)` 在缓存的 summary 上做本地多词 AND 检索,143KB 留在磁盘、只有命中条目进上下文,CLI 支持 `--search`;② 端口发现原先盲扫 8090-8100,现优先读 registry.json 心跳新鲜条目直连(实测构造 0.029s),失败自动回退扫描,并砍掉构造期重复的 /health;③ summary/full schema 缓存落盘 `~/.unity_skills/cache/`(键含 instanceId 防多项目串缓存),跨进程命中 0.008s,TTL 过期带 `If-None-Match` 重验,304 续期——CLI 短进程模式从"每进程重拉 604KB"变为磁盘/304 复用。
- **`SerializedPropertySkillUtility` 引擎补 Gradient/AnimationCurve/flags enum 分支** — 共享引擎新增 `gradientValue`(colorKeys/alphaKeys/mode JSON)与 `animationCurveValue`(keys/pre/postWrapMode JSON)写入;flags enum 支持逗号/竖线分隔多名组合与 raw 数值(经 enumValueIndex↔intValue 往返求各常量底层值后 OR,兼容无 managed FieldInfo 的原生组件属性)。`component_set_serialized_property` 同步受益,组件侧回归通过。
- **`GET /events` 长轮询事件通道** — AI 原先只能靠轮询 `/compile/status` 感知编译结果。新增 500 条内存环形缓冲的事件通道,`since`/`cursor` 续拉、`timeout`(默认 25s,clamp 1–55)、`types` 过滤;事件类型含 `compilation_started/finished`(携带前 5 条 `firstErrors`)、`before/after_domain_reload`、`server_restored`(payload 带 `lastCompilation` 作重连锚点)、`playmode_changed`、`console_error`(20/s 节流 + `droppedSinceLast`)、`job_completed/failed`。`seq` 跨 domain reload 单调不回退,reload 丢弃在途事件时以 `dropped:true` 标记。长轮询整程跑在 ThreadPool 线程、不进主线程队列,挂起的长轮询不阻塞 `/health` 与其它请求。
- **`GET /compile/status` 编译结果反馈服务** — `script_*` 写入触发 Domain Reload、服务短暂 503/504 后,无需重读文件即可拿到上次编译结论:`{status, isCompiling, isUpdating, domainReloadPending, lastCompilation:{finishedAtUtc, durationMs, success, errorCount, warningCount, errors:[{file,line,column,message,assembly}], warnings, truncated}}`;`errors` 上限 200、`warnings` 上限 50。`lastCompilation` 经 `SessionState` 跨 reload 存活,服务恢复后 pass/fail 与精确错误行仍在。
- **写操作可选语义 sceneDiff(`?diff=1`)** — 单个写型技能追加 `?diff=1`,成功响应携带顶层 `sceneDiff` 概述场景增量:`{changed:[{target:{name,type,instanceId}, changes:[{path,before,after}], truncated}], added, removed, captureLimited}`,无需 follow-up 读取即可确认改动符合预期。属性路径带类型前缀(如 `Rigidbody.m_Mass`);捕获上限 20 对象 × 每对象 50 条变更(`captureLimited`/`truncated` 标记截断)。
- **面板新增 Analytics 标签页 + 遥测开关** — 服务端遥测(`Library/UnitySkillsTelemetry.jsonl`,记录技能名/agent/模式/成功与否/耗时,**不含参数或字段值**;1MB×4 滚动;写入走线程池 worker、路径主线程解析确保 flush 零 Unity API)此前只有 `GET /analytics` 一个 REST 出口,人类在面板看不到。新增第 4 个标签页 Analytics(复用同一聚合与 30s 缓存,仅在标签激活/切换时间窗/手动刷新时拉取,绝不落在 500ms live tick 上):汇总卡片 + 最常用/高失败率/最慢/错误码/最近错误五张表 + 时间窗下拉(1h/24h/7d/all)+ Reveal log。遥测默认开启,**设置抽屉 Runtime 组新增开关**(EditorPrefs `UnitySkills_TelemetryEnabled`)可随时关闭;数据仅存本地,绝不外传。
- **可配置编辑器快捷键 + 冲突检测** — 面板命令统一注册在 `ShortcutActions.cs`(Unity 官方 `[Shortcut]` 特性,出厂不绑定默认键,开箱零冲突),设置抽屉 Shortcuts 节自动枚举;用户绑定由 ShortcutManager profile 持久化(不写 EditorPrefs)。改绑时遍历全部已注册 shortcut 做冲突检测并提示冲突命令名;只读 profile 给出明确指引。首批可绑定:打开主面板 / 打开审计日志。
- **`editor_get_changes` 持久化编辑器变更日志(+1 skill)** — 读取常驻的编辑器变更流水(`Library/UnitySkills/editor_changes.jsonl`,500 条环形缓冲、跨 domain reload 存活),替代解析 `.unity` YAML。用于"用户趁 AI 不在时手改了工程 / 外部文件变动 / 请用户手动改编辑器后"的场景:返回比 `since` 新的场景结构/属性摘要与导入/删除/移动的资产路径;`types`(all/scene/file/undo/lifecycle)与 `source`(all/editor/manual/rest)过滤,`_restDepth` 标记区分 REST 触发与手动编辑。
- **`gameobject_set_sibling_index` 技能(+1 skill)** — 设置 GameObject 在父物体子级(或无父时场景根级)中的同级索引,支持 name/instanceId/path;index 越界自动 clamp 并在响应里以 `clamped=true` 标记。

### Changed

- **遥测反哺 `/skills/recommend`** — 最近 7 天有效执行样本达到门槛后，对长期高失败 Skill 做最多 3 分的有限降权并附失败率/耗时提示；权限和参数类客户端错误不计入，关闭遥测时保持纯语义排序。
- **开发中的示教录制宏系统在发布前被变更追踪取代(对已发布用户无影响)** — 本轮迭代曾引入 `macro_record_*` / `macro_save/list/get/delete/run` 一组示教录制→回放技能(`MacroRecorderService` 等约 2700 行),随后在发布前整体移除,改由被动、只读的 `editor_get_changes` 变更日志承接"感知编辑器改了什么"的诉求。这套宏系统自始至终只存在于开发分支、从未进入任何已发布版本(上一发布版为 2.0.9),故从 2.0.9 升级的用户不受影响。二者能力边界不同:变更日志只观测、不回放;"录制并回放可复用宏"这一能力本次不随包提供。
- **`POST /skills/batch?diff=1` 聚合净变化** — 跨步保留首个 before 与最终 after，新建后修改只报 added，事务模式在回滚后生成最终 sceneDiff。
- **SKILL.md 调用链路按任务形态分流** — 原文档"每会话必先拉 summary(35K token)"与"不确定才查 schema"两条指引互相矛盾,且 token 大头(上下文认知成本)未被既有网络层优化覆盖。重写为四层择廉取用:意图明确→`/skills/recommend`(2-5KB,带参数 schema,扶正为首选)或已知技能直接 dryRun;一两个领域→brief 目录+scoped;探索式/跨模块才拉 summary;full(618KB)标注 rare。并补充 `search_skills` 本地检索与磁盘缓存说明。
- **string 参数自动接受原生 JSON 数组/对象** — batch 系技能签名为 `string items`,AI 按直觉传原生 JSON 数组时原先抛 "Can not convert Array to String" 的 TYPE_MISMATCH 且零指引(高频首踩坑)。现目标参数为 string 且传入 JArray/JObject 时自动 `ToString(Formatting.None)` 降级(技能内部本就会 Parse 回来,无损),其他类型严格性不变。
- **did-you-mean 参数建议补语义组第三级兜底** — 原两级匹配(6 技能硬编码别名表 + Levenshtein≤3/互为子串)对"语义同义、字面不相近"的参数名系统性失效(全库路径类参数 60+ 命名变体,实测 `assetPath`→`savePath` 编辑距离 4 零建议)。前两级无结果时按驼峰拆词取共享 token(path/name/id 等)纳入建议,`assetPath`→`savePath` 现可给出 suggestions;前两级有结果时行为不变(零噪音增量)。
- **Python `call()` 透传结构化纠错字段** — 官方客户端原先把服务端错误响应剥成 `{success, error, message:''}`,`errorCode`/`details`(unknownParams suggestions/allowedParams)/`suggestedFixes`/`retryStrategy`/`relatedSkills` 全部丢弃,服务端整套容错投资到不了走 Python 通道的 AI 手里。现存在即透传,恒空的 `message` 移除。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.1.0`。

### Fixed

- **Unity 6 Advanced Text Generator 拒绝静态 CJK FontAsset** — Unity 6 的 ATG 文本路径不支持 `UnitySkillsCN-UI` 静态 FontAsset，会持续输出 `Advanced text system cannot use/render using static font asset` 并导致中文无法渲染。现按编辑器版本选择同一份自定义字体的绑定方式：Unity 6 通过 `FontDefinition.FromFont` 直接绑定 `UnitySkillsCN-Regular.ttf`，由 ATG 管理动态字体数据；Unity 2022 继续使用预烘焙静态 FontAsset，保留其图集/材质不会被卸载的稳定性。
- **`scriptableobject_import_json` 裸 JSON 假成功** — `EditorJsonUtility.FromJsonOverwrite` 要求根层为原生类名包装(SO 即 `{"MonoBehaviour":{...}}`,与 export 对称),传裸字段 JSON 时静默 no-op,但技能仍无条件 SetDirty+SaveAssets 并返回 `success=true`——AI 以为写入成功且事后不可感知。现根层无包装键自动包一层(兼容已包装格式),并以写前/写后序列化快照比对做写入效果校验,零变化时返回 `warning` 提示字段未匹配。
- **`?mode=`/`?dryRun=` 拼错静默真执行** — `mode=dry_run`/`validate`/`dryRun=1` 等未知值原先被静默忽略、请求当真执行并返回 success,AI 以为在预演、实际场景已被改(全部容错缺口中唯一"格式错误→静默破坏性执行"路径)。现未知值返回新错误码 `INVALID_MODE`(400,附 received/validValues)且不执行,实机验证含副作用检查(对象确未创建)。
- **`verbose` 类型错落 INTERNAL 死循环** — `{"verbose":"yes"}` 原先在 `ToObject<bool>` 裸抛落通用 catch,返回 `INTERNAL "[Transactional Revert]"` + `wait_and_retry`,AI 按策略傻等重发同一坏 body。现宽容解析 "yes"/"1"/"no"/"0" 等字符串,不可解析时返回 `TYPE_MISMATCH` + `fix_and_retry` 并明示需要 boolean。
- **DryRun/Plan 内部异常误报 INVALID_JSON** — 两处 `catch(Exception)` 把合法 JSON 下语义校验的 NRE 等也报成 "Invalid JSON" + `fix_and_retry`,误导 AI 反复修一个没问题的 body。对齐 Execute 先例细分:`JsonException`→INVALID_JSON,其余→INTERNAL+真实异常消息+abort(防两种循环)。
- **`/skills/batch` 步间对象不可见** — batch 各步共享一个 POST job,`GameObjectFinder` 的请求级场景缓存只在整个 POST 结束后失效,后步按 name 查不到前步刚创建的对象(实测:单步成功、batch 内同参数失败)。现每步 Execute 后即失效场景缓存,建-改-删 5 步回归全绿。
- **Play 模式切换后面板中文掉字(TextCore atlas material 被回收致 MissingReference)** — 进出 Play 模式会让 UI Toolkit 回收 CJK FontAsset 的 atlas material,存活的编辑器窗口 TextElement 仍引用它,触发 MissingReference 与掉字。`UISkillsFont` 现在在 Play 模式切换后重建并重应用字体,从机制上规避回收窗口。
- **`EditorUiScheduler` 渲染期 `delayCall` mutate 抛 `InvalidOperationException`** — 周期 tick 推迟到 `delayCall` 执行时,若恰逢 repaint/`generateVisualContent`,个别 mutation 仍可能抛 `InvalidOperationException`。现对该异常做幂等吞噬,避免一次命中滚成高频 Console 循环(延续 issue #44 的收口)。

## [2.0.9] - 2026-07-04

### Fixed

- **`UnitySkillsWindow` 周期性 UI 刷新触发 `InvalidOperationException` 死循环(issue #44)** — 主窗口 4 处 `schedule.Execute(...).Every(...)` 周期 tick(500ms 的 footer/topbar 状态刷新、500ms 的 topbar 响应式自愈、1000ms 的待批权限 banner、1000ms 的 Settings 抽屉权限轮询)都在回调里直接改 visual tree(`label.text=`、`AddToClassList`/`RemoveFromClassList`)。该回调运行在 panel 的 update 阶段,与 EditorWindow 的 layout/repaint(`generateVisualContent`)可能重叠,命中时抛 `InvalidOperationException`;因为是周期 tick,一次命中就滚成高频 Console 循环,面板常开几秒即可堆到 999+。新增 `EditorUiScheduler.RepeatSafe` 收口:仍用 `element.schedule` 绑定生命周期(detach 自动暂停/attach 自动恢复),但把实际 mutation 推迟到 `EditorApplication.delayCall`(帧间安全点)执行,并对多次排队做合并、对已销毁的 panel 做双重判空;4 处 tick 全部改用该 helper,主 tick 额外在 `OnDisable` 里显式 `Pause`,避免窗口关闭后继续排队刷新。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.0.9`。

## [2.0.8] - 2026-06-27

### Added

- **`?summary=1` 轻量认知 manifest 端点(第三层 schema 取用)** — 此前 agent 取技能清单只有两个粒度:全量 `/skills/schema`(~618KB/~150K token,含每技能参数 schema)或 scoped `/skills/schema?category=`(~13–44KB/类,只看一个模块,易致跨模块盲选)。新增 `GET /skills?summary=1`(也接受 `?includeSchema=false`,对齐 `/skills/recommend` 既有约定),返回每技能 `name`/`description`(完整,非截断)/`category`/`operation`/`riskLevel` 五字段,实测 ~143KB/~35K token(全量约 23%),服务端按 query 缓存。省 token 的来源是省掉 `parameters`/`tags`/`outputs` 等执行细节字段,描述本身保留全文以保认知完整(awareness 层无 `parameters` 字段,描述里的参数提示不与之冗余,截断反损认知);执行前由 dryRun gate 补精确参数。供 agent 首次拉取做**完整项目认知**(全部 726 技能 + 各干什么),执行前再拉 scoped 补精确参数,省 token 不损认知。裸 `/skills` 保持全量(向后兼容)。
- **`get_skills_summary()` Python helper** — 镜像 `get_skill_schema` 的进程内 300s 缓存模式拉取 lite 认知层,重复调用 0ms 缓存命中、不重复付 token。

### Fixed

- **`TryConsume` 改为先校验后删除,合法 token 不再被误销** — `ConfirmationTokenService.TryConsume` 原 `TryRemove` 在 expiry/skillName/argsHash 三项校验**之前**执行,导致合法、未过期但 args 哈希不匹配(客户端 JSON 键序/空白差异、多带字段)的 token 被直接销毁,用户被迫从头走确认流。改为 `TryGetValue` → 三项全过 → `TryRemove`,失败不删;更符合自身 docstring("Successfully consumed tokens are removed")。过期 token 改由 `CleanupExpired()` 清理。
- **非法 JSON 返 `INVALID_JSON`/`fix_and_retry`,不再误报事务回滚致 agent 死循环** — `SkillRouter.Execute` 的 `JObject.Parse`(在 `ValidateParameters` 内)对非法 body 抛 `JsonReaderException` 时落入通用 `catch(Exception)`,返回 `INTERNAL` / `[Transactional Revert]` / `wait_and_retry`,agent 按 `wait_and_retry` 死循环重发同一坏 body。新增 `catch(JsonException)` 返 `InvalidJson` + `fix_and_retry`(对齐 `DryRun` 既有处理);parse 发生在变异/undo 之前,无需事务回滚。
- **`wait_for_job` 改轮询 `GET /jobs`,不再 `Thread.Sleep` 冻结主线程堵 `/health`** — Python `wait_for_job` 原调阻塞式 `job_wait` 技能,其 `Thread.Sleep(25)` 循环跑在 Unity 主线程,冻结编辑器并堵住 `/health` 与所有并发请求最长 60s(Python 默认;`/health` 也在主线程 `ProcessJob` 处理,故一并被堵)。改用 `poll_job` 轮询 `GET /jobs/{id}`(短读 + 客户端指数退避),主线程在轮询间保持空闲,`/health` 持续响应。保持 `job_wait` 返回形态(`success`/`status`/`reportId`/`report`/…)兼容;`success` 改为仅 `completed` 为真(旧 `job_wait` 恒真,更严格)。

### Changed

- **scoped schema/manifest 按查询缓存** — `?category=` 等 filtered 输出原先每次重建 + 序列化全部技能,是 agent 省 token 的主路径却被反复重算。改用 `ConcurrentDictionary` 按规范化 query(小写化 key+value、排序)缓存(`_filteredOutputCache`),`Refresh`/域重载时清。实测 20 并发 scoped 22ms→7ms(0.8×,原 2.66×);内容字节确定,缓存安全。
- **SKILL.md 三层 schema 取用指引** — 纠正"`/skills/schema` 不支持按 category 过滤"的过时说法(实际 `GetFilteredSchema` 已支持);改为三层模型:`?summary=1` 首取轻量认知 → 全量按需 → scoped 按模块;强调 scoped 是细节补充非认知替代,单独用会致跨模块盲选。体积标注 578KB→618KB。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.0.8`。

## [2.0.7] - 2026-06-27

### Fixed

- **`package.json.meta` 与上游 `unity-mcp` 的 GUID 冲突(issue #41)** — `SkillsForUnity/package.json.meta` 的 GUID `a2f7ae0675bf4fb478a0a1df7a3f6c64` 与本项目 fork 上游 `com.coplaydev.unity-mcp` 的 `package.json.meta` 逐字节相同(fork 时连同 `.meta` 一起带过来未重新分配),两包同装时 Unity 把两包资产判为同一 ownership、触发 6 条 missing script 警告。替换为独立 uuid4 GUID `4a81947acf6349c4b37a44f35a71d7e8`(通过启发式自校验、全仓库无外部引用;本包 Skills 靠反射发现、不依赖 GUID 引用,替换不破坏内部链路)。全量对照上游 883 个 `.meta` GUID,确认本仓库与其零交集。

### Changed

- **`/metacheck` 新增"已知第三方包 GUID 黑名单"检查** — 此前 metacheck 只能靠启发式抓"可猜测的伪 GUID",查不出 fork/衍生场景下与上游逐字节相同的确定性冲突(此类 GUID 格式规范、不命中任何伪随机模式,启发式审计会误判合格)。新增步骤 2b,维护已知冲突 GUID 表并把上游 `unity-mcp` 的 `package.json.meta` GUID 列为首条记录,同时给出"克隆上游一次性收集全部 GUID 扩充黑名单"的方法,堵住该盲区。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.0.7`。

## [2.0.6] - 2026-06-23

### Fixed

- **macOS 下面板部分中文字体显示异常(掉字)** — 主面板/审计/Allowlist 三个 Editor 窗口在 macOS 上会出现个别常用汉字渲染成空白(如 `全局更新` → `全 新`、`全局安装` → `全 安装`、`自定义 Agent` → `自 义 Agent`、`卸载` → `载`),掉的字是字形级、稳定但"随机"(局/更/卸/定 等),与字号/加粗/截断无关。根因是 Unity UI Toolkit 在 macOS 上把 CJK 字形按需光栅化进**编辑器共享的动态字体图集**,图集扩容/重排时个别字形拿到失效 UV → 渲染为空白(同一 `.mini-btn.install` 类下 `项目安装` 正常而 `全局安装` 掉字,可证为字形级而非样式问题)。现改为给三个窗口根节点绑定**自带的 CJK 字体**(`UISkillsFont.Apply` → 运行时 `FontAsset.CreateFontAsset`,独立多图集,不再与编辑器共享图集争用),从机制上消除掉字;字体缺失时安全回退到编辑器默认字体,不影响窗口可用性。

### Added

- **内置 CJK 字体(`Editor/UI/Fonts/UnitySkillsCN-Regular.ttf`)** — 基于 [Maple Mono](https://github.com/subframe7536/maple-font) 的 CN 变体(v7.9,CN 汉字源自 [Resource Han Rounded](https://github.com/CyanoHao/Resource-Han-Rounded))**子集化**而来:仅保留 ASCII/拉丁、常用标点与 UI 符号、以及 `GB2312 ∪ 面板实际用到的全部 CJK`(约 7.5k 字形,~5MB,源字体单权重约 18MB),并移除编程连字、将字体族重命名为 `UnitySkills CJK`(避免与用户已装 Maple 冲突)。
- **开源许可合规** — 字体遵循 **SIL Open Font License 1.1**;`Editor/UI/Fonts/` 内随附完整 `OFL.txt`(含原始版权声明)与 `THIRD-PARTY-NOTICES.md`(注明来源、所做修改与合规说明)。字体(含运行时派生的 FontAsset)仅以 OFL 1.1 分发,不并入项目自身许可;Maple Mono 未声明 Reserved Font Name,故子集化与重命名均符合 OFL 第 3 条。

### Changed

- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.0.6`。

## [2.0.5] - 2026-06-19

### Changed

- **SKILL.md description 中英双语化(触发层本地化)** — 按 Anthropic Agent Skills 官方最佳实践,重写全部 71 个顶层 `SKILL.md`(根入口 + `skills/SKILL.md` index + 69 个模块)的 frontmatter `description`,统一为「第三人称:做什么(what)+ `Use when` 触发场景(when),关键术语自然嵌入句中,适度 pushy 对抗 undertrigger」,并补齐**中文触发从句**(做什么 / 当用户要…时使用)。修复纯英文触发词导致中文输入下模块长期"零触发"的本地化缺口(社区 issue #68086);所有 description 仍 ≤1024 字符硬限制。
- **reference 子文档 frontmatter 补全** — 16 个已有 description 的子文档(`unitask-design/*`、`dotween-design/*`)改写为中英双语「内容速览」型;34 个原本无 frontmatter 的子文档(`addressables-design`、`netcode-design`、`shadergraph-design`、`yooasset-design` 设计文档及 5 个 `*_REFERENCE.md`)新增 `name` / `description` / `type: reference` 三字段。子文档不参与模块触发,description 为"被读取时的内容清单",不套用 `Use when` 模板。
- **取舍说明(相对 2.0.4)** — 2.0.4 走英文精简路线(顶层 discovery 降至 ~6.1k 字符);2.0.5 改为**中文用户触发准确率优先**,顶层 discovery 回升至 ~28.6k 字符(连同子文档 frontmatter 合计 ~42k)。代价可控:单条仍 ≤1024 硬限制,且在渐进披露加载模型下(根入口 → 按需读模块)常驻成本基本持平,增量主要落在"按需读取该模块时",相对其正文 token 为零头,以此换取中文输入的触发准确率。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.0.5`。

## [2.0.4] - 2026-06-18

### Changed

- **Unity 对象 ID 兼容层** — 新增 `UnityObjectIdUtility`，统一封装 `EntityId`、legacy `InstanceID`、对象查找、缺失引用检测与 Selection 读写逻辑；Unity 6000.5 走 EntityId 路径，旧版本保留 InstanceID fallback。
- **Unity 6000.x API 对齐** — 更新 PlayerSettings、Shader、FindObjectsByType、UI Toolkit 背景样式等 API 用法，减少 Unity 6000.5 obsolete warning。
- **SKILL.md description 精简** — 裁剪全部 70 个 `SKILL.md` 的 frontmatter `description`，总字符数从 ~21,059 降至 6,138（77% of 8k 软预算），所有文件均低于 1024 字符硬限制，消除 Codex/Claude 发现器因超限拒载的风险。
- **技能数量修正** — README / README_CN 中技能总数从错误的 750 修正为实际的 726，并对齐 UI / PostProcess / Volume / URP / Decal / Camera / Component 等模块计数。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` / README 当前版本标记同步提升到 `2.0.4`。

### Fixed

- **Unity 6000.5 编译兼容** — 替换业务代码中的 `GetInstanceID`、`EditorUtility.InstanceIDToObject`、`objectReferenceInstanceIDValue`、`Selection.instanceIDs` 等 obsolete API 入口，避免 warning-as-error 下编译失败。
- **批处理模型序列化告警** — 移除 BatchModels 的 Unity 序列化标记，避免 Newtonsoft 持久化模型触发 UAC1009。
- **对象定位与工作流选择恢复** — 批量查询/执行、GameObject 查找、Workflow bookmark 与 snapshot 支持 `entityId`，保留 legacy `instanceId` 兼容路径。
- **父子/子对象 entityId 定位全链路打通** — 补齐 `prefab_instantiate`/`prefab_instantiate_batch` 挂父、Cinemachine mixing/state-driven/sequencer 子相机、SkillRouter 快照兜底的 `entityId` 参数；修复 planning 校验层（`SkillPlanningService`）对父子定位只认 name/path 而拒绝 entityId 的问题，现在 `childEntityId`/`parentEntityId` 从 HTTP 请求到执行全链路一致。
- **兼容性说明（additive field）** — `entityId` 为新增的兼容字段，现有 `instanceId` 字段保留不变，legacy 调用方可继续使用 `instanceId`；新调用方优先使用 `entityId`，定位优先级 `entityId > instanceId > path > name`。二者并存，不作替换。

## [2.0.3] - 2026-06-14

### Added

- **`camera_sceneview_screenshot` 编辑器 Scene View 截图 Skill** — 新增截取**编辑器 Scene View**（开发者编辑视角，可俯瞰含镜头外物体的整个场景，区别于 Game View 的玩家视野）的能力，补齐项目此前仅能截 Game View（`scene_screenshot`）与单个 Game Camera（`camera_screenshot`）、无法截编辑器 Scene View 的缺口。默认走内部反射 API（`UnityEditorInternal.InternalEditorUtility.ReadScreenPixel`）截取含网格 / Gizmo / 选中高亮的完整 Scene View；若编辑器构建不支持该内部 API 则自动回退到 Scene View 相机的离屏纯净渲染，`includeOverlays=false` 亦可强制纯净渲染。反射调用保证零编译风险（跨 Unity 2022.3 / 2023.x / 6000.x 签名稳定），返回 `mode`（`screen_with_overlays` / `offscreen_clean`）与 `note` 字段，让 AI 明确拿到的是哪种截图。

### Changed

- **三种截图 Skill 路由澄清** — `camera/SKILL.md` 与 `scene/SKILL.md` 明确区分三者职责，避免 AI 在等价 skill 间混淆：`scene_screenshot`（Game View 最终合成画面）/ `camera_screenshot`（单个 Game Camera 离屏渲染）/ `camera_sceneview_screenshot`（编辑器 Scene View）。
- **`scene_screenshot` 描述对齐 Game View** — 修正项目自身文档长期将其误标为"Scene View"的矛盾：`Localization.cs`（中英 UI 显示）、`scene/SKILL.md`、`camera/SKILL.md` 全部对齐为 "Game View"。该 skill 实际调用 `ScreenCapture.CaptureScreenshot`，截取的是 Game View 最终合成画面（Play 模式即运行时实时帧），与代码属性原本的描述一致；新增 `gameview` / `playmode` 标签与 `isPlaying` / `note` 返回字段，显式标明"截的是 Play 模式实时帧还是 Edit 模式静态帧"及异步契约。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.0.3`。

### Fixed

- **`scene_screenshot` 异步写入缺陷** — 原实现调用 `ScreenCapture.CaptureScreenshot` 后立即 `AssetDatabase.Refresh()` 并返回 `success=true`，但该 API 在**下一帧**才把 PNG 落盘，此时刷新是空操作、调用方立即读取会失败（由 issue #38 提出者正确指出）。改用 `EditorApplication.delayCall` 延迟到文件落盘后的下一帧再 `AssetDatabase.Refresh()`，并在返回的 `note` 中提示"立即读取失败请等 ~200ms 重试"。

## [2.0.2] - 2026-06-05

### Added

- **YAML 直编指导 Advisory Skill** — 新增 `yaml-editing` advisory 模块，覆盖 REST Skills 无法触达的 4 个场景：序列化引用/fileID 修复、`.meta`/GUID 安全操作、ProjectSettings 隐藏字段补丁、`.unity`/`.prefab` 合并冲突辅助；包含 Core Concepts（YAML 锚点、GUID vs fileID、序列化引用格式）与 Hard Rules（改前 git 备份、uuid4 GUID、改后 Unity 重导入校验等），路由至 `/metacheck` 和 `/skillcheck`。

### Changed

- **SKILL.md description 合规治理** — 精简 49 个 REST 模块的 frontmatter description，统一格式为"功能简述 — 操作动词列表。Exact signatures via GET /skills/schema."，最长 264 字符；修复 perception / shadergraph-design / test / validation 四个模块超 1024 字符被 Codex/Claude 拒载的问题，全量 description 总量从 ~41k 降至 ~20k 字符，消除 ~8000 字符软预算压力。
- **`/skillcheck` 新增 Frontmatter 合规子检查（3k）** — 校验所有 SKILL.md 的 `description` ≤1024、`name` ≤64、YAML 闭合、无 UTF-8 BOM，并统计 discovery 总量与 ~8000 软预算比较，作为防止超限拒载的防回归闸门。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.0.2`。

## [2.0.1] - 2026-06-02

### Added

- **RectTransform 深度控制 Skill** — 新增 `ui_get_rect_transform` / `ui_set_rect_transform` / `ui_set_rect_transform_batch`，覆盖 anchors、pivot、anchoredPosition3D、sizeDelta、offsetMin/offsetMax、local transform 与 width/height，补齐 UGUI 画布元素的深度布局调整能力。
- **Inspector SerializedProperty 赋值能力** — 新增 `SerializedPropertySkillUtility` 与 `component_get_serialized_properties` / `component_set_serialized_property` / `component_set_serialized_property_batch`，支持 public、`[SerializeField] private`、嵌套字段、数组/List 路径、Enum、Vector、Color、场景对象引用与 Project 资产引用。
- **脚本组件严格复制校验** — 新增 `component_copy_exact`，复制组件后逐项比对源/目标 `SerializedProperty`，字段不一致时返回 mismatch 报告，避免静默丢字段。
- **UnityEvent 精确监听器替换** — 新增 `event_set_listener`，支持按 index 替换 Button `onClick` 等 persistent listener 的 target、method、call state 与静态参数（void/int/float/string/bool/Object）。

### Changed

- **Component / UI / Event 文档同步** — 更新调用侧模块文档，明确 Inspector 字段应优先使用 SerializedProperty 新接口，RectTransform 深度编辑与 UnityEvent 精确替换走新增 skill。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.0.1`。

### Fixed

- **深度 Inspector 能力测试覆盖** — 新增 `DeepInspectorSkillTests`，覆盖 RectTransform、SerializedProperty 字段赋值、严格组件复制与 Button onClick listener 替换；已通过 8091 Unity 实例验证。

## [2.0.0] - 2026-05-31

> **重大更新**：本版本是基于 v1.9.4 全量审计（14-agent workflow）的深度一致性修复与效率优化版本，落地了「Skill 模式一致性 + 调用效率 + 辅助 Mode 修复计划」（`temp/skill-mode-consistency-fix-plan.md`）的全部 5 个工作包（WP-A 至 WP-E）。

### ⚠️ BREAKING CHANGES

- **默认操作模式语义对齐 Auto（WP-A + C.1）** — 澄清并强化 Auto 模式的真实行为：Auto 模式下，除 NeverInSemi（`Delete` / `MayEnterPlayMode` / `MayTriggerReload` / `RiskLevel=high`）外的**所有 skill（包括 FullAuto 写操作）直接执行**，不再被阻止。这是 v1.9.0 起的既定设计（代码 `SkillsModeManager.cs:143` 从未改变），本次修正了测试断言、文档描述和代码注释中的失实内容，使"代码-测试-文档"三方完全对齐。
  - **测试修正**：`SkillsModeManagerTests.cs` 中 `CurrentMode_FreshInstall_NoKeys_DefaultsToApproval()` 断言从 `Approval` 改为 `Auto`，与代码实现一致（该测试此前与代码冲突，一旦运行必然失败）。
  - **文档修正**：主 `SKILL.md` 明确"Factory default: fresh install → Auto, upgraded install → Bypass; never Approval"；`agent.md` 修正自相矛盾句"默认 Approval；新装默认 Auto"为"新安装默认 Auto；老安装升级默认 Bypass；从不默认 Approval"。
  - **注释修正**：`SkillsModeManager.cs` 类头注释从"FullAuto blocked by default"改为"FullAuto write skills executes directly; only NeverInSemi is blocked with MODE_FORBIDDEN"，与 `CheckAccess:453-454` 实际逻辑一致。

### Added

#### WP-E · 辅助 Mode：预置 Allowlist 包
- **AllowlistPresets 预置包（WP-E.1）** — 新增 `AllowlistPresets.cs` 静态类，提供三组预置 skill 列表：
  - **组 A · 脚本写**（`ScriptWrite`）：`script_create` / `script_append` / `script_replace` / `script_rename` / `script_move` — 这些 skill 标注了 `MayTriggerReload + RiskLevel="high"`，被 `IsForbiddenInSemi` 判为 NeverInSemi，在 Auto / Approval 下都返回 `MODE_FORBIDDEN`，是唯一"非 Allowlist 不可"的编码刚需。
  - **组 B · Inspector 赋值**（`InspectorSet`）：`component_add` / `component_set_property` / `component_set_property_batch` / `component_set_enabled` — 这些是 FullAuto（`approvalBehavior=grant`），在 Auto 模式本就直接执行，加入 Allowlist 主要让 Approval 模式免去逐次 grant。
  - **组 C · 辅助代码编写**（`CodingAssist`）：组 A + 组 B 的合并列表，供 `AllowlistPickerWindow` 的"勾选辅助代码编写包"按钮一键导入。
  - **收录原则**：只收"加入 Allowlist 才有增量价值"的写操作；纯读 / 查询 skill（SemiAuto，任何模式本就放行）与删除类（forbid，留给用户显式追加）一律不收。
- **AllowlistPickerWindow 快捷选择器增强（WP-E.2）** — 在现有 Allowlist 多选弹窗顶部新增"勾选辅助代码编写包"快捷按钮，点击后一键导入 `AllowlistPresets.CodingAssist` 列表，复用现有高危合并确认弹窗（`AllowlistPickerWindow.cs:233-251`）。用户可继续用现有 Picker 的搜索/分组/全选功能叠加自己需要的 Unity 操作，预置项与追加项统一落 `UnitySkills_AllowlistSkills`。
- **安全文案（WP-E.3）** — 在按钮旁明确提示：加入 Allowlist 的高危项默认无二次确认（`RequireConfirmation` 默认 false），即 `script_create` / `script_delete` 会直接落盘/删文件；建议用户"如需安全网，请在 Server > Settings 开启 Require Confirmation"。

#### WP-D · 调用效率优化（行为改动）
- **/skills/schema 支持 ?category 分批过滤（WP-D.5）** — `SkillRouter.GetFilteredSchema()` 新增，支持 `GET /skills/schema?category=...` 查询参数，按需获取分类 schema，避免拉取完整 ~578KB schema。复用 `GetFilteredManifest` 的过滤逻辑（category / operation / tags / readOnly / q），保持向后兼容（无 query 时仍返回全量）。
- **Python 客户端 schema/manifest 进程内缓存（WP-D.4）** — `unity_skills.py` 新增带失效策略的进程内缓存，以 `/health` 返回的 `version` / `skillCount` 作为失效信号，消除同会话反复全量拉取 ~750 skill 的开销。
- **Domain Reload 重试收敛（WP-D.6）** — 修正客户端双层重试叠加问题（`call` 内置 `_retries=3` + `call_skill_with_retry max_retries=3` 乘积放大至 4~16 次 HTTP）。遇 503 `Compiling`（或 ConnectionError）改为"轮询 `/health` 等编译完成后单次重发"，并收敛为单层重试上限，避免撞限流（`SkillsHttpServer.cs:47-49` 100 req/s）形成正反馈。
- **异步轮询指数退避（WP-D.2）** — `poll_job` 从 0.5s 固定间隔改为指数退避（上限封顶），减少长任务下的大量 poll；统一 `JobWait` 与 `wait_for_job` 的默认超时值（C# 10s / Python 60s → 统一为 30s）。

#### 其他新增
- **PackageManagerHelper 测试包可见性增强** — 新增 `PackageManagerHelper.cs`，确保测试程序集（`UnitySkills.Tests.Editor`）在 Package Manager 中可见，避免测试失败（`testables` 字段自动注入）。
- **Approval 双渠道 UI 区分反馈** — `PendingApprovalBannerController` / `SettingsDrawerController` / `TopbarController` 增强，Panel 和 Dialog 两种审批渠道的 UI 区分反馈机制（Panel 渠道下显示待批列表，Dialog 渠道下隐藏）。
- **GeometryChangedEvent 自愈机制** — 处理 UIToolkit `GeometryChangedEvent` 漏派发问题（Unity 6 ATGTextJobSystem 偶发 bug），避免 UI 控件状态不同步。

### Changed

#### WP-B · 面向用户/AI 文档纠错
- **删除 SKILL.md 残留兜底名单（WP-B.1）** — 主 `SKILL.md` 删除 `_explicitNeverList` 兜底名单（`scene_clear` / `scene_new` / `batch_apply`）的残留描述（该名单已于 v1.9.2 删除，且这些 skill 在当前 750 skill 中根本不存在）；NeverInSemi 数量从 `~40+` 更新为 `~75-79`，改为纯 4 条元数据判定（`Delete` / `MayEnterPlayMode` / `MayTriggerReload` / `RiskLevel=high`）。
- **移除"(默认)"Approval 错标（WP-B.2）** — 各模块 SKILL.md（gameobject / scene / editor / component 等）移除错误的"（默认）Approval"标注，改为仅描述行为（"本模块多为 SkillMode.FullAuto，调用需用户 grant"），避免误导 AI 认为 Approval 是出厂默认。
- **修正 Python 客户端过期 docstring（WP-B.3）** — `unity_skills.py` 中 `approve_permission` / `list_allowlist` 等函数的 docstring 从旧 `GrantedSkills` 语义更新为 Allowlist 语义（"单次有效，不写永久白名单"），与 v1.9.1 起的实际行为一致。

#### WP-D · 调用效率优化（文档改动）
- **SKILL.md schema-first 增加跳过门槛（WP-D.1）** — 主 `SKILL.md` 的"Canonical Schema First"章节增加判定门槛："**参数已确定的常见只读/简单写调用可直接调用**；仅当 skill 名或签名拿不准时才查 schema"，避免无条件首选导致对简单任务也反复查 schema。同时把 `GET /skills?category=<Category>` 从"Canonical Schema"挪出，单列并标注："`?category` 返回的是 **manifest**（轻量，含 mode/approvalBehavior/parameters），不是 schema；`/skills/schema` 才是 schema（现已支持 `?category` 分批，见 WP-D.5）"。
- **BATCH-FIRST 强化（WP-D.3）** — 主 `SKILL.md` 与各模块 `SKILL.md` 把"prefer *_batch"提到 Core Rules 更靠前，并加反例提示："逐个调用 = N 次往返（Approval 下 2N）；2+ 对象务必用 *_batch"。

#### WP-C · 代码注释纠正 + 死代码清理
- **补全 agent.md 架构清单（WP-C.3）** — `agent.md` 架构文件清单补列 `SkillPlanningService.cs`（SkillRouter 内部预演引擎，/plan /dryRun + 参数语义校验，非 skill，无 [UnitySkill]），避免被误认为孤儿死代码。

#### 其他变更
- **主 SKILL.md 一致性更新** — 效率优化、编码索引更新、参数描述修正、添加精确签名部分（与 `SkillDocumentationConsistencyTests` 参数简化处理逻辑对齐）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `2.0.0`。

### Fixed

- **SkillValidationTests 未知参数路径** — 修正测试中未知参数的访问路径（`skill.UnknownParameters` → 正确路径）。
- **SkillDocumentationConsistencyTests 参数简化** — 添加参数简化处理逻辑，避免文档与代码参数名不一致时误报（如 `timeoutMs` vs `timeout`）。
- **PerceptionSkillsTests / SelectionDrivenSkillTests 临时文件夹创建** — 优化测试中的临时文件夹创建逻辑，确保测试隔离性。

### Removed

- **删除孤儿方法 SkillPlanningService.EnrichDryRun（WP-C.2）** — 全仓 grep `.EnrichDryRun(` 零调用者，删除该方法级死代码。**注意**：`SkillPlanningService` 整体是活代码（`SkillRouter.cs:657/1188/1532` 调用），仅删除孤儿方法。

### Docs

- **skillcheck 校验逻辑更新** — `.claude/commands/skillcheck.md` 移除 `_explicitNeverList` 校验逻辑，NeverInSemi 统计更新为 75-79（与 WP-B.1 对齐）。
- **job_wait 超时参数标注（WP-D.2）** — 主 `SKILL.md` 与 `batch/SKILL.md` 交叉标注 `job_wait` 默认 `timeoutMs` 值（C# 10s / Python 60s → 统一为 30s）。

---

## [1.9.4] - 2026-05-29

### Added
- **Topbar 响应式布局** — `TopbarController` 监听 `GeometryChangedEvent`，根据宽度阈值（380px / 300px）动态切换 `topbar--compact` / `topbar--narrow` CSS 类；Compact 模式隐藏 URL 文字区域，Narrow 模式隐藏整个 URL pill 与状态点，确保窗口缩小时控件不重叠。
- **权限徽章降级渲染（Unity 2022 兼容）** — 检测 Unity 主版本号，Unity 6（6000+）使用原生 emoji 文字徽章，旧版本构建 dot + label 的 fallback DOM 结构，并通过 `perm-mode-badge--approval/auto/bypass` CSS 类驱动彩色指示点，彻底消除旧版本 emoji 渲染异常。

### Changed
- **USS 布局修复** — `#topbar` 加 `min-width: 0`；`.status-dot` / `.server-switch` / `.url-pill__copy` / `.icon-btn` 加 `flex-shrink: 0` 防止被压缩；`.url-pill__text` 及其 Unity 内部输入子类选择器补 `min-width: 0`；`.server-status-text` `min-width` 从 56px 收窄至 46px；新增 `topbar--compact` / `topbar--narrow` 响应式规则集与 `perm-mode-badge--fallback` 样式块。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `1.9.4`。

## [1.9.3] - 2026-05-27

### Fixed
- **2K / 高 DPI 下 Topbar 控件文字重叠（#34）** —— `.server-status-text` 原本仅设 `min-width: 56px`，未声明 `flex-shrink` 与 `white-space`；2K + 中文场景下 "正在运行" 等较长状态字串的渲染宽度超过 56px 时，Label 盒子被父级 flex 行布局压缩回 56px 但字形不收缩，与右侧 `.perm-mode-badge` 视觉重叠。现给 `.server-status-text` 加 `flex-shrink: 0` + `white-space: nowrap`，强制 Label 盒子撑到字形真实宽度且禁止换行；同步给 `.url-pill` 加 `min-width: 0` + `flex-shrink: 1`，让 URL 输入框优先收缩，把空间让给固定宽度的兄弟元素。仅修改 `UnitySkillsWindow.uss` 4 行，零 C# 改动，对 1080p / 既有用户视觉零回归。

### Changed
- **版本号更新** —— `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `1.9.3`。

## [1.9.2] - 2026-05-22

### Added
- **`job_progress` skill** —— BatchSkills + AsyncJobService 共享快照接口，统一查询 batch / async job 的进度、剩余条目、错误明细，避免客户端各自轮询多个端点。
- **`/skills` manifest 新增 `approvalBehavior` 字段** —— 每条 skill 返回 `allow` / `grant` / `forbid` 三态（基于当前 currentMode + skill 元数据预测，**忽略 Allowlist/一次性 bypass 状态**），AI 启动一次 `/skills` 拉取即可推断在 Approval 模式下每个 skill 的预期行为，不再需要先发起调用再依赖错误码回探。

### Changed
- **元数据补全 17 项,IsForbiddenInSemi 完全由 metadata 自动判定** —— TestSkills `test_run` / `test_run_by_name` 补 `MayEnterPlayMode`,`test_create_editmode/playmode` 补 `MayTriggerReload+MutatesAssets`;PackageSkills `install_cinemachine/splines` 补 `RiskLevel="high"`;ScriptSkills `rename/move` 补 `MayTriggerReload`;DebugSkills `set_defines` 补 `MayTriggerReload`;WorkflowSkills `bookmark_set/goto` 改 `SemiAuto`;PerceptionSkills `scene_export_report` 改 `SemiAuto`;ProBuilderSkills `delete_faces` 改 `Modify`(不再误标 Delete);CleanerSkills `fix_missing_scripts` 改 `Modify`。完成后 `IsForbiddenInSemi()` 完全由四条元数据规则(Delete / MayEnterPlayMode / MayTriggerReload / RiskLevel=high)自动判定,覆盖 75 个 NeverInSemi skill。
- **文档全量一致性审查** —— Skill 总数 `714 → 750`(PostProcess 10→20 / Volume 9→18 / URP 7→14 / Decal 7→14 / Test 11→13 等 4 个模块计数修正);68 个 SKILL.md 格式统一(空 H2 清理、Style B→A、advisory 标注);17 处 Mode / NeverInSemi 文档失同步修正(editor / scene / project / prefab / test / workflow / bookmark / batch / probuilder / yooasset / netcode 等);35+ 处 Returns 字段漂移修复(validation Python 示例 `unusedAssets / foldersToDelete` → `assets / folders`、component / console / editor / script / test / shader / animator / terrain / material / light / navmesh / gameobject 等模块的返回字段与 Outputs 元数据对齐)。
- **`/health` 增加 `grantedCount = allowlistCount` deprecated 别名** —— 与 `/permission/status` 在 v1.9.1 保留 `granted` 别名一致,客户端继续读旧字段不会破坏。下个 minor 版本统一移除。
- **UI 文案 Bypass "(全自动)" → "(全部直接放行)"** —— 老称谓与现行三档语义不再匹配,改为更精确的描述,避免与 Auto 模式混淆。

### Fixed
- **`shader_create` template 文档幻觉修正** —— 文档中"Templates"表(Unlit / Standard / Transparent)误导 AI 认为可按模板名调用,实际 `template` 参数是 raw 源码字符串。移除假表格,明确路由到 `shader_create_urp` 处理 URP 模板需求。
- **DO NOT 列表反向幽灵修正** —— `cleaner/SKILL.md` 错误声称 `cleaner_fix_missing_scripts` 不存在(实际已实现);现已修正为正确分类。

### Removed
- **`SkillsModeManager._explicitNeverList` 死代码清理** —— 兜底名单 `{scene_clear, scene_new, batch_apply}` 在当前 750 skills 中已**零命中**(全部满足元数据规则),保留只增加未来理解负担。删除后 `IsForbiddenInSemi()` 仅保留四条元数据规则,逻辑更直观。

### Changed (cont.)
- **版本号更新** —— `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `1.9.2`。

## [1.9.1] - 2026-05-21

### Changed
- **权限系统拆分为两条独立通道** —— 用户管理的 Allowlist（可覆盖 Delete / PlayMode / Reload / RiskLevel=high 等 ModeGate 高危拦截，但**不绕过** ConfirmationToken 二次确认）+ 单次一步执行的 Approval grant（不再持久化）。原"批准后 GrantedSkills 永久自动放行"语义移除：grant 现在每次都要重新走，持久放行交给 Allowlist。
- **`/permission/grant` 改为一步执行** —— Grant 通过的同一次请求里，服务端直接执行原 skill 并在响应里返回 ``{ok: true, executed: true, skill, result}``，AI 不再需要重放原 skill 调用。Panel 渠道下用户点完 Approve 后，AI 同样调一次 `/permission/grant` 拿 `result`。args 字段在 grant 端点可省略，服务端用 entry 缓存的原 args 校验+执行。
- **设置抽屉 "Granted Skills" 重命名为 "Allowlist Skills"** —— 整段（含 `+ Add Skill` / `Clear All` 按钮和列表）包进 Foldout 整体可折叠，节省抽屉空间；已授权 skill 按 Category 二级折叠分组，未注册的归 `(Unknown)` 组。
- **`/permission/status` 字段 `granted` 重命名为 `allowlist`** —— 保留 `granted` 一版本作为 deprecated 别名，下个 minor 版本移除。

### Added
- **Allowlist 多选弹窗（`AllowlistPickerWindow`）** —— UXML + USS 模板驱动，含顶部搜索框（按 name / category 实时过滤）、按 Category 折叠分组、每组 `Select all in group` / `Clear` 一键勾选、底部 `Add Selected (N)` 汇总；提交时若含高危 skill 弹一次合并确认对话框列出所有高危名；全部文案走 `PermissionUiHelpers.L` 双语 i18n。
- **3 个新 REST 端点** —— `GET /permission/allowlist`、`POST /permission/allowlist/add`、`POST /permission/allowlist/remove`（body `{skill}` 或 `{all: true}`），统一 Allowlist 的查询与增删。
- **Python 客户端 3 个辅助函数** —— `list_allowlist()` / `add_to_allowlist(skill)` / `remove_from_allowlist(skill=None, all=False)`，与 REST 端点一一对应。
- **`SkillsModeManager` 新 API** —— `AllowlistSkills` / `IsInAllowlist` / `AddToAllowlist` / `RemoveFromAllowlist` / `ClearAllowlist`；internal `TryGrantAndReturnArgs` / `ConsumeOneShotBypass` / `TryPeekArgsJson` 支持一步执行。

### Fixed
- **修复 12 处伪 GUID 碰撞风险** —— `GameObjectFinder.cs` / `UnitySkills.Editor.asmdef` / `Editor` 目录 / `Icons` 目录 / 4 个 Agent icon / 3 个 UI Controller / `SettingsDrawer.uxml` 的 `.meta` 全部替换为 uuid4 真随机 GUID。原伪 GUID（如 `112233...ff00`、`f1b2c3d4...abcde`、`8a7b6c5d...4c3d`）字符模式可猜测，与第三方包碰撞概率比真随机高数个数量级；同类问题曾在 v1.8.x 造成 `ValidationSkills.cs` 被排除导入引发 CS0103。已 grep 验证零外部引用。
- **`AllowlistPickerWindow` 初次打开显示 "All in allowlist" 假象** —— `GetWindow` 触发 `CreateGUI` 时 `_grouped` 还未加载导致空状态被渲染；修复为在 `CreateGUI` 内先 `LoadCandidates` 再绑定 UI。

### Migrated
- **EditorPrefs 一次性迁移** —— 首次启动时把老 key `UnitySkills_GrantedSkills` 自动迁移到 `UnitySkills_AllowlistSkills`，写入 `UnitySkills_AllowlistMigratedFromGranted = true` 防重复；老 key 保留不删（回滚标记）。用户无感知：原已批准的 skill 现在变成"白名单"，行为一致（仍直接放行）。

### Deprecated
- **`POST /permission/revoke`** —— 仍然工作，但已转发到 `/permission/allowlist/remove`，下个 minor 版本会移除。
- **Python `revoke_permission()`** —— 同上，docstring 已标注，请改用 `remove_from_allowlist()`。
- **`SkillsModeManager` Obsolete 别名** —— `GrantedSkills` / `Revoke(name)` / `RevokeAll()` 仅作过渡兼容保留一版本，请改用 `AllowlistSkills` / `RemoveFromAllowlist` / `ClearAllowlist`。

### Changed (cont.)
- **版本号更新** —— `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `1.9.1`。

## [1.9.0] - 2026-05-20

### ⚠ BREAKING CHANGES

- **默认模式从"AI 路由策略"升级为服务端门禁** — 原 Semi-Auto / Full-Auto 仅是 AI 路由建议，REST API 不拦截；v1.9.0 起 `SkillsModeManager` 在 `SkillRouter.Execute` 入口做真权限检查。
- **新安装默认 Auto** — AI 直接执行 FullAuto skill（保留低门槛），服务端仅拦 NeverInSemi（`Delete` / `MayEnterPlayMode` / `MayTriggerReload` / `RiskLevel="high"` + 兜底名单 5-10 条）；如需 per-skill 审批，到 `Window > UnitySkills > Server` 切到 Approval。
- **老安装升级保持 Bypass（零感知）** — 通过检测旧版 `UnitySkills_*` EditorPrefs key 识别老安装，默认切到 Bypass，行为与原 Full-Auto 完全一致，无需任何操作。
- **移除对话触发词切换模式机制** — 不再支持 "全自动模式" / "semi-auto" 等对话触发词，必须在 `Window > UnitySkills > Server` 面板切换。

### Added
- **Skill 模式权限系统** — 三档操作模式（Approval / Auto / Bypass），对齐 Claude Code permission modes（`default` / `acceptEdits` / `bypassPermissions`）。
- **Approval 模式双轨审批** — Dialog 渠道（AI 对话同意，默认）/ Panel 渠道（Unity 面板按钮，面板开关启用）；Panel 渠道下 AI 提前调 grant 会返回 `GRANT_PENDING_APPROVAL`。
- **grant token 配对机制** — 服务端发 `grantRequestToken`（绑定 `skill + argsHash + TTL 5min`），AI 必须重放服务端发出的 token 才能授权，防止 AI 自我授权。
- **6 个新 REST 端点** — `/permission/{status,grant,approve,deny,revoke,audit}`，覆盖授权状态查询、grant 重放、面板批准/拒绝、撤销、审计日志查询。
- **审计日志** — `Library/UnitySkillsAudit.jsonl`（per-project，不入 Git），异步 append + 1MB 滚动 + 保留 3 份；记录 `mode_restricted_hit` / `grant` / `call` / `revoke` / `deny` 五类事件，含 `tokenAgeSec` 等观察指标。
- **UnitySkillsWindow 面板** — Server Tab 新增三档单选 + Panel Approval 开关 + 待批列表（含 token / argsSummary / 倒计时） + 已授权列表 + `[Revoke]` / `[Revoke All]` + `[View Audit Log]` 按钮。
- **新错误码** — `MODE_RESTRICTED`（Approval 下 FullAuto skill 未授权）/ `MODE_FORBIDDEN`（NeverInSemi 在 Approval/Auto 下被拒）/ `GRANT_PENDING_APPROVAL`（Panel 渠道等待用户点 Approve）。
- **AI Config 卡片 per-scope 卸载** — Skill Installer 卡片的 Uninstall 按钮根据安装状态动态变形：未安装 → 灰态占位；仅一处安装 → 直接卸载该 scope（按钮自带 scope 标签）；两处都装 → 单按钮带 `▾` 展开 GenericMenu，分别选择 Project / Global。点击瞬间读取最新状态，避免 stale 捕获。
- **审计日志窗口删除能力** — `Window > UnitySkills > Audit Log` 每行末尾新增悬停才显形的 `✕` 单条删除按钮，工具栏新增 `🗑 Clear All` 红色危险按钮整体清空；删除动作本身会写 `audit_deleted` / `audit_cleared` 追踪事件到日志，保留 trust anchor 属性。底层 `SkillsAuditLog.DeleteEntry(ts, type)` 与 `ClearAll()` 用 `.tmp` + `File.Replace` 做原子重写，并发安全。
- **UnitySkillsWindow UI Toolkit 重构** — 原 1157 行单文件 IMGUI 拆为 UI Toolkit 多 Tab 架构：`UnitySkillsWindow.uxml/uss` + 4 个 Tab（Server / AIConfig / Skills / History）+ 各 `*TabController.cs`；新增 `Topbar`（mode 徽章 + 模式切换菜单）/ `SettingsDrawer`（抽屉式权限与端口设置）/ `Footer` 三个常驻 controller，UI 样式全部走 USS 主题文件。
- **AI Config 卡片重写为数据驱动 + Agent 图标** — `_agentConfigs` 元数据列表统一描述 4 个内置 Agent（Claude Code / Codex / Antigravity / Cursor），新增 Agent 仅需追加一条；UI 卡片含品牌图标（`Editor/UI/Icons/<id>.png`）、安装状态徽章和 Custom Agent 自定义路径卡片。

### Changed
- **`[UnitySkill]` attribute** — 新增 `Mode` 字段（`SkillMode.SemiAuto` / `SkillMode.FullAuto`，默认 FullAuto）；121 个明确低风险 skill 显式标注为 SemiAuto。
- **`GET /health` 响应** — 新增 `currentMode` / `panelApprovalRequired` / `pendingCount` / `grantedCount` 四个字段，AI 启动时一次拉到全部权限状态。
- **`GET /skills` 响应** — 每条 skill 增加 `mode` 字段（`"semi"` | `"full"`），不再返回 `never_in_semi`（改由自动判定）。
- **NeverInSemi 自动判定** — 不再手标，由元数据自动归类：`Operation.HasFlag(Delete)` / `MayEnterPlayMode` / `MayTriggerReload` / `RiskLevel="high"`，加 `_explicitNeverList` 兜底（`scene_clear` / `scene_new` / `batch_apply` 等 5-10 个）；覆盖 40+ skill。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `1.9.0`。

### Migration Guide
- **老用户**：升级到 v1.9.0 后默认保持 Bypass，无需任何操作，行为与原 Full-Auto 完全一致；如需启用权限审批，到 `Window > UnitySkills > Server` 面板切到 Approval / Auto。
- **新用户**：默认 Auto，AI 可以直接调 FullAuto skill；只有 NeverInSemi（Delete / 可能进入 PlayMode / 可能触发 Reload / `RiskLevel="high"`）会被服务端拦截。需要 per-skill 手动审批时切到 Approval。
- **自动化 / CI 场景**：在 `Window > UnitySkills > Server` 切到 Bypass，行为与 v1.8.x 全自动一致。
- **敏感项目**：开启 Approval + Panel Approval Required，所有 grant token 必须在 Unity 面板手动批准。

## [1.8.4] - 2026-05-17

### ⚠ BREAKING CHANGES

- **`test_list` / `test_list_categories` 行为变更（PR #33 by @Eggnisi）** — 测试发现从「源码扫描」改为「Unity Test Runner 原生异步发现」。首次调用（缓存缺失）不再同步返回测试列表，而是返回 `success=true` + `pendingDiscovery=true` + `discoveryJobId` / `discoveryStatus` / `discoveryMode` + `message`，并自动启动后台 discovery；调用方判断 `pendingDiscovery==true` 后轮询 `test_discover_get_result(jobId)`，然后重试 `test_list` / `test_list_categories`。`discoveryMode` 字面量从 `source_scan_with_file_dependencies` 改为 `unity_test_runner_async_cache`。<br>**注**：未使用 `success=false + error` 是因为 `SkillRouter` 会把这种形态转成统一错误响应（`SkillErrorResponse`）并丢掉 `discoveryJobId` 等字段——`pendingDiscovery` 标志位绕开了该转换。
- **`AsyncJobService.BuildTestFilter` 不再设置 `assemblyNames`** — 删除非 Unity 原生的程序集名推断逻辑（`TestSkills.ResolveGroupAssemblyNames` 同步移除）。filter 在缓存未命中时 fallback 为 `new[] { filter }` 作为 testName，并向 job.warnings 写入一条诊断说明。

### Added
- **PR #33 by @Eggnisi: Unity Test Runner 异步发现链** — 新增 `test_discover_start` / `test_discover_get_result` 两个 skill，包装 Unity `TestRunnerApi.RetrieveTestList` 异步发现。结果存入 BatchPersistence，`test_list` / `test_list_categories` / `test_run`（filter 解析）统一读取缓存。感谢 @Eggnisi 贡献此 PR。
- **`StartTestDiscovery` 并发守卫与旧 discovery 清理** — 进入 `StartTestDiscovery` 时若已有同 testMode 的 `running` 状态 discovery，则直接复用而非新建；启动新 discovery 前主动清理同 testMode 的 `completed/failed` 旧 job（`PruneOldDiscoveries`），避免 100 条 job 容量挤兑 `test/smoke/compile` 等重要 job。
- **`/release` skill 触发器** — 在 `skills` 目录下增加 release 工作流触发标识，便于通过 slash command 调用 beta → main 同步与 Release Note 生成流程。

### Changed
- **`test_list` / `test_list_categories` Description 字段** — 在 `[UnitySkill(...)]` 属性中明确写出「首次调用返回 `pendingDiscovery=true` + `discoveryJobId`」契约。
- **discovery 结果排序统一在 `GetDiscoveredTests` 出口处** — 移除 `StartTestDiscovery` 异步回调内重复的 `OrderBy`，避免双重排序，对反序列化路径同样统一处理。
- **filter fallback 诊断** — `AsyncJobService.BuildTestFilter` 在缓存未命中走 fallback（直接以 filter 作 testName）时，向当前 job.warnings 写入诊断说明，便于调用方在 `job_status` 中查看为什么测试匹配跨多个程序集。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `1.8.4`。

### Removed
- **`TestSkills.CollectTests` / `TestSkills.CollectCategories`** — 旧源码扫描路径残留的 dead code（无任何调用方）。
- **`TestSkills` dead using `Newtonsoft.Json`** — 文件内仅使用 `Newtonsoft.Json.Linq`（已有 using），主命名空间无 `JsonConvert` 调用。
- **`.scratch/apply_fixes.py`** — 一次性脚本残留，清理。

## [1.8.3] - 2026-05-06

### Fixed
- **修复 .meta 伪 GUID 与第三方包冲突导致编译失败** — 包内 46 个 `.meta` 文件历史上使用了顺序模式伪 GUID（如 `a1b2c3d4e5f6...`、`0123456789abcdef...`），在用户项目中与 `com.posthog.unity` 等第三方包发生 GUID 碰撞，导致 Unity 把 `ValidationSkills.cs` / `AnimatorSkills.cs` / `LightSkills.cs` / `UISkills.cs` 等文件 ownership 判给其他包并排除我们的导入，进而触发 `error CS0103: The name 'ValidationSkills' does not exist in the current context`（`BatchSkills.cs:481-482`、`PerceptionSkills.cs:593,608`）。本次修复将所有 46 个伪 GUID 全部重新生成为 uuid4 真随机 GUID，影响范围已用 grep 全库验证（0 处外部引用），不会破坏任何 prefab/asset 序列化关系。
- **修复 `#define` 符号不一致** — `asmdef` 与 `package.json` 历史上重复定义 `versionDefines`，且符号名不一致：`com.unity.splines` 在 asmdef 中是 `SPLINES_2`（`[2.0,3.0)`），在 package.json 中是 `HAS_SPLINES`（任意版本），但代码中只使用 `HAS_SPLINES` —— 当 Unity Package Manager 解析顺序异常或 package.json 被忽略时整段 `#if HAS_SPLINES` 块会失效。本次统一为 asmdef 中的 `SPLINES_2`，并删除 package.json 中冗余的 `versionDefines`（CINEMACHINE_2/3、NETCODE_GAMEOBJECTS 在两处定义完全一致，已被 asmdef 完整覆盖；splines 范围由任意版本严格收紧到 2.x，因为代码使用 `CinemachineSplineDolly` 等 splines 2.x API，对 1.x/3.x 不兼容）。
- **改进 `cinemachine_set_spline` 在不兼容 splines 版本下的错误消息** — 原消息为 `Splines 包未安装`，对实际安装了 splines 1.x 或 3.x 的用户具有误导性。新消息明确说明需要 `com.unity.splines` 2.x（`[2.0,3.0)`），并列出三种可能原因（未安装 / 装的是 1.x / 装的是 3.x）。

### Changed
- **`[InitializeOnLoad]` 静态构造增加 try/catch 异常防护** — 7 个 Editor 启动入口（`AsyncJobService` / `BatchJobService` / `RegistryService` / `SkillsHttpServer` 静态构造，以及 `DOTweenPresenceDetector.Synchronize` / `PackageManagerHelper.Initialize` / `YooAssetSkills.RestoreRuntimeValidationJobsAfterReload` 三个 `[InitializeOnLoadMethod]`）原先未做异常防护，受限环境（CI、容器、远程开发机权限不足）下 IO 失败 / 文件权限 / 端口占用等异常会引发 `TypeInitializationException`，症状与 GUID 冲突相似（包看起来装了但完全不工作）。本次全部包 `try/catch`，异常通过 `Debug.LogError` 输出，不会拉崩 Editor。`RegistryService` 还为 `InstanceId` / `ProjectName` / `ProjectPath` 设置 fallback 值，确保即使初始化失败下游仍能拿到非 null 字段。
- **通用类型名命名空间隔离** — `FindHelper`（`internal`）和 `ObjectSnapshot`（`public [Serializable]`）原属 `namespace UnitySkills`，与第三方包共存时存在命名歧义风险。本次迁至 `namespace UnitySkills.Internal`，作为父命名空间的子命名空间（C# 作用域规则使其内部仍可直接引用 `UnitySkills` 中的 `ComponentData` / `SnapshotType` 等类型，无需添加 using）；18 个 `FindHelper` 消费方文件 + `WorkflowManager.cs` + `WorkflowModels.cs` 自身已统一注入 `using UnitySkills.Internal;`。
- **`Localization` 类重命名为 `SkillsLocalization`** — 原名与 `UnityEngine.Localization` 命名空间存在视觉混淆风险。`UnitySkillsWindow.cs`（85 处）+ `Localization.cs`（2 处）+ `SkillDocumentationConsistencyTests.cs`（3 处）共 90 处词边界正则替换，`GetLocalizationDictionary` / `EnglishAndChineseLocalization` 等子串未受影响。文件名 `Localization.cs` 保留以避免动 `.meta` GUID。
- **`package.json` 清理** — 删除冗余的 `versionDefines` 数组（asmdef 已包含完整定义）；删除 `_fingerprint` 字段（Asset Store 缓存导出时的偶然产物，开源 GitHub 包不应保留）。
- **版本号更新** — `SkillsLogger.Version` / `package.json` / Python helper `__version__` / `agent.md` 同步提升到 `1.8.3`。

### Added
- **`/metacheck` 自定义命令** — 新增 `.claude/commands/metacheck.md`，用启发式扫描全仓库 `.meta` 文件检测伪 GUID（连续 hex / 交错递增 / 重复字符 / abcdef 字面），支持 `--fix` 自动重生成模式，作为本类回归的长期防护。

## [1.8.2] - 2026-05-02

### Added
- **`progressGranularity` 参数** — `batch_execute` 新增 `progressGranularity`（默认 10），每处理 N 个 item 向 `progressEvents` 写入一条进度事件（含毫秒时间戳、百分比、stage、描述），解决小批次 progress 从 0 直跳 100 无法观测的问题。
- **`GET /jobs/{id}/progress` 端点** — 新增细粒度进度事件增量拉取端点，支持 `?offset=N` 参数，客户端每次传入上次 `totalCount` 即可只获取新增事件，响应含 `terminal` 标记，适合 100–200ms 高频轮询。
- **Python `get_job_progress(job_id, offset)` 辅助** — `unity_skills.py` 新增对应封装，支持增量轮询进度事件。

### Changed
- **`GET /jobs/{id}` 支持 `recentCount` 参数** — 可指定返回最近 N 条进度事件（1–200，默认 10），通过 `recentProgress` 字段返回。
- **`batch/SKILL.md` 文档补全** — 补充 `progressGranularity` 参数说明、`job_status` 的 `recentCount` 参数、`job_progress` 端点完整文档（增量轮询用法与响应字段）。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.8.2`。

## [1.8.1] - 2026-05-02

### Added
- **统一错误响应体系** — 新增 `SkillErrorCode` 枚举（21 个稳定错误码）与 `SkillErrorResponse` 统一构造器，所有 REST 错误响应统一返回 `status / errorCode / error / skill / details / suggestedFixes / relatedSkills / retryStrategy / retryAfterSeconds` 形状，AI Agent 可基于 errorCode 做确定性自愈，无需 NLP 解析自由文本；`unknownParams` 错误自动生成可重放的 SuggestedFix。
- **高风险技能二次确认** — 新增 `ConfirmationTokenService`（内存字典 + 5 分钟 TTL，token 与 `(skillName, argsHash)` 绑定，SHA256 哈希防 token-then-modify-args 攻击）。`SkillRouter.Execute` 新增 confirmation gate：当 `RiskLevel="high"` 或 `Operation` 含 `Delete` 时，首次调用返回 `CONFIRMATION_REQUIRED` + 新 token + 内嵌 dryRun 预览；二次调用带 `_confirm` 校验通过后执行；`_confirm` 加入 `_reservedBodyParameters`，不传给 skill 自身。`UnitySkillsWindow` Server 标签页 Settings 卡片新增 toggle，默认关闭——全自动场景完全无感。
- **`GET /jobs` 长轮询端点** — 新增三个绕开 skill router 的轻量端点：`GET /jobs`（最近 N 个 BatchJobRecord 列表）、`GET /jobs/{id}`（完整快照 + recentProgress + terminal 标记）、`GET /jobs/{id}/logs`（结构化日志，带 stage/level/code），专为高频进度轮询设计（200–500ms 拉一次即可获得平滑进度）。Windows HttpListener 的 chunked + flush 行为不可靠，按事先约定走轮询降级而非 SSE。
- **`unity_diagnose` 聚合诊断 Skill** — 新增 `DiagnoseSkills` 模块（1 个 Skill），单调用返回 console errors + 编译状态 + 最近 5 个 workflow tasks + 服务器统计 + 最近 10 个 jobs，AI 排错时取代 `console_get_logs / workflow_* / health` 等 4–5 个 Skill 的串联调用。
- **Python 客户端长轮询/诊断辅助** — `unity_skills.py` 新增 `get_job(id)` / `list_jobs(limit)`（走轻量 `GET /jobs` 端点）、`poll_job(id, interval, timeout, on_progress)` 长轮询便捷封装、`diagnose(...)` 聚合诊断快捷调用。

### Changed
- **`/skills/recommend` 检索增强** — `includeSchema=true` 返回完整参数定义、outputs / tags / riskLevel；score 归一化为 `confidence: high(≥10) / medium(≥5) / low`，AI 可直接按置信度分支。
- **`ResolveSkillNotFound` 智能 did-you-mean** — 用 Levenshtein 距离给出最近 5 个建议，取代原 "前 20 个名字" 的浪费输出。
- **manifest / schema 响应体瘦身** — `SkillRouter` manifest / schema 取消 `Formatting.Indented`，响应体减小约 30%。
- **HTTP 异常透出** — `SkillsHttpServer` 把 swallowed catch 改成显式异常 + 日志，便于排错。
- **类型缓存与过期清理** — `SkillsCommon` 类型查找缓存逻辑优化，新增过期运行时清理；改进测试文件夹检测策略。
- **`ConfirmationTokenService.IsHighRisk` 可见性收紧** — 改为 `internal`，因 `SkillRouter.SkillInfo` 是 `internal`，`public` 方法的参数不能引用更窄可见性的类型（CS0051）。
- **GameObject 文档扩展** — `gameobject_set_transform` 文档补充 World / Local / RectTransform 三套参数空间（`localPos*`、`anchoredPos*`、`anchor*`、`pivot*`、`sizeDelta*`、`width / height`），并明确 RectTransform 专属参数在普通 Transform 上会被忽略；`gameobject_create_batch / delete_batch / duplicate_batch / rename_batch` 补齐 `items` 参数表格行。
- **多个模块文档微调** — `asset / component / debug / history / light / material / yooasset` 的 SKILL.md 同步最新 Skill 行为说明。
- **Skill 计数文档同步** — 文档总数从 `713` 修正为 `714`（新增 `unity_diagnose` +1，与 Unity 端反射计数一致）；README / agent.md / SKILL.md 模块表加入 Diagnose 行；为 Volume / PostProcess / Decal / URP 4 个 SRP 模块加 `†` 标注，说明 URP 未安装时这 4 个模块以同名 stub 返回 `NoURP()`，rg 源码计数（747）≠ 运行时计数（714）的差额由 `#if !URP / #else` 双分支编译解释。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.8.1`。

## [1.8.0] - 2026-04-24

### Added
- **YooAsset 资源管理模块** — 新增 40 个 Skill（`yooasset_*`），覆盖资源包构建、加载、释放、更新、文件系统查询和 PlayMode 模拟，基于反射实现零编译依赖（`#if YOO_ASSET`）。
- **Netcode 网络模块** — 新增 33 个 Skill（`netcode_*`），覆盖 NetworkManager 创建/配置、NetworkObject/NetworkTransform 管理、Prefab 列表、Scene Management、Transport 配置和运行时启停（`#if NETCODE_GAMEOBJECTS`）。
- **Shader Graph 模块** — 新增 23 个 Skill（`shadergraph_*`），支持创建/查看/编辑 Shader Graph 和 Sub Graph 资产，含节点增删、连线、属性管理等操作。配套 `ShaderGraphReflectionHelper`（2697 行）和 `ShaderGraphNodeRegistry` 实现类型安全的反射编辑。
- **DOTween 动画模块** — 新增 21 个 Skill（`dotween_*`），覆盖 DOTween 状态查询、Settings 配置、Tween/Sequence 脚本生成，以及 DOTween Pro Animation 组件的完整 CRUD。配套 `DOTweenReflectionHelper` 和 `DOTweenPresenceDetector` 实现纯反射调用。
- **PostProcess 后处理模块** — 新增 20 个 Skill（`postprocess_*`），提供 SRP 后处理效果的统一管理，含 Bloom、DoF、Tonemapping、Vignette、Color Adjustments 快捷配置。
- **Volume 体积系统模块** — 新增 18 个 Skill（`volume_*`），支持 VolumeProfile 创建/管理、VolumeComponent 增删改查、批量参数设置。
- **Graphics 图形设置模块** — 新增 11 个 Skill（`graphics_*`），涵盖质量设置、渲染管线资产管理、Always Included Shaders 和 Shader Stripping 配置，从 Project 模块独立为专用模块。
- **URP 管线模块** — 新增 14 个 Skill（`urp_*`），覆盖 URP 资产配置、Renderer 数据和 Renderer Feature 的增删改查与启停。
- **Decal 贴花模块** — 新增 14 个 Skill（`decal_*`），支持 URP Decal Projector 的创建/配置/查找/批量操作，含 Renderer Feature 自动注入。
- **RenderPipelineSkillsCommon** — 新增 SRP 共享基础设施（877 行），为 URP、Volume、PostProcess、Decal、Graphics 模块提供统一的渲染管线感知和配置操作辅助方法。
- **6 个新 Advisory 模块** — `addressables-design`（8 文档）、`netcode-design`（9 文档）、`shadergraph-design`（5 文档）、`unitask-design`（8 文档）、`dotween-design`（8 文档）、`yooasset-design`（8 文档），Advisory 总数从 13 增至 19。
- **asmdef 扩展** — 新增 `Unity.Netcode.Runtime`、`YooAsset`、`Unity.RenderPipelines.*.Runtime` 程序集引用；新增 `NETCODE_GAMEOBJECTS`、`YOO_ASSET`、`SRP_CORE`、`URP`、`HDRP` 版本定义。
- **SkillCategory 扩展** — `UnitySkillAttribute` 新增 Netcode、YooAsset、DOTween、Graphics、Volume、URP、Decal、PostProcess、ShaderGraph 共 9 个分类枚举。
- **SkillRouter ShaderGraph 路由** — 新增 `shadergraph`/`subgraph`/`着色图`/`子图` 意图关键词映射。

### Changed
- **路径检查统一** — 多个模块（AssetImportSkills、AssetSkills、CleanerSkills、SkillPlanningService、GameObjectFinder）统一使用 `SkillsCommon.PathExists()` 替代重复的 `File.Exists + Directory.Exists` 组合。
- **类型查找缓存** — `SkillsCommon.FindTypeByName()` 提供跨程序集类型查找与缓存（含 null miss 缓存），`PerceptionSkills.FindTypeInAssemblies` 委托至此实现。
- **Quality 设置迁移** — `project_get_quality_settings` 和 `project_set_quality_level` 从 ProjectSkills 迁移至 GraphicsSkills，与渲染管线设置统一管理。
- **LightmapSettings API 适配** — `LightGetLightmapSettings` 改用 `Lightmapping.lightingSettings` 读取 `lightmapMaxSize`/`lightmapPadding`，兼容新版 LightingSettings 工作流。
- **spritePackingTag 兼容处理** — AssetImportSkills 对已废弃的 `spritePackingTag` 加 `#if !UNITY_2023_1_OR_NEWER` 条件编译保护。
- **CinemachineSkills 编译清理** — `FindCinemachineType` 方法增加 `#if CINEMACHINE_2 || CINEMACHINE_3` 条件编译，消除未安装 Cinemachine 时的编译警告。
- **UnitySkillsWindow 优化** — Validate 按钮文本本地化，移除未使用的 `_showSkillConfig` 和 `_autoStartServer` 字段。
- **SkillPlanningService 简化** — `ResolveGameObject` 使用默认参数合并两个重载；路径存在性检查统一委托 `SkillsCommon.PathExists`。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.8.0`。

### Docs
- **9 个新功能模块文档** — decal、dotween、graphics、netcode、postprocess、shadergraph、urp、volume、yooasset 各含完整 SKILL.md。
- **6 个新 Advisory 文档集** — 共 ~46 个 markdown 文档，覆盖 Addressables、Netcode、ShaderGraph、UniTask、DOTween、YooAsset 的设计要点与常见陷阱。
- **architecture / patterns advisory 扩展** — architecture 新增"执行顺序与入口保护"章节；patterns 新增"Decision Lab"对比决策方法。
- **SKILL.md 统计同步** — 模块文档目录从 53 更新为 68（49 功能 + 19 Advisory）。

## [1.7.3] - 2026-04-20

### Added
- **Cinemachine 能力全面提升** — 新增 11 个 Skill（`cinemachine_set_priority`、`cinemachine_set_blend`、`cinemachine_set_brain`、`cinemachine_create_sequencer`、`cinemachine_sequencer_add_instruction`、`cinemachine_create_freelook`、`cinemachine_configure_camera_manager`、`cinemachine_configure_body`、`cinemachine_configure_aim`、`cinemachine_configure_extension`、`cinemachine_configure_impulse_source`），Cinemachine 技能总数从 23 增至 34，覆盖 Priority/Blend/Brain 配置、Sequencer/FreeLook 创建、Body/Aim 阶段统一配置、Extension 与 ImpulseSource 调节。
- **纹理导入器扩展** — 新增 `texture_get_import_settings`、`texture_find_assets`、`texture_get_info`、`texture_find_by_size`、`texture_set_type`、`texture_set_platform_settings`、`texture_get_platform_settings`、`texture_set_sprite_settings`、`sprite_set_import_settings`，支持按尺寸查找纹理、逐平台覆盖设置、Sprite 专属配置等。
- **音频导入器与场景技能扩展** — 新增 `audio_get_import_settings`、`audio_find_clips`、`audio_get_clip_info`、`audio_add_source`、`audio_get_source_info`、`audio_set_source_properties`、`audio_find_sources_in_scene`、`audio_create_mixer`，覆盖音频资产查询、AudioSource 场景管理和 AudioMixer 创建。
- **模型导入器扩展** — 新增 `model_get_import_settings`、`model_find_assets`、`model_get_mesh_info`、`model_get_materials_info`、`model_get_animations_info`、`model_get_rig_info`、`model_set_animation_clips`、`model_set_rig`，覆盖网格统计、材质/动画/骨骼信息查询、动画片段分割与绑定模式切换。
- **资产标签管理** — 新增 `asset_set_labels` 和 `asset_get_labels`，支持对资产设置和读取标签。

### Changed
- **CinemachineAdapter 架构抽象** — 新增 `CinemachineAdapter.cs` 适配层（562 行），将 Cinemachine 2.x 与 3.x 的 API 差异集中到适配器，`CinemachineSkills` 的业务方法不再包含条件编译，提高可维护性和可读性。
- **GameObjectFinder 增强** — 新增 `SafePathExists` 验证方法和 `EnsureDirectoryExists` 辅助方法，统一资产路径校验逻辑。
- **SkillPlanningService 批量分析重构** — 引入 `BatchAnalyzeContext` 上下文对象，将批量操作的 item 解析、错误收集、计划构建统一封装，消除多个 `Analyze*Batch` 方法间的重复代码。
- **UIToolkitSkills / GameObjectSkills 代码质量提升** — 提取公共 helper、消除重复模式、补全日志记录。

### Docs
- **importer 模块文档大幅扩展** — `importer/SKILL.md` 从基础导入设置扩展到涵盖查询、运行时、平台覆盖、动画/骨骼等完整能力矩阵。
- **cinemachine 模块文档补全** — `cinemachine/SKILL.md` 新增全部 11 个 Skill 的参数文档。
- **asset 模块文档更新** — `asset/SKILL.md` 新增 `asset_set_labels`、`asset_get_labels` 文档。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.7.3`。

## [1.7.2] - 2026-04-18

### Changed
- **SkillRouter 热路径性能优化** — `SkillInfo` 注册时预计算并缓存 `ParameterNames` 与 `AllowedParameterSet`，`Execute`/`DryRun` 的未知参数校验不再每次分配新的数组/`HashSet`；`GetSchema()` 新增结果缓存 `_cachedSchema`，避免每次调用都重新序列化 manifest,多次访问时开销降为常量。
- **BatchExecutor 反射结果缓存** — `BatchExecutor` 新增 `ConcurrentDictionary<Type, bool>` 缓存 `HasErrorMember` 反射结果，大规模批量操作时避免对每个 item 重复执行 `GetProperty("error")` / `GetField("error")`。
- **AsyncJobService 代码去重** — 将 Test 作业 filter 构建逻辑抽取为私有 `BuildTestFilter` 方法，消除 `StartTestRun` 与 Job reconnect 分支之间的重复块，修改测试过滤规则时只需改一处。
- **BatchJobService 日志写入统一** — 取消 Job 的日志写入改用现有 `AddLog()` 辅助方法，使所有日志落盘逻辑走同一条路径，便于后续统一格式或注入遥测。
- **SkillsHttpServer 清理冗余字段** — 移除 `RequestJob.ResponseDispatched` 与所有对它的赋值。该字段自引入以来从未被读取，删除后 request pool 状态更精简。

### Fixed
- **SKILL.md 幽灵引用修复** — skillcheck 审计发现 11 个模块（cinemachine/cleaner/optimization/profiler/project/scriptableobject/smart/terrain/timeline/batch 及 Routing 区块）的 `DO NOT` 章节指向了不存在的"纠正后 Skill"，AI 被误导后仍会调用 404 路由。统一替换为真实 Skill 名（例如 `optimize_compress_textures`→`optimize_compress_texture`、`terrain_set_heights`→`terrain_set_heights_batch`、`smart_query`→`smart_scene_query` 等）。
- **SKILL.md 反向错误修复** — `shader/SKILL.md` 将 `shader_get_properties` 错误标为"不存在"，实际该 Skill 存在且返回 shader 属性定义；`navmesh/SKILL.md` 同样把实际存在的 `navmesh_set_agent`、`navmesh_add_obstacle` 标记为幻觉。改为说明它们与 `component_*` 的分工关系，避免 AI 绕开真实 Skill。

### Docs
- **batch 模块补齐 Skill 文档** — `batch/SKILL.md` 新增 `batch_query_assets`（6 个参数含 `searchFilter`/`folder`/`typeFilter`/`namePattern`/`labelFilter`/`maxResults`）与 `batch_retry_failed`（`reportId`/`runAsync`/`chunkSize`）的完整表格，此前这两个 Skill 仅存在于 C# 但未在文档中暴露。
- **agent.md 目录结构同步** — `Editor/Skills/` 由 55 更新为 61 个 C# 文件；`unity-skills~/skills/` 由 54 更新为 53 个模块文档（40 functional + 13 advisory），匹配 v1.7.0 以来的 importer/workflow 目录合并结果。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.7.2`。

## [1.7.1] - 2026-04-17

### Added
- **机器可读 Skill Schema 端点** — 新增 `GET /skills/schema`，返回带 `schemaVersion`、参数定义、Skill 元数据和保留请求参数的结构化清单，便于 AI Agent 在低 token 场景下精确获取能力边界。
- **Python `get_skill_schema()`** — Python 客户端新增 `get_skill_schema()`，可直接读取服务端 canonical skill schema。
- **`test_smoke_skills` 回归验证 Skill** — Test 模块新增 `test_smoke_skills`，对安全只读技能直接执行、对其余技能走 dry-run，用于快速 smoke test 与发布前回归检查。

### Changed
- **Cinemachine 属性设置增强** — `cinemachine_set_vcam_property` 现支持 `fov`、`nearClip`、`farClip`、`orthoSize` 等镜头简写参数，设置常见 Lens 属性时更直接。
- **Skill 参数校验升级** — SkillRouter 现在会识别未知参数、返回允许参数列表，并对常见误传参数给出建议与提示；语义校验结果也会更完整地体现在 execute / dry-run / plan 响应中。
- **异步测试作业基础设施增强** — 异步测试与 smoke job 的作业管理能力得到扩展，提升测试型 Skill 的可观测性与复用性。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.7.1`。

### Fixed
- **Undo / Redo 事务边界修复** — 修正 REST 调用场景下的撤销分组与事务边界处理，改善 `editor_undo`、`editor_redo` 以及 workflow 撤销/重做的一致性。
- **只读组件查询副作用修复** — `ComponentSkills` 在读取 `Renderer` 材质属性时改用安全路径，避免查询型操作意外触发材质实例化。
- **场景感知与辅助行为稳定性提升** — 改进 `PerceptionSkills` 场景根对象枚举方式，并修复 `CanvasGroup` Undo 注册、书签空选择处理，以及 XR 场景报告对 ActionBased locomotion/turn provider 的识别。

### Docs
- **模块文档与参考资料增强** — 多个 `SKILL.md` 补充了更精确的签名、参数说明和调用示例，并为 importer、ProBuilder、UI、UI Toolkit、XR 等模块拆分出独立 reference 文档。
- **统计信息同步** — 文档统计已同步为 `41` 个功能模块、`543` 个 REST Skills，且 Test 模块更新为 `11` 个 Skills。

## [1.7.0] - 2026-04-15

### Added
- **统一异步 Job 基础设施 `AsyncJobService`** — 新增统一 Job 模型，接入 Test Runner、包管理和脚本变更监测。Job 状态、进度事件和日志通过 `BatchPersistence` 持久化到 `Library/UnitySkills/batch_state.json`，Domain Reload 后未完成作业会以 `reconnecting` 状态恢复。
- **批量处理服务 `BatchJobService`** — 新增批量作业执行器，负责 Batch 预览结果的排队、分块执行、取消、报告生成，以及与 `WorkflowManager` 的会话级联动。
- **Batch Skill 模块** — 新增 21 个 Batch/Job 相关 Skill，包括 `batch_query_*`、`batch_preview_*`、`batch_execute`、`batch_report_*`、`batch_retry_failed` 以及 `job_status`/`job_logs`/`job_list`/`job_wait`/`job_cancel`，形成查询、预览、执行、报告、重试与状态查询闭环。
- **作业模型与持久化** — 新增 `BatchModels.cs` 与 `BatchPersistence.cs`，定义批量作业、报告、预览、日志、进度事件等数据结构，并提供 JSON 持久化与 reload 后恢复逻辑。
- **Skill 规划服务 `SkillPlanningService`** — 新增通用规划引擎，为 Skill 提供参数校验、语义检查、变更预测、风险提示和 `serverAvailability` 预判；HTTP 层新增 `POST /skill/{name}?mode=dryRun` 与 `POST /skill/{name}?mode=plan`。
- **`workflow_plan` 聚合规划 Skill** — Workflow 模块新增 `workflow_plan`，可对多步 Skill 调用做聚合规划，输出总风险、依赖关系、分步计划与警告信息。

### Changed
- **Perception Skill 全面升级** — 新增 7 个场景感知 Skill（`scene_analyze`, `scene_health_check`, `scene_contract_validate`, `scene_component_stats`, `scene_find_hotspots`, `scene_diff`, `project_stack_detect`），现有 Skill 补充 `scene_export_report`、`scene_dependency_analyze`、`scene_context` 等能力，Perception 模块从 11 个 Skill 扩展到 18 个。
- **SkillRouter 增强** — `UnitySkillAttribute` 新增 `MutatesScene`、`MutatesAssets`、`MayTriggerReload`、`RiskLevel`、`RequiresPackages` 元数据；SkillRouter 初始化时构建输出索引并扩展中英文意图同义词表；新增 `DryRun`/`Plan` 请求模式。
- **技能文档规范化** — 14 个 SKILL.md 模块文档新增标准参数表（参数名/类型/必选/默认值/描述）和 Canonical Signature 块，所有 Skill 参数与 C# 方法签名完全一致。
- **Skill 数量提升** — 总计从 513 提升到 542（+29 个），功能模块从 40 个增加到 41 个（新增 Batch），Advisory 模块从 14 个调整为 13 个（移除 XR advisory，其内容合并到 xr/SKILL.md）。

### Fixed
- **Batch 作业恢复与状态一致性** — `BatchPersistence` 会在 Domain Reload 后将未终态 Job 规范化为 `reconnecting`，避免批量任务在重载后丢失执行状态。
- **Test Runner 回调泄漏** — `AsyncJobService` 在 Job 完成后显式 `UnregisterCallbacksFromObject`，防止回调对象泄漏导致内存占用持续增长。
- **Skill 路由中文匹配** — `SkillRouter` 新增中文同义词表，确保"创建方块"等中文自然语言能正确路由到 `gameobject_create`。

## [1.6.9] - 2026-04-03

### Added
- **依赖链查询端点 `/skills/chain`** — 新增 GET `/skills/chain?output=instanceId` 端点，基于 `Outputs` 元数据构建的反向索引，快速查找能产出指定字段的 Skill 链，支持 AI Agent 自动编排多步工作流。
- **Dry-Run 模式** — POST `/skill/{name}?dryRun=true` 仅验证参数合法性而不实际执行技能，返回参数解析结果和缺失必选参数提示，便于 Agent 预检查调用可行性。
- **意图解析增强** — `SkillRouter` 新增中英文同义词映射表（70+ 条目）、操作类型提取（Create/Delete/Query/Modify/Execute/Analyze）和分类关键词匹配，`/skills/recommend` 端点支持中文子串匹配（如"创建方块"直接匹配到 `gameobject_create`）。
- **输出索引** — `SkillRouter` 初始化时构建 `output field → producing skills` 反向索引，支撑依赖链查询和意图推荐的输出字段匹配。

### Fixed
- **Domain Reload 后服务器偶发不重启** — 新增 `ProcessJobQueue` 安全网机制：每 5 秒检测服务器是否应运行但未运行，自动触发恢复，不再完全依赖 `EditorApplication.delayCall`（该 API 在某些 Unity 版本/状态下可能不触发）。同时将端口释放等待从 500ms 增加到 2000ms，`delayCall` 恢复增加 1 秒延迟缓冲端口释放。
- **连续失败计数过于激进** — `MaxConsecutiveFailures` 从 5 提升到 10；新增 5 分钟时间衰减机制，距上次失败超过 5 分钟自动重置计数器，防止历史失败累积导致服务器永久放弃自动重启。
- **必选参数判定优化** — `SkillRouter` 新增 `IsParameterRequired()` 方法替代简单的 `!p.HasDefaultValue` 判断，正确处理值类型可空参数的必选性识别。

### Changed
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.6.9`。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.7.0`。

## [1.6.8] - 2026-04-03

### Fixed
- **`gameobject_create` parentName 参数失效** — 文档声称 `gameobject_create` 支持 `parentName` 参数，但 C# 实现中缺失该参数，SkillRouter 静默忽略导致子物体被创建在场景根层级而非预期父物体下。现已在方法签名中添加 `parentName`/`parentInstanceId`/`parentPath` 三种父物体标识参数，创建后自动 `SetParent`，坐标改为 `localPosition` 语义。
- **`gameobject_create_batch` 缺少 parent 支持** — `BatchCreateItem` 同步添加 `parentName`/`parentInstanceId`/`parentPath` 字段，批量创建时支持为每个物体指定父物体。
- **`prefab_instantiate` 缺少 parent 支持** — 新增 `parentName`/`parentInstanceId`/`parentPath` 参数，实例化后自动设置父物体，返回值新增 `path` 字段。
- **`prefab_instantiate_batch` 缺少 parent 支持** — `BatchInstantiateItem` 同步添加 parent 相关字段。

### Changed
- **文档与实现一致性修复** — `gameobject/SKILL.md` 补充 `parentInstanceId`/`parentPath` 参数说明，`prefab/SKILL.md` 同步更新参数表和 batch item 属性列表。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.6.8`。

## [1.6.7] - 2026-04-02

### Added
- **Intent-Level Skill Metadata (v1.7 Attributes)** — 全部 513 个 Skill 的 `[UnitySkill]` 特性新增 6 个结构化元数据字段：`Category`（SkillCategory 枚举）、`Operation`（SkillOperation Flags 枚举: Query/Create/Modify/Delete/Execute/Analyze）、`Tags`（语义标签数组）、`Outputs`（返回字段声明）、`RequiresInput`（前置依赖声明）、`ReadOnly`（纯查询标记）。
- **`/skills` 过滤查询 API** — GET `/skills` 端点支持 query string 过滤：`category`、`operation`、`tags`、`readOnly`、`q`（文本搜索 name+description+tags），多条件 AND 组合。无参数调用完全向后兼容。
- **`/skills/recommend` 意图推荐端点** — 新增 GET `/skills/recommend?intent=create+cube&topN=10`，基于关键词评分排序（name=3分, tags=2分, description=1分），返回 top-N 匹配 Skill 及 relevance score。
- **Metadata Validation 工具** — 编辑器 Skills 标签页新增 **Validate** 按钮，检查 6 条元数据规则（Category/Operation/Tags/Outputs 完整性、ReadOnly 与 TracksWorkflow 矛盾检测、Delete/Modify 操作的 RequiresInput 检查），结果输出到 Console。
- **Python 客户端增强** — `get_skills()` 新增 `category`/`operation`/`tags`/`read_only`/`q` 过滤参数；新增 `find_skills(intent, top_n)` 调用服务端推荐；新增 `get_skill_chain(target_output)` 查找产出特定字段的 Skill 链。

### Changed
- **SkillsHttpServer QueryString 管道** — `RequestJob` 新增 `QueryString` 字段，HTTP 请求的查询字符串从 `ListenLoop` 完整传递到 `ProcessJob`，支撑过滤和推荐端点。
- **SkillRouter Manifest 增强** — `/skills` manifest 新增 `categories` 和 `operationTypes` 顶层字段；每个 Skill 条目新增 `category`、`operation`、`tags`、`outputs`、`requiresInput`、`readOnly` 字段。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和文档同步提升到 `1.6.7`。

## [1.6.6] - 2026-03-26

### Fixed
- **CM3 `PrioritySettings` 编译兼容修复** — `CinemachineSkills.cs` 不再依赖 `PrioritySettings` 的隐式 `int` 转换；`cinemachine_create_vcam` 和 `cinemachine_set_active` 统一改为使用 `Priority.Value` 这一最低公共 API，修复 Unity 2022.3 项目在安装部分 `Cinemachine 3.0.x` 预览版本时出现的 `CS0029` / `CS0030` 编译错误。
- **`cinemachine_set_active` 返回值修正** — CM3 分支返回消息现在输出实际优先级数值，而不是 `PrioritySettings` 结构体对象文本。

### Changed
- **CM3 支持边界说明** — 文档明确当前 `Cinemachine 3` 兼容策略以 `3.0.0-pre.5+ / stable 3.x` 的共同 API 为基线；更早的 `3.0.0-pre.1/.2` 因核心相机 API 仍在演化，不纳入当前兼容范围。
- **Package Manager 元数据补全** — `SkillsForUnity/package.json` 新增 `changelogUrl`，Unity Package Manager 的 `Changelog` 按钮现在会跳转到仓库中的 `CHANGELOG.md`。
- **版本号更新** — `SkillsLogger.Version`、`package.json`、Python helper 和安装文档同步提升到 `1.6.6`。

## [1.6.5] - 2026-03-20

### Added
- **SKILL.md 双模式系统 (Semi-Auto / Full-Auto)**：全新操作模式机制，默认半自动模式仅激活 ~80 个高频 Skills（script/perception/scene/editor/asset/workflow/debug/console + 14 advisory），大幅降低 Token 消耗；用户说"全自动模式"/"full auto" 时激活全部 513 Skills。
- **防幻觉 Guardrails**：全部 39 个功能模块 SKILL.md 新增 `## Guardrails` 段落，包含 Mode 声明、DO NOT 幻觉列表（常见不存在的 Skill 名称和参数错误）、Routing 路由提示（引导 AI 使用正确模块）。
- **Skill 命名约定**：模块索引新增 `Skill Naming Convention` 段落，列出全部有效 module 前缀，AI 可据此判断 Skill 是否存在。
- **Advisory 模块触发词优化**：14 个 advisory 模块的 YAML description 全面升级，增加自然语言触发词（"怎么组织代码"、"太慢了"、"用什么模式好" 等）和问题描述型触发词，中英文覆盖更智能。
- **`component_set_property` 新增 `assetPath` 参数**：支持将 Project Asset（ScriptableObject、Prefab、Material、Texture、AudioClip 等）赋值给组件的 Object 引用字段。通过 `AssetDatabase.LoadAssetAtPath` 加载资产，支持精确类型匹配与降级兼容。`component_set_property_batch` 同步支持。
- **`prefab_set_property` (1 skill)**：新增 Prefab 资产属性编辑技能，通过 `SerializedObject` + `SerializedProperty` 直接编辑 Prefab Asset 文件的组件字段（无需实例化到场景）。支持：
  - 基本类型（int/float/bool/string/enum）、Vector2/3/4、Color、Rect、Bounds、LayerMask
  - Asset 引用赋值（通过 `assetReferencePath` 参数）
  - Prefab 内子对象编辑（通过 `gameObjectName` 参数）
  - 属性名自动回退（`propertyName` → `m_PropertyName` → `_propertyName` → `m_propertyName`）

### Changed
- **SKILL.md 模块索引新增 Mode 列**：38 个功能模块标注 SA (Semi-Auto) 或 FA (Full-Auto)，14 个 advisory 模块明确标注"双模式均可用"。
- **主入口 SKILL.md**：YAML description 新增 16 个中英文触发词（含模式切换词）；Core Rule #2 添加 `[Full-Auto]` 前缀；workflow/gameobject 示例标注为 Full-Auto 示例。
- **全部模块 SKILL.md 触发词标准化**：54 个 SKILL.md 文件均包含标准 `Triggers:` 格式的中英文双语触发词。
- **REST Skills 总数**：512 → 513（+1 prefab_set_property）。
- **Prefab 模块**：10 → 11 skills。

### Docs (SKILL.md 文档质量审计与修复 — 26 文件)
- **Batch Skill 返回值补全**：为 9 个模块共 25 个 batch 技能补全 `**Returns**` 结构文档：gameobject（9）、component（3）、light（2）、material（4）、asset（3）、importer（3）、prefab（1）、ui（1）、script（1）。
- **三元定位参数补全**：修复 `gameobject_set_transform`、`gameobject_set_parent`、`gameobject_set_active` 缺失的 `instanceId`/`path` 参数文档；`gameobject_set_parent` 参数名从 `name`/`parentName` 修正为 C# 实际签名 `childName`/`childInstanceId`/`childPath`/`parentName`/`parentInstanceId`/`parentPath`（6 参数完整文档）。
- **Object Targeting 统一说明**：为 gameobject、component、light、material 四个功能模块顶部新增"Object Targeting"注释段落，说明所有单对象 Skill 支持 `name`/`instanceId`/`path` 三元定位。
- **Batch 参数文档增强**：`gameobject_set_parent_batch` 补全 6 参数说明 + 三种定位方式示例；`light_set_properties_batch` 补全全部可用参数（identifier + `r`/`g`/`b`/`intensity`/`range`/`shadows`）+ 混合示例。
- **`component_set_property` 类型示例**：新增 5 种 `value` 参数类型的用法示例（float/bool、Vector3 JSON、Color JSON、Enum 字符串），消除类型模糊导致的幻觉风险。
- **Component 技能可见性**：`component_set_enabled` 和 `component_copy` 从 "Additional Skills" 部分提升到 Skills Overview 表格，提高 AI 发现率。
- **Advisory 模块 Mode 自声明**：13 个 advisory 模块（architecture/adr/performance/asmdef/blueprints/script-roles/scene-contracts/testability/patterns/async/inspector/scriptdesign/project-scout）新增 `**Mode**: Both (Semi-Auto + Full-Auto) — advisory only, no REST skills` 声明，实现 52/52 模块 SKILL.md 全覆盖 Mode 标记（8 SA + 31 FA + 13 Both）。
- **缺失 Guardrails 补建**：为 patterns、async、inspector 三个 advisory 模块新建 `## Guardrails` 段落（含 Mode 声明和反模式指导），实现全部 advisory 模块 Guardrails 100% 覆盖。
- **Cinemachine deprecated 增强**：`cinemachine_add_component` 弃用标记从行内括号改为醒目 blockquote `> **DEPRECATED**`，并补全 `instanceId`/`path`/`componentType` 参数文档。
- **`cinemachine_set_targets` 参数补全**：新增 `instanceId` 和 `path` 参数说明，支持精确定位 VCam。
- **Terrain layerIndex 说明**：`terrain_paint_texture` 的 `layerIndex` 参数补充"0-based"说明和 `terrain_get_info` 查询引导。

## [1.6.4] - 2026-03-15

### Added
- **XRSkills (22 skills)**：新增 `XRSkills.cs` XR Interaction Toolkit 技能模块 + `XRReflectionHelper.cs` 反射辅助类，通过纯反射实现 XRI 2.x（Unity 2022）/ 3.x（Unity 6）跨版本兼容，无需编译期依赖 XRI 程序集。包含：
  - **Setup & Validation (5 skills)**：`xr_check_setup`（全面检查 XR 项目配置）、`xr_setup_rig`（创建完整 XR Origin Rig 含 Camera/Left/Right Controller 层级）、`xr_setup_interaction_manager`（添加 XRInteractionManager）、`xr_setup_event_system`（替换 StandaloneInputModule 为 XRUIInputModule）、`xr_get_scene_report`（XR 场景诊断报告）
  - **Interactor Skills (4 skills)**：`xr_add_ray_interactor`（射线交互器 + LineRenderer）、`xr_add_direct_interactor`（近距离抓取 + SphereCollider trigger）、`xr_add_socket_interactor`（插座交互器）、`xr_list_interactors`（列出所有交互器）
  - **Interactable Skills (4 skills)**：`xr_add_grab_interactable`（可抓取物体 + Rigidbody + Collider + movementType 配置）、`xr_add_simple_interactable`（简单交互）、`xr_configure_interactable`（配置交互属性）、`xr_list_interactables`（列出所有交互物体）
  - **Locomotion Skills (5 skills)**：`xr_setup_teleportation`（传送提供者）、`xr_add_teleport_area`（传送区域）、`xr_add_teleport_anchor`（传送锚点 + 可视化指示器）、`xr_setup_continuous_move`（连续移动）、`xr_setup_turn_provider`（Snap/Continuous 转向）
  - **Advanced Skills (4 skills)**：`xr_setup_ui_canvas`（Canvas XR 兼容化 + TrackedDeviceGraphicRaycaster）、`xr_configure_haptics`（触觉反馈）、`xr_add_interaction_event`（交互事件绑定）、`xr_configure_interaction_layers`（交互层配置）
- **XR Advisory 模块**：新增 `skills/xr/SKILL.md` 文档，包含 6 个 XR 开发工作流指南（Rig 搭建、抓取交互、传送系统、连续移动、XR UI、交互事件与反馈）、组件依赖关系图、movementType 选择指南、版本兼容性说明。
- **XRReflectionHelper 反射辅助**：25+ XR 类型的版本映射表（XRI 3.x 子命名空间 → 2.x 根命名空间 fallback），缓存类型解析，版本自动检测（通过命名空间探测区分 2.x/3.x）。

### Changed
- **asmdef versionDefines 扩展**：`UnitySkills.Editor.asmdef` 新增 `XRI`（`com.unity.xr.interaction.toolkit [2.0,4.0)`）和 `XR_CORE_UTILS`（`com.unity.xr.core-utils [2.0,4.0)`）条件编译符号。不添加 XRI 程序集引用（纯反射）。
- **REST Skills 总数**：490 → 512（+22 XR skills）。
- **Skills 文件数**：39 → 40 个 `*Skills.cs` 文件。
- **Advisory 模块数**：13 → 14（+1 XR advisory）。

## [1.6.3] - 2026-03-14

### Added
- **ProBuilderSkills (22 skills)**：新增 `ProBuilderSkills.cs` 模块，通过条件编译 `#if PROBUILDER` 支持可选包 `com.unity.probuilder`（5.x–7.x）。未安装时所有 skill 返回友好错误提示。包含：
  - `probuilder_create_shape`：创建参数化 ProBuilder 形状（Cube/Sphere/Cylinder/Cone/Torus/Prism/Arch/Pipe/Stairs/Door/Plane），支持位置、尺寸、旋转设置，支持 `parent` 参数指定父对象
  - `probuilder_extrude_faces`：面拉伸（IndividualFaces/FaceNormal/VertexNormal 三种模式）
  - `probuilder_subdivide`：细分整个网格或指定面
  - `probuilder_bevel_edges`：边倒角，支持顶点索引对指定
  - `probuilder_delete_faces`：按索引删除面
  - `probuilder_merge_faces`：合并多个面为单个面
  - `probuilder_set_face_material`：按面设置材质（支持 materialPath 或 submeshIndex）
  - `probuilder_flip_normals`：翻转面法线方向
  - `probuilder_get_info`：获取网格完整信息（顶点/面/边/三角形数、形状类型、材质列表、submesh 分布）
  - `probuilder_center_pivot`：居中枢轴或设置到指定世界坐标
  - `probuilder_create_batch`：批量创建多个 ProBuilder 形状
  - `probuilder_move_vertices`：按增量移动顶点（用于斜坡/坡道等造型）
  - `probuilder_set_vertices`：设置顶点绝对位置
  - `probuilder_get_vertices`：查询顶点位置信息
  - `probuilder_combine_meshes`：合并多个 ProBuilder 网格
  - `probuilder_set_material`：设置整个网格的材质（支持颜色快捷方式）

- **UISkills 新增 10 skills**（16 → 26）：基于 UGUI 源码实现完整控件层级结构：
  - `ui_create_dropdown`：创建 Dropdown（含 Template/ScrollRect/Viewport/Content/Item 完整子层级和 Toggle 选项），支持逗号分隔的选项列表
  - `ui_create_scrollview`：创建 ScrollRect 滚动视图（含 Viewport + RectMask2D + Content），支持方向和 MovementType 配置
  - `ui_create_rawimage`：创建 RawImage 元素（用于 Texture2D/RenderTexture 显示）
  - `ui_create_scrollbar`：创建独立 Scrollbar（含 Sliding Area + Handle），支持四方向和离散步数
  - `ui_set_image`：设置 Image 高级属性（Type: Simple/Sliced/Tiled/Filled、FillMethod: Radial360/Horizontal/Vertical 等、fillAmount、preserveAspect）
  - `ui_add_layout_element`：添加/配置 LayoutElement（minWidth/preferredWidth/flexibleWidth 等完整布局约束）
  - `ui_add_canvas_group`：添加/配置 CanvasGroup（alpha/interactable/blocksRaycasts/ignoreParentGroups）
  - `ui_add_mask`：添加 Mask（模板缓冲）或 RectMask2D（矩形裁剪）
  - `ui_add_outline`：添加 Shadow 或 Outline 视觉效果（颜色、距离、graphicAlpha）
  - `ui_configure_selectable`：配置 Selectable 属性（Transition 模式、ColorBlock 四态颜色、Navigation 模式）

- **UIToolkitSkills 新增 10 skills + 4 模板**（15 → 25）：基于 UI Toolkit 源码示例实现 UXML/USS 程序化操作：
  - `uitk_add_element`：向 UXML 添加元素（Label/Button/Toggle/Slider/TextField 等），支持 name/text/classes/style/binding-path
  - `uitk_remove_element`：从 UXML 按 name 删除元素
  - `uitk_modify_element`：修改 UXML 元素属性（text/classes/style/name/binding-path/自定义属性）
  - `uitk_clone_element`：复制 UXML 元素（含子元素）
  - `uitk_add_uss_rule`：向 USS 文件添加或更新样式规则（自动检测已有选择器并替换）
  - `uitk_remove_uss_rule`：从 USS 删除指定选择器的规则
  - `uitk_list_uss_variables`：提取 USS 中所有 CSS 自定义属性定义和 `var()` 引用
  - `uitk_create_editor_window`：生成 EditorWindow C# 脚本模板（CreateGUI + UXML/USS 绑定 + MenuItem）
  - `uitk_create_runtime_ui`：生成运行时 MonoBehaviour 脚本（UIDocument 查询 + 事件注册/注销模式）
  - `uitk_inspect_document`：检查场景中 UIDocument 的 VisualElement 实时层级树（类型/名称/类列表/子节点）
  - 新增 4 个 `uitk_create_from_template` 模板：`tab-view`（标签页切换）、`toolbar`（顶部工具栏）、`card`（卡片组件）、`notification`（通知/Toast）

- **`ui_create_batch` 扩展**：批量创建支持新增的 `dropdown`、`scrollview`、`rawimage`、`scrollbar` 类型。

### Changed
- **asmdef 引用扩展**：`UnitySkills.Editor.asmdef` 新增 `Unity.ProBuilder` + `Unity.ProBuilder.Editor` 引用及 `PROBUILDER` versionDefines（`[5.0,7.0)`），与 Cinemachine 条件编译模式一致。
- **REST Skills 总数**：448 → 490（+10 ProBuilder + 6 ProBuilder新增 + 6 ProBuilder高级 + 10 UGUI + 10 UIToolkit）。
- **Skills 文件数**：38 → 39 个 `*Skills.cs` 文件。

## [1.6.2] - 2026-03-13

### Added
- **13 个 advisory 设计模块**：在 `unity-skills/skills/` 下新增架构、脚本职责、异步策略、ADR、Inspector 设计、性能审视、可测试性等建议型模块，用于辅助 AI 在真正写脚本前先做设计判断。
- **Workflow 会话恢复上下文补充**：工作流状态额外暴露 `currentTaskDescription` 等信息，便于 Python 客户端在超时或短暂断连后恢复上下文。
- **脚本编写后的编译反馈提示**：脚本相关 Skill/文档补充“保存后等待 Unity 自动编译，再主动检查错误日志并继续迭代修复”的引导。

### Changed
- **Unity 维护基线**：后续新增功能、回归验证与文档基线统一收敛到 `Unity 2022.3+`，当前重点适配目标为 `2022.3+ / Unity 6`。
- **Skill 模板目录迁移**：根目录 `unity-skills/` 已移入 UPM 包内 `SkillsForUnity/unity-skills~/`（波浪线隐藏目录），通过 `?path=SkillsForUnity` 安装时自动随包分发，无需完整克隆仓库。
- **默认请求超时统一**：Unity 服务端、Python 客户端和用户文档统一以 **15 分钟** 作为默认超时。
- **脚本生成建议增强**：创建脚本相关提示中，明确要求 AI 主动考虑耦合性、性能、可维护性与 Inspector 体验，而不是只生成可运行代码。
- **文档与安装说明同步**：更新 `README.md`、`README_EN.md`、`docs/SETUP_GUIDE.md`、`unity-skills/SKILL.md`、`.github` 文档等，补充 `447` 个 REST Skills、`13` 个 advisory 模块、完整 `unity-skills/` 模板目录与编译期短暂不可达说明。

### Fixed
- **`DebugSkills.cs` 编译错误**：修复 `debug_get_logs` 读取日志时 `LogEntryInfo` 对象初始化器使用了不合法的 `file, line` 简写，改为显式成员赋值，解决 `CS0747 Invalid initializer member declarator` 编译失败。
- **Workflow 历史可靠性**：为历史数据增加 `schemaVersion` 与迁移处理；补全 `.tmp` 崩溃恢复；恢复历史、撤销、重做时重新校验资产路径，避免信任旧磁盘记录导致的不一致或越界访问。
- **Workflow 快照去重性能**：`SnapshotObject()` 的去重由线性扫描改为 `HashSet<string>` 索引，避免批量操作时退化为 `O(n^2)`。
- **Workflow 追踪技能维护方式**：去掉 `SkillRouter` 中硬编码的工作流追踪列表，改为基于 `[UnitySkill(TracksWorkflow = true)]` 自动发现，降低后续漏配风险。
- **多场景对象查找**：`GameObjectFinder` 不再只搜索活跃场景，改为遍历所有已加载场景，修复多场景编辑下查找失败的问题。
- **REST 服务稳态与恢复**：`SkillsHttpServer` 增强监听线程准入限流、请求对象池、watchdog/keep-alive 恢复链路，并在脚本编译、Define 变更、资源重导入、包操作等导致短暂不可达时返回明确“稍后重试”提示。
- **重复限流逻辑**：移除主线程侧重复限流，统一由监听阶段执行请求准入，避免双重限流带来的行为不一致。
- **Python 客户端稳定性**：统一默认超时为 `900` 秒，复用 `requests.Session`，增强注册表损坏诊断、CLI 数值解析、可重试传输错误识别，以及 `WorkflowContext` 在超时/断连后的状态恢复。
- **文件 I/O 一致性**：统一更多文件读写为 UTF-8，补齐 `SafePath` 校验顺序，修复部分 Skill 先访问文件再校验路径的问题。
- **批处理与依赖分析性能**：清理批处理实现分裂，更多路径统一走 `BatchExecutor`；`CleanerSkills` 先建立依赖缓存再分析，移除重复 `GetDependencies()` 带来的性能瓶颈。
- **文档与注释编码问题**：修复一批中文文本与注释的编码异常，避免 AI 读取和用户查看时出现乱码。
- **Perception 模块 Skill 计数**：修正文档中 Scene/Asset/Audio/Texture/Model/Perception 六个模块的 Skill 数量偏差，补齐 `scene/SKILL.md` 遗漏的 `scene_find_objects`、`perception/SKILL.md` 遗漏的 `scene_tag_layer_stats` 和 `scene_performance_hints`，以及 `skills/SKILL.md` 缺失的 `uitoolkit` 行。
- **AnimatorSkills 值类型拷贝 Bug**：`AnimatorControllerParameter` 是值类型，`FirstOrDefault` 返回副本导致修改默认值不生效，改用 `Array.FindIndex` 直接修改原数组元素。
- **PrefabSkills 变体创建**：`prefab_create_variant` 使用 `SaveAsPrefabAsset` 创建的是普通 Prefab 而非 Variant，改用 `SaveAsPrefabAssetAndConnect` 正确创建变体。
- **MaterialSkills 内存泄漏**：`material_create` 未指定 `savePath` 时 `new Material()` 无人引用且无法被 GC 回收，现返回 `instanceId` 和警告信息供调用方后续引用或销毁。
- **ConsoleSkills 线程安全**：`_logs` 列表在 `OnLogMessage` 回调（可能来自后台线程）与 Skill 方法（主线程）之间无同步，添加 `lock` 保护所有读写操作。
- **PhysicsSkills 方向向量未归一化**：`physics_raycast`/`physics_raycast_all`/`physics_spherecast`/`physics_boxcast` 的 `direction` 参数未归一化导致 `maxDistance` 语义不正确，添加归一化和零向量检查。
- **BatchExecutor error 误计为成功**：`processor` 返回含 `error` 字段的对象不会触发 catch 而被计入 `successCount`，添加反射检测 error 字段逻辑，正确计入 `failCount`。
- **TextureSkills/ModelSkills 注释编码乱码**：修复 GBK 编码被误读为 UTF-8 导致的注释乱码（`TextureSkills.cs` L66、`ModelSkills.cs` L81）。
- **Python `call_skill_with_retry` 重试语义**：`max_retries=3` + `range(max_retries)` 实际只有 3 次尝试，与参数名"最多重试 3 次"语义不一致，改为 `range(1 + max_retries)` 确保总尝试次数为 `1 + max_retries`。
- **SKILL.md 文档补全**：补全 28 个模块约 166 个 Skill 的缺失文档条目，删除 `debug/SKILL.md` 中的幽灵条目 `debug_log`。
- **对象池无上限增长**：`SkillsHttpServer` 的 `ConcurrentBag<RequestJob>` 无上限归还，超过 `MaxPendingRequests` 时 Dispose 而非归还；超时 job 也无条件归还池中。
- **SkillRouter verbose 参数泄漏**：框架参数 `verbose` 读取后未从 `args` 移除，导致后续参数绑定可能出现类型不匹配错误。
- **SkillRouter manifest 缓存竞态**：`_cachedManifest` 读写无同步保护，并发调用可能导致重复构建或读到半初始化值，添加 double-check locking。
- **RegistryService 原子写入恢复**：`AtomicReadModifyWrite` 在崩溃后 `.tmp` 文件残留但主文件为空时无恢复机制，新增启动时 `.tmp` 备份恢复检查。
- **WorkflowManager UndoSession 去重逻辑**：`sessionTasks` 倒序收集快照导致去重保留中间状态而非原始状态，改为正序（`OrderBy`）收集以确保去重保留最旧快照。
- **FindObjectsOfType 过时 API**：全部 36 处 `Object.FindObjectsOfType<T>()` 替换为 `FindHelper.FindAll<T>()`，在 Unity 6+ 自动使用 `FindObjectsByType` 以消除性能警告。
- **NavMeshSkills TracksWorkflow 误标**：`navmesh_set_area_cost` 影响全局状态无法 SnapshotObject，移除 `TracksWorkflow` 并添加 `areaIndex`/`cost` 参数校验。
- **AnimatorSkills switch 缺 default**：`AnimatorControllerParameterType` switch 添加 `default: break;` 避免潜在的未处理枚举值。
- **代码去重 GetGameObjectPath**：`CleanerSkills` 和 `EditorSkills` 中重复的私有 `GetGameObjectPath` 方法改为调用 `GameObjectFinder.GetPath()`。
- **代码去重 ConvertValue**：`ScriptableObjectSkills` 删除私有 `ConvertValue`，改为调用 `ComponentSkills.ConvertValue`（已提升为 `internal`）。
- **ValidationSkills 优化**：删除未使用的 `rootObjects` 变量；`FindUnusedAssets` 由 O(n²) 嵌套依赖查询改为预构建依赖索引 O(n)。
- **ComponentSkills 缓存无上限**：`_typeCache`/`_memberCache` 超过 500 条时自动清空，防止长时间运行后内存增长。
- **ComponentSkills 兼容性**：`string.Contains(StringComparison)` 需要 .NET Standard 2.1+，改为 `IndexOf` 兼容旧运行时。
- **ComponentSkills 死代码**：删除未使用的 `GetTypeConversionHint` 方法。
- **LightSkills shadow switch 缺 default**：光源阴影类型 switch 添加 default 分支返回警告；批量操作中 `light.range` 添加光源类型检查。
- **ScriptSkills 参数校验**：`script_find_in_file` 添加 `pattern` 必填检查和 `Directory.Exists` 检查。
- **ShaderSkills 健壮性**：`shader_create` 添加 `shaderName` 必填检查；`File.Exists` 添加空字符串保护；提取 `FindShaderByNameOrPath` 消除重复查找逻辑。
- **EventSkills 异常保护**：`event_invoke` 的反射调用添加 try-catch 防止未处理异常。
- **SmartSkills 性能**：`GetTypeByName` 的类型字典从方法内部提升为类级 `static readonly` 字段；`fieldName` 添加空字符串检查。
- **CameraSkills 资源泄漏**：`camera_screenshot` 添加 try/finally 保证 RenderTexture/Texture2D 释放；保存/恢复原始 `targetTexture`；`camera_create` 的 AudioListener 改为可选参数。
- **PackageSkills 语义修正**：安装返回状态改为 `installing` 明确异步语义；`package_search` 描述明确为搜索已安装包。
- **ProjectSkills 结构化返回**：`project_get_packages` 返回解析后的 JSON 对象而非原始文本；`project_add_tag` 添加参数校验。
- **TestSkills 资源管理**：测试完成回调中清理过期条目（1小时）；Domain Reload 时清理 `_api` 和 `_runningTests`；`test_cancel` 返回说明限制的 note。
- **ProfilerSkills 返回值修正**：`GetStatFloat` 返回 `float?` nullable 代替 `-1f` 哨兵值；`profiler_get_stats` 添加 `success = true`。
- **OptimizationSkills 健壮性**：`optimize_textures` 添加 `limit` 参数；LOD 距离解析改用 `TryParse`；`FindDuplicateMaterials` 添加近似比较说明。
- **NavMeshSkills navmesh_clear**：返回中添加不可撤销警告。
- **ScriptableObjectSkills 类型查找**：`FindScriptableObjectType` 改用 `OrdinalIgnoreCase` 大小写不敏感匹配。
- **CleanerSkills 路径格式**：`cleaner_find_large_assets` 将绝对 OS 路径转换为 Unity 相对路径。
- **Python 线程安全**：`_auto_workflow_enabled` 和 `_current_workflow_active` 全局标志添加 `threading.Lock` 保护。

### Server Resilience (Domain Reload 韧性强化)
- **Domain Reload 重启意图丢失修复**：3 次重试全部失败后 `OnBeforeAssemblyReload` 将 `PREF_SERVER_SHOULD_RUN` 覆写为 `false` 导致服务器永久死亡。修复为：仅在 `_isRunning=true` 时写入 true、`Start()` 失败时不清除重启意图，保留跨 Reload 的恢复机会。
- **跨 Reload 连续失败追踪**：新增 `PREF_CONSECUTIVE_FAILURES` 持久化计数器，每轮重试（3 次 + 指数退避）全部失败时 +1，累计达到 5 次后放弃自动重启并输出明确日志提示用户手动启动，防止无限重试循环。成功启动或用户显式停止/退出编辑器时清零。
- **Watchdog Keep-Alive 线程监控**：Watchdog 在 listener 线程健康时额外检测 Keep-Alive 线程存活状态，死亡则自动重启新线程，避免 Unity 失焦后静默失去后台唤醒能力。
- **504 超时响应增强**：新增 `diagnostics` 对象（domainReloadPending / queuedRequests / listenerAlive / keepAliveAlive）、`manualAction` 操作指引、动态 `retryAfterSeconds`（Reload 期间 5s，否则 10s），帮助 AI Agent 自主判断重试策略。
- **503 编译中响应增强**：新增 `diagnostics` 对象（isCompiling / isUpdating / domainReloadPending）、`manualAction` 操作指引、动态 `retryAfterSeconds`（Reload 期间 8s，否则 5s）。
- **`/health` 端点结构化诊断**：新增 `threads`（listenerAlive / keepAliveAlive）、`compilation`（isCompiling / isUpdating / domainReloadPending）、`queueStats`（queued / totalReceived）三组诊断字段，所有旧字段保持向后兼容。
- **SkillRouter 集中注入 `serverAvailability`**：新增 `SerializeSuccessResponse()` 辅助方法，编译进行中时自动向所有 Skill 的成功响应注入 `serverAvailability` 提示（已有该字段的响应不重复注入），无需每个 Skill 单独处理。

### Enhanced
- **新增 `script_dependency_graph` Skill**：给定入口脚本，BFS 双向扩展 N 跳依赖闭包，返回结构化 JSON（脚本列表含 fields/unityCallbacks、边列表、Kahn 拓扑排序的 suggestedReadOrder），帮助 AI 仅加载必要脚本上下文而非全量源码。（REST Skills 447 → 448）
- **`scene_context` 增强**：新增 `includeCodeDeps` 参数，开启后一次调用即可获取场景结构 + 代码级依赖 JSON，解决此前需分别调用 `scene_context` 和 `scene_export_report` 的割裂问题。
- **`RxGetComponent` 正则补强**：扩展为 `(?:Get|Add)Component<T>` 以覆盖 `AddComponent<T>()` 这一明确的依赖声明，减少代码依赖图遗漏边。

## [1.6.1] - 2026-03-11

### Fixed
- **Unity 2021.3 / 2022.3 early patch compatibility**: `PanelSettings.referenceSpritePixelsPerUnit` does not exist in Unity 2021.3 ~ 2022.3 early patches (e.g. 2022.3.17). Changed to reflection-based access to avoid CS1061 compile errors across all Unity versions.
- **Server recovery hardening**: Reduced keep-alive wake interval default to 10s, reduced watchdog interval to 5s, added proactive listener health recovery, and exposed recovery state in `/health` for easier diagnosis.
- **Safer script-domain disruption hints**: Added `serverAvailability` feedback for script edits, test script creation, forced recompilation, define changes, script-related asset reimport/import/move/delete, and package install/remove flows.
- **Path validation coverage**: Added missing file-name/path validation for controller, mixer, and physics material creation; blocked `asset_import` directory misuse from turning into a 500; tightened cleaner preview/usage checks to stay inside `Assets/` or `Packages/`.
- **Package startup stability**: Disabled automatic package auto-install on editor startup by default to avoid unexpected package-triggered recompilation and transient server drops.
- **Workflow/history safety**: Re-validated restored history asset paths and cleaned up script/timeline/test/package helper edge cases discovered during the stability audit.

### Changed
- **Default request timeout**: Changed the configurable server request timeout default from 60 minutes to 15 minutes.
- **Python helper version**: Aligned `unity_skills.py` client version metadata to `1.6.1`.

## [1.6.0] - 2026-03-06

### Added
- **UI Toolkit Module**: New `UIToolkitSkills.cs` with 15 `uitk_*` skills covering UXML/USS file operations, UIDocument scene management, PanelSettings full property create/get/set (27+ properties including Unity 6 World Space/collider support), UXML structure inspection, 6 built-in templates (menu/hud/dialog/settings/inventory/list), and batch file creation.

### Changed
- **Skills count**: Total skills increased from 431 to 446.

## [1.5.5] - 2026-03-05

### Changed
- **API Standardized**: Unified GameObject parameters to `name`, `instanceId`, and `path` across all core modules including `Prefab`, `Editor`, `Event`, `Camera`, `Timeline`, `UI`, `Component`, and `Cinemachine`. Standardized inconsistent names like `gameObjectName`, `objectName`, `directorObjectName`, and `parentName` to prevent AI hallucinations and parameter mismatch errors.
- **Enhanced Routing**: Added support for `instanceId` and `path` selection to multiple previously restricted skills (e.g., `timeline_play`, `component_copy`, `prefab_unpack`), enabling precise targeting in complex scenes.
- **Component Copy Upgrade**: `component_copy` now supports comprehensive routing via `sourceName/sourceInstanceId/sourcePath` and `targetName/targetInstanceId/targetPath`.
- **Doc Alignment**: Updated all `SKILL.md` manifest files and `SETUP_GUIDE.md` to reflect unified parameter naming conventions.

### Fixed
- **CS1737 Compiler Error**: Resolved "Optional parameters must appear after all required parameters" by ensuring all trailing parameters in modified skill signatures have appropriate default values (`null` or `0`). This makes the API more robust and AI-friendly.

## [1.5.4] - 2026-03-03

### Changed

- 版本号升级至 v1.5.4
- 合并来自silwings1986的PR-add Cursor install in AI Config

## [1.5.3] - 2026-03-01

### Security

- **`script_read` 路径遍历漏洞** — 新增 `Validate.SafePath()` 校验，阻止通过 `scriptPath` 参数读取 Assets/Packages 目录外的任意系统文件（如 `C:\Windows\System32\drivers\etc\hosts`）。（`ScriptSkills.cs`）
- **`shader_read` 路径遍历漏洞** — 同上，新增 `Validate.SafePath()` 校验。（`ShaderSkills.cs`）
- **`script_find_in_file` folder 路径遍历漏洞** — `folder` 参数新增 `Validate.SafePath()` 校验，阻止扫描 Assets 目录以外的文件系统路径。（`ScriptSkills.cs`）
- **`scene_screenshot` filename 路径穿越** — `filename` 参数改用 `Path.GetFileName()` 剥离所有路径前缀，确保截图始终保存至 `Assets/Screenshots/` 目录内，传入 `../../test.png` 等路径均安全截断为文件名。（`SceneSkills.cs`）

### Fixed

- **`debug_get_errors` / `debug_get_logs` 始终返回空列表** — 修复 `LogEntry.mode` bitmask 值与 Unity 内部枚举（UnityCsReference）不一致导致所有日志被过滤的根本问题。原 `errorMask = 1|2|16|32|64|128 = 243` 不含 `ScriptingError = 256`（bit 8），导致 `Debug.LogError()` 产生的日志 `256 & 243 = 0` 被全部跳过；`logMask = 4` 不含 `ScriptingLog = 1024`，`Debug.Log()` 同理。修正后：`ErrorModeMask = 1|2|16|64|256|2048|131072`，`LogModeMask = 4|1024`，`WarningModeMask = 128|512|4096`，完整覆盖所有 Unity 日志类型。感谢 **@RubingHan** 发现并报告此问题。（`DebugSkills.cs`）
- **`debug_*` 反射性能与稳定性** — 反射成员改为静态字段缓存（首次调用后复用），新增 `BindingFlags.NonPublic` 确保跨 Unity 版本兼容，提取 `ReadLogEntries()` 共享方法消除代码重复，用 `try/finally` 包裹 `EndGettingEntries()` 修复原资源泄漏风险，反射失败时清空缓存字段允许下次重试。（`DebugSkills.cs`）
- **`PhysicMaterial` Unity 6 向后兼容** — `physics_create_material` / `physics_set_material` 用 `#if UNITY_6000_0_OR_NEWER` 区分 `PhysicsMaterial`（Unity 6+）和 `PhysicMaterial`（Unity 2021.3–2022），确保双版本编译通过。（`PhysicsSkills.cs`）
- **`Assembly` 命名空间歧义编译错误** — 修复同时 `using UnityEditor.Compilation` 和 `using System.Reflection` 导致的 `CS0104` 歧义错误，改为 `System.Reflection.Assembly.GetAssembly()` 完整限定调用。（`DebugSkills.cs`）
- **`shader_delete` 无法通过 Workflow 撤销** — 删除前新增 `WorkflowManager.SnapshotObject()` 调用，使 `workflow_undo_task` 能正确追踪并恢复被删除的 Shader 文件，与 `script_delete` 行为对齐。（`ShaderSkills.cs`）
- **`WorkflowManager.LoadHistory` 崩溃时数据丢失** — 主文件不存在但 `.tmp` 文件存在时（进程崩溃典型场景），自动将 `.tmp` 提升为主文件再读取，防止历史数据因原子写入未完成而丢失。（`WorkflowManager.cs`）
- **`DebugSkills.ReadLogEntries` 空消息 NullReferenceException** — `LogEntry.message` / `file` 字段反射取值改为 `?? ""`，避免 Console 中存在空消息条目时抛出 NRE。`DebugGetStackTrace` 同步修复。（`DebugSkills.cs`）
- **`console_export` 必须先 `console_start_capture`** — 当 capture 缓冲区为空且未在捕获模式时，改为直接从 Unity Console 历史（`LogEntries` 反射）读取并导出，不再返回空文件。（`ConsoleSkills.cs`）
- **`console_get_stats` 始终返回全零** — 同上，非 capture 模式下改为从 Unity Console 实时统计各类型日志数量，结果附带 `source` 字段区分来源（`"capture"` / `"console"`）。（`ConsoleSkills.cs`）

### Improved（Skill 描述优化 — AI 自动触发质量提升）

- **日志读取 Skill 交叉引用** — `debug_get_errors` 和 `debug_get_logs` 描述中注明与 `console_get_logs` 的关系，避免 AI 在全自动模式下选错工具
- **`scene_find_objects` vs `gameobject_find`** — 描述中注明简单查询 vs 高级查询（regex/layer/path）的区别
- **`hierarchy_describe` vs `scene_get_hierarchy`** — 描述中注明文本树 vs JSON 结构的区别
- **`prefab_apply` / `prefab_apply_overrides`** — 互相注明两者等价，消除 AI 的选择困惑
- **`prefab_unpack`** — 明确说明 `completely` 参数含义（仅解包最外层 vs 完全递归解包）
- **`editor_undo` / `editor_redo`** — 注明单步限制，引导多步操作使用 `history_undo(steps=N)` / `history_redo(steps=N)`
- **`editor_play` / `editor_stop`** — 新增 Play 模式数据丢失警告，防止 AI 在 Play 模式下修改场景后直接 Stop 导致数据丢失
- **`workflow_task_end` / `workflow_snapshot_object` / `workflow_snapshot_created`** — 明确前置条件（需先调用 `workflow_task_start`），防止 AI 跳过必要初始化步骤
- **`smart_scene_layout` / `smart_align_to_ground` / `smart_distribute` / `smart_replace_objects`** — 注明需要先在 Hierarchy 中选中对象，防止 AI 直接调用返回"无选中对象"错误
- **`test_run`** — 明确异步行为（立即返回 jobId），引导 AI 随后调用 `test_get_result(jobId)` 轮询结果
- **`test_get_result`** — 注明需要 `test_run` 返回的 `jobId`，防止 AI 无参数调用
- **`scene_context`** — 补充适用场景说明（编码或复杂场景作业前的初始上下文收集）
- **`scene_screenshot`** — 描述从"scene view"更正为"game view"，与实际行为一致

### Notes

- `console_get_logs` 返回空列表属于**设计行为**，不是 bug：该 skill 基于 `Application.logMessageReceived` 事件回调，只捕获订阅后产生的新日志。**使用前必须先调用 `console_start_capture`**，之后触发的日志才会被记录。如需读取 Console 中已有的历史日志，请使用 `debug_get_errors`、`debug_get_logs` 或 `console_get_stats`（均可直接读取 Unity Editor LogEntries，无需预先启动）。

## [1.5.2] - 2026-02-25

### Fixed
- **JetBrains.Annotations 反射崩溃** — 修复在含有 JetBrains Rider 注解（`[NotNull]`/`[CanBeNull]` 等）的项目中，插件扫描技能方法时 CLR 尝试加载 `JetBrains.Annotations.dll`（Version=4242.42.42.42）失败导致的 `FileNotFoundException`。现在遇到程序集加载异常时会跳过该方法继续扫描，不影响正常功能。（`SkillRouter.cs`、`UnitySkillsWindow.cs`）
- **反射 GetCustomAttribute 崩溃风险** — 修复与 JetBrains 崩溃同类的三处反射调用：`AllowMultiple()`（`ComponentSkills.cs:551`）、`GetRequiredByComponents()` 内的 LINQ 查询（`ComponentSkills.cs:556`）、`GetCustomAttribute<ObsoleteAttribute>()`（`CinemachineSkills.cs:166`）。CLR 解析特性时若触发程序集加载失败，现在均以 try-catch 安全降级，不影响正常功能。
- **路径遍历安全漏洞** — 两处文件操作路径参数缺少校验：`scriptableobject_import_json` 的 `jsonFilePath` 参数新增 `Validate.SafePath()` 校验，阻止 `../../etc/passwd` 等路径逃逸（`ScriptableObjectSkills.cs:209`）；`script_create` 的 `scriptName` 参数新增路径分隔符检查（`/`、`\`、`..`），防止经由 `Path.Combine` 逃逸出 Assets 目录（`ScriptSkills.cs:24`）。

### Security
- **`scriptableobject_import_json` jsonFilePath 路径遍历** — `jsonFilePath` 参数现在通过 `Validate.SafePath()` 限制在 Assets/Packages 目录内（`ScriptableObjectSkills.cs`）
- **`script_create` scriptName 目录逃逸** — `scriptName` 含路径分隔符时立即返回错误，不再经由 `Path.Combine` 拼接到文件系统（`ScriptSkills.cs`）

## [1.5.1] - 2026-02-15

### ⭐ Highlight

- **全模块 10+ Skill 覆盖** — 13 个模块从不足 10 个 Skill 扩展到 10+，新增 57 个 Skill，总计约 430 个。所有模块（SampleSkills 除外）均达到 10+ Skill 覆盖。

### Added

- **服务器启动自检 (Self-Test)** — 启动后自动请求 `localhost` 和 `127.0.0.1` 的 `/health` 端点，验证可达性并在 Console 输出结果，帮助用户快速定位连接问题
- **端口占用扫描** — 自检时扫描 8090-8100 范围内其他被占用的端口，以警告形式提示用户

#### 新增 Skill（57 个）

- **ProfilerSkills** (+9): `profiler_get_memory`, `profiler_get_runtime_memory`, `profiler_get_texture_memory`, `profiler_get_mesh_memory`, `profiler_get_material_memory`, `profiler_get_audio_memory`, `profiler_get_object_count`, `profiler_get_rendering_stats`, `profiler_get_asset_bundle_stats`
- **OptimizationSkills** (+8): `optimize_analyze_scene`, `optimize_find_large_assets`, `optimize_set_static_flags`, `optimize_get_static_flags`, `optimize_audio_compression`, `optimize_find_duplicate_materials`, `optimize_analyze_overdraw`, `optimize_set_lod_group`
- **AudioSkills** (+7): `audio_find_clips`, `audio_get_clip_info`, `audio_add_source`, `audio_get_source_info`, `audio_set_source_properties`, `audio_find_sources_in_scene`, `audio_create_mixer`
- **ModelSkills** (+7): `model_find_assets`, `model_get_mesh_info`, `model_get_materials_info`, `model_get_animations_info`, `model_set_animation_clips`, `model_get_rig_info`, `model_set_rig`
- **TextureSkills** (+7): `texture_find_assets`, `texture_get_info`, `texture_set_type`, `texture_set_platform_settings`, `texture_get_platform_settings`, `texture_set_sprite_settings`, `texture_find_by_size`
- **LightSkills** (+3): `light_add_probe_group`, `light_add_reflection_probe`, `light_get_lightmap_settings`
- **PackageSkills** (+3): `package_search`, `package_get_dependencies`, `package_get_versions`
- **ValidationSkills** (+3): `validate_missing_references`, `validate_mesh_collider_convex`, `validate_shader_errors`
- **ShaderSkills** (+5): `shader_check_errors`, `shader_get_keywords`, `shader_get_variant_count`, `shader_create_urp`, `shader_set_global_keyword`
- **AnimatorSkills** (+2): `animator_add_state`, `animator_add_transition`
- **ComponentSkills** (+2): `component_copy`, `component_set_enabled`
- **PerceptionSkills** (+2): `scene_tag_layer_stats`, `scene_performance_hints`
- **PrefabSkills** (+2): `prefab_create_variant`, `prefab_find_instances`
- **SceneSkills** (+1): `scene_find_objects`

### Improved
- **`profiler_get_runtime_memory`** — 从单对象查询改为按内存占用排序的 Top N 列表，对 AI 更实用
- **`scene_tag_layer_stats`** — 新增未标记对象计数和空定义层检测
- **`scene_performance_hints`** — 增强为结构化输出（priority/category/issue/suggestion/fixSkill），新增 LOD、重复材质、粒子系统检查

### Fixed
- **IPv4 可达性修复** — `HttpListener` 同时绑定 `localhost` 和 `127.0.0.1`，修复部分 Windows 系统上 `localhost` 仅解析到 IPv6 `::1` 导致 `127.0.0.1` 无法连接的问题
- **截图文件缺少扩展名** — `SceneScreenshot` 当 `filename` 参数不含扩展名时自动补 `.png` 后缀，修复生成的截图文件无法在 Unity 中预览的问题 (`SceneSkills.cs:111`)
- **本地化补全** — 为 `Localization.cs` 的 `_chinese` 字典补充约 140 条缺失的中文翻译，英文/中文 471 个 key 完全匹配
- **SkillRouter 更新** — `_workflowTrackedSkills` 新增 17 个写操作 Skill 的追踪
- **超长任务断连修复** — 修复超过 3 分钟的任务因三层超时叠加（Python 30s / C# 60s / Skill 执行 3min+）导致必然断连的问题：
  - 请求超时改为用户可配置（默认 60 分钟），Unity 设置面板新增"请求超时"输入框
  - `/health` 端点暴露 `requestTimeoutMinutes`，Python 客户端初始化时自动同步超时配置
  - 生成的 AI 代理代码同步使用服务器超时配置，替代硬编码 30 秒
- **Domain Reload 断连修复** — 修复 Unity 6 上脚本编译后服务器恢复失败的问题：
  - `OnBeforeAssemblyReload` 主动关闭 HttpListener 并等待线程退出，确保端口立即释放
  - 持久化运行端口（`PREF_LAST_PORT`），Reload 后优先恢复到同一端口，避免 Auto 模式端口漂移
  - `CheckAndRestoreServer` 增加秒级延迟重试（1s/2s/4s），替代无效的 `delayCall`（~16ms）
  - preferred port 被占用时自动降级到端口扫描，而非直接失败
  - Python 客户端重试增强：3 次重试 + 渐进式退避（2s/4s/6s），总窗口 ~12 秒
  - 注册表过期阈值从 60 秒提升到 120 秒，避免大项目 Reload 期间实例被误清理
- **Self-Test /health 返回 500 修复** — `WaitAndRespond()` 在 ThreadPool 线程上访问 `RequestTimeoutMs` 时触发 `EditorPrefs.GetInt()`（主线程限定 API），抛出 `UnityException` 被 catch 捕获返回 500。改为 `Start()` 时缓存超时值到静态字段，避免非主线程调用 Unity API
- **清理 AudioSkills.cs.bak** — 移除误提交的备份文件，消除 Unity immutable package 中缺少 .meta 文件的警告
- **`script_create` 参数名兼容** — 同时支持 `scriptName` 和 `name` 参数，当两者都为空时返回明确错误而非生成 `.cs` 空文件名。`script_create_batch` 同步支持
- **`light_add_probe_group` 增强** — 新增 `gridX/gridY/gridZ`（每轴探针数）和 `spacingX/spacingY/spacingZ`（间距）参数，支持一步创建网格布局的光照探针组；已有组件时支持重新设置探针位置

#### Unity 6 兼容性修复（6 项）
- **`console_set_collapse` / `console_set_clear_on_play` 修复** — Unity 6 移除了 `ConsoleWindow.s_ConsoleFlags` 静态字段，改为多级回退策略：`SetConsoleFlag` 方法 → `s_ConsoleFlags` 字段 → `LogEntries` API → `EditorPrefs` 兜底（`ConsoleSkills.cs`）
- **`cinemachine_set_active` IComparable 修复** — CM3 的 `Priority` 属性不支持 LINQ `Max()` 泛型比较，改用 `foreach` 手动迭代并显式 `(int)` 转换（`CinemachineSkills.cs:538`）
- **`audio_create_mixer` 创建失败修复** — Unity 6 中 `ScriptableObject.CreateInstance(AudioMixerController)` 触发 `ExtensionOfNativeClass` 异常导致返回失败，重构为优先使用 `CreateMixerControllerAtPath` 内部工厂方法 + `ScriptableObject.CreateInstance` 回退。注："Mixer is not initialized" 日志为 Unity 6 内部已知问题，Unity 自身菜单创建 AudioMixer 也会产生，不影响功能（`AudioSkills.cs:280`）
- **`event_add_listener` 目标组件查找修复** — `GetComponent("GameObject")` 返回 null（GameObject 不是 Component），新增特殊处理：当 `targetComponentName` 为 `"GameObject"` 时直接使用 GO 作为目标 Object；同时增加 `set_XXX` 属性 setter 方法查找支持（`EventSkills.cs:90`）
- **`smart_reference_bind` 字段查找修复** — 增加 Unity 序列化命名约定回退查找（`m_XXX`、`_xxx`）和 `PropertyInfo` 回退，修复 Unity 6 中部分组件字段名不匹配的问题（`SmartSkills.cs:159`）
- **Splines 版本适配** — 新增 `SplinesVersionUnity6 = "2.8.3"` 常量和 `GetRecommendedSplinesVersion()` 方法，Unity 6 自动使用 2.8.3、Unity 2022 使用 2.8.0；CM3 安装依赖同步更新（`PackageManagerHelper.cs`）
- **`component_set_enabled` Renderer/Collider 支持** — 原代码仅检查 `Behaviour` 类型，导致 `MeshRenderer`（继承 `Renderer`）和 `Collider` 等组件无法启用/禁用，新增 `Renderer` 和 `Collider` 类型分支（`ComponentSkills.cs:911`）
- **`optimize_find_duplicate_materials` _Color 属性异常修复** — `mat.color` 直接访问 `_Color` 属性，TextMeshPro 等 shader 无此属性时抛出异常，改为 `HasProperty` 检查并回退到 `_BaseColor`（`OptimizationSkills.cs:237`）

### Added
- **`package_install_splines` 技能** — 新增 Splines 包版本化安装技能，自动检测 Unity 版本选择正确的 Splines 版本（Unity 6: 2.8.3, Unity 2022: 2.8.0），支持升级已安装的旧版本（`PackageSkills.cs`）

## [1.5.0] - 2026-02-13

### ⭐ Highlight

- **`scene_export_report`** — 一键导出完整场景报告（Markdown），包含：精简层级树（内置组件仅列名称，用户脚本标 `*`）、用户脚本字段清单（含实际值和引用目标路径）、**深度 C# 代码级依赖分析**（10 种模式：`GetComponent<T>`/`FindObjectOfType<T>`/`SendMessage`/字段类型引用/单例访问/静态成员调用/`new T()`实例化/泛型类型参数/继承与接口实现/`typeof`·`is`·`as`类型检查）、合并依赖图与风险评级。覆盖项目中所有用户 C# 类（MonoBehaviour、ScriptableObject、Editor、普通类）。生成的文件可直接作为 AI 持久化上下文。调用示例：`call_skill('scene_export_report', savePath='Assets/Docs/SceneReport.md')`

### Improved
- **`scene_export_report` 依赖分析质量提升** (5 项修复):
  1. Dependency Graph 表格新增 `Source` 列，区分 `scene`（序列化引用）和 `code`（源码分析），AI 不再混淆场景对象与类名
  2. 代码扫描前剔除 `//` 单行注释和 `/* */` 块注释，消除注释中的虚假依赖
  3. `StaticAccess` 正则收紧为双侧 PascalCase（`[A-Z]\w+\.\s*[A-Z]\w*`），不再误报 `Debug.Log`、`Mathf.Clamp` 等
  4. `RxInheritance` 从 `Match` 改为 `Matches`，支持单文件多类（partial class、嵌套类）
  5. 新增方法级粒度：`From` 列显示 `ClassName.MethodName`，定位依赖发生的具体方法

### Fixed (全项目审计 — 36 项缺陷修复)

#### 🔴 严重 (14 项)
- **P-1** `CinemachineSkills.cs` — `componentType` 为 null 时 `.Equals()` 空引用崩溃，添加 null 检查
- **P-2** `SmartSkills.cs` — 非 Component 对象强转 `(comp as Component).gameObject` 崩溃，改为安全转换并跳过
- **B-1** `ScriptSkills.cs:147` — 用户输入正则无超时限制导致 ReDoS 风险，添加 `TimeSpan.FromSeconds(1)` 超时
- **B-2** `GameObjectSkills.cs:265` — 同上 ReDoS 风险，`new Regex(name)` 添加超时参数
- **B-3** `PrefabSkills.cs:40-41,80` — `InstantiatePrefab` 返回 null 未检查导致后续空引用，添加 null 守卫
- **B-4** `SceneSkills.cs:99` — `GetComponents<Component>()` 返回含 null 元素（缺失脚本），`.Select(c => c.GetType())` 崩溃，添加 `.Where(c => c != null)` 过滤
- **B-9** `LightSkills.cs:27-30` — 无效 lightType 时返回错误但已创建的 GameObject 泄漏，添加 `DestroyImmediate(go)` 清理
- **B-10** `ComponentSkills.cs:574` — `ConvertValue` 对值类型返回 null 导致拆箱异常，改为 `Activator.CreateInstance(targetType)` 返回默认值
- **B-11** `TerrainSkills.cs:238` — `radiusPixels=0` 时除零异常，添加 `Mathf.Max(1, ...)` 下限
- **I-1** `SkillsHttpServer.cs` — `Stop()` 未 Join 后台线程导致线程泄漏，添加 `Thread.Join(2000)` 和引用清理
- **I-5** `SkillsHttpServer.cs` — skill name 未校验可注入 `/` `..` 等路径字符，添加输入验证
- **I-6** `SkillRouter.cs` — `BeginTask` 注册的 Undo hooks 在异常时未通过 `EndTask` 清理，在 catch 块中添加 `EndTask()` 调用
- **P-4** `unity_skills.py:118-127` — 端口扫描全部失败时静默回退到 8090，改为抛出 `ConnectionError` 明确报错
- **P-7** `unity_skills.py:421-425` — `WorkflowContext.__enter__` 中 `call_skill` 失败后 `_current_workflow_active` 仍为 True，重排赋值顺序并添加异常处理

#### 🟡 中等 (15 项)
- **P-3** `SmartSkills.cs:213-222` — Transform 分支是 Component 分支的子集（死代码），删除冗余分支
- **P-5** `Localization.cs:40` — `Get()` 直接读 `_current` 字段绕过 `Current` 属性的懒初始化，改为使用 `Current` 属性
- **B-5** `SceneSkills.cs:110` — `SceneScreenshot` 忽略 width/height 参数，改用 `superSize` 计算并在返回值中包含尺寸
- **B-6** `AnimatorSkills.cs:67-83` — `controller.parameters` 返回数组副本，修改后未写回，添加 `controller.parameters = parameters` 回写
- **B-7** `ComponentSkills.cs:738` — `easein` 和 `easeout` 使用相同的 `EaseInOut` 曲线，改为各自独立的加速/减速曲线
- **B-8** `MaterialSkills.cs:763` — Float 类型属性调用 `GetPropertyRangeLimits()` 返回无意义值，分离 Float 和 Range 两个 case
- **B-12** `UISkills.cs:249` — `item.type` 为 null 时 `.ToLower()` 崩溃，添加 null 合并 `(item.type ?? "")`
- **B-13** `ScriptSkills.cs:70-72` — 未提供 namespace 时 `{NAMESPACE}` 占位符残留在生成的脚本中，添加默认值替换
- **I-3** `WorkflowManager.cs` — `SaveHistory()` 直接写目标文件，崩溃时数据丢失，改为先写 `.tmp` 再原子替换
- **I-7** `SkillsHttpServer.cs` — 速率限制使用 `double` 精度时间戳存在浮点漂移，改为 `long` Ticks 整数比较
- **I-8** `WorkflowManager.cs` — 批量操作无快照上限导致内存无限增长，添加 500 条上限和日志提示
- **I-9** `RegistryService.cs` — 清理过期条目仅检查时间戳，进程已死但时间未过期的条目残留，添加 `IsProcessAlive()` 检查
- **I-10** `GameObjectFinder.cs` — 编辑器非播放模式下 `Time.frameCount` 不递增导致缓存永不失效，改为请求级 bool 标志
- **P-8** `AudioSkills.cs:145-177` — `StartAssetEditing()` 期间调用 `SaveAndReimport()` 导致导入管线冲突，移除 batch 方法的 setup/teardown
- **P-11** `unity_skills.py:520` — CLI 数值解析 `isdigit()` 预检对 `"1.2.3"` `"--5"` 等边界值误判，改为直接 try/except 转换

#### 🟢 轻微 (7 项)
- **P-9** `ValidationSkills.cs:192-211` — 空文件夹删除未按深度排序，父文件夹先删导致子文件夹残留，改为按路径长度降序删除
- **P-10** `WorkflowSkills.cs:121-138` — `HistoryUndo/Redo` 未校验 steps 参数，负数导致无限循环，添加 `steps < 1` 守卫
- **P-12** `PhysicsSkills.cs:78-89` — `PhysicsSetGravity` Undo 记录使用 `RecordObject` 而非 `Undo.RecordObject`，变量命名优化避免混淆
- **B-14** `ComponentSkills.cs:167` — `SnapshotObject` 内部已有 `_currentTask == null` 守卫，确认无需额外修改
- **I-2** `SkillsHttpServer.cs` — `ManualResetEventSlim` 已通过 ownership transfer 模式正确管理，确认无泄漏
- **I-4** `RegistryService.cs` — tmp 文件删除已在文件锁保护范围内，确认无竞态条件
- **P-6** `unity_skills.py:457-462` — `get_skills()`/`health()` 使用 `requests.get` 而非 Session 对象，属设计选择非缺陷

### Added
- **依赖边扫描重构**: 提取 `CollectDependencyEdges()` 共享方法，供 `scene_export_report` 和 `scene_dependency_analyze` 复用，消除重复代码
- **场景快照 Skill**: 新增 `scene_context`，一次调用生成结构化 JSON 场景快照（层级、组件、脚本字段值、跨对象引用、UI 布局），支持 `rootPath` 子树导出、`maxObjects`/`maxDepth` 截断策略，让 AI 无需追问即可理解场景并编写代码（`PerceptionSkills.cs`）
- **依赖分析 Skill**: 新增 `scene_dependency_analyze`，分析场景对象间的引用依赖关系，生成反向依赖索引和风险评级（safe/low/medium/high），支持导出 Markdown 报告作为 AI 持久化上下文，防止 AI 操作误伤关键依赖对象（`PerceptionSkills.cs`）
- **BatchExecutor 泛型框架**: 新增 `BatchExecutor.Execute<T>()` 通用批处理框架，支持 JSON 反序列化、逐项执行、错误隔离、setup/teardown 钩子（`BatchExecutor.cs`）
- **SkillsLogger 统一日志**: 新增 `SkillsLogger` 类，支持 Off/Error/Warning/Info/Agent/Verbose 日志级别，替代散落的 `Debug.Log` 调用（`SkillsLogger.cs`）
- **参数校验扩展**: `Validate` 类新增 `InRange()`、`RequiredJsonArray()`、`SafePath()` 方法，形成完整的参数校验工具链（`GameObjectFinder.cs`）
- **单元测试框架**: 新增 `Tests/Editor/` 目录，包含 3 个测试套件共 67 个测试用例：
  - `BatchExecutorTests.cs` — 17 个测试覆盖批处理成功/失败/setup/teardown 生命周期
  - `RegistryServiceTests.cs` — 16 个测试覆盖哈希确定性和边界条件
  - `ValidateTests.cs` — 34 个测试覆盖 Required/InRange/SafePath 校验
- **场景空间查询 Skill**: 新增 `scene_spatial_query`，支持按坐标/对象名查找半径内的对象，可按组件类型过滤（`PerceptionSkills.cs`）
- **场景材质概览 Skill**: 新增 `scene_materials`，按 Shader 分组展示场景中所有材质的使用情况，可选输出 Shader 属性列表（`PerceptionSkills.cs`）

### Security
- **SHA256 哈希**: RegistryService 实例 ID 从 MD5 迁移到 SHA256（`RegistryService.cs`）
- **TOCTOU 文件锁**: 注册表文件读写添加文件锁防止竞态条件（`RegistryService.cs`）
- **POST Body 大小限制**: HTTP 服务器拒绝超过 10MB 的请求体，返回 413 状态码（`SkillsHttpServer.cs`）
- **ManualResetEventSlim 泄漏修复**: try/finally 模式确保信号量在 ThreadPool 入队失败时仍被释放，包括超大请求拒绝路径（`SkillsHttpServer.cs`）
- **路径遍历防护**: 19 个文件操作方法补齐 `Validate.SafePath()` 校验，涵盖 Script/Shader/Material/ScriptableObject/Prefab/Scene/Asset/Cleaner/Validation/Animator 共 11 个 Skill 文件

### Changed

#### 架构重构
- **BatchExecutor 接入**: 25 个 batch 方法迁移到 `BatchExecutor.Execute<T>()` 框架，消除约 1500 行重复的反序列化/错误收集/结果汇总代码，涉及 GameObjectSkills/ComponentSkills/MaterialSkills/LightSkills/PrefabSkills/UISkills/AudioSkills/ModelSkills/TextureSkills/AssetSkills/ScriptSkills 共 11 个文件
- **WorkflowManager Undo/Redo 提取**: 重构撤销/重做逻辑为独立方法，提升可维护性（`WorkflowManager.cs`）
- **Agent 表驱动注册**: SkillRouter 的 Agent 配置改为表驱动模式，新增 Agent 类型无需修改分发逻辑（`SkillRouter.cs`）
- **SkillRouter 消除双重序列化**: 替换 `JObject.FromObject(result)` 为反射检测错误字段，避免不必要的 JSON 中间转换（`SkillRouter.cs`）

#### 代码质量
- **GameObjectFinder 全面迁移**: 50+ 处原始 `GameObject.Find` 调用迁移到 `GameObjectFinder.FindOrError`，提供错误提示含相似名称建议，涉及 PrefabSkills/EventSkills/TimelineSkills/CameraSkills/EditorSkills/UISkills/WorkflowSkills/ComponentSkills/SampleSkills/CinemachineSkills 共 10 个文件
- **CinemachineSkills 全面升级**: 所有 Skill 方法支持 name/instanceId/path 三种查找方式，与其他 Skills 保持一致（`CinemachineSkills.cs`）
- **统一返回值格式**: 10 个方法补齐 `success = true/false` 字段（`SampleSkills.cs`、`OptimizationSkills.cs`、`ValidationSkills.cs`）
- **区域无关数值解析**: ComponentSkills 和 ScriptableObjectSkills 中 7 处 `float.Parse`/`double.Parse` 添加 `CultureInfo.InvariantCulture`，修复非英文区域的小数点解析问题
- **静默异常修复**: 多处空 catch 块添加日志记录，便于调试定位问题
- **文件重命名**: `NextGenSkills.cs` → `PerceptionSkills.cs`，文件名与类名保持一致
- **SampleSkills 标注**: 明确标记为便捷别名，4 处 `GameObject.Find` 迁移到 `GameObjectFinder.FindOrError`
- **PerceptionSkills 全面改进**: `script_analyze` 扩展支持 ScriptableObject 和用户自定义类，返回新增 `kind` 字段；`hierarchy_describe` 组件 emoji 提示从 5 种扩展到 13 种（新增 Animator/AudioSource/ParticleSystem/Collider/Rigidbody/SkinnedMeshRenderer/SpriteRenderer/UI）；`IsUnityCallback` HashSet 提升为 `static readonly` 并扩充回调列表（`PerceptionSkills.cs`）

#### 基础设施
- **PhysicsSetGravity Undo 支持**: 通过 `DynamicsManager.asset` 注册 Undo，重力修改可撤销（`PhysicsSkills.cs`）
- **双重检查锁**: 单例和懒初始化改用双重检查锁模式（`SkillsHttpServer.cs`）
- **超时常量化**: 散落的超时魔数提取为命名常量（`SkillsHttpServer.cs`）
- **版本集中化**: 版本号集中管理，避免多处硬编码不一致
- **Python 客户端异常安全**: `unity_skills.py` workflow 相关代码使用 try/finally 确保 `_current_workflow_active` 状态正确重置

### Performance
- **GameObjectFinder 帧级缓存**: 同一帧内重复查找同名 GameObject 直接命中缓存，避免冗余遍历（`GameObjectFinder.cs`）
- **反射成员缓存**: ComponentSkills 新增 `_memberCache` 字典和 `FindMember()` 辅助方法，属性/字段查找结果被缓存，批量操作性能显著提升（`ComponentSkills.cs`）
- **scene_summarize 单次遍历**: 消除 3 次额外 `FindObjectsOfType`（Light/Camera/Canvas），改为在组件遍历中内联统计，大场景性能提升显著（`PerceptionSkills.cs`）

### Docs
- README.md 技能数量修正
- agent.md 添加 Git 分支同步规则和 agent_config.json 手动安装说明

---

## [1.4.4] - 2026-02-11

### Added
- 统一错误响应格式：自动检测并转换 Skill 返回的错误对象
- 参数验证工具类：`Validate.Required()` 和 `Validate.SafePath()`
- 请求追踪 ID：每个请求分配唯一 X-Request-Id
- Agent 标识：支持 X-Agent-Id header 识别调用的 AI 工具
- 日志级别控制：支持 Off/Error/Warning/Info/Agent/Verbose
- SkillsLogger 类：统一日志管理
- 服务端自动工作流记录：修改类 Skill 自动记录历史

### Changed
- Python 客户端：使用 UTF-8 编码发送 JSON，内置重试逻辑
- Skill Manifest：添加缓存机制减少开销
- GameObjectFinder：使用场景根遍历优化性能

### Security
- 文件路径安全校验：防止路径遍历攻击，限制在 Assets/Packages 目录

---

## [1.4.3] - 2026-02-09

### 📝 文档规范化
- **Skill 文档全面优化**: 所有 36 个模块的 SKILL.md 文件现已符合统一规范
  - 添加完整的 YAML frontmatter（name + description）
  - description 格式统一为：`"{功能描述}. Use when {使用场景}. Triggers: {关键词}."`
  - 拆分合并的 `### skill_a / skill_b` 条目为独立条目
- **Skill 数量修正**: README.md 中的数字从 279 修正为实际的 277
- **清理测试文件**: 删除验证过程中产生的临时脚本文件

---

## [1.4.2] - 2026-02-09

### 🆕 Package Manager Skills
- **新增 `PackageManagerHelper.cs`**: 封装 Unity Package Manager API，支持包的安装、移除、刷新等操作。
- **新增 `PackageSkills.cs`**: AI 可调用的包管理技能：
  - `package_list` - 列出已安装包
  - `package_check` - 检查包是否已安装
  - `package_install` - 安装指定包
  - `package_remove` - 移除包
  - `package_refresh` - 刷新包列表缓存
  - `package_install_cinemachine` - 安装 Cinemachine（支持版本 2 或 3）
  - `package_get_cinemachine_status` - 获取 Cinemachine 安装状态

### 🎬 Cinemachine 自动安装
- **全自动安装**: 移除手动安装 UI，改为编辑器启动时自动安装
  - Unity 6+: 自动安装 CM 3.1.3 + Splines 2.8.0
  - Unity 2022 及以下: 自动安装 CM 2.10.5
- **重试机制**: Package Manager 繁忙时自动重试（最多 5 次，间隔 3 秒）

### 🔧 CM2/CM3 兼容性
- **条件编译**: 通过 `CINEMACHINE_2` / `CINEMACHINE_3` 宏区分版本
- **API 适配**: 修复 `CinemachineBrain.UpdateMethod` vs `m_UpdateMethod` 等 API 差异
- **双版本测试**: 在 Unity 2022 (CM2) 和 Unity 6 (CM3) 上验证所有 Cinemachine Skills

### 📝 Workflow 支持完善
- **SmartSkills**: `smart_scene_layout`, `smart_reference_bind` 添加 Workflow 支持
- **EventSkills**: `event_add_listener`, `event_remove_listener` 添加 Workflow 支持
- **ValidationSkills**: `validate_fix_missing_scripts` 添加 Workflow 支持
- 所有使用 Undo 的模块现已完整支持 Workflow 撤销/重做

---

## [1.4.1] - 2026-02-05

*> This PR upgrades the project to support Cinemachine 3.x (Unity.Cinemachine namespace), which is standard in Unity 6.*
*> Credit: [PieAIStudio](https://github.com/PieAIStudio)*

### 🚀 Cinemachine 3.x Upgrade
- **Namespace Migration**: Refactored `CinemachineSkills.cs` to use the new `Unity.Cinemachine` namespace and API (replacing `CinemachineCamera`, etc.).
- **Dependency Update**:
    - Updated `com.unity.cinemachine` to **3.1.3**.
    - Added `com.unity.splines` **2.8.0** as a hard dependency (required for CM 3.x).
    - Updated `UnitySkills.Editor.asmdef` to reference `Unity.Cinemachine` and `Unity.Splines`.
- **Advanced Features**:
    - Full support for **Manager Cameras**: `MixingCamera`, `ClearShot`, `StateDrivenCamera`.
    - Support for **Spline Dolly** (`cinemachine_set_spline`) and **Target Group** (`cinemachine_create_target_group`).
    - Fixed infinite recursion issues in JSON serialization for deep inspection.

---

## [1.4.0] - 2026-02-04

### 🌟 New Features / 新特性 (Major Update since v1.3.0)

- **Persistent Workflow History / 持久化工作流历史**:
    - Introduced "Time Machine" persistent operation history. / 引入了持久化的 AI 操作历史记录。
    - Support for tagging tasks (`workflow_task_start`), snapshots (`workflow_snapshot_object`), and full rollback (`workflow_revert_task`). / 支持任务标签、对象快照及可视化回滚。
    - History persists across Editor restarts and Domain Reloads. / 历史记录在编辑器重启和重载后仍然保留。
    - Added **History Tab** in UnitySkills Window. / 在插件窗口新增“历史”标签页。

- **High-Level Scene Perception / 高级场景感知**:
    - `scene_summarize`, `hierarchy_describe`, `script_analyze`: Deeply perceive scene structure and API. / 深度感知场景结构与 API。

- **Consolidated Skill Modules / 模块功能补完**:
    - **Cinemachine / Timeline / NavMesh / Physics / Event / Profiler**: Full documentation and exposure of these critical modules. / 补全并正式开放这些核心模块的功能与文档。

- **Operations & System**:
    - Customizable Skill Installation path. / 支持自定义安装路径。
    - Terrain editing and Asset redundancy detection (Cleaner). / 新增地形编辑与资源清理。

### 🐞 Bug Fixes / 问题修复
- **Unicode & Encoding**: Fully fixed Chinese character support in both Python client and Unity server. / 彻底修复中文字符支持及乱码问题。
- **Dependencies**: Added `com.unity.splines` (2.8.0) as a hard dependency to support advanced Cinemachine features. / 新增 Splines (2.8.0) 为硬依赖以支持 Cinemachine 高级功能。

---

## [1.3.0] - 2026-01-27

### 🌟 New Features / 新特性
- **Multi-Instance Support**: Auto-port discovery (8090-8100) and Global Registry.
- **Transactional Safety**: Atomic Undo/Redo for skill operations.
- **Batching**: Broad implementation of `*_batch` variants for improved performance.
- **Documentation**: Standardized SKILL.md format and token optimization.

### 📝 Documentation Improvements / 文档优化

- **SKILL.md Token Optimization / SKILL.md Token 优化**:
    - Restructured main SKILL.md for AI consumption with batch-first approach. / 重构主 SKILL.md，采用批量优先方式便于 AI 使用。
    - Unified table format across all skill modules. / 统一所有技能模块的表格格式。
    - Added complete parameter lists and enum values. / 添加完整的参数列表和枚举值。
    - Removed redundant content and duplicate entries. / 移除冗余内容和重复条目。
    - All sub-module SKILL.md files optimized with batch-first rule. / 所有子模块 SKILL.md 文件按批量优先规则优化。

---

## [1.2.0] - 2026-01-24

### 🌟 New Features / 新特性

- **Editor Context Skill (`editor_get_context`) / 编辑器上下文获取**:
    - Get currently selected GameObjects from Hierarchy with instanceId, path, components. / 获取 Hierarchy 选中物体。
    - Get currently selected assets from Project window with GUID, path, type. / 获取 Project 窗口选中资源。
    - Get active scene info, focused window, editor state in one call. / 一次调用获取完整编辑器状态。
    - **AI can now operate directly on selection without searching!** / AI 可直接操作选中对象无需搜索！

- **Texture Import Settings (3 skills) / 纹理导入设置**:
    - `texture_get_settings`: Get current texture import settings. / 获取纹理导入设置。
    - `texture_set_settings`: Set texture type, size, filter mode, compression, etc. / 设置纹理类型、尺寸、过滤模式等。
    - `texture_set_settings_batch`: Batch process multiple textures. / 批量处理多张纹理。

- **Audio Import Settings (3 skills) / 音频导入设置**:
    - `audio_get_settings`: Get current audio import settings. / 获取音频导入设置。
    - `audio_set_settings`: Set load type, compression format, quality, etc. / 设置加载类型、压缩格式、质量等。
    - `audio_set_settings_batch`: Batch process multiple audio files. / 批量处理多个音频。

- **Model Import Settings (3 skills) / 模型导入设置**:
    - `model_get_settings`: Get current model import settings. / 获取模型导入设置。
    - `model_set_settings`: Set mesh compression, animation type, materials, etc. / 设置网格压缩、动画类型、材质等。
    - `model_set_settings_batch`: Batch process multiple 3D models. / 批量处理多个模型。

### 📦 New Skill Modules / 新增模块

| Module | Skills | Files |
|--------|--------|-------|
| **Editor** | +1 | `EditorSkills.cs` |
| **Texture** | 3 | `TextureSkills.cs` (NEW) |
| **Audio** | 3 | `AudioSkills.cs` (NEW) |
| **Model** | 3 | `ModelSkills.cs` (NEW) |
| **GameObject** | +3 | `gameobject_duplicate_batch`, `gameobject_rename`, `gameobject_rename_batch` |
| **Light** | +2 | `light_set_enabled_batch`, `light_set_properties_batch` |

### 📝 Documentation Improvements / 文档优化

- All SKILL.md now include **Returns** structure for each skill / 所有技能文档现在包含返回结构说明
- Added ⚠️ batch operation warnings to prevent N-calls loops / 添加批量操作警告避免循环调用
- Added `instanceId` support documentation / 添加 instanceId 支持说明
- Fixed duplicate content in prefab SKILL.md / 修复 prefab 文档重复内容

---

## [1.1.0] - 2026-01-23


### 🚀 Major Update: Production Readiness / 生产级就绪
This release transforms UnitySkills from a basic toolset into a production-grade orchestration platform.
本次更新将 UnitySkills 从基础工具集升级为生产级编排平台。

### 🌟 New Features / 新特性
- **Multi-Instance Support (多实例支持)**:
    - Auto-discovery of available ports (8090-8100). / 自动发现可用端口。
    - Global Registry service for finding instances by ID. / 全局注册表服务。
    - `python unity_skills.py --list-instances` CLI support.
- **Transactional Safety (Atomic Undo) / 原子化撤销**:
    - All operations now run within isolated Undo Groups. / 所有操作在隔离的 Undo 组中运行。
    - **Auto-Revert**: If any part of a skill fails, the *entire* operation is rolled back. / 失败自动全量回滚。
- **Batch Operations (批处理)**:
    - Added `*_batch` variants for all major skills (GameObject, Component, Asset, UI). / 全技能支持批处理。
    - 100x performance improvement for large scene generation. / 大规模生成性能提升 100 倍。
- **One-Click Installer for Codex (Codex 一键安装)**:
    - Added direct support for OpenAI Codex in the Skill Installer. / 安装器新增 Codex 支持。
- **Token Optimization (Token 优化)**:
    - **Summary Mode**: Large result sets are automatically truncated (`verbose=false`) to save tokens. / 结果自动截断。
    - **Context Compression**: `SKILL.md` rewritten for 40% reduction in System Prompt size. / 上下文压缩。

### 🛠 Improvements / 改进
- **UI Update**: UnitySkills Window now displays Instance ID and dynamic Port. / 面板显示实例 ID 和端口。
- **Client Library**: `UnitySkills` python class refactored for object-oriented connection management. / Python 客户端重构。

---

## [1.0.0] - 2025-01-22

### 🚀 Initial Product Release
This version represents the first stable release of UnitySkills, consolidating all experimental features into a robust automation suite.

### ✨ Key Features
- **100+ Professional Skills**: Modular automation tools across 14+ categories.
- **Antigravity Native Support**: Direct integration with Antigravity via `/unity-skills` slash command workflows.
- **One-Click Installer**: Integrated C# installer for Claude, Antigravity, and Gemini CLI.
- **REST API Core**: Producer-consumer architecture for thread-safe Unity Editor control.

### 🤖 Supported IDEs & Agents
- **Antigravity**: Full slash command and workflow support.
- **Claude Code**: Direct skill invocation and intent recognition.
- **Gemini CLI**: experimental.skills compatibility.

### 📦 Skill Modules Overview
- **GameObject (7)**: Hierarchy and primitive manipulation.
- **Component (5)**: Property劫持 and dynamic configuration.
- **Scene (6)**: High-level management and HD screenshots.
- **Material (17)**: Advanced shaders and HDR control.
- **UI (10)**: Canvas and element automation.
- **Animator (8)**: Controller and state management.
- **Asset/Prefab (12)**: Management and instantiation.
- **System (35+)**: Console, Script, Shader, Editor, Validation, etc.
