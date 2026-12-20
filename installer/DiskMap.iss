#define MyAppName "DiskMap"
#ifndef MyAppVersion
  #define MyAppVersion "1.1.5"
#endif
#define MyAppPublisher "TRSEIMC"
#define MyAppURL "https://github.com/TCBOMC/DiskMap"
#define MyAppExeName "DiskMap.exe"
; AppId 写成 "{{GUID}" 是 Inno Setup 规定的正确写法，不是少了右括号，请勿“修正”：
;   - Inno 把单个 "{" 当作常量占位符（如 {app}）的起始符，所以开头的 "{" 必须写成 "{{" 转义，
;     编译后只会还原成一个字面量 "{"。
;   - 结尾的 "}" 不是特殊字符，不需要也不应该转义或重复，直接原样输出即可。
; 因此 "{{1f84c751-240f-47e6-be6c-40986a404e3d}" 编译后实际 AppId 是
;   {1f84c751-240f-47e6-be6c-40986a404e3d}
; 即标准的「{GUID}」形式，卸载键为 {1f84c751-...-40986a404e3d}_is1。
; 若为了“看起来闭合”在末尾再补一个 "}" 变成 "{{GUID}}"，实际 AppId 会变成 {GUID}}，
; 卸载键结尾多出一个 "}"。旧版本 1.1.2 及以前正是这个 bug，见下方 LegacyUninstallSubKey。
#define MyAppId "{{1f84c751-240f-47e6-be6c-40986a404e3d}"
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
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
UsePreviousPrivileges=no
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0.17763
ShowLanguageDialog=auto
CloseApplications=yes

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

[CustomMessages]
english.ModePageCaption=Select Install Mode
simpchinese.ModePageCaption=选择安装方式
tradchinese.ModePageCaption=選擇安裝方式
japanese.ModePageCaption=インストール方法の選択
korean.ModePageCaption=설치 모드 선택
german.ModePageCaption=Installationsmodus auswählen
french.ModePageCaption=Sélectionner le mode d'installation
spanish.ModePageCaption=Seleccionar el modo de instalación
russian.ModePageCaption=Выберите режим установки

