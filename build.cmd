@echo off
setlocal
pushd "%~dp0"
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" set "compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%compiler%" /nologo /optimize+ /codepage:65001 /target:winexe /platform:anycpu32bitpreferred /win32icon:src\FieldSim.ico /win32manifest:src\app.manifest /out:FieldSim.exe /reference:System.dll /reference:System.Core.dll /resource:src\ImportTemplate.xlsx,ImportTemplate.xlsx /reference:System.Xml.dll /reference:System.Xml.Linq.dll /reference:System.IO.Compression.dll /reference:Microsoft.VisualBasic.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\*.cs
set "result=%errorlevel%"
popd
exit /b %result%
