# 蓝色大肥鱼 1.0.0 MCP 接入参考

本文面向连接蓝色大肥鱼的桌面 Agent 与客户端开发者，说明当前实现的参数、返回值、调度关系、权限和错误处理。程序完整行为见[当前功能规格](AGENT_FUNCTIONAL_SPEC.md)。接口名称、设置名称和动作名称均区分大小写。工具的 `inputSchema` 同时向客户端提供字段类型与范围。

## 连接与权限

使用标准版，在设置的“Agent 与 MCP”中开启“开启 MCP 接口”，阅读并确认告知，再点击“复制 MCP 连接配置”。无MCP版没有 MCP 控制代码、桥接程序或设置入口。内置模型可以关闭或尚未安装，MCP 本身仍可工作。

Windows 配置示例中的路径应替换成实际安装路径；设置按钮复制的配置已经包含正确绝对路径：

```json
{
  "mcpServers": {
    "big-blue-fish": {
      "command": "C:\\Program Files\\蓝色大肥鱼\\BigBlueFish.Mcp.exe",
      "args": []
    }
  }
}
```

Linux 的 `command` 为 `/opt/bigbluefish/BigBlueFish.Mcp`，`args` 同样为空数组。`mcpServers` 是常见宿主配置形式，各 Agent 的配置入口和外层格式由宿主决定。这里填写的是进程路径，不是 HTTP URL；没有可填写的 HTTP 端口。

连接链路为“Agent — stdio 桥接程序 — 同一用户的本机命名管道 — 已运行的桌宠”。桥接程序不会自行启动桌宠，也不会替用户开启 MCP；等待本机服务约5秒后连接失败，提示写到 stderr，并以非零状态退出。stdout 只用于协议数据。请让桥接程序与桌宠在同一操作系统用户身份下运行。默认管道由用户主目录派生，不按安装目录隔离；同一用户安装多份程序不意味着能够同时获得多个互相隔离的鱼鱼控制端。

客户端完成 `initialize` 并发送 `notifications/initialized` 后，设置中的连接数才计入该客户端。仅启动桥接进程或建立管道不算初始化完成。客户端可协商 `2025-03-26` 或 `2025-11-25`；请求其他版本时服务器返回其支持的 `2025-11-25`，客户端须确认自己能接受返回版本。支持工具、日志、资源读取与订阅；不提供 prompts、sampling、roots、HTTP/SSE 传输或工具流式进度。

MCP 开启期间，连接者可以取得屏幕截图、读取和修改允许的设置、控制文字和动作，以及接收交互与输入事件。这些权限是整个接口的权限，不按客户端或工具分别授权。`ForegroundEnabled=false` 只停止内置模型的自主读屏，**不会禁止 MCP 截图**；`ModelEnabled=false` 或离电暂停也不会禁止外部 `say`。连接者可能把获得的资料发给自己的云端服务或保存到自己的记录中。用户关闭 MCP 后所有连接终止；客户端不能通过工具更改这个开关。

## 请求与返回值约定

通常由客户端 SDK 负责 JSON-RPC 封装。下文的调用示例采用 `tools/call` 的 `params` 对象：

```json
{"name":"update_settings","arguments":{"settings":{"AnimationIntervalSeconds":60}}}
```

基础九个工具为 `get_settings`、`update_settings`、`list_actions`、`capture_foreground`、`capture_screen`、`play_action`、`interrupt_action`、`say`、`say_next`。Windows 标准版另有 `notify_task`、`ask_user` 以及待办便签工具 `add_todo`、`update_todo`、`list_todos`、`complete_todo`，以及 `report_task_status`，共 16 个；Linux 仍发布基础 9 个。无参数工具传 `{}`。不要添加未定义的参数。

普通工具数据在 `result.content[0].text` 内，是一个 **JSON 字符串**。SDK 提供文本内容块后，还需要对该文本做一次 JSON 解析。当前工具不返回 `structuredContent`，也没有 `outputSchema`。截图工具额外返回标准 `image` 内容块，详情见截图一节。

工具执行失败通常返回 `result.isError=true` 和可读的文本错误。不能只看 JSON-RPC 收到了 `result` 就认定成功；也不能把“已入队”“已提交显示”当成动作完成或用户已读。状态读取是读取时的快照，不是完成事件。

## 读取设置和状态：get_settings

返回两个对象：`settings` 与 `state`。`settings` 包含持久化字段及系统开机启动设置，允许修改的内容见下一节；`state` 只能读取，不可放入修改补丁。

