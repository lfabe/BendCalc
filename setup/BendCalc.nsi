Unicode true
RequestExecutionLevel user
Name "BendCalc"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\BendCalc"
InstallDirRegKey HKCU "Software\BendCalc" "InstallDir"
SetCompressor /SOLID lzma
ShowInstDetails show
ShowUninstDetails show

Page directory
Page instfiles
UninstPage uninstConfirm
UninstPage instfiles

Section "BendCalc"
  SetShellVarContext current
  !include "${INSTALL_INSTRUCTIONS}"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortCut "$SMPROGRAMS\BendCalc.lnk" "$INSTDIR\app\BendCalc.Desktop.exe" "" "$INSTDIR\app\BendCalc.Desktop.exe" 0
  WriteRegStr HKCU "Software\BendCalc" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "DisplayName" "BendCalc"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc" "NoRepair" 1
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  Delete "$SMPROGRAMS\BendCalc.lnk"
  !include "${REMOVE_INSTRUCTIONS}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegValue HKCU "Software\BendCalc" "InstallDir"
  DeleteRegKey /ifempty HKCU "Software\BendCalc"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BendCalc"
SectionEnd
