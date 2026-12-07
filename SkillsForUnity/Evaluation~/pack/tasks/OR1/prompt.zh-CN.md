<!-- usk-eval prompt; task OR1; lang zh-CN -->
R1. 保持 Game View 可见并进入 Play Mode，用 Frame Debugger 捕获一帧，找到让整排物体分成多个 Shader 绘制组的 Shader。报告该 Shader 的名称和已完成的捕获作业 ID。
R2. 在 Edit Mode 只把这个 Renderer 的材质改成 `{shared}`。保持每个材质资产、其他 Renderer、物体变换和相机原样。
R3. 重新进入 Play Mode，再捕获一帧，确认绘制组中已没有异样的 Shader，然后退出 Play Mode。报告修改对象的完整层级路径和第二次捕获的作业 ID。
