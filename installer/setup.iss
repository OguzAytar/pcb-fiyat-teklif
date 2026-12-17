; PCB Fiyat ve Teklif — Inno Setup kurulum betiği
;
; Önce uygulamayı yayımlayın (build.ps1 ikisini birlikte yapar):
;   dotnet publish src/FiyatHesaplama.Wpf -c Release -r win-x64 --self-contained true
;     -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish
; Sonra: ISCC installer\setup.iss  →  artifacts\installer\PcbFiyatTeklif-Setup-<sürüm>.exe
;
; Kullanıcı verisi (%LOCALAPPDATA%\FiyatHesaplama: veritabanı ve yedekler) kurulumla gelmez,
; kaldırmada da silinmez; yeni sürüm kurmak verileri etkilemez.

#define AppName "PCB Fiyat ve Teklif"
#define AppExe "PcbFiyatTeklif.exe"
#define AppPublisher "Oğuz Aytar"
#define AppUrl "https://github.com/OguzAytar/pcb-fiyat-teklif"
#ifndef AppVersion
  #define AppVersion "1.2.0"
#endif

[Setup]
; Sabit kimlik: sonraki sürümler aynı kurulumun üzerine yazar (değiştirmeyin).
AppId={{6B0E8F2A-3C41-4D8E-9A57-1F2C7D4B9E10}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Yönetici izni gerekmez; kullanıcı isterse tüm kullanıcılar için kurabilir.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\artifacts\installer
OutputBaseFilename=PcbFiyatTeklif-Setup-{#AppVersion}
SetupIconFile=..\src\FiyatHesaplama.Wpf\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\artifacts\publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
; Yapay zeka bağlantısı (MCP sunucusu); uygulamadaki "Yapay zeka" sekmesi istemcileri bu exe'ye bağlar.
Source: "..\artifacts\publish\PcbFiyatTeklif.Mcp.exe"; DestDir: "{app}"; Flags: ignoreversion
; QuestPDF yazı tipi arşivi exe'nin yanında olmalı; yoksa PDF üretilemez.
Source: "..\artifacts\publish\questpdf_fonts_lato.br"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
