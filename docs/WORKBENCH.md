# Windows 维护版工作台与验收

## 打开和使用

从托盘「Agent 工作台」、任务通知收件箱或设置中的「打开工作台」进入。在任务提醒设置中单独控制工作台入口、动画和摘要保存。隐藏入口不停止接收事件。关闭 MCP 后仍可查看既有状态和官方结束通知。勾选「本机保存后续任务摘要」只影响之后收到的内容，不清除已有数据。

官方 Hook 只能显示宿主明确提供的事件。Cursor、Codex 的命令行任务也可能产生结束通知。Gemini / Antigravity 只采用现有解析器能确认的桌面结束事件。等待和运行需要主动上报。没有可靠标识时允许出现两条独立记录。

## 可直接粘贴到客户端的规则

在需要的客户端连接鱼鱼 MCP 后，选择相应段落使用。每个独立任务使用新的 ID，后续状态复用同一个 ID。请勿发送密钥、对话全文或文件正文。仅在宿主明确提供时传入真实 session_id 和 turn_id，不猜测、不读取日志。

### Codex

> 开始实际任务时调用 report_task_status，source 填 Codex，task_id 使用本任务的唯一标识，title 简述任务，status 填 running。需要用户回复才能继续时上报 waiting_user，继续后上报 running。成功交付上报 completed，确定失败上报 failed。执行超过 30 分钟时在进展节点更新 running。每次均传相同来源、任务 ID 和标题。有明确项目可传 project。已上报结束时不用再调用 notify_task。

### Cursor

> 每次执行新任务时调用 report_task_status，传 source 为 Cursor、唯一 task_id、简短 title 和 status 为 running。等待用户决策报 waiting_user，后续进展报 running，实际完成报 completed，失败报 failed，取消报 cancelled。每次携带同一来源、任务 ID 与标题，避免额外调用 notify_task。

### Gemini / Antigravity

> 用 report_task_status 上报任务，source 固定 Gemini，传唯一 task_id 和简短 title。开始与继续时 status 为 running，等待用户时为 waiting_user。确认完成报 completed，失败报 failed，已结束但结果不明报 ended。后续上报复用来源、任务 ID 与标题。不要重复发送 notify_task。

## 状态、关联和存储

- 活跃任务按来源和任务 ID 区分。运行超过 30 分钟无更新、重启后原先未结束的任务均显示未知。工作台每 15 秒检查超时。等待确认优先于其他动画，工作动作间隔至少两分钟。直接交互、隐藏、提线木偶模式下不抢占。
- 仅当来源、会话和轮次匹配且可以唯一确定任务时合并官方 Hook 和上报。共享轮次的多个活跃任务保留独立，结束记录不会按标题猜测匹配。
- 本机目录为 `%LOCALAPPDATA%/BigBlueFish/task-notices`。活跃任务在 `agent-active.json`，结束状态复用 `notices.json` 的最近 500 条历史。历史淘汰后无法凭已淘汰记录识别旧任务，请勿复用任务 ID。默认不保存 message，标题和项目名仍会落盘。工作台没有执行命令或自动审批功能。
- 待办另存在 `%LOCALAPPDATA%/BigBlueFish/todos`。当主文件和所有副本均无法校验时先复制整个目录，再检查权限或从有效历史副本恢复，重启后核对内容。

## 本地验证

在仓库根目录运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File code/test.ps1 -Fast`。测试会构建桥接程序，隔离的 WPF 用例不依赖正在运行的桌宠实例。

真实 Codex 客户端测试使用安装好的 Codex CLI 和独立的 CODEX_HOME。只调用 app-server 的工具接口，不发起模型轮次。先执行快速测试，再运行以下 PowerShell 命令。

```powershell
Set-Location code
$sdk = Join-Path $env:LOCALAPPDATA 'BigBlueFish-dev/dotnet/dotnet.exe'
& $sdk build tests/RunnerVerification -c Release -p:CompanionInputMode=Ocr -p:Platform=x64 "-p:OutputPath=$PWD/.verification/workbench/"
python tests/VerifyCodexWorkbench.py
```

实机复验时使用测试数据，分别检查双屏不同缩放比例下的拖动和吸附、快捷键解除穿透、休眠与全屏恢复、覆盖安装后的旧配置，以及三家客户端实际发出的结束事件。安装包、远程分支与线上版本需独立核对。

## 2026-12-14 本机验收记录

| 范围 | 已验证 |
|---|---|
| 1.1.1 | 旧实现恢复后首次写入破坏备份的回归用例先失败，修复后通过。快速测试通过，待办 266 项，Hook 117 项。 |
| 1.2.0 | 快速测试通过，待办 276 项，隔离 WPF 15 项。提前、到期、稍后提醒、重启去重、改期、完成取消与跨天使用模拟时钟。 |
| 1.3.0 | 快速测试通过。后续增补用例单独复测，待办 281 项，WPF 26 项，桌面 Hook 与任务状态 130 项，MCP 协议 69 项。包含 50 张批量重排、写入失败回滚、时区切换、共享轮次不误合并、快捷键注册和消息处理、贴边初始绘制、关闭摘要保留任务。 |
| Codex | 本机 codex-cli 0.177.4 app-server 经独立管道、MCP 桥和 WPF 实际处理程序完成 6 次上报。覆盖两个任务并行、等待、失败、成功和拒绝迟到的运行事件。未启动模型或配置真实用户会话。 |
| 编译 | Windows x64 OCR 标准版及 Safe、Linux x64 标准版在 Windows 上编译通过。Linux 未执行图形界面。 |

仅验证本地代码和构建。当前有运行中的桌宠，隔离测试没有退出或更新它。只有一台 1920×1080 显示器，尚未实测多屏混合 DPI、真实鼠标拖动、物理全屏和系统休眠、覆盖安装、三家宿主的真实结束 Hook 及 Cursor / Gemini 主动上报。未生成或发布安装包。

## 新建只读任务

工作台工具栏有「新建任务」，第一版只提供 Codex。选择项目目录，填写任务原文，先查看将发送的目录、原文和限制。只有点「确认启动」才会启动；返回修改不会启动。连接是单独的长连接 app-server，不复用额度查询的短连接。thread 和这一轮都使用只读沙箱，Codex 只出计划。若 Codex 请求批准改文件或执行，工作台显示该请求，默认不放行写入。可以追加说明或停止。控制会话保存在 `%LOCALAPPDATA%/BigBlueFish/task-notices/agent-control.json`，不写入 `agent-active.json`。重启后原先运行中或等待确认的控制任务显示为状态未知，不假装还在运行，也不承诺用 thread ID 恢复。
