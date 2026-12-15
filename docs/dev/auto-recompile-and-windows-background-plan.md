# 强制自动刷新/重编译/域重载与 Windows 后台保活加固计划

> 状态：待实施（`beta` 分支计划存档，供下一轮开发执行；正式合入 `main` 发布前移除本计划草稿）
> 基线提交：`83ee3db1677b2352d5ae3e180ce080d57b1e8bdf`（`v3.5.0` 候选）
> 适用范围：Unity 2022.3 LTS ~ Unity 6000.x（macOS / Windows 10 / Windows 11）

---

## 一、问题背景

日常使用 AI Agent 驱动 Unity 开发时有两个高频痛点紧密交织：

1. **改完代码不自动重编译、不自动重载域（Domain Reload）**：经常在某些项目里改了 `.cs` / `.asmdef`（或调用了刷新），Unity 却毫无动静，必须人工切回 Unity 窗口点一下甚至手动按一次刷新（`Ctrl+R` / `Cmd+R` 或 `Assets -> Refresh`），它才会开始编译和重载域。
2. **Windows（Win10 / Win11）后台失焦、完全遮挡与最小化边界**：Unity 挂在后台失焦运行时，需要确保编译、域重载、Play Mode 观察、输入模拟与视觉截图不被 Windows 电源/定时器节流或消息循环休眠卡住，同时对 OS 级别的最小化硬限制给出诚实诊断。

---

## 二、根因排查结论（基于源码与 Unity 双代 DLL 反编译核实）

对本仓源码及 Unity `2022.3.62f2` / `6000.3.9f1` 的 `UnityEngine.CoreModule.dll`、`UnityEditor.CoreModule.dll` 反编译核查后，确认「必须手动去 Unity 点一遍刷新」并非单一偶然现象，而是 **5 个底层断层叠加** 所致：

### 根因 1：Agent 外部直接写盘 + 项目关闭 `Auto Refresh` 或后台失焦不扫盘
- **实际工作流**：Codex / Antigravity / Claude Code 等宿主大量使用自身的文件工具（`apply_patch` / `edit_file` / `write_file`）直接修改 `Assets/**/*.cs` 或本地 `Packages/` 脚本，而非每次都调 REST `script:replace`。
- **Unity 内部机制**：
  - 即使保持默认开启，Unity 在**后台失焦**期间通常不主动轮询目录刷新，往往等到窗口重新获得焦点（`OnApplicationFocus(true)`）才触发扫盘；
  - 大量中大型 Unity 项目为避免日常切窗口卡顿，在 `Edit -> Preferences -> Asset Pipeline -> Auto Refresh` 中设为了 `Disabled`（`EditorPrefs` 键 `kAutoRefreshMode = 0` / `kAutoRefresh = false`，对应内部枚举 `AssetPipelineAutoRefreshMode.Disabled`）或 `Enabled Outside Playmode`（`kAutoRefreshMode = 2`）。
- **断层后果**：只要 Agent 外部改完 `.cs` 漏调 `asset:refresh`（直接去调 `component:add`、`play_scenario:*`、`test:run`），Unity 内存中永远是旧程序集。

### 根因 2：`ScriptSkills` 与 `AssetSkills` 裸调默认导入/刷新，未传 `ForceUpdate` 且无强制编译兜底
- **源码现状**：
  - `SkillsForUnity/Editor/Skills/Modules/Assets/ScriptSkills.cs` 中 `create`（L245）、`append`（L544）、`replace`（L594）均调用无选项的 `AssetDatabase.ImportAsset(path)`（即 `ImportAssetOptions.Default`）；`delete`（L319）、`rename`（L414）、`move` 未补 `Refresh`。
  - `SkillsForUnity/Editor/Skills/Modules/Assets/AssetSkills.cs` 中 `RefreshDatabase()`（L795）调用无选项的 `AssetDatabase.Refresh()`（`ImportAssetOptions.Default`）。
