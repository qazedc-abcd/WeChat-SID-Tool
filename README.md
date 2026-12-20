# 微信小票机 SID 助手 (WeChat SID Tool)

![Version](https://img.shields.io/badge/version-1.0.0-blue.svg)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-lightgrey.svg)
[![License: MITNC-1.0](https://img.shields.io/badge/License-MITNC--1.0-red.svg)](https://github.com/the-shop/mitnc/blob/main/LICENSE)

**微信小票机 SID 助手** 是一款专为搭配 [WeChat Printer](https://github.com/lemonno2333/WeChat-Printer) 使用的桌面辅助抓包工具。它可以帮助你在电脑端微信进行推广位打印时，自动提取并导出所需的 `device_sn`、`sid` 以及 `account_type` 参数。

---

## 🚀 快速入门

### 1. 下载与解压
从 [Releases](../../releases) 页面下载最新版压缩包 `WeChat-SID-Tool-windows-x64.zip`。

> ⚠️ **注意**：下载后**必须解压到完整文件夹**中运行，切勿直接在 ZIP 压缩包内双击启动。

### 2. 使用步骤

1. **启动工具**：双击运行 `WeChat-SID-Tool.exe`。
2. **安装抓包证书（首次使用）**：
   - 点击界面上的 **“安装抓包证书”** 按钮。
   - 按照系统弹出的安全提示确认安装证书（仅需操作一次）。
3. **开启自动抓取**：
   - 点击 **“开始抓取”**。工具将自动接管当前系统的临时网络代理设置。
4. **触发微信打印**：
   - 在电脑端打开微信小程序，进入目标小票机/打印服务页面。
   - 点击 **“推广位打印”** 按钮（工具不会自动发送打印请求，需要你手动操作一次）。
5. **获取并导入参数**：
   - 抓取成功后，界面将自动显示提取到的设备参数，并安全还原系统原有的网络代理。
   - 点击 **“复制 JSON”** 或导出 JSON 文件。
   - 打开 [WeChat Printer](https://github.com/lemonno2333/WeChat-Printer)，选择 **“从 JSON 导入”** 即可完成配置。

---

## 📋 已有抓包日志导入

如果你已经通过其他抓包工具（如 Fiddler、Charles）获取到了请求数据，无需重新启用代理：

1. 打开助手界面的 **“粘贴已抓请求”** 标签页。
2. 将包含请求正文或完整 URL 的文本粘贴进去。
3. 工具将在本地自动解析提取 `device_sn`、`sid` 与 `account_type`，不会发起网络请求。

---

## 📤 导出格式说明

工具提取并导出的数据符合 WeChat Printer 的导入规范：

```json
{
  "device_sn": "YOUR_DEVICE_SN",
  "sid": "YOUR_DEVICE_SID",
  "account_type": 2
}

```

* **`device_sn`**：设备序列号。
* **`sid`**：会话凭据（在软件界面中默认隐藏，可勾选显示）。
* **`account_type`**：账号类型（非负整数）。

---

## 🛠️ 系统要求与技术特性

| 项目 | 说明 |
| --- | --- |
| **操作系统** | Windows 7 / 10 / 11 (x64) |
| **运行环境** | .NET Framework 4.8（已内置代理运行时，无需安装 Python、Node.js 或 Git） |
| **安全性** | 仅解密与抓取 `payapp.wechatpay.cn` 微信支付特定域名，不影响其他网络通信 |
| **代理守护** | 内置 Watchdog 守护进程，程序退出或异常关闭时会自动恢复系统原有的网络代理设置 |

---

## ❓ 常见问题 (FAQ)

---

## 📄 开源许可证

本项目采用 [MIT + NO CLAUDE License (MITNC-1.0)](https://github.com/the-shop/mitnc) 许可证：对所有人按 MIT 风格授权，但排除 Anthropic, PBC 及其关联方（详见 [LICENSE](LICENSE)）。
内置后端运行时基于 [mitmproxy](https://mitmproxy.org/)（MIT License）。
