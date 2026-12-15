# UnitySkills 3.5 上下文与 Token 优化执行计划

## 版本配对审计与第二轮优化（2026-12-14）

[3.0.4 与 3.5 的逐会话实测与第二轮复测](v3.5.0-cost-audit.md) 包含两部分独立证据：一是稳定版 `v3.0.4` 标签与 3.5 工作区的 18 对对照（拆分与合办成本、未缓存输入、错误请求与 Play Mode 验证）；二是针对首轮暴露的简单任务变贵、默认推荐偏大与长任务验证三处问题落地的第二轮按需优化（`GET /health?summary=1`、保持默认不变的推荐显式 `notes=0`、`GET /jobs/{id}?summary=scenario`、长轮询 ISO 时间戳保留及 `context_compare.py --require-all`）。第二轮 3.5 内部 24 对复测（18 短 + 6 长）全部保留 159/159 项检查（0 退步），工具正文合计下降 33.81%（配对中位数 −48.00%），单项任务加权成本下降 25.37%，整体加权成本下降 8.56%；同时保留 `code`（+15.54%）与 `group`（+13.08%）受缓存波动影响的反例。随后在红队修复后的最终包（SHA-256 `81a213be...`，`SKILL.md` 8,135 字节）上完成两代完整 EditMode（3,156 / 3,155 零失败）以及 47 场双宿主（Codex + Antigravity）× 双代 Unity 端到端复核（补齐未调优四探针，12 对同题工具正文再降 15.40%）。下文记录为更早的 3.5 内部快照。

## 3.5 内部优化记录（2026-12-13）

**当轮结论**　Unity 6 上最新一轮通过 180/180 项，原基线通过的项目均保留。3 次 Play Mode 中 2 次按要求先预演，仍有流程缺口。对最早基线，工具正文配对变化中位数为 −5.0%，未达到 −20% 的目标。未缓存输入合计下降 1.7%，配对中位数增加 0.2%。没有账单或严格的冷、热缓存对照，不能据此宣称普遍无损或稳定节费。

### 真实会话优先

在 `beta` 的 `61f29876` 上，基线含第一轮功能修复，旧候选含 T0–T5。两次新迭代分别调整行为指引和常用操作签名。每列均为 7 个任务组 × 3 轮，每轮合计 60 项。每个会话处理一组相关任务。使用 Unity 6000.3.9f1、Codex CLI 0.174.0、gpt-6-luna medium、MCP 直连本机 REST。验证模型回答、场景与文件、作业和请求。工具正文以 o200k_base 计，宿主输入以 turn.completed 计。分开报告 HTTP、工具和宿主数据。

| 每版 21 个会话 | 基线 | 旧候选 | 新迭代一 | 新迭代二 |
|---|---:|---:|---:|---:|
| 通过项 | 178/180 | 177/180 | 179/180 | 180/180 |
| HTTP 请求 | 212 | 268 | 256 | 224 |
| HTTP 响应字节 | 1,974,361 | 2,693,534 | 468,399 | 358,736 |
| 工具返回正文 Token | 124,652 | 188,802 | 166,052 | 110,491 |
| 会话累计输入 | 3,159,665 | 4,012,882 | 3,655,841 | 3,022,235 |
| 其中未缓存输入 | 555,377 | 585,682 | 577,441 | 545,947 |
| 输出 | 27,374 | 25,807 | 23,764 | 23,187 |
| Play Mode 执行前预演 | 0/3 | 0/3 | 2/3 | 2/3 |
| 父子引用首次执行成功 | 0/3 | 0/3 | 3/3 | 3/3 |