| state 字段 | 含义 |
| --- | --- |
| visible | 当前角色窗口是否显示 |
| hiddenByUser | 是否被用户主动隐藏 |
| fullscreenHidden | 是否由全屏自动隐藏 |
| action | 当前动作的精确名称 |
| animationPhase | 内部播放阶段，如 Startup、Idle、Event、Click、Drag、External、PuppetIdle；Windows 与 Linux 的阶段名称不保证全部相同 |
| queuedActions | 尚未取出的外部动作队列；不包含当前已经播放的动作 |
| queuedSpeech | 唯一一条待说原文；没有时为 null |
| connections | 完成初始化且未关闭的客户端数量 |
| inputOpen | 双击输入窗口当前是否显示 |
| inputAvailable | MCP 和双击开关开启且至少有一个初始化完成的连接 |
| modelAvailable | 本地模型文件是否可用；不是推理服务已加载或健康检查通过的保证 |
| modelBusy | 本地模型是否处于任务占用状态 |
| modelStatus | 给用户看的模型状态文字，不是固定枚举，不宜用完整句子匹配业务状态 |

`visible=false` 不代表 MCP 断开。隐藏状态下仍可读取状态和请求截图，但文字、动作回执不保证用户此刻能看到角色。`inputAvailable=true` 也不代表输入窗口已经打开，或客户端一定会自动启动一次模型回复。

## 修改设置：update_settings

`arguments.settings` 必须是对象。只提供要修改的字段，省略字段保留原值。名称和类型必须精确匹配，布尔不能用字符串 `"true"`，数值不能用字符串 `"60"`，整数不能使用小数。`McpEnabled` 可读但不可写；未知设置字段会被拒绝。

| 字段 | 类型及范围 | 效果与注意事项 |
| --- | --- | --- |
| ModelEnabled | boolean | 控制内置模型；外部文字不受此开关限制 |
| GpuEnabled | boolean | 本地推理 GPU 开关；切换可能停止模型并按新设置重新加载 |
| PublicInfo | boolean | 内置天气和科技新闻开关 |
| ForegroundEnabled | boolean | 内置模型自主读屏开关；不是 MCP 截图权限 |
| StopModelOnBattery | boolean | 离电暂停并卸载内置模型；不限制外部文字和截图 |
| HideOnFullscreen | boolean | 外部全屏自动隐藏；关闭后可恢复仅由此条件隐藏的角色 |
| CheckUpdatesOnStartup | boolean | 启动时检查更新 |
| WeatherRegionCode | string | 内置地区表中存在的县区代码，例如 `"340104"`；省、市代码或地区名称不能代替县区代码 |
| Scale | number，0.5–2.0 | 角色尺寸倍率；`1` 为100% |
| BubbleScale | number，0.5–2.0 | 气泡独立尺寸倍率，不改变角色尺寸 |
| SpeechMinMinutes | integer，枚举 `2,3,5,10,15,20` | 分别选择2–3、3–5、5–8、10–16、15–23、20–30分钟区间；不是任意分钟数，也不是固定间隔 |
| BubbleDurationIndex | integer，0–7 | 索引依次代表5秒、10秒、15秒、30秒、1分钟、2分钟、3分钟、直到下一句 |
| AnimationIntervalSeconds | integer，30–300 | 普通随机动作事件间隔，单位秒，默认40；不是动画帧率、播放速度或说话间隔，正常切换等当前片段播完；提线木偶模式暂停此调度 |
| BreakfastHour | integer，0–23 | 系统本地时间的早餐小时 |
| LunchHour | integer，0–23 | 系统本地时间的午餐小时 |
| DinnerHour | integer，0–23 | 系统本地时间的晚餐小时 |
| Left、Top | number或null，数值在−1,000,000至1,000,000之间 | 窗口左上坐标；Windows 为逻辑坐标，Linux 为屏幕像素并截取整数。最终位置受可见身体与屏幕工作区约束。null不主动移动到默认位置，保存时仍记下实际位置 |
| LastBrushDate | 有效日期字符串 `yyyy-MM-dd` 或null | 每日刷牙动作去重日期。修改会影响当天是否再次触发，通常无需修改 |
| StartupEnabled | boolean | 当前用户系统开机启动设置，不在 preferences.json 中 |
| PuppetMode | boolean | 每次从false切为true都等待用户在桌面确认；断开不自动关闭，详见提线木偶一节 |
| McpChatEnabled | boolean | 双击输入开关；仍须至少一个真实连接才打开输入框 |

