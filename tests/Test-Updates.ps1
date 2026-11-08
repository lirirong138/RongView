param([switch]$SkipProcessTest)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$out=Join-Path $root ('artifacts\updates\run-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $out -Force | Out-Null
$framework="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc=Join-Path $framework 'csc.exe'
$refs=@('System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Web.Extensions.dll','System.Windows.Forms.dll') | ForEach-Object { '/reference:'+(Join-Path $framework $_) }
# Each run has a throwaway trust root. Production signing secrets are never read by tests.
$rsa=[Security.Cryptography.RSACryptoServiceProvider]::new(2048); $rsa.PersistKeyInCsp=$false
try {
    [IO.File]::WriteAllText((Join-Path $out 'test-key.xml'),$rsa.ToXmlString($true))
    $trust='namespace RongView { internal static class UpdateTrust { internal const string PublicKey = "'+$rsa.ToXmlString($false)+'"; } }'
    [IO.File]::WriteAllText((Join-Path $out 'TestTrust.cs'),$trust)
} finally { $rsa.Dispose() }
$protocol=Join-Path $root 'src\RongView\Services\UpdateProtocol.cs'
$installer=Join-Path $root 'src\Updater\UpdateInstaller.cs'
$shared=@($protocol,$installer,(Join-Path $out 'TestTrust.cs'))
& $csc /nologo /target:winexe "/out:$(Join-Path $out 'RongView.Updater.exe')" $refs $shared (Join-Path $root 'src\Updater\Program.cs')
if($LASTEXITCODE -ne 0) { throw 'Updater test compilation failed' }
foreach($version in @('1.1.1','1.2.0')) {
    $stub=@'
using System; using System.IO; using System.Threading; using System.Reflection;
[assembly: AssemblyCompany("RongView")]
[assembly: AssemblyFileVersion("VERSION.0")]
[assembly: AssemblyInformationalVersion("VERSION")]
class Stub { static void Main() { var root=AppDomain.CurrentDomain.BaseDirectory; File.WriteAllText(Path.Combine(root,"started.txt"),"VERSION"); if("VERSION"=="1.1.1") { var end=DateTime.UtcNow.AddSeconds(40); while(!File.Exists(Path.Combine(root,"exit.signal")) && DateTime.UtcNow<end) Thread.Sleep(50); } } }
'@
    [IO.File]::WriteAllText((Join-Path $out ($version+'.cs')),$stub.Replace('VERSION',$version))
    & $csc /nologo /target:winexe "/out:$(Join-Path $out ($version+'.exe'))" (Join-Path $out ($version+'.cs'))
    if($LASTEXITCODE -ne 0) { throw 'Fixture compilation failed' }
}
$exe=Join-Path $out 'UpdateHarness.exe'
& $csc /nologo /target:exe /main:UpdateHarness "/out:$exe" $refs $shared `
    (Join-Path $root 'src\RongView\Services\UpdateService.cs') (Join-Path $root 'tests\harnesses\UpdateHarness.cs')
if($LASTEXITCODE -ne 0) { throw 'Update harness compilation failed' }
$previous=$env:RONGVIEW_APPDATA
try {
    $env:RONGVIEW_APPDATA=Join-Path $out 'appdata'
    & $exe $out ([string][bool]$SkipProcessTest) | Tee-Object -FilePath (Join-Path $out 'results.txt')
    if($LASTEXITCODE -ne 0) { throw 'Update tests failed' }
} finally {
    $env:RONGVIEW_APPDATA=$previous
    Remove-Item -LiteralPath (Join-Path $out 'test-key.xml') -Force
}
Write-Output ('UPDATE_TEST_OUTPUT='+$out)