- **断层后果**：
  - Unity 官方定义 `ImportAssetOptions.ForceUpdate` 才是 *"User initiated asset import"*（等价于用户手动点击菜单 Refresh）。在 `kAutoRefreshMode == Disabled`、同一秒内二次写盘导致文件系统 mtime 未跨秒、或插件调用过 `AssetDatabase.DisallowAutoRefresh()` 的项目中，默认选项可能仅更新元数据而不拉起脚本编译管线。
  - 更关键的是：`SkillsForUnity/Editor/Skills/Services/AsyncJobService.Processors.cs`（L110–137）在宽限期内未观测到 `CompilationPipeline.compilationStarted` 时，因 `requireCompilation` 默认是 `false`，**既不补调 `CompilationPipeline.RequestScriptCompilation()`，也不报错**，直接静默返回 `CompleteJob("... no script compilation ran", compiled: false)`。

### 根因 3：编译完成后卡在 `reload_pending`，未主动请求 `EditorUtility.RequestScriptReload()`
- **源码现状**：`AsyncJobService.Processors.cs`（L78–84）检测到 `!outcome.HasErrors && outcome.AssemblyCount > 0 && DomainLoadedUtcTicks < outcome.FinishedAtUtcTicks` 时，只切到 `waiting_domain_reload` (`reload_pending`) 被动死等。
- **断层后果**：
  - 当 Unity 处于后台失焦、关闭了 `Auto Refresh`，或有编辑器扩展遗留了 `EditorApplication.LockReloadAssemblies()` 时，外部 Roslyn/Bee 进程编译完 `.dll` 后，Unity 主线程可能迟迟不自动进入域重载，直到用户切回 Unity 点击窗口才触发。
  - 经反编译双代 `UnityEditor.CoreModule.dll` 核实：公开 API `EditorUtility.RequestScriptReload()` 与内部诊断方法 `EditorApplication.CanReloadAssemblies()` 在 Unity 2022.3 与 6000.3 中均稳定存在，可直接用于主动触发脚本域重载及检测重载锁。

### 根因 4：`UnitySynchronizationContext.Post` 不发 OS 原生唤醒消息，后台主线程消息泵饥饿
- **反编译铁证**：`UnityEngine.UnitySynchronizationContext::Post` 方法体仅 55 字节 IL，只向托管列表 `m_AsyncWorkQueue` 加锁 `Add` 一条记录，**零 Win32 / macOS 原生窗口消息唤醒调用**。
- **断层后果**：
  - `SkillsHttpServer.Lifecycle.cs`（L272–293）的 `RequestMainThreadWake()` 调用 `_mainThreadContext.Post(...)` 并不能真正唤醒阻塞在 Win32 消息循环中的失焦主线程，只能等 Unity 原生定时器自己下一次 tick；
  - `v3.5.0` 将 `GET /jobs/{id}?wait=N` 改为 HTTP 线程无锁直出后，长轮询等待编译期间不再向主线程排入新请求；若 Windows 11 因窗口完全遮挡触发默认定时器粗化（`15.6 ms+`）或窗口最小化无重绘/输入消息，Bee 编译子进程结束后 Unity 主线程收割编译结果与启动 Domain Reload 会严重滞后——用户鼠标一点 Unity 窗口（注入 Win32 消息踢醒主循环）才瞬间刷新。

### 根因 5：Play Mode 编译策略挂起与 Windows 后台保活细节缺口
- **Play Mode 策略**：项目若将 `Script Changes While Playing`（`EditorPrefs` 键 `ScriptCompilationDuringPlay`，枚举 `ScriptChangesDuringPlayOptions`）设为 `RecompileAfterFinishedPlaying (1)` 或 `StopPlayingAndRecompile (2)`，在 Play Mode 未退出时改脚本会被 Unity 挂起不编，当前缺少前置透明提示。
- **`PlayCaptureService` 漏绑后台保活**：`SkillsForUnity/Editor/Skills/Services/PlayCaptureService.cs` 未接入 `EditorBackgroundKeepAlive.AcquireExecutionScope`，若项目 `Application.runInBackground == false`（默认），失焦下 Play Mode 停帧但墙钟照走，会产生「0 帧运行却报 `healthy: true`」假阳性及 `ScreenCapture.CaptureScreenshot` 10 秒超时。
- **Win11 定时器节流标志与 Win10 兼容陷阱**：`EditorBackgroundKeepAlive.Native.cs`（L236）仅传了 `PROCESS_POWER_THROTTLING_EXECUTION_SPEED (0x1)`，未传 Win11 新增的 `PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION (0x4)`；且若在 Win10 上直接传 `0x1 | 0x4` 会触发内核 `ERROR_INVALID_PARAMETER` 连累 `0x1` 失效，必须做双步回退。
- **Windows 最小化（`SIZE_MINIMIZED` / `IsIconic`）静默旧帧**：`editor_window` 已拦截最小化报错，但 `game_view` / `filmstrip` 在主窗口最小化时可能静默读到最小化前的旧缓存纹理。