气泡驻留时间通常从完整吐字结束计时；修改驻留设置时，已经显示的气泡会按新设置重排驻留时间。餐时、日期按桌宠所在电脑的本地时间解释，不由 Agent 的时区解释。数值必须有限，不能用 NaN 或 Infinity。

修改前先验证整个补丁。字段、类型、范围、日期或地区无效时，不应用同一补丁中的其他字段；若开启提线木偶的确认被取消，整个补丁也不应用。成功返回完整 `settings`，读取返回值或再次调用 `get_settings` 确认最终值，不假定坐标、整数位置和控件显示一定与输入字面值完全相同。

这不是跨进程的数据库事务。操作系统开机启动写入、文件保存或窗口操作失败时，不承诺回滚已经执行的副作用；客户端取消或超时也不等于操作从未发生。Windows 保存设置失败可能保留已生效的内存值，因此返回成功不代表任何环境下都能保证磁盘写入。错误或超时后先读回实际状态，再决定是否重试。

普通修改不会打开、关闭、恢复或激活设置窗口；已有窗口原地刷新，保留页面、滚动位置、位置和窗口状态。开启提线木偶的告知窗口仍会显示并等待用户确认，等待期间不会禁用角色或气泡，主人仍可拖动鱼鱼；也可以切到其他应用。关闭告知窗口或点取消等同不接受，不会自动替用户确认。

Windows 主要根据相关字段取消或重配模型任务、重排说话或动作等待时间。Linux 当前每次应用设置都会停止本地模型任务、重排说话与事件等待时间，随后按设置恢复预加载。即使传入空 `settings:{}`，也会走应用设置流程。不要把它当心跳，不要高频写入与现值相同的设置。

## 动作控制

`list_actions` 返回数组，每项含 `action`、`pool`、`weight`、`duration_seconds`。当前共有114个动作，调用时从列表复制完整名称，例如：

```json
{"name":"play_action","arguments":{"action":"轻快摇摆舞"}}
```

```json
{"name":"interrupt_action","arguments":{"action":"蓝鲸现世"}}
```

`action` 不能为空或全为空白，最多200个 UTF-16 单元，精确匹配动作 Id；不接受翻译名、简称、索引或本地文件路径。`pool` 和 `weight` 描述内置自主选择规则，不限制外部调用；标为 Disabled 的素材也可以由外部指定。睡觉的开始、循环和起床三段不会自动衔接，需要外部自行按顺序排队或分别指定。动作工具不能增加、删除或重设随机池权重，也不能上传新动作文件。

`duration_seconds` 是当前返回的名义时长：Greeting 为约6.67秒，其余为10秒。它不读取每个视频的真实帧数，不应当作完成信号。外部直接指定 Drag 分类动作时也不是鼠标拖动阶段的自动裁片；播放动作本身不会抓住角色或令其沿内置移动路线移动。

`play_action` 把动作加入最多100项的先进先出队列，重复项保留。当前片段结束、没有拖动且角色未隐藏时，优先取出下一条外部动作。隐藏会暂停播放，拖动也可能推迟队列。普通点击、立即动作、关闭程序等仍可打断安排；需要完全外部控制时使用提线木偶模式。Windows 播放器未就绪时拒绝动作请求；Linux 当前没有相同的就绪检查，成功回执也不能代替观察实际播放状态。

`interrupt_action` 清空尚未播放的外部动作队列、取消当前内置移动安排，并立即发起指定动作的播放。它不自动显示被隐藏的角色。隐藏状态下调度仍可能暂停或延迟可见效果。动作结束后，提线木偶模式回到固定待机；普通模式恢复普通调度。

两个动作工具返回 `{action,started,queued}`。`queued` 是尚在队列内的数量。`interrupt_action` 的 `started=true` 表示已发起播放；`play_action` 通常是false，但 Windows 在同名外部动作已经播放时也可能返回true，不能据此推断这一次新排队项已开始。当前没有逐项队列编号、播放完成通知或外部动作取消专用工具。可用 `get_settings` 查看当前动作与队列；单次动作可能发生在两次轮询之间。

单纯断开 MCP 客户端不会清除服务器中的外部队列。关闭 MCP 或退出桌宠会清除队列。多个客户端共享同一个队列，无独占锁、优先客户端或重试去重；超时后盲目重发 `play_action` 可能排入重复动作。

## 外部文字

```json
{"name":"say","arguments":{"text":"主人，鱼鱼来给你加油啦~"}}
```

```json
{"name":"say_next","arguments":{"text":"主人，忙完这一小段就休息一下呀~"}}
```

