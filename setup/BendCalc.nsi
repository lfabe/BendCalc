Unicode true
LoadLanguageFile "${NSISDIR}\Contrib\Language files\Russian.nlf"
RequestExecutionLevel user
Name "BendCalc"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\BendCalc"
SetCompressor /SOLID lzma
ShowInstDetails show
ShowUninstDetails show

Page directory
Page instfiles
UninstPage uninstConfirm
UninstPage instfiles

Section "BendCalc"
  SetShellVarContext current
  SetRegView 64
  IfFileExists "$INSTDIR\Uninstall.exe" bendcalc_conflict
  IfFileExists "$INSTDIR\app" bendcalc_conflict
  IfFileExists "$INSTDIR\app\*.*" bendcalc_conflict
  IfFileExists "$SMPROGRAMS\BendCalc.lnk" bendcalc_conflict
  !include "${CHECK_INSTRUCTIONS}"
  SetOverwrite off
  ClearErrors
  !include "${INSTALL_INSTRUCTIONS}"
  IfErrors bendcalc_ioerror
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  IfErrors bendcalc_ioerror
  CreateShortCut "$SMPROGRAMS\BendCalc.lnk" "$INSTDIR\app\BendCalc.Desktop.exe" "" "$INSTDIR\app\BendCalc.Desktop.exe" 0
  IfErrors bendcalc_ioerror
  WriteRegStr HKCU "Software\BendCalc" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "DisplayName" "BendCalc"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "NoRepair" 1
  Goto bendcalc_done
bendcalc_conflict:
  MessageBox MB_OK|MB_ICONEXCLAMATION "BendCalc или одноимённый файл уже существует. Удалите прежнюю версию или выберите пустую папку. Существующие файлы не изменены." /SD IDOK
  SetErrorLevel 2
  Abort
bendcalc_ioerror:
  MessageBox MB_OK|MB_ICONSTOP "Не удалось установить BendCalc. Проверьте свободное место и права записи в выбранную папку." /SD IDOK
  SetErrorLevel 3
  Abort
bendcalc_done:
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  SetRegView 64
  Delete "$SMPROGRAMS\BendCalc.lnk"
  !include "${REMOVE_INSTRUCTIONS}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegValue HKCU "Software\BendCalc" "InstallDir"
  DeleteRegKey /ifempty HKCU "Software\BendCalc"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc"
SectionEnd
