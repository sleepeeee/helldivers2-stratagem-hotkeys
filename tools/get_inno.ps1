# Download the official Inno Setup 7.1.1, check its hash, install it portable in .tools/inno (nothing goes into the system).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (Test-Path "$root\.tools\inno\ISCC.exe") { exit 0 }
New-Item -ItemType Directory -Force "$root\.tools\dl" | Out-Null
$f = "$root\.tools\dl\is.exe"
Invoke-WebRequest 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe' -OutFile $f -UseBasicParsing
if ((Get-FileHash $f -Algorithm SHA256).Hash -ne '8A5A6711C3766A6E5FB74F280BA0E3551E719CE94538D901FDBD1F8F9920B3F0') { throw 'Inno Setup hash mismatch' }
Start-Process $f "/PORTABLE=1 /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=`"$root\.tools\inno`"" -Wait
if (-not (Test-Path "$root\.tools\inno\ISCC.exe")) { throw 'Inno Setup not installed' }
