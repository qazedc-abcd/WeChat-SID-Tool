# SID 助手技术交接 / README 素材

这是实现事实和验证边界说明，供后续 agent 编写 README、截图、维护和发布时使用。

## 定位与交付

- 程序：微信小票机 SID 助手 / WeChat SID Tool，版本 1.0.0。
- 独立于 WeChat Printer，不会修改打印项目。
- Windows x64 WinForms 桌面工具，.NET Framework 4.8；使用系统 C# 编译器构建，不需要 .NET SDK。
- 发布 ZIP 是多文件免安装包，必须完整解压。`WeChat-SID-Tool.exe` 是界面，`runtime/mitmdump.exe` 是后端，`capture_addon.py` 是插件。
- 最终用户无需安装 Python、Node.js、mitmproxy 或 Git。
- 采用 MIT 许可证；上游 mitmproxy 也是 MIT。第三方运行时和许可一并提供，未制作安装器或代码签名。

## 一次抓取的数据流

1. 用户点击开始，检查端口（默认 18888）能否使用。
2. 创建独立会话目录，以普通 HTTP(S) 代理方式启动自带 mitmdump，仅监听 127.0.0.1。
3. 使用 `--allow-hosts ^payapp\.wechatpay\.cn(:443)?$`，仅解密微信支付目标域名。
4. 检查本机 mitmproxy 根证书是否已被当前用户或本机根证书库信任。未信任时先退出后端，提示用户主动安装；这一步不会接入系统代理。
5. 保存原 WinINet 连接设置，启动独立恢复守护进程，再把当前 LAN 代理临时设为 127.0.0.1:18888。
6. 用户重新打开电脑微信的小程序，点击推广位打印。工具不替用户操作微信、不自动发送打印。
7. addon 仅匹配 `payapp.wechatpay.cn` 的 `/smartqr/printerad/printad`，解析请求正文。
8. 取 `device_sn`、`sid`、`account_type`；SID 正文为空时，回退到 URL 的 sid 查询参数。
9. 正常情况下等待实际请求返回后才发布结果，避免在请求发送途中因关闭后端而中断打印；网络错误时同样可提取已获得参数，并显示原请求网络错误。
10. GUI 轮询结果，每 500 ms 检查一次。成功后先恢复原代理，再停止后端。
11. 用户复制或导出 JSON，在 WeChat Printer 中用“从 JSON 导入”。

## 已有抓包的导入

“粘贴已抓请求”只在本地解析 JSON。若 sid 在请求 URL，可另外粘贴 URL。这个路径无需启用代理、无需重新打印。只存储三项设备参数，不保留其他正文。

导出格式：

```json
{
  "device_sn": "YOUR_DEVICE_SN",
  "sid": "YOUR_DEVICE_SID",
  "account_type": 2
}
```

`account_type` 必须是非负 int32；0 也合法。输出中 account_type 是数字。SID 在界面默认隐藏，可由用户勾选显示。

## 文件和代码位置

| 文件 / 类 | 作用 |
| --- | --- |
| `SidTool.cs` / `MainForm` | 界面、启动停止、证书按钮、结果轮询、导入导出 |
| `SidTool.cs` / `Device` | 正文/URL 参数提取、完整性检查、JSON 导出 |
| `SidTool.cs` / `Proxy` | WinINet 设置快照、应用代理、归属检查和恢复 |
| `SidTool.cs` / `Lease` | 界面与后端 PID、创建时间、临时代理、原设置的持久化记录 |
| `SidTool.cs` / `Program.Watchdog` | 独立进程监控、异常退出恢复 |
| `SidTool.cs` / `SelfTest` | 内置提取、导出、恢复逻辑自检 |
| `capture_addon.py` | 目标请求筛选、提取、原子写结果、控制文件停机 |
| `build.ps1` | 获取官方运行时、编译 C#、组装文件、写版本和哈希 |
| `collect_licenses.py` | 从构建环境的同版本 Python 包及依赖元数据收集许可 |
| `package.ps1` | 文件清单、Windows ZIP、源码 ZIP、SHA256SUMS |
| `verify_runtime.py` | 自带运行时与本地模拟 HTTP 服务的代理集成验证 |
| `verify_watchdog.py` | 守护进程发现已退出进程且不覆盖其他代理的验证 |

## 代理与退出恢复的机制

