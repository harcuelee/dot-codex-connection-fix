@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" || exit /b 1
if exist "DotProxy.exe" (
    echo DotProxy.exe already exists. Move it first to keep your previous build.
    goto failed
)
if not exist "DotProxy.cs" (
    echo Missing DotProxy.cs. Extract the entire ZIP first.
    goto failed
)
set "NET=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%NET%\csc.exe" set "NET=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%NET%\csc.exe" (
    echo Missing the Windows .NET Framework C# compiler. Check .NET Framework 4.7.2 or later.
    goto failed
)
"%NET%\csc.exe" /nologo /noconfig /nostdlib+ /target:winexe /optimize+ /codepage:65001 ^
  /reference:"%NET%\mscorlib.dll" /reference:"%NET%\System.dll" /reference:"%NET%\System.Core.dll" ^
  /reference:"%NET%\System.Drawing.dll" /reference:"%NET%\System.Windows.Forms.dll" ^
  /out:DotProxy.exe DotProxy.cs
if errorlevel 1 goto failed
if not exist "DotProxy.exe" goto failed
echo Built DotProxy.exe. Fully quit ChatGPT, then open DotProxy.exe.
popd
exit /b 0

:failed
echo Build stopped. See README.md for troubleshooting.
popd
pause
exit /b 1
