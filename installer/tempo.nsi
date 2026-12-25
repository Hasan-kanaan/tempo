Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"

!define APPNAME "Tempo"
!ifndef VERSION
  !define VERSION "1.3.1"
!endif
!define PUBLISHER "Hasan Kanaan"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Tempo"

Name "${APPNAME}"
OutFile "Tempo-Setup-${VERSION}.exe"
InstallDir "$LOCALAPPDATA\Programs\Tempo"
InstallDirRegKey HKCU "Software\Tempo" "InstallDir"
RequestExecutionLevel user
SetCompressor /SOLID lzma
BrandingText "Tempo ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${APPNAME}"
VIAddVersionKey "FileDescription" "Tempo setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "LegalCopyright" "${PUBLISHER}"

!define MUI_ICON "tempo.ico"
!define MUI_UNICON "tempo.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Install Tempo"
!define MUI_WELCOMEPAGE_TEXT "Tempo is a macro and auto clicker for Windows, with game notes, timers and an in-game overlay.$\r$\n$\r$\nIt installs just for you (no admin needed) and takes about a minute."
!define MUI_LICENSEPAGE_TEXT_TOP "Please read how Tempo handles your data."
!define MUI_LICENSEPAGE_TEXT_BOTTOM "Click Next to continue."
!define MUI_LICENSEPAGE_BUTTON "&Next >"
!define MUI_FINISHPAGE_RUN "$INSTDIR\Tempo.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Open Tempo now"

!insertmacro MUI_PAGE_WELCOME
!define MUI_PAGE_HEADER_TEXT "Privacy"
!define MUI_PAGE_HEADER_SUBTEXT "What Tempo reads, stores and sends."
!insertmacro MUI_PAGE_LICENSE "PRIVACY.txt"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

; Closes a running Tempo so its file can be replaced or removed.
!macro CloseTempo UN
Function ${UN}CloseTempo
  ; Ask it to exit. This also works when Tempo runs as administrator, where taskkill isn't allowed to (this setup isn't admin).
  System::Call 'kernel32::OpenEventW(i 0x0002, i 0, w "Tempo.Macro.Quit") p .r0'
  ${If} $0 P<> 0
    System::Call 'kernel32::SetEvent(p r0)'
    System::Call 'kernel32::CloseHandle(p r0)'
    StrCpy $1 0
    ${Do}
      Sleep 250
      IntOp $1 $1 + 1
      Call ${UN}TempoLocked
      ${If} $0 == 0
        ${Break}
      ${EndIf}
    ${LoopUntil} $1 >= 24
  ${EndIf}
  ; Older versions don't know that signal, and one that hangs won't answer it.
  nsExec::Exec 'taskkill /IM Tempo.exe /F'
  Pop $0
  Sleep 500
  ${Do}
    Call ${UN}TempoLocked
    ${If} $0 == 0
      ${Break}
    ${EndIf}
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Tempo is still open.$\r$\n$\r$\nRight-click its icon next to the clock, choose Exit, then click Retry." /SD IDCANCEL IDRETRY +2
    Abort
  ${Loop}
FunctionEnd

; $0 = 1 while Tempo.exe is in use (Windows doesn't allow writing to a running program)
Function ${UN}TempoLocked
  StrCpy $0 0
  ${If} ${FileExists} "$INSTDIR\Tempo.exe"
    ClearErrors
    FileOpen $2 "$INSTDIR\Tempo.exe" a
    ${If} ${Errors}
      StrCpy $0 1
    ${Else}
      FileClose $2
    ${EndIf}
  ${EndIf}
FunctionEnd
!macroend
!insertmacro CloseTempo ""
!insertmacro CloseTempo "un."

Section "Tempo (required)" SecMain
  SectionIn RO
  Call CloseTempo
  SetOutPath "$INSTDIR"
  File "Tempo.exe"
  File "PRIVACY.txt"
  WriteUninstaller "$INSTDIR\Uninstall Tempo.exe"
  CreateDirectory "$SMPROGRAMS\Tempo"
  CreateShortcut "$SMPROGRAMS\Tempo\Tempo.lnk" "$INSTDIR\Tempo.exe"
  CreateShortcut "$SMPROGRAMS\Tempo\Uninstall Tempo.lnk" "$INSTDIR\Uninstall Tempo.exe"
  WriteRegStr HKCU "Software\Tempo" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "Tempo"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\Tempo.exe"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall Tempo.exe"'
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "EstimatedSize" 66000
  ; a quiet install is an in-app update: open the new version straight away
  IfSilent 0 +2
    Exec '"$INSTDIR\Tempo.exe"'
SectionEnd

Section "Desktop shortcut" SecDesktop
  ; updates don't bring back a shortcut you deleted
  IfSilent +2
  CreateShortcut "$DESKTOP\Tempo.lnk" "$INSTDIR\Tempo.exe"
SectionEnd

Section "Uninstall"
  Call un.CloseTempo
  ; the logon task that "Start with Windows" uses together with "Run as administrator"
  ReadRegStr $3 HKCU "Software\Tempo" "StartupTask"
  ${If} $3 != ""
    nsExec::Exec 'schtasks /Delete /TN "$3" /F'
    Pop $0
    ${If} $0 != 0
      ; only an administrator can remove it, so Windows asks for permission here
      ExecShellWait "runas" "schtasks.exe" '/Delete /TN "$3" /F' SW_HIDE
    ${EndIf}
  ${EndIf}
  Delete "$INSTDIR\Tempo.exe"
  Delete "$INSTDIR\PRIVACY.txt"
  Delete "$INSTDIR\Uninstall Tempo.exe"
  ; a folder can't be removed while it is the current one
  SetOutPath "$TEMP"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\Tempo\Tempo.lnk"
  Delete "$SMPROGRAMS\Tempo\Uninstall Tempo.lnk"
  RMDir "$SMPROGRAMS\Tempo"
  Delete "$DESKTOP\Tempo.lnk"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Tempo"
  DeleteRegKey HKCU "${UNINSTKEY}"
  DeleteRegKey HKCU "Software\Tempo"
SectionEnd
