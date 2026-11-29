; NoFences 安装包脚本（Inno Setup 6）
; 便携版与安装版共用同一份编译产物；安装版额外提供：
;   - 开始菜单/可选桌面快捷方式
;   - 开机自启动选项
;   - 卸载支持（保留用户数据 %LOCALAPPDATA%\NoFences）

#define AppName "NoFences"
#define AppVersion GetEnv("RELEASE_VERSION")
#if AppVersion == ""
#define AppVersion "0.0.0"
#endif

[Setup]
AppId={{8E5B9D3C-2A64-4F1E-9B7A-5C3E9D2F1A4B}}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=NoFences
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
; 应用为用户级绿色工具，默认装到用户目录避免需要管理员权限
DefaultGroupName={#AppName}
OutputDir=installer
OutputBaseFilename=NoFences-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; 用户级安装（per-user），无需管理员
PrivilegesRequired=lowest
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
; 中文向导界面：CI 镜像的 Inno Setup 不一定自带该语言文件，存在才启用
#if FileExists(AddBackslash(CompilerPath) + "Languages\ChineseSimplified.isl")
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "开机自动启动 NoFences"; GroupDescription: "启动选项:"

[Files]
Source: "out\Release\NoFences.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "out\Release\NoFences.exe.config"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "out\Release\zh-CN\NoFences.resources.dll"; DestDir: "{app}\zh-CN"; Flags: ignoreversion
Source: "out\Release\cs\NoFences.resources.dll"; DestDir: "{app}\cs"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\NoFences.exe"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\NoFences.exe"; Tasks: desktopicon

[Registry]
; 开机自启动（仅勾选时写入，卸载时随用户配置一并清理）
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "NoFences"; ValueData: """{app}\NoFences.exe"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\NoFences.exe"; Description: "立即启动 {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; 卸载前先结束运行中的应用，避免文件占用
Filename: "{cmd}"; Parameters: "/C taskkill /F /IM NoFences.exe"; Flags: runhidden; RunOnceId: "KillApp"

[UninstallDelete]
; 清理卸载残留的日志类文件；用户围栏数据在 %LOCALAPPDATA%\NoFences，默认保留
