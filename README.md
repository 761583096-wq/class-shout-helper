# 班级喊话助手（ClassShout）

老师在**手机浏览器**里输入文字，**班级电脑**自动用中文语音朗读，并在屏幕上显示大字。
手机和电脑**不需要在同一网络**，只要都能上网即可。

- 手机端 / 云端：网页应用（手机喊话页 + 大屏页 + 消息队列 API），已发布在豆包妙搭。
- 班级电脑端：本仓库的 `ClassShoutClient.exe`，C# / .NET Framework 4.0 / WinForms 单文件，
  面向 **Win7 专业版 + 希沃一体机**，免管理员安装、免配置运行时、中文离线语音。

## 在线地址

| 用途 | 地址 |
| --- | --- |
| 手机喊话页 | https://4muj8s7by1hbc.doubaoapps.com/app/app_17mxae36f77/ |
| 大屏兜底页（浏览器接收） | https://4muj8s7by1hbc.doubaoapps.com/app/app_17mxae36f77/board |
| API 前缀 | `https://4muj8s7by1hbc.doubaoapps.com/app/app_17mxae36f77/api/shout` |

## 快速开始

1. 手机打开"手机喊话页"，确认班级（默认 `8888` 我的班级）。
2. 班级电脑准备安装包：运行 `build.ps1` 后把 `out\ClassShoutClient.exe` 复制到 `release\ClassShout-Win7\`，
   整个文件夹拷到班级电脑，双击 **安装.bat**（当前用户安装，无需管理员）。
   仓库不放 exe 二进制，避免源码与产物不同步。
3. 首次启动确认班级码并点"测试语音"；之后手机发文字，电脑约 1 秒内上屏并朗读。

有**开关机还原**的电脑：先解冻再安装（或加入还原镜像/白名单），否则重启会删掉程序。
装好之后不用再配班级：客户端默认按**物理网卡 MAC 自动认班**，绑定关系存云端，
重启还原丢配置后会自动找回班级。

## 客户端能力

- 1.5 秒轮询云端消息，顺序排队、同消息去重、重复 1–3 遍
- 中文离线语音（`System.Speech` 主路径，`SAPI.SpVoice` 兜底）；**无中文语音时只显示大字，不用英文语音读中文**
- 置顶大字层：播完 8 秒自动隐藏，Esc / 双击关闭，F11 全屏
- 手机端远程停止播报（被停止的消息上报 `stopped`，不谎报"已播"）、调音量、调语速
- 托盘常驻、开机自启（当前用户 Run 项）、单实例
- 配置与日志在 `%LOCALAPPDATA%\ClassShout\`（`config.ini` / `client.log`）
- 网络异常自动重试并在界面提示；识别"跳登录页""TLS 失败""班级不存在"等典型错误

## 命令行

```
ClassShoutClient.exe                正常运行（托盘常驻）
ClassShoutClient.exe --demo         只演示大字界面，25 秒后退出（不联网、不朗读）
ClassShoutClient.exe --voice-test "测试文字"   只测本机中文语音
```

## 构建

Windows 自带 .NET 4 编译器即可，无需安装 Visual Studio / dotnet SDK：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

产物：`out\ClassShoutClient.exe`（客户端）、`out\ClassShoutTests.exe`（测试）。

## 测试

```
ClassShoutTests.exe           本地测试（JSON、配置、MAC、真实中文朗读与停止、播报状态机）
ClassShoutTests.exe --live    加上真实云端链路：发送→轮询→回执→停止状态→指令→MAC 绑定/认班/解绑
ClassShoutTests.exe --e2e     端到端：真实朗读 + 延迟测量 + 停止指令 + 在线状态
```

`--live` / `--e2e` 会自建临时测试班级，结束后自动删除（含消息、指令、设备绑定）。

最近一次结果：本地 + 云端 **7/7 通过**；E2E **PASS**（发送到上屏约 0.5–0.8 秒，朗读完成回执约 7.3–7.6 秒，
语音 `Microsoft Huihui Desktop`，被停止消息状态 `stopped`、`pendingCount=0`）。
安装/卸载脚本已实测（安装后程序、快捷方式、自启项齐全；卸载后全部清除）。
大字界面已截图确认。

**尚未验证**：真实 Win7 希沃一体机（TLS 1.2 补丁、中文语音、音响）、还原软件中的持久安装、手机浏览器人工点选验收。

## 云端 API（匿名，凭班级码配对）

| 接口 | 说明 |
| --- | --- |
| `GET /classes`、`POST /classes`、`DELETE /classes?code=` | 班级查询 / 新建 / 删除（级联清理） |
| `POST /send` | 发送喊话 `{classCode,text,sender,repeat}` |
| `GET /poll?classCode=&clientId=&clientType=&voice=` | 客户端轮询，返回 `messages` 与 `commands`，同时上报心跳 |
| `POST /ack` | `{classCode,clientId,messageIds,commandIds,stoppedIds}` 播完回执 / 指令回执 / 已停止上报 |
| `POST /command` | 下发指令：`stop`、`volume`、`rate` |
| `GET /history?classCode=` | 历史（`pending` / `claimed` / `played` / `stopped`） |
| `GET /status?classCode=` | 客户端在线状态、语音、待播数量 |
| `POST /device/check` `/device/bind` `/device/unbind`、`GET /devices` | MAC 自动认班与设备管理 |

消息生命周期：`pending → claimed → played`，被停止为 `stopped`；服务端 60 秒领取超时回收、15 分钟消息窗口。

## 源码结构

| 文件 | 作用 |
| --- | --- |
| `Program.cs` | STA 入口、单实例、`--demo` / `--voice-test`、开机自启 |
| `MainForm.cs` | 控制面板、轮询线程、认班、指令处理、托盘与设置 |
| `ShoutEngine.cs` | 排队、去重、重复播报、停止、回执与已停止上报 |
| `Speaker.cs` | System.Speech 主语音 + SAPI 兜底 + 无中文语音降级 |
| `ApiClient.cs` | HTTP/TLS 1.2、轮询、回执、设备认班、错误诊断 |
| `OverlayForm.cs` | 置顶大字层 |
| `DeviceIdentity.cs` | 物理网卡 MAC 获取与虚拟网卡过滤 |
| `Json.cs` / `Config.cs` | 零依赖 JSON、配置与日志 |
| `TestHarness.cs` / `E2E.cs` | 本地/云端测试与端到端实测 |
| `build.ps1` | 用系统 csc 编译，自动定位 System.Speech 程序集 |
| `release/ClassShout-Win7` | 安装/卸载脚本 + 中文使用说明（exe 由构建生成后复制进来，不进仓库） |

## 安全边界（务必阅读）

当前云端为**免登录公开访问**，以班级码作为配对凭证；设备绑定/解绑接口同样无教师鉴权。
默认班级码 `8888` 易猜测，正式使用请新建随机班级码并保密，不要广播学生敏感信息。
后续如需多班共用，应增加教师登录与接口鉴权。

## 参考的开源项目

- [zhouqingge0909/class-assistant](https://github.com/zhouqingge0909/class-assistant)：教室一体机喊话，
  参考其**按 MAC 自动认班（VOI 桌面云/重启还原场景）**、Windows 系统中文语音选择与无中文语音降级思路。
- [qitian2011/dianjiangtai](https://github.com/qitian2011/dianjiangtai)：大屏端 / 教师端分工与离线语音思路
  （其局域网 SSE 投递方式未采用，本项目走公网云端队列）。

本仓库代码为独立实现，未直接复制上述项目源码。

## 已知技术要点

- Win7 + .NET 4 需显式启用 TLS 1.2（代码已处理；系统缺补丁时仍需先补 KB3140245 等）。
- 编译 `System.Speech` 需引用 GAC 完整路径，不能用短程序集名。
- SAPI COM 的 `RunningState` 不能可靠判断朗读结束，已改用 `System.Speech` 完成事件。
- .NET 4 默认 `Expect: 100-continue` 会导致部分服务端收不到请求体，已关闭。
