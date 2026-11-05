# v1.0.0

首个 Windows x64 免安装版。

- 图形界面启动/停止普通代理，提取微信小票机推广位打印请求中的设备 SN、SID 与 account_type。
- 支持正文 JSON 和 URL 查询参数中的 SID；已有 mitmweb 抓包可直接粘贴导入。
- 支持复制或导出可导入 WeChat Printer 的设备 JSON。
- 停止、退出和超时恢复原代理设置，并带独立恢复守护进程。
- 自带官方 mitmdump 12.3.1，无需安装 Python 或 mitmproxy。

下载 Windows ZIP 后完整解压，运行 `WeChat-SID-Tool.exe`。首次使用按照界面提示安装本机生成的抓包证书。

本包不含设备凭据、抓包数据、证书私钥。源码、构建方式和验证边界见仓库的 `TECHNICAL_HANDOFF.md`。二进制未做代码签名。
