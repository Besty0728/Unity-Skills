<!-- usk-eval prompt; task DA3; lang zh-CN -->
R1. 通过一次 UnitySkills 健康检查找到 Input System 的活动设计文档。打开编辑器选择的路径，核对已安装版本的 API，再写代码。
R2. 只创建 `{script}`，声明类型 `EvalSpaceReader`。实现一个带公开整数 `pressCount` 的 MonoBehaviour。由它持有绑定到 `<Keyboard>/space` 的按钮动作，每次 performed 时把计数加一。在 OnEnable 订阅并启用，在 OnDisable 取消订阅并停用，在 OnDestroy 释放动作。无需挂载脚本。
R3. 确认新脚本在当前 Unity 工程中成功编译。报告脚本资产路径、活动设计文档的模块相对路径，以及包的实际安装版本。