- 新迭代二对旧候选的工具正文合计减少 41.5%，配对中位数减少 21.3%。对原基线分别减少 11.4% 和 5.0%。逐项比较不能让新通过的任务抵消之前通过而现在失败的任务。使用 [会话比较脚本](../../eval/docs/context-benchmark.md#compare-actual-model-sessions) 复核。
- 旧候选第三轮错误恢复缺少回滚复查、目标停用和父子引用。最新 3 轮均完成，检查了父对象唯一性。新迭代一有一次材质挂载正确但回答类型错误，按原规则扣分。最新测试发现 3 轮均从新作业用 `limit:1` 得到总数与首项。
- 两个旧版本使用之前冻结的记录。新迭代每轮在独立项目执行，21 对初始对象摘要均一致。模型自行决定工具调用。第二次迭代允许适配器传递此前拦下的层级查询和材质请求。测试跨时段、工具限制和缓存均可能影响结果。两次优化用相同题组，下一步需要未参与调优的新任务和同时重测的对照组。
- SDK 专项在 Unity 6000.3.9f1 和 2022.3.62f2 各跑 6 个真实测试发现作业。对同一个作业的完整、摘要和首项读取逐一核对总数，完整与首项读取也比对首条全名。新增 `wait_for_job=True, job_summary=True` 只影响等待时的 GET。SDK `verify_scenario` 在两代共 8 次场景检查中都先有效预演，再以相同请求体执行一次。该专项单列，不能替代直接 REST 的流程检查。

本次复测的回归结果为脚本测试 259 项通过，eval 运行 1,846 项、跳过 36 项，均无失败。架构硬上限通过，保留原来的 50 条软上限告警。入口 8,024 字节，低于 8,192 字节上限。复测后修正了参考文档中的测试结果范围、场景步骤数组和预演示例，单独验证了示例。未另跑整套 Unity EditMode，历史记录见下文。

### 历史单次测量与限制

下面是旧候选的数据。正文大小随返回内容而变。测试发现的完整响应包含整个测试列表，摘要只含计数、状态和详情入口。所谓“下降 99%”仅描述这一次选择更少字段的效果。需要完整列表时仍要读取详情，不能把该数字当成同等信息压缩率、会话节省比例或账单变化。原 SDK 等待结果在 `details` 和 `snapshot.resultData` 中引用同一结果，序列化整个对象会把列表写两次。

历史测量基线为 `61f29876` 上已完成第一轮修复、尚未改动 T0–T5 的工作区快照。候选为同一提交叠加本轮改动。分别在 Unity 6000.3.9f1 和 2022.3.62f2 的隔离工程运行，核对服务实例及包路径。默认测量条件为 Full surface、Maximum、bypass，分词器为 `tiktoken 0.14.0 / o200k_base`。按解压后的 HTTP 正文计数，SDK 等待结果使用紧凑 JSON 序列化，入口按原文计数。

| 用例和比较方式 | 6000.3.9f1 | 2022.3.62f2 |
|---|---:|---:|
| 入口文档，基线 → 旧候选（7,884 → 7,441 字节） | 2,062 → 1,916 | 2,062 → 1,916 |
| 三个带说明签名，SDK 默认 3 GET → 1 GET | 1,096 → 932 | 1,096 → 932 |
| 同一旧候选作业，含列表的全文 → 去掉列表的摘要 | 179,811 → 167 | 179,860 → 165 |
| 同一作业的 SDK JSON，列表重复两次 → 无列表的摘要 | 359,593 → 243 | 359,691 → 240 |
| 单步批量预演，SDK 默认 v1 → 指定 `wire="v2"` | 1,378 → 470 | 1,378 → 470 |
| 20 个同类对象创建，完整 → 保留 ID、路径的批量摘要 | 2,827 → 626 | 2,827 → 626 |
| `component:set` 参数拼写错误，完整 → 摘要 | 1,034 → 145 | 1,034 → 145 |
| 脚本编译并重载，完整 → 摘要 | 338 → 223 | 340 → 226 |
| Play Mode 验证，完整 → 摘要 | 739 → 229 | 744 → 232 |
| 故意失败的编辑态断言，完整 → 摘要 | 635 → 268 | 637 → 268 |

- T0 运行 [基准采样器](../../eval/docs/context-benchmark.md)。每个候选工程记录 50 条，含 1 条本地入口和 49 条 HTTP。20 个签名平均 440.1 Token，已理解参数后省略说明为 219.05。三意图的 `schemaScope=top` 为 2,058，省略为 9,354，三项目标都匹配。
- T1 每代连续 10 次发现，分别有 3,270 和 3,271 个测试。普通、长轮询、实时读取计数相同，按详情链接可取完整列表。无参数仍返回全文。保留失败步骤、实测 40 与期望 39、日志覆盖状态。需要成功步骤明细或诊断被截断时，按 `detailsUrl` 回读。
- T2 保留 `$ref`、质量写回 9、失败步骤、继续执行和回滚证据。资产写入撤销后实际目录仍可能存在，必须检查 `rollbackReliability`。20 步的 626 Token 包含逐项回执，送入模型前还应挑选状态、计数和必要证据。未验证真实会话的 150 Token 展示预算。
- T3 736 个动作和 1 个独立技能分 11 个 GET，带说明、无说明两种模式逐资源比对一致。显式 `full=True` 且带说明保留原分组。未跨请求缓存旧服务端能力。旧版回退只对明确拒绝混合选择器的错误生效。
- T4 四个预设分别覆盖省略 verbose、true、false 和 pageLimit=5 的直接调用和批内调用，5 项样本为 388 Token。逐页遍历 40 个不同对象，没有缺项或重复。更改预设仍会影响可见动作。
- T5 已核对 Codex 主模板及评测模板。安装到其他客户端前单独确认目标与本地修改，不需要把全量 Schema 或本计划放入常驻上下文。
- T6 两代定向 EditMode 分别通过 864 和 865 项，均 0 失败，各 1 项因批处理未启动 REST 而跳过。额外启动 REST 后分别验证策略切换触发健康快照失效，并核对 allWrites 下的令牌、请求体绑定和单次执行。脚本测试 257 项全部通过，eval 共 1,843 项，跳过 36 项，0 失败。架构硬上限无违规，软上限告警仍为 50 个。

下一轮优先处理直接调用预演遗漏、额外 HTTP 请求及冷缓存波动。保留主评测原始计分，另核对两种场景预演的请求体一致性、父对象唯一性和回滚复查顺序。另需在支持分配计数的运行环境测量主线程摘要发布增量和内存。未启用摘要的旧调用会继续收到完整结果。

## 目标与边界

目标是在完成同一任务、获得同等验证证据的前提下，减少额外 HTTP 请求、重复输出和送入模型的内容。优先处理无界的大结果，再处理高频小请求。分别报告这三组数字。

| 指标 | 采集方法 | 用途 |
|---|---|---|
| 传输与等待 | 每次实际 HTTP 的方法、路径、状态码、压缩字节、解压后字节、耗时及重试次数 | 识别多次查询和大回包。一次工具调用可以发出多次 HTTP |
| 模型可见内容 | 对实际提交给模型的工具输入、输出和加载的文档分别计数。另记完整 JSON 的 Token 数作对照 | 工具内解析后只打印少量字段，未打印的 JSON 只计入传输指标 |
| 真实会话 | 从同一模型的用量记录采集缓存命中、未命中输入、输出、推理和计价口径，同时记录任务完成与验证结果 | 没有模型用量时只报告代理指标。禁止用 gzip 比例、目录文件数或 HTTP Token 推算账单 |

执行前读根目录 `AGENTS.md`、`SkillsForUnity/unity-skills~/SKILL.md` 和对应区域的开发指南。下文用 `Core/` 表示 `SkillsForUnity/Editor/Skills/Core/`，用 `SDK` 表示 `SkillsForUnity/unity-skills~/scripts/unity_skills.py`。维护者计划与基准放在包外，避免增加 Agent 的常驻上下文。

### 不可退让的兼容要求

- 老客户端省略参数时保留原始响应形状、REST 的 verbose 默认值、v1 默认协议及完整错误。SDK 的旧参数顺序、返回值、CLI 和模块级封装一起回归。新增功能须可单独关闭。
- 保留实例绑定、surfaceProfile、Allowlist、审批、dryRunToken、确认、事务回滚、分页和写后验证。不得通过放开权限、少跑 Play Mode、跳过失败或截去关键诊断来达标。
- 对已受理的写请求，只重试同一实例上的状态读取。503、断连和超时后先核对操作结果，不能盲重放。终态包含 completed、failed、cancelled。真实的 404 和实例不匹配仍须可见。
- 保持 HTTP 线程的快照读取路径。所有 Unity API 仍在主线程。普通、长轮询和 live 读取的权限、错误和业务含义一致。
- 不批量修改用户安装，不改版本号。实验使用隔离工程和单独端口，先核对 `/health` 的 packageRoot、assembliesLoadedAtUtc、instanceId 和运行设置。写入和后续查询都绑定同一实例。

## T0　冻结基准和复现实验

先执行 T0。历史参照为 beta `61f29876`、Unity 6000.3.9f1、Full surface、Maximum、bypass 的临时工程。历史数字以 UTF-8 原文和 `tiktoken` 的 `o200k_base` 计数。表中数字是旧样本，开发前必须在实际起点重测，尤其是入口文档和测试条目数。本轮修正权限与作业轮询说明后，根文档为 7,884 字节、2,062 Token。保留每轮原始数值和结果摘要，不提交大型响应或带私人路径的日志。

| 可复现用例 | 旧样本 | 建议验收目标 |
|---|---|---|
| 根 SKILL.md，目录，v2 摘要，全量 Schema | 2,002，578，7,725，50,916 Token | 入口硬上限 8,192 字节。普通任务不加载全量 Schema |
| 20 个单动作完整签名和省略说明的均值 | 440.1 和 219.05 | 已知用法的重复查询保留必需信息，均值不高于 250 |
| 材质创建、物理材质、场景信息，三个签名一次查 | SDK 默认 3 GET 共 1,096，HTTP 合查 932，notes=0 合查 421 | 支持混合选择器的版本只需 1 GET，完整签名语义相同 |
| 英文意图 create material、create physics material、get scene info | schemaScope=top 为 2,002，省略为 9,298 | 一次推荐即可取得三个首选动作的签名，不丢失目标 |
| 单步批量 dryRun | v1 为 1,375，v2 为 467 | 同一请求支持主动选择 v2，验证信息等价 |
| 同前缀 40 个物体，查找名称 FixtureItem | 省略 verbose 四档均 2,305，显式 false 依次 372、657、1,227、2,305，pageLimit=5 均 378 | 样本请求最多 5 项且正文不超过 500 Token，完整翻页可找回全部 40 项 |
| Rigidbody 全量与仅 mass | 1,459 和 56 | 读取单字段不超过 100 Token，值与全量一致 |
| 20 步对象创建 | 完整 2,818，状态与计数约 14 | 成功时模型可见摘要不超过 150，失败可定位原步骤 |
| component:set 把 value 误写为 vlaue | UNKNOWN_PARAM 为 1,034，必要诊断约 96 | 普通拼写错误摘要不超过 200，可据此修正参数 |
| EditMode 测试发现，历史 3,237 项 | 终态 177,906，SDK 整体序列化 355,783，专用查询 limit=1 为 109 | 3,000 项以上常规成功摘要不超过 500，保留总数和详情入口 |

把固定用例写成可复跑的脚本和小型夹具，建议放在 `eval/` 的独立基准目录，遵守 `eval/AGENTS.md`。不要绑定某台电脑、端口或绝对路径。脚本需记录实际 SHA、未提交差异摘要、Unity 版本、模型、分词器版本、过滤范围和四档设置。全量正文用解压后原字符串计数，不重新排版。对已有测试不够多的工程，用合成大结果覆盖规模，再跑一次真实发现作业。

20 个固定选择器如下，每个分别做带说明和省略说明的查询。合查用例另测，初始化握手单列。

```text
material:create physics:material scene:get_info scene:get_hierarchy light:create
camera:create prefab:instantiate ui:create test:run asset:create_folder
script:read navmesh:bake animator:create_controller physics:raycast scene:load
material:patch console:get_logs prefab:get_hierarchy physics:get_gravity asset:find
```

建议每轮一条 CSV 或 JSONL 记录，字段至少包含以下内容。字段不可得时记为空并解释，避免以零代替。

```text
run,git_sha,unity,case,variant,model,profile,mode,token_level,tool_turns,http_count,
wire_bytes,decoded_bytes,body_tokens,shown_tokens,input_cached,input_uncached,
output_tokens,reasoning_tokens,elapsed_ms,retries,task_ok,verification_ok,notes
```

## 任务分工与依赖

T0 完成后，T1、T2、T3、T4 可分别执行。T5 等这些任务稳定后再接入，T6 最后复验。多人协作时 T1 只改 jobs 及 SDK 的等待方法，T3 只改 SDK 的签名与批量方法，T2 负责 HTTP 公用参数解析。先冻结共用参数和默认行为，再合并 SDK 与路由改动。代码图由最后一位合并者统一重建并检查。

### T1　限制异步大结果的展示量

涉及 `Core/SkillsHttpServer.Jobs.cs`、`SkillsHttpServer.LongPoll.cs`、`BatchJobSnapshots.cs`、SDK 的 `get_job`、`wait_for_job`、`poll_job` 和模块级封装。

1. 先加客户端可选的摘要展示，默认完整对象保持兼容。摘要只序列化一次结果。对发现任务优先用 `test:discovery_result` 的 limit 和分页。其他任务保留同实例详情入口。
2. 需要减少传输或解析成本时，再实现按请求启用的服务端投影，例如 `GET /jobs/{id}?summary=1`。普通快照、wait、waitTimedOut、live 走同一语义。不要让读取摘要必须先反序列化整个列表，不改持久化结构和原始完整快照。若增加发布开销，报告大结果下的保存耗时和内存。
3. 摘要保留 jobId、状态、terminal、实例绑定、进度、错误、计数和详情引用。脚本保留编译结果与必要诊断，Play Mode 保留 passed、失败步骤、actual、expected、日志是否完整。结果过大则给出可继续查询的范围或路径。未知类型不可默认成功。
4. 测试成功、失败、取消、超时后成功、域重载 503、404、错误实例、未知作业类型和详情回读。大结果连续提交 10 次，每次返回 ID 后立即 wait，再做普通 GET 和 live GET，核对结果后才提交下一次。未删除的 ID 不得短暂丢失。当前 test:discover 会在新一轮开始时清理同模式的旧终态，清理后旧 ID 返回 404 属于预期。检查无参数客户端仍获得完整 resultData。

### T2　让出错和批量结果可直接用于恢复

涉及 `Core/SkillErrorResponse.cs`、`SkillRouter.Responses.cs`、`SkillsHttpServer.Dispatch.cs`、`SkillsHttpServer.Batch.cs` 和请求参数白名单。先验证工具侧只打印必要字段的收益，再决定是否增加按请求启用的服务端投影。

- 对拼写错误保留 HTTP 状态、errorCode、错误参数、候选、suggestedFixes、retryStrategy 和缺失的必要字段。长参数表用可查询的精确签名引用替代。审批、确认、dryRun、冲突和实例不匹配等恢复信息不能丢。恢复语义不明确的错误回退到完整格式。
- 成功批量输出保留 status、executed、failed、关键写后证据及异步引用。失败保留步骤下标、原错误、部分执行范围、回滚结果和 rollbackReliability。不得先裁剪步骤再解析后续步骤的 `$ref`，不得影响 dryRun 校验、确认令牌或事务。
- 用 Rig、Arm、Rigidbody、mass=9 做四步事务。另测无效组件导致回滚、continueOnError、资产写入可能部分回滚、缺失参数、错误的 vlaue、MODE_RESTRICTED、DRYRUN_REQUIRED。需从输出做出与完整响应相同的下一步判断，核对最终场景和磁盘。

### T3　合并 SDK 的实际请求

涉及 SDK 的 `_read_signature_schema`、`get_skill_signatures`、两处 `execute_batch`，以及 `.github/scripts/tests/test_unity_skills_sdk.py`、CLI 测试和客户端文档。

- 将支持混合选择器的服务端上的默认完整说明请求合并为 `GET /skills/schema?wire=v2&names=material:create,physics:material,scene:get_info`。验证 filtered、每个选择器的可见性、sharedParams、错误映射、去重和顺序。裸资源与同资源多个动作并存时也要覆盖。兼容 full=True 的旧 envelope 约定。
- 只在明确不支持时回退到原有的只读分组请求。遇到超长选择器按实际限制分块。隐藏动作、未知动作、实例变化和网络错误不能触发全量 Schema。能力缓存按实例及加载代次隔离。
- 允许调用方显式选择批量预演的 `wire=v2`，默认仍为 v1。确保 dryRunToken、步骤校验、事务模式、权限及重试规则等价。模拟旧服务端，同时记录真实 HTTP 次数，不能只看并发总耗时。

### T4　统一查询范围与翻页解释

涉及 `Core/SkillRouter.Execute.cs`、`SkillsSurfaceProfile.cs`、相关 UI 与本地化。先做无行为变化的可见性说明，另行评估是否需要拆分预设。

- 将可调用动作范围与自动裁剪、页大小分开说明。历史四档可见动作数依次为 427、703、736、736。降低档位会改变任务可达性。保留原有设置和迁移兼容。
- 明确技能自己的 `truncated` 与展示层 `isTruncated` 的区别，统一解释 showing、totalMatched、nextOffset。下一页只按服务端返回的游标或该接口的分页约定继续。查询本身已截断时不能宣称全部读完。
- 测四档 × 省略 verbose、显式 true、显式 false、pageLimit=5 × 单次调用与批内步骤。覆盖无结果、最后一页、越界、多数组、显式分页与技能原生 limit 同时出现。验证完整遍历无漏项或重复，不裁剪路径、实体 ID 和写后证据。

### T5　更新 Agent 入口和示例

涉及 `SkillsForUnity/unity-skills~/SKILL.md`、`references/protocol-*.md` 和实际受影响的模块说明。只描述已合入且通过测试的能力，入口以短规则替换旧句，细节留在 references。

- 保留同一命令探测健康状态与首次读取的路径。未知任务重复 intent 并使用 `schemaScope=top`。首次或有歧义的参数保留说明，已理解的重复查询才用 `notes=0`。不重复加载全索引、全 Schema 或无关模块。
- 在 urllib 和批量每步的示例中明确对适用的列表传 `verbose:false`，只要样本时设置 pageLimit 或 sampleLimit。按需取单字段。工具输出先选结果、计数、失败或少量样本，必要时再取详情。
- 验证普通查询、写入、回滚、脚本编译、Play Mode 和故意失败的真实终端输出。不能只算示例文本。复核安装后的根文档、SDK 与包内一致，避免同名旧入口污染测量。

### T6　配对评测与发布判断

1. 对冻结的基线和候选各建全新临时工程。固定模型、分词器、任务、开局资产、模式、缓存条件、重试预算和断言。覆盖 Unity 2022.3 及 6000.x。先跑确定性 HTTP 和离线测试，再在有真实模型评测条件时做同题配对。
2. 分运维、脚本开发、运行时验证、错误恢复统计。每类至少三道任务，建议每题两版交错运行三轮，冷热缓存分列。记录每题的结果、验证次数、请求、耗时、工具输出和实际费用。报告中位数、最差样本和所有回退原因，不把缺测填成零。
3. 先看正确性。基线通过的任务必须仍通过，失败诊断、编译与 Play Mode 验证强度不能下降。再看 T0 的建议预算，报告超标项。整体建议目标为模型可见工具输出的配对中位数下降至少 20%，无意外新增写请求。样本不足或没有计费数据时明确标注，不能宣称总体省费。
4. 任何兼容性或权限回归都要停用相关新路径并复测。按任务分别回退，保留独立的快照发布与中文推荐修复。

## 交付检查

在仓库根目录执行适用检查。新增 C# 切片或调整类型后先重建代码图。运行 EditMode 时按实际改动用 `query_graph.py` 找到关联测试，再加入下方回归集。

```sh
python3 -B .github/scripts/query_graph.py SkillRouter
python3 -B .github/scripts/build_code_graph.py . --write
python3 -B .github/scripts/build_code_graph.py . --check
python3 -B .github/scripts/check_code_architecture.py .
/usr/bin/python3 -B .github/scripts/check_meta_files.py .
/usr/bin/python3 -B .github/scripts/check_locales.py .
/usr/bin/python3 -B .github/scripts/check_skill_frontmatter.py .
/usr/bin/python3 -B .github/scripts/skill_inventory.py .
/usr/bin/python3 -B -m unittest discover -s .github/scripts/tests -p 'test_*.py'
PYTHONDONTWRITEBYTECODE=1 PYTHONPATH=eval /usr/bin/python3 -B -m unittest discover -s eval/tests -p 'test_*.py'
git diff --check
```

EditMode 回归集至少覆盖 `BackgroundKeepAliveAndSnapshotTests`、`JobWaitLoopTests`、`JobWaitInterruptedCloseTests`、`SkillWireV2MetaDryRunTests`、`SkillsBatchWireTests`、`ReadBackAndBatchReliabilityTests`、`SkillFilterNamesTests`、`ExplicitPagingTests`、`SkillsTokenLevelTests`、`SkillRecommendMultiIntentTests`。涉及界面时补上 `UISkillsFontTests` 和三语检查。

每个执行者提交一份简短交接记录，写明任务编号、起点 SHA、改动文件、保留的兼容行为、复现命令、基线与候选数据、失败样本、未测条件和回退方式。T6 汇总时将模拟测试、真实 Unity 请求和真实模型账单分栏。
