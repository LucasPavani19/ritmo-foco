@echo off
setlocal
set "sourceDir=%~dp0"
set "buildDir=%TEMP%\RitmoFoco-build-%RANDOM%-%RANDOM%"
set "compilerOptions=/target:winexe /out:RitmoFoco.exe"
set "extraSource="
if /i "%~1"=="test" (
    set "compilerOptions=/target:exe /main:RitmoFoco.Check /out:RitmoFoco.Check.exe"
    set extraSource="%sourceDir%Check.cs"
)
mkdir "%buildDir%" || exit /b 1
pushd "%buildDir%" || exit /b 1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo %compilerOptions% /platform:x64 /optimize+ /codepage:65001 "/win32icon:%sourceDir%RitmoFoco.ico" "/win32manifest:%sourceDir%RitmoFoco.manifest" "/resource:%sourceDir%Visual\serra.png,serra.png" "/resource:%sourceDir%Session.ps1,Session.ps1" "/resource:%sourceDir%Privacidade.txt,Privacidade.txt" "/resource:%sourceDir%Audio\LICENCAS.txt,LICENCAS.txt" "%sourceDir%Privacidade.cs" %extraSource% /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.Linq.dll "%sourceDir%RitmoFoco.cs" "%sourceDir%Autorizacao.cs" "%sourceDir%Profiles.cs" "%sourceDir%GuidedTrial.cs" "%sourceDir%Pomodoro.cs" "%sourceDir%FocusAudio.cs" "%sourceDir%FocusStats.cs" "/reference:%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll" "/reference:%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" "/resource:%sourceDir%Audio\rain.mp3,rain.mp3" "/resource:%sourceDir%Audio\ocean.mp3,ocean.mp3" "/resource:%sourceDir%Audio\birds.mp3,birds.mp3" "/resource:%sourceDir%Audio\fire.mp3,fire.mp3" "/resource:%sourceDir%Audio\piano.mp3,piano.mp3"
if errorlevel 1 goto failed
if /i "%~1"=="test" (
    if not exist "%sourceDir%dist" mkdir "%sourceDir%dist" || goto failed
    copy /y RitmoFoco.Check.exe "%sourceDir%dist\RitmoFoco.Check.exe" >nul || goto failed
    del RitmoFoco.Check.exe
    popd
    rd "%buildDir%"
    exit /b 0
)
copy /y RitmoFoco.exe "%sourceDir%RitmoFoco.exe" >nul || goto built
del RitmoFoco.exe
popd
rd "%buildDir%"
exit /b 0
:built
echo Executavel compilado em "%buildDir%\RitmoFoco.exe". A pasta do projeto recusou a copia.
popd
exit /b 1
:failed
popd
exit /b 1
