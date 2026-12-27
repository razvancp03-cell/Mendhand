# Construieste pachetul MSIX pentru Microsoft Store, cu componenta de impachetare inclusa in Windows.
# Fara parametri iese un pachet nesemnat, doar pentru teste locale. Pentru Store, -Nume, -Editor si -NumeEditor
# se copiaza din Partner Center (Product identity). Versiunea trebuie sa inceapa de la 1 si sa se termine in 0.
param(
  [string]$Nume = 'Mendhand.Test',
  [string]$Editor = 'CN=Mendhand Test, OID.2.25.311729368913984317654407730594956997722=1',
  [string]$NumeEditor = 'Mendhand contributors',
  [string]$Versiune = '1.0.0.0',
  [string]$CuTeste  # dosar cu Teste.exe; doar pentru pachetul de proba
)
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'pachet'; $stage = Join-Path $out 'continut'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
$null = New-Item -ItemType Directory -Force "$stage\Assets"

& (Join-Path $PSScriptRoot 'compileaza.ps1'); if ($LASTEXITCODE -ne 0) { exit 1 }
foreach ($f in 'Mendhand.exe', 'LICENSE', 'CONFIDENTIALITATE.md') { Copy-Item (Join-Path $PSScriptRoot $f) $stage }
if ($CuTeste) { Copy-Item (Join-Path $CuTeste 'Teste.exe') $stage }

Add-Type -AssemblyName System.Drawing
$src = [Drawing.Image]::FromFile((Join-Path $PSScriptRoot 'pictograma.png'))
foreach ($a in @(@('StoreLogo', 50, 50), @('Square44x44Logo', 44, 44), @('Square150x150Logo', 150, 96))) {
  $bmp = New-Object Drawing.Bitmap $a[1], $a[1]; $g = [Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $m = ($a[1] - $a[2]) / 2
  $g.DrawImage($src, [single]$m, [single]$m, [single]$a[2], [single]$a[2])
  $bmp.Save("$stage\Assets\$($a[0]).png", [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
}
$src.Dispose()

$esc = { param($s) [Security.SecurityElement]::Escape($s) }
$test = if ($CuTeste) { @'

    <Application Id="Teste" Executable="Teste.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="Mendhand Teste" Description="Teste" BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png" AppListEntry="none"/>
    </Application>
'@ } else { '' }
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap rescap">
  <Identity Name="$(& $esc $Nume)" Publisher="$(& $esc $Editor)" Version="$Versiune" ProcessorArchitecture="x64"/>
  <Properties>
    <DisplayName>Mendhand</DisplayName>
    <PublisherDisplayName>$(& $esc $NumeEditor)</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0"/></Dependencies>
  <Resources><Resource Language="en-us"/><Resource Language="ro-ro"/></Resources>
  <Applications>
    <Application Id="Mendhand" Executable="Mendhand.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="Mendhand" Description="Free, open-source maintenance app for Windows" BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png"/>
    </Application>$test
  </Applications>
  <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
</Package>
"@
$manifestFile = Join-Path $out 'AppxManifest.xml'
[IO.File]::WriteAllText($manifestFile, $manifest, (New-Object Text.UTF8Encoding $false))

Add-Type -TypeDefinition @'
using System; using System.IO; using System.Runtime.InteropServices; using System.Runtime.InteropServices.ComTypes;
public static class MsixWriter {
  [StructLayout(LayoutKind.Sequential)] struct Settings { public int forceZip32; public IntPtr hash; }
  [ComImport, Guid("beb94909-e451-438b-b5a7-d79e767b75d8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IFactory { IWriter CreatePackageWriter(IStream s, ref Settings o); }
  [ComImport, Guid("9099e33b-246f-41e4-881a-008eb613f858"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IWriter { void AddPayloadFile([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string type, int compression, IStream s); void Close(IStream manifest); }
  [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateStreamOnFileEx(string f, uint mode, uint attr, bool create, IntPtr t, out IStream s);
  [DllImport("urlmon.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void CreateUri(string u, uint flags, IntPtr r, out IntPtr uri);
  static IStream Open(string f, bool write) { IStream s; SHCreateStreamOnFileEx(f, write ? 0x1012u : 0x20u, 0x80, write, IntPtr.Zero, out s); return s; }
  static string Type(string f) { switch (Path.GetExtension(f).ToLowerInvariant()) { case ".exe": return "application/x-msdownload"; case ".png": return "image/png"; default: return "text/plain"; } }
  public static void Write(string dir, string manifest, string target) {
    var o = new Settings(); CreateUri("http://www.w3.org/2001/04/xmlenc#sha256", 1, IntPtr.Zero, out o.hash);
    var factory = (IFactory)Activator.CreateInstance(System.Type.GetTypeFromCLSID(new Guid("5842a140-ff9f-4166-8f5c-62f5b7b0c781")));
    IStream file = Open(target, true);
    try {
      var w = factory.CreatePackageWriter(file, ref o);
      foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) { var s = Open(f, false); w.AddPayloadFile(f.Substring(dir.Length + 1), Type(f), f.EndsWith(".png") ? 0 : 1, s); Marshal.ReleaseComObject(s); }
      var m = Open(manifest, false); w.Close(m); Marshal.ReleaseComObject(m); Marshal.ReleaseComObject(w);
    } finally { Marshal.ReleaseComObject(file); Marshal.Release(o.hash); }
  }
}
'@
$msix = Join-Path $out 'Mendhand.msix'
if (Test-Path $msix) { Remove-Item $msix }
[MsixWriter]::Write($stage, $manifestFile, $msix)
Write-Output "Pachet creat: $msix ($([int]((Get-Item $msix).Length / 1KB)) KB)"
