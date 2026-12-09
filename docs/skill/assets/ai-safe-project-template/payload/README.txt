SetupCraft AI 安全模板示例载荷。

把本目录复制到目标工程后，请将 setupcraft.json 中的 {{PAYLOAD_FILE_OR_DIR_ABSOLUTE}} 替换为：
1. 单个文件的绝对路径，例如 C:\Demos\MyApp\payload\README.txt；或
2. 整个 payload 目录的绝对路径，例如 C:\Demos\MyApp\payload。

注意：payloadSources 必须是构建机上真实存在的绝对路径。相对路径、不存在的路径会被校验警告或出包时跳过，导致安装包内没有文件。
