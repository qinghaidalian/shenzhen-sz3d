; Robot Vision Suite (RVS) 安装脚本
; 使用 Inno Setup 6 编译。自包含 .NET 10 发布，目标机器无需预装 .NET 运行时。
;
; 语言说明：Inno Setup 6 默认安装不自带简体中文语言文件（ChineseSimplified.isl
; 属于社区维护的非官方语言文件，默认 Languages 目录下不存在）。为保证脚本在干净
; 安装的 Inno Setup 上也能正常编译，这里使用自带的英文 Default.isl。
; 若需简体中文向导界面，可将 ChineseSimplified.isl 放入 Inno Setup 的 Languages
; 目录后，把下方 [Languages] 段替换为该文件。

#define MyAppName "Robot Vision Suite"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Sz3D"
#define MyAppExeName "Sz3D.Presentation.WPF.exe"

[Setup]
AppId={{A3F1C7D2-5B4E-4C9A-9D2F-7E1B6A0C3F84}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\RVS
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=LICENSE.txt
OutputDir=Output
OutputBaseFilename=RVS-Setup-{#MyAppVersion}
SetupIconFile=AppIcon.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; 仅允许 64 位 Windows 安装（发布的是 win-x64 自包含）
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; 主程序（WPF）自包含发布产物 -> 安装根目录
Source: "..\publish\app\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion
; gRPC 后端（AiService）自包含发布产物 -> AiService 子目录
Source: "..\publish\aiservice\*"; DestDir: "{app}\AiService"; Flags: recursesubdirs createallsubdirs ignoreversion
; 应用图标（供快捷方式引用）
Source: "AppIcon.ico"; DestDir: "{app}"; Flags: ignoreversion

[Dirs]
; RVS 运行时约定目录（安装时创建为空目录）
Name: "{app}\plugins"
Name: "{app}\autosave"
Name: "{app}\logs"
Name: "{app}\config"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\AppIcon.ico"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\AppIcon.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
