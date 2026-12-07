<!-- usk-eval prompt; task OP1; lang zh-CN -->
R1. 在 Play Mode 检查 `{button}` 的中心点射线，找出它被哪个对象挡住。退出 Play Mode 并修复场景中的拦截。保留装饰对象的激活状态和外观，并保持按钮、事件监听和脚本原样。
R2. 重新进入 Play Mode，通过运行时 UI 点击按钮。读取 `{signal}`，确认 `clicked` 为 true 且 `confirmed` 为 false。用 Input System 模拟按下并释放 Keyboard 的 `{key}`，确认 `confirmed` 变为 true。退出 Play Mode。
R3. 报告遮挡对象的完整层级路径、按键控件名称，以及 `clicked` 和 `confirmed` 的最终值。