---

## 三、实施方案设计

### 模块 A：确定性刷新 → 强制增量编译 → 强制域重载全闭环

1. **对齐人工刷新的强制导入管线（`ScriptSkills` + `AssetSkills`）**
   - 新增内部辅助服务 `ScriptDomainRefreshDriver`（放在 `Editor/Skills/Services/`，遵守单文件 ≤800 行架构门禁）：
     - 单脚本写盘后统一使用 `AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport)`；
     - 脚本 `delete` / `rename` / `move` 及 `items` 批量脚本修改完成后，统一执行 `AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate)`；
     - `asset:refresh` 升级为 `AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate)`，并新增可选参数 `forceRecompile = false`（传 `true` 时即使时间戳未变也直接请求增量编译）。

2. **两阶段强制增量编译兜底（打穿 `Auto Refresh = Disabled`）**
   - **阶段 1（请求内同步判定）**：当 `script:create/replace/append/delete/rename/move` 实际修改了磁盘脚本，或 `asset:refresh` 通过 `ScriptDomainImportCapture` 捕获到了脚本域资产（`.cs` / `.asmdef` / `.asmref` / `.rsp` / `.dll`）变更，若 `ImportAsset` / `Refresh(ForceUpdate)` 返回后 `CompilationResultService.CompilationStartCount` 未增长、`!EditorApplication.isCompiling` 且未处于 Play Mode 延迟编译态，立即调用 `CompilationPipeline.RequestScriptCompilation()`（默认 `RequestScriptCompilationOptions.None` 增量编译，不清空缓存以保证速度）。
   - **阶段 2（`ProcessProjectCompileJob` 异步兜底）**：对确有脚本变更的 `compile` 作业，若进入 `stabilizing` 超过 `1.5s` 仍未观测到 `compilationStarted` 且不在 Play Mode，自动补调一次 `CompilationPipeline.RequestScriptCompilation()`（写入 `metadata["forcedCompilationRequested"] = true` 防重入）；若再过宽限期仍无任何程序集编译，如实标记原因而非静默伪装已编译。

3. **主动推进 Domain Reload 与程序集重载锁诊断**
   - 在 `AsyncJobService.Processors.cs` 的 `reload_pending` 阶段（编译已成功产出程序集，但 `DomainLoadedUtcTicks < outcome.FinishedAtUtcTicks`）：
     - 通过反射调用 `EditorApplication.CanReloadAssemblies()`（缓存 `MethodInfo`，失败时安全降级为 `true`）：
       - 若返回 `false`（存在 `LockReloadAssemblies` 锁），在 Job 状态与 `/health` 中暴露 `assemblyReloadLocked: true`，超过阈值时给出明确排障提示；
       - 若返回 `true` 且编译结束满 `500 ms` 仍未开始重载，主动调用一次公开 API `EditorUtility.RequestScriptReload()`（写入 `metadata["scriptReloadRequested"] = true` 防重入）并触发主线程唤醒脉冲。

