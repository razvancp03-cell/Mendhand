# Compileaza Mendhand.exe cu compilatorul C# inclus in Windows.
# Cu -Teste <dosar> compileaza si programul de teste in acel dosar.
param([string]$Teste)
$ErrorActionPreference = 'Stop'
$net = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$src = Join-Path $PSScriptRoot 'src'
$refs = @("$net\WPF\PresentationFramework.dll", "$net\WPF\PresentationCore.dll", "$net\WPF\WindowsBase.dll", "$net\System.Xaml.dll",
  "$net\System.Management.dll", "$net\System.Net.Http.dll", "$net\System.Web.Extensions.dll", "$net\Microsoft.CSharp.dll", "$net\System.Core.dll") | ForEach-Object { "/r:$_" }
$common = @('/nologo', '/codepage:65001', '/platform:x64', '/optimize+', "/resource:$src\Main.xaml,Main.xaml") + $refs + @("$src\Engine.cs", "$src\Assistant.cs", "$src\App.cs", "$src\Gaming.cs", "$src\Drivers.cs", "$src\Pages.cs", "$src\Lang.cs")

& "$net\csc.exe" /target:winexe "/win32manifest:$src\app.manifest" "/win32icon:$src\app.ico" "/out:$PSScriptRoot\Mendhand.exe" /main:Mendhand.Program $common
if ($LASTEXITCODE -ne 0) { exit 1 }
if ($Teste) {
  & "$net\csc.exe" /target:exe "/out:$Teste\Teste.exe" /main:Mendhand.Teste $common "$PSScriptRoot\teste\Teste.cs"
  if ($LASTEXITCODE -ne 0) { exit 1 }
}
Write-Output 'Compilare reusita.'
