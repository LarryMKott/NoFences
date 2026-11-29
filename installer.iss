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

[Code]
var
  DataPathPage: TInputDirWizardPage;

// 数据保存位置向导页（自启动选项之后）
procedure InitializeWizard;
begin
  DataPathPage := CreateInputDirPage(wpSelectTasks,
    '数据保存位置',
    '围栏布局与设置保存在哪个文件夹？',
    '保持默认即可使用推荐位置。自定义后，已有数据会在首次启动时自动迁移到新位置。',
    False, '');
  DataPathPage.Add('数据目录：');
  DataPathPage.Values[0] := ExpandConstant('{localappdata}') + '\NoFences';
end;

// 离开数据位置页时校验目录可创建，提前暴露权限问题
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = DataPathPage.ID then
  begin
    if DataPathPage.Values[0] <> '' then
    begin
      if not DirExists(DataPathPage.Values[0]) then
        if not ForceDirectories(DataPathPage.Values[0]) then
        begin
          MsgBox('无法创建该目录，请检查路径与权限。', mbError, MB_OK);
          Result := False;
        end;
    end;
  end;
end;

// 安装完成后按用户选择写入引导文件（留空或等于默认位置则不写/删除）
procedure CurStepChanged(CurStep: TSetupStep);
var
  DataPath, IniFile: string;
begin
  if CurStep = ssPostInstall then
  begin
    DataPath := Trim(DataPathPage.Values[0]);
    IniFile := ExpandConstant('{app}') + '\NoFences.data.ini';
    if (DataPath = '') or (CompareText(DataPath, ExpandConstant('{localappdata}') + '\NoFences') = 0) then
    begin
      if FileExists(IniFile) then
        DeleteFile(IniFile);
    end
    else
    begin
      SaveStringToFile(IniFile, '[Data]' #13#10 'Path=' + DataPath + #13#10, False);
    end;
  end;
end;

// 卸载初始化时告知用户围栏数据位置（程序卸载不删除数据）
function InitializeUninstall: Boolean;
var
  IniFile, DataPath: string;
  Lines: TStrings;
begin
  Result := True;
  IniFile := ExpandConstant('{app}') + '\NoFences.data.ini';
  DataPath := ExpandConstant('{localappdata}') + '\NoFences（默认）';
  if FileExists(IniFile) then
  begin
    Lines := TStringList.Create;
    try
      Lines.LoadFromFile(IniFile);
      if Lines.Count > 1 then
        DataPath := Trim(Copy(Lines[1], Pos('=', Lines[1]) + 1, MaxInt));
    finally
      Lines.Free;
    end;
  end;
  MsgBox('卸载不会删除您的围栏数据。' #13#10 '数据位置：' + DataPath, mbInformation, MB_OK);
end;