4. **外部文件修改零开销脏感知与自动前置刷新（解决 Agent 用 `edit_file` 改代码忘刷新的顽疾）**
   - 新增轻量服务 `ExternalScriptWatcherService`（可在 UnitySkills Settings 开关，默认开启；首行严格遵守 `if (ImportWorkerGate.IsWorkerProcess) return;`）：
     - 使用 `.NET` `FileSystemWatcher` 监听工程 `Assets/` 与本地可写 `Packages/` 下的 `*.cs`、`*.asmdef`、`*.asmref`、`*.rsp` 变更；
     - **严守线程红线**：`FileSystemWatcher` 后台回调线程**绝不调用任何 Unity API**，仅用 `Interlocked` 更新原子脏标志 `_dirtySeq`、最近变更时间戳 `_lastDirtyUtcTicks` 及受限的环形路径缓冲。
     - **消费策略**：
       1. `GET /health`（及 `?summary=1` 活跃信号）在检测到未消化的外部脚本改动时暴露 `pendingScriptChanges: true`；
       2. **后台自动刷新（防抖）**：在 Edit Mode 空闲且无编译/无弹窗/未锁重载时，检测到外部脚本静置满 `400 ms` 后，由主线程 `EditorApplication.update` 自动执行 `AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate)` + 按需 `RequestScriptCompilation()`（彻底免除人工切窗口点刷新）；
       3. **反射/运行类技能前置守卫**：若防抖窗口尚未到，Agent 立刻发来了依赖最新程序集的请求（如 `component:add`、`editor:play`、`play_scenario:*`、`test:run`），主线程先同步触发上述强制刷新：若拉起了编译，立即按既有协议返回 `503 COMPILING`（`retryStrategy: wait_and_retry`），阻止在旧程序集上误报 `Type not found` 或跑旧代码。

5. **Play Mode 编译策略透明化**
   - 读取 `EditorPrefs.GetInt("kAutoRefreshMode", 1)` 与 `EditorPrefs.GetInt("ScriptCompilationDuringPlay", 0)`：
     - 当编辑器处于 Play Mode 且项目设置为 `RecompileAfterFinishedPlaying (1)` 或 `StopPlayingAndRecompile (2)` 时，脚本变更 / `asset:refresh` 返回明确的 `compileDeferredByPlayMode: true` 与 `nextAction`（提示调用 `editor:stop` 完成重编译与域重载）。

---

### 模块 B：Windows 10 / 11 后台保活、原生唤醒与最小化诊断加固

1. **Win32 主窗口原生零副作用消息唤醒（`WM_NULL`）**
   - 在 `EditorBackgroundKeepAlive.Native.cs`（`#if UNITY_EDITOR_WIN`）中封装当前进程 Unity 主窗口 `HWND` 解析与校验（基于 `GetCurrentProcessId` + `EnumWindows` / 主窗口句柄缓存，失效时重探）；
   - 当 `SkillsHttpServer.RequestMainThreadWake()` 向 `_mainThreadContext.Post(...)` 投递任务时，在 Windows 下同步调用一次 `PostMessageW(hwnd, WM_NULL /* 0x0000 */, IntPtr.Zero, IntPtr.Zero)`：
     - `WM_NULL` 是 Win32 标准空操作唤醒消息，不改变焦点、不弹前窗口、不触发重绘副作用，但能立刻唤醒处于后台失焦/遮挡休眠的 Win32 主线程消息循环；
   - 将未终结的 `compile` 作业纳入保活高频唤醒期，确保编译收割与 `RequestScriptReload()` 期间主线程持续高频 tick。

2. **Win11 定时器粗化豁免 (`0x4`) + Win10 (`0x1`) 双步回退**
   - 在 `EditorBackgroundKeepAlive.Native.cs` 的 `WindowsEcoQos.Sync` 中：
     - 新增常量 `ProcessPowerThrottlingIgnoreTimerResolution = 0x4u`；
     - 首次启用时先尝试 `ControlMask = 0x1u | 0x4u, StateMask = 0u`（在 Windows 11 上同时豁免后台 EcoQoS 降频与完全遮挡时的 `15.6 ms` 定时器粗化）；
     - 若返回 `0`（Windows 10 内核不识别 `0x4`），立即回退调用 `ControlMask = 0x1u, StateMask = 0u`（确保 Windows 10 `1709 ~ 22H2` 稳定锁定 `HighQoS`；更早的 Win10 `1507/1607` 继续安全无崩溃降级並保留 `SetThreadExecutionState` 防空闲睡眠）；
     - 记录实际生效掩码并在 `Release()` 时按同一掩码归零释放。

