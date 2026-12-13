@echo off
setlocal
set "sourceDir=%~dp0"
set "buildDir=%TEMP%\RitmoFoco-build-%RANDOM%-%RANDOM%"
mkdir "%buildDir%" || exit /b 1
pushd "%buildDir%" || exit /b 1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /out:RitmoFoco.exe "/win32icon:%sourceDir%RitmoFoco.ico" "/resource:%sourceDir%Session.ps1,Session.ps1" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.Linq.dll "%sourceDir%RitmoFoco.cs" "%sourceDir%Autorizacao.cs" "%sourceDir%Profiles.cs" "%sourceDir%GuidedTrial.cs"
if errorlevel 1 goto failed
copy /y RitmoFoco.exe "%sourceDir%RitmoFoco.exe" >nul || goto built
del RitmoFoco.exe
popd
rd "%buildDir%"
exit /b 0
:built
echo Executavel compilado em "%buildDir%\RitmoFoco.exe". A pasta do projeto recusou a copia.
popd
exit /b 0
:failed
popd
exit /b 1