- 使用 WinINet `InternetQueryOptionW` / `InternetSetOptionW`，选项 75（PER_CONNECTION_OPTION）。
- 快照包含 FLAGS、PROXY_SERVER、PROXY_BYPASS、AUTOCONFIG_URL；启动期间使用 FLAGS=3（DIRECT | PROXY），暂时关闭 PAC/自动检测分支，停止时恢复原值。
- 临时 bypass 为 `<local>;localhost;127.*;[::1]`。
- 只有当前 FLAGS 仍为 3 且 server 仍是本工具接入的地址时才恢复，用户或其他程序后续修改的设置不会被覆盖。
- GUI 和恢复进程通过命名互斥锁保护恢复；旧会话的 watchdog 不得恢复新会话的租约。
- PID 配合进程创建时间使用，避免误认复用 PID。
- 正常停止通过会话目录中的 `stop` 控制文件通知后端；等待约 1.8 秒仍未退出时结束后端。
- GUI 等待十分钟无结果会停止；addon 自身有十五分钟上限。
- 遇到程序崩溃、后端退出时，watchdog 尝试恢复并停止孤立后端。断电时无法运行任何恢复代码；下次打开工具会尝试恢复遗留租约。
- 原代理如果本来是另一个抓包工具，恢复意味着回到那个抓包工具，而非强制关闭所有代理。用户应确保原工具仍可用，或先自行停用它的系统代理。
- 不使用 local capture / WinDivert 模式。这台电脑此前使用该模式时出现网络中断，因此产品仅使用已成功的普通代理方式。

## 证书与本地存储

- 证书目录：`%USERPROFILE%\.mitmproxy`。与同一用户已有 mitmproxy 共用；每台电脑自行生成。发布包不附带任何本机根证书或私钥。
- “安装抓包证书”需用户主动点击并确认，使用 X509Store 将本机生成的证书加入当前用户的 Root。安装后不在退出时移除证书。
- 默认数据：`%LOCALAPPDATA%\WeChatSidTool`。
- `last-device.json` 保存最近一次三项设备信息；`sessions/<随机ID>/device.json` 保存该会话结果；`status.json` 保存不含凭据的状态；`proxy-lease.json` 仅保存代理恢复信息。
- `WECHAT_SID_HOME` 可覆盖本地数据目录，测试使用独立目录。
- `WECHAT_SID_SESSION` 由 GUI 传给后端，指定当前会话路径。
- 发布包和源码包通过真实 SID/SN 字节匹配检查，确保不包含用户设备信息；同时排除证书、私钥、抓包记录和会话目录。

## 运行时来源和构建

官方来源：`https://downloads.mitmproxy.org/12.3.1/mitmproxy-12.3.1-windows-x86_64.zip`。
只携带其中未经修改的 `mitmdump.exe`；不携带 mitmweb/mitmproxy 控制台程序，也不依赖用户当前已安装的版本。`build-info.json` 记录来源、运行时版本及下载 ZIP / exe 的 SHA-256。

构建使用 PowerShell 7。Python 仅用于开发时收集许可和运行验证。

```powershell
python -m pip install -r requirements-build.txt
./build.ps1
python ./collect_licenses.py
$exe = Join-Path $PWD 'dist/WeChat-SID-Tool-windows-x64/WeChat-SID-Tool.exe'
$report = Join-Path $PWD 'self-test.json'
Start-Process -FilePath $exe -ArgumentList @('--self-test', $report) -Wait
python ./verify_runtime.py
python ./verify_watchdog.py
./package.ps1
```

若路径含空格，运行 `--self-test` 时需按 Windows 命令行规则给报告路径加双引号。`verify_runtime.py` 可接受已解压发布目录作为第一个参数，以验证中文、空格路径。

`collect_licenses.py` 收集的是构建机同版本 mitmproxy 的依赖许可；冻结运行时中依赖的具体补丁版本可能不同，此限制已写入随包许可说明。不要将这些元数据冒称为官方二进制的精确 SBOM。

## 已完成的验证与边界

- C#：完整正文提取、URL sid 解码、account_type=0、无效字段拒绝、导出/再导入、代理归属检查、原 PAC/bypass/server/flags 的恢复逻辑、只读读取本机 WinINet 设置。
- 运行时：使用发布包内 mitmdump、隔离证书目录和本地 HTTP mock，验证无关域名/路径忽略、无效 JSON、只保存三字段、URL sid、每个请求只转发一次、控制文件优雅停机。
- watchdog：模拟已不存在的界面/后端 PID，确认结束并清理租约，且不覆盖当前其他代理。
- 从中文和空格目录解压运行验证通过。
- 本机用户实际操作过一次微信推广位打印，界面成功提取三项设备参数，并恢复了原设置。真实凭据只在用户本机数据目录，未进入源码或发布附件。
- 不检测 SID 的有效期，不承诺长期有效；HTTP 4xx/网络失败仍可能提取到参数，是否有效需在打印工具中确认。
- 不绕过微信证书固定或进程自身的代理绕行。只支持这个已确认的接口与桌面 Windows 场景；手机抓包不在界面流程内。
- 未在全新 Windows 虚拟机或不同企业代理环境中测试。异常退出恢复做了逻辑与不覆盖现有代理的进程测试，未在用户工作环境故意制造断网式破坏测试。

## 给 README agent 的约束

请把用户入门和下载入口放前面；无需完整复制这份内部实现细节。示例只使用占位值，不使用本机文件、真实设备 SN、SID、账号或带凭据截图。不要写成单文件 EXE、全平台工具、免证书抓取、无需用户打印、永久有效 SID，或声称精确审计过所有上游二进制依赖。