3. **补齐 `PlayCaptureService` 后台保活作用域**
   - 在 `PlayCaptureService` 运行期接入 `EditorBackgroundKeepAlive.AcquireExecutionScope("play_capture")`（并在退出/失败/取消/域重载恢复完结时幂等释放），强制在观察窗口内临时开启 `Application.runInBackground = true`，结束后由 `EditorBackgroundKeepAlive` 还原工程原值；
   - 在 `PlayCaptureService` 的 `resultData` 中增加 `observedFrames`（起始与结束 `Time.frameCount` 差值），杜绝 0 帧推进却误判健康的盲区。

4. **Windows 主窗口最小化（`IsIconic`）显式检测与文档边界同步**
   - 在 `#if UNITY_EDITOR_WIN` 下通过 Win32 `IsIconic(hwnd)` 检测 Unity 主窗口是否被最小化到任务栏：
     - 在 `GET /health`（含 `?summary=1` 异常激活信号）暴露 `editorMinimized`（仅当 `true` 时出现在 `?summary=1` 中，零常态 Token 膨胀）；
     - 在 `VisualCaptureService` 的 `game_view` 与 `filmstrip` 路径中，若检测到 Windows 主窗口处于最小化（`IsIconic == true`），诚实返回可操作错误（提示将 Unity 窗口恢复为普通/后台被遮挡状态，勿最小化到任务栏，或改用离屏 `source="camera"`），避免静默返回最小化前的冻结旧帧；
   - 更新 `SkillsForUnity/unity-skills~/references/windows.md`、`.releases/v3.5.0.md` 与 `CHANGELOG.md`，准确写明 Win10 (1709+) / Win11 后台保活机制及「支持后台失焦与完全遮挡，窗口级截图不支持最小化到任务栏」的物理边界。

---

## 四、涉及文件清单与架构约束检查

| 预计新建 / 修改文件 | 职责变更摘要 | 架构红线自检 |
| :--- | :--- | :--- |
| `SkillsForUnity/Editor/Skills/Services/ScriptDomainRefreshDriver.cs`（新建 + `.meta`） | 封装 `ForceUpdate` 导入/刷新、增量 `RequestScriptCompilation` 两阶段兜底、`CanReloadAssemblies` 诊断与 `RequestScriptReload` 触发 | `< 300` 行；UTF-8 BOM + `// Producer:Betsy`；克隆兄弟 `.meta` 换新 `uuid4` |
| `SkillsForUnity/Editor/Skills/Services/ExternalScriptWatcherService.cs`（新建 + `.meta`） | `FileSystemWatcher` 纯原子标志记录外部脚本写盘、主线程防抖自动刷新与前置守卫 | `< 300` 行；首行 `ImportWorkerGate.IsWorkerProcess`；后台回调零 Unity API 调用 |
| `SkillsForUnity/Editor/Skills/Modules/Assets/ScriptSkills.cs` & `ScriptSkills.Parsing.cs` | 接入 `ScriptDomainRefreshDriver`，补齐 `delete/rename/move/batch` 强制刷新与 Play Mode 延迟提示 | 保持 `< 1,000` 行上限 |
| `SkillsForUnity/Editor/Skills/Modules/Assets/AssetSkills.cs` | `asset:refresh` 升级 `ImportAssetOptions.ForceUpdate` 与可选 `forceRecompile` | 保持 `< 1,000` 行上限（当前 918 行，逻辑下沉至 `ScriptDomainRefreshDriver`） |
| `SkillsForUnity/Editor/Skills/Services/AsyncJobService.Processors.cs` | `ProcessProjectCompileJob` 增加未编译补拉起、`reload_pending` 主动 `RequestScriptReload` 与重载锁诊断 | 保持 `< 800` 行上限 |
| `SkillsForUnity/Editor/Skills/Core/EditorBackgroundKeepAlive.Native.cs` & `EditorBackgroundKeepAlive.cs` | Win11 `0x1\|0x4` → Win10 `0x1` 双步回退、Win32 `HWND` `PostMessageW(WM_NULL)` 唤醒与 `IsIconic` 最小化检测 | 保持 `< 800` 行上限；提供内部测试接缝（Test Seam） |
| `SkillsForUnity/Editor/Skills/Core/SkillsHttpServer.Lifecycle.cs` & `SkillsHttpServer.Health.cs` & `SkillsHttpServer.Dispatch.cs` | `RequestMainThreadWake` 联动原生窗口空消息唤醒；`/health` 暴露 `pendingScriptChanges` / `editorMinimized` / `assemblyReloadLocked`；反射/运行技能前置脏刷新守卫 | 保持 `< 800` 行上限；HTTP 线程绝不触碰 Unity API |
| `SkillsForUnity/Editor/Skills/Services/PlayCaptureService.cs` & `VisualCaptureService.cs` | `PlayCaptureService` 接入 `AcquireExecutionScope("play_capture")` + `observedFrames`；Windows 最小化时 `game_view`/`filmstrip` 诚实拦截 | 保持 `< 800` 行上限 |
| `SkillsForUnity/Editor/UI/**` & `Editor/Locales/{en,zh,ja,ko,ru}.json`（若新增外部脚本自动刷新开关） | Settings 面板开关与五语词条同步 | 运行 `check_locales.py` 确保五语键 100% 对齐 |
| `SkillsForUnity/unity-skills~/references/windows.md`、`.releases/v3.5.0.md`、`CHANGELOG.md` | 补充 Win10/11 后台失焦 vs 最小化边界及自动重编译/域重载说明 | 根 `SKILL.md` 严守 `≤ 8,192` 字节硬上限 |

