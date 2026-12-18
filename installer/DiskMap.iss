#define MyAppName "DiskMap"
#ifndef MyAppVersion
  #define MyAppVersion "1.0"
#endif
#define MyAppPublisher "TRSEIMC"
#define MyAppURL "https://github.com/TCBOMC/DiskMap"
#define MyAppExeName "DiskMap.exe"
#define MyAppId "{{1f84c751-240f-47e6-be6c-40986a404e3d}}"
#define SourceDir "..\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64"
#define AppIcon "app-teal.ico"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\DiskMap
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=DiskMap_Setup_{#MyAppVersion}
SetupIconFile={#SourceDir}\Assets\{#AppIcon}
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
; dialog 让用户在安装时选择 仅我/所有用户，commandline 支持 /ALLUSERS 与 /CURRENTUSER 覆盖
PrivilegesRequiredOverridesAllowed=commandline dialog
; 默认 yes 会沿用上次安装模式并跳过选择框；设为 no 保证每次都先询问 仅我/所有用户
UsePreviousPrivileges=no
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0.17763
; auto：匹配到系统 UI 语言就直接显示该语言，匹配不到才弹选择框（默认 uilanguage，微软推荐）
ShowLanguageDialog=auto

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "simpchinese"; MessagesFile: "Languages\ChineseSimplified.isl"
Name: "tradchinese"; MessagesFile: "Languages\ChineseTraditional.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Run]
; postinstall 在完成页生成复选框，默认勾选；runasoriginaluser 以启动安装器的用户权限运行（非提权），skipifsilent 避免静默安装时自动启动
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\{#AppIcon}"
Name: "{autoprograms}\{#MyAppName}\Uninstall"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\{#AppIcon}"; Tasks: desktopicon
