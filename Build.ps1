param([switch]$Package,[switch]$Portable)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$build=Join-Path $PSScriptRoot '_build'
$dest=Join-Path $build 'runtime'
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Get-PinnedArchive($name,$url,$sha) {
 $archive=Join-Path $build $name
 if (!(Test-Path -LiteralPath $archive)){Invoke-WebRequest -Uri $url -OutFile $archive}
 if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sha){throw "Dependency hash mismatch: $name"}
 return [IO.Compression.ZipFile]::OpenRead($archive)
}
function Copy-Entry($zip,$entry,$target) {
 $part=$zip.GetEntry($entry)
 if(!$part){throw "Missing $entry"}
 [IO.Compression.ZipFileExtensions]::ExtractToFile($part,$target,$true)
}
$engineFiles=@('audiocpp_cli.exe','msvcp140.dll','msvcp140_codecvt_ids.dll','vcomp140.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE')
if(@($engineFiles | Where-Object {!(Test-Path -LiteralPath (Join-Path $dest $_))}).Count -gt 0){
 $z=Get-PinnedArchive 'audio.zip' 'https://github.com/0xShug0/audio.cpp/releases/download/v0.9.6/audio-v0.9.6-bin-windows-x64-vulkan-portable.zip' '8CFBD5A3A3C655DBB752972E548424D761CBD598AD7EA0903B77DBBA0F202C3E'
 try{foreach($f in $engineFiles){Copy-Entry $z $f (Join-Path $dest $f)}}finally{$z.Dispose()}
}
if(!(Test-Path -LiteralPath (Join-Path $dest 'NAudio.dll'))){
 $z=Get-PinnedArchive 'NAudio.zip' 'https://api.nuget.org/v3-flatcontainer/naudio/1.10.0/naudio.1.10.0.nupkg' 'E4A80EED41DAD794695F9C114432DE4667D20BDFA80825AA94D159708CF29217'
 try{Copy-Entry $z 'lib/net35/NAudio.dll' (Join-Path $dest 'NAudio.dll')}finally{$z.Dispose()}
}
Copy-Item -LiteralPath 'assets/example.m4a','assets/NAudio-LICENSE.txt' -Destination $dest -Force
$fw=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$refs=@('System.dll','System.Core.dll','System.Xaml.dll','System.Web.Extensions.dll','System.Xml.dll','System.Xml.Linq.dll','System.IO.Compression.dll','Microsoft.VisualBasic.dll','System.Windows.Forms.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll') | ForEach-Object { '/reference:'+(Join-Path $fw $_) }
$compile=@('/nologo','/optimize+','/platform:x64','/target:winexe','/codepage:65001','/win32icon:assets/MeetingDesk.ico','/resource:Shell.xaml,Shell.xaml',"/reference:$dest\NAudio.dll")+$refs
$compile+='/resource:FolderImport.xaml,FolderImport.xaml'
$sources=@('App.cs','Audio.cs','Minutes.cs','Mcp.cs','ModelStore.cs','ModelDialog.cs','FolderDocuments.cs','GlossaryImport.cs','GlossaryMerge.cs','FolderImportWindow.cs')
$compiler=Join-Path $fw 'csc.exe'
& $compiler $compile "/out:$dest\MeetingDesk.exe" $sources
if($LASTEXITCODE -ne 0){throw 'Application build failed'}
if($Portable){
 $packer=Join-Path $build 'Pack.exe'
 & $compiler /nologo /optimize+ /platform:x64 /codepage:65001 /define:BUNDLE_BUILD "/out:$packer" Bundle.cs
 if($LASTEXITCODE -ne 0){throw 'Bundle compiler failed'}
 $bundle=Join-Path $build 'runtime.bundle'
 & $packer $dest $bundle
 if($LASTEXITCODE -ne 0){throw 'Runtime compression failed'}
 $release=Join-Path $build 'release'
 New-Item -ItemType Directory -Path $release -Force | Out-Null
 & $compiler $compile /define:PORTABLE "/resource:$bundle,runtime.bundle" "/out:$release\MeetingDesk.exe" $sources Bundle.cs
 if($LASTEXITCODE -ne 0){throw 'Portable build failed'}
}
if($Package){
 $iscc=Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'
 if(!(Test-Path -LiteralPath $iscc)){$iscc=(Get-Command iscc.exe -ErrorAction Stop).Source}
 & $iscc /Qp Installer.iss
 if($LASTEXITCODE -ne 0){throw 'Installer build failed'}
}
} finally { Pop-Location }