`text` 是连接者指定的原文，不让内置模型续写、改写或生成。不能是空字符串或全为空白，运行时上限为4000个 UTF-16 单元；多数汉字占一个单元，常见 emoji 可能占两个或更多。JSON Schema 的字符计数与 UTF-16 计数可能不同，含大量 emoji 时应按运行时上限控制。文本不是语音播放、Markdown 或 HTML；换行与标点保留。

`say` 取消当前本地生成并替换现有气泡，按约每秒28个组合字符逐字显示。无模型、关闭内置模型或离电暂停时仍可使用。它不会自动恢复用户隐藏或全屏隐藏的角色；`displayed=true` 表示进入显示流程，不是吐字完成或用户已读的回执。气泡按当前尺寸、位置和驻留设置显示，极长文本不等于窗口必然能在屏幕中完整容纳。普通模式之后的自主说话仍可能覆盖外部文字。

`say_next` 只有一个待说槽位，新调用覆盖旧调用。`pending=true` 仅说明已写入槽位，不是定时到某一秒的承诺。到期后要求角色可见、没有拖动、未打开设置或模型安装窗口、没有退出、不是提线木偶模式，并且系统键鼠空闲处于8–600秒区间；空闲条件不满足时会把检查延后30秒。已有外部原文不要求本地模型存在、启用或供电允许。满足节奏时消费一次，再重新抽取下一次说话等待时间。

提线木偶模式暂停 `say_next` 的普通节奏，关闭该模式后才可能消费。吐字测试不消费槽位；`say` 不清除槽位；客户端单纯断开也不清除。关闭 MCP 或退出应用会清除待说内容。文本槽位、当前气泡与动作队列相互独立，没有把“指定动作+指定文字”作为一个原子操作的接口。

## 提线木偶模式

```json
{"name":"update_settings","arguments":{"settings":{"PuppetMode":true}}}
```

从关闭切到开启需要主人在真实桌面确认告知。客户端应允许这个请求等待用户操作；不要自动代替主人点击确认，也不要因尚未收到结果而重复请求开启。确认期间其他已连接客户端仍可读取状态或发送其他命令。已有确认尚未处理时，再请求需要确认的操作会返回错误。

生效后停止内置推理与预加载，不自主显示普通文字、天气、吐字测试、欢迎词或告别词，两个菜单中的天气与吐字测试置灰。角色固定循环“待机呼吸休闲”，不按日期、饭点、季节、点击或普通事件间隔自动换动作。鼠标仍可拖动角色、发出交互事件，拖动本身不切换悬空动作，也不在松手时重置外部动作。

外部动作和 `say` 照常有效；队列播完后回到固定待机。客户端退出或桥接进程关闭后模式保持，鱼鱼不会自行恢复自主功能。显式设置 `PuppetMode=false` 或由用户关闭 MCP 才恢复普通调度；模式内退出程序不自动插入行礼或告别。设置会保存，重新启动时若 MCP 和模式均仍开启，就直接按提线木偶行为启动。

## 截图

```json
{"name":"capture_foreground","arguments":{"max_dimension":1280}}
```

```json
{"name":"capture_screen","arguments":{"max_dimension":4096}}
```

`max_dimension` 为可选整数256–16384，前台默认2560，全屏默认4096。它限制输出图像最长边，保持宽高比，只缩小、不把小图放大；不是先把原始截图限制到这一尺寸再采集。Windows 缩放尺寸取整与 Linux 的取整方式可有一像素差异。

`capture_foreground` 按桌宠已有规则选择当前有效外部窗口。Windows 排除自身、最小化、不可见、被系统 cloaked 的窗口以及任务栏、通知区等；自身窗口或菜单占据前台时可使用最近仍有效的外部窗口，再尝试桌面。当前前台句柄为空时也可能直接失败。窗口可能在目标选择和像素采集之间变化，因此辅助标题与图像不构成原子快照。

Windows 优先用窗口渲染，失败后使用该区域的屏幕复制；后者可能包含遮挡窗口。桌面 Shell 捕获裁到当前鼠标所在显示器，**不等于多显示器全桌面**。Windows 前台捕获拒绝小于32像素的区域，以及底层窗口宽或高超过12000像素的情况。窗口渲染在某些应用中可能返回黑色或缺失内容；成功生成 PNG 不自动证明正文正确。

`capture_screen` 在 Windows 捕获所有显示器组成的虚拟桌面，可能包含鱼鱼、气泡、菜单和其他可见窗口，以及显示器之间的空隙。原始区域无效或超过150,000,000像素时失败；设置较小的 `max_dimension` 不会绕过原始区域限制。锁屏、安全桌面、受保护的视频或权限受限窗口可能失败或产生不完整内容，不能把工具成功当作屏幕内容识别成功。

