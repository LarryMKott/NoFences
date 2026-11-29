# NoFences 功能路线图（对照 Stardock Fences 6/7）

> 制定日期：2026-11-29
> 对照版本：Stardock Fences 6（2023，标签页/Mica 之前时代增强）、Fences 7（隐私模式等最新主打）
> 当前基线：`main` + PR #1（Windows 11 26H2 适配：现代主题右键菜单、DPI 布局缩放、方角钉死、语言设置 zh/en、全局硬编码文案资源化）

本文档盘点 Fences 6/7 的功能与 NoFences 的差距，评估可行性并给出分期开发计划，作为后续版本的路线依据。

> 配套文档：[BASIC-FEATURES.md](BASIC-FEATURES.md) —— 按**基础功能粒度**逐项对齐的执行清单（含路线图之外新发现的高优项与建议执行顺序）。

---

## 一、已对齐功能（无需开发）

| Fences 功能 | NoFences 现状 | 备注 |
|---|---|---|
| 桌面围栏、拖拽收纳、锁定 | 已有 | |
| Roll-up（鼠标离开收起为标题条） | 已有（Minify） | |
| 文件缩略图 | 已有 | 异步生成 + 缓存，DPI 尺寸 |
| Windows 11 适配（DPI/暗色/圆角控制） | 已完成 | PerMonitorV2、暗色菜单、方角钉死 |
| Shell 右键菜单 | 已完成 | 经典命令集 + Win11 圆角主题渲染，owner-draw 自动回退 |
| 界面多语言（含中文） | 已完成 | 跟随系统/English/简体中文，settings.xml 持久化 |

## 二、待对齐功能清单

| # | 功能 | 来源版本 | 现状 | 工作量 | 风险 | 分期 |
|---|---|---|---|---|---|---|
| 1 | 排序方式（名称/类型/修改日期，升降序，记忆） | 经典 | 仅添加顺序 | 小 | 低 | P1 |
| 2 | 文件夹门户（实时镜像文件夹内容，拖入即移动/复制，双击进入子文件夹） | 经典 + 6 改进 | 无 | 中大 | 中 | P1 |
| 3 | 外观自定义（标题颜色、背景不透明度） | 经典 | 固定样式 | 小-中 | 低 | P1 |
| 4 | 全局热键显示/隐藏全部围栏 | 经典 | 无 | 小-中 | 低 | P1 |
| 5 | 隐私模式（桌面非激活时遮罩图标与文字） | 7 主打 | 无 | 中 | 中 | P2 |
| 6 | Mica/Acrylic 系统材质背景 | 7 | 旧式 ACCENT 模糊 | 小-中 | 低 | P2 |
| 7 | 双击桌面切换围栏显示 | 经典 | 无 | 中 | 中 | P2 |
| 8 | 布局备份/恢复（导出/导入） | 经典 | 无 | 小 | 低 | P2 |
| 9 | 标签页围栏 | 6 主打 | 无 | 大 | 高 | 暂缓 |
| 10 | 自动整理（新桌面图标自动入栏/规则） | 经典 | 无 | 大 | 高 | 暂缓 |
| 11 | Peek 边缘呼出 | 6/7 | 无 | 中大 | 中 | 暂缓 |
| 12 | 图标着色 | 6 | 无 | 中 | 中 | 暂缓 |
| 13 | 门户内实时搜索/过滤 | 7 | 依赖 #2 | 中 | 低 | 暂缓 |

## 三、分期开发计划

### P1 核心组织

**1. 排序方式（#1）**
- `FenceInfo` 新增 `SortBy`（`"custom"`/`"name"`/`"type"`/`"date"`，默认 `"custom"` 保持添加顺序）与 `SortAscending`（默认 true）
- `FenceWindow` 右键菜单新增「排序方式」子菜单（名称/类型/修改日期/自定义顺序 + 升降序切换），渲染前对 `fenceInfo.Files` 排序；类型排序 = 文件夹优先再按名称，日期排序 = 修改时间
- 变更即 `Save()` 持久化；本地化串加入 `Resources.resx` / `Resources.zh-CN.resx`

