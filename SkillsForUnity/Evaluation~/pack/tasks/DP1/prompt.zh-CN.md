<!-- usk-eval prompt; task DP1; lang zh-CN -->
R1. 在 Play Mode 捕获至少 20 帧的 Profiler 窗口。找出导致每帧托管分配的标记并记录已完成的采样作业 ID。
R2. 修复 `{script}` 中的分配，保留该标记和工作量。保持题目给定工作量 `{samples}`，`{pulse}` 必须继续每帧更新并得到校验和 `{checksum}`。保留其序列化配置、场景其余部分和其他资产。
R3. 重新进入 Play Mode，再捕获至少 20 帧，然后退出 Play Mode。报告标记名称和两次已完成的 Profiler 作业 ID。预热后，夹具自身测得的分配必须为零。标记未列在排名中时，可在第二次采样中用 `markerName` 指定标记的完整名称。