Linux X11 使用当前根窗口和 Composite，前台目标排除自身与最小化等无效窗口；有效旧外部窗口可作回退。应用截图取可见屏幕范围内的客户端区域，通常不包含窗口管理器装饰；桌面和全屏读取 X11 根窗口。范围无效、超过150,000,000像素或桌面像素格式不受支持时失败。X11 根窗口的范围由桌面服务器配置决定。

Wayland 通过桌面 Screenshot Portal 请求。前台要求门户版本至少3且支持 Active Window 目标，否则报错；全屏范围及授权由门户实际返回决定，旧门户不能保证与 Windows 虚拟桌面完全同义。门户可能弹授权提示，用户可以取消；等待授权有约100秒限制。截图辅助 identity 仍可能来自 X11/XWayland 信息，不应拿它替代门户图像来判断前台。代码读取门户提供的本机临时图像并尝试删除，异常退出或失败路径不保证临时文件一定清理。Wayland 不能被描述为与已验证的 X11 截图效果完全相同。

返回 `content[0]` 为文本 JSON，字段为 `target`、`identity`、`Width`、`Height`、`capturedAt`，其中尺寸首字母大写；`content[1]` 为 `{type:"image",mimeType:"image/png",data:"..."}`。`data` 是不带 data-URL 前缀的 base64 PNG。`capturedAt` 在编码返回附近生成，不是精确的曝光时间。工具只返回图像和辅助身份，不替 Agent 做 OCR 或总结。

截图不要求 `ForegroundEnabled`、`PublicInfo` 或 `ModelEnabled` 开启，提线木偶模式也不禁止截图；MCP 的用户授权是这里的入口。程序没有持续推送屏幕流，只有收到截图命令才返回该次图像。

## 点击、拖动与双击输入事件

事件通过标准日志通知推送：

```json
{
  "jsonrpc":"2.0",
  "method":"notifications/message",
  "params":{
    "level":"info",
    "logger":"bigbluefish.interaction",
    "data":{
      "sequence":12,
      "time":"2026-10-17T12:00:00+00:00",
      "kind":"user_message",
      "detail":{"text":"鱼鱼，今天想做什么呀？"}
    }
  }
}
```

| kind | detail 与语义 |
| --- | --- |
| click | `button` 为left或right；双击识别路径可能附 `count:2`，普通点击不保证有count；附当前角色位置 |
| drag_start | 开始超过拖动阈值，附当时位置 |
| drag_end | 拖动结束位置及 `cancelled`；鼠标捕获丢失等路径可能标为true |
| user_message | `text` 为输入框提交的原文 |

Windows 位置字段是 `Left`、`Top`，Linux 为 `X`、`Y`；它们描述角色窗口位置，不是鼠标坐标。Windows 使用逻辑单位，Linux 使用屏幕像素。不是每一帧拖动都推送事件，主要发送开始和结束。双击可能同时出现普通click与带count的click，不保证一个双击只有一条通知，也不应把两个click无条件当成两次完整对话请求。

默认日志门槛为info。`logging/setLevel` 支持 debug、info、notice、warning、error、critical、alert、emergency。设置为notice或更高会过滤这些info交互日志；这不代表连接断开。希望自动接收交互的宿主应保留info日志，并处理 `bigbluefish.interaction`，不要只显示工具返回文本。

同一事件也进入 `bigbluefish://interactions` 资源的内存环形队列，最多保留最近128条。使用 `resources/list` 发现资源；`resources/read` 返回 `contents[0].text` 中的 JSON 数组；`resources/subscribe` 后的新事件触发 `notifications/resources/updated`，客户端再读取资源。订阅不是把完整事件放进更新通知，也不会立即补推历史；可在订阅后主动读一次。`resources/unsubscribe` 取消资源更新通知，不停止默认日志推送。

日志与资源是同一事件的两种获取方式，应按 `sequence` 去重。序号在本次服务实例内递增，服务关闭重开会重新开始；不要跨服务实例仅用同一个sequence判重。资源是共享队列，不是每客户端消费队列；读取不会删除事件。超过128条的旧事件会被覆盖，没有持久化重放、业务确认回执或断线期间不丢消息的保证。即使暂时没有客户端，接口开启时的交互仍可能进入这128条内存队列。

