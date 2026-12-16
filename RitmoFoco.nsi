; coding: UTF-8
Unicode true
RequestExecutionLevel admin
SetCompressor /SOLID lzma

!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"

!ifndef APP_BINARY
  !error "Informe APP_BINARY."
!endif
!ifndef APP_SHA256
  !error "Informe APP_SHA256."
!endif
!ifndef APP_VERSION
  !error "Informe APP_VERSION."
!endif
!ifndef PRIVACY_DATA
  !error "Informe PRIVACY_DATA com o texto UTF-16 gerado por Compilar-Instalador.ps1."
!endif
!ifndef OUT_FILE
  !error "Informe OUT_FILE."
!endif

Name "Ritmo Foco ${PRODUCT_VERSION}"
OutFile "${OUT_FILE}"
InstallDir "$PROGRAMFILES64\Ritmo Foco"
Icon "RitmoFoco.ico"
UninstallIcon "RitmoFoco.ico"
VIProductVersion "${APP_VERSION}"
VIAddVersionKey /LANG=1046 "ProductName" "Ritmo Foco"
VIAddVersionKey /LANG=1046 "FileDescription" "Instalador do Ritmo Foco"
VIAddVersionKey /LANG=1046 "ProductVersion" "${PRODUCT_VERSION}"
VIAddVersionKey /LANG=1046 "CompanyName" "Ritmo Foco"
VIAddVersionKey /LANG=1046 "FileVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=1046 "LegalCopyright" "Ritmo Foco"

!define MUI_WELCOMEPAGE_TITLE "Instalar o Ritmo Foco"
!define MUI_WELCOMEPAGE_TEXT "O Ritmo Foco ajuda você a reservar tempo para o que importa.$\r$\n$\r$\nA instalação usa a permissão de administrador para configurar o bloqueio de sites e a liberação automática no Windows.$\r$\n$\r$\nSe já estiver instalado, feche a janela do Ritmo Foco e continue. A atualização preserva seus perfis e o bloqueio em andamento."
!define MUI_FINISHPAGE_TITLE "Ritmo Foco pronto para usar"
!define MUI_FINISHPAGE_TEXT "Abra o Ritmo Foco pelo menu Iniciar. Se você já tem um atalho, ele abre a versão atualizada.$\r$\n$\r$\nPara começar, experimente Testar bloqueio."
!insertmacro MUI_PAGE_WELCOME
!define MUI_PAGE_HEADER_TEXT "Privacidade e permissões"
!define MUI_PAGE_HEADER_SUBTEXT "Confira as alterações antes de instalar."
!define MUI_LICENSEPAGE_TEXT_TOP "O bloqueio de sites afeta todas as contas deste computador."
!define MUI_LICENSEPAGE_TEXT_BOTTOM "Ao instalar, você autoriza as alterações descritas acima."
!define MUI_LICENSEPAGE_BUTTON "Instalar"
!insertmacro MUI_PAGE_LICENSE "${PRIVACY_DATA}"
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Iniciar Ritmo Foco"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchRitmoFoco
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "Feche o aplicativo. A remoção encerra o foco de todas as contas e libera os sites. Perfis e preferências serão mantidos. Para apagá-los antes de remover, abra Privacidade e sons no aplicativo."
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "PortugueseBR"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "O Ritmo Foco precisa do Windows de 64 bits." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
FunctionEnd

!macro RunBackend RunName Args
  rf_retry_${RunName}:
  ${DisableX64FSRedirection}
  nsExec::ExecToStack '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "$PLUGINSDIR\Instalar.ps1" -Assistente ${Args}'
  ${EnableX64FSRedirection}
  Pop $0
  Pop $1
  ${If} $0 == 21
    MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION "Feche a janela do Ritmo Foco e clique em Tentar novamente. Seus sites continuam bloqueados durante a atualização." /SD IDCANCEL IDRETRY rf_retry_${RunName}
  ${ElseIf} $0 != 0
    DetailPrint "$1"
    MessageBox MB_OK|MB_ICONSTOP "A operação não foi concluída.$\r$\n$\r$\n$1" /SD IDOK
  ${EndIf}
  ${If} $0 != 0
    SetErrorLevel 1
    Abort
  ${EndIf}
!macroend

Function LaunchRitmoFoco
  ${DisableX64FSRedirection}
  nsExec::ExecToStack '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "$PLUGINSDIR\Abrir-RitmoFoco.ps1"'
  ${EnableX64FSRedirection}
  Pop $0
  Pop $1
  ${If} $0 != 0
    MessageBox MB_OK|MB_ICONINFORMATION "Abra o Ritmo Foco pelo menu Iniciar."
  ${EndIf}
FunctionEnd

Section "Instalar"
  ; NSIS cria o diretório de plug-ins restrito para preparar os arquivos elevados.
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File /oname=RitmoFoco.exe "${APP_BINARY}"
  File "Instalar.ps1"
  File "Abrir-RitmoFoco.ps1"
  WriteUninstaller "$PLUGINSDIR\Desinstalar.exe"
  !insertmacro RunBackend Install "-Sha256 ${APP_SHA256} -RegistrarNoWindows"
SectionEnd

Section "Uninstall"
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "Instalar.ps1"
  File "Session.ps1"
  !insertmacro RunBackend Remove "-Desinstalar"
SectionEnd