**2. 文件夹门户（#2）**
- `FenceInfo` 新增 `PortalPath`（空 = 普通围栏）；右键菜单新增「转换为文件夹门户 / 更换文件夹 / 取消门户」（`FolderBrowserDialog` 选择目录）
- 内容实时化：`FileSystemWatcher` 监听门户目录（500ms 防抖，跨线程经 `BeginInvoke` 回 UI），条目不再持久化在 `Files` 中，按目录枚举生成视图
- 拖入语义与资源管理器一致：同卷移动、跨卷复制，经 `SHFileOperation`（`FOF_ALLOWUNDO`）实现，保留系统确认 UI
- 双击子文件夹 = 进入（`PortalPath` 指向子目录），菜单提供「上级文件夹」返回；门户目录不可用时显示占位提示
- 门户目录被删除/不可访问时的健壮性处理与本地化提示

**3. 外观自定义（#3）**
- `FenceInfo` 新增 `TitleColorArgb`（0 = 默认）与 `BackgroundOpacity`（0–255，默认当前值 100）
- 右键菜单「外观」子菜单：标题颜色（`ColorDialog`）、背景不透明度预设（25%/50%/75%/100%）
- `FenceWindow_Paint` 按字段取色；菜单渲染主题跟随

**4. 全局热键切换（#4）**
- `Program.Main` 中创建隐藏消息窗口（`NativeWindow`），`RegisterHotKey` 注册 Ctrl+Alt+F（写入 `AppSettings` 便于后续自定义）
- `WM_HOTKEY` 遍历 `Application.OpenForms` 中所有 `FenceWindow` 切换 `Visible`；退出时 `UnregisterHotKey`

### P2 增强体验

**5. 隐私模式（#5，Fences 7 主打）**
- `AppSettings` 新增全局开关 `PrivacyMode`
- 500ms 定时器轮询 `GetForegroundWindow`：前台为桌面（Progman/WorkerW/SysListView32 类名）时正常绘制，否则进入遮罩态（图标与文字不绘制，绘制半透明圆角占位块；标题按配置可遮罩）
- 需处理全屏应用（前台窗口覆盖全屏时同样遮罩）

**6. Mica/Acrylic 材质（#6）**
- `AppSettings` 新增「背景材质」：模糊（现状）/ Mica / Mica，Win11 22H2+（build ≥ 22621）经 `DWMWA_SYSTEMBACKDROP_TYPE`（38：2=Mica、3=Acrylic、4=MicaAlt）启用
- 启用系统材质时需移除 ACCENT 策略并大幅弱化自绘背景填充（材质自带底色），标题/文字对比度随之调整

**7. 双击桌面切换（#7）**
- `WH_MOUSE_LL` 低级鼠标钩子（进程内，退出时卸载），判定双击时前台窗口为桌面才触发，遍历切换全部围栏可见性
- 与 #4 共用同一个隐藏消息窗口与切换逻辑；`AppSettings` 提供开关

**8. 布局备份/恢复（#8）**
- 「备份布局」：将 `%LocalAppData%\NoFences` 下各围栏 `__fence_metadata.xml` + `settings.xml` 打包 zip 导出（`System.IO.Compression`，需引用 `System.IO.Compression.FileSystem`）
- 「恢复布局」：导入前校验，覆盖后重启应用生效；需处理 GUID 冲突与版本兼容

### P3 暂缓项（附原因）

| 功能 | 暂缓原因 |
|---|---|
| 标签页围栏（#9，Fences 6 主打） | 需重做围栏聚合模型与页签绘制/命中测试，工程量大且与现有单栏架构耦合深 |
| 自动整理（#10） | 需捕获真实桌面图标（SysListView32 消息 + IFolderView），系统耦合度最高、风险最大 |
| Peek 边缘呼出（#11） | 屏幕边缘热区检测 + 跨层级临时置顶，交互细节多 |
| 图标着色（#12） | 需为每个图标建重着色管线，收益相对小 |
| 门户内搜索/过滤（#13） | 依赖门户（#2）落地后增量实现 |

## 四、参考来源

- [Stardock Releases Fences 6](https://www.stardock.com/news/535945/stardock-releases-fences-6)
- [Stardock Releases Fences 7](https://www.stardock.com/news/542914/stardock-releases-fences-7)
- [Fences 更新历史](https://www.stardock.com/products/fences/history)