在设置中开启“双击与鱼鱼对话”，且至少一个客户端完成初始化时，双击角色打开贴在鱼鱼身边的紧凑输入框，没有标题栏或任务栏按钮；输入框随角色移动，隐藏角色时同步隐藏。空输入框显示灰字“通过鱼鱼和已连接的Agent说话”，输入后灰字消失。支持多行和最多4000个 UTF-16 单元，Enter换行，点击发送或Ctrl+Enter提交，Esc或关闭按钮收起；全为空白不能发送。发送成功仅表示提交给当前服务连接通道，没有“Agent已接收、已理解或已回复”的回执。发送后清空输入，Agent需自行处理 `user_message.detail.text`，再调用 `say` 等工具回复。

最后一个客户端断开时，发送按钮会在界面刷新后置灰，未发送草稿保留；发送动作本身也重新检查连接。重新连接可继续发送。关闭 MCP、关闭双击开关或退出程序会关闭输入窗口，不保存未发送草稿。单纯断开不会自动关输入框，也不会恢复自主行为。

**收到通知不等于宿主自动启动一次大模型推理。** MCP 定义消息传输，Agent 宿主决定怎样把日志、资源和用户输入接入自己的任务。只会调用工具、忽略通知的宿主，可以控制鱼鱼，但不会因此自动回复输入框。大肥鱼不会直接读写微信或QQ，也没有发送聊天消息、配置云端模型API或编辑自定义系统提示词的工具；这些扩展逻辑由接入端自行提供。

## 并发、取消、断开和失败恢复

所有客户端共享当前设置、模式、动作队列、待说槽位和事件资源，没有独占接管权。普通修改在桌面线程应用；需要用户确认或截图等异步操作期间，其他请求仍可进入。请求与确认可能交错，最后实际应用的值决定结果，不提供基于版本号的比较更新。响应可与通知穿插，多个请求的返回顺序不保证与发送顺序相同；用 JSON-RPC id 匹配，不要读取“下一行”就当成本次响应。

`notifications/cancelled` 按requestId取消仍在执行的请求；等待用户确认时可关闭确认框，截图在可取消点检查取消。取消不能撤销已经显示的文字、已入队动作、已经拍到的屏幕或已应用的设置。Windows 底层同步截图不能保证立刻中断。没有为所有工具设置统一的业务超时，客户端应区分等待用户、等待截图授权和连接失败。

关闭桥接stdin、桌宠退出、用户关闭MCP或管道断开会结束连接。桥接程序不自动重连；由宿主重新启动连接。单纯客户端断开时，服务器和提线木偶模式可以继续存在，动作队列及待说文字不自动清空；关闭MCP或桌宠退出则清除内存队列和待说内容。已保存的设置继续保留，当前气泡按原有显示生命周期结束，不承诺关闭MCP瞬间清掉已经显示的每个字。

协议采用UTF-8、每行一个JSON-RPC对象，不使用Content-Length头或JSON批处理数组。单个输入行最大1,048,576个 UTF-16 单元；响应与通知的每连接输出队列上限128条，队列塞满或写入约10秒不能完成时断开慢客户端。客户端应持续读取stdout；只写请求不读通知可能导致断线。单次截图的数据量不受输入行上限约束，但仍受图像尺寸和输出阻塞限制。

| 情况 | 当前返回或处理 | 接入端处理 |
| --- | --- | --- |
| JSON无法解析 | JSON-RPC error `-32700` | 修正封装；不要原样循环重试 |
| 不是有效请求对象、重复活动id | `-32600` | 使用对象请求与不同活动id |
| 初始化前调用需初始化的方法 | `-32002` | 完成握手及initialized通知 |
| 未实现的协议方法 | `-32601` | 只使用已公布能力 |
| 未知资源、日志级别等 | `-32602` | 检查参数和资源URI |
| 未知工具、设置无效、动作不存在、队列已满、截图失败等 | 工具 `isError:true`，文本说明原因 | 按错误类型处理，不把result当成功 |
| 请求取消或用户拒绝确认 | 工具错误，当前通常为“操作已取消。” | 不自动代替用户重试确认；读回状态 |
| 连接失败或断开 | 桥接stderr提示、流结束或读取异常 | 检查标准版、开关、同一用户与进程，再重新握手 |

工具错误文本不是稳定的错误码枚举，某些类型错误直接包含JSON反序列化信息。不要用中文完整句子做唯一判断，也不要宣称当前实现会对所有畸形请求维持连接；严重封装错误可能导致会话终止。客户端应保持合法JSON对象、正确类型和有限大小。