---

## 五、分步实施与验证计划（明日执行顺序）

1. **Step 1 — 核心编译/重载闭环与外部脚本脏监听**
   - 实现 `ScriptDomainRefreshDriver` 与 `ExternalScriptWatcherService`，接入 `ScriptSkills`、`AssetSkills`、`AsyncJobService` 与 `SkillsHttpServer` 前置守卫。
   - 必须通过内部接缝（Test Seam）编写纯内存单元测试，**严禁在 EditMode 回归测试失败路径中真实触发脚本重编译或进入 Play Mode**（遵守 `docs/dev/testing-and-packaging.md` 红线）。
2. **Step 2 — Windows 10/11 后台保活、原生 `WM_NULL` 唤醒、`PlayCaptureService` 保活与 `IsIconic` 最小化拦截**
   - 修改 `EditorBackgroundKeepAlive.Native.cs`、`PlayCaptureService.cs`、`VisualCaptureService.cs` 与 `/health` 快照字段。
   - 为 Win11 `0x1|0x4` 成功、Win10 `0x1|0x4` 失败自动回退 `0x1`、老系统全部返回 `0` 三种路径补齐委托注入单元测试。
3. **Step 3 — 架构图谱、契约门禁与双代 Unity 实机端到端验证**
   - 运行 `build_code_graph.py --write`、`/skillcheck`、`/metacheck`、`check_code_architecture.py`、`check_locales.py`、`check_skill_frontmatter.py` 及 Python 单元测试；
   - 在 Unity `2022.3.62f2` 与 `6000.3.9f1` 上跑全量 EditMode 测试；
   - **专项实机复现实验**：将测试工程人为设为 **`Auto Refresh = Disabled` (`kAutoRefreshMode = 0`) + `Application.runInBackground = false` + 编辑器置于后台失焦**，实测：
     1. 用外部文件工具直接改写 `.cs` / 新建 MonoBehaviour 脚本后不手动点 Unity，验证自动刷新、自动增量重编译、自动完成 Domain Reload 且 `component:add` 直接挂载成功；
     2. 验证 `script:create` / `replace` / `delete` 在 `Auto Refresh = Disabled` 下 100% 触发重编译与新域加载；
     3. 验证 `play_scenario:play_capture` 在 `runInBackground = false` 且后台失焦时真实推进帧数并成功写出截图。
4. **Step 4 — 收尾清理**
   - 更新 `references/windows.md`、`CHANGELOG.md` 与 `.releases/v3.5.0.md`；
   - 正式发版前清理 `docs/dev/auto-recompile-and-windows-background-plan.md`（及确认后的临时审计草稿），推送 `beta` 待审。
