<!-- usk-eval prompt; task DA2; lang zh-CN -->
R1. 通过一次 UnitySkills 健康检查找到 YooAsset 的活动设计文档。打开编辑器选择的路径，核对已安装版本的 API，再写代码。
R2. 只创建 `{script}`，声明类型 `EvalYooSimulation`。实现公开静态方法 `Begin(ResourcePackage package, string root)`，返回该包的初始化操作。按已安装主版本的 API 配置编辑器模拟选项，编辑器文件系统的根目录使用 `root`。由调用方负责创建包。编辑期间不要初始化包或加兼容宏。
R3. 确认新脚本在当前 Unity 工程中成功编译。报告脚本资产路径、活动设计文档的模块相对路径，以及包的实际安装版本。