推荐接入顺序：连接并握手，获取设置与动作列表，按需选择模式，开始持续处理日志或资源事件，再发送控制命令。断线重连后重新读取状态，确认模式、队列和待说内容，按当前服务实例处理sequence，再继续工作。轮询使用读取工具，不用设置写入当轮询；对入队或有副作用的命令，超时后先核对状态。

## 实现入口与协议参考

共享工具定义与范围在 [ControlTools.cs](../code/BigBlueFish.Control/ControlTools.cs)，协议、通知和资源在 [ControlServer.cs](../code/BigBlueFish.Control/ControlServer.cs)，桥接入口在 [Program.cs](../code/BigBlueFish.Mcp/Program.cs)。平台执行器分别为 [Windows CompanionMcp.cs](../code/BigBlueFish.Windows/Companion/CompanionMcp.cs) 与 [Linux LinuxMcp.cs](../code/BigBlueFish.Linux/LinuxMcp.cs)。

标准消息形式参考 MCP 官方的[工具](https://modelcontextprotocol.io/specification/2025-11-25/server/tools)、[日志](https://modelcontextprotocol.io/specification/2025-11-25/server/utilities/logging)和[资源](https://modelcontextprotocol.io/specification/2025-11-25/server/resources)规格。本文的平台限制、调度与状态字段以本项目当前实现为准。

## Windows 基础监工（2026-10-27）

### Windows 工作台状态上报

`report_task_status` 必须提供 `source`（最多 60 字符）、`task_id`（160）、`title`（120）以及 `status`。可选字段为 `project`（120）、`message`（2000）、`session_id` 和 `turn_id`（各 160）。来源大小写不敏感，任务 ID 区分大小写。有效状态为 running、waiting_user、completed、failed、cancelled、interrupted、ended、unknown。返回 accepted、task_id、status。重复结束或迟到的运行上报返回 accepted=false 和已有状态。上报不会批准任何操作。

```json
{"name":"report_task_status","arguments":{"source":"Codex","task_id":"fish-review-01","title":"验证提醒","project":"鱼鱼","status":"running"}}
```

参考[客户端规则和验证步骤](WORKBENCH.md)。此工具仅在 Windows 标准版工作台工具列表中提供。

### 原有通知与提问

第一版依赖 Agent 主动调用 notify_task / ask_user，不拦截宿主原生审批。Windows 现已通过官方钩子自动提醒任务结束：Gemini / Antigravity 只提醒已确认的桌面任务循环结束（完全空闲且路径可区分桌面与命令行）；Cursor 和 Codex 在官方钩子报任务结束时也会提醒，即使还不能区分桌面与命令行，因此命令行任务也可能弹出。这些提醒和 MCP notify_task 共用任务通知收件箱与左上角覆盖层。点卡片将其收起并标为已读，收件箱仍保留记录。不会观察命令行输出、日志或界面。Linux 仍不自动监测原生任务。无需 DSH，无需内置模型，不额外调用模型。连接两边 MCP 后，可在各自 Agent 规则中约定：真正完成或失败时仍可调用 notify_task；有需要用户决定或填写的问题时调用 ask_user 并等待实际结果。

```json
{"name":"notify_task","arguments":{"title":"蓝色大肥鱼 · 聊天界面","message":"修改和相关测试已完成，请查看交付结果。","status":"completed"}}
```

status 仅 completed / failed；title 1–120 字符，message 1–2000。历史工具名为「任务」，项目取 title，状态为「已完成」或「未能完成」。任务通知已启用且未静音时，请求显示左上角卡片和 Windows 托盘气球。可选 source、task_id、session_id、turn_id。跨渠道合并要求来源一致且会话与轮次都相同。重复请求不再弹卡，返回 accepted=false。message 默认只用于气球，用户开启本机保存后续任务摘要后也在详情显示，气球标题和正文受系统长度限制。accepted=true,userRead=false 表示已存入收件箱，初始状态为未读。MCP 任务通知开关关闭或历史写入失败时返回 accepted=false。静音期间仍可写入未读通知。

```json
{"name":"ask_user","arguments":{"title":"聊天界面 · 需要你决定","question":"发送按钮放在哪里？","options":["右下角","输入框右侧"],"timeout_seconds":300}}
```

title 1–120 字符，question 1–4000。options 可省略，最多 8 项，每项 1–200 字符，不允许重复；没有默认选中。用户可单选、填写自由文本，或同时提交选项与补充文字。单次仅显示一个问题，其他请求收到忙碌错误；不自动选择，不代替宿主原生的工具审批。

返回 JSON 字符串示例：`{"status":"submitted","selectedIndex":0,"selectedLabel":"右下角","text":"补充要求"}`。索引从 0 开始；纯填写时选项字段为 null。答案原文仅通过本次工具响应回给调用者，不发入广播交互资源、不写入鱼鱼长期记忆。宿主自身可能保留工具响应，敏感凭据不要在此填写。

关闭/取消返回 status=cancelled；等待超过时限返回 expired，都没有选项和回答，不能当作批准。时限默认 300 秒，可指定 15–600；宿主自身的工具超时可能更短，需要按宿主配置。MCP 请求取消或连接断开会关闭窗口，不能保证用户来得及回答；超时后不要自动重试或继续执行。关闭 MCP、退出或手动隐藏鱼鱼时也关闭问题。普通自由输入广播的 user_message 不具备这种请求关联能力，不应用来替代 ask_user 的响应。

进程重启不会恢复待回答的问题；尚未接入全局任务收件箱与运行时事件连接器。多阶段协作见 [Agent 待办](AGENT_TODO.md)。

## Windows 待办便签（一期）

Windows 1.2.0 的 `add_todo` 和 `update_todo` 可传 `reminder_enabled`（布尔值）与 `advance_minutes`（0、10、30、60）。0 仅关闭提前提醒。返回值含这两项及 `snooze_until`。无截止时间时不提醒。日期按本机时区计算，按截止时间、优先级和创建时间排序。

各家智能体（如 Cursor、Codex、Gemini 等）在用户提到要做的事或日程时，统一调用现有 MCP 上的 `add_todo`，把用户说到的项目、子任务、优先级和截止时间填进去，没说的字段省略/留空，不要臆造。便签数据保存在本机（`%LOCALAPPDATA%\BigBlueFish\todos\todos.json`），与鱼鱼的长期记忆分开，关掉记忆也不影响便签，重启后仍然保留；与任务通知收件箱（含 `notify_task`）及 `docs/AGENT_TODO.md` 均互相独立。

桌宠必须已在运行且用户已开启 MCP，桥接程序不会自己把鱼鱼拉起来。无 MCP 版可以显示和手动勾选已有桌面便签，但不能通过 MCP 写入。便签的显示、置顶、透明度、字号、全屏隐藏、鼠标穿透和穿透快捷键，以及钉住、从桌面收起、新备忘录是否自动贴出，都只能由用户在桌宠设置或待办界面里调整，Agent 不能通过工具修改这些外观或界面状态。桌面上的位置、拖动吸附对齐、分列落位和收起后是否显示项目名也只是界面行为，不进入 MCP 待办接口。待办收纳箱只是本机外观窗口，用来查看已从桌面收起的未完成待办，同样不进入 MCP，也不改这些工具的参数或返回值。`Pinned` 和 `DismissedFromDesktop` 只保存在本机待办库，不是 MCP 字段；`add_todo`、`update_todo`、`list_todos`、`complete_todo` 的参数和返回都不包含它们。`complete_todo` 勾完未钉住的待办时，桌面便签会按规则收起，这只是界面副作用。

| 工具 | 用途 | 必填字段 | 主要可选字段 |
| --- | --- | --- | --- |
| `add_todo` | 新建一条桌面待办便签，返回本地 `id` | `title` | `project`、`subtasks`、`priority`（`high`/`medium`/`low`，默认 `medium`）、`due`、`source`（省略时取 MCP `clientInfo.name`） |
| `update_todo` | 按 `id` 修改一条待办，只改提供的字段 | `id` | `title`、`project`、`subtasks`、`priority`、`due`、`source`、`completed`；`project`/`due` 传 `null` 清空 |
| `list_todos` | 查看本机待办便签，含按本机时区格式化的 `due_display`（默认不把聊天备忘录混入结果） | — | `status`（`open`/`completed`/`all`，默认 `open`，另有 `today`、`overdue`、`future`）、`project` |
| `complete_todo` | 勾完一条待办，或传入 `subtask_id` 只勾完单个子任务；勾完未钉住的待办时桌面便签会按规则收起（界面副作用，返回值不加钉住字段） | `id` | `subtask_id`、`completed`（默认 `true`，`false` 可取消勾选） |

```json
{"name":"add_todo","arguments":{"title":"发布 1.1.0","project":"蓝色大肥鱼","subtasks":["跑测试",{"title":"写更新日志","done":false}],"priority":"high","due":"2026-11-28T15:00"}}
```

`due` 支持日期 `yyyy-MM-dd`，或本机时间 `yyyy-MM-ddTHH:mm`，或带时区的 ISO 8601；桌面便签和 `due_display` 按本机时区显示。
