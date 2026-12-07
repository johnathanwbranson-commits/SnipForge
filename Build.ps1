$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /out:IconBuilder.exe IconBuilder.cs
if ($LASTEXITCODE) { throw 'The icon tool did not compile.' }
& .\IconBuilder.exe SnipForge.ico
if ($LASTEXITCODE) { throw 'The icon could not be created.' }
& $csc /nologo /target:winexe /platform:x64 /win32icon:SnipForge.ico /win32manifest:app.manifest /out:SnipForge.exe SnipForge.cs Studio.cs Media.cs Design.cs Editor.cs Annotations.cs RecordingBar.cs GuideDialog.cs GuidePdf.cs
if ($LASTEXITCODE) { throw 'SnipForge did not compile.' }
& $csc /nologo /target:winexe /platform:x64 /win32icon:SnipForge.ico /out:SnipForge-Setup.exe /resource:SnipForge.exe /resource:ReadText.ps1 Setup.cs
if ($LASTEXITCODE) { throw 'The installer did not compile.' }
