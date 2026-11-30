; NimaTranslation installer (Inno Setup 6). Built by scripts/build.ps1, which passes:
;   /DAppVersion=1.2.3  /DNumVersion=1.2.3.0  /DStage=<staged files>  /DLangs=<generated langs.iss>  /DOutDir=<dist>
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef NumVersion
  #define NumVersion "0.0.0.0"
#endif

#define SteamAppId "3224600"
#define GameExe "Am I Nima.exe"
#define PluginDir "{app}\BepInEx\plugins\NimaTranslation"

[Setup]
AppId={{6F3C2A9E-5B1D-4E7A-9C42-1D8E0B7A3F51}
AppName=Am I Nima — NimaTranslation
AppVersion={#AppVersion}
AppVerName=Am I Nima — NimaTranslation {#AppVersion}
AppPublisher=NimaTranslation
VersionInfoVersion={#NumVersion}
DefaultDirName={code:GetGameDir}
AppendDefaultDirName=no
DirExistsWarning=no
DisableProgramGroupPage=yes
DisableReadyPage=no
UsePreviousAppDir=yes
Uninstallable=yes
UninstallFilesDir={app}\NimaTranslation-uninstall
UninstallDisplayName=Am I Nima — NimaTranslation (translations)
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline
OutputDir={#OutDir}
OutputBaseFilename=NimaTranslation-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage
CloseApplications=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "pt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "zh"; MessagesFile: "isl\ChineseSimplified.isl"

[CustomMessages]
NotGame=This folder does not contain "Am I Nima.exe".%n%nChoose the game folder: Steam → Library → Am I Nima → right click → Manage → Browse local files.
ru.NotGame=В этой папке нет «Am I Nima.exe».%n%nВыберите папку игры: Steam → Библиотека → Am I Nima → правый щелчок → Управление → Просмотреть локальные файлы.
DirHint=Folder of the game (the one with "Am I Nima.exe"). It was detected automatically if Steam knows it.
ru.DirHint=Папка игры (та, где лежит «Am I Nima.exe»). Если игра установлена через Steam, папка найдена автоматически.
LangsType=All languages
ru.LangsType=Все языки
CustomType=Choose languages
ru.CustomType=Выбрать языки
CoreComp=Translation plugin (required)
ru.CoreComp=Плагин перевода (обязательно)
LaunchGame=Launch the game via Steam
ru.LaunchGame=Запустить игру через Steam
HowTo=Choose the language in the game: Settings → Display → Language.
ru.HowTo=Язык выбирается в игре: Settings → Display → Language.

[Types]
Name: "full"; Description: "{cm:LangsType}"
Name: "custom"; Description: "{cm:CustomType}"; Flags: iscustom

[Components]
Name: "core"; Description: "{cm:CoreComp}"; Types: full custom; Flags: fixed
#include Langs

[InstallDelete]
; languages are replaced as a whole, so removed/unselected ones do not linger
Type: filesandordirs; Name: "{#PluginDir}\languages"

[Files]
; BepInEx 5 — only when the game has no BepInEx yet (an existing one is left untouched)
Source: "{#Stage}\winhttp.dll"; DestDir: "{app}"; Check: NeedBepInEx; Flags: ignoreversion
Source: "{#Stage}\doorstop_config.ini"; DestDir: "{app}"; Check: NeedBepInEx; Flags: ignoreversion
Source: "{#Stage}\.doorstop_version"; DestDir: "{app}"; Check: NeedBepInEx; Flags: ignoreversion
Source: "{#Stage}\changelog.txt"; DestDir: "{app}"; Check: NeedBepInEx; Flags: ignoreversion
Source: "{#Stage}\BepInEx\core\*"; DestDir: "{app}\BepInEx\core"; Check: NeedBepInEx; Flags: ignoreversion recursesubdirs createallsubdirs
; plugin
Source: "{#Stage}\BepInEx\plugins\NimaTranslation\NimaTranslation.dll"; DestDir: "{#PluginDir}"; Components: core; Flags: ignoreversion
Source: "{#Stage}\BepInEx\plugins\NimaTranslation\README.md"; DestDir: "{#PluginDir}"; Components: core; Flags: ignoreversion
Source: "{#Stage}\README.txt"; DestDir: "{#PluginDir}"; Components: core; Flags: ignoreversion
Source: "{#Stage}\README_RU.txt"; DestDir: "{#PluginDir}"; Components: core; Flags: ignoreversion

[UninstallDelete]
Type: filesandordirs; Name: "{#PluginDir}"
Type: files; Name: "{app}\BepInEx\config\aminima.nimatranslation.cfg"
Type: files; Name: "{app}\BepInEx\NimaTranslation-*.log"
Type: files; Name: "{app}\BepInEx\NimaTranslation-cmd.txt"

[Run]
Filename: "steam://rungameid/{#SteamAppId}"; Description: "{cm:LaunchGame}"; Flags: shellexec postinstall nowait skipifsilent unchecked

[Code]
var
  InstallBepInEx: Boolean;

function GameOk(const Dir: String): Boolean;
begin
  Result := (Dir <> '') and FileExists(AddBackslash(Dir) + '{#GameExe}');
end;

{ Steam library list: lines like  "path"  "D:\\SteamLibrary" }
function FromLibraries(SteamDir: String): String;
var
  Lines: TArrayOfString;
  I, Q: Integer;
  S, Dir: String;
begin
  Result := '';
  StringChangeEx(SteamDir, '/', '\', True);
  if not LoadStringsFromFile(AddBackslash(SteamDir) + 'steamapps\libraryfolders.vdf', Lines) then
    Exit;
  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    S := Trim(Lines[I]);
    if Pos('"path"', S) = 1 then
    begin
      S := Trim(Copy(S, 7, Length(S)));
      if (Length(S) > 2) and (S[1] = '"') then
      begin
        S := Copy(S, 2, Length(S) - 1);
        Q := Pos('"', S);
        if Q > 0 then S := Copy(S, 1, Q - 1);
        StringChangeEx(S, '\\', '\', True);
        Dir := AddBackslash(S) + 'steamapps\common\Am I Nima';
        if GameOk(Dir) then
        begin
          Result := Dir;
          Exit;
        end;
      end;
    end;
  end;
end;

function FindGame(): String;
var
  S: String;
  Key: String;
begin
  Key := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App {#SteamAppId}';
  if IsWin64 and RegQueryStringValue(HKLM64, Key, 'InstallLocation', S) and GameOk(S) then begin Result := S; Exit; end;
  if RegQueryStringValue(HKLM, Key, 'InstallLocation', S) and GameOk(S) then begin Result := S; Exit; end;
  if RegQueryStringValue(HKCU, 'Software\Valve\Steam', 'SteamPath', S) then
  begin
    Result := FromLibraries(S);
    if Result <> '' then Exit;
  end;
  if RegQueryStringValue(HKLM, 'SOFTWARE\Valve\Steam', 'InstallPath', S) then
  begin
    Result := FromLibraries(S);
    if Result <> '' then Exit;
  end;
  Result := ExpandConstant('{commonpf32}\Steam\steamapps\common\Am I Nima');
end;

function GetGameDir(Param: String): String;
begin
  Result := FindGame();
end;

function NeedBepInEx(): Boolean;
begin
  Result := InstallBepInEx;
end;

procedure InitializeWizard();
begin
  WizardForm.SelectDirLabel.Caption := CustomMessage('DirHint');
  WizardForm.FinishedLabel.Caption := WizardForm.FinishedLabel.Caption + #13#10#13#10 + CustomMessage('HowTo');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and not GameOk(WizardDirValue) then
  begin
    MsgBox(CustomMessage('NotGame'), mbError, MB_OK);
    Result := False;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    InstallBepInEx := not FileExists(ExpandConstant('{app}\BepInEx\core\BepInEx.dll'));
end;

{ After uninstall: if BepInEx was ours (its winhttp.dll is gone now) and no other plugins remain, remove its leftovers. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  App: String;
  FindRec: TFindRec;
  Other: Boolean;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  App := ExpandConstant('{app}');
  if FileExists(App + '\winhttp.dll') or not DirExists(App + '\BepInEx') then Exit;
  Other := False;
  if FindFirst(App + '\BepInEx\plugins\*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') then Other := True;
      until Other or not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
  if not Other then DelTree(App + '\BepInEx', True, True, True);
end;