english.ModePageDescription=Choose how to install {#MyAppName}.
simpchinese.ModePageDescription=请选择 {#MyAppName} 的安装方式。
tradchinese.ModePageDescription=請選擇 {#MyAppName} 的安裝方式。
japanese.ModePageDescription={#MyAppName} のインストール方法を選択してください。
korean.ModePageDescription={#MyAppName}의 설치 모드를 선택하십시오.
german.ModePageDescription=Wählen Sie, wie {#MyAppName} installiert werden soll.
french.ModePageDescription=Choisissez le mode d'installation de {#MyAppName}.
spanish.ModePageDescription=Elija cómo desea instalar {#MyAppName}.
russian.ModePageDescription=Выберите способ установки {#MyAppName}.

english.ModeAllUsers=Install for all users
simpchinese.ModeAllUsers=为所有用户安装
tradchinese.ModeAllUsers=為所有使用者安裝
japanese.ModeAllUsers=すべてのユーザー用にインストール
korean.ModeAllUsers=모든 사용자용으로 설치
german.ModeAllUsers=Für alle Benutzer installieren
french.ModeAllUsers=Installer pour tous les utilisateurs
spanish.ModeAllUsers=Instalar para todos los usuarios
russian.ModeAllUsers=Установить для всех пользователей

english.ModeAllUsersHint=Installs to Program Files for all users. Requires administrator rights.
simpchinese.ModeAllUsersHint=安装到 Program Files，所有用户均可使用（需要管理员权限）。
tradchinese.ModeAllUsersHint=安裝到 Program Files，所有使用者皆可使用（需要管理員權限）。
japanese.ModeAllUsersHint=Program Files にインストールし、すべてのユーザーが使用できます（管理者権限が必要です）。
korean.ModeAllUsersHint=Program Files에 설치하며 모든 사용자가 사용할 수 있습니다(관리자 권한 필요).
german.ModeAllUsersHint=Installiert in „Program Files“ für alle Benutzer. Erfordert Administratorrechte.
french.ModeAllUsersHint=Installe dans Program Files pour tous les utilisateurs. Droits administrateur requis.
spanish.ModeAllUsersHint=Instala en Program Files para todos los usuarios. Requiere permisos de administrador.
russian.ModeAllUsersHint=Установка в Program Files для всех пользователей. Требуются права администратора.

english.ModeCurrentUser=Install for me only
simpchinese.ModeCurrentUser=仅为我安装
tradchinese.ModeCurrentUser=僅為我安裝
japanese.ModeCurrentUser=現在のユーザーのみにインストール
korean.ModeCurrentUser=나만 사용하도록 설치
german.ModeCurrentUser=Nur für mich installieren
french.ModeCurrentUser=Installer uniquement pour moi
spanish.ModeCurrentUser=Instalar solo para mí
russian.ModeCurrentUser=Установить только для меня

english.ModeCurrentUserHint=Installs to your user folder. No administrator rights required.
simpchinese.ModeCurrentUserHint=安装到当前用户目录，无需管理员权限。
tradchinese.ModeCurrentUserHint=安裝到目前使用者目錄，無需管理員權限。
japanese.ModeCurrentUserHint=現在のユーザーのフォルダーにインストールします（管理者権限は不要です）。
korean.ModeCurrentUserHint=현재 사용자 폴더에 설치합니다(관리자 권한 불필요).
german.ModeCurrentUserHint=Installiert in Ihren Benutzerordner. Keine Administratorrechte erforderlich.
french.ModeCurrentUserHint=Installe dans votre dossier utilisateur. Aucun droit administrateur requis.
spanish.ModeCurrentUserHint=Instala en la carpeta del usuario actual. No requiere permisos de administrador.
russian.ModeCurrentUserHint=Установка в папку текущего пользователя. Права администратора не требуются.

english.ModeUpdate=Continue update
simpchinese.ModeUpdate=继续更新
tradchinese.ModeUpdate=繼續更新
japanese.ModeUpdate=更新を続行
korean.ModeUpdate=업데이트 계속
german.ModeUpdate=Update fortsetzen
french.ModeUpdate=Continuer la mise à jour
spanish.ModeUpdate=Continuar actualización
russian.ModeUpdate=Продолжить обновление

english.ModeUpdateHint=Overwrite the installed %1 (%2) directly without choosing a folder.
simpchinese.ModeUpdateHint=覆盖已安装的版本 %1（%2），直接开始安装，无需选择目录。
tradchinese.ModeUpdateHint=覆蓋已安裝的版本 %1（%2），直接開始安裝，無需選擇目錄。
japanese.ModeUpdateHint=インストール済みの %1（%2）を上書き更新します。フォルダーの選択は不要です。
korean.ModeUpdateHint=설치된 %1(%2)을(를) 덮어써 업데이트합니다. 폴더를 선택할 필요가 없습니다.
german.ModeUpdateHint=Aktualisiert die installierte Version %1 (%2) direkt, ohne Ordnerauswahl.
french.ModeUpdateHint=Met à jour la version installée %1 (%2) sur place, sans choisir de dossier.
spanish.ModeUpdateHint=Actualiza la versión instalada %1 (%2) directamente, sin elegir carpeta.
russian.ModeUpdateHint=Обновляет установленную версию %1 (%2) на месте без выбора папки.

english.ModeUpdateForAll=Continue update (all users)
simpchinese.ModeUpdateForAll=继续更新（为所有用户）
tradchinese.ModeUpdateForAll=繼續更新（為所有使用者）
japanese.ModeUpdateForAll=更新を続行（すべてのユーザー）
korean.ModeUpdateForAll=업데이트 계속(모든 사용자)
german.ModeUpdateForAll=Update fortsetzen (alle Benutzer)
french.ModeUpdateForAll=Continuer la mise à jour (tous les utilisateurs)
spanish.ModeUpdateForAll=Continuar actualización (todos los usuarios)
russian.ModeUpdateForAll=Продолжить обновление (все пользователи)

english.ModeUpdateForMe=Continue update (for me)
simpchinese.ModeUpdateForMe=继续更新（为我）
tradchinese.ModeUpdateForMe=繼續更新（為我）
japanese.ModeUpdateForMe=更新を続行（現在のユーザー）
korean.ModeUpdateForMe=업데이트 계속(현재 사용자)
german.ModeUpdateForMe=Update fortsetzen (für mich)
french.ModeUpdateForMe=Continuer la mise à jour (pour moi)
spanish.ModeUpdateForMe=Continuar actualización (para mí)
russian.ModeUpdateForMe=Продолжить обновление (для меня)

english.ModeUpdatePathHint=Overwrite the specified folder %1 directly without choosing a folder.
simpchinese.ModeUpdatePathHint=覆盖指定目录 %1，直接开始安装，无需选择目录。
tradchinese.ModeUpdatePathHint=覆蓋指定目錄 %1，直接開始安裝，無需選擇目錄。
japanese.ModeUpdatePathHint=指定されたフォルダー %1 を直接上書き更新します。フォルダーの選択は不要です。
korean.ModeUpdatePathHint=지정된 폴더 %1을(를) 덮어써 업데이트합니다. 폴더를 선택할 필요가 없습니다.
german.ModeUpdatePathHint=Aktualisiert den angegebenen Ordner %1 direkt, ohne Ordnerauswahl.
french.ModeUpdatePathHint=Met à jour le dossier spécifié %1 directement, sans choisir de dossier.
spanish.ModeUpdatePathHint=Actualiza directamente la carpeta especificada %1, sin elegir carpeta.
russian.ModeUpdatePathHint=Обновляет указанную папку %1 напрямую без выбора папки.

english.ScopeAllUsers=all users
simpchinese.ScopeAllUsers=所有用户
tradchinese.ScopeAllUsers=所有使用者
japanese.ScopeAllUsers=すべてのユーザー
korean.ScopeAllUsers=모든 사용자
german.ScopeAllUsers=alle Benutzer
french.ScopeAllUsers=tous les utilisateurs
spanish.ScopeAllUsers=todos los usuarios
russian.ScopeAllUsers=все пользователи

english.ScopeCurrentUser=current user
simpchinese.ScopeCurrentUser=当前用户
tradchinese.ScopeCurrentUser=目前使用者
japanese.ScopeCurrentUser=現在のユーザー
korean.ScopeCurrentUser=현재 사용자
german.ScopeCurrentUser=aktueller Benutzer
french.ScopeCurrentUser=utilisateur actuel
spanish.ScopeCurrentUser=usuario actual
russian.ScopeCurrentUser=текущий пользователь

english.HigherPageCaption=Installation skipped
simpchinese.HigherPageCaption=已跳过安装
tradchinese.HigherPageCaption=已略過安裝
japanese.HigherPageCaption=インストールをスキップしました
korean.HigherPageCaption=설치를 건너뜀
german.HigherPageCaption=Installation übersprungen
french.HigherPageCaption=Installation ignorée
spanish.HigherPageCaption=Instalación omitida
russian.HigherPageCaption=Установка пропущена

english.HigherPageDescription=The installed version is newer than this installer.
simpchinese.HigherPageDescription=已安装版本高于当前安装包版本。
tradchinese.HigherPageDescription=已安裝版本高於目前安裝套件版本。
japanese.HigherPageDescription=インストール済みのバージョンがこのインストーラーのバージョンより新しいです。
korean.HigherPageDescription=설치된 버전이 이 설치 프로그램의 버전보다 최신입니다.
german.HigherPageDescription=Die installierte Version ist neuer als dieser Installer.
french.HigherPageDescription=La version installée est plus récente que ce programme d'installation.
spanish.HigherPageDescription=La versión instalada es más reciente que este instalador.
russian.HigherPageDescription=Установленная версия новее, чем этот установщик.

english.HigherPageText=The installed {#MyAppName} version is %1, which is higher than this installer's version %2. Installation was skipped and no changes were made.
simpchinese.HigherPageText=已安装的 {#MyAppName} 版本为 %1，高于当前安装包版本 %2，已跳过安装，未对现有程序做任何更改。
tradchinese.HigherPageText=已安裝的 {#MyAppName} 版本為 %1，高於目前安裝套件版本 %2，已略過安裝，未對現有程式做任何變更。
japanese.HigherPageText=インストール済みの {#MyAppName} はバージョン %1 で、このインストーラーのバージョン %2 より新しいため、インストールをスキップしました。変更は行われていません。
korean.HigherPageText=설치된 {#MyAppName} 버전은 %1이며 이 설치 프로그램의 버전 %2보다 최신이므로 설치를 건너뛰었습니다. 변경된 내용은 없습니다.
german.HigherPageText=Die installierte {#MyAppName}-Version %1 ist neuer als die Version %2 dieses Installers. Die Installation wurde übersprungen, es wurden keine Änderungen vorgenommen.
french.HigherPageText=La version installée de {#MyAppName} (%1) est plus récente que la version %2 de cet installateur. L'installation a été ignorée et aucune modification n'a été apportée.
spanish.HigherPageText=La versión instalada de {#MyAppName} es %1, superior a la versión %2 de este instalador. Se omitió la instalación y no se realizaron cambios.
russian.HigherPageText=Установленная версия {#MyAppName} — %1, она новее версии этого установщика %2. Установка пропущена, изменения не внесены.

english.MsgAdminRequired=Administrator rights are required to install for all users.
simpchinese.MsgAdminRequired=为所有用户安装需要管理员权限。
tradchinese.MsgAdminRequired=為所有使用者安裝需要管理員權限。
japanese.MsgAdminRequired=すべてのユーザー用にインストールするには管理者権限が必要です。
korean.MsgAdminRequired=모든 사용자용으로 설치하려면 관리자 권한이 필요합니다.
german.MsgAdminRequired=Für die Installation für alle Benutzer sind Administratorrechte erforderlich.
french.MsgAdminRequired=Des droits administrateur sont requis pour installer pour tous les utilisateurs.
spanish.MsgAdminRequired=Se requieren permisos de administrador para instalar para todos los usuarios.
russian.MsgAdminRequired=Для установки для всех пользователей требуются права администратора.

english.MsgLaunchFailed=Could not launch the installed application: %1
simpchinese.MsgLaunchFailed=无法启动已安装的程序：%1
tradchinese.MsgLaunchFailed=無法啟動已安裝的程式：%1
japanese.MsgLaunchFailed=インストール済みのアプリケーションを起動できませんでした: %1
korean.MsgLaunchFailed=설치된 응용 프로그램을 시작할 수 없습니다: %1
german.MsgLaunchFailed=Die installierte Anwendung konnte nicht gestartet werden: %1
french.MsgLaunchFailed=Impossible de lancer l'application installée : %1
spanish.MsgLaunchFailed=No se pudo iniciar la aplicación instalada: %1
russian.MsgLaunchFailed=Не удалось запустить установленное приложение: %1

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\{#AppIcon}"
Name: "{autoprograms}\{#MyAppName}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\{#AppIcon}"; Tasks: desktopicon

[Code]
function ShellExecuteW(hwnd: HWND; lpOperation, lpFile, lpParameters, lpDirectory: String;
  nShowCmd: Integer): THandle; external 'ShellExecuteW@shell32.dll stdcall';

const
  UninstallSubKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{1f84c751-240f-47e6-be6c-40986a404e3d}_is1';
  // 旧版本（1.1.2 及以前）的 MyAppId 末尾多写了一个 }，Inno 只把 {{ 还原成 {，
  // 所以旧版实际写入的卸载键结尾是 "}}_is1"。这里保留旧键仅用于检测已安装。
  LegacyUninstallSubKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{1f84c751-240f-47e6-be6c-40986a404e3d}}_is1';
  AppExeName = 'DiskMap.exe';

var
  ModePage: TWizardPage;
  BtnAllUsers: TNewButton;
  BtnCurrentUser: TNewButton;
  BtnUpdate: TNewButton;
  BtnUpdateMachine: TNewButton;
  BtnUpdateUser: TNewButton;
  HigherPage: TWizardPage;
  HigherText: TNewStaticText;
  HigherCheck: TNewCheckBox;

  ChoiceParam: String;
  UpdateDir: String;
  UpdatePathMode: Boolean;
  ModeChosen: Boolean;
  UpdateMode: Boolean;
  SkipBecauseHigher: Boolean;
  CloseQuietly: Boolean;

  ExistingCount: Integer;
  ExistingScope: String;
  ExistingDir: String;
  ExistingVersion: String;
  MachineFound: Boolean;
  UserFound: Boolean;
  MachineDir: String;
  MachineVer: String;
  UserDir: String;
  UserVer: String;

function CmdHas(const Param: String): Boolean;
begin
  Result := Pos(Uppercase(Param), Uppercase(GetCmdTail)) > 0;
end;

function NumericVersion(const S: String): String;
var
  T: String;
  I: Integer;
begin
  T := Trim(S);
  if (Length(T) > 0) and (T[1] in ['v', 'V']) then
    Delete(T, 1, 1);
  for I := 1 to Length(T) do
    if (T[I] = '-') or (T[I] = '+') or (T[I] = ' ') or (T[I] = Chr(9)) then
    begin
      Delete(T, I, Length(T));
      Break;
    end;
  Result := T;
end;

function TakeVersionPart(var T: String): Integer;
var
  P: Integer;
  Part: String;
begin
  P := Pos('.', T);
  if P > 0 then
  begin
    Part := Copy(T, 1, P - 1);
    Delete(T, 1, P);
  end
  else
  begin
    Part := T;
    T := '';
  end;
  Result := StrToIntDef(Trim(Part), 0);
end;

function CompareVersions(const A, B: String): Integer;
var
  TA, TB: String;
  I, PA, PB: Integer;
begin
  TA := NumericVersion(A);
  TB := NumericVersion(B);
  Result := 0;
  for I := 1 to 4 do
  begin
    PA := TakeVersionPart(TA);
    PB := TakeVersionPart(TB);
    if PA > PB then
    begin
      Result := 1;
      Exit;
    end;
    if PA < PB then
    begin
      Result := -1;
      Exit;
    end;
  end;
end;

function ReadRecordDir(RootKey: Integer; const SubKey, DefaultDir: String): String;
var
  AppPath: String;
begin
  AppPath := '';
  RegQueryStringValue(RootKey, SubKey, 'Inno Setup: App Path', AppPath);
  if AppPath = '' then
    RegQueryStringValue(RootKey, SubKey, 'InstallLocation', AppPath);
  if AppPath = '' then
    AppPath := DefaultDir;
  Result := RemoveBackslashUnlessRoot(RemoveQuotes(AppPath));
end;

function ReadInstallRecord(RootKey: Integer; const DefaultDir: String; var Dir, Ver: String): Boolean;
var
  AppPath, Exe, SubKey: String;
begin
  Result := False;
  if RegKeyExists(RootKey, UninstallSubKey) then
    SubKey := UninstallSubKey
  else if RegKeyExists(RootKey, LegacyUninstallSubKey) then
    SubKey := LegacyUninstallSubKey
  else
    Exit;
  AppPath := ReadRecordDir(RootKey, SubKey, DefaultDir);
  Exe := AddBackslash(AppPath) + AppExeName;
  if not FileExists(Exe) then
    Exit;
  Dir := AppPath;
  Ver := '';
  RegQueryStringValue(RootKey, SubKey, 'DisplayVersion', Ver);
  Result := True;
end;

procedure DetectExisting;
begin
  MachineDir := '';
  MachineVer := '';
  UserDir := '';
  UserVer := '';
  MachineFound := ReadInstallRecord(HKLM64,
    ExpandConstant('{commonpf}\DiskMap'), MachineDir, MachineVer);
  UserFound := ReadInstallRecord(HKCU64,
    ExpandConstant('{localappdata}\Programs\DiskMap'), UserDir, UserVer);

  ExistingCount := 0;
  if MachineFound then
    Inc(ExistingCount);
  if UserFound then
    Inc(ExistingCount);

  ExistingScope := '';
  ExistingDir := '';
  ExistingVersion := '';
  if ExistingCount = 1 then
  begin
    if MachineFound then
    begin
      ExistingScope := 'machine';
      ExistingDir := MachineDir;
      ExistingVersion := MachineVer;
    end
    else
    begin
      ExistingScope := 'user';
      ExistingDir := UserDir;
      ExistingVersion := UserVer;
    end;
  end;

  if MachineFound then
    Log('Existing install detected: machine-wide')
  else
    Log('No machine-wide install detected');
  if UserFound then
    Log('Existing install detected: current user')
  else
    Log('No current-user install detected');
end;

procedure LaunchExistingApp;
var
  ResultCode: Integer;
  Exe: String;
begin
  if ExistingDir = '' then
    Exit;
  Exe := AddBackslash(ExistingDir) + AppExeName;
  if not FileExists(Exe) then
    Exit;
  if not ExecAsOriginalUser(Exe, '', ExistingDir, SW_SHOWNORMAL, ewNoWait, ResultCode) then
    MsgBox(FmtMessage(CustomMessage('MsgLaunchFailed'), [Exe]), mbError, MB_OK);
end;

procedure CloseWizardQuietly;
begin
  CloseQuietly := True;
  WizardForm.Close;
end;


procedure SelectExisting(const Scope: String);
begin
  ExistingScope := Scope;
  if Scope = 'machine' then
  begin
    ExistingDir := MachineDir;
    ExistingVersion := MachineVer;
  end
  else
  begin
    ExistingDir := UserDir;
    ExistingVersion := UserVer;
  end;
end;

procedure EnterUpdateMode;
begin
  ModeChosen := True;
  UpdateMode := True;
  if ExistingDir <> '' then
  begin
    WizardForm.DirEdit.Text := ExistingDir;
    WizardForm.DirBrowseButton.Enabled := False;
  end;
  SkipBecauseHigher := (ExistingVersion <> '') and
    (CompareVersions(ExistingVersion, '{#MyAppVersion}') > 0);
  if SkipBecauseHigher and (HigherText <> nil) then
    HigherText.Caption := FmtMessage(CustomMessage('HigherPageText'), [ExistingVersion, '{#MyAppVersion}']);
end;

// 指定路径更新模式（/CHOICE=updatepath /UPDATEDIR=<目录>）：
// 不读取卸载记录，直接覆盖传入的目录，也不做已安装版本高低的比较。
procedure EnterUpdatePathMode;
begin
  ModeChosen := True;
  UpdateMode := True;
  SkipBecauseHigher := False;
  if UpdateDir <> '' then
  begin
    WizardForm.DirEdit.Text := UpdateDir;
    WizardForm.DirBrowseButton.Enabled := False;
  end;
end;

procedure LaunchElevated(const Choice: String);
var
  Params: String;
  R: THandle;
begin
  Params := '/ALLUSERS /CHOICE=' + Choice;
  if ActiveLanguage <> '' then
    Params := Params + ' /LANG=' + ActiveLanguage;
  // 需要真正弹出 UAC：Inno 的 ShellExec 禁止执行 Setup 自身，Exec 又不会提权，
  // 所以直接用 WinAPI ShellExecuteW + 'runas' 动词启动提升后的新实例。
  // 返回值为 ShellExecute 的错误码（<= 32 表示失败，例如用户取消了 UAC）。
  R := ShellExecuteW(0, 'runas', ExpandConstant('{srcexe}'), Params,
    ExpandConstant('{src}'), SW_SHOWNORMAL);
  if R > 32 then
    CloseWizardQuietly
  else
    MsgBox(CustomMessage('MsgAdminRequired'), mbError, MB_OK);
end;

// 指定路径更新模式下的提权重启：保留 /CHOICE=updatepath 与 /UPDATEDIR，
// 并附带 /AUTO 让提权后的实例跳过选择页直接进入安装（避免用户再点一次）。
procedure LaunchElevatedUpdatePath;
var
  Params: String;
  R: THandle;
begin
  Params := '/ALLUSERS /CHOICE=updatepath /UPDATEDIR="' + UpdateDir + '" /AUTO';
  if ActiveLanguage <> '' then
    Params := Params + ' /LANG=' + ActiveLanguage;
  R := ShellExecuteW(0, 'runas', ExpandConstant('{srcexe}'), Params,
    ExpandConstant('{src}'), SW_SHOWNORMAL);
  if R > 32 then
    CloseWizardQuietly
  else
    MsgBox(CustomMessage('MsgAdminRequired'), mbError, MB_OK);
end;

// 判断目标目录当前进程是否可写：目录不存在或无法创建探测文件时返回 False（需要提权）
function DirWritable(const Dir: String): Boolean;
var
  Probe: String;
begin
  Result := False;
  if not DirExists(Dir) then Exit;
  Probe := AddBackslash(Dir) + '.diskmap_write_test.tmp';
  if SaveStringToFile(Probe, '', False) then
  begin
    DeleteFile(Probe);
    Result := True;
  end;
end;

procedure BtnAllUsersClick(Sender: TObject);
begin
  LaunchElevated('all');
end;

procedure BtnCurrentUserClick(Sender: TObject);
begin
  ModeChosen := True;
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure BtnUpdateClick(Sender: TObject);
begin
  if ExistingScope = 'machine' then
    LaunchElevated('updatemachine')
  else
  begin
    EnterUpdateMode;
    WizardForm.NextButton.OnClick(WizardForm.NextButton);
  end;
end;

procedure BtnUpdateMachineClick(Sender: TObject);
begin
  LaunchElevated('updatemachine');
end;

procedure BtnUpdateUserClick(Sender: TObject);
begin
  SelectExisting('user');
  EnterUpdateMode;
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure BtnUpdatePathClick(Sender: TObject);
begin
  // 与“为所有用户更新”一致：先以普通权限进入界面，点击“继续更新”后
  // 若目标目录当前不可写（例如 Program Files）再弹 UAC 提权重启自身
  if (not IsAdmin) and (not DirWritable(UpdateDir)) then
  begin
    LaunchElevatedUpdatePath;
    Exit;
  end;
  EnterUpdatePathMode;
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure CreateModePage;
var
  Top: Integer;
  ScopeLabel: String;
begin
  ModePage := CreateCustomPage(wpWelcome,
    CustomMessage('ModePageCaption'), CustomMessage('ModePageDescription'));

  Top := ScaleY(8);

  // 指定路径更新模式：第一页只显示一个“继续更新”入口，不提供为所有用户/为我安装等选项
  if UpdatePathMode then
  begin
    BtnUpdate := TNewButton.Create(ModePage);
    BtnUpdate.Style := bsCommandLink;
    BtnUpdate.Caption := CustomMessage('ModeUpdate');
    BtnUpdate.CommandLinkHint := FmtMessage(CustomMessage('ModeUpdatePathHint'), [UpdateDir]);
    BtnUpdate.Left := ScaleX(0);
    BtnUpdate.Top := Top;
    BtnUpdate.Width := ModePage.SurfaceWidth;
    BtnUpdate.OnClick := @BtnUpdatePathClick;
    BtnUpdate.Parent := ModePage.Surface;
    BtnUpdate.AdjustHeightIfCommandLink;
    Exit;
  end;

  BtnAllUsers := TNewButton.Create(ModePage);
  BtnAllUsers.Style := bsCommandLink;
  BtnAllUsers.Caption := CustomMessage('ModeAllUsers');
  BtnAllUsers.CommandLinkHint := CustomMessage('ModeAllUsersHint');
  BtnAllUsers.ElevationRequired := True;
  BtnAllUsers.Left := ScaleX(0);
  BtnAllUsers.Top := Top;
  BtnAllUsers.Width := ModePage.SurfaceWidth;
  BtnAllUsers.OnClick := @BtnAllUsersClick;
  BtnAllUsers.Parent := ModePage.Surface;
  BtnAllUsers.AdjustHeightIfCommandLink;
  Top := BtnAllUsers.Top + BtnAllUsers.Height + ScaleY(10);

  BtnCurrentUser := TNewButton.Create(ModePage);
  BtnCurrentUser.Style := bsCommandLink;
  BtnCurrentUser.Caption := CustomMessage('ModeCurrentUser');
  BtnCurrentUser.CommandLinkHint := CustomMessage('ModeCurrentUserHint');
  BtnCurrentUser.Left := ScaleX(0);
  BtnCurrentUser.Top := Top;
  BtnCurrentUser.Width := ModePage.SurfaceWidth;
  BtnCurrentUser.OnClick := @BtnCurrentUserClick;
  BtnCurrentUser.Parent := ModePage.Surface;
  BtnCurrentUser.AdjustHeightIfCommandLink;
  Top := BtnCurrentUser.Top + BtnCurrentUser.Height + ScaleY(10);

  if ExistingCount = 1 then
  begin
    if ExistingScope = 'machine' then
      ScopeLabel := CustomMessage('ScopeAllUsers')
    else
      ScopeLabel := CustomMessage('ScopeCurrentUser');

    BtnUpdate := TNewButton.Create(ModePage);
    BtnUpdate.Style := bsCommandLink;
    BtnUpdate.Caption := CustomMessage('ModeUpdate');
    BtnUpdate.CommandLinkHint := FmtMessage(CustomMessage('ModeUpdateHint'), [ExistingVersion, ScopeLabel]);
    BtnUpdate.Left := ScaleX(0);
    BtnUpdate.Top := Top;
    BtnUpdate.Width := ModePage.SurfaceWidth;
    BtnUpdate.OnClick := @BtnUpdateClick;
    BtnUpdate.Parent := ModePage.Surface;
    BtnUpdate.AdjustHeightIfCommandLink;
  end
  else if ExistingCount = 2 then
  begin
    // 机器级和当前用户各有一份安装时，分别提供原地覆盖对应那一份的更新入口。
    BtnUpdateMachine := TNewButton.Create(ModePage);
    BtnUpdateMachine.Style := bsCommandLink;
    BtnUpdateMachine.Caption := CustomMessage('ModeUpdateForAll');
    BtnUpdateMachine.ElevationRequired := True;
    BtnUpdateMachine.Left := ScaleX(0);
    BtnUpdateMachine.Top := Top;
    BtnUpdateMachine.Width := ModePage.SurfaceWidth;
    BtnUpdateMachine.OnClick := @BtnUpdateMachineClick;
    BtnUpdateMachine.Parent := ModePage.Surface;
    BtnUpdateMachine.AdjustHeightIfCommandLink;
    Top := BtnUpdateMachine.Top + BtnUpdateMachine.Height + ScaleY(8);

    BtnUpdateUser := TNewButton.Create(ModePage);
    BtnUpdateUser.Style := bsCommandLink;
    BtnUpdateUser.Caption := CustomMessage('ModeUpdateForMe');
    BtnUpdateUser.Left := ScaleX(0);
    BtnUpdateUser.Top := Top;
    BtnUpdateUser.Width := ModePage.SurfaceWidth;
    BtnUpdateUser.OnClick := @BtnUpdateUserClick;
    BtnUpdateUser.Parent := ModePage.Surface;
    BtnUpdateUser.AdjustHeightIfCommandLink;
  end;
end;

procedure CreateHigherPage;
begin
  HigherPage := CreateCustomPage(wpSelectDir,
    CustomMessage('HigherPageCaption'), CustomMessage('HigherPageDescription'));

  HigherText := TNewStaticText.Create(HigherPage);
  HigherText.Left := ScaleX(0);
  HigherText.Top := ScaleY(6);
  HigherText.Width := HigherPage.SurfaceWidth;
  HigherText.Height := ScaleY(84);
  HigherText.AutoSize := False;
  HigherText.WordWrap := True;
  HigherText.Caption := '';
  HigherText.Parent := HigherPage.Surface;

  HigherCheck := TNewCheckBox.Create(HigherPage);
  HigherCheck.Left := ScaleX(0);
  HigherCheck.Top := HigherText.Top + HigherText.Height + ScaleY(8);
  HigherCheck.Width := HigherPage.SurfaceWidth;
  HigherCheck.Caption := ExpandConstant('{cm:LaunchProgram,{#MyAppName}}');
  HigherCheck.Checked := True;
  HigherCheck.Parent := HigherPage.Surface;
end;

procedure InitializeWizard;
begin
  ChoiceParam := Lowercase(ExpandConstant('{param:CHOICE|}'));
  UpdateDir := RemoveBackslashUnlessRoot(RemoveQuotes(Trim(ExpandConstant('{param:UPDATEDIR|}'))));
  if UpdateDir = '' then
    UpdateDir := RemoveBackslashUnlessRoot(RemoveQuotes(Trim(ExpandConstant('{param:DIR|}'))));
  UpdatePathMode := (ChoiceParam = 'updatepath') and (UpdateDir <> '');

  if UpdatePathMode then
    Log('Update path mode requested: ' + UpdateDir)
  else
    DetectExisting;

  ModeChosen := (ChoiceParam <> '') or CmdHas('/ALLUSERS') or
    CmdHas('/CURRENTUSER') or WizardSilent;

  if UpdatePathMode then
  begin
    // /AUTO：由提权重启的实例携带，跳过选择页直接开始安装
    if (not WizardSilent) and (not CmdHas('/AUTO')) then
      CreateModePage;
  end
  else if (not WizardSilent) and (ChoiceParam = '') and
     (not CmdHas('/ALLUSERS')) and (not CmdHas('/CURRENTUSER')) then
    CreateModePage;

  CreateHigherPage;

  if UpdatePathMode then
  begin
    if WizardSilent or CmdHas('/AUTO') then
      EnterUpdatePathMode;
  end
  else if ChoiceParam = 'updatemachine' then
  begin
    if MachineFound then
    begin
      SelectExisting('machine');
      EnterUpdateMode;
    end
    else
      Log('Machine update requested but no machine-wide install record was found; continuing as a normal install');
  end
  else if ChoiceParam = 'updateuser' then
  begin
    if UserFound then
    begin
      SelectExisting('user');
      EnterUpdateMode;
    end
    else
      Log('User update requested but no current-user install record was found; continuing as a normal install');
  end
  else if ChoiceParam = 'update' then
  begin
    if ExistingCount = 1 then
    begin
      SelectExisting(ExistingScope);
      EnterUpdateMode;
    end
    else
      Log('Update requested but install record count is not 1; continuing as a normal install');
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;

  if UpdateMode then
  begin
    if (HigherPage <> nil) and (PageID = HigherPage.ID) then
    begin
      Result := not SkipBecauseHigher;
      Exit;
    end;
    if SkipBecauseHigher then
    begin
      Result := True;
      Exit;
    end;
    case PageID of
      wpWelcome, wpLicense, wpPassword, wpInfoBefore, wpUserInfo,
      wpSelectDir, wpSelectComponents, wpSelectProgramGroup, wpSelectTasks,
      wpReady, wpInfoAfter:
        Result := True;
    end;
    Exit;
  end;

  if PageID = wpWelcome then
    Result := True
  else if (HigherPage <> nil) and (PageID = HigherPage.ID) then
    Result := True;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (ModePage <> nil) and (CurPageID = ModePage.ID) then
  begin
    WizardForm.NextButton.Visible := False;
    WizardForm.BackButton.Visible := False;
    WizardForm.CancelButton.Visible := True;
  end
  else if (HigherPage <> nil) and (CurPageID = HigherPage.ID) then
  begin
    WizardForm.NextButton.Visible := True;
    WizardForm.NextButton.Caption := SetupMessage(msgButtonFinish);
    WizardForm.BackButton.Visible := False;
    WizardForm.CancelButton.Visible := False;
  end
  else if CurPageID = wpInstalling then
  begin
    // 安装进行中：Inno 默认会隐藏 Next 按钮且保持 Enabled=True，
    // 这里若只是重新显示而不禁用，按钮会变成可点击的“下一步”。
    // 保持可见但明确禁用，安装完成进入 wpFinished 后 Inno 会重新启用。
    WizardForm.NextButton.Visible := True;
    WizardForm.NextButton.Enabled := False;
    WizardForm.BackButton.Visible := False;
    WizardForm.CancelButton.Visible := True;
  end
  else
  begin
    WizardForm.NextButton.Visible := True;
    if UpdateMode or (CurPageID = wpFinished) then
      WizardForm.BackButton.Visible := False
    else
      WizardForm.BackButton.Visible := True;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (HigherPage <> nil) and (CurPageID = HigherPage.ID) then
  begin
    if HigherCheck.Checked then
      LaunchExistingApp;
    CloseWizardQuietly;
    Result := False;
  end;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if CloseQuietly then
    Confirm := False;
end;
